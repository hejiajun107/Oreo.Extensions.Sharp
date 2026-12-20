using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Oreo.Extensions.Generators;

/// <summary>
/// Round 57: strongly typed INI type extensions (<c>[OreoTypeExtension]</c> /
/// <c>[OreoIni]</c>). The accessor pass emits, in the assembly that declares
/// the extension class, a reflection-free explicit implementation of
/// <c>IOreoTypeExtension&lt;TSelf&gt;.CreateTypeExtension</c> whose object
/// initializer calls the SDK's typed reader for every declared key. The runtime
/// pass emits one <c>OreoTypeExtensionRegistry.Register&lt;T&gt;(...)</c> call
/// per extension type into <c>OreoExtInitialize</c>; the descriptor (category,
/// id and declared keys) is generated metadata for diagnostics. No reflection
/// or runtime attribute inspection is used on any path.
/// </summary>
public sealed partial class OreoExtensionGenerator
{
    private static readonly DiagnosticDescriptor TypeExtensionInvalidClass = new(
        "OREO007",
        "Invalid [OreoTypeExtension] class",
        "Type extension class '{0}' is invalid: {1}",
        "Oreo.Extensions",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor IniMemberInvalid = new(
        "OREO008",
        "Invalid [OreoIni] member",
        "[OreoIni] member '{0}' on type extension '{1}' is invalid: {2}",
        "Oreo.Extensions",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor IniOptionInvalid = new(
        "OREO009",
        "Invalid [OreoIni] option",
        "[OreoIni] option '{0}' on '{1}.{2}' is invalid: {3}",
        "Oreo.Extensions",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor IniDuplicateKey = new(
        "OREO010",
        "Duplicate [OreoIni] key",
        "INI key '{0}' is declared more than once on type extension '{1}' (also on '{2}'); keys must be unique ASCII case-insensitively",
        "Oreo.Extensions",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private enum IniValueKind
    {
        Int32,
        UInt32,
        Int64,
        UInt64,
        Single,
        Double,
        Boolean,
        String,
        Enum,
    }

    private sealed class IniPropertySpec
    {
        public string PropertyName = "";
        public string Key = "";
        public IniValueKind Kind;
        public string EnumType = "";
        public string ReaderExpression = "";
    }

    private sealed class TypeExtensionSpec
    {
        public INamedTypeSymbol Type = null!;
        public string FullType = "";
        public string Id = "";
        public ObjectCategoryValue Category;
        public List<IniPropertySpec> Properties = new();
    }

    private static void CollectTypeExtensions(INamespaceSymbol ns, INamedTypeSymbol attr, List<INamedTypeSymbol> result)
    {
        foreach (var type in ns.GetTypeMembers())
        {
            if (type.TypeKind == TypeKind.Class && HasAttribute(type, attr))
                result.Add(type);
        }
        foreach (var nested in ns.GetNamespaceMembers())
            CollectTypeExtensions(nested, attr, result);
    }

    private static string? ValidateTypeExtensionShape(INamedTypeSymbol type)
    {
        if (type.TypeKind != TypeKind.Class)
            return "the attribute is only valid on a class";
        if (type.ContainingType != null)
            return "nested classes are not supported; declare it as a top-level class";
        if (type.IsAbstract)
            return "the class must be concrete (not abstract)";
        if (type.IsStatic)
            return "the class must not be static";
        if (type.TypeParameters.Length != 0)
            return "generic classes are not supported";
        // Referenced (metadata) assemblies have no syntax references; their
        // partial shape was already validated when they were compiled.
        if (type.DeclaringSyntaxReferences.Length > 0)
        {
            var isPartial = type.DeclaringSyntaxReferences.Any(reference =>
                reference.GetSyntax() is TypeDeclarationSyntax declaration
                && declaration.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.PartialKeyword)));
            if (!isPartial)
                return "the class must be declared partial so the generator can supply its typed INI reader";
        }
        var hasParameterlessConstructor = type.InstanceConstructors.Any(constructor =>
            !constructor.IsStatic && constructor.Parameters.Length == 0);
        if (!hasParameterlessConstructor)
            return "the class needs a parameterless constructor so the generated reader can construct the immutable instance (the implicit one is fine)";
        return null;
    }

    private static int CompareIniMembers(ISymbol left, ISymbol right)
    {
        var leftLocation = left.Locations.FirstOrDefault(location => location.IsInSource);
        var rightLocation = right.Locations.FirstOrDefault(location => location.IsInSource);
        if (leftLocation != null && rightLocation != null && leftLocation.SourceTree == rightLocation.SourceTree)
            return leftLocation.SourceSpan.Start.CompareTo(rightLocation.SourceSpan.Start);
        return string.CompareOrdinal(left.Name, right.Name);
    }

    private static bool TryGetNamedIniArgument(AttributeData attribute, string name, out TypedConstant value)
    {
        foreach (var pair in attribute.NamedArguments)
        {
            if (pair.Key == name)
            {
                value = pair.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    private static bool TryResolveIniKind(ITypeSymbol type, out IniValueKind kind, out INamedTypeSymbol? enumType)
    {
        enumType = null;
        switch (type.SpecialType)
        {
            case SpecialType.System_Int32: kind = IniValueKind.Int32; return true;
            case SpecialType.System_UInt32: kind = IniValueKind.UInt32; return true;
            case SpecialType.System_Int64: kind = IniValueKind.Int64; return true;
            case SpecialType.System_UInt64: kind = IniValueKind.UInt64; return true;
            case SpecialType.System_Single: kind = IniValueKind.Single; return true;
            case SpecialType.System_Double: kind = IniValueKind.Double; return true;
            case SpecialType.System_Boolean: kind = IniValueKind.Boolean; return true;
            case SpecialType.System_String: kind = IniValueKind.String; return true;
        }
        if (type.TypeKind == TypeKind.Enum && type is INamedTypeSymbol namedEnum)
        {
            enumType = namedEnum;
            kind = IniValueKind.Enum;
            return true;
        }
        kind = default;
        return false;
    }

    private static bool IsIntegralConstantValue(object? value)
    {
        return value is sbyte || value is byte || value is short || value is ushort
            || value is int || value is uint || value is long || value is ulong;
    }

    private static bool IsNegativeIntegral(object value)
    {
        return value is sbyte s ? s < 0
            : value is short h ? h < 0
            : value is int i ? i < 0
            : value is long l && l < 0;
    }

    private static ulong IntegralAsUInt64(object value)
    {
        return value is sbyte s ? (ulong)s
            : value is byte b ? b
            : value is short h ? (ulong)h
            : value is ushort u ? u
            : value is int i ? (ulong)i
            : value is uint w ? w
            : value is long l ? (ulong)l
            : (ulong)value;
    }

    private static long IntegralAsInt64(object value)
    {
        return value is sbyte s ? s
            : value is byte b ? b
            : value is short h ? h
            : value is ushort u ? u
            : value is int i ? i
            : value is uint w ? w
            : value is long l ? l
            : unchecked((long)(ulong)value);
    }

    private static bool IsZeroIntegral(object? value)
    {
        return value != null && IsIntegralConstantValue(value) && !IsNegativeIntegral(value) && IntegralAsUInt64(value) == 0;
    }

    private static bool IsNumericKind(IniValueKind kind) => kind switch
    {
        IniValueKind.Int32 or IniValueKind.UInt32 or IniValueKind.Int64 or IniValueKind.UInt64
            or IniValueKind.Single or IniValueKind.Double => true,
        _ => false,
    };

    /// <summary>
    /// Converts a Roslyn attribute constant to the canonical CLR value of the
    /// target numeric kind. Integral constants must fit exactly; floating
    /// constants are rejected for integer kinds, and single/double constants
    /// must be finite and representable.
    /// </summary>
    private static bool TryConvertNumericConstant(TypedConstant constant, IniValueKind kind, out object value, out string error)
    {
        value = 0;
        error = "";
        if (constant.Kind != TypedConstantKind.Primitive || constant.Value == null)
        {
            error = "expected a numeric constant";
            return false;
        }
        var raw = constant.Value;
        var isFloating = raw is float || raw is double;
        if (!IsIntegralConstantValue(raw) && !isFloating)
        {
            error = $"expected a numeric constant, got '{raw}'";
            return false;
        }
        switch (kind)
        {
            case IniValueKind.Int32:
                if (isFloating) { error = "expected an integer constant (floating-point constants are not accepted for Int32)"; return false; }
                if (IsNegativeIntegral(raw))
                {
                    var signed = IntegralAsInt64(raw);
                    if (signed < int.MinValue) { error = $"{signed} is outside the Int32 range"; return false; }
                    value = (int)signed;
                    return true;
                }
                else
                {
                    var unsigned = IntegralAsUInt64(raw);
                    if (unsigned > int.MaxValue) { error = $"{unsigned} is outside the Int32 range"; return false; }
                    value = (int)unsigned;
                    return true;
                }
            case IniValueKind.UInt32:
                if (isFloating) { error = "expected an integer constant (floating-point constants are not accepted for UInt32)"; return false; }
                if (IsNegativeIntegral(raw)) { error = "must be non-negative for UInt32"; return false; }
                {
                    var unsigned = IntegralAsUInt64(raw);
                    if (unsigned > uint.MaxValue) { error = $"{unsigned} is outside the UInt32 range"; return false; }
                    value = (uint)unsigned;
                    return true;
                }
            case IniValueKind.Int64:
                if (isFloating) { error = "expected an integer constant (floating-point constants are not accepted for Int64)"; return false; }
                if (IsNegativeIntegral(raw))
                {
                    value = IntegralAsInt64(raw);
                    return true;
                }
                else
                {
                    var unsigned = IntegralAsUInt64(raw);
                    if (unsigned > long.MaxValue) { error = $"{unsigned} is outside the Int64 range"; return false; }
                    value = (long)unsigned;
                    return true;
                }
            case IniValueKind.UInt64:
                if (isFloating) { error = "expected an integer constant (floating-point constants are not accepted for UInt64)"; return false; }
                if (IsNegativeIntegral(raw)) { error = "must be non-negative for UInt64"; return false; }
                value = IntegralAsUInt64(raw);
                return true;
            case IniValueKind.Single:
            {
                double asDouble;
                if (raw is float single) asDouble = single;
                else if (raw is double dbl) asDouble = dbl;
                else asDouble = IsNegativeIntegral(raw) ? (double)IntegralAsInt64(raw) : (double)IntegralAsUInt64(raw);
                if (double.IsNaN(asDouble) || double.IsInfinity(asDouble)) { error = "must be finite"; return false; }
                if (asDouble < float.MinValue || asDouble > float.MaxValue) { error = $"{asDouble.ToString("R", CultureInfo.InvariantCulture)} is outside the Single range"; return false; }
                var narrowed = (float)asDouble;
                if (float.IsNaN(narrowed) || float.IsInfinity(narrowed)) { error = "must be finite"; return false; }
                value = narrowed;
                return true;
            }
            case IniValueKind.Double:
            {
                double asDouble;
                if (raw is float single) asDouble = single;
                else if (raw is double dbl) asDouble = dbl;
                else asDouble = IsNegativeIntegral(raw) ? (double)IntegralAsInt64(raw) : (double)IntegralAsUInt64(raw);
                if (double.IsNaN(asDouble) || double.IsInfinity(asDouble)) { error = "must be finite"; return false; }
                value = asDouble;
                return true;
            }
        }
        error = "not a numeric member type";
        return false;
    }

    private static int CompareNumericValues(IniValueKind kind, object left, object right)
    {
        return kind switch
        {
            IniValueKind.Int32 => ((int)left).CompareTo((int)right),
            IniValueKind.UInt32 => ((uint)left).CompareTo((uint)right),
            IniValueKind.Int64 => ((long)left).CompareTo((long)right),
            IniValueKind.UInt64 => ((ulong)left).CompareTo((ulong)right),
            IniValueKind.Single => ((float)left).CompareTo((float)right),
            IniValueKind.Double => ((double)left).CompareTo((double)right),
            _ => 0,
        };
    }

    private static object NumericKindMinimum(IniValueKind kind)
    {
        return kind switch
        {
            IniValueKind.Int32 => (object)int.MinValue,
            IniValueKind.UInt32 => (object)uint.MinValue,
            IniValueKind.Int64 => (object)long.MinValue,
            IniValueKind.UInt64 => (object)ulong.MinValue,
            IniValueKind.Single => (object)float.MinValue,
            IniValueKind.Double => (object)double.MinValue,
            _ => (object)0,
        };
    }

    private static object NumericKindMaximum(IniValueKind kind)
    {
        return kind switch
        {
            IniValueKind.Int32 => (object)int.MaxValue,
            IniValueKind.UInt32 => (object)uint.MaxValue,
            IniValueKind.Int64 => (object)long.MaxValue,
            IniValueKind.UInt64 => (object)ulong.MaxValue,
            IniValueKind.Single => (object)float.MaxValue,
            IniValueKind.Double => (object)double.MaxValue,
            _ => (object)0,
        };
    }

    private static string FormatNumericLiteral(IniValueKind kind, object value)
    {
        var invariant = CultureInfo.InvariantCulture;
        return kind switch
        {
            IniValueKind.Int32 => (int)value == int.MinValue ? "int.MinValue" : ((int)value).ToString(invariant),
            IniValueKind.UInt32 => ((uint)value).ToString(invariant) + "u",
            IniValueKind.Int64 => (long)value == long.MinValue ? "long.MinValue" : ((long)value).ToString(invariant) + "L",
            IniValueKind.UInt64 => ((ulong)value).ToString(invariant) + "UL",
            IniValueKind.Single => ((float)value).ToString("R", invariant) + "f",
            IniValueKind.Double => ((double)value).ToString("R", invariant) + "d",
            _ => throw new InvalidOperationException("not a numeric INI literal kind"),
        };
    }

    private static string IniStringLiteral(string value)
    {
        var builder = new StringBuilder(value.Length + 2);
        builder.Append('"');
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '\\': builder.Append("\\\\"); break;
                case '"': builder.Append("\\\""); break;
                case '\r': builder.Append("\\r"); break;
                case '\n': builder.Append("\\n"); break;
                case '\t': builder.Append("\\t"); break;
                case '\0': builder.Append("\\0"); break;
                default:
                    if (char.IsControl(ch))
                        builder.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        builder.Append(ch);
                    break;
            }
        }
        builder.Append('"');
        return builder.ToString();
    }

    /// <summary>
    /// Builds and validates one [OreoTypeExtension] spec. When
    /// <paramref name="reportDiagnostics"/> is true, all invalid shape/member/
    /// option usages are reported (OREO007-OREO010); false is used by the
    /// runtime registration pass, which only needs the already-validated specs
    /// and must not report the same source diagnostics twice.
    /// </summary>
    private static bool TryBuildTypeExtensionSpec(
        INamedTypeSymbol type,
        INamedTypeSymbol typeExtAttr,
        INamedTypeSymbol iniAttr,
        bool reportDiagnostics,
        SourceProductionContext context,
        out TypeExtensionSpec? spec)
    {
        spec = null;
        var invalid = ValidateTypeExtensionShape(type);
        if (invalid != null)
        {
            if (reportDiagnostics)
                context.ReportDiagnostic(Diagnostic.Create(TypeExtensionInvalidClass, type.Locations.FirstOrDefault(), type.Name, invalid));
            return false;
        }
        var classAttr = GetAttribute(type, typeExtAttr);
        var ownerValue = NamedConvertedInt(classAttr, "Owner", (int)ObjectCategoryValue.Techno);
        if (ownerValue < 0 || ownerValue > 3)
        {
            if (reportDiagnostics)
                context.ReportDiagnostic(Diagnostic.Create(
                    TypeExtensionInvalidClass,
                    type.Locations.FirstOrDefault(),
                    type.Name,
                    "Owner must be ObjectCategory.Techno, Anim, Bullet or SuperWeapon"));
            return false;
        }
        var built = new TypeExtensionSpec
        {
            Type = type,
            FullType = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            Id = type.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
            Category = (ObjectCategoryValue)(uint)ownerValue,
        };
        var members = new List<ISymbol>();
        foreach (var property in type.GetMembers().OfType<IPropertySymbol>())
        {
            if (property.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, iniAttr)))
                members.Add(property);
        }
        foreach (var field in type.GetMembers().OfType<IFieldSymbol>())
        {
            if (field.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, iniAttr)))
                members.Add(field);
        }
        members.Sort(CompareIniMembers);
        var seenKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var allValid = true;
        foreach (var member in members)
        {
            if (!TryBuildIniProperty(type, built, member, iniAttr, reportDiagnostics, context, out var propertySpec))
            {
                allValid = false;
                continue;
            }
            if (seenKeys.TryGetValue(propertySpec!.Key, out var prior))
            {
                if (reportDiagnostics)
                    context.ReportDiagnostic(Diagnostic.Create(
                        IniDuplicateKey, member.Locations.FirstOrDefault(), propertySpec.Key, type.Name, prior));
                allValid = false;
                continue;
            }
            seenKeys[propertySpec.Key] = propertySpec.PropertyName;
            built.Properties.Add(propertySpec);
        }
        if (!allValid)
            return false;
        spec = built;
        return true;
    }

    private static bool TryBuildIniProperty(
        INamedTypeSymbol owner,
        TypeExtensionSpec ownerSpec,
        ISymbol member,
        INamedTypeSymbol iniAttr,
        bool reportDiagnostics,
        SourceProductionContext context,
        out IniPropertySpec? spec)
    {
        spec = null;
        var iniData = member.GetAttributes().First(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, iniAttr));
        var memberName = member.Name;

        bool MemberInvalid(string reason)
        {
            if (reportDiagnostics)
                context.ReportDiagnostic(Diagnostic.Create(IniMemberInvalid, member.Locations.FirstOrDefault(), memberName, owner.Name, reason));
            return false;
        }

        bool OptionInvalid(string option, string reason)
        {
            if (reportDiagnostics)
                context.ReportDiagnostic(Diagnostic.Create(IniOptionInvalid, member.Locations.FirstOrDefault(), option, owner.Name, memberName, reason));
            return false;
        }

        if (member.IsStatic)
            return MemberInvalid("static members cannot be typed INI configuration values");
        if (member is IPropertySymbol property)
        {
            if (property.IsIndexer)
                return MemberInvalid("indexers are not supported");
            if (property.IsAbstract)
                return MemberInvalid("abstract properties are not supported");
            if (property.ExplicitInterfaceImplementations.Length > 0)
                return MemberInvalid("explicit interface implementations are not supported");
            if (property.IsOverride)
                return MemberInvalid("overridden properties are not supported; declare the [OreoIni] property on the extension class itself");
            // Round 59 (QA F4): the cached instance is shared by every
            // object/script of a type, so [OreoIni] members must be init-only
            // properties. Reject non-init setters and fields instead of
            // relying on mod authors to keep the instance read-only.
            if (property.GetMethod == null || property.GetMethod.IsStatic)
                return MemberInvalid("the property must have an accessible get accessor; [OreoIni] requires an init-only property ({ get; init; })");
            if (property.SetMethod == null || property.SetMethod.IsStatic)
                return MemberInvalid("the property must be an init-only property ({ get; init; }) so the generated reader can assign it and the cached shared instance stays read-only");
            if (!property.SetMethod.IsInitOnly)
                return MemberInvalid("mutable set accessors are not supported; declare the property as { get; init; } so the cached shared instance cannot be mutated after construction");
        }
        else if (member is IFieldSymbol)
        {
            return MemberInvalid("fields are not supported (const, readonly and mutable alike); declare [OreoIni] on a { get; init; } property so the cached shared instance cannot be mutated after construction");
        }
        else
        {
            return MemberInvalid("only properties and fields can be declared with [OreoIni]");
        }

        if (!TryResolveIniKind(member is IPropertySymbol p ? p.Type : ((IFieldSymbol)member).Type, out var kind, out var enumType))
        {
            var typeDisplay = (member is IPropertySymbol p2 ? p2.Type : ((IFieldSymbol)member).Type).ToDisplayString();
            return MemberInvalid(
                $"unsupported member type '{typeDisplay}'; supported types are int, uint, long, ulong, float, double, bool, string and enums (non-nullable, not flags combinations)");
        }

        var keyArgument = iniData.ConstructorArguments.Length > 0 ? iniData.ConstructorArguments[0].Value as string : null;
        if (keyArgument == null || keyArgument.Length == 0)
            return MemberInvalid("the [OreoIni] key must be a non-empty string");
        var key = keyArgument;
        if (key.Trim().Length != key.Length)
            return MemberInvalid($"the [OreoIni] key '{key}' must not have leading or trailing whitespace");
        foreach (var ch in key)
        {
            if (ch == '=' || ch == '[' || ch == ']' || ch == '\r' || ch == '\n' || ch == '\0' || char.IsControl(ch))
                return MemberInvalid($"the [OreoIni] key '{key}' must not contain '=', '[', ']', control characters or newlines");
        }

        var hasDefault = TryGetNamedIniArgument(iniData, "Default", out var defaultConstant) && !defaultConstant.IsNull;
        var hasMin = TryGetNamedIniArgument(iniData, "Min", out var minConstant) && !minConstant.IsNull;
        var hasMax = TryGetNamedIniArgument(iniData, "Max", out var maxConstant) && !maxConstant.IsNull;

        var result = new IniPropertySpec { PropertyName = memberName, Key = key, Kind = kind };
        var numeric = IsNumericKind(kind);
        if (!numeric && (hasMin || hasMax))
            return OptionInvalid(hasMin ? "Min" : "Max", "Min/Max are only supported on numeric member types (int, uint, long, ulong, float, double)");

        // Resolve the default value.
        if (kind == IniValueKind.Enum)
        {
            var targetEnum = enumType!;
            IFieldSymbol? chosen = null;
            if (hasDefault)
            {
                if (defaultConstant.Kind != TypedConstantKind.Enum
                    || !SymbolEqualityComparer.Default.Equals(defaultConstant.Type, targetEnum))
                {
                    return OptionInvalid("Default", $"Default for enum member type '{targetEnum.ToDisplayString()}' must be one of its members");
                }
                foreach (var candidate in targetEnum.GetMembers().OfType<IFieldSymbol>())
                {
                    if (!candidate.IsConst || !candidate.HasConstantValue) continue;
                    if (Equals(candidate.ConstantValue, defaultConstant.Value))
                    {
                        chosen = candidate;
                        break;
                    }
                }
                if (chosen == null)
                    return OptionInvalid("Default", $"Default value is not a defined member of enum '{targetEnum.ToDisplayString()}'");
            }
            else
            {
                foreach (var candidate in targetEnum.GetMembers().OfType<IFieldSymbol>())
                {
                    if (candidate.IsConst && candidate.HasConstantValue && IsZeroIntegral(candidate.ConstantValue))
                    {
                        chosen = candidate;
                        break;
                    }
                }
                if (chosen == null)
                    return OptionInvalid("Default", $"enum member type '{targetEnum.ToDisplayString()}' has no member with underlying value 0; specify Default explicitly");
            }
            var enumTypeDisplay = targetEnum.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            result.EnumType = enumTypeDisplay;
            result.ReaderExpression = "reader.ReadEnum<" + enumTypeDisplay + ">("
                + IniStringLiteral(memberName) + ", " + IniStringLiteral(key) + ", "
                + enumTypeDisplay + "." + chosen.Name + ")";
            spec = result;
            return true;
        }

        if (kind == IniValueKind.Boolean)
        {
            var defaultBool = false;
            if (hasDefault)
            {
                if (defaultConstant.Kind != TypedConstantKind.Primitive || !(defaultConstant.Value is bool flag))
                    return OptionInvalid("Default", "Default for a bool member must be true or false");
                defaultBool = flag;
            }
            result.ReaderExpression = "reader.ReadBoolean(" + IniStringLiteral(memberName) + ", " + IniStringLiteral(key) + ", " + (defaultBool ? "true" : "false") + ")";
            spec = result;
            return true;
        }

        if (kind == IniValueKind.String)
        {
            var defaultString = "";
            if (hasDefault)
            {
                if (defaultConstant.Kind != TypedConstantKind.Primitive || !(defaultConstant.Value is string text))
                    return OptionInvalid("Default", "Default for a string member must be a string constant");
                defaultString = text;
            }
            result.ReaderExpression = "reader.ReadString(" + IniStringLiteral(memberName) + ", " + IniStringLiteral(key) + ", " + IniStringLiteral(defaultString) + ")";
            spec = result;
            return true;
        }

        // Numeric kinds.
        object defaultValue;
        if (hasDefault)
        {
            if (!TryConvertNumericConstant(defaultConstant, kind, out defaultValue, out var defaultError))
                return OptionInvalid("Default", defaultError);
        }
        else
        {
            defaultValue = kind switch
            {
                IniValueKind.Int32 => (object)0,
                IniValueKind.UInt32 => (object)0u,
                IniValueKind.Int64 => (object)0L,
                IniValueKind.UInt64 => (object)0UL,
                IniValueKind.Single => (object)0f,
                IniValueKind.Double => (object)0d,
                _ => (object)0,
            };
        }
        object minValue = NumericKindMinimum(kind);
        object maxValue = NumericKindMaximum(kind);
        if (hasMin)
        {
            if (!TryConvertNumericConstant(minConstant, kind, out minValue, out var minError))
                return OptionInvalid("Min", minError);
        }
        if (hasMax)
        {
            if (!TryConvertNumericConstant(maxConstant, kind, out maxValue, out var maxError))
                return OptionInvalid("Max", maxError);
        }
        if (CompareNumericValues(kind, minValue, maxValue) > 0)
            return OptionInvalid("Min", $"Min ({FormatNumericLiteral(kind, minValue)}) is greater than Max ({FormatNumericLiteral(kind, maxValue)})");
        if (CompareNumericValues(kind, defaultValue, minValue) < 0)
            return OptionInvalid("Default", $"Default ({FormatNumericLiteral(kind, defaultValue)}) is below Min ({FormatNumericLiteral(kind, minValue)})");
        if (CompareNumericValues(kind, defaultValue, maxValue) > 0)
            return OptionInvalid("Default", $"Default ({FormatNumericLiteral(kind, defaultValue)}) is above Max ({FormatNumericLiteral(kind, maxValue)})");
        var method = kind switch
        {
            IniValueKind.Int32 => "ReadInt32",
            IniValueKind.UInt32 => "ReadUInt32",
            IniValueKind.Int64 => "ReadInt64",
            IniValueKind.UInt64 => "ReadUInt64",
            IniValueKind.Single => "ReadSingle",
            IniValueKind.Double => "ReadDouble",
            _ => throw new InvalidOperationException("not a numeric INI kind"),
        };
        result.ReaderExpression = "reader." + method + "("
            + IniStringLiteral(memberName) + ", " + IniStringLiteral(key) + ", "
            + FormatNumericLiteral(kind, defaultValue) + ", "
            + FormatNumericLiteral(kind, minValue) + ", "
            + FormatNumericLiteral(kind, maxValue) + ")";
        spec = result;
        return true;
    }

    private static void EmitTypeExtensionAccessor(
        StringBuilder sb,
        INamedTypeSymbol type,
        INamedTypeSymbol typeExtAttr,
        INamedTypeSymbol iniAttr,
        SourceProductionContext context)
    {
        if (!TryBuildTypeExtensionSpec(type, typeExtAttr, iniAttr, reportDiagnostics: true, context, out var spec) || spec == null)
            return;
        var ns = NamespaceOf(type);
        sb.AppendLine();
        if (ns.Length > 0)
        {
            sb.AppendLine("namespace " + ns);
            sb.AppendLine("{");
        }
        sb.AppendLine("partial class " + type.Name + " : global::Oreo.Extensions.IOreoTypeExtension<" + spec.FullType + ">");
        sb.AppendLine("{");
        sb.AppendLine("    static " + spec.FullType + " global::Oreo.Extensions.IOreoTypeExtension<" + spec.FullType + ">.CreateTypeExtension(global::Oreo.Extensions.OreoTypeExtensionReader reader)");
        if (spec.Properties.Count == 0)
        {
            sb.AppendLine("        => new " + spec.FullType + "();");
        }
        else
        {
            sb.AppendLine("        => new " + spec.FullType);
            sb.AppendLine("        {");
            foreach (var property in spec.Properties)
                sb.AppendLine("            " + property.PropertyName + " = " + property.ReaderExpression + ",");
            sb.AppendLine("        };");
        }
        sb.AppendLine("}");
        if (ns.Length > 0)
            sb.AppendLine("}");
    }

    /// <summary>
    /// Collects every valid [OreoTypeExtension] class visible to the pack
    /// runtime (source assembly first, then referenced assemblies) in
    /// deterministic full-type-name ordinal order. Diagnostics for the source
    /// compilation were already reported by <see cref="EmitTypeExtensionAccessor"/>.
    /// </summary>
    private static List<TypeExtensionSpec> CollectTypeExtensionSpecs(
        List<IAssemblySymbol> assemblies,
        INamedTypeSymbol typeExtAttr,
        INamedTypeSymbol iniAttr,
        Compilation compilation,
        SourceProductionContext context)
    {
        var specs = new List<TypeExtensionSpec>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var asm in assemblies)
        {
            var list = new List<INamedTypeSymbol>();
            CollectTypeExtensions(asm.GlobalNamespace, typeExtAttr, list);
            foreach (var type in list)
            {
                var fullType = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                if (!seen.Add(fullType))
                    continue;
                if (!TryBuildTypeExtensionSpec(type, typeExtAttr, iniAttr, reportDiagnostics: false, context, out var spec) || spec == null)
                    continue;
                specs.Add(spec);
            }
        }
        specs.Sort((left, right) => string.CompareOrdinal(left.FullType, right.FullType));
        return specs;
    }
}

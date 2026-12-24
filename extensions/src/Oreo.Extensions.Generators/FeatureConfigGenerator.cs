// Round 86 RFC 0002 R26/G12: pack-owned typed C1 feature-config schema generator.
//
// Standalone Roslyn generator (deliberately separate from OreoExtensionGenerator
// so it can be developed and reviewed without touching the component/object/type
// extension emitters). It reads [OreoFeatureIni] / [OreoFeatureIniKey] attributes
// declared in the current pack compilation and emits pack-local members that
// call the existing public SDK FeatureIniSchema builders. No runtime reflection,
// no registration, no platform assembly output, no Host/engine state.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

#pragma warning disable RS2008 // New generic OREO014-017 descriptors are exercised by artifact builds; the project has no analyzer release-tracking files.

namespace Oreo.Extensions.Generators;

[Generator]
public sealed class OreoFeatureConfigGenerator : IIncrementalGenerator
{
    private const string FeatureSectionPrefix = "oreo.extensions.";
    // Must stay in sync with Oreo.Extensions.FeatureIniSchema.MaxListItems
    // (the generator project does not reference the SDK assembly).
    private const int MaxListItems = 16_384;

    private static readonly DiagnosticDescriptor InvalidClass = new(
        "OREO014",
        "Invalid [OreoFeatureIni] feature config class",
        "Feature config class '{0}' is invalid: {1}",
        "Oreo.Extensions",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor InvalidKey = new(
        "OREO015",
        "Invalid [OreoFeatureIniKey] feature config key",
        "Feature config class '{0}' key '{1}' is invalid: {2}",
        "Oreo.Extensions",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor DuplicateKey = new(
        "OREO016",
        "Duplicate [OreoFeatureIniKey] feature config key",
        "Feature config class '{0}' declares key '{1}' more than once; feature keys must be unique ASCII case-insensitively",
        "Oreo.Extensions",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor UnsupportedValueType = new(
        "OREO017",
        "Unsupported [OreoFeatureIniKey] value type",
        "Feature config class '{0}' key '{1}' uses unsupported value type '{2}'; supported value types are bool, int, long, string, string[] and int[] (string with EnumValues becomes an enumerated string key; string[] with EnumValues becomes an enumerated string-list key)",
        "Oreo.Extensions",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private enum FeatureValueKind
    {
        Bool,
        Int,
        Long,
        String,
        Enum,
        StringList,
        IntList,
        EnumList,
    }

    private sealed class FeatureKeySpec
    {
        public string Name = "";
        public FeatureValueKind Kind;
        public bool HasDefault;
        public string DefaultLiteral = "";
        public bool HasMin;
        public string MinLiteral = "";
        public bool HasMax;
        public string MaxLiteral = "";
        public List<string> EnumValues = new();
        public List<string> DefaultStrings = new();
        public List<int> DefaultInts = new();
        public int EmptyPolicy; // 0 Reject, 1 UseDefault, 2 AcceptEmpty
    }

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterSourceOutput(context.CompilationProvider, static (spc, compilation) => Execute(compilation, spc));
    }

    private static void Execute(Compilation compilation, SourceProductionContext context)
    {
        var featureAttr = compilation.GetTypeByMetadataName("Oreo.Extensions.OreoFeatureIniAttribute");
        var keyAttr = compilation.GetTypeByMetadataName("Oreo.Extensions.OreoFeatureIniKeyAttribute");
        if (featureAttr == null || keyAttr == null)
            return;

        var types = new List<INamedTypeSymbol>();
        CollectTypes(compilation.Assembly.GlobalNamespace, featureAttr, types);
        types.Sort((left, right) => string.CompareOrdinal(left.ToDisplayString(), right.ToDisplayString()));

        var hintNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in types)
            EmitType(type, featureAttr, keyAttr, context, hintNames);
    }

    private static void CollectTypes(INamespaceSymbol ns, INamedTypeSymbol featureAttr, List<INamedTypeSymbol> result)
    {
        foreach (var type in ns.GetTypeMembers())
        {
            if (type.TypeKind == TypeKind.Class && HasAttribute(type, featureAttr))
                result.Add(type);
            CollectNested(type, featureAttr, result);
        }
        foreach (var nestedNamespace in ns.GetNamespaceMembers())
            CollectTypes(nestedNamespace, featureAttr, result);
    }

    private static void CollectNested(INamedTypeSymbol container, INamedTypeSymbol featureAttr, List<INamedTypeSymbol> result)
    {
        foreach (var type in container.GetTypeMembers())
        {
            if (type.TypeKind == TypeKind.Class && HasAttribute(type, featureAttr))
                result.Add(type);
            CollectNested(type, featureAttr, result);
        }
    }

    private static bool HasAttribute(INamedTypeSymbol type, INamedTypeSymbol attributeSymbol) =>
        type.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, attributeSymbol));

    private static void EmitType(
        INamedTypeSymbol type,
        INamedTypeSymbol featureAttr,
        INamedTypeSymbol keyAttr,
        SourceProductionContext context,
        HashSet<string> hintNames)
    {
        var classAttr = type.GetAttributes().First(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, featureAttr));
        var classLocation = AttrLocation(classAttr, type);
        var classErrors = new List<string>();

        if (type.TypeKind != TypeKind.Class)
            classErrors.Add("the target must be a class");
        if (type.ContainingType != null)
            classErrors.Add("nested classes are not supported; declare the schema as a top-level partial class");
        if (type.TypeParameters.Length != 0)
            classErrors.Add("generic classes are not supported");
        if (type.IsRecord)
            classErrors.Add("record types are not supported; declare a partial class");
        if (type.DeclaringSyntaxReferences.Length > 0)
        {
            var isPartial = type.DeclaringSyntaxReferences.Any(reference =>
                reference.GetSyntax() is Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax declaration
                && declaration.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.PartialKeyword)));
            if (!isPartial)
                classErrors.Add("the class must be declared partial so the generator can add its typed schema members");
        }

        string? section = null;
        var ctorArgs = classAttr.ConstructorArguments;
        if (ctorArgs.Length != 1 || !(ctorArgs[0].Value is string declaredSection))
            classErrors.Add("the attribute requires a non-null string section name");
        else
            section = declaredSection;

        if (section != null && !HasFeatureSectionPrefix(section))
            classErrors.Add("section '" + section + "' must start ASCII-case-insensitively with 'Oreo.Extensions.' (full section name without brackets)");

        var keys = type.GetAttributes()
            .Where(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, keyAttr))
            .OrderBy(a => AttrOrder(a, type))
            .ToList();

        var existingMembers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in type.GetMembers())
            existingMembers.Add(member.Name);
        foreach (var reserved in new[] { "Schema", "Bind", "__Schema" })
        {
            if (existingMembers.Contains(reserved))
                classErrors.Add("the class already declares member '" + reserved + "', which the generated schema members require");
        }

        var specs = new List<FeatureKeySpec>();
        var seenKeys = new HashSet<string>(AsciiIgnoreCaseComparer.Instance);
        var keysValid = true;
        foreach (var attribute in keys)
        {
            var spec = ParseKey(type, attribute, existingMembers, seenKeys, context, ref keysValid);
            if (spec != null && keysValid)
                specs.Add(spec);
        }

        if (classErrors.Count > 0)
        {
            foreach (var error in classErrors)
                context.ReportDiagnostic(Diagnostic.Create(InvalidClass, classLocation, type.Name, error));
            return;
        }
        if (!keysValid || section == null)
            return;

        var fullName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        if (fullName.StartsWith("global::", StringComparison.Ordinal))
            fullName = fullName.Substring("global::".Length);
        var hint = SanitizeHint("OreoFeatureConfig." + fullName + ".g.cs");
        if (!hintNames.Add(hint))
        {
            var suffix = 2;
            while (!hintNames.Add("OreoFeatureConfig." + fullName + "." + suffix.ToString(CultureInfo.InvariantCulture) + ".g.cs"))
                suffix++;
            hint = "OreoFeatureConfig." + fullName + "." + suffix.ToString(CultureInfo.InvariantCulture) + ".g.cs";
        }

        var code = BuildSource(type, section, specs);
        context.AddSource(hint, SourceText.From(code, Encoding.UTF8));
    }

    private static string SanitizeHint(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
            sb.Append(char.IsLetterOrDigit(c) || c == '.' || c == '_' ? c : '_');
        return sb.ToString();
    }

    private static Location AttrLocation(AttributeData attribute, INamedTypeSymbol? type)
    {
        if (attribute.ApplicationSyntaxReference != null)
            return attribute.ApplicationSyntaxReference.GetSyntax().GetLocation();
        return type?.Locations.FirstOrDefault(location => location.IsInSource) ?? Location.None;
    }

    private static int AttrOrder(AttributeData attribute, INamedTypeSymbol type)
    {
        if (attribute.ApplicationSyntaxReference != null)
            return attribute.ApplicationSyntaxReference.Span.Start;
        return int.MaxValue;
    }

    private static FeatureKeySpec? ParseKey(
        INamedTypeSymbol type,
        AttributeData attribute,
        HashSet<string> existingMembers,
        HashSet<string> seenKeys,
        SourceProductionContext context,
        ref bool keysValid)
    {
        var className = type.Name;
        var location = AttrLocation(attribute, type);
        var args = attribute.ConstructorArguments;
        if (args.Length != 2 || !(args[0].Value is string key) || args[1].Kind != TypedConstantKind.Type || !(args[1].Value is ITypeSymbol valueType))
        {
            context.ReportDiagnostic(Diagnostic.Create(InvalidKey, location, className, "<invalid>",
                "the attribute requires a non-null string key and a typeof(...) value type"));
            keysValid = false;
            return null;
        }

        if (!IsValidKeyName(key, out var nameError))
        {
            context.ReportDiagnostic(Diagnostic.Create(InvalidKey, location, className, key, nameError));
            keysValid = false;
            return null;
        }

        if (!seenKeys.Add(key))
        {
            context.ReportDiagnostic(Diagnostic.Create(DuplicateKey, location, className, key));
            keysValid = false;
            return null;
        }

        if (!TryClassifyValueType(valueType, out var kind))
        {
            context.ReportDiagnostic(Diagnostic.Create(UnsupportedValueType, location, className, key, valueType.ToDisplayString()));
            keysValid = false;
            return null;
        }

        if (existingMembers.Contains(key) || key == "Schema" || key == "Bind" || key == "__Schema")
        {
            context.ReportDiagnostic(Diagnostic.Create(InvalidKey, location, className, key,
                "the class already declares a member with this name; key names become generated FeatureKey<T> property names and must not collide"));
            keysValid = false;
            return null;
        }

        var spec = new FeatureKeySpec { Name = key, Kind = kind };
        var errors = new List<string>();
        var enumValues = new List<string>();
        var enumValuesSpecified = false;
        bool hasDefault = false;
        string? defaultLiteral = null;
        var defaultInt = 0;
        var defaultLong = 0L;
        string? defaultString = null;
        var defaultStrings = new List<string>();
        var defaultInts = new List<int>();
        bool hasMin = false, hasMax = false;
        var minInt = 0;
        var maxInt = 0;
        var minLong = 0L;
        var maxLong = 0L;
        var emptyPolicy = 0;

        foreach (var pair in attribute.NamedArguments)
        {
            var tc = pair.Value;
            switch (pair.Key)
            {
                case "Default":
                {
                    if (tc.IsNull || tc.Kind == TypedConstantKind.Error)
                        break;
                    switch (kind)
                    {
                        case FeatureValueKind.Bool:
                            if (tc.Kind == TypedConstantKind.Primitive && tc.Value is bool boolValue)
                            {
                                hasDefault = true;
                                defaultLiteral = boolValue ? "true" : "false";
                            }
                            else
                                errors.Add("Default must be a bool constant for a bool key");
                            break;
                        case FeatureValueKind.Int:
                            if (TryConvertIntegral(tc, out var intRaw) && intRaw >= int.MinValue && intRaw <= int.MaxValue)
                            {
                                hasDefault = true;
                                defaultInt = (int)intRaw;
                            }
                            else
                                errors.Add("Default must be an Int32 constant for an int key");
                            break;
                        case FeatureValueKind.Long:
                            if (TryConvertIntegral(tc, out var longRaw))
                            {
                                hasDefault = true;
                                defaultLong = longRaw;
                            }
                            else
                                errors.Add("Default must be an Int64 constant for a long key");
                            break;
                        case FeatureValueKind.String:
                        case FeatureValueKind.Enum:
                            if (tc.Kind == TypedConstantKind.Primitive && tc.Value is string stringValue)
                            {
                                hasDefault = true;
                                defaultString = stringValue;
                            }
                            else
                                errors.Add("Default must be a string constant for a string key");
                            break;
                        case FeatureValueKind.StringList:
                        case FeatureValueKind.IntList:
                        case FeatureValueKind.EnumList:
                            errors.Add("Default is only valid for scalar keys; use StringDefault for typeof(string[]) keys or IntDefault for typeof(int[]) keys");
                            break;
                    }
                    break;
                }
                case "StringDefault":
                {
                    if (tc.IsNull || tc.Kind == TypedConstantKind.Error)
                        break;
                    if (kind != FeatureValueKind.StringList)
                    {
                        errors.Add("StringDefault is only valid for typeof(string[]) keys (an enumerated string list still uses typeof(string[]) with EnumValues)");
                        break;
                    }
                    if (tc.Kind != TypedConstantKind.Array)
                    {
                        errors.Add("StringDefault must be an array of string constants");
                        break;
                    }
                    var items = new List<string>();
                    var invalid = false;
                    foreach (var element in tc.Values)
                    {
                        if (element.Kind != TypedConstantKind.Primitive || !(element.Value is string item))
                        {
                            errors.Add("StringDefault must contain only non-null string constants");
                            invalid = true;
                            break;
                        }
                        items.Add(item);
                    }
                    if (invalid) break;
                    if (items.Count > MaxListItems)
                    {
                        errors.Add("StringDefault has " + items.Count.ToString(CultureInfo.InvariantCulture) + " elements; the limit is " + MaxListItems.ToString(CultureInfo.InvariantCulture));
                        break;
                    }
                    hasDefault = true;
                    defaultStrings = items;
                    break;
                }
                case "IntDefault":
                {
                    if (tc.IsNull || tc.Kind == TypedConstantKind.Error)
                        break;
                    if (kind != FeatureValueKind.IntList)
                    {
                        errors.Add("IntDefault is only valid for typeof(int[]) keys");
                        break;
                    }
                    if (tc.Kind != TypedConstantKind.Array)
                    {
                        errors.Add("IntDefault must be an array of Int32 constants");
                        break;
                    }
                    var items = new List<int>();
                    var invalid = false;
                    foreach (var element in tc.Values)
                    {
                        if (!TryConvertIntegral(element, out var raw) || raw < int.MinValue || raw > int.MaxValue)
                        {
                            errors.Add("IntDefault must contain only Int32 constants");
                            invalid = true;
                            break;
                        }
                        items.Add((int)raw);
                    }
                    if (invalid) break;
                    if (items.Count > MaxListItems)
                    {
                        errors.Add("IntDefault has " + items.Count.ToString(CultureInfo.InvariantCulture) + " elements; the limit is " + MaxListItems.ToString(CultureInfo.InvariantCulture));
                        break;
                    }
                    hasDefault = true;
                    defaultInts = items;
                    break;
                }
                case "Min":
                {
                    if (tc.IsNull || tc.Kind == TypedConstantKind.Error)
                        break;
                    if (kind == FeatureValueKind.Int || kind == FeatureValueKind.IntList)
                    {
                        if (TryConvertIntegral(tc, out var raw) && raw >= int.MinValue && raw <= int.MaxValue)
                        {
                            hasMin = true;
                            minInt = (int)raw;
                        }
                        else
                            errors.Add("Min must be an Int32 constant for an int or int[] key");
                    }
                    else if (kind == FeatureValueKind.Long)
                    {
                        if (TryConvertIntegral(tc, out var raw))
                        {
                            hasMin = true;
                            minLong = raw;
                        }
                        else
                            errors.Add("Min must be an Int64 constant for a long key");
                    }
                    else
                        errors.Add("Min is only valid for int, long and int[] keys (the key's value type is " + valueType.ToDisplayString() + ")");
                    break;
                }
                case "Max":
                {
                    if (tc.IsNull || tc.Kind == TypedConstantKind.Error)
                        break;
                    if (kind == FeatureValueKind.Int || kind == FeatureValueKind.IntList)
                    {
                        if (TryConvertIntegral(tc, out var raw) && raw >= int.MinValue && raw <= int.MaxValue)
                        {
                            hasMax = true;
                            maxInt = (int)raw;
                        }
                        else
                            errors.Add("Max must be an Int32 constant for an int or int[] key");
                    }
                    else if (kind == FeatureValueKind.Long)
                    {
                        if (TryConvertIntegral(tc, out var raw))
                        {
                            hasMax = true;
                            maxLong = raw;
                        }
                        else
                            errors.Add("Max must be an Int64 constant for a long key");
                    }
                    else
                        errors.Add("Max is only valid for int, long and int[] keys (the key's value type is " + valueType.ToDisplayString() + ")");
                    break;
                }
                case "EnumValues":
                {
                    if (tc.IsNull || tc.Kind == TypedConstantKind.Error)
                        break;
                    enumValuesSpecified = true;
                    if (tc.Kind != TypedConstantKind.Array)
                    {
                        errors.Add("EnumValues must be an array of string constants");
                        break;
                    }
                    foreach (var element in tc.Values)
                    {
                        if (element.Kind != TypedConstantKind.Primitive || !(element.Value is string item) || item.Length == 0 || string.IsNullOrWhiteSpace(item))
                        {
                            errors.Add("EnumValues must contain only non-empty, non-whitespace string constants");
                            continue;
                        }
                        enumValues.Add(item);
                    }
                    break;
                }
                case "EmptyPolicy":
                {
                    if (TryConvertIntegral(tc, out var policy) && policy >= 0 && policy <= 2)
                        emptyPolicy = (int)policy;
                    else
                        errors.Add("EmptyPolicy must be FeatureEmptyPolicy.Reject, UseDefault or AcceptEmpty");
                    break;
                }
            }
        }

        if (enumValuesSpecified && kind != FeatureValueKind.String && kind != FeatureValueKind.StringList)
            errors.Add("EnumValues is only valid for typeof(string) or typeof(string[]) keys (a string[] key with EnumValues becomes an EnumList key)");
        if (enumValuesSpecified && kind == FeatureValueKind.String)
            kind = FeatureValueKind.Enum;
        if (enumValuesSpecified && kind == FeatureValueKind.StringList)
            kind = FeatureValueKind.EnumList;
        if (emptyPolicy == 2 && kind != FeatureValueKind.String && kind != FeatureValueKind.StringList && kind != FeatureValueKind.IntList && kind != FeatureValueKind.EnumList)
            errors.Add("EmptyPolicy.AcceptEmpty is only valid for string and list keys");
        if (emptyPolicy == 1 && !hasDefault)
            errors.Add("EmptyPolicy.UseDefault requires a declared default value (Default for scalar keys, StringDefault or IntDefault for list keys)");
        if ((kind == FeatureValueKind.Enum || kind == FeatureValueKind.EnumList) && enumValues.Count == 0)
            errors.Add("EnumValues must declare at least one allowed value");

        if (kind == FeatureValueKind.Enum || kind == FeatureValueKind.EnumList)
        {
            var seenEnum = new HashSet<string>(AsciiIgnoreCaseComparer.Instance);
            for (var i = 0; i < enumValues.Count; i++)
            {
                if (!seenEnum.Add(enumValues[i]))
                    errors.Add("EnumValues value '" + enumValues[i] + "' is duplicated ASCII case-insensitively");
            }
            if (kind == FeatureValueKind.Enum && hasDefault && (defaultString == null || !enumValues.Any(allowed => AsciiEqualsIgnoreCase(allowed, defaultString))))
                errors.Add("Default '" + (defaultString ?? "<null>") + "' is not one of the allowed EnumValues (" + string.Join(", ", enumValues) + ")");
            if (kind == FeatureValueKind.EnumList && hasDefault)
            {
                for (var i = 0; i < defaultStrings.Count; i++)
                {
                    string item = defaultStrings[i];
                    if (!enumValues.Any(allowed => AsciiEqualsIgnoreCase(allowed, item)))
                        errors.Add("StringDefault element at index " + i.ToString(CultureInfo.InvariantCulture) + " value '" + item + "' is not one of the allowed EnumValues (" + string.Join(", ", enumValues) + ")");
                }
            }
        }

        if (kind == FeatureValueKind.Int || kind == FeatureValueKind.IntList)
        {
            if (hasMin && hasMax && minInt > maxInt)
                errors.Add("Min (" + minInt.ToString(CultureInfo.InvariantCulture) + ") must not exceed Max (" + maxInt.ToString(CultureInfo.InvariantCulture) + ")");
            if (kind == FeatureValueKind.Int && hasDefault && ((hasMin && defaultInt < minInt) || (hasMax && defaultInt > maxInt)))
                errors.Add("Default (" + defaultInt.ToString(CultureInfo.InvariantCulture) + ") is outside the allowed inclusive range");
            if (kind == FeatureValueKind.IntList && hasDefault)
            {
                for (var i = 0; i < defaultInts.Count; i++)
                {
                    int value = defaultInts[i];
                    if ((hasMin && value < minInt) || (hasMax && value > maxInt))
                        errors.Add("IntDefault element at index " + i.ToString(CultureInfo.InvariantCulture) + " value " + value.ToString(CultureInfo.InvariantCulture) + " is outside the allowed inclusive range " + minInt.ToString(CultureInfo.InvariantCulture) + ".." + maxInt.ToString(CultureInfo.InvariantCulture));
                }
            }
            if (kind == FeatureValueKind.Int && hasDefault) defaultLiteral = FormatInt(defaultInt);
            if (hasMin) spec.MinLiteral = FormatInt(minInt);
            if (hasMax) spec.MaxLiteral = FormatInt(maxInt);
        }
        else if (kind == FeatureValueKind.Long)
        {
            if (hasMin && hasMax && minLong > maxLong)
                errors.Add("Min (" + minLong.ToString(CultureInfo.InvariantCulture) + ") must not exceed Max (" + maxLong.ToString(CultureInfo.InvariantCulture) + ")");
            if (hasDefault && ((hasMin && defaultLong < minLong) || (hasMax && defaultLong > maxLong)))
                errors.Add("Default (" + defaultLong.ToString(CultureInfo.InvariantCulture) + ") is outside the allowed inclusive range");
            if (hasDefault) defaultLiteral = FormatLong(defaultLong);
            if (hasMin) spec.MinLiteral = FormatLong(minLong);
            if (hasMax) spec.MaxLiteral = FormatLong(maxLong);
        }
        else if (kind == FeatureValueKind.String || kind == FeatureValueKind.Enum)
        {
            if (hasDefault) defaultLiteral = EscapeLiteral(defaultString ?? "");
        }

        if (errors.Count > 0)
        {
            foreach (var error in errors)
                context.ReportDiagnostic(Diagnostic.Create(InvalidKey, location, className, key, error));
            keysValid = false;
            return null;
        }

        spec.Kind = kind;
        spec.HasDefault = hasDefault;
        spec.DefaultLiteral = defaultLiteral ?? "";
        spec.HasMin = hasMin;
        spec.HasMax = hasMax;
        spec.EnumValues = enumValues;
        spec.DefaultStrings = defaultStrings;
        spec.DefaultInts = defaultInts;
        spec.EmptyPolicy = emptyPolicy;
        return spec;
    }

    private static bool TryClassifyValueType(ITypeSymbol valueType, out FeatureValueKind kind)
    {
        kind = FeatureValueKind.Bool;
        if (valueType is IArrayTypeSymbol array)
        {
            if (array.Rank != 1)
                return false;
            if (array.ElementType.SpecialType == SpecialType.System_String)
            {
                kind = FeatureValueKind.StringList;
                return true;
            }
            if (array.ElementType.SpecialType == SpecialType.System_Int32)
            {
                kind = FeatureValueKind.IntList;
                return true;
            }
            return false;
        }
        switch (valueType.SpecialType)
        {
            case SpecialType.System_Boolean: kind = FeatureValueKind.Bool; return true;
            case SpecialType.System_Int32: kind = FeatureValueKind.Int; return true;
            case SpecialType.System_Int64: kind = FeatureValueKind.Long; return true;
            case SpecialType.System_String: kind = FeatureValueKind.String; return true;
            default: return false;
        }
    }

    private static bool TryConvertIntegral(TypedConstant constant, out long value)
    {
        value = 0;
        if ((constant.Kind != TypedConstantKind.Primitive && constant.Kind != TypedConstantKind.Enum) || constant.Value == null)
            return false;
        try
        {
            switch (constant.Value)
            {
                case sbyte v: value = v; return true;
                case byte v: value = v; return true;
                case short v: value = v; return true;
                case ushort v: value = v; return true;
                case int v: value = v; return true;
                case uint v: value = v; return true;
                case long v: value = v; return true;
                case ulong v:
                    if (v > long.MaxValue) return false;
                    value = (long)v;
                    return true;
                default: return false;
            }
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string FormatInt(int value) =>
        value == int.MinValue ? "int.MinValue" : value.ToString(CultureInfo.InvariantCulture);

    private static string FormatLong(long value) =>
        value == long.MinValue ? "long.MinValue" : value.ToString(CultureInfo.InvariantCulture) + "L";

    private static string EmptyPolicyName(int policy) =>
        policy == 1 ? "UseDefault" : policy == 2 ? "AcceptEmpty" : "Reject";

    private static string EmptyPolicyArgument(int policy) =>
        policy == 0 ? "" : ", emptyPolicy: global::Oreo.Extensions.FeatureEmptyPolicy." + EmptyPolicyName(policy);

    private static string FormatKeyInitializer(FeatureKeySpec spec)
    {
        var sb = new StringBuilder();
        var keyLiteral = EscapeLiteral(spec.Name);
        switch (spec.Kind)
        {
            case FeatureValueKind.Bool:
                sb.Append("__Schema.Bool(").Append(keyLiteral);
                if (spec.HasDefault) sb.Append(", defaultValue: ").Append(spec.DefaultLiteral);
                sb.Append(EmptyPolicyArgument(spec.EmptyPolicy)).Append(")");
                break;
            case FeatureValueKind.Int:
                sb.Append("__Schema.Int(").Append(keyLiteral);
                if (spec.HasDefault) sb.Append(", defaultValue: ").Append(spec.DefaultLiteral);
                if (spec.HasMin) sb.Append(", min: ").Append(spec.MinLiteral);
                if (spec.HasMax) sb.Append(", max: ").Append(spec.MaxLiteral);
                sb.Append(EmptyPolicyArgument(spec.EmptyPolicy)).Append(")");
                break;
            case FeatureValueKind.Long:
                sb.Append("__Schema.Long(").Append(keyLiteral);
                if (spec.HasDefault) sb.Append(", defaultValue: ").Append(spec.DefaultLiteral);
                if (spec.HasMin) sb.Append(", min: ").Append(spec.MinLiteral);
                if (spec.HasMax) sb.Append(", max: ").Append(spec.MaxLiteral);
                sb.Append(EmptyPolicyArgument(spec.EmptyPolicy)).Append(")");
                break;
            case FeatureValueKind.Enum:
                sb.Append("__Schema.Enum(").Append(keyLiteral).Append(", new[] { ");
                for (var i = 0; i < spec.EnumValues.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(EscapeLiteral(spec.EnumValues[i]));
                }
                sb.Append(" }");
                if (spec.HasDefault) sb.Append(", defaultValue: ").Append(spec.DefaultLiteral);
                sb.Append(EmptyPolicyArgument(spec.EmptyPolicy)).Append(")");
                break;
            case FeatureValueKind.String:
                sb.Append("__Schema.String(").Append(keyLiteral);
                if (spec.HasDefault) sb.Append(", defaultValue: ").Append(spec.DefaultLiteral);
                sb.Append(EmptyPolicyArgument(spec.EmptyPolicy)).Append(")");
                break;
            case FeatureValueKind.StringList:
                sb.Append("__Schema.StringList(").Append(keyLiteral);
                if (spec.HasDefault) sb.Append(", defaultValue: ").Append(FormatStringArray(spec.DefaultStrings));
                sb.Append(EmptyPolicyArgument(spec.EmptyPolicy)).Append(")");
                break;
            case FeatureValueKind.IntList:
                sb.Append("__Schema.IntList(").Append(keyLiteral);
                if (spec.HasDefault) sb.Append(", defaultValue: ").Append(FormatIntArray(spec.DefaultInts));
                if (spec.HasMin) sb.Append(", min: ").Append(spec.MinLiteral);
                if (spec.HasMax) sb.Append(", max: ").Append(spec.MaxLiteral);
                sb.Append(EmptyPolicyArgument(spec.EmptyPolicy)).Append(")");
                break;
            case FeatureValueKind.EnumList:
                sb.Append("__Schema.EnumList(").Append(keyLiteral).Append(", new[] { ");
                for (var i = 0; i < spec.EnumValues.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(EscapeLiteral(spec.EnumValues[i]));
                }
                sb.Append(" }");
                if (spec.HasDefault) sb.Append(", defaultValue: ").Append(FormatStringArray(spec.DefaultStrings));
                sb.Append(EmptyPolicyArgument(spec.EmptyPolicy)).Append(")");
                break;
        }
        return sb.ToString();
    }

    private static string FormatStringArray(List<string> items)
    {
        var sb = new StringBuilder("new string[] { ");
        for (var i = 0; i < items.Count; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append(EscapeLiteral(items[i]));
        }
        sb.Append(" }");
        return sb.ToString();
    }

    private static string FormatIntArray(List<int> items)
    {
        var sb = new StringBuilder("new int[] { ");
        for (var i = 0; i < items.Count; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append(FormatInt(items[i]));
        }
        sb.Append(" }");
        return sb.ToString();
    }

    private static string BuildSource(INamedTypeSymbol type, string section, List<FeatureKeySpec> specs)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        var ns = type.ContainingNamespace;
        var hasNamespace = ns != null && !ns.IsGlobalNamespace;
        var indent = hasNamespace ? "    " : "";
        if (hasNamespace)
        {
            sb.Append("namespace ").Append(ns!.ToDisplayString()).AppendLine();
            sb.AppendLine("{");
        }
        var accessibility = type.DeclaredAccessibility switch
        {
            Accessibility.Public => "public",
            Accessibility.Internal => "internal",
            Accessibility.Private => "private",
            Accessibility.Protected => "protected",
            Accessibility.ProtectedOrInternal => "protected internal",
            Accessibility.ProtectedAndInternal => "private protected",
            _ => "internal",
        };
        var modifiers = type.IsStatic ? "static " : type.IsAbstract ? "abstract " : type.IsSealed ? "sealed " : "";
        sb.Append(indent).Append(accessibility).Append(' ').Append(modifiers).Append("partial class ").Append(type.Name).AppendLine();
        sb.Append(indent).AppendLine("{");
        var memberIndent = indent + "    ";
        sb.Append(memberIndent).Append("private static readonly global::Oreo.Extensions.FeatureIniSchema __Schema = new global::Oreo.Extensions.FeatureIniSchema(").Append(EscapeLiteral(section)).AppendLine(");");
        sb.AppendLine();
        sb.Append(memberIndent).AppendLine("public static global::Oreo.Extensions.FeatureIniSchema Schema => __Schema;");
        foreach (var spec in specs)
        {
            var typeName = spec.Kind switch
            {
                FeatureValueKind.Bool => "bool",
                FeatureValueKind.Int => "int",
                FeatureValueKind.Long => "long",
                FeatureValueKind.StringList => "string[]",
                FeatureValueKind.EnumList => "string[]",
                FeatureValueKind.IntList => "int[]",
                _ => "string",
            };
            sb.AppendLine();
            sb.Append(memberIndent).Append("public static global::Oreo.Extensions.FeatureKey<").Append(typeName).Append("> ").Append(spec.Name).Append(" { get; } = ")
                .Append(FormatKeyInitializer(spec)).AppendLine(";");
        }
        sb.AppendLine();
        sb.Append(memberIndent).AppendLine("public static global::Oreo.Extensions.TypedFeatureSection Bind(global::Oreo.Extensions.ExtensionContext context) => __Schema.Bind(context);");
        sb.Append(indent).AppendLine("}");
        if (hasNamespace)
            sb.AppendLine("}");
        return sb.ToString();
    }

    private static bool HasFeatureSectionPrefix(string section)
    {
        if (section.Length < FeatureSectionPrefix.Length)
            return false;
        for (var i = 0; i < FeatureSectionPrefix.Length; i++)
        {
            var value = section[i];
            if (value is >= 'A' and <= 'Z')
                value = (char)(value + ('a' - 'A'));
            if (value != FeatureSectionPrefix[i])
                return false;
        }
        return true;
    }

    private static bool IsValidKeyName(string key, out string error)
    {
        error = "";
        if (key.Length == 0 || string.IsNullOrWhiteSpace(key))
        {
            error = "key name must be non-empty and non-whitespace";
            return false;
        }
        foreach (var value in key)
        {
            if (value is '=' or '\r' or '\n' or ';' || value == '\0')
            {
                error = "key name contains a character that cannot be authored as an INI key ('=', ';', CR, LF, NUL)";
                return false;
            }
        }
        if (char.IsWhiteSpace(key[0]) || char.IsWhiteSpace(key[key.Length - 1]))
        {
            error = "key name must not start or end with whitespace; the INI parser trims key text";
            return false;
        }
        for (var i = 0; i < key.Length; i++)
        {
            var c = key[i];
            var isAsciiLetter = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
            var isAsciiDigit = c >= '0' && c <= '9';
            if (i == 0)
            {
                if (!isAsciiLetter && c != '_')
                {
                    error = "key name must be a valid C# identifier (ASCII letter or '_' first; ASCII letters, digits or '_' after) so it can name the generated FeatureKey<T> member";
                    return false;
                }
            }
            else if (!isAsciiLetter && !isAsciiDigit && c != '_')
            {
                error = "key name must be a valid C# identifier (ASCII letters, digits or '_') so it can name the generated FeatureKey<T> member";
                return false;
            }
        }
        if (SyntaxFacts.GetKeywordKind(key) != SyntaxKind.None)
        {
            error = "key name is a reserved C# keyword and cannot name the generated FeatureKey<T> member; rename the key or use a handwritten FeatureIniSchema";
            return false;
        }
        return true;
    }

    private static string EscapeLiteral(string value)
    {
        var sb = new StringBuilder(value.Length + 2);
        sb.Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\0': sb.Append("\\0"); break;
                case '\r': sb.Append("\\r"); break;
                case '\n': sb.Append("\\n"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (char.IsControl(c))
                        sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
        return sb.ToString();
    }

    private static char AsciiLower(char value) =>
        value is >= 'A' and <= 'Z' ? (char)(value + ('a' - 'A')) : value;

    private static bool AsciiEqualsIgnoreCase(string left, string right)
    {
        if (left.Length != right.Length)
            return false;
        for (var i = 0; i < left.Length; i++)
        {
            if (AsciiLower(left[i]) != AsciiLower(right[i]))
                return false;
        }
        return true;
    }

    private sealed class AsciiIgnoreCaseComparer : IEqualityComparer<string>
    {
        public static readonly AsciiIgnoreCaseComparer Instance = new();

        public bool Equals(string? x, string? y)
        {
            if (ReferenceEquals(x, y)) return true;
            return x != null && y != null && AsciiEqualsIgnoreCase(x, y);
        }

        public int GetHashCode(string obj)
        {
            var hash = 17;
            foreach (var c in obj)
                hash = unchecked(hash * 31 + AsciiLower(c));
            return hash;
        }
    }
}

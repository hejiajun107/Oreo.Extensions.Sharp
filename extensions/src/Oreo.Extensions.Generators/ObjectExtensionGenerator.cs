using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Oreo.Extensions.Generators;

public sealed partial class OreoExtensionGenerator
{
    private static readonly DiagnosticDescriptor ObjectExtensionInvalidShape = new(
        "OREO004",
        "Invalid [OreoObjectExtension] class",
        "Object extension class '{0}' is invalid: {1}",
        "Oreo.Extensions",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor ObjectExtensionDuplicateId = new(
        "OREO005",
        "Duplicate [OreoObjectExtension] id",
        "Object extension id '{0}' is registered by both '{1}' and '{2}'; object extension ids must be unique within a pack",
        "Oreo.Extensions",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor ObjectExtensionUnsupportedField = new(
        "OREO006",
        "Unsupported [SaveField] type on object extension",
        "Object extension '{0}' [SaveField] '{1}' has unsupported type '{2}'; supported types are bool/byte/sbyte/short/ushort/int/uint/long/ulong/float/double/string and OreoRandom",
        "Oreo.Extensions",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private sealed class ObjectExtensionSpec
    {
        public INamedTypeSymbol Type = null!;
        public string FullType = "";
        public string TypeId = "";
        public string Version = "1.0.0";
        public int Schema = 1;
        public ObjectCategoryValue Category;
        public bool ResetOnConvert;
    }

    private enum ObjectCategoryValue : uint
    {
        Techno = 0,
        Anim = 1,
        Bullet = 2,
        SuperWeapon = 3,
    }

    private static object? NamedArgumentValue(AttributeData? attr, string name)
    {
        if (attr == null) return null;
        foreach (var kv in attr.NamedArguments)
            if (kv.Key == name)
                return kv.Value.Value;
        return null;
    }

    private static bool NamedBool(AttributeData? attr, string name, bool fallback)
    {
        var value = NamedArgumentValue(attr, name);
        return value is bool flag ? flag : fallback;
    }

    private static int NamedConvertedInt(AttributeData? attr, string name, int fallback)
    {
        var value = NamedArgumentValue(attr, name);
        if (value == null) return fallback;
        try
        {
            return Convert.ToInt32(value);
        }
        catch (Exception)
        {
            return fallback;
        }
    }

    private static void CollectObjectExtensions(INamespaceSymbol ns, INamedTypeSymbol attr, List<INamedTypeSymbol> result)
    {
        foreach (var type in ns.GetTypeMembers())
        {
            if (type.TypeKind == TypeKind.Class && HasAttribute(type, attr))
                result.Add(type);
        }
        foreach (var nested in ns.GetNamespaceMembers())
            CollectObjectExtensions(nested, attr, result);
    }

    /// <summary>
    /// Validates an [OreoObjectExtension] class and returns a human-readable
    /// reason when it cannot be generated; null when valid.
    /// </summary>
    private static string? ValidateObjectExtensionShape(INamedTypeSymbol type, INamedTypeSymbol baseSym)
    {
        if (type.ContainingType != null)
            return "nested classes are not supported; declare it as a top-level class";
        if (type.IsAbstract)
            return "the class must be concrete (not abstract)";
        if (type.TypeParameters.Length != 0)
            return "generic classes are not supported";
        if (type.IsStatic)
            return "the class must not be static";
        // Referenced (metadata) assemblies have no syntax references; their
        // partial/base shape was already validated when they were compiled.
        if (type.DeclaringSyntaxReferences.Length > 0)
        {
            var isPartial = type.DeclaringSyntaxReferences.Any(reference =>
                reference.GetSyntax() is TypeDeclarationSyntax declaration
                && declaration.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.PartialKeyword)));
            if (!isPartial)
                return "the class must be declared partial so the generator can add its base class and field serialization";
        }
        var baseType = type.BaseType;
        if (baseType != null && baseType.SpecialType != SpecialType.System_Object
            && !SymbolEqualityComparer.Default.Equals(baseType, baseSym)
            && !DerivesFrom(type, baseSym))
            return "the only permitted base class is OreoObjectExtension (omit the base list and let the generator supply it)";
        var hasPublicParameterlessConstructor = type.InstanceConstructors.Any(constructor =>
            constructor.Parameters.Length == 0 && constructor.DeclaredAccessibility == Accessibility.Public);
        if (!hasPublicParameterlessConstructor)
            return "the class needs a public parameterless constructor (the implicit one is fine)";
        return null;
    }

    private static void EmitObjectExtensionAccessor(StringBuilder sb, INamedTypeSymbol type, INamedTypeSymbol attr,
        INamedTypeSymbol saveAttr, INamedTypeSymbol baseSym, SourceProductionContext context)
    {
        var invalid = ValidateObjectExtensionShape(type, baseSym);
        if (invalid != null)
        {
            context.ReportDiagnostic(Diagnostic.Create(ObjectExtensionInvalidShape,
                type.Locations.FirstOrDefault(), type.Name, invalid));
            return;
        }
        var baseType = type.BaseType;
        var addBase = baseType == null || baseType.SpecialType == SpecialType.System_Object;
        var ns = NamespaceOf(type);
        var fields = type.GetMembers().OfType<IFieldSymbol>()
            .Where(f => !f.IsStatic && f.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, saveAttr)))
            .ToList();
        var writers = new List<string>();
        var readers = new List<string>();
        foreach (var field in fields)
        {
            if (!TryWriteType(field.Type, "writer", "this." + field.Name, out var writeLine)
                || !TryReadType(field.Type, "reader", out var readExpr))
            {
                context.ReportDiagnostic(Diagnostic.Create(ObjectExtensionUnsupportedField,
                    field.Locations.FirstOrDefault(), type.Name, field.Name, field.Type.ToDisplayString()));
                continue;
            }
            writers.Add(writeLine);
            readers.Add("this." + field.Name + " = " + readExpr + ";");
        }
        sb.AppendLine();
        if (ns.Length > 0)
        {
            sb.AppendLine("namespace " + ns);
            sb.AppendLine("{");
        }
        var bases = new List<string>();
        if (addBase)
            bases.Add("global::Oreo.Extensions.OreoObjectExtension");
        bases.Add("global::Oreo.Extensions.IOreoObjectExtensionState");
        sb.AppendLine("partial class " + type.Name + " : " + string.Join(", ", bases));
        sb.AppendLine("{");
        sb.AppendLine("    void global::Oreo.Extensions.IOreoObjectExtensionState.WriteFields(BinaryWriter writer)");
        sb.AppendLine("    {");
        foreach (var line in writers)
            sb.AppendLine("        " + line);
        sb.AppendLine("    }");
        sb.AppendLine("    void global::Oreo.Extensions.IOreoObjectExtensionState.ReadFields(BinaryReader reader)");
        sb.AppendLine("    {");
        foreach (var line in readers)
            sb.AppendLine("        " + line);
        sb.AppendLine("    }");
        sb.AppendLine("}");
        if (ns.Length > 0)
            sb.AppendLine("}");
    }

    /// <summary>
    /// Collects and validates every [OreoObjectExtension] type visible to the
    /// pack runtime (source assembly first, then referenced assemblies), in
    /// deterministic TypeId ordinal order. Diagnostics are emitted only for
    /// the compilation currently being generated.
    /// </summary>
    private static List<ObjectExtensionSpec> CollectObjectExtensionSpecs(
        List<IAssemblySymbol> assemblies, INamedTypeSymbol attr, INamedTypeSymbol baseSym,
        INamedTypeSymbol saveAttr, Compilation compilation, SourceProductionContext context)
    {
        var specs = new List<ObjectExtensionSpec>();
        var seenTypes = new HashSet<string>(StringComparer.Ordinal);
        var seenIds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var asm in assemblies)
        {
            var isSourceAssembly = SymbolEqualityComparer.Default.Equals(asm, compilation.Assembly);
            var list = new List<INamedTypeSymbol>();
            CollectObjectExtensions(asm.GlobalNamespace, attr, list);
            foreach (var type in list)
            {
                var fullType = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                if (!seenTypes.Add(fullType))
                    continue;
                var invalid = ValidateObjectExtensionShape(type, baseSym);
                if (invalid != null)
                {
                    // Source classes were already diagnosed by the accessor pass.
                    continue;
                }
                var attribute = GetAttribute(type, attr);
                var typeId = NamedString(attribute, "Id", "");
                if (string.IsNullOrWhiteSpace(typeId))
                    typeId = type.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
                typeId = typeId.Trim();
                if (seenIds.TryGetValue(typeId, out var prior))
                {
                    if (isSourceAssembly)
                    {
                        context.ReportDiagnostic(Diagnostic.Create(ObjectExtensionDuplicateId,
                            type.Locations.FirstOrDefault(), typeId, prior, fullType));
                    }
                    continue;
                }
                seenIds[typeId] = fullType;
                var categoryValue = NamedConvertedInt(attribute, "Owner", (int)ObjectCategoryValue.Techno);
                if (categoryValue < 0 || categoryValue > 2)
                {
                    if (isSourceAssembly)
                    {
                        context.ReportDiagnostic(Diagnostic.Create(ObjectExtensionInvalidShape,
                            type.Locations.FirstOrDefault(), type.Name, "Owner must be ObjectCategory.Techno, Anim or Bullet"));
                    }
                    continue;
                }
                if (isSourceAssembly)
                {
                    // Field support is also enforced by the accessor pass; this
                    // keeps referenced metadata assemblies from silently
                    // registering an extension with an unsupported field type.
                    var unsupported = type.GetMembers().OfType<IFieldSymbol>()
                        .Where(f => !f.IsStatic && f.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, saveAttr)))
                        .Any(f => !TryWriteType(f.Type, "writer", "", out _) || !TryReadType(f.Type, "reader", out _));
                    if (unsupported)
                        continue;
                }
                specs.Add(new ObjectExtensionSpec
                {
                    Type = type,
                    FullType = fullType,
                    TypeId = typeId,
                    Version = NamedString(attribute, "Version", "1.0.0"),
                    Schema = NamedInt(attribute, "Schema", 1),
                    Category = (ObjectCategoryValue)(uint)categoryValue,
                    ResetOnConvert = NamedBool(attribute, "ResetOnConvert", false),
                });
            }
        }
        specs.Sort((left, right) => string.CompareOrdinal(left.TypeId, right.TypeId));
        return specs;
    }
}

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
        "Object extension '{0}' [SaveField] '{1}' has unsupported type '{2}'; supported types are bool/byte/sbyte/short/ushort/int/uint/long/ulong/float/double/string, OreoRandom, enums (including [Flags]), nullable primitives/enums/OreoRandom, and one-dimensional arrays or List<T> of scalars/enums/OreoRandom/string. Nested collections, multidimensional/jagged arrays, dictionaries, nullable collections and custom structs are not supported.",
        "Oreo.Extensions",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor ObjectExtensionInvalidFieldDeclaration = new(
        "OREO011",
        "Invalid [SaveField] declaration on object extension",
        "Object extension '{0}' [SaveField] '{1}' cannot be serialized: {2}",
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
        var writeLines = new List<string>();
        var readLines = new List<string>();
        foreach (var field in fields)
        {
            if (field.IsReadOnly || field.IsConst)
            {
                context.ReportDiagnostic(Diagnostic.Create(ObjectExtensionInvalidFieldDeclaration,
                    field.Locations.FirstOrDefault(), type.Name, field.Name,
                    "readonly/const fields cannot be restored by the generated ReadFields; remove readonly/const or drop [SaveField]"));
                continue;
            }
            if (!TryEmitObjectSaveField(field, out var fieldWrite, out var fieldRead))
            {
                context.ReportDiagnostic(Diagnostic.Create(ObjectExtensionUnsupportedField,
                    field.Locations.FirstOrDefault(), type.Name, field.Name, field.Type.ToDisplayString()));
                continue;
            }
            writeLines.AddRange(fieldWrite);
            readLines.AddRange(fieldRead);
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
        foreach (var line in writeLines)
            sb.AppendLine(line);
        sb.AppendLine("    }");
        sb.AppendLine("    void global::Oreo.Extensions.IOreoObjectExtensionState.ReadFields(BinaryReader reader)");
        sb.AppendLine("    {");
        foreach (var line in readLines)
            sb.AppendLine(line);
        sb.AppendLine("    }");
        sb.AppendLine("}");
        if (ns.Length > 0)
            sb.AppendLine("}");
    }

    // ------------------------------------------------------------------
    // Round 62: [SaveField] codec for [OreoObjectExtension] classes.
    //
    // Old field shapes emit byte-for-byte the same BinaryWriter/BinaryReader
    // calls as before (writer.Write(this.X) / this.X = reader.ReadX()), so
    // existing scalar/string/OreoRandom state and the OEXT trailer version are
    // unchanged. New shapes are emitted inline on top of the same little-endian
    // BinaryWriter primitives plus the bounded helpers in
    // OreoObjectFieldCodec:
    //   * enums/[Flags]: underlying integral value at its natural width;
    //   * Nullable<T> of a primitive/enum/OreoRandom: presence byte + value;
    //   * T[] / List<T> of primitive/enum/OreoRandom/string: int32 count
    //     (-1 = null) + elements in index order; string elements use the
    //     bounded 7-bit-prefixed strict UTF-8 helper.
    // Unsupported shapes (nested collections, multidimensional/jagged arrays,
    // dictionaries, nullable collections, custom structs other than
    // OreoRandom) fail at generation time with OREO006; oversized collections
    // fail closed on save and malformed/truncated input fails closed on load.
    // ------------------------------------------------------------------
    private const string FieldIndent1 = "        ";
    private const string FieldIndent2 = FieldIndent1 + "    ";
    private const string FieldIndent3 = FieldIndent2 + "    ";
    private const string FieldIndent4 = FieldIndent3 + "    ";

    private enum SaveValueKind
    {
        Scalar,
        Enum,
        Random,
        String,
    }

    private sealed class SaveValueCodec
    {
        public SaveValueKind Kind;
        public string WriteType = "";
        public string ReadMethod = "";
        public string CastType = "";
    }

    /// <summary>
    /// Classifies a single non-nullable value shape that can be written/read
    /// as one expression: primitives, enums, OreoRandom and string.
    /// </summary>
    private static bool TryGetSaveValueCodec(ITypeSymbol type, out SaveValueCodec codec)
    {
        codec = null!;
        if (type.TypeKind == TypeKind.Enum && type is INamedTypeSymbol enumType)
        {
            var underlying = enumType.EnumUnderlyingType;
            if (underlying == null)
                return false;
            string? keyword;
            string? readMethod;
            switch (underlying.SpecialType)
            {
                case SpecialType.System_Byte: keyword = "byte"; readMethod = "ReadByte"; break;
                case SpecialType.System_SByte: keyword = "sbyte"; readMethod = "ReadSByte"; break;
                case SpecialType.System_Int16: keyword = "short"; readMethod = "ReadInt16"; break;
                case SpecialType.System_UInt16: keyword = "ushort"; readMethod = "ReadUInt16"; break;
                case SpecialType.System_Int32: keyword = "int"; readMethod = "ReadInt32"; break;
                case SpecialType.System_UInt32: keyword = "uint"; readMethod = "ReadUInt32"; break;
                case SpecialType.System_Int64: keyword = "long"; readMethod = "ReadInt64"; break;
                case SpecialType.System_UInt64: keyword = "ulong"; readMethod = "ReadUInt64"; break;
                default: return false;
            }
            codec = new SaveValueCodec
            {
                Kind = SaveValueKind.Enum,
                WriteType = keyword,
                ReadMethod = readMethod,
                CastType = enumType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            };
            return true;
        }
        if (type.ToDisplayString() == "Oreo.Extensions.OreoRandom")
        {
            codec = new SaveValueCodec
            {
                Kind = SaveValueKind.Random,
                WriteType = "ulong",
                ReadMethod = "ReadUInt64",
            };
            return true;
        }
        string? scalarRead;
        switch (type.SpecialType)
        {
            case SpecialType.System_Boolean: scalarRead = "ReadBoolean"; break;
            case SpecialType.System_Byte: scalarRead = "ReadByte"; break;
            case SpecialType.System_SByte: scalarRead = "ReadSByte"; break;
            case SpecialType.System_Int16: scalarRead = "ReadInt16"; break;
            case SpecialType.System_UInt16: scalarRead = "ReadUInt16"; break;
            case SpecialType.System_Int32: scalarRead = "ReadInt32"; break;
            case SpecialType.System_UInt32: scalarRead = "ReadUInt32"; break;
            case SpecialType.System_Int64: scalarRead = "ReadInt64"; break;
            case SpecialType.System_UInt64: scalarRead = "ReadUInt64"; break;
            case SpecialType.System_Single: scalarRead = "ReadSingle"; break;
            case SpecialType.System_Double: scalarRead = "ReadDouble"; break;
            case SpecialType.System_String:
                codec = new SaveValueCodec { Kind = SaveValueKind.String, WriteType = "string", ReadMethod = "ReadString" };
                return true;
            default: scalarRead = null; break;
        }
        if (scalarRead == null)
            return false;
        codec = new SaveValueCodec { Kind = SaveValueKind.Scalar, WriteType = type.ToDisplayString(), ReadMethod = scalarRead };
        return true;
    }

    /// <summary>Builds a "writer.Write(expr);" line for one value shape.</summary>
    private static string SaveValueWriteLine(SaveValueCodec codec, string expr, string indent)
    {
        switch (codec.Kind)
        {
            case SaveValueKind.Random:
                return indent + "writer.Write(" + expr + ".State);";
            case SaveValueKind.Enum:
                return indent + "writer.Write((" + codec.WriteType + ")" + expr + ");";
            default:
                return indent + "writer.Write(" + expr + ");";
        }
    }

    /// <summary>Builds an expression that reads one value shape from <paramref name="reader"/>.</summary>
    private static string SaveValueReadExpression(SaveValueCodec codec, string reader)
    {
        switch (codec.Kind)
        {
            case SaveValueKind.Random:
                return "new global::Oreo.Extensions.OreoRandom(" + reader + ".ReadUInt64())";
            case SaveValueKind.Enum:
                return "(" + codec.CastType + ")" + reader + "." + codec.ReadMethod + "()";
            default:
                return reader + "." + codec.ReadMethod + "()";
        }
    }

    private static string SaveCollectionElementWrite(SaveValueCodec codec, string expr, string fieldName, string indent)
    {
        if (codec.Kind == SaveValueKind.String)
        {
            return indent + "global::Oreo.Extensions.OreoObjectFieldCodec.WriteCollectionString(writer, " + expr
                + ", \"" + fieldName + "\", __i);";
        }
        return SaveValueWriteLine(codec, expr, indent);
    }

    private static string SaveCollectionElementRead(SaveValueCodec codec, string fieldName)
    {
        if (codec.Kind == SaveValueKind.String)
            return "global::Oreo.Extensions.OreoObjectFieldCodec.ReadCollectionString(reader, \"" + fieldName + "\", __i)";
        return SaveValueReadExpression(codec, "reader");
    }

    /// <summary>
    /// Emits the full WriteFields/ReadFields statement lines (already indented
    /// for the generated method body) for one [SaveField] member. Returns
    /// false for unsupported shapes so the caller reports OREO006.
    /// </summary>
    private static bool TryEmitObjectSaveField(IFieldSymbol field, out List<string> writeLines, out List<string> readLines)
    {
        writeLines = new List<string>();
        readLines = new List<string>();
        var type = field.Type;
        var target = "this." + field.Name;
        var name = field.Name;

        // Nullable<T> of a primitive, enum or OreoRandom: presence byte + value.
        if (type is INamedTypeSymbol nullable && nullable.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            var inner = nullable.TypeArguments[0];
            if (!inner.IsValueType || inner.TypeKind == TypeKind.Enum && inner.SpecialType != SpecialType.None)
                return false;
            if (!TryGetSaveValueCodec(inner, out var innerCodec) || innerCodec.Kind == SaveValueKind.String)
                return false;
            writeLines.Add(FieldIndent1 + "{");
            writeLines.Add(FieldIndent2 + "var __nullable = " + target + ";");
            writeLines.Add(FieldIndent2 + "writer.Write(__nullable.HasValue ? (byte)1 : (byte)0);");
            writeLines.Add(FieldIndent2 + "if (__nullable.HasValue)");
            writeLines.Add(SaveValueWriteLine(innerCodec, "__nullable.Value", FieldIndent3));
            writeLines.Add(FieldIndent1 + "}");
            readLines.Add(FieldIndent1 + "{");
            readLines.Add(FieldIndent2 + "var __present = global::Oreo.Extensions.OreoObjectFieldCodec.ReadPresence(reader, \"" + name + "\");");
            readLines.Add(FieldIndent2 + "if (__present)");
            readLines.Add(FieldIndent3 + target + " = " + SaveValueReadExpression(innerCodec, "reader") + ";");
            readLines.Add(FieldIndent2 + "else");
            readLines.Add(FieldIndent3 + target + " = null;");
            readLines.Add(FieldIndent1 + "}");
            return true;
        }

        // One-dimensional array or List<T> of primitives, enums, OreoRandom or string.
        ITypeSymbol? elementType = null;
        var isList = false;
        if (type is IArrayTypeSymbol arrayType)
        {
            if (arrayType.Rank != 1)
                return false;
            elementType = arrayType.ElementType;
        }
        else if (type is INamedTypeSymbol named && named.IsGenericType && named.TypeArguments.Length == 1
            && named.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.List<T>")
        {
            isList = true;
            elementType = named.TypeArguments[0];
        }
        if (elementType != null)
        {
            if (!elementType.IsValueType && elementType.SpecialType != SpecialType.System_String)
                return false;
            if (!TryGetSaveValueCodec(elementType, out var elementCodec))
                return false;
            var countMember = isList ? "Count" : "Length";
            var elementTypeName = elementType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            writeLines.Add(FieldIndent1 + "{");
            writeLines.Add(FieldIndent2 + "var __collection = " + target + ";");
            writeLines.Add(FieldIndent2 + "global::Oreo.Extensions.OreoObjectFieldCodec.WriteCollectionCount(writer, __collection == null ? -1 : __collection." + countMember + ", \"" + name + "\");");
            writeLines.Add(FieldIndent2 + "if (__collection != null)");
            writeLines.Add(FieldIndent2 + "{");
            writeLines.Add(FieldIndent3 + "for (int __i = 0; __i < __collection." + countMember + "; __i++)");
            writeLines.Add(SaveCollectionElementWrite(elementCodec, "__collection[__i]", name, FieldIndent4));
            writeLines.Add(FieldIndent2 + "}");
            writeLines.Add(FieldIndent1 + "}");
            readLines.Add(FieldIndent1 + "{");
            readLines.Add(FieldIndent2 + "var __count = global::Oreo.Extensions.OreoObjectFieldCodec.ReadCollectionCount(reader, \"" + name + "\");");
            readLines.Add(FieldIndent2 + "if (__count < 0)");
            readLines.Add(FieldIndent3 + target + " = null!;");
            readLines.Add(FieldIndent2 + "else");
            readLines.Add(FieldIndent2 + "{");
            readLines.Add(FieldIndent3 + "var __values = new " + elementTypeName + "[__count];");
            readLines.Add(FieldIndent3 + "for (int __i = 0; __i < __count; __i++)");
            readLines.Add(FieldIndent4 + "__values[__i] = " + SaveCollectionElementRead(elementCodec, name) + ";");
            if (isList)
                readLines.Add(FieldIndent3 + target + " = new global::System.Collections.Generic.List<" + elementTypeName + ">(__values);");
            else
                readLines.Add(FieldIndent3 + target + " = __values;");
            readLines.Add(FieldIndent2 + "}");
            readLines.Add(FieldIndent1 + "}");
            return true;
        }

        // Single scalar/string/enum/OreoRandom value: identical statements to
        // the Round 55 generator for the old shapes.
        if (!TryGetSaveValueCodec(type, out var codec))
            return false;
        writeLines.Add(SaveValueWriteLine(codec, target, FieldIndent1));
        readLines.Add(FieldIndent1 + target + " = " + SaveValueReadExpression(codec, "reader") + ";");
        return true;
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
                        .Any(f => f.IsReadOnly || f.IsConst || !TryEmitObjectSaveField(f, out _, out _));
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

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
        "Object extension '{0}' [SaveField] '{1}' has unsupported type '{2}'; supported types are bool/byte/sbyte/short/ushort/int/uint/long/ulong/float/double/string, OreoRandom, enums (including [Flags]), nullable primitives/enums/OreoRandom, one-dimensional arrays or List<T> of scalars/enums/OreoRandom/string, Dictionary<string,T>/Dictionary<int,T> of those values, and custom structs whose public mutable instance fields use supported shapes. Nested collections, multidimensional/jagged arrays, nullable collections/dictionaries/custom structs, collections/dictionaries of structs, generic/ref-like structs and BCL structs (e.g. DateTime/Guid/decimal) are not supported.",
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

    // Round 64: precise diagnostics for the two new structured shapes. Both
    // are generation-time errors (the class is also left out of the pack
    // registration, exactly like OREO006), so nothing is silently skipped or
    // partially serialized at runtime.
    private static readonly DiagnosticDescriptor ObjectExtensionUnsupportedStruct = new(
        "OREO012",
        "Unsupported custom struct in [SaveField]",
        "Object extension '{0}' [SaveField] '{1}' uses struct '{2}' which cannot be flattened: {3}. Only non-generic, non-ref-like, non-BCL structs with public mutable instance fields of supported [SaveField] shapes are supported; see OREO006 for the full list.",
        "Oreo.Extensions",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor ObjectExtensionUnsupportedDictionary = new(
        "OREO013",
        "Unsupported dictionary in [SaveField]",
        "Object extension '{0}' [SaveField] '{1}' uses dictionary '{2}' which is not supported: {3}. Only Dictionary<string,T> and Dictionary<int,T> with T a supported scalar/enum/OreoRandom/string value are supported.",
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
            if (!TryEmitObjectSaveField(field, out var fieldWrite, out var fieldRead, out var fieldError))
            {
                ReportObjectFieldError(context, type.Name, field, fieldError);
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
    // [SaveField] codec for [OreoObjectExtension] classes.
    //
    // Round 55 shapes emit byte-for-byte the same BinaryWriter/BinaryReader
    // statements as before. Round 62 added, inline on top of the same
    // little-endian BinaryWriter primitives plus bounded helpers in
    // OreoObjectFieldCodec:
    //   * enums/[Flags]: underlying integral value at its natural width;
    //   * Nullable<T> of a primitive/enum/OreoRandom: presence byte + value;
    //   * T[] / List<T> of primitive/enum/OreoRandom/string: int32 count
    //     (-1 = null) + elements in index order; string elements use the
    //     bounded 7-bit-prefixed strict UTF-8 helper.
    // Round 64 adds (the text emitted for every R62 shape at top level is
    // unchanged, so existing generated accessors stay byte-identical):
    //   * Dictionary<string,T> / Dictionary<int,T> where T is a supported
    //     single value (primitive/enum/OreoRandom/string): int32 entry count
    //     (-1 = null) + key/value pairs sorted by key (StringComparer.Ordinal
    //     for string keys, numeric order for int keys). Decode requires
    //     strictly increasing keys and rejects duplicates/unsorted input.
    //   * Custom structs (non-enum, non-generic, non-ref-like, non-corelib)
    //     used directly as a field or nested in another flattened struct:
    //     fields are flattened in declaration order with no per-struct
    //     envelope; every public mutable instance field is emitted with the
    //     same rules as a top-level field, recursively.
    // Unsupported shapes (nested collections/arrays/dictionaries, nullable
    // collections/dictionaries/structs, collections/dictionaries of structs,
    // malformed structs, BCL structs, unsupported dictionary keys/values)
    // fail at generation time with OREO006/OREO012/OREO013; oversized
    // collections/dictionaries/strings fail closed on save and
    // malformed/truncated/unsorted input fails closed on load.
    // ------------------------------------------------------------------
    private const string FieldIndent1 = "        ";
    private const string FieldIndent2 = FieldIndent1 + "    ";
    private const string FieldIndent3 = FieldIndent2 + "    ";
    private const string FieldIndent4 = FieldIndent3 + "    ";

    // Must stay in sync with OreoObjectFieldCodec.MaxStructNestingDepth; the
    // analyzer project does not reference the SDK assembly.
    private const int MaxFlattenedStructDepth = 16;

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
    /// Why a [SaveField] could not be emitted. Empty <see cref="Kind"/> is a
    /// plain unsupported type (OREO006); "struct" maps to OREO012 and
    /// "dictionary" to OREO013 so authors get the precise offending type and
    /// reason.
    /// </summary>
    private sealed class FieldEmitError
    {
        public string Kind = "";
        public string TypeName = "";
        public string Reason = "";

        public static FieldEmitError Unsupported() => new FieldEmitError();

        public static FieldEmitError Struct(string typeName, string reason) =>
            new FieldEmitError { Kind = "struct", TypeName = typeName, Reason = reason };

        public static FieldEmitError Dictionary(string typeName, string reason) =>
            new FieldEmitError { Kind = "dictionary", TypeName = typeName, Reason = reason };
    }

    private static void ReportObjectFieldError(SourceProductionContext context, string extensionName, IFieldSymbol field, FieldEmitError? error)
    {
        var location = field.Locations.FirstOrDefault();
        if (error != null && error.Kind == "struct")
        {
            context.ReportDiagnostic(Diagnostic.Create(ObjectExtensionUnsupportedStruct, location,
                extensionName, field.Name, error.TypeName, error.Reason));
        }
        else if (error != null && error.Kind == "dictionary")
        {
            context.ReportDiagnostic(Diagnostic.Create(ObjectExtensionUnsupportedDictionary, location,
                extensionName, field.Name, error.TypeName, error.Reason));
        }
        else
        {
            context.ReportDiagnostic(Diagnostic.Create(ObjectExtensionUnsupportedField, location,
                extensionName, field.Name, field.Type.ToDisplayString()));
        }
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

    private static bool IsDictionaryType(ITypeSymbol type) =>
        type is INamedTypeSymbol named && named.IsGenericType && named.TypeArguments.Length == 2
        && named.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.Dictionary<TKey, TValue>";

    /// <summary>
    /// True for a struct the Round 64 generator attempts to flatten: any
    /// non-enum, non-primitive struct that is not OreoRandom and does not come
    /// from the core library. BCL structs (DateTime, Guid, decimal, TimeSpan,
    /// ValueTuple, ...) therefore keep reporting OREO006 as before. Shape
    /// problems (private/readonly fields, generics, ref-like, cycles, depth)
    /// are diagnosed as OREO012 while emitting.
    /// </summary>
    private static bool IsFlattenableStructType(ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol named)
            return false;
        if (named.TypeKind != TypeKind.Struct || named.SpecialType != SpecialType.None)
            return false;
        if (named.ToDisplayString() == "Oreo.Extensions.OreoRandom")
            return false;
        var assembly = named.ContainingAssembly;
        if (assembly == null)
            return false;
        var systemObject = assembly.GetTypeByMetadataName("System.Object");
        return systemObject == null;
    }

    /// <summary>
    /// Classifies a type that is not accepted as a direct scalar value in a
    /// composite position (collection element, dictionary value). Dictionaries
    /// and structs get their specific diagnostics; everything else stays
    /// OREO006.
    /// </summary>
    private static FieldEmitError ClassifyUnsupportedComposite(ITypeSymbol type, string rolePlural)
    {
        if (IsDictionaryType(type))
        {
            return FieldEmitError.Dictionary(type.ToDisplayString(),
                "dictionaries are not supported as " + rolePlural + "; only as direct [SaveField] values or fields of a flattened struct");
        }
        if (IsFlattenableStructType(type))
        {
            return FieldEmitError.Struct(type.ToDisplayString(),
                "structs are not supported as " + rolePlural + "; only scalar/enum/OreoRandom/string values are supported");
        }
        return FieldEmitError.Unsupported();
    }

    /// <summary>
    /// Emits the full WriteFields/ReadFields statement lines for one
    /// [SaveField] member. Returns false with a diagnostic classification in
    /// <paramref name="error"/> for unsupported shapes; no lines are used by
    /// the caller in that case.
    /// </summary>
    private static bool TryEmitObjectSaveField(IFieldSymbol field, out List<string> writeLines, out List<string> readLines, out FieldEmitError? error)
    {
        writeLines = new List<string>();
        readLines = new List<string>();
        return TryEmitTypedValue(field.Type, "this." + field.Name, field.Name, FieldIndent1, 0, writeLines, readLines, out error);
    }

    /// <summary>Orders flattened struct fields deterministically: source declaration order (file path ordinal, then span start) or metadata order.</summary>
    private static List<IFieldSymbol> OrderFlattenedStructFields(List<IFieldSymbol> fields)
    {
        if (fields.Count <= 1)
            return fields;
        var locations = new Location?[fields.Count];
        for (var i = 0; i < fields.Count; i++)
        {
            locations[i] = fields[i].Locations.FirstOrDefault(location => location.IsInSource);
            if (locations[i] == null)
                return fields;
        }
        var order = new List<(int Index, string File, int Start)>(fields.Count);
        for (var i = 0; i < fields.Count; i++)
        {
            var location = locations[i]!;
            order.Add((i, location.SourceTree?.FilePath ?? "", location.SourceSpan.Start));
        }
        order.Sort((left, right) =>
        {
            var byFile = string.CompareOrdinal(left.File, right.File);
            if (byFile != 0) return byFile;
            var byStart = left.Start.CompareTo(right.Start);
            return byStart != 0 ? byStart : left.Index.CompareTo(right.Index);
        });
        var result = new List<IFieldSymbol>(fields.Count);
        foreach (var item in order)
            result.Add(fields[item.Index]);
        return result;
    }

    /// <summary>
    /// Flattens one custom struct field in declaration order without any
    /// envelope. Each child is emitted at the same indentation as the struct
    /// field itself; nullable/collection/dictionary children open their own
    /// brace scope, so their fixed local names never collide across siblings.
    /// </summary>
    private static bool TryEmitFlattenedStruct(INamedTypeSymbol structType, string target, string path, string indent, int structDepth,
        List<string> writeLines, List<string> readLines, out FieldEmitError? error)
    {
        error = null;
        var display = structType.ToDisplayString();
        if (structType.IsRefLikeType)
        {
            error = FieldEmitError.Struct(display, "ref-like (ref struct) types cannot be saved fields");
            return false;
        }
        if (structType.IsGenericType)
        {
            error = FieldEmitError.Struct(display, "generic structs are not supported; declare a non-generic struct");
            return false;
        }
        if (structDepth + 1 > MaxFlattenedStructDepth)
        {
            error = FieldEmitError.Struct(display, "struct nesting exceeds the supported limit of " + MaxFlattenedStructDepth + " levels");
            return false;
        }
        var instanceFields = new List<IFieldSymbol>();
        foreach (var member in structType.GetMembers())
        {
            if (member is IFieldSymbol candidate && !candidate.IsStatic && !candidate.IsConst)
                instanceFields.Add(candidate);
        }
        foreach (var member in instanceFields)
        {
            if (member.IsImplicitlyDeclared)
            {
                error = FieldEmitError.Struct(display, "contains compiler-generated field '" + member.Name
                    + "' (auto-properties, events and other synthesized fields are not flattened; declare public fields)");
                return false;
            }
            if (member.DeclaredAccessibility != Accessibility.Public)
            {
                error = FieldEmitError.Struct(display, "field '" + member.Name
                    + "' is not public; only public mutable instance fields can be flattened");
                return false;
            }
            if (member.IsReadOnly)
            {
                error = FieldEmitError.Struct(display, "field '" + member.Name
                    + "' is readonly; only mutable public instance fields can be flattened");
                return false;
            }
            if (member.IsFixedSizeBuffer || member.RefKind != RefKind.None)
            {
                error = FieldEmitError.Struct(display, "field '" + member.Name
                    + "' is a fixed-size buffer or ref field, which is not supported");
                return false;
            }
        }
        if (instanceFields.Count == 0)
        {
            error = FieldEmitError.Struct(display, "it has no public mutable instance fields to flatten");
            return false;
        }
        var ordered = OrderFlattenedStructFields(instanceFields);
        foreach (var member in ordered)
        {
            var childTarget = target + "." + member.Name;
            var childPath = path + "." + member.Name;
            if (!TryEmitTypedValue(member.Type, childTarget, childPath, indent, structDepth + 1, writeLines, readLines, out var childError))
            {
                string reason;
                if (childError == null || (childError.Kind != "struct" && childError.Kind != "dictionary"))
                {
                    reason = "field '" + member.Name + "' has unsupported type '" + member.Type.ToDisplayString() + "'";
                }
                else
                {
                    reason = "field '" + member.Name + "' uses " + childError.Kind + " '" + childError.TypeName + "': " + childError.Reason;
                }
                error = FieldEmitError.Struct(display, reason);
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Emits one value shape at <paramref name="target"/> / <paramref name="path"/>
    /// using <paramref name="indent"/> as the base indentation. Handles
    /// nullable values, one-dimensional arrays/List&lt;T&gt;, dictionaries,
    /// flattened custom structs and single scalar/string/enum/OreoRandom
    /// values.
    /// </summary>
    private static bool TryEmitTypedValue(ITypeSymbol type, string target, string path, string indent, int structDepth,
        List<string> writeLines, List<string> readLines, out FieldEmitError? error)
    {
        error = null;
        var i1 = indent + "    ";
        var i2 = i1 + "    ";
        var i3 = i2 + "    ";
        var i4 = i3 + "    ";

        // Nullable<T> of a primitive, enum or OreoRandom: presence byte + value.
        if (type is INamedTypeSymbol nullable && nullable.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            var inner = nullable.TypeArguments[0];
            if (!inner.IsValueType || inner.TypeKind == TypeKind.Enum && inner.SpecialType != SpecialType.None)
            {
                error = FieldEmitError.Unsupported();
                return false;
            }
            if (!TryGetSaveValueCodec(inner, out var innerCodec) || innerCodec.Kind == SaveValueKind.String)
            {
                if (IsFlattenableStructType(inner))
                {
                    error = FieldEmitError.Struct(inner.ToDisplayString(),
                        "nullable custom structs are not supported; flattening requires a non-nullable direct struct field");
                }
                else
                {
                    error = FieldEmitError.Unsupported();
                }
                return false;
            }
            writeLines.Add(indent + "{");
            writeLines.Add(i1 + "var __nullable = " + target + ";");
            writeLines.Add(i1 + "writer.Write(__nullable.HasValue ? (byte)1 : (byte)0);");
            writeLines.Add(i1 + "if (__nullable.HasValue)");
            writeLines.Add(SaveValueWriteLine(innerCodec, "__nullable.Value", i2));
            writeLines.Add(indent + "}");
            readLines.Add(indent + "{");
            readLines.Add(i1 + "var __present = global::Oreo.Extensions.OreoObjectFieldCodec.ReadPresence(reader, \"" + path + "\");");
            readLines.Add(i1 + "if (__present)");
            readLines.Add(i2 + target + " = " + SaveValueReadExpression(innerCodec, "reader") + ";");
            readLines.Add(i1 + "else");
            readLines.Add(i2 + target + " = null;");
            readLines.Add(indent + "}");
            return true;
        }

        // One-dimensional array or List<T> of primitives, enums, OreoRandom or string.
        ITypeSymbol? elementType = null;
        var isList = false;
        if (type is IArrayTypeSymbol arrayType)
        {
            if (arrayType.Rank != 1)
            {
                error = FieldEmitError.Unsupported();
                return false;
            }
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
            {
                error = ClassifyUnsupportedComposite(elementType, "collection elements");
                return false;
            }
            if (!TryGetSaveValueCodec(elementType, out var elementCodec))
            {
                error = ClassifyUnsupportedComposite(elementType, "collection elements");
                return false;
            }
            var countMember = isList ? "Count" : "Length";
            var elementTypeName = elementType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            writeLines.Add(indent + "{");
            writeLines.Add(i1 + "var __collection = " + target + ";");
            writeLines.Add(i1 + "global::Oreo.Extensions.OreoObjectFieldCodec.WriteCollectionCount(writer, __collection == null ? -1 : __collection." + countMember + ", \"" + path + "\");");
            writeLines.Add(i1 + "if (__collection != null)");
            writeLines.Add(i1 + "{");
            writeLines.Add(i2 + "for (int __i = 0; __i < __collection." + countMember + "; __i++)");
            writeLines.Add(SaveCollectionElementWrite(elementCodec, "__collection[__i]", path, i3));
            writeLines.Add(i1 + "}");
            writeLines.Add(indent + "}");
            readLines.Add(indent + "{");
            readLines.Add(i1 + "var __count = global::Oreo.Extensions.OreoObjectFieldCodec.ReadCollectionCount(reader, \"" + path + "\");");
            readLines.Add(i1 + "if (__count < 0)");
            readLines.Add(i2 + target + " = null!;");
            readLines.Add(i1 + "else");
            readLines.Add(i1 + "{");
            readLines.Add(i2 + "var __values = new " + elementTypeName + "[__count];");
            readLines.Add(i2 + "for (int __i = 0; __i < __count; __i++)");
            readLines.Add(i3 + "__values[__i] = " + SaveCollectionElementRead(elementCodec, path) + ";");
            if (isList)
                readLines.Add(i2 + target + " = new global::System.Collections.Generic.List<" + elementTypeName + ">(__values);");
            else
                readLines.Add(i2 + target + " = __values;");
            readLines.Add(i1 + "}");
            readLines.Add(indent + "}");
            return true;
        }

        // Round 64: Dictionary<string,T> / Dictionary<int,T>, sorted by key.
        if (IsDictionaryType(type) && type is INamedTypeSymbol dictionaryType)
        {
            var keyType = dictionaryType.TypeArguments[0];
            var valueType = dictionaryType.TypeArguments[1];
            var dictDisplay = type.ToDisplayString();
            var isStringKey = keyType.SpecialType == SpecialType.System_String;
            var isIntKey = keyType.SpecialType == SpecialType.System_Int32;
            if (!isStringKey && !isIntKey)
            {
                error = FieldEmitError.Dictionary(dictDisplay,
                    "key type '" + keyType.ToDisplayString() + "' is not supported; the key must be string or int");
                return false;
            }
            if (!TryGetSaveValueCodec(valueType, out var valueCodec))
            {
                var composite = ClassifyUnsupportedComposite(valueType, "dictionary values");
                var detail = composite.Kind == ""
                    ? "value type '" + valueType.ToDisplayString() + "' is not supported; values must be scalar/enum/OreoRandom/string"
                    : "value type '" + valueType.ToDisplayString() + "': " + composite.Reason;
                error = FieldEmitError.Dictionary(dictDisplay, detail);
                return false;
            }
            var keyKeyword = isStringKey ? "string" : "int";
            var valueTypeName = valueType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            var dictTypeName = "global::System.Collections.Generic.Dictionary<" + keyKeyword + ", " + valueTypeName + ">";

            writeLines.Add(indent + "{");
            writeLines.Add(i1 + "var __dict = " + target + ";");
            writeLines.Add(i1 + "global::Oreo.Extensions.OreoObjectFieldCodec.WriteCollectionCount(writer, __dict == null ? -1 : __dict.Count, \"" + path + "\");");
            writeLines.Add(i1 + "if (__dict != null)");
            writeLines.Add(i1 + "{");
            writeLines.Add(i2 + "var __keys = new " + keyKeyword + "[__dict.Count];");
            writeLines.Add(i2 + "var __keyIndex = 0;");
            writeLines.Add(i2 + "foreach (var __eachKey in __dict.Keys)");
            writeLines.Add(i3 + "__keys[__keyIndex++] = __eachKey;");
            if (isStringKey)
                writeLines.Add(i2 + "global::System.Array.Sort(__keys, global::System.StringComparer.Ordinal);");
            else
                writeLines.Add(i2 + "global::System.Array.Sort(__keys);");
            writeLines.Add(i2 + "for (int __i = 0; __i < __keys.Length; __i++)");
            writeLines.Add(i2 + "{");
            writeLines.Add(i3 + "var __key = __keys[__i];");
            if (isStringKey)
                writeLines.Add(i3 + "global::Oreo.Extensions.OreoObjectFieldCodec.WriteCollectionString(writer, __key, \"" + path + "\", __i);");
            else
                writeLines.Add(i3 + "writer.Write(__key);");
            if (valueCodec.Kind == SaveValueKind.String)
                writeLines.Add(i3 + "global::Oreo.Extensions.OreoObjectFieldCodec.WriteCollectionString(writer, __dict[__key], \"" + path + "\", __i);");
            else
                writeLines.Add(SaveValueWriteLine(valueCodec, "__dict[__key]", i3));
            writeLines.Add(i2 + "}");
            writeLines.Add(i1 + "}");
            writeLines.Add(indent + "}");

            readLines.Add(indent + "{");
            readLines.Add(i1 + "var __count = global::Oreo.Extensions.OreoObjectFieldCodec.ReadCollectionCount(reader, \"" + path + "\");");
            readLines.Add(i1 + "if (__count < 0)");
            readLines.Add(i2 + target + " = null!;");
            readLines.Add(i1 + "else");
            readLines.Add(i1 + "{");
            readLines.Add(i2 + "var __dict = new " + dictTypeName + "(__count);");
            readLines.Add(i2 + (isStringKey ? "string? __prevKey = null;" : "int? __prevKey = null;"));
            readLines.Add(i2 + "for (int __i = 0; __i < __count; __i++)");
            readLines.Add(i2 + "{");
            if (isStringKey)
                readLines.Add(i3 + "var __key = global::Oreo.Extensions.OreoObjectFieldCodec.ReadCollectionString(reader, \"" + path + "\", __i);");
            else
                readLines.Add(i3 + "var __key = reader.ReadInt32();");
            readLines.Add(i3 + "global::Oreo.Extensions.OreoObjectFieldCodec.ValidateDictionaryKeyOrder(\"" + path + "\", __i, __prevKey, __key);");
            if (valueCodec.Kind == SaveValueKind.String)
                readLines.Add(i3 + "var __value = global::Oreo.Extensions.OreoObjectFieldCodec.ReadCollectionString(reader, \"" + path + "\", __i);");
            else
                readLines.Add(i3 + "var __value = " + SaveValueReadExpression(valueCodec, "reader") + ";");
            readLines.Add(i3 + "__dict.Add(__key, __value);");
            readLines.Add(i3 + "__prevKey = __key;");
            readLines.Add(i2 + "}");
            readLines.Add(i2 + target + " = __dict;");
            readLines.Add(i1 + "}");
            readLines.Add(indent + "}");
            return true;
        }

        // Round 64: custom struct flattened in declaration order.
        if (IsFlattenableStructType(type) && type is INamedTypeSymbol structType)
            return TryEmitFlattenedStruct(structType, target, path, indent, structDepth, writeLines, readLines, out error);

        // Single scalar/string/enum/OreoRandom value: identical statements to
        // the Round 55 generator for the old shapes.
        if (!TryGetSaveValueCodec(type, out var codec))
        {
            error = FieldEmitError.Unsupported();
            return false;
        }
        writeLines.Add(SaveValueWriteLine(codec, target, indent));
        readLines.Add(indent + target + " = " + SaveValueReadExpression(codec, "reader") + ";");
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
                    .Any(f => f.IsReadOnly || f.IsConst || !TryEmitObjectSaveField(f, out _, out _, out _));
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

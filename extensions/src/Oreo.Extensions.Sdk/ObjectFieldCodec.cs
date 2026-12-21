using System;
using System.IO;
using System.Text;

namespace Oreo.Extensions;

/// <summary>
/// Round 62: wire helpers for the extended <c>[SaveField]</c> shapes supported
/// on <c>[OreoObjectExtension]</c> classes. The generator emits calls to these
/// helpers for nullable value types and for one-dimensional arrays /
/// <c>List&lt;T&gt;</c> collections; ordinary scalar, string, enum and
/// <c>OreoRandom</c> fields keep using <see cref="BinaryWriter"/> /
/// <see cref="BinaryReader"/> directly.
/// <para>
/// Encoding is deterministic and little-endian (the same fixed-width encoding
/// <see cref="BinaryWriter"/> uses for primitives). Existing scalar field
/// bytes are unchanged, so the OEXT trailer version/schema and the Round 55
/// baseline wire are unchanged for old field shapes.
/// </para>
/// <para>
/// Extended shapes:
/// <list type="bullet">
/// <item><description>Enum / <c>[Flags]</c> enum: the underlying integral value
/// at its natural width (byte/sbyte/short/ushort/int/uint/long/ulong). Any
/// underlying bit pattern is preserved on round-trip; no defined-member
/// validation is performed because flags combinations and forward-compatible
/// enum values are legal.</description></item>
/// <item><description>Nullable value type <c>T?</c>: one presence byte
/// (<c>0</c> = null, <c>1</c> = value; any other byte is malformed), followed
/// by the non-nullable value encoding when present.</description></item>
/// <item><description>Array <c>T[]</c> / <c>List&lt;T&gt;</c> of
/// scalars, enums, <c>OreoRandom</c> or strings: a 32-bit little-endian
/// element count (<c>-1</c> = null, <c>0</c> = empty), followed by each
/// element in index order. String elements are length-prefixed UTF-8 (same
/// 7-bit length convention as <see cref="BinaryWriter.Write(string)"/>), but
/// bounded and strictly validated; null string elements are rejected on
/// save.</description></item>
/// <item><description>Round 64: <c>Dictionary&lt;string, T&gt;</c> /
/// <c>Dictionary&lt;int, T&gt;</c> where <c>T</c> is a scalar, enum,
/// <c>OreoRandom</c> or string: the same 32-bit count (<c>-1</c> = null,
/// <c>0</c> = empty) followed by key/value pairs sorted by key. String keys
/// are ordinal-sorted and encoded with the bounded 7-bit-prefixed strict
/// UTF-8 convention; <c>int</c> keys are little-endian and numerically
/// sorted. Load requires strictly increasing keys, so duplicate, unsorted or
/// re-ordered entries are malformed.</description></item>
/// <item><description>Round 64: custom (non-enum, non-core-library) structs
/// used directly as a <c>[SaveField]</c> or as a field of another flattened
/// struct are flattened in declaration order with no envelope: each public
/// mutable instance field is written/read with the same shape rules as a
/// top-level field, recursively. Structs with non-public/readonly fields,
/// auto-properties, generics, ref-like layout or unsupported field types are
/// rejected by the generator. At most
/// <see cref="MaxStructNestingDepth"/> nested struct levels are allowed.</description></item>
/// </list>
/// </para>
/// <para>
/// Limits are fail-closed: a collection longer than
/// <see cref="MaxCollectionCount"/> or a string element longer than
/// <see cref="MaxStringBytes"/> throws <see cref="InvalidOperationException"/>
/// on save (nothing is truncated or written partially by this helper), and
/// malformed/truncated/oversized input throws <see cref="InvalidDataException"/>
/// on load. The generated state loader wraps field-read failures into
/// VersionMismatch and the host parses the whole OEXT section into staging
/// storage before committing, so a rejected load leaves live entries exactly
/// as they were.
/// </para>
/// </summary>
public static class OreoObjectFieldCodec
{
    /// <summary>Maximum number of elements accepted in one saved collection field.</summary>
    public const int MaxCollectionCount = 1_048_576;

    /// <summary>Maximum UTF-8 byte length accepted for one string element of a collection field.</summary>
    public const int MaxStringBytes = 1_048_576;

    /// <summary>
    /// Round 64: maximum number of nested custom struct levels flattened for
    /// one <c>[SaveField]</c> (a top-level struct field is level 1). Deeper
    /// declarations are rejected by the generator. The runtime codec itself
    /// needs no depth state: generated accessors emit straight-line field
    /// code and the bound keeps generated code size predictable.
    /// </summary>
    public const int MaxStructNestingDepth = 16;

    /// <summary>
    /// Round 64: maximum entries accepted in one saved dictionary field; the
    /// same bound as <see cref="MaxCollectionCount"/> and validated by the
    /// same count helpers on save and load.
    /// </summary>
    public const int MaxDictionaryCount = MaxCollectionCount;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Round 64: validates canonical order while decoding a string-keyed
    /// dictionary field. Save sorts keys with <see cref="StringComparer.Ordinal"/>,
    /// so a decoded duplicate or decreasing key (or a null key when a previous
    /// key exists) is malformed rather than silently overwritten. The
    /// generated loader maps <see cref="InvalidDataException"/> to
    /// VersionMismatch and the host's staging parse leaves live entries
    /// untouched.
    /// </summary>
    public static void ValidateDictionaryKeyOrder(string field, int index, string? previous, string key)
    {
        if (previous != null && StringComparer.Ordinal.Compare(previous, key) >= 0)
        {
            throw new InvalidDataException(
                "dictionary entries for object extension field '" + field + "' are not in strictly increasing key order at entry "
                + index + "; duplicate or unsorted string keys are malformed");
        }
    }

    /// <summary>
    /// Round 64: validates canonical order while decoding an <c>int</c>-keyed
    /// dictionary field. Save sorts keys numerically; a decoded duplicate or
    /// decreasing key is malformed.
    /// </summary>
    public static void ValidateDictionaryKeyOrder(string field, int index, int? previous, int key)
    {
        if (previous.HasValue && key <= previous.Value)
        {
            throw new InvalidDataException(
                "dictionary entries for object extension field '" + field + "' are not in strictly increasing key order at entry "
                + index + "; duplicate or unsorted int keys are malformed");
        }
    }

    /// <summary>
    /// Reads the one-byte nullable presence tag. Only 0 (null) and 1 (present)
    /// are accepted; truncation surfaces as <see cref="EndOfStreamException"/>
    /// (wrapped by the host as malformed state) and any other tag throws
    /// <see cref="InvalidDataException"/>.
    /// </summary>
    public static bool ReadPresence(BinaryReader reader, string field)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var tag = reader.ReadByte();
        switch (tag)
        {
            case 0: return false;
            case 1: return true;
            default:
                throw new InvalidDataException(
                    "invalid nullable presence tag 0x" + tag.ToString("X2") + " for object extension field '" + field + "'");
        }
    }

    /// <summary>
    /// Writes a collection element count (<c>-1</c> for null). Counts outside
    /// <c>-1..<see cref="MaxCollectionCount"/></c> are rejected without
    /// writing anything, so a save can never truncate or emit a partial
    /// collection.
    /// </summary>
    public static void WriteCollectionCount(BinaryWriter writer, int count, string field)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (count < -1 || count > MaxCollectionCount)
        {
            throw new InvalidOperationException(
                "object extension collection field '" + field + "' has length " + count
                + "; supported length is 0.." + MaxCollectionCount + " (or null)");
        }
        writer.Write(count);
    }

    /// <summary>
    /// Reads and validates a collection element count. Returns <c>-1</c> for a
    /// null collection and a non-negative count otherwise. Negative values
    /// other than <c>-1</c>, counts above <see cref="MaxCollectionCount"/> and
    /// counts larger than the remaining field bytes (every supported element
    /// needs at least one byte) throw <see cref="InvalidDataException"/>
    /// before any element buffer is allocated.
    /// </summary>
    public static int ReadCollectionCount(BinaryReader reader, string field)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var count = reader.ReadInt32();
        if (count == -1)
            return -1;
        if (count < -1)
            throw new InvalidDataException(
                "invalid collection length " + count + " for object extension field '" + field + "'");
        if (count > MaxCollectionCount)
            throw new InvalidDataException(
                "collection length " + count + " for object extension field '" + field + "' exceeds the limit of " + MaxCollectionCount);
        var remaining = RemainingBytes(reader);
        if (count > remaining)
            throw new InvalidDataException(
                "truncated collection for object extension field '" + field + "': declared " + count
                + " elements but only " + remaining + " field bytes remain");
        return count;
    }

    /// <summary>Writes one string element: bounded strict UTF-8 with a 7-bit byte-length prefix.</summary>
    public static void WriteCollectionString(BinaryWriter writer, string? value, string field, int index)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (value is null)
        {
            throw new InvalidOperationException(
                "object extension collection field '" + field + "' cannot save a null string element at index " + index
                + "; use an empty string or a non-null value");
        }
        byte[] bytes;
        try
        {
            bytes = StrictUtf8.GetBytes(value);
        }
        catch (EncoderFallbackException ex)
        {
            throw new InvalidOperationException(
                "object extension collection field '" + field + "' has an unpaired surrogate at string element index " + index, ex);
        }
        if (bytes.Length > MaxStringBytes)
        {
            throw new InvalidOperationException(
                "object extension collection field '" + field + "' string element at index " + index + " is " + bytes.Length
                + " UTF-8 bytes; the limit is " + MaxStringBytes);
        }
        Write7BitLength(writer, bytes.Length);
        writer.Write(bytes);
    }

    /// <summary>Reads one bounded, strictly validated UTF-8 string element.</summary>
    public static string ReadCollectionString(BinaryReader reader, string field, int index)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var length = Read7BitLength(reader, field);
        if (length > MaxStringBytes)
        {
            throw new InvalidDataException(
                "string element " + index + " of object extension field '" + field + "' is " + length
                + " bytes; the limit is " + MaxStringBytes);
        }
        var remaining = RemainingBytes(reader);
        if (length > remaining)
        {
            throw new InvalidDataException(
                "truncated string element " + index + " of object extension field '" + field + "': declared "
                + length + " bytes but only " + remaining + " remain");
        }
        var bytes = reader.ReadBytes(length);
        if (bytes.Length != length)
            throw new InvalidDataException("truncated string element " + index + " of object extension field '" + field + "'");
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException ex)
        {
            throw new InvalidDataException(
                "malformed UTF-8 in string element " + index + " of object extension field '" + field + "'", ex);
        }
    }

    private static long RemainingBytes(BinaryReader reader)
    {
        var stream = reader.BaseStream;
        if (stream == null || !stream.CanSeek)
            return long.MaxValue;
        var remaining = stream.Length - stream.Position;
        return remaining < 0 ? 0 : remaining;
    }

    private static void Write7BitLength(BinaryWriter writer, int length)
    {
        uint value = (uint)length;
        while (value >= 0x80)
        {
            writer.Write((byte)(value | 0x80));
            value >>= 7;
        }
        writer.Write((byte)value);
    }

    private static int Read7BitLength(BinaryReader reader, string field)
    {
        uint value = 0;
        for (var shift = 0; shift < 35; shift += 7)
        {
            if (RemainingBytes(reader) < 1)
                throw new InvalidDataException("truncated string length for object extension field '" + field + "'");
            var b = reader.ReadByte();
            if (shift == 28 && (b & 0xF8) != 0)
                throw new InvalidDataException("malformed 7-bit string length for object extension field '" + field + "'");
            value |= (uint)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                if (value > int.MaxValue)
                    throw new InvalidDataException("invalid string length for object extension field '" + field + "'");
                return (int)value;
            }
        }
        throw new InvalidDataException("malformed 7-bit string length for object extension field '" + field + "'");
    }
}

using System;
using System.Text;
namespace Vera20k;

/// <summary>Deterministic simulation API.</summary>
public static unsafe partial class Sim
{
    public static Status LastStatus { get; private set; }

    public static Status Check(int status)
    {
        LastStatus = status >= 0 && status <= 4 ? (Status)status : Status.Unsupported;
        return LastStatus;
    }

    public static int Frame() => SimImports.Frame();

    public static int Random(int low, int high)
    {
        int value = 0;
        Check(SimImports.Random(low, high, (int)&value));
        return value;
    }

    public static void Log(string line)
    {
        int byteCount = Encoding.UTF8.GetByteCount(line);
        Span<byte> bytes = byteCount <= 1024 ? stackalloc byte[byteCount] : GC.AllocateUninitializedArray<byte>(byteCount);
        Encoding.UTF8.GetBytes(line, bytes);
        fixed (byte* pointer = bytes) SimImports.Log((int)pointer, bytes.Length);
    }

    public static bool HasKind(int table, int id) => SimImports.HasKind(table, id) != 0;
    public static bool HasKind(Table table, int id) => HasKind((int)table, id);

    public static int Lookup(NameKind kind, string name)
    {
        int id = -1;
        int byteCount = Encoding.UTF8.GetByteCount(name);
        Span<byte> bytes = byteCount <= 1024 ? stackalloc byte[byteCount] : GC.AllocateUninitializedArray<byte>(byteCount);
        Encoding.UTF8.GetBytes(name, bytes);
        fixed (byte* pointer = bytes) Check(SimImports.Lookup((int)kind, (int)pointer, bytes.Length, (int)&id));
        return LastStatus == Status.Ok ? id : -1;
    }

    public static string NameOf(NameKind kind, int id)
    {
        int length = 0;
        Span<byte> bytes = stackalloc byte[1024];
        fixed (byte* pointer = bytes) Check(SimImports.NameOf((int)kind, id, (int)pointer, bytes.Length, (int)&length));
        if (LastStatus != Status.Ok) return "";
        if (length > bytes.Length)
        {
            bytes = GC.AllocateUninitializedArray<byte>(length);
            fixed (byte* pointer = bytes) Check(SimImports.NameOf((int)kind, id, (int)pointer, bytes.Length, (int)&length));
        }
        return LastStatus == Status.Ok && length >= 0 && length <= bytes.Length ? Encoding.UTF8.GetString(bytes[..length]) : "";
    }

    public static string Text(int id) => id == 0 ? "" : NameOf(NameKind.String, id);

    public static long Get(long reference, Prop property)
    {
        long value = 0;
        Check(SimImports.Get(reference, (int)property, (int)&value));
        return value;
    }

    public static string GetText(long reference, Prop property)
    {
        int id = (int)Get(reference, property);
        return LastStatus == Status.Ok ? Text(id) : "";
    }

    public static Status Set(long reference, Prop property, long value) => Check(SimImports.Set(reference, (int)property, value));

    public static int GetMany(ReadOnlySpan<long> references, ReadOnlySpan<Prop> properties, Span<long> output)
    {
        if ((long)references.Length * properties.Length > output.Length) { Check((int)Status.Refused); return 0; }
        int count = 0;
        fixed (long* refs = references)
        fixed (Prop* props = properties)
        fixed (long* values = output)
            Check(SimImports.GetMany((int)refs, references.Length, (int)props, properties.Length, (int)values, (int)&count));
        return LastStatus == Status.Ok ? count : 0;
    }

    public static long VarGet(long scope, int id)
    {
        // Lookup returns -1 for a missing name, which the engine rejects as an invalid variable ID.
        if (id < 0) { Check((int)Status.NotFound); return 0; }
        long value = 0;
        Check(SimImports.VarGet(scope, id, (int)&value));
        return value;
    }

    public static FindResult Find(Query query, Span<long> output, long after = 0)
    {
        if (!query.CanEncode) { Check((int)Status.Refused); return default; }
        Span<byte> buffer = stackalloc byte[Query.MaxEncodedSize];
        int length = query.Encode(buffer, after);
        FindResult result = default;
        fixed (byte* pointer = buffer)
        fixed (long* values = output)
            Check(SimImports.Find((int)pointer, length, (int)values, output.Length, (int)&result));
        return result;
    }
}

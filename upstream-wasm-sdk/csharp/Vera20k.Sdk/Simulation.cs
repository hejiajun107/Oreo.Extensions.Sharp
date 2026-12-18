using System;
using System.Text;
namespace Vera20k;

public static unsafe partial class Sim
{
    public static Status VarSet(long scope, int id, long value)
        => id < 0 ? Check((int)Status.NotFound) : Check(SimImports.VarSet(scope, id, value));

    public static long Modify(long reference, Prop property, ModifierOp op, long value, int frames, long source = 0, int group = 0)
    {
        long handle = 0;
        Check(SimImports.Modify(reference, (int)property, (int)op, value, frames, source, group, (int)&handle));
        return handle;
    }

    public static Status Unmodify(long modifier) => Check(SimImports.Unmodify(modifier));
    public static Status TriggerBind(long trigger, long reference) => Check(SimImports.TriggerBind(trigger, reference));
    public static Status TriggerUnbind(long trigger, long reference) => Check(SimImports.TriggerUnbind(trigger, reference));
    public static Status TriggerRemove(long trigger) => Check(SimImports.TriggerRemove(trigger));

    public static long Action(ActionKind kind, long target, ActionParams parameters = default)
    {
        long result = 0;
        Check(SimImports.Action((int)kind, target, (int)&parameters, ActionParams.ByteSize, (int)&result));
        return result;
    }

    /// <summary>Pins the UTF-8 text for the duration of the host call.</summary>
    public static long Action(ActionKind kind, long target, ActionParams parameters, string text)
    {
        int byteCount = Encoding.UTF8.GetByteCount(text);
        Span<byte> textBytes = byteCount <= 1024 ? stackalloc byte[byteCount] : GC.AllocateUninitializedArray<byte>(byteCount);
        Encoding.UTF8.GetBytes(text, textBytes);
        fixed (byte* textPointer = textBytes)
        {
            parameters.Text = (int)textPointer;
            parameters.TextLength = textBytes.Length;
            return Action(kind, target, parameters);
        }
    }

    public static Status AddMoney(long house, int amount)
    {
        Action(ActionKind.AddMoney, house, new ActionParams { Value = amount });
        return LastStatus;
    }

    public static Status Heal(long target, int amount)
    {
        Action(ActionKind.Heal, target, new ActionParams { Value = amount });
        return LastStatus;
    }

    public static Status Damage(long target, int warhead, int amount)
    {
        Action(ActionKind.Damage, target, new ActionParams { Id = warhead, Value = amount });
        return LastStatus;
    }

    public static string RulesGet(string section, string key)
    {
        int sectionByteCount = Encoding.UTF8.GetByteCount(section);
        Span<byte> sectionBytes = sectionByteCount <= 256 ? stackalloc byte[sectionByteCount] : GC.AllocateUninitializedArray<byte>(sectionByteCount);
        Encoding.UTF8.GetBytes(section, sectionBytes);
        int keyByteCount = Encoding.UTF8.GetByteCount(key);
        Span<byte> keyBytes = keyByteCount <= 256 ? stackalloc byte[keyByteCount] : GC.AllocateUninitializedArray<byte>(keyByteCount);
        Encoding.UTF8.GetBytes(key, keyBytes);
        Span<byte> output = stackalloc byte[1024];
        int length = 0;
        fixed (byte* sectionPtr = sectionBytes)
        fixed (byte* keyPtr = keyBytes)
        {
            fixed (byte* outputPtr = output) Check(SimImports.RulesGet((int)sectionPtr, sectionBytes.Length, (int)keyPtr, keyBytes.Length, (int)outputPtr, output.Length, (int)&length));
            if (LastStatus == Status.Ok && length > output.Length)
            {
                output = GC.AllocateUninitializedArray<byte>(length);
                fixed (byte* outputPtr = output) Check(SimImports.RulesGet((int)sectionPtr, sectionBytes.Length, (int)keyPtr, keyBytes.Length, (int)outputPtr, output.Length, (int)&length));
            }
        }
        return LastStatus == Status.Ok && length >= 0 && length <= output.Length ? Encoding.UTF8.GetString(output[..length]) : "";
    }

    public static Status RulesSet(string section, string key, string value)
    {
        int sCount = Encoding.UTF8.GetByteCount(section);
        Span<byte> s = sCount <= 256 ? stackalloc byte[sCount] : GC.AllocateUninitializedArray<byte>(sCount);
        Encoding.UTF8.GetBytes(section, s);
        int kCount = Encoding.UTF8.GetByteCount(key);
        Span<byte> k = kCount <= 256 ? stackalloc byte[kCount] : GC.AllocateUninitializedArray<byte>(kCount);
        Encoding.UTF8.GetBytes(key, k);
        int vCount = Encoding.UTF8.GetByteCount(value);
        Span<byte> v = vCount <= 512 ? stackalloc byte[vCount] : GC.AllocateUninitializedArray<byte>(vCount);
        Encoding.UTF8.GetBytes(value, v);
        fixed (byte* sp = s)
        fixed (byte* kp = k)
        fixed (byte* vp = v) return Check(SimImports.RulesSet((int)sp, s.Length, (int)kp, k.Length, (int)vp, v.Length));
    }

    public static Status SendNotify(long to, int id, ReadOnlySpan<byte> data)
    {
        fixed (byte* pointer = data)
            return Check(SimImports.SendNotify(to, id, (int)pointer, data.Length));
    }

    public static int IniRegister(int kind, int section, string name, int handlerKey = 0)
    {
        int byteCount = Encoding.UTF8.GetByteCount(name);
        Span<byte> bytes = byteCount <= 256 ? stackalloc byte[byteCount] : GC.AllocateUninitializedArray<byte>(byteCount);
        Encoding.UTF8.GetBytes(name, bytes);
        int id = -1;
        fixed (byte* pointer = bytes) Check(SimImports.IniRegister(kind, section, (int)pointer, bytes.Length, handlerKey, (int)&id));
        return LastStatus == Status.Ok ? id : -1;
    }

    public static Status Order(long house, Order order)
    {
        if (order.Units.Length > Vera20k.Order.MaxUnits) return Check((int)Status.Refused);
        int size = order.EncodedSize;
        Span<byte> bytes = size <= 1024 ? stackalloc byte[size] : GC.AllocateUninitializedArray<byte>(size);
        int length = order.Encode(bytes);
        if (length == 0) return Check((int)Status.Refused);
        fixed (byte* pointer = bytes) return Check(SimImports.Order(house, (int)pointer, length));
    }
}

/// <summary>A declared or stock variable. Scope is zero, a house reference, or an object reference.</summary>
public sealed class Variable
{
    public readonly string Name;
    private int id;
    public Variable(string name) { Name = name; id = -1; }
    public Variable(int stockId) { Name = ""; id = stockId; }
    public static Variable Local(int number) => new(number);
    public static Variable Global(int number) => new(100 + number);
    public int Id { get { if (id < 0 && Name.Length > 0) id = Sim.Lookup(NameKind.Variable, Name); return id; } }
    public long Get(long scope = 0) => Sim.VarGet(scope, Id);
    public Status Set(long value, long scope = 0) => Sim.VarSet(scope, Id, value);
}

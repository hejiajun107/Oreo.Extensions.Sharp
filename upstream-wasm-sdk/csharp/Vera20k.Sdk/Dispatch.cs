using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
namespace Vera20k;

public delegate void DecisionHandler(ref DecideRecord decision);

/// <summary>Register handlers during vera_init so saved dispatch keys remain stable.</summary>
public static unsafe class Dispatch
{
    private static readonly List<int> eventKeys = new();
    private static readonly List<Action<EventRecord>> eventHandlers = new();
    private static readonly List<int> decisionKeys = new();
    private static readonly List<DecisionHandler> decisionHandlers = new();
    private static int nextKey = 1;

    public static int ActionKey(string name)
    {
        uint hash = 0x811c9dc5;
        for (int i = 0; i < name.Length; i++)
        {
            uint character = name[i];
            if (character >= 65 && character <= 90) character += 32;
            hash = unchecked((hash ^ (character & 255)) * 0x01000193);
        }
        return (int)(hash & 0x3fffffff) | 0x40000000;
    }

    public static int OnEvent(Action<EventRecord> handler)
    {
        int key = nextKey++;
        eventKeys.Add(key); eventHandlers.Add(handler);
        return key;
    }
    public static int NamedAction(string name, Action<EventRecord> handler)
    {
        int key = ActionKey(name);
        eventKeys.Add(key); eventHandlers.Add(handler);
        return key;
    }
    public static int OnDecision(DecisionHandler handler)
    {
        int key = nextKey++;
        decisionKeys.Add(key); decisionHandlers.Add(handler);
        return key;
    }
    public static int NamedDecision(string name, DecisionHandler handler)
    {
        int key = ActionKey(name);
        decisionKeys.Add(key); decisionHandlers.Add(handler);
        return key;
    }
    public static void Events(int pointer, int count)
        => Events(new ReadOnlySpan<EventRecord>((void*)pointer, count));

    public static void Events(ReadOnlySpan<EventRecord> records)
    {
        foreach (EventRecord record in records)
        {
            for (int i = 0; i < eventKeys.Count; i++)
            {
                if (eventKeys[i] == record.Key)
                {
                    eventHandlers[i](record);
                    break;
                }
            }
        }
    }

    public static void Decisions(int pointer, int count)
        => Decisions(new Span<DecideRecord>((void*)pointer, count));

    public static void Decisions(Span<DecideRecord> records)
    {
        for (int i = 0; i < records.Length; i++)
        {
            ref DecideRecord record = ref records[i];
            for (int j = 0; j < decisionKeys.Count; j++)
            {
                if (decisionKeys[j] == record.Event.Key)
                {
                    decisionHandlers[j](ref record);
                    break;
                }
            }
        }
    }
}

public static unsafe partial class Decision
{
    public static void Set(ref DecideRecord record, long result) { record.Result = result; record.Handled = 1; }
    public static void Allow(ref DecideRecord record, bool allowed) => Set(ref record, allowed ? 1 : 0);
    /// <summary>The writable result buffer, valid during the decision callback.</summary>
    public static Span<byte> Data(ref DecideRecord record)
    {
        if (record.Area == 0 || record.AreaCapacity <= 0)
            return Span<byte>.Empty;

        return new Span<byte>((void*)record.Area, record.AreaCapacity);
    }

    /// <summary>The previous result bytes, valid during the decision callback.</summary>
    public static ReadOnlySpan<byte> PreviousData(in DecideRecord record)
    {
        if (record.Area == 0 || record.PreviousLength <= 0 || record.PreviousLength > record.AreaCapacity)
            return ReadOnlySpan<byte>.Empty;

        return new ReadOnlySpan<byte>((void*)record.Area, record.PreviousLength);
    }

    public static bool TryReadPrevious<T>(in DecideRecord record, int offset, out T value) where T : unmanaged
    {
        ReadOnlySpan<byte> bytes = PreviousData(in record);
        value = default;
        if (offset < 0 || offset > bytes.Length || sizeof(T) > bytes.Length - offset)
            return false;

        value = MemoryMarshal.Read<T>(bytes.Slice(offset));
        return true;
    }

    public static bool Write<T>(ref DecideRecord record, int offset, in T value) where T : unmanaged
    {
        Span<byte> bytes = Data(ref record);
        if (offset < 0 || offset > bytes.Length || sizeof(T) > bytes.Length - offset)
            return false;

        MemoryMarshal.Write(bytes.Slice(offset), in value);
        return true;
    }

    public static bool Write(ref DecideRecord record, int offset, ReadOnlySpan<byte> bytes)
    {
        if (record.Area == 0 || offset < 0 || offset > record.AreaCapacity || bytes.Length > record.AreaCapacity - offset)
            return false;

        bytes.CopyTo(Data(ref record).Slice(offset, bytes.Length));
        return true;
    }
}

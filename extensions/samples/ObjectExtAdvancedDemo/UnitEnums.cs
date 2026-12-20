using System;

namespace ObjectExtAdvancedDemo;

/// <summary>Plain byte-backed enum used by [SaveField] round-trip samples.</summary>
public enum UnitStance : byte
{
    Idle = 0,
    Guard = 1,
    Aggressive = 2,
}

/// <summary>[Flags] ushort-backed enum; any bit combination round-trips.</summary>
[Flags]
public enum UnitStatus : ushort
{
    None = 0,
    Cloaked = 1 << 0,
    Veteran = 1 << 1,
    Shielded = 1 << 2,
    Highlighted = 1 << 15,
}

/// <summary>Long-backed enum; values are encoded at the underlying width.</summary>
public enum Phase : long
{
    Init = 0,
    Active = 1,
    Done = 2,
}

/// <summary>Signed-byte enum used inside nullable and List&lt;T&gt; fields.</summary>
public enum AnimMood : sbyte
{
    Calm = -1,
    Neutral = 0,
    Excited = 1,
}

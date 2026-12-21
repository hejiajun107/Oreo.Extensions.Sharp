using System;
using System.Collections.Generic;
using Oreo.Extensions;

namespace ObjectExtStructuredDemo;

/// <summary>Byte-backed enum used as a direct struct field and a dictionary value.</summary>
public enum Lane : byte
{
    None = 0,
    Left = 1,
    Right = 2,
}

/// <summary>Flat custom struct: two public mutable primitive fields, flattened with no envelope.</summary>
public struct GridPoint
{
    public int X;
    public int Y;
}

/// <summary>
/// Nested custom struct exercising the recursive flattening rules: primitive,
/// enum, bool, nested struct, nullable primitive, string, array, dictionary
/// and List fields are each written inline in declaration order. Every field
/// is public and mutable; no auto-properties.
/// </summary>
public struct UnitLoadout
{
    public Lane Lane;
    public ushort Ammo;
    public bool Ready;
    public GridPoint Anchor;
    public int? OptionalRange;
    public string Callsign;
    public long[] Checks;
    public Dictionary<string, int> Marks;
    public List<ushort> Magazines;
}

/// <summary>[Flags] enum used inside a struct field; any 32-bit pattern round-trips.</summary>
[Flags]
public enum LoadoutFlags : uint
{
    None = 0,
    Armor = 1 << 0,
    Gun = 1 << 1,
    Radio = 1 << 2,
}

/// <summary>Custom struct carrying a flags enum, an OreoRandom and a double.</summary>
public struct RichPayload
{
    public LoadoutFlags Flags;
    public OreoRandom Seed;
    public double Drift;
}

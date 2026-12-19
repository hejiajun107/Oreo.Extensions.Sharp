using System;
using System.Runtime.InteropServices;

namespace Oreo.Extensions;

public enum OreoStatus : int
{
    Ok = 0,
    InvalidArgument = 1,
    NotFound = 2,
    Gone = 3,
    Refused = 4,
    Unsupported = 5,
    Limit = 6,
    VersionMismatch = 7,
    Internal = 8,
    Disabled = 9,
}

public static class OreoAbi
{
    public const uint AbiMajor = 1;
    public const uint AbiMinor = 0;
    public const uint BackendNativeAotPack = 0;
    public const uint BackendNativeAotComponent = 1;
    public const uint BackendCoreClr = 2;

    // M0 smoke hooks. The final hook ids are assigned by the API schema.
    public const uint HookFrameEnd = 1;
    public const uint HookScenarioStart = 2;
    public const uint HookScenarioEnd = 3;
    public const uint HookObjectCreated = 4;
    public const uint HookObjectDestroyed = 5;
    public const uint HookTechnoUpdate = 6;
    public const uint HookTechnoLateUpdate = 7;
    public const uint HookAnimUpdate = 8;
    public const uint HookAnimLateUpdate = 9;
    public const uint HookBulletUpdate = 10;
    public const uint HookBulletLateUpdate = 11;
    public const uint HookHouseUpdate = 12;
    public const uint HookSuperWeaponLaunch = 13;
    public const uint HookTechnoPut = 14;
    public const uint HookTechnoRemove = 15;
    public const uint HookProjectileFrame = 22;
    public const uint HookLaunch = 23;
    public const uint HookTechnoReceiveDamage = 16;
    public const uint HookTakeDamage = 17;
    public const uint HookTechnoFireAt = 18;
    public const uint HookBulletDetonate = 19;
    public const uint HookLogicUpdate = 20;
    public const uint HookLogicLateUpdate = 21;

    public const uint HookCallHasResult = 1u << 0;
    public const uint HookCallDecision = 1u << 1;

    /// <summary>
    /// Hook 23 <see cref="LaunchCall.Flags"/> bit 0 (wasm
    /// <c>ProjectileSpec.ABSOLUTE_ORIGIN</c>): OriginX/OriginY/OriginZ are an
    /// absolute position in leptons, not an offset from the native launch
    /// position. The engine currently always reports absolute launch
    /// coordinates, so it always sets this bit.
    /// </summary>
    public const int LaunchFlagAbsoluteOrigin = 1;
}

[StructLayout(LayoutKind.Sequential)]
public struct TechnoReceiveDamagePayload
{
    public ulong Subject;
    public ulong Attacker;
    public ulong Warhead;
    public long Damage;
    public int Distance;
    public uint IgnoreDefenses;
    public uint PreventPassengerEscape;
    public ulong AttackingHouse;
}

[StructLayout(LayoutKind.Sequential)]
public struct TechnoReceiveDamageResult
{
    public long Damage;
    public uint Handled;
    private uint _padding;
}

/// <summary>
/// Managed view of Hook 16. D11 sequential chain: when an earlier pack already
/// handled this Hook, <see cref="Damage"/> and <see cref="Handled"/> start at
/// that accumulated result; otherwise they start at the incoming payload
/// damage with <see cref="Handled"/> false. Modify them and set
/// <see cref="Handled"/> to continue the chain; leave them unchanged to
/// preserve an earlier handled result.
/// </summary>
public struct TechnoReceiveDamageCall
{
    public ulong Subject;
    public ulong Attacker;
    public ulong Warhead;
    public long Damage;
    public int Distance;
    public bool IgnoreDefenses;
    public bool PreventPassengerEscape;
    public ulong AttackingHouse;
    public bool Handled;
}

[StructLayout(LayoutKind.Sequential)]
public struct TakeDamagePayload
{
    public ulong Subject;
    public ulong Attacker;
    public ulong Warhead;
    public long Damage;
}

[StructLayout(LayoutKind.Sequential)]
public struct TakeDamageResult
{
    public long Damage;
    public uint Handled;
    private uint _padding;
}

/// <summary>
/// Managed view of Hook 17. D11 sequential chain: starts from the accumulated
/// result (Damage, Handled=true) when an earlier pack handled the Hook, else
/// from the incoming payload damage with Handled=false. Modify and set Handled
/// to continue; leaving the call unchanged preserves the earlier result.
/// </summary>
public struct TakeDamageCall
{
    public ulong Subject;
    public ulong Attacker;
    public ulong Warhead;
    public long Damage;
    public bool Handled;
}

[StructLayout(LayoutKind.Sequential)]
public struct TechnoFireAtPayload
{
    public ulong Subject;
    public ulong Target;
    public int WeaponIndex;
    private int _padding;
}

public struct TechnoFireAtCall
{
    public ulong Subject;
    public ulong Target;
    public int WeaponIndex;
}

[StructLayout(LayoutKind.Sequential)]
public struct SubjectHookPayload
{
    public ulong Subject;
}

public struct TechnoUpdateCall
{
    public ulong Subject;
}

public struct TechnoLateUpdateCall
{
    public ulong Subject;
}

public struct AnimUpdateCall
{
    public ulong Subject;
    /// <summary>Round 49: FNV-1a 64-bit hash of the anim type name (hook Reserved0).</summary>
    public ulong TypeNameHash;
}

public struct AnimLateUpdateCall
{
    public ulong Subject;
    public ulong TypeNameHash;
}

public struct BulletUpdateCall
{
    public ulong Subject;
    /// <summary>Round 49: FNV-1a 64-bit hash of the projectile type name (hook Reserved0).</summary>
    public ulong TypeNameHash;
}

public struct BulletLateUpdateCall
{
    public ulong Subject;
    public ulong TypeNameHash;
}

[StructLayout(LayoutKind.Sequential)]
public struct HouseHookPayload
{
    public ulong House;
}

public struct HouseUpdateCall
{
    public ulong House;
}

[StructLayout(LayoutKind.Sequential)]
public struct SuperWeaponLaunchPayload
{
    public ulong House;
    public ulong SuperType;
    public ulong Cell;
    public ulong Generation;
}

public struct SuperWeaponLaunchCall
{
    public ulong House;
    public ulong SuperType;
    public ulong Cell;
    public ulong Generation;
    /// <summary>Round 49: FNV-1a 64-bit hash of the superweapon type name (hook Reserved0).</summary>
    public ulong TypeNameHash;
}

public struct TechnoPutCall
{
    public ulong Subject;
}

public struct TechnoRemoveCall
{
    public ulong Subject;
}

/// <summary>
/// Hook 22 ProjectileFrame input payload. Subject is the bullet handle.
/// Elapsed is the engine binary frame number (<c>session.binary_frame()</c>,
/// absolute), NOT the frames since the projectile's module entry started: the
/// wasm ProjectileFrame event's relative <c>value</c> is not mirrored by the
/// native ABI yet (the native-only face has no saved per-bullet start frame).
/// X/Y/Z are the bullet's current position in leptons.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct ProjectileFramePayload
{
    public ulong Subject;
    public long Elapsed;
    public int X;
    public int Y;
    public int Z;
    private int _padding;
}

[StructLayout(LayoutKind.Sequential)]
public struct ProjectileFrameResult
{
    public int Flags;
    public int Reserved;
    public int VelocityX;
    public int VelocityY;
    public int VelocityZ;
    public int Reserved2;
    public int PositionX;
    public int PositionY;
    public int PositionZ;
    public int Reserved3;
    public ulong Data0;
    public ulong Data1;
    public uint Handled;
    private uint _padding;
}

/// <summary>
/// Managed view of Hook 22 whole-structure proposal. D11 sequential chain:
/// when an earlier pack handled the Hook, every field (flags, velocities,
/// positions, data0/data1) is seeded from that accumulated proposal and
/// Handled is true; otherwise it starts zeroed and unhandled. Modify or
/// replace fields on this baseline; a non-handling pack preserves the prior
/// proposal.
/// </summary>
public struct ProjectileFrameCall
{
    public ulong Subject;
    public long Elapsed;
    public int X;
    public int Y;
    public int Z;
    public int Flags;
    public int VelocityX;
    public int VelocityY;
    public int VelocityZ;
    public int PositionX;
    public int PositionY;
    public int PositionZ;
    public ulong Data0;
    public ulong Data1;
    public bool Handled;
}

/// <summary>
/// Hook 23 Launch input payload. Bytes 0..48 are the original v0 prefix;
/// D8 appends a wasm ProjectileSpec-aligned tail, so the struct is
/// append-only (80 bytes; old packs built against the 48-byte prefix still
/// read it, regenerated packs require the updated engine).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct LaunchPayload
{
    // v0 prefix (bytes 0..48), unchanged order and meaning.
    public ulong Subject;
    public ulong Source;
    public ulong Target;
    public ulong Cell;
    public int WeaponIndex;
    public int WarheadIndex;
    public int ProjectileTypeIndex;
    /// <summary>Reserved padding (offset 44); always 0.</summary>
    private int _padding;
    // D8 append-only tail (bytes 48..80), wasm ProjectileSpec fields.
    /// <summary>Offset 48: module data bytes 0..7 (wasm <c>data[0..8]</c>) as a little-endian u64. Source: the bullet's module-projectile data table; 0 when it has no entry/data.</summary>
    public ulong Data0;
    /// <summary>Offset 56: module data bytes 8..15 (wasm <c>data[8..16]</c>) as a little-endian u64. Source: the bullet's module-projectile data table; 0 when it has no entry/data.</summary>
    public ulong Data1;
    /// <summary>Offset 64: wasm <c>ProjectileSpec.flags</c>. Bit 0 (<see cref="OreoAbi.LaunchFlagAbsoluteOrigin"/>) marks OriginX/Y/Z as absolute leptons; the engine sets it because it reports the real launch position.</summary>
    public int Flags;
    /// <summary>Offset 68: launch position X in leptons (wasm <c>origin[0]</c>). Source: the bullet's position at the Launch call.</summary>
    public int OriginX;
    /// <summary>Offset 72: launch position Y in leptons (wasm <c>origin[1]</c>).</summary>
    public int OriginY;
    /// <summary>Offset 76: launch position Z in leptons (wasm <c>origin[2]</c>).</summary>
    public int OriginZ;
}

/// <summary>
/// Hook 23 Launch result buffer (424 bytes). <see cref="PointCount"/> is
/// clamped to 0..=16 by the engine and the PathSpec header uses the clamped
/// count. A handled proposal is rejected (logged, no path installed) when the
/// clamped count is 0, the Kind is not 0..=3, a Parabola/Spiral does not have
/// exactly one point, or a Spiral's Param1 is not positive. Speed &lt;= 0 is
/// valid and selects the bullet's current native speed.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct LaunchResult
{
    public int Kind;
    public int PointCount;
    public long Speed;
    public long Param0;
    public long Param1;
    public fixed long Points[48]; // 16 points * xyz
    public uint Handled;
    private uint _padding;
}

/// <summary>
/// Managed view of Hook 23. The first fields (Subject..ProjectileTypeIndex)
/// are the v0 payload; D8 appends Data0/Data1/Flags/OriginX/OriginY/OriginZ
/// from the ProjectileSpec-aligned payload tail. The remaining fields are the
/// whole-structure proposal.
///
/// D11 sequential chain: when an earlier pack handled the Hook,
/// Kind/PointCount/Speed/Param0/Param1 and all 48 Points coordinates are
/// seeded from that accumulated proposal and Handled is true; otherwise they
/// start zeroed and unhandled. Keep <see cref="Points"/> null to leave the
/// accumulated points unchanged, or assign an array to replace a prefix of up
/// to 48 coordinates. A non-handling pack preserves the prior proposal.
///
/// D8 validation: a handling pack must supply a self-consistent proposal. The
/// generated dispatch clamps PointCount to 0..=16, requires Points (when
/// non-null) to hold at least PointCount * 3 coordinates, and requires Kind
/// 0/3 with 1..=16 points, Kind 1 (Parabola) with exactly one point, or Kind 2
/// (Spiral) with exactly one point and Param1 &gt; 0. Points may be null only
/// to keep an earlier handled pack's accumulated coordinates. An invalid
/// proposal is rejected (dispatch returns OreoStatus.InvalidArgument, nothing
/// is written back and any earlier handled proposal survives); the engine
/// repeats the same checks on raw results and logs the rejection.
/// </summary>
public struct LaunchCall
{
    public ulong Subject;
    public ulong Source;
    public ulong Target;
    public ulong Cell;
    public int WeaponIndex;
    public int WarheadIndex;
    public int ProjectileTypeIndex;
    // D8 append-only input fields (wasm ProjectileSpec alignment).
    /// <summary>Module data bytes 0..7 as a little-endian u64 (wasm <c>data[0..8]</c>).</summary>
    public ulong Data0;
    /// <summary>Module data bytes 8..15 as a little-endian u64 (wasm <c>data[8..16]</c>).</summary>
    public ulong Data1;
    /// <summary>wasm <c>ProjectileSpec.flags</c>; bit 0 = absolute origin (<see cref="OreoAbi.LaunchFlagAbsoluteOrigin"/>).</summary>
    public int Flags;
    /// <summary>Launch position X in leptons (wasm <c>origin[0]</c>).</summary>
    public int OriginX;
    /// <summary>Launch position Y in leptons (wasm <c>origin[1]</c>).</summary>
    public int OriginY;
    /// <summary>Launch position Z in leptons (wasm <c>origin[2]</c>).</summary>
    public int OriginZ;
    public int Kind;
    public int PointCount;
    public long Speed;
    public long Param0;
    public long Param1;
    public long[]? Points;
    public bool Handled;
}

[StructLayout(LayoutKind.Sequential)]
public struct LogicFramePayload
{
    public long Frame;
}

public struct LogicUpdateCall
{
    public long Frame;
}

public struct LogicLateUpdateCall
{
    public long Frame;
}

[StructLayout(LayoutKind.Sequential)]
public struct ObjectCreatedPayload
{
    public ulong Subject;
    public uint Category;
    private uint _padding;
    public ulong Owner;
}

public struct ObjectCreatedCall
{
    public ulong Subject;
    public uint Category;
    public ulong Owner;
}

[StructLayout(LayoutKind.Sequential)]
public struct ObjectDestroyedPayload
{
    public ulong Subject;
}

public struct ObjectDestroyedCall
{
    public ulong Subject;
}

[StructLayout(LayoutKind.Sequential)]
public struct BulletDetonatePayload
{
    public ulong Subject;
    public ulong Cell;
    public ulong Warhead;
}

public struct BulletDetonateCall
{
    public ulong Subject;
    public ulong Cell;
    public ulong Warhead;
}

[StructLayout(LayoutKind.Sequential)]
public struct OreoComponentInfo
{
    public IntPtr Id;
    public IntPtr Version;
    public ulong Flags;
    public uint Schema;
    public uint Reserved;
}

[StructLayout(LayoutKind.Sequential)]
public struct OreoRuntimeDescriptor
{
    public uint AbiMajor;
    public uint AbiMinor;
    public uint BackendKind;
    public uint ComponentCount;
    public IntPtr RuntimeId;
    public IntPtr RuntimeVersion;
    public IntPtr Components;
    public ulong Capabilities;
}

/// <summary>
/// One Hook dispatch passed to <c>oreo_ext_dispatch</c>. D11: runtimes receive
/// the same call and the same <see cref="Result"/> buffer in load order.
/// Notification Hooks call every bound pack in order and queue 1C deferred
/// writes into one FIFO frame; decision/result Hooks (16, 17, 22, 23) chain
/// the accumulated result across packs (see the managed call structs).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct OreoHookCall
{
    public uint HookId;
    public uint Flags;
    public uint PayloadSize;
    public uint ResultCap;
    public void* Payload;
    public void* Result;
    public uint ResultLen;
    private uint _padding;
    public ulong Reserved0;
    public ulong Reserved1;
    public ulong Reserved2;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct OreoStateWriter
{
    public IntPtr Ctx;
    public delegate* unmanaged[Cdecl]<IntPtr, byte*, nuint, int> Write;
    public nuint MaxSize;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct OreoHostApi
{
    public uint AbiVersion;
    public uint StructSize;
    public ulong Capabilities;
    public IntPtr Ctx;
    public delegate* unmanaged[Cdecl]<IntPtr, int> Frame;
    public delegate* unmanaged[Cdecl]<IntPtr, int, int, int> Random;
    public delegate* unmanaged[Cdecl]<IntPtr, int, byte*, uint, void> Log;
    public delegate* unmanaged[Cdecl]<IntPtr, ulong, int, long*, int> Get;
    public delegate* unmanaged[Cdecl]<IntPtr, ulong, int, long, int> Set;
    public delegate* unmanaged[Cdecl]<IntPtr, int, ulong, long, long*, int> Action;
    public delegate* unmanaged[Cdecl]<IntPtr, ulong, int, int, long, int, ulong, int, long*, int> Modify;
    /// <summary>
    /// Round 47 additive callback: writes the authoritative scenario
    /// construction seed (u64) to the out pointer; returns 0 on success,
    /// 2 without a world/hook context, 7 over the re-entrancy depth limit.
    /// </summary>
    public delegate* unmanaged[Cdecl]<IntPtr, ulong*, int> ScenarioSeed;
    /// <summary>
    /// Round 47 additive callback: reads an object type's INI <c>Scripts=</c>
    /// list. Input is the type-name FNV-1a 64-bit hash (property 26 / hook
    /// Reserved0); output is a UTF-8 newline-separated script-id list
    /// preserving INI order (empty list -> 0). Returns the required byte
    /// length, or a negative value when the rules/type are unavailable or the
    /// callback is refused. If the output buffer is null or too small, nothing
    /// is written and the required length is returned.
    /// </summary>
    public delegate* unmanaged[Cdecl]<IntPtr, uint, ulong, byte*, uint, int> TypeScripts;
    /// <summary>
    /// Round 49 additive callback: tests whether a subject handle still exists
    /// for kind 0=Techno, 1=Anim, 2=Projectile(Bullet); returns 1 alive, 0
    /// gone, or a negative/refused status (2 no world, 7 over-depth/refused).
    /// Used by the auto script host's FrameEnd sweep over scripted handles only.
    /// </summary>
    public delegate* unmanaged[Cdecl]<IntPtr, uint, ulong, int> SubjectExists;
}

/// <summary>Property ids shared with the API schema (schema v0).</summary>
public static class OreoProperty
{
    public const int Type = 0;
    public const int Owner = 1;
    public const int Category = 2;
    public const int Health = 3;
    public const int Strength = 4;
    public const int HealthPercent = 5;
    public const int X = 6;
    public const int Y = 7;
    public const int Z = 8;
    public const int Cell = 9;
    public const int Mission = 12;
    public const int Target = 13;
    public const int Rank = 14;
    public const int Ammo = 16;
    public const int Cloaked = 25;
    public const int TypeNameHash = 26;
    /// <summary>
    /// Read-only house credit balance (append-only schema id 82; same numeric
    /// id as wasm-ext's house Money). Subject is a house reference
    /// (bit 47 + house registration index), not an object handle. Pending
    /// AddMoney commands are visible only after the safe-point drain.
    /// </summary>
    public const int Money = 82;
    public const int ArmorMultiplier = 38;
    public const int FirepowerMultiplier = 39;
    public const int SpeedMultiplier = 40;
    public const int ROFMultiplier = 41;
    public const int WeaponRangeMultiplier = 42;
    public const int WeaponRangeExtra = 43;
}

/// <summary>Action ids shared with the API schema (schema v0).</summary>
public static class OreoAction
{
    public const int FireWeapon = 1000;
    public const int LaunchSuperWeapon = 1001;
    public const int SpawnAnim = 1002;
    public const int AttachAnim = 1003;
    public const int Remove = 1004;
    public const int Kill = 1005;
    public const int Damage = 1006;
    public const int Heal = 1007;
    public const int CreateObject = 1008;
    public const int SetMission = 1009;
    public const int Teleport = 1010;
    public const int AddMoney = 1015;
    public const int AllowType = 1016;
    public const int SetOwner = 1017;
    public const int Modify = 1022;
    public const int SetVar = 1024;
    public const int DetonateWarhead = 1026;
    public const int Log = 1034;
    public const int Convert = 1035;
}

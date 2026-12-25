// RFC 0002 R29/G15 normal-consumer compile probe for generated primary handles.
// This file intentionally imports ONLY Oreo.Extensions (no Bindings / Inventory
// namespace, no host, port, proxy or static plumbing type). Every member below
// must compile and be publicly usable from a normal mod.
using Oreo.Extensions;

namespace PrimaryHandleCompileProbe;

internal static class ConsumerProbe
{
    /// <summary>Compiles only if every generated primary handle/property/factory is directly usable.</summary>
    internal static void Exercise(
        Techno tank,
        ObjectType indexObjectType,
        MapCell cell,
        ulong projectileSubject,
        ulong animSubject,
        ulong typeNameHash)
    {
        // Existing primary Techno gains only its non-duplicate generated fields.
        byte bodyFacing = tank.BodyFacing;
        bool cloak = tank.Cloak;

        // Existing ObjectType keeps FromIndex and gains FromTypeNameHash + factory-only reads.
        ObjectType fromIndex = ObjectType.FromIndex(1);
        bool sameIndex = fromIndex == indexObjectType && fromIndex.Equals(indexObjectType);
        int index = fromIndex.Index;
        ObjectType objectType = ObjectType.FromTypeNameHash(typeNameHash);
        ulong objectTypeHash = objectType.TypeNameHash;
        int cost = objectType.Cost;
        int points = objectType.Points;
        int objectTypeStrength = objectType.Strength;
        bool dontScore = objectType.DontScore;
        int objectTypeSpeed = objectType.Speed;
        int sight = objectType.Sight;
        int techLevel = objectType.TechLevel;
        bool insignificant = objectType.Insignificant;
        int passengers = objectType.Passengers;
        double sizeLimit = objectType.SizeLimit;

        // New primary handles built from a type-name hash.
        Weapon weapon = Weapon.FromTypeNameHash(typeNameHash);
        ulong weaponHash = weapon.TypeNameHash;
        int damage = weapon.Damage;
        int rangeLeptons = weapon.RangeLeptons;
        int rof = weapon.Rof;
        int weaponSpeed = weapon.Speed;
        int burst = weapon.Burst;
        int ambientDamage = weapon.AmbientDamage;
        int minimumRange = weapon.MinimumRangeLeptons;
        int radLevel = weapon.RadLevel;
        int noMoneyNoTalk = weapon.NoMoneyNoTalk;
        bool dontNeedMoney = weapon.DontNeedMoney;

        Warhead warhead = Warhead.FromTypeNameHash(typeNameHash);
        ulong warheadHash = warhead.TypeNameHash;
        double cellSpread = warhead.CellSpreadF64;
        double cellInset = warhead.CellInsetF32;
        double percentAtMax = warhead.PercentAtMaxF64;
        bool wall = warhead.Wall;
        bool wood = warhead.Wood;
        bool fire = warhead.Fire;
        bool penetratesBunker = warhead.PenetratesBunker;
        int infDeath = warhead.InfDeath;
        bool conventional = warhead.Conventional;
        bool rocker = warhead.Rocker;
        bool directRocker = warhead.DirectRocker;
        double proneDamage = warhead.ProneDamageF64;

        Art art = Art.FromTypeNameHash(typeNameHash);
        ulong artHash = art.TypeNameHash;
        bool cameo = art.Cameo;
        bool altCameo = art.AltCameo;

        // New primary handles built from a subject handle.
        Projectile projectile = Projectile.FromSubject(projectileSubject);
        ulong projectileKey = projectile.Subject;
        ulong sourceId = projectile.SourceId;
        ushort projectileSpeed = projectile.SpeedLeptonsPerFrame;
        bool tracksTarget = projectile.TracksTarget;
        bool onBridge = projectile.OnBridge;

        Anim anim = Anim.FromSubject(animSubject);
        ulong animKey = anim.Subject;
        uint drawFlags = anim.DrawFlags;
        int zAdjust = anim.ZAdjust;
        int effectiveEnd = anim.EffectiveEnd;
        int effectiveLoopEnd = anim.EffectiveLoopEnd;
        bool completed = anim.Completed;

        // Existing MapCell value struct gains factory-independent live cell reads.
        int finalTileIndex = cell.FinalTileIndex;
        byte finalSubTile = cell.FinalSubTile;
        byte level = cell.Level;
        byte landType = cell.LandType;
        byte slopeType = cell.SlopeType;
        byte templateHeight = cell.TemplateHeight;
        int heightInPixels = cell.HeightInPixels;
        bool groundWalkBlocked = cell.GroundWalkBlocked;
        bool overlayBlocks = cell.OverlayBlocks;
        bool outsidePlayfield = cell.OutsidePlayfield;
        byte zoneType = cell.ZoneType;
        bool baseGroundWalkBlocked = cell.BaseGroundWalkBlocked;
        bool baseBuildBlocked = cell.BaseBuildBlocked;
        byte baseLandType = cell.BaseLandType;
        bool hasBridgeDeck = cell.HasBridgeDeck;
        bool bridgeWalkable = cell.BridgeWalkable;
        bool bridgeTransition = cell.BridgeTransition;
        byte bridgeDeckLevel = cell.BridgeDeckLevel;
        uint bridgeFlags = cell.BridgeFlags;

        _ = bodyFacing;
        _ = cloak;
        _ = sameIndex;
        _ = index;
        _ = objectTypeHash;
        _ = cost;
        _ = points;
        _ = objectTypeStrength;
        _ = dontScore;
        _ = objectTypeSpeed;
        _ = sight;
        _ = techLevel;
        _ = insignificant;
        _ = passengers;
        _ = sizeLimit;
        _ = weaponHash;
        _ = damage;
        _ = rangeLeptons;
        _ = rof;
        _ = weaponSpeed;
        _ = burst;
        _ = ambientDamage;
        _ = minimumRange;
        _ = radLevel;
        _ = noMoneyNoTalk;
        _ = dontNeedMoney;
        _ = warheadHash;
        _ = cellSpread;
        _ = cellInset;
        _ = percentAtMax;
        _ = wall;
        _ = wood;
        _ = fire;
        _ = penetratesBunker;
        _ = infDeath;
        _ = conventional;
        _ = rocker;
        _ = directRocker;
        _ = proneDamage;
        _ = artHash;
        _ = cameo;
        _ = altCameo;
        _ = projectileKey;
        _ = sourceId;
        _ = projectileSpeed;
        _ = tracksTarget;
        _ = onBridge;
        _ = animKey;
        _ = drawFlags;
        _ = zAdjust;
        _ = effectiveEnd;
        _ = effectiveLoopEnd;
        _ = completed;
        _ = finalTileIndex;
        _ = finalSubTile;
        _ = level;
        _ = landType;
        _ = slopeType;
        _ = templateHeight;
        _ = heightInPixels;
        _ = groundWalkBlocked;
        _ = overlayBlocks;
        _ = outsidePlayfield;
        _ = zoneType;
        _ = baseGroundWalkBlocked;
        _ = baseBuildBlocked;
        _ = baseLandType;
        _ = hasBridgeDeck;
        _ = bridgeWalkable;
        _ = bridgeTransition;
        _ = bridgeDeckLevel;
        _ = bridgeFlags;
    }
}

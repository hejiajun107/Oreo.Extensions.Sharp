// RFC 0002 R29/G15 primary-handle closed-failure and handle-identity checks
// that need no live host (the full runtime/host proof belongs to the lead's
// exe/T1/T2 suite). Imports only Oreo.Extensions.
using System;
using Oreo.Extensions;

namespace PrimaryHandleCompileProbe;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static void Check(bool condition, string name)
    {
        if (condition) _passed++;
        else
        {
            _failed++;
            Console.Error.WriteLine($"FAIL: {name}");
        }
    }

    private static void Throws<T>(Action action, string name, string? contains = null) where T : Exception
    {
        try
        {
            action();
            _failed++;
            Console.Error.WriteLine($"FAIL: {name} (no {typeof(T).Name} thrown)");
        }
        catch (T ex)
        {
            if (contains is not null && !ex.Message.Contains(contains, StringComparison.Ordinal))
            {
                _failed++;
                Console.Error.WriteLine($"FAIL: {name} (message '{ex.Message}' lacks '{contains}')");
            }
            else _passed++;
        }
        catch (Exception ex)
        {
            _failed++;
            Console.Error.WriteLine($"FAIL: {name} (threw {ex.GetType().Name}: {ex.Message})");
        }
    }

    private static int Main()
    {
        const ulong hash = 0x0123_4567_89AB_CDEFUL;

        // Factory validation stays closed for zero keys.
        Throws<ArgumentOutOfRangeException>(() => Weapon.FromTypeNameHash(0UL), "Weapon.FromTypeNameHash(0)");
        Throws<ArgumentOutOfRangeException>(() => Warhead.FromTypeNameHash(0UL), "Warhead.FromTypeNameHash(0)");
        Throws<ArgumentOutOfRangeException>(() => Art.FromTypeNameHash(0UL), "Art.FromTypeNameHash(0)");
        Throws<ArgumentOutOfRangeException>(() => ObjectType.FromTypeNameHash(0UL), "ObjectType.FromTypeNameHash(0)");
        Throws<ArgumentOutOfRangeException>(() => Projectile.FromSubject(0UL), "Projectile.FromSubject(0)");
        Throws<ArgumentOutOfRangeException>(() => Anim.FromSubject(0UL), "Anim.FromSubject(0)");

        // Equality/hash/format: existing ObjectType.FromIndex semantics preserved,
        // new hash-bound handles distinguish differing hashes.
        ObjectType idx1 = ObjectType.FromIndex(3);
        ObjectType idx2 = ObjectType.FromIndex(3);
        Check(idx1 == idx2 && idx1.Equals(idx2), "ObjectType.FromIndex equality preserved");
        Check(idx1.GetHashCode() == 3 && idx1.ToString() == "ObjectType(3)", "ObjectType.FromIndex hash/format preserved");
        ObjectType h1 = ObjectType.FromTypeNameHash(hash);
        ObjectType h2 = ObjectType.FromTypeNameHash(hash);
        ObjectType h3 = ObjectType.FromTypeNameHash(hash + 1UL);
        Check(h1 == h2 && h1.Equals(h2), "ObjectType hash handle equality");
        Check(h1 != h3 && !h1.Equals(h3), "ObjectType differing hash handles are not equal");
        Check(h1 != idx1, "ObjectType hash handle is not equal to an index handle");
        Check(h1.TypeNameHash == hash && h1.ToString().Contains("0123456789ABCDEF", StringComparison.Ordinal), "ObjectType hash key exposed");
        Check(Weapon.FromTypeNameHash(hash) == Weapon.FromTypeNameHash(hash), "Weapon factory equality");
        Check(Weapon.FromTypeNameHash(hash) != Weapon.FromTypeNameHash(hash + 1UL), "Weapon factory inequality");
        Check(Weapon.FromTypeNameHash(hash).TypeNameHash == hash, "Weapon.TypeNameHash");
        Check(Projectile.FromSubject(42UL).Subject == 42UL, "Projectile.Subject");
        Check(Anim.FromSubject(43UL).Subject == 43UL, "Anim.Subject");
        Check(MapCell.At(3, 4) == MapCell.At(3, 4), "MapCell equality preserved");
        Check(MapCell.At(3, 4) != MapCell.At(4, 3), "MapCell inequality preserved");

        // Unbound/default handles fail closed with a clear message, never a fake default.
        Throws<InvalidOperationException>(() => _ = default(Weapon).Damage, "default Weapon.Damage", "unbound");
        Throws<InvalidOperationException>(() => _ = default(Warhead).Wall, "default Warhead.Wall", "unbound");
        Throws<InvalidOperationException>(() => _ = default(Art).Cameo, "default Art.Cameo", "unbound");
        Throws<InvalidOperationException>(() => _ = default(Projectile).SourceId, "default Projectile.SourceId", "unbound");
        Throws<InvalidOperationException>(() => _ = default(Anim).Completed, "default Anim.Completed", "unbound");
        Throws<InvalidOperationException>(() => _ = default(ObjectType).Cost, "default ObjectType.Cost", "FromTypeNameHash");
        Throws<InvalidOperationException>(() => _ = ObjectType.FromIndex(1).Cost, "FromIndex ObjectType.Cost", "FromTypeNameHash");
        Throws<InvalidOperationException>(() => _ = default(Techno).BodyFacing, "default Techno.BodyFacing", "not bound");
        // No host bound in this probe: the internal runtime fails closed through the frozen message.
        Throws<InvalidOperationException>(() => _ = MapCell.At(0, 0).LandType, "hostless MapCell.LandType", "failed: the host rejected the read");

        Console.WriteLine($"primary-handle probe: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }
}

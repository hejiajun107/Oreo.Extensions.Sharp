using System;
using System.Collections.Generic;

namespace Oreo.Extensions;

/// <summary>
/// Round 47 generated script-name registry. The package's generated
/// OreoExtInitialize registers every concrete <see cref="OreoScript"/> with an
/// <see cref="OreoScriptAttribute"/> (name -> factory) without reflection;
/// ScriptManager.SyncFromRules resolves the type's INI Scripts= names here
/// when no local BindScript factory exists. First registration wins so two
/// packs referencing the same script assembly do not fault initialization.
/// </summary>
public static class OreoScriptRegistry
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, Func<OreoScript>> Factories = new(StringComparer.Ordinal);

    /// <summary>Registers a generated factory. Empty names and null factories are rejected; an existing name is kept.</summary>
    public static void Register(string name, Func<OreoScript> factory)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(factory);
        lock (Gate)
        {
            Factories.TryAdd(name, factory);
        }
    }

    public static bool TryGetFactory(string name, out Func<OreoScript>? factory)
    {
        lock (Gate)
        {
            return Factories.TryGetValue(name, out factory);
        }
    }

    public static int Count
    {
        get
        {
            lock (Gate)
            {
                return Factories.Count;
            }
        }
    }
}

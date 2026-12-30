using System;
using System.Collections.Generic;

namespace Cognify.Core;

/// <summary>
/// ROUND 36 — the fleet contract, owned by Core. The fleet itself (fifty
/// micro-modules + the with_* builder surface) moved to the OPTIONAL
/// Cognify.Extension.Addons assembly; core keeps only this shape so a
/// mind built without the addons is honest and complete: the band consults
/// an empty fleet and <c>mind.StatsSnapshot()["fleet_modules"]</c> is 0.
/// A fleet module is a trigger plus an honest reply; the mind's band
/// consults the fleet only when nothing else answered (no dialogue, no
/// knowledge lookup, no arithmetic), so fleet modules are last-resort
/// helpers, never overrides.
/// </summary>
public interface IMicroFleetModule
{
    /// <summary>The module's name (shows up in the response note "fleet:name").</summary>
    string Name { get; }

    /// <summary>Does the (lowercased) input trigger this module?</summary>
    bool Matches(string low);

    /// <summary>The reply, or null when this module has nothing honest to say.</summary>
    string? Reply(string raw, Mind mind);
}

/// <summary>
/// Ordered fleet runner owned by the mind: the first module whose trigger
/// matches and that has a reply for this turn wins. The addons builder
/// (<c>Cognify.Extension.Addons.FleetMindBuilder</c>) attaches its modules
/// after Build(); core never constructs fleet modules itself.
/// </summary>
public sealed class MindFleet
{
    private readonly List<IMicroFleetModule> _modules = new();

    public void Add(IMicroFleetModule module) => _modules.Add(module);

    public void AddRange(IEnumerable<IMicroFleetModule> modules)
    {
        foreach (var m in modules) _modules.Add(m);
    }

    public int Count => _modules.Count;

    public (string Reply, string Module)? TryRespond(Mind mind, string raw)
    {
        var low = (raw ?? "").ToLowerInvariant();
        foreach (var module in _modules)
        {
            if (!module.Matches(low)) continue;
            var reply = module.Reply(raw ?? "", mind);
            if (reply is not null) return (reply, module.Name);
        }
        return null;
    }
}

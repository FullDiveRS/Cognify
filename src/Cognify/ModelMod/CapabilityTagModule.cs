using System;
using System.Collections.Generic;
using System.Linq;

namespace Cognify.ModelMod;

/// <summary>
/// ROUND 36 — Add(ModuleName) for an EXISTING model file: write the
/// capability's cognify.* metadata keys onto the file so the modified
/// model CARRIES the module spec. The keys match the GGUF exporter's
/// dialect (cognify.&lt;module&gt;.enabled, cognify.thinking.ceiling, …),
/// so a serving stack that reads cognify.* metadata gets the same
/// contract whether the file was exported from a mind or modified by
/// MindModifier. Honest metadata surgery: no weights are invented.
/// </summary>
public sealed class CapabilityTagModule : ModelModule
{
    private readonly string _module;
    private readonly Dictionary<string, string> _spec;

    public CapabilityTagModule(string module, IEnumerable<KeyValuePair<string, string>>? spec = null)
    {
        _module = (module ?? throw new ArgumentNullException(nameof(module)))
            .Trim().ToLowerInvariant().Replace(" ", "_");
        _spec = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (spec is not null)
            foreach (var (k, v) in spec) _spec[k] = v;
    }

    public override string Name() => $"add_{_module}";

    public override string Describe()
    {
        var extra = string.Join(", ", _spec.OrderBy(kv => kv.Key)
            .Select(kv => $"{kv.Key}={kv.Value}"));
        return $"add {_module} module to the file's cognify.* metadata" +
               (extra.Length > 0 ? $" ({extra})" : "");
    }

    public override string Apply(SafeTensorFile model, Dictionary<string, object> ctx)
    {
        var added = new List<string> { $"cognify.{_module}.enabled=true" };
        model.Metadata[$"cognify.{_module}.enabled"] = "true";
        foreach (var (key, value) in _spec.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            model.Metadata[$"cognify.{_module}.{key}"] = value;
            added.Add($"cognify.{_module}.{key}={value}");
        }
        var previous = model.Metadata.TryGetValue("cognify.modules.added", out var pv)
            ? pv : "";
        var merged = previous.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Concat(new[] { _module });
        model.Metadata["cognify.modules.added"] =
            string.Join(",", merged.Distinct());
        ctx["capability_tag"] = new Dictionary<string, object>
        { ["module"] = _module, ["keys"] = added };
        return $"[{Name()}] {_module} tagged onto cognify.* metadata ({string.Join(", ", added)})";
    }
}

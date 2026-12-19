using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Btd6Mcp.Core.Contract;

namespace Btd6Mcp.Core.Plans;

/// <summary>The outcome of <see cref="PlanCatalog.Resolve"/>.</summary>
public sealed record ResolveResult(bool UnknownPlan, IReadOnlyList<ArgError> Errors, BoundPlan? Plan);

/// <summary>
/// Every Plan the 30 tools need (design §3), by name. Each Plan is a pure iterator over
/// <see cref="PlanContext"/>: it reads observations and yields steps; game calls go through the
/// GatedWorld. Adding a Plan here is all it takes for the Dispatcher to screen-check, gate,
/// deadline, ticket and envelope it.
/// </summary>
public sealed class PlanCatalog
{
    private readonly Dictionary<string, PlanSpec> _byName;

    public PlanCatalog() : this(MatchPlans.All().Concat(MenuPlans.All()).Concat(PurchasePlans.All())) { }

    public PlanCatalog(IEnumerable<PlanSpec> plans)
    {
        All = plans.ToList();
        _byName = All.ToDictionary(p => p.Name, StringComparer.Ordinal);
    }

    public IReadOnlyList<PlanSpec> All { get; }

    public PlanSpec? Find(string name) => _byName.TryGetValue(name, out var p) ? p : null;

    public ResolveResult Resolve(string name, JsonObject? args)
    {
        if (!_byName.TryGetValue(name, out var spec))
            return new ResolveResult(true, Array.Empty<ArgError>(), null);
        var reader = new ArgReader(args);
        var deadline = spec.DeadlineSec;
        if (spec.MaxTimeoutSec is { } max)
            deadline = reader.Number("timeoutSec", min: 1, max: max) ?? deadline;
        var run = spec.Bind(reader);
        if (!reader.Ok || run is null) return new ResolveResult(false, reader.Errors, null);
        return new ResolveResult(false, Array.Empty<ArgError>(), new BoundPlan(spec, run, deadline));
    }

    // ---- shared by the Plan files ----

    internal static readonly IReadOnlyList<string> InMatch = new[] { ScreenIds.InMatch };

    internal static JsonObject Ex(params (string Key, JsonNode? Value)[] kv)
    {
        var o = new JsonObject();
        foreach (var (k, v) in kv) o[k] = v;
        return o;
    }

    internal static JsonObject Pos(WorldPosition p) => new() { ["x"] = p.X, ["y"] = p.Y };

    internal static JsonObject Pos(double x, double y) => new() { ["x"] = x, ["y"] = y };

    internal static JsonArray Positions(IEnumerable<WorldPosition> ps)
    {
        var a = new JsonArray();
        foreach (var p in ps) a.Add(Pos(p));
        return a;
    }
}

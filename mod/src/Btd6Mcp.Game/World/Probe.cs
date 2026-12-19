using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Btd6Mcp.Core.Contract;

namespace Btd6Mcp.Game.World;

/// <summary>One interop member a capability needs, checked by reflection.</summary>
/// <param name="Type">The interop type that should declare the member.</param>
/// <param name="Member">Its name (written with <c>nameof</c>, so a rename also breaks the build).</param>
/// <param name="Arity">For a method: the parameter count the call site uses; null to skip the check.</param>
internal sealed record Need(Type Type, string Member, int? Arity = null, string? Unmet = null)
{
    public static Need Of<T>(string member, int? arity = null) => new(typeof(T), member, arity);

    /// <summary>For a static class, which cannot be a type argument.</summary>
    public static Need OfStatic(Type type, string member, int? arity = null) => new(type, member, arity);

    /// <summary>A need nothing in the interop meets yet: the capability is always degraded with this reason.</summary>
    public static Need Unmapped(string reason) => new(typeof(object), "", null, reason);

    /// <summary>Null when the member is there, else why not.</summary>
    public string? Check()
    {
        if (Unmet != null) return Unmet;
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                 BindingFlags.Static | BindingFlags.FlattenHierarchy;
        MemberInfo[] found;
        try
        {
            found = Type.GetMember(Member, all);
        }
        catch (Exception e)
        {
            return $"{Type.Name}.{Member}: {e.GetType().Name}";
        }
        if (found.Length == 0) return $"{Type.Name}.{Member} not found";
        if (Arity is int n && found.OfType<MethodInfo>().Any() &&
            !found.OfType<MethodInfo>().Any(m => m.GetParameters().Length == n))
            return $"{Type.Name}.{Member} has no overload with {n} parameters";
        return null;
    }
}

/// <summary>A capability (a lens or primitive, design §1.1) and the interop members it needs.</summary>
internal sealed record CapabilitySpec(string Name, IReadOnlyList<Need> Needs);

/// <summary>
/// Probe (design §1.1, from alt-2): every lens and primitive declares what it needs; this checks
/// all of it by reflection at startup and again at each Match start. A missing member degrades
/// that one capability with a reason; the rest keep working.
/// </summary>
internal static class ProbeRunner
{
    public static Capabilities Run(IEnumerable<CapabilitySpec> specs)
    {
        var entries = new Dictionary<string, CapabilityStatus>();
        foreach (var spec in specs)
        {
            string? reason = null;
            foreach (var need in spec.Needs)
            {
                reason = need.Check();
                if (reason != null) break;
            }
            entries[spec.Name] = reason == null ? CapabilityStatus.Ok : CapabilityStatus.Degraded(reason);
        }
        return new Capabilities(entries);
    }

    /// <summary>Capability names (design §2.1 <c>hello.capabilities</c>).</summary>
    public static string Lens(string lens) => "lens." + lens;

    public static string Prim(string primitive, string? variant = null) =>
        variant == null ? "prim." + primitive : "prim." + primitive + "." + variant;
}

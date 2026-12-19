using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Btd6Mcp.Core.Contract;

namespace Btd6Mcp.Core.Plans;

/// <summary>A Plan's Slot (GLOSSARY): one Exclusive Action or Purchase at a time; Reads and Waits are Shared.</summary>
public enum Slot { Shared, Exclusive }

/// <summary>
/// One Plan in the <see cref="PlanCatalog"/>: its effect class, the Screens it may start on, the
/// capabilities it needs, and how to bind its arguments into a runnable iterator.
/// </summary>
public sealed class PlanSpec
{
    public PlanSpec(
        string name,
        PlanKind kind,
        IReadOnlyList<string>? requiredScreens,
        IReadOnlyList<string> needs,
        double deadlineSec,
        JsonObject exampleArgs,
        Func<ArgReader, Func<PlanContext, IEnumerable<Step>>?> bind,
        bool stayOnRequiredScreen = false,
        bool allowsPopup = false,
        bool survivesMatchChange = false,
        double? maxTimeoutSec = null)
    {
        MaxTimeoutSec = maxTimeoutSec;
        Name = name;
        Kind = kind;
        RequiredScreens = requiredScreens;
        Needs = needs;
        DeadlineSec = deadlineSec;
        ExampleArgs = exampleArgs;
        Bind = bind;
        StayOnRequiredScreen = stayOnRequiredScreen;
        AllowsPopup = allowsPopup;
        SurvivesMatchChange = survivesMatchChange;
    }

    public string Name { get; }
    public PlanKind Kind { get; }

    /// <summary>Screens the Plan may start on; null means any Screen.</summary>
    public IReadOnlyList<string>? RequiredScreens { get; }

    /// <summary>Capabilities ("lens.x", "prim.X") the Plan cannot run without.</summary>
    public IReadOnlyList<string> Needs { get; }

    /// <summary>Default deadline; Plans with a <c>timeoutSec</c> argument override it.</summary>
    public double DeadlineSec { get; }

    /// <summary>Valid arguments, for documentation and for tests that run every Plan.</summary>
    public JsonObject ExampleArgs { get; }

    /// <summary>Parses args (errors go to the reader) and returns the iterator factory.</summary>
    public Func<ArgReader, Func<PlanContext, IEnumerable<Step>>?> Bind { get; }

    /// <summary>Every observation inside the Plan fails wrong_screen if the Screen left <see cref="RequiredScreens"/>.</summary>
    public bool StayOnRequiredScreen { get; }

    /// <summary>The Plan may start with a popup open (press_popup).</summary>
    public bool AllowsPopup { get; }

    /// <summary>Not cancelled when the Match restarts or is quit (restart, quit themselves).</summary>
    public bool SurvivesMatchChange { get; }

    /// <summary>When set, the Plan takes a <c>timeoutSec</c> argument up to this, which becomes its deadline.</summary>
    public double? MaxTimeoutSec { get; }

    public Slot Slot => Kind is PlanKind.Action or PlanKind.Purchase ? Slot.Exclusive : Slot.Shared;
}

/// <summary>A resolved Plan with bound arguments, ready to submit.</summary>
public sealed record BoundPlan(PlanSpec Spec, Func<PlanContext, IEnumerable<Step>> Run, double DeadlineSec);

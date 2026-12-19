using System;
using System.Collections.Generic;
using System.Text;
using Btd6Mcp.Core.Contract;
using UnityEngine;
using UnityEngine.UI;

namespace Btd6Mcp.Game.World;

/// <summary>
/// The <c>ui(path?)</c> lens: the active Screen's buttons with their GameObject paths, labels and
/// whether they can be pressed. Purchase Plans read the buy buttons here (UiPaths), and the
/// debug tool <c>ui_inspect</c> uses it to pin research §4 Q18-21.
/// </summary>
public sealed partial class GameWorld
{
    private const int MaxButtons = 400;

    private static IEnumerable<CapabilitySpec> UiNeeds()
    {
        yield return Spec(ProbeRunner.Lens(Lenses.Ui),
            Need.Of<Button>(nameof(Button.onClick)),
            Need.Of<Selectable>(nameof(Selectable.IsInteractable), 0));
    }

    private UiView ReadUi(string? root)
    {
        var buttons = new List<UiButton>();
        foreach (var b in UnityEngine.Object.FindObjectsOfType<Button>())
        {
            if (b == null || !b.gameObject.activeInHierarchy) continue;
            var path = PathOf(b.transform);
            if (!string.IsNullOrEmpty(root) && !path.StartsWith(root, StringComparison.Ordinal)) continue;
            buttons.Add(new UiButton(path, LabelOf(b), b.IsInteractable()));
            if (buttons.Count >= MaxButtons) break;
        }
        buttons.Sort((a, c) => string.CompareOrdinal(a.Path, c.Path));
        return new UiView(root, buttons);
    }

    /// <summary>A GameObject's path from its scene root, "/Root/Child/Button", the form GameObject.Find takes.</summary>
    internal static string PathOf(Transform t)
    {
        var parts = new List<string>();
        for (var cur = t; cur != null; cur = cur.parent)
            parts.Add(cur.gameObject.name);
        parts.Reverse();
        var sb = new StringBuilder();
        foreach (var p in parts) sb.Append('/').Append(p);
        return sb.ToString();
    }
}

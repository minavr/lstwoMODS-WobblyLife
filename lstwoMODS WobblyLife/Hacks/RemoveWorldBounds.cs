using System.Collections.Generic;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_WobblyLife.UI.TabMenus;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

/// <summary>
/// Disables the invisible world-boundary barrier ringing WobblyIsland so the player can sail/walk
/// into open ocean past the map edge. Toggle off restores it.
///
/// There is NO scripted/named barrier in Game.dll (exhaustive class-name, string-literal and tag
/// greps came up empty), so this is purely a runtime Collider heuristic — no Harmony patch and no
/// game-class hook. The world wall is a passive, scene-authored static Collider: it is non-trigger,
/// invisible (no enabled Renderer on it or its parents) and sits out at the map perimeter
/// (MapCamera's map half-extent is ~2000 units; the wall pieces are large/edge-placed). We disable
/// only colliders matching ALL of those traits, and cache exactly what we turned off so the toggle
/// can re-enable precisely those colliders (nothing is lost permanently).
/// </summary>
public class RemoveWorldBounds : BaseHack
{
    public override string Name => "(azza) Remove World Bounds";

    public override string Description =>
        "Disables the invisible world-boundary wall around the island so you can sail into open " +
        "ocean past the map edge. Toggle off (or leave the world) to restore it. Detection is " +
        "heuristic (the barrier has no name/tag in the game code); use Re-scan if a wall segment " +
        "streamed in after you toggled on. Solo / local only.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    // The island scene; only act here (matches FloodMod gating). Out in space / menus there is no wall.
    private const string IslandScene = "WobblyIsland";

    // Perimeter heuristic thresholds.
    // A boundary wall is a long, thin ring piece, so at least one horizontal bounds dimension is huge.
    private const float WallSpanThreshold = 800f;
    // MapCamera's confirmed map half-extent is ~2000 units; treat colliders whose horizontal distance
    // from the player/centre reference is near/beyond that as perimeter pieces.
    private const float EdgeDistanceThreshold = 1700f;

    private Toggle toggle;
    private Text statusLabel;

    // Whether the bounds are currently removed.
    private static bool removed;
    // Exactly the colliders we disabled, so Restore re-enables only those.
    private static readonly List<Collider> disabledColliders = new();

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        toggle = ui.CreateToggle(
            "lstwo.RemoveWorldBounds.Toggle",
            "Remove World Bounds",
            OnToggle,
            removed);

        ui.AddSpacer(6);

        ui.CreateButton("Re-scan", () =>
        {
            // Only meaningful while removed: re-runs the scan to catch wall segments that streamed in.
            if (!removed)
            {
                SetStatus("Toggle on first, then Re-scan to catch any new wall segments.");
                return;
            }

            var added = ScanAndDisable();
            SetStatus(added > 0
                ? $"Re-scan disabled {added} more piece(s). Total: {CountAlive()}."
                : $"Re-scan found nothing new. Total disabled: {CountAlive()}.");
        }, "lstwo.RemoveWorldBounds.Rescan", null, 256, 32);

        ui.AddSpacer(6);

        statusLabel = ui.CreateLabel("");

        ui.AddSpacer(6);

        SyncStatus();
    }

    private void OnToggle(bool value)
    {
        if (value)
        {
            Remove();
        }
        else
        {
            Restore();
        }
    }

    private void Remove()
    {
        if (SceneManager.GetActiveScene().name != IslandScene)
        {
            removed = false;
            SetToggle(false);
            SetStatus($"Not on the island ({IslandScene}) — nothing to remove here.");
            return;
        }

        // Fresh removal: clear any stale handles and rescan.
        disabledColliders.Clear();
        removed = true;

        var count = ScanAndDisable();
        SetStatus(count > 0
            ? $"Removed world bounds: disabled {count} barrier collider(s). " +
              "Use Re-scan if you still hit a wall."
            : "No matching boundary colliders found. Sail toward the edge and hit Re-scan.");
    }

    private void Restore()
    {
        var restoredCount = 0;
        foreach (var c in disabledColliders)
        {
            if (c != null)
            {
                c.enabled = true;
                restoredCount++;
            }
        }

        disabledColliders.Clear();
        removed = false;

        SetStatus(restoredCount > 0
            ? $"Restored world bounds ({restoredCount} collider(s) re-enabled)."
            : "World bounds restored.");
    }

    /// <summary>
    /// Scans all scene colliders and disables any that look like the invisible perimeter wall, adding
    /// each newly-disabled one to <see cref="disabledColliders"/>. Returns how many it disabled THIS call.
    /// Safe to call repeatedly (already-disabled / already-tracked colliders are skipped).
    /// </summary>
    private int ScanAndDisable()
    {
        var colliders = Object.FindObjectsOfType<Collider>();
        if (colliders == null || colliders.Length == 0)
        {
            return 0;
        }

        // Centre reference: prefer the local player's position, fall back to scene origin's XZ.
        var haveCentre = TryGetPlayerPosition(out var centre);

        var newlyDisabled = 0;

        foreach (var c in colliders)
        {
            if (c == null || !c.enabled || disabledColliders.Contains(c))
            {
                continue;
            }

            // (a) Leave all triggers alone — water triggers, mission triggers, interaction zones, etc.
            if (c.isTrigger)
            {
                continue;
            }

            // (b) Must be invisible: no enabled Renderer on the object, its parents, or its children.
            //     This protects visible terrain, buildings, props from ever being disabled.
            if (HasVisibleRenderer(c))
            {
                continue;
            }

            // (c) Must be a perimeter piece: either a long thin wall (huge horizontal span) or
            //     positioned out near the map edge relative to the centre reference.
            var bounds = c.bounds;
            var isLargeSpan = bounds.size.x > WallSpanThreshold || bounds.size.z > WallSpanThreshold;

            var isAtEdge = false;
            if (haveCentre)
            {
                var dx = bounds.center.x - centre.x;
                var dz = bounds.center.z - centre.z;
                var horizDist = Mathf.Sqrt(dx * dx + dz * dz);
                isAtEdge = horizDist > EdgeDistanceThreshold;
            }

            if (!isLargeSpan && !isAtEdge)
            {
                continue;
            }

            c.enabled = false;
            disabledColliders.Add(c);
            newlyDisabled++;
        }

        return newlyDisabled;
    }

    /// <summary>
    /// True if this collider's object, any parent, or any child has an enabled Renderer (i.e. it is
    /// visible geometry and must NOT be treated as the invisible barrier).
    /// </summary>
    private static bool HasVisibleRenderer(Collider c)
    {
        // GetComponentInParent / InChildren include the object itself.
        var parentRenderer = c.GetComponentInParent<Renderer>();
        if (parentRenderer != null && parentRenderer.enabled)
        {
            return true;
        }

        var childRenderer = c.GetComponentInChildren<Renderer>();
        if (childRenderer != null && childRenderer.enabled)
        {
            return true;
        }

        return false;
    }

    private static bool TryGetPlayerPosition(out Vector3 position)
    {
        position = Vector3.zero;

        if (!GameInstance.InstanceExists)
        {
            return false;
        }

        var controller = GameInstance.Instance.GetFirstLocalPlayerController();
        if (controller == null)
        {
            return false;
        }

        var playerRef = new PlayerRef();
        playerRef.SetPlayerController(controller);

        var character = playerRef.Character;
        if (character == null)
        {
            return false;
        }

        position = character.GetPlayerPosition();
        return true;
    }

    private static int CountAlive()
    {
        var alive = 0;
        foreach (var c in disabledColliders)
        {
            if (c != null)
            {
                alive++;
            }
        }
        return alive;
    }

    private void SetStatus(string text)
    {
        if (statusLabel != null)
        {
            statusLabel.text = text;
        }
    }

    private void SetToggle(bool value)
    {
        if (toggle != null && toggle.isOn != value)
        {
            // Reflect state without re-firing OnToggle.
            toggle.SetIsOnWithoutNotify(value);
        }
    }

    /// <summary>Sync the toggle + status label to the current static state.</summary>
    private void SyncStatus()
    {
        SetToggle(removed);

        if (removed)
        {
            SetStatus($"World bounds removed ({CountAlive()} collider(s) disabled).");
        }
        else
        {
            SetStatus("World bounds intact. Toggle on to sail past the map edge.");
        }
    }

    public override void RefreshUI()
    {
        SyncStatus();
    }

    public override void Update()
    {
        // No per-frame work needed: Collider.enabled toggles are sticky until restored.
    }
}

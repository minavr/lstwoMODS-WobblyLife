using System.Collections.Generic;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

/// <summary>
/// Disables the invisible world-boundary barrier ringing WobblyIsland so the player can sail/walk
/// into open ocean past the map edge. Toggle off restores it.
///
/// There is NO scripted/named barrier component, tag, or dedicated collision layer in EITHER game
/// decompile (0.9.6.5 reference and 1.0.0.3 live) — exhaustive class-name / string / tag greps came
/// up empty, and the "Invisible" Unity layer is a render-CULLING layer, not a collision/barrier
/// layer, so it must NOT be keyed off. The wall is therefore plain scene-authored static collider
/// geometry, and this mod stays a runtime Collider heuristic (no Harmony patch, no game-class hook).
///
/// Robust detection (the tightening over the old loose OR-based scan): a candidate must satisfy ALL
/// of these, combined with logical AND, not OR:
///   • non-trigger (skip water/mission/interaction trigger volumes),
///   • invisible (no enabled Renderer on self, parents, or children — protects all visible geometry),
///   • a WALL SHAPE: tall (bounds.size.y large) AND a long-thin horizontal panel (one horizontal axis
///     very long, the other thin), OR a single enormous map-spanning ring piece, and
///   • a RING POSITION measured from the WORLD ORIGIN XZ (NOT the player — the player can be parked at
///     the very edge, which breaks any player-relative distance test). The island is origin-centred and
///     MapCamera.MaxXZ = 2000f is the map half-extent, so a real edge wall's centre sits ~2000 from the
///     origin; a full map-spanning ring piece is accepted regardless of centre.
/// These AND-filters keep the flat ocean-floor plane (sea level y≈6.5) and stray large props from ever
/// being disabled. We cache exactly the colliders we turned off so Restore re-enables precisely those
/// (nothing is lost permanently). Solo / local only — this edits local-client physics colliders.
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
    // GameInstance.GetActiveLoadScene() == LoadScene.WobblyIsland (==1) is the island, as a second gate.
    private const int IslandLoadScene = 1;

    // ---- Robust perimeter heuristic ----------------------------------------------------------------
    // The island is centred on the WORLD ORIGIN, and MapCamera's confirmed map half-extent is
    // MapCamera.MaxXZ = 2000f (private const). The invisible wall therefore rings the origin at roughly
    // |x|,|z| ~= 2000. We test distance from the ORIGIN (not the player — the player can be parked right
    // at the edge, which breaks any player-relative distance test) AND require a wall shape, so we never
    // catch the flat ocean floor or stray near-island props.

    // Documented map half-extent (MapCamera.MaxXZ). Hardcoded because that field is a private const.
    private const float MapHalfExtent = 2000f;

    // A wall piece sits in a band around the perimeter: from comfortably inside the extent out to a
    // generous margin past it. This excludes everything on/near the island interior.
    private const float MinRingDistance = 1500f; // inside the 2000 extent, to catch slightly-inset walls
    private const float MaxRingDistance = 4000f; // ignore anything absurdly far (other scenes / junk)

    // A wall is TALL...
    private const float MinWallHeight = 30f;
    // ...and LONG in one horizontal axis while comparatively THIN in the other (a long flat panel),
    // OR an enormous single-piece ring spanning the whole map.
    private const float MinWallLength = 500f;  // the long axis of a wall panel
    private const float MaxWallThickness = 150f; // the short (thickness) axis of a wall panel
    private const float RingSpan = 2f * MapHalfExtent * 0.9f; // ~3600: a single ring piece covers the map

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
        if (!OnIsland())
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
        var colliders = UnityEngine.Object.FindObjectsOfType<Collider>();
        if (colliders == null || colliders.Length == 0)
        {
            return 0;
        }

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

            // (c) Must look like the perimeter wall: BOTH ring-position AND wall-shape must hold.
            if (!IsPerimeterWall(c.bounds))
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
    /// Robust perimeter-wall test. Returns true only when a (non-trigger, invisible) collider both
    /// SITS in the perimeter ring around the WORLD ORIGIN and has a WALL SHAPE. Centring on the origin
    /// (not the player) is the key fix: the island is origin-centred and MapCamera.MaxXZ = 2000f gives
    /// the ring radius, so this is stable even when the player is parked against the edge. Requiring a
    /// wall shape (tall + a long thin panel, or one enormous map-spanning ring piece) keeps the flat
    /// ocean-floor plane (sea level y≈6.5) and stray large props from being disabled.
    /// </summary>
    private static bool IsPerimeterWall(Bounds bounds)
    {
        var size = bounds.size;

        // Wall must be TALL — the ocean floor plane is flat (tiny y), so this excludes it.
        if (size.y < MinWallHeight)
        {
            return false;
        }

        // Wall SHAPE: a long thin panel (one horizontal axis very long, the other comparatively thin),
        // OR a single enormous ring piece that spans nearly the whole map in both horizontal axes.
        var longThinPanel =
            (size.x >= MinWallLength && size.z <= MaxWallThickness) ||
            (size.z >= MinWallLength && size.x <= MaxWallThickness);
        var fullRingPiece = size.x >= RingSpan && size.z >= RingSpan;

        if (!longThinPanel && !fullRingPiece)
        {
            return false;
        }

        // A full-map ring piece is, by definition, the perimeter — accept it regardless of centre.
        if (fullRingPiece)
        {
            return true;
        }

        // Otherwise the panel must sit in the perimeter RING band measured from the world origin (XZ).
        // (Distance from a panel's CENTRE to the origin lands ~MapHalfExtent for a real edge wall.)
        var horizDist = Mathf.Sqrt(bounds.center.x * bounds.center.x + bounds.center.z * bounds.center.z);
        return horizDist >= MinRingDistance && horizDist <= MaxRingDistance;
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

    /// <summary>
    /// True when we are on WobblyIsland. Gates on the active scene name (matches FloodMod) and, when
    /// GameInstance is up, also on GetActiveLoadScene() == LoadScene.WobblyIsland (==1). Out in Space or
    /// in menus there is no perimeter wall, so we never scan/disable there.
    /// </summary>
    private static bool OnIsland()
    {
        if (SceneManager.GetActiveScene().name == IslandScene)
        {
            return true;
        }

        try
        {
            if (GameInstance.InstanceExists &&
                (int)GameInstance.Instance.GetActiveLoadScene() == IslandLoadScene)
            {
                return true;
            }
        }
        catch
        {
            // Defensive: never throw out of a UI handler.
        }

        return false;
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

using System;
using System.Collections.Generic;
using System.Linq;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_WobblyLife.Hacks.ESP;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace lstwoMODS_WobblyLife.Hacks;

/// <summary>
/// Universal ESP — through-wall markers (boxes / lines / labels) for collectible &amp;
/// mission objects: Presents, Treasure spots, Museum Artifacts, and Fish.
///
/// Reuses the shared ESP infrastructure unchanged: each category drives a dedicated
/// <see cref="GameObjectTracker"/> registered in <see cref="ESPManager"/>; the existing
/// <see cref="ESPDrawer"/> (auto-attached to Camera.main) already draws any tracked
/// GameObject's box/line/text exactly like Vehicle ESP. The only shared-infra change is
/// the four additive trackers in ESPManager — Vehicle/Player ESP are untouched.
///
/// Population mechanism = a throttled (~0.5s) strongly-typed FindObjectsOfType scan,
/// mirroring ComponentESPMod / MuseumManager. All four target types (Present, TreasureSpot,
/// MuseumArtifact, FishingFish) exist in the 0.9.6.5 compile reference AND live 1.0.0.3,
/// so they are named directly with NO reflection. Scan covers every category uniformly;
/// FishingFish has no lifecycle hooks, so a scan (not a Harmony patch) is required anyway.
/// The Harmony id is "NotAzza.universalesp" per spec, but no patches are registered — the
/// scan-only design needs none, which keeps it the safest option (nothing patched into a
/// game loop). Transpilers are never used.
/// </summary>
public class UniversalESP : BaseHack
{
    public override string Name => "(azza) Universal ESP";

    public override string Description =>
        "ESP / through-wall markers for collectible & mission objects: Presents, Treasure Spots, " +
        "Museum Artifacts, and Fish. Per-category toggles for boxes, lines and labels, reusing the " +
        "shared ESP infrastructure (same look as Vehicle ESP). Note: Fish are transient objects that " +
        "only exist while one is on a fishing line, so the Fish category marks the fish currently " +
        "being caught rather than fish in the water.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    // ~0.5s scan throttle (FindObjectsOfType is expensive), matching ComponentESPMod.
    private const float ScanInterval = 0.5f;
    private float _scanTimer;

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Presents</b>");
        ui.CreateToggle("lstwo.UniversalESP.Present.Enabled", "Enable Present ESP",
            b => ESPManager.presentTracker.draw = b);
        ui.CreateToggle("lstwo.UniversalESP.Present.DrawLines", "Draw Lines",
            b => ESPManager.presentTracker.drawLines = b);
        ui.CreateToggle("lstwo.UniversalESP.Present.DrawBoxes", "Draw Boxes",
            b => ESPManager.presentTracker.drawBoxes = b);
        ui.CreateToggle("lstwo.UniversalESP.Present.DrawText", "Draw Text",
            b => ESPManager.presentTracker.drawText = b);

        ui.AddSpacer(12);

        ui.CreateLabel("<b>Treasure Spots</b>");
        ui.CreateToggle("lstwo.UniversalESP.Treasure.Enabled", "Enable Treasure ESP",
            b => ESPManager.treasureTracker.draw = b);
        ui.CreateToggle("lstwo.UniversalESP.Treasure.DrawLines", "Draw Lines",
            b => ESPManager.treasureTracker.drawLines = b);
        ui.CreateToggle("lstwo.UniversalESP.Treasure.DrawBoxes", "Draw Boxes",
            b => ESPManager.treasureTracker.drawBoxes = b);
        ui.CreateToggle("lstwo.UniversalESP.Treasure.DrawText", "Draw Text",
            b => ESPManager.treasureTracker.drawText = b);
        // Skip already-dug treasure spots (TreasureSpot.HasBeenDug()).
        ui.CreateToggle("lstwo.UniversalESP.Treasure.HideDug", "Hide Already-Dug Spots",
            b => _hideDugTreasure = b, true);

        ui.AddSpacer(12);

        ui.CreateLabel("<b>Museum Artifacts</b>");
        ui.CreateToggle("lstwo.UniversalESP.Museum.Enabled", "Enable Museum Artifact ESP",
            b => ESPManager.museumTracker.draw = b);
        ui.CreateToggle("lstwo.UniversalESP.Museum.DrawLines", "Draw Lines",
            b => ESPManager.museumTracker.drawLines = b);
        ui.CreateToggle("lstwo.UniversalESP.Museum.DrawBoxes", "Draw Boxes",
            b => ESPManager.museumTracker.drawBoxes = b);
        ui.CreateToggle("lstwo.UniversalESP.Museum.DrawText", "Draw Text",
            b => ESPManager.museumTracker.drawText = b);

        ui.AddSpacer(12);

        ui.CreateLabel("<b>Fish</b> (only while one is on a line)");
        ui.CreateToggle("lstwo.UniversalESP.Fish.Enabled", "Enable Fish ESP",
            b => ESPManager.fishTracker.draw = b);
        ui.CreateToggle("lstwo.UniversalESP.Fish.DrawLines", "Draw Lines",
            b => ESPManager.fishTracker.drawLines = b);
        ui.CreateToggle("lstwo.UniversalESP.Fish.DrawBoxes", "Draw Boxes",
            b => ESPManager.fishTracker.drawBoxes = b);
        ui.CreateToggle("lstwo.UniversalESP.Fish.DrawText", "Draw Text",
            b => ESPManager.fishTracker.drawText = b);

        ui.AddSpacer(12);

        // Shared max ESP distance applied to all four categories at once.
        var maxDistTrio = ui.CreateLIBTrio("Max ESP Distance (all categories)",
            "lstwo.UniversalESP.MaxDistance", "300", null, "Apply");
        maxDistTrio.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        maxDistTrio.Input.Text = ESPManager.presentTracker.maxDistance.ToString();
        maxDistTrio.Button.OnClick = () =>
        {
            if (float.TryParse(maxDistTrio.Input.Text, out var dist))
            {
                ESPManager.presentTracker.maxDistance = dist;
                ESPManager.treasureTracker.maxDistance = dist;
                ESPManager.museumTracker.maxDistance = dist;
                ESPManager.fishTracker.maxDistance = dist;
            }
        };

        ui.AddSpacer(6);
    }

    public override void RefreshUI()
    {
        // Same wiring as VehicleESPMod: ensure the ESPManager behaviour exists (which
        // auto-adds the ESPDrawer to Camera.main) and refresh tracker caches when the panel opens.
        if (ESPManager.Instance == null)
        {
            new GameObject("ESP Behavior").AddComponent<ESPManager>();
        }
        else
        {
            ESPManager.Refresh();
        }
    }

    public override void Update()
    {
        // Only scan when at least one category is enabled.
        if (!AnyCategoryEnabled())
        {
            return;
        }

        _scanTimer += Time.deltaTime;
        if (_scanTimer < ScanInterval)
        {
            return;
        }
        _scanTimer = 0f;

        // Guard everything so an ESP failure never throws into the per-frame hack loop.
        try
        {
            // GameObjectTracker.RefreshCache dereferences the local player controller;
            // it is null in the main menu, so only scan inside an active game instance.
            if (!GameInstance.InstanceExists)
            {
                return;
            }

            if (ESPManager.presentTracker.draw)
            {
                ScanInto(ESPManager.presentTracker,
                    Object.FindObjectsOfType<Present>()
                        .Where(p => p != null && p.gameObject != null)
                        .Select(p => p.gameObject));
            }

            if (ESPManager.treasureTracker.draw)
            {
                ScanInto(ESPManager.treasureTracker,
                    Object.FindObjectsOfType<TreasureSpot>()
                        .Where(t => t != null && t.gameObject != null && !(_hideDugTreasure && t.HasBeenDug()))
                        .Select(t => t.gameObject));
            }

            if (ESPManager.museumTracker.draw)
            {
                ScanInto(ESPManager.museumTracker,
                    Object.FindObjectsOfType<MuseumArtifact>()
                        .Where(m => m != null && m.gameObject != null)
                        .Select(m => m.gameObject));
            }

            if (ESPManager.fishTracker.draw)
            {
                ScanInto(ESPManager.fishTracker,
                    Object.FindObjectsOfType<FishingFish>()
                        .Where(f => f != null && f.gameObject != null && f.IsAFish())
                        .Select(f => f.gameObject));
            }
        }
        catch (Exception e)
        {
            LogScanErrorOnce(e);
        }
    }

    // Replace a tracker's tracked set and rebuild its bounds cache.
    private static void ScanInto(GameObjectTracker tracker, IEnumerable<GameObject> objects)
    {
        tracker.trackedObjects = objects.ToList();
        tracker.RefreshCache();
    }

    private static bool AnyCategoryEnabled()
    {
        return ESPManager.presentTracker.draw
               || ESPManager.treasureTracker.draw
               || ESPManager.museumTracker.draw
               || ESPManager.fishTracker.draw;
    }

    private static bool _hideDugTreasure = true;

    private static bool _loggedScanError;

    private static void LogScanErrorOnce(Exception e)
    {
        if (_loggedScanError) return;
        _loggedScanError = true;
        Debug.LogWarning("[lstwoMODS ESP] Universal ESP scan failed (further errors suppressed): " + e.Message);
    }
}

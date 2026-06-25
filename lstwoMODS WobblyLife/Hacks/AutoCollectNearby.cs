using System;
using System.Collections.Generic;
using HawkNetworking;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_WobblyLife.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;
using UniverseLib.UI;
using UniverseLib.UI.Models;

namespace lstwoMODS_WobblyLife.Hacks;

/// <summary>
/// Auto-Collect Nearby: radius-based collector of in-world collectibles around the LOCAL player.
/// Pairs with the Universal ESP mod (which highlights presents/treasures) — this mod actually grabs them.
///
/// This is deliberately NOT the global save-data unlocker (that is PresentUnlocker.cs "Present Manager",
/// which writes to PlayerPersistentData.MiscData). Here every collect is an in-world action on the actual
/// scene object: Present.UnlockPresent(controller) and TreasureSpot.Dig(controller), filtered by distance.
///
/// Differs from TreasureHunter.cs (which digs only the single NEAREST spot): this does ALL spots within a
/// radius in one click and adds an optional per-frame auto-collect toggle.
/// </summary>
public class AutoCollectNearby : BaseHack
{
    public override string Name => "(azza) Auto-Collect Nearby";

    public override string Description =>
        "Collect in-world collectibles around you. Buttons collect ALL presents / dig ALL treasures in the " +
        "loaded scene, or only those within a chosen radius. An optional per-frame auto-collect toggle keeps " +
        "grabbing presents and digging treasures inside the radius as you move. Collectibles only exist while " +
        "the relevant content / jobs are placed in the loaded scene. Pairs with the Universal ESP mod.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    private const int WideButton = 256 * 3 + 32 * 2;

    // Default collection radius (metres) used by the radius buttons and the auto-collect loop.
    private const float DefaultRadius = 50f;

    // Throttle for the per-frame auto-collect loop. FindObjectsOfType is expensive, so we only rescan
    // every ScanInterval seconds (mirrors UniversalESP's ScanInterval pattern).
    private const float ScanInterval = 0.4f;

    private Text statusLabel;
    private Toggle autoToggle;
    private InputFieldRef radiusInput;

    private float radius = DefaultRadius;
    private bool autoEnabled;
    private float scanTimer;

    // Presents expose no public "is-unlocked" getter (controllersUnlocked is private), so for the per-frame
    // auto loop we dedup locally by GUID string to avoid re-firing the UnlockPresent RPC every frame.
    // (Present.UnlockPresent_Internal already guards against re-adding the same controller, so a repeat call
    // is harmless — this just stops needless RPC spam.) TreasureSpots get free dedup via HasBeenDug().
    private readonly HashSet<string> collectedPresentGuids = new();

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Collect Everything (whole scene)</b>");

        ui.AddSpacer(6);

        ui.CreateButton("Collect All Presents", () => CollectPresents(float.PositiveInfinity),
            "lstwo.AutoCollectNearby.CollectAllPresents", null, WideButton, 32);

        ui.AddSpacer(6);

        ui.CreateButton("Dig All Treasures", () => DigTreasures(float.PositiveInfinity),
            "lstwo.AutoCollectNearby.DigAllTreasures", null, WideButton, 32);

        ui.AddSpacer(12);

        ui.CreateLabel("<b>Collect Within Radius</b>");

        ui.AddSpacer(6);

        // Radius input (decimal). Editing the field updates the radius live; the Apply button also commits it.
        var radiusTrio = ui.CreateLIBTrio("Radius (m)", "lstwo.AutoCollectNearby.Radius",
            DefaultRadius.ToString());
        radiusInput = radiusTrio.Input;
        radiusInput.Component.characterValidation = InputField.CharacterValidation.Decimal;
        radiusInput.Text = radius.ToString();
        radiusTrio.Button.OnClick = () =>
        {
            ApplyRadiusFromInput();
            SetStatus($"Radius set to {radius:0.#}m.");
        };

        ui.AddSpacer(6);

        ui.CreateButton("Collect Presents In Radius", () =>
        {
            ApplyRadiusFromInput();
            CollectPresents(radius);
        }, "lstwo.AutoCollectNearby.CollectPresentsRadius", null, WideButton, 32);

        ui.AddSpacer(6);

        ui.CreateButton("Dig Treasures In Radius", () =>
        {
            ApplyRadiusFromInput();
            DigTreasures(radius);
        }, "lstwo.AutoCollectNearby.DigTreasuresRadius", null, WideButton, 32);

        ui.AddSpacer(12);

        ui.CreateLabel("<b>Auto-Collect</b>");

        ui.AddSpacer(6);

        autoToggle = ui.CreateToggle("lstwo.AutoCollectNearby.AutoToggle",
            "Auto-Collect Nearby (per-frame)", OnAutoToggle, false);

        ui.AddSpacer(6);

        statusLabel = ui.CreateLabel("");

        ui.AddSpacer(6);
    }

    // ---- Toggle / radius wiring ------------------------------------------

    private void OnAutoToggle(bool value)
    {
        autoEnabled = value;
        if (value)
        {
            // Forget previous dedup so re-enabling re-checks the scene (new presents may have spawned).
            collectedPresentGuids.Clear();
            scanTimer = 0f;
            SetStatus($"Auto-collect ON ({radius:0.#}m radius).");
        }
        else
        {
            SetStatus("Auto-collect OFF.");
        }
    }

    private void ApplyRadiusFromInput()
    {
        if (radiusInput == null) return;
        if (float.TryParse(radiusInput.Text, out var r) && r > 0f)
        {
            radius = r;
        }
    }

    // ---- Actions ---------------------------------------------------------

    /// <summary>
    /// Unlocks every <see cref="Present"/> in the loaded scene whose distance from the local player is
    /// within <paramref name="maxRadius"/> (pass float.PositiveInfinity for "all"). Returns the count
    /// collected this call.
    /// </summary>
    private int CollectPresents(float maxRadius)
    {
        try
        {
            if (!TryGetCharacter(out var controller, out var character)) return 0;

            // Network ownership: UnlockPresent routes through server RPCs; only the owning client should fire.
            if (!IsLocalOwner(controller))
            {
                SetStatus("Not the network owner; cannot collect.");
                return 0;
            }

            var playerPos = character.GetPlayerPosition();

            var presents = UnityEngine.Object.FindObjectsOfType<Present>();
            if (presents == null || presents.Length == 0)
            {
                SetStatus("No presents found in the loaded scene.");
                return 0;
            }

            var collected = 0;
            foreach (var present in presents)
            {
                if (present == null || present.transform == null) continue;

                if (!float.IsPositiveInfinity(maxRadius))
                {
                    var d = Vector3.Distance(playerPos, present.transform.position);
                    if (d > maxRadius) continue;
                }

                // Local dedup so the auto loop doesn't re-fire RPCs for the same present.
                string guid = null;
                try { guid = present.GetGUIDString(); } catch { /* fall through, still collect */ }
                if (!string.IsNullOrEmpty(guid) && collectedPresentGuids.Contains(guid)) continue;

                present.UnlockPresent(controller);

                if (!string.IsNullOrEmpty(guid)) collectedPresentGuids.Add(guid);
                collected++;
            }

            var scope = float.IsPositiveInfinity(maxRadius) ? "scene" : $"{maxRadius:0.#}m";
            SetStatus(collected > 0
                ? $"Collected {collected} present(s) ({scope})."
                : $"No new presents to collect ({scope}).");

            return collected;
        }
        catch (Exception e)
        {
            SetStatus("Error collecting presents: " + e.Message);
            return 0;
        }
    }

    /// <summary>
    /// Digs every un-dug <see cref="TreasureSpot"/> in the loaded scene whose distance from the local
    /// player is within <paramref name="maxRadius"/> (pass float.PositiveInfinity for "all"). HasBeenDug()
    /// gives free dedup, so no local tracking set is needed here. Returns the count dug this call.
    /// </summary>
    private int DigTreasures(float maxRadius)
    {
        try
        {
            if (!TryGetCharacter(out var controller, out var character)) return 0;

            // Network ownership: Dig routes through server RPCs; only the owning client should fire.
            if (!IsLocalOwner(controller))
            {
                SetStatus("Not the network owner; cannot dig.");
                return 0;
            }

            var playerPos = character.GetPlayerPosition();

            var spots = UnityEngine.Object.FindObjectsOfType<TreasureSpot>();
            if (spots == null || spots.Length == 0)
            {
                SetStatus("No treasure spots found (start a treasure job).");
                return 0;
            }

            var dug = 0;
            foreach (var spot in spots)
            {
                if (spot == null || spot.transform == null) continue;
                if (spot.HasBeenDug()) continue;

                if (!float.IsPositiveInfinity(maxRadius))
                {
                    var d = Vector3.Distance(playerPos, spot.transform.position);
                    if (d > maxRadius) continue;
                }

                spot.Dig(controller);
                dug++;
            }

            var scope = float.IsPositiveInfinity(maxRadius) ? "scene" : $"{maxRadius:0.#}m";
            SetStatus(dug > 0
                ? $"Dug {dug} treasure(s) ({scope})."
                : $"No un-dug treasures to collect ({scope}).");

            return dug;
        }
        catch (Exception e)
        {
            SetStatus("Error digging treasures: " + e.Message);
            return 0;
        }
    }

    // ---- Helpers ---------------------------------------------------------

    private bool TryGetCharacter(out PlayerController controller, out PlayerCharacter character)
    {
        controller = null;
        character = null;

        if (!GameInstance.InstanceExists)
        {
            SetStatus("Game not ready.");
            return false;
        }

        controller = GameInstance.Instance.GetFirstLocalPlayerController();
        if (controller == null)
        {
            SetStatus("No local player.");
            return false;
        }

        character = controller.GetPlayerCharacter();
        if (character == null)
        {
            SetStatus("No player character.");
            return false;
        }

        return true;
    }

    /// <summary>
    /// Ownership guard mirroring PresentUnlocker.cs (controller.networkObject.IsOwner()). Wrapped in
    /// try/catch and defaulting to true so a missing/odd network object never blocks a legitimate
    /// single-player collect.
    /// </summary>
    private static bool IsLocalOwner(PlayerController controller)
    {
        try
        {
            var netObj = controller.networkObject;
            if (netObj == null) return true;
            return netObj.IsOwner();
        }
        catch
        {
            return true;
        }
    }

    private void SetStatus(string text)
    {
        if (statusLabel != null)
        {
            statusLabel.text = text;
        }
    }

    public override void RefreshUI()
    {
        // Keep the radius field and toggle in sync with current state when the panel opens.
        if (radiusInput != null)
        {
            radiusInput.Text = radius.ToString();
        }
        if (autoToggle != null)
        {
            autoToggle.isOn = autoEnabled;
        }
    }

    public override void Update()
    {
        if (!autoEnabled) return;

        try
        {
            // Throttle: FindObjectsOfType is expensive, so only run the scan every ScanInterval seconds.
            scanTimer += Time.deltaTime;
            if (scanTimer < ScanInterval) return;
            scanTimer = 0f;

            // Only act inside an active game instance (null in the main menu). Both helpers re-check this,
            // and the whole body is wrapped in try/catch so nothing throws into the per-frame hack loop.
            if (!GameInstance.InstanceExists) return;

            CollectPresents(radius);
            DigTreasures(radius);
        }
        catch
        {
            // Never let the per-frame loop throw.
        }
    }
}

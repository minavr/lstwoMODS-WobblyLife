using System.Linq;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using MikysMods.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;

namespace MikysMods.Hacks;

/// <summary>
/// Helper for the Wobbly Island Observatory "Moon Boots dig" content. The physical
/// <see cref="ObservatoryMoonBootsDig"/> interactable (an <c>ActionInteract</c>) spawns the moon-boots
/// treasure box when dug. This mod triggers that dig without the grind via the public
/// <c>ActionInteract.RequestEnter(PlayerController)</c> entry point (it invokes the protected
/// <c>OnInteract</c>, which sends the server <c>RPC_SERVER_DIG</c>), and can teleport the player to the
/// dig site. Sibling to <c>ObservatoryHelper</c> (handles the Intro/Codes/Delivered mission flags) and
/// <c>TreasureHunter</c> (treasure-JOB digs).
/// </summary>
public class MoonBootsDigHelper : BaseHack
{
    public override string Name => "(azza) Moon Boots Dig Helper";

    public override string Description =>
        "Trigger the Observatory \"Moon Boots\" dig so you get the moon-boots treasure box without the grind. " +
        "The dig is server-authoritative: the host only spawns the box if the active Observatory mission has " +
        "the correct codes entered, and there is a 60s cooldown between successful digs. Use (azza) Observatory " +
        "Helper to play the intro / enter codes first; this mod can also do that for you. The box still has to be " +
        "carried to the delivery point to complete the mission. The dig only exists on Wobbly Island with the " +
        "Space Update content loaded.";

    public override HacksTab HacksTab => Plugin.ProgressionTab;

    private Text statusLabel;

    // Active-only lookup: resolves to null once the mission is completed, and until the WobblyIsland scene
    // with the Space Update content has instantiated the observatory mission. The dig's server-side
    // ServerDig gate requires THIS (active mission + HasDoneCorrectCodes) to spawn the box.
    // InstanceExists guard: WorldMissionManager.Instance force-GENERATES the singleton; doing that at
    // startup (ConstructUI -> RefreshStatus) before the game is ready corrupts the game's init. Only check.
    private static WorldMissionWobblyIslandObservatory ActiveObservatoryMission =>
        WorldMissionManager.InstanceExists
            ? WorldMissionManager.Instance.GetFirstActiveMissionByType<WorldMissionWobblyIslandObservatory>()
            : null;

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        // Convenience: satisfy the server-side prerequisite (intro + correct codes) so the dig is accepted.
        // Both calls are idempotent in the game (guarded by the mission's own !data.bX checks), mirroring
        // (azza) Observatory Helper. This does NOT complete the mission (no OnDelivered here on purpose).
        ui.CreateLBDuo("Prepare Mission (Intro + Codes)", "miky.MoonBootsDig.Prepare",
            PrepareMission, "Prepare", "miky.MoonBootsDig.PrepareButton");

        ui.AddSpacer(6);

        // Primary action: trigger every dig in the scene via the public RequestEnter entry point.
        ui.CreateLBDuo("Dig Moon Boots Now", "miky.MoonBootsDig.Dig",
            DigNow, "Dig", "miky.MoonBootsDig.DigButton");

        ui.AddSpacer(6);

        // Convenience: prepare the mission first, then dig, in one click.
        ui.CreateLBDuo("Prepare + Dig", "miky.MoonBootsDig.PrepareAndDig",
            PrepareAndDig, "Go", "miky.MoonBootsDig.PrepareAndDigButton");

        ui.AddSpacer(6);

        ui.CreateLBDuo("Teleport to Dig Site", "miky.MoonBootsDig.Teleport",
            TeleportToDigSite, "Teleport", "miky.MoonBootsDig.TeleportButton");

        ui.AddSpacer(6);

        statusLabel = ui.CreateLabel("");

        ui.AddSpacer(6);

        RefreshStatus();
    }

    /// <summary>
    /// Plays the intro and enters the correct codes on the active Observatory mission so the dig's
    /// server-side <c>HasDoneCorrectCodes()</c> gate passes. Both calls are idempotent in-game.
    /// </summary>
    private void PrepareMission()
    {
        try
        {
            var mission = ActiveObservatoryMission;

            if (!mission)
            {
                RefreshStatus();
                return;
            }

            mission.OnPlayedIntro();
            mission.OnCorrectCodes();
        }
        catch
        {
            // Never throw out of a UI callback.
        }

        RefreshStatus();
    }

    /// <summary>
    /// Triggers every <see cref="ObservatoryMoonBootsDig"/> in the loaded scene through the public
    /// <c>ActionInteract.RequestEnter(PlayerController)</c>, which invokes the dig's <c>OnInteract</c> and
    /// sends the server dig RPC. The host still enforces the 60s cooldown and the correct-codes gate, so a
    /// non-host / un-prepared client request may be silently rejected.
    /// </summary>
    private void DigNow()
    {
        if (!GameInstance.InstanceExists)
        {
            SetStatus("Game not ready.");
            return;
        }

        var controller = GameInstance.Instance.GetFirstLocalPlayerController();

        if (!controller)
        {
            SetStatus("No local player.");
            return;
        }

        var digs = UnityEngine.Object.FindObjectsOfType<ObservatoryMoonBootsDig>();

        if (digs == null || digs.Length == 0)
        {
            SetStatus("No Moon Boots dig found. Be on Wobbly Island with the Space Update content loaded.");
            return;
        }

        var triggered = 0;

        foreach (var dig in digs)
        {
            if (!dig)
            {
                continue;
            }

            try
            {
                // Inherited public ActionInteract.RequestEnter -> OnInteract -> SendRPC(RPC_SERVER_DIG).
                // RequestEnter does NOT consult IsAvaliableToEnter, so this bypasses the proximity/UI gate;
                // the server still enforces the cooldown + correct-codes gate before spawning the box.
                dig.RequestEnter(controller);
                triggered++;
            }
            catch
            {
                // Skip a bad instance rather than aborting the whole loop.
            }
        }

        if (triggered == 0)
        {
            SetStatus("Found dig(s) but none could be triggered.");
            return;
        }

        var mission = ActiveObservatoryMission;
        var codesNote = (mission && mission.HasDoneCorrectCodes())
            ? ""
            : " NOTE: correct codes are not entered yet - the host will reject the dig. Use 'Prepare Mission' first.";

        SetStatus(
            $"Sent dig request to {triggered} dig site(s). The host decides; the box appears at the dig spawn point. " +
            $"Server cooldown is 60s between successful digs.{codesNote}");
    }

    private void PrepareAndDig()
    {
        PrepareMission();
        DigNow();
    }

    private void TeleportToDigSite()
    {
        if (!GameInstance.InstanceExists)
        {
            SetStatus("Game not ready.");
            return;
        }

        var digs = UnityEngine.Object.FindObjectsOfType<ObservatoryMoonBootsDig>();

        if (digs == null || digs.Length == 0)
        {
            SetStatus("No Moon Boots dig found. Be on Wobbly Island with the Space Update content loaded.");
            return;
        }

        var dig = digs.FirstOrDefault(d => d && d.transform);

        if (!dig)
        {
            SetStatus("Dig site is not valid right now. Try again.");
            return;
        }

        var controller = GameInstance.Instance.GetFirstLocalPlayerController();

        if (!controller)
        {
            SetStatus("No local player.");
            return;
        }

        var player = new PlayerRef();
        player.SetPlayerController(controller);

        // Force out of any vehicle / seat / box first so the warp is not cancelled.
        player.ControllerInteractor?.ForceRequestExit();

        // Land on the highest solid surface below the dig marker so the player is not embedded in geometry.
        player.Character?.SetPlayerPosition(ResolveLanding(dig.transform.position));

        SetStatus("Teleported to the Moon Boots dig site.");
    }

    /// <summary>
    /// Cast a ray straight DOWN from high above the marker's X/Z and drop the player onto the highest
    /// solid surface there (slightly above it), mirroring SpaceTeleporter.ResolveLanding. Falls back to
    /// the raw marker position (nudged up) if nothing is hit.
    /// </summary>
    private static Vector3 ResolveLanding(Vector3 markerPos)
    {
        const float castStartHeight = 300f;
        const float castDistance = 1000f;
        const float upOffset = 1.5f;

        var origin = new Vector3(markerPos.x, markerPos.y + castStartHeight, markerPos.z);
        if (Physics.Raycast(origin, Vector3.down, out var hit, castDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            return hit.point + Vector3.up * upOffset;
        }

        return markerPos + Vector3.up * upOffset;
    }

    private void RefreshStatus()
    {
        if (statusLabel == null)
        {
            return;
        }

        var digs = UnityEngine.Object.FindObjectsOfType<ObservatoryMoonBootsDig>();
        var digCount = digs?.Count(d => d) ?? 0;

        if (digCount == 0)
        {
            statusLabel.text =
                "Moon Boots dig not found. Be on Wobbly Island with the Space Update content loaded.";
            return;
        }

        var mission = ActiveObservatoryMission;

        if (!mission)
        {
            statusLabel.text =
                $"Found {digCount} dig site(s). No ACTIVE Observatory mission - start it via (azza) Observatory " +
                "Helper or 'Prepare Mission'. The host rejects the dig until correct codes are entered.";
            return;
        }

        var intro = mission.HasPlayedIntro();
        var codes = mission.HasDoneCorrectCodes();
        var delivered = mission.HasDelivered();

        statusLabel.text =
            $"Dig site(s): {digCount}   Intro: {(intro ? "Done" : "Pending")}   " +
            $"Codes: {(codes ? "Done (dig accepted)" : "Pending (dig rejected)")}   " +
            $"Delivered: {(delivered ? "Done" : "Pending")}   |   60s cooldown between digs.";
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
        RefreshStatus();
    }

    public override void Update()
    {
    }
}

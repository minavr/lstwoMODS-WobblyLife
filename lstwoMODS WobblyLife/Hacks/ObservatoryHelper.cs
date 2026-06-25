using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using MikysMods.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;

namespace MikysMods.Hacks;

public class ObservatoryHelper : BaseHack
{
    public override string Name => "(azza) Observatory Helper";

    public override string Description =>
        "Unlock, advance and complete the Wobbly Island Observatory space-progression mission " +
        "(Play Intro / Enter Alien Codes / Deliver Coordinates). Analogous to the Jelly Man Basement " +
        "Mission Manager. The mission only exists on the Wobbly Island scene with the Space Update content " +
        "loaded; buttons silently no-op until then.";

    public override HacksTab HacksTab => Plugin.ProgressionTab;

    private Text statusLabel;

    // The mission is server-authoritative state; resolves to null until the WobblyIsland scene with the
    // Space Update content has instantiated the observatory mission object, hence the ?. guards everywhere.
    // Guard with InstanceExists: touching WorldMissionManager.Instance force-GENERATES the singleton.
    // ConstructUI runs at startup (menu build) before the game is ready, so force-generating it there
    // throws inside WorldMissionManager and corrupts the game's own init (Steam/save). InstanceExists
    // only checks — it never generates.
    public static WorldMissionWobblyIslandObservatory ObservatoryMission =>
        WorldMissionManager.InstanceExists
            ? WorldMissionManager.Instance.GetFirstMissionByType<WorldMissionWobblyIslandObservatory>()
            : null;

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        // Step 1 - sets bIntro and starts the mission (idempotent via the !data.bIntro guard).
        ui.CreateLBDuo("Play Intro / Start Mission", "miky.ObservatoryHelper.PlayIntro",
            () => ObservatoryMission?.OnPlayedIntro(), "Start",
            "miky.ObservatoryHelper.PlayIntroButton");

        ui.AddSpacer(6);

        // Step 2 - sets bCorrectCodes (idempotent via the !data.bCorrectCodes guard).
        ui.CreateLBDuo("Enter Correct Alien Codes", "miky.ObservatoryHelper.CorrectCodes",
            () => ObservatoryMission?.OnCorrectCodes(), "Enter",
            "miky.ObservatoryHelper.CorrectCodesButton");

        ui.AddSpacer(6);

        // Step 3 - sets bDelivered and completes the mission (idempotent via the !data.bDelivered guard).
        ui.CreateLBDuo("Deliver Coordinates (Complete)", "miky.ObservatoryHelper.Delivered",
            () => ObservatoryMission?.OnDelivered(), "Deliver",
            "miky.ObservatoryHelper.DeliveredButton");

        ui.AddSpacer(6);

        // Convenience - run all three steps in the correct order. Each is internally idempotent.
        ui.CreateLBDuo("Complete All Steps", "miky.ObservatoryHelper.CompleteAll", CompleteAll, "Complete",
            "miky.ObservatoryHelper.CompleteAllButton");

        ui.AddSpacer(6);

        ui.CreateLBDuo("Teleport to Observatory", "miky.ObservatoryHelper.Teleport", TeleportToObservatory,
            "Teleport", "miky.ObservatoryHelper.TeleportButton");

        ui.AddSpacer(6);

        statusLabel = ui.CreateLabel("");

        ui.AddSpacer(6);

        RefreshStatus();
    }

    private void CompleteAll()
    {
        var mission = ObservatoryMission;

        if (!mission)
        {
            RefreshStatus();
            return;
        }

        // Strict order: intro starts the mission, then codes, then delivery completes it.
        mission.OnPlayedIntro();
        mission.OnCorrectCodes();
        mission.OnDelivered();

        RefreshStatus();
    }

    private void TeleportToObservatory()
    {
        var mission = ObservatoryMission;

        if (!mission)
        {
            return;
        }

        var playerController = GameInstance.Instance.GetFirstLocalPlayerController();

        if (!playerController)
        {
            return;
        }

        var player = new PlayerRef();
        player.SetPlayerController(playerController);

        // Force out of any vehicle / seat / box first so the warp is not cancelled.
        player.ControllerInteractor.ForceRequestExit();

        // The mission has no dedicated entrance API; the mission component's transform is the observatory.
        // Land on the highest solid surface below the marker so the player is not embedded in geometry.
        player.Character.SetPlayerPosition(ResolveLanding(mission.transform.position));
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

        var mission = ObservatoryMission;

        if (!mission)
        {
            statusLabel.text = "Observatory mission not found. Be on Wobbly Island with the Space Update loaded.";
            return;
        }

        var intro = mission.HasPlayedIntro();
        var codes = mission.HasDoneCorrectCodes();
        var delivered = mission.HasDelivered();

        statusLabel.text =
            $"Intro: {(intro ? "Done" : "Pending")}   " +
            $"Codes: {(codes ? "Done" : "Pending")}   " +
            $"Delivered: {(delivered ? "Done" : "Pending")}";
    }

    public override void RefreshUI()
    {
        RefreshStatus();
    }

    public override void Update()
    {
    }
}

using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using MikysMods.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;

namespace MikysMods.Hacks;

public class BuildUFOHelper : BaseHack
{
    public override string Name => "(azza) Build UFO Helper";

    public override string Description =>
        "Unlock, advance and complete the Wobbly Island Build-UFO space-progression mission. " +
        "Play the intro, collect the four parts (Keys / Battery / Fuse / Fuel) and finish via the cutscene " +
        "(the authentic completion path that grants the UFO vehicle reward). Analogous to the Jelly Man " +
        "Basement / Observatory helpers. The mission only exists on the Wobbly Island scene with the Space " +
        "Update content loaded and its state is server-authoritative, so buttons silently no-op until then " +
        "and effects apply correctly only when you are the host.";

    public override HacksTab HacksTab => Plugin.ProgressionTab;

    private Text statusLabel;

    // The mission is server-authoritative state; resolves to null until the WobblyIsland scene with the
    // Space Update content has instantiated the Build-UFO mission object, hence the ?. guards everywhere.
    public static WorldMissionWobblyIslandBuildUFO BuildUFOMission =>
        WorldMissionManager.InstanceExists
            ? WorldMissionManager.Instance.GetFirstMissionByType<WorldMissionWobblyIslandBuildUFO>()
            : null;

    // The four collectible parts, in display order. MissionBuildUFOPart is a [Flags] enum.
    private static readonly MissionBuildUFOPart[] Parts =
    {
        MissionBuildUFOPart.Keys,
        MissionBuildUFOPart.Battery,
        MissionBuildUFOPart.Fuse,
        MissionBuildUFOPart.Fuel
    };

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        // Play intro / start the mission - sets bInitial and starts it (idempotent).
        ui.CreateLBDuo("Play Intro / Start Mission", "miky.BuildUFOHelper.PlayIntro",
            () => { BuildUFOMission?.Initial(); RefreshStatus(); }, "Start",
            "miky.BuildUFOHelper.PlayIntroButton");

        ui.AddSpacer(6);

        // One button per collectible part. Each Collect call is idempotent (guarded by HasPart internally).
        ui.CreateLBDuo("Collect Keys", "miky.BuildUFOHelper.CollectKeys",
            () => { BuildUFOMission?.Collect(MissionBuildUFOPart.Keys); RefreshStatus(); }, "Collect",
            "miky.BuildUFOHelper.CollectKeysButton");

        ui.AddSpacer(6);

        ui.CreateLBDuo("Collect Battery", "miky.BuildUFOHelper.CollectBattery",
            () => { BuildUFOMission?.Collect(MissionBuildUFOPart.Battery); RefreshStatus(); }, "Collect",
            "miky.BuildUFOHelper.CollectBatteryButton");

        ui.AddSpacer(6);

        ui.CreateLBDuo("Collect Fuse", "miky.BuildUFOHelper.CollectFuse",
            () => { BuildUFOMission?.Collect(MissionBuildUFOPart.Fuse); RefreshStatus(); }, "Collect",
            "miky.BuildUFOHelper.CollectFuseButton");

        ui.AddSpacer(6);

        ui.CreateLBDuo("Collect Fuel", "miky.BuildUFOHelper.CollectFuel",
            () => { BuildUFOMission?.Collect(MissionBuildUFOPart.Fuel); RefreshStatus(); }, "Collect",
            "miky.BuildUFOHelper.CollectFuelButton");

        ui.AddSpacer(6);

        // Convenience - collect all four parts at once.
        ui.CreateLBDuo("Collect All Parts", "miky.BuildUFOHelper.CollectAll", CollectAllParts, "Collect",
            "miky.BuildUFOHelper.CollectAllButton");

        ui.AddSpacer(6);

        // Authentic completion path: the cutscene coroutine ends in CompleteMission() and grants the UFO
        // vehicle reward. Idempotent via the cutsceneCoroutine != null guard inside StartCutscene.
        ui.CreateLBDuo("Finish (Play Cutscene)", "miky.BuildUFOHelper.Finish",
            () => { BuildUFOMission?.StartCutscene(); RefreshStatus(); }, "Finish",
            "miky.BuildUFOHelper.FinishButton");

        ui.AddSpacer(6);

        // Direct force-complete fallback - skips the cutscene/reward grant logic, use only if the cutscene
        // cannot be triggered. CompleteMission is public on the base WorldMission.
        ui.CreateLBDuo("Force Complete", "miky.BuildUFOHelper.ForceComplete",
            () => { BuildUFOMission?.CompleteMission(); RefreshStatus(); }, "Complete",
            "miky.BuildUFOHelper.ForceCompleteButton");

        ui.AddSpacer(6);

        // Run every step in the correct order. Each call is internally idempotent.
        ui.CreateLBDuo("Complete All Steps", "miky.BuildUFOHelper.CompleteAll", CompleteAll, "Complete",
            "miky.BuildUFOHelper.CompleteAllButton");

        ui.AddSpacer(6);

        ui.CreateLBDuo("Teleport to UFO Site", "miky.BuildUFOHelper.Teleport", TeleportToUFOSite,
            "Teleport", "miky.BuildUFOHelper.TeleportButton");

        ui.AddSpacer(6);

        statusLabel = ui.CreateLabel("");

        ui.AddSpacer(6);

        RefreshStatus();
    }

    private void CollectAllParts()
    {
        var mission = BuildUFOMission;

        if (!mission)
        {
            RefreshStatus();
            return;
        }

        foreach (var part in Parts)
        {
            mission.Collect(part);
        }

        RefreshStatus();
    }

    private void CompleteAll()
    {
        var mission = BuildUFOMission;

        if (!mission)
        {
            RefreshStatus();
            return;
        }

        // Strict order: intro starts the mission, collect all four parts, then the cutscene completes it
        // (the cutscene coroutine ends in CompleteMission() and grants the UFO vehicle reward).
        mission.Initial();

        foreach (var part in Parts)
        {
            mission.Collect(part);
        }

        mission.StartCutscene();

        RefreshStatus();
    }

    private void TeleportToUFOSite()
    {
        var mission = BuildUFOMission;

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

        // The mission has no dedicated entrance API; the mission component's transform is the UFO site.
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

        try
        {
        var mission = BuildUFOMission;

        if (!mission)
        {
            statusLabel.text = "Build-UFO mission not found. Be on Wobbly Island with the Space Update loaded.";
            return;
        }

        var intro = mission.HasPlayedInitial();
        var keys = mission.HasCollected(MissionBuildUFOPart.Keys);
        var battery = mission.HasCollected(MissionBuildUFOPart.Battery);
        var fuse = mission.HasCollected(MissionBuildUFOPart.Fuse);
        var fuel = mission.HasCollected(MissionBuildUFOPart.Fuel);
        var all = mission.HasCollectedThemAll();
        var completed = mission.IsCompleted();

        statusLabel.text =
            $"Intro: {(intro ? "Done" : "Pending")}\n" +
            $"Keys: {(keys ? "Done" : "Pending")}   " +
            $"Battery: {(battery ? "Done" : "Pending")}   " +
            $"Fuse: {(fuse ? "Done" : "Pending")}   " +
            $"Fuel: {(fuel ? "Done" : "Pending")}\n" +
            $"All Parts: {(all ? "Done" : "Pending")}   " +
            $"Mission: {(completed ? "Completed" : "In Progress")}";
        }
        catch
        {
            // WorldMissionManager can be mid-init / absent outside a loaded world — never throw out of the UI.
            statusLabel.text = "Build-UFO mission not available right now.";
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

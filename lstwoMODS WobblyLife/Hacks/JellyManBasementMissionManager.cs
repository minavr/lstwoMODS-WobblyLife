using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using MikysMods.UI.TabMenus;
using UnityEngine;

namespace MikysMods.Hacks;

public class JellyManBasementMissionManager : BaseHack
{
    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);
        
        ui.AddSpacer(6);

        ui.CreateLBDuo("Unlock Basement", "miky.JellyManBasementMissionManager.UnlockBasement", () => JellyManBasementMission?.UnlockBasement(), "Unlock", 
            "miky.JellyManBasementMissionManager.UnlockBasementButton");
        
        ui.AddSpacer(6);

        ui.CreateLBDuo("Place All Wheels", "miky.JellyManBasementMissionManager.PlaceWheels", () => JellyManBasementMission?.PlacedAllWheels(), "Place",  
            "miky.JellyManBasementMissionManager.PlaceWheelsButton");
        
        ui.AddSpacer(6);

        ui.CreateLBDuo("Place Engine", "miky.JellyManBasementMissionManager.PlaceEngine", () => JellyManBasementMission?.PlacedEngine(), "Place",  
            "miky.JellyManBasementMissionManager.PlaceEngineButton");
        
        ui.AddSpacer(6);

        ui.CreateLBDuo("Deliver All Jelly", "miky.JellyManBasementMissionManager.DeliverJelly", () =>
        {
            for (var i = 0; i < 5; i++)
            {
                JellyManBasementMission?.IncrementJellyDeliveredCount();
            }
        }, "Deliver", "miky.JellyManBasementMissionManager.DeliverJellyButton");
        
        ui.AddSpacer(6);

        ui.CreateLBDuo("Place Body Jelly on Jelly Car", "miky.JellyManBasementMissionManager.PlaceBodyJelly", () =>
        {
            for (var i = 0; i < WorldMissionWobblyIslandJellyManBasement.RequiredJellyDeliveredCount; i++)
            {
                JellyManBasementMission?.IncrementJellyConveyorDeliveredCount();
            }

            JellyManBasementMission?.CompletePostDeliveredJelliesConveyor();
        }, "Place", "miky.JellyManBasementMissionManager.PlaceBodyJellyButton");

        ui.AddSpacer(6);

        ui.CreateLBDuo("Place Steering Wheel", "miky.JellyManBasementMissionManager.PlaceSteeringWheel", () => JellyManBasementMission?.PlacedSteeringWheel(), "Place",
            "miky.JellyManBasementMissionManager.PlaceSteeringWheelButton");

        ui.AddSpacer(6);

        ui.CreateLBDuo("Finish Jelly Car", "miky.JellyManBasementMissionManager.FinishJellyCar", () => JellyManBasementMission?.CompleteBuiltJellyCar(), "Finish",
            "miky.JellyManBasementMissionManager.FinishJellyCarButton");

        ui.AddSpacer(6);

        ui.CreateLBDuo("Teleport to Jelly Man Basement", "miky.JellyManBasementMissionManager.Teleport", TeleportToBasement, "Teleport",
            "miky.JellyManBasementMissionManager.TeleportButton");

        ui.AddSpacer(6);
    }

    public void TeleportToBasement()
    {
        var mission = JellyManBasementMission;

        if (!mission)
        {
            return;
        }

        var playerController = GameInstance.Instance.GetFirstLocalPlayerController();

        if (!playerController)
        {
            return;
        }

        var Player = new PlayerRef();
        Player.SetPlayerController(playerController);

        Player.ControllerInteractor.ForceRequestExit();
        Player.Character.SetPlayerPosition(mission.transform.position);
    }

    public override void Update()
    {
    }

    public override void RefreshUI()
    {
    }

    public override string Name => "Jelly Man Basement Mission Manager";
    public override string Description => "";
    public override HacksTab HacksTab => Plugin.ProgressionTab;

    public static WorldMissionWobblyIslandJellyManBasement JellyManBasementMission => WorldMissionManager.Instance?.GetFirstMissionByType<WorldMissionWobblyIslandJellyManBasement>();
}

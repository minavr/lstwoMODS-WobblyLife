using IngameDebugConsole;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Reflection;
using UnityEngine;
using lstwoMODS_WobblyLife.UI.TabMenus;
using lstwoMODS_Core;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_Core.Hacks;

namespace lstwoMODS_WobblyLife.Hacks;

internal class MissionManager : BaseHack
{
    public override string Name => "Mission Manager";
    public override string Description => "Completes all Active Missions";
    public override HacksTab HacksTab => Plugin.SaveHacksTab;

    private HacksUIHelper.LDBTrio completeMissionLDB;
    private HacksUIHelper.LDBTrio uncompleteMissionLDB;

    private List<WorldMission> missions;

    public void CompleteActiveMissions()
    {
        var missions = WorldMissionManager.Instance.GetActiveMissions();

        foreach (var mission in missions)
        {
            mission.CompleteMission();
        }
    }

    public void CompleteAllMissions()
    {
        var missions = WorldMissionManager.Instance.GetAllMissions();

        foreach (var mission in missions)
        {
            mission.CompleteMission();
        }
    }

    // Writes the in-memory save data (including the mission-completion list we just
    // mutated via Uncomplete) out to disk. Without this the reset is lost the moment
    // the game's autosave/quit-save runs from its own state. Matches AzzaMods: the
    // reset only "sticks" once it is written to the save file AND the world is reloaded.
    private void SaveMissions()
    {
        if (SaveGameManager.InstanceExists && SaveGameManager.Instance != null)
        {
            SaveGameManager.Instance.SaveAll();
        }
    }

    public void UncompleteAllMissions()
    {
        if (!SaveGameManager.InstanceExists || SaveGameManager.Instance == null)
        {
            return;
        }

        var saveMissionData = SaveGameManager.Instance.GetSaveMissionData();
        var missions = WorldMissionManager.Instance.GetAllMissions();

        foreach (var mission in missions)
        {
            saveMissionData.Uncomplete(mission.GetGuid());
        }

        SaveMissions();
    }

    public void UncompleteCompletedMissions()
    {
        if (!SaveGameManager.InstanceExists || SaveGameManager.Instance == null)
        {
            return;
        }

        var saveMissionData = SaveGameManager.Instance.GetSaveMissionData();
        var missions = WorldMissionManager.Instance.GetCompletedMissions();

        foreach (var mission in missions)
        {
            saveMissionData.Uncomplete(mission.GetGuid());
        }

        SaveMissions();
    }

    public void CompleteMission(WorldMission mission)
    {
        mission.CompleteMission();
    }

    public void UncompleteMission(WorldMission mission)
    {
        if (!SaveGameManager.InstanceExists || SaveGameManager.Instance == null)
        {
            return;
        }

        SaveGameManager.Instance.GetSaveMissionData().Uncomplete(mission.GetGuid());
        SaveMissions();
    }

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateLBBTrio("Complete Missions", "lstwo.MissionManager.CompleteMissions", CompleteActiveMissions, "Complete Active", "lstwo.MissionManager.CompleteActive",
            CompleteAllMissions, "Complete All", "lstwo.MissionManager.CompleteAll");

        ui.AddSpacer(6);

        ui.CreateLBBTrio("Reset Missions", "lstwo.MissionManager.ResetMissions", UncompleteCompletedMissions, "Reset Completed", "lstwo.MissionManager.ResetCompleted",
            UncompleteAllMissions, "Reset All", "lstwo.MissionManager.ResetAll");

        ui.AddSpacer(6);

        ui.CreateLabel("<i>Resetting writes to the save file. To apply it: Reset, then Save & Quit to the main menu, then reload your save.</i>");

        ui.AddSpacer(6);

        completeMissionLDB = ui.CreateLDBTrio("Complete Mission", "lstwo.MissionManager.CompleteMission", "Select Mission", buttonText: "Complete");
        completeMissionLDB.Button.OnClick = () =>
        {
            if(missions.Count > 0 && completeMissionLDB.Dropdown.value < missions.Count)
            {
                CompleteMission(missions[completeMissionLDB.Dropdown.value]);
            }
        };

        ui.AddSpacer(6);

        uncompleteMissionLDB = ui.CreateLDBTrio("Reset Mission", "lstwo.MissionManager.UncompleteMission", "Select Mission", buttonText: "Reset");
        uncompleteMissionLDB.Button.OnClick = () =>
        {
            if (missions.Count > 0 && uncompleteMissionLDB.Dropdown.value < missions.Count)
            {
                UncompleteMission(missions[uncompleteMissionLDB.Dropdown.value]);
            }
        };

        ui.AddSpacer(6);
    }

    public override void RefreshUI()
    {
        missions = WorldMissionManager.Instance.GetAllMissions().ToList();

        completeMissionLDB.Dropdown.ClearOptions();
        uncompleteMissionLDB.Dropdown.ClearOptions();

        foreach (var mission in missions)
        {
            completeMissionLDB.Dropdown.options.Add(new(mission.GetWorldMissionInfo().GetMissionTitle()));
            uncompleteMissionLDB.Dropdown.options.Add(new(mission.GetWorldMissionInfo().GetMissionTitle()));
        }

        completeMissionLDB.Dropdown.RefreshShownValue();
        uncompleteMissionLDB.Dropdown.RefreshShownValue();
    }

    public override void Update()
    {
    }
}
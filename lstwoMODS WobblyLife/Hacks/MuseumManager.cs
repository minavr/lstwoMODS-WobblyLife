using HarmonyLib;
using lstwoMODS_WobblyLife.UI.TabMenus;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using lstwoMODS_Core;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_Core.Hacks;

namespace lstwoMODS_WobblyLife.Hacks;

public class MuseumManager : BaseHack
{
    private static bool forceFinishMuseum = false;

    public override string Name => "Museum Manager";

    public override string Description => "";

    public override HacksTab HacksTab => Plugin.SaveHacksTab;

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateToggle("lstwo.MuseumManager.forceFinishMuseumToggle", "Force Finish all Museum Collections", (b) => forceFinishMuseum = b);

        ui.AddSpacer(6);

        ui.CreateButton("Unlock All Artifacts", UnlockAllArtifacts, "lstwo.MuseumManager.UnlockAllArtifacts");

        ui.AddSpacer(6);
    }

    private static void UnlockAllArtifacts()
    {
        var museum = WorldMissionManager.Instance?.GetFirstMissionByType<WorldMissionMuseum>();

        if (!museum)
        {
            Debug.Log("[MuseumManager] No WorldMissionMuseum found in the current world (load a save first).");
            return;
        }

        // Primary path: drive the real in-world artifacts through their public SetFound(true).
        // This is the exact same call the deposit interaction makes, so it writes the save data,
        // reveals the display model and replicates over the network. Only artifacts whose objects
        // are currently loaded in the scene are covered here.
        var sceneArtifacts = UnityEngine.Object.FindObjectsOfType<MuseumArtifact>();
        var unlockedGUIDs = new HashSet<Guid>();
        var sceneUnlocked = 0;

        foreach (var artifact in sceneArtifacts)
        {
            if (!artifact)
            {
                continue;
            }

            var guid = artifact.GetGuid();

            try
            {
                // SetFound returns true when the found-state actually changed.
                if (artifact.SetFound(true))
                {
                    sceneUnlocked++;
                }

                unlockedGUIDs.Add(guid);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[MuseumManager] Failed to SetFound on artifact " + guid + ": " + e.Message);
            }
        }

        // Completeness path: enumerate every required artifact GUID declared by the museum's
        // collections (private MissionMuseumCollectionData[] collectionDatas, each with a private
        // List<Guid> requiredArtifactsGUID) and mark any that weren't covered by a scene object as
        // found directly on the mission. WorldMissionMuseum.SetFound(Transform, bool, Guid) writes
        // to the same museumData save record. We pass the museum's own transform as a non-null
        // reveal target to avoid the callback coroutine dereferencing a null transform.
        var dataUnlocked = 0;
        var collectionDatas = (MissionMuseumCollectionData[])typeof(WorldMissionMuseum)
            .GetField("collectionDatas", Plugin.Flags)?.GetValue(museum);

        if (collectionDatas != null)
        {
            var requiredField = typeof(MissionMuseumCollectionData).GetField("requiredArtifactsGUID", Plugin.Flags);

            foreach (var collection in collectionDatas)
            {
                if (!collection)
                {
                    continue;
                }

                var required = (List<Guid>)requiredField?.GetValue(collection);

                if (required == null)
                {
                    continue;
                }

                foreach (var guid in required)
                {
                    if (unlockedGUIDs.Contains(guid) || museum.HasFound(guid))
                    {
                        continue;
                    }

                    try
                    {
                        if (museum.SetFound(museum.transform, true, guid))
                        {
                            dataUnlocked++;
                        }

                        unlockedGUIDs.Add(guid);
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("[MuseumManager] Failed to SetFound on mission for GUID " + guid + ": " + e.Message);
                    }
                }
            }
        }
        else
        {
            Debug.Log("[MuseumManager] Could not read collectionDatas via reflection; only scene artifacts were unlocked.");
        }

        // Persist to the active save slot so the unlock survives a reload.
        try
        {
            if (SaveGameManager.InstanceExists)
            {
                SaveGameManager.InstanceRaw.ForceSaveNextFrame();
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[MuseumManager] Could not request a save: " + e.Message);
        }

        Debug.Log("[MuseumManager] Unlocked artifacts. Scene objects newly found: " + sceneUnlocked
            + ", data-only newly found: " + dataUnlocked
            + ", total artifacts touched: " + unlockedGUIDs.Count + ".");
    }

    public override void RefreshUI()
    {
    }

    public override void Update()
    {
    }

    public class WorldMissionMuseumPatch
    {
        [HarmonyPatch(typeof(WorldMissionMuseum), "HasCompletedAllCollections")]
        [HarmonyPrefix]
        public static bool Prefix(ref bool __result)
        {
            if (forceFinishMuseum)
            {
                __result = true;
                return false;
            }
            else
            {
                return true;
            }
        }
    }
}
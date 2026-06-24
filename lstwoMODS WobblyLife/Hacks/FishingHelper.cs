using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using Random = UnityEngine.Random;

namespace lstwoMODS_WobblyLife.Hacks;

public class FishingHelper : BaseHack
{
    public static void UnlockFishCatchable(FishCatchableScriptableObject fishCatchable)
    {
        if (!fishCatchable)
        {
            return;
        }
        
        var controller = GameInstance.Instance.GetFirstLocalPlayerController();

        if (!controller || !controller.IsLocal())
        {
            return;
        }
            
        var playerControllerUnlocker = controller.GetPlayerControllerUnlocker();
            
        if (playerControllerUnlocker)
        {
            playerControllerUnlocker.PromptFishCaught(fishCatchable);
        }
            
        var firstActiveMissionByType = UnitySingleton<WorldMissionManager>.Instance.GetFirstActiveMissionByType<WorldMissionFishing>();

        if (firstActiveMissionByType)
        {
            firstActiveMissionByType.IncrementCaughtCount(fishCatchable.GetAssetid(), controller);
        }
    }

    public static void LockFishCatchable(FishCatchableScriptableObject fishCatchable)
    {
        if (!fishCatchable)
        {
            return;
        }

        var controller = GameInstance.Instance.GetFirstLocalPlayerController();

        if (!controller || !controller.IsLocal())
        {
            return;
        }

        // There is no public "reset caught count" API. WorldMissionFishing.GetCaughtData(assetid)
        // returns the live FishingCaughtData object (a reference type) whose caughtCount field is
        // public, so zeroing it directly mutates the underlying save data. Fall back to the
        // non-active lookup if the mission isn't currently active.
        var mission = UnitySingleton<WorldMissionManager>.Instance.GetFirstActiveMissionByType<WorldMissionFishing>()
                      ?? UnitySingleton<WorldMissionManager>.Instance.GetFirstMissionByType<WorldMissionFishing>();

        if (!mission)
        {
            return;
        }

        var caughtData = mission.GetCaughtData(fishCatchable.GetAssetid());

        if (caughtData != null)
        {
            caughtData.caughtCount = 0;
        }
    }
    
    public override void ConstructUI(GameObject root)
    {
        new Harmony("lstwo.lstwoMODS_WobblyLife.FishingHelper").PatchAll(typeof(Patches));
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateToggle("lstwo.FishingHelper.InstantFishBite", "Instant Fish Bite", (b) => bInstantFishBite = b);

        ui.AddSpacer(6);

        ui.CreateToggle("lstwo.FishingHelper.EasyFishing", "Easy Fishing", (b) => bEasyFishing = b);

        ui.AddSpacer(6);

        easyFishingStrengthLIB = ui.CreateLIBTrio("Easy Fishing Strength (0..1)", "lstwo.FishingHelper.EasyFishingStrength", "0.85");
        easyFishingStrengthLIB.Input.Component.characterValidation = UnityEngine.UI.InputField.CharacterValidation.Decimal;
        easyFishingStrengthLIB.Button.OnClick = () =>
        {
            if (float.TryParse(easyFishingStrengthLIB.Input.Text, out var parsed))
            {
                easyFishingStrength = Mathf.Clamp01(parsed);
                easyFishingStrengthLIB.Input.Text = easyFishingStrength.ToString();
            }
        };

        ui.AddSpacer(6);

        ui.CreateToggle("lstwo.FishingHelper.ForceFishArea", "Force Fish Area", (b) => bForceFishArea = b);

        ui.AddSpacer(6);

        forcedFishAreaLDB = ui.CreateLDBTrio("Forced Fish Area", "lstwo.FishingHelper.ForcedFishArea");
        forcedFishAreaLDB.Button.OnClick = () =>
        {
            var selectedIndex = forcedFishAreaLDB.Dropdown.value;
            
            if (selectedIndex < fishAreas?.Count)
            {
                forcedFishArea = fishAreas[selectedIndex];
            }
        };
        
        ui.AddSpacer(6);

        ui.CreateToggle("lstwo.FishingHelper.ForceFishRarity", "Force Fish Rarity", (b) => bForceFishRarity = b);

        ui.AddSpacer(6);

        forcedFishRarityLDB = ui.CreateLDBTrio("Forced Fish Rarity", "lstwo.FishingHelper.ForcedFishRarity");
        forcedFishRarityLDB.Button.OnClick = () =>
        {
            var selectedIndex = forcedFishRarityLDB.Dropdown.value;
            
            if (selectedIndex < fishRarities?.Count)
            {
                forcedFishRarity = fishRarities[selectedIndex];
            }
        };
        
        ui.AddSpacer(6);

        unlockFishLDB = ui.CreateLDBTrio("Selected Fish", "lstwo.FishingHelper.UnlockFish");
        unlockFishLDB.Button.OnClick = () =>
        {
            var selectedIndex = unlockFishLDB.Dropdown.value;

            if (selectedIndex < allFishCatchables?.Count)
            {
                UnlockFishCatchable(allFishCatchables[selectedIndex]);
            }
        };

        ui.AddSpacer(6);

        ui.CreateLBBTrio("Selected Fish", "lstwo.FishingHelper.UnlockLockFish",
            () =>
            {
                var selectedIndex = unlockFishLDB.Dropdown.value;

                if (selectedIndex < allFishCatchables?.Count)
                {
                    UnlockFishCatchable(allFishCatchables[selectedIndex]);
                }
            }, "Unlock", "lstwo.FishingHelper.UnlockFishButton",
            () =>
            {
                var selectedIndex = unlockFishLDB.Dropdown.value;

                if (selectedIndex < allFishCatchables?.Count)
                {
                    LockFishCatchable(allFishCatchables[selectedIndex]);
                }
            }, "Lock", "lstwo.FishingHelper.LockFishButton");

        ui.AddSpacer(6);

        ui.CreateLBBTrio("All Fish", "lstwo.FishingHelper.UnlockLockAllFish",
            () =>
            {
                if (allFishCatchables == null)
                {
                    return;
                }

                foreach (var fishCatchable in allFishCatchables)
                {
                    UnlockFishCatchable(fishCatchable);
                }
            }, "Unlock All", "lstwo.FishingHelper.UnlockAllFishButton",
            () =>
            {
                if (allFishCatchables == null)
                {
                    return;
                }

                foreach (var fishCatchable in allFishCatchables)
                {
                    LockFishCatchable(fishCatchable);
                }
            }, "Lock All", "lstwo.FishingHelper.LockAllFishButton");

        ui.AddSpacer(6);
    }

    public override void Update()
    {
    }

    public override void RefreshUI()
    {
        fishAreas = FishingSystem.Instance.GetAllFishingArea().ToList();
        fishRarities = (Enum.GetValues(typeof(FishCatchableRarity)) as FishCatchableRarity[])?.ToList();
        allFishCatchables = new();
        
        forcedFishAreaLDB.Dropdown.ClearOptions();
        forcedFishRarityLDB.Dropdown.ClearOptions();
        unlockFishLDB.Dropdown.ClearOptions();

        foreach (var area in fishAreas)
        {
            forcedFishAreaLDB.Dropdown.options.Add(new(area.GetTitleText()));

            foreach (var fish in area.GetAllCatchables())
            {
                if (allFishCatchables.Contains(fish))
                {
                    continue;
                }
                
                allFishCatchables.Add(fish);
                unlockFishLDB.Dropdown.options.Add(new(fish.GetFishTitle()));
            }
        }

        if (fishRarities != null)
        {
            foreach (var fishRarity in fishRarities)
            {
                forcedFishRarityLDB.Dropdown.options.Add(new(fishRarity.ToString()));
            }
        }

        forcedFishAreaLDB.Dropdown.RefreshShownValue();
        forcedFishRarityLDB.Dropdown.RefreshShownValue();
        unlockFishLDB.Dropdown.RefreshShownValue();

        if (easyFishingStrengthLIB != null) easyFishingStrengthLIB.Input.Text = easyFishingStrength.ToString();
    }

    public override string Name => "Fishing Helper";
    public override string Description => "";
    public override HacksTab HacksTab => Plugin.SaveHacksTab;

    private static bool bInstantFishBite;
    private static bool bEasyFishing;
    // Easy Fishing tuning strength, 0..1. 0 = no help, ~0.85 (default) = very easy,
    // 1 = fish nearly frozen + steady catch progress. See DriverUpdateCatchingPostfix
    // for how this maps onto the fish-speed scale and the per-frame catch-progress nudge.
    private static float easyFishingStrength = 0.85f;
    private static bool bForceFishArea;
    private static FishAreaScriptableObject forcedFishArea;
    private static bool bForceFishRarity;
    private static FishCatchableRarity forcedFishRarity;
    
    private HacksUIHelper.LDBTrio forcedFishAreaLDB;
    private HacksUIHelper.LDBTrio forcedFishRarityLDB;
    private HacksUIHelper.LDBTrio unlockFishLDB;
    private HacksUIHelper.LIBTrio easyFishingStrengthLIB;

    private List<FishAreaScriptableObject> fishAreas;
    private List<FishCatchableRarity> fishRarities;
    private List<FishCatchableScriptableObject> allFishCatchables;

    public class Patches
    {
        [HarmonyPatch(typeof(FishingSystem), "UpdateAwaitCatchable")]
        [HarmonyPrefix]
        public static bool UpdateAwaitCatchablePrefix(float currentTime, ref FishingAwaitingCatchable catchable)
        {
            if (catchable.bFoundCatchable)
            {
                if (!(currentTime - catchable.timeSinceEvent >= 3f))
                {
                    return false;
                }
                
                catchable.timeSinceEvent = currentTime;
                catchable.bFoundCatchable = false;
                var onMissed = catchable.onMissed;

                onMissed?.Invoke();
                return false;
            }

            if (!(currentTime - catchable.timeSinceEvent >= catchable.secondsTillNextFind) && !bInstantFishBite)
            {
                return false;
            }
            
            catchable.RefreshSecondsTillNextFind();
            FishCatchableScriptableObject fishCatchableScriptableObject = null;
            
            if (catchable != null && catchable.fishArea)
            {
                fishCatchableScriptableObject = catchable.fishArea.GetRandomFishCatchable();
            }

            if (fishCatchableScriptableObject == null)
            {
                return false;
            }
            
            var onCatchable = catchable.onCatchable;
            
            onCatchable?.Invoke(catchable.fishArea, fishCatchableScriptableObject);
            catchable.bFoundCatchable = true;

            return false;
        }

        [HarmonyPatch(typeof(FishAreaScriptableObject), "GetRandomFishCatchable")]
        [HarmonyPrefix]
        public static bool GetRandomFishCatchablePrefix(ref FishCatchableScriptableObject __result, ref FishAreaScriptableObject __instance)
        {
            var sr = new QuickReflection<FishAreaScriptableObject>(null, BindingFlags.Static | BindingFlags.NonPublic);
            var r = new QuickReflection<FishAreaScriptableObject>(__instance, Plugin.Flags);

            foreach (var fishCatchableRarity in (FishCatchableRarity[]) Enum.GetValues(typeof(FishCatchableRarity)))
            {
                if (((Dictionary<FishCatchableRarity, float>)sr.GetField("RarityPercent")).TryGetValue(fishCatchableRarity, out var chance))
                {
                    if (chance == 0f)
                    {
                        continue;
                    }
                    
                    var value = Random.value;

                    Debug.Log(bForceFishRarity);
                    Debug.Log(forcedFishRarity);
                    Debug.Log(fishCatchableRarity);

                    if (!bForceFishRarity && chance < value || (bForceFishRarity && forcedFishRarity != fishCatchableRarity))
                    {
                        continue;
                    }
                    
                    var randomFishCatchable_Internal = (FishCatchableScriptableObject) r.GetMethod("GetRandomFishCatchable_Internal", fishCatchableRarity);

                    if (!randomFishCatchable_Internal)
                    {
                        continue;
                    }
                    
                    __result = randomFishCatchable_Internal;
                    return false;
                }

                Debug.LogError(fishCatchableRarity + " doesn't have a RarityPercent");
            }
            
            __result = null;
            return false;
        }

        [HarmonyPatch(typeof(FishingSystem), "SampleArea")]
        [HarmonyPrefix]
        public static bool SampleAreaPrefix(ref FishAreaScriptableObject __result)
        {
            if (bForceFishArea)
            {
                __result = forcedFishArea;
                return false;
            }

            return true;
        }

        // Easy Fishing.
        // The reel-in / tug-of-war minigame is driven per-frame (on the driving player) by
        // FishingRod.DriverUpdateCatching. The struggle state lives in private instance fields on
        // FishingRod that are seeded from the fish's FishDifficultyScriptableObject:
        //   - fishCurrentSpeed / fishTargetSpeed : how hard the fish swims/drags the rod around
        //                                          (the lever that yanks the rod out of alignment).
        //   - fishPullingValue                   : the 0..1 catch-progress bar. It STARTS at 0.5,
        //                                          the fish is CAUGHT when it reaches >= 1f and the
        //                                          attempt FAILS when it drops below 0f.
        //   - fishSleepPullTimeSeconds           : an UNRELATED seconds-scale threshold (compared
        //                                          against fishPullingDelta) used to make the fish
        //                                          "sleep" — it is NOT the catch target.
        // A postfix runs after the original frame's logic so we just nudge those values: weaken the
        // fish's drag and gently push the 0..1 catch-progress upward. NO transpiler — plain postfix
        // + reflection. The amount of help is driven by the user-tunable easyFishingStrength (0..1):
        //   strength 0    -> no help at all (speedScale 1, no pull nudge),
        //   strength ~0.85 (default) -> speedScale ~0.19 (close to the old hardcoded ~0.15),
        //   strength 1    -> fish nearly frozen and a steady climb toward a guaranteed catch.
        [HarmonyPatch(typeof(FishingRod), "DriverUpdateCatching")]
        [HarmonyPostfix]
        public static void DriverUpdateCatchingPostfix(FishingRod __instance)
        {
            if (!bEasyFishing || !__instance)
            {
                return;
            }

            try
            {
                var s = Mathf.Clamp01(easyFishingStrength);

                // Higher strength -> the fish's drag is scaled closer to zero (s=0 -> 1x, no change;
                // s=1 -> 0.05x, almost frozen). This replaces the two old hardcoded 0.15 factors.
                var speedScale = Mathf.Lerp(1f, 0.05f, s);

                var r = new QuickReflection<FishingRod>(__instance, Plugin.Flags);

                // Weaken the fish's drag so it is much harder for it to pull the rod out of alignment.
                if (r.GetField("fishCurrentSpeed") is float fishCurrentSpeed)
                {
                    r.SetField("fishCurrentSpeed", fishCurrentSpeed * speedScale);
                }

                if (r.GetField("fishTargetSpeed") is float fishTargetSpeed)
                {
                    r.SetField("fishTargetSpeed", fishTargetSpeed * speedScale);
                }

                // Nudge the 0..1 catch-progress bar up by a small bounded amount each frame so the
                // catch climbs steadily without instantly auto-winning. At s=0 there is no nudge; at
                // s=1 it adds up to ~0.02/frame. We only ever raise the value (never drop it) and
                // cap it just under 1f so the original >=1f "caught" branch still fires naturally.
                var pullBoost = Mathf.Lerp(0f, 0.02f, s);

                if (pullBoost > 0f && r.GetField("fishPullingValue") is float fishPullingValue)
                {
                    var boosted = Mathf.Min(fishPullingValue + pullBoost, 0.98f);

                    if (boosted > fishPullingValue)
                    {
                        r.SetField("fishPullingValue", boosted);
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogError("FishingHelper.DriverUpdateCatchingPostfix failed: " + e);
            }
        }
    }
}
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using lstwoMODS_Core;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_Core.Hacks;

namespace lstwoMODS_WobblyLife.Hacks;

public class BuyUnlimitedHouses : BaseHack
{
    public static bool enabled = false;

    public override string Name => "(azza) Buy Unlimited Houses";

    public override string Description => "";

    public override HacksTab HacksTab => Plugin.ClientHacksTab;

    public override void ConstructUI(GameObject root)
    {
        // Wrap patching so a failure can never abort the rest of ConstructUI (which would
        // leave the toggle unbuilt and the patches in a half-applied state).
        try
        {
            new Harmony("lstwo.NotAzza.BuyUnlimitedHouses").PatchAll(typeof(Patches));
        }
        catch (Exception e)
        {
            Debug.LogError("[lstwoMODS BuyUnlimitedHouses] Harmony patch failed: " + e.Message);
        }
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateToggle("lstwo.BuyUnlimitedHouses.EnableBuyUnlimitedHouses", "Enable Unlimited Houses (Only for you)", (b) => enabled = b);

        ui.AddSpacer(6);
    }

    public override void RefreshUI()
    {
    }

    public override void Update()
    {
    }

    public static class Patches
    {
        [HarmonyPatch(typeof(UIPlayerBasedHouseBuyHouse), "Show", new Type[] { typeof(BuyHouseSign) })]
        [HarmonyPrefix]
        public static bool Show(ref UIPlayerBasedHouseBuyHouse __instance, ref BuyHouseSign houseSign)
        {
            // Mod off -> let the game's own Show run (don't be stricter than vanilla, which
            // would otherwise disable the buy button whenever you already own a house).
            if (!enabled)
            {
                return true;
            }

            var r = new QuickReflection<UIPlayerBasedHouseBuyHouse>(__instance, Plugin.Flags);

            r.SetField("houseSign", houseSign);
            __instance.Show();
            BuyableHouse buyableHouse = houseSign.GetBuyableHouse();
            if (!buyableHouse)
            {
                return false;
            }
            int num = 0;
            if (__instance.GetPlayerController())
            {
                PlayerControllerEmployment playerControllerEmployment = __instance.GetPlayerController().GetPlayerControllerEmployment();
                if (playerControllerEmployment)
                {
                    num = playerControllerEmployment.GetLocalMoney();
                }
            }
            PlayerControllerUnlocker playerControllerUnlocker = __instance.GetPlayerController().GetPlayerControllerUnlocker();
            bool flag = playerControllerUnlocker && playerControllerUnlocker.IsHouseUnlocked(buyableHouse);
            bool flag2 = playerControllerUnlocker && playerControllerUnlocker.GetHousesUnlockedCount() >= 1 && !enabled;
            if ((Button)r.GetField("buyButton"))
            {
                // Enabled here (early-returned above otherwise): keep the button clickable for
                // any house you don't already own. Money is checked at purchase time, not here,
                // so being short on cash no longer greys out the button.
                ((Button)r.GetField("buyButton")).interactable = buyableHouse && !flag && !flag2;
            }
            if ((Button)r.GetField("cancelButton"))
            {
                ((Button)r.GetField("cancelButton")).interactable = true;
            }
            if ((TextMeshProUGUI)r.GetField("moneyText"))
            {
                ((TextMeshProUGUI)r.GetField("moneyText")).text = "$" + buyableHouse.GetHousePrice().ToString();
            }
            if ((Button)r.GetField("sellButton"))
            {
                ((Button)r.GetField("sellButton")).interactable = flag;
            }
            return false;
        }

        // The one-house limit ("you already own a house" / sell-previous prompt) lives in
        // UIPlayerBasedHouseBuyHouse.TryPurchaseHouse_Internal in WL 1.0.0.3 (the old Show
        // patch only kept the buy button clickable). When the mod is enabled, buy the house
        // directly and skip that limit. BuyHouseSign.Buy -> BuyableHouse.Buy only checks
        // money + whether THIS house is already owned, never the house count.
        [HarmonyPatch(typeof(UIPlayerBasedHouseBuyHouse), "TryPurchaseHouse_Internal")]
        [HarmonyPrefix]
        public static bool TryPurchaseHouse_Internal(ref UIPlayerBasedHouseBuyHouse __instance)
        {
            if (!enabled)
            {
                return true; // off -> vanilla behaviour (limit + sell prompt)
            }

            var r = new QuickReflection<UIPlayerBasedHouseBuyHouse>(__instance, Plugin.Flags);
            var houseSign = (BuyHouseSign)r.GetField("houseSign");
            var playerController = __instance.GetPlayerController();
            if (!houseSign || !playerController)
            {
                return false;
            }

            var buyableHouse = houseSign.GetBuyableHouse();
            if (!buyableHouse)
            {
                return false;
            }

            var unlocker = playerController.GetPlayerControllerUnlocker();
            if (unlocker && unlocker.IsHouseUnlocked(buyableHouse))
            {
                return false; // already own this exact house
            }

            int money = 0;
            var employment = playerController.GetPlayerControllerEmployment();
            if (employment)
            {
                money = employment.GetLocalMoney();
            }
            if (!buyableHouse.IsEnoughMoney(money))
            {
                return false; // not enough money -> don't buy
            }

            houseSign.Buy(playerController);

            if ((Button)r.GetField("buyButton"))
            {
                ((Button)r.GetField("buyButton")).interactable = false;
            }
            return false;
        }

        // Wobbly Life permanently stores at most 2 houses: PlayerControllerUnlocker.UnlockHouse only
        // calls AddHouse when the owned count is <= 1, so a 3rd purchase deducts money (in
        // BuyableHouse.Buy, before UnlockHouse) but never unlocks the house. This postfix steps in
        // ONLY when the mod is on and the game's UnlockHouse refused (__result == false): it adds the
        // house via the public save API and fires the game's own unlock side-effects, so 3rd+ houses
        // truly unlock (door works, money already matched). No IL editing — runs only on purchase,
        // fully try/caught, so it can never destabilise the per-frame hack loop like the transpiler did.
        [HarmonyPatch(typeof(PlayerControllerUnlocker), "UnlockHouse", new Type[] { typeof(Scene), typeof(Guid) })]
        [HarmonyPostfix]
        public static void UnlockHousePostfix(PlayerControllerUnlocker __instance, Scene scene, Guid houseGUID, ref bool __result)
        {
            if (!enabled || __result)
            {
                return; // mod off, or the game already unlocked it normally (you owned < 2)
            }

            try
            {
                var pcField = typeof(PlayerControllerUnlocker).GetField("playerController", Plugin.Flags);
                var pc = pcField?.GetValue(__instance) as PlayerController;
                if (pc == null)
                {
                    return;
                }

                var data = pc.GetPlayerPersistentData();
                if (data == null)
                {
                    return;
                }

                if (data.HousesData.ContainsHouse(scene, houseGUID))
                {
                    __result = true; // already owned
                    return;
                }

                if (data.HousesData.AddHouse(scene, houseGUID))
                {
                    __result = true;

                    // Fire the game's own unlock side-effects (BuyableHouseManager / sign / door).
                    var onUnlocked = typeof(PlayerControllerUnlocker).GetMethod("OnHouseUnlocked", Plugin.Flags);
                    onUnlocked?.Invoke(__instance, new object[] { scene, houseGUID });

                    Debug.Log("[lstwoMODS BuyUnlimitedHouses] Force-unlocked extra house (bypassed the 2-house cap).");
                }
            }
            catch (Exception e)
            {
                Debug.LogError("[lstwoMODS BuyUnlimitedHouses] extra-house unlock failed: " + e.Message);
            }
        }
    }
}
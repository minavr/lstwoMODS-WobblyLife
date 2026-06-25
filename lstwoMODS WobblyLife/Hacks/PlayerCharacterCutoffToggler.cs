using HarmonyLib;
using MikysMods.UI.TabMenus;
using UnityEngine;
using lstwoMODS_Core;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_Core.Hacks;

namespace MikysMods.Hacks;

public class PlayerCharacterCutoffToggler : BaseHack
{
    public override string Name => "Player Character Cutoff Toggler";
    public override string Description => "";
    public override HacksTab HacksTab => Plugin.ClientHacksTab;

    private static bool characterCutoff = true;

    public override void ConstructUI(GameObject root)
    {
        new Harmony("miky.MikysMods.CharacterManager").PatchAll(typeof(HarmonyPatches));
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateToggle("miky.MuseumManager.cutoff", "Allow Player Character Cutoff", (b) => characterCutoff = b, true);

        ui.AddSpacer(6);
    }

    public override void RefreshUI()
    {
    }

    public override void Update()
    {
    }

    public static class HarmonyPatches
    {
        [HarmonyPatch(typeof(CameraFocusPlayerCharacter), "UpdateCamera")]
        [HarmonyPostfix]
        [HarmonyPriority(100)]
        static void PostfixUpdateCamera(CameraFocusPlayerCharacter __instance, GameplayCamera camera)
        {
            __instance.SetUsingCharacterCutoff(characterCutoff);
        }
    }
}
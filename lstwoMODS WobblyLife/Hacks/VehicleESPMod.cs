using System.Collections.Generic;
using HarmonyLib;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;
using lstwoMODS_WobblyLife.Hacks.ESP;

namespace lstwoMODS_WobblyLife.Hacks;

public class VehicleESPMod : BaseHack
{
    private Slider _colorR, _colorG, _colorB;

    private void ApplyCustomColor()
    {
        if (_colorR == null || _colorG == null || _colorB == null)
        {
            return;
        }

        ESPManager.vehicleTracker.customColor = new Color(_colorR.value, _colorG.value, _colorB.value, 1f);
    }

    public override void ConstructUI(GameObject root)
    {
        new Harmony("lstwo.lstwoMODS_WobblyLife.VehicleESP").PatchAll(typeof(Patches));
        var ui = new HacksUIHelper(root);
        
        ui.AddSpacer(6);
        
        ui.CreateToggle("lstwo.VehicleESP.Enabled", "Enable Vehicle ESP", b => ESPManager.vehicleTracker.draw = b);
        
        ui.AddSpacer(6);
        
        ui.CreateToggle("lstwo.VehicleESP.DrawLines", "Draw Lines", b => ESPManager.vehicleTracker.drawLines = b);
        
        ui.AddSpacer(6);
        
        ui.CreateToggle("lstwo.VehicleESP.DrawBoxes", "Draw Boxes", b => ESPManager.vehicleTracker.drawBoxes = b);
        
        ui.AddSpacer(6);
        
        ui.CreateToggle("lstwo.VehicleESP.DrawText", "Draw Text", b => ESPManager.vehicleTracker.drawText = b);

        ui.AddSpacer(6);

        var maxDistTrio = ui.CreateLIBTrio("Max ESP Distance", "lstwo.VehicleESP.MaxDistance", "300", null, "Apply");
        maxDistTrio.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        maxDistTrio.Input.Text = ESPManager.vehicleTracker.maxDistance.ToString();
        maxDistTrio.Button.OnClick = () =>
        {
            if (float.TryParse(maxDistTrio.Input.Text, out var dist))
            {
                ESPManager.vehicleTracker.maxDistance = dist;
            }
        };

        ui.AddSpacer(6);

        ui.CreateToggle("lstwo.VehicleESP.UseCustomColor", "Use Custom ESP Color", b =>
        {
            ESPManager.vehicleTracker.useCustomColor = b;
            ApplyCustomColor();
        });

        ui.AddSpacer(6);

        ui.CreateLabel("Custom ESP Color (R / G / B)");

        _colorR = ui.CreateSlider("lstwo.VehicleESP.ColorR");
        _colorG = ui.CreateSlider("lstwo.VehicleESP.ColorG");
        _colorB = ui.CreateSlider("lstwo.VehicleESP.ColorB");
        _colorR.minValue = _colorG.minValue = _colorB.minValue = 0f;
        _colorR.maxValue = _colorG.maxValue = _colorB.maxValue = 1f;
        _colorR.value = ESPManager.vehicleTracker.customColor.r;
        _colorG.value = ESPManager.vehicleTracker.customColor.g;
        _colorB.value = ESPManager.vehicleTracker.customColor.b;
        _colorR.onValueChanged.AddListener(_ => ApplyCustomColor());
        _colorG.onValueChanged.AddListener(_ => ApplyCustomColor());
        _colorB.onValueChanged.AddListener(_ => ApplyCustomColor());

        ui.AddSpacer(6);
    }

    public override void Update()
    {
    }

    public override void RefreshUI()
    {
        if (ESPManager.Instance == null)
        {
            new GameObject("ESP Behavior").AddComponent<ESPManager>();
        }
        else
        {
            ESPManager.Refresh();
        }
    }

    public override string Name => "Vehicle ESP";
    public override string Description => "";
    public override HacksTab HacksTab => Plugin.ClientHacksTab;

    public class Patches
    {
        private static bool _loggedEspError;

        // Defense-in-depth: an ESP failure must never break the patched game
        // method or flood the log. Swallow, log once, and let the game run.
        private static void LogEspErrorOnce(string what, System.Exception e)
        {
            if (_loggedEspError) return;
            _loggedEspError = true;
            Debug.LogWarning("[lstwoMODS ESP] " + what + " failed (further errors suppressed): " + e.Message);
        }

        [HarmonyPatch(typeof(PlayerVehicle), "OnEnable")]
        [HarmonyPrefix]
        private static bool PlayerVehicleOnEnablePatch(ref PlayerVehicle __instance)
        {
            try
            {
                ESPManager.vehicleTracker.AddTrackedObject(__instance.gameObject);
            }
            catch (System.Exception e)
            {
                LogEspErrorOnce("vehicle track", e);
            }
            return true;
        }

        [HarmonyPatch(typeof(PlayerVehicle), "OnDestroy")]
        [HarmonyPrefix]
        private static bool PlayerVehicleOnDestroyPatch(ref PlayerVehicle __instance)
        {
            try
            {
                ESPManager.vehicleTracker.RemoveTrackedObject(__instance.gameObject);
            }
            catch (System.Exception e)
            {
                LogEspErrorOnce("vehicle untrack", e);
            }
            return true;
        }
    }
}
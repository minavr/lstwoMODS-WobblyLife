using lstwoMODS_WobblyLife.UI.TabMenus;
using RuntimeInspectorNamespace;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using lstwoMODS_Core;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_Core.Hacks;
using UniverseLib.UI.Models;
using UnityEngine.Rendering.PostProcessing;
using UnityExplorer.UI;
using UnityExplorer;

namespace lstwoMODS_WobblyLife.Hacks;

public class RoadVehicleModifier : PlayerBasedHack
{
    public override string Name => "Road Vehicle Modifier";
    public override string Description => "";
    public override HacksTab HacksTab => Plugin.VehicleHacksTab;

    private PlayerVehicleRoad vehicle;
    private PlayerVehicleRoadMovement movement;
    private GameObject root;

    private HacksUIHelper.LIBTrio damageSpeed, topSpeedMph, boostPow, boostSeconds, downForce, wheelStiffness, acceleration;

    private Toggle indestructable, lockMovement, isPersonal, hasBoost;

    private Slider colorSliderR, colorSliderG, colorSliderB;
    private ButtonRef colorApplyBtn;
    private Color newVehicleColor = Color.white;

    // Caches the unmodified maxTorque per movement so the multiplier is always applied against the original value.
    private readonly Dictionary<PlayerVehicleRoadMovement, float> baseMaxTorque = new();

    public override void ConstructUI(GameObject root)
    {
        this.root = root;
            
        var ui = new HacksUIHelper(root);
            
        ui.AddSpacer(6);
            
        indestructable = ui.CreateToggle("lstwo.RoadVehicle.indestructible", "Is indestructible", (b) => vehicle.SetIndestructable(this, b));
        lockMovement = ui.CreateToggle("lstwo.RoadVehicle.lock movement", "Lock movement", (b) => vehicle.SetLockMovement(this, b));
        isPersonal = ui.CreateToggle("lstwo.RoadVehicle.is personal", "Is personal vehicle", (b) => vehicle.SetIsPersonalVehicle(b));

        ui.AddSpacer(6);

        damageSpeed = ui.CreateLIBTrio("Set damage speed multiplier", "lstwo.RoadVehicle.damage speed", "multiplier");
        damageSpeed.Button.OnClick = () => movement.SetDamageSpeedMul(float.Parse(damageSpeed.Input.Text));
        damageSpeed.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;

        ui.AddSpacer(6);

        topSpeedMph = ui.CreateLIBTrio("Set top speed in mph", "lstwo.RoadVehicle.top speed", "Top speed in mph");
        topSpeedMph.Button.OnClick = () =>
        {
            movement.GetType().GetField("defaultTopSpeedMph", Plugin.Flags).SetValue(movement, float.Parse(topSpeedMph.Input.Text));
            movement.SetTopSpeedMPHDefault();
        };
        topSpeedMph.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;

        ui.AddSpacer(6);

        // Acceleration multiplier — scales the private "maxTorque" (engine power) field. Supports 0 and negative values.
        acceleration = ui.CreateLIBTrio("Acceleration multiplier", "lstwo.RoadVehicle.acceleration", "Multiplier (e.g. 2, 0, -1)");
        acceleration.Button.OnClick = () =>
        {
            if (movement == null) return;

            if (!float.TryParse(acceleration.Input.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var mul))
                return;

            var field = typeof(PlayerVehicleRoadMovement).GetField("maxTorque", Plugin.Flags);
            if (field == null) return;

            if (!baseMaxTorque.TryGetValue(movement, out var baseTorque))
            {
                baseTorque = (float)field.GetValue(movement);
                baseMaxTorque[movement] = baseTorque;
            }

            field.SetValue(movement, baseTorque * mul);
        };
        // Allow a leading minus for negative multipliers (Decimal validation blocks "-").
        acceleration.Input.Component.characterValidation = InputField.CharacterValidation.None;

        ui.AddSpacer(6);

        downForce = ui.CreateLIBTrio("Down force", "lstwo.RoadVehicle.down force", "Down Force");
        downForce.Button.OnClick = () => movement.GetType().GetField("downForce", Plugin.Flags).SetValue(movement, float.Parse(downForce.Input.Text));
        downForce.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;

        ui.AddSpacer(6);

        wheelStiffness = ui.CreateLIBTrio("Wheel stiffness", "lstwo.RoadVehicle.wheel stiffness");
        wheelStiffness.Button.OnClick = () => movement.GetType().GetField("wheelStiffness", Plugin.Flags).SetValue(movement, float.Parse(wheelStiffness.Input.Text));
        wheelStiffness.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;

        ui.AddSpacer(12);

        hasBoost = ui.CreateToggle("lstwo.RoadVehicle.has boost", "Has Boost", (b) =>
        {
            movement.GetType().GetField("bAllowBoost", Plugin.Flags).SetValue(movement, b);

            if (!ServerSettings.PlayerVehicleRoadMovementPatch.boostEnabled.TryAdd(movement, b))
            {
                ServerSettings.PlayerVehicleRoadMovementPatch.boostEnabled[movement] = b;
            }

            try
            {
                WobblyServerUtilCompat.AddToBoostList(movement, b);
            }
            catch { }
        });

        ui.AddSpacer(6);

        boostPow = ui.CreateLIBTrio("Boost power", "lstwo.RoadVehicle.boost pow", "Boost Power");
        boostPow.Button.OnClick = () => movement.GetType().GetField("boostPow", Plugin.Flags).SetValue(movement, float.Parse(boostPow.Input.Text));
        boostPow.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;

        ui.AddSpacer(6);

        boostSeconds = ui.CreateLIBTrio("Boost Seconds", "lstwo.RoadVehicle.Boost Seconds", "Seconds");
        boostSeconds.Button.OnClick = () => movement.GetType().GetField("boostSeconds", Plugin.Flags).SetValue(movement, float.Parse(boostSeconds.Input.Text));
        boostSeconds.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;

        ui.AddSpacer(12);

        ui.CreateLabel("<b>Set Your Vehicle Color</b>");

        ui.AddSpacer(6);

        colorSliderR = ui.CreateSlider("lstwo.RoadVehicle.colorSliderR");
        colorSliderR.onValueChanged.AddListener(SetVehicleColorR);

        colorSliderG = ui.CreateSlider("lstwo.RoadVehicle.colorSliderG");
        colorSliderG.onValueChanged.AddListener(SetVehicleColorG);

        colorSliderB = ui.CreateSlider("lstwo.RoadVehicle.colorSliderB");
        colorSliderB.onValueChanged.AddListener(SetVehicleColorB);

        ui.AddSpacer(6);

        colorApplyBtn = ui.CreateButton("Apply To This Vehicle", () => ApplyColorToVehicle(vehicle, NewVehicleColor), "lstwo.RoadVehicle.colorApplyBtn", new(0, .35f, 0));

        ui.AddSpacer(6);

        ui.CreateButton("Set Every Vehicle Color", () =>
        {
            foreach (var v in UnityEngine.Object.FindObjectsOfType<PlayerVehicleRoad>())
            {
                ApplyColorToVehicle(v, NewVehicleColor);
            }
        }, "lstwo.RoadVehicle.colorAllBtn", null, 256 * 3 + 32 * 2, 32);

        ui.AddSpacer(12);

        ui.CreateButton("Explode Every Vehicle", () =>
        {
            foreach (var v in UnityEngine.Object.FindObjectsOfType<PlayerVehicleRoad>())
            {
                ExplodeVehicle(v);
            }
        }, "lstwo.RoadVehicle.explodeAllBtn", new(.5f, 0, 0), 256 * 3 + 32 * 2, 32);

        ui.AddSpacer(6);

        ui.CreateButton("Inspect Road Vehicle Game Object", () =>
        {
            if (vehicle)
            {
                InspectorManager.Inspect(vehicle.gameObject);
                UIManager.ShowMenu = true;
            }
        }, "lstwo.RoadVehicle.inspect", null, 256 * 3 + 32 * 2, 32);

        ui.AddSpacer(6);
    }

    public override void RefreshUI()
    {
        if (Player == null) return;

        var a = Player.Controller.GetPlayerControllerInteractor().GetEnteredAction();
        if (a != null && a is global::ActionEnterExitInteract action && action.TryGetComponent<PlayerVehicleRoad>(out var vehicle))
        {
            this.vehicle = vehicle;
            movement = (PlayerVehicleRoadMovement)vehicle.GetVehicleMovementBase();

            var vr = new QuickReflection<PlayerVehicleRoad>(vehicle, Plugin.Flags);

            indestructable.isOn = (bool)vr.GetField("bIndestructable");
            isPersonal.isOn = (bool)vr.GetField("bIsAPersonalVehicle");

            var mr = new QuickReflection<PlayerVehicleRoadMovement>(movement, Plugin.Flags);

            lockMovement.isOn = !((List<object>)typeof(PlayerVehicleMovement).GetField("lockMovementHandles", Plugin.Flags).GetValue(movement)).IsEmpty();
            damageSpeed.Input.Text = mr.GetField("damageSpeedMul").ToString();
            topSpeedMph.Input.Text = mr.GetField("topSpeedMph").ToString();
            downForce.Input.Text = mr.GetField("downForce").ToString();
            wheelStiffness.Input.Text = mr.GetField("wheelStiffness").ToString();
            hasBoost.isOn = (bool)mr.GetField("bAllowBoost");
            boostPow.Input.Text = mr.GetField("boostPow").ToString();
            boostSeconds.Input.Text = mr.GetField("boostSeconds").ToString();

            // Show the current multiplier (current maxTorque relative to the cached base, defaults to 1).
            if (baseMaxTorque.TryGetValue(movement, out var baseTorque) && baseTorque != 0f)
            {
                acceleration.Input.Text = ((float)mr.GetField("maxTorque") / baseTorque).ToString();
            }
            else
            {
                acceleration.Input.Text = "1";
            }

            // Sync the color sliders with the driven vehicle's current primary color, if available.
            if (vehicle.GetVehicleCustomize() is PlayerVehicleCustomizeColour colour)
            {
                NewVehicleColor = colour.GetPrimaryColour();
            }

            root.SetActive(true);
        }
        else
        {
            root.SetActive(false);
        }
    }

    public override void Update()
    {
    }

    private Color NewVehicleColor
    {
        get => newVehicleColor;
        set
        {
            newVehicleColor = value;
            newVehicleColor.a = 1;

            if (colorSliderR != null) colorSliderR.value = newVehicleColor.r;
            if (colorSliderG != null) colorSliderG.value = newVehicleColor.g;
            if (colorSliderB != null) colorSliderB.value = newVehicleColor.b;

            if (colorApplyBtn?.GameObject != null)
            {
                var colors = colorApplyBtn.GameObject.GetComponent<Button>().colors;
                colors.normalColor = newVehicleColor;
                colorApplyBtn.GameObject.GetComponent<Button>().colors = colors;
                colorApplyBtn.GameObject.GetComponent<Image>().color = newVehicleColor;
                colorApplyBtn.GameObject.GetComponentInChildren<Text>().color = CharacterManager.InvertColor(newVehicleColor);
            }
        }
    }

    private void SetVehicleColorR(float r) { var c = NewVehicleColor; c.r = r; NewVehicleColor = c; }
    private void SetVehicleColorG(float g) { var c = NewVehicleColor; c.g = g; NewVehicleColor = c; }
    private void SetVehicleColorB(float b) { var c = NewVehicleColor; c.b = b; NewVehicleColor = c; }

    // Applies a color to a road vehicle. Prefers the game's own PlayerVehicleCustomizeColour
    // (networked, persistent) and falls back to a raw Renderer/material recolor.
    private static void ApplyColorToVehicle(PlayerVehicleRoad v, Color color)
    {
        if (!v) return;

        color.a = 1;

        if (v.GetVehicleCustomize() is PlayerVehicleCustomizeColour colour)
        {
            colour.SetPrimaryColour(color, true);
            return;
        }

        // No colour-customize component — recolor the renderers directly (purely visual, local).
        foreach (var renderer in v.GetComponentsInChildren<Renderer>())
        {
            if (renderer == null) continue;

            foreach (var mat in renderer.materials)
            {
                if (mat != null && mat.HasProperty("_Color"))
                {
                    mat.color = color;
                }
            }
        }
    }

    // Destroys/explodes a road vehicle by maxing out the damage on its destructable component.
    private static void ExplodeVehicle(PlayerVehicleRoad v)
    {
        if (!v) return;

        var destructable = v.GetComponentInChildren<PlayerVehicleDestructable>();
        if (destructable != null)
        {
            destructable.ServerDamage(short.MaxValue);
        }
    }
}
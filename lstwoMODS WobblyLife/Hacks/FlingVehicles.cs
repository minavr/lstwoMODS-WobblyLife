using System;
using System.Globalization;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

public class FlingVehicles : BaseHack
{
    public override string Name => "(azza) Fling Vehicles";

    public override string Description =>
        "Applies a randomized-magnitude impulse in a random (upward-biased) direction to every land/road vehicle " +
        "in the world. Set a Minimum and Maximum Force, then press Fling Vehicles. " +
        "Note: vehicle physics is owned by the host, so this is most reliable when playing solo or as host.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    private HacksUIHelper.LIBTrio minForceInput;
    private HacksUIHelper.LIBTrio maxForceInput;
    private Text statusLabel;

    private const float DefaultMin = 500f;
    private const float DefaultMax = 1500f;

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        minForceInput = ui.CreateLIBTrio(
            "Minimum Force",
            "lstwo.FlingVehicles.MinForce",
            DefaultMin.ToString(CultureInfo.InvariantCulture));
        if (minForceInput.Input.Component != null)
        {
            minForceInput.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        }
        minForceInput.Input.Text = DefaultMin.ToString(CultureInfo.InvariantCulture);

        ui.AddSpacer(6);

        maxForceInput = ui.CreateLIBTrio(
            "Maximum Force",
            "lstwo.FlingVehicles.MaxForce",
            DefaultMax.ToString(CultureInfo.InvariantCulture));
        if (maxForceInput.Input.Component != null)
        {
            maxForceInput.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        }
        maxForceInput.Input.Text = DefaultMax.ToString(CultureInfo.InvariantCulture);

        ui.AddSpacer(6);

        ui.CreateButton("Fling Vehicles", Fling, "lstwo.FlingVehicles.Fling", null, 256 * 3 + 32 * 2, 32);

        ui.AddSpacer(6);

        statusLabel = ui.CreateLabel("");

        ui.AddSpacer(6);
    }

    private void Fling()
    {
        try
        {
            // Parse and validate force range.
            if (!TryParseForce(minForceInput, DefaultMin, out var min) ||
                !TryParseForce(maxForceInput, DefaultMax, out var max))
            {
                SetStatus("Invalid force value(s).");
                return;
            }

            // Guard against negative / non-finite values, and keep min <= max.
            if (min < 0f) min = 0f;
            if (max < 0f) max = 0f;
            if (max < min)
            {
                (min, max) = (max, min);
            }

            var vehicles = UnityEngine.Object.FindObjectsOfType<PlayerVehicleRoad>();
            if (vehicles == null || vehicles.Length == 0)
            {
                SetStatus("No vehicles found.");
                return;
            }

            var flung = 0;
            foreach (var v in vehicles)
            {
                if (!v) continue;

                var movement = v.GetVehicleMovementBase();
                if (movement == null) continue;

                var rb = movement.GetRigidbody();
                if (rb == null) continue;

                // Random direction with an upward bias so vehicles launch up/away
                // instead of being driven into the terrain.
                var dir = (UnityEngine.Random.onUnitSphere + Vector3.up).normalized;
                if (dir == Vector3.zero)
                {
                    dir = Vector3.up;
                }

                var mag = UnityEngine.Random.Range(min, max);

                rb.AddForce(dir * mag, ForceMode.Impulse);
                // A little spin makes the fling look more chaotic/fun.
                rb.AddTorque(UnityEngine.Random.onUnitSphere * (mag * 0.2f), ForceMode.Impulse);

                flung++;
            }

            SetStatus(flung > 0
                ? $"Flung {flung} vehicle(s)."
                : "No vehicles found.");
        }
        catch (Exception e)
        {
            SetStatus("Fling failed: " + e.Message);
        }
    }

    private static bool TryParseForce(HacksUIHelper.LIBTrio input, float fallback, out float value)
    {
        value = fallback;

        var text = input.Input != null ? input.Input.Text : null;
        if (string.IsNullOrWhiteSpace(text))
        {
            // Empty input falls back to the default rather than failing.
            return true;
        }

        if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
            !float.IsNaN(parsed) && !float.IsInfinity(parsed))
        {
            value = parsed;
            return true;
        }

        return false;
    }

    private void SetStatus(string text)
    {
        if (statusLabel != null)
        {
            statusLabel.text = text;
        }
    }

    public override void RefreshUI()
    {
    }

    public override void Update()
    {
    }
}

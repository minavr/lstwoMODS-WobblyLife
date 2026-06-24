using System;
using System.Reflection;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_WobblyLife.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

/// <summary>
/// Quick fixes for the road vehicle the selected player is currently driving:
///  - Flip Upright: level the vehicle (keeping its heading) and lift it slightly so it does not clip the ground.
///  - Repair to Full: reset the vehicle's destructable health back to its initial value.
/// Infinite Fuel is intentionally omitted - road vehicles in this game have no fuel system
/// (see gaps note in the UI), so there is no field/RPC to drive it.
/// </summary>
public class VehicleTools : PlayerBasedHack
{
    public override string Name => "(azza) Vehicle Tools";

    public override string Description =>
        "Quick fixes for the vehicle you are currently driving: Flip Upright (level it, keep your heading, lift " +
        "slightly so it doesn't clip) and Repair to full health. Infinite Fuel is not available - road vehicles " +
        "have no fuel system in this game.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    private PlayerVehicleRoad vehicle;
    private PlayerVehicleRoadMovement movement;
    private GameObject root;

    private Text statusLabel;

    public override void ConstructUI(GameObject root)
    {
        this.root = root;

        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Vehicle Tools</b>");

        ui.AddSpacer(6);

        statusLabel = ui.CreateLabel("Get into a vehicle to use these tools.");

        ui.AddSpacer(6);

        ui.CreateButton("Flip Upright", FlipUpright, "lstwo.VehicleTools.flip", null, 256 * 3 + 32 * 2, 32);

        ui.AddSpacer(6);

        ui.CreateButton("Repair to Full", RepairToFull, "lstwo.VehicleTools.repair", new(0, .35f, 0), 256 * 3 + 32 * 2, 32);

        ui.AddSpacer(6);

        // Surface why there is no fuel control - the game has no fuel system on road vehicles.
        ui.CreateLabel("<i>Infinite Fuel: not applicable (road vehicles have no fuel system).</i>");

        ui.AddSpacer(6);
    }

    public override void RefreshUI()
    {
        // Mirror RoadVehicleModifier.RefreshUI: only show the controls while the selected player is in a road vehicle.
        if (Player == null || Player.Controller == null)
        {
            if (root != null) root.SetActive(false);
            return;
        }

        var interactor = Player.Controller.GetPlayerControllerInteractor();
        var a = interactor != null ? interactor.GetEnteredAction() : null;

        if (a != null && a is global::ActionEnterExitInteract action && action.TryGetComponent<PlayerVehicleRoad>(out var enteredVehicle))
        {
            vehicle = enteredVehicle;
            movement = vehicle.GetVehicleMovementBase() as PlayerVehicleRoadMovement;

            SetStatus(DescribeHealth());

            if (root != null) root.SetActive(true);
        }
        else
        {
            vehicle = null;
            movement = null;
            if (root != null) root.SetActive(false);
        }
    }

    public override void Update()
    {
        // Button-driven; nothing to do per-frame.
    }

    /// <summary>
    /// Levels the vehicle so it sits upright while preserving its current heading (yaw),
    /// lifts it slightly to avoid clipping into the ground, and zeroes its velocity so it settles.
    /// Pure Unity physics on the vehicle's Rigidbody - networked vehicles sync the owner transform,
    /// so this propagates while you (the driver/owner) hold it.
    /// </summary>
    private void FlipUpright()
    {
        if (vehicle == null || movement == null)
        {
            SetStatus("Not in a vehicle. Get in and try again.");
            return;
        }

        try
        {
            Rigidbody rb = movement.GetRigidbody();
            Transform t = rb != null ? rb.transform : vehicle.transform;
            if (t == null)
            {
                SetStatus("Vehicle has no transform to flip.");
                return;
            }

            float yaw = t.eulerAngles.y;
            var levelRotation = Quaternion.Euler(0f, yaw, 0f);

            if (rb != null)
            {
                // Driving the Rigidbody directly keeps the physics engine in sync better than the transform.
                rb.rotation = levelRotation;
                rb.position = rb.position + Vector3.up * 1.5f;
                rb.velocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
            else
            {
                t.rotation = levelRotation;
                t.position += Vector3.up * 1.5f;
            }

            SetStatus("Flipped upright.");
        }
        catch (Exception e)
        {
            SetStatus("Flip failed: " + e.Message);
        }
    }

    /// <summary>
    /// Repairs the driven vehicle back to full health.
    /// Primary path: PlayerVehicleDestructable.ServerResetVehicle() - the authoritative reset, but it is
    /// host-only (guarded by networkObject.IsServer()). For solo/host play this is the correct call.
    /// Fallback for non-host clients: reflect the private vehicleHealth/vehicleInitalHealth fields, set health
    /// back to the initial value, and invoke the protected OnHealthUpdated(short) so the local damage-stage
    /// visual refreshes. The authoritative server value will not change off-host, but the local state will.
    /// </summary>
    private void RepairToFull()
    {
        if (vehicle == null)
        {
            SetStatus("Not in a vehicle. Get in and try again.");
            return;
        }

        var destructable = vehicle.GetComponentInChildren<PlayerVehicleDestructable>();
        if (destructable == null)
        {
            SetStatus("This vehicle has no destructable component to repair.");
            return;
        }

        // Primary, authoritative path (works when you are the host).
        try
        {
            destructable.ServerResetVehicle();
        }
        catch (Exception e)
        {
            SetStatus("Repair (server reset) failed: " + e.Message);
            // Continue to the reflection fallback below in case the server reset threw.
        }

        // Belt-and-suspenders local fallback: force the health fields and refresh the local visual.
        // This is harmless when ServerResetVehicle already did the job (it just re-sets the same value).
        try
        {
            var type = typeof(PlayerVehicleDestructable);

            FieldInfo healthField = type.GetField("vehicleHealth", Plugin.Flags);
            // NOTE: the game's field name literally contains the "Inital" typo - keep it exactly.
            FieldInfo initialField = type.GetField("vehicleInitalHealth", Plugin.Flags);

            if (healthField != null && initialField != null)
            {
                var initial = (short)initialField.GetValue(destructable);
                healthField.SetValue(destructable, initial);

                MethodInfo onHealthUpdated = type.GetMethod(
                    "OnHealthUpdated",
                    Plugin.Flags,
                    null,
                    new[] { typeof(short) },
                    null);

                onHealthUpdated?.Invoke(destructable, new object[] { initial });
            }
        }
        catch
        {
            // Reflection fallback is best-effort only; never throw into the hack loop / UI callback.
        }

        SetStatus("Repaired. " + DescribeHealth());
    }

    /// <summary>
    /// Reads the current health off the destructable component for the status label, when available.
    /// </summary>
    private string DescribeHealth()
    {
        if (vehicle == null) return "In a vehicle.";

        try
        {
            var destructable = vehicle.GetComponentInChildren<PlayerVehicleDestructable>();
            if (destructable != null)
            {
                return "In a vehicle. Health: " + destructable.GetHealth() + ".";
            }
        }
        catch
        {
            // ignore - fall through to the generic message
        }

        return "In a vehicle.";
    }

    private void SetStatus(string text)
    {
        if (statusLabel != null)
        {
            statusLabel.text = text;
        }
    }
}

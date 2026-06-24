using System;
using HarmonyLib;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

/// <summary>
/// Fixed Camera (AzzaMods parity). Pins the free-camera to a stored world transform so it no
/// longer follows the player, lets you record/enter coordinates, and nudge the pinned camera
/// along its local axes.
///
/// HOW THE PIN WORKS: GameplayCamera repositions its transform every frame through the active
/// CameraFocus's UpdateCamera(). Writing the camera transform from this hack's Update() would be
/// overwritten the same frame, so the pin is applied via Harmony POSTFIXES on every focus'
/// UpdateCamera(GameplayCamera) — they run AFTER the focus moved the camera and force it back to
/// the stored position/rotation, winning for that frame.
///
/// WORKS EVERYWHERE: postfixes are attached to all three focuses — CameraFocusFree (free cam),
/// CameraFocusPlayerCharacter (on foot) and CameraFocusVehicle (driving) — so the pin holds during
/// normal gameplay too, not only in Free Cam. The on-foot/vehicle postfixes use Priority.Last so
/// they run after First Person's postfixes on the same methods and the pin wins the frame.
/// </summary>
public class FixedCamera : BaseHack
{
    public override string Name => "(azza) Fixed Camera";

    public override string Description =>
        "Pin the camera to a fixed world position/rotation (detached from follow logic). " +
        "Record the current camera, type exact Position/Rotation, and nudge it Forward/Back/Left/Right/Up/Down. " +
        "Works on foot, in vehicles and in Free Cam — the pin holds during normal gameplay too.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    // ----- Shared state read by the Harmony postfix (must be static) -----
    public static bool fixedActive;
    public static Vector3 pos = Vector3.zero;
    public static Vector3 rot = Vector3.zero;
    public static float adjustSpeed = 1f;

    // ----- UI references -----
    private Toggle activeToggle;

    private HacksUIHelper.LIBTrio posXLIB;
    private HacksUIHelper.LIBTrio posYLIB;
    private HacksUIHelper.LIBTrio posZLIB;
    private HacksUIHelper.LIBTrio rotXLIB;
    private HacksUIHelper.LIBTrio rotYLIB;
    private HacksUIHelper.LIBTrio rotZLIB;
    private HacksUIHelper.LIBTrio speedLIB;

    private Text statusLabel;

    public override void ConstructUI(GameObject root)
    {
        // Postfix-only patch; unique Harmony id; never a transpiler.
        try
        {
            new Harmony("NotAzza.fixedcam").PatchAll(typeof(Patches));
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[FixedCamera] Failed to apply Harmony patch: {e}");
        }

        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);
        ui.CreateLabel("<b>Fixed Camera</b>");

        ui.AddSpacer(6);
        activeToggle = ui.CreateToggle(
            "lstwo.FixedCamera.Active",
            "Fixed Position Camera Active",
            b => fixedActive = b,
            fixedActive);

        ui.AddSpacer(6);
        ui.CreateButton("Enter Free Cam", EnterFreeCam, "lstwo.FixedCamera.EnterFreeCam", null, 256 * 3 + 32 * 2, 32);

        ui.AddSpacer(6);
        ui.CreateButton("Record Camera Position", RecordCameraPosition, "lstwo.FixedCamera.Record", null, 256 * 3 + 32 * 2, 32);

        // ----- Position -----
        ui.AddSpacer(6);
        ui.CreateLabel("<b>Camera Position</b>");

        ui.AddSpacer(6);
        posXLIB = MakeDecimalTrio(ui, "Position X", "lstwo.FixedCamera.PosX",
            () => { if (TryParse(posXLIB, out var v)) { pos.x = v; } });

        ui.AddSpacer(6);
        posYLIB = MakeDecimalTrio(ui, "Position Y", "lstwo.FixedCamera.PosY",
            () => { if (TryParse(posYLIB, out var v)) { pos.y = v; } });

        ui.AddSpacer(6);
        posZLIB = MakeDecimalTrio(ui, "Position Z", "lstwo.FixedCamera.PosZ",
            () => { if (TryParse(posZLIB, out var v)) { pos.z = v; } });

        // ----- Rotation -----
        ui.AddSpacer(6);
        ui.CreateLabel("<b>Camera Rotation</b>");

        ui.AddSpacer(6);
        rotXLIB = MakeDecimalTrio(ui, "Rotation X", "lstwo.FixedCamera.RotX",
            () => { if (TryParse(rotXLIB, out var v)) { rot.x = v; } });

        ui.AddSpacer(6);
        rotYLIB = MakeDecimalTrio(ui, "Rotation Y", "lstwo.FixedCamera.RotY",
            () => { if (TryParse(rotYLIB, out var v)) { rot.y = v; } });

        ui.AddSpacer(6);
        rotZLIB = MakeDecimalTrio(ui, "Rotation Z", "lstwo.FixedCamera.RotZ",
            () => { if (TryParse(rotZLIB, out var v)) { rot.z = v; } });

        // ----- Adjustment speed + nudges -----
        ui.AddSpacer(6);
        speedLIB = MakeDecimalTrio(ui, "Adjustment Speed", "lstwo.FixedCamera.Speed",
            () => { if (TryParse(speedLIB, out var v)) { adjustSpeed = v; } });

        ui.AddSpacer(6);
        ui.CreateLBBTrio("Move", "lstwo.FixedCamera.NudgeFB",
            () => Nudge(Vector3.forward), "Forward", "lstwo.FixedCamera.Forward",
            () => Nudge(Vector3.back), "Back", "lstwo.FixedCamera.Back");

        ui.AddSpacer(6);
        ui.CreateLBBTrio("Move", "lstwo.FixedCamera.NudgeLR",
            () => Nudge(Vector3.left), "Left", "lstwo.FixedCamera.Left",
            () => Nudge(Vector3.right), "Right", "lstwo.FixedCamera.Right");

        ui.AddSpacer(6);
        ui.CreateLBBTrio("Move", "lstwo.FixedCamera.NudgeUD",
            () => Nudge(Vector3.up), "Up", "lstwo.FixedCamera.Up",
            () => Nudge(Vector3.down), "Down", "lstwo.FixedCamera.Down");

        ui.AddSpacer(6);
        statusLabel = ui.CreateLabel("");

        ui.AddSpacer(6);

        // Seed the input fields with the current stored values.
        WriteFieldsFromState();
    }

    private HacksUIHelper.LIBTrio MakeDecimalTrio(HacksUIHelper ui, string label, string name, Action onApply)
    {
        var lib = ui.CreateLIBTrio(label, name, "0.0");
        lib.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        lib.Button.OnClick = () =>
        {
            onApply();
            UpdateStatus();
        };
        return lib;
    }

    private static bool TryParse(HacksUIHelper.LIBTrio lib, out float value)
    {
        return float.TryParse(lib?.Input?.Text, out value);
    }

    /// <summary>
    /// One-tap helper to put the local player into free cam (the focus our pin patches). If the
    /// player is already in free cam this is a no-op on the game side.
    /// </summary>
    private void EnterFreeCam()
    {
        try
        {
            if (!GameInstance.InstanceExists)
            {
                SetStatus("Game not ready.");
                return;
            }

            var controller = GameInstance.Instance.GetFirstLocalPlayerController();
            if (!controller)
            {
                SetStatus("No local player.");
                return;
            }

            if (controller.IsInFreeCam())
            {
                SetStatus("Already in Free Cam.");
                return;
            }

            controller.ClientFreeCameraSelectPressed();
            SetStatus("Requested Free Cam. Record a position, then enable the pin.");
        }
        catch (Exception e)
        {
            SetStatus("Could not enter Free Cam.");
            Debug.LogWarning($"[FixedCamera] EnterFreeCam failed: {e}");
        }
    }

    /// <summary>
    /// Read the active camera's current world position/euler into the stored pin and reflect them
    /// into the Position/Rotation input fields.
    /// </summary>
    private void RecordCameraPosition()
    {
        try
        {
            var t = GetActiveCameraTransform();
            if (t == null)
            {
                SetStatus("No active camera to record. Enter Free Cam first.");
                return;
            }

            pos = t.position;
            rot = t.eulerAngles;
            WriteFieldsFromState();
            SetStatus("Recorded current camera position/rotation.");
        }
        catch (Exception e)
        {
            SetStatus("Failed to record camera.");
            Debug.LogWarning($"[FixedCamera] RecordCameraPosition failed: {e}");
        }
    }

    /// <summary>
    /// Move the stored position along the stored rotation's LOCAL axis by adjustSpeed, then
    /// refresh the position fields. localDir is one of Vector3.forward/back/left/right/up/down.
    /// </summary>
    private void Nudge(Vector3 localDir)
    {
        try
        {
            var q = Quaternion.Euler(rot);
            pos += q * localDir * adjustSpeed;
            WritePositionFields();
            UpdateStatus();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[FixedCamera] Nudge failed: {e}");
        }
    }

    /// <summary>
    /// Returns the transform of the active gameplay camera (the actual Camera transform that the
    /// focus drives), or null if unavailable.
    /// </summary>
    private static Transform GetActiveCameraTransform()
    {
        if (!GameplayCameraManager.InstanceExists)
        {
            return null;
        }

        var manager = GameplayCameraManager.Instance;
        if (!manager)
        {
            return null;
        }

        var gameplayCamera = manager.GetFirstCamera();
        if (!gameplayCamera)
        {
            return null;
        }

        return gameplayCamera.transform;
    }

    private void WriteFieldsFromState()
    {
        WritePositionFields();
        WriteRotationFields();
        if (speedLIB != null) speedLIB.Input.Text = adjustSpeed.ToString();
    }

    private void WritePositionFields()
    {
        if (posXLIB != null) posXLIB.Input.Text = pos.x.ToString();
        if (posYLIB != null) posYLIB.Input.Text = pos.y.ToString();
        if (posZLIB != null) posZLIB.Input.Text = pos.z.ToString();
    }

    private void WriteRotationFields()
    {
        if (rotXLIB != null) rotXLIB.Input.Text = rot.x.ToString();
        if (rotYLIB != null) rotYLIB.Input.Text = rot.y.ToString();
        if (rotZLIB != null) rotZLIB.Input.Text = rot.z.ToString();
    }

    private void SetStatus(string text)
    {
        if (statusLabel != null)
        {
            statusLabel.text = text;
        }
    }

    /// <summary>
    /// Reflects the live pin state into the status label so the user understands whether the camera
    /// is frozen. The pin now applies to every focus (on foot, in vehicles and in Free Cam), so it
    /// reports Pin ON regardless of free-cam state.
    /// </summary>
    private void UpdateStatus()
    {
        if (statusLabel == null) return;

        if (!fixedActive)
        {
            SetStatus("Pin OFF. Enable 'Fixed Position Camera Active' to freeze the camera.");
            return;
        }

        bool inFreeCam = false;
        try
        {
            if (GameInstance.InstanceExists)
            {
                var controller = GameInstance.Instance.GetFirstLocalPlayerController();
                if (controller)
                {
                    inFreeCam = controller.IsInFreeCam();
                }
            }
        }
        catch
        {
            // status is best-effort; ignore
        }

        SetStatus(inFreeCam
            ? "Pin ON — camera frozen at stored transform (Free Cam)."
            : "Pin ON — camera frozen at stored transform (gameplay: on foot / in vehicle).");
    }

    public override void RefreshUI()
    {
        if (activeToggle != null) activeToggle.isOn = fixedActive;
        WriteFieldsFromState();
        UpdateStatus();
    }

    public override void Update()
    {
        // Pin is applied in the Harmony postfix; refresh the status text each frame so it tracks
        // whether the player is currently in free cam.
        UpdateStatus();
    }

    /// <summary>
    /// POSTFIXES on each focus' UpdateCamera. They run AFTER the focus moved the camera (even if a
    /// prefix returned false — postfixes run regardless), so forcing the stored transform here wins
    /// for that frame. All three game focuses are patched so the pin holds in Free Cam, on foot and
    /// while driving. Every body is wrapped in try/catch so nothing throws into the per-frame camera
    /// loop, and ApplyPin shares the null-checked transform overwrite.
    /// </summary>
    public class Patches
    {
        // CameraFocusFree (free cam) — original behaviour, kept as-is.
        [HarmonyPatch(typeof(CameraFocusFree), "UpdateCamera")]
        [HarmonyPostfix]
        public static void UpdateCameraPostfix(GameplayCamera camera)
        {
            ApplyPin(camera);
        }

        // CameraFocusPlayerCharacter (normal gameplay, on foot). Priority.Last so this runs AFTER
        // FirstPerson.cs's postfix on the same method and the pin wins the frame.
        [HarmonyPatch(typeof(CameraFocusPlayerCharacter), "UpdateCamera")]
        [HarmonyPostfix]
        [HarmonyPriority(HarmonyLib.Priority.Last)]
        public static void GameplayUpdateCameraPostfix(GameplayCamera camera)
        {
            ApplyPin(camera);
        }

        // CameraFocusVehicle (normal gameplay, driving). Priority.Last so this runs AFTER
        // FirstPerson.cs's postfix on the same method and the pin wins the frame.
        [HarmonyPatch(typeof(CameraFocusVehicle), "UpdateCamera")]
        [HarmonyPostfix]
        [HarmonyPriority(HarmonyLib.Priority.Last)]
        public static void VehicleUpdateCameraPostfix(GameplayCamera camera)
        {
            ApplyPin(camera);
        }

        /// <summary>
        /// Overwrites the camera transform with the stored pin when active. Null-guarded and
        /// try/catch-wrapped so it is safe to call from any focus' per-frame UpdateCamera postfix.
        /// </summary>
        private static void ApplyPin(GameplayCamera camera)
        {
            try
            {
                if (!fixedActive)
                {
                    return;
                }

                if (!camera)
                {
                    return;
                }

                var t = camera.transform;
                if (t == null)
                {
                    return;
                }

                t.position = pos;
                t.eulerAngles = rot;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[FixedCamera] ApplyPin failed: {e}");
            }
        }
    }
}

using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using lstwoMODS_Core;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_Core.Hacks;

namespace lstwoMODS_WobblyLife.Hacks;

// (azza) Face Cam
//
// Overrides the stock 3rd-person follow camera (CameraFocusPlayerCharacter) and orbits it around
// the player so you can rotate the view to any yaw, including a "face cam" (180 deg) looking back at
// your own character. All work happens in a single Harmony POSTFIX on
// CameraFocusPlayerCharacter.UpdateCamera(GameplayCamera) - the exact same hook FirstPerson.cs and
// PlayerCharacterCutoffToggler.cs already patch. The postfix runs AFTER the stock follow camera has
// positioned camera.transform, then re-positions it when the "Enable Custom Camera" toggle is on.
//
// Verified against Game.decompiled.cs (GameLibs 0.9.6.5 reference):
//   class CameraFocusPlayerCharacter : CameraFocus                                  (8875)
//   public override void CameraFocusPlayerCharacter.UpdateCamera(GameplayCamera)     (8937)  <- postfix target
//   public Transform     CameraFocusPlayerCharacter.GetFocusTransform()              (8973)
//   public void          CameraFocus.SetUsingCharacterCutoff(bool)                   (8490)
//   protected PlayerController CameraFocus.playerController                          (8409)  <- reflection fallback
//   public Camera        GameplayCamera.GetCamera()                                  (9998)
//   public LayerMask     GameplayCamera.GetCollisionLayerMask()                      (9866)
//   public PlayerCharacter PlayerController.GetPlayerCharacter()                     (158373)
//   public Vector3       PlayerCharacter.GetPlayerPosition()                         (153229)
//   public Quaternion    PlayerCharacter.GetPlayerRotation()                         (153235)
//   CameraFocusPlayerCharacter MinDistance=2f / MaxDistance=6f                       (8877-79)
public class FaceCam : BaseHack
{
    // ---- shared state read by the postfix (kept static so the patch can reach it) ----
    public static bool customCameraEnabled = false;

    // 0..1 from the slider -> 0..360 deg yaw. 0 = directly behind the character, 90 = side, 180 = face cam.
    public static float rotation01 = 0f;

    public static bool overrideDistance = false;
    public static float distanceValue = 4f;

    public static bool ignoreCollisions = false;
    public static bool stopInvisibleCharacter = false;

    // sensible bounds for the override-distance input (stock is clamped 2..6; allow a wider sane range)
    private const float MinOverrideDistance = 0.5f;
    private const float MaxOverrideDistance = 30f;

    // reflection handle for the protected CameraFocus.playerController fallback path
    private static readonly FieldInfo PlayerControllerField =
        typeof(CameraFocus).GetField("playerController", BindingFlags.NonPublic | BindingFlags.Instance);

    // ---- UI handles (synced in RefreshUI) ----
    private UnityEngine.UI.Toggle enableToggle;
    private UnityEngine.UI.Slider rotationSlider;
    private UnityEngine.UI.Text rotationLabel;
    private UnityEngine.UI.Toggle overrideDistanceToggle;
    private HacksUIHelper.LIBTrio distanceLIB;
    private UnityEngine.UI.Toggle ignoreCollisionsToggle;
    private UnityEngine.UI.Toggle stopInvisibleToggle;

    public override string Name => "(azza) Face Cam";

    public override string Description =>
        "Override the standard 3rd-person follow camera and orbit it around your character. " +
        "Camera Rotation: 0 = behind, 90 = side, 180 = face cam. Includes preset buttons, an optional " +
        "distance override, an Ignore Collisions toggle, and Stop Invisible Character (keeps your model " +
        "visible in face-cam). Disable First Person while using this - they fight over the same camera.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    public override void ConstructUI(GameObject root)
    {
        new Harmony("NotAzza.facecam").PatchAll(typeof(FaceCamPatches));

        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Face Cam</b>");

        ui.AddSpacer(6);

        enableToggle = ui.CreateToggle(
            "lstwo.FaceCam.Enable",
            "Enable Custom Camera",
            (b) => customCameraEnabled = b);

        ui.AddSpacer(6);

        rotationLabel = ui.CreateLabel(BuildRotationLabel(), "lstwo.FaceCam.RotationLabel");

        rotationSlider = ui.CreateSlider("lstwo.FaceCam.RotationSlider");
        rotationSlider.minValue = 0f;
        rotationSlider.maxValue = 1f;
        rotationSlider.value = rotation01;
        rotationSlider.onValueChanged.AddListener((value) =>
        {
            rotation01 = Mathf.Clamp01(value);
            UpdateRotationLabel();
        });

        ui.AddSpacer(6);

        // Presets: write the slider/yaw value. 0 = behind (default), 0.5 = 180 deg = face cam.
        ui.CreateLBBTrio(
            "Presets",
            "lstwo.FaceCam.Presets",
            () => SetRotation01(0f), "Default (0)", "lstwo.FaceCam.PresetDefault",
            () => SetRotation01(0.5f), "Front (180)", "lstwo.FaceCam.PresetFront");

        ui.AddSpacer(6);

        overrideDistanceToggle = ui.CreateToggle(
            "lstwo.FaceCam.OverrideDistance",
            "Override Camera Distance",
            (b) => overrideDistance = b);

        distanceLIB = ui.CreateLIBTrio("Distance", "lstwo.FaceCam.Distance", distanceValue.ToString("0.0"));
        distanceLIB.Input.Component.characterValidation = UnityEngine.UI.InputField.CharacterValidation.Decimal;
        distanceLIB.Button.OnClick = () =>
        {
            if (float.TryParse(distanceLIB.Input.Text, out var parsed))
            {
                distanceValue = Mathf.Clamp(parsed, MinOverrideDistance, MaxOverrideDistance);
                distanceLIB.Input.Text = distanceValue.ToString("0.0");
            }
        };

        ui.AddSpacer(6);

        ignoreCollisionsToggle = ui.CreateToggle(
            "lstwo.FaceCam.IgnoreCollisions",
            "Ignore Collisions",
            (b) => ignoreCollisions = b);

        stopInvisibleToggle = ui.CreateToggle(
            "lstwo.FaceCam.StopInvisibleCharacter",
            "Stop Invisible Character",
            (b) => stopInvisibleCharacter = b);

        ui.AddSpacer(6);
    }

    private void SetRotation01(float value)
    {
        rotation01 = Mathf.Clamp01(value);
        if (rotationSlider != null) rotationSlider.value = rotation01;
        UpdateRotationLabel();
    }

    private static string BuildRotationLabel()
    {
        return $"Camera Rotation: {Mathf.RoundToInt(rotation01 * 360f)} deg";
    }

    private void UpdateRotationLabel()
    {
        if (rotationLabel != null) rotationLabel.text = BuildRotationLabel();
    }

    public override void RefreshUI()
    {
        if (enableToggle != null) enableToggle.isOn = customCameraEnabled;
        if (rotationSlider != null) rotationSlider.value = rotation01;
        UpdateRotationLabel();
        if (overrideDistanceToggle != null) overrideDistanceToggle.isOn = overrideDistance;
        if (distanceLIB.Input != null) distanceLIB.Input.Text = distanceValue.ToString("0.0");
        if (ignoreCollisionsToggle != null) ignoreCollisionsToggle.isOn = ignoreCollisions;
        if (stopInvisibleToggle != null) stopInvisibleToggle.isOn = stopInvisibleCharacter;
    }

    public override void Update()
    {
        // All work happens in the camera postfix (matching FirstPerson / PlayerCharacterCutoffToggler).
    }

    public static class FaceCamPatches
    {
        // Runs AFTER the stock UpdateCamera has positioned camera.transform. We then override that
        // position/rotation by orbiting around the focus point. Priority below FirstPerson (90) and
        // PlayerCharacterCutoffToggler (100) so our cutoff decision applies last when this mod is active.
        [HarmonyPatch(typeof(CameraFocusPlayerCharacter), "UpdateCamera")]
        [HarmonyPostfix]
        [HarmonyPriority(50)]
        static void PostfixUpdateCamera(CameraFocusPlayerCharacter __instance, GameplayCamera camera)
        {
            // Whole body guarded so nothing can throw into the per-frame camera loop.
            try
            {
                if (!customCameraEnabled) return;
                if (__instance == null || camera == null) return;

                // Coexistence: if First Person is on it owns camera.transform; don't fight it.
                if (FirstPerson.firstPersonEnabled || FirstPerson.firstPersonEnabledPlayer1) return;

                var camTransform = camera.transform;
                if (camTransform == null) return;

                // --- focus / look-at point ---
                Vector3 focusPoint;
                Quaternion characterRotation = Quaternion.identity;
                bool haveCharacterRotation = false;

                var focusTransform = __instance.GetFocusTransform();
                if (focusTransform != null)
                {
                    focusPoint = focusTransform.position;
                }
                else
                {
                    // fallback: protected CameraFocus.playerController -> character position
                    if (PlayerControllerField == null) return;
                    var pc = PlayerControllerField.GetValue(__instance) as PlayerController;
                    if (pc == null) return;
                    var character = pc.GetPlayerCharacter();
                    if (character == null) return;
                    focusPoint = character.GetPlayerPosition();
                }

                // Character facing (for yaw = 0 "behind" reference). Prefer the player controller's character.
                {
                    PlayerController pc = null;
                    try { pc = camera.GetPlayerController(); } catch { pc = null; }
                    if (pc == null && PlayerControllerField != null)
                    {
                        pc = PlayerControllerField.GetValue(__instance) as PlayerController;
                    }
                    if (pc != null)
                    {
                        var character = pc.GetPlayerCharacter();
                        if (character != null)
                        {
                            characterRotation = character.GetPlayerRotation();
                            haveCharacterRotation = true;
                        }
                    }
                }

                // --- current stock offset (focus -> camera), used to keep distance and pitch natural ---
                Vector3 currentOffset = camTransform.position - focusPoint;
                float currentRadius = currentOffset.magnitude;
                if (currentRadius < 0.001f)
                {
                    // Degenerate (camera sitting on the focus). Seed a sane behind-the-player offset.
                    currentOffset = -(haveCharacterRotation ? (characterRotation * Vector3.forward) : camTransform.forward);
                    currentOffset.y = 0.5f;
                    currentOffset = currentOffset.normalized * 4f;
                    currentRadius = 4f;
                }

                // Orbit radius.
                float radius = overrideDistance
                    ? Mathf.Clamp(distanceValue, MinOverrideDistance, MaxOverrideDistance)
                    : currentRadius;

                // Preserve the vertical look the player set: derive the pitch from the stock offset.
                Vector3 flat = new Vector3(currentOffset.x, 0f, currentOffset.z);
                float flatLen = flat.magnitude;
                float pitch = 0f; // degrees, positive = looking down at player from above
                if (flatLen > 0.0001f)
                {
                    pitch = Mathf.Atan2(currentOffset.y, flatLen) * Mathf.Rad2Deg;
                }
                else
                {
                    pitch = currentOffset.y >= 0f ? 89f : -89f;
                }
                pitch = Mathf.Clamp(pitch, -85f, 85f);

                // Base yaw: direction from the player to the camera when "behind" (yaw 0).
                // Behind the character = opposite of character.forward. Fall back to the current
                // horizontal camera direction if we couldn't read the character rotation.
                float baseYaw;
                if (haveCharacterRotation)
                {
                    Vector3 behindDir = -(characterRotation * Vector3.forward);
                    behindDir.y = 0f;
                    if (behindDir.sqrMagnitude < 0.0001f) behindDir = Vector3.back;
                    baseYaw = Mathf.Atan2(behindDir.x, behindDir.z) * Mathf.Rad2Deg;
                }
                else if (flatLen > 0.0001f)
                {
                    Vector3 dir = flat.normalized;
                    baseYaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
                }
                else
                {
                    baseYaw = 0f;
                }

                float yaw = baseYaw + rotation01 * 360f;

                // Build the orbit direction (from focus toward camera) at the chosen yaw + preserved pitch.
                // Quaternion.Euler(pitch, yaw, 0) * Vector3.forward gives a unit dir on the sphere.
                Vector3 orbitDir = Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward;
                if (orbitDir.sqrMagnitude < 0.0001f) orbitDir = Vector3.back;
                orbitDir.Normalize();

                float finalRadius = radius;

                // Optional collision: shorten the radius to the first solid hit between focus and camera.
                if (!ignoreCollisions)
                {
                    try
                    {
                        LayerMask mask = camera.GetCollisionLayerMask();
                        if (Physics.Raycast(focusPoint, orbitDir, out var hit, radius, mask, QueryTriggerInteraction.Ignore))
                        {
                            // pull in slightly so we don't clip the surface
                            finalRadius = Mathf.Max(MinOverrideDistance, hit.distance - 0.2f);
                        }
                    }
                    catch
                    {
                        // if the mask/raycast misbehaves just use the requested radius
                        finalRadius = radius;
                    }
                }

                Vector3 newPosition = focusPoint + orbitDir * finalRadius;
                Quaternion newRotation = Quaternion.LookRotation((focusPoint - newPosition).normalized, Vector3.up);
                camTransform.SetPositionAndRotation(newPosition, newRotation);

                // Stop Invisible Character: the game auto-hides ("cutoff") the model when the camera is
                // close / in front (face cam). When ON, force the model to stay fully visible.
                if (stopInvisibleCharacter)
                {
                    __instance.SetUsingCharacterCutoff(false);
                }
            }
            catch
            {
                // Never let an exception escape into the camera update loop.
            }
        }
    }
}

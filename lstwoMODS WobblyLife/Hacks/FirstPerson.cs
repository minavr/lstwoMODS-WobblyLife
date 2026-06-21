using HarmonyLib;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using lstwoMODS_Core;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_Core.Hacks;

namespace lstwoMODS_WobblyLife.Hacks;

public class FirstPerson : BaseHack
{
    public static bool firstPersonEnabledPlayer1 = false;
    public static bool firstPersonEnabled = false;
    public static bool enableCutoff = true;
    public static bool smoothCamera = false;
    public static float smoothingSpeed = 10f;

    public static List<GameplayCamera> gameplayCameras = new List<GameplayCamera>();

    private UnityEngine.UI.Toggle smoothCameraToggle;
    private HacksUIHelper.LIBTrio smoothingLIB;

    public override string Name => "(azza) First Person";

    public override string Description => "";

    public override HacksTab HacksTab => Plugin.ClientHacksTab;

    public override void ConstructUI(GameObject root)
    {
        Harmony harmony = new("lstwo.NotAzza.FirstPerson");
        harmony.PatchAll();

        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateToggle("lstwo.FirstPerson.Enable", "Enable First Person", (b) => firstPersonEnabled = b);
        ui.CreateToggle("lstwo.FirstPerson.PlayerOneOnly", "Enable First Person for Player 1 only", (b) => firstPersonEnabledPlayer1 = b);
        ui.CreateToggle("lstwo.FirstPerson.EnableCutoff", "Enable Character Cutoff when in First Person", (b) => enableCutoff = b, true);

        ui.AddSpacer(6);

        smoothCameraToggle = ui.CreateToggle("lstwo.FirstPerson.SmoothCamera", "Smooth Camera", (b) => smoothCamera = b);

        ui.AddSpacer(6);

        smoothingLIB = ui.CreateLIBTrio("Smoothing", "lstwo.FirstPerson.Smoothing", "10.0");
        smoothingLIB.Input.Component.characterValidation = UnityEngine.UI.InputField.CharacterValidation.Decimal;
        smoothingLIB.Button.OnClick = () =>
        {
            if (float.TryParse(smoothingLIB.Input.Text, out var parsed))
                smoothingSpeed = Mathf.Clamp(parsed, 0.01f, 100f);
        };

        ui.AddSpacer(6);
    }

    public override void RefreshUI()
    {
        if (smoothCameraToggle != null) smoothCameraToggle.isOn = smoothCamera;
        if (smoothingLIB != null) smoothingLIB.Input.Text = smoothingSpeed.ToString();
    }

    public override void Update()
    {
    }


    [HarmonyPatch(typeof(CameraFocusPlayerCharacter))]
    public static class FirstPersonCameraPatch
    {
        [HarmonyPatch("UpdateCamera")]
        [HarmonyPrefix]
        static bool PrefixUpdateCamera(CameraFocusPlayerCharacter __instance, GameplayCamera camera)
        {
            if (firstPersonEnabled || firstPersonEnabledPlayer1 && gameplayCameras.Count > 1 && gameplayCameras[0] == camera)
            {
                __instance.SetUsingCharacterCutoff(enableCutoff);
                return false;
            }

            if (firstPersonEnabled)
            {
                __instance.SetUsingCharacterCutoff(true);
                return true;
            }

            return true;
        }

        [HarmonyPatch("UpdateCamera")]
        [HarmonyPostfix]
        [HarmonyPriority(90)]
        static void PostfixUpdateCamera(CameraFocusPlayerCharacter __instance, GameplayCamera camera)
        {
            if (firstPersonEnabled)
            {
                __instance.UpdateFirstPersonCamera(camera);
                __instance.SetUsingCharacterCutoff(enableCutoff);
            }

            if (firstPersonEnabledPlayer1 && gameplayCameras.Count > 1 && gameplayCameras[0] == camera)
            {
                __instance.UpdateFirstPersonCamera(camera);
                __instance.SetUsingCharacterCutoff(enableCutoff);
            }
        }

        [HarmonyPatch("OnFocus")]
        [HarmonyPostfix]
        static void PostfixOnFocus(CameraFocusVehicle __instance, GameplayCamera gameplayCamera)
        {
            if (!gameplayCameras.Contains(gameplayCamera)) gameplayCameras.Add(gameplayCamera);
        }
    }

    [HarmonyPatch(typeof(CameraFocusVehicle))]
    public static class FirstPersonVehicleCameraPatch
    {
        [HarmonyPatch("UpdateCamera")]
        [HarmonyPrefix]
        static bool PrefixUpdateCamera(CameraFocusVehicle __instance, GameplayCamera camera)
        {
            // Disable the original camera update method
            if (firstPersonEnabled || firstPersonEnabledPlayer1 && gameplayCameras.Count > 1 && gameplayCameras[0] == camera)
                return false;
            else
                return true;
        }

        [HarmonyPatch("UpdateCamera")]
        [HarmonyPostfix]
        static void PostfixUpdateCamera(CameraFocusVehicle __instance, GameplayCamera camera)
        {
            // Call custom update method for first-person camera behavior
            if (firstPersonEnabled)
                __instance.UpdateFirstPersonCamera(camera);

            if (firstPersonEnabledPlayer1 && gameplayCameras.Count > 1 && gameplayCameras[0] == camera)
                __instance.UpdateFirstPersonCamera(camera);
        }

        [HarmonyPatch("OnFocus")]
        [HarmonyPostfix]
        static void PostfixOnFocus(CameraFocusVehicle __instance, GameplayCamera camera)
        {
            if (firstPersonEnabled)
                __instance.ResetRotation();
        }
    }
}

public static class FirstPersonCameraExtension
{
    public static Dictionary<GameplayCamera, Vector3> mouseRotations = new Dictionary<GameplayCamera, Vector3>();

    public static void UpdateFirstPersonCamera(this CameraFocusPlayerCharacter instance, GameplayCamera camera)
    {
        camera.GetCamera().nearClipPlane = 0.001f;

        if (instance == null || instance.transform == null || instance.transform.Find("Player").Find("Wobbly").Find("Hip") == null) return;

        if (camera.GetPlayerController().GetPlayerCharacter().GetRagdollController().IsActiveRagdoll())
        {
            if (!mouseRotations.ContainsKey(camera)) mouseRotations.Add(camera, Vector3.zero);

            var mouseRotation = mouseRotations[camera];

            var focusTransformField = typeof(CameraFocusPlayerCharacter).GetField("focusTransform", BindingFlags.NonPublic | BindingFlags.Instance);
            var rotationAxisField = typeof(CameraFocusPlayerCharacter).GetField("rotationAxis", BindingFlags.NonPublic | BindingFlags.Instance);

            var playerCameraTransform = instance.transform.Find("Player").Find("Wobbly").Find("Hip").Find("Chest").Find("Head");
            focusTransformField.SetValue(instance, playerCameraTransform);

            var mouseX = camera.GetAxisDeltaX() * 10;
            var mouseY = camera.GetAxisDeltaY() * 10;

            var rotationAxis = (Vector3)rotationAxisField.GetValue(instance);
            var mouseDeltaRotation = Vector3.zero;

            mouseDeltaRotation.y = mouseX;
            mouseDeltaRotation.x = -mouseY;

            mouseRotation.y += mouseDeltaRotation.y;
            mouseRotation.x += mouseDeltaRotation.x;

            mouseRotation.x = Mathf.Clamp(mouseRotation.x, -89, 89);

            mouseRotations[camera] = mouseRotation;

            Vector3 combinedRotation = new(mouseRotation.x, mouseRotation.y, mouseRotation.z);
            rotationAxisField.SetValue(instance, mouseRotation);
            ApplyFirstPersonTransform(camera.transform, playerCameraTransform.position + Vector3.up * .5f, Quaternion.Euler(combinedRotation));
        }
        else
        {
            var playerCameraTransform = instance.transform.Find("Player").Find("Wobbly").Find("Hip").Find("Chest").Find("Head");

            ApplyFirstPersonTransform(camera.transform, playerCameraTransform.position + Vector3.up * .3f, playerCameraTransform.rotation);
        }
    }

    // Applies the target camera position/rotation. When Smooth Camera is enabled the
    // transform is eased toward the target with Lerp/Slerp (factor = Time.deltaTime * speed)
    // instead of snapping. Falls back to the original snapping behaviour when off.
    private static void ApplyFirstPersonTransform(Transform cameraTransform, Vector3 targetPosition, Quaternion targetRotation)
    {
        if (cameraTransform == null) return;

        if (!FirstPerson.smoothCamera)
        {
            cameraTransform.SetPositionAndRotation(targetPosition, targetRotation);
            return;
        }

        var t = Mathf.Clamp01(Time.deltaTime * FirstPerson.smoothingSpeed);
        var smoothedPosition = Vector3.Lerp(cameraTransform.position, targetPosition, t);
        var smoothedRotation = Quaternion.Slerp(cameraTransform.rotation, targetRotation, t);
        cameraTransform.SetPositionAndRotation(smoothedPosition, smoothedRotation);
    }
}

public static class FirstPersonCameraVehicleExtension
{
    public static Dictionary<GameplayCamera, Vector3> mouseRotations = new Dictionary<GameplayCamera, Vector3>();

    public static void UpdateFirstPersonCamera(this CameraFocusVehicle instance, GameplayCamera camera)
    {
        if (instance == null || typeof(CameraFocus).GetField("playerController", BindingFlags.NonPublic | BindingFlags.Instance) == null ||
            ((PlayerController)typeof(CameraFocus).GetField("playerController", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(instance)).GetPlayerCharacter().transform
            .Find("Player").Find("Wobbly").Find("Hip") == null) return;

        if (!mouseRotations.ContainsKey(camera)) mouseRotations.Add(camera, Vector3.zero);

        Vector3 rotation = mouseRotations[camera];

        if (camera.transform.parent == null)
        {
            GameObject go = new GameObject("cameraPivot");

            camera.transform.SetParent(go.transform);
        }

        PlayerCharacter character = ((PlayerController)typeof(CameraFocus).GetField("playerController", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(instance))
            .GetPlayerCharacter();

        Transform playerCameraTransform = character.transform.Find("Player").Find("Wobbly").Find("Hip").Find("Chest").Find("Head");
        GameObject vehicle = camera.GetPlayerController().GetPlayerControllerInteractor().GetEnteredAction().GetGameObject();

        FieldInfo rotationEulersField = typeof(CameraFocusVehicle).GetField("rotationEulers", BindingFlags.NonPublic | BindingFlags.Instance);

        Vector3 rotationDelta = Vector3.zero;
        Vector3 playerCamRotation;

        if (vehicle.GetComponent<PlayerVehicle>() != null)
            playerCamRotation = camera.GetPlayerController().GetPlayerControllerInteractor().GetEnteredAction().GetGameObject().transform.rotation.eulerAngles;
        else
            playerCamRotation = playerCameraTransform.rotation.eulerAngles;

        rotationDelta += new Vector3(0, camera.GetAxisDeltaX() * 10, 0);
        rotationDelta += new Vector3(-camera.GetAxisDeltaY() * 10, 0, 0);

        rotation += rotationDelta;

        rotation.x = Mathf.Clamp(rotation.x, -89, 89);

        Vector3 combined = new(playerCamRotation.x, playerCamRotation.y + rotation.y, playerCamRotation.z);
        Vector3 combinedFull = playerCamRotation + rotationDelta;

        rotationEulersField.SetValue(instance, (Vector3)rotationEulersField.GetValue(instance) + rotationDelta);

        mouseRotations[camera] = rotation;

        if (vehicle.GetComponent<PlayerHoverboardMovement>() != null || vehicle.GetComponent<PlayerBallMovement>() != null || vehicle.GetComponent<PlayerSpaceHopperMovement>() != null)
        {
            camera.transform.localRotation = Quaternion.Euler(rotation.x, 0, 0);
            camera.transform.parent.rotation = Quaternion.Euler(new(playerCamRotation.x, playerCamRotation.y, playerCamRotation.z));
            camera.transform.parent.position = playerCameraTransform.position + Vector3.up * .7f;
            camera.transform.localPosition = Vector3.zero;
        }
        else
        {
            camera.transform.localRotation = Quaternion.Euler(rotation.x, 0, 0);
            camera.transform.parent.rotation = Quaternion.Euler(combined);
            camera.transform.parent.position = playerCameraTransform.position + Vector3.up * .7f;
            camera.transform.localPosition = Vector3.zero;
        }
    }

    public static void ResetRotation(this CameraFocusVehicle instance)
    {
        typeof(CameraFocusVehicle).GetField("rotationEulers", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(instance, ((PlayerController)typeof(CameraFocus)
                .GetField("playerController", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(instance)).GetPlayerCharacter().transform.Find("Player").Find("Wobbly").Find("Hip")
            .Find("Chest").Find("Head").rotation.eulerAngles);
    }
}
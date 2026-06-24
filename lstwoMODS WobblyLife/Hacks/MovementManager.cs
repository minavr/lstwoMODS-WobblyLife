using HarmonyLib;
using IngameDebugConsole;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using Rewired;
using UnityEngine.UI;
using lstwoMODS_WobblyLife.UI.TabMenus;
using lstwoMODS_Core;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_Core.Hacks;
using UnityEngine.Rendering.PostProcessing;
using UnityExplorer.UI;
using UnityExplorer;

namespace lstwoMODS_WobblyLife.Hacks;

public class MovementManager : PlayerBasedHack
{
    public static bool infiniteJump = false;
    public static bool multiJump = false;

    // Distinct fly (noclip) speed multipliers applied to the private noClipVelocity field.
    public static float normalFlySpeed = 1f;
    public static float sprintingFlySpeed = 2.5f;

    // Independent horizontal walk-speed multipliers (separate from the global Set Move Speed).
    // forwardSpeed scales the forward/back component, sidewaysSpeed scales the strafe component.
    public static float forwardSpeed = 1f;
    public static float sidewaysSpeed = 1f;

    public override string Name => "Movement Manager";
    public override string Description => "The Managing Movement";
    public override HacksTab HacksTab => Plugin.PlayerHacksTab;

    private HacksUIHelper.LIBTrio moveSpeedLib, jumpHeightLib, normalFlySpeedLib, sprintingFlySpeedLib, forwardSpeedLib, sidewaysSpeedLib;
    private Toggle noclipToggle;

    public override void ConstructUI(GameObject root)
    {
        new Harmony("NotAzza.Movement").PatchAll(typeof(MovementPatches));
        new Harmony("NotAzza.Movement.Fly").PatchAll(typeof(FlySpeedPatches));
        new Harmony("NotAzza.Movement.Directional").PatchAll(typeof(DirectionalSpeedPatches));

        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        moveSpeedLib = ui.CreateLIBTrio("Set Move Speed", "lstwo.MovementManager.SetMoveSpeed", "Move Speed");
        moveSpeedLib.Button.OnClick = () => SetMoveSpeed(float.Parse(moveSpeedLib.Input.Text));
        moveSpeedLib.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;

        ui.AddSpacer(6);

        forwardSpeedLib = ui.CreateLIBTrio("Forward Speed", "lstwo.MovementManager.ForwardSpeed", "Forward Speed");
        forwardSpeedLib.Input.Text = forwardSpeed.ToString();
        forwardSpeedLib.Button.OnClick = () => SetForwardSpeed(float.Parse(forwardSpeedLib.Input.Text));
        forwardSpeedLib.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;

        ui.AddSpacer(6);

        sidewaysSpeedLib = ui.CreateLIBTrio("Sideways Speed", "lstwo.MovementManager.SidewaysSpeed", "Sideways Speed");
        sidewaysSpeedLib.Input.Text = sidewaysSpeed.ToString();
        sidewaysSpeedLib.Button.OnClick = () => SetSidewaysSpeed(float.Parse(sidewaysSpeedLib.Input.Text));
        sidewaysSpeedLib.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;

        ui.AddSpacer(6);

        jumpHeightLib = ui.CreateLIBTrio("Set Jump Height", "lstwo.MovementManager.SetJumpHeight", "Jump Height");
        jumpHeightLib.Button.OnClick = () => SetJumpHeight(float.Parse(jumpHeightLib.Input.Text));
        jumpHeightLib.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;

        ui.AddSpacer(6);

        ui.CreateToggle("lstwo.MovementManager.AllowInfiniteJump", "Enable Infinite Jump Hack (Only for you)", SetInfiniteJump);

        ui.AddSpacer(6);

        ui.CreateToggle("lstwo.MovementManager.AllowMultiJump", "Enable Multi Jump Hack (Only for you)", SetMultiJump);

        ui.AddSpacer(6);

        noclipToggle = ui.CreateToggle("lstwo.MovementManager.Noclip", "Enable Noclip (Fly Mode)", SetNoclipEnabled);

        ui.AddSpacer(6);

        normalFlySpeedLib = ui.CreateLIBTrio("Normal Fly Speed", "lstwo.MovementManager.NormalFlySpeed", "Normal Fly Speed");
        normalFlySpeedLib.Input.Text = normalFlySpeed.ToString();
        normalFlySpeedLib.Button.OnClick = () => SetNormalFlySpeed(float.Parse(normalFlySpeedLib.Input.Text));
        normalFlySpeedLib.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;

        ui.AddSpacer(6);

        sprintingFlySpeedLib = ui.CreateLIBTrio("Sprinting Fly Speed", "lstwo.MovementManager.SprintingFlySpeed", "Sprinting Fly Speed");
        sprintingFlySpeedLib.Input.Text = sprintingFlySpeed.ToString();
        sprintingFlySpeedLib.Button.OnClick = () => SetSprintingFlySpeed(float.Parse(sprintingFlySpeedLib.Input.Text));
        sprintingFlySpeedLib.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;

        ui.AddSpacer(6);

        ui.CreateButton("Inspect \"Player Character Movement\" Component", () =>
        {
            if (Player != null && Player.CharacterMovement)
            {
                InspectorManager.Inspect(Player.CharacterMovement);
                UIManager.ShowMenu = true;
            }
        }, "lstwo.MovementManager.inspect", null, 256 * 3 + 32 * 2, 32);

        ui.AddSpacer(6);
    }

    public override void Update()
    {
        if (Player != null && Player.Character != null && Player.Character.GetRewiredPlayer().GetButtonDown("Jump") && multiJump)
        {
            PlayerCharacterMovement __instance = Player.CharacterMovement;
            FieldInfo canJumpField = typeof(PlayerCharacterMovement).GetField("bCanJump", Plugin.Flags);
            canJumpField.SetValue(__instance, true);

            FieldInfo groundedField = typeof(PlayerCharacterMovement).GetField("bIsGrounded", Plugin.Flags);
            groundedField.SetValue(__instance, true);
        }
    }

    public override void RefreshUI()
    {
        if (Player != null)
        {
            moveSpeedLib.Input.Text = Player.CharacterMovement.GetSpeedMultiplier().ToString();
            jumpHeightLib.Input.Text = Player.CharacterMovement.GetJumpMultiplier().ToString();
            noclipToggle.isOn = Player.CharacterMovement.IsNoClipEnabled();
            normalFlySpeedLib.Input.Text = normalFlySpeed.ToString();
            sprintingFlySpeedLib.Input.Text = sprintingFlySpeed.ToString();
            forwardSpeedLib.Input.Text = forwardSpeed.ToString();
            sidewaysSpeedLib.Input.Text = sidewaysSpeed.ToString();
        }
    }


    public void SetMoveSpeed(float speed)
    {
        if (Player != null)
            Player.CharacterMovement.SetSpeedMultiplier(speed);
    }

    public void SetJumpHeight(float height)
    {
        if (Player != null)
            Player.CharacterMovement.SetJumpMultiplier(height);
    }


    public void SetNoclipEnabled(bool b)
    {
        if (Player != null)
            Player.CharacterMovement.SetNoClipEnabled(b);
    }

    public void SetNormalFlySpeed(float speed)
    {
        normalFlySpeed = speed;
    }

    public void SetSprintingFlySpeed(float speed)
    {
        sprintingFlySpeed = speed;
    }

    public void SetForwardSpeed(float speed)
    {
        forwardSpeed = speed;
    }

    public void SetSidewaysSpeed(float speed)
    {
        sidewaysSpeed = speed;
    }

    public void SetInfiniteJump(bool b)
    {
        infiniteJump = b;
        if (b == true) multiJump = false;
    }

    public void SetMultiJump(bool b)
    {
        multiJump = b;
        if (b == true) infiniteJump = false;
    }
}

public static class MovementPatches
{
    [HarmonyPatch(typeof(PlayerCharacterMovement), "SimulateJump")]
    [HarmonyPrefix]
    public static void InfiniteJumpHack(PlayerCharacterMovement __instance, bool bJump)
    {
        if (MovementManager.infiniteJump == true && __instance.GetPlayerBody().GetPlayerCharacter().GetPlayerController().networkObject.IsOwner())
        {
            FieldInfo canJumpField = typeof(PlayerCharacterMovement).GetField("bCanJump", Plugin.Flags);
            canJumpField.SetValue(__instance, true);

            FieldInfo groundedField = typeof(PlayerCharacterMovement).GetField("bIsGrounded", Plugin.Flags);
            groundedField.SetValue(__instance, true);
        }
    }
}

public static class FlySpeedPatches
{
    private static readonly FieldInfo noClipVelocityField =
        typeof(PlayerCharacterMovement).GetField("noClipVelocity", Plugin.Flags);

    // Scale the private noClipVelocity after the game computes it, so fly speed
    // can differ from the global Set Move Speed multiplier. Sprint key picks the
    // sprinting multiplier, otherwise the normal one.
    [HarmonyPatch(typeof(PlayerCharacterMovement), "SimulateMovementNoClip")]
    [HarmonyPostfix]
    public static void FlySpeedHack(PlayerCharacterMovement __instance)
    {
        try
        {
            if (noClipVelocityField == null || !__instance.IsNoClipEnabled())
                return;

            if (!__instance.GetPlayerBody().GetPlayerCharacter().GetPlayerController().networkObject.IsOwner())
                return;

            float factor = IsSprinting(__instance) ? MovementManager.sprintingFlySpeed : MovementManager.normalFlySpeed;

            Vector3 velocity = (Vector3)noClipVelocityField.GetValue(__instance);
            noClipVelocityField.SetValue(__instance, velocity * factor);
        }
        catch
        {
            // Never let an exception escape into the per-frame movement sim.
        }
    }

    private static bool IsSprinting(PlayerCharacterMovement __instance)
    {
        try
        {
            // Rewired "Sprint" button (game's boost/sprint action) if available.
            var rewired = __instance.GetPlayerBody().GetPlayerCharacter().GetRewiredPlayer();
            if (rewired != null && rewired.GetButton("Sprint"))
                return true;
        }
        catch
        {
            // Fall through to keyboard fallback.
        }

        return Input.GetKey(KeyCode.LeftShift);
    }
}

public static class DirectionalSpeedPatches
{
    // Scale the local owner's grounded horizontal velocity AFTER the game's normal
    // movement sim, splitting it into forward/back and strafe components relative to
    // the player's facing. This is independent of the single global Set Move Speed
    // multiplier (which scales the whole input vector before this point).
    [HarmonyPatch(typeof(PlayerCharacterMovement), "SimulateMovement")]
    [HarmonyPostfix]
    public static void DirectionalSpeedHack(PlayerCharacterMovement __instance)
    {
        try
        {
            // Nothing to do if both factors are neutral.
            if (MovementManager.forwardSpeed == 1f && MovementManager.sidewaysSpeed == 1f)
                return;

            // Don't touch noclip movement (handled by FlySpeedPatches).
            if (__instance.IsNoClipEnabled())
                return;

            if (!__instance.GetPlayerBody().GetPlayerCharacter().GetPlayerController().networkObject.IsOwner())
                return;

            Rigidbody hip = __instance.GetHipRigidbody();
            if (hip == null)
                return;

            // Build a horizontal basis from the player's facing.
            Vector3 forward = __instance.GetPlayerBody().GetPlayerCharacter().GetPlayerForward();
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f)
                return; // No reliable facing this frame; leave velocity untouched.
            forward.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, forward); // unit, perpendicular to forward

            Vector3 velocity = hip.velocity;
            float verticalY = velocity.y; // preserve gravity / jump component

            // Decompose the horizontal velocity onto the forward and right axes.
            Vector3 horizontal = new Vector3(velocity.x, 0f, velocity.z);
            float forwardComponent = Vector3.Dot(horizontal, forward);
            float sideComponent = Vector3.Dot(horizontal, right);

            Vector3 scaled = forward * (forwardComponent * MovementManager.forwardSpeed)
                           + right * (sideComponent * MovementManager.sidewaysSpeed);

            hip.velocity = new Vector3(scaled.x, verticalY, scaled.z);
        }
        catch
        {
            // Never let an exception escape into the per-frame movement sim.
        }
    }
}
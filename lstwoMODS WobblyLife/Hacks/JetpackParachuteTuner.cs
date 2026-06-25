using HarmonyLib;
using System;
using UnityEngine;
using UnityEngine.UI;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_WobblyLife.UI.TabMenus;

namespace lstwoMODS_WobblyLife.Hacks;

/// <summary>
/// Tunes the worn Jetpack and Parachute clothing items.
///
/// Parachute: configurable slow-fall (the descent-speed clamp the game hard-codes at -3 m/s),
/// a horizontal steering-speed multiplier, and an optional "always deploy" that forces the chute
/// open whenever you are falling. Jetpack: an extra thrust multiplier on top of the base lift.
///
/// This COMPLEMENTS the existing "Jetpack Multiplier" mod (which owns the jetpack fuel + the base
/// lift speed). To avoid two patches fighting over <c>ClothingJetpack.OnPostMovement</c> (both
/// returning false would be non-deterministic), the jetpack thrust here is applied as a Harmony
/// POSTFIX that simply re-targets the vertical-velocity lerp to a stronger value. It composes with
/// Jetpack Multiplier instead of replacing it.
///
/// Both ClothingParachute and ClothingJetpack exist with identical layouts in the 0.9.6.5 compile
/// reference and the live 1.0.0.3 build, so the types are named directly; only their private
/// instance fields/methods are reached via reflection (Plugin.Flags), exactly like JetpackMultiplier.
/// NEVER a transpiler — prefix/postfix only, every reflection/patch body wrapped in try/catch so a
/// failure falls back to the game's original behaviour rather than throwing into a physics loop.
/// </summary>
public class JetpackParachuteTuner : BaseHack
{
    public override string Name => "(azza) Jetpack & Parachute Tuner";

    public override string Description =>
        "Tune the worn Jetpack and Parachute. Parachute: slow-fall (descent-speed limit), a horizontal " +
        "steering-speed multiplier, and optional always-deploy while falling. Jetpack: an extra thrust " +
        "multiplier. Complements the Jetpack Multiplier (fuel) mod. Multiplayer note: parachute behaviour " +
        "is server-authoritative, so always-deploy may be reverted by the host on non-host clients.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    // ---- Parachute config (read by the static prefix) ----
    private static bool slowFallEnabled = true;
    // Maximum descent speed in m/s while the chute is out. The game clamps this at 3 m/s by default;
    // lower = floatier. A small minimum is kept so the server's grounded-check can still fire.
    private static float maxFallSpeed = 1.5f;
    // Multiplier applied on top of the parachute's own horizontal steering muls. 1 = vanilla.
    private static float horizontalSpeedMul = 1f;
    private static bool alwaysDeploy = false;

    // ---- Jetpack config (read by the static postfix) ----
    private static bool jetpackBoostEnabled = false;
    // Extra multiplier on the jetpack's vertical lift target (base target is 6 m/s). 1 = vanilla.
    private static float jetpackThrustMul = 1.5f;

    // ---- Shared ----
    private static bool allPlayers = false;

    private HacksUIHelper.LIBTrio maxFallLIB;
    private HacksUIHelper.LIBTrio horizontalLIB;
    private HacksUIHelper.LIBTrio jetpackThrustLIB;
    private Text statusLabel;

    public override void ConstructUI(GameObject root)
    {
        // Unique id so this never collides with JetpackMultiplier's Harmony instance.
        new Harmony("NotAzza.jetpackparachute").PatchAll(typeof(Patches));

        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateToggle("lstwo.JetpackParachuteTuner.EnableForAll", "Enable for All Players",
            (b) => allPlayers = b, false);

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Parachute</b>");

        ui.AddSpacer(6);

        ui.CreateToggle("lstwo.JetpackParachuteTuner.SlowFall", "Slow Fall Enabled",
            (b) => slowFallEnabled = b, true);

        ui.AddSpacer(6);

        maxFallLIB = ui.CreateLIBTrio("Max Fall Speed (m/s, lower = floatier)",
            "lstwo.JetpackParachuteTuner.maxFall", "e.g. 1.5");
        maxFallLIB.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        maxFallLIB.Button.OnClick = () =>
        {
            if (TryParse(maxFallLIB.Input.Text, out var v))
            {
                // Keep a sane positive minimum so a hover (0) never stops the grounded-check from firing.
                maxFallSpeed = Mathf.Max(0.1f, v);
                SetStatus($"Max fall speed set to {maxFallSpeed} m/s.");
            }
            else
            {
                SetStatus("Invalid number for max fall speed.");
            }
        };

        ui.AddSpacer(6);

        horizontalLIB = ui.CreateLIBTrio("Horizontal Speed Multiplier",
            "lstwo.JetpackParachuteTuner.horizontal", "e.g. 1.0");
        horizontalLIB.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        horizontalLIB.Button.OnClick = () =>
        {
            if (TryParse(horizontalLIB.Input.Text, out var v))
            {
                horizontalSpeedMul = Mathf.Max(0f, v);
                SetStatus($"Parachute horizontal speed multiplier set to {horizontalSpeedMul}.");
            }
            else
            {
                SetStatus("Invalid number for horizontal speed multiplier.");
            }
        };

        ui.AddSpacer(6);

        ui.CreateToggle("lstwo.JetpackParachuteTuner.AlwaysDeploy", "Always Deploy Parachute (while falling)",
            (b) => alwaysDeploy = b, false);

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Jetpack</b>");

        ui.AddSpacer(6);

        ui.CreateToggle("lstwo.JetpackParachuteTuner.JetpackBoost", "Extra Jetpack Thrust Enabled",
            (b) => jetpackBoostEnabled = b, false);

        ui.AddSpacer(6);

        jetpackThrustLIB = ui.CreateLIBTrio("Jetpack Thrust Multiplier",
            "lstwo.JetpackParachuteTuner.jetpackThrust", "e.g. 1.5");
        jetpackThrustLIB.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        jetpackThrustLIB.Button.OnClick = () =>
        {
            if (TryParse(jetpackThrustLIB.Input.Text, out var v))
            {
                jetpackThrustMul = Mathf.Max(0f, v);
                SetStatus($"Jetpack thrust multiplier set to {jetpackThrustMul}.");
            }
            else
            {
                SetStatus("Invalid number for jetpack thrust multiplier.");
            }
        };

        ui.AddSpacer(6);

        statusLabel = ui.CreateLabel("");

        ui.AddSpacer(6);
    }

    public override void RefreshUI()
    {
        if (maxFallLIB.Input != null)
        {
            maxFallLIB.Input.Text = maxFallSpeed.ToString();
        }
        if (horizontalLIB.Input != null)
        {
            horizontalLIB.Input.Text = horizontalSpeedMul.ToString();
        }
        if (jetpackThrustLIB.Input != null)
        {
            jetpackThrustLIB.Input.Text = jetpackThrustMul.ToString();
        }
    }

    public override void Update()
    {
        // Always-deploy: force the local player's worn parachute open while falling. The patch-based
        // parachute behaviour above is owner-correct on its own; this is the only feature that needs a
        // per-frame poke (there is no per-frame hook that flips the deploy bit for us).
        if (!alwaysDeploy)
        {
            return;
        }

        try
        {
            if (!GameInstance.InstanceExists)
            {
                return;
            }

            var controller = GameInstance.Instance.GetFirstLocalPlayerController();
            if (!controller)
            {
                return;
            }

            var character = controller.GetPlayerCharacter();
            if (!character)
            {
                return;
            }

            var customize = character.GetPlayerCharacterCustomize();
            if (!customize)
            {
                return;
            }

            var parachute = customize.GetComponentInChildren<ClothingParachute>();
            if (!parachute)
            {
                return;
            }

            // Only deploy when the chute is actually allowed and the player is falling — forcing it
            // out while grounded just gets reverted by the server's grounded-check next frame.
            if (parachute.IsAllowedCustom() && parachute.IsFalling())
            {
                parachute.SetChuteOut(true);
            }
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError(e.Message + e.StackTrace);
        }
    }

    private void SetStatus(string text)
    {
        if (statusLabel != null)
        {
            statusLabel.text = text;
        }
    }

    private static bool TryParse(string text, out float value)
    {
        return float.TryParse(text, out value);
    }

    /// <summary>
    /// Owner gate that mirrors JetpackMultiplier: read the protected <c>playerController</c> off the
    /// ClothingCustom base via reflection and check <c>networkObject.IsOwner()</c>. When "Enable for
    /// All Players" is on, never gate. Returns true if this instance should be processed.
    /// </summary>
    private static bool ShouldProcess(ClothingCustom instance)
    {
        if (allPlayers)
        {
            return true;
        }

        try
        {
            var baseReflect = new QuickReflection<ClothingCustom>(instance, Plugin.Flags);
            var player = (PlayerController)baseReflect.GetField("playerController");

            // Match JetpackMultiplier exactly: owner-only unless we couldn't resolve ownership.
            if (player && player.networkObject != null && !player.networkObject.IsOwner())
            {
                return false;
            }
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError(e.Message + e.StackTrace);
            // If we can't determine ownership, fall through and process (matches the lenient
            // behaviour of the original which always runs).
        }

        return true;
    }

    public class Patches
    {
        /// <summary>
        /// PREFIX on ClothingParachute.OnSimulateInput. Faithfully re-implements the live 1.0.0.3 body
        /// (verified against the live decompile) but with (a) a configurable descent clamp replacing the
        /// hard-coded -3 m/s, and (b) the horizontal steering multiplied by the user's factor. The real
        /// per-parachute movementSpeedMul / movementSprintSpeedMul defaults are read via reflection so
        /// the user's multiplier composes with the prefab values. Returns false to replace the original;
        /// on ANY failure returns true so the game's original OnSimulateInput runs unchanged.
        /// </summary>
        [HarmonyPatch(typeof(ClothingParachute), "OnSimulateInput")]
        [HarmonyPrefix]
        public static bool OnSimulateInputPatch(ref ClothingParachute __instance,
            PlayerCharacterMovement movement, PlayerInput playerInput, bool bInputEnabled)
        {
            try
            {
                if (!slowFallEnabled && horizontalSpeedMul == 1f)
                {
                    // Nothing to change — let the original run untouched.
                    return true;
                }

                if (!ShouldProcess(__instance))
                {
                    return true;
                }

                var reflect = new QuickReflection<ClothingParachute>(__instance, Plugin.Flags);

                // IsChuteOut() is private — reflect it (same guard the original opens with).
                var chuteOut = (bool)reflect.GetMethod("IsChuteOut");
                if (!chuteOut)
                {
                    return true;
                }

                if (!movement)
                {
                    return true;
                }

                var hipRigidbody = movement.GetHipRigidbody();
                if (!hipRigidbody)
                {
                    return true;
                }

                var ragdollController = (RagdollController)reflect.GetField("ragdollController");
                var baseMovementSpeedMul = (float)reflect.GetField("movementSpeedMul");
                var baseSprintSpeedMul = (float)reflect.GetField("movementSprintSpeedMul");

                var velocity = hipRigidbody.velocity;

                if (ragdollController && ragdollController.IsActiveRagdoll())
                {
                    var local = hipRigidbody.transform.InverseTransformVector(velocity);
                    var t = Time.fixedDeltaTime * 3f;

                    var sideMul = baseMovementSpeedMul * horizontalSpeedMul;
                    var fwdMul = (playerInput.bSprint ? baseSprintSpeedMul : baseMovementSpeedMul) * horizontalSpeedMul;

                    local.x = Mathf.Lerp(local.x,
                        sideMul * PlayerCharacterMovement.SideMovementSpeed * playerInput.horizontal, t);
                    local.z = Mathf.Lerp(local.z,
                        fwdMul * PlayerCharacterMovement.ForwardMovementSpeed * playerInput.vertical, t);

                    velocity = hipRigidbody.transform.TransformVector(local);
                }

                // Descent clamp: vanilla is Mathf.Clamp(y, -3, y) (never fall faster than 3 m/s).
                // When slow-fall is on, substitute the configurable, smaller max descent speed.
                var maxDescent = slowFallEnabled ? maxFallSpeed : 3f;
                velocity.y = Mathf.Clamp(velocity.y, -maxDescent, velocity.y);

                hipRigidbody.velocity = velocity;

                return false;
            }
            catch (Exception e)
            {
                Plugin.LogSource.LogError(e.Message + e.StackTrace);
                return true;
            }
        }

        /// <summary>
        /// POSTFIX on ClothingJetpack.OnPostMovement. Runs AFTER the original (and after any other
        /// mod's prefix, e.g. Jetpack Multiplier) so it composes instead of colliding. When the jetpack
        /// is active for an owned player, re-targets the vertical-velocity lerp to a stronger value
        /// (base 6 m/s * the user's multiplier). A postfix is used deliberately: two prefixes both
        /// returning false would be non-deterministic.
        /// </summary>
        [HarmonyPatch(typeof(ClothingJetpack), "OnPostMovement")]
        [HarmonyPostfix]
        public static void OnPostMovementPatch(ref ClothingJetpack __instance,
            PlayerCharacterMovement movement, Rigidbody rigidbody)
        {
            try
            {
                if (!jetpackBoostEnabled || jetpackThrustMul == 1f)
                {
                    return;
                }

                if (!ShouldProcess(__instance))
                {
                    return;
                }

                if (!__instance.IsAllowedCustom() || !__instance.GetCustomBit(0))
                {
                    return;
                }

                if (!movement)
                {
                    return;
                }

                var playerBody = movement.GetPlayerBody();
                if (playerBody)
                {
                    // Base jetpack lift target is the const JET_PACK_SPEED == 6f. Re-apply scaled.
                    playerBody.SetRagdollVelocityLerpY(6f * jetpackThrustMul, Time.fixedDeltaTime * 5f);
                }
            }
            catch (Exception e)
            {
                Plugin.LogSource.LogError(e.Message + e.StackTrace);
            }
        }
    }
}

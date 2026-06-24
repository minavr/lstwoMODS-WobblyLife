using System;
using System.Reflection;
using HarmonyLib;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_WobblyLife.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

/// <summary>
/// Greatly increases the LOCAL player's grab strength so heavier objects can be
/// picked up / carried with more force.
///
/// HOW IT WORKS: the in-game hand-grab joint is a private <c>ConfigurableJoint handJoint</c>
/// field on <see cref="RagdollHandJoint"/> (verified at line 161669 of the decompiled
/// reference). There is no public setter for the joint, its break force, or its drives,
/// so the boosted values are written by reflection into that private field and then onto
/// the standard Unity <see cref="ConfigurableJoint"/> properties:
///   - breakForce / breakTorque  -> raised so heavy objects don't rip the grab loose
///   - xDrive / yDrive / zDrive / slerpDrive.maximumForce -> scaled by the multiplier so
///     the hand pulls a heavy object toward the anchor much harder.
///
/// The grab joint is recreated on every grab and the game starts a SetBreakForce coroutine
/// that may overwrite it, so the boost is applied in two places:
///   1. A Harmony POSTFIX on <c>RagdollHandJoint.OnObjectGrabbed</c> / <c>ForceGrab</c>
///      (immediately after the joint is created), and
///   2. A light per-frame re-apply in <see cref="Update"/> while enabled and grabbing.
///
/// Only the local owner is affected (IsOwner gate); grab simulation is server-authoritative,
/// so in multiplayer the visible pull strength is strongest on objects this client owns.
/// </summary>
public class SuperGrabStrength : BaseHack
{
    public override string Name => "(azza) Super Grab Strength";

    public override string Description =>
        "Greatly increases the local player's grab strength so heavier objects can be picked up and " +
        "carried with much more force. Toggle on, optionally set a strength multiplier, then grab. " +
        "Affects only your own player; grabbing is server-authoritative, so in multiplayer the effect " +
        "is strongest on objects whose physics your client owns.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    // Shared state read by the Harmony patches.
    public static bool enabled = false;
    public static float strengthMultiplier = 5f;

    private Toggle enableToggle;
    private HacksUIHelper.LIBTrio multiplierLib;
    private Text statusLabel;

    public override void ConstructUI(GameObject root)
    {
        // Register the grab patches exactly once.
        try
        {
            new Harmony("NotAzza.supergrab").PatchAll(typeof(SuperGrabStrengthPatches));
        }
        catch
        {
            // If patching fails the per-frame Update() re-apply still provides the boost.
        }

        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Super Grab Strength</b>");

        ui.AddSpacer(6);

        enableToggle = ui.CreateToggle(
            "lstwo.SuperGrabStrength.Enable",
            "Enable Super Grab Strength (Only for you)",
            SetEnabled,
            enabled);

        ui.AddSpacer(6);

        multiplierLib = ui.CreateLIBTrio(
            "Grab Strength Multiplier",
            "lstwo.SuperGrabStrength.Multiplier",
            "Multiplier");
        multiplierLib.Input.Text = strengthMultiplier.ToString();
        multiplierLib.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        multiplierLib.Button.OnClick = ApplyMultiplier;

        ui.AddSpacer(6);

        statusLabel = ui.CreateLabel("");

        ui.AddSpacer(6);

        SetStatus(enabled
            ? $"Enabled. Strength x{strengthMultiplier}."
            : "Disabled.");
    }

    private void SetEnabled(bool b)
    {
        enabled = b;
        SetStatus(enabled
            ? $"Enabled. Strength x{strengthMultiplier}."
            : "Disabled.");
    }

    private void ApplyMultiplier()
    {
        if (multiplierLib.Input == null)
            return;

        if (float.TryParse(multiplierLib.Input.Text, out var value) && value > 0f)
        {
            strengthMultiplier = value;
            SetStatus(enabled
                ? $"Enabled. Strength x{strengthMultiplier}."
                : $"Strength x{strengthMultiplier} (enable to apply).");
        }
        else
        {
            SetStatus("Invalid multiplier. Enter a positive number.");
        }
    }

    private void SetStatus(string text)
    {
        if (statusLabel != null)
            statusLabel.text = text;
    }

    public override void RefreshUI()
    {
        if (enableToggle != null)
            enableToggle.isOn = enabled;

        if (multiplierLib.Input != null)
            multiplierLib.Input.Text = strengthMultiplier.ToString();
    }

    public override void Update()
    {
        // Per-frame re-apply: the grab joint is recreated on every grab and the game's
        // SetBreakForce coroutine can overwrite the boosted values after OnObjectGrabbed,
        // so re-read the local owner's hands each frame and re-boost whichever is grabbing.
        if (!enabled)
            return;

        try
        {
            if (!GameInstance.InstanceExists)
                return;

            var controller = GameInstance.Instance.GetFirstLocalPlayerController();
            if (!controller)
                return;

            var character = controller.GetPlayerCharacter();
            if (character == null)
                return;

            var body = character.GetPlayerBody();
            if (body == null)
                return;

            SuperGrabStrengthPatches.BoostHand(body.GetLeftHand());
            SuperGrabStrengthPatches.BoostHand(body.GetRightHand());
        }
        catch
        {
            // Never let an exception escape into the per-frame hack loop.
        }
    }
}

public static class SuperGrabStrengthPatches
{
    // Private ConfigurableJoint handJoint field (decompiled reference line 161669).
    private static readonly FieldInfo handJointField =
        typeof(RagdollHandJoint).GetField("handJoint", Plugin.Flags);

    // Baseline (pre-boost) drive maximumForce per joint instance, so the per-frame
    // re-apply scales baseline * multiplier instead of compounding current * multiplier
    // every frame. Keyed by the ConfigurableJoint instance; entries are pruned when the
    // joint is destroyed (Unity-null) on the next access.
    private struct DriveBaseline
    {
        public float X, Y, Z, Slerp;
    }

    private static readonly System.Collections.Generic.Dictionary<ConfigurableJoint, DriveBaseline> baselines =
        new System.Collections.Generic.Dictionary<ConfigurableJoint, DriveBaseline>();

    // Applied right after the grab joint is created.
    [HarmonyPatch(typeof(RagdollHandJoint), "OnObjectGrabbed")]
    [HarmonyPostfix]
    public static void OnObjectGrabbedPostfix(RagdollHandJoint __instance)
    {
        try
        {
            BoostHand(__instance);
        }
        catch
        {
            // Never throw into the grab loop.
        }
    }

    // Secondary target: a forced grab also (re)creates the joint.
    [HarmonyPatch(typeof(RagdollHandJoint), "ForceGrab")]
    [HarmonyPostfix]
    public static void ForceGrabPostfix(RagdollHandJoint __instance)
    {
        try
        {
            BoostHand(__instance);
        }
        catch
        {
            // Never throw into the grab loop.
        }
    }

    /// <summary>
    /// Reflects the private ConfigurableJoint off a hand and, if it belongs to the local
    /// owner and the hack is enabled and currently grabbing, raises its break force/torque
    /// and scales each drive's maximum force by the configured multiplier. All access is
    /// reflection + null-checked + try/catch so a missing member or remote player no-ops.
    /// </summary>
    public static void BoostHand(RagdollHandJoint hand)
    {
        if (!SuperGrabStrength.enabled || handJointField == null)
            return;

        if (hand == null)
            return;

        try
        {
            // Only boost the local owner's hands (grab sim is server-authoritative).
            var character = hand.GetPlayerCharacter();
            if (character == null)
                return;

            var controller = character.GetPlayerController();
            if (controller == null || controller.networkObject == null || !controller.networkObject.IsOwner())
                return;

            // Nothing currently held -> nothing to boost.
            if (!hand.IsGrabbingObject())
                return;

            var joint = handJointField.GetValue(hand) as ConfigurableJoint;
            if (joint == null)
                return;

            float multiplier = SuperGrabStrength.strengthMultiplier;
            if (multiplier <= 0f)
                multiplier = 1f;

            // Keep the joint from snapping under heavy load (game default is 130000f).
            const float boostedBreak = 1_000_000f;
            if (joint.breakForce < boostedBreak)
                joint.breakForce = boostedBreak;
            if (joint.breakTorque < boostedBreak)
                joint.breakTorque = boostedBreak;

            // Capture this joint's baseline drive forces the first time we see it, so the
            // per-frame re-apply scales baseline * multiplier rather than compounding.
            if (!baselines.TryGetValue(joint, out var baseline))
            {
                PruneStaleBaselines();
                baseline = new DriveBaseline
                {
                    X = joint.xDrive.maximumForce,
                    Y = joint.yDrive.maximumForce,
                    Z = joint.zDrive.maximumForce,
                    Slerp = joint.slerpDrive.maximumForce,
                };
                baselines[joint] = baseline;
            }

            // JointDrive is a value type: read, mutate maximumForce, write the whole struct back.
            ApplyDriveForce(() => joint.xDrive, d => joint.xDrive = d, baseline.X, multiplier);
            ApplyDriveForce(() => joint.yDrive, d => joint.yDrive = d, baseline.Y, multiplier);
            ApplyDriveForce(() => joint.zDrive, d => joint.zDrive = d, baseline.Z, multiplier);
            ApplyDriveForce(() => joint.slerpDrive, d => joint.slerpDrive = d, baseline.Slerp, multiplier);
        }
        catch
        {
            // Reflection / API mismatch on a future game build silently no-ops.
        }
    }

    // Joints are recreated on every grab, so destroyed ones accumulate as Unity-null keys.
    // Drop them so the baseline cache stays bounded.
    private static void PruneStaleBaselines()
    {
        if (baselines.Count == 0)
            return;

        System.Collections.Generic.List<ConfigurableJoint> dead = null;
        foreach (var key in baselines.Keys)
        {
            // Unity overloads == so a destroyed object compares equal to null.
            if (key == null)
            {
                dead ??= new System.Collections.Generic.List<ConfigurableJoint>();
                dead.Add(key);
            }
        }

        if (dead != null)
        {
            foreach (var key in dead)
                baselines.Remove(key);
        }
    }

    // Reference grab force used when a drive's baseline maximumForce is (near) zero, so the
    // multiplier still produces a meaningful pull instead of scaling zero by zero. Anchored
    // near the game's grab break force (130000f) so x1 stays roughly game-like.
    private const float ZeroBaselineReference = 130_000f;

    private static void ApplyDriveForce(Func<JointDrive> get, Action<JointDrive> set, float baseForce, float multiplier)
    {
        // If the game ships this drive as unlimited already, leave it alone.
        if (float.IsInfinity(baseForce))
            return;

        // A drive at (near) zero would scale to zero, giving no boost; fall back to a
        // sensible reference force so the multiplier still strengthens the pull.
        float effectiveBase = baseForce > 1f ? baseForce : ZeroBaselineReference;

        float target = effectiveBase * multiplier;

        // Clamp to a large finite value so ragdoll physics stays stable.
        const float ceiling = 1_000_000_000f;
        if (target > ceiling)
            target = ceiling;

        var drive = get();

        // Only ever raise, never lower, so a grabbed object isn't weakened mid-carry.
        if (target > drive.maximumForce)
        {
            drive.maximumForce = target;
            set(drive);
        }
    }
}

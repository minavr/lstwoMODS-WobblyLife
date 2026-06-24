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
/// AzzaMods-parity "Train Controller". The local player's currently-driven train is resolved every
/// frame (BaseHack has no Player dropdown, so we always target the local player's train). All speed
/// fields on PlayerTrainMovement are private, so everything is done via reflection (Plugin.Flags) with
/// null-guards + try/catch so nothing can throw into the physics loop.
///
/// NOTE on the game's own misspelling: the acceleration field is spelled "acclerationSpeed" (single c)
/// in the game assembly. Writing "accelerationSpeed" would silently no-op, so the misspelling is load-bearing.
/// </summary>
public class TrainController : BaseHack
{
    public override string Name => "(azza) Train Controller";

    public override string Description =>
        "Drive the train you are currently in: override its max speed and acceleration, force-set its speed, " +
        "instantly stop it, and block driverless-train AI auto-acceleration. Speed is server-simulated, so " +
        "force-set/stop are authoritative on the host/owner; a remote client may be corrected by the next " +
        "server update. Best results in solo / as host.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    // ---- Harmony patch shared state (consumed by TrainPatches below) -----------------------------
    // The single movement instance we are currently controlling (only one local train can be driven at a time).
    internal static PlayerTrainMovement trackedMovement;

    // Block AI Acceleration toggle: when true, the PlayerTrainAi.SimulateAI prefix returns false (skips AI driving).
    internal static bool blockAiAccel;

    // Force-set / Stop: when active, the SimulateMovement postfix pins currentSpeed to forcedSpeed (clamped).
    internal static bool forceSpeedActive;
    internal static float forcedSpeed;

    private static bool patchesApplied;

    // ---- Cached reflection FieldInfos ------------------------------------------------------------
    private static readonly FieldInfo MovementSpeedField =
        typeof(PlayerTrainMovement).GetField("movementSpeed", Plugin.Flags);   // [SerializeField] max speed
    private static readonly FieldInfo AcclerationSpeedField =
        typeof(PlayerTrainMovement).GetField("acclerationSpeed", Plugin.Flags); // [SerializeField] accel (game misspelling)
    private static readonly FieldInfo CurrentSpeedField =
        typeof(PlayerTrainMovement).GetField("currentSpeed", Plugin.Flags);     // live speed

    // ---- UI --------------------------------------------------------------------------------------
    private GameObject root;
    private PlayerTrainMovement movement;

    private Toggle blockAiToggle;
    private HacksUIHelper.LIBTrio overrideMaxSpeed;
    private HacksUIHelper.LIBTrio overrideAccel;
    private HacksUIHelper.LIBTrio forceSpeed;
    private Text statusLabel;

    public override void ConstructUI(GameObject root)
    {
        this.root = root;

        var ui = new HacksUIHelper(root);

        ApplyPatches();

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Train Controller</b>");

        ui.AddSpacer(6);

        // (1) Block AI Acceleration — stops driverless trains from auto-accelerating (Harmony prefix on SimulateAI).
        blockAiToggle = ui.CreateToggle(
            "lstwo.TrainController.BlockAiAccel",
            "Block AI Acceleration",
            b => blockAiAccel = b,
            blockAiAccel);

        ui.AddSpacer(6);

        // (2) Override Max Speed — one-shot reflection write to private movementSpeed.
        overrideMaxSpeed = ui.CreateLIBTrio("Override Max Speed", "lstwo.TrainController.MaxSpeed", "Max speed (default 20)");
        overrideMaxSpeed.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        overrideMaxSpeed.Button.OnClick = () =>
        {
            if (movement == null || MovementSpeedField == null) return;
            if (!TryParse(overrideMaxSpeed.Input.Text, out var v)) { SetStatus("Enter a valid number for max speed."); return; }
            try
            {
                MovementSpeedField.SetValue(movement, v);
                SetStatus($"Max speed set to {v}.");
            }
            catch (Exception e) { SetStatus("Failed to set max speed."); Debug.LogWarning($"[TrainController] max speed: {e}"); }
        };

        ui.AddSpacer(6);

        // (3) Override Acceleration Speed — one-shot reflection write to private acclerationSpeed (game misspelling).
        overrideAccel = ui.CreateLIBTrio("Override Acceleration Speed", "lstwo.TrainController.Accel", "Acceleration (default 0.1)");
        overrideAccel.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        overrideAccel.Button.OnClick = () =>
        {
            if (movement == null || AcclerationSpeedField == null) return;
            if (!TryParse(overrideAccel.Input.Text, out var v)) { SetStatus("Enter a valid number for acceleration."); return; }
            try
            {
                AcclerationSpeedField.SetValue(movement, v);
                SetStatus($"Acceleration set to {v}.");
            }
            catch (Exception e) { SetStatus("Failed to set acceleration."); Debug.LogWarning($"[TrainController] accel: {e}"); }
        };

        ui.AddSpacer(6);

        // (4) Force Set Train Speed — pins the train at the given speed (clamped to +/- live max speed).
        forceSpeed = ui.CreateLIBTrio("Force Set Train Speed", "lstwo.TrainController.ForceSpeed", "Speed (clamped to max)");
        // Allow a leading minus so the train can be forced in reverse.
        forceSpeed.Input.Component.characterValidation = InputField.CharacterValidation.None;
        forceSpeed.Button.OnClick = () =>
        {
            if (movement == null) { SetStatus("No train. Drive a train first."); return; }
            if (!TryParse(forceSpeed.Input.Text, out var v)) { SetStatus("Enter a valid number to force the speed."); return; }

            forcedSpeed = ClampToMax(v);
            forceSpeedActive = true;
            SetStatus($"Forcing speed to {forcedSpeed} (clamped to max).");
        };

        ui.AddSpacer(6);

        // (4b) Release force — return the train to normal player input.
        ui.CreateButton("Release Forced Speed", () =>
        {
            forceSpeedActive = false;
            SetStatus("Forced speed released — drive freely.");
        }, "lstwo.TrainController.ReleaseForce", null, 256 * 3 + 32 * 2, 32);

        ui.AddSpacer(6);

        // (5) Stop Train — force to 0 AND immediately zero currentSpeed + the rigidbody so it halts now.
        ui.CreateButton("Stop Train", StopTrain, "lstwo.TrainController.Stop", new(.5f, 0, 0), 256 * 3 + 32 * 2, 32);

        ui.AddSpacer(6);

        statusLabel = ui.CreateLabel("");

        ui.AddSpacer(6);
    }

    public override void RefreshUI()
    {
        ResolveTrain();

        if (movement == null)
        {
            if (root != null) root.SetActive(false);
            return;
        }

        if (root != null) root.SetActive(true);

        if (blockAiToggle != null) blockAiToggle.isOn = blockAiAccel;

        // Prefill the override inputs from the live reflected fields.
        try
        {
            if (overrideMaxSpeed.Input != null && MovementSpeedField != null)
                overrideMaxSpeed.Input.Text = MovementSpeedField.GetValue(movement).ToString();
            if (overrideAccel.Input != null && AcclerationSpeedField != null)
                overrideAccel.Input.Text = AcclerationSpeedField.GetValue(movement).ToString();
        }
        catch (Exception e) { Debug.LogWarning($"[TrainController] RefreshUI prefill: {e}"); }
    }

    public override void Update()
    {
        // Re-resolve every frame so per-frame state (status + force target) follows the train currently driven.
        ResolveTrain();

        if (movement == null)
        {
            if (root != null && root.activeSelf) root.SetActive(false);
            return;
        }

        if (root != null && !root.activeSelf) root.SetActive(true);

        if (statusLabel != null)
        {
            try
            {
                var cur = movement.GetCurrentSpeed();
                var max = ReadMax();
                var mode = forceSpeedActive ? $"FORCED @ {forcedSpeed}" : (blockAiAccel ? "AI blocked" : "free");
                statusLabel.text = $"Speed: {cur:0.0} / max {max:0.0}  ({mode})";
            }
            catch { /* never throw into the hack loop */ }
        }
    }

    /// <summary>
    /// Resolve the train the LOCAL player is currently driving (mirrors RoadVehicleModifier.RefreshUI):
    /// local controller -> interactor -> entered action -> ActionEnterExitInteract component -> PlayerTrain.
    /// Sets <see cref="movement"/> and the shared <see cref="trackedMovement"/> (null when not in a train).
    /// </summary>
    private void ResolveTrain()
    {
        movement = null;

        try
        {
            if (!GameInstance.InstanceExists) { trackedMovement = null; return; }

            var controller = GameInstance.Instance.GetFirstLocalPlayerController();
            if (!controller) { trackedMovement = null; return; }

            var interactor = controller.GetPlayerControllerInteractor();
            if (interactor == null) { trackedMovement = null; return; }

            var a = interactor.GetEnteredAction();
            if (a != null && a is global::ActionEnterExitInteract action &&
                action.TryGetComponent<PlayerTrain>(out var train))
            {
                movement = train.GetPlayerTrainMovement();
            }
        }
        catch (Exception e)
        {
            movement = null;
            Debug.LogWarning($"[TrainController] ResolveTrain: {e}");
        }

        trackedMovement = movement;
    }

    private void StopTrain()
    {
        if (movement == null) { SetStatus("No train. Drive a train first."); return; }

        forcedSpeed = 0f;
        forceSpeedActive = true; // keep it pinned at 0 against FixedUpdate via the postfix

        try
        {
            CurrentSpeedField?.SetValue(movement, 0f);

            var rb = movement.GetRigidbody();
            if (rb != null)
            {
                rb.velocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }

            SetStatus("Train stopped (held at 0 — Release Forced Speed to drive again).");
        }
        catch (Exception e)
        {
            SetStatus("Stop attempted (some steps failed).");
            Debug.LogWarning($"[TrainController] StopTrain: {e}");
        }
    }

    // Clamp a forced value to +/- the LIVE (post-override) max speed so raising Max Speed first lets you
    // force a higher speed. Falls back to the requested value if the field can't be read.
    private float ClampToMax(float v)
    {
        var max = ReadMax();
        if (max <= 0f) return v;
        return Mathf.Clamp(v, -max, max);
    }

    private float ReadMax()
    {
        try
        {
            if (movement != null && MovementSpeedField != null)
                return (float)MovementSpeedField.GetValue(movement);
        }
        catch { }
        return 0f;
    }

    private static bool TryParse(string s, out float value) =>
        float.TryParse(s, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out value);

    private void SetStatus(string text)
    {
        if (statusLabel != null) statusLabel.text = text;
    }

    private static void ApplyPatches()
    {
        if (patchesApplied) return;
        patchesApplied = true;

        try
        {
            new Harmony("NotAzza.train").PatchAll(typeof(TrainPatches));
        }
        catch (Exception e)
        {
            // Degrade gracefully: if the AI/force patches fail to apply, the override one-shot writes still work,
            // Block AI Acceleration and Force/Stop pinning just no-op.
            Debug.LogWarning($"[TrainController] Failed to apply Harmony patches: {e}");
        }
    }

    /// <summary>
    /// Prefix/postfix patches (NEVER a transpiler). Both bodies are fully wrapped in try/catch so an
    /// exception can never propagate into the game's physics loop.
    /// </summary>
    public static class TrainPatches
    {
        // (A) Block AI Acceleration: skip the driverless-train AI auto-driver when blockAiAccel is on.
        // SimulateAI is private, so it is targeted by its string name.
        [HarmonyPatch(typeof(PlayerTrainAi), "SimulateAI")]
        [HarmonyPrefix]
        public static bool SimulateAIPrefix()
        {
            try
            {
                // return false -> skip the original; AI stops pushing acceleration into the shared movement.
                return !blockAiAccel;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[TrainController] SimulateAIPrefix: {e}");
                return true; // on error, let the game run normally
            }
        }

        // (B) Force Set / Stop: after the train simulates a movement step, pin currentSpeed to the forced
        // value (clamped to +/- live max) so the next FixedUpdate cannot overwrite it. Only acts on the
        // exact movement instance we are tracking.
        [HarmonyPatch(typeof(PlayerTrainMovement), "SimulateMovement")]
        [HarmonyPostfix]
        public static void SimulateMovementPostfix(PlayerTrainMovement __instance)
        {
            try
            {
                if (!forceSpeedActive) return;
                if (__instance == null || __instance != trackedMovement) return;
                if (CurrentSpeedField == null) return;

                float max = 0f;
                if (MovementSpeedField != null)
                {
                    try { max = (float)MovementSpeedField.GetValue(__instance); } catch { }
                }

                var target = max > 0f ? Mathf.Clamp(forcedSpeed, -max, max) : forcedSpeed;
                CurrentSpeedField.SetValue(__instance, target);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[TrainController] SimulateMovementPostfix: {e}");
            }
        }
    }
}

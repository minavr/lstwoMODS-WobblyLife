using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

public class FreezeTimeOfDay : BaseHack
{
    public override string Name => "(azza) Freeze Time of Day";

    public override string Description =>
        "Freeze the day/night cycle at the current time of day. While frozen, the time speed is held " +
        "at 0 so the sun/moon stop moving; toggling off restores the time speed that was active before " +
        "freezing. Optionally type a time-of-day value (0 = Morning, 90 = Midday, 180 = Evening, " +
        "270 = Midnight) to jump to that moment and freeze there. Might NOT fully work in Multiplayer " +
        "(the server's day/night sync can keep advancing/overriding time on non-host clients).";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    // Freeze state. Kept in fields so it survives the menu/panel being reopened
    // (RefreshUI re-syncs the toggle's visual state from these).
    private bool isFrozen = false;

    // The time speed captured at the moment we froze, so unfreeze restores whatever
    // was running (not a hardcoded value). The game's default speed is 1 (verified in
    // the decompile: `private float speed = 1f;`), used as a fallback if we ever
    // captured a non-positive speed (e.g. froze while already at 0).
    private float restoreSpeed = 1f;

    private Toggle freezeToggle;
    private HacksUIHelper.LIBTrio setAtLIB;
    private Text statusLabel;

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Freeze Time of Day (Might NOT fully work in Multiplayer)</b>");
        statusLabel = ui.CreateLabel("");

        ui.AddSpacer(6);

        // The main control: ON => hold the cycle at the current time (speed 0);
        // OFF => restore the previously running speed.
        freezeToggle = ui.CreateToggle(
            "lstwo.FreezeTimeOfDay.FreezeToggle",
            "Freeze Time of Day",
            SetFrozen,
            isFrozen);

        ui.AddSpacer(6);

        // Optional: jump to a specific time-of-day, then freeze there.
        // Domain is 0..360 (0 = Morning, 90 = Midday, 180 = Evening, 270 = Midnight),
        // NOT clock hours.
        setAtLIB = ui.CreateLIBTrio(
            "Set & Freeze At (0-360: 0=Morning, 90=Midday, 180=Evening, 270=Midnight)",
            "lstwo.FreezeTimeOfDay.SetAtLIB",
            "90",
            SetAndFreezeAt,
            "Set & Freeze");
        setAtLIB.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;

        ui.AddSpacer(6);
    }

    // Toggle handler. Freezing captures the live speed first so unfreeze can put it back.
    private void SetFrozen(bool value)
    {
        if (!DayNightCycle.InstanceExists)
        {
            // No world loaded yet — keep our intended state; Update() will apply the
            // clamp once the cycle exists.
            isFrozen = value;
            SetStatus("No day/night cycle in this scene yet. Enter a world.");
            return;
        }

        var dnc = DayNightCycle.Instance;
        if (dnc == null)
        {
            isFrozen = value;
            return;
        }

        if (value)
        {
            // Capture whatever speed is currently running so we can restore it later.
            // Guard against capturing 0 (e.g. double-toggle) — fall back to the game
            // default of 1.
            var current = dnc.GetSpeed();
            if (current > 0f)
            {
                restoreSpeed = current;
            }

            isFrozen = true;
            dnc.SetSpeed(0f);
        }
        else
        {
            isFrozen = false;
            dnc.SetSpeed(restoreSpeed > 0f ? restoreSpeed : 1f);
        }
    }

    // Jump to the typed time-of-day (0..360) and freeze there. Wires the toggle on
    // too so the UI reflects the frozen state.
    private void SetAndFreezeAt()
    {
        if (!DayNightCycle.InstanceExists)
        {
            SetStatus("No day/night cycle in this scene yet. Enter a world.");
            return;
        }

        var dnc = DayNightCycle.Instance;
        if (dnc == null)
        {
            return;
        }

        if (!float.TryParse(setAtLIB.Input.Text, out var timeOfDay))
        {
            SetStatus("Invalid time-of-day value (expected a number 0-360).");
            return;
        }

        timeOfDay = Mathf.Clamp(timeOfDay, 0f, 360f);

        // Capture the running speed before we clamp it (unless we're already frozen,
        // in which case restoreSpeed already holds the pre-freeze value).
        if (!isFrozen)
        {
            var current = dnc.GetSpeed();
            if (current > 0f)
            {
                restoreSpeed = current;
            }
        }

        // Move the time of day (true = also update the light transform), then hold it.
        dnc.UpdateTimeOfDay(timeOfDay, true);
        isFrozen = true;
        dnc.SetSpeed(0f);

        // Reflect the now-frozen state in the toggle without re-triggering SetFrozen
        // (SetIsOnWithoutNotify avoids the onValueChanged callback re-capturing speed 0).
        if (freezeToggle != null)
        {
            freezeToggle.SetIsOnWithoutNotify(true);
        }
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
        // Re-sync the toggle's visual state from our persisted freeze flag so reopening
        // the panel doesn't lose / desync the frozen state.
        if (freezeToggle != null)
        {
            freezeToggle.SetIsOnWithoutNotify(isFrozen);
        }
    }

    public override void Update()
    {
        if (!DayNightCycle.InstanceExists)
        {
            return;
        }

        var dnc = DayNightCycle.Instance;
        if (dnc == null)
        {
            return;
        }

        // While frozen, actively re-assert speed 0 if something (e.g. the multiplayer
        // day/night sync, or a preset call) pushed it back above 0. Cheap defensive
        // re-clamp; won't beat an authoritative server resync, but holds solid solo/host.
        if (isFrozen && dnc.GetSpeed() > 0f)
        {
            dnc.SetSpeed(0f);
        }

        // Live status label, guarded exactly like SetTime.cs.
        if (statusLabel != null && statusLabel.gameObject.activeInHierarchy)
        {
            var time = dnc.GetTimeString();
            var day = dnc.GetDayNum();
            var state = isFrozen ? "FROZEN" : "running";
            statusLabel.text = $"Time: {time}, Day: {day} ({state})";
        }
    }
}

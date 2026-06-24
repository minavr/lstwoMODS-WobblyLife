using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using BepInEx.Configuration;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

// (azza) Saved Teleports
// ---------------------------------------------------------------------------------------------
// Save the LOCAL player's current world position as a NAMED waypoint, list saved waypoints in a
// dropdown, Teleport to the selected one, Delete the selected one. Waypoints persist across
// sessions via a single BepInEx config string.
//
// HOW IT WORKS (verified against the 0.9.6.5 reference decompile the project links against, and
// confirmed identical in the live 1.0.0.3 decompile):
//   SAVE-CURRENT -> GameInstance.Instance.GetFirstLocalPlayerController() (ref line 140056 / live
//                   176716) -> .GetPlayerCharacter() (ref 152916 / live 195573) ->
//                   .GetPlayerPosition() returns Vector3 (ref 153229 / live 195979). The active
//                   scene is GameInstance.Instance.GetActiveLoadScene() returning the LoadScene
//                   enum (ref 140002 / live 176603). Stored as a Waypoint {name, scene, x, y, z}.
//   TELEPORT     -> force out of any vehicle/seat/box via
//                   controller.GetPlayerControllerInteractor().ForceRequestExit() (ref 158379 /
//                   155775) then character.SetPlayerPosition(ResolveLanding(pos)) (ref 153325 /
//                   live 196059). A raw SetPlayerPosition CANNOT change scene, so a waypoint saved
//                   in a different scene is skipped with a warning.
//   PERSISTENCE  -> all waypoints live in ONE ConfigEntry<string> bound via Plugin.ConfigFile.Bind
//                   (same path OutfitPresets.cs uses). Records are joined by ';' and fields by '|':
//                   "name|scene|x|y|z;name|scene|x|y|z;...". Floats use InvariantCulture so locale
//                   decimal commas never corrupt coordinates. The user-entered name is sanitised to
//                   strip the ';' and '|' delimiters before storage; parsing is fully defensive.
//
// No Harmony patch, no reflection, no transpiler -- pure public-API calls + a single config string.
public class SavedTeleports : BaseHack
{
    public override string Name => "(azza) Saved Teleports";

    public override string Description =>
        "Save the local player's current position as a named waypoint, then teleport back to it any " +
        "time. Pick a saved waypoint from the dropdown and Teleport or Delete it. Waypoints persist " +
        "across sessions. Note: teleporting only works within the same scene the waypoint was saved in " +
        "(it cannot load a different world); cross-scene waypoints are skipped with a warning.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    private const string ConfigSection = "SavedTeleports";
    private const char RecordSeparator = ';';
    private const char FieldSeparator = '|';

    // The single persisted blob holding every waypoint.
    private ConfigEntry<string> waypointsConfig;

    // In-memory source of truth, loaded from config in ConstructUI and written back on every change.
    private readonly List<Waypoint> waypoints = new();

    private HacksUIHelper.LIBTrio nameTrio;
    private Dropdown waypointDropdown;
    private Text statusLabel;

    private struct Waypoint
    {
        public string Name;
        public int Scene;
        public Vector3 Position;
    }

    public override void ConstructUI(GameObject root)
    {
        // Bind the single config entry. BepInEx returns the existing entry if already bound, so this
        // is safe if the UI is reconstructed.
        try
        {
            waypointsConfig = Plugin.ConfigFile.Bind(
                ConfigSection,
                "Waypoints",
                string.Empty,
                "Saved teleport waypoints. Records joined by ';', fields by '|': name|scene|x|y|z.");
        }
        catch (Exception e)
        {
            Debug.LogError("[lstwoMODS SavedTeleports] Failed to bind config: " + e.Message);
        }

        LoadFromConfig();

        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateLabel(
            "<b>Saved Teleports</b>\nSave where you're standing as a named waypoint, then teleport " +
            "back any time. Waypoints are saved between sessions.");

        ui.AddSpacer(6);

        // Save-current: name field + Save button.
        nameTrio = ui.CreateLIBTrio(
            "Waypoint Name",
            "lstwo.SavedTeleports.NameInput",
            "e.g. My House",
            SaveCurrent,
            "Save Current Position");

        ui.AddSpacer(6);

        ui.CreateLabel("Saved Waypoints");

        waypointDropdown = ui.CreateDropdown(
            "lstwo.SavedTeleports.WaypointDropdown",
            OnDropdownChanged,
            "- No waypoints saved -");

        ui.AddSpacer(6);

        ui.CreateButton("Teleport", Teleport, "lstwo.SavedTeleports.Teleport", null, 256 * 3 + 32 * 2, 32);

        ui.AddSpacer(6);

        ui.CreateButton("Delete Selected", DeleteSelected, "lstwo.SavedTeleports.Delete", new Color(0.4f, 0.15f, 0.15f), 256 * 3 + 32 * 2, 32);

        ui.AddSpacer(6);

        statusLabel = ui.CreateLabel("");

        ui.AddSpacer(6);

        RebuildDropdown();
        RefreshStatus();
    }

    private void OnDropdownChanged(int index)
    {
        // Selection is read directly from the dropdown at teleport/delete time; nothing to store.
    }

    // --- Save / Teleport / Delete -------------------------------------------------------------

    private void SaveCurrent()
    {
        try
        {
            if (!GameInstance.InstanceExists)
            {
                SetStatus("Game not ready -- load into a world first.");
                return;
            }

            var rawName = nameTrio.Input != null ? nameTrio.Input.Text : null;
            var name = SanitizeName(rawName);
            if (string.IsNullOrEmpty(name))
            {
                SetStatus("Enter a name for the waypoint first.");
                return;
            }

            if (waypoints.Any(w => string.Equals(w.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                SetStatus($"A waypoint named \"{name}\" already exists. Delete it first or use another name.");
                return;
            }

            var controller = GameInstance.Instance.GetFirstLocalPlayerController();
            if (!controller)
            {
                SetStatus("No local player.");
                return;
            }

            var character = controller.GetPlayerCharacter();
            if (!character)
            {
                SetStatus("No player character.");
                return;
            }

            var pos = character.GetPlayerPosition();
            var scene = (int)GameInstance.Instance.GetActiveLoadScene();

            waypoints.Add(new Waypoint { Name = name, Scene = scene, Position = pos });
            SaveToConfig();
            RebuildDropdown();

            // Select the just-added waypoint.
            if (waypointDropdown != null)
            {
                waypointDropdown.value = waypoints.Count - 1;
                waypointDropdown.RefreshShownValue();
            }

            SetStatus($"Saved \"{name}\" at ({pos.x:0.0}, {pos.y:0.0}, {pos.z:0.0}).");
        }
        catch (Exception e)
        {
            Debug.LogError("[lstwoMODS SavedTeleports] SaveCurrent failed: " + e.Message);
            SetStatus("Save failed (see log).");
        }
    }

    private void Teleport()
    {
        try
        {
            if (!GameInstance.InstanceExists)
            {
                SetStatus("Game not ready.");
                return;
            }

            if (waypoints.Count == 0 || waypointDropdown == null)
            {
                SetStatus("No waypoint selected. Save one first.");
                return;
            }

            var index = waypointDropdown.value;
            if (index < 0 || index >= waypoints.Count)
            {
                SetStatus("Invalid selection.");
                return;
            }

            var wp = waypoints[index];

            var currentScene = (int)GameInstance.Instance.GetActiveLoadScene();
            if (wp.Scene != currentScene)
            {
                SetStatus($"\"{wp.Name}\" was saved in a different scene ({SceneName(wp.Scene)}). " +
                          $"You're in {SceneName(currentScene)} -- teleport can't change scene. Skipped.");
                return;
            }

            var controller = GameInstance.Instance.GetFirstLocalPlayerController();
            if (!controller)
            {
                SetStatus("No local player.");
                return;
            }

            var character = controller.GetPlayerCharacter();
            if (!character)
            {
                SetStatus("No player character.");
                return;
            }

            // Force-exit any vehicle / seat / telephone box first so the warp does not get cancelled.
            var interactor = controller.GetPlayerControllerInteractor();
            if (interactor != null)
            {
                interactor.ForceRequestExit();
            }

            character.SetPlayerPosition(ResolveLanding(wp.Position));

            SetStatus($"Teleported to \"{wp.Name}\".");
        }
        catch (Exception e)
        {
            Debug.LogError("[lstwoMODS SavedTeleports] Teleport failed: " + e.Message);
            SetStatus("Teleport failed (see log).");
        }
    }

    private void DeleteSelected()
    {
        try
        {
            if (waypoints.Count == 0 || waypointDropdown == null)
            {
                SetStatus("No waypoint to delete.");
                return;
            }

            var index = waypointDropdown.value;
            if (index < 0 || index >= waypoints.Count)
            {
                SetStatus("Invalid selection.");
                return;
            }

            var removed = waypoints[index].Name;
            waypoints.RemoveAt(index);
            SaveToConfig();
            RebuildDropdown();

            SetStatus($"Deleted \"{removed}\".");
        }
        catch (Exception e)
        {
            Debug.LogError("[lstwoMODS SavedTeleports] DeleteSelected failed: " + e.Message);
            SetStatus("Delete failed (see log).");
        }
    }

    // --- Dropdown / status --------------------------------------------------------------------

    private void RebuildDropdown()
    {
        if (waypointDropdown == null)
        {
            return;
        }

        waypointDropdown.ClearOptions();

        if (waypoints.Count == 0)
        {
            waypointDropdown.options.Add(new Dropdown.OptionData("- No waypoints saved -"));
        }
        else
        {
            foreach (var wp in waypoints)
            {
                waypointDropdown.options.Add(new Dropdown.OptionData($"{wp.Name}  [{SceneName(wp.Scene)}]"));
            }
        }

        waypointDropdown.value = 0;
        waypointDropdown.RefreshShownValue();
    }

    private void RefreshStatus()
    {
        if (statusLabel == null)
        {
            return;
        }

        statusLabel.text = waypoints.Count == 0
            ? "No waypoints saved yet."
            : $"{waypoints.Count} waypoint(s) saved.";
    }

    private void SetStatus(string text)
    {
        if (statusLabel != null)
        {
            statusLabel.text = text;
        }
    }

    // --- Config (de)serialisation -------------------------------------------------------------

    // Strip the delimiters out of a user-entered name and trim it so it can never corrupt the blob.
    private static string SanitizeName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        return raw.Replace(RecordSeparator, ' ').Replace(FieldSeparator, ' ').Trim();
    }

    private void SaveToConfig()
    {
        if (waypointsConfig == null)
        {
            return;
        }

        try
        {
            var sb = new StringBuilder();
            for (var i = 0; i < waypoints.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(RecordSeparator);
                }

                var wp = waypoints[i];
                sb.Append(wp.Name).Append(FieldSeparator)
                  .Append(wp.Scene.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
                  .Append(wp.Position.x.ToString("R", CultureInfo.InvariantCulture)).Append(FieldSeparator)
                  .Append(wp.Position.y.ToString("R", CultureInfo.InvariantCulture)).Append(FieldSeparator)
                  .Append(wp.Position.z.ToString("R", CultureInfo.InvariantCulture));
            }

            waypointsConfig.Value = sb.ToString();
        }
        catch (Exception e)
        {
            Debug.LogError("[lstwoMODS SavedTeleports] SaveToConfig failed: " + e.Message);
        }
    }

    private void LoadFromConfig()
    {
        waypoints.Clear();

        if (waypointsConfig == null)
        {
            return;
        }

        var stored = waypointsConfig.Value;
        if (string.IsNullOrEmpty(stored))
        {
            return;
        }

        try
        {
            var records = stored.Split(RecordSeparator);
            foreach (var record in records)
            {
                if (string.IsNullOrWhiteSpace(record))
                {
                    continue;
                }

                var fields = record.Split(FieldSeparator);
                if (fields.Length != 5)
                {
                    continue; // malformed -> skip defensively
                }

                var name = fields[0].Trim();
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                if (!int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var scene)
                    || !float.TryParse(fields[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                    || !float.TryParse(fields[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
                    || !float.TryParse(fields[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var z))
                {
                    continue; // unparseable -> skip
                }

                waypoints.Add(new Waypoint { Name = name, Scene = scene, Position = new Vector3(x, y, z) });
            }
        }
        catch (Exception e)
        {
            Debug.LogError("[lstwoMODS SavedTeleports] LoadFromConfig failed: " + e.Message);
        }
    }

    // --- Helpers ------------------------------------------------------------------------------

    // Maps the LoadScene int to a friendly label. Space=10 only exists in live 1.0.0.3, so it's
    // compared as a raw int (not the 0.9.6.5 enum which lacks it).
    private static string SceneName(int scene)
    {
        switch (scene)
        {
            case 0: return "Main Menu";
            case 1: return "Wobbly Island";
            case 10: return "Space";
            case 100: return "Arcade Lobby";
            default: return "Scene " + scene;
        }
    }

    /// <summary>
    /// Saved positions can sit slightly inside geometry (or the surface may have shifted), so cast a
    /// ray straight DOWN from high above the waypoint's X/Z and drop the player onto the highest solid
    /// surface there (slightly above it). Falls back to the raw saved position (nudged up) if nothing
    /// is hit. Copied verbatim from SpaceTeleporter.cs.
    /// </summary>
    private static Vector3 ResolveLanding(Vector3 markerPos)
    {
        const float castStartHeight = 300f;
        const float castDistance = 1000f;
        const float upOffset = 1.5f;

        var origin = new Vector3(markerPos.x, markerPos.y + castStartHeight, markerPos.z);
        if (Physics.Raycast(origin, Vector3.down, out var hit, castDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            return hit.point + Vector3.up * upOffset;
        }

        return markerPos + Vector3.up * upOffset;
    }

    public override void RefreshUI()
    {
        RefreshStatus();
    }

    public override void Update()
    {
    }
}

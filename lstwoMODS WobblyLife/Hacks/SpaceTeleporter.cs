using System.Collections.Generic;
using System.Linq;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

public class SpaceTeleporter : BaseHack
{
    public override string Name => "(azza) Space Teleporter";

    public override string Description =>
        "Teleport the local player to named space locations (Space Port, Space Mall, Mining Facility, etc.). " +
        "Locations are discovered dynamically from the loaded scene. You must already be in Space for destinations to appear.";

    public override HacksTab HacksTab => Plugin.ExtraHacksTab;

    private Dropdown locationDropdown;
    private Text statusLabel;

    // Cached, ordered list of discovered teleport destinations.
    private readonly List<DeveloperTeleportHandle> destinations = new();

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateLabel("Destination");

        locationDropdown = ui.CreateDropdown(
            "lstwo.SpaceTeleporter.LocationDropdown",
            OnDropdownChanged,
            "- No locations found -");

        ui.AddSpacer(6);

        ui.CreateButton("Teleport", Teleport, "lstwo.SpaceTeleporter.Teleport", null, 256 * 3 + 32 * 2, 32);

        ui.AddSpacer(6);

        ui.CreateButton("Refresh Locations", () =>
        {
            RebuildDestinations();
            SetStatus(destinations.Count > 0
                ? $"Found {destinations.Count} location(s)."
                : "No space locations found. Make sure you are in Space.");
        }, "lstwo.SpaceTeleporter.Refresh", null, 256 * 3 + 32 * 2, 32);

        ui.AddSpacer(6);

        statusLabel = ui.CreateLabel("");

        ui.AddSpacer(6);

        // Populate immediately on open.
        RebuildDestinations();
    }

    private void OnDropdownChanged(int index)
    {
        // Selection is read directly from the dropdown at teleport time; nothing to store here.
    }

    /// <summary>
    /// Scans the loaded scene(s) for DeveloperTeleportHandle markers, sorts them by their
    /// configured order, and rebuilds the dropdown. No hardcoded coordinates are used.
    /// </summary>
    private void RebuildDestinations()
    {
        destinations.Clear();

        var found = Object.FindObjectsOfType<DeveloperTeleportHandle>();
        if (found != null && found.Length > 0)
        {
            destinations.AddRange(found
                .Where(h => h != null)
                .OrderBy(h => h.GetOrder())
                .ThenBy(h => h.GetTitle()));
        }

        if (locationDropdown == null) return;

        locationDropdown.ClearOptions();

        if (destinations.Count == 0)
        {
            locationDropdown.options.Add(new Dropdown.OptionData("- No locations found -"));
        }
        else
        {
            foreach (var handle in destinations)
            {
                var title = handle.GetTitle();
                if (string.IsNullOrEmpty(title))
                {
                    title = handle.gameObject != null ? handle.gameObject.name : "Unknown";
                }
                locationDropdown.options.Add(new Dropdown.OptionData(title));
            }
        }

        locationDropdown.value = 0;
        locationDropdown.RefreshShownValue();
    }

    private void Teleport()
    {
        if (!GameInstance.InstanceExists)
        {
            SetStatus("Game not ready.");
            return;
        }

        if (destinations.Count == 0 || locationDropdown == null)
        {
            SetStatus("No location selected. Try 'Refresh Locations' while in Space.");
            return;
        }

        var index = locationDropdown.value;
        if (index < 0 || index >= destinations.Count)
        {
            SetStatus("Invalid selection.");
            return;
        }

        var handle = destinations[index];
        if (handle == null || handle.transform == null)
        {
            SetStatus("Selected location is no longer valid. Refresh and try again.");
            return;
        }

        var controller = GameInstance.Instance.GetFirstLocalPlayerController();
        if (controller == null)
        {
            SetStatus("No local player.");
            return;
        }

        var character = controller.GetPlayerCharacter();
        if (character == null)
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

        character.SetPlayerPosition(ResolveLanding(handle.transform.position));

        SetStatus($"Teleported to \"{handle.GetTitle()}\".");
    }

    /// <summary>
    /// The DeveloperTeleportHandle markers are dev tools and are often placed below the surface /
    /// inside geometry, so teleporting exactly onto them spawns the player under the map or under
    /// water. Cast a ray straight DOWN from high above the marker's X/Z and drop the player onto
    /// the highest solid surface there (slightly above it), which lands them on the ground/floor
    /// instead of embedded. Falls back to the raw marker position (nudged up) if nothing is hit.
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

    private void SetStatus(string text)
    {
        if (statusLabel != null)
        {
            statusLabel.text = text;
        }
    }

    public override void RefreshUI()
    {
        // Re-scan whenever the tab/menu refreshes so newly loaded space areas appear automatically.
        RebuildDestinations();
    }

    public override void Update()
    {
    }
}
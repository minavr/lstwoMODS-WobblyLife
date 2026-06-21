using System.Reflection;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;

namespace lstwoMODS_WobblyLife.Hacks;

public class TeleportToWaypoint : BaseHack
{
    public override string Name => "(azza) Teleport to Waypoint";
    public override string Description => "Teleport yourself to the map waypoint marker, landing on the highest solid surface there.";
    public override HacksTab HacksTab => Plugin.ExtraHacksTab;

    // Cached reflection handles for PlayerControllerWaypoint's private MinimapIcon fields.
    // The waypoint's world position is stored on the MinimapIcon's transform.
    private static FieldInfo _localIconField;
    private static FieldInfo _otherIconField;

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        var forceExitToggle = ui.CreateToggle(
            "lstwo.TeleportToWaypoint.ForceExit",
            "Force Exit (Vehicles, Telephone Boxes, etc.) before teleporting",
            null,
            true);

        ui.AddSpacer(6);

        ui.CreateButton(
            "Teleport to Waypoint",
            () => Teleport(forceExitToggle.isOn),
            "lstwo.TeleportToWaypoint.Teleport",
            new Color(0f, 0.35f, 0f));

        ui.AddSpacer(6);
    }

    public override void Update()
    {
    }

    public override void RefreshUI()
    {
    }

    private void Teleport(bool forceExit)
    {
        if (!GameInstance.InstanceExists)
        {
            Debug.LogWarning("[lstwoMODS TeleportToWaypoint] GameInstance not available.");
            return;
        }

        var controller = GameInstance.Instance.GetFirstLocalPlayerController();
        if (!controller)
        {
            Debug.LogWarning("[lstwoMODS TeleportToWaypoint] No local player controller found.");
            return;
        }

        var waypoint = controller.GetPlayerControllerWaypoint();
        if (!waypoint)
        {
            Debug.LogWarning("[lstwoMODS TeleportToWaypoint] No PlayerControllerWaypoint on local controller.");
            return;
        }

        // IsWaypointCreated() is the public guard; it returns true only when a local waypoint icon exists.
        if (!waypoint.IsWaypointCreated())
        {
            Debug.LogWarning("[lstwoMODS TeleportToWaypoint] No waypoint set. Open the map (M) and click to place a waypoint first.");
            return;
        }

        if (!TryGetWaypointWorldPosition(waypoint, out var waypointPos))
        {
            Debug.LogWarning("[lstwoMODS TeleportToWaypoint] Could not read the waypoint's world position.");
            return;
        }

        // Resolve the highest solid surface at the waypoint XZ by raycasting straight down from high above.
        var targetPos = ResolveLandingPosition(waypointPos);

        var character = controller.GetPlayerCharacter();
        if (!character)
        {
            Debug.LogWarning("[lstwoMODS TeleportToWaypoint] No PlayerCharacter on local controller.");
            return;
        }

        if (forceExit)
        {
            var interactor = controller.GetPlayerControllerInteractor();
            if (interactor)
            {
                interactor.ForceRequestExit();
            }
        }

        character.SetPlayerPosition(targetPos);
        Debug.Log("[lstwoMODS TeleportToWaypoint] Teleported to waypoint at " + targetPos + ".");
    }

    /// <summary>
    /// Reads the active map waypoint's world position. The position lives on the private
    /// MinimapIcon field(s) of PlayerControllerWaypoint (icon.transform.position). Prefer the
    /// local waypoint icon; fall back to the "other" icon if needed.
    /// </summary>
    private static bool TryGetWaypointWorldPosition(PlayerControllerWaypoint waypoint, out Vector3 position)
    {
        position = Vector3.zero;

        var type = typeof(PlayerControllerWaypoint);
        _localIconField ??= type.GetField("waypointIconLocal", Plugin.Flags);
        _otherIconField ??= type.GetField("waypointIconOther", Plugin.Flags);

        var icon = (_localIconField?.GetValue(waypoint) as MinimapIcon)
                   ?? (_otherIconField?.GetValue(waypoint) as MinimapIcon);

        if (!icon)
        {
            return false;
        }

        position = icon.transform.position;
        return true;
    }

    /// <summary>
    /// Finds the highest solid surface at the given XZ by casting a ray straight down from
    /// far above, then returns a point slightly above that surface. Falls back to the raw
    /// waypoint position (nudged up) if nothing is hit.
    /// </summary>
    private static Vector3 ResolveLandingPosition(Vector3 waypointPos)
    {
        const float castStartHeight = 5000f;
        const float castDistance = 20000f;
        const float landingOffset = 2f;

        var origin = new Vector3(waypointPos.x, waypointPos.y + castStartHeight, waypointPos.z);

        // Cast against everything, taking only colliders (not triggers) so we land on solid ground,
        // building rooftops, mountain peaks, or the seabed beneath water.
        if (Physics.Raycast(origin, Vector3.down, out var hit, castDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            return hit.point + Vector3.up * landingOffset;
        }

        Debug.LogWarning("[lstwoMODS TeleportToWaypoint] No solid surface found below the waypoint; using waypoint position directly.");
        return waypointPos + Vector3.up * landingOffset;
    }
}
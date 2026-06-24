using System;
using System.Reflection;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_WobblyLife.UI.TabMenus;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

public class NoNPCVehicles : BaseHack
{
    public override string Name => "(azza) No NPC Vehicles";

    public override string Description =>
        "Control NPC traffic: stop new ambient vehicles from spawning, remove every NPC vehicle " +
        "currently in the world, or spawn a single NPC vehicle on the nearest road node ahead of you. " +
        "Traffic is server-authoritative, so use this while hosting / in solo play.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    // When true, we keep telling the TrafficManager not to spawn traffic (re-asserted every frame in
    // Update() because the singleton / its bTrafficEnabled flag is reset on world / scene reload).
    private bool blockSpawning;

    private Toggle blockToggle;
    private Text statusLabel;

    // How far ahead of the player to look for a road node when spawning a vehicle.
    private const float SpawnAheadDistance = 10f;

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Spawning</b>");

        blockToggle = ui.CreateToggle(
            "lstwo.NoNPCVehicles.BlockSpawning",
            "Stop NPC Vehicles From Spawning",
            OnBlockToggleChanged,
            false);

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Actions</b>");

        ui.CreateButton("Remove All NPC Vehicles", RemoveAllNpcVehicles,
            "lstwo.NoNPCVehicles.RemoveAll", null, 256 * 2 + 32, 32);

        ui.AddSpacer(6);

        ui.CreateButton("Spawn NPC Vehicle In Front", SpawnVehicleInFront,
            "lstwo.NoNPCVehicles.SpawnInFront", null, 256 * 2 + 32, 32);

        ui.AddSpacer(6);

        statusLabel = ui.CreateLabel("");

        ui.AddSpacer(6);

        SetStatus("Ready.");
    }

    private void OnBlockToggleChanged(bool isOn)
    {
        blockSpawning = isOn;

        // Apply the desired state immediately; Update() will keep re-asserting it while blocking is on.
        if (TrafficManager.InstanceExists)
        {
            try
            {
                // Toggle ON  => block spawning => traffic disabled (pass false).
                // Toggle OFF => allow spawning => traffic enabled  (pass true).
                TrafficManager.Instance.SetTrafficEnabled(!isOn);
            }
            catch (Exception e)
            {
                SetStatus("Failed to set traffic state: " + e.Message);
                return;
            }
        }

        SetStatus(isOn
            ? "NPC vehicle spawning is now BLOCKED."
            : "NPC vehicle spawning is now ALLOWED.");
    }

    /// <summary>
    /// Despawns every NPC traffic vehicle currently in the world. Iterating PlayerVehicleRoadAI (the
    /// AI component only carried by ambient traffic cars) guarantees we never touch a player-driven
    /// vehicle. Each car is removed cleanly via PlayerVehicle.DestroyGameObject().
    /// </summary>
    private void RemoveAllNpcVehicles()
    {
        var ais = UnityEngine.Object.FindObjectsOfType<PlayerVehicleRoadAI>();
        if (ais == null || ais.Length == 0)
        {
            SetStatus("No NPC vehicles found.");
            return;
        }

        var removed = 0;
        foreach (var ai in ais)
        {
            if (ai == null) continue;

            try
            {
                var pv = ai.GetPlayerVehicle();
                if (pv == null) continue;

                // Clean despawn (no debris) — matches the "Remove All" intent.
                pv.DestroyGameObject();
                removed++;
            }
            catch
            {
                // Fall back to exploding the destructable (same pattern as RoadVehicleModifier).
                try
                {
                    var pv = ai.GetPlayerVehicle();
                    var destructable = pv != null ? pv.GetComponentInChildren<PlayerVehicleDestructable>() : null;
                    if (destructable != null)
                    {
                        destructable.ServerDamage(short.MaxValue);
                        removed++;
                    }
                }
                catch
                {
                    // Ignore this entry and keep going.
                }
            }
        }

        SetStatus($"Removed {removed} NPC vehicle(s).");
    }

    /// <summary>
    /// Spawns a single NPC vehicle on the nearest road node ahead of the local player. Uses the public
    /// TrafficManager.GetClosestNode plus the private SpawnAIVehicle / genericVehiclesData members via
    /// reflection (Plugin.Flags). All reflection is wrapped in try/catch so nothing escapes into the
    /// game loop.
    /// </summary>
    private void SpawnVehicleInFront()
    {
        if (!TrafficManager.InstanceExists)
        {
            SetStatus("Traffic system not ready (TrafficManager missing).");
            return;
        }

        if (!GameInstance.InstanceExists)
        {
            SetStatus("Game not ready.");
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

        try
        {
            var traffic = TrafficManager.Instance;

            var aheadPos = character.GetPlayerPosition() + character.GetPlayerForward() * SpawnAheadDistance;

            // Find a baked road node near the point ahead of the player.
            var node = traffic.GetClosestNode(aheadPos);
            if (node == null)
            {
                SetStatus("No road node found ahead. Stand near a road and try again.");
                return;
            }

            // Resolve the generic vehicles data (private serialized field) so we can pick a prefab.
            var dataField = typeof(TrafficManager).GetField("genericVehiclesData", Plugin.Flags);
            var genericVehiclesData = dataField != null
                ? dataField.GetValue(traffic) as VehiclesScriptableObject
                : null;
            if (genericVehiclesData == null)
            {
                SetStatus("Could not resolve vehicle data (genericVehiclesData).");
                return;
            }

            // Prefer the node's own spawnable-prefab selection; fall back to a random prefab.
            AssetReference prefab = null;
            try
            {
                prefab = node.GetSpawnableVehiclePrefab(genericVehiclesData);
            }
            catch
            {
                prefab = null;
            }

            if (prefab == null)
            {
                prefab = genericVehiclesData.GetRandom();
            }

            if (prefab == null)
            {
                SetStatus("Could not resolve a vehicle prefab to spawn.");
                return;
            }

            // Invoke the private SpawnAIVehicle(AssetReference, RoadNodeBase).
            var spawnMethod = typeof(TrafficManager).GetMethod("SpawnAIVehicle", Plugin.Flags);
            if (spawnMethod == null)
            {
                SetStatus("Spawn method not available (SpawnAIVehicle missing).");
                return;
            }

            spawnMethod.Invoke(traffic, new object[] { prefab, node });

            SetStatus("Spawned an NPC vehicle on the road ahead.");
        }
        catch (Exception e)
        {
            SetStatus("Spawn failed: " + e.Message);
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
        // Keep the toggle visually in sync with the user's intent (the source of truth for blocking).
        if (blockToggle != null)
        {
            blockToggle.isOn = blockSpawning;
        }
    }

    public override void Update()
    {
        // Re-assert the "no spawning" state every frame while blocking is enabled. The TrafficManager
        // singleton and its bTrafficEnabled flag can be re-created / reset on world or scene reload,
        // so a one-shot SetTrafficEnabled(false) would otherwise be silently undone. Cheap and robust.
        if (!blockSpawning) return;

        if (TrafficManager.InstanceExists)
        {
            try
            {
                TrafficManager.Instance.SetTrafficEnabled(false);
            }
            catch
            {
                // Never throw into the per-frame hack loop.
            }
        }
    }
}

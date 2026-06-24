using System;
using System.Linq;
using HawkNetworking;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

public class TreasureHunter : BaseHack
{
    public override string Name => "(azza) Treasure Hunter";

    public override string Description =>
        "Treasure-job helpers: teleport buried treasure to you (client-side visual), teleport to the nearest " +
        "treasure, dig the nearest treasure from anywhere with no metal detector, spawn random artifact treasures, " +
        "or spawn a usable Metal Detector. Treasures only exist while a treasure-hunt job is active / placed in the " +
        "loaded scene.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    private Text statusLabel;

    // Flat catalog leaf names (the game catalog uses flat names; SpawnNetworkPrefab takes the address directly).
    private static readonly string[] ArtifactNames =
    {
        "Artifact_Treasure_Ancient_Crown",
        "Artifact_Treasure_Ancient_Scroll",
        "Artifact_Treasure_Goblet",
        "Artifact_Treasure_UraniumGems"
    };

    private const string MetalDetectorAddress = "MetalDetector";

    private readonly System.Random rng = new();

    private const int WideButton = 256 * 3 + 32 * 2;

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateButton("Teleport Nearest Treasure To Me", TeleportTreasureToMe,
            "lstwo.TreasureHunter.TreasureToMe", null, WideButton, 32);

        ui.AddSpacer(6);

        ui.CreateButton("Teleport To Nearest Treasure", TeleportToTreasure,
            "lstwo.TreasureHunter.ToTreasure", null, WideButton, 32);

        ui.AddSpacer(6);

        ui.CreateButton("Dig Nearest Treasure (no detector)", DigNearestTreasure,
            "lstwo.TreasureHunter.Dig", null, WideButton, 32);

        ui.AddSpacer(6);

        ui.CreateButton("Spawn Random Artifact Treasure", SpawnRandomArtifact,
            "lstwo.TreasureHunter.SpawnArtifact", null, WideButton, 32);

        ui.AddSpacer(6);

        ui.CreateButton("Spawn Metal Detector", SpawnMetalDetector,
            "lstwo.TreasureHunter.SpawnDetector", null, WideButton, 32);

        ui.AddSpacer(6);

        statusLabel = ui.CreateLabel("");

        ui.AddSpacer(6);
    }

    // ---- Actions ---------------------------------------------------------

    private void TeleportTreasureToMe()
    {
        try
        {
            if (!TryGetCharacter(out var controller, out var character)) return;

            var spot = FindNearestTreasure(character.GetPlayerPosition(), out var dist);
            if (spot == null)
            {
                SetStatus("No treasure found (start a treasure job).");
                return;
            }

            ForceExit(controller);

            // There is no public position setter on TreasureSpot. TreasureSpot is a HawkNetworkBehaviour
            // (Component), so its transform is writable — but this is a CLIENT-SIDE visual move only and
            // may not replicate to the server's buried-treasure logic or to other players.
            if (spot.transform != null)
            {
                spot.transform.position = character.GetPlayerPosition() + character.GetPlayerForward();
                SetStatus($"Moved nearest treasure to you (was {dist:0.#}m away). Note: client-side visual only.");
            }
            else
            {
                SetStatus("Treasure has no transform; cannot move it.");
            }
        }
        catch (Exception e)
        {
            SetStatus("Error moving treasure: " + e.Message);
        }
    }

    private void TeleportToTreasure()
    {
        try
        {
            if (!TryGetCharacter(out var controller, out var character)) return;

            var spot = FindNearestTreasure(character.GetPlayerPosition(), out var dist);
            if (spot == null || spot.transform == null)
            {
                SetStatus("No treasure found (start a treasure job).");
                return;
            }

            ForceExit(controller);
            character.SetPlayerPosition(ResolveLanding(spot.transform.position));
            SetStatus($"Teleported to nearest treasure ({dist:0.#}m away).");
        }
        catch (Exception e)
        {
            SetStatus("Error teleporting to treasure: " + e.Message);
        }
    }

    private void DigNearestTreasure()
    {
        try
        {
            if (!TryGetCharacter(out var controller, out var character)) return;

            var spot = FindNearestTreasure(character.GetPlayerPosition(), out var dist);
            if (spot == null)
            {
                SetStatus("No treasure found (start a treasure job).");
                return;
            }

            if (spot.HasBeenDug())
            {
                SetStatus("Nearest treasure has already been dug.");
                return;
            }

            // Direct dig: fires the same server RPC path the metal detector triggers, so it works from
            // any distance with no detector held.
            spot.Dig(controller);
            SetStatus($"Dug nearest treasure ({dist:0.#}m away).");
        }
        catch (Exception e)
        {
            SetStatus("Error digging treasure: " + e.Message);
        }
    }

    private void SpawnRandomArtifact()
    {
        try
        {
            if (!TryGetCharacter(out _, out var character)) return;

            var name = ArtifactNames[rng.Next(ArtifactNames.Length)];
            var pos = character.GetPlayerPosition() + character.GetPlayerForward();

            NetworkPrefab.SpawnNetworkPrefab(name, _ => { }, pos, bSendTransform: true);
            SetStatus($"Spawned artifact: {name}.");
        }
        catch (Exception e)
        {
            SetStatus("Error spawning artifact: " + e.Message);
        }
    }

    private void SpawnMetalDetector()
    {
        try
        {
            if (!TryGetCharacter(out _, out var character)) return;

            var pos = character.GetPlayerPosition() + character.GetPlayerForward();

            NetworkPrefab.SpawnNetworkPrefab(MetalDetectorAddress, _ => { }, pos, bSendTransform: true);
            SetStatus("Spawned a Metal Detector (grab it in-world).");
        }
        catch (Exception e)
        {
            SetStatus("Error spawning metal detector: " + e.Message);
        }
    }

    // ---- Helpers ---------------------------------------------------------

    private bool TryGetCharacter(out PlayerController controller, out PlayerCharacter character)
    {
        controller = null;
        character = null;

        if (!GameInstance.InstanceExists)
        {
            SetStatus("Game not ready.");
            return false;
        }

        controller = GameInstance.Instance.GetFirstLocalPlayerController();
        if (controller == null)
        {
            SetStatus("No local player.");
            return false;
        }

        character = controller.GetPlayerCharacter();
        if (character == null)
        {
            SetStatus("No player character.");
            return false;
        }

        return true;
    }

    private static void ForceExit(PlayerController controller)
    {
        var interactor = controller.GetPlayerControllerInteractor();
        if (interactor != null)
        {
            interactor.ForceRequestExit();
        }
    }

    /// <summary>
    /// Finds the nearest treasure spot to <paramref name="playerPos"/>. Prefers the singleton's
    /// GetNearestTreasureSpot; falls back to scanning all TreasureSpot components in the scene
    /// (skipping already-dug ones) for resilience. Returns null when no treasure exists.
    /// </summary>
    private static TreasureSpot FindNearestTreasure(Vector3 playerPos, out float distance)
    {
        distance = 0f;

        try
        {
            if (TreasureSpotManager.InstanceExists)
            {
                var nearest = TreasureSpotManager.Instance.GetNearestTreasureSpot(playerPos, out var dist);
                if (nearest != null)
                {
                    distance = dist;
                    return nearest;
                }
            }
        }
        catch
        {
            // Fall through to the scene scan.
        }

        var all = UnityEngine.Object.FindObjectsOfType<TreasureSpot>();
        if (all == null || all.Length == 0)
        {
            return null;
        }

        TreasureSpot best = null;
        var bestDist = float.MaxValue;

        foreach (var t in all)
        {
            if (t == null || t.transform == null) continue;
            if (t.HasBeenDug()) continue;

            var d = Vector3.Distance(playerPos, t.transform.position);
            if (d < bestDist)
            {
                bestDist = d;
                best = t;
            }
        }

        if (best != null)
        {
            distance = bestDist;
        }

        return best;
    }

    /// <summary>
    /// Treasure spots can sit below the surface, so teleporting exactly onto one would embed the
    /// player underground. Cast a ray straight DOWN from high above the target's X/Z and drop the
    /// player onto the highest solid surface there (slightly above it). Falls back to the raw
    /// position (nudged up) if nothing is hit. Copied from SpaceTeleporter.cs.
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
    }

    public override void Update()
    {
    }
}

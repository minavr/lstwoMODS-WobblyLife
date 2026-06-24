using System;
using System.Reflection;
using HarmonyLib;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

/// <summary>
/// AzzaMods parity: "Astronaut Training".
///
/// IMPORTANT: the astronaut content does NOT exist in the WobblyLife.GameLibs 0.9.6.5 reference
/// assembly this project compiles against, but it DOES exist in the live 1.0.0.3 game build (verified
/// by decompiling the live Game.dll: type "SpaceCenterAstronautTrainingLicenseShop"). So this mod can
/// only reach it via REFLECTION (writing the type name directly would not compile against 0.9.6.5).
///
/// In 1.0.0.3 the old AzzaMods flow (training card + written exam) was replaced by a single paid
/// "Astronaut Training License" shop: SpaceCenterAstronautTrainingLicenseShop.Purchase() deducts money
/// and, after a short delay, applies a set of mission variables (the private field
/// `MissionCommonVarSetter[] purchasedVariables`) which is what actually grants the licence. We bypass
/// the cost by applying those variables directly (free licence), and offer a teleport to the shop.
/// There is no separate "training card" item or answerable exam in this build, so those sub-features
/// are not applicable here.
/// </summary>
public class AstronautTraining : BaseHack
{
    public override string Name => "(azza) Astronaut Training";

    public override string Description =>
        "Get the Astronaut Training Licence for free (applies the licence's mission variables without " +
        "paying), and teleport to the Astronaut Licence shop. (In 1.0.0.3 the licence is a paid shop, " +
        "not a card + written exam, so only these two actions apply.)";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    // Resolved lazily at runtime — the type isn't in the compile-time reference assembly.
    private const string ShopTypeName = "SpaceCenterAstronautTrainingLicenseShop";

    private Text statusLabel;

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Astronaut Training (Space Update, build 1.0.0.3)</b>");

        ui.AddSpacer(6);

        ui.CreateButton("Get Astronaut Licence (Free)", GiveLicence,
            "lstwo.AstronautTraining.GiveLicence", null, 256 * 3 + 32 * 2, 32);

        ui.AddSpacer(6);

        ui.CreateButton("Teleport to Astronaut Licence Shop", TeleportToShop,
            "lstwo.AstronautTraining.Teleport", null, 256 * 3 + 32 * 2, 32);

        ui.AddSpacer(6);

        statusLabel = ui.CreateLabel("");

        ui.AddSpacer(6);
    }

    /// <summary>
    /// Resolves the (runtime-only) shop type and returns all loaded instances, or null if the type or
    /// no instances are present (e.g. the relevant scene isn't loaded).
    /// </summary>
    private static UnityEngine.Object[] FindShops()
    {
        var shopType = AccessTools.TypeByName(ShopTypeName);
        if (shopType == null)
        {
            return null;
        }

        return UnityEngine.Object.FindObjectsOfType(shopType);
    }

    private void GiveLicence()
    {
        try
        {
            var shops = FindShops();
            if (shops == null || shops.Length == 0)
            {
                SetStatus("Astronaut licence shop not found. Be on the island (Space Center) and try again.");
                return;
            }

            var applied = 0;

            foreach (var shop in shops)
            {
                if (shop == null) continue;

                var field = shop.GetType().GetField("purchasedVariables", Plugin.Flags);
                if (field == null) continue;

                if (field.GetValue(shop) is not Array varSetters) continue;

                foreach (var setter in varSetters)
                {
                    if (setter == null) continue;

                    // MissionCommonVarSetter.Apply(bool bSave = true) — grants the licence's mission vars.
                    var apply = setter.GetType().GetMethod("Apply", Plugin.Flags);
                    if (apply == null) continue;

                    var args = apply.GetParameters().Length == 0
                        ? Array.Empty<object>()
                        : new object[] { true };

                    apply.Invoke(setter, args);
                    applied++;
                }
            }

            SetStatus(applied > 0
                ? $"Astronaut licence granted (applied {applied} mission variable(s), no money charged)."
                : "Found the shop but couldn't apply the licence variables on this build.");
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            SetStatus("Failed to grant the astronaut licence (see log).");
        }
    }

    private void TeleportToShop()
    {
        try
        {
            if (!GameInstance.InstanceExists)
            {
                SetStatus("Game not ready.");
                return;
            }

            var shops = FindShops();
            if (shops == null || shops.Length == 0)
            {
                SetStatus("Astronaut licence shop not found. Be on the island and try again.");
                return;
            }

            // The shop is a HawkNetworkBehaviour (a Component) — use its transform as the destination.
            if (shops[0] is not Component shopComponent || shopComponent.transform == null)
            {
                SetStatus("Shop has no usable position.");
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

            var interactor = controller.GetPlayerControllerInteractor();
            interactor?.ForceRequestExit();

            character.SetPlayerPosition(ResolveLanding(shopComponent.transform.position));
            SetStatus("Teleported to the astronaut licence shop.");
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            SetStatus("Teleport failed (see log).");
        }
    }

    /// <summary>
    /// Drop the player onto the highest solid surface under the target X/Z so they don't land embedded
    /// in geometry. Mirrors SpaceTeleporter.cs.
    /// </summary>
    private static Vector3 ResolveLanding(Vector3 target)
    {
        const float castStartHeight = 300f;
        const float castDistance = 1000f;
        const float upOffset = 1.5f;

        var origin = new Vector3(target.x, target.y + castStartHeight, target.z);
        if (Physics.Raycast(origin, Vector3.down, out var hit, castDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            return hit.point + Vector3.up * upOffset;
        }

        return target + Vector3.up * upOffset;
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

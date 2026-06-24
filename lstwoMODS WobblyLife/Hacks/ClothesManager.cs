using IngameDebugConsole;
using lstwoMODS_WobblyLife.UI.TabMenus;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using lstwoMODS_Core;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_Core.Hacks;

namespace lstwoMODS_WobblyLife.Hacks;

public class ClothesManager : BaseHack
{
    public override string Name => "Clothing Manager";

    public override string Description => "Unlock or Lock all Clothes!";

    public override HacksTab HacksTab => Plugin.SaveHacksTab;

    private List<ClothingAssetReference> allClothing;
    private HacksUIHelper.LDBTrio unlockClotheLDB;
    private HacksUIHelper.LDBTrio lockClotheLDB;

    public void UnlockAllClothes()
    {
        var playerController = GameInstance.Instance.GetFirstLocalPlayerController();

        if (!playerController)
        {
            return;
        }

        var Player = new PlayerRef();
        Player.SetPlayerController(playerController);

        foreach (var clothing in allClothing)
        {
            Player.ControllerUnlocker.UnlockClothing(Plugin.Instance, clothing);
        }
    }

    public void LockAllClothes()
    {
        var playerController = GameInstance.Instance.GetFirstLocalPlayerController();

        if (!playerController)
        {
            return;
        }

        var Player = new PlayerRef();
        Player.SetPlayerController(playerController);

        foreach (var clothing in allClothing)
        {
            Player.ControllerUnlocker.LockClothing(clothing);
        }
    }

    public void TeleportToNearestWardrobe()
    {
        var playerController = GameInstance.Instance.GetFirstLocalPlayerController();

        if (!playerController)
        {
            return;
        }

        var Player = new PlayerRef();
        Player.SetPlayerController(playerController);

        var wardrobes = UnityEngine.Object.FindObjectsOfType<Wardrobe>();

        if (wardrobes == null || wardrobes.Length == 0)
        {
            Debug.Log("[ClothesManager] No wardrobes found in the current world.");
            return;
        }

        var playerPosition = Player.Character.GetPlayerPosition();

        Wardrobe nearest = null;
        var nearestDistance = float.MaxValue;

        foreach (var wardrobe in wardrobes)
        {
            if (!wardrobe)
            {
                continue;
            }

            var distance = Vector3.Distance(playerPosition, wardrobe.transform.position);

            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = wardrobe;
            }
        }

        if (!nearest)
        {
            return;
        }

        Player.ControllerInteractor.ForceRequestExit();

        // Offset slightly in front/above so the player isn't spawned inside the wardrobe.
        var targetPosition = nearest.transform.position + nearest.transform.forward * 1.5f + Vector3.up * 0.5f;
        Player.Character.SetPlayerPosition(targetPosition);
    }

    public void TeleportToGrandmasWardrobe()
    {
        var playerController = GameInstance.Instance.GetFirstLocalPlayerController();

        if (!playerController)
        {
            return;
        }

        var Player = new PlayerRef();
        Player.SetPlayerController(playerController);

        var wardrobes = UnityEngine.Object.FindObjectsOfType<Wardrobe>();

        if (wardrobes == null || wardrobes.Length == 0)
        {
            Debug.Log("[ClothesManager] No wardrobes found in the current world.");
            return;
        }

        // The Wardrobe component exposes no name/type identifier, so there is no clean way to
        // single out "grandma's" wardrobe specifically. We fall back to the first wardrobe found,
        // which is a stable, far-from-player option useful when no wardrobe is nearby.
        Wardrobe target = null;

        foreach (var wardrobe in wardrobes)
        {
            if (!wardrobe)
            {
                continue;
            }

            target = wardrobe;
            break;
        }

        if (!target)
        {
            return;
        }

        Player.ControllerInteractor.ForceRequestExit();

        // Offset slightly in front/above so the player isn't spawned inside the wardrobe.
        var targetPosition = target.transform.position + target.transform.forward * 1.5f + Vector3.up * 0.5f;
        Player.Character.SetPlayerPosition(targetPosition);
    }

    public void RefreshWardrobeView()
    {
        // The in-game wardrobe list is populated by UIPlayerBasedGameplayWardrobeCanvas.Refresh(),
        // which is private. We invoke it via reflection so newly unlocked/locked clothes appear
        // without having to exit and re-enter the wardrobe.
        var wardrobeCanvas = UnityEngine.Object.FindObjectOfType<UIPlayerBasedGameplayWardrobeCanvas>();

        if (!wardrobeCanvas)
        {
            Debug.Log("[ClothesManager] No active wardrobe view to refresh (open a wardrobe first).");
            return;
        }

        var refreshMethod = typeof(UIPlayerBasedGameplayWardrobeCanvas).GetMethod("Refresh", Plugin.Flags);

        if (refreshMethod == null)
        {
            Debug.Log("[ClothesManager] Wardrobe Refresh method not found.");
            return;
        }

        refreshMethod.Invoke(wardrobeCanvas, null);
    }

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        /*ui.AddSpacer(6);

        unlockClotheLDB = ui.CreateLDBTrio("Unlock Clothing Piece", "unlockClothe", onClick: () =>
        {
            var playerController = GameInstance.Instance.GetFirstLocalPlayerController();

            if (!playerController)
            {
                return;
            }

            var Player = new PlayerRef();
            Player.SetPlayerController(playerController);

            var index = unlockClotheLDB.Dropdown.value;
            var clothingReference = allClothing[index];

            Player.ControllerUnlocker.UnlockClothing(this, clothingReference);
        },
        buttonText: "Unlock");

        ui.AddSpacer(6);

        lockClotheLDB = ui.CreateLDBTrio("Lock Clothing Piece", "lockClothe", onClick: () =>
        {
            var playerController = GameInstance.Instance.GetFirstLocalPlayerController();

            if (!playerController)
            {
                return;
            }

            var Player = new PlayerRef();
            Player.SetPlayerController(playerController);

            var index = lockClotheLDB.Dropdown.value;
            var clothingReference = allClothing[index];

            Player.ControllerUnlocker.LockClothing(clothingReference);
        },
        buttonText: "Unlock");*/

        ui.AddSpacer(6);

        ui.CreateLBBTrio("Clothing Unlocker", "Clothing Unlocker", UnlockAllClothes, "Unlock All Clothes", "lstwo.ClothingManager.UnlockAll", LockAllClothes, "Lock All Clothes",
            "lstwo.ClothingManager.LockAll");

        ui.AddSpacer(6);

        ui.CreateButton("Teleport to Nearest Wardrobe", TeleportToNearestWardrobe, "lstwo.ClothingManager.TeleportToNearestWardrobe");

        ui.AddSpacer(6);

        ui.CreateButton("Teleport to Grandma's Wardrobe", TeleportToGrandmasWardrobe, "lstwo.ClothingManager.TeleportToGrandmasWardrobe");

        ui.AddSpacer(6);

        ui.CreateButton("Refresh Wardrobe", RefreshWardrobeView, "lstwo.ClothingManager.RefreshWardrobe");

        ui.AddSpacer(6);
    }

    public override void Update()
    {
    }

    public override void RefreshUI()
    {
        var clothingManager = ClothingManager.Instance;

        if (!clothingManager)
        {
            return;
        }

        allClothing = clothingManager.GetAllClothingReferences().ToList();

        /*unlockClotheLDB.Dropdown.ClearOptions();
        lockClotheLDB.Dropdown.ClearOptions();

        foreach (var clothing in allClothing)
        {
            var clothingOption = clothing.clothingIcon.;

            unlockClotheLDB.Dropdown.options.Add(new(clothingOption));
            lockClotheLDB.Dropdown.options.Add(new(clothingOption));
        }

        unlockClotheLDB.Dropdown.RefreshShownValue();
        lockClotheLDB.Dropdown.RefreshShownValue();*/
    }
}
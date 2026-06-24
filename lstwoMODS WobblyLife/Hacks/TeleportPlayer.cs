using lstwoMODS_Core;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_WobblyLife.UI.TabMenus;
using UnityEngine;

namespace lstwoMODS_WobblyLife.Hacks;

public class TeleportPlayer : PlayerBasedHack
{
    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        var exitToggle = ui.CreateToggle("lstwo.TeleportPlayer.ForceExit", "Force Exit (Vehicles, Telephone Boxes, etc.)");

        ui.AddSpacer(6);

        ui.CreateLBBTrio("Teleport to Players", "lstwo.TeleportPlayer.TeleportToPlayers",
            onClick1: () => TeleportToPlayer(exitToggle.isOn), onClick2: () => BringPlayer(exitToggle.isOn),
            buttonText1: "Teleport to Player", buttonText2: "Bring Player",
            buttonName1: "lstwo.TeleportPlayer.TeleportToPlayer", buttonName2: "lstwo.TeleportPlayer.BringPlayer");

        ui.AddSpacer(6);
    }

    private PlayerRef GetLocalPlayer()
    {
        if (!GameInstance.InstanceExists) return null;

        var controller = GameInstance.Instance.GetFirstLocalPlayerController();
        if (!controller) return null;

        var local = new PlayerRef();
        local.SetPlayerController(controller);
        return local;
    }

    // Move the LOCAL player to the SELECTED player's position.
    public void TeleportToPlayer(bool forceExit)
    {
        if (Player == null || Player.Character == null || !GameInstance.InstanceExists) return;

        var local = GetLocalPlayer();
        if (local == null || local.Character == null) return;

        // No-op if local is the selected player.
        if (local.Controller == Player.Controller) return;

        var pos = Player.Character.GetPlayerPosition();

        if (forceExit && local.ControllerInteractor != null)
        {
            local.ControllerInteractor.ForceRequestExit();
        }

        local.Character.SetPlayerPosition(pos);
    }

    // Move the SELECTED player to the LOCAL player's position.
    public void BringPlayer(bool forceExit)
    {
        if (Player == null || Player.Character == null || !GameInstance.InstanceExists) return;

        var local = GetLocalPlayer();
        if (local == null || local.Character == null) return;

        // No-op if local is the selected player.
        if (local.Controller == Player.Controller) return;

        var pos = local.Character.GetPlayerPosition();

        if (forceExit && Player.ControllerInteractor != null)
        {
            Player.ControllerInteractor.ForceRequestExit();
        }

        Player.Character.SetPlayerPosition(pos);
    }

    public override void Update()
    {
    }

    public override void RefreshUI()
    {
    }

    public override string Name => "Teleport Player";
    public override string Description => "";
    public override HacksTab HacksTab => Plugin.PlayerHacksTab;
}
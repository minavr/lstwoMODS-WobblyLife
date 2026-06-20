using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using HawkNetworking;
using lstwoMODS_Core;
using lstwoMODS_Core.UI.TabMenus;
using Steamworks;
using UnityEngine;

namespace lstwoMODS_WobblyLife.Hacks;

public class BanPlayer : PlayerBasedHack
{
    public override void ConstructUI(GameObject root)
    {
        SteamP2PNetworkManager.SteamInstance.onPlayerConnected += connection =>
        {
            // In offline/solo play the connection is a plain HawkConnection (a fake
            // local connection), not a SteamConnection — the old hard cast threw
            // InvalidCastException on every solo game start. Nothing to ban locally.
            if (connection is not SteamConnection steamConnection)
            {
                return;
            }

            if (PermanentlyBannedPlayers.Value.Select(x => x.Key).Contains(steamConnection.steamId) ||
                SessionBannedPlayerIDs.Select(x => x.Key).Contains(steamConnection.steamId))
            {
                SteamP2PNetworkManager.SteamInstance.DisconnectPlayer(connection);
            }
        };
        
        var ui = new HacksUIHelper(root);
        
        ui.AddSpacer(6);

        ui.CreateLBBTrio("Ban Player", "net.lstwo.banplayer", () =>
        {
            // GetOwner() returns HawkConnection; for a local/solo owner it is not a
            // SteamConnection, so guard instead of hard-casting (no one to ban offline).
            if (Player.Controller.networkObject.GetOwner() is not SteamConnection steamConnection)
            {
                return;
            }
            SessionBannedPlayerIDs.Add(new(steamConnection.steamId, steamConnection.Name));
        },
            "Ban for Session", "net.lstwo.banplayer.session", () =>
        {
            if (Player.Controller.networkObject.GetOwner() is not SteamConnection steamConnection)
            {
                return;
            }
            PermanentlyBannedPlayers.Value.AddItem(new(steamConnection.steamId, steamConnection.Name));
        },
            "Ban Permanently", "net.lstwo.banplayer.permanent");
        
        ui.AddSpacer(6);
    }

    public override void Update()
    {
    }

    public override void RefreshUI()
    {
    }

    public override string Name => "Ban Player";
    public override string Description => "";
    public override HacksTab HacksTab => Plugin.PlayerHacksTab;
    
    public static List<KeyValuePair<ulong, string>> SessionBannedPlayerIDs = [];
    public static ConfigEntry<KeyValuePair<ulong, string>[]> PermanentlyBannedPlayers;
}
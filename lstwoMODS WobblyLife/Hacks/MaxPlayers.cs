using System;
using HarmonyLib;
using HawkNetworking;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

public class MaxPlayers : BaseHack
{
    public override string Name => "(azza) Max Players";

    public override string Description =>
        "Raise the lobby player cap above the default of 4. Set the value BEFORE you host so it bakes " +
        "into the lobby at creation time (lock-on-create). As host you can also press Apply while already " +
        "in a lobby to bump the live Steam member cap. Note: high caps work, but the game world and " +
        "bandwidth were designed for small lobbies, so very large values are unsupported.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    // Configured cap. 0 (or negative) means "leave the game's default alone" so the prefix is pass-through
    // and this mod is a true no-op until the user applies a value.
    public static int ConfiguredMaxPlayers = 0;

    // Steam itself caps lobbies at 250 members; clamp to a sane range.
    private const int MinPlayers = 1;
    private const int MaxPlayersLimit = 250;

    // Guard so PatchAll only ever runs once even if ConstructUI is invoked more than once.
    private static bool patched = false;

    private HacksUIHelper.LIBTrio maxPlayersLib;
    private Text statusLabel;

    public override void ConstructUI(GameObject root)
    {
        if (!patched)
        {
            try
            {
                new Harmony("NotAzza.maxplayers").PatchAll(typeof(MaxPlayersPatches));
                patched = true;
            }
            catch
            {
                // If patching fails the mod degrades gracefully to the runtime-only path below.
            }
        }

        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Max Players</b>");

        ui.AddSpacer(6);

        // Integer input + Apply button. Apply stores the clamped value (used by the host-time prefix)
        // and, if you are already hosting, also bumps the live Steam lobby member cap.
        maxPlayersLib = ui.CreateLIBTrio("Max Players", "lstwo.MaxPlayers.Value", "Max Players");
        maxPlayersLib.Input.Component.characterValidation = InputField.CharacterValidation.Integer;
        maxPlayersLib.Button.OnClick = Apply;

        ui.AddSpacer(6);

        statusLabel = ui.CreateLabel(
            ConfiguredMaxPlayers > 0
                ? $"Cap set to {ConfiguredMaxPlayers}. Host (or re-host) to apply."
                : "No custom cap set (using the game's default).");

        ui.AddSpacer(6);
    }

    private void Apply()
    {
        if (maxPlayersLib.Input == null)
            return;

        if (!int.TryParse(maxPlayersLib.Input.Text, out var requested))
        {
            SetStatus("Enter a whole number.");
            return;
        }

        var clamped = Mathf.Clamp(requested, MinPlayers, MaxPlayersLimit);
        ConfiguredMaxPlayers = clamped;

        // Reflect the clamp back into the input box.
        maxPlayersLib.Input.Text = clamped.ToString();

        // Belt-and-suspenders: if we are already hosting, raise the live Steam member cap now.
        // This only widens the Steam lobby cap; the Hawk-side private gate is only widened when you
        // (re-)host (the prefix handles that authoritatively), so for a clean result host AFTER setting.
        var raisedLive = TryRaiseLiveLobbyCap(clamped);

        SetStatus(raisedLive
            ? $"Cap set to {clamped} and applied to the current lobby."
            : $"Cap set to {clamped}. Host (or re-host) to apply.");
    }

    /// <summary>
    /// If the local player is the server, push the new cap onto the running Steam lobby. GetLobby()
    /// returns a Lobby struct by value, but its MaxMembers setter keys the native SetLobbyMemberLimit
    /// call on the lobby's SteamId (carried by the struct copy), so mutating the copy still mutates the
    /// real lobby - the same mechanism SetLobbyName.cs relies on. Returns true if it ran.
    /// </summary>
    private static bool TryRaiseLiveLobbyCap(int value)
    {
        try
        {
            var manager = SteamP2PNetworkManager.SteamInstance;
            if (manager == null || !manager.IsServer())
                return false;

            var lobby = manager.GetLobby();
            lobby.MaxMembers = value;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void SetStatus(string text)
    {
        if (statusLabel != null)
            statusLabel.text = text;
    }

    public override void RefreshUI()
    {
        if (maxPlayersLib.Input != null && ConfiguredMaxPlayers > 0)
            maxPlayersLib.Input.Text = ConfiguredMaxPlayers.ToString();

        if (ConfiguredMaxPlayers > 0)
            SetStatus($"Cap set to {ConfiguredMaxPlayers}. Host (or re-host) to apply.");
    }

    public override void Update()
    {
    }
}

public static class MaxPlayersPatches
{
    // PRIMARY mechanism: overwrite the maxPlayers argument at the single authoritative input - the
    // Hawk-level lobby-create entry point. Rewriting it here bakes the configured cap into BOTH the
    // manager's private maxPlayers gate (which gates Hawk join acceptance / GetMaxPlayerCount) AND the
    // Facepunch lobby member limit at CreateLobbyAsync time, so the cap is genuinely raised, not cosmetic.
    // Naturally a no-op for clients (they never call HostServer) and pass-through when no value is set.
    [HarmonyPatch(typeof(SteamP2PNetworkManager), "HostServer")]
    [HarmonyPrefix]
    public static void Prefix(ref int maxPlayers)
    {
        try
        {
            var configured = MaxPlayers.ConfiguredMaxPlayers;
            if (configured > 0)
                maxPlayers = configured;
        }
        catch
        {
            // Never throw into the host flow; on any failure leave maxPlayers untouched (pass-through).
        }
    }
}

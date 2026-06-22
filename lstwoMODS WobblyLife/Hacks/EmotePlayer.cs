using lstwoMODS_WobblyLife.UI.TabMenus;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;
using lstwoMODS_Core;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_Core.Hacks;
using UniverseLib.UI.Models;

namespace lstwoMODS_WobblyLife.Hacks;

/// <summary>
/// (azza) Emote Player — plays emotes instantly on the selected player and lets you make the
/// character show a custom text saying / speech bubble.
///
/// Verified game API (compiles against WobblyLife.GameLibs 0.9.6.5, runs on live 1.0.0.3):
///   - PlayerCharacter.PlayEmote(string emoteKey)                                  [public, both versions]
///       Live body: only sends RPC_SERVER_EMOTE when networkObject.IsServer() || networkObject.IsOwner().
///       The server then broadcasts RPC_CLIENT_EMOTE to all; the client handler runs the animation,
///       the emote's localized text bubble and the emote sound.
///   - PlayerCharacter (private) EmoteDataScriptableObject emoteDataScriptableObject;  [field]
///   - EmoteDataScriptableObject (private) EmoteData[] emoteDatas;                      [field]
///   - EmoteData.key (public string)                                                   [field]
///   - EmoteType enum { None, Wave, Clap, DoubleWave }                                 [fallback keys]
///   - PlayerNPCDialog.PlayDialog(IList&lt;NPCDialogLineData&gt;, NPCDialogType, bool, UnityEngine.Object)  [public]
///   - NPCDialogLineData struct { string text; NPCDialogLineType lineType; void SetText(string); }
///   - NPCDialogType enum { None, Normal, Interrupt }
///   - NPCDialogLineType enum { Normal, Angry }
/// All of the above were confirmed present in both 0.9.6.5 and live 1.0.0.3 by decompiling Game.dll.
/// Emote keys are serialized asset data (not constants), so they are enumerated at runtime via
/// reflection on the selected character's EmoteDataScriptableObject; the EmoteType enum names are
/// used as a fallback when reflection finds nothing.
/// </summary>
public class EmotePlayer : PlayerBasedHack
{
    public override string Name => "(azza) Emote Player";

    public override string Description => "Play emotes on the selected player and make them say custom text.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    private const int MaxSayingLength = 256;

    // UI
    private Dropdown emoteDropdown;
    private InputFieldRef sayingInput;
    private Toggle loopToggle;

    // State
    private string[] emoteKeys = new string[0];
    private string lastEmoteSignature; // key set the dropdown was last built for
    private int selectedEmoteIndex;
    private bool loopEmote;
    private float loopTimer;
    private const float LoopInterval = 2.5f;

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Emote</b>");

        ui.AddSpacer(6);

        emoteDropdown = ui.CreateDropdown("lstwo.EmotePlayer.emoteDropdown", index =>
        {
            if (index >= 0 && index < emoteKeys.Length)
            {
                selectedEmoteIndex = index;
            }
        }, "No Emotes", 16);

        ui.AddSpacer(6);

        ui.CreateButton("Play Emote", PlaySelectedEmote, "lstwo.EmotePlayer.playEmote", null, 256 * 3 + 32 * 2, 32);

        ui.AddSpacer(6);

        loopToggle = ui.CreateToggle("lstwo.EmotePlayer.loopEmote", "Loop Emote (re-trigger every few seconds)", value =>
        {
            loopEmote = value;
            loopTimer = 0f;
        }, false);

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Custom Saying</b>");

        ui.AddSpacer(6);

        var sayTrio = ui.CreateLIBTrio("Say", "lstwo.EmotePlayer.saying", "Text to say", null, "Say");
        sayingInput = sayTrio.Input;
        sayTrio.Button.OnClick = SaySelectedText;

        ui.AddSpacer(6);
    }

    public override void RefreshUI()
    {
        try
        {
            RebuildEmoteList();
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError($"[lstwoMODS EmotePlayer] RefreshUI failed: {e}");
        }
    }

    public override void Update()
    {
        // In the AzzaLike tab there's no player dropdown, so default to the local player (solo:
        // act on yourself). Re-resolve if the cached controller was destroyed (respawn).
        if ((Player == null || Player.Controller == null) && GameInstance.InstanceExists)
        {
            var c = GameInstance.Instance.GetFirstLocalPlayerController();
            if (c)
            {
                var r = new PlayerRef();
                r.SetPlayerController(c);
                Player = r;
            }
        }

        if (!loopEmote)
        {
            return;
        }

        try
        {
            loopTimer += Time.unscaledDeltaTime;

            if (loopTimer >= LoopInterval)
            {
                loopTimer = 0f;
                PlaySelectedEmote();
            }
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError($"[lstwoMODS EmotePlayer] Loop emote failed: {e}");
        }
    }

    /// <summary>
    /// Populates the dropdown with the emote keys available on the selected character.
    /// Falls back to the EmoteType enum names when the asset data can't be read.
    /// </summary>
    private void RebuildEmoteList()
    {
        if (emoteDropdown == null)
        {
            return;
        }

        string[] keys = null;

        var character = Player?.Character;
        if (character != null)
        {
            keys = TryGetEmoteKeysFromCharacter(character);
        }

        if (keys == null || keys.Length == 0)
        {
            // Fallback: EmoteType enum names (skip "None"). These are valid emote keys in-game.
            keys = Enum.GetNames(typeof(EmoteType)).Where(n => n != "None").ToArray();
        }

        emoteKeys = keys ?? new string[0];

        // RefreshUI can fire every frame; only rebuild the dropdown when the key set actually
        // changes, otherwise the constant ClearOptions/add makes the dropdown unusable.
        var signature = string.Join("|", emoteKeys);
        if (signature == lastEmoteSignature && emoteDropdown.options.Count > 0)
        {
            return;
        }
        lastEmoteSignature = signature;

        if (selectedEmoteIndex >= emoteKeys.Length)
        {
            selectedEmoteIndex = 0;
        }

        emoteDropdown.ClearOptions();

        if (emoteKeys.Length == 0)
        {
            emoteDropdown.options.Add(new Dropdown.OptionData("No Emotes"));
        }
        else
        {
            foreach (var key in emoteKeys)
            {
                emoteDropdown.options.Add(new Dropdown.OptionData(key));
            }
        }

        emoteDropdown.value = Mathf.Clamp(selectedEmoteIndex, 0, Mathf.Max(0, emoteKeys.Length - 1));
        emoteDropdown.RefreshShownValue();
    }

    /// <summary>
    /// Reads emoteDataScriptableObject.emoteDatas[*].key off the character via reflection.
    /// Both fields are private and serialized asset data, so reflection is the only path.
    /// </summary>
    private static string[] TryGetEmoteKeysFromCharacter(PlayerCharacter character)
    {
        try
        {
            var soField = typeof(PlayerCharacter).GetField("emoteDataScriptableObject", Plugin.Flags);
            var so = soField?.GetValue(character);
            if (so == null)
            {
                return null;
            }

            var datasField = so.GetType().GetField("emoteDatas", Plugin.Flags);
            if (datasField?.GetValue(so) is not Array datas)
            {
                return null;
            }

            var keyField = typeof(EmoteData).GetField("key", Plugin.Flags);
            if (keyField == null)
            {
                return null;
            }

            var result = new List<string>();
            foreach (var data in datas)
            {
                if (data == null)
                {
                    continue;
                }

                if (keyField.GetValue(data) is string key && !string.IsNullOrEmpty(key) && !result.Contains(key))
                {
                    result.Add(key);
                }
            }

            return result.Count > 0 ? result.ToArray() : null;
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError($"[lstwoMODS EmotePlayer] Failed to read emote list: {e}");
            return null;
        }
    }

    private void PlaySelectedEmote()
    {
        try
        {
            var character = Player?.Character;
            if (character == null)
            {
                return;
            }

            if (emoteKeys.Length == 0)
            {
                return;
            }

            var index = Mathf.Clamp(selectedEmoteIndex, 0, emoteKeys.Length - 1);
            var key = emoteKeys[index];

            if (string.IsNullOrEmpty(key))
            {
                return;
            }

            // PlayerCharacter.PlayEmote internally only fires when this peer is server or owner.
            // Solo play = host, so this always works locally. When host, this is also valid for
            // the local character; forcing remote players is gated by the game's own RPC checks.
            character.PlayEmote(key);
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError($"[lstwoMODS EmotePlayer] Failed to play emote: {e}");
        }
    }

    private void SaySelectedText()
    {
        try
        {
            var dialog = Player?.NPCDialog;
            if (dialog == null)
            {
                return;
            }

            var text = sayingInput?.Text ?? string.Empty;
            text = text.Trim();

            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            if (text.Length > MaxSayingLength)
            {
                text = text.Substring(0, MaxSayingLength);
            }

            // Build a single custom dialog line. NPCDialogLineData is a struct; SetText assigns the
            // raw (non-localized) text used by the speech bubble.
            var line = default(NPCDialogLineData);
            line.lineType = NPCDialogLineType.Normal;
            line.SetText(text);

            var lines = new List<NPCDialogLineData> { line };

            // PlayDialog(IList<NPCDialogLineData>, NPCDialogType, bClearPrevious, caller)
            dialog.PlayDialog(lines, NPCDialogType.Normal, true, Player.Character);
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError($"[lstwoMODS EmotePlayer] Failed to say text: {e}");
        }
    }
}

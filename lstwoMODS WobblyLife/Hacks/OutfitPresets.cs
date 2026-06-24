using System;
using System.Globalization;
using BepInEx.Configuration;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_WobblyLife.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

// (azza) Outfit Presets
// ---------------------------------------------------------------------------------------------
// Save the LOCAL player's currently-worn clothing (the 4 wardrobe slots: Hat / Top / Bottom /
// Outfit, each with its primary colour) into a named preset slot, and re-apply that look later.
// Presets persist across sessions via BepInEx config (a plain string per slot, natively TOML-
// serialised).
//
// HOW IT WORKS (verified against the 0.9.6.5 reference decompile, which the project links against,
// and confirmed identical in the live 1.0.0.3 decompile):
//   SAVE  -> CharacterCustomize.GetClothesData() returns a PlayerClothesData (ref line 11774 /
//            live 16270). PlayerClothesData exposes 4 public props ClothingHat/ClothingTop/
//            ClothingBottom/ClothingOutfit (ref 164075+), each a ClothingPieceData struct with
//            public fields `Guid clothingPrefabGUID` + `SerializableColor clothingPrimaryColor`
//            (ref 164178). SerializableColor has public r/g/b/a floats and implicit conversion
//            to/from UnityEngine.Color (ref 163232). Each slot is serialised as "guid|r,g,b,a".
//   APPLY -> rebuild a PlayerClothesData from the stored string and call
//            CharacterCustomize.SetClothesData(PlayerClothesData) (ref 11780 / live 16292). That
//            single call re-equips all 4 slots, restores the saved colours, and CLEARS any slot
//            whose GUID is empty / no longer resolves (GetClothingReference returns null for an
//            unknown GUID and the slot is simply left empty -- no throw). This is the same path
//            WearMultipleOutfits.cs already round-trips at runtime on 1.0.0.3.
//   CLEAR -> empties the stored string for that slot (the worn outfit is left untouched).
//
// No Harmony patch, no reflection, no transpiler -- pure public-API calls + config binding.
// Async note: SetClothesData equips pieces via the same async PopOrAllocClothing path the in-game
// wardrobe uses, so the visual change may lag a frame or two. That is expected, not a bug.
public class OutfitPresets : BaseHack
{
    public override string Name => "(azza) Outfit Presets";

    public override string Description =>
        "Save the local player's currently worn clothing (hat/top/bottom/outfit + colours) as a " +
        "preset and re-apply it later. Presets persist across sessions. Apply works even for " +
        "locked clothing (local/cosmetic, syncs the same way the wardrobe does).";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    private const int SlotCount = 3;
    private const string ConfigSection = "OutfitPresets";

    // One persisted string per preset slot. Format: 4 segments joined by ';', one per clothing slot
    // (Hat;Top;Bottom;Outfit). Each segment is "guid|r,g,b,a" or empty for an unworn slot.
    private readonly ConfigEntry<string>[] presetConfigs = new ConfigEntry<string>[SlotCount];

    private Text statusLabel;

    public override void ConstructUI(GameObject root)
    {
        // Bind one config entry per slot. BepInEx returns the existing entry if already bound, so this
        // is safe to call again if the UI is reconstructed. string is natively TOML-serialisable, so
        // no custom TomlTypeConverter is needed.
        for (var i = 0; i < SlotCount; i++)
        {
            try
            {
                presetConfigs[i] = Plugin.ConfigFile.Bind(
                    ConfigSection,
                    "Slot" + (i + 1),
                    string.Empty,
                    "Saved outfit preset for slot " + (i + 1) + " (Hat;Top;Bottom;Outfit, each \"guid|r,g,b,a\").");
            }
            catch (Exception e)
            {
                Debug.LogError("[lstwoMODS OutfitPresets] Failed to bind config slot " + (i + 1) + ": " + e.Message);
            }
        }

        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateLabel(
            "<b>Outfit Presets</b>\nSave the look you're wearing now into a slot, then Apply it any time. " +
            "Presets are saved between sessions.");

        ui.AddSpacer(6);

        for (var i = 0; i < SlotCount; i++)
        {
            var slot = i; // capture for closures

            // Save + Apply on one row.
            ui.CreateLBBTrio(
                "Preset " + (i + 1),
                "lstwo.OutfitPresets.Slot" + i,
                () => SaveSlot(slot), "Save", "lstwo.OutfitPresets.Save" + i,
                () => ApplySlot(slot), "Apply", "lstwo.OutfitPresets.Apply" + i);

            ui.AddSpacer(6);

            // Clear on its own row (just empties the stored preset; does not strip the worn outfit).
            ui.CreateButton("Clear Preset " + (i + 1), () => ClearSlot(slot), "lstwo.OutfitPresets.Clear" + i, new Color(0.35f, 0.2f, 0f));

            ui.AddSpacer(6);
        }

        statusLabel = ui.CreateLabel("");

        ui.AddSpacer(6);

        RefreshStatus();
    }

    public override void Update()
    {
    }

    public override void RefreshUI()
    {
        RefreshStatus();
    }

    // --- Local player helpers -----------------------------------------------------------------

    // Resolve the LOCAL player's CharacterCustomize (NOT the dropdown-selected Player). Same proven
    // pattern used by WearMultipleOutfits.GetLocalCustomize. Null-guarded for "no world loaded".
    private static CharacterCustomize GetLocalCustomize()
    {
        if (!GameInstance.InstanceExists)
        {
            return null;
        }

        var controller = GameInstance.Instance.GetFirstLocalPlayerController();
        if (!controller)
        {
            return null;
        }

        var player = new PlayerRef();
        player.SetPlayerController(controller);
        return player.CharacterCustomize; // => Character?.GetPlayerCharacterCustomize()
    }

    // --- Save / Apply / Clear -----------------------------------------------------------------

    private void SaveSlot(int slot)
    {
        try
        {
            if (slot < 0 || slot >= SlotCount || presetConfigs[slot] == null)
            {
                return;
            }

            var customize = GetLocalCustomize();
            if (!customize)
            {
                SetStatus("No local player -- load into a world first.");
                return;
            }

            var data = customize.GetClothesData();

            var serialized = string.Join(";", new[]
            {
                SerializePiece(data.ClothingHat),
                SerializePiece(data.ClothingTop),
                SerializePiece(data.ClothingBottom),
                SerializePiece(data.ClothingOutfit),
            });

            presetConfigs[slot].Value = serialized;
            SetStatus("Saved current outfit to Preset " + (slot + 1) + ".");
        }
        catch (Exception e)
        {
            Debug.LogError("[lstwoMODS OutfitPresets] SaveSlot failed: " + e.Message);
            SetStatus("Save failed (see log).");
        }
    }

    private void ApplySlot(int slot)
    {
        try
        {
            if (slot < 0 || slot >= SlotCount || presetConfigs[slot] == null)
            {
                return;
            }

            var stored = presetConfigs[slot].Value;
            if (string.IsNullOrEmpty(stored))
            {
                SetStatus("Preset " + (slot + 1) + " is empty -- nothing to apply.");
                return;
            }

            var customize = GetLocalCustomize();
            if (!customize)
            {
                SetStatus("No local player -- load into a world first.");
                return;
            }

            // Split into exactly 4 segments (Hat;Top;Bottom;Outfit). Missing segments => empty slot.
            var segments = stored.Split(';');

            var data = default(PlayerClothesData);
            data.ClothingHat = DeserializePiece(segments.Length > 0 ? segments[0] : null);
            data.ClothingTop = DeserializePiece(segments.Length > 1 ? segments[1] : null);
            data.ClothingBottom = DeserializePiece(segments.Length > 2 ? segments[2] : null);
            data.ClothingOutfit = DeserializePiece(segments.Length > 3 ? segments[3] : null);

            // One call re-equips all 4 slots, restores colours, and clears empty/unknown slots safely.
            customize.SetClothesData(data);

            SetStatus("Applied Preset " + (slot + 1) + ".");
        }
        catch (Exception e)
        {
            Debug.LogError("[lstwoMODS OutfitPresets] ApplySlot failed: " + e.Message);
            SetStatus("Apply failed (see log).");
        }
    }

    private void ClearSlot(int slot)
    {
        try
        {
            if (slot < 0 || slot >= SlotCount || presetConfigs[slot] == null)
            {
                return;
            }

            presetConfigs[slot].Value = string.Empty;
            SetStatus("Cleared Preset " + (slot + 1) + ".");
        }
        catch (Exception e)
        {
            Debug.LogError("[lstwoMODS OutfitPresets] ClearSlot failed: " + e.Message);
        }
    }

    // --- (De)serialisation --------------------------------------------------------------------

    // "guid|r,g,b,a". An empty / Guid.Empty piece serialises to the empty string (unworn slot).
    private static string SerializePiece(ClothingPieceData piece)
    {
        var guid = piece.clothingPrefabGUID;
        if (guid == Guid.Empty)
        {
            return string.Empty;
        }

        var c = piece.clothingPrimaryColor;
        return guid.ToString("N") + "|"
            + c.r.ToString("R", CultureInfo.InvariantCulture) + ","
            + c.g.ToString("R", CultureInfo.InvariantCulture) + ","
            + c.b.ToString("R", CultureInfo.InvariantCulture) + ","
            + c.a.ToString("R", CultureInfo.InvariantCulture);
    }

    // Parse "guid|r,g,b,a" back into a ClothingPieceData. Defensive: any malformed/empty input yields
    // a default (empty) piece so a hand-edited or cross-version config never throws into the UI.
    private static ClothingPieceData DeserializePiece(string segment)
    {
        var piece = default(ClothingPieceData);

        if (string.IsNullOrEmpty(segment))
        {
            return piece; // Guid.Empty => slot cleared on apply
        }

        try
        {
            var parts = segment.Split('|');

            if (!Guid.TryParse(parts[0], out var guid))
            {
                return default; // unparseable guid -> treat as empty slot
            }
            piece.clothingPrefabGUID = guid;

            if (parts.Length > 1)
            {
                var rgba = parts[1].Split(',');
                if (rgba.Length == 4
                    && float.TryParse(rgba[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var r)
                    && float.TryParse(rgba[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var g)
                    && float.TryParse(rgba[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var b)
                    && float.TryParse(rgba[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var a))
                {
                    // SerializableColor has an implicit operator from UnityEngine.Color.
                    piece.clothingPrimaryColor = new Color(r, g, b, a);
                }
            }
        }
        catch (Exception e)
        {
            Debug.LogError("[lstwoMODS OutfitPresets] DeserializePiece failed: " + e.Message);
            return default;
        }

        return piece;
    }

    // --- Status -------------------------------------------------------------------------------

    private void RefreshStatus()
    {
        if (statusLabel == null)
        {
            return;
        }

        var anySaved = false;
        var lines = "";
        for (var i = 0; i < SlotCount; i++)
        {
            var saved = presetConfigs[i] != null && !string.IsNullOrEmpty(presetConfigs[i].Value);
            anySaved |= saved;
            lines += "Preset " + (i + 1) + ": " + (saved ? "saved" : "empty") + "\n";
        }

        statusLabel.text = anySaved ? lines.TrimEnd('\n') : "No presets saved yet.";
    }

    private void SetStatus(string text)
    {
        if (statusLabel != null)
        {
            statusLabel.text = text;
        }

        // Keep the at-a-glance slot summary fresh after any action.
        // (RefreshStatus overwrites the transient message on the next RefreshUI tick.)
    }
}

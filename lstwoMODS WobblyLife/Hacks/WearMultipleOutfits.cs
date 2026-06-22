using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;
using lstwoMODS_Core;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_Core.Hacks;
using lstwoMODS_WobblyLife.UI.TabMenus;

namespace lstwoMODS_WobblyLife.Hacks;

// (azza) Wear Multiple Outfits
// ---------------------------------------------------------------------------------------------
// Lets clothing pieces STACK so you can wear several items at once (layer outfits). Normally each
// slot (Hat/Top/Bottom/Outfit) is exclusive: CharacterCustomize.SetClothingPiece(...) detaches the
// previously-worn piece in that slot (UnattachClothing) before attaching the new one.
//
// DESIGN: Option A (the lower-risk one) with a small explicit-layering helper UI.
//   The exclusivity is one line in both SetClothingPiece overloads:
//       var current = GetCurrentClothing(slot);
//       if (current != null) { UnattachClothing(current); SetCurrentClothing(slot, null); }
//       ... AttachClothing(newPiece) ...
//   We HarmonyPrefix the private UnattachClothing(ClothingPiece). While the toggle is on and we are
//   inside an "equip" (not a removal), and the target is the LOCAL player, we skip the detach so the
//   old piece stays visually attached -> layering. The slot pointer still advances to the new piece,
//   so save/sync (which funnels through GetClothesData() -> 4 single slots) reflects only the latest
//   piece per slot. No transpiler / no IL editing -- only prefixes + reflected/public calls.
//
//   Why not a re-entrancy depth counter? The wardrobe uses the async SetClothingPiece(ClothingAsset-
//   Reference, ...) overload, whose UnattachClothing call runs inside a DEFERRED PopOrAllocClothing
//   callback -- after a postfix would already have decremented a counter. Instead we track a per-
//   instance "intent" flag (equip vs remove) that is NOT cleared by a postfix; it survives the async
//   gap and only flips back to "remove" when a real removal happens.
//
// UNDO: toggle off + "Clear Extra Layers" (removes the orphaned stacked pieces we created and rebuilds
//   the clean 4-slot wardrobe) or "Remove All Clothes". With the toggle off, vanilla exclusivity is
//   fully restored.
//
// LIMITATION (verified by decompiling CharacterCustomize): layering is LOCAL-COSMETIC ONLY. Clothes
//   save/replicate via GetClothesData() (PlayerClothesData = 4 single slots) + ServerCharacterClothes-
//   Changed(), so extra layers do NOT persist across sessions and are NOT seen by other players. This
//   is session-only and local. Acceptable per the feature spec.
public class WearMultipleOutfits : BaseHack
{
    // Gate. While true, equipping a new piece in a slot does not remove the existing one.
    public static bool LayeringEnabled = false;

    public override string Name => "(azza) Wear Multiple Outfits";

    public override string Description =>
        "Stack clothing so you can wear multiple items at once (layer outfits). " +
        "Local-cosmetic only: extra layers are session-only and not saved/synced to other players.";

    public override HacksTab HacksTab => Plugin.ExtraHacksTab;

    // Cached clothing reference list (from ClothingManager). Rebuilt only when the count changes,
    // because RefreshUI can fire every frame and rebuilding a Dropdown every frame makes it unusable.
    private List<ClothingAssetReference> allClothing = new();
    private int lastClothingCount = -1;

    private Dropdown clothingDropdown;

    public override void ConstructUI(GameObject root)
    {
        // Wrap PatchAll so a patch failure can never abort the rest of ConstructUI (which would leave
        // the UI half-built and the patches half-applied). A previous transpiler-based attempt crashed
        // the game; this uses only prefixes, fully try/catch wrapped.
        try
        {
            new Harmony("lstwo.NotAzza.WearMultipleOutfits").PatchAll(typeof(Patches));
        }
        catch (Exception e)
        {
            Debug.LogError("[lstwoMODS WearMultipleOutfits] Harmony patch failed: " + e.Message);
        }

        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateToggle(
            "lstwo.WearMultipleOutfits.EnableLayering",
            "Enable Layering (wear multiple outfits, local-only)",
            (b) => LayeringEnabled = b);

        ui.AddSpacer(6);

        ui.CreateLabel(
            "<b>Layer a specific clothing piece</b>\nPick a piece, then \"Add Layer\". " +
            "With layering on it stacks on top of what you wear.");

        ui.AddSpacer(6);

        // Explicit-layering helper (Option B flavour). Built once; options filled in RefreshUI.
        clothingDropdown = ui.CreateDropdown(
            "lstwo.WearMultipleOutfits.ClothingDropdown",
            null,
            defaultItemText: "Loading clothing...");

        ui.AddSpacer(6);

        ui.CreateButton("Add Layer", AddSelectedLayer, "lstwo.WearMultipleOutfits.AddLayer", new Color(0f, 0.35f, 0f));

        ui.AddSpacer(6);

        ui.CreateButton("Clear Extra Layers", ClearExtraLayers, "lstwo.WearMultipleOutfits.ClearLayers", new Color(0.35f, 0.2f, 0f));

        ui.AddSpacer(6);

        ui.CreateButton("Remove All Clothes", RemoveAllClothes, "lstwo.WearMultipleOutfits.RemoveAll", new Color(0.35f, 0f, 0f));

        ui.AddSpacer(6);
    }

    public override void Update() { }

    public override void RefreshUI()
    {
        try
        {
            if (!ClothingManager.Instance)
            {
                return;
            }

            // GetAllClothingReferences() (parameterless) exists in both 0.9.6.5 and live 1.0.0.3.
            var refs = ClothingManager.Instance.GetAllClothingReferences();
            if (refs == null)
            {
                return;
            }

            // Only rebuild the dropdown when the item set size changes (RefreshUI can fire every frame).
            if (refs.Length == lastClothingCount && allClothing.Count == refs.Length)
            {
                return;
            }

            allClothing = refs.ToList();
            lastClothingCount = refs.Length;

            if (clothingDropdown == null)
            {
                return;
            }

            clothingDropdown.ClearOptions();
            var options = new List<Dropdown.OptionData>(allClothing.Count);
            for (int i = 0; i < allClothing.Count; i++)
            {
                options.Add(new Dropdown.OptionData(DescribeClothing(allClothing[i], i)));
            }
            clothingDropdown.AddOptions(options);
            clothingDropdown.value = 0;
            clothingDropdown.RefreshShownValue();
        }
        catch (Exception e)
        {
            Debug.LogError("[lstwoMODS WearMultipleOutfits] RefreshUI failed: " + e.Message);
        }
    }

    // There is no clean display name on ClothingAssetReference (only a sprite icon + guid string),
    // so label entries by slot + short guid + index.
    private static string DescribeClothing(ClothingAssetReference reference, int index)
    {
        if (reference == null)
        {
            return "Item #" + (index + 1);
        }

        // Wobbly Life clothing references carry NO readable display name (only a sprite icon and a
        // GUID), so we label each by its slot + a running number. Pick by trying; the wardrobe's
        // icon is the real visual reference. e.g. "Hat #1", "Top #2", "Bottom #3".
        return reference.selectionType + " #" + (index + 1);
    }

    private CharacterCustomize GetLocalCustomize()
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
        return player.CharacterCustomize;
    }

    // Equip the selected piece. With layering on, the UnattachClothing prefix keeps the previous piece
    // attached so this stacks. The async ClothingAssetReference overload is exactly what the wardrobe UI
    // uses, so behaviour matches in-game equipping.
    private void AddSelectedLayer()
    {
        try
        {
            var customize = GetLocalCustomize();
            if (!customize || clothingDropdown == null)
            {
                return;
            }

            int index = clothingDropdown.value;
            if (index < 0 || index >= allClothing.Count)
            {
                return;
            }

            var reference = allClothing[index];
            if (reference == null)
            {
                return;
            }

            // Overload: SetClothingPiece(ClothingAssetReference, ClothingSelectionType, Action, ClothingPieceData?)
            // exists in 0.9.6.5 and live. selectionType comes from the reference itself.
            customize.SetClothingPiece(reference, reference.selectionType, null, null);
        }
        catch (Exception e)
        {
            Debug.LogError("[lstwoMODS WearMultipleOutfits] AddSelectedLayer failed: " + e.Message);
        }
    }

    // UNDO: drop the orphaned extra layers we created and rebuild a clean 1-per-slot wardrobe from the
    // current save data. RemoveAllClothes alone would leave our orphans visually attached (it only
    // detaches the 4 named slot pieces), so we explicitly unattach the orphans first.
    private void ClearExtraLayers()
    {
        try
        {
            var customize = GetLocalCustomize();
            if (!customize)
            {
                return;
            }

            // Flip intent to "remove" so the UnattachClothing prefix won't skip during cleanup.
            Patches.SetRemoveIntent(customize);
            Patches.CleanupOrphans(customize);

            // Rebuild the clean 4-slot look from the authoritative clothes data.
            var clothesData = customize.GetClothesData();
            customize.SetClothesData(clothesData);
        }
        catch (Exception e)
        {
            Debug.LogError("[lstwoMODS WearMultipleOutfits] ClearExtraLayers failed: " + e.Message);
        }
    }

    private void RemoveAllClothes()
    {
        try
        {
            var customize = GetLocalCustomize();
            if (!customize)
            {
                return;
            }

            Patches.SetRemoveIntent(customize);
            Patches.CleanupOrphans(customize);
            customize.RemoveAllClothes();
        }
        catch (Exception e)
        {
            Debug.LogError("[lstwoMODS WearMultipleOutfits] RemoveAllClothes failed: " + e.Message);
        }
    }

    public static class Patches
    {
        // Per-CharacterCustomize "intent": true == we are mid-equip (layering allowed), false/absent ==
        // remove/clear (always detach). Keyed by instance so other players / teardown are unaffected.
        // Survives the async wardrobe equip callback because it is set by the equip prefix and only
        // cleared by a removal prefix -- not by a postfix.
        private static readonly Dictionary<CharacterCustomize, bool> equipIntent = new();

        // Orphaned ("extra layer") pieces we kept attached, per instance, so we can clean them up on undo.
        private static readonly Dictionary<CharacterCustomize, List<ClothingPiece>> orphans = new();

        // Cached private UnattachClothing(ClothingPiece) MethodInfo for reflected cleanup calls.
        private static MethodInfo unattachMethod;

        public static void SetRemoveIntent(CharacterCustomize customize)
        {
            if (customize)
            {
                equipIntent[customize] = false;
            }
        }

        private static bool IsLocalCustomize(CharacterCustomize customize)
        {
            try
            {
                if (!GameInstance.InstanceExists || !customize)
                {
                    return false;
                }

                var controller = GameInstance.Instance.GetFirstLocalPlayerController();
                if (!controller)
                {
                    return false;
                }

                var character = controller.GetPlayerCharacter();
                if (!character)
                {
                    return false;
                }

                return character.GetPlayerCharacterCustomize() == customize;
            }
            catch
            {
                return false;
            }
        }

        // --- Equip prefixes: mark intent = equip for the LOCAL player when a real piece is incoming. ---

        [HarmonyPatch(typeof(CharacterCustomize), "SetClothingPiece",
            new Type[] { typeof(ClothingSelectionType), typeof(ClothingPiece), typeof(ClothingPieceData?) })]
        [HarmonyPrefix]
        public static void EquipBySlotPrefix(CharacterCustomize __instance, ClothingPiece clothingPiecePrefab)
        {
            try
            {
                // Null incoming piece == this is a removal (RemoveClothing routes here with null) -> intent remove.
                MarkIntent(__instance, clothingPiecePrefab != null);
            }
            catch (Exception e)
            {
                Debug.LogError("[lstwoMODS WearMultipleOutfits] EquipBySlotPrefix failed: " + e.Message);
            }
        }

        [HarmonyPatch(typeof(CharacterCustomize), "SetClothingPiece",
            new Type[] { typeof(ClothingAssetReference), typeof(ClothingSelectionType), typeof(Action<CharacterCustomize, ClothingPiece>), typeof(ClothingPieceData?) })]
        [HarmonyPrefix]
        public static void EquipByRefPrefix(CharacterCustomize __instance, ClothingAssetReference clothingPiecePrefab)
        {
            try
            {
                MarkIntent(__instance, clothingPiecePrefab != null);
            }
            catch (Exception e)
            {
                Debug.LogError("[lstwoMODS WearMultipleOutfits] EquipByRefPrefix failed: " + e.Message);
            }
        }

        private static void MarkIntent(CharacterCustomize customize, bool isEquip)
        {
            if (!customize)
            {
                return;
            }

            // Only ever flag the local player; never alter behaviour for remote characters.
            if (!IsLocalCustomize(customize))
            {
                equipIntent[customize] = false;
                return;
            }

            equipIntent[customize] = isEquip;
        }

        // --- Removal prefixes: always intent = remove (the UNDO path must detach normally). ---

        [HarmonyPatch(typeof(CharacterCustomize), "RemoveClothing")]
        [HarmonyPrefix]
        public static void RemoveClothingPrefix(CharacterCustomize __instance)
        {
            SetRemoveIntent(__instance);
        }

        [HarmonyPatch(typeof(CharacterCustomize), "RemoveAllClothes")]
        [HarmonyPrefix]
        public static void RemoveAllClothesPrefix(CharacterCustomize __instance)
        {
            SetRemoveIntent(__instance);
        }

        // --- The core: skip detaching the previous slot piece during a local equip while layering is on. ---

        [HarmonyPatch(typeof(CharacterCustomize), "UnattachClothing")]
        [HarmonyPrefix]
        public static bool UnattachClothingPrefix(CharacterCustomize __instance, ClothingPiece clothingPieceInstance)
        {
            try
            {
                if (!LayeringEnabled || !__instance || !clothingPieceInstance)
                {
                    return true; // run vanilla detach
                }

                // Only skip when this instance is mid-equip (intent == true). Removal/clear -> detach.
                if (!equipIntent.TryGetValue(__instance, out var isEquip) || !isEquip)
                {
                    return true;
                }

                // Belt-and-braces: never affect remote players.
                if (!IsLocalCustomize(__instance))
                {
                    return true;
                }

                // Keep the piece attached (layered) and remember it as an orphan for later cleanup.
                if (!orphans.TryGetValue(__instance, out var list))
                {
                    list = new List<ClothingPiece>();
                    orphans[__instance] = list;
                }
                if (!list.Contains(clothingPieceInstance))
                {
                    list.Add(clothingPieceInstance);
                }

                return false; // skip vanilla UnattachClothing -> the old piece stays visible
            }
            catch (Exception e)
            {
                Debug.LogError("[lstwoMODS WearMultipleOutfits] UnattachClothingPrefix failed: " + e.Message);
                return true; // on any error, fall back to vanilla behaviour
            }
        }

        // Properly detach the orphan pieces we kept (reflected call into the private UnattachClothing,
        // which returns them to the clothing pool and fires the game's deattach events). Intent must be
        // "remove" before calling so the prefix above does not re-skip them.
        public static void CleanupOrphans(CharacterCustomize customize)
        {
            if (!customize)
            {
                return;
            }

            if (!orphans.TryGetValue(customize, out var list) || list == null)
            {
                return;
            }

            if (unattachMethod == null)
            {
                unattachMethod = typeof(CharacterCustomize).GetMethod("UnattachClothing", Plugin.Flags);
            }

            foreach (var piece in list)
            {
                try
                {
                    if (!piece)
                    {
                        continue;
                    }
                    unattachMethod?.Invoke(customize, new object[] { piece });
                }
                catch (Exception e)
                {
                    Debug.LogError("[lstwoMODS WearMultipleOutfits] CleanupOrphans piece failed: " + e.Message);
                }
            }

            list.Clear();
        }
    }
}

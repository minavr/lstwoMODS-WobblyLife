using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;

using System;
using System.Collections.Generic;
using System.Linq;
using HawkNetworking;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

// (azza) Pet Spawner — AzzaMods parity.
// Spawns pet prefabs directly via NetworkPrefab.SpawnNetworkPrefab (bypassing the
// game's per-player pet-slot limit), then Setup()s each with the local player so
// the built-in PetMovement pathfinding makes them follow. We keep our OWN registry
// (List<Pet>) rather than relying on the game's pet slots, so we can teleport /
// recolour / rename / remove the whole batch.
//
// Spawned pets are session-only (not persisted) — expected for a spawner.
//
// API sources (verified present in BOTH 0.9.6.5 reference and live 1.0.0.3):
//   PetManager.Instance.GetAllPets() -> PetAssetReference[]      (UnitySingleton)
//   PetAssetReference.prefab (AssetReference), GetPetName(), GetGuid()
//   GameInstance.Instance.GetFirstLocalPlayerController()        (UnitySingleton)
//   PlayerController.GetPlayerCharacter().GetPlayerPosition()/GetPlayerForward()
//   PlayerController.networkObject (HawkNetworkBehaviour) -> .GetOwner()/IsServer()
//   NetworkPrefab.SpawnNetworkPrefab(AssetReference, Action<HawkNetworkBehaviour>, Vector3?, Quaternion?, HawkConnection, ...)
//   Pet.Setup(PlayerController), Pet.SetColour(Color), Pet.SetPetName(string), Pet.GetPetMovement()
//   PetMovement.SetPetFollowing(bool), IsPetFollowing(), ServerSetTarget(Vector3)
//   Pet.networkObject.Destroy()  (HawkNetworkObject.Destroy())
//   HawkNetworkManager.DefaultInstance.IsOffline()/IsServer()
public class PetSpawner : BaseHack
{
    public override string Name => "(azza) Pet Spawner";
    public override string Description => "Spawn any pet, in any quantity. Customise colour, name and size, then teleport or remove the whole batch.";
    public override HacksTab HacksTab => Plugin.ExtraHacksTab;

    private const int MinQuantity = 1;
    private const int MaxQuantity = 50;
    private const float MinScalePercent = 20f;
    private const float MaxScalePercent = 400f;
    private const int PetNameMaxLength = 15; // networked cap is ~15 chars

    // Our own registry of pets we spawned. We prune dead/destroyed entries lazily.
    private readonly List<Pet> spawnedPets = new();

    // Catalogue of available pet types (only valid in-world).
    private PetAssetReference[] pets = Array.Empty<PetAssetReference>();

    // UI refs.
    private Dropdown petDropdown;
    private HacksUIHelper.LIBTrio quantityTrio;
    private HacksUIHelper.LIBTrio nameTrio;
    private HacksUIHelper.LIBTrio scaleTrio;
    private Slider colourR;
    private Slider colourG;
    private Slider colourB;
    private Text countLabel;

    private int selectedPetIndex;
    private int populatedPetCount = -1; // catalogue size the dropdown was last built for

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        countLabel = ui.CreateLabel("Spawned Pets: 0", "lstwo.PetSpawner.Count");

        ui.AddSpacer(6);

        // --- Pet type selection ---
        petDropdown = ui.CreateDropdown("lstwo.PetSpawner.PetType", index => selectedPetIndex = index,
            "No pets (enter a world first)", 16, new[] { "No pets (enter a world first)" });

        ui.AddSpacer(6);

        ui.CreateButton("Refresh Pet List", RefreshPetList, "lstwo.PetSpawner.RefreshList", HacksUIHelper.ButtonColor4);

        ui.AddSpacer(6);

        // --- Quantity + Spawn ---
        quantityTrio = ui.CreateLIBTrio("Quantity (1-50)", "lstwo.PetSpawner.Quantity", "1", null, "Spawn");
        quantityTrio.Input.Text = "1";
        quantityTrio.Input.Component.characterValidation = InputField.CharacterValidation.Integer;
        quantityTrio.Button.OnClick = SpawnSelected;

        ui.AddSpacer(6);

        ui.CreateButton("Spawn One Of Each", SpawnOneOfEach, "lstwo.PetSpawner.SpawnEach", HacksUIHelper.ButtonColor4);

        ui.AddSpacer(12);

        // --- Customisation (applied to NEWLY spawned pets, and via "Apply To All Spawned") ---
        ui.CreateLabel("Customisation (applied to new pets)", "lstwo.PetSpawner.CustomHeader");

        ui.AddSpacer(6);

        nameTrio = ui.CreateLIBTrio("Pet Name (max 15)", "lstwo.PetSpawner.Name", "", null, "Apply Name");
        nameTrio.Button.OnClick = ApplyNameToAll;

        ui.AddSpacer(6);

        scaleTrio = ui.CreateLIBTrio("Scale % (20-400)", "lstwo.PetSpawner.Scale", "100", null, "Apply Scale");
        scaleTrio.Input.Text = "100";
        scaleTrio.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        scaleTrio.Button.OnClick = ApplyScaleToAll;

        ui.AddSpacer(6);

        // Colour: RGB sliders (0..1 each). Default white.
        ui.CreateLabel("Colour (R / G / B)", "lstwo.PetSpawner.ColourHeader");
        colourR = ui.CreateSlider("lstwo.PetSpawner.ColourR");
        colourG = ui.CreateSlider("lstwo.PetSpawner.ColourG");
        colourB = ui.CreateSlider("lstwo.PetSpawner.ColourB");
        colourR.minValue = colourG.minValue = colourB.minValue = 0f;
        colourR.maxValue = colourG.maxValue = colourB.maxValue = 1f;
        colourR.value = colourG.value = colourB.value = 1f;

        ui.AddSpacer(6);

        ui.CreateButton("Apply Colour To All", ApplyColourToAll, "lstwo.PetSpawner.ApplyColour", HacksUIHelper.ButtonColor4);

        ui.AddSpacer(6);

        ui.CreateButton("Apply All Customisation To All Spawned", ApplyAllToAll, "lstwo.PetSpawner.ApplyAll", HacksUIHelper.ButtonColor4);

        ui.AddSpacer(12);

        // --- Batch management ---
        ui.CreateToggle("lstwo.PetSpawner.Following", "Following (toggle for all spawned pets)", SetFollowingAll, true);

        ui.AddSpacer(6);

        ui.CreateButton("Teleport All To Me", TeleportAllToMe, "lstwo.PetSpawner.TpAll", HacksUIHelper.ButtonColor4);

        ui.AddSpacer(6);

        ui.CreateButton("Remove All", RemoveAll, "lstwo.PetSpawner.RemoveAll", HacksUIHelper.ButtonColor4);

        ui.AddSpacer(6);

        // Try to populate the catalogue right away (no-op if not in a world yet).
        RefreshPetList();
    }

    public override void Update() { }

    public override void RefreshUI()
    {
        // Keep the catalogue fresh whenever the menu refreshes, and prune dead pets.
        try
        {
            RefreshPetList();
            UpdateCountLabel();
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[lstwoMODS PetSpawner] RefreshUI failed: {ex.Message}");
        }
    }

    // ----------------------------------------------------------------------------
    // Pet catalogue
    // ----------------------------------------------------------------------------

    private void RefreshPetList()
    {
        try
        {
            if (!PetManager.InstanceExists || PetManager.Instance == null)
            {
                return;
            }

            var all = PetManager.Instance.GetAllPets();
            pets = all ?? Array.Empty<PetAssetReference>();

            if (petDropdown == null)
            {
                return;
            }

            // RefreshUI can fire every frame; only rebuild the dropdown when the catalogue size
            // actually changes, otherwise constant ClearOptions/AddOptions makes it unusable.
            if (pets.Length == populatedPetCount)
            {
                return;
            }
            populatedPetCount = pets.Length;

            var options = new List<string>();
            if (pets.Length == 0)
            {
                options.Add("No pets (enter a world first)");
            }
            else
            {
                foreach (var p in pets)
                {
                    string name;
                    try { name = p?.GetPetName(); }
                    catch { name = null; }
                    options.Add(string.IsNullOrEmpty(name) ? "Pet" : name);
                }
            }

            petDropdown.ClearOptions();
            petDropdown.AddOptions(options);

            // Keep selection valid.
            if (selectedPetIndex >= options.Count)
            {
                selectedPetIndex = 0;
            }
            petDropdown.value = selectedPetIndex;
            petDropdown.RefreshShownValue();
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[lstwoMODS PetSpawner] RefreshPetList failed: {ex.Message}");
        }
    }

    // ----------------------------------------------------------------------------
    // Spawning
    // ----------------------------------------------------------------------------

    /// <summary>True when we are the authoritative server (solo/host). Offline solo counts as server.</summary>
    private static bool IsServerSession()
    {
        var manager = HawkNetworkManager.DefaultInstance;
        if (manager == null)
        {
            return false;
        }
        return manager.IsOffline() || manager.IsServer();
    }

    private PlayerController GetLocalPlayer()
    {
        if (!GameInstance.InstanceExists || GameInstance.Instance == null)
        {
            return null;
        }
        return GameInstance.Instance.GetFirstLocalPlayerController();
    }

    private void SpawnSelected()
    {
        try
        {
            if (!int.TryParse(quantityTrio?.Input?.Text?.Trim(), out var quantity))
            {
                quantity = 1;
            }
            quantity = Mathf.Clamp(quantity, MinQuantity, MaxQuantity);

            if (pets.Length == 0)
            {
                RefreshPetList();
                if (pets.Length == 0)
                {
                    Debug.LogWarning("[lstwoMODS PetSpawner] No pets available; enter a world first.");
                    return;
                }
            }

            var index = Mathf.Clamp(selectedPetIndex, 0, pets.Length - 1);
            var petRef = pets[index];
            for (var i = 0; i < quantity; i++)
            {
                SpawnPet(petRef);
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[lstwoMODS PetSpawner] SpawnSelected failed: {ex.Message}");
        }
    }

    private void SpawnOneOfEach()
    {
        try
        {
            if (pets.Length == 0)
            {
                RefreshPetList();
            }

            foreach (var petRef in pets)
            {
                SpawnPet(petRef);
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[lstwoMODS PetSpawner] SpawnOneOfEach failed: {ex.Message}");
        }
    }

    private void SpawnPet(PetAssetReference petRef)
    {
        try
        {
            if (petRef == null || petRef.prefab == null)
            {
                return;
            }

            if (!IsServerSession())
            {
                Debug.LogWarning("[lstwoMODS PetSpawner] Not server/host; pet spawning is server-gated.");
                return;
            }

            var player = GetLocalPlayer();
            if (player == null)
            {
                Debug.LogWarning("[lstwoMODS PetSpawner] No local player; cannot spawn.");
                return;
            }

            var character = player.GetPlayerCharacter();
            if (character == null)
            {
                return;
            }

            // Spawn at the player's feet with a small random XZ offset so a batch fans out.
            var basePos = character.GetPlayerPosition();
            var offset = new Vector3(UnityEngine.Random.Range(-1.5f, 1.5f), 0f, UnityEngine.Random.Range(-1.5f, 1.5f));
            var spawnPos = basePos + offset + character.GetPlayerForward();

            // Owner = local player's connection so the spawned object is owned by us.
            HawkConnection owner = null;
            try
            {
                if (player.networkObject != null)
                {
                    owner = player.networkObject.GetOwner();
                }
            }
            catch
            {
                owner = null;
            }

            // Capture the local player for the async callback.
            var ownerPlayer = player;

            NetworkPrefab.SpawnNetworkPrefab(petRef.prefab, behaviour =>
            {
                try
                {
                    if (behaviour == null)
                    {
                        Debug.LogWarning("[lstwoMODS PetSpawner] Spawn callback got null behaviour.");
                        return;
                    }

                    // The spawned HawkNetworkBehaviour for a pet prefab IS the Pet component
                    // (Pet : HawkNetworkBehaviour). Fall back to GetComponent just in case.
                    var pet = behaviour as Pet ?? behaviour.GetComponent<Pet>();
                    if (pet == null)
                    {
                        Debug.LogWarning("[lstwoMODS PetSpawner] Spawned object is not a Pet.");
                        return;
                    }

                    // Wire petOwner so PetMovement makes it follow automatically.
                    try { pet.Setup(ownerPlayer); }
                    catch (Exception ex) { Debug.LogWarning($"[lstwoMODS PetSpawner] Pet.Setup failed: {ex.Message}"); }

                    // Apply current customisation to the freshly spawned pet.
                    ApplyCustomisation(pet);

                    spawnedPets.Add(pet);
                    UpdateCountLabel();
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[lstwoMODS PetSpawner] Spawn callback failed: {ex.Message}");
                }
            }, spawnPos, null, owner, true, true);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[lstwoMODS PetSpawner] SpawnPet failed: {ex.Message}");
        }
    }

    // ----------------------------------------------------------------------------
    // Customisation
    // ----------------------------------------------------------------------------

    private Color CurrentColour()
    {
        if (colourR == null || colourG == null || colourB == null)
        {
            return Color.white;
        }
        return new Color(colourR.value, colourG.value, colourB.value, 1f);
    }

    private string CurrentName()
    {
        var text = nameTrio?.Input?.Text;
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }
        text = text.Trim();
        if (text.Length == 0)
        {
            return null;
        }
        if (text.Length > PetNameMaxLength)
        {
            text = text.Substring(0, PetNameMaxLength);
        }
        return text;
    }

    private float CurrentScalePercent()
    {
        if (!float.TryParse(scaleTrio?.Input?.Text?.Trim(), out var percent))
        {
            percent = 100f;
        }
        return Mathf.Clamp(percent, MinScalePercent, MaxScalePercent);
    }

    // Applies colour + name + scale (whatever is set) to a single pet.
    private void ApplyCustomisation(Pet pet)
    {
        if (pet == null)
        {
            return;
        }

        try { pet.SetColour(CurrentColour()); }
        catch (Exception ex) { Debug.LogWarning($"[lstwoMODS PetSpawner] SetColour failed: {ex.Message}"); }

        var name = CurrentName();
        if (name != null)
        {
            try { pet.SetPetName(name); }
            catch (Exception ex) { Debug.LogWarning($"[lstwoMODS PetSpawner] SetPetName failed: {ex.Message}"); }
        }

        ApplyScale(pet, CurrentScalePercent());
    }

    // PetMovement never writes scale, so localScale sticks.
    private void ApplyScale(Pet pet, float percent)
    {
        if (pet == null)
        {
            return;
        }
        try
        {
            if (pet.transform != null)
            {
                pet.transform.localScale = Vector3.one * (percent / 100f);
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[lstwoMODS PetSpawner] ApplyScale failed: {ex.Message}");
        }
    }

    private void ApplyColourToAll()
    {
        PruneDead();
        var colour = CurrentColour();
        foreach (var pet in spawnedPets)
        {
            try { pet.SetColour(colour); }
            catch (Exception ex) { Debug.LogWarning($"[lstwoMODS PetSpawner] SetColour (all) failed: {ex.Message}"); }
        }
    }

    private void ApplyNameToAll()
    {
        PruneDead();
        var name = CurrentName();
        if (name == null)
        {
            return;
        }
        foreach (var pet in spawnedPets)
        {
            try { pet.SetPetName(name); }
            catch (Exception ex) { Debug.LogWarning($"[lstwoMODS PetSpawner] SetPetName (all) failed: {ex.Message}"); }
        }
    }

    private void ApplyScaleToAll()
    {
        PruneDead();
        var percent = CurrentScalePercent();
        foreach (var pet in spawnedPets)
        {
            ApplyScale(pet, percent);
        }
    }

    private void ApplyAllToAll()
    {
        PruneDead();
        foreach (var pet in spawnedPets)
        {
            ApplyCustomisation(pet);
        }
    }

    // ----------------------------------------------------------------------------
    // Batch management
    // ----------------------------------------------------------------------------

    private void SetFollowingAll(bool following)
    {
        try
        {
            PruneDead();
            foreach (var pet in spawnedPets)
            {
                try
                {
                    var movement = pet.GetPetMovement();
                    movement?.SetPetFollowing(following);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[lstwoMODS PetSpawner] SetPetFollowing failed: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[lstwoMODS PetSpawner] SetFollowingAll failed: {ex.Message}");
        }
    }

    private void TeleportAllToMe()
    {
        try
        {
            PruneDead();
            var player = GetLocalPlayer();
            if (player == null)
            {
                return;
            }
            var character = player.GetPlayerCharacter();
            if (character == null)
            {
                return;
            }
            var basePos = character.GetPlayerPosition();

            foreach (var pet in spawnedPets)
            {
                try
                {
                    var offset = new Vector3(UnityEngine.Random.Range(-1.5f, 1.5f), 0f, UnityEngine.Random.Range(-1.5f, 1.5f));
                    if (pet.transform != null)
                    {
                        pet.transform.position = basePos + offset;
                    }

                    // Also nudge the pathfinding target so it settles near us.
                    if (IsServerSession())
                    {
                        var movement = pet.GetPetMovement();
                        movement?.ServerSetTarget(basePos);
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[lstwoMODS PetSpawner] Teleport pet failed: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[lstwoMODS PetSpawner] TeleportAllToMe failed: {ex.Message}");
        }
    }

    private void RemoveAll()
    {
        try
        {
            if (!IsServerSession())
            {
                Debug.LogWarning("[lstwoMODS PetSpawner] Not server/host; pet removal is server-gated.");
                return;
            }

            foreach (var pet in spawnedPets)
            {
                try
                {
                    if (pet != null && pet.networkObject != null)
                    {
                        pet.networkObject.Destroy();
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[lstwoMODS PetSpawner] Destroy pet failed: {ex.Message}");
                }
            }

            spawnedPets.Clear();
            UpdateCountLabel();
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[lstwoMODS PetSpawner] RemoveAll failed: {ex.Message}");
        }
    }

    // ----------------------------------------------------------------------------
    // Helpers
    // ----------------------------------------------------------------------------

    // Remove destroyed / null pets from the registry. UnityEngine.Object overloads
    // == null when the underlying object has been destroyed, so this catches those.
    private void PruneDead()
    {
        spawnedPets.RemoveAll(p => p == null);
        UpdateCountLabel();
    }

    private void UpdateCountLabel()
    {
        if (countLabel != null)
        {
            countLabel.text = $"Spawned Pets: {spawnedPets.Count(p => p != null)}";
        }
    }
}

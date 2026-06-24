using System.Collections.Generic;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_WobblyLife.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;
using UniverseLib.UI.Models;

namespace lstwoMODS_WobblyLife.Hacks;

public class PetUnlocker : BaseHack
{
    private List<PetAssetReference> givablePets = new();

    private HacksUIHelper.LDBTrio givePetLDB;
    private HacksUIHelper.LIBTrio petSlotLIB;
    private HacksUIHelper.LIBTrio petNameLIB;

    private ButtonRef petColorApplyBtn;
    private Slider petColorSliderR, petColorSliderG, petColorSliderB;
    private Color newPetColor = Color.white;

    public Color NewPetColor
    {
        get => newPetColor;
        set
        {
            newPetColor = value;
            newPetColor.a = 1;

            if (petColorApplyBtn != null && petColorApplyBtn.GameObject != null)
            {
                var btn = petColorApplyBtn.GameObject.GetComponent<Button>();
                var colors = btn.colors;
                colors.normalColor = newPetColor;
                btn.colors = colors;

                petColorApplyBtn.GameObject.GetComponent<Image>().color = newPetColor;
                petColorApplyBtn.GameObject.GetComponentInChildren<Text>().color = CharacterManager.InvertColor(newPetColor);
            }

            if (petColorSliderR != null)
            {
                petColorSliderR.value = newPetColor.r;
                petColorSliderG.value = newPetColor.g;
                petColorSliderB.value = newPetColor.b;
            }
        }
    }

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateLBBTrio("Unlock / Lock All Pets", "UnlockLockAllPetsLBB", () =>
        {
            var controllerPet = GetControllerPet();

            if (controllerPet == null)
            {
                return;
            }

            foreach (var pet in PetManager.Instance.GetAllPets())
            {
                controllerPet.UnlockPet(pet.prefab);
            }
        }, "Unlock", "UnlockAllPetsButton", () =>
        {
            var controllerPet = GetControllerPet();

            if (controllerPet == null)
            {
                return;
            }

            foreach (var pet in PetManager.Instance.GetAllPets())
            {
                controllerPet.LockPet(pet.prefab);
            }
        }, "Lock", "LockAllPetsButton");

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Give / Equip Pet</b>");

        ui.AddSpacer(6);

        givePetLDB = ui.CreateLDBTrio("Pet Type", "lstwo.PetUnlocker.GivePet", onClick: GiveSelectedPet, buttonText: "Give");

        ui.AddSpacer(6);

        ui.CreateButton("Refresh Pet List", RefreshPetList, "lstwo.PetUnlocker.RefreshPetList");

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Set Active Pet (slot 0-2)</b>");

        ui.AddSpacer(6);

        petSlotLIB = ui.CreateLIBTrio("Active Pet Slot", "lstwo.PetUnlocker.ActiveSlot", "Slot index (0-2)", null, "Set");
        petSlotLIB.Input.Component.characterValidation = InputField.CharacterValidation.Integer;
        petSlotLIB.Button.OnClick = () =>
        {
            var controllerPet = GetControllerPet();

            if (controllerPet == null || !int.TryParse(petSlotLIB.Input.Text, out var slot))
            {
                return;
            }

            slot = Mathf.Clamp(slot, 0, PlayerControllerPet.MaxPets - 1);
            controllerPet.SetActivePet(slot);
        };

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Active Pet Name</b>");

        ui.AddSpacer(6);

        petNameLIB = ui.CreateLIBTrio("Pet Name", "lstwo.PetUnlocker.PetName", "Name (max 15 chars)", null, "Apply");
        petNameLIB.Button.OnClick = () =>
        {
            var activePet = GetActivePet();

            if (!activePet)
            {
                return;
            }

            var name = petNameLIB.Input.Text ?? "";

            if (name.Length > PlayerControllerPet.MaxNameCharacters)
            {
                name = name.Substring(0, PlayerControllerPet.MaxNameCharacters);
            }

            activePet.SetPetName(name);
            activePet.SetPetNameVisible(!string.IsNullOrEmpty(name));
        };

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Active Pet Color</b>");

        ui.AddSpacer(6);

        petColorSliderR = ui.CreateSlider("lstwo.PetUnlocker.petColorSliderR");
        petColorSliderR.onValueChanged.AddListener(SetPetColorR);

        petColorSliderG = ui.CreateSlider("lstwo.PetUnlocker.petColorSliderG");
        petColorSliderG.onValueChanged.AddListener(SetPetColorG);

        petColorSliderB = ui.CreateSlider("lstwo.PetUnlocker.petColorSliderB");
        petColorSliderB.onValueChanged.AddListener(SetPetColorB);

        ui.AddSpacer(6);

        petColorApplyBtn = ui.CreateButton("Apply", () =>
        {
            var activePet = GetActivePet();

            if (activePet)
            {
                activePet.SetColour(NewPetColor);
            }
        }, "lstwo.PetUnlocker.petColorApplyBtn", new(0, .35f, 0));

        ui.AddSpacer(6);
    }

    public override void Update()
    {
    }

    public override void RefreshUI()
    {
        RefreshPetList();

        var activePet = GetActivePet();

        if (activePet)
        {
            NewPetColor = activePet.GetColour();
        }
    }

    private void RefreshPetList()
    {
        if (givePetLDB.Dropdown == null)
        {
            return;
        }

        var pets = PetManager.Instance != null ? PetManager.Instance.GetAllPets() : null;

        givablePets = new List<PetAssetReference>();
        givePetLDB.Dropdown.ClearOptions();

        if (pets != null)
        {
            foreach (var pet in pets)
            {
                if (pet == null)
                {
                    continue;
                }

                givablePets.Add(pet);
                givePetLDB.Dropdown.options.Add(new(pet.GetPetName()));
            }
        }

        givePetLDB.Dropdown.RefreshShownValue();
    }

    private void GiveSelectedPet()
    {
        var controllerPet = GetControllerPet();

        if (controllerPet == null || givablePets == null)
        {
            return;
        }

        var index = givePetLDB.Dropdown.value;

        if (index < 0 || index >= givablePets.Count)
        {
            return;
        }

        var pet = givablePets[index];

        // Give it for free.
        controllerPet.UnlockPet(pet.prefab);

        // Place it into a free slot (or slot 0 if all are full) and make it the active pet.
        var slot = FindFreeSlot(controllerPet);
        controllerPet.SetPetSlot(slot, pet, null);
        controllerPet.SetActivePet(slot);
    }

    private static int FindFreeSlot(PlayerControllerPet controllerPet)
    {
        for (var i = 0; i < PlayerControllerPet.MaxPets; i++)
        {
            if (controllerPet.GetPetInSlot(i) == null)
            {
                return i;
            }
        }

        return 0;
    }

    private static PlayerControllerPet GetControllerPet()
    {
        var player = GameInstance.Instance.GetFirstLocalPlayerController();

        if (!player)
        {
            return null;
        }

        return player.GetPlayerControllerPet();
    }

    private static Pet GetActivePet()
    {
        var controllerPet = GetControllerPet();
        return controllerPet != null ? controllerPet.GetActivePet() : null;
    }

    private void SetPetColorR(float r)
    {
        var color = NewPetColor;
        color.r = r;
        NewPetColor = color;
    }

    private void SetPetColorG(float g)
    {
        var color = NewPetColor;
        color.g = g;
        NewPetColor = color;
    }

    private void SetPetColorB(float b)
    {
        var color = NewPetColor;
        color.b = b;
        NewPetColor = color;
    }

    public override string Name => "Pet Manager";
    public override string Description => "";
    public override HacksTab HacksTab => Plugin.SaveHacksTab;
}

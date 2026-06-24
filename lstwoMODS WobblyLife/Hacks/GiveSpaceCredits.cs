using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

/// <summary>
/// AzzaMods parity: "Give Space Credits".
///
/// Wobbly Life 1.0.0.3 has only ONE currency under the hood — the employment "money" balance
/// (verified: a single `int money` save field; `PlayerControllerEmployment.UpdateMoney(int)` is the
/// only granting path; "CreditsManager" is the end-credits roll, not a wallet). In the Space level the
/// game spends that same money, just presented as "Space Credits".
///
/// So, per the requested design, this mod ONLY acts while the player is in Space: it adds the amount to
/// the money balance (the currency you spend in Space). Outside Space it does nothing, to avoid being a
/// duplicate of the regular Give Money mod.
///
/// In-space detection uses GameInstance.GetActiveLoadScene() (present in the 0.9.6.5 reference) compared
/// to the Space scene value (LoadScene.Space == 10 in 1.0.0.3). The "Space" enum member does NOT exist
/// in the 0.9.6.5 compile reference, so we compare the underlying int (10) rather than the named member.
/// </summary>
public class GiveSpaceCredits : BaseHack
{
    public override string Name => "(azza) Give Space Credits";

    public override string Description =>
        "Adds Space Credits while you are in Space (Wobbly Life uses one money balance; in Space it is " +
        "spent as credits). Does nothing outside Space, so it isn't just a duplicate of Give Money.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    // LoadScene.Space == 10 in build 1.0.0.3.
    private const int SpaceSceneValue = 10;

    private HacksUIHelper.LIBTrio amountLib;
    private Text statusLabel;

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Give Space Credits</b> (only works while in Space)");

        ui.AddSpacer(6);

        amountLib = ui.CreateLIBTrio("Amount", "lstwo.GiveSpaceCredits.Amount", "1000", GiveCredits, "Give Space Credits");
        amountLib.Input.Component.characterValidation = InputField.CharacterValidation.Integer;

        ui.AddSpacer(6);

        statusLabel = ui.CreateLabel("");

        ui.AddSpacer(6);
    }

    private static bool IsInSpace()
    {
        // GetActiveLoadScene() exists in the 0.9.6.5 reference; compare its int value to the Space scene
        // (10) since the LoadScene.Space member was only added in 1.0.0.3.
        return GameInstance.InstanceExists && (int)GameInstance.Instance.GetActiveLoadScene() == SpaceSceneValue;
    }

    private void GiveCredits()
    {
        if (!IsInSpace())
        {
            SetStatus("You are not in Space — no credits added. (Travel to Space first.)");
            return;
        }

        var controller = GameInstance.Instance.GetFirstLocalPlayerController();
        if (controller == null)
        {
            SetStatus("No local player.");
            return;
        }

        var employment = controller.GetPlayerControllerEmployment();
        if (employment == null)
        {
            SetStatus("No employment data on the local player.");
            return;
        }

        if (!int.TryParse(amountLib.Input.Text, out var amount) || amount == 0)
        {
            SetStatus("Enter a non-zero amount.");
            return;
        }

        employment.UpdateMoney(amount);
        SetStatus($"Added {amount} space credits. Balance: {employment.GetLocalMoney()}.");
    }

    public override void RefreshUI()
    {
        if (statusLabel == null) return;

        SetStatus(IsInSpace()
            ? "In Space — ready to add credits."
            : "Not in Space. This mod only adds credits while you are in Space.");
    }

    private void SetStatus(string text)
    {
        if (statusLabel != null)
        {
            statusLabel.text = text;
        }
    }

    public override void Update()
    {
    }
}

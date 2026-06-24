using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

/// <summary>
/// AzzaMods parity stub: "Give Space Credits".
///
/// This feature targets a SEPARATE space/premium currency ("Space Credits") that is distinct from
/// the regular employment money. That currency DOES NOT EXIST in this game build
/// (WobblyLife.GameLibs 0.9.6.5 / runtime 1.0.0.3).
///
/// Verified against the decompiled reference (Game.decompiled.cs, ~185k lines):
///   - ZERO occurrences of credit / currency / wallet / premium / spacecredit / spacemoney.
///   - No Add/Set/Get/Update/Give-Credits method of any kind exists.
///   - enum RewardType { MoneyBag, Money, Clothes, Vehicle, Pet } has NO Credits member.
///   - The persisted save struct PlayerMiscData holds exactly one currency field: `public int money;`.
///   - The only currency-granting path is PlayerControllerEmployment.UpdateMoney(int) (the SAME path
///     the existing "Give Money" mod uses) — that grants regular employment money, NOT space credits.
///   - There is no space-credits balance field to add to, and no space-credits HUD to refresh.
///
/// Because no separate space-credits currency, balance, granting method, or HUD exists in this build,
/// implementing the feature faithfully is impossible. Per the project rule "If something is genuinely
/// not available, DO NOT invent it", this mod ships as an explanatory stub rather than (a) inventing a
/// non-existent API or (b) silently granting normal employment money under a misleading "Space Credits"
/// label (which would just duplicate the existing Give Money mod). No game APIs are called.
/// </summary>
public class GiveSpaceCredits : BaseHack
{
    public override string Name => "(azza) Give Space Credits";

    public override string Description =>
        "Intended to grant a separate Space Credits / premium currency. This game build (1.0.0.3) has no " +
        "such currency — only a single employment Money balance exists — so the feature is not supported here.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Give Space Credits</b>");

        ui.AddSpacer(6);

        ui.CreateLabel(
            "Not supported in this game version (1.0.0.3).\n\n" +
            "A separate \"Space Credits\" / premium currency does not exist in this build: there is no " +
            "credits balance to add to and no credits HUD to refresh. Only the regular employment " +
            "<b>Money</b> currency is present.\n\n" +
            "To add or remove that Money, use the existing <b>Give Money</b> mod instead.");

        ui.AddSpacer(6);
    }

    public override void RefreshUI()
    {
        // Nothing to sync — this is an informational stub with no game state.
    }

    public override void Update()
    {
        // No per-frame behaviour.
    }
}

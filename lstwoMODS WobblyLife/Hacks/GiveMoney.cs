using IngameDebugConsole;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using MikysMods.UI.TabMenus;
using lstwoMODS_Core;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_Core.Hacks;

namespace MikysMods.Hacks;

public class GiveMoney : PlayerBasedHack
{
    public override string Name => "Give Money";

    public override string Description => "Give yourself any Amount of Money!";

    public override HacksTab HacksTab => Plugin.PlayerHacksTab;

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        var giveMoney = ui.CreateLIBTrio("Give Money", "miky.GiveMoney.GiveMoney", "Money to Give", null, "Give");
        giveMoney.Button.OnClick = () =>
        {
            if (TryParseMoney(giveMoney.Input.Text, out var amount))
            {
                _GiveMoney(amount);
            }
        };
        giveMoney.Input.Component.characterValidation = InputField.CharacterValidation.Integer;

        ui.AddSpacer(6);

        ui.CreateLBDuo("Reset Money", "miky.GiveMoney.ResetMoney", ResetMoney, "Reset", "miky.GiveMoney.ResetButton");

        ui.AddSpacer(6);

        var spawnMoney = ui.CreateLIBTrio("Spawn Money Bag", "miky.GiveMoney.SpawnMoney", "Money to Spawn", null, "Give");
        spawnMoney.Button.OnClick = () =>
        {
            if (TryParseMoney(spawnMoney.Input.Text, out var amount))
            {
                SpawnMoney(amount);
            }
        };
        spawnMoney.Input.Component.characterValidation = InputField.CharacterValidation.Integer;

        ui.AddSpacer(6);
    }

    public override void Update() { }

    public override void RefreshUI() { }

    // Parses user input safely. Money is int end-to-end in the game API
    // (UpdateMoney(int), internally clamped to [0, int.MaxValue]); the old
    // int.Parse threw OverflowException for values above ~2.1 billion. Parse
    // as long to detect overflow, then clamp into the Int32 range. Empty or
    // non-numeric input is a silent no-op.
    private static bool TryParseMoney(string text, out int amount)
    {
        amount = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        if (!long.TryParse(text.Trim(), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed))
        {
            return false;
        }

        if (parsed > int.MaxValue) parsed = int.MaxValue;
        else if (parsed < int.MinValue) parsed = int.MinValue;

        amount = (int)parsed;
        return true;
    }

    public void _GiveMoney(int money)
    {
        if (Player == null) return;
        if (!Player.Controller.networkObject.IsOwner()) return;

        Player.Controller.GetPlayerControllerEmployment().UpdateMoney(money);
    }

    public void ResetMoney()
    {
        if (Player == null) return;
        if (!Player.Controller.networkObject.IsOwner()) return;

        Player.Controller.GetPlayerControllerEmployment().UpdateMoney(-Player.Controller.GetPlayerControllerEmployment().GetLocalMoney());
    }

    public void SpawnMoney(int amount)
    {
        RewardManagerInstance.Instance.ServerReward(Player.Controller, RewardType.MoneyBag, amount);
    }
}
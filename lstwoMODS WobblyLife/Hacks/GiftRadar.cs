using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;

namespace MikysMods.Hacks
{
    public class GiftRadar : BaseHack
    {
        public override string Name => "(miky) Gift Radar";
        public override string Description => "Shows all hidden gifts on the map";
        public override HacksTab HacksTab => Plugin.ProgressionTab;

        private bool enabled = false;
        private bool wasShowing = false;

        public override void ConstructUI(GameObject root)
        {
            var ui = new HacksUIHelper(root);
            ui.AddSpacer(6);
            ui.CreateToggle("miky.GiftRadar.Toggle",
                "Show All Gifts on Map", OnToggle, false);
            ui.AddSpacer(6);
        }

        private void OnToggle(bool val)
        {
            enabled = val;

            if (PresentManager.InstanceExists)
            {
                PresentManager.Instance.SetShowAllPresentsOnMinimap(val);
                wasShowing = val;
            }
        }

        public override void Update()
        {
            if (!enabled) return;
            if (!PresentManager.InstanceExists) return;

            // Re-apply if the game turned it off (e.g. scene change)
            if (!PresentManager.Instance.IsShowingAllPresentsOnMinimap())
            {
                PresentManager.Instance.SetShowAllPresentsOnMinimap(true);
            }
        }

        public override void RefreshUI() { }
    }
}

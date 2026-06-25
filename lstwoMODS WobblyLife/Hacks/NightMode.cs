using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MikysMods.Hacks
{
    public class NightMode : BaseHack
    {
        public override string Name => "(miky) Night Mode";
        public override string Description => "Forces night time via the game's DayNightCycle";
        public override HacksTab HacksTab => Plugin.WorldTab;

        private bool enabled = false;
        private DayNightCycle dnc;
        private float savedTime = -1f;

        public override void ConstructUI(GameObject root)
        {
            var ui = new HacksUIHelper(root);
            ui.AddSpacer(6);
            ui.CreateToggle("miky.NightMode.Toggle", "Night Mode", OnToggle, false);
            ui.AddSpacer(6);
        }

        private void OnToggle(bool val)
        {
            enabled = val;
            if (!val && dnc != null && savedTime >= 0f)
            {
                dnc.SetTimeOfDay(savedTime);
                savedTime = -1f;
            }
        }

        public override void Update()
        {
            if (!enabled) return;

            if (dnc == null)
            {
                dnc = Object.FindObjectOfType<DayNightCycle>();
                if (dnc == null) return;
            }

            if (savedTime < 0f)
                savedTime = dnc.GetTimeOfDay();

            // Force midnight — time is likely 0-24 range
            dnc.SetTimeOfDay(0f);
        }

        public override void RefreshUI() { }
    }
}

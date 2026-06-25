using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using UniverseLib.UI.Models;

namespace MikysMods.Hacks
{
    public class SlowMotion : BaseHack
    {
        public override string Name => "(miky) Slow Motion";
        public override string Description => "Controls game time scale";
        public override HacksTab HacksTab => Plugin.WorldTab;

        private bool enabled = false;
        private float timeScale = 0.3f;
        private InputFieldRef scaleInput;

        public override void ConstructUI(GameObject root)
        {
            var ui = new HacksUIHelper(root);
            ui.AddSpacer(6);
            ui.CreateToggle("miky.SlowMo.Toggle", "Slow Motion", OnToggle, false);
            ui.AddSpacer(4);

            var trio = ui.CreateLIBTrio("Time Scale", "miky.SlowMo.Scale", "0.3", OnApplyScale);
            scaleInput = trio.Input;

            ui.AddSpacer(6);
        }

        private void OnApplyScale()
        {
            if (scaleInput != null && float.TryParse(scaleInput.Text, out var val))
                timeScale = Mathf.Clamp(val, 0.01f, 5f);
        }

        private void OnToggle(bool val)
        {
            enabled = val;
            if (!val)
                Time.timeScale = 1f;
        }

        public override void Update()
        {
            if (!enabled) return;
            Time.timeScale = timeScale;
        }

        public override void RefreshUI() { }
    }
}

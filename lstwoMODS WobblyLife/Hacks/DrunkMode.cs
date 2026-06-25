using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;

namespace MikysMods.Hacks
{
    public class DrunkMode : BaseHack
    {
        public override string Name => "(miky) Drunk Mode";
        public override string Description => "Camera wobbles and sways";
        public override HacksTab HacksTab => Plugin.ChaosTab;

        private bool enabled = false;
        private float time = 0f;

        public override void ConstructUI(GameObject root)
        {
            var ui = new HacksUIHelper(root);
            ui.AddSpacer(6);
            ui.CreateToggle("miky.Drunk.Toggle", "Drunk Mode", OnToggle, false);
            ui.AddSpacer(6);
        }

        private void OnToggle(bool val)
        {
            enabled = val;
            if (!val)
                time = 0f;
        }

        public override void Update()
        {
            if (!enabled) return;

            var cam = Camera.main;
            if (cam == null) return;

            time += Time.unscaledDeltaTime;

            float roll = Mathf.Sin(time * 1.1f) * 3f + Mathf.Sin(time * 0.7f) * 2f;
            float pitch = Mathf.Sin(time * 0.9f) * 1.5f + Mathf.Cos(time * 1.3f) * 1f;
            float yaw = Mathf.Sin(time * 0.5f) * 1f;

            cam.transform.localRotation *= Quaternion.Euler(pitch, yaw, roll);
        }

        public override void RefreshUI() { }
    }
}

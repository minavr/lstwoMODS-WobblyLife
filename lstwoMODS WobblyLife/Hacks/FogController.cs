using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using UniverseLib.UI.Models;

namespace MikysMods.Hacks
{
    public class FogController : BaseHack
    {
        public override string Name => "(miky) Fog";
        public override string Description => "Controls scene fog";
        public override HacksTab HacksTab => Plugin.WorldTab;

        private bool enabled = false;
        private float fogDistance = 50f;
        private InputFieldRef distInput;

        private bool origFog;
        private float origFogStart;
        private float origFogEnd;
        private Color origFogColor;
        private FogMode origFogMode;
        private bool saved = false;

        public override void ConstructUI(GameObject root)
        {
            var ui = new HacksUIHelper(root);
            ui.AddSpacer(6);
            ui.CreateToggle("miky.Fog.Toggle", "Enable Fog", OnToggle, false);
            ui.AddSpacer(4);

            var trio = ui.CreateLIBTrio("Fog Distance", "miky.Fog.Distance", "50", OnApplyDistance);
            distInput = trio.Input;

            ui.AddSpacer(6);
        }

        private void OnApplyDistance()
        {
            if (distInput != null && float.TryParse(distInput.Text, out var val))
                fogDistance = Mathf.Clamp(val, 5f, 2000f);
        }

        private void OnToggle(bool val)
        {
            enabled = val;
            if (val)
            {
                if (!saved)
                {
                    origFog = RenderSettings.fog;
                    origFogMode = RenderSettings.fogMode;
                    origFogStart = RenderSettings.fogStartDistance;
                    origFogEnd = RenderSettings.fogEndDistance;
                    origFogColor = RenderSettings.fogColor;
                    saved = true;
                }
            }
            else if (saved)
            {
                RenderSettings.fog = origFog;
                RenderSettings.fogMode = origFogMode;
                RenderSettings.fogStartDistance = origFogStart;
                RenderSettings.fogEndDistance = origFogEnd;
                RenderSettings.fogColor = origFogColor;
                saved = false;
            }
        }

        public override void Update()
        {
            if (!enabled) return;

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 0f;
            RenderSettings.fogEndDistance = fogDistance;
        }

        public override void RefreshUI() { }
    }
}

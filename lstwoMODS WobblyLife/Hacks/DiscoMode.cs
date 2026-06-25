using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MikysMods.Hacks
{
    public class DiscoMode : BaseHack
    {
        public override string Name => "(miky) Disco Mode";
        public override string Description => "Rainbow cycling lights and ambient colors";
        public override HacksTab HacksTab => Plugin.VisualTab;

        private bool enabled = false;
        private float speed = 1f;
        private float hue = 0f;

        private DayNightCycle dnc;
        private Light[] sceneLights;

        private bool saved = false;
        private Color origAmbientSky;
        private Color origAmbientEquator;
        private Color origAmbientGround;
        private float origSunIntensity;
        private Color origSunColor;

        public override void ConstructUI(GameObject root)
        {
            var ui = new HacksUIHelper(root);
            ui.AddSpacer(6);
            ui.CreateToggle("miky.Disco.Toggle", "Disco Mode", OnToggle, false);
            ui.AddSpacer(6);
        }

        private void OnToggle(bool val)
        {
            enabled = val;
            if (val)
            {
                dnc = Object.FindObjectOfType<DayNightCycle>();
                sceneLights = Object.FindObjectsOfType<Light>();

                if (!saved)
                {
                    origAmbientSky = RenderSettings.ambientSkyColor;
                    origAmbientEquator = RenderSettings.ambientEquatorColor;
                    origAmbientGround = RenderSettings.ambientGroundColor;
                    var sun = RenderSettings.sun;
                    if (sun != null)
                    {
                        origSunIntensity = sun.intensity;
                        origSunColor = sun.color;
                    }
                    saved = true;
                }
            }
            else if (saved)
            {
                RenderSettings.ambientSkyColor = origAmbientSky;
                RenderSettings.ambientEquatorColor = origAmbientEquator;
                RenderSettings.ambientGroundColor = origAmbientGround;
                var sun = RenderSettings.sun;
                if (sun != null)
                {
                    sun.intensity = origSunIntensity;
                    sun.color = origSunColor;
                }
                saved = false;
            }
        }

        public override void Update()
        {
            if (!enabled) return;

            hue = (hue + speed * Time.unscaledDeltaTime) % 1f;

            var color = Color.HSVToRGB(hue, 1f, 1f);
            var dimColor = Color.HSVToRGB(hue, 0.7f, 0.5f);

            // Ambient colors cycle
            RenderSettings.ambientSkyColor = dimColor;
            RenderSettings.ambientEquatorColor = color;
            RenderSettings.ambientGroundColor = dimColor;

            // Sun flashes bright with cycling color
            var sun = RenderSettings.sun;
            if (sun != null)
            {
                sun.color = color;
                sun.intensity = 1.5f + Mathf.Sin(hue * Mathf.PI * 6f) * 0.8f;
            }

            // Pulse scene lights
            if (sceneLights != null)
            {
                for (int i = 0; i < sceneLights.Length; i++)
                {
                    var light = sceneLights[i];
                    if (light == null || light == sun) continue;

                    float offset = (hue + i * 0.13f) % 1f;
                    light.color = Color.HSVToRGB(offset, 1f, 1f);
                }
            }
        }

        public override void RefreshUI() { }
    }
}

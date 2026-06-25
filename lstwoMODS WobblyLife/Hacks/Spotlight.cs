using System.Collections.Generic;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;

namespace MikysMods.Hacks
{
    public class Spotlight : BaseHack
    {
        public override string Name => "(miky) Spotlight";
        public override string Description => "Attaches a bright light to the player";
        public override HacksTab HacksTab => Plugin.VisualTab;

        private bool enabled = false;
        private readonly List<GameObject> lights = new List<GameObject>();

        public override void ConstructUI(GameObject root)
        {
            var ui = new HacksUIHelper(root);
            ui.AddSpacer(6);
            ui.CreateToggle("miky.Spotlight.Toggle", "Spotlight (Flashlight)", OnToggle, false);
            ui.AddSpacer(6);
        }

        private void OnToggle(bool val)
        {
            enabled = val;
            if (!val)
                DestroyLights();
        }

        private void DestroyLights()
        {
            foreach (var go in lights)
                if (go != null) Object.Destroy(go);
            lights.Clear();
        }

        public override void Update()
        {
            if (!enabled) return;
            if (!GameInstance.InstanceExists) return;

            foreach (var pc in GameInstance.Instance.GetLocalPlayerControllers())
            {
                var character = pc.GetPlayerCharacter();
                if (character == null) continue;

                var playerTransform = character.transform;
                bool found = false;
                foreach (var go in lights)
                {
                    if (go != null && go.transform.parent == playerTransform)
                    {
                        found = true;
                        // Point spotlight in camera direction
                        var cam = Camera.main;
                        if (cam != null)
                            go.transform.rotation = cam.transform.rotation;
                        break;
                    }
                }

                if (!found)
                {
                    var lightObj = new GameObject("MikySpotlight");
                    lightObj.transform.SetParent(playerTransform);
                    lightObj.transform.localPosition = new Vector3(0f, 1.5f, 0f);

                    var light = lightObj.AddComponent<Light>();
                    light.type = LightType.Spot;
                    light.color = Color.white;
                    light.intensity = 20f;
                    light.range = 80f;
                    light.spotAngle = 25f;
                    light.shadows = LightShadows.Soft;

                    lights.Add(lightObj);
                }
            }
        }

        public override void RefreshUI() { }
    }
}

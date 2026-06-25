using System.Collections.Generic;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MikysMods.Hacks
{
    public class TransparentWalls : BaseHack
    {
        public override string Name => "(miky) Hide Buildings";
        public override string Description => "Hides all buildings and optionally disables collisions";
        public override HacksTab HacksTab => Plugin.VisualTab;

        private const int BuildingLayer = 14;
        private bool hideEnabled = false;
        private bool noCollisionEnabled = false;
        private readonly List<Renderer> hiddenRenderers = new List<Renderer>();
        private readonly List<Collider> disabledColliders = new List<Collider>();

        public override void ConstructUI(GameObject root)
        {
            var ui = new HacksUIHelper(root);
            ui.AddSpacer(6);
            ui.CreateToggle("miky.HideBuildings.Toggle", "Hide Buildings", OnToggleHide, false);
            ui.AddSpacer(4);
            ui.CreateToggle("miky.HideBuildings.NoCollision", "Disable Building Collisions", OnToggleCollision, false);
            ui.AddSpacer(6);
        }

        private void OnToggleHide(bool val)
        {
            hideEnabled = val;
            if (val)
            {
                hiddenRenderers.Clear();
                foreach (var r in Object.FindObjectsOfType<Renderer>())
                {
                    if (r.gameObject.layer != BuildingLayer) continue;
                    r.enabled = false;
                    hiddenRenderers.Add(r);
                }
            }
            else
            {
                foreach (var r in hiddenRenderers)
                    if (r != null) r.enabled = true;
                hiddenRenderers.Clear();
            }
        }

        private void OnToggleCollision(bool val)
        {
            noCollisionEnabled = val;
            if (val)
            {
                disabledColliders.Clear();
                foreach (var col in Object.FindObjectsOfType<Collider>())
                {
                    if (col.gameObject.layer != BuildingLayer) continue;
                    if (col.enabled)
                    {
                        col.enabled = false;
                        disabledColliders.Add(col);
                    }
                }
            }
            else
            {
                foreach (var col in disabledColliders)
                    if (col != null) col.enabled = true;
                disabledColliders.Clear();
            }
        }

        public override void Update() { }
        public override void RefreshUI() { }
    }
}

using System;
using System.Collections.Generic;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MikysMods.Hacks
{
    public class HideProps : BaseHack
    {
        public override string Name => "(miky) Hide Props";
        public override string Description => "Hides combined props meshes (trees, fences, benches, etc.)";
        public override HacksTab HacksTab => Plugin.VisualTab;

        private static readonly string[] PropsKeywords = { "Props", "City" };
        private static readonly string[] ParentKeywords = { "MeshCombineStudio" };

        private readonly List<Renderer> hiddenRenderers = new List<Renderer>();
        private readonly List<Collider> disabledColliders = new List<Collider>();

        public override void ConstructUI(GameObject root)
        {
            var ui = new HacksUIHelper(root);
            ui.AddSpacer(6);
            ui.CreateToggle("miky.HideProps.Toggle", "Hide Props (baked trees, fences...)", OnToggle, false);
            ui.AddSpacer(6);
        }

        private bool ShouldHide(Renderer r)
        {
            var name = r.gameObject.name;

            // Match by name
            foreach (var kw in PropsKeywords)
            {
                if (!string.Equals(name, kw, StringComparison.OrdinalIgnoreCase))
                    continue;

                // Verify it's under a MeshCombineStudio parent
                var parent = r.transform.parent;
                for (int i = 0; i < 4 && parent != null; i++)
                {
                    foreach (var pk in ParentKeywords)
                    {
                        if (parent.name.IndexOf(pk, StringComparison.OrdinalIgnoreCase) >= 0)
                            return true;
                    }
                    parent = parent.parent;
                }
            }

            return false;
        }

        private void OnToggle(bool val)
        {
            if (val)
            {
                hiddenRenderers.Clear();
                disabledColliders.Clear();

                foreach (var r in Object.FindObjectsOfType<Renderer>())
                {
                    if (!ShouldHide(r)) continue;

                    r.enabled = false;
                    hiddenRenderers.Add(r);

                    foreach (var col in r.gameObject.GetComponents<Collider>())
                    {
                        if (col.enabled)
                        {
                            col.enabled = false;
                            disabledColliders.Add(col);
                        }
                    }
                    foreach (var col in r.gameObject.GetComponentsInChildren<Collider>(true))
                    {
                        if (col.enabled)
                        {
                            col.enabled = false;
                            disabledColliders.Add(col);
                        }
                    }
                }

                Plugin.LogSource.LogInfo($"HideProps: hidden {hiddenRenderers.Count} renderers, {disabledColliders.Count} colliders");
            }
            else
            {
                foreach (var r in hiddenRenderers)
                    if (r != null) r.enabled = true;
                foreach (var col in disabledColliders)
                    if (col != null) col.enabled = true;
                hiddenRenderers.Clear();
                disabledColliders.Clear();
            }
        }

        public override void Update() { }
        public override void RefreshUI() { }
    }
}

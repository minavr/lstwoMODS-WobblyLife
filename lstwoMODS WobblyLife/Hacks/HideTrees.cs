using System;
using System.Collections.Generic;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MikysMods.Hacks
{
    public class HideTrees : BaseHack
    {
        public override string Name => "(miky) Hide Some Trees";
        public override string Description => "Hides trees and vegetation by name + shader";
        public override HacksTab HacksTab => Plugin.VisualTab;

        // Name-based keywords
        private static readonly string[] NameKeywords = {
            "tree", "hedge", "LODVegitation", "impostor"
        };

        // Exclude false positives (e.g. "Blueberry Street" contains "tree")
        private static readonly string[] NameExcludes = {
            "street"
        };

        // Shader-based keywords — tree/leaf/wind shaders
        private static readonly string[] ShaderKeywords = {
            "WobblyDiffuseTreeTexture",
            "WobblyDiffuseTreeTextureSwaying",
            "WobblyWindDoubleSidedDiffuseCutoutTexture"
        };

        private readonly List<Renderer> hiddenRenderers = new List<Renderer>();
        private readonly List<Collider> disabledColliders = new List<Collider>();

        public override void ConstructUI(GameObject root)
        {
            var ui = new HacksUIHelper(root);
            ui.AddSpacer(6);
            ui.CreateToggle("miky.HideTrees.Toggle", "Hide Some Trees", OnToggle, false);
            ui.AddSpacer(6);
        }

        private bool NameMatchesKeyword(string name)
        {
            // Check excludes first
            foreach (var ex in NameExcludes)
                if (name.IndexOf(ex, StringComparison.OrdinalIgnoreCase) >= 0)
                    return false;

            foreach (var kw in NameKeywords)
                if (name.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;

            return false;
        }

        private bool ShouldHide(Renderer r)
        {
            // Match by own name
            if (NameMatchesKeyword(r.gameObject.name))
                return true;

            // Match by parent hierarchy (up to 5 levels)
            var parent = r.transform.parent;
            for (int i = 0; i < 5 && parent != null; i++)
            {
                if (NameMatchesKeyword(parent.name))
                    return true;
                parent = parent.parent;
            }

            // Match by shader
            try
            {
                if (r.sharedMaterials != null)
                {
                    foreach (var mat in r.sharedMaterials)
                    {
                        if (mat == null || mat.shader == null) continue;
                        var shaderName = mat.shader.name;
                        foreach (var sk in ShaderKeywords)
                            if (shaderName.IndexOf(sk, StringComparison.OrdinalIgnoreCase) >= 0)
                                return true;
                    }
                }
            }
            catch { }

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

                Plugin.LogSource.LogInfo($"HideTrees: hidden {hiddenRenderers.Count} renderers, {disabledColliders.Count} colliders");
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

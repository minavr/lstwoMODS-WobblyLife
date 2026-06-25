using System.Collections.Generic;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using UniverseLib.UI.Models;
using Object = UnityEngine.Object;

namespace MikysMods.Hacks
{
    public class BouncyWorld : BaseHack
    {
        public override string Name => "(miky) Bouncy World";
        public override string Description => "Makes all surfaces bouncy like trampolines";
        public override HacksTab HacksTab => Plugin.WorldTab;

        private bool enabled = false;
        private float bounciness = 0.8f;
        private InputFieldRef bounceInput;

        private readonly List<ColliderState> modified = new List<ColliderState>();

        private struct ColliderState
        {
            public Collider collider;
            public PhysicMaterial originalMaterial;
        }

        public override void ConstructUI(GameObject root)
        {
            var ui = new HacksUIHelper(root);
            ui.AddSpacer(6);
            ui.CreateToggle("miky.Bouncy.Toggle", "Bouncy World", OnToggle, false);
            ui.AddSpacer(4);

            var trio = ui.CreateLIBTrio("Bounciness", "miky.Bouncy.Value", "0.8", OnApplyBounce);
            bounceInput = trio.Input;

            ui.AddSpacer(6);
        }

        private void OnApplyBounce()
        {
            if (bounceInput != null && float.TryParse(bounceInput.Text, out var val))
                bounciness = Mathf.Clamp(val, 0.1f, 2f);
        }

        private void OnToggle(bool val)
        {
            enabled = val;
            if (val)
            {
                modified.Clear();
                var bouncyMat = new PhysicMaterial("BouncyWorld")
                {
                    bounciness = bounciness,
                    bounceCombine = PhysicMaterialCombine.Maximum,
                    dynamicFriction = 0.3f,
                    staticFriction = 0.3f
                };

                foreach (var col in Object.FindObjectsOfType<Collider>())
                {
                    modified.Add(new ColliderState
                    {
                        collider = col,
                        originalMaterial = col.sharedMaterial
                    });
                    col.sharedMaterial = bouncyMat;
                }

                Plugin.LogSource.LogInfo($"BouncyWorld: modified {modified.Count} colliders (bounciness={bounciness})");
            }
            else
            {
                foreach (var state in modified)
                    if (state.collider != null)
                        state.collider.sharedMaterial = state.originalMaterial;
                modified.Clear();
            }
        }

        public override void Update() { }
        public override void RefreshUI() { }
    }
}

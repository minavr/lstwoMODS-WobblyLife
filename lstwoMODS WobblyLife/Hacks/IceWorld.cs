using System.Collections.Generic;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MikysMods.Hacks
{
    public class IceWorld : BaseHack
    {
        public override string Name => "(miky) Ice World";
        public override string Description => "Zero friction on all surfaces";
        public override HacksTab HacksTab => Plugin.WorldTab;

        private bool enabled = false;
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
            ui.CreateToggle("miky.Ice.Toggle", "Ice World", OnToggle, false);
            ui.AddSpacer(6);
        }

        private void OnToggle(bool val)
        {
            enabled = val;
            if (val)
            {
                modified.Clear();
                var iceMat = new PhysicMaterial("IceWorld")
                {
                    dynamicFriction = 0f,
                    staticFriction = 0f,
                    frictionCombine = PhysicMaterialCombine.Minimum,
                    bounciness = 0f,
                    bounceCombine = PhysicMaterialCombine.Minimum
                };

                foreach (var col in Object.FindObjectsOfType<Collider>())
                {
                    modified.Add(new ColliderState
                    {
                        collider = col,
                        originalMaterial = col.sharedMaterial
                    });
                    col.sharedMaterial = iceMat;
                }

                Plugin.LogSource.LogInfo($"IceWorld: modified {modified.Count} colliders");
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

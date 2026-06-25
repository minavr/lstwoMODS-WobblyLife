using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;

namespace MikysMods.Hacks
{
    public class AntiKnockout : BaseHack
    {
        public override string Name => "(miky) Anti-Knockout";
        public override string Description => "Prevents player knockout";
        public override HacksTab HacksTab => Plugin.WorldTab;

        private bool enabled = false;

        public override void ConstructUI(GameObject root)
        {
            var ui = new HacksUIHelper(root);
            ui.AddSpacer(6);
            ui.CreateToggle("miky.AntiKnockout.Toggle",
                "Anti-Knockout (Lock Ragdoll)", OnToggle, false);
            ui.AddSpacer(6);
        }

        private void OnToggle(bool val)
        {
            enabled = val;
            if (!val && GameInstance.InstanceExists)
            {
                foreach (var pc in GameInstance.Instance.GetLocalPlayerControllers())
                    pc.GetPlayerCharacter()?.GetRagdollController()?.UnlockRagdollState();
            }
        }

        public override void Update()
        {
            if (!enabled) return;
            if (!GameInstance.InstanceExists) return;

            foreach (var pc in GameInstance.Instance.GetLocalPlayerControllers())
                pc.GetPlayerCharacter()?.GetRagdollController()?.LockRagdollState();
        }

        public override void RefreshUI() { }
    }
}

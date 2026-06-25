using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;

namespace MikysMods.Hacks
{
    public class JobAutocompleter : BaseHack
    {
        public override string Name => "(miky) Job Autocompleter";
        public override string Description => "Automatically completes any accepted job";
        public override HacksTab HacksTab => Plugin.ProgressionTab;

        private bool enabled = false;

        public override void ConstructUI(GameObject root)
        {
            var ui = new HacksUIHelper(root);
            ui.AddSpacer(6);
            ui.CreateToggle("miky.JobAutocompleter.Toggle",
                "Job Autocompleter", OnToggle, false);
            ui.AddSpacer(6);
        }

        private void OnToggle(bool val)
        {
            enabled = val;
        }

        public override void Update()
        {
            if (!enabled) return;
            if (!GameInstance.InstanceExists) return;

            foreach (var pc in GameInstance.Instance.GetLocalPlayerControllers())
            {
                var job = pc.GetPlayerControllerEmployment()?.GetActiveJob();
                if (job != null)
                    job.ServerJobCompleted();
            }
        }

        public override void RefreshUI() { }
    }
}

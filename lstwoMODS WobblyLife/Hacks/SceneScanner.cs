using System;
using System.Collections.Generic;
using System.Linq;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;
using UniverseLib.UI;
using UniverseLib.UI.Models;
using Object = UnityEngine.Object;

namespace MikysMods.Hacks
{
    public class SceneScanner : BaseHack
    {
        public override string Name => "(miky) Scene Scanner";
        public override string Description => "Scans scene objects and logs results";
        public override HacksTab HacksTab => Plugin.SandboxTab;

        private Text resultText;
        private InputFieldRef filterInput;

        public override void ConstructUI(GameObject root)
        {
            var ui = new HacksUIHelper(root);
            ui.AddSpacer(6);

            filterInput = ui.CreateInputField("Filter by name (empty = all)...", "miky.SceneScanner.Filter");
            ui.AddSpacer(4);

            ui.CreateButton("Scan by Name", OnScanNames, "miky.SceneScanner.ScanNames", null, 380, 32);
            ui.AddSpacer(4);
            ui.CreateButton("Scan Shaders", OnScanShaders, "miky.SceneScanner.ScanShaders", null, 380, 32);
            ui.AddSpacer(4);
            ui.CreateButton("Scan Layers", OnScanLayers, "miky.SceneScanner.ScanLayers", null, 380, 32);
            ui.AddSpacer(4);
            ui.CreateButton("Detail (name filter required)", OnScanDetail, "miky.SceneScanner.ScanDetail", null, 380, 32);
            ui.AddSpacer(4);
            ui.CreateButton("Scan Nearby (30m, VISIBLE only)", OnScanNearby, "miky.SceneScanner.ScanNearby", null, 380, 32);
            ui.AddSpacer(4);

            resultText = ui.CreateLabel("Results are written to BepInEx log (LogOutput.log)", "miky.SceneScanner.Result", TextAnchor.UpperLeft, Color.white, true, 13);
            UIFactory.SetLayoutElement(resultText.gameObject, 768, 200, 0, 0);
            ui.AddSpacer(6);
        }

        private string GetFilter() => filterInput != null ? filterInput.Text.Trim() : "";

        private Renderer[] GetRenderers(string filter)
        {
            var all = Object.FindObjectsOfType<Renderer>();
            if (string.IsNullOrEmpty(filter))
                return all;
            return all.Where(r => r.gameObject.name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
        }

        private void LogResults(string header, List<string> lines)
        {
            Plugin.LogSource.LogInfo($"=== SCENE SCAN: {header} ===");
            foreach (var line in lines)
                Plugin.LogSource.LogInfo(line);
            Plugin.LogSource.LogInfo($"=== END SCAN ({lines.Count} lines) ===");
            resultText.text = $"Logged {lines.Count} lines. Check BepInEx/LogOutput.log\nSearch for: SCENE SCAN: {header}";
        }

        private void OnScanNames()
        {
            var filter = GetFilter();
            var all = Object.FindObjectsOfType<Renderer>();
            var matching = string.IsNullOrEmpty(filter)
                ? all
                : all.Where(r => r.gameObject.name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();

            var counts = new Dictionary<string, int>();
            foreach (var r in matching)
            {
                var n = r.gameObject.name;
                counts[n] = counts.ContainsKey(n) ? counts[n] + 1 : 1;
            }

            var lines = new List<string>();
            lines.Add($"Total: {all.Length}, match: {matching.Length}, unique: {counts.Count}");
            foreach (var kv in counts.OrderByDescending(kv => kv.Value).Take(100))
                lines.Add($"  {kv.Value}x  {kv.Key}");

            LogResults($"Names (filter='{filter}')", lines);
        }

        private void OnScanShaders()
        {
            try
            {
                var filter = GetFilter();
                var matching = GetRenderers(filter);

                var counts = new Dictionary<string, int>();
                foreach (var r in matching)
                {
                    try
                    {
                        if (r == null || r.sharedMaterials == null) continue;
                        foreach (var mat in r.sharedMaterials)
                        {
                            if (mat == null || mat.shader == null) continue;
                            var s = mat.shader.name;
                            counts[s] = counts.ContainsKey(s) ? counts[s] + 1 : 1;
                        }
                    }
                    catch { }
                }

                var lines = new List<string>();
                lines.Add($"Shaders on {matching.Length} renderers (filter='{filter}')");
                foreach (var kv in counts.OrderByDescending(kv => kv.Value).Take(60))
                    lines.Add($"  {kv.Value}x  {kv.Key}");

                LogResults($"Shaders (filter='{filter}')", lines);
            }
            catch (Exception ex)
            {
                Plugin.LogSource.LogError($"Shader scan failed: {ex.Message}\n{ex.StackTrace}");
                resultText.text = $"Error: {ex.Message}. Check log.";
            }
        }

        private void OnScanLayers()
        {
            var filter = GetFilter();
            var matching = GetRenderers(filter);

            var counts = new Dictionary<string, int>();
            foreach (var r in matching)
            {
                var l = $"[{r.gameObject.layer}] {LayerMask.LayerToName(r.gameObject.layer)}";
                counts[l] = counts.ContainsKey(l) ? counts[l] + 1 : 1;
            }

            var lines = new List<string>();
            lines.Add($"Layers on {matching.Length} renderers (filter='{filter}')");
            foreach (var kv in counts.OrderByDescending(kv => kv.Value).Take(40))
                lines.Add($"  {kv.Value}x  {kv.Key}");

            LogResults($"Layers (filter='{filter}')", lines);
        }

        private void OnScanDetail()
        {
            var filter = GetFilter();
            if (string.IsNullOrEmpty(filter))
            {
                resultText.text = "Enter a name filter first";
                return;
            }

            var matching = GetRenderers(filter);
            var lines = new List<string>();
            lines.Add($"Detail for {matching.Length} renderers matching '{filter}'");

            foreach (var r in matching.Take(80))
            {
                try
                {
                    var parent = r.transform.parent != null ? r.transform.parent.name : "(root)";
                    var shader = "?";
                    try { shader = r.sharedMaterial?.shader?.name ?? "?"; } catch { }
                    var layer = LayerMask.LayerToName(r.gameObject.layer);
                    lines.Add($"  {r.gameObject.name}  |  parent: {parent}  |  shader: {shader}  |  layer: {layer}");
                }
                catch { }
            }

            LogResults($"Detail (filter='{filter}')", lines);
        }

        private void OnScanNearby()
        {
            if (!GameInstance.InstanceExists)
            {
                resultText.text = "No game instance";
                return;
            }

            Vector3 playerPos = Vector3.zero;
            try
            {
                var pc = GameInstance.Instance.GetFirstLocalPlayerController();
                if (pc != null)
                    playerPos = pc.GetPlayerCharacter().transform.position;
            }
            catch { }

            float radius = 30f;
            var all = Object.FindObjectsOfType<Renderer>();
            var nearby = all.Where(r =>
            {
                if (r == null || !r.enabled) return false; // only VISIBLE renderers
                return Vector3.Distance(r.transform.position, playerPos) <= radius;
            }).ToArray();

            var lines = new List<string>();
            lines.Add($"Visible renderers within {radius}m of player: {nearby.Length}");

            // Build full parent path (up to 4 levels)
            foreach (var r in nearby.OrderBy(r => Vector3.Distance(r.transform.position, playerPos)).Take(120))
            {
                try
                {
                    var dist = Vector3.Distance(r.transform.position, playerPos);
                    var shader = "?";
                    try { shader = r.sharedMaterial?.shader?.name ?? "?"; } catch { }
                    var layer = LayerMask.LayerToName(r.gameObject.layer);

                    // Build parent chain
                    var parents = new List<string>();
                    var p = r.transform.parent;
                    for (int i = 0; i < 4 && p != null; i++)
                    {
                        parents.Add(p.name);
                        p = p.parent;
                    }
                    var parentChain = parents.Count > 0 ? string.Join(" > ", parents) : "(root)";

                    lines.Add($"  [{dist:F0}m] {r.gameObject.name}  |  parents: {parentChain}  |  shader: {shader}  |  layer: {layer}");
                }
                catch { }
            }

            LogResults("Nearby (visible, 30m)", lines);
        }

        public override void Update() { }
        public override void RefreshUI() { }
    }
}

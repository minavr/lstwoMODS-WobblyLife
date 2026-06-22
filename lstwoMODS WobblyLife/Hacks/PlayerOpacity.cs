using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_WobblyLife.UI.TabMenus;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

/// <summary>
/// AzzaMods "Player Opacity and Visibility" parity.
///
/// Adjust the transparency of the selected player's character, from fully opaque
/// (100%) to fully invisible (0%). Includes a quick "Invisible" toggle and a
/// "Reset (100%)" button.
///
/// HOW IT WORKS / RESEARCH NOTES:
/// - We reach the character's visible renderers via
///   Player.Character.GetComponentsInChildren&lt;Renderer&gt;(true). The PlayerCharacter
///   GameObject hosts CharacterCustomize ([RequireComponent]) whose SkinnedMeshRenderer
///   (the wobbly body) plus all clothing-piece renderers live under that hierarchy,
///   so a single GetComponentsInChildren sweep captures body + clothes + LODs.
/// - The game DOES NOT expose a clean per-player opacity/visibility API. The closest
///   thing, CharacterCustomize.SetCurrentRenderCutOff(float) (used by the camera
///   "character cutoff" feature), is a dissolve/clip effect tied to the camera, not a
///   general alpha fade, so we do not rely on it. We implement opacity ourselves on
///   the renderers.
/// - Wobbly Life's character shader is a custom (toon-ish) shader that is opaque by
///   default; a plain colour-alpha change is ignored while the material renders in
///   opaque mode. So for partial opacity we (best-effort, fully guarded) flip each
///   material into a transparent render mode (the Unity Standard-shader recipe:
///   _Mode/_SrcBlend/_DstBlend/_ZWrite/keywords/renderQueue) and set the colour alpha
///   on whatever main colour property the shader exposes. We cache the exact original
///   material state so Reset restores it byte-for-byte.
/// - For the fully-invisible end (0%) we simply disable the renderers
///   (Renderer.enabled = false). That is the cleanest, guaranteed-restorable way to
///   make a character vanish regardless of shader, and avoids leaving anyone stuck in
///   a half-broken transparent state.
/// - We operate on renderer.materials (per-renderer INSTANCED copies), never on
///   sharedMaterials, so other players / world objects are never affected.
///
/// REPLICATION: This is LOCAL-COSMETIC only. The change is applied to renderer
/// materials on this client; the game has no networked per-player visibility hook we
/// can drive here, so other players will still see the target at normal opacity.
/// </summary>
public class PlayerOpacity : PlayerBasedHack
{
    public override string Name => "(azza) Player Opacity";

    public override string Description =>
        "Adjust the transparency of the selected player's character, " +
        "from fully opaque to fully invisible. Local-cosmetic only.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    // Candidate main-colour shader properties, in priority order. Wobbly Life custom
    // shaders and Unity built-ins use various names; we fade whichever exists.
    private static readonly string[] ColorProperties =
    {
        "_Color", "_BaseColor", "_Colour", "_BaseColour", "_TintColor", "_MainColor", "_Tint"
    };

    // 0..100 opacity percentage. 100 = fully opaque (default), 0 = fully invisible.
    private float opacityPercent = 100f;

    // Per-character cache so we don't re-instantiate materials every frame (which would
    // leak) and so we can restore the exact original state. Keyed by character instance id.
    private int cachedCharacterId;
    private readonly List<RendererState> cachedStates = new();

    // Last selected player, so RefreshUI only resets when the SELECTION actually changes
    // (RefreshUI fires every frame for PlayerBasedHacks; an unconditional reset would snap
    // the slider back to 100% every frame and never hold a value).
    private PlayerController lastPlayerController;

    // UI
    private Slider opacitySlider;
    private Toggle invisibleToggle;
    private Text valueLabel;

    // Re-entrancy / suppression guards for UI callbacks.
    private bool suppressCallbacks;

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        valueLabel = ui.CreateLabel("Opacity: 100%", "lstwo.PlayerOpacity.ValueLabel");

        opacitySlider = ui.CreateSlider("lstwo.PlayerOpacity.OpacitySlider");
        opacitySlider.minValue = 0f;
        opacitySlider.maxValue = 100f;
        opacitySlider.wholeNumbers = false;
        opacitySlider.value = 100f;
        opacitySlider.onValueChanged.AddListener(value =>
        {
            try
            {
                if (suppressCallbacks)
                {
                    return;
                }

                SetOpacity(value, updateSlider: false);
            }
            catch (Exception e)
            {
                Plugin.LogSource.LogError($"[lstwoMODS PlayerOpacity] slider error: {e}");
            }
        });

        ui.AddSpacer(4);

        invisibleToggle = ui.CreateToggle("lstwo.PlayerOpacity.Invisible", "Invisible (0%)", b =>
        {
            try
            {
                if (suppressCallbacks)
                {
                    return;
                }

                SetOpacity(b ? 0f : 100f, updateSlider: true);
            }
            catch (Exception e)
            {
                Plugin.LogSource.LogError($"[lstwoMODS PlayerOpacity] invisible toggle error: {e}");
            }
        }, false);

        ui.AddSpacer(4);

        ui.CreateButton("Reset (100%)", () =>
        {
            try
            {
                SetOpacity(100f, updateSlider: true);
            }
            catch (Exception e)
            {
                Plugin.LogSource.LogError($"[lstwoMODS PlayerOpacity] reset error: {e}");
            }
        }, "lstwo.PlayerOpacity.Reset");

        ui.AddSpacer(6);
    }

    public override void RefreshUI()
    {
        // RefreshUI fires every frame for PlayerBasedHacks, so only act when the SELECTED player
        // actually changes — otherwise an unconditional reset would snap the slider back to 100%
        // every frame. On a real change, restore the previous character (so it isn't left
        // transparent) and reset the UI to 100% for the newly selected player.
        try
        {
            var current = Player?.Controller;
            if (ReferenceEquals(current, lastPlayerController))
            {
                return;
            }

            RestoreCached();
            cachedStates.Clear();
            cachedCharacterId = 0;
            lastPlayerController = current;

            try
            {
                suppressCallbacks = true;
                opacityPercent = 100f;
                if (opacitySlider != null)
                {
                    opacitySlider.value = 100f;
                }
                if (invisibleToggle != null)
                {
                    invisibleToggle.isOn = false;
                }
                UpdateValueLabel();
            }
            finally
            {
                suppressCallbacks = false;
            }
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError($"[lstwoMODS PlayerOpacity] RefreshUI error: {e}");
        }
    }

    // Restore every cached renderer/material to its original opaque state — used when switching
    // away from a player so a previous character is never left transparent.
    private void RestoreCached()
    {
        foreach (var state in cachedStates)
        {
            if (state?.Renderer == null)
            {
                continue;
            }
            try
            {
                state.Renderer.enabled = state.OriginalEnabled;
                foreach (var matState in state.Materials)
                {
                    matState?.RestoreOriginal();
                }
            }
            catch (Exception e)
            {
                Plugin.LogSource.LogError($"[lstwoMODS PlayerOpacity] RestoreCached error: {e}");
            }
        }
    }

    public override void Update()
    {
        // Apply each frame to the CURRENT character (cheap once cached), re-resolving
        // renderers when the character changes (e.g. respawn) so opacity sticks and we
        // never leave a respawned body half-transparent.
        try
        {
            // In the AzzaLike tab there's no player dropdown, so default to the local player
            // (solo: fade yourself). Re-resolve if the cached controller was destroyed (respawn).
            if ((Player == null || Player.Controller == null) && GameInstance.InstanceExists)
            {
                var c = GameInstance.Instance.GetFirstLocalPlayerController();
                if (c)
                {
                    var r = new PlayerRef();
                    r.SetPlayerController(c);
                    Player = r;
                }
            }

            if (Player == null)
            {
                return;
            }

            var character = Player.Character;

            if (character == null)
            {
                return;
            }

            var id = character.GetInstanceID();

            if (id != cachedCharacterId || cachedStates.Count == 0)
            {
                ResolveRenderers(character, id);
            }

            ApplyOpacity();
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError($"[lstwoMODS PlayerOpacity] Update error: {e}");
        }
    }

    private void SetOpacity(float percent, bool updateSlider)
    {
        opacityPercent = Mathf.Clamp(percent, 0f, 100f);

        suppressCallbacks = true;

        try
        {
            if (updateSlider && opacitySlider != null)
            {
                opacitySlider.value = opacityPercent;
            }

            if (invisibleToggle != null)
            {
                invisibleToggle.isOn = opacityPercent <= 0.01f;
            }

            UpdateValueLabel();
        }
        finally
        {
            suppressCallbacks = false;
        }

        // Apply immediately as well (Update() will also keep it applied).
        if (Player?.Character != null)
        {
            var id = Player.Character.GetInstanceID();

            if (id != cachedCharacterId || cachedStates.Count == 0)
            {
                ResolveRenderers(Player.Character, id);
            }

            ApplyOpacity();
        }
    }

    private void UpdateValueLabel()
    {
        if (valueLabel != null)
        {
            valueLabel.text = $"Opacity: {Mathf.RoundToInt(opacityPercent)}%";
        }
    }

    /// <summary>
    /// Resolve and cache the character's renderers + their original material state.
    /// Uses renderer.materials (instanced copies) so sharedMaterials are never touched.
    /// </summary>
    private void ResolveRenderers(PlayerCharacter character, int id)
    {
        cachedStates.Clear();
        cachedCharacterId = id;

        var renderers = character.GetComponentsInChildren<Renderer>(true);

        foreach (var renderer in renderers)
        {
            if (renderer == null)
            {
                continue;
            }

            // Skip particle/trail/line renderers etc. We only care about the visible
            // body and clothing meshes.
            if (!(renderer is SkinnedMeshRenderer) && !(renderer is MeshRenderer))
            {
                continue;
            }

            try
            {
                var state = new RendererState
                {
                    Renderer = renderer,
                    OriginalEnabled = renderer.enabled
                };

                // Instanced materials for this renderer (never sharedMaterials).
                var mats = renderer.materials;

                foreach (var mat in mats)
                {
                    if (mat == null)
                    {
                        state.Materials.Add(null);
                        continue;
                    }

                    state.Materials.Add(new MaterialState(mat));
                }

                cachedStates.Add(state);
            }
            catch (Exception e)
            {
                Plugin.LogSource.LogError($"[lstwoMODS PlayerOpacity] ResolveRenderers error on {renderer.name}: {e}");
            }
        }
    }

    private void ApplyOpacity()
    {
        var alpha = Mathf.Clamp01(opacityPercent / 100f);
        var fullyInvisible = alpha <= 0.001f;
        var fullyOpaque = alpha >= 0.999f;

        foreach (var state in cachedStates)
        {
            var renderer = state.Renderer;

            if (renderer == null)
            {
                continue;
            }

            try
            {
                if (fullyInvisible)
                {
                    // Cleanest invisibility: disable the renderer entirely. Fully
                    // reversible and shader-independent.
                    renderer.enabled = false;
                    continue;
                }

                // Visible (full or partial): make sure the renderer is on again.
                renderer.enabled = state.OriginalEnabled;

                if (fullyOpaque)
                {
                    // Restore exact original material state.
                    foreach (var matState in state.Materials)
                    {
                        matState?.RestoreOriginal();
                    }
                }
                else
                {
                    // Partial: switch to transparent render mode (best-effort) and set
                    // colour alpha.
                    foreach (var matState in state.Materials)
                    {
                        matState?.ApplyAlpha(alpha);
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.LogSource.LogError($"[lstwoMODS PlayerOpacity] ApplyOpacity error: {e}");
            }
        }
    }

    private class RendererState
    {
        public Renderer Renderer;
        public bool OriginalEnabled;
        public readonly List<MaterialState> Materials = new();
    }

    /// <summary>
    /// Caches the original state of a single (instanced) material and can fade it to a
    /// transparent render mode or restore it exactly.
    /// </summary>
    private class MaterialState
    {
        private readonly Material material;
        private readonly string colorProp;        // null if shader has no usable colour prop
        private readonly Color originalColor;
        private readonly bool hadColor;

        private readonly int originalRenderQueue;
        private readonly bool hadMode;
        private readonly float originalMode;
        private readonly bool hadSrcBlend;
        private readonly int originalSrcBlend;
        private readonly bool hadDstBlend;
        private readonly int originalDstBlend;
        private readonly bool hadZWrite;
        private readonly int originalZWrite;
        private readonly bool hadAlphaTest;
        private readonly bool hadAlphaBlend;
        private readonly bool hadAlphaPremultiply;

        public MaterialState(Material material)
        {
            this.material = material;

            originalRenderQueue = material.renderQueue;

            // Find a usable main colour property.
            foreach (var prop in ColorProperties)
            {
                if (material.HasProperty(prop))
                {
                    colorProp = prop;
                    originalColor = material.GetColor(prop);
                    hadColor = true;
                    break;
                }
            }

            // Cache Standard-shader transparency state so we can restore exactly.
            if (material.HasProperty("_Mode"))
            {
                hadMode = true;
                originalMode = material.GetFloat("_Mode");
            }

            if (material.HasProperty("_SrcBlend"))
            {
                hadSrcBlend = true;
                originalSrcBlend = material.GetInt("_SrcBlend");
            }

            if (material.HasProperty("_DstBlend"))
            {
                hadDstBlend = true;
                originalDstBlend = material.GetInt("_DstBlend");
            }

            if (material.HasProperty("_ZWrite"))
            {
                hadZWrite = true;
                originalZWrite = material.GetInt("_ZWrite");
            }

            hadAlphaTest = material.IsKeywordEnabled("_ALPHATEST_ON");
            hadAlphaBlend = material.IsKeywordEnabled("_ALPHABLEND_ON");
            hadAlphaPremultiply = material.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON");
        }

        public void ApplyAlpha(float alpha)
        {
            if (material == null)
            {
                return;
            }

            // Flip into transparent render mode (Unity Standard-shader recipe). Guarded
            // by HasProperty so it is harmless on shaders that lack these knobs; for
            // those, the colour-alpha set below is the only effect (and may be a no-op
            // if the shader ignores alpha, in which case the 0% path still hides it).
            if (hadMode)
            {
                material.SetFloat("_Mode", 3f); // 3 = Transparent
            }

            if (material.HasProperty("_SrcBlend"))
            {
                material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            }

            if (material.HasProperty("_DstBlend"))
            {
                material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            }

            if (material.HasProperty("_ZWrite"))
            {
                material.SetInt("_ZWrite", 0);
            }

            material.DisableKeyword("_ALPHATEST_ON");
            material.EnableKeyword("_ALPHABLEND_ON");
            material.DisableKeyword("_ALPHAPREMULTIPLY_ON");

            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;

            if (hadColor)
            {
                var c = material.GetColor(colorProp);
                c.a = alpha;
                material.SetColor(colorProp, c);
            }
        }

        public void RestoreOriginal()
        {
            if (material == null)
            {
                return;
            }

            if (hadColor)
            {
                material.SetColor(colorProp, originalColor);
            }

            if (hadMode)
            {
                material.SetFloat("_Mode", originalMode);
            }

            if (hadSrcBlend)
            {
                material.SetInt("_SrcBlend", originalSrcBlend);
            }

            if (hadDstBlend)
            {
                material.SetInt("_DstBlend", originalDstBlend);
            }

            if (hadZWrite)
            {
                material.SetInt("_ZWrite", originalZWrite);
            }

            SetKeyword("_ALPHATEST_ON", hadAlphaTest);
            SetKeyword("_ALPHABLEND_ON", hadAlphaBlend);
            SetKeyword("_ALPHAPREMULTIPLY_ON", hadAlphaPremultiply);

            material.renderQueue = originalRenderQueue;
        }

        private void SetKeyword(string keyword, bool enabled)
        {
            if (enabled)
            {
                material.EnableKeyword(keyword);
            }
            else
            {
                material.DisableKeyword(keyword);
            }
        }
    }
}

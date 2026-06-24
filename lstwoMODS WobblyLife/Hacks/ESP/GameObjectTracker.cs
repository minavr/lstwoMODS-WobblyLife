using System.Collections.Generic;
using UnityEngine;

namespace lstwoMODS_WobblyLife.Hacks.ESP;

public class GameObjectTracker
{
    public bool draw = false;
    public bool drawText = false;
    public bool drawBoxes = false;
    public bool drawLines = false;

    // Max ESP Distance cutoff. When > 0, objects farther than this from the
    // local player (or fallback camera) are skipped entirely (box/line/text).
    // Note: this is also the divisor for the distance->HSV gradient.
    public float maxDistance = 300f;

    // Custom ESP color. When useCustomColor is true, boxes AND lines draw in
    // customColor instead of Color.white / the distance-HSV gradient.
    public bool useCustomColor = false;
    public Color customColor = Color.white;

    public List<GameObject> trackedObjects = new();
    
    protected Dictionary<GameObject, Bounds> objectBoundsCache = new();
    protected Camera mainCamera;
    protected Rigidbody playerHipRb;
    
    // Resolve the line-drawing material lazily and null-safely. The legacy
    // built-in "Unlit/Color" shader can be stripped/renamed by a Unity engine
    // upgrade (Wobbly Life 1.* "Space Update"), making Shader.Find return null.
    // An eager `new Material(null)` here threw inside ESPManager's static ctor and
    // permanently faulted the whole ESP type (flooding the log on every spawn).
    private static readonly string[] LineShaderCandidates =
    {
        "Hidden/Internal-Colored", // engine-guaranteed, ideal for GL line drawing
        "Unlit/Color",
        "Sprites/Default",
        "Legacy Shaders/Diffuse"
    };

    private static Material _sharedLineMaterial;
    private static bool _lineMaterialResolved;

    protected Material lineMaterial => GetLineMaterial();

    private static Material GetLineMaterial()
    {
        if (_lineMaterialResolved)
        {
            return _sharedLineMaterial; // may be null; callers guard
        }
        _lineMaterialResolved = true;

        Shader shader = null;
        foreach (var name in LineShaderCandidates)
        {
            shader = Shader.Find(name);
            if (shader != null)
            {
                break;
            }
        }

        if (shader == null)
        {
            Debug.LogWarning("[lstwoMODS ESP] No usable line shader found; ESP lines/boxes disabled. Tried: "
                             + string.Join(", ", LineShaderCandidates));
            return null;
        }

        _sharedLineMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        _sharedLineMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        _sharedLineMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        _sharedLineMaterial.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
        _sharedLineMaterial.SetInt("_ZWrite", 0);
        return _sharedLineMaterial;
    }

    public virtual void RefreshCache()
    {
        playerHipRb = GameInstance.Instance.GetFirstLocalPlayerController().GetPlayerCharacter().GetHipRigidbody();
        mainCamera = Camera.main;
        objectBoundsCache.Clear();
        
        foreach (var obj in trackedObjects)
        {
            RefreshCacheForObject(obj);
        }
    }

    public virtual void RefreshCacheForObject(GameObject obj)
    {
        if (!obj)
        {
            return;
        }
            
        var meshFilter = obj.GetComponent<MeshFilter>();
        var bounds = meshFilter && meshFilter.sharedMesh && meshFilter.sharedMesh.isReadable && meshFilter.sharedMesh.bounds.extents.magnitude != 0 ? meshFilter.sharedMesh.bounds : new Bounds(Vector3.zero, Vector3.one);
        objectBoundsCache[obj] = bounds;
    }

    public virtual void AddTrackedObject(GameObject obj)
    {
        if (trackedObjects.Contains(obj))
        {
            return;
        }
        
        trackedObjects.Add(obj);
        RefreshCacheForObject(obj);
    }

    public virtual void RemoveTrackedObject(GameObject obj)
    {
        if (!trackedObjects.Contains(obj) && !objectBoundsCache.ContainsKey(obj))
        {
            return;
        }
        
        trackedObjects.Remove(obj);
        objectBoundsCache.Remove(obj);
    }

    public virtual void DrawGUI()
    {
        if (!draw || !ESPManager.draw || Event.current.type != EventType.Repaint || !mainCamera)
        {
            return;
        }

        var refPos = GetReferencePosition();

        foreach (var obj in trackedObjects)
        {
            if (!obj)
            {
                continue;
            }

            var worldPos = obj.transform.position;

            if (IsBeyondMaxDistance(refPos, worldPos))
            {
                continue;
            }

            var screenPos = mainCamera.WorldToScreenPoint(worldPos);

            if (!(screenPos.z > 0))
            {
                continue;
            }

            screenPos.y = Screen.height - screenPos.y;

            if (drawText)
            {
                DrawText(screenPos, $"{obj.name}\n{worldPos.x}, {worldPos.y}, {worldPos.z}");
            }
        }
    }

    // Reference position the gradient/distance-cutoff measure from: the local
    // player's hip if available, otherwise the rendering camera. Null-safe.
    protected Vector3 GetReferencePosition()
    {
        if (playerHipRb)
        {
            return playerHipRb.transform.position;
        }
        return mainCamera ? mainCamera.transform.position : Vector3.zero;
    }

    protected bool IsBeyondMaxDistance(Vector3 refPos, Vector3 worldPos)
    {
        return maxDistance > 0f && Vector3.Distance(refPos, worldPos) > maxDistance;
    }

    public virtual void DrawGL()
    {
        if (!draw || !ESPManager.draw || !mainCamera || !GameInstance.InstanceExists || !GameInstance.Instance.GetGamemode())
        {
            return;
        }
        
        var refPos = GetReferencePosition();
        var gradientDivisor = maxDistance > 0f ? maxDistance : 300f;

        foreach (var obj in trackedObjects)
        {
            if (!obj)
            {
                continue;
            }

            var worldPos = obj.transform.position;

            if (IsBeyondMaxDistance(refPos, worldPos))
            {
                continue;
            }

            if (drawBoxes && objectBoundsCache.TryGetValue(obj, out var bounds))
            {
                DrawBox(obj, bounds, useCustomColor ? customColor : Color.white);
            }

            if (drawLines)
            {
                var lineColor = useCustomColor
                    ? customColor
                    : Color.HSVToRGB(Mathf.Clamp01(Vector3.Distance(worldPos, refPos) / gradientDivisor), 1f, 1f);
                DrawLine(refPos, worldPos, lineColor);
            }
        }
    }
    
    protected virtual void DrawText(Vector3 screenPos, string text)
    {
        GUI.Label(new(screenPos.x, screenPos.y, 200, 20), text, ESPManager.style);
    }

    protected virtual void DrawBox(GameObject obj, Bounds bounds, Color color)
    {
        var corners = new Vector3[8];
        var ext = bounds.extents;
        var t = obj.transform;
        corners[0] = t.TransformPoint(bounds.center + new Vector3(-ext.x, -ext.y, -ext.z));
        corners[1] = t.TransformPoint(bounds.center + new Vector3(ext.x, -ext.y, -ext.z));
        corners[2] = t.TransformPoint(bounds.center + new Vector3(ext.x, ext.y, -ext.z));
        corners[3] = t.TransformPoint(bounds.center + new Vector3(-ext.x, ext.y, -ext.z));
        corners[4] = t.TransformPoint(bounds.center + new Vector3(-ext.x, -ext.y, ext.z));
        corners[5] = t.TransformPoint(bounds.center + new Vector3(ext.x, -ext.y, ext.z));
        corners[6] = t.TransformPoint(bounds.center + new Vector3(ext.x, ext.y, ext.z));
        corners[7] = t.TransformPoint(bounds.center + new Vector3(-ext.x, ext.y, ext.z));

        /*for (var i = 0; i < 8; i++)
        {
            corners[i] = mainCamera.WorldToScreenPoint(corners[i]);
            corners[i].y = Screen.height - corners[i].y;
        }*/

        DrawLine(corners[0], corners[1], color); DrawLine(corners[1], corners[2], color);
        DrawLine(corners[2], corners[3], color); DrawLine(corners[3], corners[0], color);
        DrawLine(corners[4], corners[5], color); DrawLine(corners[5], corners[6], color);
        DrawLine(corners[6], corners[7], color); DrawLine(corners[7], corners[4], color);
        DrawLine(corners[0], corners[4], color); DrawLine(corners[1], corners[5], color);
        DrawLine(corners[2], corners[6], color); DrawLine(corners[3], corners[7], color);
    }

    protected virtual void DrawLine(Vector3 worldStart, Vector3 worldEnd, Color color)
    {
        var mat = lineMaterial;
        if (!mat || !mainCamera)
        {
            return; // shader missing or no camera -> skip silently, never throw
        }

        var screenStart = mainCamera.WorldToScreenPoint(worldStart);
        var screenEnd = mainCamera.WorldToScreenPoint(worldEnd);

        if (screenStart.z < 0 || screenEnd.z < 0)
        {
            return;
        }
        
        var normalizedStart = new Vector2(screenStart.x / Screen.width, screenStart.y / Screen.height);
        var normalizedEnd = new Vector2(screenEnd.x / Screen.width, screenEnd.y / Screen.height);

        GL.PushMatrix();
        GL.LoadOrtho();

        if (mat.HasProperty("_Color"))
        {
            mat.SetColor("_Color", color); // works on Unlit/Color; harmless otherwise
        }
        mat.SetPass(0);

        GL.Begin(GL.LINES);

        GL.Color(color); // robust per-line color for Hidden/Internal-Colored
        GL.Vertex(normalizedStart);
        GL.Vertex(normalizedEnd);

        GL.End();
        GL.PopMatrix();
    }
}
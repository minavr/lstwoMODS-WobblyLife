using System.Collections.Generic;
using UnityEngine;

namespace lstwoMODS_WobblyLife.Hacks.ESP;

public class ESPManager : MonoBehaviour
{
    public static ESPManager Instance { get; private set; }
    
    public static bool draw = true;
    
    public static GameObjectTracker vehicleTracker = new();
    public static PlayerTracker playerTracker = new();

    // Universal ESP collectible/mission trackers (see Hacks/UniversalESP.cs).
    // Additive only — these do NOT alter vehicleTracker/playerTracker behavior,
    // so the existing Vehicle/Player ESP keep working unchanged.
    public static GameObjectTracker presentTracker = new();
    public static GameObjectTracker treasureTracker = new();
    public static GameObjectTracker museumTracker = new();
    public static GameObjectTracker fishTracker = new();

    public static List<GameObjectTracker> trackers = new();
    
    public static GUIStyle style = new()
    {
        normal =
        {
            textColor = Color.white
        },
        fontSize = 14
    };

    static ESPManager()
    {
        trackers.Add(vehicleTracker);
        trackers.Add(playerTracker);
        trackers.Add(presentTracker);
        trackers.Add(treasureTracker);
        trackers.Add(museumTracker);
        trackers.Add(fishTracker);
    }

    public static void Refresh()
    {
        if (!Camera.main?.GetComponent<ESPDrawer>())
        {
            Camera.main?.gameObject.AddComponent<ESPDrawer>();
        }
        
        foreach (var tracker in trackers)
        {
            tracker.RefreshCache();
        }
    }
    
    private void Awake()
    {
        Instance = this;
    }
}
using HawkNetworking;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using NWH.DWP2.WaterData;

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

public class FloodMod : BaseHack
{
    public override string Name => "Flood Mod";
    public override string Description => "";
    public override HacksTab HacksTab => Plugin.ExtraHacksTab;

    private static GameObject floodWaterPlane;
    private static GameObject waterBoundsObj;

    private static bool isFlooding = false;
    private static Coroutine floodCoroutine;

    private static float floodRiseSpeed = 0.35f;
    private static float floodStartDepth = 20f;

    private static HacksUIHelper.LIBTrio speedLIB;
    private static HacksUIHelper.LIBTrio startDepthLIB;

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        speedLIB = ui.CreateLIBTrio("Flood Speed (m/s)", "lstwo.FloodMod.SpeedLIB", "0.35");
        speedLIB.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        speedLIB.Button.OnClick = () =>
        {
            floodRiseSpeed = float.Parse(speedLIB.Input.Text);

            FloodManager.Instance?.ServerChangeFloodSpeed();
        };

        ui.AddSpacer(6);

        startDepthLIB = ui.CreateLIBTrio("Flood Start Depth (m below sea level)", "lstwo.FloodMod.StartDepthLIB", "25.0");
        startDepthLIB.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        startDepthLIB.Button.OnClick = () => floodStartDepth = float.Parse(startDepthLIB.Input.Text);

        ui.AddSpacer(6);

        ui.CreateLBBTrio("Flood Controls", "lstwo.FloodMod.Controls", () => { FloodManager.Instance?.ServerStartFlood(); }, "Start Flood", "lstwo.FloodMod.StartFlood",
            () => { FloodManager.Instance?.ServerEndFlood(); }, "End Flood", "lstwo.FloodMod.EndFlood");

        ui.AddSpacer(6);

        // Idempotent registration: ConstructUI may run more than once, and the old
        // inline lambda was added every time and never removed (handler leak).
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode loadMode)
    {
        if (loadMode == LoadSceneMode.Additive || scene.name != "WobblyIsland")
        {
            return;
        }

        try
        {
            isFlooding = false;

            // The FloodManager (a HawkNetworkBehaviour that owns the flood RPCs) was
            // never created anywhere in the mod, so FloodManager.Instance was always
            // null and the whole feature silently no-opped. Create it on the freshly
            // loaded gameplay scene and network it. In solo/host IsServer() is true,
            // so Hawk's registration batch initializes it (sets networkObject, runs
            // RegisterRPCs) within a few frames; RPCs then loop back locally so the
            // flood actually runs.
            var manager = EnsureFloodManager();
            if (manager == null)
            {
                return;
            }

            // Build the local flood-water plane for this scene (hidden until started).
            // Returns null if no source water object can be found in the 1.* island
            // scene; the feature then stays disabled instead of crashing.
            if (!manager.CreateFloodPlane())
            {
                Debug.LogWarning("[lstwoMODS FloodMod] No source water found in scene; flood disabled here.");
            }
        }
        catch (Exception ex)
        {
            Debug.LogError("[lstwoMODS FloodMod] OnSceneLoaded failed: " + ex.Message);
        }
    }

    // Creates the FloodManager (once per world) and registers it as a networked
    // object via HawkNetworkManager.Assign — the correct path for a runtime-created
    // scene object (NetworkPrefab/InstantiateNetworkPrefab needs a baked, registered
    // asset id and is unusable for a runtime GameObject). Assign is asynchronous:
    // networkObject becomes non-null a few frames later, so the Server* methods guard
    // against that window. NOTE: this is correct for solo/host play (the supported
    // case); a non-host client in true multiplayer would need a baked network prefab
    // for its FloodManager to receive a server-assigned networkObject.
    private static FloodManager EnsureFloodManager()
    {
        if (FloodManager.Instance == null)
        {
            // Dedicated, ACTIVE GameObject — not the flood plane, which is inactive,
            // and coroutines cannot run on inactive objects. It lives in the gameplay
            // scene so Hawk's registration batch services it.
            var go = new GameObject("lstwo.FloodManager");
            go.AddComponent<FloodManager>(); // Awake sets FloodManager.Instance
        }

        var manager = FloodManager.Instance;
        var hawk = HawkNetworkManager.DefaultInstance;

        if (manager != null && hawk != null && manager.networkObject == null)
        {
            hawk.Assign(manager);
        }

        return manager;
    }

    public override void RefreshUI()
    {
        speedLIB.Input.Text = floodRiseSpeed.ToString();
        startDepthLIB.Input.Text = floodStartDepth.ToString();
    }

    public override void Update()
    {
    }

    public class FloodManager : HawkNetworkBehaviour
    {
        public static FloodManager Instance;

        private byte RPC_START_FLOOD;
        private byte RPC_END_FLOOD;
        private byte RPC_CHANGE_FLOOD_SPEED;

        private long serverStartTimestamp = 0;

        protected override void Awake()
        {
            base.Awake();
            Instance = this;
        }

        protected override void RegisterRPCs(HawkNetworkObject networkObject)
        {
            base.RegisterRPCs(networkObject);

            RPC_START_FLOOD = networkObject.RegisterRPC(ClientStartFlood);
            RPC_END_FLOOD = networkObject.RegisterRPC(ClientEndFlood);
            RPC_CHANGE_FLOOD_SPEED = networkObject.RegisterRPC(ClientChangeFloodSpeed);
        }

        public IEnumerator ServerFloodCoroutine()
        {
            if (networkObject == null || !networkObject.IsServer())
            {
                yield break;
            }

            while (isFlooding)
            {
                if (floodWaterPlane == null)
                {
                    yield break;
                }

                floodWaterPlane.transform.position += Vector3.up * floodRiseSpeed * Time.deltaTime;

                // Force "storm" weather (index 4) for the flood look. Guard against a
                // null WeatherSystem (the game logs "Cannot find an object with a
                // WeatherSystem" in some phases) and against a changed weather count in
                // 1.* (ServerSetWeatherByIndex silently no-ops out of range anyway).
                var weather = WeatherSystem.Instance;
                if (weather != null)
                {
                    var all = weather.GetAllWeatherData();
                    if (all != null && all.Length > 4 &&
                        all.ToList().IndexOf(weather.GetCurrentWeatherData()) != 4)
                    {
                        weather.ServerSetWeatherByIndex(4);
                    }
                }

                yield return null;
            }
        }

        public IEnumerator ClientFloodCoroutine()
        {
            if (networkObject == null || networkObject.IsServer())
            {
                yield break;
            }

            floodWaterPlane.transform.position = (Vector3.up * -floodStartDepth) + (Vector3.up * floodRiseSpeed * ((DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - serverStartTimestamp) / 1000f));

            while (isFlooding)
            {
                floodWaterPlane.transform.position += Vector3.up * floodRiseSpeed * Time.deltaTime;

                yield return null;
            }
        }

        public void ServerEndFlood()
        {
            if (!isFlooding || networkObject == null || !networkObject.IsServer())
            {
                return;
            }

            isFlooding = false;
            networkObject.SendRPC(RPC_END_FLOOD, RPCRecievers.All);
        }

        private void ClientEndFlood(HawkNetReader reader, HawkRPCInfo info)
        {
            if (floodWaterPlane != null) floodWaterPlane.SetActive(false);
            if (waterBoundsObj != null) waterBoundsObj.SetActive(true);
        }

        public void ServerStartFlood()
        {
            if (isFlooding || floodWaterPlane == null || networkObject == null || !networkObject.IsServer())
            {
                return;
            }

            isFlooding = true;

            serverStartTimestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            floodWaterPlane.transform.position = Vector3.up * -floodStartDepth;
            floodCoroutine = StartCoroutine(ServerFloodCoroutine());

            networkObject.SendRPC(RPC_START_FLOOD, RPCRecievers.All, serverStartTimestamp, floodRiseSpeed, floodStartDepth);
        }

        private void ClientStartFlood(HawkNetReader reader, HawkRPCInfo info)
        {
            if (floodWaterPlane != null) floodWaterPlane.SetActive(true);
            if (waterBoundsObj != null) waterBoundsObj.SetActive(false);

            if(networkObject.IsServer())
            {
                return;
            }

            serverStartTimestamp = reader.ReadInt64();
            floodRiseSpeed = reader.ReadSingle();
            floodStartDepth = reader.ReadSingle();

            isFlooding = true;

            StartCoroutine(ClientFloodCoroutine());
        }

        public void ServerChangeFloodSpeed()
        {
            if (!isFlooding || networkObject == null || !networkObject.IsServer())
            {
                return;
            }

            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            networkObject.SendRPC(RPC_CHANGE_FLOOD_SPEED, RPCRecievers.All, timestamp, floodRiseSpeed);
        }

        private void ClientChangeFloodSpeed(HawkNetReader reader, HawkRPCInfo info)
        {
            if (!isFlooding || networkObject.IsServer())
            {
                return;
            }

            var timestamp = reader.ReadInt64();
            var newSpeed = reader.ReadSingle();

            floodWaterPlane.transform.position += Vector3.up * (newSpeed - floodRiseSpeed) * ((DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - timestamp) / 1000f);

            floodRiseSpeed = newSpeed;
        }

        public HawkNetworkBehaviour CreateFloodPlane()
        {
            // Flood Plane Object
            floodWaterPlane = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floodWaterPlane.name = "Flood Plane";
            floodWaterPlane.transform.localScale = new(5000, 1, 5000);
            floodWaterPlane.layer = LayerMask.NameToLayer("Water");
            Destroy(floodWaterPlane.GetComponent<MeshCollider>());

            // Find an existing source Water object to copy material/data from. The
            // legacy hardcoded "WaterBounds" -> child "Water" path is tried first, but
            // that name is not referenced anywhere in the 1.* game code and may have
            // been renamed by the Space Update, so fall back to scanning the scene for
            // any Water component that has a MeshRenderer.
            Transform _water = null;
            waterBoundsObj = GameObject.Find("WaterBounds");
            if (waterBoundsObj != null)
            {
                _water = waterBoundsObj.transform.Find("Water");
            }

            if (_water == null || !_water.GetComponent<MeshRenderer>() || !_water.GetComponent<Water>())
            {
                _water = null;
                foreach (var w in FindObjectsOfType<Water>())
                {
                    if (w.GetComponent<MeshRenderer>())
                    {
                        _water = w.transform;
                        if (waterBoundsObj == null)
                        {
                            waterBoundsObj = w.gameObject; // toggled off while flooding
                        }
                        break;
                    }
                }
            }

            if (_water == null)
            {
                Destroy(floodWaterPlane);
                floodWaterPlane = null;
                return null;
            }

            // Setting Water Material
            var material = _water.GetComponent<MeshRenderer>().material;

            var renderer = floodWaterPlane.GetComponent<MeshRenderer>();
            renderer.material = material;

            // Water Trigger Object
            var waterTriggerObj = new GameObject("WaterTrigger");
            waterTriggerObj.transform.SetParent(floodWaterPlane.transform);
            waterTriggerObj.AddComponent<BoxCollider>();
            waterTriggerObj.GetComponent<BoxCollider>().isTrigger = true;
            waterTriggerObj.transform.localScale = new Vector3(1, 500, 1);
            waterTriggerObj.transform.localPosition = Vector3.up * -250;
            waterTriggerObj.layer = LayerMask.NameToLayer("Water");

            // Water Trigger Components
            waterTriggerObj.AddComponent<FlatWaterDataProvider>();

            var waterTrigger = waterTriggerObj.AddComponent<WaterTrigger>();

            // Flood Plane Components
            var waterComponent = floodWaterPlane.AddComponent<Water>();

            var wobblySurfaceMaterial = floodWaterPlane.AddComponent<WobblySurfaceMaterial>();
            typeof(WobblySurfaceMaterial).GetField("surface", Plugin.Flags).SetValue(wobblySurfaceMaterial, WobblySurface.Water);

            // Configuring Water Trigger and Water Components
            typeof(WaterTrigger).GetField("water", Plugin.Flags).SetValue(waterTrigger, waterComponent);

            var waterReflection = new QuickReflection<Water>(waterComponent, Plugin.Flags);
            waterReflection.SetField("waterDepth", 500f);
            waterReflection.SetField("waterDataScriptableObject", typeof(Water).GetField("waterDataScriptableObject", Plugin.Flags).GetValue(_water.GetComponent<Water>()));
            waterReflection.SetField("bIsDeep", true);

            floodWaterPlane.SetActive(false);

            return waterComponent;
        }
    }
}
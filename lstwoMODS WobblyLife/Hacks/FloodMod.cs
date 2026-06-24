using HawkNetworking;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_WobblyLife.UI.TabMenus;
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
    public override string Name => "(azza) Flood Mod";
    public override string Description => "";
    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    private static GameObject floodWaterPlane;
    private static GameObject waterBoundsObj;

    private static bool isFlooding = false;
    private static Coroutine floodCoroutine;

    private static float floodRiseSpeed = 1f;
    private static float floodStartDepth = 5f;

    // World position of the real sea (the source water object) — the flood is anchored
    // to this, not to world origin, since WobblyIsland's water is not at y=0 / x=z=0.
    private static Vector3 floodAnchor;

    private static HacksUIHelper.LIBTrio speedLIB;
    private static HacksUIHelper.LIBTrio startDepthLIB;
    private static HacksUIHelper.LIBTrio heightOffsetLIB;

    // Instant water-height offset (metres relative to real sea level), used by the
    // "Set Water Height" button. Range matches the UI hint (~ -1 .. 14.5).
    private static float heightOffset = 0f;

    // --- Make Water Follow Player ---
    // While followPlayer is on, the flood plane's height tracks the local player so the
    // water surface stays at (player Y + followOffset). Driven locally each frame (solo
    // play) by the manager's FollowTick(). The plane keeps the real sea's x/z anchor;
    // only its Y is overridden while following.
    private static bool followPlayer = false;
    private static float followOffset = 10f;        // water surface Y = playerY + this
    private static bool followCannotLower = false;   // when on, water only ever rises
    private static float followMaxRiseSpeed = 0f;    // units/sec cap on rising (0 = uncapped)

    private static HacksUIHelper.LIBTrio followOffsetLIB;
    private static HacksUIHelper.LIBTrio followMaxRiseLIB;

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

        ui.CreateLBBTrio("Flood Controls", "lstwo.FloodMod.Controls", StartFloodClicked, "Start Flood", "lstwo.FloodMod.StartFlood",
            () => { FloodManager.Instance?.EndFlood(); }, "End Flood", "lstwo.FloodMod.EndFlood");

        ui.AddSpacer(6);

        // Instantly place the flood plane at sea level + offset (no gradual rise).
        heightOffsetLIB = ui.CreateLIBTrio("Water Height Offset (m, -1 to 14.5)", "lstwo.FloodMod.HeightOffsetLIB", "0.0", SetWaterHeightClicked, "Set Water Height");
        heightOffsetLIB.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;

        ui.AddSpacer(6);

        // Dry the oceans (Drought) / bring the original sea back (Restore Water).
        ui.CreateLBBTrio("Drought Controls", "lstwo.FloodMod.DroughtControls",
            () => { FloodManager.Instance?.TriggerDrought(); }, "Trigger Drought", "lstwo.FloodMod.TriggerDrought",
            () => { FloodManager.Instance?.RestoreWater(); }, "Restore Water", "lstwo.FloodMod.RestoreWater");

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Make Water Follow Player</b>");

        ui.AddSpacer(6);

        // While on, the flood plane height tracks the local player each frame so water
        // stays around them. Toggling on ensures the manager + flood plane exist so there
        // is something to drive.
        ui.CreateToggle("lstwo.FloodMod.FollowPlayerToggle", "Make Water Follow Player", (value) =>
        {
            followPlayer = value;
            if (value)
            {
                var manager = EnsureFloodManager();
                if (manager == null)
                {
                    Debug.LogWarning("[lstwoMODS FloodMod] Can't follow: not in a world / manager unavailable.");
                    return;
                }
                if (floodWaterPlane == null && manager.CreateFloodPlane() == null)
                {
                    Debug.LogWarning("[lstwoMODS FloodMod] Can't follow: no source Water object found in this scene.");
                    return;
                }
                manager.BeginFollow();
            }
        }, followPlayer);

        ui.AddSpacer(6);

        // Water surface Y sits at (player Y + this). Default 10.
        followOffsetLIB = ui.CreateLIBTrio("Follow Player Offset (m above player)", "lstwo.FloodMod.FollowOffsetLIB", "10.0");
        followOffsetLIB.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        followOffsetLIB.Button.OnClick = () =>
        {
            if (!float.TryParse(followOffsetLIB.Input.Text, out followOffset))
            {
                followOffset = 10f;
            }
        };

        ui.AddSpacer(6);

        // When on, the follow only ever raises the water, never lowers it.
        ui.CreateToggle("lstwo.FloodMod.FollowCannotLowerToggle", "Follow Water Cannot Lower", (value) =>
        {
            followCannotLower = value;
        }, followCannotLower);

        ui.AddSpacer(6);

        // Caps how fast (units/second) the follow can raise the water so it eases up
        // instead of snapping. 0 = uncapped.
        followMaxRiseLIB = ui.CreateLIBTrio("Max Water Follow Rise Speed (m/s, 0 = uncapped)", "lstwo.FloodMod.FollowMaxRiseLIB", "0.0");
        followMaxRiseLIB.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        followMaxRiseLIB.Button.OnClick = () =>
        {
            if (!float.TryParse(followMaxRiseLIB.Input.Text, out followMaxRiseSpeed))
            {
                followMaxRiseSpeed = 0f;
            }
            followMaxRiseSpeed = Mathf.Max(0f, followMaxRiseSpeed);
        };

        ui.AddSpacer(6);
    }

    // Mirrors StartFloodClicked: ensure the manager + flood plane exist, then place the
    // water instantly at sea level + offset (no flood loop). Parses the offset with
    // TryParse + clamp so bad input can't blow up or fling the plane out of range.
    private static void SetWaterHeightClicked()
    {
        var manager = EnsureFloodManager();
        if (manager == null)
        {
            Debug.LogWarning("[lstwoMODS FloodMod] Can't set water height: not in a world / manager unavailable.");
            return;
        }

        if (floodWaterPlane == null && manager.CreateFloodPlane() == null)
        {
            Debug.LogWarning("[lstwoMODS FloodMod] Can't set water height: no source Water object found in this scene.");
            return;
        }

        if (!float.TryParse(heightOffsetLIB.Input.Text, out heightOffset))
        {
            heightOffset = 0f;
        }
        heightOffset = Mathf.Clamp(heightOffset, -1f, 14.5f);

        manager.SetWaterHeight(heightOffset);
    }

    // Builds the flood plane on demand (the world is fully loaded by the time the user
    // clicks, so the source water object exists) and starts the flood. Logs a clear
    // reason if it can't, so failures are diagnosable from the BepInEx log.
    private static void StartFloodClicked()
    {
        var manager = EnsureFloodManager();
        if (manager == null)
        {
            Debug.LogWarning("[lstwoMODS FloodMod] Can't start: not in a world / manager unavailable.");
            return;
        }

        if (floodWaterPlane == null && !manager.CreateFloodPlane())
        {
            Debug.LogWarning("[lstwoMODS FloodMod] Can't start: no source Water object found in this scene.");
            return;
        }

        manager.StartFlood();
    }

    private static bool _assignRequested;
    private static bool _networkedLogged;

    // Creates the FloodManager (once per world) and registers it as a networked object
    // via HawkNetworkManager.Assign — the correct path for a runtime-created scene
    // object (InstantiateNetworkPrefab needs a baked, registered asset id and is
    // unusable for a runtime GameObject). Assign is asynchronous: networkObject becomes
    // non-null a few frames later, so the Server* methods guard against that window.
    // Idempotent — safe to call every frame. NOTE: correct for solo/host play (the
    // supported case); a non-host multiplayer client would need a baked network prefab.
    private static FloodManager EnsureFloodManager()
    {
        if (FloodManager.Instance == null)
        {
            _assignRequested = false;
            _networkedLogged = false;
            isFlooding = false;

            // Dedicated, ACTIVE GameObject — not the flood plane, which is inactive,
            // and coroutines cannot run on inactive objects. It lives in the gameplay
            // scene so Hawk's registration batch services it.
            var go = new GameObject("lstwo.FloodManager");
            go.AddComponent<FloodManager>(); // Awake sets FloodManager.Instance
            Debug.Log("[lstwoMODS FloodMod] FloodManager created.");
        }

        var manager = FloodManager.Instance;
        var hawk = HawkNetworkManager.DefaultInstance;

        // Only network it for online play. Solo/offline drives the flood locally and
        // needs no networkObject — and Hawk won't initialize a runtime-added behaviour
        // after the server is already up anyway. Assign at most once per instance.
        if (manager != null && hawk != null && !hawk.IsOffline() && !_assignRequested)
        {
            _assignRequested = true;
            hawk.Assign(manager);
        }

        if (manager != null && manager.networkObject != null && !_networkedLogged)
        {
            _networkedLogged = true;
            Debug.Log("[lstwoMODS FloodMod] FloodManager networked (IsServer=" + manager.networkObject.IsServer() + ").");
        }

        return manager;
    }

    public override void RefreshUI()
    {
        speedLIB.Input.Text = floodRiseSpeed.ToString();
        startDepthLIB.Input.Text = floodStartDepth.ToString();
        heightOffsetLIB.Input.Text = heightOffset.ToString();
        followOffsetLIB.Input.Text = followOffset.ToString();
        followMaxRiseLIB.Input.Text = followMaxRiseSpeed.ToString();
    }

    public override void Update()
    {
        // Lazily ensure the networked FloodManager exists while in the island. Update()
        // runs every frame for every registered hack (Core Plugin.Update), regardless of
        // whether/when the mod menu was opened — unlike the old SceneManager.sceneLoaded
        // handler subscribed in ConstructUI, which missed the island's scene-load
        // whenever the menu was opened after entering the world, so the manager (and the
        // whole flood feature) was never set up.
        if (SceneManager.GetActiveScene().name == "WobblyIsland")
        {
            EnsureFloodManager();

            // Drive the "follow player" tick every frame while the toggle is on. Done
            // here (not a coroutine) so it keeps running regardless of the flood loop and
            // matches the per-frame model the rest of the hack already uses.
            if (followPlayer)
            {
                FloodManager.Instance?.FollowTick();
            }
        }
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

        // Unified entry used by the UI. In solo/offline there is no networking (and Hawk
        // won't initialize a runtime-added behaviour after the server is already up), so
        // drive the flood locally — no networkObject/RPCs needed. An online host keeps
        // the networked path so remote clients stay in sync.
        public void StartFlood()
        {
            if (isFlooding || floodWaterPlane == null)
            {
                return;
            }

            var hawk = HawkNetworkManager.DefaultInstance;
            if (hawk == null || hawk.IsOffline())
            {
                isFlooding = true;
                floodWaterPlane.SetActive(true);
                if (waterBoundsObj != null) waterBoundsObj.SetActive(false);
                floodWaterPlane.transform.position = new Vector3(floodAnchor.x, floodAnchor.y - floodStartDepth, floodAnchor.z);
                floodCoroutine = StartCoroutine(LocalFloodCoroutine());
                Debug.Log("[lstwoMODS FloodMod] Flood started (local/solo) at sea level y=" + floodAnchor.y + ", plane y=" + floodWaterPlane.transform.position.y + ".");
                return;
            }

            ServerStartFlood();
        }

        public void EndFlood()
        {
            var hawk = HawkNetworkManager.DefaultInstance;
            if (hawk == null || hawk.IsOffline())
            {
                isFlooding = false;
                if (floodWaterPlane != null) floodWaterPlane.SetActive(false);
                if (waterBoundsObj != null) waterBoundsObj.SetActive(true);
                Debug.Log("[lstwoMODS FloodMod] Flood ended (local/solo).");
                return;
            }

            ServerEndFlood();
        }

        // Instantly place the flood water plane at sea level + offset, with no gradual
        // rise. Stops any running flood first so the loop won't fight the manual height.
        // Solo-friendly: drives the plane directly (no networkObject/RPCs needed); a host
        // simply sees the same local placement.
        public void SetWaterHeight(float offset)
        {
            if (floodWaterPlane == null)
            {
                Debug.LogWarning("[lstwoMODS FloodMod] Set water height: no flood plane built.");
                return;
            }

            // Stop any ongoing flood without re-hiding the plane (EndFlood would deactivate
            // it and re-show the original sea, which is the opposite of what we want here).
            isFlooding = false;
            if (floodCoroutine != null)
            {
                StopCoroutine(floodCoroutine);
                floodCoroutine = null;
            }

            if (waterBoundsObj != null) waterBoundsObj.SetActive(false);
            floodWaterPlane.SetActive(true);
            floodWaterPlane.transform.position = new Vector3(floodAnchor.x, floodAnchor.y + offset, floodAnchor.z);

            Debug.Log("[lstwoMODS FloodMod] Water height set to sea level y=" + floodAnchor.y + " + offset " + offset + " => y=" + floodWaterPlane.transform.position.y + ".");
        }

        // Dry the oceans: stop any flood, hide the flood plane AND deactivate the original
        // sea (waterBoundsObj) so the sea floor becomes walkable. Solo-friendly; guards
        // nulls so it's harmless before a flood plane has ever been built.
        public void TriggerDrought()
        {
            isFlooding = false;
            if (floodCoroutine != null)
            {
                StopCoroutine(floodCoroutine);
                floodCoroutine = null;
            }

            if (floodWaterPlane != null) floodWaterPlane.SetActive(false);
            if (waterBoundsObj != null) waterBoundsObj.SetActive(false);

            Debug.Log("[lstwoMODS FloodMod] Drought triggered — oceans dried.");
        }

        // Re-show the original sea after a drought. Leaves the flood plane hidden.
        public void RestoreWater()
        {
            if (waterBoundsObj != null) waterBoundsObj.SetActive(true);

            Debug.Log("[lstwoMODS FloodMod] Water restored.");
        }

        // Begin the "follow player" mode: stop any running flood loop (so it won't fight
        // the per-frame follow height), show the flood plane and hide the original sea,
        // then snap the plane to the current target so it starts attached to the player.
        // Solo-friendly: drives the plane directly, no networkObject/RPCs needed.
        public void BeginFollow()
        {
            if (floodWaterPlane == null)
            {
                Debug.LogWarning("[lstwoMODS FloodMod] Begin follow: no flood plane built.");
                return;
            }

            isFlooding = false;
            if (floodCoroutine != null)
            {
                StopCoroutine(floodCoroutine);
                floodCoroutine = null;
            }

            if (waterBoundsObj != null) waterBoundsObj.SetActive(false);
            floodWaterPlane.SetActive(true);

            // Snap straight to the target on the first frame so the rise-speed cap eases
            // only from genuine player movement, not from the initial attach.
            if (TryGetFollowTargetY(out var targetY))
            {
                floodWaterPlane.transform.position = new Vector3(floodAnchor.x, targetY, floodAnchor.z);
            }

            Debug.Log("[lstwoMODS FloodMod] Water now following player.");
        }

        // Per-frame follow update (called from FloodMod.Update while the toggle is on).
        // Computes target water Y = local player Y + followOffset and moves the flood
        // plane toward it, honouring "cannot lower" and the max rise-speed cap.
        public void FollowTick()
        {
            if (floodWaterPlane == null || !floodWaterPlane.activeSelf)
            {
                return;
            }

            if (!TryGetFollowTargetY(out var targetY))
            {
                return;
            }

            var pos = floodWaterPlane.transform.position;
            var currentY = pos.y;

            // Never lower the water when the lock is on.
            if (followCannotLower && targetY < currentY)
            {
                return;
            }

            float newY;
            if (targetY > currentY && followMaxRiseSpeed > 0f)
            {
                // Cap how fast the water rises so it eases up instead of snapping.
                newY = Mathf.Min(targetY, currentY + followMaxRiseSpeed * Time.deltaTime);
            }
            else
            {
                // Falling (allowed) or uncapped rising — track the target directly.
                newY = targetY;
            }

            floodWaterPlane.transform.position = new Vector3(floodAnchor.x, newY, floodAnchor.z);
        }

        // Target water surface Y for the follow = local player's world Y + followOffset.
        // Uses the proven local-player path; returns false if the player isn't available
        // yet (e.g. mid-load) so the caller can simply skip this frame.
        private static bool TryGetFollowTargetY(out float targetY)
        {
            targetY = 0f;

            var controller = GameInstance.Instance?.GetFirstLocalPlayerController();
            if (!controller)
            {
                return false;
            }

            var playerRef = new PlayerRef();
            playerRef.SetPlayerController(controller);

            if (playerRef.Character == null)
            {
                return false;
            }

            targetY = playerRef.Character.GetPlayerPosition().y + followOffset;
            return true;
        }

        // Local (non-networked) flood loop for solo play: raise the plane and force
        // storm weather. Mirrors ServerFloodCoroutine without the networkObject guard.
        private IEnumerator LocalFloodCoroutine()
        {
            while (isFlooding)
            {
                if (floodWaterPlane == null)
                {
                    yield break;
                }

                floodWaterPlane.transform.position += Vector3.up * floodRiseSpeed * Time.deltaTime;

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
            if (isFlooding)
            {
                return;
            }
            if (floodWaterPlane == null)
            {
                Debug.LogWarning("[lstwoMODS FloodMod] Start: no flood plane built.");
                return;
            }
            if (networkObject == null)
            {
                Debug.LogWarning("[lstwoMODS FloodMod] Start: FloodManager not networked yet — try again in a moment.");
                return;
            }
            if (!networkObject.IsServer())
            {
                Debug.LogWarning("[lstwoMODS FloodMod] Start: not the server/host.");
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
                var bestSize = -1f;
                foreach (var w in FindObjectsOfType<Water>())
                {
                    var rend = w.GetComponent<MeshRenderer>();
                    if (!rend)
                    {
                        continue;
                    }

                    // Pick the largest water surface (the main ocean), not a pond/pool.
                    var size = rend.bounds.size.x * rend.bounds.size.z;
                    if (size > bestSize)
                    {
                        bestSize = size;
                        _water = w.transform;
                        waterBoundsObj = w.gameObject; // toggled off while flooding
                    }
                }
            }

            if (_water == null)
            {
                Destroy(floodWaterPlane);
                floodWaterPlane = null;
                return null;
            }

            // Anchor the flood to the real sea level/centre, not world origin.
            floodAnchor = _water.position;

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
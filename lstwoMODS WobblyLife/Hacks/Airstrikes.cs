using lstwoMODS_Core;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_Core.Hacks;
using lstwoMODS_WobblyLife.UI.TabMenus;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UniverseLib.UI.Models;

namespace lstwoMODS_WobblyLife.Hacks;

public class Airstrikes : PlayerBasedHack
{
    public override string Name => "(azza) Airstrikes";
    public override string Description => "";
    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    // The game's "RemoteExplosive" prop spawns with a Bomb component (see Bomb / BombRemoteDetonator
    // in Game.dll). Calling Bomb.Explode() server-side (true in solo) triggers an ExplosionParticle
    // that runs Physics.OverlapSphere and applies explosion force to nearby players/objects.
    private const string BombAddress = "RemoteExplosive";

    // How high above the target a bomb spawns before falling.
    private const float DropHeight = 40f;

    // How fast a tracking bomb steers horizontally toward its moving target.
    private const float TrackHorizontalSpeed = 18f;

    // Detonate once the bomb has fallen to within this vertical distance of its captured target Y.
    private const float DetonateHeight = 1.5f;

    // Safety: detonate no matter what after this many seconds of airtime so bombs never linger.
    private const float MaxAirtime = 12f;

    private const float MinStrikeRadius = 0f;
    private const float MaxStrikeRadius = 200f;
    private const float MinStrikeDelay = 0.1f;
    private const float MaxStrikeDelay = 60f;

    private InputFieldRef strikeRadiusInput;
    private InputFieldRef strikeDelayInput;

    private bool continuousEnabled;
    private float continuousTimer;

    private float StrikeRadius
    {
        get
        {
            if (strikeRadiusInput != null && float.TryParse(strikeRadiusInput.Text, out var value))
            {
                return Mathf.Clamp(value, MinStrikeRadius, MaxStrikeRadius);
            }

            return 10f;
        }
    }

    private float StrikeDelay
    {
        get
        {
            if (strikeDelayInput != null && float.TryParse(strikeDelayInput.Text, out var value))
            {
                return Mathf.Clamp(value, MinStrikeDelay, MaxStrikeDelay);
            }

            return 2f;
        }
    }

    private class ActiveBomb
    {
        public GameObject Root;
        public Bomb Bomb;
        public Rigidbody Rigidbody;
        public bool Track;
        public Vector3 TargetGroundPosition;
        public float SpawnTime;
        public bool Exploded;
    }

    private readonly List<ActiveBomb> activeBombs = new();

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateButton("Launch Airstrike", LaunchAirstrike, "lstwo.Airstrikes.Launch", HacksUIHelper.ButtonColor4);

        ui.AddSpacer(6);

        ui.CreateButton("Launch Cluster Strike", LaunchClusterStrike, "lstwo.Airstrikes.Cluster", HacksUIHelper.ButtonColor4);

        ui.AddSpacer(6);

        ui.CreateToggle("lstwo.Airstrikes.Continuous", "Continuous Airstrikes", state =>
        {
            continuousEnabled = state;
            continuousTimer = 0f;
        });

        ui.AddSpacer(6);

        var radiusTrio = ui.CreateLIBTrio("Strike Radius", "lstwo.Airstrikes.Radius", "10");
        radiusTrio.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        strikeRadiusInput = radiusTrio.Input;
        radiusTrio.Button.OnClick = () => { };

        ui.AddSpacer(6);

        var delayTrio = ui.CreateLIBTrio("Strike Delay (seconds)", "lstwo.Airstrikes.Delay", "2");
        delayTrio.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        strikeDelayInput = delayTrio.Input;
        delayTrio.Button.OnClick = () => { };

        ui.AddSpacer(6);
    }

    private void LaunchAirstrike()
    {
        if (Player == null || Player.Character == null || !GameInstance.InstanceExists)
        {
            return;
        }

        // Standard airstrike: a single bomb that homes in on the moving player.
        SpawnBomb(Player.Character.GetPlayerPosition(), track: true);
    }

    private void LaunchClusterStrike()
    {
        if (Player == null || Player.Character == null || !GameInstance.InstanceExists)
        {
            return;
        }

        // Cluster strike: 5 bombs at once, no tracking, small spread around the current position.
        var center = Player.Character.GetPlayerPosition();

        for (var i = 0; i < 5; i++)
        {
            var offset = new Vector3(
                UnityEngine.Random.Range(-3f, 3f),
                0f,
                UnityEngine.Random.Range(-3f, 3f));

            SpawnBomb(center + offset, track: false);
        }
    }

    private void SpawnBomb(Vector3 groundPosition, bool track)
    {
        if (!GameInstance.InstanceExists)
        {
            return;
        }

        var spawnPosition = groundPosition + Vector3.up * DropHeight;

        NetworkPrefab.SpawnNetworkPrefab(BombAddress, behaviour =>
        {
            if (behaviour == null)
            {
                return;
            }

            var go = behaviour.gameObject;
            var bomb = go.GetComponent<Bomb>();

            if (bomb == null)
            {
                return;
            }

            var entry = new ActiveBomb
            {
                Root = go,
                Bomb = bomb,
                Rigidbody = go.GetComponentInChildren<Rigidbody>(),
                Track = track,
                TargetGroundPosition = groundPosition,
                SpawnTime = Time.time,
                Exploded = false
            };

            activeBombs.Add(entry);
        }, spawnPosition, bSendTransform: true);
    }

    public override void Update()
    {
        // In the AzzaLike tab there's no player dropdown, so default the target to the local
        // player (solo). Re-resolve if the cached controller was destroyed (respawn).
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

        UpdateContinuous();
        UpdateActiveBombs();
    }

    private void UpdateContinuous()
    {
        if (!continuousEnabled)
        {
            return;
        }

        if (Player == null || Player.Character == null || !GameInstance.InstanceExists)
        {
            return;
        }

        continuousTimer += Time.deltaTime;

        if (continuousTimer < StrikeDelay)
        {
            return;
        }

        continuousTimer = 0f;

        // Random bomb drop within Strike Radius of the target.
        var center = Player.Character.GetPlayerPosition();
        var circle = UnityEngine.Random.insideUnitCircle * StrikeRadius;
        var dropPosition = center + new Vector3(circle.x, 0f, circle.y);

        SpawnBomb(dropPosition, track: false);
    }

    private void UpdateActiveBombs()
    {
        if (activeBombs.Count == 0)
        {
            return;
        }

        Vector3? livePlayerPosition = null;

        if (Player != null && Player.Character != null)
        {
            livePlayerPosition = Player.Character.GetPlayerPosition();
        }

        for (var i = activeBombs.Count - 1; i >= 0; i--)
        {
            var entry = activeBombs[i];

            // Drop destroyed/already-exploded bombs.
            if (entry == null || entry.Root == null || entry.Bomb == null || entry.Exploded)
            {
                activeBombs.RemoveAt(i);
                continue;
            }

            var currentPosition = entry.Root.transform.position;

            // Tracking bombs steer their horizontal velocity toward the live player position.
            if (entry.Track && livePlayerPosition.HasValue)
            {
                entry.TargetGroundPosition = livePlayerPosition.Value;

                if (entry.Rigidbody != null)
                {
                    var toTarget = new Vector3(
                        entry.TargetGroundPosition.x - currentPosition.x,
                        0f,
                        entry.TargetGroundPosition.z - currentPosition.z);

                    var horizontal = Vector3.ClampMagnitude(toTarget, 1f) * TrackHorizontalSpeed;

                    var velocity = entry.Rigidbody.velocity;
                    entry.Rigidbody.velocity = new Vector3(horizontal.x, velocity.y, horizontal.z);
                }
            }

            var fallenToTarget = currentPosition.y - entry.TargetGroundPosition.y <= DetonateHeight;
            var timedOut = Time.time - entry.SpawnTime >= MaxAirtime;

            if (fallenToTarget || timedOut)
            {
                entry.Exploded = true;

                // Server-only; in solo HawkNetworkManager.IsServer() is true so this fires reliably.
                entry.Bomb.Explode();

                activeBombs.RemoveAt(i);
            }
        }
    }

    public override void RefreshUI()
    {
    }
}

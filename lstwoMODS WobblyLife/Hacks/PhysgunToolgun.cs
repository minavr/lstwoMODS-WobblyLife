using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using System;
using System.Collections.Generic;
using HawkNetworking;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

/// <summary>
/// Garry's-Mod style Physgun / Toolgun sandbox.
///
/// PHYSGUN (hold Middle Mouse Button): raycast from screen centre, grab a valid dynamic prop's
/// Rigidbody and make it FLOAT at a fixed distance in front of the camera. Scroll = push/pull.
/// Hold R + move mouse = rotate the held prop. Press F = freeze/unfreeze (toggle isKinematic).
///
/// TOOLGUN (no grab needed, acts on the prop under the crosshair):
///   C            = duplicate (DuplicateNetworkPrefab)
///   Delete       = delete (VanishComponent.VanishAndDestroy)
///   [ / ]        = scale down / up (multiply localScale)
///   K            = recolor (tints all Renderers' material.color, cycles a palette)
///   , / .        = change Rigidbody mass down / up (clamped to a sane minimum)
///
/// GRAB APPROACH: direct Rigidbody velocity drive (NOT RagdollHandJoint.ForceGrab). Reasoning is
/// documented on <see cref="TryBeginGrab"/>. Direct drive gives the true floating-beam feel and an
/// arbitrary grab distance the ragdoll arm could never reach; the local player is host = server, so
/// authoritatively writing rb.velocity replicates to clients via HawkTransformSync.
///
/// Solo/host only: the user solo-plays (host = server), so driving rigidbodies + Duplicate + Vanish
/// all replicate correctly without any extra networking. We still hard-guard against acting on a
/// non-server session so we never desync someone else's game.
/// </summary>
public class PhysgunToolgun : BaseHack
{
    public override string Name => "(azza) Physgun / Toolgun";

    public override string Description =>
        "Garry's-Mod style sandbox. Hold MMB to grab & float props (scroll = push/pull, R = rotate, " +
        "F = freeze). Toolgun on the prop under the crosshair: C = duplicate, Delete = delete, [ ] = scale, " +
        "K = recolor, , / . = mass down / up.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    // ---- Tunables (set from the menu) ----------------------------------------------------------
    private bool enabled;                 // master toggle gating ALL input handling
    private float followStrength = 12f;   // how hard the prop is pulled toward the target point
    private float defaultGrabDistance = 6f;
    private float scaleStep = 1.25f;      // localScale multiplier per [ / ] press
    private float massStep = 1f;          // kg added / removed per , / . press

    private const float MinMass = 0.1f;   // never let a Rigidbody mass drop to (near) zero

    private const float MaxFollowSpeed = 40f;     // clamp on the steering velocity (m/s)
    private const float MinGrabDistance = 1.5f;
    private const float MaxGrabDistance = 40f;
    private const float ScrollSensitivity = 2.5f; // metres of push/pull per scroll notch
    private const float RotateSensitivity = 4f;   // degrees of rotation per pixel of mouse motion
    private const float ToolgunRayLength = 200f;
    private const float MinScale = 0.05f;
    private const float MaxScale = 25f;
    private const float AngularDamp = 0.85f;       // fraction of angularVelocity kept each frame

    // ---- Grab state ----------------------------------------------------------------------------
    private Rigidbody grabbedBody;       // the currently floating prop's Rigidbody (null = nothing held)
    private float grabDistance;          // current beam length (camera -> prop), mutated by scroll
    private bool grabBodyWasKinematic;   // restore on release (a frozen prop is unfrozen to be moved)
    private float grabBodyDrag;          // cached so we can restore drag we temporarily raised
    private float grabBodyAngularDrag;

    // ---- Beam visual ---------------------------------------------------------------------------
    private LineRenderer beam;           // physgun beam (lazily created, reused, hidden when not held)

    // ---- Aim indicator -------------------------------------------------------------------------
    private GameObject aimMarker;        // world-space sphere snapped onto the aimed prop
    private PhysgunCrosshair crosshair;  // screen-centre dot

    // ---- Freeze bookkeeping --------------------------------------------------------------------
    // Maps a frozen Rigidbody to its original isKinematic value so "Unfreeze All" / disable can restore.
    private readonly Dictionary<Rigidbody, bool> frozenBodies = new();

    // ---- Recolor palette (K cycles through these on the aimed prop) ----------------------------
    private static readonly Color[] RecolorPalette =
    {
        new Color(0.90f, 0.20f, 0.20f), // red
        new Color(0.95f, 0.55f, 0.10f), // orange
        new Color(0.95f, 0.90f, 0.15f), // yellow
        new Color(0.25f, 0.80f, 0.30f), // green
        new Color(0.20f, 0.55f, 0.95f), // blue
        new Color(0.60f, 0.30f, 0.85f), // purple
        new Color(0.95f, 0.95f, 0.95f), // white
        new Color(0.10f, 0.10f, 0.10f), // black
    };
    private int recolorIndex;            // advances each K press so repeated taps walk the palette
    private static readonly int ColorPropertyId = Shader.PropertyToID("_Color");

    // ---- Toolgun key edge-detection (Delete repeats while held otherwise) ----------------------
    private float lastLogTime;           // rate-limit failure logs
    private const float LogCooldown = 1.5f;

    // ---- UI handles ----------------------------------------------------------------------------
    private HacksUIHelper.LIBTrio followTrio;
    private HacksUIHelper.LIBTrio distanceTrio;
    private HacksUIHelper.LIBTrio scaleTrio;
    private HacksUIHelper.LIBTrio massTrio;

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateToggle(
            "lstwo.PhysgunToolgun.Enable",
            "Enable Physgun / Toolgun (when off, no input is read so normal play is untouched)",
            (b) =>
            {
                enabled = b;
                if (enabled)
                {
                    Debug.Log("[lstwoMODS Physgun] Enabled (server=" + IsServerSession() + ", camera=" + (GetGameplayCamera() != null) + ").");
                }
                else
                {
                    // Drop anything held and restore every frozen prop the moment the mod is switched off.
                    ReleaseGrab();
                    UnfreezeAll();
                    HideAimIndicator();
                }
            },
            false);

        ui.AddSpacer(6);

        // Follow Strength
        followTrio = ui.CreateLIBTrio("Follow Strength (how snappy the beam is)", "lstwo.PhysgunToolgun.FollowStrength", "12");
        followTrio.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        followTrio.Input.Text = followStrength.ToString("0.##");
        followTrio.Button.OnClick = () =>
        {
            if (float.TryParse(followTrio.Input.Text, out var v))
            {
                followStrength = Mathf.Clamp(v, 1f, 60f);
            }
            followTrio.Input.Text = followStrength.ToString("0.##");
        };

        ui.AddSpacer(6);

        // Default Grab Distance
        distanceTrio = ui.CreateLIBTrio("Default Grab Distance (metres in front of camera)", "lstwo.PhysgunToolgun.GrabDistance", "6");
        distanceTrio.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        distanceTrio.Input.Text = defaultGrabDistance.ToString("0.##");
        distanceTrio.Button.OnClick = () =>
        {
            if (float.TryParse(distanceTrio.Input.Text, out var v))
            {
                defaultGrabDistance = Mathf.Clamp(v, MinGrabDistance, MaxGrabDistance);
            }
            distanceTrio.Input.Text = defaultGrabDistance.ToString("0.##");
        };

        ui.AddSpacer(6);

        // Scale Step
        scaleTrio = ui.CreateLIBTrio("Scale Step ( [ / ] multiplier, > 1 )", "lstwo.PhysgunToolgun.ScaleStep", "1.25");
        scaleTrio.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        scaleTrio.Input.Text = scaleStep.ToString("0.##");
        scaleTrio.Button.OnClick = () =>
        {
            if (float.TryParse(scaleTrio.Input.Text, out var v))
            {
                scaleStep = Mathf.Clamp(v, 1.01f, 4f);
            }
            scaleTrio.Input.Text = scaleStep.ToString("0.##");
        };

        ui.AddSpacer(6);

        // Mass Step
        massTrio = ui.CreateLIBTrio("Mass Step ( , / . kg per press )", "lstwo.PhysgunToolgun.MassStep", "1");
        massTrio.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        massTrio.Input.Text = massStep.ToString("0.##");
        massTrio.Button.OnClick = () =>
        {
            if (float.TryParse(massTrio.Input.Text, out var v))
            {
                massStep = Mathf.Clamp(v, 0.1f, 1000f);
            }
            massTrio.Input.Text = massStep.ToString("0.##");
        };

        ui.AddSpacer(6);

        ui.CreateButton(
            "Unfreeze All",
            UnfreezeAll,
            "lstwo.PhysgunToolgun.UnfreezeAll",
            new Color(0f, 0.35f, 0.35f));

        ui.AddSpacer(6);

        ui.CreateLabel(
            "<b>Keybinds (only active while enabled):</b>\n" +
            "Hold <b>MMB</b>  - grab & float the prop under the crosshair\n" +
            "<b>Scroll</b> (while holding)  - push / pull the prop\n" +
            "Hold <b>R</b> + move mouse (while holding)  - rotate the prop\n" +
            "<b>F</b>  - freeze / unfreeze the held / aimed prop\n" +
            "<b>C</b>  - duplicate the aimed prop\n" +
            "<b>Delete</b>  - delete the aimed prop\n" +
            "<b>[</b> / <b>]</b>  - scale the aimed prop down / up\n" +
            "<b>K</b>  - recolor the aimed prop (cycles a palette)\n" +
            "<b>,</b> / <b>.</b>  - decrease / increase the aimed prop's mass",
            "lstwo.PhysgunToolgun.Help",
            TextAnchor.UpperLeft);

        ui.AddSpacer(6);
    }

    public override void RefreshUI()
    {
        // Keep the input boxes in sync with the live values (e.g. if changed in another session).
        if (followTrio != null) followTrio.Input.Text = followStrength.ToString("0.##");
        if (distanceTrio != null) distanceTrio.Input.Text = defaultGrabDistance.ToString("0.##");
        if (scaleTrio != null) scaleTrio.Input.Text = scaleStep.ToString("0.##");
        if (massTrio != null) massTrio.Input.Text = massStep.ToString("0.##");
    }

    /// <summary>
    /// Per-frame entry point (Core invokes this for every hack every frame). All input handling is
    /// wrapped in try/catch so we never throw inside the game loop, and is fully gated by the master
    /// toggle so the mod reads NOTHING when disabled.
    /// </summary>
    public override void Update()
    {
        if (!enabled)
        {
            return;
        }

        try
        {
            // Only ever drive physics / spawn / despawn while we are the authoritative server.
            // (Solo play = host = server, which is the supported scenario.)
            if (!IsServerSession())
            {
                LogThrottled("Inactive: not the server/host session (solo should be — check you're in a world).");
                HideAimIndicator();
                // If we somehow lost server authority mid-grab, let go cleanly.
                if (grabbedBody != null)
                {
                    ReleaseGrab();
                }
                return;
            }

            var camera = GetGameplayCamera();
            if (camera == null)
            {
                LogThrottled("Inactive: no gameplay camera available.");
                HideAimIndicator();
                if (grabbedBody != null)
                {
                    ReleaseGrab();
                }
                return;
            }

            HandlePhysgun(camera);
            HandleToolgun(camera);
            UpdateAimIndicator(camera);
        }
        catch (Exception ex)
        {
            // Never let an exception escape Update(). Rate-limited so a persistent fault can't spam.
            LogThrottled("Update error: " + ex.Message);
        }
    }

    // ============================================================================================
    // PHYSGUN
    // ============================================================================================

    private void HandlePhysgun(Camera camera)
    {
        // --- Begin grab on MMB press ---
        if (Input.GetMouseButtonDown(2) && grabbedBody == null)
        {
            TryBeginGrab(camera);
        }

        // --- While holding MMB: steer the prop ---
        if (Input.GetMouseButton(2) && grabbedBody != null)
        {
            // Drop if the prop got destroyed underneath us.
            if (!grabbedBody)
            {
                ReleaseGrab();
                return;
            }

            // Scroll wheel = push / pull (change the beam length).
            var scroll = Input.mouseScrollDelta.y;
            if (Mathf.Abs(scroll) > 0.01f)
            {
                grabDistance = Mathf.Clamp(grabDistance + scroll * ScrollSensitivity, MinGrabDistance, MaxGrabDistance);
            }

            // Hold R + move mouse = rotate the prop (yaw from mouse X, pitch from mouse Y).
            if (Input.GetKey(KeyCode.R))
            {
                var mouseX = Input.GetAxis("Mouse X");
                var mouseY = Input.GetAxis("Mouse Y");
                if (Mathf.Abs(mouseX) > 0.0001f || Mathf.Abs(mouseY) > 0.0001f)
                {
                    var yaw = Quaternion.AngleAxis(mouseX * RotateSensitivity, Vector3.up);
                    var pitch = Quaternion.AngleAxis(-mouseY * RotateSensitivity, camera.transform.right);
                    grabbedBody.MoveRotation(yaw * pitch * grabbedBody.rotation);
                    // Kill spin so the prop doesn't keep tumbling after we let go of the mouse.
                    grabbedBody.angularVelocity = Vector3.zero;
                }
            }

            // Steer the prop toward the target point with velocity (the floating beam).
            SteerGrabbedBody(camera);

            // Draw the physgun beam from the player to the held prop.
            if (TryGetHandOrigin(out var beamOrigin))
            {
                UpdateBeam(beamOrigin, grabbedBody.position);
            }

            // F while holding toggles freeze on the held prop.
            if (Input.GetKeyDown(KeyCode.F))
            {
                ToggleFreeze(grabbedBody);
            }
        }
        else if (grabbedBody != null)
        {
            // MMB released -> drop.
            ReleaseGrab();
        }
    }

    /// <summary>
    /// Raycasts from the screen centre. If it hits a valid dynamic prop (Rigidbody + WorldDynamicObject
    /// or HawkNetworkBehaviour, and NOT a player/vehicle), begins a direct-rigidbody-drive grab.
    ///
    /// Why direct Rigidbody drive instead of RagdollHandJoint.ForceGrab: ForceGrab attaches the prop to
    /// the player's ragdoll arm, so reach is limited to arm length and the prop snaps to the hand rather
    /// than floating at an arbitrary, scroll-adjustable distance in front of the camera. Direct velocity
    /// steering gives the true GMod floating-beam feel and lets the prop hover far away. Since the local
    /// player is host/server, writing rb.velocity is authoritative and replicates via HawkTransformSync.
    /// </summary>
    private void TryBeginGrab(Camera camera)
    {
        if (!TryRaycastCenter(camera, out var hit))
        {
            return;
        }

        var rb = hit.rigidbody;
        if (rb == null)
        {
            return; // static geometry / no body -> nothing to grab
        }

        if (!IsValidDynamicProp(rb.gameObject))
        {
            LogThrottled("Aimed object is not a grabbable dynamic prop (player/vehicle/static excluded).");
            return;
        }

        grabbedBody = rb;

        // Grab at whatever distance we hit it, so it doesn't jump on pickup; clamp to sane range.
        grabDistance = Mathf.Clamp(hit.distance, MinGrabDistance, MaxGrabDistance);

        // Cache & relax physics so steering is smooth. A frozen prop is temporarily un-kinematic so it
        // can move; ReleaseGrab restores the original kinematic state.
        grabBodyWasKinematic = rb.isKinematic;
        grabBodyDrag = rb.drag;
        grabBodyAngularDrag = rb.angularDrag;

        rb.isKinematic = false;
        rb.useGravity = false;       // it floats; gravity is restored on release
        rb.WakeUp();
    }

    /// <summary>Drives the held body toward (camera + forward * grabDistance) with clamped velocity.</summary>
    private void SteerGrabbedBody(Camera camera)
    {
        var camT = camera.transform;
        var target = camT.position + camT.forward * grabDistance;

        // Velocity = (target - current) * strength, clamped so it can't slingshot.
        var toTarget = target - grabbedBody.position;
        grabbedBody.velocity = Vector3.ClampMagnitude(toTarget * followStrength, MaxFollowSpeed);

        // Damp spin each frame (unless the user is actively rotating, handled above).
        if (!Input.GetKey(KeyCode.R))
        {
            grabbedBody.angularVelocity *= AngularDamp;
        }
    }

    /// <summary>Releases the held prop, restoring gravity / drag / kinematic state.</summary>
    private void ReleaseGrab()
    {
        if (grabbedBody == null)
        {
            return;
        }

        // The body may have been destroyed; guard the Unity-overloaded null check.
        if (grabbedBody)
        {
            grabbedBody.useGravity = true;
            grabbedBody.drag = grabBodyDrag;
            grabbedBody.angularDrag = grabBodyAngularDrag;

            // If this prop is in the frozen set, re-apply frozen kinematic; otherwise restore original.
            if (frozenBodies.ContainsKey(grabbedBody))
            {
                grabbedBody.isKinematic = true;
            }
            else
            {
                grabbedBody.isKinematic = grabBodyWasKinematic;
            }
        }

        grabbedBody = null;
        HideBeam();
    }

    // ============================================================================================
    // TOOLGUN (acts on the prop under the crosshair, no grab needed)
    // ============================================================================================

    private void HandleToolgun(Camera camera)
    {
        // F toggles freeze on the aimed prop even when not grabbing (when grabbing, HandlePhysgun owns F).
        if (Input.GetKeyDown(KeyCode.F) && grabbedBody == null)
        {
            if (TryGetAimedDynamicBody(camera, out var rb))
            {
                ToggleFreeze(rb);
            }
        }

        // C = duplicate.
        if (Input.GetKeyDown(KeyCode.C))
        {
            if (TryGetAimedNetworkBehaviour(camera, out var behaviour))
            {
                DuplicateProp(behaviour);
            }
            else
            {
                LogThrottled("Duplicate: no networked prop under the crosshair.");
            }
        }

        // Delete.
        if (Input.GetKeyDown(KeyCode.Delete))
        {
            if (TryGetAimedDynamicBody(camera, out var rb))
            {
                DeleteProp(rb.gameObject);
            }
            else
            {
                LogThrottled("Delete: no dynamic prop under the crosshair.");
            }
        }

        // [ scale down, ] scale up.
        if (Input.GetKeyDown(KeyCode.LeftBracket))
        {
            ScaleAimed(camera, 1f / Mathf.Max(scaleStep, 1.01f));
        }
        if (Input.GetKeyDown(KeyCode.RightBracket))
        {
            ScaleAimed(camera, Mathf.Max(scaleStep, 1.01f));
        }

        // K = recolor the aimed prop (cycles the palette).
        if (Input.GetKeyDown(KeyCode.K))
        {
            RecolorAimed(camera);
        }

        // , decrease mass, . increase mass on the aimed prop.
        if (Input.GetKeyDown(KeyCode.Comma))
        {
            ChangeAimedMass(camera, -massStep);
        }
        if (Input.GetKeyDown(KeyCode.Period))
        {
            ChangeAimedMass(camera, massStep);
        }
    }

    /// <summary>Tints every Renderer on the aimed prop to the next palette colour.</summary>
    private void RecolorAimed(Camera camera)
    {
        if (!TryGetAimedDynamicBody(camera, out var rb))
        {
            LogThrottled("Recolor: no dynamic prop under the crosshair.");
            return;
        }

        var color = RecolorPalette[recolorIndex % RecolorPalette.Length];
        recolorIndex++;

        // Apply to all Renderers on the prop. Use material.color (instances the material so we don't
        // tint every other prop sharing it), guarding materials that have no _Color property.
        var renderers = rb.GetComponentsInChildren<Renderer>();
        var changed = 0;
        foreach (var r in renderers)
        {
            if (r == null)
            {
                continue;
            }
            var mats = r.materials; // instanced copies
            foreach (var m in mats)
            {
                if (m != null && m.HasProperty(ColorPropertyId))
                {
                    m.color = color;
                    changed++;
                }
            }
        }

        if (changed == 0)
        {
            LogThrottled("Recolor: aimed prop has no colour-capable materials.");
        }
    }

    /// <summary>Adjusts the aimed prop's Rigidbody mass by delta (clamped to a sane minimum).</summary>
    private void ChangeAimedMass(Camera camera, float delta)
    {
        if (!TryGetAimedDynamicBody(camera, out var rb))
        {
            LogThrottled("Mass: no dynamic prop under the crosshair.");
            return;
        }

        rb.mass = Mathf.Max(MinMass, rb.mass + delta);
    }

    private void DuplicateProp(HawkNetworkBehaviour behaviour)
    {
        if (behaviour == null)
        {
            return;
        }

        try
        {
            // Offset the copy a little so it doesn't spawn perfectly overlapping the original.
            var pos = behaviour.transform.position + Vector3.up * 1.0f;
            NetworkPrefab.DuplicateNetworkPrefab(behaviour, null, pos, behaviour.transform.rotation);
        }
        catch (Exception ex)
        {
            LogThrottled("Duplicate failed: " + ex.Message);
        }
    }

    private void DeleteProp(GameObject go)
    {
        if (go == null)
        {
            return;
        }

        // Never delete what we're holding without first releasing (avoids a dangling grabbedBody).
        if (grabbedBody != null && grabbedBody.gameObject == go)
        {
            ReleaseGrab();
        }

        // Make sure it's no longer tracked as frozen.
        var rb = go.GetComponent<Rigidbody>();
        if (rb != null)
        {
            frozenBodies.Remove(rb);
        }

        try
        {
            VanishComponent.VanishAndDestroy(go);
        }
        catch (Exception ex)
        {
            LogThrottled("Delete failed: " + ex.Message);
        }
    }

    private void ScaleAimed(Camera camera, float factor)
    {
        if (!TryGetAimedDynamicBody(camera, out var rb))
        {
            LogThrottled("Scale: no dynamic prop under the crosshair.");
            return;
        }

        // Scale the prop's root transform so colliders + visuals + HawkTransformSync(scale) all follow.
        var t = rb.transform;
        var current = t.localScale.x; // props are uniformly scaled; use x as the representative axis
        var next = Mathf.Clamp(current * factor, MinScale, MaxScale);
        t.localScale = new Vector3(next, next, next);
    }

    // ============================================================================================
    // FREEZE
    // ============================================================================================

    private void ToggleFreeze(Rigidbody rb)
    {
        if (rb == null || !rb)
        {
            return;
        }

        if (frozenBodies.ContainsKey(rb))
        {
            // Unfreeze: restore the kinematic state we saved when freezing.
            rb.isKinematic = frozenBodies[rb];
            frozenBodies.Remove(rb);
        }
        else
        {
            // Freeze: remember the original state, then pin it in place.
            frozenBodies[rb] = rb.isKinematic;
            rb.velocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.isKinematic = true;
        }
    }

    /// <summary>Restores every cached frozen Rigidbody and clears the set.</summary>
    private void UnfreezeAll()
    {
        foreach (var kvp in frozenBodies)
        {
            if (kvp.Key) // skip destroyed bodies
            {
                kvp.Key.isKinematic = kvp.Value;
            }
        }
        frozenBodies.Clear();
    }

    // ============================================================================================
    // RAYCAST / VALIDATION HELPERS
    // ============================================================================================

    /// <summary>Raycasts from the exact centre of the screen out to ToolgunRayLength.</summary>
    private static bool TryRaycastCenter(Camera camera, out RaycastHit hit)
    {
        hit = default;
        if (camera == null)
        {
            return false;
        }

        var ray = camera.ScreenPointToRay(new Vector3(Screen.width / 2f, Screen.height / 2f, 0f));
        return Physics.Raycast(ray, out hit, ToolgunRayLength, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
    }

    /// <summary>True if go is a dynamic prop we may grab/act on (Rigidbody + WorldDynamicObject/HawkNetworkBehaviour, not player/vehicle).</summary>
    private static bool IsValidDynamicProp(GameObject go)
    {
        if (go == null)
        {
            return false;
        }

        // Exclude players and vehicles outright (they have their own networked controllers and grabbing
        // them would break the game / desync).
        if (go.GetComponentInParent<PlayerCharacter>() != null) return false;
        if (go.GetComponentInParent<PlayerController>() != null) return false;
        if (go.GetComponentInParent<PlayerBody>() != null) return false;
        if (go.GetComponentInParent<PlayerVehicle>() != null) return false;

        // Anything that reached here has a Rigidbody (callers check hit.rigidbody) and is not a
        // player or vehicle — i.e. a movable physics prop, exactly what a physgun should grab.
        // The old check ALSO required a WorldDynamicObject/HawkNetworkBehaviour, but many grabbable
        // WL props don't carry those exact components, so nothing ever qualified (crosshair never
        // turned green). Static map geometry is already excluded by having no Rigidbody.
        return true;
    }


    /// <summary>Finds the Rigidbody of the valid dynamic prop under the crosshair.</summary>
    private bool TryGetAimedDynamicBody(Camera camera, out Rigidbody rb)
    {
        rb = null;
        if (!TryRaycastCenter(camera, out var hit))
        {
            return false;
        }

        if (hit.rigidbody == null || !IsValidDynamicProp(hit.rigidbody.gameObject))
        {
            return false;
        }

        rb = hit.rigidbody;
        return true;
    }

    /// <summary>
    /// Finds the HawkNetworkBehaviour of the prop under the crosshair (climbing parents), required for
    /// duplication. Excludes players/vehicles.
    /// </summary>
    private bool TryGetAimedNetworkBehaviour(Camera camera, out HawkNetworkBehaviour behaviour)
    {
        behaviour = null;
        if (!TryRaycastCenter(camera, out var hit))
        {
            return false;
        }

        var go = hit.collider != null ? hit.collider.gameObject : null;
        if (go == null || !IsValidDynamicProp(go))
        {
            return false;
        }

        behaviour = go.GetComponentInParent<HawkNetworkBehaviour>();
        return behaviour != null;
    }

    // ============================================================================================
    // PHYSGUN BEAM (visual)
    // ============================================================================================

    /// <summary>Lazily creates (and reuses) the LineRenderer used to draw the physgun beam.</summary>
    private LineRenderer EnsureBeam()
    {
        if (beam)
        {
            return beam;
        }

        var go = new GameObject("lstwo.PhysgunBeam");
        beam = go.AddComponent<LineRenderer>();
        beam.useWorldSpace = true;
        beam.positionCount = 2;
        beam.numCapVertices = 4;
        beam.numCornerVertices = 4;
        beam.startWidth = 0.06f;
        beam.endWidth = 0.06f;
        beam.textureMode = LineTextureMode.Stretch;
        beam.alignment = LineAlignment.View;
        beam.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        beam.receiveShadows = false;

        // "Unlit/Color" can be stripped in 1.0.0.3 (see the ESP shader fix), so use a fallback
        // chain; Sprites/Default honours the per-vertex line colours below.
        var sh = Shader.Find("Sprites/Default")
                 ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                 ?? Shader.Find("Hidden/Internal-Colored")
                 ?? Shader.Find("Unlit/Color");
        if (sh != null)
        {
            beam.material = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
        }

        beam.startColor = new Color(0.25f, 0.85f, 1f, 0.9f); // physgun cyan at the gun
        beam.endColor = new Color(0.85f, 0.97f, 1f, 0.9f);   // brighter at the prop
        return beam;
    }

    /// <summary>Shows the beam between origin and end.</summary>
    private void UpdateBeam(Vector3 origin, Vector3 end)
    {
        var lr = EnsureBeam();
        if (!lr)
        {
            return;
        }
        lr.enabled = true;
        lr.SetPosition(0, origin);
        lr.SetPosition(1, end);
    }

    /// <summary>Hides the beam (kept allocated for reuse).</summary>
    private void HideBeam()
    {
        if (beam)
        {
            beam.enabled = false;
        }
    }

    /// <summary>Approx. world position the beam emanates from (player chest/hand height).</summary>
    private static bool TryGetHandOrigin(out Vector3 origin)
    {
        origin = Vector3.zero;
        if (!GameInstance.InstanceExists)
        {
            return false;
        }
        var c = GameInstance.Instance.GetFirstLocalPlayerController();
        if (!c)
        {
            return false;
        }
        var ch = c.GetPlayerCharacter();
        if (!ch)
        {
            return false;
        }
        origin = ch.GetPlayerPosition() + Vector3.up * 0.6f;
        return true;
    }

    // ============================================================================================
    // AIM INDICATOR (screen-centre crosshair + world-space target highlight)
    // ============================================================================================

    private void UpdateAimIndicator(Camera camera)
    {
        EnsureCrosshair().show = true;

        // While holding, the beam is the indicator — hide the target marker (crosshair stays green).
        if (grabbedBody != null)
        {
            HideMarker();
            crosshair.onTarget = true;
            return;
        }

        // Not holding: snap the marker onto the valid prop under the crosshair (green crosshair);
        // hide it (white crosshair) when there's nothing grabbable there.
        if (TryRaycastCenter(camera, out var hit) && hit.rigidbody != null && IsValidDynamicProp(hit.rigidbody.gameObject))
        {
            var m = EnsureMarker();
            m.transform.position = hit.point;
            var dist = Vector3.Distance(camera.transform.position, hit.point);
            var s = Mathf.Clamp(dist * 0.03f, 0.08f, 0.6f); // keep it visible at any range
            m.transform.localScale = new Vector3(s, s, s);
            if (!m.activeSelf)
            {
                m.SetActive(true);
            }
            crosshair.onTarget = true;
        }
        else
        {
            HideMarker();
            crosshair.onTarget = false;
        }
    }

    private void HideAimIndicator()
    {
        HideMarker();
        if (crosshair)
        {
            crosshair.show = false;
        }
    }

    private void HideMarker()
    {
        if (aimMarker && aimMarker.activeSelf)
        {
            aimMarker.SetActive(false);
        }
    }

    /// <summary>Small glowing sphere (no collider, so it never blocks our own raycast) snapped onto the aimed prop.</summary>
    private GameObject EnsureMarker()
    {
        if (aimMarker)
        {
            return aimMarker;
        }

        aimMarker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        aimMarker.name = "lstwo.PhysgunAimMarker";

        var col = aimMarker.GetComponent<Collider>();
        if (col)
        {
            UnityEngine.Object.Destroy(col); // crucial: must not be hit by our own centre raycast
        }

        var mr = aimMarker.GetComponent<MeshRenderer>();
        if (mr)
        {
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            var sh = Shader.Find("Sprites/Default")
                     ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                     ?? Shader.Find("Hidden/Internal-Colored")
                     ?? Shader.Find("Unlit/Color");
            if (sh != null)
            {
                mr.material = new Material(sh) { hideFlags = HideFlags.HideAndDontSave, color = new Color(0.3f, 0.95f, 1f, 0.7f) };
            }
        }

        aimMarker.transform.localScale = Vector3.one * 0.15f;
        aimMarker.SetActive(false);
        return aimMarker;
    }

    private PhysgunCrosshair EnsureCrosshair()
    {
        if (crosshair)
        {
            return crosshair;
        }
        var go = new GameObject("lstwo.PhysgunCrosshair");
        crosshair = go.AddComponent<PhysgunCrosshair>();
        return crosshair;
    }

    /// <summary>Screen-centre dot drawn via OnGUI. White normally, green when aiming at a grabbable prop.</summary>
    private class PhysgunCrosshair : MonoBehaviour
    {
        public bool show;
        public bool onTarget;
        private static Texture2D _dot;

        private void OnGUI()
        {
            if (!show)
            {
                return;
            }
            if (_dot == null)
            {
                _dot = new Texture2D(1, 1);
                _dot.SetPixel(0, 0, Color.white);
                _dot.Apply();
            }

            // On a grabbable target: big, garish bright-green marker so it's unmistakable.
            // Otherwise: small dim white dot.
            var prev = GUI.color;
            float cx = Screen.width / 2f;
            float cy = Screen.height / 2f;
            if (onTarget)
            {
                GUI.color = new Color(0f, 1f, 0.08f, 1f); // pure bright green
                const float s = 20f;
                GUI.DrawTexture(new Rect(cx - s / 2f, cy - s / 2f, s, s), _dot);
            }
            else
            {
                GUI.color = new Color(1f, 1f, 1f, 0.5f);
                const float s = 6f;
                GUI.DrawTexture(new Rect(cx - s / 2f, cy - s / 2f, s, s), _dot);
            }
            GUI.color = prev;
        }
    }

    // ============================================================================================
    // GAME-STATE HELPERS
    // ============================================================================================

    /// <summary>The active gameplay camera, or null if not available. Guards every link in the chain.</summary>
    private static Camera GetGameplayCamera()
    {
        if (!GameInstance.InstanceExists)
        {
            return null;
        }

        var controller = GameInstance.Instance.GetFirstLocalPlayerController();
        if (!controller)
        {
            return null;
        }

        var character = controller.GetPlayerCharacter();
        if (!character)
        {
            return null;
        }

        var gameplayCamera = character.GetGameplayCamera();
        if (!gameplayCamera)
        {
            return null;
        }

        return gameplayCamera.GetCamera();
    }

    /// <summary>True when we are the authoritative server (solo/host). Offline solo counts as server.</summary>
    private static bool IsServerSession()
    {
        var manager = HawkNetworkManager.DefaultInstance;
        if (manager == null)
        {
            return false;
        }

        // Offline (true single-player) is authoritative; a hosted server is authoritative.
        return manager.IsOffline() || manager.IsServer();
    }

    private void LogThrottled(string message)
    {
        if (Time.realtimeSinceStartup - lastLogTime < LogCooldown)
        {
            return;
        }
        lastLogTime = Time.realtimeSinceStartup;
        Debug.Log("[lstwoMODS Physgun] " + message);
    }
}

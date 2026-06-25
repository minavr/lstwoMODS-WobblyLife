using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using lstwoMODS_WobblyLife.UI.TabMenus;

namespace lstwoMODS_WobblyLife.Hacks;

// Prevents the LOCAL player from being knocked out specifically by FALL impacts
// (landing from height), while leaving normal ragdoll / combat / slam knockouts intact.
//
// The game has NO dedicated "OnLand" knockout handler. The fall-impact knockout lives in
// PlayerCharacterMovement.OnRagdollCollisionEnter(RagdollPart, Collision): for each contact
// it computes num2 = relativeVelocity.magnitude * |Dot(contact.normal, relativeVelocity.normalized)|
// and, when num2 >= 20f (MinForceForKnockout) with both hand joints present and the hit object
// not IPlayerCharacterNonKnockout, calls ragdollController.Knockout(). Landing from height drives
// relativeVelocity high, so this is the fall path. (Verified against BOTH decompiles: signature is
// byte-for-byte identical in the 0.9.6.5 compile reference (line 154350) and live 1.0.0.3
// (line 198097, real body with the num2>=20f Knockout call). No reflection needed.)
//
// We use a HarmonyPrefix (never a transpiler) that returns false to SKIP the original method ONLY
// when the impact is a downward landing (a strongly vertical relative velocity against an upward
// contact normal). That suppresses fall knockouts but leaves sideways slams / combat knockouts and
// the rest of the collision sound/jump bookkeeping intact (they run via the original method).
public class NoFallDamage : BaseHack
{
    public override string Name => "(azza) No Fall Damage";

    public override string Description =>
        "Stops the local player from being knocked out by fall impacts (landing from height). " +
        "Normal ragdoll, combat and sideways-slam knockouts are left intact. " +
        "Server-authoritative: works in solo / when you host; as a pure client the host decides your knockout.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    // Toggle state. Read by the Harmony patch below. Distinctly named to avoid any clash with an
    // inherited member; referenced fully-qualified from the patch class.
    public static bool falldamageEnabled = false;

    private Toggle enableToggle;
    private Text statusLabel;

    public override void ConstructUI(GameObject root)
    {
        // Register the prefix patch (unique Harmony id; prefix/postfix only, never a transpiler).
        try
        {
            new Harmony("NotAzza.nofalldamage").PatchAll(typeof(NoFallDamagePatches));
        }
        catch (Exception e)
        {
            Debug.LogWarning("[NoFallDamage] Failed to register Harmony patch: " + e);
        }

        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateLabel("<b>No Fall Damage</b>");

        ui.AddSpacer(6);

        enableToggle = ui.CreateToggle(
            "lstwo.NoFallDamage.Enable",
            "Enable No Fall Damage (Only for you)",
            (b) =>
            {
                falldamageEnabled = b;
                SetStatus(b
                    ? "Enabled - fall-impact knockouts are suppressed for the local player."
                    : "Disabled - normal fall behaviour restored.");
            },
            falldamageEnabled);

        ui.AddSpacer(6);

        statusLabel = ui.CreateLabel(falldamageEnabled
            ? "Enabled - fall-impact knockouts are suppressed for the local player."
            : "Disabled - normal fall behaviour restored.");

        ui.AddSpacer(6);
    }

    public override void RefreshUI()
    {
        if (enableToggle != null)
        {
            enableToggle.isOn = falldamageEnabled;
        }
    }

    public override void Update()
    {
    }

    private void SetStatus(string text)
    {
        if (statusLabel != null)
        {
            statusLabel.text = text;
        }
    }
}

public static class NoFallDamagePatches
{
    // A landing impact is characterised by a strongly VERTICAL relative velocity (Unity reports
    // collision.relativeVelocity with a large |y| on landing - the game itself keys its "Landed"
    // sound off relativeVelocity.y >= 7.5f) against a contact whose normal points roughly UP
    // (you landed ON something). We only suppress the knockout for that case, leaving sideways
    // slam / object-thrown / combat knockouts to proceed through the original method.
    private const float VerticalDominance = 0.6f; // |vy| / |v| must be at least this to count as a fall.
    private const float UpwardNormalDot = 0.5f;    // contact normal must point at least this far up.

    [HarmonyPatch(typeof(PlayerCharacterMovement), "OnRagdollCollisionEnter")]
    [HarmonyPrefix]
    public static bool Prefix(PlayerCharacterMovement __instance, RagdollPart ragdollPart, Collision collision)
    {
        try
        {
            // Toggle off -> let the game run normally.
            if (!NoFallDamage.falldamageEnabled)
            {
                return true;
            }

            if (__instance == null || collision == null)
            {
                return true;
            }

            // Only ever affect the LOCAL owner's character. Same owner-check chain used across the
            // codebase (MovementManager.cs). Server-authoritative method, so this fully prevents the
            // knockout in solo / host play; as a pure client this method does not run locally.
            var body = __instance.GetPlayerBody();
            if (body == null)
            {
                return true;
            }

            var character = body.GetPlayerCharacter();
            if (character == null)
            {
                return true;
            }

            var controller = character.GetPlayerController();
            if (controller == null || controller.networkObject == null || !controller.networkObject.IsOwner())
            {
                return true;
            }

            // Fall-specific discrimination: only suppress a downward landing impact. If this is not a
            // vertical landing (e.g. a sideways slam or being hit by an object), let the original run
            // so normal knockout/combat behaviour is preserved.
            if (!IsDownwardLandingImpact(collision))
            {
                return true;
            }

            // Skip the original OnRagdollCollisionEnter for this (fall) impact, preventing
            // ragdollController.Knockout() from being called. Returning false also skips the impact
            // sound / CheckJump for this specific landing hit, which is the acceptable trade-off for
            // a clean "no fall damage" lever (no transpiler / IL editing is used).
            return false;
        }
        catch
        {
            // Never let an exception escape into the physics collision callback.
            return true;
        }
    }

    private static bool IsDownwardLandingImpact(Collision collision)
    {
        try
        {
            Vector3 relVel = collision.relativeVelocity;
            float magnitude = relVel.magnitude;
            if (magnitude < 0.0001f)
            {
                return false;
            }

            // Relative velocity must be dominated by its vertical component (a fall, not a sideways hit).
            if (Mathf.Abs(relVel.y) / magnitude < VerticalDominance)
            {
                return false;
            }

            // At least one contact normal must point roughly upward (we landed on top of a surface).
            int contactCount = collision.contactCount;
            for (int i = 0; i < contactCount; i++)
            {
                ContactPoint contact = collision.GetContact(i);
                if (Vector3.Dot(contact.normal, Vector3.up) >= UpwardNormalDot)
                {
                    return true;
                }
            }

            return false;
        }
        catch
        {
            return false;
        }
    }
}

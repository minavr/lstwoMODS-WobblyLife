using lstwoMODS_Core;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

public class SizeChanger : PlayerBasedHack
{
    public override string Name => "Size Changer";
    public override string Description => "";
    public override HacksTab HacksTab => null;

    // Per-limb scale percentages (100 = normal). When a "Scale Body" control has
    // been applied we keep enforcing the scales every frame so the wobbly ragdoll
    // physics (which constantly resets transforms) can't undo them.
    private bool scaleBodyActive;
    private float headPercent = 100f;
    private float armPercent = 100f;
    private float legPercent = 100f;

    private enum LimbType
    {
        None,
        Head,
        Arm,
        Leg
    }

    public float PlayerSize
    {
        get
        {
            if (Player == null || !Player.Character)
            {
                return 1f;
            }

            var ragdollParts = Player.Character.GetComponentsInChildren<RagdollPart>();
            if (ragdollParts == null || ragdollParts.Length == 0)
            {
                return 1f;
            }

            return ragdollParts[0].transform.localScale.x;
        }
        set
        {
            if (Player == null || !Player.Character)
            {
                return;
            }

            var ragdollParts = Player.Character.GetComponentsInChildren<RagdollPart>();
            if (ragdollParts == null)
            {
                return;
            }

            foreach (var part in ragdollParts)
            {
                part.transform.localScale = new(value, value, value);
            }
        }
    }

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        var lib = ui.CreateLIBTrio("Change Player Character Size", "lstwo.SizeChanger.ChangeSize", "1.0");
        lib.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        lib.Button.OnClick = () =>
        {
            if (float.TryParse(lib.Input.Text, out var size))
            {
                PlayerSize = size;
            }
        };

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Scale Body</b>");

        ui.AddSpacer(6);

        // Independent limb scaling as percentages (100 = normal, 200 = 2x, 50 = half).
        var headLib = ui.CreateLIBTrio("Head Scale (%)", "lstwo.SizeChanger.HeadScale", "100");
        headLib.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        headLib.Button.OnClick = () =>
        {
            if (float.TryParse(headLib.Input.Text, out var pct))
            {
                headPercent = pct;
                scaleBodyActive = true;
                ApplyLimbScales();
            }
        };

        ui.AddSpacer(6);

        var armLib = ui.CreateLIBTrio("Arm Scale (%)", "lstwo.SizeChanger.ArmScale", "100");
        armLib.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        armLib.Button.OnClick = () =>
        {
            if (float.TryParse(armLib.Input.Text, out var pct))
            {
                armPercent = pct;
                scaleBodyActive = true;
                ApplyLimbScales();
            }
        };

        ui.AddSpacer(6);

        var legLib = ui.CreateLIBTrio("Leg Scale (%)", "lstwo.SizeChanger.LegScale", "100");
        legLib.Input.Component.characterValidation = InputField.CharacterValidation.Decimal;
        legLib.Button.OnClick = () =>
        {
            if (float.TryParse(legLib.Input.Text, out var pct))
            {
                legPercent = pct;
                scaleBodyActive = true;
                ApplyLimbScales();
            }
        };

        ui.AddSpacer(6);
    }

    public override void RefreshUI()
    {
    }

    public override void Update()
    {
        // Reapply every frame so wobbly ragdoll physics doesn't reset the limb scales.
        if (scaleBodyActive)
        {
            ApplyLimbScales();
        }
    }

    private void ApplyLimbScales()
    {
        if (Player == null || !Player.Character)
        {
            return;
        }

        var ragdollParts = Player.Character.GetComponentsInChildren<RagdollPart>();
        if (ragdollParts == null)
        {
            return;
        }

        var head = headPercent / 100f;
        var arm = armPercent / 100f;
        var leg = legPercent / 100f;

        foreach (var part in ragdollParts)
        {
            if (!part)
            {
                continue;
            }

            switch (ClassifyLimb(part))
            {
                case LimbType.Head:
                    part.transform.localScale = new(head, head, head);
                    break;
                case LimbType.Arm:
                    part.transform.localScale = new(arm, arm, arm);
                    break;
                case LimbType.Leg:
                    part.transform.localScale = new(leg, leg, leg);
                    break;
            }
        }
    }

    // Classify a RagdollPart as head / arm / leg. Primary method is component-based
    // (the game tags limbs with RagdollHead / RagdollUpperArm / RagdollHandJoint /
    // RagdollUpperLeg / RagdollFoot marker components), with a case-insensitive
    // GameObject-name fallback so unusual rigs still get classified.
    private static LimbType ClassifyLimb(RagdollPart part)
    {
        if (!part)
        {
            return LimbType.None;
        }

        // Component markers: check the part itself, its children and its parents,
        // since these markers may sit on a neighbouring transform of the same limb.
        if (HasComponentInHierarchy<RagdollHead>(part))
        {
            return LimbType.Head;
        }

        if (HasComponentInHierarchy<RagdollUpperArm>(part) || HasComponentInHierarchy<RagdollHandJoint>(part))
        {
            return LimbType.Arm;
        }

        if (HasComponentInHierarchy<RagdollUpperLeg>(part) || HasComponentInHierarchy<RagdollFoot>(part))
        {
            return LimbType.Leg;
        }

        // Name-based fallback (case-insensitive, tolerant).
        var name = part.name != null ? part.name.ToLowerInvariant() : string.Empty;

        if (name.Contains("head") || name.Contains("neck"))
        {
            return LimbType.Head;
        }

        if (name.Contains("arm") || name.Contains("hand") || name.Contains("wrist") || name.Contains("elbow") || name.Contains("shoulder"))
        {
            return LimbType.Arm;
        }

        if (name.Contains("leg") || name.Contains("foot") || name.Contains("feet") || name.Contains("knee") || name.Contains("shin") || name.Contains("thigh") || name.Contains("calf") || name.Contains("ankle"))
        {
            return LimbType.Leg;
        }

        return LimbType.None;
    }

    private static bool HasComponentInHierarchy<T>(Component from) where T : Component
    {
        if (!from)
        {
            return false;
        }

        if (from.GetComponent<T>() != null)
        {
            return true;
        }

        if (from.GetComponentInChildren<T>(true) != null)
        {
            return true;
        }

        if (from.GetComponentInParent<T>() != null)
        {
            return true;
        }

        return false;
    }
}

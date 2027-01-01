using System;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using NegativeHealth.NegativeHealthCode.Powers;
using NegativeHealth.NegativeHealthCode.Config;

namespace NegativeHealth.NegativeHealthCode.Patches;

// A downed boss has zero or negative displayed HP, which the vanilla bar
// cannot draw: its fill (HpForeground) is anchored to the LEFT edge of the
// bar, so a negative amount collapses into a meaningless 12px stub.
//
// Instead, the downed HP becomes an unbounded trail hanging off the LEFT
// edge of the bar, growing further left the deeper into the negative the
// boss goes — big numbers literally stick out of the bar. Growth is
// logarithmic so the trail stays readable at any magnitude:
//
//     width = barWidth × log10(1 + |displayed HP| ÷ original max HP)
//
// i.e. one extra bar width per tenfold of overkill past the boss's max HP
// (−40/100 ≈ 30px, −1,000/100 ≈ one bar width, −10,000/100 ≈ two).
//
// The segment is parented to HpBarContainer rather than into the fill's
// Mask, because Mask and HpForegroundContainer both set clip_children and
// would cut anything drawn outside the bar's rectangle. HpBarContainer
// does not clip, so the trail runs until the viewport clips it.
//
// The LayeredFill style instead repaints the bar interior: a mirrored
// (right-anchored) fill that grows leftward — the exact inverse of the
// vanilla left-anchored fill — in eras whose HP ranges double every time.
// For a boss with original max HP M the era boundaries are M × (2ᵏ − 1):
// 0..−M, −M..−3M, −3M..−7M, −7M..−15M (100, 300, 700, 1500 for M = 100).
// Each era paints its color over the previous era's completed layer and
// the four colors (green, cyan, magenta, red by default, all four
// customizable in the settings) cycle forever, so the bar
// churns through color bands at exponentially decreasing speed. Both
// layers live inside the fill container: clipped to the bar, under the
// HP label, drawn with the same art as the vanilla fill.
[HarmonyPatch(typeof(NHealthBar), "RefreshForeground")]
public static class DownedBarPatch
{
    private static void Postfix(NHealthBar __instance)
    {
        DownedBar.Refresh(__instance);
    }
}

internal static class DownedBar
{
    private const string SegmentNodeName = "DownedHpForeground";
    private const string PrevLayerNodeName = "DownedHpLayerPrev";
    private const string CurLayerNodeName = "DownedHpLayerCur";

    // Era k is painted with layer color (k mod 4), so the palette repeats
    // every four eras. The four colors themselves are config properties:
    // all four are user-customizable in the settings, shown only while
    // the LayeredFill style is selected.
    private static Color GetLayerColor(int era)
    {
        return (era % 4) switch
        {
            0 => NegativeHealthConfig.LayerColor1,
            1 => NegativeHealthConfig.LayerColor2,
            2 => NegativeHealthConfig.LayerColor3,
            _ => NegativeHealthConfig.LayerColor4,
        };
    }

    public static void Refresh(NHealthBar bar)
    {
        Creature? creature = Field<Creature>(bar, "_creature");

        if (creature == null)
        {
            return;
        }

        DownedBossPower? power = creature.GetPower<DownedBossPower>();

        if (power is not { IsDowned: true })
        {
            // Not downed (anymore): nothing of ours may stay on screen, and
            // the vanilla fill owns the bar again. Look the nodes up
            // without creating them — most bars are never downed.
            FindSegment(bar)?.Hide();
            HideLayers(bar);
            return;
        }

        Control? foreground = Field<Control>(bar, "_hpForeground");
        Control? container = Field<Control>(bar, "_hpForegroundContainer");
        Control? barContainer = bar.HpBarContainer;

        if (foreground == null
            || container == null
            || barContainer == null
            || power.OriginalMaxHp <= 0
            || container.Size.X <= 0f)
        {
            return;
        }

        // RefreshForeground just re-showed the vanilla layers; while downed
        // they would draw a stub of real HP that no longer exists.
        foreground.Hide();
        Field<Control>(bar, "_poisonForeground")?.Hide();
        Field<Control>(bar, "_doomForeground")?.Hide();
        Field<Control>(bar, "_hpMiddleground")?.Hide();

        // The LayeredFill style repaints the bar interior instead of
        // drawing anything outside it; every other style draws no layers.
        if (NegativeHealthConfig.HealthBarStyle == HpBarStyle.LayeredFill)
        {
            FindSegment(bar)?.Hide();
            RefreshLayers(bar, container, power);
            return;
        }

        HideLayers(bar);

        if (NegativeHealthConfig.HealthBarStyle != HpBarStyle.ExtendingTrail)
        {
            FindSegment(bar)?.Hide();
            return;
        }

        // Displayed HP is zero or negative from the moment the boss goes
        // downed, so this is the size of the "debt" the boss has racked up.
        float magnitude = Math.Max(0f, (float)(-power.DisplayedHp));
        float barWidth = container.Size.X;
        float width2 = barWidth * 1.05f * MathF.Log10(1f + 8f * magnitude / power.OriginalMaxHp);
        float width = barWidth * 2.36f * MathF.Pow(magnitude / (magnitude + 3.4f * power.OriginalMaxHp), 0.58f);

        Control? segment = GetOrCreateFillCopy(bar, barContainer, SegmentNodeName, asFirstChild: true);

        if (segment == null)
        {
            return;
        }

        // HpBarContainer coordinates, full-rect anchors like the fill
        // container itself: the trail's right edge sits at the fill's left
        // edge and its left edge runs outward from there with no bound.
        segment.AnchorLeft = 0f;
        segment.AnchorTop = 0f;
        segment.AnchorRight = 1f;
        segment.AnchorBottom = 1f;
        segment.OffsetLeft = container.OffsetLeft - width;
        segment.OffsetRight = container.OffsetLeft - barContainer.Size.X;
        segment.OffsetTop = container.OffsetTop;
        segment.OffsetBottom = container.OffsetBottom;
        segment.SelfModulate = NegativeHealthConfig.TrailColor;
        segment.Visible = width > 1f;
    }

    // The trail and the layered fill are copies of the vanilla fill (same
    // texture and patch margins, so they are drawn with exactly the same
    // art), added once to their parent and then only ever touched by us.
    // The trail is inserted as the first child of the bar container so the
    // bar background and the HP label always draw over it; the layers are
    // appended to the fill container so each era paints over the previous
    // one (creation order: previous era first, current era second).
    private static Control? GetOrCreateFillCopy(NHealthBar bar, Node parent, string nodeName, bool asFirstChild)
    {
        Control? copy = parent.GetNodeOrNull<Control>(nodeName);

        if (copy != null)
        {
            return copy;
        }

        if (Field<Control>(bar, "_hpForeground") is not NinePatchRect template)
        {
            return null;
        }

        if (template.Duplicate() is not NinePatchRect duplicate)
        {
            MainFile.Logger.Info("Could not duplicate the health bar fill.");
            return null;
        }

        duplicate.Name = nodeName;

        // Never intercept the mouse: the bar must stay hover-transparent
        // exactly like the rest of the health bar UI.
        duplicate.MouseFilter = Control.MouseFilterEnum.Ignore;

        parent.AddChild(duplicate);

        if (asFirstChild)
        {
            parent.MoveChild(duplicate, 0);
        }

        return duplicate;
    }

    private static Control? FindSegment(NHealthBar bar)
    {
        return bar.HpBarContainer?.GetNodeOrNull<Control>(SegmentNodeName);
    }

    // Hides both layered-fill nodes without creating them — called on
    // every refresh of a bar that is not (or no longer) using the style.
    private static void HideLayers(NHealthBar bar)
    {
        Control? container = Field<Control>(bar, "_hpForegroundContainer");
        container?.GetNodeOrNull<Control>(PrevLayerNodeName)?.Hide();
        container?.GetNodeOrNull<Control>(CurLayerNodeName)?.Hide();
    }

    // The LayeredFill style: a mirrored fill that grows from the RIGHT
    // edge — the exact inverse of the vanilla left-anchored fill — in eras
    // whose HP range doubles every time. For original max HP M the era
    // bounds are M × (2ᵏ − 1): 0..−M, −M..−3M, −3M..−7M, −7M..−15M
    // (100, 300, 700, 1500 for M = 100). Era k paints its configured
    // color (k mod 4) over the previous era's completed (full-width)
    // layer, so the bar shows the previous era's color wherever the
    // current band has not reached yet, and the four colors (green,
    // cyan, magenta, red by default) cycle forever. Both layers live
    // inside the fill container: clipped to the bar, under the HP label,
    // drawn with the vanilla fill's own art.
    private static void RefreshLayers(NHealthBar bar, Control container, DownedBossPower power)
    {
        float originalMaxHp = power.OriginalMaxHp;
        float magnitude = Math.Max(0f, (float)(-power.DisplayedHp));

        // Debt measured in "bars" of the original max HP. Era k covers
        // ratio ∈ (2ᵏ − 1, 2ᵏ⁺¹ − 1], so k = ceil(log2(ratio + 1)) − 1.
        float ratio = magnitude / originalMaxHp;
        int era = Math.Max(0, (int)MathF.Ceiling(MathF.Log2(ratio + 1f)) - 1);

        // How far through the current era the bar is: 0 at the era's lower
        // bound, 1 at its upper bound (exact at both boundaries).
        float fraction = Math.Clamp((ratio + 1f) / MathF.Pow(2f, era) - 1f, 0f, 1f);

        float width = container.Size.X;
        float height = container.Size.Y;

        Control? prevLayer = GetOrCreateFillCopy(bar, container, PrevLayerNodeName, asFirstChild: false);
        Control? curLayer = GetOrCreateFillCopy(bar, container, CurLayerNodeName, asFirstChild: false);

        if (prevLayer == null || curLayer == null)
        {
            return;
        }

        // The previous era finished at full width; the current band is
        // painted over its right-hand side. Era 0 has nothing underneath:
        // the bar was empty when the boss went down.
        if (era == 0)
        {
            prevLayer.Hide();
        }
        else
        {
            prevLayer.Position = Vector2.Zero;
            prevLayer.Size = new Vector2(width, height);
            prevLayer.SelfModulate = GetLayerColor(era - 1);
            prevLayer.Show();
        }

        // Right-anchored band: its right edge stays at the bar's right edge
        // and its left edge sweeps leftward as the era fills — the mirror
        // of the vanilla left-anchored fill.
        float bandWidth = width * fraction;
        curLayer.Position = new Vector2(width - bandWidth, 0f);
        curLayer.Size = new Vector2(bandWidth, height);
        curLayer.SelfModulate = GetLayerColor(era);
        curLayer.Show();
    }

    private static T? Field<T>(NHealthBar bar, string name) where T : class
    {
        return Traverse.Create(bar).Field(name).GetValue<T>();
    }
}

using System;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using NegativeHealth.NegativeHealthCode.Powers;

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

    // The vanilla fill is (0.8, 0.047, 0.047); this is that red pulled well
    // down so the downed reserve reads as a different kind of HP.
    private static readonly Color SegmentColor = new(0.8f, 0.047f, 0.047f);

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
            // the vanilla fill owns the bar again. Look the segment up
            // without creating it — most bars are never downed.
            FindSegment(bar)?.Hide();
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

        // Displayed HP is zero or negative from the moment the boss goes
        // downed, so this is the size of the "debt" the boss has racked up.
        float magnitude = Math.Max(0f, (float)(-power.DisplayedHp));
        float barWidth = container.Size.X;
        float width = barWidth * 1.05f * MathF.Log10(1f + 8f * magnitude / power.OriginalMaxHp);

        Control? segment = GetOrCreateSegment(bar, barContainer);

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
        segment.SelfModulate = SegmentColor;
        segment.Visible = width > 1f;
    }

    // The trail is a copy of the vanilla fill (same texture and patch
    // margins, so it is drawn with exactly the same art), added once to the
    // bar container and then only ever touched by us. It is inserted as the
    // first child so the bar background and the HP label always draw over
    // it.
    private static Control? GetOrCreateSegment(NHealthBar bar, Node parent)
    {
        Control? segment = parent.GetNodeOrNull<Control>(SegmentNodeName);

        if (segment != null)
        {
            return segment;
        }

        if (Field<Control>(bar, "_hpForeground") is not NinePatchRect template)
        {
            return null;
        }

        if (template.Duplicate() is not NinePatchRect copy)
        {
            MainFile.Logger.Info("Could not duplicate the health bar fill.");
            return null;
        }

        copy.Name = SegmentNodeName;

        // Never intercept the mouse: the bar must stay hover-transparent
        // exactly like the rest of the health bar UI.
        copy.MouseFilter = Control.MouseFilterEnum.Ignore;

        parent.AddChild(copy);
        parent.MoveChild(copy, 0);
        return copy;
    }

    private static Control? FindSegment(NHealthBar bar)
    {
        return bar.HpBarContainer?.GetNodeOrNull<Control>(SegmentNodeName);
    }

    private static T? Field<T>(NHealthBar bar, string name) where T : class
    {
        return Traverse.Create(bar).Field(name).GetValue<T>();
    }
}

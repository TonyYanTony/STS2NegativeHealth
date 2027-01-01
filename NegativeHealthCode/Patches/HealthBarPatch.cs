using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using NegativeHealth.NegativeHealthCode.Powers;

namespace NegativeHealth.NegativeHealthCode.Patches;

[HarmonyPatch(typeof(NHealthBar), "RefreshText")]
public static class HealthBarPatch
{
    private static void Postfix(NHealthBar __instance)
    {
        var creature = Traverse.Create(__instance)
            .Field("_creature")
            .GetValue<Creature>();

        if (creature == null)
        {
            return;
        }

        var power = creature.GetPower<DownedBossPower>();

        if (power == null || !power.IsDowned)
        {
            return;
        }

        var hpForeground = Traverse.Create(__instance)
            .Field("_hpForeground")
            .GetValue<Control>();

        var poisonForeground = Traverse.Create(__instance)
            .Field("_poisonForeground")
            .GetValue<Control>();

        var doomForeground = Traverse.Create(__instance)
            .Field("_doomForeground")
            .GetValue<Control>();

        var middleground = Traverse.Create(__instance)
            .Field("_hpMiddleground")
            .GetValue<Control>();

        var label = Traverse.Create(__instance)
            .Field("_hpLabel")
            .GetValue<MegaLabel>();

        if (hpForeground != null)
        {
            hpForeground.Visible = false;
        }

        if (poisonForeground != null)
        {
            poisonForeground.Visible = false;
        }

        if (doomForeground != null)
        {
            doomForeground.Visible = false;
        }

        if (middleground != null)
        {
            middleground.Visible = false;
        }

        if (label == null)
        {
            return;
        }

        label.AddThemeColorOverride(
            ThemeConstants.Label.FontColor,
            new Color("ff5c5c"));

        label.AddThemeColorOverride(
            ThemeConstants.Label.FontOutlineColor,
            new Color("3a0808"));

        label.SetTextAutoSize($"{power.DisplayedHp}/{power.OriginalMaxHp}");
    }
}
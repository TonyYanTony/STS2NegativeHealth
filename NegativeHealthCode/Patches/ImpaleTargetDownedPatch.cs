using System;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.FoolArrows;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using NegativeHealth.NegativeHealthCode.Powers;

namespace NegativeHealth.NegativeHealthCode.Patches;

// Vanilla pops an arrow straight back out when the shot itself is the
// killing blow: ImpaleTarget ends with `if (target.IsDead && ...) dislodge`.
// A downed creature is not dead, so that check never fires — and it could
// not have fired anyway: the shot's damage (and with it FireAsync, our
// downed entry) runs BEFORE ImpaledPower is applied and the arrow added.
// FireAsync therefore never sees an arrow to dislodge, and the arrow
// sticks until the real death.
//
// So re-check once the whole impale flow has settled: if the host is
// downed and this player's arrows are still in it, pop them all out and
// drop the power — exactly what ImpaledPower.AfterDeath does on a real
// kill, with the actual shot card as the dislodge source so observer hooks
// (Twine, Yah, ...) see the same context they would on a vanilla kill.
//
// ImpaleTarget has TWO overloads (most shot cards go through the private
// AttackCommand one), so both are patched with the same helper. Replacing
// __result with a continuation is how a Harmony postfix waits for an async
// original: the postfix runs when the method first suspends, and the
// wrapped task completes only after the original does. An exception in the
// original still propagates, as it would vanilla.
internal static class DownedArrowDislodge
{
    public static async Task RunAfterImpale(
        Task impale,
        Creature target,
        ArrowSlot arrowSlot,
        PlayerChoiceContext context,
        CardModel? card)
    {
        await impale;

        if (target.GetPower<DownedBossPower>()?.IsDowned != true)
        {
            return;
        }

        var owner = arrowSlot.owner;

        if (owner == null)
        {
            return;
        }

        ImpaledPower? impaled = target
            .GetPowerInstances<ImpaledPower>()
            .FirstOrDefault(p => p.Applier == owner.Creature);

        // The arrow can already be gone: a killing hit from another card
        // pops it through FireAsync before this continuation ever runs, and
        // a dead applier has nothing to receive the arrow (vanilla's
        // AfterDeath skips for the same reason).
        if (impaled == null || impaled.Arrows.Count == 0 || impaled.Applier?.IsDead != false)
        {
            return;
        }

        MainFile.Logger.Info($"Dislodging arrow from downed {target.Name}.");
        await impaled.DislodgeAllArrows(context, card);
        await PowerCmd.Remove(impaled);
    }
}

[HarmonyPatch(
    typeof(ArrowCmd),
    nameof(ArrowCmd.ImpaleTarget),
    new Type[]
    {
        typeof(Creature),
        typeof(ArrowSlot),
        typeof(Func<Task>),
        typeof(PlayerChoiceContext),
        typeof(CardModel),
    })]
internal static class ImpaleTargetDownedPatch
{
    private static void Postfix(
        ref Task __result,
        Creature target,
        ArrowSlot arrowSlot,
        PlayerChoiceContext context,
        CardModel? card)
    {
        __result = DownedArrowDislodge.RunAfterImpale(__result, target, arrowSlot, context, card);
    }
}

[HarmonyPatch(
    typeof(ArrowCmd),
    nameof(ArrowCmd.ImpaleTarget),
    new Type[]
    {
        typeof(Creature),
        typeof(ArrowSlot),
        typeof(AttackCommand),
        typeof(PlayerChoiceContext),
    })]
internal static class ImpaleTargetAttackDownedPatch
{
    private static void Postfix(
        ref Task __result,
        Creature target,
        ArrowSlot arrowSlot,
        AttackCommand attackCommand,
        PlayerChoiceContext context)
    {
        __result = DownedArrowDislodge.RunAfterImpale(
            __result, target, arrowSlot, context, attackCommand.CardPlay?.Card);
    }
}

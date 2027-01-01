using System.Collections.Generic;
using System.Threading.Tasks;
using BaseLib.Abstracts;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using NegativeHealth.NegativeHealthCode.Powers;

namespace NegativeHealth.NegativeHealthCode;

public class BossDownedController : CustomSingletonModel
{
    public BossDownedController() : base(HookType.Combat)
    {
    }

    public override async Task AfterSideTurnStart(
        CombatSide side,
        IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        foreach (var enemy in combatState.Enemies)
        {
            await TryAttachDownedPower(enemy);
        }
    }

    // Creatures that spawn mid-turn (for example Axebot's restock replacement)
    // miss the side-turn attach and would die natively if killed before the
    // next side turn start. Attach as soon as they enter combat so killing the
    // last Axebot in stock during the same turn still triggers the downed state.
    public override Task AfterCreatureAddedToCombat(Creature creature)
    {
        return TryAttachDownedPower(creature);
    }

    private static async Task TryAttachDownedPower(Creature enemy)
    {
        if (enemy.IsDead || !enemy.IsPrimaryEnemy || enemy.HasPower<DownedBossPower>())
        {
            return;
        }

        MainFile.Logger.Info("Attaching DownedBossPower.");

        await PowerCmd.Apply<DownedBossPower>(
            new ThrowingPlayerChoiceContext(),
            enemy,
            1m,
            enemy,
            null);
    }
}

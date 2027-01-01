using System;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using NegativeHealth.NegativeHealthCode.Intents;

namespace NegativeHealth.NegativeHealthCode.Powers;

public class DownedBossPower : PowerModel
{
    private const decimal ReserveHp = 999_999_999m;

    private bool _isDowned;
    private bool _allowDeath;
    private bool _pendingSelfDestructMove;
    private MoveState? _selfDestructMove;
    private decimal _hpOffset;
    private int _originalMaxHp;

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    protected override bool IsVisibleInternal => false;

    public bool IsDowned => _isDowned;

    public decimal DisplayedHp =>
        _isDowned ? Owner.CurrentHp - _hpOffset : Owner.CurrentHp;

    public int OriginalMaxHp =>
        _isDowned ? _originalMaxHp : Owner.MaxHp;

    public override async Task BeforeDamageReceived(
        PlayerChoiceContext choiceContext,
        Creature target,
        decimal amount,
        ValueProp props,
        Creature? dealer,
        CardModel? cardSource)
    {
        if (target != Owner || _isDowned || Owner.IsSecondaryEnemy)
        {
            return;
        }

        if (ShouldDeferToNativeDeath())
        {
            return;
        }

        // Axebot with stock remaining: let the native lethal hit kill it right
        // away so StockPower.AfterDeath restocks during this same hit instead
        // of one turn late. Only the last Axebot in stock goes downed.
        if (Owner.GetPower<StockPower>() is { Amount: > 0 })
        {
            return;
        }

        var combatState = target.CombatState;
        if (combatState == null)
        {
            return;
        }

        // Use the game's own dry-run damage calculation so effects that modify
        // HP loss (for example Vantom's Slippery) are accounted for.
        var preview = CreatureCmd.GetDamageResultsPreview(
            combatState.RunState,
            combatState,
            target,
            amount,
            props,
            dealer,
            cardSource,
            DamagePreviewTiming.None);

        decimal hpLoss = 0m;
        bool wouldKill = false;

        foreach (DamageResult result in preview)
        {
            if (result.Receiver != target)
            {
                continue;
            }

            hpLoss += result.UnblockedDamage + result.OverkillDamage;

            if (result.WasTargetKilled)
            {
                wouldKill = true;
            }
        }

        if (!wouldKill)
        {
            return;
        }

        int hpBeforeHit = target.CurrentHp;

        _isDowned = true;
        _originalMaxHp = target.MaxHp;

        await CreatureCmd.SetMaxAndCurrentHp(target, ReserveHp);

        _hpOffset = ReserveHp - hpBeforeHit;
        _pendingSelfDestructMove = true;

        MainFile.Logger.Info(
            $"Entered downed state: hit={hpLoss}, hp before={hpBeforeHit}, " +
            $"displayed={DisplayedHp}, original max={OriginalMaxHp}");
    }

    public override async Task AfterDamageReceivedLate(
        PlayerChoiceContext choiceContext,
        Creature target,
        DamageResult result,
        ValueProp props,
        Creature? dealer,
        CardModel? cardSource)
    {
        if (target != Owner || !_isDowned || !_pendingSelfDestructMove)
        {
            return;
        }

        _pendingSelfDestructMove = false;

        // The downed HP raise erased the kill flag cards read back from their
        // own damage command (Feed, The Hunt, ...); put it back.
        EarlyDeathEvent.CreditKill(Owner, result);

        if (Owner.Monster != null)
        {
            _selfDestructMove = new MoveState(
                "SELF_DESTRUCT_MOVE",
                SelfDestructMove,
                new DownedIntent());

            Owner.Monster.SetMoveImmediate(_selfDestructMove, forceTransition: true);
        }

        await EarlyDeathEvent.FireAsync(Owner, cardSource);

        await KillRemainingMinionsIfNeeded();
    }

    private async Task KillRemainingMinionsIfNeeded()
    {
        var combatState = Owner.CombatState;
        if (combatState == null || !Owner.IsPrimaryEnemy)
        {
            return;
        }

        var minions = new List<Creature>();

        foreach (Creature teammate in combatState.GetTeammatesOf(Owner))
        {
            if (teammate != Owner && teammate.IsAlive)
            {
                minions.Add(teammate);
            }
        }

        if (minions.Count == 0)
        {
            return;
        }

        foreach (Creature teammate in minions)
        {
            if (!teammate.IsSecondaryEnemy)
            {
                return;
            }
        }

        MainFile.Logger.Info($"Killing {minions.Count} remaining minion(s).");

        await CreatureCmd.Kill(minions);
    }

    public override Task AfterDamageReceived(
        PlayerChoiceContext choiceContext,
        Creature target,
        DamageResult result,
        ValueProp props,
        Creature? dealer,
        CardModel? cardSource)
    {
        if (target == Owner && _isDowned)
        {
            MainFile.Logger.Info(
                $"After hit: real={Owner.CurrentHp}, displayed={DisplayedHp}");
        }

        return Task.CompletedTask;
    }

    private bool ShouldDeferToNativeDeath()
    {
        // Waterfall Giant already has a native delayed-death phase: the first
        // lethal hit enters its infinite-health buildup, followed by its own
        // explosion. Let the original game handle that lifecycle.
        return Owner.HasPower<SteamEruptionPower>() || Owner.HpDisplay.IsInfinite();
    }

    private async Task SelfDestructMove(IReadOnlyList<Creature> targets)
    {
        if (!_isDowned || _allowDeath)
        {
            return;
        }

        _allowDeath = true;

        MainFile.Logger.Info("Downed boss is self-destructing.");

        try
        {
            await CreatureCmd.Kill(Owner);
        }
        finally
        {
            // EarlyDeathEvent told observers about this death when the
            // creature went downed; the real death has now dispatched, so
            // drop the record and let any future death notify them again.
            EarlyDeathEvent.Forget(Owner);
        }

        // Restore the real max HP now that death has resolved. Kill already set
        // current HP to 0, and SetMaxHp re-clamps current HP, so the creature
        // stays dead while a native revival heals it against the real max HP.
        // This must happen before the native follow-up move: Test Subject's
        // Revive sets its own phase max HP, while heal-only revives (for
        // example Decimillipede's reattach) never touch MaxHp at all.
        if (_originalMaxHp > 0 && Owner.MaxHp == (int)ReserveHp)
        {
            await CreatureCmd.SetMaxHp(Owner, _originalMaxHp);
            _isDowned = false;
        }

        // The game strips buffs/debuffs after death (RemoveAllPowersAfterDeath),
        // but skips that cleanup when the kill happens during the monster's own
        // move — which is exactly when self-destruct runs. Replicate it here so
        // previous-phase buffs do not persist into the revived phase. Powers
        // that veto their own removal (AdaptablePower, ReattachPower, ...) are
        // kept, matching the base game.
        var powersToRemove = new List<PowerModel>();
        foreach (PowerModel power in Owner.Powers)
        {
            if (power != this
                && power.ShouldPowerBeRemovedAfterOwnerDeath()
                && Hook.ShouldPowerBeRemovedOnDeath(power))
            {
                powersToRemove.Add(power);
            }
        }

        foreach (PowerModel power in powersToRemove)
        {
            MainFile.Logger.Info($"Removing {power.GetType().Name} on self-destruct.");
            await PowerCmd.Remove(power);
        }

        // Some monsters (for example Test Subject) prevent removal and install
        // a native revival move when they die. Perform that move now so the
        // player does not get an extra empty turn before the boss revives.
        if (!Owner.IsDead
            || Owner.CombatState?.ContainsCreature(Owner) != true
            || Owner.Monster == null
            || Owner.Monster.NextMove == _selfDestructMove)
        {
            return;
        }

        MainFile.Logger.Info(
            $"Running native death follow-up move: {Owner.Monster.NextMove.Id}");

        await Owner.Monster.PerformMove();

        if (Owner.IsAlive && Owner.GetPower<DownedBossPower>() == this)
        {
            await PowerCmd.Remove(this);
        }
    }

    public override bool ShouldStopCombatFromEnding()
    {
        return _isDowned && !_allowDeath && Owner.IsPrimaryEnemy;
    }

    public override bool ShouldCreatureBeRemovedFromCombatAfterDeath(Creature creature)
    {
        if (creature != Owner)
        {
            return true;
        }

        return !_isDowned || _allowDeath || Owner.IsSecondaryEnemy;
    }

    public override bool ShouldPowerBeRemovedAfterOwnerDeath()
    {
        return !_isDowned || _allowDeath || Owner.IsSecondaryEnemy;
    }
}
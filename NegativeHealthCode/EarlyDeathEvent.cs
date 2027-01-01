using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace NegativeHealth.NegativeHealthCode;

// The mod defers the real death of a downed creature to its self-destruct
// turn, but everything that merely OBSERVES a death should react on the
// killing hit exactly like a vanilla kill: relics (Gremlin Horn), the
// player's debuffs (Hex), sibling reactions (CrabRage), cards that react
// to deaths (Melancholy), and so on.
//
// This class is the single place that models that split:
//
//   FireAsync        – called when the creature enters the downed state.
//                      Runs the game's death event for every listener
//                      EXCEPT the dying creature's own powers and monster
//                      (revivals, restocks and explosions must wait for
//                      the real death) and remembers who was told.
//   WasAlreadyTold   – consulted by the Harmony patch below: listeners
//                      already told are skipped when the real death
//                      dispatches Hook.AfterDeath, so every listener fires
//                      exactly once.
//   Forget           – called right after the real death resolved.
//   CreditKill       – the kill itself: cards read
//                      DamageResult.WasTargetKilled after their own damage
//                      command, which the downed HP raise made false.
public static class EarlyDeathEvent
{
    // Listeners that were already told about a creature's pending death.
    // Keyed by creature so several bosses can be downed at once and minion
    // deaths in between still notify everyone normally.
    private static readonly Dictionary<Creature, HashSet<AbstractModel>> AlreadyTold =
        new(ReferenceEqualityComparer.Instance);

    // DamageResult.WasTargetKilled is init-only in C#, but its setter is a
    // normal public method at runtime, so reflection can still flip it.
    private static readonly PropertyInfo WasTargetKilledProperty =
        typeof(DamageResult).GetProperty(nameof(DamageResult.WasTargetKilled))
            ?? throw new InvalidOperationException("DamageResult.WasTargetKilled not found");

    private static readonly FieldInfo? WasTargetKilledField =
        typeof(DamageResult).GetField(
            "<WasTargetKilled>k__BackingField",
            BindingFlags.Instance | BindingFlags.NonPublic);

    // Runs the death event for everyone who was not part of the dying
    // creature's own death lifecycle. Called from the downed-entry hit, in
    // the same place the game would have dispatched Hook.AfterDeath if the
    // creature had actually died there.
    public static async Task FireAsync(Creature creature, CardModel? source)
    {
        var combatState = creature.CombatState;
        if (combatState == null || AlreadyTold.ContainsKey(creature))
        {
            return;
        }

        var told = new HashSet<AbstractModel>(ReferenceEqualityComparer.Instance);
        AlreadyTold[creature] = told;

        var ctx = new ThrowingPlayerChoiceContext();
        int notified = 0;

        foreach (AbstractModel model in combatState.IterateHookListeners())
        {
            // Told before the call so a re-entrant death cannot double-notify;
            // the listener itself is recorded once it returned.
            if (MustWaitForRealDeath(model, creature) || told.Contains(model))
            {
                continue;
            }

            await model.AfterDeath(ctx, creature, source, wasRemovalPrevented: false, deathAnimLength: 0f);
            told.Add(model);
            notified++;
        }

        MainFile.Logger.Info($"Ran {notified} early death reaction(s).");
    }

    // The dying creature's own powers and monster react to their OWN death
    // (Test Subject's phase revival, Axebot's restock, explosions) and must
    // run at the real death; everything else is a pure observer.
    private static bool MustWaitForRealDeath(AbstractModel model, Creature creature)
    {
        if (ReferenceEquals(model, creature.Monster))
        {
            return true;
        }

        if (model is PowerModel power && ReferenceEquals(power.Owner, creature))
        {
            // Impaled arrows pop out when their host dies, and for the
            // player that moment is the downed hit. Dislodging only returns
            // the arrow to the player and runs observer hooks (Twine block,
            // Yah energy), so nothing about it needs the real death. The
            // power also removes itself, and AlreadyTold keeps the real
            // death from running it a second time.
            return power is not ImpaledPower;
        }

        return false;
    }

    public static bool WasAlreadyTold(AbstractModel listener, Creature creature)
    {
        return AlreadyTold.TryGetValue(creature, out HashSet<AbstractModel>? told)
            && told.Contains(listener);
    }

    public static void Forget(Creature creature)
    {
        AlreadyTold.Remove(creature);
    }

    // CreatureCmd.Damage recomputes the damage results AFTER FireAsync's HP
    // raise went through BeforeDamageReceived (CreatureCmd.cs:333-334), so
    // the DamageResult the card reads after Execute() reports no kill and
    // cards with kill effects (Feed, The Hunt, Hand of Greed, Sunder, ...)
    // never trigger. The documented semantics of WasTargetKilled are "true
    // even if the creature was resurrected afterwards", so mark the kill
    // here, exactly once for the hit that caused the downed state. The real
    // death passes cardSource=null and carries no DamageResult, so nothing
    // is credited twice.
    public static void CreditKill(Creature creature, DamageResult result)
    {
        if (result.Receiver != creature || result.WasTargetKilled)
        {
            return;
        }

        try
        {
            WasTargetKilledProperty.SetValue(result, true);
            return;
        }
        catch (Exception ex)
        {
            MainFile.Logger.Info(
                $"WasTargetKilled property set failed, trying backing field: {ex.Message}");
        }

        if (WasTargetKilledField != null)
        {
            WasTargetKilledField.SetValue(result, true);
        }
        else
        {
            MainFile.Logger.Info("Could not mark DamageResult as killed.");
        }
    }
}

// Skips listeners that EarlyDeathEvent already told about a creature's
// death when the real death dispatches Hook.AfterDeath — the second half
// of the "notify at downed, silence at self-destruct" contract.
[HarmonyPatch]
public static class EarlyDeathNotifyPatch
{
    // Every declared implementation of AbstractModel.AfterDeath across all
    // loaded assemblies (the base implementation is a no-op, so only
    // declarations need patching).
    private static IEnumerable<MethodBase> TargetMethods()
    {
        MethodInfo? signature = typeof(AbstractModel).GetMethod(
            nameof(AbstractModel.AfterDeath),
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        if (signature == null)
        {
            yield break;
        }

        Type[] parameterTypes = signature.GetParameters().Select(p => p.ParameterType).ToArray();
        var seen = new HashSet<MethodBase>();

        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types.OfType<Type>().ToArray();
            }
            catch
            {
                continue;
            }

            foreach (Type type in types)
            {
                if (type == typeof(AbstractModel)
                    || type.ContainsGenericParameters
                    || !typeof(AbstractModel).IsAssignableFrom(type))
                {
                    continue;
                }

                foreach (MethodInfo method in type.GetMethods(
                    BindingFlags.Instance
                    | BindingFlags.Public
                    | BindingFlags.NonPublic
                    | BindingFlags.DeclaredOnly))
                {
                    if (method.IsAbstract
                        || method.Name != signature.Name
                        || method.ReturnType != signature.ReturnType
                        || !method.GetParameters()
                            .Select(p => p.ParameterType)
                            .SequenceEqual(parameterTypes))
                    {
                        continue;
                    }

                    if (seen.Add(method))
                    {
                        yield return method;
                    }
                }
            }
        }
    }

    // Every AfterDeath implementation has the shape
    // (choiceContext, creature, source, wasRemovalPrevented, deathAnimLength)
    // but names the creature parameter "creature" or "target" depending on
    // the class, so read it positionally from __args instead of by name.
    private static bool Prefix(object __instance, object[] __args, ref Task __result)
    {
        if (__instance is AbstractModel listener
            && __args.Length > 1
            && __args[1] is Creature target
            && EarlyDeathEvent.WasAlreadyTold(listener, target))
        {
            __result = Task.CompletedTask;
            return false;
        }

        return true;
    }
}

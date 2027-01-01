using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Powers;
using NegativeHealth.NegativeHealthCode.Powers;

namespace NegativeHealth.NegativeHealthCode.Patches;

// Decimillipede segments reattach whenever not all other segments are dead.
// A segment held in the mod's downed state is still "alive", so without this
// patch a segment could reattach while the remaining downed segments have not
// self-destructed yet. Treat downed segments as dead for the reattach heal.
[HarmonyPatch(typeof(ReattachPower), nameof(ReattachPower.DoReattach))]
public static class ReattachPowerPatch
{
    private static bool Prefix(ReattachPower __instance, ref Task __result)
    {
        Creature owner = __instance.Owner;
        var combatState = owner.CombatState;
        if (combatState == null)
        {
            return true;
        }

        bool foundOtherSegment = false;
        bool everyOtherSegmentIsDown = true;

        foreach (Creature teammate in combatState.GetTeammatesOf(owner))
        {
            if (teammate == owner || !teammate.HasPower<ReattachPower>())
            {
                continue;
            }

            foundOtherSegment = true;

            if (!teammate.IsDead
                && teammate.GetPower<DownedBossPower>()?.IsDowned != true)
            {
                everyOtherSegmentIsDown = false;
                break;
            }
        }

        if (foundOtherSegment && everyOtherSegmentIsDown)
        {
            // Every other segment is dead or waiting to self-destruct:
            // do not revive, matching the base game when all die at once.
            __result = Task.CompletedTask;
            return false;
        }

        return true;
    }
}

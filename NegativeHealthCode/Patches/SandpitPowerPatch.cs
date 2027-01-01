using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Powers;
using NegativeHealth.NegativeHealthCode.Powers;

namespace NegativeHealth.NegativeHealthCode.Patches;

// The Insatiable's devour triggers from SandpitPower.AfterRemoved when its
// counter runs out. The base game only reaches that point with a live owner
// because killing the Insatiable removes the power while it is dead (the
// oldOwner.IsDead guard then skips the devour). A downed Insatiable is still
// alive, so the devour would fire before its scheduled SELF_DESTRUCT_MOVE.
[HarmonyPatch(typeof(SandpitPower), nameof(SandpitPower.AfterRemoved))]
public static class SandpitPowerPatch
{
    private static bool Prefix(Creature oldOwner, ref Task __result)
    {
        if (oldOwner.GetPower<DownedBossPower>()?.IsDowned == true)
        {
            // Already downed: it dies on its own SELF_DESTRUCT_MOVE instead
            // of devouring the player.
            __result = Task.CompletedTask;
            return false;
        }

        return true;
    }
}

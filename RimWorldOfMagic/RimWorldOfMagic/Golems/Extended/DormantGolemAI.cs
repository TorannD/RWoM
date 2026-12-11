using System;
using TorannMagic.Golems;
using Verse;

namespace TorannMagic.Golems.Extended
{
    /// <summary>
    /// RimWorld 1.6 ticks everything held inside a building unless the building opts out; RoM's golem workstation
    /// does not, so a sleeping golem keeps running its AI. RoM then gives it JobDriver_GolemDespawnWait (golem not
    /// on the map), which ends at once, and the golem loops "started 10 jobs in 10 ticks" until it is left jobless.
    ///
    /// Fix: skip only the job tracker of a golem held in its workstation. Health still ticks (injuries heal while
    /// dormant), and brands, needs and the workstation itself are untouched. Any failure: vanilla behaviour.
    /// </summary>
    public static class DormantGolemAI
    {
        public static bool IsAsleepInWorkstation(Pawn p)
        {
            if (!(p is TMPawnGolem) || p.Spawned) return false;
            IThingHolder h = p.ParentHolder;
            return h is Building_TMGolemBase || (h as ThingOwner)?.Owner is Building_TMGolemBase;
        }

        public static bool JobTick_Prefix(Pawn ___pawn)
        {
            try { return !IsAsleepInWorkstation(___pawn); }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("dormant-golem-ai", "Sleeping golem AI guard failed; vanilla behaviour kept.", e);
                return true;
            }
        }
    }
}

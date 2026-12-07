using RimWorld;
using Verse;
using Verse.AI;

namespace TorannMagic.Golems.Extended
{
    public static class GolemStanceUtil
    {
        /// <summary>Golems that never join the golemancer's fight stances: the ghost, the magic sphere and the crab hauler.</summary>
        public static bool IsSupport(Pawn p) => Ghost.Is(p) || p?.kindDef?.defName == "DC_CrabHaulerGolemK";

        public static Pawn Master(Pawn golem) => golem?.TryGetComp<CompGolem>()?.pawnMaster;

        public static float ThreatRange(Pawn golem) => golem?.TryGetComp<CompGolem>()?.threatRange ?? 40f;

        public static bool OnSameMap(Pawn golem, Pawn other) =>
            other != null && !other.Dead && other.Spawned && other.Map == golem.Map;

        public static bool IsLiveEnemy(Thing t, Pawn golem)
        {
            if (t == null || t.Destroyed || !t.Spawned || t.Map != golem.Map) return false;
            if (!t.HostileTo(golem)) return false;
            if (t is Pawn p) return !p.Dead && !p.Downed && !p.IsPsychologicallyInvisible();
            return true;
        }
    }
}

using System;
using System.Collections.Generic;
using RimWorld;
using TorannMagic.Golems;
using UnityEngine;
using Verse;
using Verse.AI;

namespace TorannMagic.Golems.Extended
{
    /// <summary>Shared helpers for the Ghost golem (jade healing orb).</summary>
    public static class Ghost
    {
        public const float NearRadius = 3f;   // normal distance from the golemancer
        public const float Leash = 8f;        // never flee further than this from the golemancer
        private const int AlertTicks = 300;   // after being targeted, hold position instead of snapping back

        private static readonly Dictionary<int, int> lastThreatTick = new Dictionary<int, int>();

        public static bool Is(Pawn p) => p != null && (p.TryGetComp<CompGhostHeal>() != null || p.TryGetComp<CompMagicSphere>() != null);

        public static Pawn MasterHere(Pawn ghost)
        {
            Pawn m = ghost?.TryGetComp<CompGolem>()?.pawnMaster;
            if (m == null || m.Dead || !m.Spawned || m.Map != ghost.Map) return null;
            return m;
        }

        public static int UpgradeLevel(Pawn ghost, string upgradeDefName)
        {
            if (string.IsNullOrEmpty(upgradeDefName)) return 0;
            List<TM_GolemUpgrade> ups = ghost.TryGetComp<CompGolem>()?.Upgrades;
            if (ups == null) return 0;
            for (int i = 0; i < ups.Count; i++)
                if (ups[i]?.golemUpgradeDef?.defName == upgradeDefName) return Math.Max(0, ups[i].currentLevel);
            return 0;
        }

        public static void MarkThreatened(Pawn ghost) => lastThreatTick[ghost.thingIDNumber] = Find.TickManager.TicksGame;

        public static bool RecentlyThreatened(Pawn ghost)
        {
            if (!lastThreatTick.TryGetValue(ghost.thingIDNumber, out int t)) return false;
            int now = Find.TickManager.TicksGame;
            return now >= t && now - t < AlertTicks;
        }

        /// <summary>Hostiles that are aiming at, attacking or chasing the ghost, or right next to it.</summary>
        public static List<Thing> Threats(Pawn ghost)
        {
            var result = new List<Thing>();
            Map map = ghost.Map;
            if (map == null || ghost.Faction == null) return result;
            bool justHurt = ghost.mindState != null && Find.TickManager.TicksGame - ghost.mindState.lastHarmTick < 90;
            foreach (IAttackTarget at in map.attackTargetsCache.TargetsHostileToFaction(ghost.Faction))
            {
                Thing t = at?.Thing;
                if (t == null || !t.Spawned || t.Map != map) continue;
                if (t is Pawn p && (p.Dead || p.Downed)) continue;
                if (at.ThreatDisabled(null)) continue;
                float dist = t.Position.DistanceTo(ghost.Position);
                if (dist > 60f) continue;
                bool targeting = at.TargetCurrentlyAimingAt.Thing == ghost;
                if (!targeting && t is Pawn hp)
                {
                    Job j = hp.CurJob;
                    targeting = (j != null && j.targetA.Thing == ghost) || hp.mindState?.enemyTarget == ghost;
                }
                if (!targeting && t is Building_Turret tur) targeting = tur.CurrentTarget.Thing == ghost;
                if (targeting || dist <= 2.5f || (justHurt && dist <= 25f)) result.Add(t);
            }
            return result;
        }
    }

    // ======================= Healing =======================

    public class CompProperties_GhostHeal : CompProperties
    {
        public float radius = 3f;
        public int intervalTicks = 180;
        public int injuries = 2;
        public int injuriesPerLevel = 1;
        public float healAmount = 4f;
        public float healAmountPerLevel = 2f;
        public float energyCost = 6f;
        public float minEnergy = 40f;
        public string healUpgrade;

        public CompProperties_GhostHeal() { compClass = typeof(CompGhostHeal); }
    }

    /// <summary>Every few seconds heals the most injured friendly pawn within range (golemancer included), costing energy.</summary>
    public class CompGhostHeal : ThingComp
    {
        public CompProperties_GhostHeal Props => (CompProperties_GhostHeal)props;

        public override void CompTick()
        {
            if (!parent.IsHashIntervalTick(Props.intervalTicks)) return;
            try { Pulse(); }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("ghost-heal", "Ghost healing pulse failed; it retries on the next pulse.", e);
            }
        }

        private static float Hurt(Pawn p)
        {
            float sum = 0f;
            List<Hediff> hs = p.health?.hediffSet?.hediffs;
            if (hs == null) return 0f;
            for (int i = 0; i < hs.Count; i++)
                if (hs[i] is Hediff_Injury inj && !inj.IsPermanent()) sum += inj.Severity;
            return sum;
        }

        private void Pulse()
        {
            if (!(parent is Pawn ghost) || !ghost.Spawned || ghost.Dead || ghost.Downed) return;
            Need_GolemEnergy energy = ghost.TryGetComp<CompGolem>()?.Energy;
            if (energy == null || energy.CurLevel < Props.minEnergy) return;

            Map map = ghost.Map;
            Pawn best = null;
            float bestHurt = 0f;
            foreach (Thing t in GenRadial.RadialDistinctThingsAround(ghost.Position, map, Props.radius, true))
            {
                if (!(t is Pawn p) || p == ghost || p.Dead || p.Faction == null || p.Faction != ghost.Faction) continue;
                float hurt = Hurt(p);
                if (hurt <= bestHurt) continue;
                if (!GenSight.LineOfSight(ghost.Position, p.Position, map, true)) continue;
                bestHurt = hurt;
                best = p;
            }
            if (best == null) return;

            int level = Ghost.UpgradeLevel(ghost, Props.healUpgrade);
            int count = Props.injuries + Props.injuriesPerLevel * level;
            float amount = (Props.healAmount + Props.healAmountPerLevel * level) * GolemHooks.SpellPower(ghost);

            var injuries = new List<Hediff_Injury>();
            List<Hediff> hs = best.health.hediffSet.hediffs;
            for (int i = 0; i < hs.Count; i++)
                if (hs[i] is Hediff_Injury inj && !inj.IsPermanent()) injuries.Add(inj);
            injuries.SortByDescending(i => (i.Bleeding ? 1000f : 0f) + i.Severity);
            for (int i = 0; i < injuries.Count && i < count; i++)
                injuries[i].Heal(amount);

            energy.SubtractEnergy(Props.energyCost);
            FleckMaker.ThrowMetaIcon(best.Position, map, FleckDefOf.HealingCross);
        }
    }

    // ======================= Movement =======================

    /// <summary>
    /// Main think tree: keep within 3 cells of the golemancer. Right after being targeted it holds its safer spot
    /// (anywhere within 8 cells) instead of drifting back into the line of fire.
    /// </summary>
    public class JobGiver_GhostStayNear : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn)
        {
            try
            {
                Pawn m = Ghost.MasterHere(pawn);
                if (m == null || !pawn.CanReach(m, PathEndMode.Touch, Danger.Deadly)) return null;
                float d = pawn.Position.DistanceTo(m.Position);
                bool alert = Ghost.RecentlyThreatened(pawn);
                if (alert && d <= Ghost.Leash)
                    return Wait(60);
                if (d > Ghost.NearRadius)
                {
                    Job follow = JobMaker.MakeJob(JobDefOf.FollowClose, m);
                    follow.followRadius = alert ? Ghost.Leash - 2f : Ghost.NearRadius - 0.5f;
                    follow.expiryInterval = 90;
                    follow.checkOverrideOnExpire = true;
                    follow.locomotionUrgency = d > Ghost.Leash ? LocomotionUrgency.Sprint : LocomotionUrgency.Jog;
                    return follow;
                }
                return Wait(75);
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("ghost-stay", "Ghost follow AI failed; the ghost wanders instead.", e);
                return null;
            }
        }

        private static Job Wait(int ticks)
        {
            Job w = JobMaker.MakeJob(JobDefOf.Wait, ticks);
            w.checkOverrideOnExpire = true;
            return w;
        }
    }

    /// <summary>
    /// Constant think tree: when something targets the ghost, slip to the safest reachable cell within 8 cells of the golemancer
    /// (furthest from threats, out of their line of sight if possible).
    /// </summary>
    public class JobGiver_GhostEvade : ThinkNode_JobGiver
    {
        private static float Score(IntVec3 c, List<Thing> threats, IntVec3 anchor, Map map)
        {
            float minDist = float.MaxValue;
            int seenBy = 0;
            for (int i = 0; i < threats.Count; i++)
            {
                IntVec3 tp = threats[i].Position;
                float dd = c.DistanceTo(tp);
                if (dd < minDist) minDist = dd;
                if (GenSight.LineOfSight(tp, c, map, true)) seenBy++;
            }
            return Mathf.Min(minDist, 30f) - 4f * seenBy - 0.2f * c.DistanceTo(anchor);
        }

        protected override Job TryGiveJob(Pawn pawn)
        {
            try
            {
                if (!pawn.Spawned || pawn.Downed || pawn.Drafted) return null;
                if (pawn.CurJobDef == JobDefOf.Flee) return null;   // already slipping away
                List<Thing> threats = Ghost.Threats(pawn);
                if (threats.Count == 0) return null;
                Ghost.MarkThreatened(pawn);

                Map map = pawn.Map;
                Pawn m = Ghost.MasterHere(pawn);
                IntVec3 anchor = m?.Position ?? pawn.Position;
                float leash = m != null ? Ghost.Leash : 6f;

                float here = pawn.Position.DistanceTo(anchor) <= leash ? Score(pawn.Position, threats, anchor, map) : float.MinValue;
                IntVec3 best = IntVec3.Invalid;
                float bestScore = here + 1.5f;   // only move for a clearly better spot
                int n = GenRadial.NumCellsInRadius(leash);
                for (int i = 0; i < n; i++)
                {
                    IntVec3 c = anchor + GenRadial.RadialPattern[i];
                    if (!c.InBounds(map) || !c.Standable(map) || c == pawn.Position) continue;
                    Pawn occ = c.GetFirstPawn(map);
                    if (occ != null && occ != pawn) continue;
                    float s = Score(c, threats, anchor, map);
                    if (s <= bestScore) continue;
                    if (!pawn.CanReach(c, PathEndMode.OnCell, Danger.Deadly)) continue;
                    bestScore = s;
                    best = c;
                }
                if (!best.IsValid) return null;

                Job flee = JobMaker.MakeJob(JobDefOf.Flee, best, threats[0]);
                flee.locomotionUrgency = LocomotionUrgency.Sprint;
                flee.expiryInterval = 240;
                flee.checkOverrideOnExpire = true;
                return flee;
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("ghost-evade", "Ghost evasion AI failed; the ghost skips dodging for that check.", e);
                return null;
            }
        }
    }
}

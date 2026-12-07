using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using TorannMagic.Golems;
using UnityEngine;
using Verse;
using TorannMagic.Golems.Extended;
using Verse.AI;

namespace TorannMagic.ModCompat.RulesOfEngagement
{
    /// <summary>
    /// Reads a pawn's Rules of Engagement stance and escort target by reflection.
    /// If Rules of Engagement is missing or changed, everything here reports "no stance" and golems act as before.
    /// </summary>
    public static class RoeBridge
    {
        private static bool init;
        private static Type arsenalType;
        private static PropertyInfo effectiveStance;
        private static PropertyInfo guarding;

        private static bool Ready()
        {
            if (!init)
            {
                init = true;
                try
                {
                    arsenalType = AccessTools.TypeByName("AsuRim.Armoury.CompArsenal");
                    if (arsenalType != null)
                    {
                        effectiveStance = AccessTools.Property(arsenalType, "EffectiveStance");
                        guarding = AccessTools.Property(arsenalType, "guarding");
                    }
                }
                catch (Exception e)
                {
                    arsenalType = null;
                    TorannMagic.Golems.Extended.GolemLog.ErrorOnce("roe-bridge", "Rules of Engagement could not be read; golems ignore the golemancer's stance.", e);
                }
            }
            return arsenalType != null;
        }

        private static ThingComp Arsenal(Pawn p)
        {
            if (p == null || !Ready()) return null;
            List<ThingComp> comps = p.AllComps;
            for (int i = 0; i < comps.Count; i++)
                if (arsenalType.IsInstanceOfType(comps[i])) return comps[i];
            return null;
        }

        /// <summary>Stance name ("Engage", "Breach", ...) or null.</summary>
        public static string Stance(Pawn p)
        {
            ThingComp c = Arsenal(p);
            if (c == null || effectiveStance == null) return null;
            return effectiveStance.GetValue(c, null)?.ToString();
        }

        /// <summary>The pawn this pawn is escorting / guarding (squad Escort or a Guard order), or null.</summary>
        public static Pawn Guarding(Pawn p)
        {
            ThingComp c = Arsenal(p);
            if (c == null || guarding == null) return null;
            return guarding.GetValue(c, null) as Pawn;
        }
    }

    /// <summary>
    /// Inserted into RoM's golem AI inside "follow golemancer", before "defend golemancer".
    /// Runs its steps only while the golem's golemancer is on the same map; otherwise RoM's own behaviour runs.
    /// Any error switches it off for that think pass (logged once), so RoM's behaviour takes over.
    /// </summary>
    public class ThinkNode_GolemMasterStance : ThinkNode_Priority
    {
        public override ThinkResult TryIssueJobPackage(Pawn pawn, JobIssueParams jobParams)
        {
            try
            {
                if (!(pawn is TMPawnGolem) || pawn.Drafted || GolemStanceUtil.IsSupport(pawn)) return ThinkResult.NoJob;
                if (!GolemStanceUtil.OnSameMap(pawn, GolemStanceUtil.Master(pawn))) return ThinkResult.NoJob;
                return base.TryIssueJobPackage(pawn, jobParams);
            }
            catch (Exception e)
            {
                TorannMagic.Golems.Extended.GolemLog.ErrorOnce("golem-master-stance", "Golem follow-stance AI failed; golems use RoM's normal follow behaviour.", e);
                return ThinkResult.NoJob;
            }
        }
    }

    /// <summary>Escort: the golemancer guards / escorts someone, so the golem guards the same pawn.</summary>
    public class JobGiver_GolemEscortDefend : JobGiver_AIDefendPawn
    {
        public static Pawn Escortee(Pawn golem)
        {
            Pawn master = GolemStanceUtil.Master(golem);
            Pawn e = RoeBridge.Guarding(master);
            if (e == null || e == golem || !GolemStanceUtil.OnSameMap(golem, e)) return null;
            return e;
        }

        protected override Pawn GetDefendee(Pawn pawn) => Escortee(pawn) ?? GolemStanceUtil.Master(pawn);

        protected override float GetFlagRadius(Pawn pawn) => GolemStanceUtil.ThreatRange(pawn);

        protected override Job TryGiveJob(Pawn pawn)
        {
            if (Escortee(pawn) == null) return null;
            return base.TryGiveJob(pawn);
        }
    }

    /// <summary>Escort, no enemy: stay beside the escorted pawn instead of walking back to the golemancer.</summary>
    public class JobGiver_GolemEscortFollow : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn)
        {
            Pawn e = JobGiver_GolemEscortDefend.Escortee(pawn);
            if (e == null || !pawn.CanReach(e, PathEndMode.Touch, Danger.Deadly)) return null;
            if (!pawn.Position.InHorDistOf(e.Position, 4f))
            {
                Job follow = JobMaker.MakeJob(JobDefOf.FollowClose, e);
                follow.followRadius = 3f;
                follow.expiryInterval = 140;
                follow.checkOverrideOnExpire = true;
                return follow;
            }
            return JobMaker.MakeJob(JobDefOf.Wait_Combat, 90, true);
        }
    }

    /// <summary>
    /// Engage / Brawl / Hunt: attack the golemancer's own target; if they have none, the enemy nearest to the golemancer
    /// (within the golem's threat range of the golemancer). Re-picks every think, so it switches when they do.
    /// </summary>
    public class JobGiver_GolemEngageMasterTarget : JobGiver_AIFightEnemy
    {
        public JobGiver_GolemEngageMasterTarget()
        {
            targetAcquireRadius = 200f;
            targetKeepRadius = 200f;
            chaseTarget = true;
        }

        protected override Job TryGiveJob(Pawn pawn)
        {
            Pawn master = GolemStanceUtil.Master(pawn);
            if (master == null || !master.Drafted || !IsChargeStance(RoeBridge.Stance(master))) return null;
            Job job = base.TryGiveJob(pawn);
            if (job != null)
            {
                // Re-check about once a second, so the golem switches when the golemancer does.
                // Keeping the same target does not restart the job, so this costs no attack time.
                job.expiryInterval = RecheckTicks;
                job.checkOverrideOnExpire = true;
                job.expireRequiresEnemiesNearby = false;
                GolemPace.MarkLeading(pawn);
            }
            return job;
        }

        public const int RecheckTicks = 60;

        /// <summary>Stances where the golemancer advances on enemies.</summary>
        public static bool IsChargeStance(string stance) =>
            stance == "Engage" || stance == "Brawl" || stance == "Hunt";

        /// <summary>
        /// The golem can reach the target and, if it would fight in melee, there is a free cell next to it
        /// (so golems don't queue behind each other on one enemy).
        /// </summary>
        private static bool CanAttack(Pawn golem, Thing t)
        {
            if (!golem.CanReach(t, PathEndMode.Touch, Danger.Deadly)) return false;
            Verb v = golem.TryGetAttackVerb(t, true);
            if (v == null) return false;
            if (!v.verbProps.IsMeleeAttack) return true;
            if (golem.Position.AdjacentTo8WayOrInside(t)) return true;
            Map map = golem.Map;
            foreach (IntVec3 c in GenAdj.CellsAdjacent8Way(t))
            {
                if (!c.InBounds(map) || !c.Standable(map)) continue;
                Pawn occ = c.GetFirstPawn(map);
                if (occ == null || occ == golem) return true;
            }
            return false;
        }

        protected override void UpdateEnemyTarget(Pawn pawn)
        {
            Thing t = PickTarget(pawn, GolemStanceUtil.Master(pawn));
            pawn.mindState.enemyTarget = t;
        }

        private static Thing PickTarget(Pawn golem, Pawn master)
        {
            if (master == null) return null;
            Job job = master.CurJob;
            if (job != null && (job.def == JobDefOf.AttackMelee || job.def == JobDefOf.AttackStatic || job.def == JobDefOf.UseVerbOnThing))
            {
                Thing jt = job.targetA.Thing;
                if (GolemStanceUtil.IsLiveEnemy(jt, golem) && CanAttack(golem, jt)) return jt;
            }
            Thing mt = master.mindState?.enemyTarget;
            if (GolemStanceUtil.IsLiveEnemy(mt, golem) && CanAttack(golem, mt)) return mt;

            float range = GolemStanceUtil.ThreatRange(golem);
            Thing best = null;
            float bestDist = range * range;
            IReadOnlyList<Pawn> pawns = golem.Map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (!GolemStanceUtil.IsLiveEnemy(p, golem) || p.Position.Fogged(golem.Map)) continue;
                float d = (p.Position - master.Position).LengthHorizontalSquared;
                if (d > bestDist) continue;
                if (!CanAttack(golem, p)) continue;
                bestDist = d;
                best = p;
            }
            return best;
        }

        protected override bool TryFindShootingPosition(Pawn pawn, out IntVec3 dest, Verb verbToUse = null)
        {
            dest = IntVec3.Invalid;
            Thing t = pawn.mindState.enemyTarget;
            if (t == null) return false;
            Verb v = verbToUse ?? pawn.TryGetAttackVerb(t, true);
            if (v == null) return false;
            return CastPositionFinder.TryFindCastPosition(new CastPositionRequest
            {
                caster = pawn,
                target = t,
                verb = v,
                maxRangeFromTarget = v.verbProps.range,
                wantCoverFromTarget = false
            }, out dest);
        }
    }

    /// <summary>Breach: hit the same wall / door / building the golemancer is breaching.</summary>
    public class JobGiver_GolemBreachWithMaster : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn)
        {
            Pawn master = GolemStanceUtil.Master(pawn);
            if (master == null || !master.Drafted || RoeBridge.Stance(master) != "Breach") return null;
            Job job = master.CurJob;
            if (job == null) return null;
            Thing t = job.targetA.Thing;
            if (t == null || t is Pawn || t.Destroyed || !t.Spawned || t.Map != pawn.Map || t.def.building == null) return null;
            if (!pawn.CanReach(t, PathEndMode.Touch, Danger.Deadly)) return null;
            if (pawn.TryGetAttackVerb(t, true) == null) return null;
            Job hit = JobMaker.MakeJob(JobDefOf.AttackMelee, t);
            hit.expiryInterval = 300;
            hit.checkOverrideOnExpire = true;
            hit.canBashDoors = true;
            hit.canBashFences = true;
            return hit;
        }
    }

    /// <summary>
    /// Engage / Brawl / Hunt with no enemy picked yet: walk 2-4 cells ahead of the golemancer, toward where they are
    /// heading (their move or attack target), spread out side by side. Replaces RoM's follow-behind in that case,
    /// so the golems are in front when the enemy shows up. Returns null (RoM's follow runs) when unsure.
    /// </summary>
    public class JobGiver_GolemLeadMaster : ThinkNode_JobGiver
    {
        private const float LeadDistance = 3f;
        private const float Spacing = 1.6f;
        private const float MinFrontDistance = 5f;

        protected override Job TryGiveJob(Pawn pawn)
        {
            Pawn master = GolemStanceUtil.Master(pawn);
            if (master == null || !master.Drafted || !JobGiver_GolemEngageMasterTarget.IsChargeStance(RoeBridge.Stance(master))) return null;
            if (!GolemPace.Front(master, out IntVec3 front)) return null;
            if (master.Position.DistanceTo(front) < MinFrontDistance) return null;

            Vector3 dir = (front - master.Position).ToVector3();
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) return null;
            dir.Normalize();
            Vector3 side = new Vector3(-dir.z, 0f, dir.x);

            // Spread: 0, +1, -1, +2, -2 ... slots by a stable order of this golemancer's golems.
            int index = 0, count = 0;
            IReadOnlyList<Pawn> list = pawn.Map.mapPawns.SpawnedPawnsInFaction(pawn.Faction);
            for (int i = 0; i < list.Count; i++)
            {
                if (!(list[i] is TMPawnGolem g) || g.Drafted || g.Dead || g.Downed || GolemStanceUtil.IsSupport(g)) continue;
                if (GolemStanceUtil.Master(g) != master) continue;
                if (g.thingIDNumber < pawn.thingIDNumber) index++;
                count++;
            }
            int slot = index == 0 ? 0 : ((index + 1) / 2) * (index % 2 == 1 ? 1 : -1);
            Vector3 spotV = master.Position.ToVector3Shifted() + dir * LeadDistance + side * (slot * Spacing);
            IntVec3 spot = spotV.ToIntVec3();
            if (!spot.InBounds(pawn.Map)) return null;
            // Never past the front itself.
            if (spot.DistanceTo(front) > master.Position.DistanceTo(front)) return null;

            IntVec3 dest = RCellFinder.BestOrderedGotoDestNear(spot, pawn);
            if (!dest.IsValid || !pawn.CanReach(dest, PathEndMode.OnCell, Danger.Deadly)) return null;
            GolemPace.MarkLeading(pawn);
            // Short jobs that simply end (no override check): a same-type job from this step would not replace
            // the running one, so ending lets the golem re-aim at the golemancer's new heading.
            if (pawn.Position.InHorDistOf(dest, 1.5f))
                return JobMaker.MakeJob(JobDefOf.Wait_Combat, 30, false);
            Job go = JobMaker.MakeJob(JobDefOf.Goto, dest);
            go.locomotionUrgency = LocomotionUrgency.Jog;
            go.expiryInterval = 45;
            go.checkOverrideOnExpire = false;
            return go;
        }
    }
}

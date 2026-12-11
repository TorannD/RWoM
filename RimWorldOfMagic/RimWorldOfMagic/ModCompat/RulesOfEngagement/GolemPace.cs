using System;
using System.Collections.Generic;
using RimWorld;
using TorannMagic.Golems;
using Verse;
using TorannMagic.Golems.Extended;
using Verse.AI;

namespace TorannMagic.ModCompat.RulesOfEngagement
{
    /// <summary>
    /// A drafted golemancer in a charging Rules of Engagement stance (Engage, Brawl, Hunt, Breach) moves no faster
    /// than the slowest RoM golem following them, and slows down hard while a golem is far behind.
    /// Never applies while sprinting (Rules of Engagement retreat), fleeing, or in any other stance.
    /// </summary>
    public static class GolemPace
    {
        private const int RecheckTicks = 30;
        private const float CountRadius = 30f;   // golems further away (stuck, lost) are ignored
        private const float LagDistance = 8f;    // a golem further behind than this -> wait harder
        private const float LagFactor = 0.4f;
        private const float LeadFactor = 0.8f;   // no golem in front yet -> let them overtake

        public enum Mode { None, Pace, LetLead, Lagging }
        private struct Entry { public int tick; public float cap; public Mode mode; }
        private static readonly Dictionary<int, Entry> cache = new Dictionary<int, Entry>();
        private static readonly Dictionary<int, int> leading = new Dictionary<int, int>();
        private const int LeadMemoryTicks = 150;

        /// <summary>A golem got a job that moves it toward the golemancer's front (lead step or the golemancer's target).</summary>
        internal static void MarkLeading(Pawn golem)
        {
            if (golem != null) leading[golem.thingIDNumber] = Find.TickManager.TicksGame;
        }

        private static bool RecentlyLeading(Pawn golem)
        {
            if (!leading.TryGetValue(golem.thingIDNumber, out int t)) return false;
            int now = Find.TickManager.TicksGame;
            return now >= t && now - t <= LeadMemoryTicks;
        }

        public static bool Charging(Pawn p)
        {
            if (p == null || !p.Spawned || !p.Drafted || p.Downed || p.InMentalState) return false;
            Job job = p.CurJob;
            if (job != null)
            {
                if (job.locomotionUrgency == LocomotionUrgency.Sprint) return false;
                if (job.def == JobDefOf.Flee || job.def == JobDefOf.FleeAndCower) return false;
            }
            string stance = RoeBridge.Stance(p);
            return JobGiver_GolemEngageMasterTarget.IsChargeStance(stance) || stance == "Breach";
        }

        /// <summary>Speed cap in cells/second, or -1 if none.</summary>
        /// <summary>Where the golemancer is heading: their attack / move target, else their current enemy.</summary>
        internal static bool Front(Pawn p, out IntVec3 front)
        {
            front = IntVec3.Invalid;
            Job job = p.CurJob;
            if (job != null && (job.def == JobDefOf.Goto || job.def == JobDefOf.AttackMelee
                || job.def == JobDefOf.AttackStatic || job.def == JobDefOf.UseVerbOnThing) && job.targetA.IsValid)
                front = job.targetA.Cell;
            else if (p.mindState?.enemyTarget != null && p.mindState.enemyTarget.Spawned)
                front = p.mindState.enemyTarget.Position;
            return front.IsValid && front != p.Position;
        }

        public static float Cap(Pawn p, out Mode mode)
        {
            mode = Mode.None;
            if (!Charging(p)) return -1f;
            int now = Find.TickManager.TicksGame;
            if (cache.TryGetValue(p.thingIDNumber, out Entry e) && now - e.tick < RecheckTicks && now >= e.tick)
            {
                mode = e.mode;
                return e.cap;
            }
            float slowest = float.MaxValue;
            float farthest = 0f;
            bool hasFront = Front(p, out IntVec3 front);
            float myToFront = hasFront ? p.Position.DistanceTo(front) : 0f;
            bool golemAhead = false;
            bool golemLeading = false;
            IReadOnlyList<Pawn> list = p.Map.mapPawns.SpawnedPawnsInFaction(p.Faction);
            for (int i = 0; i < list.Count; i++)
            {
                if (!(list[i] is TMPawnGolem g) || g.Dead || g.Downed || g.Drafted || GolemStanceUtil.IsSupport(g)) continue;
                CompGolem cg = g.TryGetComp<CompGolem>();
                if (cg == null || cg.pawnMaster != p) continue;
                float dist = g.Position.DistanceTo(p.Position);
                if (dist > CountRadius) continue;
                if (!ThinkNode_GolemShouldFollowMaster.ShouldFollowMaster(g)) continue;
                float s = g.GetStatValue(StatDefOf.MoveSpeed);
                if (s > 0f && s < slowest) slowest = s;
                if (dist > farthest) farthest = dist;
                if (hasFront && g.Position.DistanceTo(front) < myToFront - 1f) golemAhead = true;
                if (RecentlyLeading(g)) golemLeading = true;
            }
            float cap = -1f;
            if (slowest < float.MaxValue)
            {
                if (farthest > LagDistance) { mode = Mode.Lagging; cap = slowest * LagFactor; }
                // Slow down to let golems pass only while they are actually trying to get in front.
                else if (hasFront && !golemAhead && golemLeading) { mode = Mode.LetLead; cap = slowest * LeadFactor; }
                else { mode = Mode.Pace; cap = slowest; }
            }
            cache[p.thingIDNumber] = new Entry { tick = now, cap = cap, mode = mode };
            return cap;
        }
    }

    public class StatPart_WaitForGolems : StatPart
    {
        public override void TransformValue(StatRequest req, ref float val)
        {
            try
            {
                if (!(req.Thing is Pawn p) || p is TMPawnGolem) return;
                float cap = GolemPace.Cap(p, out _);
                if (cap > 0f && cap < val) val = cap;
            }
            catch (Exception e)
            {
                TorannMagic.Golems.Extended.GolemLog.ErrorOnce("golem-pace", "Golemancer 'wait for golems' speed failed; golemancer moves at normal speed.", e);
            }
        }

        public override string ExplanationPart(StatRequest req)
        {
            try
            {
                if (!(req.Thing is Pawn p) || p is TMPawnGolem) return null;
                float cap = GolemPace.Cap(p, out GolemPace.Mode mode);
                if (cap <= 0f) return null;
                string why = mode == GolemPace.Mode.Lagging ? "Waiting for golems to catch up"
                    : mode == GolemPace.Mode.LetLead ? "Letting golems take the lead"
                    : "Keeping pace with golems";
                return why
                       + ": max " + cap.ToString("0.##") + " c/s";
            }
            catch { return null; }
        }
    }
}

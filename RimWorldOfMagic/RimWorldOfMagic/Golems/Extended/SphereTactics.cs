using System;
using System.Collections.Generic;
using RimWorld;
using TorannMagic.Golems;
using UnityEngine;
using Verse;
using Verse.AI;

namespace TorannMagic.Golems.Extended
{
    /// <summary>
    /// Ranged-caster positioning for the magic sphere (undrafted only; drafted spheres obey orders).
    /// In combat it holds a standoff cell: inside its bolt range of an enemy but out of melee reach,
    /// preferring cover and fewer ranged enemies watching, within a leash of its golemancer.
    /// Close melee enemies, fresh damage or low health make it kite away at once; when badly hurt or
    /// out of casting energy it retreats out of sight behind its golemancer.
    /// </summary>
    public static class SphereTactics
    {
        public const float ScanRadius = 40f;      // enemies further than this from sphere and golemancer are ignored
        public const int MaxThreats = 12;         // nearest N enemies are scored
        public const int CombatLinger = 300;      // ticks to stay in combat mode after the last enemy was seen

        private class Cache
        {
            public int tick = -9999;
            public List<Threat> threats;
            public int lastCombatTick = -9999;
        }

        public struct Threat
        {
            public Thing thing;
            public IntVec3 pos;
            public bool melee;
            public float reach;     // ranged weapon range (0 for melee)
            public float screen;    // distance from this enemy to the nearest friendly fighter (MaxValue if none)
        }

        private static readonly Dictionary<int, Cache> cache = new Dictionary<int, Cache>();

        public static CompMagicSphere Comp(Pawn p) => p?.TryGetComp<CompMagicSphere>();

        private static Cache CacheFor(Pawn p)
        {
            if (!cache.TryGetValue(p.thingIDNumber, out Cache c)) cache[p.thingIDNumber] = c = new Cache();
            return c;
        }

        /// <summary>Nearby active hostiles, nearest first (cached 20 ticks).</summary>
        public static List<Threat> Threats(Pawn sphere)
        {
            Cache c = CacheFor(sphere);
            int now = Find.TickManager.TicksGame;
            if (c.threats != null && now - c.tick < 20) return c.threats;

            var list = new List<Threat>();
            Map map = sphere.Map;
            Pawn m = Ghost.MasterHere(sphere);
            if (map != null && sphere.Faction != null)
            {
                foreach (IAttackTarget at in map.attackTargetsCache.TargetsHostileToFaction(sphere.Faction))
                {
                    Thing t = at?.Thing;
                    if (t == null || !t.Spawned || t.Map != map || at.ThreatDisabled(null)) continue;
                    if (t is Pawn p && (p.Dead || p.Downed)) continue;
                    if (t.Position.Fogged(map)) continue;
                    float d = t.Position.DistanceTo(sphere.Position);
                    if (m != null) d = Mathf.Min(d, t.Position.DistanceTo(m.Position));
                    if (d > ScanRadius) continue;

                    var th = new Threat { thing = t, pos = t.Position, melee = true, reach = 0f };
                    if (t is Building_Turret tur)
                    {
                        th.melee = false;
                        th.reach = tur.AttackVerb?.verbProps?.range ?? 25f;
                    }
                    else if (t is Pawn hp)
                    {
                        Verb v = hp.equipment?.PrimaryEq?.PrimaryVerb ?? hp.TryGetAttackVerb(null, false);
                        if (v != null && !v.IsMeleeAttack && v.verbProps != null && v.verbProps.range > 3f)
                        {
                            th.melee = false;
                            th.reach = v.verbProps.range;
                        }
                    }
                    list.Add(th);
                }
            }
            IntVec3 here = sphere.Position;
            list.SortBy(x => x.pos.DistanceToSquared(here));
            if (list.Count > MaxThreats) list.RemoveRange(MaxThreats, list.Count - MaxThreats);

            // frontline: how close our own fighters (golemancer, colonists, combat golems) stand to each enemy
            if (list.Count > 0 && map != null)
            {
                var screens = new List<IntVec3>();
                foreach (Pawn f in map.mapPawns.SpawnedPawnsInFaction(sphere.Faction))
                {
                    if (f == sphere || f.Dead || f.Downed || GolemStanceUtil.IsSupport(f)) continue;
                    if (!(f.Drafted || f is TMPawnGolem || (f.RaceProps != null && f.RaceProps.Humanlike))) continue;
                    if (f.Position.DistanceTo(here) > ScanRadius) continue;
                    screens.Add(f.Position);
                }
                for (int i = 0; i < list.Count; i++)
                {
                    Threat th = list[i];
                    th.screen = float.MaxValue;
                    for (int j = 0; j < screens.Count; j++)
                        th.screen = Mathf.Min(th.screen, screens[j].DistanceTo(th.pos));
                    list[i] = th;
                }
            }

            c.threats = list;
            c.tick = now;
            if (list.Count > 0) c.lastCombatTick = now;
            return list;
        }

        public static bool InCombat(Pawn sphere)
        {
            if (Threats(sphere).Count > 0) return true;
            return Find.TickManager.TicksGame - CacheFor(sphere).lastCombatTick < CombatLinger;
        }

        public static bool ShouldRetreat(Pawn sphere, CompProperties_MagicSphere props)
        {
            float hp = sphere.health?.summaryHealth?.SummaryHealthPercent ?? 1f;
            if (hp < props.retreatHealth) return true;
            Need_GolemEnergy e = sphere.TryGetComp<CompGolem>()?.Energy;
            return e != null && e.CurLevel < props.minEnergy;
        }

        /// <summary>A close melee enemy, fresh damage, or a ranged enemy aiming at it from a cell with poor cover.</summary>
        public static bool Urgent(Pawn sphere, CompProperties_MagicSphere props, List<Threat> threats)
        {
            if (sphere.mindState != null && Find.TickManager.TicksGame - sphere.mindState.lastHarmTick < 60) return true;
            for (int i = 0; i < threats.Count; i++)
            {
                Threat t = threats[i];
                float d = t.pos.DistanceTo(sphere.Position);
                if (t.melee && d < props.meleeDanger) return true;
                if (!t.melee && d <= t.reach && Aiming(t.thing, sphere)) return true;
            }
            return false;
        }

        private static bool Aiming(Thing t, Pawn sphere)
        {
            if (t is IAttackTarget at && at.TargetCurrentlyAimingAt.Thing == sphere) return true;
            if (t is Pawn p)
            {
                Job j = p.CurJob;
                if (j != null && j.targetA.Thing == sphere) return true;
                if (p.mindState?.enemyTarget == sphere) return true;
            }
            if (t is Building_Turret tur && tur.CurrentTarget.Thing == sphere) return true;
            return false;
        }

        /// <summary>Higher is safer/better. Retreat mode ignores the wish to shoot and only hides.</summary>
        public static float Score(IntVec3 c, Pawn sphere, CompProperties_MagicSphere props, List<Threat> threats, IntVec3 anchor, bool retreat)
        {
            Map map = sphere.Map;
            float score = 0f;
            float nearest = float.MaxValue;
            bool canShoot = false;
            float shootDist = 0f;

            for (int i = 0; i < threats.Count; i++)
            {
                Threat t = threats[i];
                float d = c.DistanceTo(t.pos);
                if (d < nearest) nearest = d;

                // stay behind the frontline: further from each enemy than our nearest fighter, plus a margin
                if (t.screen < 25f)
                {
                    float need = t.screen + props.behindMargin;
                    if (d < need) score -= (need - d) * props.behindWeight * (t.melee ? 1f : 0.5f);
                }

                if (t.melee)
                {
                    // stay well out of melee reach; the closer the worse
                    float safe = props.meleeDanger + 3f;
                    if (d < safe) score -= (safe - d) * 3f;
                }

                bool los = d <= Mathf.Max(t.reach, props.range) + 2f && GenSight.LineOfSight(t.pos, c, map, true);
                if (!t.melee && los && d <= t.reach + 1f)
                {
                    float cover = 0f;
                    try { cover = CoverUtility.CalculateOverallBlockChance(c, t.pos, map); } catch { }
                    score -= 4f * (1f - cover);
                }
                if (los && d <= props.range && (!canShoot || d < shootDist))
                {
                    canShoot = true;
                    shootDist = d;
                }
            }

            if (retreat)
            {
                score += Mathf.Min(nearest, 30f) * 0.5f;
                if (canShoot) score -= 2f;
            }
            else
            {
                if (canShoot)
                {
                    score += 6f;
                    // sweet spot: inside bolt range, but near its edge
                    if (shootDist < props.standoffMin) score -= (props.standoffMin - shootDist) * 0.8f;
                }
                else
                {
                    score -= 2f;
                }
            }

            // never ahead of the golemancer toward the enemy; a little behind is good
            Vector3 front = FrontDir(anchor, threats);
            if (front != Vector3.zero)
            {
                Vector3 off = (c - anchor).ToVector3();
                float ahead = off.x * front.x + off.z * front.z;
                if (ahead > 0f) score -= ahead * props.aheadWeight;
                else score += Mathf.Min(-ahead, 3f) * 0.3f;
            }

            score -= 0.12f * c.DistanceTo(anchor);
            score -= 0.05f * c.DistanceTo(sphere.Position);
            if (c.GetDangerFor(sphere, map) == Danger.Deadly) score -= 20f;
            return score;
        }

        /// <summary>Unit direction from the golemancer toward the nearest enemies (zero if none).</summary>
        private static Vector3 FrontDir(IntVec3 anchor, List<Threat> threats)
        {
            Vector3 sum = Vector3.zero;
            int n = 0;
            for (int i = 0; i < threats.Count && n < 3; i++, n++)
            {
                Vector3 v = (threats[i].pos - anchor).ToVector3();
                v.y = 0f;
                float len = v.magnitude;
                if (len > 0.1f) sum += v / len;
            }
            sum.y = 0f;
            return sum.sqrMagnitude < 0.01f ? Vector3.zero : sum.normalized;
        }

        /// <summary>Best reachable cell within the leash of the golemancer, if clearly better than the current one.</summary>
        public static IntVec3 BestCell(Pawn sphere, CompProperties_MagicSphere props, List<Threat> threats, bool retreat, float minGain, out float gainOut)
        {
            gainOut = 0f;
            Map map = sphere.Map;
            Pawn m = Ghost.MasterHere(sphere);
            IntVec3 anchor = m?.Position ?? sphere.Position;
            float leash = retreat ? props.retreatLeash : props.combatLeash;
            if (m == null) leash = Mathf.Min(leash, 10f);

            float here = sphere.Position.DistanceTo(anchor) <= leash
                ? Score(sphere.Position, sphere, props, threats, anchor, retreat)
                : float.MinValue / 2f;
            IntVec3 best = IntVec3.Invalid;
            float bestScore = here + minGain;
            int n = GenRadial.NumCellsInRadius(leash);
            for (int i = 0; i < n; i++)
            {
                IntVec3 c = anchor + GenRadial.RadialPattern[i];
                if (c == sphere.Position || !c.InBounds(map) || !c.Standable(map) || c.Fogged(map)) continue;
                // skip every other cell far out to keep the scan cheap; near cells are all checked
                if (i > 200 && ((c.x + c.z) & 1) == 1) continue;
                Pawn occ = c.GetFirstPawn(map);
                if (occ != null && occ != sphere) continue;
                float s = Score(c, sphere, props, threats, anchor, retreat);
                if (s <= bestScore) continue;
                if (!sphere.CanReach(c, PathEndMode.OnCell, Danger.Deadly)) continue;
                bestScore = s;
                best = c;
            }
            if (best.IsValid) gainOut = bestScore - here;
            return best;
        }

        public static void Forget(Pawn p)
        {
            if (p != null) cache.Remove(p.thingIDNumber);
        }
    }

    /// <summary>Constant think tree: kite away at once from close melee enemies, fresh hits, or exposed aim.</summary>
    public class JobGiver_SphereKite : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn)
        {
            try
            {
                if (!pawn.Spawned || pawn.Downed || pawn.Drafted || pawn.Map == null) return null;
                CompMagicSphere comp = SphereTactics.Comp(pawn);
                if (comp == null) return null;
                if (pawn.CurJobDef == JobDefOf.Flee && pawn.pather != null && pawn.pather.Moving) return null;   // already moving away

                List<SphereTactics.Threat> threats = SphereTactics.Threats(pawn);
                if (threats.Count == 0) return null;
                CompProperties_MagicSphere props = comp.Props;
                bool retreat = SphereTactics.ShouldRetreat(pawn, props);
                if (!retreat && !SphereTactics.Urgent(pawn, props, threats)) return null;
                Ghost.MarkThreatened(pawn);

                IntVec3 best = SphereTactics.BestCell(pawn, props, threats, retreat, 1f, out _);
                if (!best.IsValid) return null;
                Job flee = JobMaker.MakeJob(JobDefOf.Flee, best, threats[0].thing);
                flee.locomotionUrgency = LocomotionUrgency.Sprint;
                flee.expiryInterval = 180;
                flee.checkOverrideOnExpire = true;
                return flee;
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("sphere-kite", "Magic sphere kiting AI failed; it skips that check.", e);
                return null;
            }
        }
    }

    /// <summary>Main think tree: in combat, hold the best standoff cell; otherwise stay near the golemancer (ghost logic).</summary>
    public class JobGiver_SphereStandoff : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn)
        {
            try
            {
                if (!pawn.Spawned || pawn.Downed || pawn.Map == null) return null;
                CompMagicSphere comp = SphereTactics.Comp(pawn);
                if (comp == null || !SphereTactics.InCombat(pawn)) return null;
                CompProperties_MagicSphere props = comp.Props;
                List<SphereTactics.Threat> threats = SphereTactics.Threats(pawn);

                if (threats.Count > 0)
                {
                    bool retreat = SphereTactics.ShouldRetreat(pawn, props);
                    IntVec3 best = SphereTactics.BestCell(pawn, props, threats, retreat, 2f, out _);
                    if (best.IsValid)
                    {
                        Job go = JobMaker.MakeJob(JobDefOf.Goto, best);
                        go.locomotionUrgency = LocomotionUrgency.Jog;
                        go.expiryInterval = 150;
                        go.checkOverrideOnExpire = true;
                        return go;
                    }
                }

                // good spot already (or enemies just out of sight): hold position, unless the golemancer got far away
                Pawn m = Ghost.MasterHere(pawn);
                if (m != null && pawn.Position.DistanceTo(m.Position) > props.combatLeash) return null; // let follow logic pull it back
                Job w = JobMaker.MakeJob(JobDefOf.Wait, 60);
                w.checkOverrideOnExpire = true;
                return w;
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("sphere-standoff", "Magic sphere positioning AI failed; it follows its golemancer instead.", e);
                return null;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using RimWorld;
using TorannMagic.Golems;
using UnityEngine;
using Verse;
using Verse.AI;

namespace TorannMagic.Golems.Extended
{
    /// <summary>Element table for the magic sphere golem: gem stuff -> element -> bolt.</summary>
    public static class SphereElements
    {
        public const string Default = "Arcane";
        public static readonly string[] All = { "Fire", "Ice", "Lightning", "Earth", "Arcane", "Death" };

        public static string Normalize(string e)
        {
            if (string.IsNullOrEmpty(e)) return Default;
            for (int i = 0; i < All.Length; i++)
                if (string.Equals(All[i], e, StringComparison.OrdinalIgnoreCase)) return All[i];
            return Default;
        }

        public static string FromStuff(ThingDef stuff)
        {
            string e = stuff?.GetModExtension<SphereGemExtension>()?.element;
            return string.IsNullOrEmpty(e) ? Default : Normalize(e);
        }

        public static string BoltDef(string e) => "DC_SphereBolt_" + Normalize(e);

        public static string Label(string e) => ("DC_SphereElement_" + Normalize(e)).Translate();

        /// <summary>Element of an active sphere pawn: read from its dormant workstation (carried inside the golem while awake).</summary>
        public static string Of(Pawn sphere, CompMagicSphere comp)
        {
            try
            {
                CompSphereElement ce = sphere?.TryGetComp<CompGolem>()?.InnerWorkstation?.GetComp<CompSphereElement>();
                if (ce != null)
                {
                    if (comp != null) comp.cachedElement = ce.Element;
                    return ce.Element;
                }
            }
            catch (Exception e) { GolemLog.ErrorOnce("sphere-element", "Magic sphere element lookup failed; using its last known element.", e); }
            return Normalize(comp?.cachedElement);
        }
    }

    // ======================= Workstation: stores the element =======================

    public class CompProperties_SphereElement : CompProperties
    {
        public CompProperties_SphereElement() { compClass = typeof(CompSphereElement); }
    }

    public class CompSphereElement : ThingComp
    {
        private string element;

        public string Element
        {
            get
            {
                if (string.IsNullOrEmpty(element)) element = SphereElements.FromStuff(parent?.Stuff);
                return SphereElements.Normalize(element);
            }
        }

        public void SetElement(string e) => element = SphereElements.Normalize(e);

        public override void PostExposeData()
        {
            Scribe_Values.Look(ref element, "dcSphereElement");
        }

        public override string CompInspectStringExtra() => "DC_SphereElementInspect".Translate(SphereElements.Label(Element));
    }

    /// <summary>
    /// Put on a gem stuff ThingDef: a magic sphere carved from it starts with this element.
    /// RoM itself has no gems; mod folders (v1.6/Mods/...) add this to other mods' gems when those mods are active.
    /// </summary>
    public class SphereGemExtension : DefModExtension
    {
        public string element;
    }

    /// <summary>Put on attunement recipes: which element the dormant sphere switches to.</summary>
    public class SphereAttuneExtension : DefModExtension
    {
        public string element;
    }

    public static class SphereAttunePatch
    {
        /// <summary>Prefix on GenRecipe.MakeRecipeProducts. Never blocks the original.</summary>
        public static void Prefix(RecipeDef recipeDef, IBillGiver billGiver)
        {
            try
            {
                SphereAttuneExtension ext = recipeDef?.GetModExtension<SphereAttuneExtension>();
                if (ext == null || !(billGiver is ThingWithComps t)) return;
                CompSphereElement ce = t.GetComp<CompSphereElement>();
                if (ce == null) return;
                ce.SetElement(ext.element);
                Messages.Message("DC_SphereAttuned".Translate(SphereElements.Label(ce.Element)), t, MessageTypeDefOf.PositiveEvent, false);
            }
            catch (Exception e) { GolemLog.ErrorOnce("sphere-attune", "Magic sphere attunement failed; the element is unchanged.", e); }
        }
    }

    // ======================= Pawn: auto-casting =======================

    public class CompProperties_MagicSphere : CompProperties
    {
        public float range = 18f;
        public int cooldownTicks = 150;
        public float energyCost = 5f;
        public float minEnergy = 30f;
        public float missChance = 0.15f;
        public string powerUpgrade;
        public float damagePerLevel = 0.2f;

        // Ice element only: puts out fires in the home area when there is nothing to shoot
        public float extinguishDamage = 40f;   // vanilla beating a fire does 32
        public float extinguishRadius = 1.5f;  // also hits fires right next to the target

        // positioning (SphereTactics)
        public float standoffMin = 12f;     // preferred minimum distance to the enemy it shoots
        public float meleeDanger = 8f;      // melee enemies closer than this make it kite at once
        public float combatLeash = 15f;     // max distance from the golemancer while fighting
        public float retreatLeash = 22f;    // max distance from the golemancer while retreating
        public float retreatHealth = 0.5f;  // below this health it hides instead of fighting
        public float behindMargin = 3f;     // stays at least this much further from an enemy than our nearest fighter
        public float behindWeight = 2.5f;   // penalty per cell closer than that (melee enemies; half for ranged)
        public float aheadWeight = 1.5f;    // penalty per cell it stands ahead of the golemancer toward the enemy

        public CompProperties_MagicSphere() { compClass = typeof(CompMagicSphere); }
    }

    public class CompMagicSphere : ThingComp
    {
        public string cachedElement;
        private bool holdFire;
        private int nextCastTick;

        public CompProperties_MagicSphere Props => (CompProperties_MagicSphere)props;

        public override void PostExposeData()
        {
            Scribe_Values.Look(ref cachedElement, "dcSphereElement");
            Scribe_Values.Look(ref holdFire, "dcSphereHoldFire", false);
            Scribe_Values.Look(ref nextCastTick, "dcSphereNextCast", 0);
        }

        public override void CompTick()
        {
            if (!parent.IsHashIntervalTick(10)) return;
            try { TryCast(); }
            catch (Exception e) { GolemLog.ErrorOnce("sphere-cast", "Magic sphere casting failed; it retries shortly.", e); }
        }

        private bool Valid(Pawn sphere, Thing t, float range)
        {
            if (t == null || t.Destroyed || !t.Spawned || t.Map != sphere.Map) return false;
            if (!t.HostileTo(sphere)) return false;
            if (t is Pawn p && (p.Dead || p.Downed)) return false;
            if (t.Position.DistanceTo(sphere.Position) > range) return false;
            return GenSight.LineOfSight(sphere.Position, t.Position, sphere.Map, true);
        }

        private Thing MasterTarget(Pawn master)
        {
            if (master == null) return null;
            if (master.stances?.curStance is Stance_Busy busy && busy.focusTarg.Thing != null) return busy.focusTarg.Thing;
            var job = master.CurJob;
            if (job != null && (job.def == JobDefOf.AttackStatic || job.def == JobDefOf.AttackMelee) && job.targetA.Thing != null)
                return job.targetA.Thing;
            return master.mindState?.enemyTarget;
        }

        private Thing FindTarget(Pawn sphere)
        {
            float range = Props.range;
            Thing mt = MasterTarget(Ghost.MasterHere(sphere));
            if (Valid(sphere, mt, range)) return mt;
            if (Valid(sphere, sphere.mindState?.enemyTarget, range)) return sphere.mindState.enemyTarget;

            Thing best = null;
            float bestDist = float.MaxValue;
            foreach (IAttackTarget at in sphere.Map.attackTargetsCache.TargetsHostileToFaction(sphere.Faction))
            {
                Thing t = at?.Thing;
                if (t == null || at.ThreatDisabled(null)) continue;
                float d = t.Position.DistanceTo(sphere.Position);
                if (d >= bestDist || !Valid(sphere, t, range)) continue;
                best = t;
                bestDist = d;
            }
            return best;
        }

        private void TryCast()
        {
            if (!(parent is Pawn sphere) || !sphere.Spawned || sphere.Dead || sphere.Downed || sphere.Faction == null) return;
            int now = Find.TickManager.TicksGame;
            if (now < nextCastTick) return;
            Need_GolemEnergy energy = sphere.TryGetComp<CompGolem>()?.Energy;
            if (energy == null || energy.CurLevel < Props.minEnergy) return;

            Thing target = holdFire ? null : FindTarget(sphere);
            string element = SphereElements.Of(sphere, this);
            if (target == null)
            {
                // Hold fire only stops attacks; putting out fires still happens.
                if (element == "Ice" && sphere.Faction == Faction.OfPlayer) TryExtinguish(sphere, energy, now);
                return;
            }

            ThingDef boltDef = DefDatabase<ThingDef>.GetNamedSilentFail(SphereElements.BoltDef(element));
            if (boltDef == null)
            {
                GolemLog.WarnOnce("sphere-bolt-" + element, "Magic sphere bolt def for " + element + " is missing; the sphere cannot cast it.");
                nextCastTick = now + 600;
                return;
            }

            int level = Ghost.UpgradeLevel(sphere, Props.powerUpgrade);
            Map map = sphere.Map;
            LocalTargetInfo used = target;
            ProjectileHitFlags flags = ProjectileHitFlags.IntendedTarget;
            if (Rand.Chance(Props.missChance))
            {
                IntVec3 c = target.Position + GenAdj.AdjacentCells.RandomElement();
                if (c.InBounds(map)) { used = c; flags = ProjectileHitFlags.NonTargetWorld; }
            }

            Thing spawned = GenSpawn.Spawn(boltDef, sphere.Position, map);
            if (spawned is Projectile_SphereBolt bolt) bolt.damageFactor = (1f + Props.damagePerLevel * level) * GolemHooks.SpellPower(sphere);
            if (!(spawned is Projectile proj))
            {
                spawned.Destroy();
                GolemLog.WarnOnce("sphere-bolt-class-" + element, "Magic sphere bolt " + boltDef.defName + " is not a projectile.");
                nextCastTick = now + 600;
                return;
            }
            proj.Launch(sphere, used, target, flags, preventFriendlyFire: true);

            energy.SubtractEnergy(Props.energyCost);
            sphere.rotationTracker?.FaceTarget(target);
            FleckMaker.ThrowLightningGlow(sphere.DrawPos, map, 0.7f);
            nextCastTick = now + Mathf.Max(30, Mathf.RoundToInt(Props.cooldownTicks * (1f - 0.1f * level)));
        }

        /// <summary>Ice sphere: nearest fire in the home area within range and sight (or a burning friendly pawn) gets frozen out.</summary>
        private void TryExtinguish(Pawn sphere, Need_GolemEnergy energy, int now)
        {
            Map map = sphere.Map;
            List<Thing> fires = map.listerThings.ThingsOfDef(ThingDefOf.Fire);
            if (fires == null || fires.Count == 0) return;
            Area home = map.areaManager?.Home;
            Fire best = null;
            float bestDist = float.MaxValue;
            for (int i = 0; i < fires.Count; i++)
            {
                if (!(fires[i] is Fire f) || f.Destroyed || !f.Spawned) continue;
                if (f.parent is Pawn burning)
                {
                    if (burning.HostileTo(sphere)) continue; // let enemies burn
                }
                else if (home == null || !home[f.Position]) continue; // like colonists: home area only
                float d = f.Position.DistanceTo(sphere.Position);
                if (d > Props.range || d >= bestDist) continue;
                if (!GenSight.LineOfSight(sphere.Position, f.Position, map, true)) continue;
                best = f;
                bestDist = d;
            }
            if (best == null) return;

            IntVec3 center = best.Position;
            var hit = new List<Fire>();
            foreach (Thing t in fires)
                if (t is Fire f && !f.Destroyed && f.Spawned && f.Position.DistanceTo(center) <= Props.extinguishRadius
                    && !(f.parent is Pawn bp && bp.HostileTo(sphere)))
                    hit.Add(f);
            foreach (Fire f in hit)
                if (!f.Destroyed) f.TakeDamage(new DamageInfo(DamageDefOf.Extinguish, Props.extinguishDamage, instigator: sphere));

            energy.SubtractEnergy(Props.energyCost);
            sphere.rotationTracker?.FaceCell(center);
            FleckMaker.ThrowLightningGlow(sphere.DrawPos, map, 0.7f);
            FleckMaker.Static(center, map, FleckDefOf.PsycastAreaEffect, 1.5f);
            for (int i = 0; i < 3; i++) FleckMaker.ThrowAirPuffUp(center.ToVector3Shifted(), map);
            nextCastTick = now + Mathf.Max(30, Props.cooldownTicks);
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            if (!(parent is Pawn p) || p.Faction != Faction.OfPlayer) yield break;
            yield return new Command_Toggle
            {
                defaultLabel = "DC_SphereHoldFire".Translate(),
                defaultDesc = "DC_SphereHoldFireDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("UI/Commands/HoldFire", false) ?? BaseContent.BadTex,
                isActive = () => holdFire,
                toggleAction = () => holdFire = !holdFire,
            };
        }

        public override string CompInspectStringExtra()
        {
            string s = "DC_SphereElementInspect".Translate(SphereElements.Label(SphereElements.Of(parent as Pawn, this)));
            if (holdFire) s += " (" + "DC_SphereHoldingFire".Translate() + ")";
            return s;
        }
    }

    /// <summary>Plain bullet whose damage scales with the sphere's spell focus level.</summary>
    public class Projectile_SphereBolt : Bullet
    {
        public float damageFactor = 1f;

        public override int DamageAmount => Mathf.Max(1, Mathf.RoundToInt(base.DamageAmount * damageFactor));

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref damageFactor, "dcDamageFactor", 1f);
        }
    }
}

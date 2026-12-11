using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using TorannMagic;
using TorannMagic.Golems;
using UnityEngine;
using Verse;
using Verse.AI;

namespace TorannMagic.Golems.Extended
{
    public enum GolemRuneSlot { Torso, Arm, Leg }

    /// <summary>
    /// Put on each golem rune recipe in XML. Says which rune it carves (or that it scours) and where.
    /// </summary>
    public class GolemRuneExtension : DefModExtension
    {
        public HediffDef hediff;                 // rune to carve; null for a scour recipe
        public bool scour = false;               // erase the rune(s) on the part instead of carving
        public bool torso = false;               // allowed parts (operation recipes)
        public bool arms = false;
        public bool legs = false;
        public GolemRuneSlot slot = GolemRuneSlot.Torso; // workstation recipes: which kind of part
        public int slotIndex = -1;               // workstation scour: 0 = left / first, 1 = right / second
        public bool needsGolemEnergy = false;    // only for golems with RoM golem energy

        public bool Allows(GolemRuneSlot s) =>
            (s == GolemRuneSlot.Torso && torso) || (s == GolemRuneSlot.Arm && arms) || (s == GolemRuneSlot.Leg && legs);
    }

    public static class GolemRuneUtil
    {
        public const string RomRuneRecipe = "TM_RuneCarveBodyPart";

        private static HashSet<HediffDef> runeDefs;

        /// <summary>Every hediff that counts as "a rune on this part": RoM's two plus all DC_Rune* hediffs.</summary>
        public static HashSet<HediffDef> RuneDefs
        {
            get
            {
                if (runeDefs == null)
                {
                    runeDefs = new HashSet<HediffDef>();
                    if (TorannMagicDefOf.TM_RuneCarvedPartHD != null) runeDefs.Add(TorannMagicDefOf.TM_RuneCarvedPartHD);
                    if (TorannMagicDefOf.TM_ArcaneTatooPartHD != null) runeDefs.Add(TorannMagicDefOf.TM_ArcaneTatooPartHD);
                    foreach (HediffDef d in DefDatabase<HediffDef>.AllDefs)
                        if (d.defName.StartsWith("DC_Rune")) runeDefs.Add(d);
                }
                return runeDefs;
            }
        }

        public static bool IsRomGolem(Pawn p) => p is TMPawnGolem;
        public static bool IsGolem(Pawn p) => IsRomGolem(p);

        public static bool HasGolemEnergy(Pawn p) => p?.needs?.TryGetNeed<Need_GolemEnergy>() != null;

        public static bool PartHasRune(Pawn pawn, BodyPartRecord part)
        {
            List<Hediff> hediffs = pawn?.health?.hediffSet?.hediffs;
            if (hediffs == null || part == null) return false;
            for (int i = 0; i < hediffs.Count; i++)
                if (hediffs[i]?.Part == part && RuneDefs.Contains(hediffs[i].def)) return true;
            return false;
        }

        public static bool IsSlot(Pawn pawn, BodyPartRecord part, GolemRuneSlot slot)
        {
            if (part == null || part.depth == BodyPartDepth.Inside) return false;
            switch (slot)
            {
                case GolemRuneSlot.Torso: return part == pawn.RaceProps.body.corePart;
                case GolemRuneSlot.Arm: return part.def.tags != null && part.def.tags.Contains(BodyPartTagDefOf.ManipulationLimbCore);
                case GolemRuneSlot.Leg: return part.def.tags != null && part.def.tags.Contains(BodyPartTagDefOf.MovingLimbCore);
            }
            return false;
        }

        /// <summary>Parts of this kind that still exist, in body order (left before right).</summary>
        public static List<BodyPartRecord> PartsOf(Pawn pawn, GolemRuneSlot slot)
        {
            return pawn.health.hediffSet.GetNotMissingParts().Where(p => IsSlot(pawn, p, slot)).ToList();
        }

        public static int CarverLevel(Pawn carver, string label)
        {
            var skill = carver?.GetCompAbilityUserMagic()?.MagicData?.MagicPowerSkill_RuneCarving?
                .FirstOrDefault(s => s != null && s.label == label);
            return skill == null ? 0 : Mathf.Clamp(skill.level, 0, 3);
        }

        /// <summary>A golemancer who learned Rune Carving and can use Crafting and Artistic.</summary>
        public static bool IsRuneCarver(Pawn p)
        {
            try
            {
                var comp = p?.GetCompAbilityUserMagic();
                if (comp == null || !comp.IsMagicUser || comp.customClass == null) return false;
                var power = comp.MagicData?.MagicPowersGolemancer?.FirstOrDefault(x => x != null && x.abilityDef == TorannMagicDefOf.TM_RuneCarving);
                if (power == null || !power.learned) return false;
                if (p.skills == null) return false;
                if (p.skills.GetSkill(SkillDefOf.Artistic).TotallyDisabled || p.skills.GetSkill(SkillDefOf.Crafting).TotallyDisabled) return false;
                return true;
            }
            catch { return false; }
        }

        public static bool HasRuneCarverOnMap(Pawn pawn)
        {
            if (pawn?.Map == null || pawn.Faction == null) return false;
            return TM_Calc.HasRuneCarverOnMap(pawn.Faction, pawn.Map, countSlaves: true);
        }

        /// <summary>
        /// RoM's rune carving check (same mana cost, success chance and XP as RoM), but effects are shown
        /// at <paramref name="where"/> so it also works for a golem resting inside its workstation.
        /// Returns true on success. On failure sends RoM's failure letter; ingredients stay used, like RoM.
        /// </summary>
        public static bool RuneCarvingCheck(Pawn carver, Pawn golem, RecipeDef recipe, BodyPartRecord part, Thing where)
        {
            if (recipe.surgerySuccessChanceFactor >= 1f) return true;
            var comp = carver.GetCompAbilityUserMagic();
            TMAbilityDef ability = TorannMagicDefOf.TM_RuneCarving;
            if (!IsRuneCarver(carver) || comp?.Mana == null)
            {
                if (comp?.Mana != null) comp.Mana.CurLevel /= 2f;
                Fail(carver, golem, part, "TM_NoRuneCarvingSpell".Translate());
                return false;
            }
            int eff = CarverLevel(carver, "TM_RuneCarving_eff");
            int pwr = CarverLevel(carver, "TM_RuneCarving_pwr");
            int ver = CarverLevel(carver, "TM_RuneCarving_ver");
            float manaCost = ability.manaCost - eff * ability.efficiencyReductionPercent * ability.manaCost;
            if (comp.Mana.CurLevel < manaCost)
            {
                comp.Mana.CurLevel /= 2f;
                Fail(carver, golem, part, "TM_InsufficientManaForCarving".Translate(carver.LabelShort, (manaCost * 100f).ToString("#.#")));
                return false;
            }
            float chance = recipe.surgerySuccessChanceFactor * carver.GetStatValue(TorannMagicDefOf.TM_RuneCarvingEfficiency)
                           + pwr * -0.05f + ver * 0.1f;
            comp.Mana.CurLevel -= manaCost;
            comp.MagicUserXP += Mathf.RoundToInt(ability.manaCost * 180f * comp.xpGain);
            if (Rand.Chance(chance))
            {
                if (where?.Map != null) FleckMaker.ThrowLightningGlow(where.DrawPos, where.Map, 1.5f);
                return true;
            }
            Find.LetterStack.ReceiveLetter("LetterLabelRuneCarvingFail".Translate(),
                "TM_RuneCarvingFailed".Translate(carver.LabelShort, golem.LabelShort, part?.Label ?? "", (chance * 100f).ToString("#.#")),
                LetterDefOf.NegativeEvent, new LookTargets(where ?? carver));
            return false;
        }

        private static void Fail(Pawn carver, Pawn golem, BodyPartRecord part, string reason)
        {
            Find.LetterStack.ReceiveLetter("LetterLabelRuneCarvingFail".Translate(),
                "DC_GolemRuneFailed".Translate(carver.LabelShort, golem.LabelShort, part?.Label ?? "", reason),
                LetterDefOf.NegativeEvent, new LookTargets(carver));
        }

        public static void AddRune(Pawn golem, BodyPartRecord part, HediffDef rune, Pawn carver)
        {
            Hediff h = HediffMaker.MakeHediff(rune, golem, part);
            h.Severity = 0.5f + CarverLevel(carver, "TM_RuneCarving_pwr");
            golem.health.AddHediff(h, part);
        }

        public static int Scour(Pawn golem, BodyPartRecord part)
        {
            var toRemove = golem.health.hediffSet.hediffs.Where(h => h.Part == part && RuneDefs.Contains(h.def)).ToList();
            foreach (Hediff h in toRemove) golem.health.RemoveHediff(h);
            return toRemove.Count;
        }
    }

    /// <summary>
    /// RoM golems: rune carving / scouring as a bill on the golem's workstation while the golem rests inside,
    /// exactly like RoM's own golem upgrades (RoM keeps the golem dormant while bills are pending).
    /// </summary>
    public class Recipe_GolemRuneStation : RecipeWorker
    {
        public override bool AvailableOnNow(Thing thing, BodyPartRecord part = null)
        {
            try
            {
                Pawn golem = (thing as Building_TMGolemBase)?.GolemPawn;
                return golem != null && TargetPart(golem, recipe) != null;
            }
            catch { return false; }
        }

        public override IEnumerable<BodyPartRecord> GetPartsToApplyOn(Pawn pawn, RecipeDef recipe)
        {
            yield break; // never offered as an operation on a pawn
        }

        /// <summary>The part this bill would work on right now, or null.</summary>
        public static BodyPartRecord TargetPart(Pawn golem, RecipeDef recipe)
        {
            var ext = recipe?.GetModExtension<GolemRuneExtension>();
            if (ext == null || golem?.health?.hediffSet == null) return null;
            if (ext.needsGolemEnergy && !GolemRuneUtil.HasGolemEnergy(golem)) return null;
            List<BodyPartRecord> parts = GolemRuneUtil.PartsOf(golem, ext.slot);
            if (ext.scour)
            {
                int i = Math.Max(0, ext.slotIndex);
                return i < parts.Count && GolemRuneUtil.PartHasRune(golem, parts[i]) ? parts[i] : null;
            }
            return parts.FirstOrDefault(p => !GolemRuneUtil.PartHasRune(golem, p));
        }

        public override void Notify_IterationCompleted(Pawn billDoer, List<Thing> ingredients)
        {
            Building_TMGolemBase station = null;
            try
            {
                station = billDoer?.CurJob?.GetTarget(TargetIndex.A).Thing as Building_TMGolemBase;
                Pawn golem = station?.GolemPawn;
                var ext = recipe.GetModExtension<GolemRuneExtension>();
                if (golem == null || ext == null)
                {
                    Refund(station, billDoer, ingredients, "DC_GolemRuneNoGolem".Translate());
                    return;
                }
                BodyPartRecord part = TargetPart(golem, recipe);
                if (part == null)
                {
                    Refund(station, billDoer, ingredients, "DC_GolemRuneNoPart".Translate(golem.LabelShort));
                    return;
                }
                if (ext.scour)
                {
                    GolemRuneUtil.Scour(golem, part);
                    Messages.Message("DC_GolemRuneScoured".Translate(golem.LabelShort, part.Label), station, MessageTypeDefOf.NeutralEvent);
                    return;
                }
                if (ext.hediff == null) return;
                if (!GolemRuneUtil.RuneCarvingCheck(billDoer, golem, recipe, part, station)) return;
                GolemRuneUtil.AddRune(golem, part, ext.hediff, billDoer);
                Messages.Message("DC_GolemRuneCarved".Translate(ext.hediff.label, golem.LabelShort, part.Label), station, MessageTypeDefOf.PositiveEvent);
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("rune-station", "Golem rune bill failed; nothing was carved.", e);
            }
        }

        private static void Refund(Building_TMGolemBase station, Pawn billDoer, List<Thing> ingredients, string reason)
        {
            Thing where = (Thing)station ?? billDoer;
            if (where?.Map != null && ingredients != null)
            {
                IntVec3 cell = station != null ? station.InteractionCell : billDoer.Position;
                foreach (Thing ing in ingredients)
                {
                    if (ing?.def == null || ing.stackCount <= 0) continue;
                    Thing copy = ThingMaker.MakeThing(ing.def, ing.Stuff);
                    copy.stackCount = ing.stackCount;
                    GenPlace.TryPlaceThing(copy, cell, where.Map, ThingPlaceMode.Near);
                }
            }
            Messages.Message("DC_GolemRuneRefund".Translate(reason), where, MessageTypeDefOf.RejectInput);
        }
    }

    /// <summary>Patches that make the golem rune system work. Each is applied separately by GolemExtendedStartup.</summary>
    public static class GolemRunePatches
    {
        /// <summary>Only a golemancer who knows Rune Carving starts a golem rune carving bill.</summary>
        public static void PawnAllowed_Postfix(Bill __instance, Pawn p, ref bool __result)
        {
            try
            {
                if (!__result || p == null) return;
                var ext = __instance?.recipe?.GetModExtension<GolemRuneExtension>();
                if (ext == null || ext.scour) return;
                if (!GolemRuneUtil.IsRuneCarver(p))
                {
                    __result = false;
                    JobFailReason.Is("DC_GolemRuneNeedsCarver".Translate());
                }
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("rune-pawn-allowed", "Golem rune carver check failed; anyone may start the bill.", e);
            }
        }
    }
}

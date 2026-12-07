using System;
using System.Collections.Generic;
using RimWorld;
using TorannMagic.Golems.Extended;
using Verse;

namespace TorannMagic.ModCompat.VanillaMeleeModes
{
    /// <summary>
    /// Vanilla Melee Modes (Aliza.VanillaMeleeModes) integration for the stone golem parry.
    /// Every member returns a neutral value unless Vanilla Melee Modes is active:
    ///   - parry / counter chance bonus from VMM stat offsets on the golem's hediffs
    ///   - VMM's "Parry!" / "Counter!" texts and battle log rule packs
    /// </summary>
    public static class VmmParryCompat
    {
        public const string PackageId = "Aliza.VanillaMeleeModes";
        public const string ParryStat = "VMM_MeleeParryChance";
        public const string CounterStat = "VMM_MeleeCounterChance";

        private static bool? active;
        public static bool Active => active ?? (active = ModsConfig.IsActive(PackageId)).Value;

        /// <summary>Sum of this VMM stat's offsets on the current stages of the pawn's hediffs (0 without VMM).</summary>
        public static float HediffOffset(Pawn pawn, string statDefName)
        {
            if (!Active) return 0f;
            try
            {
                float sum = 0f;
                List<Hediff> hs = pawn?.health?.hediffSet?.hediffs;
                if (hs == null) return 0f;
                for (int i = 0; i < hs.Count; i++)
                {
                    List<StatModifier> offsets = hs[i]?.CurStage?.statOffsets;
                    if (offsets == null) continue;
                    for (int j = 0; j < offsets.Count; j++)
                        if (offsets[j].stat != null && offsets[j].stat.defName == statDefName) sum += offsets[j].value;
                }
                return sum;
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("vmm-parry-offset", "Reading Vanilla Melee Modes parry bonuses failed; parry uses the base chance.", e);
                return 0f;
            }
        }

        public static string Text(string vmmKey, string fallback)
        {
            if (Active && vmmKey.CanTranslate()) return vmmKey.Translate().ToString();
            return fallback;
        }

        public static void LogEvent(Pawn initiator, Pawn other, string rulePackDefName)
        {
            if (!Active || Find.BattleLog == null) return;
            RulePackDef rules = DefDatabase<RulePackDef>.GetNamedSilentFail(rulePackDefName);
            if (rules != null) Find.BattleLog.Add(new BattleLogEntry_Event(initiator, rules, other));
        }
    }
}

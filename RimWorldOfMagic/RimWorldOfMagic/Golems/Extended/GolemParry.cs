using System;
using RimWorld;
using UnityEngine;
using Verse;
using TorannMagic.ModCompat.VanillaMeleeModes;

namespace TorannMagic.Golems.Extended
{
    /// <summary>
    /// Stone golems parry melee hits with their stone arms. Works on its own; when Vanilla Melee Modes is active,
    /// VMM's parry/counter stat offsets, texts and battle log entries are used (see ModCompat/VanillaMeleeModes).
    /// VMM itself only lets humanlike or mechanoid pawns holding a weapon parry, so unarmed golems never would.
    /// A player stone golem blocks a melee hit from the front with a fixed chance and takes reduced damage.
    /// Any error skips the parry for that hit (logged once); the damage is applied as normal.
    /// </summary>
    public static class GolemParry
    {
        public const string StoneGolemDef = "TM_StoneGolem";
        public const float Chance = 0.35f;
        public const float CounterChance = 0.25f;     // after a successful parry
        public const int CounterCooldownTicks = 180;
        private static readonly System.Collections.Generic.Dictionary<int, int> lastCounter = new System.Collections.Generic.Dictionary<int, int>();
        public const float DamageReduction = 0.5f;   // a parried hit deals half damage
        public const float FrontAngle = 180f;        // parries hits from the front half

        // Pawn.PreApplyDamage(ref DamageInfo dinfo, out bool absorbed)
        public static void Prefix(Pawn __instance, ref DamageInfo dinfo, out bool absorbed)
        {
            absorbed = false;
            try
            {
                if (__instance == null || __instance.def == null || __instance.def.defName != StoneGolemDef) return;
                if (__instance.Faction != Faction.OfPlayer || !__instance.Spawned || __instance.Map == null) return;
                if (__instance.Dead || __instance.Downed) return;
                if (__instance.stances?.stunner != null && __instance.stances.stunner.Stunned) return;

                Pawn attacker = dinfo.Instigator as Pawn;
                if (attacker == null || attacker == __instance || !attacker.Spawned) return;
                DamageDef def = dinfo.Def;
                if (def == null || def.isRanged || def.isExplosive || def.execution) return;
                if (dinfo.Weapon == null && dinfo.WeaponBodyPartGroup == null) return; // not a melee blow

                float from = dinfo.Angle + 180f;
                if (Mathf.Abs(Mathf.DeltaAngle(__instance.Rotation.AsAngle, from)) > FrontAngle / 2f) return;
                float brandParry = VmmParryCompat.HediffOffset(__instance, VmmParryCompat.ParryStat);
                if (!Rand.Chance(Chance + brandParry)) return;

                float reduced = dinfo.Amount * Mathf.Max(0f, 1f - DamageReduction);
                dinfo.SetAmount(reduced);
                if (reduced <= 0f) absorbed = true;

                string text = VmmParryCompat.Text("VMM_MoteText_Parry", "TM_GolemParryText".Translate());
                MoteMaker.ThrowText(__instance.DrawPos, __instance.Map, text, 3f);
                FleckMaker.ThrowMicroSparks(__instance.DrawPos, __instance.Map);

                VmmParryCompat.LogEvent(__instance, attacker, "VMM_Melee_Parried");

                TryCounter(__instance, attacker);
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("golem-parry", "Stone golem parry failed; hits land as normal.", e);
            }
        }

        private static void TryCounter(Pawn golem, Pawn attacker)
        {
            try
            {
                if (attacker.Dead || attacker.Downed || golem.stances == null) return;
                int now = Find.TickManager.TicksGame;
                if (lastCounter.TryGetValue(golem.thingIDNumber, out int last) && now - last < CounterCooldownTicks) return;
                float chance = CounterChance + VmmParryCompat.HediffOffset(golem, VmmParryCompat.CounterStat);
                if (!Rand.Chance(chance)) return;

                Verb verb = golem.meleeVerbs?.TryGetMeleeVerb(attacker);
                if (!(verb is Verb_MeleeAttack) || !verb.CanHitTarget(attacker)) return;

                if (golem.stances.curStance is Stance_Cooldown) golem.stances.CancelBusyStanceHard();
                else golem.stances.CancelBusyStanceSoft();

                VmmParryCompat.LogEvent(golem, attacker, "VMM_Melee_CounterAttack");
                if (verb.TryStartCastOn(attacker, false, false, false, true))
                {
                    lastCounter[golem.thingIDNumber] = now;
                    string text = VmmParryCompat.Text("VMM_MoteText_Counter", "TM_GolemCounterText".Translate());
                    MoteMaker.ThrowText(golem.DrawPos, golem.Map, text, Color.red, 3f);
                }
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("golem-counter", "Stone golem counterattack failed; the parry still applies.", e);
            }
        }
    }
}

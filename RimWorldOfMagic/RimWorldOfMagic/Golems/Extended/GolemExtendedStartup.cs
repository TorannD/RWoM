using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace TorannMagic.Golems.Extended
{
    /// <summary>
    /// Startup for the extended golem features. Hooks into RoM's own golem classes are direct calls in those classes;
    /// only vanilla methods are patched here. Each patch is applied on its own: if one target is missing or changed,
    /// only that feature is switched off (logged once) and the rest keeps working.
    /// </summary>
    [StaticConstructorOnStartup]
    public static class GolemExtendedStartup
    {
        static GolemExtendedStartup()
        {
            Run("dormant golem Health tab", ITab_DormantGolemHealth.Install);
            Run("golem energy core comps", GolemEnergyCore.AddComps);

            Harmony harmony;
            try { harmony = new Harmony("rimworld.torann.tmagic.golems"); }
            catch (Exception e) { GolemLog.ErrorOnce("harmony", "Harmony unavailable; extended golem patches are off.", e); return; }

            TryPatch(harmony, "sleeping golems don't run AI (tick)",
                AccessTools.Method(typeof(Pawn_JobTracker), "JobTrackerTick"),
                prefix: M(typeof(DormantGolemAI), nameof(DormantGolemAI.JobTick_Prefix)));
            TryPatch(harmony, "sleeping golems don't run AI (interval)",
                AccessTools.Method(typeof(Pawn_JobTracker), "JobTrackerTickInterval"),
                prefix: M(typeof(DormantGolemAI), nameof(DormantGolemAI.JobTick_Prefix)));

            TryPatch(harmony, "golem rune bills need a rune carver",
                AccessTools.Method(typeof(Bill), "PawnAllowedToStartAnew", new[] { typeof(Pawn) }),
                postfix: M(typeof(GolemRunePatches), nameof(GolemRunePatches.PawnAllowed_Postfix)));

            TryPatch(harmony, "energy core bill only once",
                AccessTools.Method(typeof(Bill_Production), "ShouldDoNow"),
                postfix: M(typeof(GolemEnergyCore), nameof(GolemEnergyCore.ShouldDoNow_Postfix)));
            bool droppers = false;
            try { droppers = GolemEnergyCore.AnyDropper(); } catch { }
            if (droppers)
                TryPatch(harmony, "wild golems drop energy cores",
                    AccessTools.Method(typeof(Pawn), "Kill"),
                    prefix: M(typeof(GolemEnergyCore), nameof(GolemEnergyCore.Kill_Prefix)),
                    postfix: M(typeof(GolemEnergyCore), nameof(GolemEnergyCore.Kill_Postfix)));

            TryPatch(harmony, "magic sphere attunement",
                AccessTools.Method(typeof(GenRecipe), "MakeRecipeProducts"),
                prefix: M(typeof(SphereAttunePatch), nameof(SphereAttunePatch.Prefix)));
            TryPatch(harmony, "crab hauler caravan capacity",
                AccessTools.Method(typeof(MassUtility), "Capacity"),
                postfix: M(typeof(CarrierCapacity), nameof(CarrierCapacity.Capacity_Postfix)));
            TryPatch(harmony, "stone golem parry",
                AccessTools.Method(typeof(Pawn), "PreApplyDamage"),
                prefix: M(typeof(GolemParry), nameof(GolemParry.Prefix)));

            TryPatch(harmony, "wake sleeping golems for Form/Reform caravan",
                AccessTools.Method(typeof(Dialog_FormCaravan), "PostOpen"),
                prefix: M(typeof(GolemCaravanWake), nameof(GolemCaravanWake.PostOpen_Prefix)));
            TryPatch(harmony, "woken golems go back to sleep after the caravan window",
                AccessTools.Method(typeof(Dialog_FormCaravan), "PostClose"),
                postfix: M(typeof(GolemCaravanWake), nameof(GolemCaravanWake.PostClose_Postfix)));
        }

        private static void Run(string feature, Action a)
        {
            try { a(); }
            catch (Exception e) { GolemLog.ErrorOnce("startup-" + feature, "Could not set up '" + feature + "'. That feature is off.", e); }
        }

        private static HarmonyMethod M(Type t, string name) => new HarmonyMethod(AccessTools.Method(t, name));

        private static void TryPatch(Harmony harmony, string feature, MethodInfo target,
            HarmonyMethod prefix = null, HarmonyMethod postfix = null, HarmonyMethod finalizer = null)
        {
            try
            {
                if (target == null)
                {
                    GolemLog.WarnOnce("missing-" + feature, "Method for '" + feature + "' not found. That feature is off.");
                    return;
                }
                harmony.Patch(target, prefix: prefix, postfix: postfix, finalizer: finalizer);
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("patch-" + feature, "Could not apply '" + feature + "'. That feature is off; the rest of the game is unaffected.", e);
            }
        }
    }
}

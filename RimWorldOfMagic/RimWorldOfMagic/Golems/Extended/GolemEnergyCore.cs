using System;
using System.Collections.Generic;
using RimWorld;
using TorannMagic.Golems;
using Verse;
using Verse.AI;

namespace TorannMagic.Golems.Extended
{
    /// <summary>Marks a RoM golem workstation that has an energy core installed (saved with the workstation).</summary>
    public class CompProperties_GolemEnergyCore : CompProperties
    {
        public float regenFactor = 10f;
        public float capacityFactor = 2f;
        public CompProperties_GolemEnergyCore() { compClass = typeof(CompGolemEnergyCore); }
    }

    public class CompGolemEnergyCore : ThingComp
    {
        public bool installed;
        public float Factor => installed ? ((CompProperties_GolemEnergyCore)props).regenFactor : 1f;
        public float CapacityFactor => installed ? ((CompProperties_GolemEnergyCore)props).capacityFactor : 1f;

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref installed, "dcEnergyCore", false);
        }

        public override string CompInspectStringExtra() =>
            installed ? "DC_EnergyCoreInstalled".Translate(Factor.ToString("0"), CapacityFactor.ToString("0")) : null;
    }

    /// <summary>Sets the core flag on the workstation the bill was done at.</summary>
    public class RecipeWorker_InstallEnergyCore : RecipeWorker
    {
        public override void Notify_IterationCompleted(Pawn billDoer, List<Thing> ingredients)
        {
            base.Notify_IterationCompleted(billDoer, ingredients);
            try
            {
                Thing giver = billDoer?.CurJob?.bill?.billStack?.billGiver as Thing
                              ?? billDoer?.CurJob?.GetTarget(TargetIndex.A).Thing;
                CompGolemEnergyCore comp = giver?.TryGetComp<CompGolemEnergyCore>();
                if (comp == null) return;
                comp.installed = true;
                Messages.Message("DC_EnergyCoreInstalledMsg".Translate(giver.LabelShort), giver, MessageTypeDefOf.PositiveEvent, false);
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("energy-core-install", "Energy core install failed.", e);
            }
        }
    }

    /// <summary>
    /// Put on a non-player golem race ThingDef: it drops a golem energy core when killed.
    /// RoM's own golems don't have it; mod folders (v1.6/Mods/...) add it to other mods' wild golems.
    /// </summary>
    public class GolemEnergyCoreDropExtension : DefModExtension
    {
    }

    public static class GolemEnergyCore
    {

        /// Adds the core comp to every RoM golem workstation (anything with a golem energy handler).
        public static void AddComps()
        {
            foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                if (def.comps == null) continue;
                bool energy = false, has = false;
                foreach (CompProperties c in def.comps)
                {
                    if (c is CompProperties_GolemEnergyHandler) energy = true;
                    if (c is CompProperties_GolemEnergyCore) has = true;
                }
                if (energy && !has) def.comps.Add(new CompProperties_GolemEnergyCore());
                if (energy) AddInstallBill(def);
            }
        }

        /// The install bill (and crafter work) on every golem workstation, so new golems (ghost, magic sphere, other mods) get it too.
        private static void AddInstallBill(ThingDef station)
        {
            try
            {
                RecipeDef recipe = DefDatabase<RecipeDef>.GetNamedSilentFail("DC_InstallGolemEnergyCore");
                if (recipe == null) return;
                if (recipe.recipeUsers == null) recipe.recipeUsers = new List<ThingDef>();
                if (!recipe.recipeUsers.Contains(station))
                {
                    recipe.recipeUsers.Add(station);
                    HarmonyLib.AccessTools.Field(typeof(ThingDef), "allRecipesCached")?.SetValue(station, null);
                }
                WorkGiverDef wg = DefDatabase<WorkGiverDef>.GetNamedSilentFail("DoBillsGolemBuilding");
                if (wg?.fixedBillGiverDefs != null && !wg.fixedBillGiverDefs.Contains(station))
                    wg.fixedBillGiverDefs.Add(station);
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("energy-core-bill-" + station?.defName, "Could not add the energy core bill to " + station?.defName + ".", e);
            }
        }

        // Called from the CompGolemEnergyHandler.ChargePerHour getter
        public static void ModifyChargePerHour(ThingComp __instance, ref float __result)
        {
            try
            {
                CompGolemEnergyCore core = __instance?.parent?.GetComp<CompGolemEnergyCore>();
                if (core != null && core.installed) __result *= core.Factor;
                Map map = __instance?.parent?.Map;
                if (map != null) __result *= GolemRechargeBoost.FactorFor(map);
            }
            catch { }
        }

        // Called from the CompGolemEnergyHandler.StoredEnergyMax getter (the golem copies this as its max energy when it wakes)
        public static void ModifyStoredEnergyMax(ThingComp __instance, ref float __result)
        {
            try
            {
                CompGolemEnergyCore core = __instance?.parent?.GetComp<CompGolemEnergyCore>();
                if (core != null && core.installed) __result *= core.CapacityFactor;
            }
            catch { }
        }

        // Bill.ShouldDoNow: the install bill stops once the workstation has a core.
        public static void ShouldDoNow_Postfix(Bill __instance, ref bool __result)
        {
            try
            {
                if (!__result || __instance?.recipe?.defName != "DC_InstallGolemEnergyCore") return;
                if ((__instance.billStack?.billGiver as Thing)?.TryGetComp<CompGolemEnergyCore>()?.installed == true)
                    __result = false;
            }
            catch { }
        }

        /// <summary>True if any loaded race has GolemEnergyCoreDropExtension; the Pawn.Kill patch is applied only then.</summary>
        public static bool AnyDropper()
        {
            foreach (ThingDef d in DefDatabase<ThingDef>.AllDefs)
                if (d.race != null && d.HasModExtension<GolemEnergyCoreDropExtension>()) return true;
            return false;
        }

        // Pawn.Kill: wild golems (races with GolemEnergyCoreDropExtension) drop an energy core.
        public static void Kill_Prefix(Pawn __instance, out (Map map, IntVec3 pos) __state)
        {
            __state = (null, IntVec3.Invalid);
            try
            {
                if (__instance?.def == null || !__instance.def.HasModExtension<GolemEnergyCoreDropExtension>()) return;
                if (__instance.Dead || __instance.Faction == Faction.OfPlayer) return;
                __state = (__instance.MapHeld, __instance.PositionHeld);
            }
            catch { }
        }

        public static void Kill_Postfix(Pawn __instance, (Map map, IntVec3 pos) __state)
        {
            try
            {
                if (__state.map == null || !__state.pos.IsValid || !__instance.Dead) return;
                ThingDef coreDef = DefDatabase<ThingDef>.GetNamedSilentFail("DC_GolemEnergyCore");
                if (coreDef == null) return;
                Thing core = ThingMaker.MakeThing(coreDef);
                GenPlace.TryPlaceThing(core, __state.pos, __state.map, ThingPlaceMode.Near);
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("energy-core-drop", "Wild golem energy core drop failed.", e);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using TorannMagic;
using TorannMagic.Golems;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace TorannMagic.Golems.Extended
{
    /// <summary>
    /// Opening Form / Reform caravan wakes every sleeping RoM golem on that map at once (skipping RoM's
    /// few-second wake-up), so they appear in the caravan's pawn list. Golems that can't activate by RoM's
    /// rules (switched off, pending bills, too little energy) stay asleep. When the window closes, woken
    /// golems that were not taken along go back to sleep. Any error leaves that golem as it was (logged once).
    /// </summary>
    public static class GolemCaravanWake
    {
        private static readonly MethodInfo InitMethod = AccessTools.Method(typeof(CompGolem), "Initialize");
        private static readonly FieldInfo InitializedField = AccessTools.Field(typeof(CompGolem), "initialized");
        private static readonly AccessTools.FieldRef<Dialog_FormCaravan, Map> MapRef = AccessTools.FieldRefAccess<Dialog_FormCaravan, Map>("map");
        private static readonly AccessTools.FieldRef<Dialog_FormCaravan, bool> OpenedRef = AccessTools.FieldRefAccess<Dialog_FormCaravan, bool>("thisWindowInstanceEverOpened");

        private static readonly List<Pawn> woken = new List<Pawn>();

        public static void PostOpen_Prefix(Dialog_FormCaravan __instance)
        {
            try
            {
                if (OpenedRef(__instance)) return; // only on first open, before the pawn list is built
                Map map = MapRef(__instance);
                if (map == null || InitMethod == null || InitializedField == null) return;
                woken.Clear();
                foreach (Building b in map.listerBuildings.allBuildingsColonist.ToArray())
                {
                    if (!(b is Building_TMGolemBase ws) || !ws.Spawned) continue;
                    try
                    {
                        Pawn g = WakeNow(ws);
                        if (g != null) woken.Add(g);
                    }
                    catch (Exception e) { GolemLog.ErrorOnce("caravan-wake-" + b.ThingID, "Could not wake " + b.LabelShort + " for the caravan; it stays asleep.", e); }
                }
                if (woken.Count > 0)
                    Messages.Message("DC_GolemCaravanWoke".Translate(woken.Count), MessageTypeDefOf.NeutralEvent, false);
            }
            catch (Exception e) { GolemLog.ErrorOnce("caravan-wake", "Waking golems for the caravan failed; sleeping golems stay asleep.", e); }
        }

        private static Pawn WakeNow(Building_TMGolemBase ws)
        {
            CompGolem pre = ws.GolemComp;
            if (ws.GolemPawn == null || pre == null || ws.GolemDef == null) return null;
            CompFlickable flick = ws.GetComp<CompFlickable>();
            if (flick != null && !flick.SwitchIsOn) return null;
            if (ws.Energy == null || ws.Energy.StoredEnergyPct < ws.GolemDef.minimumEnergyPctToActivate) return null;
            if (!ws.CanActivate(out _)) return null;

            ws.activating = false;
            Pawn g = ws.SpawnGolem();
            if (g == null || !g.Spawned) return null;
            CompGolem comp = g.TryGetComp<CompGolem>();
            if (comp != null && !(bool)InitializedField.GetValue(comp) && comp.InnerWorkstation != null)
            {
                InitMethod.Invoke(comp, null);   // what RoM does on the golem's first tick: pull the workstation inside
                InitializedField.SetValue(comp, true);
            }
            return g;
        }

        private static readonly HashSet<string> warnedDormant = new HashSet<string>();

        /// <summary>
        /// A golem that goes dormant while in a forming caravan is no longer spawned, and vanilla waits for every lord pawn,
        /// so the caravan stalls. Only warn the player (once per golem per caravan); nothing is removed or forced.
        /// </summary>
        public static void WarnDormantInCaravans(Map map)
        {
            if (map?.lordManager?.lords == null) return;
            foreach (Lord lord in map.lordManager.lords)
            {
                if (!(lord?.LordJob is LordJob_FormAndSendCaravan) || lord.ownedPawns == null) continue;
                foreach (Pawn p in lord.ownedPawns)
                {
                    if (!(p is TMPawnGolem) || p.Spawned || p.Dead) continue;
                    var ws = p.ParentHolder as Building_TMGolemBase ?? (p.ParentHolder as ThingOwner)?.Owner as Building_TMGolemBase;
                    if (ws == null) continue;
                    if (!warnedDormant.Add(lord.loadID + ":" + p.thingIDNumber)) continue;
                    Messages.Message("DC_GolemCaravanWaitingDormant".Translate(p.LabelShort), new LookTargets(ws), MessageTypeDefOf.CautionInput, false);
                }
            }
        }

        public static void PostClose_Postfix(Dialog_FormCaravan __instance)
        {
            try
            {
                foreach (Pawn g in woken)
                {
                    try
                    {
                        if (g == null || g.Dead || !g.Spawned || g.Downed || g.Drafted || g.GetLord() != null) continue; // gone with the caravan / joined it
                        CompGolem comp = g.TryGetComp<CompGolem>();
                        if (comp == null || comp.shouldDespawn) continue;
                        SendToRest(g, comp);
                    }
                    catch (Exception e) { GolemLog.ErrorOnce("caravan-wake-rest-" + g?.ThingID, "Could not send a woken golem back to sleep; it stays awake.", e); }
                }
            }
            catch (Exception e) { GolemLog.ErrorOnce("caravan-wake-close", "Sending woken golems back to sleep failed.", e); }
            finally { woken.Clear(); }
        }

        public static void SendToRest(Pawn p, CompGolem comp)
        {
            Map map = p.Map;
            comp.shouldDespawn = true;
            if (comp.dormantMap == map && comp.dormantPosition.IsValid && comp.dormantPosition.InBounds(map)
                && comp.dormantPosition.Walkable(map) && comp.dormantPosition.Standable(map)
                && p.CanReach(comp.dormantPosition, PathEndMode.OnCell, Danger.Deadly))
            {
                Job go = JobMaker.MakeJob(JobDefOf.Goto, comp.dormantPosition);
                go.locomotionUrgency = LocomotionUrgency.Walk;
                p.jobs.StartJob(go, JobCondition.InterruptForced);
            }
            else comp.despawnNow = true;
        }
    }
}

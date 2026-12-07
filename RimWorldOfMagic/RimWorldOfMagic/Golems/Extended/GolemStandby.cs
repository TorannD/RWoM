using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using TorannMagic;
using TorannMagic.Golems;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace TorannMagic.Golems.Extended
{
    /// <summary>
    /// "Rest when idle" for RoM golems. A golem with it on:
    ///  - sleeps in its workstation (recharging) whenever nothing needs it;
    ///  - wakes when its golemancer drafts (needs "follows master" + "only when drafted"),
    ///    or when the golemancer is forming a caravan on that map (then joins that caravan);
    ///  - still wakes on enemies inside its threat range (RoM's own rule);
    ///  - goes back to sleep after 10 s with no enemy in range, golemancer undrafted, not drafted itself
    ///    and not in a caravan / lord.
    /// Turning it on also stops the "wake when charged" rule (awaken minimum set to the lowest value).
    /// Ghost and magic sphere start with it on, threat range 0, follows master + only when drafted.
    /// Any error skips that golem for the check (logged once); RoM's behaviour stays as is.
    /// </summary>
    public class GolemStandbyState : GameComponent
    {
        public const int CheckTicks = 60;
        public const int IdleTicks = 600;

        private HashSet<string> on = new HashSet<string>();
        private HashSet<string> defaulted = new HashSet<string>();
        /// <summary>Wake threshold each golem had before rest-when-idle forced it to 10%; put back when turned off.</summary>
        private Dictionary<string, float> savedAwaken = new Dictionary<string, float>();
        public const float IdleAwaken = 0.1f;
        /// <summary>RoM's own default, used when the old value was never recorded (turned on before this was added).</summary>
        public const float RomDefaultAwaken = 1f;
        private readonly Dictionary<int, int> idleSince = new Dictionary<int, int>();
        private readonly HashSet<int> sentToRest = new HashSet<int>();

        private static readonly HashSet<string> CompanionRaces = new HashSet<string> { "DC_GhostGolem", "DC_MagicSphereGolem" };

        public GolemStandbyState(Game game) { }

        public static GolemStandbyState Get() => Current.Game?.GetComponent<GolemStandbyState>();

        public bool IsOn(Pawn golem) => golem != null && on.Contains(golem.ThingID);

        public void Set(Pawn golem, bool value, CompGolem comp)
        {
            if (golem == null) return;
            if (value)
            {
                on.Add(golem.ThingID);
                ForceIdleAwaken(golem, comp);
            }
            else
            {
                on.Remove(golem.ThingID);
                RestoreAwaken(golem, comp);
            }
        }

        /// <summary>Lowers the wake threshold to 10%, remembering the golem's own value first.</summary>
        private void ForceIdleAwaken(Pawn golem, CompGolem comp)
        {
            if (golem == null || comp == null || comp.energyPctShouldAwaken <= IdleAwaken) return;
            if (!savedAwaken.ContainsKey(golem.ThingID)) savedAwaken[golem.ThingID] = comp.energyPctShouldAwaken;
            comp.energyPctShouldAwaken = IdleAwaken;
        }

        /// <summary>Rest-when-idle turned off: give the golem back the wake threshold it had before.</summary>
        private void RestoreAwaken(Pawn golem, CompGolem comp)
        {
            try
            {
                if (golem == null) return;
                bool had = savedAwaken.TryGetValue(golem.ThingID, out float old);
                savedAwaken.Remove(golem.ThingID);
                if (comp == null || comp.energyPctShouldAwaken > IdleAwaken + 0.001f) return; // player already changed it
                comp.energyPctShouldAwaken = had ? old : RomDefaultAwaken;
            }
            catch (Exception e) { GolemLog.ErrorOnce("golem-standby-restore", "Restoring the golem's wake threshold failed; it stays at 10%.", e); }
        }

        private void ApplyDefaults(Pawn golem, CompGolem comp)
        {
            if (golem == null || comp == null || defaulted.Contains(golem.ThingID)) return;
            defaulted.Add(golem.ThingID);
            if (!CompanionRaces.Contains(golem.def.defName)) return;
            comp.threatRange = 0f;
            comp.followsMaster = true;
            comp.followsMasterDrafted = true;
            Set(golem, true, comp);
        }

        /// <summary>The golemancer wants this golem awake: drafted here, or forming a caravan here.</summary>
        public static bool MasterCalls(CompGolem comp, Map map)
        {
            if (comp == null || !comp.followsMaster || !comp.followsMasterDrafted) return false;
            Pawn m = comp.pawnMaster;
            if (m == null || m.Dead || !m.Spawned || m.Map != map) return false;
            return m.Drafted || MasterCaravanLord(m) != null;
        }

        private static Lord MasterCaravanLord(Pawn m)
        {
            Lord l = m?.GetLord();
            return l?.LordJob is LordJob_FormAndSendCaravan ? l : null;
        }

        public override void GameComponentTick()
        {
            if (on.Count == 0 && Find.TickManager.TicksGame % 600 != 0) return; // still pick up new companions now and then
            if (Find.TickManager.TicksGame % CheckTicks != 0) return;
            List<Map> maps = Find.Maps;
            for (int i = 0; i < maps.Count; i++)
            {
                try { CheckMap(maps[i]); }
                catch (Exception e) { GolemLog.ErrorOnce("golem-standby-map", "Golem rest-when-idle check failed; skipped.", e); }
            }
        }

        private void CheckMap(Map map)
        {
            int now = Find.TickManager.TicksGame;

            try { GolemCaravanWake.WarnDormantInCaravans(map); }
            catch (Exception e) { GolemLog.ErrorOnce("golem-caravan-drop", "Checking forming caravans for dormant golems failed; no warning shown.", e); }

            // dormant golems: wake when called
            foreach (Building b in map.listerBuildings.allBuildingsColonist.ToList())
            {
                if (!(b is Building_TMGolemBase ws)) continue;
                try
                {
                    Pawn g = ws.GolemPawn;
                    CompGolem comp = ws.GolemComp;
                    if (g == null || comp == null) continue;
                    ApplyDefaults(g, comp);
                    if (!IsOn(g)) continue;
                    ForceIdleAwaken(g, comp);
                    if (ws.activating || !MasterCalls(comp, map)) continue;
                    CompFlickable flick = ws.GetComp<CompFlickable>();
                    if (flick != null && !flick.SwitchIsOn) continue;
                    if (ws.GolemDef != null && ws.Energy != null && ws.Energy.StoredEnergyPct < ws.GolemDef.minimumEnergyPctToActivate) continue;
                    if (!ws.CanActivate(out _)) continue;
                    ws.activating = true;
                }
                catch (Exception e) { GolemLog.ErrorOnce("golem-standby-wake-" + b.ThingID, "Golem rest-when-idle wake check failed for " + b.LabelShort + "; skipped.", e); }
            }

            // awake golems: join the golemancer's caravan, or go to sleep when idle
            foreach (Pawn p in map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).ToList())
            {
                if (!(p is TMPawnGolem)) continue;
                try
                {
                    CompGolem comp = p.TryGetComp<CompGolem>();
                    if (comp == null) continue;
                    ApplyDefaults(p, comp);
                    if (!IsOn(p)) { idleSince.Remove(p.thingIDNumber); continue; }

                    TryJoinCaravan(p, comp);

                    if (StayUp(p, comp))
                    {
                        idleSince.Remove(p.thingIDNumber);
                        if (sentToRest.Remove(p.thingIDNumber) && comp.shouldDespawn)
                        {
                            // called back while walking home: cancel the rest
                            comp.shouldDespawn = false;
                            comp.despawnNow = false;
                            if (p.CurJobDef == JobDefOf.Goto) p.jobs.EndCurrentJob(JobCondition.InterruptForced);
                        }
                        continue;
                    }
                    if (comp.shouldDespawn) continue; // already heading to rest
                    if (!idleSince.TryGetValue(p.thingIDNumber, out int since)) { idleSince[p.thingIDNumber] = now; continue; }
                    if (now - since < IdleTicks) continue;
                    idleSince.Remove(p.thingIDNumber);
                    GoRest(p, comp);
                }
                catch (Exception e) { GolemLog.ErrorOnce("golem-standby-" + p.ThingID, "Golem rest-when-idle failed for " + p.LabelShort + "; skipped.", e); }
            }
        }

        private static void TryJoinCaravan(Pawn p, CompGolem comp)
        {
            if (!comp.followsMaster || !comp.followsMasterDrafted || p.Downed || p.GetLord() != null) return;
            Lord l = MasterCaravanLord(comp.pawnMaster);
            if (l == null || comp.pawnMaster.Map != p.Map) return;
            CaravanFormingUtility.LateJoinFormingCaravan(p, l);
        }

        private static bool StayUp(Pawn p, CompGolem comp)
        {
            if (p.Drafted || p.Downed || p.IsBurning() || p.GetLord() != null) return true;
            if (p.CurJob != null && p.CurJob.playerForced) return true;
            if (MasterCalls(comp, p.Map)) return true;
            if (p.mindState != null && Find.TickManager.TicksGame - p.mindState.lastHarmTick < 300) return true;
            if (comp.threatRange > 0f)
            {
                if (comp.ActiveThreat != null) return true;
                Pawn enemy = TM_Calc.FindNearbyEnemy(p, Mathf.RoundToInt(comp.threatRange));
                if (enemy != null && comp.TargetIsValid(p, enemy)) return true;
            }
            return false;
        }

        private void GoRest(Pawn p, CompGolem comp)
        {
            Map map = p.Map;
            sentToRest.Add(p.thingIDNumber);
            comp.shouldDespawn = true;
            if (comp.dormantMap == map && comp.dormantPosition.IsValid && comp.dormantPosition.InBounds(map)
                && comp.dormantPosition.Walkable(map) && comp.dormantPosition.Standable(map)
                && p.CanReach(comp.dormantPosition, PathEndMode.OnCell, Danger.Deadly))
            {
                Job go = JobMaker.MakeJob(JobDefOf.Goto, comp.dormantPosition);
                go.locomotionUrgency = LocomotionUrgency.Walk;
                p.jobs.StartJob(go, JobCondition.InterruptForced);
            }
            else
            {
                comp.despawnNow = true; // rest where it stands (e.g. on a caravan map)
                if (!map.IsPlayerHome)
                    Messages.Message("DC_GolemRestAway".Translate(p.LabelShort), new LookTargets(p.Position, map), MessageTypeDefOf.CautionInput, false);
            }
        }

        public override void ExposeData()
        {
            Scribe_Collections.Look(ref on, "dcGolemRestIdle", LookMode.Value);
            Scribe_Collections.Look(ref defaulted, "dcGolemRestIdleDefaulted", LookMode.Value);
            Scribe_Collections.Look(ref savedAwaken, "dcGolemRestIdleSavedAwaken", LookMode.Value, LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (on == null) on = new HashSet<string>();
                if (defaulted == null) defaulted = new HashSet<string>();
                if (savedAwaken == null) savedAwaken = new Dictionary<string, float>();
            }
        }
    }

    public static class GolemStandbyGizmos
    {
        private static Command_Toggle Make(Pawn golem, CompGolem comp)
        {
            return new Command_Toggle
            {
                defaultLabel = "DC_GolemRestIdle".Translate(),
                defaultDesc = "DC_GolemRestIdleDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("UI/Commands/Sleep", false)
                       ?? ContentFinder<Texture2D>.Get("UI/Commands/DraftOff", false) ?? BaseContent.BadTex,
                isActive = () => GolemStandbyState.Get()?.IsOn(golem) ?? false,
                toggleAction = () =>
                {
                    var s = GolemStandbyState.Get();
                    s?.Set(golem, !s.IsOn(golem), comp);
                },
            };
        }

        public static void AddPawnGizmos(TMPawnGolem __instance, ref IEnumerable<Gizmo> __result)
        {
            try
            {
                if (__instance == null || __instance.Faction != Faction.OfPlayer) return;
                CompGolem comp = __instance.TryGetComp<CompGolem>();
                if (comp == null || GolemStandbyState.Get() == null) return;
                __result = new Gizmo[] { new Gizmo_GolemEnergy(comp) }.Concat(__result).Concat(new Gizmo[] { Make(__instance, comp) });
            }
            catch (Exception e) { GolemLog.ErrorOnce("golem-standby-gizmo", "Rest-when-idle button failed; it is hidden.", e); }
        }

        public static void AddWorkstationGizmos(Building_TMGolemBase __instance, ref IEnumerable<Gizmo> __result)
        {
            try
            {
                if (__instance == null || __instance.Faction != Faction.OfPlayer) return;
                Pawn g = __instance.GolemPawn;
                CompGolem comp = __instance.GolemComp;
                if (g == null || comp == null || GolemStandbyState.Get() == null) return;
                __result = __result.Concat(new Gizmo[] { Make(g, comp) });
            }
            catch (Exception e) { GolemLog.ErrorOnce("golem-standby-gizmo-ws", "Rest-when-idle button on the workstation failed; it is hidden.", e); }
        }
    }
}

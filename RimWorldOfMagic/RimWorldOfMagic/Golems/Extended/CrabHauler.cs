using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using TorannMagic.Golems;
using TorannMagic.TMDefs;
using Verse;
using Verse.AI;

namespace TorannMagic.Golems.Extended
{
    /// <summary>Raises a race's caravan / inventory mass capacity (vanilla: body size x 35 kg).</summary>
    public class CarrierExtension : DefModExtension
    {
        public float massCapacity = 0f;
    }

    public static class CarrierCapacity
    {
        public static void Capacity_Postfix(Pawn p, StringBuilder explanation, ref float __result)
        {
            try
            {
                if (p?.def == null) return;
                CarrierExtension ext = p.def.GetModExtension<CarrierExtension>();
                if (ext == null) return;
                if (CompCrabPylon.HasPylon(p)) { __result = 0f; return; }
                if (__result <= 0f || ext.massCapacity <= __result) return;
                __result = ext.massCapacity;
                explanation?.Append(" -> " + ext.massCapacity.ToStringMassOffset() + " (" + p.def.label + ")");
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("carrier-capacity", "Crab hauler capacity failed; vanilla capacity used.", e);
            }
        }
    }

    /// <summary>Think-tree gate: satisfied when the crab carries a pylon (use invert to gate hauling).</summary>
    public class ThinkNode_ConditionalCrabPylon : ThinkNode_Conditional
    {
        protected override bool Satisfied(Pawn pawn)
        {
            try { return CompCrabPylon.HasPylon(pawn); }
            catch { return false; }
        }
    }

    public class CompProperties_CrabPylon : CompProperties
    {
        public string upgradeDef = "DC_Crab_Pylon";
        public float radius = 9f;
        public int intervalTicks = 250;
        public float transferPerPulse = 20f;   // per golem / workstation, per pulse
        public float reserveFraction = 0.25f;  // keeps this much of its own energy to walk home
        public CompProperties_CrabPylon() { compClass = typeof(CompCrabPylon); }
    }

    /// <summary>
    /// Pylon carapace: while installed, the crab drops its inventory, stops hauling and tops up the energy
    /// of player RoM golems (awake) and golem workstations (dormant) within radius, paid from its own energy.
    /// Any error disables only this aura.
    /// </summary>
    public class CompCrabPylon : ThingComp
    {
        private bool followSet;
        private float lastGiven;
        private TM_GolemUpgradeDef pylonDef;
        private bool pylonDefResolved;

        public CompProperties_CrabPylon Props => (CompProperties_CrabPylon)props;

        public static bool HasPylon(Pawn p)
        {
            CompCrabPylon c = p?.TryGetComp<CompCrabPylon>();
            return c != null && c.Active;
        }

        public bool Active
        {
            get
            {
                if (!pylonDefResolved)
                {
                    pylonDef = DefDatabase<TM_GolemUpgradeDef>.GetNamedSilentFail(Props.upgradeDef);
                    pylonDefResolved = true;
                }
                if (pylonDef == null) return false;
                CompGolem g = parent.TryGetComp<CompGolem>();
                List<TM_GolemUpgrade> ups = g?.Upgrades;
                if (ups == null) return false;
                for (int i = 0; i < ups.Count; i++)
                    if (ups[i].golemUpgradeDef == pylonDef && ups[i].currentLevel > 0) return true;
                return false;
            }
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref followSet, "dcPylonFollowSet", false);
        }

        public override void CompTick()
        {
            if (!parent.IsHashIntervalTick(Props.intervalTicks)) return;
            try { Pulse(); }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("crab-pylon", "Crab pylon aura failed; it is off for this crab.", e);
            }
        }

        private void Pulse()
        {
            lastGiven = 0f;
            Pawn crab = parent as Pawn;
            if (crab == null || !crab.Spawned || crab.Dead || crab.Downed || crab.Faction != Faction.OfPlayer) return;
            if (!Active) return;
            CompGolem golem = crab.TryGetComp<CompGolem>();
            if (golem == null) return;

            if (!followSet) { golem.followsMaster = true; followSet = true; }
            if (crab.inventory != null && crab.inventory.innerContainer.Count > 0) crab.inventory.DropAllNearPawn(crab.Position);

            Need_GolemEnergy own = golem.Energy;
            if (own == null) return;
            float available = own.CurLevel - own.MaxLevel * Props.reserveFraction;
            if (available <= 1f) return;
            Map map = crab.Map;
            float r2 = Props.radius * Props.radius;

            IReadOnlyList<Pawn> pawns = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer);
            for (int i = 0; i < pawns.Count && available > 1f; i++)
            {
                Pawn p = pawns[i];
                if (p == crab || p.Dead || (p.Position - crab.Position).LengthHorizontalSquared > r2) continue;
                Need_GolemEnergy e = p.TryGetComp<CompGolem>()?.Energy;
                if (e == null) continue;
                float give = Math.Min(Props.transferPerPulse, Math.Min(e.MaxLevel - e.CurLevel, available));
                if (give < 1f) continue;
                e.CurLevel += give;
                available -= give;
                lastGiven += give;
            }

            List<Building> buildings = map.listerBuildings.allBuildingsColonist;
            for (int i = 0; i < buildings.Count && available > 1f; i++)
            {
                if (!(buildings[i] is Building_TMGolemBase ws)) continue;
                if ((ws.Position - crab.Position).LengthHorizontalSquared > r2) continue;
                CompGolemEnergyHandler h = ws.TryGetComp<CompGolemEnergyHandler>();
                if (h == null) continue;
                float give = Math.Min(Props.transferPerPulse, Math.Min(h.StoredEnergyMax - h.StoredEnergy, available));
                if (give < 1f) continue;
                h.AddEnergyFlat(give);
                available -= give;
                lastGiven += give;
            }

            if (lastGiven > 0f)
            {
                own.CurLevel -= lastGiven;
                FleckMaker.ThrowLightningGlow(crab.DrawPos, map, 1.2f);
            }
        }

        public override string CompInspectStringExtra()
        {
            try
            {
                if (!(parent is Pawn p) || !p.Spawned || !Active) return null;
                return "DC_CrabPylonInspect".Translate(Props.radius.ToString("0"), lastGiven.ToString("0"));
            }
            catch { return null; }
        }
    }
}

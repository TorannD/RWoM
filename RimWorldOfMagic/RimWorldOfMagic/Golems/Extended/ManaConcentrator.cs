using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace TorannMagic.Golems.Extended
{
    public class CompProperties_GolemRechargeBoost : CompProperties
    {
        public float bonus = 0.5f;   // +50% recharge per active device
        public int maxPerMap = 2;    // only this many count on one map
        public CompProperties_GolemRechargeBoost() { compClass = typeof(CompGolemRechargeBoost); }
    }

    /// <summary>Mana concentrator: boosts recharge of all golem workstations on its map (capped per map).</summary>
    public class CompGolemRechargeBoost : ThingComp
    {
        public CompProperties_GolemRechargeBoost Props => (CompProperties_GolemRechargeBoost)props;

        public bool Active => GolemRechargeBoost.IsActive(this);

        public override string CompInspectStringExtra()
        {
            try
            {
                if (parent?.Map == null) return null;
                if (!Active) return "DC_ConcentratorInactive".Translate(Props.maxPerMap);
                float f = GolemRechargeBoost.FactorFor(parent.Map);
                return "DC_ConcentratorActive".Translate(((f - 1f) * 100f).ToString("0"));
            }
            catch { return null; }
        }
    }

    public static class GolemRechargeBoost
    {
        private class Entry { public int tick = -99999; public float factor = 1f; public HashSet<int> active = new HashSet<int>(); }
        private static readonly Dictionary<int, Entry> cache = new Dictionary<int, Entry>();
        private const int RefreshTicks = 250;

        private static Entry Get(Map map)
        {
            int now = Find.TickManager?.TicksGame ?? 0;
            if (!cache.TryGetValue(map.uniqueID, out Entry e))
            {
                e = new Entry();
                cache[map.uniqueID] = e;
            }
            if (now - e.tick < RefreshTicks && now >= e.tick) return e;
            e.tick = now;
            e.factor = 1f;
            e.active.Clear();

            var devices = new List<CompGolemRechargeBoost>();
            List<Building> all = map.listerBuildings.allBuildingsColonist;
            for (int i = 0; i < all.Count; i++)
            {
                Building b = all[i];
                if (b == null || !b.Spawned || b.IsBrokenDown()) continue;
                CompGolemRechargeBoost c = b.GetComp<CompGolemRechargeBoost>();
                if (c != null) devices.Add(c);
            }
            devices.SortBy(c => c.parent.thingIDNumber);   // oldest ones stay active
            int max = devices.Count > 0 ? Math.Max(0, devices[0].Props.maxPerMap) : 0;
            for (int i = 0; i < devices.Count && i < max; i++)
            {
                e.active.Add(devices[i].parent.thingIDNumber);
                e.factor += devices[i].Props.bonus;
            }
            return e;
        }

        public static float FactorFor(Map map)
        {
            if (map == null) return 1f;
            try { return Get(map).factor; }
            catch (Exception ex)
            {
                GolemLog.ErrorOnce("mana-concentrator", "Mana concentrator bonus failed; golems recharge at normal speed.", ex);
                return 1f;
            }
        }

        public static bool IsActive(CompGolemRechargeBoost c)
        {
            Map map = c?.parent?.Map;
            if (map == null) return false;
            try { return Get(map).active.Contains(c.parent.thingIDNumber); }
            catch { return false; }
        }
    }
}

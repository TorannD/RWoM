using System;
using System.Collections.Generic;
using RimWorld;
using TorannMagic.Golems;
using UnityEngine;
using Verse;

namespace TorannMagic.Golems.Extended
{
    /// <summary>
    /// Health tab on golem workstations, shown only while the golem sleeps inside (RoM shows no Health tab then).
    /// Read-only: no operations, no bills. Hidden while the golem is awake (it has its own tab then).
    /// </summary>
    public class ITab_DormantGolemHealth : ITab
    {
        public ITab_DormantGolemHealth()
        {
            size = new Vector2(630f, 430f);
            labelKey = "TabHealth";
        }

        private Pawn Golem
        {
            get
            {
                try { return (SelThing as Building_TMGolemBase)?.GolemPawn; }
                catch { return null; }
            }
        }

        public override bool IsVisible => Golem != null;

        protected override void FillTab()
        {
            try
            {
                Pawn g = Golem;
                if (g?.health == null) return;
                HealthCardUtility.DrawPawnHealthCard(new Rect(Vector2.zero, size), g, false, false, g);
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("dormant-golem-health-tab", "Dormant golem Health tab failed; tab is blank.", e);
            }
        }

        /// <summary>Adds the tab to every golem workstation def. Called once at startup.</summary>
        public static void Install()
        {
            try
            {
                var tab = typeof(ITab_DormantGolemHealth);
                InspectTabBase shared = InspectTabManager.GetSharedInstance(tab);
                foreach (ThingDef d in DefDatabase<ThingDef>.AllDefsListForReading)
                {
                    if (d?.thingClass == null || !typeof(Building_TMGolemBase).IsAssignableFrom(d.thingClass)) continue;
                    if (d.inspectorTabs == null) d.inspectorTabs = new List<Type>();
                    if (!d.inspectorTabs.Contains(tab)) d.inspectorTabs.Add(tab);
                    if (d.inspectorTabsResolved == null) d.inspectorTabsResolved = new List<InspectTabBase>();
                    if (!d.inspectorTabsResolved.Contains(shared)) d.inspectorTabsResolved.Add(shared);
                }
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("dormant-golem-health-install", "Could not add the Health tab to golem workstations; skipped.", e);
            }
        }
    }
}

using System;
using RimWorld;
using TorannMagic.Golems;
using UnityEngine;
using Verse;

namespace TorannMagic.Golems.Extended
{
    /// <summary>Energy bar for an awake RoM golem, shown with its buttons. The line marks its rest threshold.</summary>
    [StaticConstructorOnStartup]
    public class Gizmo_GolemEnergy : Gizmo
    {
        private static readonly Texture2D FullTex = SolidColorMaterials.NewSolidColorTexture(new Color(0.25f, 0.65f, 0.95f));
        private static readonly Texture2D LowTex = SolidColorMaterials.NewSolidColorTexture(new Color(0.9f, 0.45f, 0.15f));
        private static readonly Texture2D EmptyTex = SolidColorMaterials.NewSolidColorTexture(Color.clear);
        private static readonly Texture2D MarkTex = SolidColorMaterials.NewSolidColorTexture(new Color(1f, 1f, 1f, 0.8f));

        private readonly CompGolem comp;

        public Gizmo_GolemEnergy(CompGolem comp)
        {
            this.comp = comp;
            Order = -100f;
        }

        public override float GetWidth(float maxWidth) => 140f;

        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms)
        {
            Rect outer = new Rect(topLeft.x, topLeft.y, GetWidth(maxWidth), 75f);
            Widgets.DrawWindowBackground(outer);
            try
            {
                Need_GolemEnergy e = comp?.Energy;
                if (e == null) return new GizmoResult(GizmoState.Clear);
                Rect inner = outer.ContractedBy(6f);
                float pct = e.CurEnergyPercent;

                Rect title = new Rect(inner.x, inner.y, inner.width, inner.height / 2f);
                Text.Font = GameFont.Tiny;
                Widgets.Label(title, "DC_GolemEnergy".Translate());

                Rect bar = new Rect(inner.x, inner.y + inner.height / 2f, inner.width, inner.height / 2f);
                bool low = pct <= comp.energyPctShouldRest + 0.1f;
                Widgets.FillableBar(bar, pct, low ? LowTex : FullTex, EmptyTex, false);
                float rest = Mathf.Clamp01(comp.energyPctShouldRest);
                if (rest > 0.01f && rest < 0.99f)
                    GUI.DrawTexture(new Rect(bar.x + bar.width * rest - 1f, bar.y, 2f, bar.height), MarkTex);

                Text.Font = GameFont.Small;
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(bar, e.CurLevel.ToString("F0") + " / " + e.MaxLevel.ToString("F0") + " (" + pct.ToStringPercent() + ")");
                Text.Anchor = TextAnchor.UpperLeft;

                TooltipHandler.TipRegion(outer, "DC_GolemEnergyDesc".Translate(comp.energyPctShouldRest.ToStringPercent()));
            }
            catch (Exception ex)
            {
                Text.Anchor = TextAnchor.UpperLeft;
                Text.Font = GameFont.Small;
                GolemLog.ErrorOnce("golem-energy-gizmo", "Golem energy bar failed to draw.", ex);
            }
            return new GizmoResult(GizmoState.Clear);
        }
    }
}

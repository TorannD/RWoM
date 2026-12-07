using System;
using System.Linq;
using RimWorld;
using TorannMagic.Golems;
using UnityEngine;
using Verse;

namespace TorannMagic.Golems.Extended
{
    /// <summary>
    /// "Skills" tab for RoM golems that have work types. Uses the vanilla skill list;
    /// if that ever throws for a golem, falls back to a plain level list. Read-only.
    /// </summary>
    public class ITab_GolemSkills : ITab
    {
        private static bool vanillaFailed;

        public ITab_GolemSkills()
        {
            size = new Vector2(280f, 60f + 27f * Math.Max(12, DefDatabase<SkillDef>.DefCount));
            labelKey = "DC_GolemSkillsTab";
        }

        private TMPawnGolem Golem => SelPawn as TMPawnGolem;

        public override bool IsVisible
        {
            get
            {
                try
                {
                    var g = Golem;
                    var works = g?.GolemDef?.golemWorkTypes;
                    return g != null && g.skills != null && works != null && works.Count > 0;
                }
                catch { return false; }
            }
        }

        protected override void FillTab()
        {
            var g = Golem;
            if (g?.skills == null) return;
            Rect rect = new Rect(0f, 0f, size.x, size.y).ContractedBy(10f);
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(rect.x, rect.y, rect.width, 32f), "Skills".Translate());
            Text.Font = GameFont.Small;
            Rect body = new Rect(rect.x, rect.y + 36f, rect.width, rect.height - 36f);

            if (!vanillaFailed)
            {
                try
                {
                    SkillUI.DrawSkillsOf(g, new Vector2(body.x, body.y), SkillUI.SkillDrawMode.Gameplay, body);
                    return;
                }
                catch (Exception e)
                {
                    vanillaFailed = true;
                    GolemLog.ErrorOnce("golem-skills-tab", "Golem Skills tab: vanilla skill list failed, using a plain list.", e);
                }
            }

            try
            {
                float y = body.y;
                foreach (SkillDef def in DefDatabase<SkillDef>.AllDefs.OrderByDescending(d => d.listOrder))
                {
                    SkillRecord rec = g.skills.GetSkill(def);
                    Rect row = new Rect(body.x, y, body.width, 24f);
                    Widgets.FillableBar(row, Mathf.Clamp01((rec?.Level ?? 0) / 20f), BaseContent.GreyTex, BaseContent.ClearTex, false);
                    Widgets.Label(new Rect(row.x + 6f, row.y, row.width - 40f, row.height), def.skillLabel.CapitalizeFirst());
                    Widgets.Label(new Rect(row.xMax - 30f, row.y, 30f, row.height), (rec?.Level ?? 0).ToString());
                    y += 27f;
                }
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("golem-skills-tab-plain", "Golem Skills tab failed to draw.", e);
            }
        }
    }
}

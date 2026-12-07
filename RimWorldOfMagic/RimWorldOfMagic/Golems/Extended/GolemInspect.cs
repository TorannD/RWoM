using System;
using System.Collections.Generic;
using System.Linq;
using TorannMagic.Golems;
using Verse;

namespace TorannMagic.Golems.Extended
{
    /// <summary>
    /// RoM golems have no Health tab, so list their runes and tattoos on the workstation's info panel.
    /// Read-only; on any error the panel shows RoM's normal text.
    /// </summary>
    public static class GolemInspect
    {
        public static void AppendRunes(Building_TMGolemBase __instance, ref string __result)
        {
            try
            {
                Pawn golem = __instance?.GolemPawn;
                var hediffs = golem?.health?.hediffSet?.hediffs;
                if (hediffs == null) return;
                var runes = new List<string>();
                var tattoos = new List<string>();
                foreach (Hediff h in hediffs)
                {
                    if (h?.def == null) continue;
                    string entry = h.LabelCap + (h.Part != null ? " (" + h.Part.Label + ")" : "");
                    string n = h.def.defName;
                    if (n.IndexOf("tatoo", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("tattoo", StringComparison.OrdinalIgnoreCase) >= 0)
                        tattoos.Add(entry);
                    else if (GolemRuneUtil.RuneDefs.Contains(h.def))
                        runes.Add(entry);
                }
                if (runes.Count == 0 && tattoos.Count == 0) return;
                var lines = new List<string>();
                if (!__result.NullOrEmpty()) lines.Add(__result.TrimEnd());
                if (runes.Count > 0) lines.Add("DC_InspectRunes".Translate(string.Join(", ", runes)));
                if (tattoos.Count > 0) lines.Add("DC_InspectTattoos".Translate(string.Join(", ", tattoos)));
                __result = string.Join("\n", lines);
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("golem-inspect", "Listing golem runes on the workstation failed; RoM's normal info is shown.", e);
            }
        }
    }
}

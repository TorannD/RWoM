using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using TorannMagic.Golems;
using Verse;

namespace TorannMagic.Golems.Extended
{
    /// <summary>
    /// Golem wake-up crash: the golem's work-priority table can be shorter than the list of work types
    /// (a work type added after the table was made, e.g. by another mod), so SetGolemWorkPrioritiesAndSkills threw
    /// every tick, the golem never finished waking, and selecting it then threw too. Called from
    /// TMPawnGolem.SetGolemWorkPrioritiesAndSkills: pads the table with zeros, as the game does when it loads a save.
    /// </summary>
    public static class GolemWorkFix
    {
        private static readonly AccessTools.FieldRef<Pawn_WorkSettings, Pawn> pawnRef =
            AccessTools.FieldRefAccess<Pawn_WorkSettings, Pawn>("pawn");
        private static readonly AccessTools.FieldRef<Pawn_WorkSettings, DefMap<WorkTypeDef, int>> prioritiesRef =
            AccessTools.FieldRefAccess<Pawn_WorkSettings, DefMap<WorkTypeDef, int>>("priorities");
        private static readonly AccessTools.FieldRef<DefMap<WorkTypeDef, int>, List<int>> valuesRef =
            AccessTools.FieldRefAccess<DefMap<WorkTypeDef, int>, List<int>>("values");

        public static void EnsureTableSize(Pawn_WorkSettings workSettings)
        {
            try
            {
                if (workSettings == null || !(pawnRef(workSettings) is TMPawnGolem)) return;
                var map = prioritiesRef(workSettings);
                if (map == null) return;
                var values = valuesRef(map);
                if (values == null) return;
                int need = DefDatabase<WorkTypeDef>.DefCount;
                while (values.Count < need) values.Add(0);
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("golem-work-fix", "Golem work-priority fix failed; RoM's normal behaviour is used.", e);
            }
        }
    }
}

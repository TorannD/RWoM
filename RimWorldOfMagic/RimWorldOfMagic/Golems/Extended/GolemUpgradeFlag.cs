using System;
using TorannMagic;
using TorannMagic.Golems;
using Verse;

namespace TorannMagic.Golems.Extended
{
    /// <summary>
    /// RoM never saves the "remain dormant when upgrading" checkbox (CompGolem.remainDormantWhenUpgrading) and does not
    /// copy it when a golem wakes, so it snaps back to ON after every load / wake. This saves it with the golem comp
    /// and carries it from the workstation to the woken golem. Old saves load as ON (RoM's default).
    /// Any error is logged once and RoM's behaviour stays as it was.
    /// </summary>
    public static class GolemUpgradeFlag
    {
        private const string SaveKey = "dcRemainDormantUpgrading";

        // Called from CompGolem.PostExposeData
        public static void Expose(CompGolem __instance)
        {
            try
            {
                if (__instance == null) return;
                bool value = __instance.remainDormantWhenUpgrading;
                Scribe_Values.Look(ref value, SaveKey, true);
                __instance.remainDormantWhenUpgrading = value;
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("upgrade-flag-save", "Saving 'remain dormant when upgrading' failed; it resets as in RoM.", e);
            }
        }

        // Called from Building_TMGolemBase.SpawnGolem: the woken golem gets the workstation's setting
        public static void CopyToWokenGolem(Building_TMGolemBase __instance, TMPawnSummoned __result)
        {
            try
            {
                CompGolem from = __instance?.GolemComp;
                CompGolem to = (__result as Verse.Pawn)?.TryGetComp<CompGolem>();
                if (from != null && to != null) to.remainDormantWhenUpgrading = from.remainDormantWhenUpgrading;
            }
            catch (Exception e)
            {
                GolemLog.ErrorOnce("upgrade-flag-copy", "Copying 'remain dormant when upgrading' to the woken golem failed.", e);
            }
        }
    }
}

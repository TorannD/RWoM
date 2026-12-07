using System;
using Verse;

namespace TorannMagic.Golems.Extended
{
    /// <summary>
    /// Extension points other mods can set. Defaults keep RoM's own behaviour.
    /// </summary>
    public static class GolemHooks
    {
        /// <summary>
        /// Multiplier for the spell power of the ghost golem's heal and the magic sphere's bolts. Default 1.
        /// An add-on (for example a brand that boosts golem spells) can replace it.
        /// </summary>
        public static Func<Pawn, float> SpellPowerMultiplier = p => 1f;

        public static float SpellPower(Pawn p)
        {
            try { return SpellPowerMultiplier?.Invoke(p) ?? 1f; }
            catch (Exception e) { GolemLog.ErrorOnce("hook-spell-power", "Golem spell power hook failed; using 1.", e); return 1f; }
        }
    }
}

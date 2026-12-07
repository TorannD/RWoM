using System;
using System.Collections.Generic;
using Verse;

namespace TorannMagic.Golems.Extended
{
    /// <summary>Logging for the extended golem features: each key is reported once per game session.</summary>
    public static class GolemLog
    {
        private static readonly HashSet<string> seen = new HashSet<string>();

        public static void WarnOnce(string key, string text)
        {
            if (seen.Add(key)) Log.Warning("[RoM Golems] " + text);
        }

        public static void ErrorOnce(string key, string text, Exception e)
        {
            if (seen.Add(key)) Log.Error("[RoM Golems] " + text + (e != null ? "\n" + e : ""));
        }
    }
}

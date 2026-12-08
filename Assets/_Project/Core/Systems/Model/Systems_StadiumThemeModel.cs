using UnityEngine;

namespace PoFootball.Models
{
    /// <summary>
    /// Deterministic venue archetype and team accent palette for procedural stadium
    /// PCG, MegaLights emitters, and stadium acoustic reverb.
    /// </summary>
    public sealed class Systems_StadiumThemeModel
    {
        public Systems_StadiumArchetype Archetype { get; private set; } = Systems_StadiumArchetype.OpenAir;
        public string VenueName { get; private set; } = "PO STADIUM";
        public Color HomeAccent { get; private set; } = new Color(0.16f, 0.45f, 0.85f, 1f);
        public Color AwayAccent { get; private set; } = new Color(0.82f, 0.25f, 0.20f, 1f);
        public uint Seed { get; private set; } = 1u;

        public void Configure(
            uint seed,
            Systems_StadiumArchetype archetype,
            string venueName,
            Color homeAccent,
            Color awayAccent)
        {
            Seed = seed == 0u ? 1u : seed;
            Archetype = archetype;
            VenueName = string.IsNullOrEmpty(venueName) ? "PO STADIUM" : venueName;
            HomeAccent = homeAccent;
            AwayAccent = awayAccent;
        }
    }
}

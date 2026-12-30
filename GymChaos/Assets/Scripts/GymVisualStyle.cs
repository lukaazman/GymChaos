using System.Collections.Generic;

/// <summary>Display names and the light grade of the game's one visual style.</summary>
public static class GymVisualStyle
{
    /// <summary>Light and grade values: the day/night look (multipliers on the base).</summary>
    public readonly struct Look
    {
        public readonly float Ambient;
        public readonly float Sun;
        public readonly float ShadowStrength;
        public readonly float Fog;
        public readonly float Exposure;

        public Look(float ambient, float sun, float shadowStrength, float fog, float exposure)
        {
            Ambient = ambient;
            Sun = sun;
            ShadowStrength = shadowStrength;
            Fog = fog;
            Exposure = exposure;
        }
    }

    public static readonly Look OgLook = new Look(1f, 1f, 0.78f, 1f, 0f);

    // Real people and the anime hero go by parody names; the
    // enum keeps the real names as internal identifiers only.
    private static readonly Dictionary<BodybuilderIdentity, string> ParodyNames =
        new Dictionary<BodybuilderIdentity, string>
        {
            { BodybuilderIdentity.Arnold, "Arnulf Schnitzel" },
            { BodybuilderIdentity.Cbum, "CBun" },
            { BodybuilderIdentity.Zyzz, "Zizzle" },
            { BodybuilderIdentity.Ronnie, "Donnie Goldman" },
            { BodybuilderIdentity.JayCutler, "Ray Butler" },
            { BodybuilderIdentity.Goku, "Gokoo" }
        };

    public static string ParodyName(BodybuilderIdentity identity) =>
        ParodyNames.TryGetValue(identity, out string name) ? name : null;

    public static string DisplayName(BodybuilderIdentity identity, string ogName) =>
        ParodyName(identity) ?? ogName;
}

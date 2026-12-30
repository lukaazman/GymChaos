using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// The player's name and look (GymCharacterSave fields). The scan body takes
/// only the height and the name.
/// </summary>
public static class PlayerAppearance
{
    public const int MinHeight = 160;
    public const int MaxHeight = 200;
    public const int DefaultMaleHeight = 180;
    public const int DefaultFemaleHeight = 168;
    public const int NameMin = 3;
    public const int NameMax = 16;
    public static readonly string[] HairNames = { "Bald", "Buzz", "Crop", "Curls", "Quiff", "Long" };
    public static readonly string[] FacialHairNames = { "None", "Stubble", "Moustache", "Full beard" };
    // The height every model is fitted to (StandardGameplayHeight) stands for this.
    private const float ReferenceHeight = DefaultMaleHeight;

    public static float HeightScale(GymCharacterSave look) =>
        look == null ? 1f : Mathf.Clamp(look.heightCm, MinHeight, MaxHeight) / ReferenceHeight;

    public static int DefaultHeight(int gender) => gender == 1 ? DefaultFemaleHeight : DefaultMaleHeight;

    public static string DisplayName(GymCharacterSave save, string fallback) =>
        save != null && save.IsCustomized ? save.username : fallback;

    /// <summary>Dialogue lines: {name} becomes the active character's name ("champ" without one).</summary>
    public static string FillName(string text)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf("{name}", System.StringComparison.Ordinal) < 0) return text;
        GymCharacterSave active = GymSessionService.Active;
        return text.Replace("{name}", active != null && active.IsCustomized ? active.username : "champ");
    }

    /// <summary>The active character's name in capitals plus the separator, or empty (HUD, level-up, journal).</summary>
    public static string NamePrefix(string separator)
    {
        GymCharacterSave active = GymSessionService.Active;
        return active != null && active.IsCustomized ? active.username.ToUpperInvariant() + separator : string.Empty;
    }

    /// <summary>
    /// Trimmed name of letters, digits, spaces, '_', '-' and '.', at most
    /// NameMax characters, or null when shorter than NameMin. Hosts run it on
    /// every name a guest sends.
    /// </summary>
    public static string SanitizeName(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return null;
        var builder = new StringBuilder(NameMax);
        bool space = false;
        foreach (char c in raw)
        {
            if (builder.Length >= NameMax) break;
            if (char.IsWhiteSpace(c))
            {
                space = builder.Length > 0;
                continue;
            }
            // ASCII only: the nametag and menu fonts have no other glyphs.
            bool ascii = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
            if (!ascii && c != '_' && c != '-' && c != '.') continue;
            if (space && builder.Length < NameMax - 1) builder.Append(' ');
            space = false;
            builder.Append(c);
        }
        return builder.Length >= NameMin ? builder.ToString() : null;
    }

    /// <summary>Clamps every look field into range; a bad name becomes empty (customize again).</summary>
    public static void Normalize(GymCharacterSave save)
    {
        save.username = SanitizeName(save.username) ?? string.Empty;
        save.gender = Mathf.Clamp(save.gender, 0, 1);
        save.heightCm = save.heightCm <= 0 ? DefaultHeight(save.gender) : Mathf.Clamp(save.heightCm, MinHeight, MaxHeight);
        save.skinTone = Mathf.Clamp(save.skinTone, 0, GymPalette.SkinTones.Length - 1);
        save.hair = Mathf.Clamp(save.hair, 0, HairNames.Length - 1);
        save.hairColor = Mathf.Clamp(save.hairColor, 0, GymPalette.HairColors.Length - 1);
        save.facialHair = Mathf.Clamp(save.facialHair, 0, FacialHairNames.Length - 1);
    }
}

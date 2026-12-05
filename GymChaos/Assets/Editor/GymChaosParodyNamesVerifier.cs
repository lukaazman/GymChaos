#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// Real people and the anime hero appear to the player only under parody
/// names. Checks every user-facing name source against a deny list: the name
/// table for each identity, the appearance-menu labels, string literals in the
/// runtime scripts (dialogue, nametags, race roster, notices). Edit mode, no
/// scene. Logs GYMCHAOS_PARODY_NAMES_OK.
/// </summary>
public static class GymChaosParodyNamesVerifier
{
    private static readonly Regex Deny = new Regex(
        @"\b(arnold|schwarzenegger|arnie|c-?bum|bumstead|jay|cutler|ronnie|coleman|big ron|zyzz|aziz|shavershian|" +
        @"goku|kakarot|saiyan|kamehameha|yeah,? buddy|light ?weight,? baby)\b",
        RegexOptions.IgnoreCase);

    private static readonly Regex Literal = new Regex(@"\$?@?""(?:[^""\\\r\n]|\\.)*""");
    private static readonly Regex Key = new Regex(@"^[a-z0-9_=.\-]*$");
    private static readonly Regex FileName = new Regex(@"\.[A-Za-z0-9]{2,4}$");

    // Statements whose strings never reach the player: logs, exceptions, object, clip and shader names.
    private static readonly string[] InternalContexts =
    {
        "Debug.Log", "GymLog.", "throw new", "new GameObject(", "AudioClip.Create(", "Shader.Find(",
        "Resources.Load", "GYMCHAOS_"
    };

    // Object names, set or matched. A plain `name` variable stays user-facing.
    private static readonly Regex ObjectName = new Regex(@"\.name\s*(=|\.(IndexOf|Contains|StartsWith|Equals))|^\s*name\s*=");

    // Exact internal strings outside those statements (roam debug label, loaded GLB object names).
    private static readonly HashSet<string> InternalLiterals = new HashSet<string>
    {
        "\"Jay clear route fallback\"", "\"Arnold Hummer Visitor Vehicle\"", "\"Arnold Hummer Race Car\""
    };

    private static readonly BodybuilderIdentity[] Protected =
    {
        BodybuilderIdentity.Arnold, BodybuilderIdentity.Cbum, BodybuilderIdentity.Zyzz,
        BodybuilderIdentity.Ronnie, BodybuilderIdentity.JayCutler, BodybuilderIdentity.Goku
    };

    public static void Run()
    {
        var hits = new List<string>();
        try
        {
            foreach (BodybuilderIdentity identity in Protected)
            {
                if (string.IsNullOrEmpty(GymVisualStyle.ParodyName(identity))) hits.Add("no parody name: " + identity);
            }
            foreach (BodybuilderIdentity identity in Enum.GetValues(typeof(BodybuilderIdentity)))
            {
                Check(hits, "DisplayName(" + identity + ")", GymVisualStyle.DisplayName(identity, identity.ToString()));
            }
            for (int i = 0; i < GymVersionedLooks.MemberKeys.Length; i++)
            {
                Check(hits, "member label " + i, GymVersionedLooks.MemberLabel(i));
            }
            for (int i = 0; i < GymVersionedLooks.VehicleKeys.Length; i++)
            {
                Check(hits, "vehicle label " + i, GymVersionedLooks.VehicleLabel(i));
            }
            string scripts = Path.Combine(Application.dataPath, "Scripts");
            foreach (string file in Directory.GetFiles(scripts, "*.cs", SearchOption.AllDirectories))
            {
                ScanLiterals(hits, file);
            }
            CheckFits(hits);
            foreach (string hit in hits) Debug.LogError("GYMCHAOS_PARODY_NAMES_HIT " + hit);
            if (hits.Count > 0) throw new InvalidOperationException(hits.Count + " real names in user-facing text");
            Debug.Log($"GYMCHAOS_PARODY_NAMES_OK protected={Protected.Length}");
        }
        catch (Exception exception)
        {
            Debug.LogError("GYMCHAOS_PARODY_NAMES_FAIL " + exception.Message);
            GymChaosVerifierExit.Quit(1);
            return;
        }
        GymChaosVerifierExit.Quit(0);
    }

    // Name slots: the race standings row (30 px in 220) and the appearance menu name (22 px in one cell).
    private static void CheckFits(List<string> hits)
    {
        Font body = PersonaMenuStyle.LoadButtonFont(PersonaMenuStyle.BuiltinFont);
        foreach (BodybuilderIdentity identity in Protected)
        {
            Fit(hits, "race standings", GymVisualStyle.ParodyName(identity).ToUpperInvariant(), body, 30, 220f);
        }
        for (int i = 0; i < GymVersionedLooks.MemberKeys.Length; i++)
        {
            Fit(hits, "menu name", GymVersionedLooks.MemberLabel(i), body, 22, GymLockerMenuUI.NameCellWidth(true));
        }
        for (int i = 0; i < GymVersionedLooks.VehicleKeys.Length; i++)
        {
            Fit(hits, "menu name", GymVersionedLooks.VehicleLabel(i), body, 22, GymLockerMenuUI.NameCellWidth(false));
        }
    }

    private static void Fit(List<string> hits, string where, string text, Font font, int size, float width)
    {
        font.RequestCharactersInTexture(text, size);
        float pixels = 0f;
        foreach (char c in text) if (font.GetCharacterInfo(c, out CharacterInfo info, size)) pixels += info.advance;
        Debug.Log($"GYMCHAOS_PARODY_NAMES_WIDTH {where} '{text}' {pixels:F0}/{width:F0}");
        if (pixels <= 0f || pixels > width) hits.Add($"{where} does not fit ({pixels:F0} of {width:F0} px): {text}");
    }

    private static void Check(List<string> hits, string where, string text)
    {
        if (text != null && Deny.IsMatch(text)) hits.Add(where + ": " + text);
    }

    private static void ScanLiterals(List<string> hits, string file)
    {
        string source = File.ReadAllText(file);
        string shortName = Path.GetFileName(file);
        MatchCollection literals = Literal.Matches(source);
        // Blank out literal contents so braces inside interpolations do not end a statement.
        char[] masked = source.ToCharArray();
        foreach (Match match in literals) for (int i = match.Index; i < match.Index + match.Length; i++) masked[i] = ' ';
        string code = new string(masked);
        foreach (Match match in literals)
        {
            string literal = match.Value;
            if (!Deny.IsMatch(literal) || InternalLiterals.Contains(literal)) continue;
            string body = literal.TrimStart('$', '@').Trim('"');
            if (Key.IsMatch(body) || (body.Contains("/") && !body.Contains(" ")) || FileName.IsMatch(body)) continue;
            int start = code.LastIndexOfAny(new[] { ';', '{', '}' }, match.Index) + 1;
            string statement = source.Substring(start, match.Index - start + literal.Length);
            int lineStart = source.LastIndexOf('\n', match.Index) + 1;
            if (source.Substring(lineStart, match.Index - lineStart).TrimStart().StartsWith("//")) continue;
            if (Array.Exists(InternalContexts, statement.Contains) || ObjectName.IsMatch(statement)) continue;
            int line = 1;
            for (int i = 0; i < match.Index; i++) if (source[i] == '\n') line++;
            hits.Add($"{shortName}:{line} {literal}");
        }
    }
}
#endif

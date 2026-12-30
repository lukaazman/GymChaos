#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// Content taken out of the game must not come back: no type, member, asset,
/// tool or runtime string of a removed topic. Edit mode, no scene.
/// Logs GYMCHAOS_REMOVED_RACE_OK.
/// </summary>
public static class GymChaosRemovedContentVerifier
{
    private static readonly Regex RaceWord = new Regex("^(race|races|raced|racer|racers|racing|buggy|kart|karts)$");
    // camelCase, snake_case and plain words; "brace", "trace" and "terrace" stay whole.
    private static readonly Regex Word = new Regex("[A-Z]+(?![a-z])|[A-Z]?[a-z]+");
    private static readonly Regex Literal = new Regex(@"""(?:[^""\\\r\n]|\\.)*""");

    public static void Run()
    {
        try
        {
            var hits = new List<string>();
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (Type type in typeof(GymArenaBootstrap).Assembly.GetTypes())
            {
                if (type.Name.Contains('<')) continue;
                Check(hits, "type", type.Name);
                foreach (MemberInfo member in type.GetMembers(all))
                    if (!member.Name.Contains('<')) Check(hits, "member " + type.Name + ".", member.Name);
            }
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string tools = Path.Combine(project, "..", "Tools");
            foreach (string path in Directory.GetFiles(Application.dataPath, "*", SearchOption.AllDirectories)
                         .Concat(Directory.GetFiles(tools, "*", SearchOption.TopDirectoryOnly)))
                if (!path.EndsWith(".meta")) Check(hits, "file ", Path.GetFileName(path));
            foreach (string file in Directory.GetFiles(Path.Combine(Application.dataPath, "Scripts"), "*.cs",
                         SearchOption.AllDirectories)
                         .Append(Path.Combine(tools, "verifier-map.json")))
                foreach (Match literal in Literal.Matches(File.ReadAllText(file)))
                    Check(hits, "string in " + Path.GetFileName(file) + " ", literal.Value);

            foreach (string hit in hits.Take(60)) Debug.LogError("GYMCHAOS_REMOVED_RACE_HIT " + hit);
            if (hits.Count > 0) throw new InvalidOperationException(hits.Count + " race leftovers");
            Debug.Log("GYMCHAOS_REMOVED_RACE_OK");
        }
        catch (Exception exception)
        {
            Debug.LogError("GYMCHAOS_REMOVED_RACE_FAIL " + exception.Message);
            GymChaosVerifierExit.Quit(1);
            return;
        }
        GymChaosVerifierExit.Quit(0);
    }

    private static void Check(List<string> hits, string where, string text)
    {
        foreach (Match word in Word.Matches(text))
            if (RaceWord.IsMatch(word.Value.ToLowerInvariant())) { hits.Add(where + text); return; }
    }
}
#endif

using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// EditorPrefs scoped to this Unity project. EditorPrefs live in the user's
/// registry and are shared by every Unity process, so a verifier's
/// "requested" flag set in one regression lane used to be picked up by the
/// [InitializeOnLoad] hook of a different verifier run in another lane
/// (e.g. GymChaosVisitorVerifier.Tick asserting inside a DoorwayPriority run).
/// Prefixing every key with the project path keeps lanes independent while
/// keeping the crash-recovery persistence EditorPrefs gave the verifiers.
/// </summary>
public static class GymChaosVerifierPrefs
{
    private const string StaleDroppedKey = "GymChaos.VerifierPrefs.StaleRequestsDropped";
    private static string scope;

    // A killed run leaves its request key set, and that verifier's [InitializeOnLoad]
    // hook then runs inside the next process. Nothing is requested yet when a process
    // first touches these prefs, so every request key found then is stale.
    static GymChaosVerifierPrefs()
    {
        if (SessionState.GetBool(StaleDroppedKey, false)) return;
        SessionState.SetBool(StaleDroppedKey, true);
        DropRequests();
    }

    /// <summary>Erases every verifier run request: each const string in this assembly ending in "Requested".</summary>
    public static void DropRequests()
    {
        foreach (System.Type type in typeof(GymChaosVerifierPrefs).Assembly.GetTypes())
        {
            foreach (FieldInfo field in type.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (field.IsLiteral && field.GetRawConstantValue() is string key &&
                    key.EndsWith("Requested", System.StringComparison.Ordinal))
                {
                    DeleteKey(key);
                }
            }
        }
    }

    private static string Scope
    {
        get
        {
            if (scope == null)
            {
                string project = System.IO.Path.GetFullPath(
                    System.IO.Path.Combine(Application.dataPath, "..")).TrimEnd('\\', '/').ToLowerInvariant();
                // Product name too: a backup taken from a verifier run's own PlayerPrefs
                // must never be restored into the interactive Editor's save.
                scope = "GymChaos.Verifier[" + Hash128.Compute(project) + "." + Application.productName + "].";
            }
            return scope;
        }
    }

    private static string Key(string key) => Scope + key;

    public static bool GetBool(string key, bool defaultValue = false) => EditorPrefs.GetBool(Key(key), defaultValue);
    public static void SetBool(string key, bool value) => EditorPrefs.SetBool(Key(key), value);
    public static string GetString(string key, string defaultValue = "") => EditorPrefs.GetString(Key(key), defaultValue);
    public static void SetString(string key, string value) => EditorPrefs.SetString(Key(key), value);
    public static bool HasKey(string key) => EditorPrefs.HasKey(Key(key));
    public static void DeleteKey(string key) => EditorPrefs.DeleteKey(Key(key));
}

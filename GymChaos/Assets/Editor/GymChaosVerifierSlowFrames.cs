#if UNITY_EDITOR
using System;
using System.Threading;
using UnityEditor;

/// <summary>
/// CI runners (no GPU, shared CPU) run play mode at a few frames per second,
/// so each frame advances several fixed steps. GYMCHAOS_VERIFIER_SLOW_FRAME_MS
/// sleeps that long on every Editor update during play mode, which reproduces
/// CI-sized frames in a local verifier run. A suite entry "Name@120" sets the
/// same for that entry only.
/// </summary>
[InitializeOnLoad]
public static class GymChaosVerifierSlowFrames
{
    private const string EntryKey = "GymChaos.VerifierSlowFrames.EntryMs";
    private static int milliseconds;

    static GymChaosVerifierSlowFrames()
    {
        // SessionState keeps the entry's value across the play-mode domain reload.
        Apply(SessionState.GetInt(EntryKey, 0));
        EditorApplication.update += () =>
        {
            if (milliseconds > 0 && EditorApplication.isPlaying) Thread.Sleep(milliseconds);
        };
    }

    /// <summary>Sleep for the running suite entry; 0 falls back to the environment variable.</summary>
    public static void SetEntry(int entryMilliseconds)
    {
        SessionState.SetInt(EntryKey, entryMilliseconds);
        Apply(entryMilliseconds);
    }

    private static void Apply(int entryMilliseconds)
    {
        milliseconds = entryMilliseconds;
        if (milliseconds <= 0)
        {
            int.TryParse(Environment.GetEnvironmentVariable("GYMCHAOS_VERIFIER_SLOW_FRAME_MS"), out milliseconds);
        }
        if (milliseconds > 0) UnityEngine.Debug.Log($"GYMCHAOS_VERIFIER_SLOW_FRAMES ms={milliseconds}");
    }
}
#endif

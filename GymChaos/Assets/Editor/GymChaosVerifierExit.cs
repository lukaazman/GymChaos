#if UNITY_EDITOR
using UnityEditor;

/// <summary>
/// Keeps a batch verifier's result across the domain reload that can happen
/// when play mode exits (static fields reset to their initial failure value).
/// Every verifier ends here, never with EditorApplication.Exit, so
/// GymChaosVerifierSuite can run several in one process.
/// </summary>
public static class GymChaosVerifierExit
{
    private const string ResultKey = "GymChaos.VerifierResult";

    public static void Record(int code) => SessionState.SetInt(ResultKey, code);

    public static void Exit(int fallback)
    {
        int code = SessionState.GetInt(ResultKey, fallback);
        SessionState.EraseInt(ResultKey);
        GymChaosVerifierSave.Restore();
        if (GymChaosVerifierSuite.IsActive)
        {
            GymChaosVerifierSuite.Complete(code);
            return;
        }
        EditorApplication.Exit(code);
    }

    /// <summary>Ends a verifier with this exact code (inside a suite: hands it on).</summary>
    public static void Quit(int code)
    {
        Record(code);
        Exit(code);
    }
}
#endif

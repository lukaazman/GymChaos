#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// A killed verifier run must not leave its request key for the next Unity process.
/// Two processes: Seed leaves a request set, like a killed run, then Run checks it
/// is gone and that other verifier prefs (save backups) stay.
/// </summary>
public static class GymChaosStaleRequestVerifier
{
    // Not named *Requested: these stand in for another verifier's request and for kept data.
    private const string RequestStem = "GymChaos.VisitorVerification";
    private const string KeptKey = "GymChaos.StaleRequestCheck.Kept";
    private static string Request => RequestStem + "Requested";

    public static void Seed()
    {
        GymChaosVerifierPrefs.SetBool(Request, true);
        GymChaosVerifierPrefs.SetBool(KeptKey, true);
        EditorApplication.Exit(0);
    }

    public static void Run()
    {
        bool stale = GymChaosVerifierPrefs.HasKey(Request);
        bool kept = GymChaosVerifierPrefs.GetBool(KeptKey, false);
        GymChaosVerifierPrefs.DeleteKey(Request);
        GymChaosVerifierPrefs.DeleteKey(KeptKey);
        bool ok = !stale && kept;
        if (ok) Debug.Log("GYMCHAOS_STALE_REQUEST_OK");
        else Debug.LogError($"GYMCHAOS_STALE_REQUEST_FAIL stale={stale} kept={kept} (run Seed first)");
        GymChaosVerifierExit.Quit(ok ? 0 : 1);
    }
}
#endif

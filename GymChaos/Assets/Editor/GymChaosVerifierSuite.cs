#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Runs several batch verifiers in one Unity process, so a regression pays one
/// Editor start (and in CI one license activation) instead of one per verifier.
///
/// GYMCHAOS_SUITE (environment variable, or command-line argument
/// "-GYMCHAOS_SUITE a,b" where the CI container does not pass the environment)
/// lists the entries, comma separated: "Police" means
/// GymChaosPoliceVerifier.Run, "GymChaosClassSessionVerifier.RunClasses" names
/// a method; a "@120" suffix runs that entry with 120 ms slow frames
/// (GymChaosVerifierSlowFrames). An entry may repeat. Each verifier ends through
/// GymChaosVerifierExit, which hands the result back here. Between verifiers the Editor leaves play mode, erases the
/// finished verifier's SessionState keys and every run request and, when the verifier quit mid-play,
/// reloads the script domain, so no tick or play-mode handler of one verifier
/// survives into the next. Every
/// verifier starts from a neutral progression save. With
/// GYMCHAOS_SUITE_RESET_PREFS=1 (CI, regression lanes with their own PlayerPrefs)
/// all PlayerPrefs are cleared first, like a fresh process.
///
/// Logs GYMCHAOS_SUITE_RESULT per verifier, then GYMCHAOS_SUITE_OK passed=n or
/// GYMCHAOS_SUITE_FAIL failed=a,b and exits non-zero. GYMCHAOS_SUITE_REPORT
/// names a file that also gets those lines plus every GYMCHAOS_*FAIL* line and
/// exception: in CI the Unity log goes to the step output only, so the failure
/// classifier reads this file.
/// </summary>
[InitializeOnLoad]
public static class GymChaosVerifierSuite
{
    private const string QueueKey = "GymChaos.Suite.Queue";
    private const string IndexKey = "GymChaos.Suite.Index";
    private const string PhaseKey = "GymChaos.Suite.Phase";
    private const string ResultsKey = "GymChaos.Suite.Results";
    private const string StartedKey = "GymChaos.Suite.StartedAt";
    private const string ReloadKey = "GymChaos.Suite.ReloadNeeded";
    private const string Running = "running";
    private const string Stopping = "stopping";
    private const string Reloading = "reloading";

    static GymChaosVerifierSuite()
    {
        Application.logMessageReceived -= Capture;
        Application.logMessageReceived += Capture;
        string phase = SessionState.GetString(PhaseKey, string.Empty);
        if (phase == Reloading)
        {
            EditorApplication.delayCall += StartCurrent;
        }
        else if (phase == Stopping)
        {
            HookStop();
        }
    }

    public static bool IsActive => SessionState.GetString(PhaseKey, string.Empty).Length > 0;

    public static void Run()
    {
        string list = Setting("GYMCHAOS_SUITE");
        string[] entries = list.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
        if (entries.Length == 0)
        {
            Debug.LogError("GYMCHAOS_SUITE_FAIL reason=GYMCHAOS_SUITE is empty");
            EditorApplication.Exit(1);
            return;
        }
        SessionState.SetString(QueueKey, string.Join(",", Array.ConvertAll(entries, e => e.Trim())));
        SessionState.SetInt(IndexKey, 0);
        SessionState.SetString(ResultsKey, string.Empty);
        StartCurrent();
    }

    // Called by GymChaosVerifierExit instead of quitting the Editor.
    public static void Complete(int code)
    {
        if (SessionState.GetString(PhaseKey, string.Empty) != Running)
        {
            return; // a stray second exit from the verifier that already finished
        }
        string[] queue = Queue();
        int index = SessionState.GetInt(IndexKey, 0);
        string entry = queue[index];
        int seconds = (int)(EditorApplication.timeSinceStartup - SessionState.GetFloat(StartedKey, 0f));
        Debug.Log($"GYMCHAOS_SUITE_RESULT {entry} exit={code} seconds={seconds}");
        SessionState.SetString(ResultsKey, SessionState.GetString(ResultsKey, string.Empty) + $"{entry}={code};");
        EraseVerifierKeys(entry);
        GymChaosVerifierSlowFrames.SetEntry(0);
        GymChaosVerifierPrefs.DropRequests(); // before the reload below can re-hook one left set
        SessionState.SetInt(IndexKey, index + 1);
        SessionState.SetString(PhaseKey, Stopping);
        // A verifier that quits mid-play leaves its tick and play-mode handler hooked; one that
        // ends in edit mode has already unhooked them. Only the first needs a fresh domain.
        SessionState.SetBool(ReloadKey, EditorApplication.isPlaying);
        if (EditorApplication.isPlaying)
        {
            EditorApplication.isPlaying = false;
        }
        HookStop();
    }

    private static void HookStop()
    {
        EditorApplication.update -= ReloadWhenStopped;
        EditorApplication.update += ReloadWhenStopped;
    }

    private static void ReloadWhenStopped()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            return;
        }
        EditorApplication.update -= ReloadWhenStopped;
        // Every domain reload risks a native Unity crash on Linux CI (heap corruption in
        // MonoManager ReloadAssembly), so reload only when a hook may be left behind.
        if (!SessionState.GetBool(ReloadKey, false))
        {
            EditorApplication.delayCall += StartCurrent;
            return;
        }
        SessionState.SetString(PhaseKey, Reloading);
        // A fresh domain drops every static hook the finished verifier left behind.
        EditorUtility.RequestScriptReload();
    }

    private static void StartCurrent()
    {
        string[] queue = Queue();
        int index = SessionState.GetInt(IndexKey, 0);
        if (index >= queue.Length)
        {
            Finish(queue);
            return;
        }
        string entry = queue[index];
        GymChaosVerifierSave.Restore();
        if (Setting("GYMCHAOS_SUITE_RESET_PREFS") == "1")
        {
            PlayerPrefs.DeleteAll();
        }
        GymChaosVerifierSave.Neutralize();
        SessionState.SetString(PhaseKey, Running);
        SessionState.SetFloat(StartedKey, (float)EditorApplication.timeSinceStartup);
        Debug.Log($"GYMCHAOS_SUITE_START {entry} {index + 1}/{queue.Length}");
        int at = entry.IndexOf('@');
        int slow = 0;
        if (at >= 0 && (!int.TryParse(entry.Substring(at + 1), out slow) || slow <= 0))
        {
            Debug.LogError($"GYMCHAOS_SUITE_ENTRY_ERROR {entry} bad slow-frame suffix");
            Complete(1);
            return;
        }
        GymChaosVerifierSlowFrames.SetEntry(slow);
        try
        {
            MethodInfo method = Resolve(entry, out Type _);
            if (method == null)
            {
                throw new MissingMethodException("no static method for suite entry " + entry);
            }
            method.Invoke(null, null);
        }
        catch (Exception exception)
        {
            Exception cause = exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
            Debug.LogError($"GYMCHAOS_SUITE_ENTRY_ERROR {entry} {cause.GetType().Name}: {cause.Message}");
            Complete(1);
        }
    }

    private static void Finish(string[] queue)
    {
        var failed = new List<string>();
        foreach (string result in SessionState.GetString(ResultsKey, string.Empty).Split(';'))
        {
            int split = result.LastIndexOf('=');
            if (split > 0 && result.Substring(split + 1) != "0")
            {
                failed.Add(result.Substring(0, split));
            }
        }
        foreach (string key in new[] { QueueKey, PhaseKey, ResultsKey })
        {
            SessionState.EraseString(key);
        }
        SessionState.EraseInt(IndexKey);
        SessionState.EraseFloat(StartedKey);
        SessionState.EraseBool(ReloadKey);
        GymChaosVerifierSave.Restore();
        if (failed.Count == 0)
        {
            Debug.Log($"GYMCHAOS_SUITE_OK passed={queue.Length}");
        }
        else
        {
            Debug.LogError($"GYMCHAOS_SUITE_FAIL failed={string.Join(",", failed)} passed={queue.Length - failed.Count}");
        }
        EditorApplication.Exit(failed.Count == 0 ? 0 : 1);
    }

    private static void Capture(string message, string stackTrace, LogType type)
    {
        bool verdict = message.StartsWith("GYMCHAOS_", StringComparison.Ordinal) &&
            (message.StartsWith("GYMCHAOS_SUITE_", StringComparison.Ordinal) || message.Contains("FAIL")) &&
            !message.Contains("ROAM_ROUTE_FAILED");
        if (!verdict && type != LogType.Exception) return;
        string path = Setting("GYMCHAOS_SUITE_REPORT");
        if (path.Length == 0) return;
        int newline = message.IndexOf('\n');
        try
        {
            File.AppendAllText(path, (newline < 0 ? message : message.Substring(0, newline)) + "\n");
        }
        catch (Exception)
        {
            // An unwritable report must not log from inside the log callback (it would recurse);
            // the classifier then sees no report and retries the shard once.
        }
    }

    private static string Setting(string name)
    {
        string value = Environment.GetEnvironmentVariable(name);
        if (!string.IsNullOrEmpty(value)) return value;
        string[] arguments = Environment.GetCommandLineArgs();
        for (int i = 0; i + 1 < arguments.Length; i++)
        {
            if (arguments[i] == "-" + name) return arguments[i + 1];
        }
        return string.Empty;
    }

    private static string[] Queue() =>
        SessionState.GetString(QueueKey, string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);

    private static MethodInfo Resolve(string entry, out Type type)
    {
        entry = entry.Split('@')[0];
        string typeName = entry;
        string methodName = "Run";
        int dot = entry.LastIndexOf('.');
        if (dot > 0)
        {
            typeName = entry.Substring(0, dot);
            methodName = entry.Substring(dot + 1);
        }
        if (!typeName.StartsWith("GymChaos", StringComparison.Ordinal))
        {
            typeName = "GymChaos" + typeName + "Verifier";
        }
        type = null;
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            type = assembly.GetType(typeName);
            if (type != null) break;
        }
        return type?.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
    }

    // Verifiers keep their run request in SessionState string constants named
    // *Key. A verifier that quits mid-play leaves them set, and after the
    // domain reload its static constructor would resume it.
    private static void EraseVerifierKeys(string entry)
    {
        Resolve(entry, out Type type);
        if (type == null) return;
        foreach (FieldInfo field in type.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
        {
            if (!field.IsLiteral || field.FieldType != typeof(string) || !field.Name.EndsWith("Key", StringComparison.Ordinal))
            {
                continue;
            }
            string key = (string)field.GetRawConstantValue();
            SessionState.EraseBool(key);
            SessionState.EraseInt(key);
            SessionState.EraseFloat(key);
            SessionState.EraseString(key);
        }
    }
}
#endif

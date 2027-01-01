#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Spawns every visitor vehicle as a stand-in visual plus the dispatch police
/// car and checks that each one loads. Logs GYMCHAOS_VEHICLE_LOAD_OK.
/// </summary>
[InitializeOnLoad]
public static class GymChaosVehicleLoadVerifier
{
    private const string RequestedKey = "GymChaos.VehicleLoadVerificationRequested";
    private const double LoadTimeout = 40d;
    private static readonly BodybuilderIdentity[] Visitors =
    {
        BodybuilderIdentity.Arnold, BodybuilderIdentity.Cbum, BodybuilderIdentity.JayCutler,
        BodybuilderIdentity.Zyzz, BodybuilderIdentity.Goku, BodybuilderIdentity.Davie
    };

    private enum Stage { Boot, Loading }

    private static readonly List<GymVisitorVehicle> vehicles = new List<GymVisitorVehicle>();
    private static GameObject police;
    private static Stage stage;
    private static double stageAt;
    private static double startedAt;
    private static bool finished;
    private static int resultCode = 1;

    static GymChaosVehicleLoadVerifier()
    {
        if (!SessionState.GetBool(RequestedKey, false)) return;
        Hook();
    }

    [MenuItem("Tools/GymChaos/Run Vehicle Load Verification")]
    public static void Run()
    {
        finished = false;
        resultCode = 1;
        GymChaosVerifierExit.Record(resultCode);
        GymChaosVerifierSave.Neutralize();
        SessionState.SetBool(RequestedKey, true);
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        Hook();
        EditorApplication.isPlaying = true;
    }

    private static void Hook() => GymChaosVerifierHooks.Hook(Tick, OnPlayModeStateChanged);

    private static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredPlayMode)
        {
            stage = Stage.Boot;
            startedAt = Time.timeAsDouble;
            vehicles.Clear();
            police = null;
            return;
        }
        if (state != PlayModeStateChange.EnteredEditMode) return;
        EditorApplication.update -= Tick;
        EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        SessionState.EraseBool(RequestedKey);
        GymChaosVerifierSave.Restore();
        if (Application.isBatchMode) GymChaosVerifierExit.Exit(resultCode);
    }

    private static void Tick()
    {
        if (finished || !EditorApplication.isPlaying) return;
        double now = Time.timeAsDouble;
        try
        {
            if (stage == Stage.Boot)
            {
                if (!GymOutdoorBuilder.IsBuilt || GymTimeOfDay.Instance == null || now - startedAt < 3d) return;
                Spawn();
                stage = Stage.Loading;
                stageAt = now;
            }
            else if (vehicles.TrueForAll(v => v.StandInReady) && police != null && now - stageAt > 1d)
            {
                string bad = null;
                for (int i = 0; i < vehicles.Count; i++)
                {
                    if (!vehicles[i].StandInLoaded) bad += $"model:{Visitors[i]} ";
                    else if (!vehicles[i].IsCloud && !vehicles[i].IsBus && LampPieces(vehicles[i].transform) == 0) bad += $"lamps:{Visitors[i]} ";
                }
                if (LampPieces(police.transform) == 0) bad += "lamps:police";
                Finish(bad);
            }
            else if (now - stageAt > LoadTimeout)
            {
                throw new TimeoutException("vehicle load");
            }
        }
        catch (Exception exception)
        {
            Finish(exception.Message);
        }
    }

    private static int LampPieces(Transform car)
    {
        GymVehicleLights lights = car.GetComponent<GymVehicleLights>();
        if (lights == null) return 0;
        lights.RefreshNow();
        return lights.LampPieceCount;
    }

    private static void Spawn()
    {
        for (int i = 0; i < Visitors.Length; i++)
        {
            Vector3 position = new Vector3(400f + i * 16f, 40f, 400f);
            GymVisitorVehicle vehicle = GymVisitorVehicle.CreateStandInVisual(Visitors[i], position, Quaternion.identity);
            if (!vehicle.IsCloud && !vehicle.IsBus) GymVehicleLights.Attach(vehicle.transform, Visitors[i].ToString());
            vehicles.Add(vehicle);
        }
        SpawnPoliceCar(new Vector3(400f + Visitors.Length * 16f, 40f, 400f));
    }

    /// <summary>The cruiser exactly as a dispatch builds it: the director's own load handler.</summary>
    private static void SpawnPoliceCar(Vector3 position)
    {
        GymPoliceDirector director = GymPoliceDirector.EnsureForVerification();
        System.Reflection.MethodInfo prepare = typeof(GymPoliceDirector).GetMethod("HandlePoliceCarLoaded",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        RuntimeGlbSceneLoader.Request(
            "BodyBuilders/vehicles/Policecar_lod.glb",
            director.transform, position, Quaternion.identity, Vector3.one, "Police Car Arrival", 0,
            settleOnSupport: false, supportY: position.y,
            onLoaded: root =>
            {
                prepare.Invoke(director, new object[] { root });
                police = root;
            });
    }

    private static void Finish(string failure)
    {
        if (finished) return;
        finished = true;
        if (failure == null)
        {
            resultCode = 0;
            Debug.Log($"GYMCHAOS_VEHICLE_LOAD_OK vehicles={vehicles.Count + 1}");
        }
        else
        {
            Debug.LogError("GYMCHAOS_VEHICLE_LOAD_FAIL " + failure);
        }
        GymChaosVerifierExit.Record(resultCode);
        EditorApplication.isPlaying = false;
    }
}
#endif

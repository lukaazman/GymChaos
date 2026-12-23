#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// A passenger by their parked car must not wait for a visitor walking back to
// another car while that one is still far away (the ParkedArrival CI stall),
// and both must still get where they are going when they meet.
[InitializeOnLoad]
public static class GymChaosConnectorMeetVerifier
{
    private const string RequestedKey = "GymChaos.ConnectorMeetVerificationRequested";
    private const double StartWindowSeconds = 5d;
    private const double SettleSeconds = 0.5d;
    private const double ArriveWindowSeconds = 150d;

    // Where a driver stands after getting out, beside the car.
    private static readonly Vector3 DriverDoor = new Vector3(2.69f, 0f, 0f);

    private static double startedAt;
    private static double entryAt;
    private static GymVisitorAgent leaving;
    private static GymVisitorAgent arriving;
    private static Vector3 arrivingStart;
    private static bool started;
    private static bool moved;
    private static float apart;
    private static bool finished;
    private static int resultCode;

    static GymChaosConnectorMeetVerifier()
    {
        if (!SessionState.GetBool(RequestedKey, false)) return;
        Hook();
    }

    [MenuItem("Tools/GymChaos/Run Connector Meet Verification")]
    public static void Run()
    {
        leaving = arriving = null;
        started = moved = finished = false;
        apart = 0f;
        resultCode = 1; GymChaosVerifierExit.Record(resultCode);
        GymChaosVerifierSave.Neutralize();
        SessionState.SetBool(RequestedKey, true);
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        Hook();
        EditorApplication.isPlaying = true;
    }

    private static void Hook() => GymChaosVerifierHooks.Hook(Tick, PlayModeChanged);

    private static void PlayModeChanged(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.EnteredPlayMode)
        {
            GymChaosVerifierClock.BeginFixedStep();
            startedAt = GymChaosVerifierClock.Now;
            return;
        }
        if (change != PlayModeStateChange.EnteredEditMode) return;
        GymChaosVerifierClock.EndFixedStep();
        EditorApplication.update -= Tick;
        EditorApplication.playModeStateChanged -= PlayModeChanged;
        SessionState.EraseBool(RequestedKey);
        if (Application.isBatchMode) GymChaosVerifierExit.Exit(resultCode);
    }

    private static void Tick()
    {
        if (finished || !EditorApplication.isPlaying) return;
        try
        {
            double now = GymChaosVerifierClock.Now;
            GymVisitorDirector director = UnityEngine.Object.FindAnyObjectByType<GymVisitorDirector>();
            if (director == null || now - startedAt < 3d) return;

            if (leaving == null)
            {
                director.HoldScheduledArrivalsForVerification();
                // Cbum's car is still driving in when the departure takes over:
                // the arrival must not come back and overwrite it. The call is
                // refused only if a car of theirs is already driving.
                director.BeginVehicleArrivalForVerification(BodybuilderIdentity.Cbum, out _, out _);
                if (director.BeginCbumDepartureForVerification(out EnemyFighter fighter, out _))
                    leaving = fighter.GetComponent<GymVisitorAgent>();
                else if (now - startedAt > 30d) Fail("departure did not start");
                return;
            }
            if (!started)
            {
                if (leaving.State == GymVisitorAgent.VisitorState.ApproachingVehicle &&
                    leaving.IsUsingSharedParkingConnector)
                {
                    if (!director.BeginParkedEntryForVerification(
                            BodybuilderIdentity.Arnold, DriverDoor, out arriving))
                    {
                        Fail("parked entry did not start");
                        return;
                    }
                    started = true;
                    entryAt = now;
                }
                else if (now - startedAt > 120d) Fail($"departure never walked to its car state={leaving.State}");
                return;
            }

            // The passenger is placed at the car on its first physics ticks.
            if (now - entryAt < SettleSeconds) return;
            if (apart == 0f)
            {
                arrivingStart = arriving.Fighter.VisitorPhysicsPosition;
                apart = Vector3.Distance(arrivingStart, leaving.Fighter.VisitorPhysicsPosition);
                // Close by, waiting is right: the scenario would prove nothing.
                if (apart < 12f) Fail($"visitors started too close apart={apart:F1}");
                return;
            }

            bool walked = Vector3.ProjectOnPlane(
                arriving.Fighter.VisitorPhysicsPosition - arrivingStart, Vector3.up).magnitude > 0.6f;
            moved |= walked;
            if (!moved && now - entryAt > StartWindowSeconds)
            {
                Fail($"idled by the car apart={apart:F1} hold={arriving.TickHoldForVerification} " +
                    $"connectorWait={arriving.ConnectorWaitForVerification}");
                return;
            }
            // Both get past each other: one to the door, one into the car.
            if (arriving.State != GymVisitorAgent.VisitorState.ApproachingGymFromVehicle &&
                leaving.State != GymVisitorAgent.VisitorState.ApproachingVehicle)
            {
                finished = true;
                resultCode = 0; GymChaosVerifierExit.Record(resultCode);
                Debug.Log($"GYMCHAOS_CONNECTOR_MEET_OK apart={apart:F1} seconds={now - entryAt:F1}");
                EditorApplication.isPlaying = false;
            }
            else if (now - entryAt > ArriveWindowSeconds)
            {
                Fail($"stuck arriving={arriving.State}@{arriving.Fighter.VisitorPhysicsPosition} " +
                    $"hold={arriving.TickHoldForVerification} leaving={leaving.State}@{leaving.Fighter.VisitorPhysicsPosition} " +
                    $"hold={leaving.TickHoldForVerification}");
            }
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            Fail(exception.Message);
        }
    }

    private static void Fail(string reason)
    {
        if (finished) return;
        finished = true;
        resultCode = 1; GymChaosVerifierExit.Record(resultCode);
        Debug.LogError($"GYMCHAOS_CONNECTOR_MEET_FAILED {reason}");
        EditorApplication.isPlaying = false;
    }
}
#endif

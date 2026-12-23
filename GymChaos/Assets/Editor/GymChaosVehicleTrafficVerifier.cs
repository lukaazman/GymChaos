using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class GymChaosVehicleTrafficVerifier
{
    private const string RequestedKey = "GymChaos.VehicleTrafficVerificationRequested";
    private const float TimeScale = 3f;
    // Game time in 1x seconds (the scenario runs at TimeScale from play
    // start). Wall-clock budgets ran out on slow runners, where each frame is
    // capped at Time.maximumDeltaTime.
    private static double Now => Time.timeAsDouble / TimeScale;
    private static double started;
    private static double phaseStarted;
    private static int phase;
    private static GymVisitorVehicle first;
    private static GymVisitorVehicle second;
    private static GameObject pedestrian;
    private static EnemyFighter pedestrianFighter;
    private static GymVisitorAgent pedestrianAgent;
    private static bool firstDone;
    private static bool secondDone;
    private static bool concurrentObserved;
    private static bool spawnSeparatedObserved;
    private static bool yieldingObserved;
    private static bool stoppedObserved;
    private static bool resumedObserved;
    private static bool audioMutedInsideObserved;
    private static float minimumSeparation;
    private static Vector3 minimumFirstPosition;
    private static Vector3 minimumSecondPosition;
    private static double nextPedestrianSampleAt;
    // Meet: the departure starts when the arrival is this far (x) outward of
    // the leaving car's bay, so the two routes cross in the lot. Gap 0: the
    // departure is already under way when the arrival starts, and something
    // holds it up where it drives along the arrival lane (north bays do).
    private static readonly (int leave, int arrive, float gap)[] meets =
        { (3, 0, 13f), (3, 0, 18f), (3, 0, 24f), (3, 0, 32f), (3, 0, 0f) };
    // East bays: two neighbours leave half a second apart, in both orders.
    private static readonly int[] eastFirstSlots = { 4, 5 };
    // Walker start points relative to the car's progress along the aisle.
    private static readonly (float carX, Vector3 walker)[] walkerCrosses =
    {
        (156f, new Vector3(166.65f, -0.15f, 28.0f)),
        (159f, new Vector3(166.65f, -0.15f, 28.6f)),
        (159f, new Vector3(166.65f, -0.15f, 27.2f)),
        (161f, new Vector3(166.65f, -0.15f, 25.1f)),
    };
    private static float carHeldSince;
    private static int trial;
    private static GameObject hold;
    private static double holdPlacedAt;
    private static bool seated;
    private static bool departureStarted;
    private static double movedAt;
    private static Vector3 lastFirstPosition;
    private static Vector3 lastSecondPosition;

    [InitializeOnLoadMethod]
    private static void ResumeAfterReload()
    {
        if (!SessionState.GetBool(RequestedKey, false)) return;
        GymChaosVerifierHooks.Hook(Tick, PlayModeChanged);
    }

    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        SessionState.SetBool(RequestedKey, true);
        ResetState();
        GymChaosVerifierHooks.Hook(Tick, PlayModeChanged);
        Debug.Log("GYMCHAOS_VEHICLE_TRAFFIC_STARTED");
        EditorApplication.isPlaying = true;
    }

    private static void ResetState()
    {
        started = Now;
        phaseStarted = started;
        phase = 0;
        first = null;
        second = null;
        pedestrian = null;
        pedestrianFighter = null;
        pedestrianAgent = null;
        firstDone = false;
        secondDone = false;
        concurrentObserved = false;
        spawnSeparatedObserved = false;
        yieldingObserved = false;
        stoppedObserved = false;
        resumedObserved = false;
        audioMutedInsideObserved = false;
        minimumSeparation = float.PositiveInfinity;
        minimumFirstPosition = Vector3.zero;
        minimumSecondPosition = Vector3.zero;
        nextPedestrianSampleAt = 0d;
        trial = 0;
    }

    private static void PlayModeChanged(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.EnteredPlayMode)
        {
            ResetState();
            Time.timeScale = TimeScale;
            AudioListener.pause = true;
        }
        if (change != PlayModeStateChange.EnteredEditMode) return;
        EditorApplication.update -= Tick;
        EditorApplication.playModeStateChanged -= PlayModeChanged;
        if (Application.isBatchMode && SessionState.GetBool(RequestedKey, false))
            GymChaosVerifierExit.Quit(1);
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying) return;
        AudioListener.pause = true;
        try
        {
            GymVisitorDirector director = UnityEngine.Object.FindAnyObjectByType<GymVisitorDirector>();
            if (director == null || !GymOutdoorBuilder.IsBuilt) return;
            director.enabled = false;
            switch (phase)
            {
                case 0: BeginArrivalConvoy(); break;
                case 1: TickArrivalConvoy(); break;
                case 2: BeginBidirectionalTraffic(); break;
                case 3: TickBidirectionalTraffic(); break;
                case 4: BeginMeet(); break;
                case 5: TickMeet(); break;
                case 6: BeginEastPair(); break;
                case 7: TickEastPair(); break;
                case 8: BeginWalkerCross(); break;
                case 9: TickWalkerCross(); break;
                case 10: BeginPedestrianYield(); break;
                case 11: TickPedestrianYield(); break;
            }
            if (Now - started > 320d)
                throw new InvalidOperationException("Vehicle traffic verification timed out at phase " + phase + ".");
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            SessionState.EraseBool(RequestedKey);
            GymChaosVerifierExit.Quit(1);
        }
    }

    private static void BeginArrivalConvoy()
    {
        DisableSceneVehicles();
        first = GymVisitorVehicle.Create(BodybuilderIdentity.Arnold, 0, null, false);
        second = GymVisitorVehicle.Create(BodybuilderIdentity.Cbum, 2, null, false);
        first.DriveIn(() => firstDone = true);
        second.DriveIn(() => secondDone = true);
        phase = 1;
        phaseStarted = Now;
    }

    private static void TickArrivalConvoy()
    {
        TrackConcurrentTraffic();
        if (firstDone && secondDone)
        {
            if (!concurrentObserved || !spawnSeparatedObserved || minimumSeparation < 2.75f)
                throw new InvalidOperationException(
                    $"Arrival convoy failed concurrent={concurrentObserved} minimum={minimumSeparation:F2} " +
                    $"firstAtMinimum={minimumFirstPosition} secondAtMinimum={minimumSecondPosition}.");
            CleanupVehicles();
            phase = 2;
            phaseStarted = Now;
        }
        else if (Now - phaseStarted > 28d)
            throw new InvalidOperationException(
                $"Arrival convoy did not park smoothly firstDone={firstDone} " +
                $"firstPos={first?.transform.position} firstSpeed={first?.CurrentDriveSpeedForVerification:F2} " +
                $"firstBlocker={first?.LastTrafficBlockerForVerification} secondDone={secondDone} " +
                $"secondPos={second?.transform.position} secondSpeed={second?.CurrentDriveSpeedForVerification:F2} " +
                $"secondBlocker={second?.LastTrafficBlockerForVerification}.");
    }

    private static void BeginBidirectionalTraffic()
    {
        firstDone = false;
        secondDone = false;
        concurrentObserved = false;
        minimumSeparation = float.PositiveInfinity;
        first = GymVisitorVehicle.Create(BodybuilderIdentity.Zyzz, 1, null, true);
        second = GymVisitorVehicle.Create(BodybuilderIdentity.Arnold, 3, null, false);
        first.DriveOut(() => firstDone = true);
        second.DriveIn(() => secondDone = true);
        phase = 3;
        phaseStarted = Now;
    }

    private static void TickBidirectionalTraffic()
    {
        TrackConcurrentTraffic();
        if (firstDone && secondDone)
        {
            if (!concurrentObserved)
                throw new InvalidOperationException("Opposite lane vehicles were never moving concurrently.");
            if (minimumSeparation < 2.75f)
                throw new InvalidOperationException(
                    $"Opposite lane vehicles overlapped at {minimumSeparation:F2}m.");
            CleanupVehicles();
            phase = 4;
            phaseStarted = Now;
        }
        else if (Now - phaseStarted > 28d)
            throw new InvalidOperationException(
                $"Bidirectional traffic stalled outgoing={firstDone} incoming={secondDone} " +
                $"firstBlocker={first?.LastTrafficBlockerForVerification} " +
                $"secondBlocker={second?.LastTrafficBlockerForVerification}.");
    }

    private static void BeginMeet()
    {
        DisableSceneVehicles();
        first = GymVisitorVehicle.Create(BodybuilderIdentity.JayCutler, meets[trial].leave, null, true);
        second = GymVisitorVehicle.Create(BodybuilderIdentity.Cbum, meets[trial].arrive, null, true);
        firstDone = secondDone = seated = departureStarted = false;
        minimumSeparation = float.PositiveInfinity;
        phase = 5;
        phaseStarted = Now;
    }

    // A car leaving its bay and one arriving, both with seated drivers, must
    // both finish: neither may stop for the other for good, nor drive into it.
    private static void TickMeet()
    {
        if (!seated)
        {
            seated = Seat(first, BodybuilderIdentity.JayCutler) && Seat(second, BodybuilderIdentity.Cbum);
            if (!seated)
            {
                if (Now - phaseStarted > 8d)
                    throw new InvalidOperationException("Meet drivers could not be seated.");
                return;
            }
            departureStarted = meets[trial].gap <= 0f;
            if (departureStarted)
            {
                first.DriveOut(() => firstDone = true);
                PlaceHold();
            }
            second.DriveIn(() => secondDone = true);
            ResetMovement();
            return;
        }
        if (!departureStarted)
        {
            if (second.transform.position.x > first.transform.position.x + meets[trial].gap) return;
            departureStarted = true;
            first.DriveOut(() => firstDone = true);
            ResetMovement();
        }
        if (hold != null && (Now - holdPlacedAt) * TimeScale >= 10d) UnityEngine.Object.Destroy(hold);
        if (firstDone && secondDone)
        {
            Debug.Log($"GYMCHAOS_VEHICLE_MEET_OK gap={meets[trial].gap} minimum={minimumSeparation:F2} " +
                $"at={minimumFirstPosition} other={minimumSecondPosition}");
            first.ReleaseDriver();
            second.ReleaseDriver();
            foreach (EnemyFighter fighter in UnityEngine.Object.FindObjectsByType<EnemyFighter>(
                         FindObjectsSortMode.None))
                if (fighter.Identity == BodybuilderIdentity.JayCutler ||
                    fighter.Identity == BodybuilderIdentity.Cbum) fighter.gameObject.SetActive(false);
            CleanupVehicles();
            trial++;
            phase = trial < meets.Length ? 4 : 6;
            if (phase == 6) trial = 0;
            return;
        }
        if (!firstDone && !secondDone && first.IsDriving && second.IsDriving &&
            PlanarDistance(first.transform.position, second.transform.position) < 2.75f)
            throw new InvalidOperationException(
                $"Meet cars overlapped gap={meets[trial].gap} leaving={first.transform.position} " +
                $"arriving={second.transform.position}.");
        TrackConcurrentTraffic();
        FailIfStuck("Meet gap=" + meets[trial].gap);
    }

    // Something with a body in the lane, just inside the lot mouth.
    private static void PlaceHold()
    {
        hold = GameObject.CreatePrimitive(PrimitiveType.Cube);
        hold.name = "Meet Hold";
        hold.AddComponent<Rigidbody>().isKinematic = true;
        hold.transform.position = new Vector3(GymOutdoorBuilder.ParkingBounds.max.x - 4f,
            first.transform.position.y + 0.8f, first.AislePointForVerification.z + 1.1f);
        hold.transform.localScale = new Vector3(0.6f, 1.6f, 0.6f);
        holdPlacedAt = Now;
    }

    private static void BeginEastPair()
    {
        DisableSceneVehicles();
        int slot = eastFirstSlots[trial];
        first = GymVisitorVehicle.Create(BodybuilderIdentity.Zyzz, slot, null, true);
        second = GymVisitorVehicle.Create(BodybuilderIdentity.Cbum, 9 - slot, null, true);
        firstDone = secondDone = departureStarted = false;
        first.DriveOut(() => firstDone = true);
        ResetMovement();
        phase = 7;
        phaseStarted = Now;
    }

    private static void TickEastPair()
    {
        if (!departureStarted && (Now - phaseStarted) * TimeScale >= 0.5d)
        {
            departureStarted = true;
            second.DriveOut(() => secondDone = true);
        }
        if (firstDone && secondDone)
        {
            Debug.Log($"GYMCHAOS_VEHICLE_EAST_PAIR_OK firstSlot={eastFirstSlots[trial]}");
            CleanupVehicles();
            trial++;
            phase = trial < eastFirstSlots.Length ? 6 : 8;
            if (phase == 8) trial = 0;
            return;
        }
        FailIfStuck("East pair firstSlot=" + eastFirstSlots[trial]);
    }

    private static bool Seat(GymVisitorVehicle vehicle, BodybuilderIdentity identity)
    {
        foreach (EnemyFighter fighter in UnityEngine.Object.FindObjectsByType<EnemyFighter>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (fighter.Identity != identity) continue;
            if (fighter.IsSeatedInVehicle) return true;
            fighter.gameObject.SetActive(true);
            return vehicle.TrySeatArrivingDriver(fighter);
        }
        return false;
    }

    private static void ResetMovement()
    {
        movedAt = Now;
        lastFirstPosition = first.transform.position;
        lastSecondPosition = second.transform.position;
    }

    // Stuck: neither car has moved for a while, or one crawls past the limit.
    private static void FailIfStuck(string label)
    {
        if (PlanarDistance(first.transform.position, lastFirstPosition) > 0.1f ||
            PlanarDistance(second.transform.position, lastSecondPosition) > 0.1f)
        {
            ResetMovement();
        }
        if ((Now - movedAt) * TimeScale < 8d && Now - phaseStarted < 28d) return;
        throw new InvalidOperationException(
            $"{label} deadlocked firstDone={firstDone} firstPos={first.transform.position} " +
            $"firstBlocker={first.LastTrafficBlockerForVerification} secondDone={secondDone} " +
            $"secondPos={second.transform.position} " +
            $"secondBlocker={second.LastTrafficBlockerForVerification}.");
    }

    // A walker heading for their car meets a car leaving the lot: the walker
    // steps aside, and neither may then stand waiting for the other.
    private static void BeginWalkerCross()
    {
        MovePlayerInside();
        DisableSceneVehicles();
        first = GymVisitorVehicle.Create(BodybuilderIdentity.Cbum, 4, null, true);
        second = GymVisitorVehicle.Create(BodybuilderIdentity.Arnold, 2, null, true);
        firstDone = departureStarted = false;
        first.DriveOut(() => firstDone = true);
        phase = 9;
        phaseStarted = Now;
    }

    private static void TickWalkerCross()
    {
        if (!departureStarted)
        {
            if (first.transform.position.x < walkerCrosses[trial].carX) return;
            departureStarted = true;
            CreateWalker(walkerCrosses[trial].walker);
            phaseStarted = Now;
            carHeldSince = -1f;
            return;
        }
        // Game time: a walker who steps aside needs about a second, so a car
        // standing much longer means the yield point is still in its way.
        if (first.IsDriving && first.CurrentDriveSpeedForVerification < 0.12f &&
            first.LastTrafficBlockerForVerification == pedestrian.name)
        {
            if (carHeldSince < 0f) carHeldSince = Time.time;
            if (Time.time - carHeldSince > 4f)
                throw new InvalidOperationException(
                    $"Leaving car held by a walker who stepped aside trial={trial} car={first.transform.position} " +
                    $"walker={pedestrianFighter.VisitorPhysicsPosition} yielding={pedestrianAgent.IsYieldingToVehicle} " +
                    $"carForward={first.transform.forward} source={first.CurrentRouteClearanceSourceForVerification}.");
        }
        else carHeldSince = -1f;
        if (Now >= nextPedestrianSampleAt)
        {
            nextPedestrianSampleAt = Now + 1d;
            Debug.Log($"GYMCHAOS_VEHICLE_WALKER_SAMPLE car={first?.transform.position} blocker={first?.LastTrafficBlockerForVerification} " +
                $"walker={pedestrianFighter.VisitorPhysicsPosition} yielding={pedestrianAgent.IsYieldingToVehicle} " +
                $"yields={pedestrianAgent.VehicleYieldCountForVerification} reached={pedestrianAgent.HasReachedVehicle}");
        }
        if (firstDone && pedestrianAgent.HasReachedVehicle)
        {
            Debug.Log($"GYMCHAOS_VEHICLE_WALKER_CROSS_OK trial={trial} yields={pedestrianAgent.VehicleYieldCountForVerification}");
            DestroyWalker();
            CleanupVehicles();
            trial++;
            phase = trial < walkerCrosses.Length ? 8 : 10;
        }
        else if ((Now - phaseStarted) * TimeScale > 40d)
            throw new InvalidOperationException(
                $"Walker and leaving car deadlocked trial={trial} carDone={firstDone} car={first?.transform.position} " +
                $"carBlocker={first?.LastTrafficBlockerForVerification} walker={pedestrianFighter.VisitorPhysicsPosition} " +
                $"walkerReached={pedestrianAgent.HasReachedVehicle} walkerBlocker={pedestrianFighter.LastVisitorRouteBlocker}.");
    }

    private static void MovePlayerInside()
    {
        // The neutral save runs the tutorial, which wakes the player outside the
        // doors; this contract is about a player who is inside the gym.
        PlayerMovement player = UnityEngine.Object.FindAnyObjectByType<PlayerMovement>();
        if (player != null && GymDoorway.Instance != null)
        {
            CharacterController controller = player.GetComponent<CharacterController>();
            if (controller != null) controller.enabled = false;
            player.transform.position = GymDoorway.Instance.InteriorPoint;
            if (controller != null) controller.enabled = true;
        }
    }

    private static void BeginPedestrianYield()
    {
        firstDone = false;
        yieldingObserved = false;
        stoppedObserved = false;
        resumedObserved = false;
        audioMutedInsideObserved = false;
        MovePlayerInside();
        DisableSceneVehicles();
        first = GymVisitorVehicle.Create(BodybuilderIdentity.Cbum, 4, null, false);
        second = GymVisitorVehicle.Create(BodybuilderIdentity.Arnold, 2, null, true);
        Vector3 direction = Vector3.ProjectOnPlane(
            first.ArrivalRoadTurnPointForVerification - first.RoadPointForVerification,
            Vector3.up).normalized;
        CreateWalker(first.RoadPointForVerification + direction * 4.1f);
        Physics.SyncTransforms();
        first.DriveIn(() => firstDone = true);
        phase = 11;
        phaseStarted = Now;
    }

    private static void TickPedestrianYield()
    {
        yieldingObserved |= pedestrianAgent != null &&
            pedestrianAgent.VehicleYieldCountForVerification > 0;
        audioMutedInsideObserved |= first != null &&
            first.IsEngineMutedForVerification && first.IsHornMutedForVerification;
        if (Now >= nextPedestrianSampleAt)
        {
            nextPedestrianSampleAt = Now + 1d;
            Debug.Log($"GYMCHAOS_VEHICLE_PEDESTRIAN_SAMPLE state={pedestrianAgent?.State} pos={pedestrianFighter?.VisitorPhysicsPosition} target={pedestrianAgent?.TravelTargetForVerification} waypoint={pedestrianAgent?.VehicleExitWaypointForVerification} blocker={pedestrianFighter?.LastVisitorRouteBlocker} yielding={pedestrianAgent?.IsYieldingToVehicle} reached={pedestrianAgent?.HasReachedVehicle}");
        }
        stoppedObserved |= yieldingObserved && first != null &&
            first.CurrentDriveSpeedForVerification < 0.12f;
        resumedObserved |= yieldingObserved && pedestrianAgent != null &&
            !pedestrianAgent.IsYieldingToVehicle && first != null &&
            first.CurrentDriveSpeedForVerification > 2f;
        if (firstDone && pedestrianAgent != null && pedestrianAgent.HasReachedVehicle)
        {
            bool pedestrianFinished = pedestrianAgent != null &&
                pedestrianAgent.HasReachedVehicle;
            if (!yieldingObserved || !stoppedObserved || !resumedObserved ||
                !pedestrianFinished || !audioMutedInsideObserved)
                throw new InvalidOperationException(
                    $"Pedestrian yield contract failed yield={yieldingObserved} " +
                    $"stopped={stoppedObserved} resumed={resumedObserved} " +
                    $"pedestrianFinished={pedestrianFinished} " +
                    $"audioMutedInside={audioMutedInsideObserved}.");
            Debug.Log(
                "GYMCHAOS_VEHICLE_TRAFFIC_OK arrivalConvoy=True spawnSeparated=True " +
                "bidirectional=True oppositeLaneIgnored=True meet=True eastPair=True pedestrianYield=True walkerCross=True " +
                "pedestrianRouteResumed=True audioMutedInside=True");
            CleanupVehicles();
            DestroyWalker();
            SessionState.EraseBool(RequestedKey);
            GymChaosVerifierExit.Quit(0);
        }
        else if (Now - phaseStarted > 55d)
            throw new InvalidOperationException(
                $"Pedestrian yield timed out after 55s yield={yieldingObserved} " +
                $"stopped={stoppedObserved} resumed={resumedObserved} " +
                $"pedestrianFinished={pedestrianAgent?.HasReachedVehicle} " +
                $"pedestrianPosition={pedestrianFighter?.VisitorPhysicsPosition} " +
                $"pedestrianTarget={pedestrianAgent?.TravelTargetForVerification} " +
                $"pedestrianWaypoint={pedestrianAgent?.VehicleExitWaypointForVerification} " +
                $"pedestrianSpeed={pedestrianFighter?.CurrentPlanarSpeed:F2} " +
                $"audioMutedInside={audioMutedInsideObserved} " +
                $"vehicleSpeed={first?.CurrentDriveSpeedForVerification:F2} " +
                $"blocker={first?.LastTrafficBlockerForVerification}.");
    }

    // A visitor on foot walking to the car parked in `second`.
    private static void CreateWalker(Vector3 position)
    {
        pedestrian = new GameObject("Traffic Verifier Pedestrian");
        pedestrian.layer = EnemyFighter.EnemyCollisionLayer;
        pedestrian.name = "Traffic Verifier Pedestrian";
        pedestrian.transform.position = position;
        CapsuleCollider collider = pedestrian.AddComponent<CapsuleCollider>();
        collider.center = new Vector3(0f, 1.15f, 0f);
        collider.height = 2.3f;
        collider.radius = 0.48f;
        Rigidbody body = pedestrian.AddComponent<Rigidbody>();
        body.mass = 85f;
        body.linearDamping = 1.5f;
        body.angularDamping = 0.5f;
        pedestrianFighter = pedestrian.AddComponent<EnemyFighter>();
        pedestrianFighter.Configure(
            BodybuilderIdentity.JayCutler, null, 60f, false);
        pedestrianAgent = pedestrian.AddComponent<GymVisitorAgent>();
        pedestrianAgent.Configure(pedestrianFighter);
        pedestrianFighter.AttachVisitorAgent(pedestrianAgent);
        pedestrianAgent.PrepareVehicleYieldVerification();
        // Only one visitor may hold the shared parking connector. An ambient
        // visitor still walking it (timing-dependent, more likely under
        // parallel lanes) made the approach refuse to start; clear the scene.
        string connectorHolders = ClearSharedConnectorVisitors(pedestrianAgent);
        if (!pedestrianAgent.BeginVehicleApproach(
                second.PassengerPoint, second.BoardingReachDistance))
        {
            throw new InvalidOperationException(
                "Traffic verifier pedestrian could not start its external route: " +
                $"canDeactivate={pedestrianAgent.CanDeactivate} cleared=[{connectorHolders}].");
        }
    }

    private static void DestroyWalker()
    {
        if (pedestrian != null) UnityEngine.Object.Destroy(pedestrian);
        pedestrian = null;
        pedestrianFighter = null;
        pedestrianAgent = null;
    }

    private static void TrackConcurrentTraffic()
    {
        if (first == null || second == null || !first.IsDriving || !second.IsDriving ||
            !first.gameObject.activeInHierarchy || !second.gameObject.activeInHierarchy) return;
        concurrentObserved = true;
        float separation = PlanarDistance(first.transform.position, second.transform.position);
        spawnSeparatedObserved |= separation >= GymVisitorVehicle.SpawnSpacingForVerification - 0.1f;
        if (separation < minimumSeparation)
        {
            minimumSeparation = separation;
            minimumFirstPosition = first.transform.position;
            minimumSecondPosition = second.transform.position;
        }
    }

    private static float PlanarDistance(Vector3 a, Vector3 b)
    {
        return Vector3.ProjectOnPlane(a - b, Vector3.up).magnitude;
    }

    private static void CleanupVehicles()
    {
        if (first != null) UnityEngine.Object.Destroy(first.gameObject);
        if (second != null) UnityEngine.Object.Destroy(second.gameObject);
        first = null;
        second = null;
    }

    private static string ClearSharedConnectorVisitors(GymVisitorAgent keep)
    {
        var cleared = new System.Collections.Generic.List<string>();
        foreach (GymVisitorAgent agent in UnityEngine.Object.FindObjectsByType<GymVisitorAgent>(
                     FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (agent != null && agent != keep && agent.IsUsingSharedParkingConnector)
            {
                cleared.Add(agent.name + ":" + agent.State);
                agent.gameObject.SetActive(false);
            }
        }
        if (cleared.Count > 0)
        {
            Debug.Log("GYMCHAOS_TRAFFIC_CONNECTOR_CLEARED visitors=" + string.Join(",", cleared));
        }
        return string.Join(",", cleared);
    }

    private static void DisableSceneVehicles()
    {
        GymVisitorVehicle[] existing = UnityEngine.Object.FindObjectsByType<GymVisitorVehicle>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < existing.Length; i++)
        {
            if (existing[i] != null) existing[i].gameObject.SetActive(false);
        }
    }
}

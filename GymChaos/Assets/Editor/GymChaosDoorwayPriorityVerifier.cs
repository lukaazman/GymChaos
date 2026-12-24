using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class GymChaosDoorwayPriorityVerifier
{
    private const string RequestedKey = "GymChaos.DoorwayPriorityVerificationRequested";
    private static double startedAt;
    private static bool entryStarted;
    private static bool exitStarted;
    private static bool yielded;
    private static bool retreatReached;
    private static bool resumed;
    private static bool lastEntryYielding;
    private static int yieldTransitions;
    private static int resumeTransitions;
    private static bool completed;
    private static bool playerIsolated;
    private static bool raceActorsIsolated;
    private static EnemyFighter entrant;
    private static EnemyFighter leaver;
    private static GymVisitorAgent entryAgent;
    private static GymVisitorAgent exitAgent;
    private static GymVisitorVehicle exitVehicle;
    // Second stage: the entrant comes back from the protein store while the
    // other visitor leaves, and they meet outside the door.
    // The leaver is this far from the door when the shopper starts back, so
    // that both reach the door together.
    private const float ShopperStartDistance = 4f;
    private const double StoreMeetBudgetSeconds = 90d;
    private const float MetDistance = 4f;
    private static double storeStageAt;
    private static bool shopping;
    private static bool storeExitStarted;
    private static bool shopperReleased;
    private static int approachesBefore;
    private static float closest = float.PositiveInfinity;
    private static bool walkingToCar;

    static GymChaosDoorwayPriorityVerifier()
    {
        if (!SessionState.GetBool(RequestedKey, false)) return;
        Hook();
        EditorApplication.delayCall += ResumeAfterReload;
    }

    public static void Run()
    {
        ResetState();
        SessionState.SetBool(RequestedKey, true);
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        Hook();
        EditorApplication.isPlaying = true;
    }

    private static void Hook() => GymChaosVerifierHooks.Hook(Tick, PlayModeChanged);

    private static void ResumeAfterReload()
    {
        if (EditorApplication.isPlaying) StartTimer();
    }

    private static void StartTimer()
    {
        startedAt = GymChaosVerifierClock.ScenarioNow;
        Time.timeScale = 1f;
        AudioListener.pause = true;
    }

    private static void ResetState()
    {
        startedAt = 0d;
        entryStarted = false;
        exitStarted = false;
        yielded = false;
        retreatReached = false;
        resumed = false;
        lastEntryYielding = false;
        yieldTransitions = 0;
        resumeTransitions = 0;
        completed = false;
        playerIsolated = false;
        raceActorsIsolated = false;
        entrant = null;
        leaver = null;
        entryAgent = null;
        exitAgent = null;
        exitVehicle = null;
        storeStageAt = 0d;
        shopping = false;
        storeExitStarted = false;
        shopperReleased = false;
        approachesBefore = 0;
        closest = float.PositiveInfinity;
        walkingToCar = false;
    }

    private static void IsolateNonRaceActors(EnemyFighter inbound)
    {
        EnemyFighter[] fighters = UnityEngine.Object.FindObjectsByType<EnemyFighter>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        int disabled = 0;
        for (int index = 0; index < fighters.Length; index++)
        {
            EnemyFighter fighter = fighters[index];
            if (fighter == null || fighter == inbound ||
                fighter.Identity == BodybuilderIdentity.Cbum)
                continue;

            GymVisitorAgent agent = fighter.GetComponent<GymVisitorAgent>();
            if (agent != null) agent.CancelForCombat();
            fighter.gameObject.SetActive(false);
            disabled++;
        }
        Debug.Log(
            $"GYMCHAOS_DOORWAY_PRIORITY_NON_RACE_ACTORS_HIDDEN count={disabled}");
    }

    private static void PlayModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredPlayMode)
        {
            StartTimer();
            return;
        }
        if (state != PlayModeStateChange.EnteredEditMode) return;
        EditorApplication.update -= Tick;
        EditorApplication.playModeStateChanged -= PlayModeChanged;
        bool wasRequested = SessionState.GetBool(RequestedKey, false);
        SessionState.EraseBool(RequestedKey);
        if (Application.isBatchMode && wasRequested)
            GymChaosVerifierExit.Quit(completed ? 0 : 1);
    }

    private static void TickStoreMeet(GymVisitorDirector director)
    {
        GymDoorway door = GymDoorway.Instance;
        if (!shopping)
        {
            // Refused until the entrant roams freely again.
            shopping = entryAgent.BeginProteinStoreVisit(door, 600f);
        }
        else if (!storeExitStarted)
        {
            if (entryAgent.IsDwellingInStoreForVerification)
            {
                approachesBefore = exitAgent.CompletedVehicleApproaches;
                if (!director.BeginCbumDepartureForVerification(out leaver, out exitVehicle))
                    throw new InvalidOperationException("Cbum exit could not be started while the shopper dwells.");
                storeExitStarted = true;
            }
        }
        else if (!shopperReleased)
        {
            float toDoor = Vector3.ProjectOnPlane(
                leaver.VisitorPhysicsPosition - door.InteriorPoint, Vector3.up).magnitude;
            if (toDoor <= ShopperStartDistance)
            {
                entryAgent.EndStoreDwellForVerification();
                shopperReleased = true;
                Debug.Log($"GYMCHAOS_DOORWAY_STORE_MEET_STARTED shopper={entrant.Identity} leaver={leaver.Identity}");
            }
        }
        else
        {
            // The paused director does this once the leaver is out.
            if (!walkingToCar && exitAgent.HasLeftGym)
            {
                walkingToCar = exitAgent.BeginVehicleApproach(
                    exitVehicle.BoardingPointFor(leaver), exitVehicle.BoardingReachFor(leaver));
            }
            closest = Mathf.Min(closest, Vector3.ProjectOnPlane(
                leaver.VisitorPhysicsPosition - entrant.VisitorPhysicsPosition, Vector3.up).magnitude);
            if (exitAgent.CompletedVehicleApproaches > approachesBefore &&
                entryAgent.IsInsideGym && !entryAgent.IsStoreVisitActive)
            {
                if (closest > MetDistance)
                    throw new InvalidOperationException($"The shopper and the leaver never met: closest={closest:F1}.");
                completed = true;
                Debug.Log($"GYMCHAOS_DOORWAY_STORE_MEET_OK closest={closest:F1}");
                EditorApplication.isPlaying = false;
                return;
            }
        }
        if (GymChaosVerifierClock.ScenarioNow - storeStageAt > StoreMeetBudgetSeconds)
        {
            throw new TimeoutException(
                $"Store meet timed out: shopping={shopping} leaving={storeExitStarted} released={shopperReleased} " +
                $"closest={closest:F1} shopperState={entryAgent.State} shopperPosition={entrant.VisitorPhysicsPosition} " +
                $"leaverState={exitAgent.State} leaverPosition={leaver.VisitorPhysicsPosition} " +
                $"shopperBlocker={entrant.LastVisitorRouteBlocker} leaverBlocker={leaver.LastVisitorRouteBlocker}.");
        }
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying) return;
        Time.timeScale = GymChaosVerifierClock.ScenarioTimeScale;
        AudioListener.pause = true;
        if (startedAt <= 0d) StartTimer();
        double elapsed = GymChaosVerifierClock.ScenarioNow - startedAt;
        try
        {
            GymVisitorDirector director = UnityEngine.Object.FindAnyObjectByType<GymVisitorDirector>();
            if (director == null || !GymOutdoorBuilder.IsBuilt || elapsed < 2d) return;
            if (!playerIsolated)
            {
                PlayerMovement player = UnityEngine.Object.FindAnyObjectByType<PlayerMovement>();
                if (player == null) return;
                CharacterController controller = player.GetComponent<CharacterController>();
                if (controller != null) controller.enabled = false;
                player.enabled = false;
                player.transform.position += new Vector3(1000f, 0f, 1000f);
                Physics.SyncTransforms();
                playerIsolated = true;
                Debug.Log(
                    $"GYMCHAOS_DOORWAY_PRIORITY_TEST_PLAYER_CLEAR position={player.transform.position}");
            }
            if (storeStageAt > 0d)
            {
                TickStoreMeet(director);
                return;
            }
            if (!entryStarted)
            {
                director.PauseVisitorScheduleForVerification();
                if (!director.BeginEntryForVerification(BodybuilderIdentity.Cbum, out entrant))
                    throw new InvalidOperationException("No inbound visitor could be started.");
                entryAgent = entrant.GetComponent<GymVisitorAgent>();
                if (entryAgent == null) throw new InvalidOperationException("Inbound visitor agent is missing.");
                entryStarted = true;
                Debug.Log($"GYMCHAOS_DOORWAY_PRIORITY_ENTRY_STARTED enemy={entrant.Identity}");
            }
            if (entryStarted && !raceActorsIsolated)
            {
                IsolateNonRaceActors(entrant);
                raceActorsIsolated = true;
            }
            // The walker leaves the queue waypoint 0.55 m out: a 0.60 m trigger left a
            // 5 cm window that slow frames stepped over, so the exit never started.
            if (!exitStarted && entryAgent.IsWithinDoorwayEntryQueueForVerification(1.2f))
            {
                if (!director.BeginCbumDepartureForVerification(out leaver, out exitVehicle))
                    throw new InvalidOperationException("Cbum exit could not be started at the inbound queue point.");
                exitAgent = leaver.GetComponent<GymVisitorAgent>();
                if (exitAgent == null) throw new InvalidOperationException("Outbound visitor agent is missing.");
                exitStarted = true;
                Debug.Log($"GYMCHAOS_DOORWAY_PRIORITY_EXIT_STARTED inbound={entrant.Identity} outbound={leaver.Identity}");
            }
            if (exitStarted)
            {
                bool entryYieldingNow = entryAgent.IsDoorwayEntryYieldingForVerification;
                if (entryYieldingNow && !lastEntryYielding) yieldTransitions++;
                if (!entryYieldingNow && lastEntryYielding) resumeTransitions++;
                lastEntryYielding = entryYieldingNow;
                yielded |= entryYieldingNow;
                retreatReached |= yielded && entryAgent.IsAtDoorwayEntryQueueForVerification;
                resumed |= yielded && !entryAgent.IsDoorwayEntryYieldingForVerification &&
                    !entryAgent.IsAtDoorwayEntryQueueForVerification && !entryAgent.HasEnteredGym;
                bool bothCompleted = leaver != null && exitVehicle != null &&
                    exitAgent.HasCompletedDoorExit && entryAgent.HasEnteredGym;
                if (bothCompleted && yielded && retreatReached && resumed && yieldTransitions == 1 && resumeTransitions == 1 &&
                    exitAgent.IsDoorwayExitClearForVerification &&
                    exitAgent.DoorwayExitClearanceReleasedForVerification &&
                    exitAgent.DoorwayExitRecoveryCountForVerification == 0)
                {
                    storeStageAt = GymChaosVerifierClock.ScenarioNow;
                    Debug.Log(
                        $"GYMCHAOS_VISITOR_DOORWAY_PRIORITY_OK " +
                        $"priorityGranted={yielded} retreatReached={retreatReached} " +
                        $"exitClear={exitAgent.IsDoorwayExitClearForVerification} " +
                        $"clearanceLatched={exitAgent.DoorwayExitClearanceReleasedForVerification} " +
                        $"yieldTransitions={yieldTransitions} resumeTransitions={resumeTransitions} " +
                        $"resumed={resumed} bothCompleted={bothCompleted} exitRecoveries={exitAgent.DoorwayExitRecoveryCountForVerification}");
                    return;
                }
            }
            if (elapsed > 150d)
            {
                throw new TimeoutException(
                    $"Doorway race timed out: entryStarted={entryStarted} exitStarted={exitStarted} " +
                    $"yielded={yielded} retreatReached={retreatReached} resumed={resumed} " +
                    $"entryState={entryAgent?.State} entryPosition={entrant?.VisitorPhysicsPosition} " +
                    $"exitState={exitAgent?.State} exitPosition={leaver?.VisitorPhysicsPosition} "+
                    $"exitClear={exitAgent?.IsDoorwayExitClearForVerification} " +
                    $"exitClearance={exitAgent?.DoorwayExitClearanceMetersForVerification:0.00} " +
                    $"clearanceLatched={exitAgent?.DoorwayExitClearanceReleasedForVerification} " +
                    $"yieldTransitions={yieldTransitions} resumeTransitions={resumeTransitions} " +
                    $"entryBlocker={entrant?.LastVisitorRouteBlocker} exitBlocker={leaver?.LastVisitorRouteBlocker}.");
            }
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            // Keep RequestedKey: the edit-mode handler needs it to exit 1 instead of hanging.
            EditorApplication.isPlaying = false;
        }
    }
}

#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Deterministic check of the visitor unstick rules used after repeated failed
/// exit reroutes: a standing member blocks the route probe until the visitor
/// takes a crowd pass through that member, and a loose prop blocks it until
/// the visitor may push loose items. Clearing the recovery restores both.
/// </summary>
[InitializeOnLoad]
public static class GymChaosVisitorUnstickVerifier
{
    private const string RequestedKey = "GymChaos.VisitorUnstickVerificationRequested";
    private const float ProbeDistance = 2.2f;
    private const float BlockerOffset = 1.2f;
    private static double startedAt;
    private static EnemyFighter autoEndVisitor;
    private static EnemyFighter autoEndMember;
    private static double autoEndStartedAt;
    // Squat approach stages: walker, its station and the stage deadline.
    private static int approachStage;
    private static EnemyFighter approachWalker;
    private static EnemyFighter approachBlocker;
    private static GymExerciseStation approachStation;
    private static GymExerciseStation secondStation;
    private static GymExerciseStation thirdStation;
    private static Vector3 approachBlockerSpot;
    private static double approachStartedAt;
    private static double blockerReachedAt;
    private static readonly System.Collections.Generic.List<EnemyFighter> approachCandidates =
        new System.Collections.Generic.List<EnemyFighter>();
    private static bool finished;
    private static int resultCode;

    static GymChaosVisitorUnstickVerifier()
    {
        if (!SessionState.GetBool(RequestedKey, false))
        {
            return;
        }
        Hook();
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlaying) startedAt = Time.timeAsDouble;
        };
    }

    [MenuItem("Tools/GymChaos/Run Visitor Unstick Verification")]
    public static void Run()
    {
        finished = false;
        resultCode = 1; GymChaosVerifierExit.Record(resultCode);
        autoEndVisitor = null;
        autoEndMember = null;
        approachStage = 0;
        approachWalker = approachBlocker = null;
        approachStation = secondStation = thirdStation = null;
        blockerReachedAt = 0d;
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
            startedAt = Time.timeAsDouble;
            return;
        }
        if (state != PlayModeStateChange.EnteredEditMode) return;
        EditorApplication.update -= Tick;
        EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        SessionState.EraseBool(RequestedKey);
        if (Application.isBatchMode) GymChaosVerifierExit.Exit(resultCode);
    }

    private static void Tick()
    {
        if (finished || !EditorApplication.isPlaying) return;
        double elapsed = Time.timeAsDouble - startedAt;
        try
        {
            if (approachStage < 0)
            {
                TryStartFirstApproach();
                return;
            }
            if (approachStage > 0)
            {
                TickApproach();
                return;
            }
            if (autoEndVisitor != null)
            {
                // Stage 2: the pass must end by itself once the two are apart.
                if (autoEndVisitor.VisitorCrowdPassForVerification == null)
                {
                    Require(CountCollidingPairs(autoEndVisitor, autoEndMember) > 0,
                        "the automatic end did not restore the collision pairs");
                    Debug.Log($"GYMCHAOS_VISITOR_UNSTICK_OK visitor={autoEndVisitor.Identity} " +
                        $"member={autoEndMember.Identity} autoEnd=True");
                    BeginApproachStages();
                }
                else if (Time.timeAsDouble - autoEndStartedAt > 5d)
                {
                    throw new InvalidOperationException("crowd pass did not end after the member moved away");
                }
                return;
            }

            if (!GymInteriorBuilder.TryGetMainGymBounds(out Bounds gym) || elapsed < 4d)
            {
                if (elapsed > 45d) throw new InvalidOperationException("Gym was not built.");
                return;
            }

            EnemyFighter visitor = null;
            EnemyFighter member = null;
            var candidates = new System.Collections.Generic.List<EnemyFighter>();
            CollectVisitors(candidates);
            if (candidates.Count > 0) visitor = candidates[0];
            if (candidates.Count > 1) member = candidates[1];
            PickupItem prop = null;
            foreach (PickupItem item in UnityEngine.Object.FindObjectsByType<PickupItem>(FindObjectsSortMode.None))
            {
                Rigidbody itemBody = item != null ? item.GetComponent<Rigidbody>() : null;
                Collider itemCollider = item != null ? item.GetComponentInChildren<Collider>() : null;
                // A prop big enough to fill the probe capsule, not held by anyone.
                // Floor props from GymLooseItemSpawner (balls, foam roller, step);
                // plates and bars have their own gym-equipment route rules.
                if (itemBody != null && !itemBody.isKinematic && !item.IsHeld && itemCollider != null &&
                    item.name.StartsWith("Loose Item - ", StringComparison.Ordinal) &&
                    itemCollider.bounds.size.x >= 0.2f && itemCollider.bounds.size.y >= 0.2f &&
                    itemCollider.bounds.size.z >= 0.2f)
                { prop = item; break; }
            }
            if (visitor == null || member == null || prop == null)
            {
                if (elapsed > 45d)
                    throw new InvalidOperationException(
                        $"Scene is missing actors: visitor={visitor} member={member} prop={prop}.");
                return;
            }

            // 0) Grazing the north end of the parking-side wall (a bus passenger
            //    pushed there by another walker) must still leave a way to move.
            Place(member.transform, gym.center + new Vector3(0f, 0f, -200f));
            GameObject wall = GameObject.Find("Outdoor Boundary - Path Outer Middle");
            Require(wall != null, "the path wall was not built");
            Bounds wallBounds = wall.GetComponent<Collider>().bounds;
            Vector3 corner = new Vector3(wallBounds.min.x, visitor.transform.position.y, wallBounds.max.z);
            Vector3 doorQueue = new Vector3(168.35f, corner.y, 14.09f);
            Place(visitor.transform, corner + new Vector3(-0.45f, 0f, 0.19f));
            Require(visitor.ExteriorStepForVerification(doorQueue) != Vector3.zero,
                $"wedged on the wall end at {visitor.transform.position} blocker={visitor.LastVisitorRouteBlocker}");

            // Park the member and the prop well away, then find an open lane.
            Place(member.transform, gym.center + new Vector3(0f, 0f, -200f));
            Place(prop.transform, gym.center + new Vector3(3f, 20f, -200f));
            if (!TryFindOpenLane(visitor, gym, out Vector3 origin, out Vector3 direction))
                throw new InvalidOperationException("No open 2.2 m lane was found in the gym.");
            Vector3 blockerSpot = origin + direction * BlockerOffset;
            Place(visitor.transform, origin);

            // 1) Crowd pass through a standing member.
            Place(member.transform, blockerSpot);
            Require(!visitor.IsVisitorExternalPathClearFrom(origin, direction, ProbeDistance),
                "a member standing in the lane did not block the route probe");

            visitor.TryVisitorCrowdPassRouteBlocker();
            Require(visitor.VisitorCrowdPassForVerification == member,
                $"crowd pass did not select the member: selected={visitor.VisitorCrowdPassForVerification} " +
                $"member={member.name} aggressive={member.IsAggressive} dead={member.IsDead} " +
                $"blocker={visitor.LastVisitorRouteBlocker}");
            Require(CountCollidingPairs(visitor, member) == 0,
                $"crowd pass left {CountCollidingPairs(visitor, member)} enabled collider pairs colliding");
            Require(visitor.IsVisitorExternalPathClearFrom(origin, direction, ProbeDistance),
                "route probe still blocked by the crowd-pass member: " + visitor.LastVisitorRouteBlocker);
            visitor.ClearVisitorStuckRecovery();
            Require(CountCollidingPairs(visitor, member) > 0,
                "clearing the recovery did not restore the collision pairs");
            Require(!visitor.IsVisitorExternalPathClearFrom(origin, direction, ProbeDistance),
                "the member no longer blocks after the crowd pass was cleared");

            // 2) Pushing a loose prop. Members are ignored here (other ambient
            //    members may walk by); only the prop is under test.
            Place(member.transform, gym.center + new Vector3(0f, 0f, -200f));
            // Centre the prop at the probe capsule's mid height; nothing
            // simulates between placing it and the probes below.
            Place(prop.transform, blockerSpot + Vector3.up * 0.9f);
            Require(!visitor.IsVisitorExternalPathClearFrom(origin, direction, ProbeDistance, true),
                $"a loose prop in the lane did not block the route probe: {prop.name} blocker={visitor.LastVisitorRouteBlocker}");
            visitor.SetVisitorPushesLooseItems(true);
            Require(visitor.IsVisitorExternalPathClearFrom(origin, direction, ProbeDistance, true),
                "route probe still blocked by a pushable loose prop: " + visitor.LastVisitorRouteBlocker);
            visitor.ClearVisitorStuckRecovery();
            Require(!visitor.IsVisitorExternalPathClearFrom(origin, direction, ProbeDistance, true),
                "the loose prop no longer blocks after the recovery was cleared");

            // 3) Take the pass again, then move the member away: FixedUpdate ends it.
            Place(prop.transform, gym.center + new Vector3(3f, 20f, -200f));
            Place(member.transform, blockerSpot);
            Require(!visitor.IsVisitorExternalPathClearFrom(origin, direction, ProbeDistance),
                "the member did not block before the automatic-end check");
            visitor.TryVisitorCrowdPassRouteBlocker();
            Require(visitor.VisitorCrowdPassForVerification == member, "second crowd pass was not taken");
            Place(member.transform, origin + direction * 6f);
            autoEndVisitor = visitor;
            autoEndMember = member;
            autoEndStartedAt = Time.timeAsDouble;
        }
        catch (Exception exception)
        {
            Debug.LogError("GYMCHAOS_VISITOR_UNSTICK_FAILED " + exception.Message);
            Finish(1);
        }
    }

    // The CI stall: a visitor walking to a squat station gave up within ~2 s
    // when a member stood in its way or when it stood inside the cage of a
    // station it had just dropped. It must reach a station instead.
    // A real visitor and an ordinary member: no police, Goku or staff, and
    // nobody whose colliders are off (driving, on a treadmill, carried).
    // Sorted by identity, not by scene order.
    private static void CollectVisitors(System.Collections.Generic.List<EnemyFighter> candidates)
    {
        candidates.Clear();
        foreach (EnemyFighter fighter in UnityEngine.Object.FindObjectsByType<EnemyFighter>(
                     FindObjectsSortMode.None))
        {
            if (fighter == null || fighter.IsDead || fighter.IsAggressive ||
                fighter.IsSeatedInVehicle || fighter.IsRidingVehicleForVerification ||
                fighter.IsOnTreadmill || fighter.IsCarriedByPlayer ||
                fighter.GetComponent<Rigidbody>() == null ||
                fighter.GetComponent<GymVisitorAgent>() == null ||
                fighter.Identity == BodybuilderIdentity.Goku ||
                fighter.Identity == BodybuilderIdentity.Ronnie ||
                fighter.Identity == BodybuilderIdentity.Manwithsuit1 ||
                fighter.Identity == BodybuilderIdentity.Mark) continue;
            candidates.Add(fighter);
        }
        candidates.Sort((x, y) => x.Identity.CompareTo(y.Identity));
    }

    private static void BeginApproachStages()
    {
        // Brings every visitor inside and stops the schedule, so no visitor
        // drives off or starts its own workout during the stages.
        UnityEngine.Object.FindAnyObjectByType<GymVisitorDirector>()?.SuspendVisitorSimulationForVerification();
        StandUpDrivers();
        CollectVisitors(approachCandidates);
        var stations = new System.Collections.Generic.List<GymExerciseStation>();
        foreach (GymExerciseStation candidate in UnityEngine.Object.FindObjectsByType<GymExerciseStation>(
                     FindObjectsSortMode.None))
        {
            if (candidate != null && candidate.IsSquat && candidate.HasAuthoredSquatBar)
            {
                stations.Add(candidate);
            }
        }
        stations.Sort((x, y) => string.CompareOrdinal(x.EquipmentName, y.EquipmentName));
        Require(stations.Count >= 3 && stations[0].EquipmentName == "Cage (1)" &&
            stations[1].EquipmentName == "Cage (2)", "expected squat stations Cage (1) and Cage (2)");
        Require(approachCandidates.Count >= 4, $"need four visitors, found {approachCandidates.Count}");
        approachStation = stations[0];
        secondStation = stations[1];
        thirdStation = stations[2];
        approachStage = -1;
        approachStartedAt = Time.timeAsDouble;
    }

    // A visitor that had not parked yet stays in its car seat after the
    // suspend and would not count: stand it up by the door.
    private static void StandUpDrivers()
    {
        GymDoorway doorway = GymDoorway.Instance;
        Require(doorway != null, "no doorway");
        int stoodUp = 0;
        foreach (EnemyFighter fighter in UnityEngine.Object.FindObjectsByType<EnemyFighter>(FindObjectsSortMode.None))
        {
            if (fighter.IsSeatedInVehicle)
            {
                fighter.EndVisitorVehicleSeat(doorway.InteriorPoint + Vector3.right * (1.5f * stoodUp++), Quaternion.identity);
            }
        }
    }

    // A visitor may still be squatting on its own schedule: start when both
    // cages are free.
    private static void TryStartFirstApproach()
    {
        if (approachStation.IsOccupied || secondStation.IsOccupied)
        {
            Require(Time.timeAsDouble - approachStartedAt < 60d, "Cage (1) and Cage (2) stayed occupied for 60 s");
            return;
        }

        // Stage 1: the walker stands inside Cage (1) after its approach there
        // was dropped, and now walks to Cage (2).
        approachWalker = approachCandidates[0];
        approachBlocker = null;
        approachWalker.SetVisitorSpawnPose(approachStation.EnemyPosition, approachStation.EnemyRotation);
        // The body snapped but the transform has not yet: sync it, or the
        // deadlift platform guard still reads the old position and shoves back.
        Rigidbody snapped = approachWalker.GetComponent<Rigidbody>();
        approachWalker.transform.SetPositionAndRotation(snapped.position, snapped.rotation);
        Physics.SyncTransforms();
        Require(approachStation.TryReserveEnemySquatApproach(approachWalker), "could not reserve Cage (1)");
        approachStation.CancelEnemySquatApproach(approachWalker);
        StartApproach(secondStation, 1);
    }

    private static void StartBlockedApproach(EnemyFighter walker, EnemyFighter blocker,
        GymExerciseStation target, float blockerDistance, int stageNumber)
    {
        approachWalker = walker;
        approachBlocker = blocker;
        blockerReachedAt = 0d;
        GymDoorway doorway = GymDoorway.Instance;
        Require(doorway != null, "no doorway");
        Vector3 start = doorway.InteriorPoint;
        start.y = walker.transform.position.y;
        Place(walker.transform, start);
        // The mouth is behind the squat pose; the open floor spot is on the
        // way there.
        Vector3 toward = blockerDistance < 3f
            ? target.EnemyRotation * Vector3.back
            : start - target.EnemyPosition;
        approachBlockerSpot = target.EnemyPosition +
            Vector3.ProjectOnPlane(toward, Vector3.up).normalized * blockerDistance;
        approachBlockerSpot.y = blocker.transform.position.y;
        Place(blocker.transform, approachBlockerSpot);
        walker.GetComponent<GymVisitorAgent>().MarkInitialInside();
        StartApproach(target, stageNumber);
    }

    // The mouth blocker leaves a while after the walker has come up to it.
    private static bool TryReleaseMouthBlocker()
    {
        if (approachStage != 3)
        {
            return false;
        }
        if (blockerReachedAt <= 0d &&
            GymShared.FlatDistance(approachWalker.VisitorPhysicsPosition, approachBlockerSpot) < 2.2f)
        {
            blockerReachedAt = Time.timeAsDouble;
        }
        if (blockerReachedAt <= 0d || Time.timeAsDouble - blockerReachedAt < 3d)
        {
            return false;
        }
        Place(approachBlocker.transform, new Vector3(0f, 0f, -200f));
        approachBlocker = null;
        return true;
    }

    private static void StartApproach(GymExerciseStation target, int stageNumber)
    {
        GymVisitorAgent agent = approachWalker.GetComponent<GymVisitorAgent>();
        Require(agent.State == GymVisitorAgent.VisitorState.FreeRoaming &&
            agent.BeginWorkoutApproach(target, 6, 0.65f),
            $"stage {stageNumber}: workout approach to {target.EquipmentName} was refused (state={agent.State})");
        approachStage = stageNumber;
        approachStartedAt = Time.timeAsDouble;
        Debug.Log($"GYMCHAOS_VISITOR_APPROACH_STAGE stage={stageNumber} walker={approachWalker.Identity} " +
            $"station={target.EquipmentName} from={approachWalker.VisitorPhysicsPosition} " +
            $"blocker={(approachBlocker != null ? approachBlocker.Identity.ToString() : "none")}");
    }

    private static void TickApproach()
    {
        GymVisitorAgent agent = approachWalker.GetComponent<GymVisitorAgent>();
        GymExerciseStation target = approachStage == 1 ? secondStation
            : approachStage == 2 ? approachStation : thirdStation;
        ParkBystanders();
        RequireNoClipping(approachWalker, agent);
        if (approachBlocker != null && !TryReleaseMouthBlocker())
        {
            // A member who does not step aside, like the head-on case.
            Place(approachBlocker.transform, approachBlockerSpot);
        }
        if (agent.IsWorkoutActive && target.EnemyOccupant == approachWalker)
        {
            Debug.Log($"GYMCHAOS_VISITOR_APPROACH_REACHED stage={approachStage} walker={approachWalker.Identity} " +
                $"station={target.EquipmentName} seconds={Time.timeAsDouble - approachStartedAt:F1} " +
                $"crowdPass={approachWalker.VisitorCrowdPassForVerification != null}");
            if (approachStage == 3)
            {
                Debug.Log("GYMCHAOS_VISITOR_APPROACH_YIELD_OK");
                Finish(0);
                return;
            }
            if (approachStage == 1)
            {
                // Stage 2: a long walk from the door to Cage (1), past a
                // member who stands still on open floor.
                StartBlockedApproach(approachCandidates[1], approachCandidates[2], approachStation, 4.5f, 2);
                return;
            }
            // Stage 3: the member stands in the mouth of the third rack. There
            // is no room to pass: the walker must wait for it to leave.
            StartBlockedApproach(approachCandidates[2], approachCandidates[3], thirdStation, 2.2f, 3);
            return;
        }
        Require(agent.State == GymVisitorAgent.VisitorState.ApproachingWorkout ||
            agent.State == GymVisitorAgent.VisitorState.Squatting,
            $"stage {approachStage}: {approachWalker.Identity} gave up the approach to {target.EquipmentName}: " +
            $"state={agent.State} seconds={Time.timeAsDouble - approachStartedAt:F1} position={approachWalker.transform.position} blocker={approachWalker.LastVisitorRouteBlocker}");
        Require(agent.WorkoutStationForVerification == target,
            $"stage {approachStage}: {approachWalker.Identity} dropped {target.EquipmentName} for " +
            $"{(agent.WorkoutStationForVerification != null ? agent.WorkoutStationForVerification.EquipmentName : "none")} " +
            $"seconds={Time.timeAsDouble - approachStartedAt:F1} position={approachWalker.transform.position} " +
            $"blocker={approachWalker.LastVisitorRouteBlocker}");
        Require(Time.timeAsDouble - approachStartedAt < 45d,
            $"stage {approachStage}: {approachWalker.Identity} did not reach {target.EquipmentName} in 45 s: " +
            $"position={approachWalker.transform.position} blocker={approachWalker.LastVisitorRouteBlocker}");
    }

    // A roaming member that stops in a rack mouth changes the scenario: only
    // the walker, its blocker and members still working out stay in the gym.
    private static void ParkBystanders()
    {
        int parked = 0;
        foreach (EnemyFighter other in UnityEngine.Object.FindObjectsByType<EnemyFighter>(FindObjectsSortMode.None))
        {
            GymVisitorAgent member = other.GetComponent<GymVisitorAgent>();
            if (other == approachWalker || other == approachBlocker || other.IsSeatedInVehicle ||
                (member != null && member.State != GymVisitorAgent.VisitorState.FreeRoaming)) continue;
            Place(other.transform, new Vector3(3f * ++parked, 0f, -200f));
        }
    }

    // Nobody walks through anybody or through a rack: the walker's body capsule
    // may only touch other members and cage parts, not sink into them.
    private static void RequireNoClipping(EnemyFighter walker, GymVisitorAgent agent)
    {
        if (agent.State != GymVisitorAgent.VisitorState.ApproachingWorkout) return;
        CapsuleCollider body = walker.GetComponent<CapsuleCollider>();
        // Fighters collide through their hitboxes; the body capsule is
        // disabled. Torsos only: animated arms brush by a few centimetres.
        Collider[] mine = Array.FindAll(walker.GetComponentsInChildren<Collider>(), IsTorso);
        Require(mine.Length > 0, "the walker has no torso hitboxes");
        foreach (EnemyFighter other in UnityEngine.Object.FindObjectsByType<EnemyFighter>(FindObjectsSortMode.None))
        {
            if (other == walker) continue;
            foreach (Collider theirs in Array.FindAll(other.GetComponentsInChildren<Collider>(), IsTorso))
            {
                foreach (Collider own in mine) RequireApart(own, theirs, "member " + other.Identity);
            }
        }
        // Rack parts are non-convex meshes: overlap the body shrunk by the
        // allowed touch depth instead of computing a penetration.
        Vector3 center = body.transform.TransformPoint(body.center);
        float scale = body.transform.lossyScale.x;
        float radius = body.radius * scale - 0.06f;
        Vector3 half = Vector3.up * Mathf.Max(0f, body.height * scale * 0.5f - body.radius * scale);
        foreach (Collider part in Physics.OverlapCapsule(center - half, center + half, radius, ~0, QueryTriggerInteraction.Ignore))
        {
            foreach (GymExerciseStation station in new[] { approachStation, secondStation, thirdStation })
            {
                // Floor rails are stepped over, as the movement probes do.
                if (part.transform.IsChildOf(station.EquipmentRoot) && part.GetComponentInParent<PickupItem>() == null &&
                    part.bounds.max.y > walker.VisitorPhysicsPosition.y + 0.3f)
                {
                    throw new InvalidOperationException(
                        $"stage {approachStage}: {approachWalker.Identity} walked into {station.EquipmentName}/{part.name} at {body.transform.position}");
                }
            }
        }
    }

    private static bool IsTorso(Collider part) => part.name.StartsWith("Chest", StringComparison.Ordinal) ||
        part.name.StartsWith("Abdomen", StringComparison.Ordinal) ||
        part.name.StartsWith("Pelvis", StringComparison.Ordinal);

    private static void RequireApart(Collider body, Collider other, string what)
    {
        if (!body.enabled || body.isTrigger || !other.enabled || other.isTrigger) return;
        if (Physics.ComputePenetration(body, body.transform.position, body.transform.rotation,
                other, other.transform.position, other.transform.rotation, out _, out float depth) &&
            depth > 0.06f)
        {
            throw new InvalidOperationException(
                $"stage {approachStage}: {approachWalker.Identity} sank {depth:F2} m into {what} at {body.transform.position}");
        }
    }

    private static bool TryFindOpenLane(EnemyFighter visitor, Bounds gym, out Vector3 origin, out Vector3 direction)
    {
        float floorY = visitor.transform.position.y;
        for (int x = -3; x <= 3; x++)
        {
            for (int z = -3; z <= 3; z++)
            {
                origin = new Vector3(gym.center.x + x * 2.5f, floorY, gym.center.z + z * 2.5f);
                for (int turn = 0; turn < 4; turn++)
                {
                    direction = Quaternion.Euler(0f, turn * 90f, 0f) * Vector3.forward;
                    if (visitor.IsVisitorExternalPathClearFrom(origin, direction, ProbeDistance))
                    {
                        return true;
                    }
                }
            }
        }
        origin = Vector3.zero;
        direction = Vector3.forward;
        return false;
    }

    private static void Place(Transform target, Vector3 position)
    {
        Rigidbody body = target.GetComponent<Rigidbody>();
        if (body != null)
        {
            body.linearVelocity = Vector3.zero;
            body.position = position;
        }
        target.position = position;
        Physics.SyncTransforms();
    }

    private static int CountCollidingPairs(EnemyFighter a, EnemyFighter b)
    {
        int count = 0;
        foreach (Collider mine in a.GetComponentsInChildren<Collider>(false))
        {
            if (!mine.enabled) continue;
            foreach (Collider theirs in b.GetComponentsInChildren<Collider>(false))
            {
                if (theirs.enabled && !Physics.GetIgnoreCollision(mine, theirs)) count++;
            }
        }
        return count;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Finish(int code)
    {
        if (finished) return;
        finished = true;
        resultCode = code; GymChaosVerifierExit.Record(resultCode);
        SessionState.EraseBool(RequestedKey);
        EditorApplication.update -= Tick;
        EditorApplication.isPlaying = false;
    }
}
#endif

#if UNITY_EDITOR
using System;
using System.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Checks locker paths against both benches and exercises Davie's round trips in Play Mode.</summary>
public static class GymChaosLockerBenchVerifier
{
    private const string Requested = "GymChaos.LockerBenchVerification";
    private static IEnumerator scenario;

    public static void Run()
    {
        GymChaosVerifierSave.Neutralize();
        GymChaosVerifierExit.Record(1);
        SessionState.SetBool(Requested, true);
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        Hook();
        EditorApplication.isPlaying = true;
    }

    [InitializeOnLoadMethod]
    private static void Resume()
    {
        if (SessionState.GetBool(Requested, false)) Hook();
    }

    private static void Hook() => GymChaosVerifierHooks.Hook(Tick, Changed);

    private static void Changed(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.EnteredPlayMode) scenario = Verify();
        if (change != PlayModeStateChange.EnteredEditMode) return;
        EditorApplication.update -= Tick;
        EditorApplication.playModeStateChanged -= Changed;
        SessionState.EraseBool(Requested);
        if (Application.isBatchMode) GymChaosVerifierExit.Exit(1);
        else GymChaosVerifierSave.Restore();
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying || scenario == null) return;
        try
        {
            if (scenario.MoveNext()) return;
            Finish(0);
        }
        catch (Exception exception)
        {
            Debug.LogError($"GYMCHAOS_LOCKER_BENCH_FAILED {exception.Message}");
            Finish(1);
        }
    }

    private static void Finish(int code)
    {
        scenario = null;
        SessionState.EraseBool(Requested);
        GymChaosVerifierExit.Record(code);
        EditorApplication.isPlaying = false;
    }

    private static IEnumerator Verify()
    {
        GymChaosVerifierExit.Record(1);
        double deadline = EditorApplication.timeSinceStartup + 45d;
        GymVisitorDirector director;
        while ((director = UnityEngine.Object.FindAnyObjectByType<GymVisitorDirector>()) == null ||
            !GymBackRoomBuilder.HasAuthoredLockerProps)
        {
            if (EditorApplication.timeSinceStartup > deadline) throw new InvalidOperationException("Locker fixtures did not load.");
            yield return null;
        }

        director.SuspendVisitorSimulationForVerification();
        EnemyFighter davie = null;
        foreach (EnemyFighter fighter in UnityEngine.Object.FindObjectsByType<EnemyFighter>(FindObjectsSortMode.None))
        {
            GymBackRoomBuilder.ReleaseLockerSlot(fighter.Identity);
            if (fighter.Identity == BodybuilderIdentity.Davie) davie = fighter;
            else fighter.gameObject.SetActive(false);
        }
        if (davie == null || !GymBackRoomBuilder.TryGetLockerDoorPoints(out Vector3 door, out _))
            throw new InvalidOperationException("Davie or the locker doorway is missing.");

        Bounds[] benches = {
            GameObject.Find("Authored wooden locker bench Left").GetComponent<BoxCollider>().bounds,
            GameObject.Find("Authored wooden locker bench Right").GetComponent<BoxCollider>().bounds
        };
        BodybuilderIdentity[] owners = { BodybuilderIdentity.Davie, BodybuilderIdentity.Arnold,
            BodybuilderIdentity.Cbum, BodybuilderIdentity.Zyzz };
        Vector3[] slots = new Vector3[owners.Length];
        float radius = EnemyFighter.GetBodyRadiusForIdentity(BodybuilderIdentity.Goku);
        for (int index = 0; index < slots.Length; index++)
        {
            if (!GymBackRoomBuilder.TryGetLockerVisitPose(owners[index], out slots[index], out _))
                throw new InvalidOperationException("No locker slot for geometry check.");
            CheckPath(slots[index], benches, radius);
        }
        foreach (BodybuilderIdentity owner in owners) GymBackRoomBuilder.ReleaseLockerSlot(owner);

        GymVisitorAgent agent = davie.GetComponent<GymVisitorAgent>();
        for (int benchIndex = -1; benchIndex < benches.Length; benchIndex++)
        {
            GymBackRoomBuilder.HideBenchBags();
            davie.SetVisitorSpawnPose(door + Vector3.forward * 1.6f, Quaternion.LookRotation(Vector3.back));
            agent.MarkInitialInside();
            if (benchIndex == 1) GymBackRoomBuilder.TryReserveMemberBag(BodybuilderIdentity.Mark);
            if (benchIndex < 0)
            {
                GymBackRoomBuilder.TryReserveMemberBag(davie.Identity);
                if (!GymBackRoomBuilder.TryGetBagHandoffPoint(davie.Identity, out Vector3 handoff) ||
                    !GymBackRoomBuilder.TickBagOwner(davie.Identity, handoff))
                    throw new InvalidOperationException("Could not stage Davie's bag before a regular locker visit.");
            }
            else
            {
                if (!GymBackRoomBuilder.ReserveVisitBagForVerification(davie.Identity) ||
                    !GymBackRoomBuilder.TryGetBagHandoffPoint(davie.Identity, out Vector3 handoff))
                    throw new InvalidOperationException($"Could not reserve bench {benchIndex}.");
                CheckPath(handoff, benches, radius);
            }
            if (!agent.BeginLockerRoomVisit(slots[0], 0.6f, "bench verification"))
                throw new InvalidOperationException($"Davie did not start visit {benchIndex}.");

            double timeout = EditorApplication.timeSinceStartup + 25d;
            bool arrived = false;
            bool bagSeen = false;
            while (agent.State == GymVisitorAgent.VisitorState.ApproachingLockerRoom ||
                agent.State == GymVisitorAgent.VisitorState.LockerRoomVisit)
            {
                arrived |= agent.State == GymVisitorAgent.VisitorState.LockerRoomVisit;
                bagSeen |= GymBackRoomBuilder.HasMemberBag(davie.Identity);
                if (EditorApplication.timeSinceStartup > timeout)
                    throw new InvalidOperationException($"Davie stalled in visit {benchIndex} at {davie.transform.position}; " +
                        $"target={agent.TravelTargetForVerification} blocker={davie.LastVisitorRouteBlocker}.");
                yield return null;
            }
            if (!arrived || GymBackRoomBuilder.IsInsideRoom(davie.transform.position) ||
                (benchIndex >= 0 && (!bagSeen || GymBackRoomBuilder.HasBagReservation(davie.Identity))))
                throw new InvalidOperationException($"Davie did not complete visit {benchIndex} and its bag handoff.");
            Debug.Log($"GYMCHAOS_LOCKER_BENCH_ROUND_TRIP bench={benchIndex} bagSeen={bagSeen}");
        }
        GymBackRoomBuilder.HideBenchBags();
        Debug.Log("GYMCHAOS_LOCKER_BENCH_OK davieTrips=3 slots=4 benches=2");
    }

    private static void CheckPath(Vector3 destination, Bounds[] benches, float radius)
    {
        for (int direction = 0; direction < 2; direction++)
        {
            if (!GymBackRoomBuilder.TryGetLockerVisitRoute(destination, direction != 0, out Vector3[] route, out _))
                throw new InvalidOperationException("No locker route.");
            for (int leg = 1; leg < route.Length; leg++)
            {
                int steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(route[leg - 1], route[leg]) / 0.05f));
                for (int step = 0; step <= steps; step++)
                {
                    Vector3 point = Vector3.Lerp(route[leg - 1], route[leg], (float)step / steps);
                    foreach (Bounds bench in benches)
                    {
                        point.y = bench.center.y;
                        if (bench.SqrDistance(point) < radius * radius)
                            throw new InvalidOperationException($"Route to {destination} crosses bench {bench.center} at {point} (leg {leg}).");
                    }
                }
            }
        }
    }
}
#endif

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Road barriers on the player limit line of the parking road: real arrivals and
/// departures of every vehicle kind, the bus passenger on foot and the police
/// car. The arm is measured from the scene (hinge transforms and meshes), not
/// from the barrier's own bookkeeping.
/// </summary>
public static class GymChaosRoadBarrierVerifier
{
    private const string RequestedKey = "GymChaos.RoadBarrierVerificationRequested";
    private const string Marker = "GYMCHAOS_ROAD_BARRIER";
    private const float FullyOpen = 80f;
    private const float Closed = 2f;
    // Arm half thickness and the reach of a person's body around its centre.
    private const float ArmRadius = 0.07f;
    private const float PersonRadius = 0.4f;
    private const float PersonHeight = 2.4f;
    private const float SlabHalf = 0.3f;

    private sealed class Arm
    {
        public string Name;
        public Transform Pivot;
        public readonly List<Vector3> Samples = new List<Vector3>();
        public float MinZ, MaxZ;
        public float Elevation => Mathf.Asin(Mathf.Clamp(Pivot.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
    }

    private sealed class Body
    {
        public Transform Root;
        public int Renderers;
        public Bounds Local;
        public bool Crossed;
    }

    private static readonly Arm[] arms = new Arm[2];
    private static readonly Dictionary<Transform, Body> bodies = new Dictionary<Transform, Body>();
    private static readonly List<GymVisitorVehicle> vehicles = new List<GymVisitorVehicle>();
    private static readonly List<Transform> traffic = new List<Transform>();
    private static GameObject barrier;
    private static PlayerMovement player;
    private static Vector3 playerHome;
    private static float lineX, centreZ, floorY;
    private static int stage, step, done, hits, expectedCrossings;
    private static double stageStarted, stepStarted;
    private static bool expectHits, openSeen;
    private static readonly bool[] wasOpen = new bool[2];
    private static readonly Dictionary<Transform, Vector3> lastPositions = new Dictionary<Transform, Vector3>();
    private static string lastHit, followerDrop;
    private static EnemyFighter davie;
    private static GymVisitorVehicle bus;
    private static float davieMaxX, davieMinX;

    private static double Now => Time.timeAsDouble;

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
        Debug.Log(Marker + "_STARTED");
        EditorApplication.isPlaying = true;
    }

    private static void ResetState()
    {
        barrier = null;
        player = null;
        davie = null;
        bus = null;
        stage = step = done = hits = expectedCrossings = 0;
        stageStarted = stepStarted = Now;
        expectHits = openSeen = false;
        lastHit = followerDrop = null;
        bodies.Clear();
        vehicles.Clear();
        traffic.Clear();
    }

    private static void PlayModeChanged(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.EnteredPlayMode)
        {
            ResetState();
            AudioListener.pause = true;
        }
        if (change != PlayModeStateChange.EnteredEditMode) return;
        EditorApplication.update -= Tick;
        EditorApplication.playModeStateChanged -= PlayModeChanged;
        bool passed = !SessionState.GetBool(RequestedKey, false);
        if (Application.isBatchMode) GymChaosVerifierExit.Quit(passed ? 0 : 1);
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying) return;
        AudioListener.pause = true;
        try
        {
            GymVisitorDirector director = GymVisitorDirector.Instance;
            if (director == null || !GymOutdoorBuilder.IsBuilt) return;
            if (barrier == null)
            {
                if (!TryBind())
                {
                    if (Now - stageStarted > 20d)
                        throw new InvalidOperationException("No road barrier with two arms in the scene.");
                    return;
                }
                director.HoldScheduledArrivalsForVerification();
                Next(0);
            }
            Measure();
            switch (stage)
            {
                case 0: TickSettle(director); break;
                case 1: TickPassenger(director); break;
                case 2: TickNegativeControl(director); break;
                case 3: TickTraffic(); break;
                case 4: TickStoppedUnderArm(); break;
                case 5: TickPolice(); break;
            }
            if (Now - stageStarted > (stage == 1 ? 360d : 150d))
                throw new InvalidOperationException($"Timed out at stage {stage} step {step}.");
        }
        catch (Exception exception)
        {
            Debug.LogError($"{Marker}_FAIL {exception.Message}\n{exception.StackTrace}");
            EditorApplication.update -= Tick;
            EditorApplication.isPlaying = false;
        }
    }

    private static void Next(int next)
    {
        stage = next;
        step = 0;
        stageStarted = stepStarted = Now;
    }

    private static void Step(int next)
    {
        step = next;
        stepStarted = Now;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    // ---- scene ----

    private static bool TryBind()
    {
        GameObject root = GameObject.Find("Road Barrier");
        player = UnityEngine.Object.FindAnyObjectByType<PlayerMovement>();
        GameObject blocker = GameObject.Find("Outdoor Boundary - Path Outer");
        if (root == null || player == null || blocker == null) return false;
        lineX = blocker.transform.position.x;
        centreZ = GymOutdoorBuilder.TrafficLaneCenterZ;
        floorY = GymOutdoorBuilder.VehicleRoadJunctionPoint.y - 0.08f;
        string[] names = { "Road Barrier Arm Pivot South", "Road Barrier Arm Pivot North" };
        for (int i = 0; i < names.Length; i++)
        {
            Transform pivot = root.transform.Find(names[i]);
            if (pivot == null) return false;
            var arm = new Arm { Name = names[i], Pivot = pivot };
            Bounds local = default;
            bool any = false;
            foreach (MeshFilter filter in pivot.GetComponentsInChildren<MeshFilter>())
                Encapsulate(ref local, ref any, pivot, filter.transform, filter.sharedMesh.bounds);
            if (!any) return false;
            for (float z = local.min.z; z < local.max.z; z += 0.15f)
                arm.Samples.Add(new Vector3(local.center.x, 0f, z));
            arm.Samples.Add(new Vector3(local.center.x, 0f, local.max.z));
            float tipZ = pivot.TransformPoint(Vector3.forward * local.max.z).z;
            // Measured closed: the arm lies along the road.
            float baseZ = pivot.position.z;
            float reach = local.max.z;
            arm.MinZ = Mathf.Min(baseZ, baseZ + Mathf.Sign(centreZ - baseZ) * reach);
            arm.MaxZ = Mathf.Max(baseZ, baseZ + Mathf.Sign(centreZ - baseZ) * reach);
            arms[i] = arm;
            Debug.Log($"{Marker}_GEOMETRY {names[i]} hinge={pivot.position:F3} reach={reach:F2} tipZ={tipZ:F2} " +
                $"lineX={lineX:F3} centreZ={centreZ:F3} floorY={floorY:F3} " +
                $"parkingMaxX={GymOutdoorBuilder.ParkingBounds.max.x:F2} junctionX={GymOutdoorBuilder.VehicleRoadJunctionPoint.x:F2}");
        }
        barrier = root;
        playerHome = player.transform.position;
        return true;
    }

    private static void Encapsulate(ref Bounds bounds, ref bool any, Transform space, Transform owner, Bounds mesh)
    {
        for (int corner = 0; corner < 8; corner++)
        {
            Vector3 point = mesh.center + Vector3.Scale(mesh.extents, new Vector3(
                (corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f));
            Vector3 local = space.InverseTransformPoint(owner.TransformPoint(point));
            if (!any)
            {
                bounds = new Bounds(local, Vector3.zero);
                any = true;
            }
            else bounds.Encapsulate(local);
        }
    }

    // ---- per frame: nothing may touch an arm, and no vehicle may be under a lowered one ----

    private static void Measure()
    {
        traffic.Clear();
        vehicles.Clear();
        vehicles.AddRange(UnityEngine.Object.FindObjectsByType<GymVisitorVehicle>(FindObjectsInactive.Exclude));
        foreach (GymVisitorVehicle vehicle in vehicles) traffic.Add(vehicle.transform);
        GymPoliceDirector police = GymPoliceDirector.ActiveInstance;
        if (police != null && police.PoliceCarReadyForVerification)
            traffic.Add(police.PoliceCarRootForVerification.transform);

        foreach (Arm arm in arms)
            if (arm.Elevation >= FullyOpen) openSeen = true;

        foreach (Transform root in traffic) MeasureVehicle(root);

        foreach (EnemyFighter fighter in EnemyFighter.RegisteredFighters)
        {
            if (fighter == null || !fighter.gameObject.activeInHierarchy) continue;
            Vector3 person = fighter.transform.position;
            if (Mathf.Abs(person.x - lineX) > 1f) continue;
            foreach (Arm arm in arms)
            {
                foreach (Vector3 sample in arm.Samples)
                {
                    Vector3 point = arm.Pivot.TransformPoint(sample);
                    Vector2 flat = new Vector2(point.x - person.x, point.z - person.z);
                    if (flat.magnitude < PersonRadius + ArmRadius && point.y < floorY + PersonHeight &&
                        point.y > floorY)
                        throw new InvalidOperationException(
                            $"{arm.Name} passes through {fighter.name} at {person:F2}, elevation {arm.Elevation:F0}.");
                }
            }
        }
    }

    private static void MeasureVehicle(Transform root)
    {
        if (!bodies.TryGetValue(root, out Body body)) bodies[root] = body = new Body { Root = root };
        MeshFilter[] filters = root.GetComponentsInChildren<MeshFilter>();
        if (filters.Length == 0) return;
        if (filters.Length != body.Renderers)
        {
            body.Renderers = filters.Length;
            Bounds local = default;
            bool any = false;
            foreach (MeshFilter filter in filters)
            {
                if (filter.sharedMesh == null || filter.GetComponentInParent<EnemyFighter>() != null) continue;
                Encapsulate(ref local, ref any, root, filter.transform, filter.sharedMesh.bounds);
            }
            if (!any) return;
            body.Local = local;
        }

        Bounds world = default;
        bool started = false;
        for (int corner = 0; corner < 8; corner++)
        {
            Vector3 point = root.TransformPoint(body.Local.center + Vector3.Scale(body.Local.extents, new Vector3(
                (corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f)));
            if (!started) { world = new Bounds(point, Vector3.zero); started = true; }
            else world.Encapsulate(point);
        }

        Vector3 scale = root.lossyScale;
        Vector3 padding = new Vector3(ArmRadius / scale.x, ArmRadius / scale.y, ArmRadius / scale.z);
        Bounds padded = body.Local;
        padded.Expand(padding * 2f);
        foreach (Arm arm in arms)
        {
            foreach (Vector3 sample in arm.Samples)
            {
                if (!padded.Contains(root.InverseTransformPoint(arm.Pivot.TransformPoint(sample)))) continue;
                hits++;
                lastHit = $"{arm.Name} intersects {root.name} at {root.position:F2}, elevation {arm.Elevation:F0}";
                if (!expectHits) throw new InvalidOperationException(lastHit + ".");
                break;
            }
        }

        bool inSlab = world.min.x < lineX + SlabHalf && world.max.x > lineX - SlabHalf;
        if (!inSlab) return;
        body.Crossed = true;
        if (world.min.y > floorY + 2.5f || expectHits) return;
        foreach (Arm arm in arms)
        {
            if (world.min.z > arm.MaxZ || world.max.z < arm.MinZ) continue;
            // The stopped-vehicle stage teleports a car under a closed arm and gives it time to lift.
            if (stage == 4 && Now - stepStarted < 2.5d) continue;
            Require(arm.Elevation >= FullyOpen,
                $"{root.name} is under {arm.Name} raised only {arm.Elevation:F0} degrees at {root.position:F2} z=[{world.min.z:F2},{world.max.z:F2}].");
        }
    }

    private static bool AllClosed()
    {
        foreach (Arm arm in arms)
            if (Mathf.Abs(arm.Elevation) > Closed) return false;
        return true;
    }

    // Walks the player east into the limit across the whole road width.
    private static void RequirePlayerCannotCross(string when)
    {
        CharacterController controller = player.GetComponent<CharacterController>();
        for (float z = centreZ - 4.5f; z <= centreZ + 4.5f; z += 1.5f)
        {
            controller.enabled = false;
            player.transform.position = new Vector3(lineX - 1.6f, playerHome.y, z);
            controller.enabled = true;
            Physics.SyncTransforms();
            for (int i = 0; i < 40; i++) controller.Move(new Vector3(0.1f, -0.02f, 0f));
            Require(player.transform.position.x < lineX - 0.2f,
                $"Player crossed the road limit ({when}) to x={player.transform.position.x:F2} z={z:F2}.");
            foreach (Arm arm in arms)
                foreach (Vector3 sample in arm.Samples)
                {
                    Vector3 point = arm.Pivot.TransformPoint(sample);
                    Vector3 at = player.transform.position;
                    Require(new Vector2(point.x - at.x, point.z - at.z).magnitude >= controller.radius + ArmRadius * 0.5f ||
                        point.y > at.y + controller.height * 0.5f || point.y < floorY,
                        $"Player clips {arm.Name} ({when}) at {at:F2}.");
                }
        }
        controller.enabled = false;
        player.transform.position = playerHome;
        controller.enabled = true;
        Physics.SyncTransforms();
    }

    private static void HideVehicles()
    {
        foreach (GymVisitorVehicle vehicle in UnityEngine.Object.FindObjectsByType<GymVisitorVehicle>(
                     FindObjectsInactive.Exclude))
            vehicle.gameObject.SetActive(false);
    }

    // ---- 0: idle barrier, then a multiplayer guest's frozen copies ----

    private static EnemyFighter guest;
    private static Vector3 guestHome;
    private static bool guestWasActive, guestHadFighter, guestHadAgent;

    // What GymNetActors does to a person on a guest: the body stays and the host
    // moves it, but its own components are switched off.
    private static void PlaceGuestWalker()
    {
        foreach (EnemyFighter fighter in EnemyFighter.RegisteredFighters)
            if (fighter != null && fighter.Identity != BodybuilderIdentity.Davie &&
                fighter.Identity != BodybuilderIdentity.Ronnie)
                guest = fighter;
        Require(guest != null, "No person to stand in for a guest's walker.");
        GymVisitorAgent agent = guest.GetComponent<GymVisitorAgent>();
        guestHome = guest.transform.position;
        guestWasActive = guest.gameObject.activeSelf;
        guestHadFighter = guest.enabled;
        guestHadAgent = agent != null && agent.enabled;
        guest.gameObject.SetActive(true);
        guest.enabled = false;
        if (agent != null) agent.enabled = false;
        guest.GetComponent<Rigidbody>().isKinematic = true;
        guest.transform.position = new Vector3(lineX - 2f, floorY + 0.1f,
            centreZ - GymOutdoorBuilder.TrafficLaneOffset);
    }

    private static void RestoreGuestWalker()
    {
        guest.transform.position = guestHome;
        guest.GetComponent<Rigidbody>().isKinematic = false;
        guest.enabled = guestHadFighter;
        GymVisitorAgent agent = guest.GetComponent<GymVisitorAgent>();
        if (agent != null) agent.enabled = guestHadAgent;
        guest.gameObject.SetActive(guestWasActive);
    }

    // The host's snapshots moving a car whose own component is off.
    private static System.Collections.IEnumerator DriveEast(Transform car)
    {
        while (car.position.x < lineX + 12f)
        {
            yield return null;
            car.position += Vector3.right * (8.5f * Time.deltaTime);
        }
    }

    private static void TickSettle(GymVisitorDirector director)
    {
        if (step == 0)
        {
            HideVehicles();
            Step(1);
            return;
        }
        if (step < 5 && Now - stepStarted < (step == 3 ? 6d : 3d)) return;
        if (step == 1)
        {
            Require(AllClosed(), "Barrier is not closed with no traffic.");
            Require(barrier.GetComponentsInChildren<Collider>(true).Length == 0, "Barrier has a collider.");
            foreach (Arm arm in arms)
            {
                Require(Mathf.Abs(arm.Pivot.position.x - lineX) < 0.25f, arm.Name + " hinge is off the limit line.");
                Require(Mathf.Abs(arm.Pivot.position.z - centreZ) > 4.8f, arm.Name + " post stands in a lane.");
            }
            Require(arms[0].MaxZ > centreZ - 0.25f && arms[0].MaxZ <= centreZ &&
                arms[1].MinZ < centreZ + 0.25f && arms[1].MinZ >= centreZ,
                $"Arm tips do not meet at the centre line: {arms[0].MaxZ:F2} / {arms[1].MinZ:F2} centre {centreZ:F2}.");
            RequirePlayerCannotCross("closed");
            Debug.Log(Marker + "_IDLE_OK");
            PlaceGuestWalker();
            Step(2);
        }
        else if (step == 2)
        {
            Require(arms[0].Elevation >= FullyOpen,
                $"Arm ignores a guest's walker, elevation {arms[0].Elevation:F0}.");
            guest.gameObject.SetActive(false);
            Step(3);
        }
        else if (step == 3)
        {
            Require(AllClosed(), "Barrier did not close after the guest's walker left.");
            RestoreGuestWalker();
            bus = GymVisitorVehicle.Create(BodybuilderIdentity.Arnold, 0, null, true);
            Step(4);
        }
        else if (step == 4)
        {
            // Frozen in the middle of an arrival, then driven out by the host.
            bus.DriveIn(() => { });
            Require(bus.IsDrivingIntoParkingForVerification, "Car did not start to arrive.");
            bus.enabled = false;
            bus.StopAllCoroutines();
            bus.transform.SetPositionAndRotation(
                new Vector3(lineX - 20f, bus.transform.position.y, centreZ - GymOutdoorBuilder.TrafficLaneOffset),
                Quaternion.LookRotation(Vector3.right));
            bodies.Clear();
            openSeen = false;
            bus.StartCoroutine(DriveEast(bus.transform));
            Step(5);
        }
        else if (step == 5 && bus.transform.position.x >= lineX + 12f)
        {
            RequireDroveThrough("frozen");
            // A car the guest never had: the host's stand-in, without a collider.
            float y = bus.transform.position.y;
            UnityEngine.Object.Destroy(bus.gameObject);
            bus = GymVisitorVehicle.CreateRaceVisual(BodybuilderIdentity.Arnold,
                new Vector3(lineX - 20f, y, centreZ - GymOutdoorBuilder.TrafficLaneOffset),
                Quaternion.LookRotation(Vector3.right));
            Step(6);
        }
        else if (step == 6 && bus.RaceVisualReady && Now - stepStarted > 6d)
        {
            Require(AllClosed(), "Barrier is not closed before the guest's stand-in car.");
            bodies.Clear();
            openSeen = false;
            bus.StartCoroutine(DriveEast(bus.transform));
            Step(7);
        }
        else if (step == 7 && bus.transform.position.x >= lineX + 12f)
        {
            RequireDroveThrough("stand-in");
            UnityEngine.Object.Destroy(bus.gameObject);
            bodies.Clear();
            Debug.Log(Marker + "_GUEST_OK");
            Next(1);
        }
    }

    private static void RequireDroveThrough(string car)
    {
        Require(bodies.TryGetValue(bus.transform, out Body body) && body.Crossed && openSeen,
            $"Guest's {car} car did not drive through an open barrier.");
    }

    // ---- 1: the bus passenger walks over the line, both ways ----

    private static void TickPassenger(GymVisitorDirector director)
    {
        if (step == 0)
        {
            if (!director.BeginDavieBusLifecycleForVerification(out davie, out bus)) return;
            davieMinX = davieMaxX = davie.transform.position.x;
            openSeen = false;
            Step(1);
            return;
        }
        if (davie.gameObject.activeInHierarchy)
        {
            davieMinX = Mathf.Min(davieMinX, davie.transform.position.x);
            davieMaxX = Mathf.Max(davieMaxX, davie.transform.position.x);
        }
        GymVisitorAgent agent = davie.GetComponent<GymVisitorAgent>();
        // Same order as the pedestrian lifecycle: in, bus leaves, then the departure is asked for.
        if (step == 1 && agent.HasEnteredGym && bus.HasCompletedDeparture && !bus.gameObject.activeInHierarchy)
        {
            Step(2);
        }
        else if (step == 2 && Now - stepStarted > 1.25d)
        {
            Require(director.RequestDavieDepartureForVerification(), "Director refused the passenger departure.");
            Step(3);
        }
        else if (step == 3 && director.DaviePassengerBoardedForVerification)
        {
            Step(4);
        }
        else if (step == 4 && !bus.gameObject.activeInHierarchy)
        {
            Require(davieMinX < lineX - 1f && davieMaxX > lineX + 1f,
                $"Passenger never walked over the line: x=[{davieMinX:F2},{davieMaxX:F2}] line={lineX:F2}.");
            Require(openSeen, "Barrier never opened for the passenger.");
            Debug.Log($"{Marker}_PASSENGER_OK x=[{davieMinX:F1},{davieMaxX:F1}]");
            director.enabled = false;
            davie.gameObject.SetActive(false);
            HideVehicles();
            Next(2);
        }
    }

    // ---- 2: the detector must catch an arm that stays down ----

    private static void TickNegativeControl(GymVisitorDirector director)
    {
        var behaviour = barrier.GetComponent("GymRoadBarrier") as Behaviour;
        Require(behaviour != null, "Road Barrier has no GymRoadBarrier behaviour.");
        if (step == 0)
        {
            if (Now - stepStarted < 4d) return;
            Require(AllClosed(), "Barrier did not close after the passenger left.");
            behaviour.enabled = false;
            expectHits = true;
            hits = 0;
            bus = GymVisitorVehicle.Create(BodybuilderIdentity.Arnold, 0, null, true);
            Step(1);
        }
        else if (step == 1 && Now - stepStarted > 2d)
        {
            bus.transform.SetPositionAndRotation(
                new Vector3(lineX, bus.transform.position.y, centreZ + GymOutdoorBuilder.TrafficLaneOffset),
                Quaternion.LookRotation(Vector3.right));
            Step(2);
        }
        else if (step == 2 && Now - stepStarted > 0.5d)
        {
            Require(hits > 0, "Negative control: a closed arm through a car was not detected.");
            Debug.Log($"{Marker}_NEGATIVE_CONTROL_OK hit=\"{lastHit}\"");
            UnityEngine.Object.Destroy(bus.gameObject);
            behaviour.enabled = true;
            expectHits = false;
            Next(3);
        }
    }

    // ---- 3: arrivals and departures of every visitor vehicle ----

    private sealed class Convoy
    {
        public string Name;
        public BodybuilderIdentity[] Identities;
        public int[] Slots;
        public bool Arrive;
        public float Gap;
        // How many of them drive over the line on the ground.
        public int Crossings;
    }

    private static readonly Convoy[] Convoys =
    {
        new Convoy { Name = "arrive-arnold-cbum", Identities = new[] { BodybuilderIdentity.Arnold, BodybuilderIdentity.Cbum },
            Slots = new[] { 0, 2 }, Arrive = true, Gap = 1.2f, Crossings = 2 },
        new Convoy { Name = "depart-arnold-cbum", Identities = new[] { BodybuilderIdentity.Arnold, BodybuilderIdentity.Cbum },
            Slots = new[] { 0, 2 }, Arrive = false, Gap = 2.5f, Crossings = 2 },
        new Convoy { Name = "arrive-zyzz-jay", Identities = new[] { BodybuilderIdentity.Zyzz, BodybuilderIdentity.JayCutler },
            Slots = new[] { 1, 3 }, Arrive = true, Gap = 3f, Crossings = 2 },
        new Convoy { Name = "depart-zyzz-jay", Identities = new[] { BodybuilderIdentity.Zyzz, BodybuilderIdentity.JayCutler },
            Slots = new[] { 1, 3 }, Arrive = false, Gap = 0.5f, Crossings = 2 },
        new Convoy { Name = "arrive-east-bays", Identities = new[] { BodybuilderIdentity.Cbum, BodybuilderIdentity.Zyzz },
            Slots = new[] { 4, 5 }, Arrive = true, Gap = 1f, Crossings = 2 },
        new Convoy { Name = "depart-east-bays", Identities = new[] { BodybuilderIdentity.Cbum, BodybuilderIdentity.Zyzz },
            Slots = new[] { 4, 5 }, Arrive = false, Gap = 14f, Crossings = 2 },
        new Convoy { Name = "arrive-cloud", Identities = new[] { BodybuilderIdentity.Goku }, Slots = new[] { 4 }, Arrive = true },
        new Convoy { Name = "depart-cloud", Identities = new[] { BodybuilderIdentity.Goku }, Slots = new[] { 4 }, Arrive = false },
        new Convoy { Name = "arrive-bus", Identities = new[] { BodybuilderIdentity.Davie }, Slots = new[] { 5 }, Arrive = true },
        new Convoy { Name = "depart-bus", Identities = new[] { BodybuilderIdentity.Davie }, Slots = new[] { 5 }, Arrive = false },
    };

    private static int convoy, started;
    private static readonly List<GymVisitorVehicle> fleet = new List<GymVisitorVehicle>();

    private static void TickTraffic()
    {
        if (step == 0)
        {
            if (Now - stepStarted < 1d) return;
            Require(AllClosed(), "Barrier is not closed before " + Convoys[convoy].Name);
            Convoy next = Convoys[convoy];
            fleet.Clear();
            bodies.Clear();
            done = started = 0;
            openSeen = false;
            wasOpen[0] = wasOpen[1] = false;
            lastPositions.Clear();
            followerDrop = null;
            for (int i = 0; i < next.Identities.Length; i++)
                fleet.Add(GymVisitorVehicle.Create(next.Identities[i], next.Slots[i], null, !next.Arrive));
            Step(1);
            return;
        }
        Convoy current = Convoys[convoy];
        if (step == 1)
        {
            // Models load asynchronously.
            if (Now - stepStarted < 2d) return;
            Step(2);
            return;
        }
        while (started < fleet.Count && Now - stepStarted >= started * current.Gap)
        {
            if (current.Arrive) fleet[started].DriveIn(() => done++);
            else fleet[started].DriveOut(() => done++);
            started++;
        }
        CheckFollowers(current);
        if (step == 2 && done == fleet.Count) Step(3);
        else if (step == 3 && Now - stepStarted > 6d)
        {
            int crossed = 0;
            foreach (Body body in bodies.Values)
                if (body.Crossed) crossed++;
            Require(crossed >= current.Crossings, $"{current.Name}: only {crossed} vehicles drove over the line.");
            Require(current.Crossings == 0 || openSeen, current.Name + ": barrier never opened.");
            Require(followerDrop == null, $"{current.Name}: {followerDrop}.");
            Require(AllClosed(), current.Name + ": barrier did not close after the traffic left.");
            Debug.Log($"{Marker}_CONVOY_OK name={current.Name} crossed={crossed} opened={openSeen}");
            foreach (GymVisitorVehicle vehicle in fleet) UnityEngine.Object.Destroy(vehicle.gameObject);
            bodies.Clear();
            convoy++;
            if (convoy < Convoys.Length)
            {
                stageStarted = Now;
                Step(0);
            }
            else
            {
                convoy = 0;
                Next(4);
            }
        }
    }

    // A raised arm stays up while another car is about to reach it: coming on,
    // and nearer than it would cover while the arm cycles.
    private const float FollowerDistance = 12f;

    private static void CheckFollowers(Convoy current)
    {
        string due = null;
        foreach (GymVisitorVehicle vehicle in fleet)
        {
            Transform car = vehicle.transform;
            bool known = lastPositions.TryGetValue(car, out Vector3 last);
            lastPositions[car] = car.position;
            if (!known || !vehicle.gameObject.activeInHierarchy || Time.deltaTime <= 0f) continue;
            float toLine = lineX - car.position.x;
            float closing = (car.position.x - last.x) / Time.deltaTime * Mathf.Sign(toLine);
            if (closing > 2f && Mathf.Abs(toLine) < FollowerDistance)
                due = $"{car.name} at {car.position:F1} closing {closing:F1} m/s";
        }
        for (int i = 0; i < arms.Length; i++)
        {
            if (arms[i].Elevation >= FullyOpen) wasOpen[i] = true;
            else if (wasOpen[i] && due != null && LaneOf(current) == i)
                followerDrop = $"{arms[i].Name} fell to {arms[i].Elevation:F0} degrees with {due}";
        }
    }

    // Departures use the south lane, arrivals the north one.
    private static int LaneOf(Convoy current) => current.Arrive ? 1 : 0;

    // ---- 4: a vehicle that stops under the arm keeps it open ----

    private static void TickStoppedUnderArm()
    {
        if (step == 0)
        {
            bus = GymVisitorVehicle.Create(BodybuilderIdentity.Arnold, 0, null, true);
            Step(1);
        }
        else if (step == 1 && Now - stepStarted > 2d)
        {
            bus.transform.SetPositionAndRotation(
                new Vector3(lineX, bus.transform.position.y, centreZ - GymOutdoorBuilder.TrafficLaneOffset),
                Quaternion.LookRotation(Vector3.right));
            // Teleported under a closed arm: ignore touches until it has lifted.
            expectHits = true;
            Step(2);
        }
        else if (step == 2 && Now - stepStarted > 2.5d)
        {
            expectHits = false;
            Step(3);
        }
        else if (step == 3 && Now - stepStarted > 6d)
        {
            Require(arms[0].Elevation >= FullyOpen, "Arm came down on a stopped vehicle.");
            RequirePlayerCannotCross("open");
            UnityEngine.Object.Destroy(bus.gameObject);
            Step(4);
        }
        else if (step == 4 && Now - stepStarted > 4d)
        {
            Require(AllClosed(), "Barrier did not close after the stopped vehicle was removed.");
            Debug.Log(Marker + "_STOPPED_OK");
            Next(5);
        }
    }

    // ---- 5: the police car arrives at full speed and leaves again ----

    private static void TickPolice()
    {
        if (step == 0)
        {
            EnemyFighter ronnie = null;
            foreach (EnemyFighter fighter in UnityEngine.Object.FindObjectsByType<EnemyFighter>(
                         FindObjectsInactive.Include))
                if (fighter.Identity == BodybuilderIdentity.Ronnie) ronnie = fighter;
            Require(ronnie != null, "No Ronnie to start the police call with.");
            openSeen = false;
            bodies.Clear();
            ronnie.gameObject.SetActive(true);
            ronnie.TakeMeleeHit(Vector3.zero, ronnie.MaxHealth + 1f, 0.02f);
            Step(1);
            return;
        }
        GymPoliceDirector police = GymPoliceDirector.ActiveInstance;
        if (police == null) return;
        if (step == 1 && (police.DispatchPhaseForVerification == "Chase" ||
            police.DispatchPhaseForVerification == "OfficerExit"))
        {
            Require(openSeen, "Barrier never opened for the police car.");
            Require(GymPoliceDirector.BeginOfficerReturn(GymPoliceDirector.LastOfficer), "Officer would not return.");
            Step(2);
        }
        else if (step == 2 && police.DispatchPhaseForVerification == "Idle") Step(3);
        else if (step == 3 && Now - stepStarted > 6d)
        {
            Require(AllClosed(), "Barrier did not close after the police car left.");
            Debug.Log(Marker + "_POLICE_OK");
            Debug.Log(Marker + "_OK");
            SessionState.EraseBool(RequestedKey);
            EditorApplication.update -= Tick;
            EditorApplication.isPlaying = false;
        }
    }
}

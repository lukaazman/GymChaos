using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Visitor cars drive like cars: two cars park at once, one nose-in and one
/// reversing into its bay, then both leave (the nose-in car backs out). The
/// path never turns tighter than the bicycle model's minimum radius, no frame
/// moves a car farther than its speed allows (no teleport or snap), and each
/// car stops in its bay centre facing the bay's parked direction. Also checks
/// that keyboard kart steering ramps instead of jumping to full lock.
/// </summary>
public static class GymChaosVehicleManeuverVerifier
{
    private const string RequestedKey = "GymChaos.VehicleManeuverVerificationRequested";
    private const float TimeScale = 2f;
    private const float ParkTolerance = 0.3f;
    private const float ParkHeadingToleranceDegrees = 4f;
    // Chord over arc of a short window, plus sampling noise.
    private const float RadiusTolerance = 0.97f;
    private const float RadiusWindow = 0.6f;
    // Share of a step the rear axle may move sideways: a rolling tyre barely
    // slips, a car yawing about its middle slips about 0.4.
    private const float RearSlipTolerance = 0.12f;
    private const float MaximumSteerLag = 0.35f;
    // Space kept to the cars standing in the other bays.
    private const float BayClearance = 0.12f;
    private static double Now => Time.timeAsDouble / TimeScale;
    private static GymVisitorVehicle[] pair;
    private static int pairDone;
    private static bool secondLeft;
    private const float PairTriggerDistance = 8.5f;

    private sealed class Track
    {
        public GymVisitorVehicle car;
        public string expectedManeuver;
        public bool done;
        public bool wasDriving;
        public Vector3 lastPosition;
        public Vector3 lastForward;
        public double lastTime;
        public float windowArc;
        public float windowYaw;
        public int windowGear;
        public bool reversed;
        public float minimumRadius = float.PositiveInfinity;
        public Vector3 minimumRadiusAt;
        public float maximumStepExcess = float.NegativeInfinity;
        public Vector3 maximumStepAt;
        public float parkError;
        public float parkHeadingError;
        public float rearOffset;
        public Vector3 lastRear;
        public float rearArc;
        public float rearSide;
        public float maximumRearSlip;
        public Vector3 maximumRearSlipAt;
        public float maximumSteer;
        public float wrongSteerSince;
        public float longestWrongSteer;
        public string clipped;
    }

    private struct Footprint
    {
        public Vector3 center;
        public Vector3 right;
        public Vector3 forward;
        public Vector2 half;
    }

    private static readonly System.Collections.Generic.List<Footprint> parkedNeighbors =
        new System.Collections.Generic.List<Footprint>();
    private static readonly Collider[] hits = new Collider[32];
    private static System.Text.StringBuilder trace;
    private static Track noseIn;
    private static Track reverseIn;
    private static int phase;
    private static double phaseStarted;
    private static double started;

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
        GymChaosVerifierExit.Record(1);
        GymChaosVerifierHooks.Hook(Tick, PlayModeChanged);
        EditorApplication.isPlaying = true;
    }

    // Digital keys must ramp the steer over several frames and still reach
    // full lock quickly; letting go returns it to centre.
    private static void CheckKartKeySteering()
    {
        const float dt = 1f / 60f;
        float steer = GymRaceInput.SmoothKeySteer(0f, 1f, dt);
        if (steer <= 0f || steer >= 0.5f)
            throw new InvalidOperationException($"Kart key steer did not ramp: first frame={steer:F2}.");
        for (int i = 0; i < 18; i++) steer = GymRaceInput.SmoothKeySteer(steer, 1f, dt);
        if (steer < 0.999f)
            throw new InvalidOperationException($"Kart key steer too slow: 0.3 s={steer:F2}.");
        for (int i = 0; i < 18; i++) steer = GymRaceInput.SmoothKeySteer(steer, 0f, dt);
        if (Mathf.Abs(steer) > 0.001f)
            throw new InvalidOperationException($"Kart key steer did not return: {steer:F2}.");
        Debug.Log("GYMCHAOS_KART_KEY_STEER_OK");
    }

    private static void PlayModeChanged(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.EnteredPlayMode)
        {
            phase = 0;
            started = Now;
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
        try
        {
            GymVisitorDirector director = UnityEngine.Object.FindAnyObjectByType<GymVisitorDirector>();
            if (director == null || !GymOutdoorBuilder.IsBuilt) return;
            director.enabled = false;
            switch (phase)
            {
                case 0: Begin(); break;
                case 1: TickPhase(true); break;
                case 2: BeginDepartures(); break;
                case 3: TickPhase(false); break;
                case 4: BeginNeighborBackOuts(); break;
                case 5: TickNeighborBackOuts(); break;
            }
            if (Now - started > 180d)
                throw new InvalidOperationException("Vehicle manoeuvre verification timed out at phase " + phase + ".");
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            if (trace != null)
            {
                System.IO.Directory.CreateDirectory("../Logs/agent");
                System.IO.File.WriteAllText("../Logs/agent/vehicle-trace.csv", trace.ToString());
            }
            Debug.LogError("GYMCHAOS_VEHICLE_MANEUVER_FAILED " + exception.Message);
            SessionState.EraseBool(RequestedKey);
            GymChaosVerifierExit.Quit(1);
        }
    }

    private static void Begin()
    {
        GymVisitorVehicle[] existing = UnityEngine.Object.FindObjectsByType<GymVisitorVehicle>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < existing.Length; i++) existing[i].gameObject.SetActive(false);
        noseIn = StartArrival(BodybuilderIdentity.Cbum, 0, "forward");
        reverseIn = StartArrival(BodybuilderIdentity.Zyzz, 1, "reverse");
        ParkNeighbors(noseIn, reverseIn);
        trace = new System.Text.StringBuilder("car,phase,x,z,fx,fz,halfWidth,halfLength,steer,rear\n");
        foreach (Footprint n in parkedNeighbors)
            trace.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "neighbor,0,{0:F3},{1:F3},0,1,{2:F3},{3:F3},0,0", n.center.x, n.center.z, n.half.x, n.half.y));
        phase = 1;
        phaseStarted = Now;
    }

    private static Track StartArrival(BodybuilderIdentity identity, int slot, string expected)
    {
        Track track = new Track
        {
            car = GymVisitorVehicle.Create(identity, slot, null, false),
            expectedManeuver = expected
        };
        if (track.car.ParkingManeuverForVerification != expected)
            throw new InvalidOperationException(
                $"Slot {slot} parks {track.car.ParkingManeuverForVerification}, expected {expected}.");
        track.car.DriveIn(() => track.done = true);
        return track;
    }

    private static void BeginDepartures()
    {
        foreach (Track track in new[] { noseIn, reverseIn })
        {
            track.done = false;
            track.reversed = false;
            track.wasDriving = false;
            Track captured = track;
            track.car.DriveOut(() => captured.done = true);
        }
        phase = 3;
        phaseStarted = Now;
    }

    private static void TickPhase(bool arriving)
    {
        Sample(noseIn);
        Sample(reverseIn);
        if (noseIn.done && reverseIn.done)
        {
            if (arriving)
            {
                CheckParked(noseIn);
                CheckParked(reverseIn);
                if (!reverseIn.reversed)
                    throw new InvalidOperationException("Reverse-in arrival never drove backwards.");
                phase = 2;
                return;
            }
            if (!noseIn.reversed)
                throw new InvalidOperationException("Nose-in car did not back out of its bay.");
            phase = 4;
            return;
        }
        if (Now - phaseStarted > 50d)
            throw new InvalidOperationException(
                $"{(arriving ? "Arrivals" : "Departures")} did not finish: " +
                Describe(noseIn) + " " + Describe(reverseIn));
    }

    // Two nose-in cars of the same row leave together: one backs out while
    // the other wants the same aisle.
    private static void BeginNeighborBackOuts()
    {
        noseIn.car.gameObject.SetActive(false);
        reverseIn.car.gameObject.SetActive(false);
        pairDone = 0;
        pair = new[]
        {
            GymVisitorVehicle.Create(BodybuilderIdentity.JayCutler, 0, null, true),
            GymVisitorVehicle.Create(BodybuilderIdentity.Ronnie, 2, null, true)
        };
        pair[0].DriveOut(() => pairDone++);
        secondLeft = false;
        phase = 5;
        phaseStarted = Now;
    }

    private static void TickNeighborBackOuts()
    {
        // The second car wants to back out once the first one is in the aisle
        // and heading past its bay.
        if (!secondLeft && Vector3.Distance(
                pair[0].transform.position, pair[0].ParkingPointForVerification) > PairTriggerDistance)
        {
            secondLeft = true;
            pair[1].DriveOut(() => pairDone++);
        }
        BoxCollider a = pair[0].GetComponent<BoxCollider>();
        BoxCollider b = pair[1].GetComponent<BoxCollider>();
        if (a != null && b != null && pair[0].gameObject.activeInHierarchy &&
            pair[1].gameObject.activeInHierarchy &&
            Overlaps(BodyFootprint(pair[0], a, 0f), BodyFootprint(pair[1], b, 0f)))
            throw new InvalidOperationException(
                $"Departing cars drove through each other at {pair[0].transform.position} " +
                $"and {pair[1].transform.position}.");
        if (pairDone == 2)
        {
            Debug.Log("GYMCHAOS_VEHICLE_BACK_OUT_PAIR_OK");
            Finish();
        }
        else if (Now - phaseStarted > 50d)
            throw new InvalidOperationException($"Paired departures did not finish: {pairDone}/2.");
    }

    private static void Sample(Track track)
    {
        GymVisitorVehicle car = track.car;
        if (car == null || !car.gameObject.activeInHierarchy) return;
        Vector3 position = car.transform.position;
        Vector3 forward = Vector3.ProjectOnPlane(car.transform.forward, Vector3.up).normalized;
        double time = Time.timeAsDouble;
        bool driving = car.IsDriving;
        GymVehicleWheelSpinner spinner = car.GetComponent<GymVehicleWheelSpinner>();
        if (track.rearOffset == 0f && spinner != null && spinner.WheelCount >= 4)
            MeasureAxles(track, spinner);
        Vector3 rear = position - forward * track.rearOffset;
        BoxCollider body = car.GetComponent<BoxCollider>();
        if (driving && body != null) CheckClipping(track, car, body);
        if (driving && body != null) Trace(track, car, body, spinner);
        if (driving && track.wasDriving)
        {
            Vector3 motion = Vector3.ProjectOnPlane(position - track.lastPosition, Vector3.up);
            float step = motion.magnitude;
            float elapsed = (float)(time - track.lastTime);
            // Top speed for this interval plus a small allowance for the
            // sub-stepped route integration.
            float excess = step - (GymVisitorVehicle.NormalDriveSpeed * elapsed * 1.15f + 0.05f);
            if (excess > track.maximumStepExcess)
            {
                track.maximumStepExcess = excess;
                track.maximumStepAt = position;
            }
            float yaw = Vector3.SignedAngle(track.lastForward, forward, Vector3.up) * Mathf.Deg2Rad;
            SampleRearSlip(track, rear, forward, position);
            if (spinner != null && step > 0.02f && Mathf.Abs(yaw) / step > 0.12f)
            {
                // Front wheels point into the turn (mirrored while reversing).
                float gearSign = Vector3.Dot(motion, forward) >= 0f ? 1f : -1f;
                float steer = spinner.SteerDegrees * gearSign * Mathf.Sign(yaw);
                if (steer >= 3f) track.wrongSteerSince = 0f;
                else if (track.wrongSteerSince <= 0f) track.wrongSteerSince = Time.time;
                else track.longestWrongSteer = Mathf.Max(
                    track.longestWrongSteer, Time.time - track.wrongSteerSince);
                track.maximumSteer = Mathf.Max(track.maximumSteer, steer);
            }
            if (step > 0.002f)
            {
                int gear = Vector3.Dot(motion, (forward + track.lastForward).normalized) >= 0f ? 1 : -1;
                if (gear < 0) track.reversed = true;
                if (gear != track.windowGear)
                {
                    track.windowArc = 0f;
                    track.windowYaw = 0f;
                    track.windowGear = gear;
                }
                track.windowArc += step;
                track.windowYaw += yaw;
                if (track.windowArc >= RadiusWindow)
                {
                    float radius = Mathf.Abs(track.windowYaw) > 1e-4f
                        ? track.windowArc / Mathf.Abs(track.windowYaw)
                        : float.PositiveInfinity;
                    if (radius < track.minimumRadius)
                    {
                        track.minimumRadius = radius;
                        track.minimumRadiusAt = position;
                    }
                    track.windowArc = 0f;
                    track.windowYaw = 0f;
                }
            }
            else if (Mathf.Abs(yaw) > 0.002f)
            {
                // Turning while standing still is the old pivot in place.
                track.minimumRadius = 0f;
                track.minimumRadiusAt = position;
            }
        }
        else
        {
            track.windowArc = 0f;
            track.windowYaw = 0f;
        }
        track.wasDriving = driving;
        track.lastPosition = position;
        track.lastForward = forward;
        track.lastRear = rear;
        track.lastTime = time;
    }

    private static void MeasureAxles(Track track, GymVehicleWheelSpinner spinner)
    {
        Transform car = track.car.transform;
        float rearSum = 0f;
        float frontSum = 0f;
        int rears = 0;
        int fronts = 0;
        for (int i = 0; i < spinner.WheelCount; i++)
        {
            float z = car.InverseTransformPoint(spinner.GetWheel(i).position).z * car.lossyScale.z;
            if (z < 0f) { rearSum += z; rears++; }
            else { frontSum += z; fronts++; }
        }
        if (rears == 0 || fronts == 0) return;
        track.rearOffset = -rearSum / rears;
        BoxCollider body = track.car.GetComponent<BoxCollider>();
        Debug.Log($"GYMCHAOS_VEHICLE_GEOMETRY identity={track.car.Identity} " +
            $"rearAxle={track.rearOffset:F2} frontAxle={frontSum / fronts:F2} " +
            $"body={(body != null ? body.size : Vector3.zero)} center={(body != null ? body.center : Vector3.zero)}");
    }

    private static void SampleRearSlip(Track track, Vector3 rear, Vector3 forward, Vector3 position)
    {
        if (track.rearOffset == 0f) return;
        Vector3 move = Vector3.ProjectOnPlane(rear - track.lastRear, Vector3.up);
        Vector3 heading = (forward + track.lastForward).normalized;
        track.rearArc += move.magnitude;
        track.rearSide += Mathf.Abs(Vector3.Dot(move, Vector3.Cross(Vector3.up, heading)));
        if (track.rearArc < RadiusWindow) return;
        float slip = track.rearSide / track.rearArc;
        if (slip > track.maximumRearSlip)
        {
            track.maximumRearSlip = slip;
            track.maximumRearSlipAt = position;
        }
        track.rearArc = 0f;
        track.rearSide = 0f;
    }

    private static Footprint BodyFootprint(GymVisitorVehicle car, BoxCollider body, float inflate)
    {
        Vector3 scale = car.transform.lossyScale;
        return new Footprint
        {
            center = car.transform.TransformPoint(body.center),
            right = car.transform.right,
            forward = car.transform.forward,
            half = new Vector2(
                body.size.x * scale.x * 0.5f + inflate, body.size.z * scale.z * 0.5f + inflate)
        };
    }

    private static bool Overlaps(Footprint a, Footprint b)
    {
        return !Separated(a.right, a, b) && !Separated(a.forward, a, b) &&
            !Separated(b.right, a, b) && !Separated(b.forward, a, b);
    }

    private static bool Separated(Vector3 axis, Footprint a, Footprint b)
    {
        float distance = Mathf.Abs(Vector3.Dot(b.center - a.center, axis));
        float reach = a.half.x * Mathf.Abs(Vector3.Dot(a.right, axis)) +
            a.half.y * Mathf.Abs(Vector3.Dot(a.forward, axis)) +
            b.half.x * Mathf.Abs(Vector3.Dot(b.right, axis)) +
            b.half.y * Mathf.Abs(Vector3.Dot(b.forward, axis));
        return distance > reach;
    }

    // The body never overlaps a standing neighbour, the other test car, a
    // wall or a fence.
    private static void CheckClipping(Track track, GymVisitorVehicle car, BoxCollider body)
    {
        if (track.clipped != null) return;
        Footprint own = BodyFootprint(car, body, BayClearance);
        foreach (Footprint neighbor in parkedNeighbors)
        {
            if (!Overlaps(own, neighbor)) continue;
            track.clipped = $"parked neighbour at {neighbor.center} car={car.transform.position}";
            return;
        }
        Track other = track == noseIn ? reverseIn : noseIn;
        BoxCollider otherBody = other?.car != null && other.car.gameObject.activeInHierarchy
            ? other.car.GetComponent<BoxCollider>() : null;
        if (otherBody != null && Overlaps(BodyFootprint(car, body, 0f), BodyFootprint(other.car, otherBody, 0f)))
        {
            track.clipped = $"other car car={car.transform.position} other={other.car.transform.position}";
            return;
        }
        Footprint tight = BodyFootprint(car, body, -0.02f);
        int count = Physics.OverlapBoxNonAlloc(
            tight.center, new Vector3(tight.half.x, body.size.y * 0.5f, tight.half.y), hits,
            car.transform.rotation, ~0, QueryTriggerInteraction.Ignore);
        float floor = GymOutdoorBuilder.ParkingBounds.center.y;
        for (int i = 0; i < count; i++)
        {
            Collider hit = hits[i];
            if (hit == null || hit.transform.IsChildOf(car.transform) || hit.bounds.max.y <= floor + 0.4f ||
                hit.GetComponentInParent<GymVisitorVehicle>() != null ||
                hit.GetComponentInParent<EnemyFighter>() != null ||
                hit.GetComponentInParent<PlayerMovement>() != null ||
                hit.name == "Outdoor Boundary - Path Outer" || hit.name == "Player Road Access Blocker") continue;
            track.clipped = $"{hit.name} car={car.transform.position}";
            return;
        }
    }

    private static void ParkNeighbors(Track a, Track b)
    {
        parkedNeighbors.Clear();
        Vector3 baySize = new Vector3(2.3f, 0f, 5.6f);
        Bounds lot = GymOutdoorBuilder.ParkingBounds;
        for (int column = 0; column < GymOutdoorBuilder.ParkingBayCount; column++)
        {
            foreach (float row in new[] { -1f, 1f })
            {
                float depth = Mathf.Abs(a.car.ParkingPointForVerification.z - lot.center.z);
                Vector3 center = new Vector3(
                    GymOutdoorBuilder.GetParkingBayCenterX(column), lot.center.y,
                    lot.center.z + row * depth);
                if (GymShared.FlatDistance(center, a.car.ParkingPointForVerification) < 1f ||
                    GymShared.FlatDistance(center, b.car.ParkingPointForVerification) < 1f) continue;
                parkedNeighbors.Add(new Footprint
                {
                    center = center, right = Vector3.right, forward = Vector3.forward,
                    half = new Vector2(baySize.x * 0.5f, baySize.z * 0.5f)
                });
            }
        }
    }

    // Footprints of every sample, for a top-down picture of the run.
    private static void Trace(Track track, GymVisitorVehicle car, BoxCollider body, GymVehicleWheelSpinner spinner)
    {
        Footprint own = BodyFootprint(car, body, 0f);
        trace.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "{0},{1},{2:F3},{3:F3},{4:F3},{5:F3},{6:F3},{7:F3},{8:F1},{9:F3}",
            track == noseIn ? "forward" : "reverse", phase, own.center.x, own.center.z,
            own.forward.x, own.forward.z, own.half.x, own.half.y,
            spinner != null ? spinner.SteerDegrees : 0f, track.rearOffset));
    }

    private static void CheckParked(Track track)
    {
        GymVisitorVehicle car = track.car;
        track.parkError = Vector3.ProjectOnPlane(
            car.transform.position - car.ParkingPointForVerification, Vector3.up).magnitude;
        track.parkHeadingError = Vector3.Angle(
            Vector3.ProjectOnPlane(car.transform.forward, Vector3.up), car.ParkedForwardForVerification);
        if (!car.IsParked || track.parkError > ParkTolerance ||
            track.parkHeadingError > ParkHeadingToleranceDegrees)
            throw new InvalidOperationException(
                $"{track.expectedManeuver} car did not park in its bay: parked={car.IsParked} " +
                $"error={track.parkError:F2}m heading={track.parkHeadingError:F1}deg " +
                $"position={car.transform.position} bay={car.ParkingPointForVerification}.");
    }

    private static void Finish()
    {
        System.IO.Directory.CreateDirectory("../Logs/agent");
        System.IO.File.WriteAllText("../Logs/agent/vehicle-trace.csv", trace.ToString());
        CheckKartKeySteering();
        float minimumRadius = GymVisitorVehicle.MinimumTurnRadiusForVerification * RadiusTolerance;
        foreach (Track track in new[] { noseIn, reverseIn })
        {
            if (track.minimumRadius < minimumRadius)
                throw new InvalidOperationException(
                    $"{track.expectedManeuver} car turned at radius {track.minimumRadius:F2}m " +
                    $"< {minimumRadius:F2}m at {track.minimumRadiusAt}.");
            if (track.rearOffset <= 0f)
                throw new InvalidOperationException($"{track.expectedManeuver} car has no measured axles.");
            if (track.maximumRearSlip > RearSlipTolerance)
                throw new InvalidOperationException(
                    $"{track.expectedManeuver} car rear tyres slid: sideways share " +
                    $"{track.maximumRearSlip:F2} at {track.maximumRearSlipAt}.");
            // The wheels may trail a bend reversal while they swing across.
            if (track.longestWrongSteer > MaximumSteerLag || track.maximumSteer < 20f)
                throw new InvalidOperationException(
                    $"{track.expectedManeuver} car front wheels do not steer with the turn: " +
                    $"wrong={track.longestWrongSteer:F2}s max={track.maximumSteer:F1}deg.");
            if (track.clipped != null)
                throw new InvalidOperationException($"{track.expectedManeuver} car clipped {track.clipped}.");
            if (track.maximumStepExcess > 0f)
                throw new InvalidOperationException(
                    $"{track.expectedManeuver} car jumped {track.maximumStepExcess:F2}m beyond its speed " +
                    $"at {track.maximumStepAt}.");
        }
        Debug.Log(
            "GYMCHAOS_VEHICLE_MANEUVER_OK " +
            $"minTurnRadius={GymVisitorVehicle.MinimumTurnRadiusForVerification:F2} " +
            $"forwardRadius={noseIn.minimumRadius:F2} reverseRadius={reverseIn.minimumRadius:F2} " +
            $"forwardPark={noseIn.parkError:F2}m/{noseIn.parkHeadingError:F1}deg " +
            $"reversePark={reverseIn.parkError:F2}m/{reverseIn.parkHeadingError:F1}deg " +
            $"rearSlip={noseIn.maximumRearSlip:F3}/{reverseIn.maximumRearSlip:F3} " +
            $"maxSteer={noseIn.maximumSteer:F0}/{reverseIn.maximumSteer:F0}deg " +
            "reverseIn=True backOut=True teleport=False clipping=False");
        foreach (Track track in new[] { noseIn, reverseIn })
        {
            if (track.car != null) UnityEngine.Object.Destroy(track.car.gameObject);
        }
        SessionState.EraseBool(RequestedKey);
        GymChaosVerifierExit.Quit(0);
    }

    private static string Describe(Track track) =>
        $"[{track.expectedManeuver} done={track.done} pos={track.car?.transform.position} " +
        $"speed={track.car?.CurrentDriveSpeedForVerification:F2} " +
        $"blocker={track.car?.LastTrafficBlockerForVerification}]";
}

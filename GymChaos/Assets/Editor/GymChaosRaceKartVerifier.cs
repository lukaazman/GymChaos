#if UNITY_EDITOR
using System.Collections;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Kart handling gate on a flat test pad and on the real track: acceleration,
/// braking, drift slide and mini-turbo, boost meter and boost speed with the
/// chase camera pulling back, kart-to-kart collisions without tunnelling,
/// respawn from off the track, and AI laps over both branches (spiral, ramp,
/// sunken shortcut) without losing the road. Logs GYMCHAOS_RACE_KART_OK.
/// </summary>
public static class GymChaosRaceKartVerifier
{
    private const string RequestedKey = "GymChaos.RaceKartVerificationRequested";
    private static IEnumerator routine;
    private static readonly System.Collections.Generic.Stack<IEnumerator> stack = new System.Collections.Generic.Stack<IEnumerator>();
    private static readonly StringBuilder report = new StringBuilder();
    private static GymRaceTrack track;
    private static GameObject pad;
    private static GymRaceChaseCamera chase;

    [InitializeOnLoadMethod]
    private static void ResumeAfterReload()
    {
        if (!SessionState.GetBool(RequestedKey, false)) return;
        Hook();
    }

    [MenuItem("Tools/GymChaos/Run Race Kart Verification")]
    public static void Run()
    {
        GymChaosVerifierSave.Neutralize();
        SessionState.SetBool(RequestedKey, true);
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        Hook();
        EditorApplication.isPlaying = true;
    }

    private static void Hook()
    {
        routine = null;
        report.Length = 0;
        GymChaosVerifierHooks.Hook(Tick, Changed);
    }

    private static void Changed(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.EnteredPlayMode)
        {
            GymChaosVerifierClock.BeginFixedStep();
            stack.Clear();
            routine = Scenario();
        }
        if (change != PlayModeStateChange.EnteredEditMode) return;
        EditorApplication.update -= Tick;
        GymChaosVerifierClock.EndFixedStep();
        GymChaosVerifierSave.Restore();
        if (Application.isBatchMode && SessionState.GetBool(RequestedKey, false)) GymChaosVerifierExit.Quit(1);
    }

    private sealed class VerificationFailure : System.Exception
    {
        public VerificationFailure(string message) : base(message) { }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new VerificationFailure(message);
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying || routine == null) return;
        try
        {
            // Nested waits run as a stack of iterators.
            if (stack.Count == 0) stack.Push(routine);
            while (stack.Count > 0)
            {
                IEnumerator top = stack.Peek();
                if (!top.MoveNext())
                {
                    stack.Pop();
                    continue;
                }
                if (top.Current is IEnumerator nested)
                {
                    stack.Push(nested);
                    continue;
                }
                return;
            }
            Finish(0, report.ToString());
        }
        catch (VerificationFailure failure)
        {
            Finish(1, failure.Message + " | " + report);
        }
        catch (System.Exception exception)
        {
            Finish(1, "exception " + exception + " | " + report);
        }
    }

    private static IEnumerator Wait(float seconds)
    {
        float until = Time.time + seconds;
        while (Time.time < until) yield return null;
    }

    private static IEnumerator Scenario()
    {
        float started = Time.realtimeSinceStartup;
        while (!GymRaceCityCarver.CityReady())
        {
            if (Time.realtimeSinceStartup - started > 150f) throw new VerificationFailure("city never loaded");
            yield return null;
        }
        yield return Wait(1f);

        // Flat physics pad far below the map for the open-space tests.
        pad = GameObject.CreatePrimitive(PrimitiveType.Cube);
        pad.name = "Race Kart Test Pad";
        pad.layer = GymRaceTrackBuilder.RaceTrackLayer;
        pad.transform.position = new Vector3(0f, -200.5f, 0f);
        pad.transform.localScale = new Vector3(400f, 1f, 400f);
        Vector3 padTop = new Vector3(0f, -200f, -150f);

        Camera camera = Camera.main;
        Require(camera != null, "no main camera");
        chase = camera.gameObject.AddComponent<GymRaceChaseCamera>();

        // ---------------------------------------------------------- accel/brake
        GymRaceKart kart = SpawnKart("Test Kart A", padTop, Vector3.forward);
        chase.Begin(camera, kart);
        yield return Wait(0.5f);
        float top = kart.KartStats.TopSpeed;
        float t0 = Time.time;
        float reach90 = -1f;
        while (Time.time - t0 < 9f)
        {
            kart.Input = new GymRaceDriveInput { Throttle = 1f };
            if (reach90 < 0f && kart.ForwardSpeed >= top * 0.9f) reach90 = Time.time - t0;
            yield return null;
        }
        Require(reach90 > 2.2f && reach90 < 5.5f, $"0-90% top speed took {reach90:F2}s");
        float cruiseDistance = chase.CurrentDistance;
        float cruiseFov = chase.CurrentFieldOfView;
        Vector3 brakeStart = kart.Body.position;
        while (kart.ForwardSpeed > 0.3f)
        {
            kart.Input = new GymRaceDriveInput { Brake = 1f };
            if (Time.time - t0 > 20f) break;
            yield return null;
        }
        float brakeDistance = Vector3.Distance(brakeStart, kart.Body.position);
        Require(brakeDistance < 26f, $"braking from top speed took {brakeDistance:F1} m");
        report.Append($"accel90={reach90:F2}s brake={brakeDistance:F1}m ");

        // Reverse.
        t0 = Time.time;
        while (Time.time - t0 < 1.5f)
        {
            kart.Input = new GymRaceDriveInput { Brake = 1f };
            yield return null;
        }
        Require(kart.ForwardSpeed < -3f, $"no reverse ({kart.ForwardSpeed:F1})");

        // ---------------------------------------------------------------- drift
        kart.Respawn(padTop, Vector3.forward, Vector3.up);
        t0 = Time.time;
        while (Time.time - t0 < 3f)
        {
            kart.Input = new GymRaceDriveInput { Throttle = 1f };
            yield return null;
        }
        float maxAngle = 0f;
        int maxTier = 0;
        int turbos = 0;
        kart.MiniTurboStarted += tier => turbos = Mathf.Max(turbos, tier);
        t0 = Time.time;
        while (Time.time - t0 < 3.4f)
        {
            kart.Input = new GymRaceDriveInput { Throttle = 1f, Steer = 0.8f, DriftHeld = true };
            maxAngle = Mathf.Max(maxAngle, Mathf.Abs(kart.VisualDriftAngle));
            maxTier = Mathf.Max(maxTier, kart.DriftTier);
            yield return null;
        }
        Require(kart.IsDrifting, "kart did not drift");
        float headingVsVelocity = Vector3.Angle(kart.Heading, Vector3.ProjectOnPlane(kart.Body.linearVelocity, Vector3.up));
        kart.Input = new GymRaceDriveInput { Throttle = 1f };
        yield return Wait(0.15f);
        float turboSpeed = 0f;
        t0 = Time.time;
        while (Time.time - t0 < 1f)
        {
            kart.Input = new GymRaceDriveInput { Throttle = 1f };
            turboSpeed = Mathf.Max(turboSpeed, kart.ForwardSpeed);
            yield return null;
        }
        Require(maxAngle >= 15f, $"drift body angle only {maxAngle:F1}");
        Require(maxTier >= 2 && turbos >= 2, $"drift tier {maxTier} turbo {turbos}");
        Require(headingVsVelocity > 4f, $"drift has no slide (heading vs velocity {headingVsVelocity:F1})");
        Require(turboSpeed > top * 1.02f, $"mini-turbo speed {turboSpeed:F1} <= top {top:F1}");
        report.Append($"driftAngle={maxAngle:F1} slide={headingVsVelocity:F1} tier={maxTier} turbo={turboSpeed:F1} ");

        // ---------------------------------------------------------------- boost
        kart.Respawn(padTop, Vector3.forward, Vector3.up);
        kart.SetBoostMeter(0f);
        kart.MeterFilling = true;
        Time.timeScale = 3f;
        t0 = Time.time;
        while (kart.BoostMeter < 1f && Time.time - t0 < 20f)
        {
            kart.Input = new GymRaceDriveInput { Throttle = 0.6f, Steer = 0.3f };
            yield return null;
        }
        float fillTime = Time.time - t0;
        Time.timeScale = 1f;
        Require(kart.BoostMeter >= 1f && fillTime > 9f && fillTime < 14f, $"boost meter fill {fillTime:F1}s meter={kart.BoostMeter:F2}");
        kart.Respawn(padTop, Vector3.forward, Vector3.up);
        kart.SetBoostMeter(1f);
        t0 = Time.time;
        while (Time.time - t0 < 6f)
        {
            kart.Input = new GymRaceDriveInput { Throttle = 1f };
            yield return null;
        }
        float steadyDistance = chase.CurrentDistance;
        float steadyFov = chase.CurrentFieldOfView;
        float boostSpeed = 0f;
        t0 = Time.time;
        while (Time.time - t0 < 2.6f)
        {
            kart.Input = new GymRaceDriveInput { Throttle = 1f, BoostPressed = Time.time - t0 < 0.1f };
            boostSpeed = Mathf.Max(boostSpeed, kart.ForwardSpeed);
            yield return null;
        }
        float boostDistance = chase.CurrentDistance;
        float boostFov = chase.CurrentFieldOfView;
        Require(boostSpeed >= top * 1.35f, $"boost speed {boostSpeed:F1} < 1.35x {top:F1}");
        Require(boostDistance > steadyDistance + 1f && boostFov > steadyFov + 4f,
            $"camera did not pull back for boost dist {steadyDistance:F2}->{boostDistance:F2} fov {steadyFov:F1}->{boostFov:F1}");
        Require(steadyDistance > cruiseDistance - 0.5f && steadyDistance > GymRaceChaseCamera.BaseDistance + 1.5f,
            $"camera not pulled back at speed ({steadyDistance:F2})");
        report.Append($"fill={fillTime:F1}s boost={boostSpeed:F1} cam={steadyDistance:F1}->{boostDistance:F1} fov={steadyFov:F0}->{boostFov:F0} ");
        Object.Destroy(kart.gameObject);
        yield return null;

        // ------------------------------------------------------------ collision
        GymRaceKart left = SpawnKart("Test Kart L", padTop + new Vector3(-0.6f, 0f, 0f), Vector3.forward);
        GymRaceKart right = SpawnKart("Test Kart R", padTop + new Vector3(0.6f, 0f, 60f), Vector3.back);
        chase.SetKart(left);
        float minGap = float.MaxValue;
        float headOnOverlap = 0f;
        // Under lane load one frame can cover several fixed steps; sample the
        // head-on contact at a bounded step so the gap is the physics result.
        float savedMaxDelta = Time.maximumDeltaTime;
        Time.maximumDeltaTime = 1f / 30f;
        t0 = Time.time;
        while (Time.time - t0 < 4.5f)
        {
            left.Input = new GymRaceDriveInput { Throttle = 1f };
            right.Input = new GymRaceDriveInput { Throttle = 1f };
            minGap = Mathf.Min(minGap, Vector3.Distance(left.Body.position, right.Body.position));
            headOnOverlap = Mathf.Max(headOnOverlap, BodyOverlap(left, right));
            yield return null;
        }
        Time.maximumDeltaTime = savedMaxDelta;
        Require(left.KartHits > 0 && right.KartHits > 0, "karts never collided");
        Vector3 separation = left.Body.position - right.Body.position;
        float sideClearance = left.FootprintHalfExtents.x + right.FootprintHalfExtents.x;
        Require(headOnOverlap < 0.15f && (separation.z < 0f || Mathf.Abs(separation.x) >= sideClearance - 0.02f),
            $"head-on contact overlap={headOnOverlap:F3} centreGap={minGap:F3} final={separation.ToString("F3")}");
        report.Append($"bumpGap={minGap:F2} headOnOverlap={headOnOverlap:F2} ");
        Object.Destroy(left.gameObject);
        Object.Destroy(right.gameObject);
        yield return null;

        // A visible 5 cm bumper gap must stay clear even when the two karts are parked.
        left = SpawnKart("Clear Bumper A", padTop, Vector3.forward);
        right = SpawnKart("Clear Bumper B", padTop + Vector3.forward * 3.65f, Vector3.forward);
        yield return new WaitForFixedUpdate();
        yield return new WaitForFixedUpdate();
        Require(left.KartHits == 0 && right.KartHits == 0, "separated bumpers registered a contact");
        Object.Destroy(right.gameObject);
        yield return null;

        // Reproduce the spiral overlap with the same horizontal footprint on different decks.
        float deckGap = GymRaceTrackLayout.SpiralEntryHeight - GymRaceTrackLayout.SpiralExitHeight;
        right = SpawnKart("Upper Deck Kart", padTop + Vector3.up * deckGap, Vector3.forward);
        right.SetRemoteDriven();
        left.Input = new GymRaceDriveInput { Throttle = 1f };
        yield return new WaitForFixedUpdate();
        yield return new WaitForFixedUpdate();
        Require(left.KartHits == 0 && right.KartHits == 0, "upper deck hit a lower kart");
        report.Append("clearBumpers=ok deckIsolation=ok ");
        Object.Destroy(left.gameObject);
        Object.Destroy(right.gameObject);
        yield return null;

        // ------------------------------------------------------ drift collision
        // Side by side, both drift into each other: the swung-out bodies must
        // touch and push apart, not pass through each other.
        left = SpawnKart("Drift Kart L", padTop + new Vector3(-1.4f, 0f, 0f), Vector3.forward);
        right = SpawnKart("Drift Kart R", padTop + new Vector3(1.4f, 0f, 0f), Vector3.forward);
        chase.SetKart(left);
        Time.maximumDeltaTime = 1f / 30f;
        t0 = Time.time;
        while (Time.time - t0 < 2.5f)
        {
            left.Input = new GymRaceDriveInput { Throttle = 1f };
            right.Input = new GymRaceDriveInput { Throttle = 1f };
            yield return null;
        }
        float worstOverlap = 0f;
        float closest = float.MaxValue;
        bool bothDrifted = false;
        t0 = Time.time;
        while (Time.time - t0 < 2.5f)
        {
            left.Input = new GymRaceDriveInput { Throttle = 1f, Steer = 0.9f, DriftHeld = true };
            right.Input = new GymRaceDriveInput { Throttle = 1f, Steer = -0.9f, DriftHeld = true };
            bothDrifted |= left.IsDrifting && right.IsDrifting && Mathf.Abs(left.VisualDriftAngle) > 12f;
            worstOverlap = Mathf.Max(worstOverlap, BodyOverlap(left, right));
            closest = Mathf.Min(closest, Vector3.Distance(left.Body.position, right.Body.position));
            yield return null;
        }
        Time.maximumDeltaTime = savedMaxDelta;
        Require(bothDrifted, "drift-collision karts never drifted");
        Require(closest < 3.4f, $"drift-collision karts never met (closest {closest:F2})");
        Require(worstOverlap < 0.15f, $"drifting bodies overlapped {worstOverlap:F2} m");
        report.Append($"driftOverlap={worstOverlap:F2} driftClosest={closest:F2} ");
        Object.Destroy(left.gameObject);
        Object.Destroy(right.gameObject);

        // ------------------------------------------------------------ crest hop
        // Karts are not glued to the road: a 10 degree ramp onto a flat deck at
        // speed throws the kart, and gravity brings it back down onto the deck.
        const float rampAngle = 10f, rampLength = 14f;
        float rampZ = padTop.z + 90f;
        float sin = Mathf.Sin(rampAngle * Mathf.Deg2Rad), cos = Mathf.Cos(rampAngle * Mathf.Deg2Rad);
        Vector3 rampNormal = new Vector3(0f, cos, -sin);
        Vector3 rampTopMid = new Vector3(0f, padTop.y + rampLength * 0.5f * sin, rampZ + rampLength * 0.5f * cos);
        GameObject ramp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ramp.layer = GymRaceTrackBuilder.RaceTrackLayer;
        ramp.transform.SetPositionAndRotation(rampTopMid - rampNormal * 0.5f, Quaternion.Euler(-rampAngle, 0f, 0f));
        ramp.transform.localScale = new Vector3(8f, 1f, rampLength);
        float deckY = padTop.y + rampLength * sin;
        float deckZ = rampZ + rampLength * cos;
        GameObject deck = GameObject.CreatePrimitive(PrimitiveType.Cube);
        deck.layer = GymRaceTrackBuilder.RaceTrackLayer;
        deck.transform.position = new Vector3(0f, deckY - 0.5f, deckZ + 30f);
        deck.transform.localScale = new Vector3(8f, 1f, 60f);
        Physics.SyncTransforms();
        GymRaceKart hopper = SpawnKart("Crest Kart", padTop + new Vector3(0f, 0f, -40f), Vector3.forward);
        chase.SetKart(hopper);
        float peak = 0f;
        bool landed = false;
        float crestSpeed = 0f;
        t0 = Time.time;
        while (Time.time - t0 < 12f && hopper.Body.position.z < deckZ + 55f)
        {
            hopper.Input = new GymRaceDriveInput { Throttle = 1f };
            float z = hopper.Body.position.z;
            if (z > deckZ)
            {
                if (crestSpeed == 0f) crestSpeed = hopper.ForwardSpeed;
                float height = hopper.Body.position.y - hopper.Radius - deckY;
                if (height > 0.4f && peak <= 0.4f) CaptureMain("crest_hop.png");
                peak = Mathf.Max(peak, height);
                landed |= peak > 0.25f && height < 0.08f;
            }
            yield return null;
        }
        Object.Destroy(hopper.gameObject);
        Object.Destroy(ramp);
        Object.Destroy(deck);
        Require(crestSpeed > 20f, $"crest kart reached the deck at {crestSpeed:F1} m/s");
        Require(peak > 0.25f, $"kart stayed glued over the crest (peak {peak:F2} m at {crestSpeed:F1} m/s)");
        Require(landed, $"kart never came back down onto the deck (peak {peak:F2} m)");
        report.Append($"crestHop={peak:F2}m@{crestSpeed:F0} ");
        Object.Destroy(pad);
        yield return null;

        // ------------------------------------------------------ real track laps
        GymRaceCorridorClearance.Clear();
        track = GymRaceTrackBuilder.Build(null);
        GymRaceCityCarver.CarveNow();
        yield return null;
        Physics.SyncTransforms();

        // Approach a real barrier bumper-first, using the production wall profile.
        GymRaceTrackPath road = GymRaceTrackLayout.Main;
        road.Sample(GymRaceTrackLayout.StartLineDistance + 1f, out Vector3 faceApproach, out _,
            out Vector3 across, out float roadHalfWidth);
        Ray aboveRail = new Ray(faceApproach + Vector3.up * (GymRaceTrackBuilder.BarrierHeight + 0.2f), across);
        foreach (MeshCollider wall in track.WallColliders)
        {
            Require(!wall.Raycast(aboveRail, out _, roadHalfWidth + 0.2f), "invisible collider above the concrete rail");
        }
        GymRaceKart wallProbe = SpawnKart("Wall Contact Kart", faceApproach, across);
        wallProbe.AttachTrack(track);
        float contactBy = Time.time + 2f;
        WaitForFixedUpdate physicsStep = new WaitForFixedUpdate();
        while (wallProbe.WallHits == 0 && Time.time < contactBy)
        {
            wallProbe.Input = new GymRaceDriveInput { Throttle = 1f };
            yield return physicsStep;
        }
        float faceGap = roadHalfWidth - Vector3.Dot(wallProbe.Body.position - faceApproach, across) -
            wallProbe.FootprintHalfExtents.y;
        Require(wallProbe.WallHits > 0 && Mathf.Abs(faceGap) < 0.2f,
            $"wall contact was {faceGap:F2} m from the visual bumper");
        report.Append($"wallBumperGap={faceGap:F2} ");
        Object.Destroy(wallProbe.gameObject);
        yield return null;

        float outerLap = 0f;
        float shortcutLap = 0f;
        for (int run = 0; run < 2; run++)
        {
            Pose slot = GymRaceTrackLayout.GridSlot(0);
            GymRaceKart lapKart = SpawnKart(run == 0 ? "Lap Kart Outer" : "Lap Kart Shortcut", slot.position, Vector3.forward);
            lapKart.AttachTrack(track);
            GymRaceRacer racer = lapKart.gameObject.AddComponent<GymRaceRacer>();
            GymRaceAIDriver ai = lapKart.gameObject.AddComponent<GymRaceAIDriver>();
            ai.ShortcutChoice = run;
            ai.AllowBoost = false;
            chase.SetKart(lapKart);
            yield return null;
            racer.ResetProgress(Time.time);
            Time.timeScale = 2f;
            int frames = 0;
            int grounded = 0;
            int respawns = 0;
            bool reversed = false;
            bool usedShortcut = false;
            float raceStart = Time.time;
            while (racer.Crossings < 2 && Time.time - raceStart < 120f)
            {
                lapKart.Input = ai.Think(Time.time - raceStart);
                racer.Tick(Time.time, Time.deltaTime, true);
                usedShortcut |= racer.OnShortcut;
                if (racer.NeedsRespawn)
                {
                    respawns++;
                    report.Append($"respawn{run}@{lapKart.Body.position} ");
                    racer.RespawnAtSafePoint();
                }
                frames++;
                if (lapKart.Grounded) grounded++;
                reversed |= lapKart.ForwardSpeed < -0.5f;
                yield return null;
            }
            Time.timeScale = 1f;
            Require(racer.Crossings >= 2, $"run {run} did not finish a lap (crossings={racer.Crossings} s={racer.MainDistance:F0} pos={lapKart.Body.position})");
            Require(racer.LapTimes.Count == 1, $"run {run} lap times {racer.LapTimes.Count}");
            float groundedRatio = grounded / (float)Mathf.Max(frames, 1);
            Require(respawns == 0, $"run {run} needed {respawns} respawns");
            Require(!reversed, $"run {run} had to reverse on a clear road");
            Require(groundedRatio > 0.93f, $"run {run} grounded only {groundedRatio:P0}");
            Require(usedShortcut == (run == 1), $"run {run} shortcut use {usedShortcut}");
            if (run == 0) outerLap = racer.LapTimes[0];
            else shortcutLap = racer.LapTimes[0];
            report.Append($"lap{(run == 0 ? "Outer" : "Short")}={racer.LapTimes[0]:F1}s grounded={groundedRatio:P0} walls={lapKart.WallHits} ");

            if (run == 1)
            {
                // An occupied respawn at the closed path's seam must search back around the lap.
                road.Sample(1f, out Vector3 seam, out Vector3 seamHeading, out Vector3 seamRight, out _);
                lapKart.Respawn(seam, seamHeading, Vector3.Cross(seamHeading, seamRight).normalized);
                racer.ResetProgress(Time.time);
                lapKart.Respawn(lapKart.Body.position + new Vector3(30f, 0f, 30f), Vector3.forward, Vector3.up);
                yield return Wait(0.3f);
                racer.Tick(Time.time, Time.deltaTime, true);
                Require(racer.NeedsRespawn, "off-track kart not flagged for respawn");
                GymRaceTrackPath savedPath = racer.LastSafeOnShortcut ? GymRaceTrackLayout.Shortcut : GymRaceTrackLayout.Main;
                float savedDistance = Mathf.Max(0f, racer.LastSafeDistance - (savedPath.Closed ? 4f : 0f));
                Require(savedPath == road && savedDistance < 0.01f, "did not stage the closed-path respawn seam");
                savedPath.Sample(savedDistance, out Vector3 occupiedPoint, out Vector3 occupiedHeading, out _, out _);
                GymRaceKart blocker = SpawnKart("Occupied Respawn", occupiedPoint, occupiedHeading);
                blocker.SetRemoteDriven();
                racer.RespawnAtSafePoint();
                Require(!racer.NeedsRespawn && Vector3.Distance(lapKart.Body.position, blocker.Body.position) > 3f,
                    "respawn placed the kart inside another vehicle");
                Object.Destroy(blocker.gameObject);
                yield return Wait(0.8f);
                Require(GymRaceTrackLayout.SignedDistanceToRoad(lapKart.Body.position) < 0f && lapKart.Grounded,
                    $"respawn did not land on the road ({lapKart.Body.position})");
                report.Append("occupiedRespawn=clear ");
            }
            Object.Destroy(lapKart.gameObject);
            yield return null;
        }
        // ------------------------------------------------- AI difficulty pace
        // Hard karts: the AI at the new Hard skill must lap the outer road
        // clean and faster than the old Hard skill (half the grip budget).
        float[] hardLaps = new float[2];
        for (int run = 0; run < 2; run++)
        {
            float skill = run == 0 ? GymRaceDirector.AiSkillScale(2) * 0.5f : GymRaceDirector.AiSkillScale(2);
            Pose slot = GymRaceTrackLayout.GridSlot(0);
            GymRaceKart lapKart = SpawnKart("Hard Kart " + run, slot.position, Vector3.forward);
            lapKart.KartStats = GymRaceDirector.ScaleStats(GymRaceKart.Stats.Default, 2);
            lapKart.AttachTrack(track);
            GymRaceRacer racer = lapKart.gameObject.AddComponent<GymRaceRacer>();
            GymRaceAIDriver ai = lapKart.gameObject.AddComponent<GymRaceAIDriver>();
            ai.ShortcutChoice = 0;
            ai.AllowBoost = false;
            ai.Skill = skill;
            chase.SetKart(lapKart);
            yield return null;
            racer.ResetProgress(Time.time);
            Time.timeScale = 2f;
            int respawns = 0;
            float raceStart = Time.time;
            while (racer.Crossings < 2 && Time.time - raceStart < 120f)
            {
                lapKart.Input = ai.Think(Time.time - raceStart);
                racer.Tick(Time.time, Time.deltaTime, true);
                if (racer.NeedsRespawn)
                {
                    respawns++;
                    racer.RespawnAtSafePoint();
                }
                yield return null;
            }
            Time.timeScale = 1f;
            Require(racer.LapTimes.Count == 1, $"hard run {run} (skill {skill:F2}) did not finish a lap");
            Require(respawns == 0, $"hard run {run} (skill {skill:F2}) needed {respawns} respawns");
            hardLaps[run] = racer.LapTimes[0];
            Object.Destroy(lapKart.gameObject);
            yield return null;
        }
        Require(hardLaps[1] < hardLaps[0] - 0.5f, $"new Hard AI lap {hardLaps[1]:F1}s not faster than old {hardLaps[0]:F1}s");
        report.Append($"hardLap old={hardLaps[0]:F1}s new={hardLaps[1]:F1}s ");

        // ------------------------------------------- outer road after the fork
        // A kart that drifts toward the cut right after the fork, then keeps
        // right on the outer road, must stay on the main lap (no respawn).
        {
            GymRaceTrackPath main = GymRaceTrackLayout.Main;
            GymRaceTrackPath cut = GymRaceTrackLayout.Shortcut;
            float fork = GymRaceTrackLayout.ShortcutForkDistance;
            float span = main.WrapDistance(GymRaceTrackLayout.ShortcutMergeDistance - fork);
            GymRaceKart probe = SpawnKart("Branch Probe", PathPoint(main, fork - 20f), Vector3.forward);
            probe.Body.isKinematic = true;
            GymRaceRacer probeRacer = probe.gameObject.AddComponent<GymRaceRacer>();
            yield return null;
            probeRacer.ResetProgress(Time.time);
            bool tagged = false;
            int probeRespawns = 0;
            for (float d = -20f; d <= span; d += 0.5f)
            {
                main.Sample(main.WrapDistance(fork + d), out Vector3 mainPoint, out _, out _, out _);
                Vector3 position = mainPoint;
                if (d > 4f && d < 24f)
                {
                    cut.Sample(cut.ClosestDistance(mainPoint), out Vector3 cutPoint, out _, out _, out _);
                    position = Vector3.Lerp(mainPoint, cutPoint, 0.65f);
                }
                probe.Body.position = position + Vector3.up * 0.6f;
                probeRacer.Tick(Time.time, 0.02f, true);
                tagged |= probeRacer.OnShortcut;
                if (probeRacer.NeedsRespawn) probeRespawns++;
            }
            Require(probeRespawns == 0, $"outer road after the fork flagged {probeRespawns} respawns");
            Require(!probeRacer.OnShortcut, "outer road kart still tracked on the shortcut");
            report.Append($"outerAfterFork=ok tagged={(tagged ? 1 : 0)} ");
            Object.Destroy(probe.gameObject);
            yield return null;
        }

        float ratio = shortcutLap / Mathf.Max(outerLap, 0.01f);
        Require(ratio > 0.9f && ratio < 1.1f, $"shortcut lap {shortcutLap:F1}s vs outer {outerLap:F1}s ratio {ratio:F2}");
        report.Append($"branchRatio={ratio:F2}");
    }

    private static Vector3 PathPoint(GymRaceTrackPath path, float distance)
    {
        path.Sample(path.WrapDistance(distance), out Vector3 point, out _, out _, out _);
        return point;
    }

    /// <summary>Ground-plane overlap depth of the two karts' visual boxes (separating axis test), 0 when apart.</summary>
    private static float BodyOverlap(GymRaceKart a, GymRaceKart b)
    {
        Transform boxA = a.Visual.GetChild(0);
        Transform boxB = b.Visual.GetChild(0);
        Vector3[] axes = { Flat(boxA.right).normalized, Flat(boxA.forward).normalized, Flat(boxB.right).normalized, Flat(boxB.forward).normalized };
        float depth = float.MaxValue;
        foreach (Vector3 axis in axes)
        {
            float overlap = Extent(boxA, axis) + Extent(boxB, axis) - Mathf.Abs(Vector3.Dot(Flat(boxB.position - boxA.position), axis));
            if (overlap <= 0f) return 0f;
            depth = Mathf.Min(depth, overlap);
        }
        return depth;
    }

    private static float Extent(Transform box, Vector3 axis) =>
        Mathf.Abs(Vector3.Dot(Flat(box.right), axis)) * box.lossyScale.x * 0.5f +
        Mathf.Abs(Vector3.Dot(Flat(box.forward), axis)) * box.lossyScale.z * 0.5f;

    private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

    // With a graphics device: what the chase camera sees, into Logs/agent/race.
    private static void CaptureMain(string file)
    {
        Camera camera = Camera.main;
        if (camera == null || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
        RenderTexture target = RenderTexture.GetTemporary(1280, 720, 24);
        RenderTexture previous = camera.targetTexture;
        camera.targetTexture = target;
        camera.Render();
        camera.targetTexture = previous;
        RenderTexture.active = target;
        Texture2D image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
        RenderTexture.active = null;
        RenderTexture.ReleaseTemporary(target);
        string folder = System.IO.Path.Combine(System.IO.Directory.GetParent(Application.dataPath).FullName, "..", "Logs", "agent", "race");
        System.IO.Directory.CreateDirectory(folder);
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, file), image.EncodeToPNG());
        Object.DestroyImmediate(image);
    }

    private static GymRaceKart SpawnKart(string name, Vector3 roadPoint, Vector3 forward)
    {
        GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
        visual.name = name + " Visual";
        Object.Destroy(visual.GetComponent<Collider>());
        visual.transform.localScale = new Vector3(1.8f, 1.1f, 3.6f);
        GameObject holder = new GameObject(name + " Visual Root");
        visual.transform.SetParent(holder.transform, false);
        visual.transform.localPosition = new Vector3(0f, 0.55f, 0f);
        GymRaceKart kart = GymRaceKart.Create(name, roadPoint, forward, GymRaceKart.Stats.Default, holder.transform);
        kart.MeterFilling = false;
        return kart;
    }

    private static void Finish(int code, string detail)
    {
        if (code == 0) Debug.Log("GYMCHAOS_RACE_KART_OK " + detail);
        else Debug.LogError("GYMCHAOS_RACE_KART_FAILED " + detail);
        SessionState.EraseBool(RequestedKey);
        EditorApplication.update -= Tick;
        routine = null;
        Time.timeScale = 1f;
        if (chase != null) chase.End();
        GymRaceCityCarver.Restore();
        GymRaceCorridorClearance.Restore();
        GymChaosVerifierClock.EndFixedStep();
        GymChaosVerifierSave.Restore();
        if (Application.isBatchMode)
        {
            GymChaosVerifierExit.Record(code);
            GymChaosVerifierExit.Quit(code);
        }
        else
        {
            EditorApplication.isPlaying = false;
        }
    }
}
#endif

#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Chaos race gate: the field is the Normal six plus Goku and Davie's bus.
/// Goku stands on the grid through the countdown, takes off at GO and flies
/// the track low, facing the way he travels, never off the road. Davie sits
/// on the front of the bus roof in the looping sitting_idle clip. No two car
/// bodies overlap, drifting or not. With a graphics device it writes
/// Logs/agent/race-chaos-*.png. Logs GYMCHAOS_RACE_CHAOS_OK.
/// </summary>
public static class GymChaosRaceChaosVerifier
{
    private const string RequestedKey = "GymChaos.RaceChaosVerificationRequested";
    private static IEnumerator routine;
    private static readonly Stack<IEnumerator> stack = new Stack<IEnumerator>();
    private static readonly StringBuilder report = new StringBuilder();

    [InitializeOnLoadMethod]
    private static void ResumeAfterReload()
    {
        if (!SessionState.GetBool(RequestedKey, false)) return;
        Hook();
    }

    [MenuItem("Tools/GymChaos/Run Race Chaos Verification")]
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

    private static IEnumerator Scenario()
    {
        float started = Time.realtimeSinceStartup;
        PlayerMovement player = null;
        while (player == null || !GymRaceCityCarver.CityReady() || GymRaceDirector.Instance == null)
        {
            if (Time.realtimeSinceStartup - started > 160f)
                throw new VerificationFailure($"scene not ready player={player != null} city={GymRaceCityCarver.CityReady()}");
            player = Object.FindFirstObjectByType<PlayerMovement>();
            yield return null;
        }
        float settle = Time.time + 2f;
        while (Time.time < settle) yield return null;

        GymRaceDirector director = GymRaceDirector.Instance;
        float trafficLimit = Time.time + 90f;
        while (director.BlockReasonForVerification != null)
        {
            Require(Time.time < trafficLimit, "race stayed blocked: " + director.BlockReasonForVerification);
            yield return null;
        }
        Require(director.StartRaceForVerification(player, true, GymRaceDirector.RaceMode.Chaos), "chaos race refused to start");
        Require(director.CurrentMode == GymRaceDirector.RaceMode.Chaos, "mode is not Chaos");
        Time.timeScale = GymChaosVerifierClock.ScenarioTimeScale;

        // ------------------------------------------------------------ the grid
        float limit = Time.time + 60f;
        while (director.CurrentPhase != GymRaceDirector.Phase.Countdown)
        {
            Require(Time.time < limit, $"chaos race never reached the countdown (phase {director.CurrentPhase})");
            Require(director.CurrentPhase != GymRaceDirector.Phase.Idle, "chaos race returned to idle");
            yield return null;
        }
        Require(director.Racers.Count == 8, $"{director.Racers.Count} racers, expected 8");
        // This gate measures the flight, the bus and the rams; a spin-out from an
        // item turns a body on purpose (GymChaosRacePickupVerifier covers the items).
        Require(director.Pickups != null, "the chaos race has no pickups");
        director.Pickups.AiUsesItems = false;
        GymRaceRacer goku = Find(director, "Gokoo");
        GymRaceRacer bus = Find(director, "Davie");
        Require(goku != null && bus != null, "no Goku or bus racer");
        EnemyFighter gokuBody = director.Drivers[goku.GridSlot];
        EnemyFighter davie = director.Drivers[bus.GridSlot];
        Require(gokuBody != null && gokuBody.gameObject.activeInHierarchy, "Goku body missing");
        Require(davie != null && davie.gameObject.activeInHierarchy, "Davie missing from the bus");
        Require(!gokuBody.IsGokuFlightActive && gokuBody.AnimationState != MixamoScanRetargetAnimator.MotionState.Flying,
            $"Goku not standing at the countdown ({gokuBody.AnimationState})");
        GokuAura gokuAura = gokuBody.GetComponent<GokuAura>();
        Require(gokuAura != null && !gokuAura.IsShowing, "Goku aura is missing or already visible on the grid");
        float gokuGridHeight = gokuBody.transform.position.y - RoadY(goku.Kart);
        Require(Mathf.Abs(gokuGridHeight) < 0.3f, $"Goku stands {gokuGridHeight:F2} m off the road at the grid");
        // Flying hitboxes: armed for the race, tight only once he is airborne.
        EnemyMeshHitboxRig gokuHitboxes = gokuBody.GetComponent<EnemyMeshHitboxRig>();
        Require(gokuHitboxes != null && gokuHitboxes.FlightProfileArmed,
            "Goku's flight hitbox profile is not armed");
        Require(Mathf.Abs(gokuHitboxes.FlightRadiusScaleFactor - 1f) < 0.001f,
            $"Goku's hitboxes are already tightened on the grid ({gokuHitboxes.FlightRadiusScaleFactor:F2})");

        // Bus body box in its holder frame (Davie is not under the holder).
        Transform busHolder = director.Cars[bus.GridSlot].Holder;
        Bounds busLocal = LocalBounds(busHolder);
        Require(busLocal.size.z > 9f && busLocal.size.z > busLocal.size.x * 2.5f, $"bus body {busLocal.size} is not a bus");
        MixamoScanRetargetAnimator davieAnimator = davie.VehicleBodyAnimator;
        Require(davieAnimator != null && davieAnimator.HasSittingIdleClip, "Davie has no sitting_idle clip");
        CheckDavieSeated(davieAnimator, busHolder, busLocal, "countdown");
        // The bus covers the chase view: it fades while it is in the way and
        // comes back solid the moment it is not.
        GymRaceVehicleFade fade = busHolder.GetComponent<GymRaceVehicleFade>();
        Require(fade != null, "the bus has no camera fade in chaos");
        Vector3 busMiddle = busHolder.TransformPoint(busLocal.center);
        Require(fade.EvaluateForVerification(busMiddle + Vector3.up * 8f, busMiddle - Vector3.up * 3f),
            "the bus did not fade when it blocked the view");
        Require(fade.CurrentAlpha <= GymRaceVehicleFade.FadedAlpha + 0.01f,
            $"faded bus alpha {fade.CurrentAlpha:F2}");
        Require(!fade.EvaluateForVerification(busMiddle + Vector3.right * 40f, busMiddle + Vector3.right * 60f),
            "the bus faded while it was out of the way");
        Require(fade.CurrentAlpha > 0.99f, $"clear bus alpha {fade.CurrentAlpha:F2}");
        // Coming back to solid has to give each renderer its own shadow mode
        // back: forcing the shadow-only proxy on drew a textureless white copy
        // of the bus over its livery.
        foreach (Renderer renderer in busHolder.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer.name != GymShadowProxy.ProxyName) continue;
            Require(renderer.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly,
                "the bus shadow proxy turned into a visible white bus after the fade cleared");
        }
        // A car-sized body never fades, even when the camera is looking through it.
        foreach (GymRaceVehicleFactory.Car other in director.Cars)
        {
            if (other.Holder == null || other.Holder == busHolder) continue;
            Bounds body = LocalBounds(other.Holder);
            if (body.size.z < 3f || body.size.z > 7f) continue;
            GymRaceVehicleFade carFade = other.Holder.GetComponent<GymRaceVehicleFade>();
            Require(carFade != null, $"{other.Holder.name} has no fade component");
            Vector3 middle = other.Holder.TransformPoint(body.center);
            Require(!carFade.EvaluateForVerification(middle + Vector3.up * 5f, middle - Vector3.up * 2f),
                $"{other.Holder.name} (a car) faded like the bus");
            break;
        }
        report.Append($"busFade=ok ");
        List<GymRaceKart> holders = new List<GymRaceKart>();
        List<Bounds> bodies = new List<Bounds>();
        for (int i = 0; i < director.Cars.Count; i++)
        {
            // The body the race actually separates: kart footprint in world metres.
            // Measuring renderers here was wrong twice over: world AABBs of spinning
            // parts inflated it (a 2 m car read as 5.33 m wide), and the model is
            // scaled, so local boxes are not metres on the road.
            GymRaceKart body = director.Cars[i].Holder != null
                ? director.Cars[i].Holder.GetComponentInParent<GymRaceKart>()
                : null;
            if (body == null) continue;
            Vector2 half = body.FootprintForVerification;
            if (half.sqrMagnitude < 0.01f) continue;
            Vector2 centre = body.FootprintCenterForVerification;
            holders.Add(body);
            bodies.Add(new Bounds(new Vector3(centre.x, 1f, centre.y),
                new Vector3(half.x * 2f, 2f, half.y * 2f)));
        }
        Capture(player, gokuBody.transform.position + gokuBody.transform.forward * 4f + Vector3.up * 1.5f, gokuBody.transform.position + Vector3.up, "race-chaos-grid-goku.png");
        // The faded state must read as the same bus at half opacity: a shot
        // from the chase side while the body covers the view.
        Vector3 fadedEye = busHolder.TransformPoint(new Vector3(6.5f, 2.4f, busLocal.max.z + 8f));
        Vector3 fadedFocus = busHolder.TransformPoint(busLocal.center);
        Require(fade.EvaluateForVerification(fadedEye, fadedFocus), "the bus did not fade for its own capture");
        // The shadow proxy stays shadow-only through the fade: any other cast
        // mode shows that textureless white copy over the see-through body.
        foreach (Renderer renderer in busHolder.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer.name != GymShadowProxy.ProxyName) continue;
            Require(renderer.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly,
                "the bus shadow proxy turned visible while the body was faded");
        }
        Capture(player, fadedEye, fadedFocus, "race-chaos-bus-fade.png");
        Require(!fade.EvaluateForVerification(busMiddle + Vector3.right * 40f, busMiddle + Vector3.right * 60f),
            "the bus stayed faded out of the way after its capture");
        Capture(player, busHolder.TransformPoint(new Vector3(-6f, 4.5f, busLocal.max.z + 6f)), davie.VehicleBodyAnimator.BodyRig.Hips.position, "race-chaos-grid-bus.png");
        report.Append($"racers=8 gokuGrid={gokuGridHeight:F2} bus={busLocal.size.z:F1}m roofSeat={LocalBounds(busHolder).max.y - busHolder.InverseTransformPoint(davieAnimator.BodyRig.Hips.position).y:F2} ");

        // Chaos rules: boost refills three times faster, a crash into the
        // scenery costs a third of the speed, and a ram throws the rival.
        GymRaceRacer me = Find(director, "You");
        Require(me != null && me.Kart != null, "no player kart");
        GymRaceKart mine = me.Kart;
        Require(Mathf.Abs(mine.BoostFillScale - GymRaceDirector.ChaosBoostFillScale) < 0.001f,
            $"chaos boost fill x{mine.BoostFillScale:F2}");
        Require(Mathf.Abs(mine.BoostFillSecondsCurrent - GymRaceKart.BoostFillSeconds / 3f) < 0.05f,
            $"chaos boost refills in {mine.BoostFillSecondsCurrent:F2}s");
        Require(Mathf.Abs(mine.ImpactSelfScale - GymRaceDirector.ChaosImpactSelfScale) < 0.001f,
            $"chaos wall impact scale {mine.ImpactSelfScale:F3}");
        Require(mine.WallSpeedKeepAfterImpact > 0.88f && mine.WallSpeedKeepAfterImpact < 0.96f,
            $"chaos wall keeps {mine.WallSpeedKeepAfterImpact:F3} of the speed");
        // Closing speed is negative while approaching (the normal points at us).
        Require(mine.RamSelfPushScale < 0.001f, $"chaos ram pushes back x{mine.RamSelfPushScale:F2}");
        Require(Mathf.Abs(mine.BumpKnockback - GymRaceDirector.ChaosBumpKnockback) < 0.001f &&
            mine.KnockbackFrom(-30f) > 18f,
            $"chaos ram throws {mine.KnockbackFrom(-30f):F1} m/s of a 30 m/s hit");
        // The hit costs the kart that was hit, never the one that hit it.
        Require(Mathf.Abs(mine.RammedSpeedKeep - GymRaceDirector.ChaosRammedSpeedKeep) < 0.001f &&
            mine.RammedSpeedKeep > 0.4f && mine.RammedSpeedKeep < 0.75f,
            $"a rammed kart keeps {mine.RammedSpeedKeep:F2} of its speed");
        float expectedTop = GymRaceKart.Stats.Default.TopSpeed *
            GymRaceDirector.SpeedScaleFor(director.CurrentDifficulty) * GymRaceDirector.ChaosTopSpeedScale;
        Require(Mathf.Abs(mine.KartStats.TopSpeed - expectedTop) < 0.05f,
            $"chaos top speed {mine.KartStats.TopSpeed:F2}, expected {expectedTop:F2}");
        report.Append($"boost={mine.BoostFillSecondsCurrent:F1}s wallKeep={mine.WallSpeedKeepAfterImpact:F2} ram={mine.KnockbackFrom(-30f):F1} top={mine.KartStats.TopSpeed:F1} ");

        // -------------------------------------------------------------- racing
        while (director.CurrentPhase != GymRaceDirector.Phase.Racing) yield return null;
        // A kart only drives from the road: one that starts beside it stands
        // there until a rival rams it back on.
        foreach (GymRaceRacer racer in director.Racers)
        {
            float off = GymRaceTrackLayout.SignedDistanceToRoad(racer.Kart.Body.position);
            Require(racer.Kart.Grounded && off < 0f, $"{racer.DisplayName} starts off the road ({off:F2} m, grounded={racer.Kart.Grounded})");
        }
        goku.Kart.StartMiniTurbo(0.25f);
        mine.StartMiniTurbo(0.25f);
        yield return null;
        Require(gokuAura.IsShowing, "Goku aura did not start at GO");
        Require(goku.Kart.MiniTurboTime > 0f && goku.Kart.Visual.Find("Exhaust Flame") == null,
            "Goku showed vehicle exhaust during mini-turbo");
        Require(mine.Visual.Find("Exhaust Flame").gameObject.activeInHierarchy,
            "vehicle mini-turbo has no visible exhaust");
        goku.Kart.StartBoost(0.25f);
        mine.StartBoost(0.25f);
        yield return null;
        Require(goku.Kart.IsBoosting && goku.Kart.Visual.Find("Exhaust Flame") == null,
            "Goku showed vehicle exhaust during boost");
        Require(mine.IsBoosting && mine.Visual.Find("Exhaust Flame").gameObject.activeInHierarchy,
            "vehicle boost has no visible exhaust");
        report.Append("gokuExhaust=off vehicleExhaust=on ");
        float go = Time.time;
        float takeoffBy = go + 1.5f;
        bool flying = false;
        float worstRoad = float.MinValue;
        float worstFacing = 1f;
        float maxLift = 0f;
        float worstOverlap = 0f;
        string worstPair = "-";
        int busDriftSamples = 0;
        int samples = 0;
        int glowingSamples = 0;
        float flightHitboxes = 1f;
        float startLoop = davieAnimator.VehicleLoopTimeForVerification;
        bool gokuShot = false;
        bool busShot = false;
        float raceEnd = go + 45f;
        Vector3[] previous = new Vector3[holders.Count];
        for (int i = 0; i < holders.Count; i++) previous[i] = holders[i].Body.position;
        while (Time.time < raceEnd)
        {
            Require(director.CurrentPhase == GymRaceDirector.Phase.Racing || director.CurrentPhase == GymRaceDirector.Phase.Finishing,
                $"race left racing ({director.CurrentPhase})");
            flying |= gokuBody.IsFlying && gokuBody.AnimationState == MixamoScanRetargetAnimator.MotionState.Flying;
            Require(Time.time < takeoffBy || flying, $"Goku did not take off after GO ({gokuBody.AnimationState})");
            if (flying)
            {
                samples++;
                if (gokuAura.IsShowing && gokuAura.CurrentBlend >= 0.99f) glowingSamples++;
                flightHitboxes = Mathf.Min(flightHitboxes, gokuHitboxes.FlightRadiusScaleFactor);
                worstRoad = Mathf.Max(worstRoad, GymRaceTrackLayout.SignedDistanceToRoad(goku.Kart.Body.position));
                maxLift = Mathf.Max(maxLift, gokuBody.transform.position.y - RoadY(goku.Kart));
                if (goku.Kart.ForwardSpeed > 4f)
                {
                    worstFacing = Mathf.Min(worstFacing, Vector3.Dot(Flat(gokuBody.transform.forward).normalized, goku.Kart.Heading));
                }
                if (!gokuShot && Time.time > go + 6f)
                {
                    gokuShot = true;
                    Transform g = gokuBody.transform;
                    Capture(player, g.position - g.forward * 5f + g.right * 3f + Vector3.up * 2.5f, g.position + Vector3.up * 0.8f, "race-chaos-goku-flying.png");
                }
            }
            if (bus.Kart.IsDrifting)
            {
                busDriftSamples++;
                if (!busShot)
                {
                    busShot = true;
                    Capture(player, busHolder.TransformPoint(new Vector3(9f, 7f, 6f)), busHolder.TransformPoint(busLocal.center), "race-chaos-bus-drift.png");
                }
            }
            CheckDavieSeated(davieAnimator, busHolder, busLocal, "racing");
            for (int a = 0; a < holders.Count; a++)
            {
                for (int b = a + 1; b < holders.Count; b++)
                {
                    float overlap = Overlap(holders[a], bodies[a], holders[b], bodies[b]);
                    if (overlap > 0.28f)
                    {
                        GymRaceKart first = holders[a], second = holders[b];
                        Vector3 p = first.Body.position, q = second.Body.position;
                        Debug.Log($"GYMCHAOS_CHAOS_OVERLAP_EVENT t={Time.time - go:F2} depth={overlap:F2} " +
                            $"{first.name}/{second.name} physics={p:F2}/{q:F2} visual={first.Visual.position:F2}/{second.Visual.position:F2} " +
                            $"moved={(p - previous[a]).magnitude:F2}/{(q - previous[b]).magnitude:F2} " +
                            $"normal={first.GroundNormal:F2}/{second.GroundNormal:F2} speed={first.Speed:F1}/{second.Speed:F1}");
                    }
                    if (overlap > worstOverlap)
                    {
                        worstOverlap = overlap;
                        worstPair = holders[a].name + "/" + holders[b].name;
                    }
                }
            }
            for (int i = 0; i < holders.Count; i++) previous[i] = holders[i].Body.position;
            yield return null;
        }
        float loops = (davieAnimator.VehicleLoopTimeForVerification - startLoop) / Mathf.Max(0.01f, davieAnimator.SittingIdleClipLength);
        Require(flying && samples > 100, $"Goku flight samples {samples}");
        Require(glowingSamples >= samples - 2, $"Goku race aura visible for {glowingSamples}/{samples} flight samples");
        Require(worstRoad < 0.3f, $"Goku left the road by {worstRoad:F2} m");
        Require(maxLift < 0.6f, $"Goku flew {maxLift:F2} m above the road (root)");
        Require(worstFacing > 0.85f, $"Goku faced away from his travel ({worstFacing:F2})");
        Require(flightHitboxes <= 0.81f, $"Goku's flying hitboxes stayed at x{flightHitboxes:F2}");
        Require(busDriftSamples > 0, "bus never drifted");
        Require(loops > 1f, $"sitting_idle played {loops:F2} loops in the race");
        for (int i = 0; i < holders.Count; i++)
        {
            Bounds measured = BodyBounds(holders[i].Visual);
            GymRaceKart kart = holders[i];
            Debug.Log("GYMCHAOS_CHAOS_BOX " + holders[i].name + " body=" + measured.size.ToString("F2") +
                " center=" + measured.center.ToString("F2") + " physics=" + (kart != null ? kart.FootprintForVerification.ToString("F2") : "none"));
        }
        Require(worstOverlap < 0.3f, $"car bodies overlapped {worstOverlap:F2} m ({worstPair})");
        report.Append($"road={worstRoad:F2} lift={maxLift:F2} facing={worstFacing:F2} flyHitbox=x{flightHitboxes:F2} " +
            $"busDrift={busDriftSamples} loops={loops:F1} overlap={worstOverlap:F2} ");

        // ------------------------------------------------------------ teardown
        director.ForceResultsForVerification();
        limit = Time.time + 60f;
        while (director.CurrentPhase != GymRaceDirector.Phase.Idle)
        {
            Require(Time.time < limit, $"teardown stuck in {director.CurrentPhase}");
            yield return null;
        }
        Time.timeScale = 1f;
        yield return null;
        Require(GymRaceKart.All.Count == 0, $"{GymRaceKart.All.Count} karts left");
        Require(gokuBody == null && davie == null, "Goku or Davie left behind");
    }

    private static void CheckDavieSeated(MixamoScanRetargetAnimator animator, Transform busHolder, Bounds busLocal, string when)
    {
        Require(animator.CurrentVehiclePose == MixamoScanRetargetAnimator.VehiclePose.SittingIdle,
            $"{when}: Davie pose {animator.CurrentVehiclePose}, expected SittingIdle");
        Vector3 hips = busHolder.InverseTransformPoint(animator.BodyRig.Hips.position);
        // The roof crowns towards the middle: he has to sit on the panels
        // under him, so compare against the roof at his own x/z.
        float roof = GymRaceVehicleFactory.RoofHeightAt(busHolder, hips.x, hips.z, busLocal.max.y);
        Require(hips.y > roof - 0.05f && hips.y < roof + 0.32f,
            $"{when}: Davie hips {hips.y:F2} not on the roof under him ({roof:F2}, bus top {busLocal.max.y:F2})");
        Require(hips.z > busLocal.center.z + busLocal.extents.z * 0.4f && hips.z < busLocal.max.z,
            $"{when}: Davie hips z={hips.z:F2} not on the front of the roof ({busLocal.center.z:F2}..{busLocal.max.z:F2})");
        Require(Mathf.Abs(hips.x - busLocal.center.x) < busLocal.extents.x * 0.6f, $"{when}: Davie off the roof side ({hips.x:F2})");
    }

    private static GymRaceRacer Find(GymRaceDirector director, string name)
    {
        foreach (GymRaceRacer racer in director.Racers)
        {
            if (racer.DisplayName == name) return racer;
        }
        return null;
    }

    private static float RoadY(GymRaceKart kart) => kart.Body.position.y - kart.Radius;

    /// <summary>
    /// Tight body box in the holder frame for the overlap claim: each renderer's
    /// mesh box carried through that part's own transform. The world AABB of a
    /// spinning wheel or an open door is up to twice the part itself, so the old
    /// box grew and shrank with the animation phase and reported overlaps that
    /// were not there (a 2 m car read as 5.33 m wide, the 13 m bus as 17.56 m).
    /// </summary>
    private static Bounds BodyBounds(Transform holder)
    {
        Bounds bounds = new Bounds();
        bool first = true;
        foreach (Renderer renderer in holder.GetComponentsInChildren<Renderer>(true))
        {
            if (!renderer.enabled || renderer is ParticleSystemRenderer ||
                renderer is TrailRenderer || renderer is LineRenderer) continue;
            Bounds mesh = renderer.localBounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = mesh.center + Vector3.Scale(mesh.extents,
                    new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                Vector3 local = holder.InverseTransformPoint(renderer.transform.TransformPoint(corner));
                if (first)
                {
                    bounds = new Bounds(local, Vector3.zero);
                    first = false;
                }
                else
                {
                    bounds.Encapsulate(local);
                }
            }
        }
        return bounds;
    }

    private static Bounds LocalBounds(Transform holder)
    {
        Bounds bounds = new Bounds();
        bool first = true;
        foreach (Renderer renderer in holder.GetComponentsInChildren<Renderer>())
        {
            if (!renderer.enabled || renderer is ParticleSystemRenderer) continue;
            Bounds world = renderer.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = world.center + Vector3.Scale(world.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 local = holder.InverseTransformPoint(corner);
                if (first) bounds = new Bounds(local, Vector3.zero);
                else bounds.Encapsulate(local);
                first = false;
            }
        }
        return bounds;
    }

    /// <summary>
    /// Ground-plane overlap depth of two kart footprints, 0 when apart. The kart
    /// rigidbody never rotates (FreezeRotation): the box faces the drawn body,
    /// which is the facing the contact solver uses.
    /// </summary>
    private static float Overlap(GymRaceKart a, Bounds la, GymRaceKart b, Bounds lb)
    {
        // A flying racer above a car shares no space with it: the claim is about
        // two bodies in the same place, so the boxes must also overlap in height.
        float ay = a.transform.position.y + la.center.y, by = b.transform.position.y + lb.center.y;
        if (ay + la.extents.y < by - lb.extents.y + 0.05f || by + lb.extents.y < ay - la.extents.y + 0.05f)
        {
            return 0f;
        }
        Vector3 fa = Flat(a.Visual.forward).normalized, fb = Flat(b.Visual.forward).normalized;
        Vector3 ra = new Vector3(fa.z, 0f, -fa.x), rb = new Vector3(fb.z, 0f, -fb.x);
        Vector3 ca = a.transform.position + ra * la.center.x + fa * la.center.z;
        Vector3 cb = b.transform.position + rb * lb.center.x + fb * lb.center.z;
        Vector3[] axes = { ra, fa, rb, fb };
        float depth = float.MaxValue;
        foreach (Vector3 axis in axes)
        {
            // A rounded body is smaller than its box: shrink to 85 % of the box.
            float ea = (Mathf.Abs(Vector3.Dot(ra, axis)) * la.extents.x + Mathf.Abs(Vector3.Dot(fa, axis)) * la.extents.z) * 0.85f;
            float eb = (Mathf.Abs(Vector3.Dot(rb, axis)) * lb.extents.x + Mathf.Abs(Vector3.Dot(fb, axis)) * lb.extents.z) * 0.85f;
            float overlap = ea + eb - Mathf.Abs(Vector3.Dot(Flat(cb - ca), axis));
            if (overlap <= 0f) return 0f;
            depth = Mathf.Min(depth, overlap);
        }
        return depth;
    }

    private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

    // With a graphics device: a still from a free camera into Logs/agent.
    private static void Capture(PlayerMovement player, Vector3 from, Vector3 at, string file)
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null || player == null) return;
        Camera source = player.playerCamera;
        GameObject go = new GameObject("Race Chaos Capture Camera");
        Camera camera = go.AddComponent<Camera>();
        camera.CopyFrom(source);
        camera.transform.SetPositionAndRotation(from, Quaternion.LookRotation(at - from, Vector3.up));
        camera.fieldOfView = 55f;
        RenderTexture target = new RenderTexture(1600, 900, 24);
        camera.targetTexture = target;
        camera.Render();
        RenderTexture.active = target;
        Texture2D picture = new Texture2D(1600, 900, TextureFormat.RGB24, false);
        picture.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0);
        RenderTexture.active = null;
        string directory = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "..", "Logs", "agent");
        System.IO.Directory.CreateDirectory(directory);
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(directory, file), picture.EncodeToPNG());
        Object.Destroy(picture);
        camera.targetTexture = null;
        Object.Destroy(target);
        Object.Destroy(go);
    }

    private static void Finish(int code, string detail)
    {
        if (code == 0) Debug.Log("GYMCHAOS_RACE_CHAOS_OK " + detail);
        else Debug.LogError("GYMCHAOS_RACE_CHAOS_FAILED " + detail);
        SessionState.EraseBool(RequestedKey);
        EditorApplication.update -= Tick;
        routine = null;
        Time.timeScale = 1f;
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

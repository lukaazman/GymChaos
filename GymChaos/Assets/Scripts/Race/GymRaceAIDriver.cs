using UnityEngine;

/// <summary>
/// Racing AI: follows the centre line with a personal lane offset, slows for
/// tight corners, drifts through the sharp ones, fires the boost on straights
/// and edges away from karts close ahead. The same driver serves as the
/// verifier autopilot for the player kart.
/// </summary>
[RequireComponent(typeof(GymRaceRacer))]
public sealed class GymRaceAIDriver : MonoBehaviour
{
    public float LaneOffset;
    public float Skill = 1f;
    public float Aggression;
    public bool AllowDrift = true;
    public bool AllowBoost = true;
    /// <summary>-1 decide randomly per lap, 0 always outer road, 1 always shortcut.</summary>
    public int ShortcutChoice = -1;

    private const float LateralGrip = 17f;
    /// <summary>Seconds off the line with no corner limit. The grid is tight:
    /// a driver that lifts here is rear-ended before the first corner.</summary>
    public const float LaunchSeconds = 1.4f;
    /// <summary>Slowest a kart may crawl before the driver backs out of it.</summary>
    private const float StuckSpeed = 1.6f;
    private const float StuckSeconds = 1.2f;
    private const float ReverseSeconds = 0.9f;
    private const float RecoverySeconds = 1.5f;
    private const float CornerBraking = 17f;

    private GymRaceRacer racer;
    private GymRaceKart kart;
    private int decidedForLap = -1;
    private float wobble;
    private float stuckTimer;
    private float reverseUntil = -1f;
    private float centerUntil = -1f;
    private float reverseSteer;
    private float lastRaceTime;

    private void Awake()
    {
        racer = GetComponent<GymRaceRacer>();
        kart = GetComponent<GymRaceKart>();
        wobble = Random.value * 10f;
    }

    public GymRaceDriveInput Think(float raceTime)
    {
        GymRaceDriveInput input = new GymRaceDriveInput();
        if (kart == null || kart.Body == null)
        {
            return input;
        }
        // Seconds since GO. A rematch starts the clock again: forget the last race's reverse.
        if (raceTime < lastRaceTime)
        {
            reverseUntil = -1f;
            centerUntil = -1f;
            stuckTimer = 0f;
        }
        lastRaceTime = raceTime;
        DecideBranch();
        GymRaceTrackPath path = racer.OnShortcut ? GymRaceTrackLayout.Shortcut : GymRaceTrackLayout.Main;
        float s = racer.BranchDistance;
        float speed = Mathf.Max(kart.ForwardSpeed, 0f);
        Vector3 position = kart.Body.position;

        float near = RouteCurvature(path, s, 14f);
        float turn = Mathf.InverseLerp(1f / 50f, 1f / 18f, near);
        float lookAhead = Mathf.Lerp(7f + speed * 0.30f, 5f + speed * 0.12f, turn);
        GymRaceTrackPath targetPath = path;
        float targetDistance = s + lookAhead;
        ResolveRoute(ref targetPath, ref targetDistance);
        targetPath.Sample(targetDistance, out Vector3 target, out _, out Vector3 right, out float halfWidth);
        right.y = 0f;
        right.Normalize();
        if (raceTime >= centerUntil)
        {
            Vector2 half = kart.FootprintHalfExtents;
            float yaw = Mathf.Abs(Vector3.Dot(kart.Heading, right));
            float bodyWidth = half.x * Mathf.Sqrt(1f - Mathf.Min(1f, yaw * yaw)) + half.y * yaw;
            float room = Mathf.Max(0f, halfWidth - bodyWidth - 0.55f);
            float lane = (LaneOffset + Mathf.Sin(raceTime * 0.35f + wobble) * 0.6f) * (1f - turn * 0.45f);
            lane += AvoidOffset(position, right);
            target += right * Mathf.Clamp(lane, -room, room);
        }

        Vector3 to = Vector3.ProjectOnPlane(target - position, Vector3.up);
        float angle = Vector3.SignedAngle(kart.Heading, to, Vector3.up);
        input.Steer = Mathf.Clamp(angle / 20f, -1f, 1f);

        // Wedged in a corner (a wall, a rival, the cheek of a kerb): back out
        // steering the other way instead of grinding there for the race.
        if (raceTime < reverseUntil)
        {
            input.Throttle = 0f;
            input.Brake = 1f;
            input.Steer = reverseSteer;
            return input;
        }
        // A spun-out kart is slow on purpose: it is not wedged.
        if (kart.Speed < StuckSpeed && kart.Grounded && raceTime > LaunchSeconds + 1f && kart.SpinTime <= 0f)
        {
            stuckTimer += Time.deltaTime;
            if (stuckTimer >= StuckSeconds)
            {
                stuckTimer = 0f;
                reverseUntil = raceTime + ReverseSeconds;
                centerUntil = reverseUntil + RecoverySeconds;
                reverseSteer = angle >= 0f ? -1f : 1f;
                input.Steer = reverseSteer;
                input.Brake = 1f;
                return input;
            }
        }
        else
        {
            stuckTimer = 0f;
        }

        // Off the line: everyone leaves the grid flat out.
        if (raceTime < LaunchSeconds)
        {
            input.Throttle = 1f;
            input.Brake = 0f;
            input.DriftHeld = false;
            return input;
        }

        float top = kart.CurrentMaxSpeed > 0f ? kart.CurrentMaxSpeed : kart.KartStats.TopSpeed;
        float limit = ApproachSpeed(path, s, speed, top);
        if (Mathf.Abs(angle) > 55f)
        {
            limit = Mathf.Min(limit, 7f);
        }
        if (speed > limit + 1f)
        {
            input.Brake = Mathf.Clamp01((speed - limit) / 6f);
        }
        else
        {
            input.Throttle = Mathf.Clamp01(limit / top);
        }

        // Drift through sharp corners at speed.
        if (AllowDrift && near > 1f / 30f && speed > 13f && speed <= limit + 0.5f &&
            Mathf.Abs(angle) >= 7f && Mathf.Abs(angle) < 36f && raceTime >= centerUntil)
        {
            input.DriftHeld = true;
        }
        else if (kart.IsDrifting && near > 1f / 45f && speed <= limit + 1f &&
            Mathf.Abs(angle) < 36f && input.Steer * kart.DriftDirection >= -0.15f && raceTime >= centerUntil)
        {
            input.DriftHeld = true;
        }

        if (AllowBoost && kart.BoostMeter >= 1f && Mathf.Abs(angle) < 9f && raceTime >= centerUntil &&
            RouteCurvature(path, s, 55f + speed * 0.5f) < 1f / 70f)
        {
            input.BoostPressed = true;
        }
        return input;
    }

    private void DecideBranch()
    {
        int lap = racer.Crossings;
        if (decidedForLap == lap)
        {
            return;
        }
        decidedForLap = lap;
        racer.PreferShortcut = ShortcutChoice < 0 ? Random.value < 0.5f : ShortcutChoice == 1;
    }

    /// <summary>Resolves all aim and braking samples along the driver's chosen branch.</summary>
    private void ResolveRoute(ref GymRaceTrackPath path, ref float s)
    {
        GymRaceTrackPath main = GymRaceTrackLayout.Main;
        GymRaceTrackPath shortcut = GymRaceTrackLayout.Shortcut;
        if (path == shortcut && s > shortcut.Length)
        {
            path = main;
            s = GymRaceTrackLayout.ShortcutMergeDistance + s - shortcut.Length;
            return;
        }
        if (path == main && racer.PreferShortcut)
        {
            float fork = GymRaceTrackLayout.ShortcutForkDistance;
            float past = main.WrapDistance(s - fork);
            bool nearFork = main.WrapDistance(fork - racer.BranchDistance) < 90f ||
                main.WrapDistance(racer.BranchDistance - fork) < 30f;
            if (nearFork && past < shortcut.Length)
            {
                path = shortcut;
                s = past;
            }
        }
    }

    /// <summary>Uses only the braking needed to reach each bend at a controllable speed.</summary>
    private float ApproachSpeed(GymRaceTrackPath path, float s, float speed, float top)
    {
        float limit = top;
        float yawRate = kart.KartStats.Handling * Mathf.Deg2Rad * 0.81f;
        float horizon = Mathf.Clamp(speed * speed / (2f * CornerBraking) + 8f, 14f, 48f);
        for (float ahead = 2f; ahead <= horizon; ahead += 3f)
        {
            float curve = CurvatureOnRoute(path, s + ahead);
            if (curve < 1e-4f) continue;
            float corner = Mathf.Min(Mathf.Sqrt(LateralGrip * Skill / curve), yawRate / curve);
            float approach = Mathf.Sqrt(corner * corner + 2f * CornerBraking * Mathf.Max(0f, ahead - 5f));
            limit = Mathf.Min(limit, approach);
        }
        return limit;
    }

    /// <summary>Finds the highest curvature ahead, including a branch transition if present.</summary>
    private float RouteCurvature(GymRaceTrackPath path, float start, float length)
    {
        float max = 0f;
        for (float ahead = 0f; ahead <= length; ahead += 3f)
        {
            max = Mathf.Max(max, CurvatureOnRoute(path, start + ahead));
        }
        return max;
    }

    /// <summary>Measures the bend at one point on the selected route.</summary>
    private float CurvatureOnRoute(GymRaceTrackPath path, float distance)
    {
        ResolveRoute(ref path, ref distance);
        return GymRaceTrackBuilder.Curvature(path, path.IndexAtDistance(distance));
    }

    /// <summary>Returns the desired lateral offset away from nearby traffic on the same deck.</summary>
    private float AvoidOffset(Vector3 position, Vector3 right)
    {
        float offset = 0f;
        for (int i = 0; i < GymRaceKart.All.Count; i++)
        {
            GymRaceKart other = GymRaceKart.All[i];
            if (other == kart || other.Body == null)
            {
                continue;
            }
            Vector3 delta = other.Body.position - position;
            float ahead = Vector3.Dot(delta, kart.Heading);
            float side = Vector3.Dot(delta, right);
            if (ahead < 0f || ahead > 12f || Mathf.Abs(side) > 3.2f || Mathf.Abs(delta.y) > 2.5f)
            {
                continue;
            }
            // Aggressive drivers lean into the other kart instead.
            float push = (3.2f - Mathf.Abs(side)) * (side >= 0f ? -1f : 1f);
            offset += push * (1f - Aggression * 1.6f) * 0.8f;
        }
        return offset;
    }

    public static float MaxCurvature(GymRaceTrackPath path, float from, float span)
    {
        float max = 0f;
        int start = path.IndexAtDistance(from);
        int steps = Mathf.Max(1, Mathf.CeilToInt(span));
        for (int k = 0; k < steps; k += 2)
        {
            int index = path.Closed ? path.Wrap(start + k) : Mathf.Min(start + k, path.Count - 1);
            max = Mathf.Max(max, GymRaceTrackBuilder.Curvature(path, index));
        }
        return max;
    }
}

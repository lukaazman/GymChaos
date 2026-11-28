using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Arcade kart: a frictionless physics sphere that the controller drives at
/// velocity level, with a separately steered heading. The vehicle visual
/// follows the sphere, aligned to the road normal, and swings out while
/// drifting. Race contacts use the fitted body profile.
/// </summary>
[RequireComponent(typeof(Rigidbody), typeof(SphereCollider))]
public sealed class GymRaceKart : MonoBehaviour
{
    [Serializable]
    public struct Stats
    {
        public float TopSpeed;
        public float Acceleration;
        public float Handling;
        public float Grip;
        public float Mass;
        public float Radius;
        /// <summary>How far the body swings out while drifting (degrees).</summary>
        public float DriftAngle;

        public static Stats Default => new Stats
        {
            TopSpeed = 27f,
            Acceleration = 9.5f,
            Handling = 96f,
            Grip = 28f,
            Mass = 900f,
            Radius = 1f,
            DriftAngle = 26f
        };
    }

    public const float BoostMultiplier = 1.45f;
    public const float BoostDuration = 3f;
    public const float BoostFillSeconds = 12f;
    public const float MiniTurboMultiplier = 1.22f;
    public const float SlipstreamMultiplier = 1.06f;
    public static readonly float[] DriftTierSeconds = { 0.9f, 1.9f, 3f };
    private static readonly float[] MiniTurboSeconds = { 0.55f, 0.95f, 1.35f };
    private const float ReverseSpeed = 8f;
    private const float BrakeDeceleration = 30f;
    private const float CoastDeceleration = 5f;
    private const float DriftMinSpeed = 9f;
    private const float DriftGrip = 5.2f;
    private const float HopSpeed = 3.2f;
    private const float StickForce = 22f;
    private const float WallSpeedKeep = 0.72f;
    private const float SpinDeceleration = 26f;
    // Body depenetration given as velocity on the step it is found. It is
    // taken back on the next step: a push kept as speed launched rammed karts
    // (Goku went from 43 to 109 m/s and flew off the road).
    private Vector3 pushVelocity;
    // Velocity this kart gave itself last step. Where the main and shortcut road
    // colliders overlap (fork, merge) PhysX finds ghost contacts on the mesh
    // edges and threw karts up at 5-9 m/s on flat road. A road contact may stop
    // the kart and bounce it back a little; the lift it adds beyond that is the
    // ghost and is dropped. A crest still throws the kart: its own speed points
    // up the slope it just left.
    private Vector3 writtenVelocity;
    private const float RoadBounce = 0.18f;
    private const float GhostLiftMargin = 0.5f;
    private const float MaxCornerCut = 0.14f;
    // Sphere actually on the road, not just within the probe's reach: only then
    // does the stick force hold it; above the road gravity alone brings it down.
    private bool touching;
    private float pushStep = -1f;

    public static readonly List<GymRaceKart> All = new List<GymRaceKart>();

    public Stats KartStats = Stats.Default;
    public GymRaceDriveInput Input;
    /// <summary>False during the countdown: the kart holds still.</summary>
    public bool ControlsEnabled = true;
    /// <summary>False before GO and after the finish: the boost meter does not fill.</summary>
    public bool MeterFilling = true;
    /// <summary>Director-set catch-up factor on top speed (rubber band).</summary>
    public float SpeedScale = 1f;
    /// <summary>Chaos: how much faster the boost meter refills (3 = three times).</summary>
    public float BoostFillScale = 1f;
    /// <summary>Chaos: share of the speed a crash takes off us (1 = normal, 1/3 = softer).</summary>
    public float ImpactSelfScale = 1f;
    /// <summary>Chaos: share of the closing speed a ram hands to the rival (0 = a fair bump).</summary>
    public float BumpKnockback = 0f;
    /// <summary>Chaos: share of its speed the kart that gets rammed keeps. The
    /// kart doing the hitting keeps all of its own; a hit on the rear bumper
    /// costs the other kart nothing either.</summary>
    public float RammedSpeedKeep = 1f;

    /// <summary>Seconds this kart needs to refill an empty boost meter.</summary>
    public float BoostFillSecondsCurrent => BoostFillSeconds / Mathf.Max(0.01f, BoostFillScale);
    /// <summary>Share of the speed kept after a crash into the scenery.</summary>
    public float WallSpeedKeepAfterImpact => Mathf.Lerp(1f, WallSpeedKeep, Mathf.Clamp01(ImpactSelfScale));
    /// <summary>Speed a ram hands to the rival it hits at <paramref name="closingSpeed"/>.</summary>
    public float KnockbackFrom(float closingSpeed) => Mathf.Max(0f, -closingSpeed) * BumpKnockback;
    /// <summary>How much of a bump comes back at the kart doing the hitting.
    /// Chaos throws only the rival, so it is 0 there and 1 (a fair shared
    /// push) in the normal race.</summary>
    public float RamSelfPushScale => BumpKnockback > 0f ? 0f : 1f;
    public Transform Visual;

    public event Action<Vector3, float, GymRaceKart> Bumped;
    public event Action<int> MiniTurboStarted;
    public event Action BoostStarted;
    public event Action DriftStarted;

    private Rigidbody body;
    private SphereCollider sphere;
    private GymRaceTrack track;
    private Transform wallProfile;
    /// <summary>Half width/length of the body box the solver separates, for gates.</summary>
    public Vector2 FootprintForVerification => footprintHalf;
    public Vector2 FootprintCenterForVerification => footprintCenter;
    private Vector3 heading = Vector3.forward;
    private Vector3 previousHeading = Vector3.forward;
    private Vector3 visualUp = Vector3.up;
    private float driftVisual;
    private float steerVisual;
    private bool boostRequested;
    private float slipstreamTimer;

    public Rigidbody Body => body;
    public float Radius => KartStats.Radius;
    public bool Grounded { get; private set; }
    public Vector3 GroundNormal { get; private set; } = Vector3.up;
    public Vector3 Heading => heading;
    public float ForwardSpeed { get; private set; }
    public float Speed => RemoteDriven ? Mathf.Abs(remoteSpeed) : body != null ? body.linearVelocity.magnitude : 0f;
    public bool IsDrifting { get; private set; }
    public int DriftDirection { get; private set; }
    public float DriftCharge { get; private set; }
    public int DriftTier { get; private set; }
    public float MiniTurboTime { get; private set; }
    public float BoostMeter { get; private set; }
    public float BoostTime { get; private set; }
    public bool IsBoosting => BoostTime > 0f;
    /// <summary>Seconds left of a spin-out (an item hit): no steering, no drive.</summary>
    public float SpinTime { get; private set; }
    private float spinSeconds;
    public bool InSlipstream => slipstreamTimer > 0.8f;
    public float CurrentMaxSpeed { get; private set; }
    public float AirTime { get; private set; }
    /// <summary>Visual yaw offset from the travel heading (degrees), signed by drift direction.</summary>
    public float VisualDriftAngle => driftVisual;
    public int WallHits { get; private set; }
    public int KartHits { get; private set; }
    // Rate limit the effects while a pair remains in contact.
    private float kartContactUntil;
    // Body box in the visual's frame (centre x/z, half width, half length):
    // drifting swings it out past the sphere, so karts also keep these apart.
    private Vector2 footprintCenter;
    private Vector2 footprintHalf;
    private float footprintCenterY;
    private float footprintHalfHeight;
    private float footprintCorner;
    private float footprintReach;
    private Vector3 bodyFacing = Vector3.forward;
    public Vector2 FootprintHalfExtents => footprintHalf;

    public static GymRaceKart Create(string name, Vector3 position, Vector3 forward, Stats stats, Transform visual)
    {
        GameObject root = new GameObject(name);
        root.transform.position = position + Vector3.up * stats.Radius;
        Rigidbody rb = root.AddComponent<Rigidbody>();
        SphereCollider collider = root.AddComponent<SphereCollider>();
        GymRaceKart kart = root.AddComponent<GymRaceKart>();
        kart.KartStats = stats;
        kart.Configure(rb, collider);
        kart.heading = new Vector3(forward.x, 0f, forward.z).normalized;
        kart.previousHeading = kart.heading;
        if (visual != null)
        {
            kart.AttachVisual(visual);
        }
        for (int i = 0; i < All.Count; i++)
        {
            GymRaceKart other = All[i];
            if (other != kart && other.sphere != null)
            {
                Physics.IgnoreCollision(collider, other.sphere);
            }
        }
        return kart;
    }

    private void Configure(Rigidbody rb, SphereCollider collider)
    {
        body = rb;
        sphere = collider;
        body.mass = KartStats.Mass;
        body.linearDamping = 0f;
        body.angularDamping = 0f;
        body.useGravity = true;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        // A drifting wall profile can touch on more than one face at once.
        body.solverIterations = 12;
        body.solverVelocityIterations = 4;
        body.constraints = RigidbodyConstraints.FreezeRotation;
        sphere.radius = KartStats.Radius;
        SetFootprint(KartStats.Radius, KartStats.Radius, KartStats.Radius, KartStats.Radius);
        if (sphere.sharedMaterial == null) sphere.sharedMaterial = new PhysicsMaterial("Race Kart")
        {
            dynamicFriction = 0f,
            staticFriction = 0f,
            frictionCombine = PhysicsMaterialCombine.Minimum,
            bounciness = 0.18f,
            bounceCombine = PhysicsMaterialCombine.Maximum
        };
    }

    public void AttachVisual(Transform visual)
    {
        Visual = visual;
        visual.SetParent(transform, true);
        UpdateVisual(1f);
        MeasureFootprint();
    }

    /// <summary>Sets the body profile for a racer whose anchor has no vehicle mesh.</summary>
    public void SetFootprint(float halfWidth, float halfLength, float centerY, float halfHeight)
    {
        footprintCenter = Vector2.zero;
        footprintHalf = new Vector2(halfWidth, halfLength);
        footprintCenterY = centerY;
        footprintHalfHeight = halfHeight;
        footprintCorner = Mathf.Min(MaxCornerCut, Mathf.Min(halfWidth, halfLength) * 0.12f);
        footprintReach = footprintHalf.magnitude;
    }

    private void MeasureFootprint()
    {
        Bounds local = new Bounds();
        bool any = false;
        // Mesh boxes carried through each part's own transform, not world AABBs:
        // a spinning wheel's world AABB is twice the wheel, and measuring it here
        // made the contact box grow and shrink with the animation. It also read
        // smaller than the live car, so the solver separated a box that was not
        // the body that gets drawn.
        Renderer[] renderers = Visual.GetComponentsInChildren<Renderer>();
        foreach (Renderer renderer in renderers)
        {
            if (!HasVehicleGeometry(renderer)) continue;
            Bounds mesh = renderer.localBounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = mesh.center + Vector3.Scale(mesh.extents,
                    new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                corner = Visual.InverseTransformPoint(renderer.transform.TransformPoint(corner));
                if (!any) local = new Bounds(corner, Vector3.zero);
                else local.Encapsulate(corner);
                any = true;
            }
        }
        // The solver works in world metres: the vehicle model is scaled to its real
        // size, so its local box has to be carried through that scale.
        Vector3 scale = Visual.lossyScale;
        if (!any) return;
        footprintHalf = new Vector2(local.extents.x * Mathf.Abs(scale.x), local.extents.z * Mathf.Abs(scale.z));
        footprintCenter = new Vector2(local.center.x * scale.x, local.center.z * scale.z);
        footprintCenterY = local.center.y * scale.y;
        footprintHalfHeight = local.extents.y * Mathf.Abs(scale.y);
        footprintCorner = MeasureCornerCut(renderers, scale);
        footprintReach = footprintHalf.magnitude + footprintCenter.magnitude;
    }

    /// <summary>True for visible vehicle geometry used to fit the profile.</summary>
    private static bool HasVehicleGeometry(Renderer renderer) =>
        renderer.enabled && (renderer is MeshRenderer || renderer is SkinnedMeshRenderer) &&
        renderer.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;

    /// <summary>Measures how much of the bounding rectangle can be clipped without removing any body vertices.</summary>
    private float MeasureCornerCut(Renderer[] renderers, Vector3 scale)
    {
        float cut = Mathf.Min(MaxCornerCut, Mathf.Min(footprintHalf.x, footprintHalf.y) * 0.12f);
        List<Vector3> vertices = new List<Vector3>(256);
        Matrix4x4 toHolder = Visual.worldToLocalMatrix;
        foreach (Renderer renderer in renderers)
        {
            if (!HasVehicleGeometry(renderer)) continue;
            Mesh mesh = renderer is SkinnedMeshRenderer skinned ? skinned.sharedMesh :
                renderer.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
            if (mesh == null || !mesh.isReadable) return 0f;
            mesh.GetVertices(vertices);
            Matrix4x4 toLocal = toHolder * renderer.localToWorldMatrix;
            foreach (Vector3 vertex in vertices)
            {
                Vector3 local = toLocal.MultiplyPoint3x4(vertex);
                float x = footprintHalf.x - Mathf.Abs(local.x * scale.x - footprintCenter.x);
                float z = footprintHalf.y - Mathf.Abs(local.z * scale.z - footprintCenter.y);
                cut = Mathf.Min(cut, x + z);
                if (cut <= 0.001f) return 0f;
            }
        }
        return cut;
    }

    /// <summary>Separates the road-support sphere from the body that meets the track walls.</summary>
    public void AttachTrack(GymRaceTrack raceTrack)
    {
        track = raceTrack;
        foreach (MeshCollider wall in raceTrack.WallColliders)
        {
            Physics.IgnoreCollision(sphere, wall);
        }
        if (RemoteDriven) return;

        wallProfile = new GameObject("Race Wall Contact").transform;
        wallProfile.SetParent(transform, false);
        // Two crossed boxes retain bumper and flank reach, leaving the rounded corners free.
        AddWallBox(footprintHalf.x, footprintHalf.y - footprintCorner);
        if (footprintCorner > 0f) AddWallBox(footprintHalf.x - footprintCorner, footprintHalf.y);
        UpdateWallProfile(heading, 0f);
    }

    /// <summary>Adds a wall-only box using a shape supported by sweep-based CCD.</summary>
    private void AddWallBox(float halfWidth, float halfLength)
    {
        BoxCollider box = wallProfile.gameObject.AddComponent<BoxCollider>();
        box.size = 2f * new Vector3(halfWidth, footprintHalfHeight, halfLength);
        box.excludeLayers = ~(1 << GymRaceTrackBuilder.RaceTrackLayer);
        box.layerOverridePriority = 1;
        box.sharedMaterial = sphere.sharedMaterial;
        foreach (MeshCollider road in track.RoadColliders)
        {
            Physics.IgnoreCollision(box, road);
        }
    }

    /// <summary>Aligns the wall profile with the banked road and the predicted drift angle.</summary>
    private void UpdateWallProfile(Vector3 facing, float dt)
    {
        if (wallProfile == null) return;
        Quaternion rotation = ContactRotation(facing, dt);
        Vector3 offset = new Vector3(footprintCenter.x, footprintCenterY, footprintCenter.y);
        wallProfile.SetLocalPositionAndRotation(rotation * offset - GroundNormal * KartStats.Radius, rotation);
    }

    /// <summary>Uses the same bank and steering lean as the drawn vehicle.</summary>
    private Quaternion ContactRotation(Vector3 facing, float dt)
    {
        float steer = Mathf.Lerp(steerVisual, Mathf.Clamp(Input.Steer, -1f, 1f), 1f - Mathf.Exp(-dt * 8f));
        return Quaternion.LookRotation(Vector3.ProjectOnPlane(facing, GroundNormal), GroundNormal) *
            Quaternion.Euler(0f, 0f, BodyRoll(steer));
    }

    /// <summary>Returns the body lean shared by contact and rendering.</summary>
    private float BodyRoll(float steer)
    {
        return -steer * 3f - (IsDrifting ? DriftDirection * 5f : 0f);
    }

    /// <summary>Ignore collisions between this sphere and every collider of the given roots (drivers, cabins).</summary>
    public void IgnoreColliders(Transform root)
    {
        if (root == null || sphere == null)
        {
            return;
        }
        foreach (Collider other in root.GetComponentsInChildren<Collider>(true))
        {
            if (other == sphere || (other is SphereCollider && other.GetComponent<GymRaceKart>() != null))
            {
                continue;
            }
            Physics.IgnoreCollision(sphere, other, true);
        }
    }

    private void Awake()
    {
        if (body == null)
        {
            Configure(GetComponent<Rigidbody>(), GetComponent<SphereCollider>());
        }
    }

    private void OnEnable()
    {
        if (!All.Contains(this))
        {
            All.Add(this);
        }
    }

    private void OnDisable()
    {
        All.Remove(this);
    }

    private void OnDestroy()
    {
        if (sphere != null && sphere.sharedMaterial != null)
        {
            Destroy(sphere.sharedMaterial);
        }
    }

    private void Update()
    {
        if (Input.BoostPressed)
        {
            boostRequested = true;
        }
        float blend = Time.fixedDeltaTime > 0f
            ? Mathf.Clamp01((Time.time - Time.fixedTime) / Time.fixedDeltaTime)
            : 1f;
        UpdateVisual(blend);
    }


    // Another machine drives this kart (co-op race): a kinematic body that follows the last reported state.
    private const float RemoteMaxExtrapolation = 0.25f;
    private const float RemoteSnapDistance = 20f;
    private Vector3 remotePosition;
    private Vector3 remoteHeading = Vector3.forward;
    private float remoteSpeed;
    private float remoteStamp;
    public bool RemoteDriven { get; private set; }

    public void SetRemoteDriven()
    {
        RemoteDriven = true;
        pushVelocity = Vector3.zero;
        body.isKinematic = true;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        remotePosition = body.position;
        remoteHeading = heading;
        remoteStamp = Time.time;
    }

    /// <summary>Latest reported sphere centre, travel direction and forward speed of a remotely driven kart.</summary>
    public void SetRemoteState(Vector3 position, Vector3 forward, float speed)
    {
        Vector3 flat = new Vector3(forward.x, 0f, forward.z);
        if (flat.sqrMagnitude > 1e-4f) remoteHeading = flat.normalized;
        remoteSpeed = speed;
        remotePosition = position;
        remoteStamp = Time.time;
        if ((body.position - position).sqrMagnitude > RemoteSnapDistance * RemoteSnapDistance)
        {
            body.position = position;
            transform.position = position;
        }
    }

    private void StepRemote(float dt)
    {
        previousHeading = heading;
        ProbeGround();
        float age = Mathf.Min(Time.time - remoteStamp, RemoteMaxExtrapolation);
        Vector3 target = remotePosition + remoteHeading * (remoteSpeed * age);
        body.MovePosition(Vector3.Lerp(body.position, target, 0.4f));
        heading = Vector3.Slerp(heading, remoteHeading, 0.4f);
        if (heading.sqrMagnitude < 1e-4f) heading = remoteHeading;
        ForwardSpeed = remoteSpeed;
    }

    private void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;
        if (RemoteDriven)
        {
            StepRemote(dt);
            return;
        }
        previousHeading = heading;
        ProbeGround();
        Vector3 n = GroundNormal;
        Vector3 forward = Vector3.ProjectOnPlane(heading, n).normalized;
        if (forward.sqrMagnitude < 1e-4f)
        {
            forward = heading;
        }
        Vector3 right = Vector3.Cross(n, forward).normalized;

        TakeBackPush();
        Vector3 velocity = body.linearVelocity;
        float vF = Vector3.Dot(velocity, forward);
        float vR = Vector3.Dot(velocity, right);
        float vN = Vector3.Dot(velocity, n);
        float expectedN = Vector3.Dot(writtenVelocity, n);
        float allowedLift = expectedN >= 0f ? expectedN : -RoadBounce * expectedN;
        if (Grounded && vN > allowedLift + GhostLiftMargin)
        {
            velocity -= n * (vN - allowedLift);
            vN = allowedLift;
        }

        if (!ControlsEnabled)
        {
            // Countdown: hold position on the grid.
            body.linearVelocity = Grounded ? n * Mathf.Min(vN, 0f) : velocity;
            EndDrift(false);
            ForwardSpeed = 0f;
            return;
        }

        if (SpinTime > 0f)
        {
            // Spun out: the driver's hands are off until the car comes round.
            SpinTime = Mathf.Max(0f, SpinTime - dt);
            Input = default;
            boostRequested = false;
        }
        bool spinning = SpinTime > 0f;
        UpdateDrift(vF, dt);
        Steer(vF, n, dt);
        Vector3 contactFacing = PredictedFacing(dt);
        UpdateWallProfile(contactFacing, dt);
        forward = Vector3.ProjectOnPlane(heading, n).normalized;
        right = Vector3.Cross(n, forward).normalized;
        // Re-read the velocity on the turned axes: grip, not the steering,
        // decides how fast the travel direction follows the nose.
        vF = Vector3.Dot(velocity, forward);
        vR = Vector3.Dot(velocity, right);

        UpdateBoost(dt);
        UpdateSlipstream(vF, dt);
        float maxSpeed = KartStats.TopSpeed * SpeedScale;
        if (IsBoosting)
        {
            maxSpeed *= BoostMultiplier;
        }
        else if (MiniTurboTime > 0f)
        {
            maxSpeed *= MiniTurboMultiplier;
        }
        if (InSlipstream)
        {
            maxSpeed *= SlipstreamMultiplier;
        }
        CurrentMaxSpeed = maxSpeed;

        if (Grounded)
        {
            AirTime = 0f;
            float throttle = Mathf.Clamp01(Input.Throttle);
            float brake = Mathf.Clamp01(Input.Brake);
            if (IsBoosting || MiniTurboTime > 0f)
            {
                throttle = 1f;
            }
            if (brake > 0.1f && !IsBoosting)
            {
                vF = vF > 0.5f
                    ? Mathf.MoveTowards(vF, 0f, BrakeDeceleration * brake * dt)
                    : Mathf.MoveTowards(vF, -ReverseSpeed * brake, 10f * dt);
            }
            else if (throttle > 0.05f)
            {
                float target = maxSpeed * throttle;
                float rate = vF < target
                    ? KartStats.Acceleration * Mathf.Lerp(1.45f, 0.5f, Mathf.Clamp01(vF / KartStats.TopSpeed)) *
                      (IsBoosting || MiniTurboTime > 0f ? 2.2f : 1f)
                    : 7f;
                vF = Mathf.MoveTowards(vF, target, rate * dt);
            }
            else
            {
                vF = Mathf.MoveTowards(vF, 0f, (spinning ? SpinDeceleration : CoastDeceleration) * dt);
            }

            // Exponential side grip: steady slip angle is atan(yaw rate / grip).
            vR *= Mathf.Exp(-(IsDrifting ? DriftGrip : KartStats.Grip) * dt);
            velocity = forward * vF + right * vR + n * vN;
            body.AddForce(touching ? -n * StickForce : Physics.gravity * 0.6f, ForceMode.Acceleration);
        }
        else
        {
            AirTime += dt;
            body.AddForce(Physics.gravity * 0.6f, ForceMode.Acceleration);
        }
        velocity = SeparateBodies(velocity, contactFacing, dt);
        body.linearVelocity = velocity;
        writtenVelocity = velocity;
        ForwardSpeed = vF;
        boostRequested = false;
    }

    private void ProbeGround()
    {
        Vector3 down = -GroundNormal;
        float reach = KartStats.Radius + 0.45f;
        if (FindRoad(new Ray(body.position, down), reach, out RaycastHit hit))
        {
            Grounded = true;
            touching = hit.distance <= KartStats.Radius + 0.06f;
            GroundNormal = Vector3.Slerp(GroundNormal, hit.normal, 0.35f).normalized;
            return;
        }
        // Keep the last normal briefly; fall back to world up in the air.
        Grounded = false;
        touching = false;
        GroundNormal = Vector3.Slerp(GroundNormal, Vector3.up, 0.06f).normalized;
    }

    /// <summary>Probes the road decks without treating a nearby barrier face as ground.</summary>
    private bool FindRoad(Ray ray, float reach, out RaycastHit hit)
    {
        if (track == null)
        {
            int mask = 1 << GymRaceTrackBuilder.RaceTrackLayer;
            return Physics.Raycast(ray, out hit, reach, mask, QueryTriggerInteraction.Ignore) && hit.normal.y > 0.55f;
        }
        hit = default;
        foreach (MeshCollider road in track.RoadColliders)
        {
            if (road.Raycast(ray, out RaycastHit candidate, reach) && candidate.normal.y > 0.55f)
            {
                hit = candidate;
                reach = candidate.distance;
            }
        }
        return hit.collider != null;
    }

    private void UpdateDrift(float vF, float dt)
    {
        float steer = Mathf.Clamp(Input.Steer, -1f, 1f);
        if (!IsDrifting)
        {
            if (Input.DriftHeld && Grounded && vF > DriftMinSpeed && Mathf.Abs(steer) > 0.25f)
            {
                IsDrifting = true;
                DriftDirection = steer > 0f ? 1 : -1;
                DriftCharge = 0f;
                DriftTier = 0;
                body.linearVelocity += GroundNormal * HopSpeed;
                DriftStarted?.Invoke();
            }
            return;
        }

        if (!Input.DriftHeld || vF < DriftMinSpeed * 0.65f)
        {
            EndDrift(true);
            return;
        }
        bool into = steer * DriftDirection > 0.1f;
        DriftCharge += dt * (into ? 1.25f : 0.7f);
        int tier = 0;
        for (int i = 0; i < DriftTierSeconds.Length; i++)
        {
            if (DriftCharge >= DriftTierSeconds[i])
            {
                tier = i + 1;
            }
        }
        DriftTier = tier;
        BoostMeter = Mathf.Min(1f, BoostMeter + dt * 0.05f * BoostFillScale);
    }

    private void EndDrift(bool reward)
    {
        if (!IsDrifting)
        {
            return;
        }
        int tier = DriftTier;
        IsDrifting = false;
        DriftDirection = 0;
        DriftCharge = 0f;
        DriftTier = 0;
        if (reward && tier > 0)
        {
            MiniTurboTime = Mathf.Max(MiniTurboTime, MiniTurboSeconds[tier - 1]);
            BoostMeter = Mathf.Min(1f, BoostMeter + 0.05f * tier);
            MiniTurboStarted?.Invoke(tier);
        }
    }

    private void Steer(float vF, Vector3 n, float dt)
    {
        float steer = Mathf.Clamp(Input.Steer, -1f, 1f);
        float speedFactor = Mathf.Clamp01(Mathf.Abs(vF) / 6f);
        float highSpeedTrim = 1f - 0.22f * Mathf.Clamp01(Mathf.Abs(vF) / KartStats.TopSpeed);
        float rate;
        if (IsDrifting)
        {
            // Steering into the drift tightens it, counter-steer widens it.
            float shape = Mathf.Lerp(0.5f, 1.15f, Mathf.Clamp01(steer * DriftDirection * 0.5f + 0.5f));
            rate = DriftDirection * KartStats.Handling * shape;
        }
        else
        {
            rate = steer * KartStats.Handling * speedFactor * highSpeedTrim * (vF < -0.5f ? -1f : 1f);
        }
        if (!Grounded)
        {
            rate *= 0.35f;
        }
        // The heading stays flat; the road normal tilts it at use.
        Vector3 turned = Vector3.ProjectOnPlane(Quaternion.AngleAxis(rate * dt, n) * heading, Vector3.up);
        if (turned.sqrMagnitude > 1e-4f)
        {
            heading = turned.normalized;
        }
    }

    private void UpdateBoost(float dt)
    {
        if (MeterFilling && !IsBoosting)
        {
            BoostMeter = Mathf.Min(1f, BoostMeter + dt / BoostFillSecondsCurrent);
        }
        if (boostRequested && BoostMeter >= 1f && !IsBoosting)
        {
            BoostTime = BoostDuration;
            BoostMeter = 0f;
            BoostStarted?.Invoke();
        }
        BoostTime = Mathf.Max(0f, BoostTime - dt);
        MiniTurboTime = Mathf.Max(0f, MiniTurboTime - dt);
    }

    private void UpdateSlipstream(float vF, float dt)
    {
        bool drafting = false;
        if (vF > 12f)
        {
            Vector3 position = body.position;
            for (int i = 0; i < All.Count; i++)
            {
                GymRaceKart other = All[i];
                if (other == this || other.body == null)
                {
                    continue;
                }
                Vector3 offset = other.body.position - position;
                float distance = offset.magnitude;
                if (distance < 2.5f || distance > 14f)
                {
                    continue;
                }
                if (Vector3.Dot(offset / distance, heading) > 0.95f)
                {
                    drafting = true;
                    break;
                }
            }
        }
        slipstreamTimer = drafting ? slipstreamTimer + dt : 0f;
        if (InSlipstream && MeterFilling)
        {
            BoostMeter = Mathf.Min(1f, BoostMeter + dt * 0.08f * BoostFillScale);
        }
    }

    /// <summary>Rocket start / pad style burst.</summary>
    public void StartMiniTurbo(float seconds)
    {
        MiniTurboTime = Mathf.Max(MiniTurboTime, seconds);
    }

    /// <summary>Item boost: the full boost for a while, whatever the meter says.</summary>
    public void StartBoost(float seconds)
    {
        BoostTime = Mathf.Max(BoostTime, seconds);
        BoostStarted?.Invoke();
    }

    /// <summary>An item hit: the kart spins on the spot and loses its speed.</summary>
    public void SpinOut(float seconds)
    {
        if (SpinTime > 0f || RemoteDriven)
        {
            return;
        }
        EndDrift(false);
        BoostTime = 0f;
        MiniTurboTime = 0f;
        SpinTime = spinSeconds = seconds;
    }

    public void SetBoostMeter(float value)
    {
        BoostMeter = Mathf.Clamp01(value);
    }

    public void Respawn(Vector3 roadPoint, Vector3 forward, Vector3 up)
    {
        EndDrift(false);
        BoostTime = 0f;
        MiniTurboTime = 0f;
        SpinTime = 0f;
        Input = default;
        boostRequested = false;
        driftVisual = 0f;
        steerVisual = 0f;
        pushVelocity = Vector3.zero;
        writtenVelocity = Vector3.zero;
        heading = Vector3.ProjectOnPlane(forward, Vector3.up).normalized;
        previousHeading = heading;
        GroundNormal = up;
        visualUp = up;
        body.position = roadPoint + up * (KartStats.Radius + 0.05f);
        transform.position = body.position;
        if (RemoteDriven)
        {
            remotePosition = body.position;
            remoteHeading = heading;
            remoteSpeed = 0f;
            remoteStamp = Time.time;
        }
        else
        {
            body.linearVelocity = Vector3.zero;
        }
        UpdateVisual(1f);
        UpdateWallProfile(heading, 0f);
    }

    /// <summary>Checks the full body at a respawn point against the other racers.</summary>
    internal bool CanRespawnAt(Vector3 roadPoint, Vector3 forward, Vector3 up)
    {
        Vector3 position = roadPoint + up * (Radius + 0.05f);
        Vector3 headingOnRoad = Vector3.ProjectOnPlane(new Vector3(forward.x, 0f, forward.z), up);
        ContactPose spot = new ContactPose(this, position, up, Quaternion.LookRotation(headingOnRoad, up));
        float dt = Time.fixedDeltaTime;
        for (int i = 0; i < All.Count; i++)
        {
            GymRaceKart other = All[i];
            if (other == this || other.body == null) continue;
            Vector3 facing = other.RemoteDriven ? other.bodyFacing : other.PredictedFacing(dt);
            ContactPose rival = new ContactPose(other, facing, dt);
            Vector3 travel = other.RemoteDriven ? other.remoteHeading * other.remoteSpeed : other.body.linearVelocity;
            if (ContactDepth(in spot, in rival, Vector3.zero, out _, out _) > 0f ||
                ContactDepth(in spot, in rival, -travel * dt, out _, out _) > 0f) return false;
        }
        return true;
    }

    private void OnCollisionEnter(Collision collision)
    {
        Vector3 point = collision.contactCount > 0 ? collision.GetContact(0).point : transform.position;
        Vector3 normal = collision.contactCount > 0 ? collision.GetContact(0).normal : Vector3.up;
        if (collision.gameObject.layer == GymRaceTrackBuilder.RaceTrackLayer && Vector3.Dot(normal, GroundNormal) < 0.5f)
        {
            WallHits++;
            body.linearVelocity *= WallSpeedKeepAfterImpact;
            Bumped?.Invoke(point, collision.relativeVelocity.magnitude, null);
        }
    }

    /// <summary>Resolves contacts whose fitted profiles meet during this physics step.</summary>
    private Vector3 SeparateBodies(Vector3 velocity, Vector3 facing, float dt)
    {
        ContactPose own = new ContactPose(this, facing, dt);
        for (int i = 0; i < All.Count; i++)
        {
            GymRaceKart other = All[i];
            if (other == this || other.body == null)
            {
                continue;
            }
            other.TakeBackPush();
            Vector3 otherVelocity = other.RemoteDriven ? other.remoteHeading * other.remoteSpeed : other.body.linearVelocity;
            Vector3 movement = (velocity - otherVelocity) * dt;
            Vector3 offset = own.Center - other.body.position;
            float reach = footprintReach + other.footprintReach + Mathf.Abs(movement.x) + Mathf.Abs(movement.z);
            if (offset.x * offset.x + offset.z * offset.z > reach * reach) continue;
            ContactPose rival = new ContactPose(other, other.RemoteDriven ? other.bodyFacing : other.PredictedFacing(dt), dt);
            float depth = ContactDepth(in own, in rival, movement, out Vector3 normal, out float time);
            if (depth <= 0f)
            {
                continue;
            }
            float share = other.RemoteDriven ? 1f : 0.5f;
            float closing = Vector3.Dot(velocity - otherVelocity, normal);
            // Chaos: only the kart that is closing faster does the hitting;
            // it drops the other one back and takes nothing itself.
            float knockback = KnockbackFrom(closing);
            bool ramming = knockback > 0.01f && other.body != null && !other.RemoteDriven &&
                Vector3.Dot(velocity, -normal) > Vector3.Dot(otherVelocity, normal);
            Vector3 point = (own.Center + rival.Center + (velocity + otherVelocity) * (time * dt)) * 0.5f;
            // A chaos rammer takes no push at all, so the body that was hit
            // carries the depenetration; without it the rammer drove into the
            // rival's box and the two stayed overlapped by more than a metre.
            if (ramming)
            {
                other.TakeBackPush();
                Vector3 depenetration = -normal * Mathf.Min(depth / dt, 26f);
                other.pushVelocity += depenetration;
                other.body.linearVelocity += -normal * knockback + depenetration;
                other.body.linearVelocity = Vector3.ClampMagnitude(
                    other.body.linearVelocity, other.KartStats.TopSpeed * 1.6f);
            }
            else
            {
                // Resolve both halves together, before either kart can step past contact.
                float correction = Mathf.Min(depth / dt, 48f) * share;
                float lostSpeed = Mathf.Min(correction, Mathf.Max(0f, -closing) * share * RamSelfPushScale);
                Vector3 change = normal * correction;
                Vector3 temporary = normal * (correction - lostSpeed);
                velocity += change;
                pushVelocity += temporary;
                if (!other.RemoteDriven)
                {
                    other.body.linearVelocity -= change;
                    other.pushVelocity -= temporary;
                }
            }
            if (Time.fixedTime >= kartContactUntil || Time.fixedTime >= other.kartContactUntil)
            {
                // Chaos moves the cost of a hit onto the kart that was hit: the
                // one that rammed keeps its speed, the other loses some, unless
                // the hit landed on its rear bumper (a drafting nudge, which
                // costs neither of them anything).
                // Only a soft contact costs the kart that was hit: a hard ram
                // throws it forward instead. Taking its speed away as well left
                // the two boxes overlapped for the rest of the corner.
                if (ramming && RammedSpeedKeep < 0.999f && -closing < 12f &&
                    Vector3.Dot(normal, other.bodyFacing) > -0.7f)
                {
                    other.body.linearVelocity *= RammedSpeedKeep;
                }
                RegisterKartContact(other, point, Mathf.Abs(closing));
                other.RegisterKartContact(this, point, Mathf.Abs(closing));
            }
        }
        return velocity;
    }

    /// <summary>Projects the fitted profile to the horizontal contact plane and its actual banked height.</summary>
    private readonly struct ContactPose
    {
        public readonly Vector3 Center;
        public readonly Vector3 Forward;
        public readonly Vector3 Right;
        public readonly Vector3 Up;
        public readonly float Height;
        private readonly Vector2 half;
        private readonly float halfHeight;
        private readonly float corner;

        public ContactPose(GymRaceKart kart, Vector3 facing, float dt)
            : this(kart, kart.body.position, kart.GroundNormal, kart.ContactRotation(facing, dt))
        {
        }

        public ContactPose(GymRaceKart kart, Vector3 position, Vector3 roadUp, Quaternion rotation)
        {
            Forward = rotation * Vector3.forward;
            Right = rotation * Vector3.right;
            Up = rotation * Vector3.up;
            half = kart.footprintHalf;
            halfHeight = kart.footprintHalfHeight;
            corner = kart.footprintCorner;
            Center = position - roadUp * kart.Radius +
                Right * kart.footprintCenter.x + Forward * kart.footprintCenter.y + Up * kart.footprintCenterY;
            Height = Mathf.Abs(Right.y) * half.x + Mathf.Abs(Forward.y) * half.y +
                Mathf.Abs(Up.y) * halfHeight - corner * Mathf.Min(Mathf.Abs(Right.y), Mathf.Abs(Forward.y));
        }

        public Vector3 Axis(int index)
        {
            Vector3 edge = index switch
            {
                0 => Forward,
                1 => Right,
                2 => Right + Forward,
                3 => Right - Forward,
                _ => Up
            };
            return new Vector3(edge.z, 0f, -edge.x).normalized;
        }

        public float Extent(Vector3 axis)
        {
            float x = Mathf.Abs(Vector3.Dot(Right, axis));
            float z = Mathf.Abs(Vector3.Dot(Forward, axis));
            return x * half.x + z * half.y - corner * Mathf.Min(x, z) +
                Mathf.Abs(Vector3.Dot(Up, axis)) * halfHeight;
        }
    }

    /// <summary>Sweeps the horizontal separating axes and the vertical interval over one step.</summary>
    private static float ContactDepth(in ContactPose a, in ContactPose b, Vector3 movement, out Vector3 normal, out float time)
    {
        Vector3 delta = a.Center - b.Center;
        normal = Vector3.zero;
        time = 0f;
        float exit = 1f;
        if (!ClipContact(delta.y, a.Height + b.Height, movement.y, ref time, ref exit)) return 0f;

        float depth = float.MaxValue;
        float sweptDepth = 0f;
        Vector3 sweepNormal = Vector3.zero;
        for (int i = 0; i < 10; i++)
        {
            Vector3 axis = i < 5 ? a.Axis(i) : b.Axis(i - 5);
            if (axis == Vector3.zero) continue;
            float extent = a.Extent(axis) + b.Extent(axis);
            float offset = Vector3.Dot(delta, axis);
            float travel = Vector3.Dot(movement, axis);
            float previous = time;
            if (!ClipContact(offset, extent, travel, ref time, ref exit)) return 0f;
            float end = offset + travel;
            if (time > previous)
            {
                float side = Mathf.Sign(offset + travel * time);
                sweepNormal = side * axis;
                sweptDepth = extent - end * side;
            }
            float overlap = extent - Mathf.Abs(end);
            if (overlap >= depth) continue;
            depth = overlap;
            normal = Mathf.Sign(end) * axis;
        }
        if (sweptDepth <= 0f) return depth;
        normal = sweepNormal;
        return sweptDepth;
    }

    /// <summary>Intersects the candidate contact window with the overlap time on one axis.</summary>
    private static bool ClipContact(float offset, float extent, float travel, ref float enter, ref float exit)
    {
        if (Mathf.Abs(travel) < 1e-5f) return Mathf.Abs(offset) < extent;
        float a = (-extent - offset) / travel;
        float b = (extent - offset) / travel;
        enter = Mathf.Max(enter, Mathf.Min(a, b));
        exit = Mathf.Min(exit, Mathf.Max(a, b));
        return enter <= exit;
    }

    /// <summary>Removes last step's depenetration push; this step's pushes stay until the next one.</summary>
    private void TakeBackPush()
    {
        if (pushStep >= Time.fixedTime)
        {
            return;
        }
        float push = pushVelocity.magnitude;
        if (push > 1e-4f && body != null && !body.isKinematic)
        {
            // Only what is left of it: a wall or the contact clamp may already have taken some.
            Vector3 along = pushVelocity / push;
            float left = Mathf.Clamp(Vector3.Dot(body.linearVelocity, along), 0f, push);
            body.linearVelocity -= along * left;
        }
        pushVelocity = Vector3.zero;
        pushStep = Time.fixedTime;
    }

    /// <summary>
    /// Where the drawn body will face after this step: the new heading turned by
    /// the drift angle UpdateVisual eases towards. The last drawn facing lags a
    /// drift's swing-out, and the box ends swept into a neighbour unseen.
    /// </summary>
    private Vector3 PredictedFacing(float dt)
    {
        Vector3 flat = new Vector3(heading.x, 0f, heading.z);
        if (flat.sqrMagnitude < 1e-4f)
        {
            return bodyFacing;
        }
        float target = IsDrifting ? DriftDirection * KartStats.DriftAngle : 0f;
        float angle = driftVisual + (target - driftVisual) * (1f - Mathf.Exp(-dt * 9f));
        return Quaternion.AngleAxis(angle, Vector3.up) * flat.normalized;
    }

    /// <summary>Publishes one bump effect per contact interval.</summary>
    private void RegisterKartContact(GymRaceKart other, Vector3 point, float strength)
    {
        kartContactUntil = Time.fixedTime + Time.fixedDeltaTime * 2.5f;
        KartHits++;
        Bumped?.Invoke(point, strength, other);
    }

    private void UpdateVisual(float blend)
    {
        if (Visual == null)
        {
            return;
        }
        float dt = Mathf.Max(Time.deltaTime, 1e-4f);
        visualUp = Vector3.Slerp(visualUp, GroundNormal, 1f - Mathf.Exp(-dt * 12f)).normalized;
        Vector3 travel = Vector3.Slerp(previousHeading, heading, blend);
        float targetDrift = IsDrifting ? DriftDirection * KartStats.DriftAngle : 0f;
        driftVisual = Mathf.Lerp(driftVisual, targetDrift, 1f - Mathf.Exp(-dt * 9f));
        steerVisual = Mathf.Lerp(steerVisual, Mathf.Clamp(Input.Steer, -1f, 1f), 1f - Mathf.Exp(-dt * 8f));
        Vector3 facing = Quaternion.AngleAxis(driftVisual, visualUp) * Vector3.ProjectOnPlane(travel, visualUp).normalized;
        Vector3 flatFacing = new Vector3(facing.x, 0f, facing.z);
        if (flatFacing.sqrMagnitude > 1e-4f) bodyFacing = flatFacing.normalized;
        // Two full turns over a spin-out. Only the body turns: the contact box keeps facing the travel.
        float spin = SpinTime > 0f ? 720f * (1f - SpinTime / spinSeconds) : 0f;
        Quaternion rotation = Quaternion.LookRotation(facing, visualUp) * Quaternion.Euler(0f, spin, BodyRoll(steerVisual));
        Visual.SetPositionAndRotation(transform.position - visualUp * KartStats.Radius, rotation);
    }
}

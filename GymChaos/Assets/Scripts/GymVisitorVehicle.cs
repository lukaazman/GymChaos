using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Visible, textured, collidable arrival/parking/departure for one visitor.</summary>
public sealed class GymVisitorVehicle : MonoBehaviour
{
    public const float NormalDriveSpeed = 8.5f;
    private const float DriveSpeed = NormalDriveSpeed;
    private const float CloudSpeed = 48f;
    private const string DavieBusAsset =
        "BodyBuilders/vehicles/Davie_Bus_lod.glb";
    // Every vehicle is 1.25x its original size (GymOutdoorBuilder.VehicleScale);
    // distances measured in vehicle lengths scale with it.
    private const float S = GymOutdoorBuilder.VehicleScale;
    private const float DavieBusTargetLength = 10.4f * S;
    private const string ArnoldHummerAsset =
        "BodyBuilders/vehicles/Arnold_Hummer_lod.glb";
    private const float ArnoldHummerTargetLength = 4.0f * S * GymOutdoorBuilder.CarSizeBoost;
    private const float CloudTargetLength = 2.8f * S;
    private const float TurnSpeed = 5f;
    // Kinematic bicycle model for ground vehicles, referenced to the rear
    // axle: it rolls without sideways slip, the body yaws only while it
    // travels, by travel * tan(steer) / wheelbase, so a car never turns
    // tighter than CarMinTurnRadius and never pivots in place.
    internal const float Wheelbase = 3.1f;
    private const float CarMaxSteerDegrees = 42f;
    private static readonly float CarMinTurnRadius =
        Wheelbase / Mathf.Tan(CarMaxSteerDegrees * Mathf.Deg2Rad);
    // Authored manoeuvre arcs are a little wider than the minimum so the
    // follower keeps some steering in reserve.
    private const float CarPathTurnRadius = 3.6f;
    private const float DefaultRearAxle = 1.4f;
    private const float SteerRateDegrees = 160f;
    // Speed in the lot and through any bend of the route.
    private const float CarCornerSpeed = 4.5f;
    private const float ReverseSpeed = 2.2f;
    private const float GearChangePause = 0.35f;
    // Aisle lines of the manoeuvres, measured from the aisle centre toward
    // the car's own bay row. They were chosen with a swept-body check so that
    // a 5.6 x 2.5 m body clears the cars standing in every other bay.
    private const float FarAisleLine = -1f;
    private const float ReverseEntryLine = -1f;
    private const float BackOutLine = -2.5f;
    private const float ForwardExitTurnLine = 2f;
    private const float MaxGroundRouteDeltaTime = 0.05f;
    private const float MaxGroundRouteStep = 0.4f;
    // Ground routes run this far above the asphalt top; the visual body is
    // placed back on the asphalt, with the tyres pressed in very slightly so
    // no gap shows under the wheels.
    private const float RouteHeightAboveFloor = 0.08f;
    public const float TyreContactSink = 0.015f;
    private const float LaneSpawnSpacing = 7.5f * S;
    private const float ForwardSensorMinimumDistance = 2.35f * S;
    private const float ForwardSensorMaximumDistance = 3.35f * S;
    private const float ForwardSensorHalfWidth = 0.92f * S;
    private const float CrossingPredictionSeconds = 0.45f;
    private static readonly List<GymVisitorVehicle> activeGroundTraffic =
        new List<GymVisitorVehicle>();
    private static int nextTrafficOrder;

    private BodybuilderIdentity identity;
    private PlayerMovement player;
    private AudioSource engine;
    private GymEngineAudioFader engineFader;
    private AudioSource horn;
    private AudioClip hornClip;
    private float currentDriveSpeed;
    private float blockedSince = -1f;
    private float nextHornTime;
    private string lastTrafficBlocker = "none";
    private string lastTrafficClearanceSource = "none";
    private float nextRouteStallLogTime;
#if UNITY_EDITOR
    private float nextRouteProgressLogTime;
    private int currentRouteWaypointIndex = -1;
    private Vector3 currentRouteTarget;
    private float currentRouteRemaining;
    private float currentRouteClearance = float.PositiveInfinity;
    private float currentRouteActualTravel;
    private string currentRouteClearanceSource = "none";
#endif
    private int hornPlayCount;
    private float rearAxle = DefaultRearAxle;
    private float steerDegrees;
    private GymVehicleWheelSpinner wheelSpinner;
    // Direction the body is moving in: its nose, or its tail while reversing.
    private Vector3 travelDirection = Vector3.forward;
    private bool drivingReverse;
    private List<Vector3> followedPath;
    private int followedSegment;
    private int trafficOrder;
    private readonly RaycastHit[] roadHits = new RaycastHit[48];
    private readonly Collider[] nearPeople = new Collider[48];
    public bool IsYieldingToPedestrian { get; private set; }

    private Vector3 roadPoint;
    private Vector3 junctionPoint;
    private Vector3 busBayEntryPoint;
    private Vector3 busBayParkingTurnPoint;
    private Vector3 roadTurnPoint;
    private Vector3 aislePoint;
    private Vector3 parkingPoint;
    private Vector3 departureRoadPoint;
    private Vector3 departureRoadTurnPoint;
    private Vector3 departureJunctionPoint;
    private Vector3 busDepartureApproachPoint;
    // Some bays are entered in reverse (nose to the aisle); the rest nose-in.
    private bool parksReversed;
    private Coroutine driveRoutine;
    private Transform riderAnchor;
    private EnemyFighter pendingRider;
    private EnemyFighter mountedRider;
    // Driven cars (not Goku's cloud, not Davie's bus) have a see-through
    // cabin; their visitor sits in it while the car moves.
    private GymVehicleCabin cabin;
    private GymVehicleDriverSeat driverSeat;
    private bool raceVisual;
    private EnemyFighter pendingDriver;
    private bool runtimeVisualReady;
    private bool runtimeVisualLoadFailed;
    // A runtime GLB vehicle owns a coroutine while its visual is loading, but
    // it is not traffic yet. Keep that staging interval out of IsDriving so
    // traffic observers and clearance checks do not treat the initial road
    // point as occupied by two vehicles before the second route is spawned.
    private bool waitingForRuntimeVisual;
    private bool waitingForBusTurnaround;

    public bool IsParked { get; private set; }
    public bool IsDriving => driveRoutine != null && !waitingForRuntimeVisual;
    // Race: a visitor car still on the road finishes its route at once (parks
    // or leaves unseen) instead of driving across the grid.
    private bool RaceSkip => !raceVisual && GymRaceDirector.IsRaceActive;
    public bool IsLeaving => IsDriving && !drivingIntoParking;
    // A passenger stops for an arriving car only once the car is actually in
    // its vicinity and heading its way, like real parking-lot traffic. Farther
    // cars do not freeze every passenger; the car itself still slows for and
    // asks pedestrians in its path to step aside (RequestVehicleYield).
    private const float PassengerArrivalStopDistance = 9f;
    private const float PassengerArrivalStopHalfWidth = 3.6f;

    // Verification only: treat this car as driving into the car park without
    // starting a drive, so the pedestrian rule can be probed deterministically.
    private bool forcedParkingArrivalForVerification;
    internal void ForceParkingArrivalForVerification(bool value)
    {
        forcedParkingArrivalForVerification = value;
        if (value && !activeGroundTraffic.Contains(this))
        {
            activeGroundTraffic.Add(this);
        }
        else if (!value && !IsDriving)
        {
            activeGroundTraffic.Remove(this);
        }
    }

    public static bool HasConflictingParkingArrivalNear(
        GymVisitorVehicle ignoredVehicle, Vector3 pedestrianPosition)
    {
        for (int i = activeGroundTraffic.Count - 1; i >= 0; i--)
        {
            GymVisitorVehicle other = activeGroundTraffic[i];
            if (other == null)
            {
                activeGroundTraffic.RemoveAt(i);
                continue;
            }
            bool forced = other.forcedParkingArrivalForVerification;
            if (other == ignoredVehicle || !(other.IsDriving || forced) ||
                !(other.drivingIntoParking || forced) || other.UsesRoadsideBusRoute ||
                other.IsCloud || other.IsYieldingToPedestrian || other.waitingAtLotMouth)
            {
                continue;
            }
            Transform car = other.transform;
            Vector3 toPedestrian = Vector3.ProjectOnPlane(
                pedestrianPosition - car.position, Vector3.up);
            if (toPedestrian.sqrMagnitude >
                PassengerArrivalStopDistance * PassengerArrivalStopDistance)
            {
                continue;
            }
            // A forced (verification) arrival is not moving: use its nose.
            Vector3 forward = other.IsDriving ? other.travelDirection
                : Vector3.ProjectOnPlane(car.forward, Vector3.up).normalized;
            float ahead = Vector3.Dot(toPedestrian, forward);
            float lateral = Mathf.Abs(Vector3.Dot(
                toPedestrian, Vector3.Cross(Vector3.up, forward)));
            // Behind the car or well off its lane: keep walking.
            if (ahead > -1.5f && lateral < PassengerArrivalStopHalfWidth)
            {
                return true;
            }
        }
        return false;
    }

    public bool HasCompletedDeparture { get; private set; }
    public BodybuilderIdentity Identity => identity;
    public bool IsCloud => identity == BodybuilderIdentity.Goku;
    public bool IsBus => identity == BodybuilderIdentity.Davie;
    public bool IsArnold => identity == BodybuilderIdentity.Arnold;
    // Remake style: every visitor vehicle is a GLB (GymVisualStyle.Vehicles).
    private string remakeAsset;
    internal bool UsesRemakeVisual => remakeAsset != null;
    private bool NeedsRuntimeVisual => IsBus || IsArnold || remakeAsset != null;
    private string BusAsset => remakeAsset ?? DavieBusAsset;
    private bool UsesRoadsideBusRoute =>
        IsBus && GymRoadsideBusStop.IsBuilt;
    public bool HasMountedRider => mountedRider != null;
    public static bool IsGroundTrafficActive => activeGroundTraffic.Count > 0;
    internal static IReadOnlyList<GymVisitorVehicle> ActiveGroundTraffic => activeGroundTraffic;
    // Every vehicle in the scene, parked and flying ones too (road barriers).
    // A net guest disables this component, so the list follows the object.
    private static readonly List<GymVisitorVehicle> all = new List<GymVisitorVehicle>();
    internal static IReadOnlyList<GymVisitorVehicle> All => all;
    internal bool IsArriving => IsDriving && drivingIntoParking;
    // Local box of the body; a race visual (a net guest's stand-in too) has no collider.
    private Bounds measuredBody;
    internal Bounds BodyBox => TryGetComponent(out BoxCollider box)
        ? new Bounds(box.center, box.size)
        : measuredBody;
    public bool HasPhysicalCollider => GetComponent<BoxCollider>() != null &&
        GetComponent<Rigidbody>() != null;
    public bool HasOriginalTexture
    {
        get
        {
            // The remade bodies are flat-coloured: their own loaded model is the look.
            if (remakeAsset != null) return runtimeVisualReady;
            Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Material[] materials = renderers[r].sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    Material material = materials[i];
                    if (material != null &&
                        ((material.HasProperty("_BaseMap") && material.GetTexture("_BaseMap") != null) ||
                         (material.HasProperty("_MainTex") && material.GetTexture("_MainTex") != null)))
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }
    // Keep the boarding point outside the vehicle collider plus visitor capsule.
    // Goku's cloud is shorter than a car but its broad visual/physical footprint
    // made the old 1.45 m point unreachable when neighbouring bays were occupied.
    // Put him clearly on the aisle side so he dismounts onto the ground, walks,
    // and only mounts again after reaching a collision-safe point by the cloud.
    public Vector3 PassengerPoint
    {
        get
        {
            if (IsBus && GymRoadsideBusStop.IsBuilt)
            {
                return GymRoadsideBusStop.DavieBusPassengerPoint;
            }

            Vector3 towardAisle = Vector3.ProjectOnPlane(
                aislePoint - parkingPoint, Vector3.up);
            if (towardAisle.sqrMagnitude < 0.01f)
            {
                towardAisle = -transform.forward;
            }

            // Derive the dismount/boarding side from the authored parking
            // geometry, never from the visual vehicle yaw. Imported vehicle
            // orientations can be diagonal, which used to place a visitor
            // behind the car and force the first steering probe around it.
            return parkingPoint + towardAisle.normalized *
                (IsCloud ? 2.45f : 2.9f);
        }
    }
    public Vector3 AislePassengerPoint => aislePoint;
    public float BoardingReachDistance => IsCloud || IsBus ? 0.8f : 0.65f;

#if UNITY_EDITOR
    public bool IsDrivingIntoParkingForVerification =>
        IsDriving && drivingIntoParking && !UsesRoadsideBusRoute && !IsCloud;
    public Vector3 ParkingPointForVerification => parkingPoint;
    public Vector3 RoadPointForVerification => roadPoint;
    public bool HasDistanceAttenuatedAudioForVerification => engine != null &&
        !engine.playOnAwake && engine.loop && engine.spatialBlend >= 0.99f &&
        engine.rolloffMode == AudioRolloffMode.Logarithmic &&
        engine.maxDistance > engine.minDistance && engine.maxDistance >= 20f;
    public bool HasCorrectDrivingSoundForVerification => engine != null &&
        engine.clip != null && engine.clip.name ==
        (IsCloud ? "Goku day flying loop" : "Car driving loop");
    public string DrivingSoundClipNameForVerification => engine?.clip?.name ?? "missing";
    public bool IsEngineMutedForVerification => engine == null || engine.mute;
    public bool IsHornMutedForVerification => horn == null || horn.mute;
    // Parked: silent, or still fading out after parking.
    public bool IsEngineStoppedForVerification => engine == null || !engine.isPlaying ||
        (engineFader != null && !engineFader.IsDriving);
    public static float SpawnSpacingForVerification => LaneSpawnSpacing;
    public static float SensorMaximumDistanceForVerification => ForwardSensorMaximumDistance;
    public static float SensorHalfWidthForVerification => ForwardSensorHalfWidth;
    public static float CrossingPredictionForVerification => CrossingPredictionSeconds;
    public float CurrentDriveSpeedForVerification => currentDriveSpeed;
    public string LastTrafficBlockerForVerification => lastTrafficBlocker;
    public int CurrentRouteWaypointIndexForVerification => currentRouteWaypointIndex;
    public Vector3 CurrentRouteTargetForVerification => currentRouteTarget;
    public float CurrentRouteRemainingForVerification => currentRouteRemaining;
    public float CurrentRouteClearanceForVerification => currentRouteClearance;
    public float CurrentRouteActualTravelForVerification => currentRouteActualTravel;
    public string CurrentRouteClearanceSourceForVerification => currentRouteClearanceSource;
    public Vector3 ArrivalRoadTurnPointForVerification => roadTurnPoint;
    public Vector3 DepartureRoadTurnPointForVerification => departureRoadTurnPoint;
    public Vector3 AislePointForVerification => aislePoint;
    public Vector3 DepartureJunctionPointForVerification => departureJunctionPoint;
    public Vector3 DepartureRoadPointForVerification => departureRoadPoint;
    public bool RuntimeVisualReadyForVerification => !NeedsRuntimeVisual || runtimeVisualReady;
    /// <summary>The model this vehicle loads: remake GLB, DEFAULT GLB or DEFAULT Resources path.</summary>
    public string VisualAssetForVerification =>
        remakeAsset ?? (IsBus ? DavieBusAsset : IsArnold ? ArnoldHummerAsset : GetResource(identity));
    public Bounds RuntimeVisualBoundsForVerification
    {
        get
        {
            if (!runtimeVisualReady)
            {
                return default;
            }

            Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
            return renderers.Length > 0 ? GymShared.CombinedBounds(renderers) : default;
        }
    }
    public Bounds PhysicalBodyBoundsForVerification
    {
        get
        {
            BoxCollider body = GetComponent<BoxCollider>();
            return body != null ? body.bounds : default;
        }
    }
    public Vector3 ParkedForwardForVerification => ParkedRotation * Vector3.forward;
    public static float MinimumTurnRadiusForVerification => CarMinTurnRadius;
    public string ParkingManeuverForVerification => parksReversed ? "reverse" : "forward";
#endif

    public static GymVisitorVehicle Create(
        BodybuilderIdentity identity, int slot, PlayerMovement player,
        bool initiallyParked)
    {
        string resource = GetResource(identity);
        GameObject root = new GameObject(identity + " Visitor Vehicle");
        GymVisitorVehicle vehicle = root.AddComponent<GymVisitorVehicle>();
        vehicle.identity = identity;
        vehicle.remakeAsset = GymVisualStyle.RemakeVehicleAsset(identity);
        vehicle.player = player;
        vehicle.ConfigureRoute(slot);
        // Davie's bus never starts parked at the stop: it waits hidden at the
        // corner spawn and drives in only for a drop-off or pickup.
        if (vehicle.UsesRoadsideBusRoute) initiallyParked = false;
        root.transform.position = initiallyParked ? vehicle.parkingPoint : vehicle.roadPoint;
        root.transform.rotation = vehicle.ParkedRotation;
        GameObject prefab = vehicle.IsBus || vehicle.remakeAsset != null ? null : Resources.Load<GameObject>(resource);
        if (vehicle.IsBus)
        {
            GymRoadsideBusStop.SetDavieDynamicBusActive(true);
            RuntimeGlbSceneLoader.Request(
                vehicle.BusAsset,
                root.transform,
                root.transform.position,
                root.transform.rotation,
                vehicle.remakeAsset != null ? Vector3.one : Vector3.one * DavieBusTargetLength,
                "Davie Bus Visitor Vehicle",
                root.layer,
                settleOnSupport: true,
                supportY: vehicle.VisualSupportY,
                onLoaded: vehicle.FinalizeRuntimeBus);
        }
        else if (vehicle.remakeAsset != null)
        {
            RuntimeGlbSceneLoader.Request(
                vehicle.remakeAsset,
                root.transform,
                root.transform.position,
                root.transform.rotation,
                Vector3.one,
                identity + " Remake Visitor Vehicle",
                root.layer,
                settleOnSupport: true,
                supportY: vehicle.VisualSupportY,
                onLoaded: vehicle.FinalizeRuntimeRemake);
        }
        else if (vehicle.IsArnold)
        {
            RuntimeGlbSceneLoader.Request(
                ArnoldHummerAsset,
                root.transform,
                root.transform.position,
                root.transform.rotation,
                Vector3.one,
                "Arnold Hummer Visitor Vehicle",
                root.layer,
                settleOnSupport: true,
                supportY: vehicle.VisualSupportY,
                onLoaded: vehicle.FinalizeRuntimeArnold);
        }
        else if (prefab != null)
        {
            GameObject visual = Instantiate(prefab, root.transform);
            visual.name = identity + " Vehicle Model";
            // The cloud model faces backwards: turn it so it flies head first.
            if (vehicle.IsCloud) visual.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * visual.transform.localRotation;
            // Fit the body to the actual bay footprint. The old 4.5m target
            // was wider than the narrowest generated bay and the old route
            // point was not aligned with the painted bay centers.
            vehicle.FitVisual(visual, identity == BodybuilderIdentity.Goku
                ? CloudTargetLength : GymOutdoorBuilder.ParkingVehicleTargetLength);
            vehicle.ApplyOriginalMaterial(visual);
            vehicle.AddPhysicalBody(visual);
            if (vehicle.IsCloud) vehicle.CreateRiderAnchor(visual);
            else vehicle.AttachCabin(visual);
        }
        else
        {
            Debug.LogError($"GYMCHAOS_VEHICLE_MODEL_MISSING identity={identity} path={resource}");
        }
        vehicle.CreateEngineAudio();
        if (!vehicle.IsCloud && (!vehicle.IsBus || vehicle.remakeAsset != null))
        {
            // The root faces the way the car drives and parks.
            // Lamps only while driving: a parked car stays dark.
            GymVehicleLights.Attach(root.transform, identity.ToString(), () => !vehicle.IsParked);
        }
        if (!vehicle.IsCloud)
        {
            // Only the separated tyre nodes roll, and only while driving.
            GymVehicleWheelSpinner.Attach(root, () => !vehicle.IsParked);
        }
        vehicle.IsParked = initiallyParked;
        root.SetActive(initiallyParked);
        return vehicle;
    }

    /// <summary>
    /// Race-only car for <paramref name="identity"/>: the visitor car's visual,
    /// cabin, driver seat and rolling wheels, without a route, physical body or
    /// engine audio (the race kart owns physics and sound). Arnold's Hummer
    /// loads asynchronously; <see cref="RaceVisualReady"/> turns true with it.
    /// </summary>
    public static GymVisitorVehicle CreateRaceVisual(BodybuilderIdentity identity, Vector3 position, Quaternion rotation)
    {
        GameObject root = new GameObject(identity + " Race Car");
        GymVisitorVehicle vehicle = root.AddComponent<GymVisitorVehicle>();
        vehicle.identity = identity;
        vehicle.remakeAsset = GymVisualStyle.RemakeVehicleAsset(identity);
        vehicle.raceVisual = true;
        vehicle.ConfigureRoute(0);
        root.transform.SetPositionAndRotation(position, rotation);
        if (vehicle.IsBus)
        {
            // Chaos race: Davie's bus races with the cars.
            RuntimeGlbSceneLoader.Request(
                vehicle.BusAsset,
                root.transform,
                root.transform.position,
                root.transform.rotation,
                vehicle.remakeAsset != null ? Vector3.one : Vector3.one * DavieBusTargetLength,
                "Davie Bus Race Car",
                root.layer,
                settleOnSupport: true,
                supportY: position.y - RaceGroundOffset,
                onLoaded: vehicle.FinalizeRuntimeBus);
        }
        else if (vehicle.remakeAsset != null)
        {
            RuntimeGlbSceneLoader.Request(
                vehicle.remakeAsset,
                root.transform,
                root.transform.position,
                root.transform.rotation,
                Vector3.one,
                identity + " Remake Race Car",
                root.layer,
                settleOnSupport: true,
                supportY: position.y - RaceGroundOffset,
                onLoaded: vehicle.FinalizeRuntimeRemake);
        }
        else if (vehicle.IsArnold)
        {
            RuntimeGlbSceneLoader.Request(
                ArnoldHummerAsset,
                root.transform,
                root.transform.position,
                root.transform.rotation,
                Vector3.one,
                "Arnold Hummer Race Car",
                root.layer,
                settleOnSupport: true,
                supportY: position.y - RaceGroundOffset,
                onLoaded: vehicle.FinalizeRuntimeArnold);
        }
        else
        {
            GameObject prefab = Resources.Load<GameObject>(GetResource(identity));
            if (prefab == null)
            {
                Debug.LogError($"GYMCHAOS_VEHICLE_MODEL_MISSING identity={identity} race=1");
                vehicle.runtimeVisualLoadFailed = true;
            }
            else
            {
                GameObject visual = Instantiate(prefab, root.transform);
                visual.name = identity + " Race Car Model";
                vehicle.FitVisual(visual, GymOutdoorBuilder.ParkingVehicleTargetLength);
                vehicle.ApplyOriginalMaterial(visual);
                vehicle.AddPhysicalBody(visual);
                vehicle.AttachCabin(visual);
                vehicle.runtimeVisualReady = true;
            }
        }
        // Wheels roll with the kart; the kart drives the visual root.
        GymVehicleWheelSpinner.Attach(root, () => true);
        vehicle.IsParked = false;
        return vehicle;
    }

    /// <summary>Height of a race car root above the road: tyres touch the road this far below it.</summary>
    public static float RaceGroundOffset => RouteHeightAboveFloor + TyreContactSink;
    public bool RaceVisualReady => runtimeVisualReady || runtimeVisualLoadFailed;

    public void DriveIn(Action onParked)
    {
        if (UsesRoadsideBusRoute && IsParked && gameObject.activeSelf &&
            driveRoutine == null)
        {
            // Already standing at the stop: never jump back to the corner.
            onParked?.Invoke();
            return;
        }
        if (driveRoutine != null) StopCoroutine(driveRoutine);
        followingAuthoredPath = false;
        gameObject.SetActive(true);
        if (IsBus)
        {
            GymRoadsideBusStop.SetDavieDynamicBusActive(true);
        }
        if (NeedsRuntimeVisual && !runtimeVisualReady && !runtimeVisualLoadFailed)
        {
            waitingForRuntimeVisual = true;
            driveRoutine = StartCoroutine(
                WaitForRuntimeVisualThenDriveIn(onParked));
            return;
        }

        BeginDriveIn(onParked);
    }

    private void BeginDriveIn(Action onParked)
    {
        followingAuthoredPath = false;
        waitingForRuntimeVisual = false;
        waitingForBusTurnaround = false;
        HasCompletedDeparture = false;
        IsParked = false;
        drivingIntoParking = true;
        trafficOrder = ++nextTrafficOrder;
        Vector3 queueDirection = Vector3.ProjectOnPlane(
            roadPoint - roadTurnPoint, Vector3.up).normalized;
        transform.position = roadPoint + queueDirection *
            (CountIncomingTraffic() * LaneSpawnSpacing);
        if (IsCloud)
        {
            driveRoutine = StartCoroutine(DriveCloudRoute(true, onParked));
            return;
        }
        rearAxle = MeasureRearAxle(transform);
        List<Vector3>[] legs = UsesRoadsideBusRoute
            ? new[] { BuildFilletedPath(CreateDavieBusArrivalRoute(), BusCornerFillet) }
            : CreateArrivalLegs(transform.position, roadTurnPoint, junctionPoint,
                aislePoint, parkingPoint, parksReversed, rearAxle);
        driveRoutine = StartCoroutine(DriveRoute(legs, false, true, onParked));
    }

    public void DriveOut(Action onGone)
    {
        if (driveRoutine != null) StopCoroutine(driveRoutine);
        followingAuthoredPath = false;
        gameObject.SetActive(true);
        if (IsBus)
        {
            GymRoadsideBusStop.SetDavieDynamicBusActive(true);
        }
        if (NeedsRuntimeVisual && !runtimeVisualReady && !runtimeVisualLoadFailed)
        {
            waitingForRuntimeVisual = true;
            driveRoutine = StartCoroutine(
                WaitForRuntimeVisualThenDriveOut(onGone));
            return;
        }

        BeginDriveOut(onGone);
    }

    private void BeginDriveOut(Action onGone)
    {
        followingAuthoredPath = false;
        waitingForRuntimeVisual = false;
        waitingForBusTurnaround = false;
        IsParked = false;
        drivingIntoParking = false;
        trafficOrder = ++nextTrafficOrder;
        if (IsCloud)
        {
            driveRoutine = StartCoroutine(DriveCloudRoute(false, onGone));
            return;
        }
        if (UsesRoadsideBusRoute)
        {
            // When the turnaround is already clear the wait finishes inside
            // StartCoroutine and has itself started the drive, so only keep
            // the wait's handle while it is really still waiting.
            Coroutine wait = StartCoroutine(
                WaitForBusTurnaroundThenDriveOut(onGone));
            if (waitingForBusTurnaround)
            {
                driveRoutine = wait;
            }
            return;
        }
        rearAxle = MeasureRearAxle(transform);
        List<Vector3>[] legs = CreateDepartureLegs(
            transform.position, transform.forward, parkingPoint, aislePoint,
            departureJunctionPoint, departureRoadTurnPoint, departureRoadPoint,
            parksReversed, rearAxle, out bool backOut);
        int queueRank = CountOutgoingTraffic();
        float releaseDelay = queueRank * 1.6f;
        driveRoutine = StartCoroutine(DriveRoute(legs, backOut, false, onGone, releaseDelay));
        Debug.Log($"GYMCHAOS_VEHICLE_DEPARTURE_QUEUED identity={identity} " +
            $"rank={queueRank} delay={releaseDelay:F1}", this);
    }

    private IEnumerator WaitForBusTurnaroundThenDriveOut(Action onGone)
    {
        waitingForBusTurnaround = true;
        currentDriveSpeed = 0f;
        SetEngineDriving(false);

        float nextWaitLog = Time.time + 18f;
        bool clear = false;
        while (!clear)
        {
            clear = IsDavieBusTurnaroundClear();
            if (clear) break;
            if (Time.time >= nextWaitLog)
            {
                Debug.LogWarning(
                    "GYMCHAOS_DAVIE_BUS_TURNAROUND_WAITING_FOR_CLEARANCE", this);
                nextWaitLog = Time.time + 10f;
            }
            yield return null;
        }


        waitingForBusTurnaround = false;
        BeginDavieBusDriveOut(onGone);
    }

    private void BeginDavieBusDriveOut(Action onGone)
    {
        List<Vector3>[] legs = { BuildFilletedPath(CreateDavieBusDepartureRoute(), BusCornerFillet) };
        int queueRank = CountOutgoingTraffic();
        float releaseDelay = queueRank * 1.6f;
        driveRoutine = StartCoroutine(DriveRoute(legs, false, false, onGone, releaseDelay));
        Debug.Log(
            $"GYMCHAOS_DAVIE_BUS_DEPARTURE_QUEUED rank={queueRank} " +
            $"delay={releaseDelay:F1} uTurn=clearance-gated",
            this);
    }

    // Arrival: swing slightly wide on the side road, turn right into the
    // inbound lane, then pull into the bay on a lane-change S-curve so the
    // 10.4 m body clears the short wall east of the bay mouth. Offsets were
    // tuned in a swept-body simulation against the bay/road colliders.
    private Vector3[] CreateDavieBusArrivalRoute()
    {
        float y = parkingPoint.y;
        float approachX = roadTurnPoint.x + 2f * S;
        float laneZ = junctionPoint.z;
        Vector3 start = transform.position;
        start.x = approachX;
        start.y = y;
        transform.position = start;
        List<Vector3> route = new List<Vector3>(18)
        {
            start,
            new Vector3(approachX, y, laneZ)
        };
        float curveStartX = GymRoadsideBusStop.BusBayEndX + 1f * S;
        float curveEndX = parkingPoint.x + 4f * S;
        const int curveSamples = 12;
        for (int i = 0; i <= curveSamples; i++)
        {
            float t = i / (float)curveSamples;
            float blend = 0.5f - 0.5f * Mathf.Cos(Mathf.PI * t);
            route.Add(new Vector3(
                Mathf.Lerp(curveStartX, curveEndX, t),
                y,
                Mathf.Lerp(laneZ, parkingPoint.z, blend)));
        }
        route.Add(new Vector3(parkingPoint.x, y, parkingPoint.z));
        return route.ToArray();
    }

    // Departure: pull forward out of the bay, make a left U-turn across the
    // road, return east on the opposite (right-hand) lane, then turn left
    // onto the outbound lane of the side road and leave at the same road
    // spawn point every other departing vehicle uses.
    private Vector3[] CreateDavieBusDepartureRoute()
    {
        float y = parkingPoint.y;
        float returnZ = GymRoadsideBusStop.DavieBusReturnLanePoint.z;
        float turnX = parkingPoint.x - 9f * S;
        // The road has no shoulder: first ease up to the bay's outer side,
        // then turn so the swept body stays between the bay fence and the
        // south fence (tuned in a swept-body simulation of this follower).
        float topZ = parkingPoint.z + BusDepartureBaySwing;
        Vector3 exitTurn = departureRoadTurnPoint;
        Vector3 exitRoad = departureRoadPoint;
        return new[]
        {
            new Vector3(parkingPoint.x, y, parkingPoint.z),
            new Vector3(parkingPoint.x - 2f * S, y, topZ),
            new Vector3(turnX + 7f * S, y, topZ),
            new Vector3(turnX, y, Mathf.Lerp(topZ, returnZ, 0.4f)),
            new Vector3(turnX + 7f * S, y, returnZ),
            // Start the left turn early: the 10.4 m body swings its nose
            // wide, and the corner's east wall sits just past the lane.
            new Vector3(exitTurn.x - BusExitTurnLead, y, returnZ),
            new Vector3(exitRoad.x, y, returnZ + BusExitTurnRise),
            new Vector3(exitRoad.x, y, exitRoad.z)
        };
    }

    private const float BusExitTurnLead = 3.5f * S;
    private const float BusExitTurnRise = 7f * S;

    // Path following for every ground vehicle (kinematic bicycle model): the
    // body moves along its nose, or its tail in reverse, and yaws by at most
    // the travelled distance / minimum turn radius, so it turns while it
    // drives instead of pivoting or sliding sideways between waypoints.
    private const float BusArrivalMinTurnRadius = 6f * S;
    private const float BusDepartureMinTurnRadius = 2.4f * S;
    private const float BusDepartureBaySwing = 1.8f;
    private const float BusCornerFillet = 3f * S;
    private const float BusLookaheadMin = 1.2f * S;
    private const float BusLookaheadPerSpeed = 0.35f * S;
    private bool followingAuthoredPath;

    private IEnumerator FollowPath(
        List<Vector3> path, bool reverse, bool settle, bool park, float speed)
    {
        float[] lengths = new float[path.Count];
        for (int i = 1; i < path.Count; i++)
        {
            lengths[i] = lengths[i - 1] + Vector3.Distance(path[i - 1], path[i]);
        }
        float total = lengths[path.Count - 1];
        float reach = !settle ? 1.25f : UsesRoadsideBusRoute ? 0.15f : 0.001f;
        float minTurnRadius = !UsesRoadsideBusRoute ? CarMinTurnRadius
            : park ? BusArrivalMinTurnRadius : BusDepartureMinTurnRadius;
        float progress = 0f;
        followingAuthoredPath = true;
        drivingReverse = reverse;
        followedPath = path;
        while (total - progress > reach)
        {
            followedSegment = 1;
            while (followedSegment < path.Count - 1 && lengths[followedSegment] <= progress)
                followedSegment++;
            if (RaceSkip)
            {
                // Race: the car finishes its route unseen.
                Vector3 last = path[path.Count - 1];
                Vector3 leg = Vector3.ProjectOnPlane(last - path[path.Count - 2], Vector3.up);
                if (leg.sqrMagnitude > 0.0001f)
                {
                    leg.Normalize();
                    Vector3 facing = reverse ? -leg : leg;
                    transform.SetPositionAndRotation(
                        last + facing * (UsesRoadsideBusRoute ? 0f : rearAxle),
                        Quaternion.LookRotation(facing, Vector3.up));
                }
                break;
            }
            int steps = Mathf.Max(1, Mathf.CeilToInt(Time.deltaTime / MaxGroundRouteDeltaTime));
            float dt = Time.deltaTime / steps;
            float clearance = float.PositiveInfinity;
            float travelled = 0f;
            for (int step = 0; step < steps && total - progress > reach; step++)
            {
                travelled += AdvancePathStep(
                    path, lengths, total, ref progress, reverse, settle, speed,
                    minTurnRadius, dt, out clearance);
            }
#if UNITY_EDITOR
            currentRouteRemaining = total - progress;
            currentRouteClearance = clearance;
            currentRouteActualTravel = travelled;
            currentRouteClearanceSource = lastTrafficClearanceSource;
#endif
            if (Time.time >= nextRouteStallLogTime && travelled <= 0.0001f && Time.deltaTime > 0f)
            {
                Debug.Log(
                    $"GYMCHAOS_VEHICLE_ROUTE_STALL identity={identity} park={park} reverse={reverse} " +
                    $"position={transform.position} remaining={total - progress:F2} " +
                    $"clearance={clearance:F3} speed={currentDriveSpeed:F2} " +
                    $"blocker={lastTrafficBlocker} source={lastTrafficClearanceSource}", this);
                nextRouteStallLogTime = Time.time + 2.5f;
            }
            if (engine != null) engine.pitch = Mathf.Lerp(0.72f, 1.15f, currentDriveSpeed / speed);
            UpdateEngineAudibility();
            if (!UsesRoadsideBusRoute)
            {
                if (wheelSpinner == null) wheelSpinner = GetComponent<GymVehicleWheelSpinner>();
                if (wheelSpinner != null) wheelSpinner.SetSteer(steerDegrees);
            }
            yield return null;
        }
        followingAuthoredPath = false;
        drivingReverse = false;
        followedPath = null;
        if (park && UsesRoadsideBusRoute)
        {
            transform.position = path[path.Count - 1];
        }
    }

    // A place to step aside to: off the sensor ray, both now and from every
    // later point of this leg. The ray looks straight ahead, so on a bend it
    // reaches past the path, and a yielding walker on it stops the car.
    public bool IsClearYieldPoint(Vector3 point)
    {
        if (!IsPedestrianClearForYield(point)) return false;
        if (followedPath == null) return true;
        float keepOut = ForwardSensorHalfWidth + 1.15f;
        for (int i = followedSegment; i < followedPath.Count; i++)
        {
            Vector3 start = followedPath[i - 1];
            Vector3 along = Vector3.ProjectOnPlane(followedPath[i] - start, Vector3.up);
            if (along.sqrMagnitude < 0.0001f) continue;
            Vector3 offset = Vector3.ProjectOnPlane(point - start, Vector3.up);
            // Nose plus sensor range, measured from the rear-axle path.
            float t = Mathf.Clamp(Vector3.Dot(offset, along.normalized),
                0f, along.magnitude + 2f * ForwardSensorMaximumDistance);
            if ((offset - along.normalized * t).sqrMagnitude < keepOut * keepOut) return false;
        }
        return true;
    }

    private float AdvancePathStep(
        List<Vector3> path, float[] lengths, float total, ref float progress,
        bool reverse, bool settle, float speed, float minTurnRadius, float dt,
        out float clearance)
    {
        Vector3 nose = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        float rear = UsesRoadsideBusRoute ? 0f : rearAxle;
        Vector3 axle = transform.position - nose * rear;
        if (UsesRoadsideBusRoute) progress = ProjectOntoPath(path, lengths, axle, progress);
        float remaining = Mathf.Max(0f, total - progress);
        Vector3 travel = reverse ? -nose : nose;
        Vector3 desired;
        bool slowForBend = false;
        if (UsesRoadsideBusRoute)
        {
            // Pure pursuit: the bus routes were tuned against this follower.
            float lookahead = BusLookaheadMin + currentDriveSpeed * BusLookaheadPerSpeed;
            desired = SamplePath(path, lengths, progress + lookahead) - transform.position;
        }
        else
        {
            // The rear axle runs exactly on the authored arcs; tracking them
            // with a steering controller overshot and wiggled after each bend.
            Vector3 tangent = PathTangent(path, lengths, progress);
            desired = tangent;
            float brakeDistance = currentDriveSpeed * currentDriveSpeed / 12f + 2f;
            slowForBend = IsInParkingLot(transform.position) || Vector3.Angle(
                tangent, PathTangent(path, lengths, progress + brakeDistance)) > 15f;
        }
        desired = Vector3.ProjectOnPlane(desired, Vector3.up);
        float headingError = desired.sqrMagnitude > 0.0001f
            ? Vector3.SignedAngle(travel, desired, Vector3.up)
            : 0f;

        clearance = TrafficClearance(travel, remaining, out bool pedestrianAhead);
        float cornerFactor = 1f - 0.6f * Mathf.InverseLerp(10f, 60f, Mathf.Abs(headingError));
        float targetSpeed = speed * cornerFactor;
        if (slowForBend)
        {
            targetSpeed = Mathf.Min(targetSpeed, CarCornerSpeed);
        }
        if (settle)
        {
            targetSpeed = Mathf.Min(targetSpeed, UsesRoadsideBusRoute
                ? Mathf.Sqrt(2f * 2.5f * Mathf.Max(0f, remaining - 0.04f))
                : Mathf.Sqrt(2f * 2.5f * remaining) + 0.05f);
        }
        targetSpeed = Mathf.Min(targetSpeed,
            Mathf.Sqrt(2f * 7f * Mathf.Max(0f, clearance - 0.5f)));
        currentDriveSpeed = Mathf.MoveTowards(
            currentDriveSpeed, targetSpeed,
            (targetSpeed < currentDriveSpeed ? 10f : 6.5f) * dt);
        IsYieldingToPedestrian = pedestrianAhead && clearance < 3f;
        UpdateHorn(IsYieldingToPedestrian);

        float distance = Mathf.Min(
            currentDriveSpeed * dt,
            Mathf.Max(0f, clearance - 0.45f),
            MaxGroundRouteStep);
        if (settle)
        {
            distance = Mathf.Min(distance, remaining);
        }
        float maxYaw = distance / minTurnRadius * Mathf.Rad2Deg;
        travel = Quaternion.AngleAxis(
            Mathf.Clamp(headingError, -maxYaw, maxYaw), Vector3.up) * travel;
        Vector3 newNose = reverse ? -travel : travel;
        if (!UsesRoadsideBusRoute)
        {
            progress += distance;
            axle = SamplePath(path, lengths, progress);
            axle.y = transform.position.y;
        }
        else
        {
            axle += travel * distance;
        }
        Vector3 position = axle + newNose * rear;
        if (!UsesRoadsideBusRoute && distance > 0.0005f)
        {
            // Front wheels show the angle that produces this turn.
            float yaw = Mathf.Clamp(headingError, -maxYaw, maxYaw) * Mathf.Deg2Rad;
            float target = Mathf.Atan(Wheelbase * yaw / (reverse ? -distance : distance)) *
                Mathf.Rad2Deg;
            steerDegrees = Mathf.MoveTowards(steerDegrees, target, SteerRateDegrees * dt);
        }
        transform.SetPositionAndRotation(position, Quaternion.LookRotation(newNose, Vector3.up));
        travelDirection = travel;
        return distance;
    }

    internal static Vector3 PathTangent(List<Vector3> path, float[] lengths, float s) =>
        Vector3.ProjectOnPlane(
            SamplePath(path, lengths, s + 0.2f) - SamplePath(path, lengths, s - 0.2f),
            Vector3.up).normalized;

    internal static bool IsInParkingLot(Vector3 position)
    {
        Bounds lot = GymOutdoorBuilder.ParkingBounds;
        return Mathf.Abs(position.x - lot.center.x) <= lot.extents.x + 1f &&
            Mathf.Abs(position.z - lot.center.z) <= lot.extents.z + 1f;
    }

    // Distance from the vehicle origin back to its rear axle, read from the
    // separated wheel nodes of the loaded model.
    internal static float MeasureRearAxle(Transform vehicle)
    {
        float sum = 0f;
        int count = 0;
        foreach (Transform node in vehicle.GetComponentsInChildren<Transform>(true))
        {
            if (!node.name.StartsWith(GymVehicleWheelSpinner.WheelPrefix, StringComparison.Ordinal) ||
                node.GetComponent<MeshFilter>() == null) continue;
            float z = Vector3.Dot(node.position - vehicle.position, vehicle.forward);
            if (z >= 0f) continue;
            sum -= z;
            count++;
        }
        return count > 0 ? sum / count : DefaultRearAxle;
    }

    // Aisle frame of a bay: along runs from the bay's centre line deeper into
    // the lot, across from the aisle centre toward the bay row.
    private struct AisleFrame
    {
        public Vector3 origin;
        public Vector3 inward;
        public Vector3 bay;
        public Vector3 At(float along, float across) => origin + inward * along + bay * across;
        public float Across(Vector3 point) => Vector3.Dot(point - origin, bay);
    }

    private static AisleFrame FrameOf(Vector3 aisle, Vector3 parking, Vector3 junction) =>
        new AisleFrame
        {
            origin = aisle,
            inward = Vector3.right * Mathf.Sign(aisle.x - junction.x),
            bay = Vector3.forward * Mathf.Sign(parking.z - aisle.z)
        };

    // Arrival rear-axle path: down the road and into the aisle, then nose-in
    // on one arc, or past the bay, stop, and back in on one arc (two legs).
    internal static List<Vector3>[] CreateArrivalLegs(
        Vector3 start, Vector3 roadTurn, Vector3 junction, Vector3 aisle,
        Vector3 parking, bool reversed, float rear)
    {
        const float r = CarPathTurnRadius;
        AisleFrame frame = FrameOf(aisle, parking, junction);
        float laneAcross = frame.Across(junction);
        // A bay on the arrival lane's own side needs the far half of the
        // aisle to swing in.
        float driveAcross = reversed ? ReverseEntryLine
            : laneAcross < 0f ? laneAcross : FarAisleLine;
        float lateral = Vector3.Dot(
            frame.bay * (driveAcross - laneAcross), Vector3.Cross(Vector3.up, frame.inward));
        float approach = -r - LaneChangeLength(lateral, r) - 2f;
        Vector3 heading0 = Vector3.ProjectOnPlane(roadTurn - start, Vector3.up).normalized;
        List<Vector3> drive = BuildArcPath(new[]
        {
            start - heading0 * rear, roadTurn, frame.At(approach, laneAcross)
        }, r);
        AppendLaneChange(drive, frame.inward, lateral, r);
        Vector3 heading = frame.inward;
        if (!reversed)
        {
            drive.Add(frame.At(-r, driveAcross));
            AppendArc(drive, ref heading, frame.bay, r);
            drive.Add(parking - frame.bay * rear);
            return new[] { drive };
        }
        drive.Add(frame.At(r, driveAcross));
        List<Vector3> back = new List<Vector3>(32) { drive[drive.Count - 1] };
        Vector3 travel = -frame.inward;
        AppendArc(back, ref travel, frame.bay, r);
        back.Add(parking + frame.bay * rear);
        return new[] { drive, back };
    }

    // Departure: a nose-in car backs straight out across the aisle and pulls
    // away on one arc; a backed-in car drives out on one arc. It changes into
    // the outbound lane once it is past the bays. A car that is not in its
    // bay drives straight off.
    internal static List<Vector3>[] CreateDepartureLegs(
        Vector3 position, Vector3 forward, Vector3 parking, Vector3 aisle,
        Vector3 junction, Vector3 roadTurn, Vector3 road, bool reversed, float rear,
        out bool backOut)
    {
        const float r = CarPathTurnRadius;
        AisleFrame frame = FrameOf(aisle, parking, junction);
        Vector3 outward = -frame.inward;
        Vector3 start = position - Vector3.ProjectOnPlane(forward, Vector3.up).normalized * rear;
        bool inBay = Vector3.ProjectOnPlane(position - parking, Vector3.up).sqrMagnitude < 0.25f;
        backOut = inBay && !reversed;
        List<Vector3> back = null;
        List<Vector3> drive;
        if (!inBay)
        {
            drive = new List<Vector3>(32) { start, junction };
        }
        else
        {
            Vector3 heading;
            if (reversed)
            {
                drive = new List<Vector3>(64) { start, frame.At(0f, ForwardExitTurnLine) };
                heading = -frame.bay;
            }
            else
            {
                back = new List<Vector3>(2) { start, frame.At(0f, BackOutLine) };
                drive = new List<Vector3>(64) { back[1] };
                heading = frame.bay;
            }
            AppendArc(drive, ref heading, outward, r);
            Vector3 end = drive[drive.Count - 1];
            float toMouth = Vector3.Dot(
                GymOutdoorBuilder.ParkingBounds.max - end, outward) + 1f;
            if (toMouth > 0f)
            {
                end += outward * toMouth;
                drive.Add(end);
            }
            AppendLaneChange(drive, outward, Vector3.Dot(
                frame.bay * (frame.Across(junction) - frame.Across(end)),
                Vector3.Cross(Vector3.up, outward)), r);
        }
        List<Vector3> onRoad = BuildArcPath(new[] { drive[drive.Count - 1], roadTurn, road }, r);
        for (int i = 1; i < onRoad.Count; i++) drive.Add(onRoad[i]);
        return backOut ? new[] { back, drive } : new[] { drive };
    }

    // Polyline whose interior corners are rounded by circular arcs.
    internal static List<Vector3> BuildArcPath(Vector3[] points, float radius)
    {
        List<Vector3> path = new List<Vector3>(points.Length * 16) { points[0] };
        Vector3 heading = Vector3.ProjectOnPlane(points[1] - points[0], Vector3.up).normalized;
        for (int i = 1; i < points.Length - 1; i++)
        {
            Vector3 next = Vector3.ProjectOnPlane(points[i + 1] - points[i], Vector3.up).normalized;
            float angle = Vector3.Angle(heading, next);
            if (angle < 1f)
            {
                path.Add(points[i]);
                continue;
            }
            path.Add(points[i] - heading * (radius * Mathf.Tan(angle * 0.5f * Mathf.Deg2Rad)));
            AppendArc(path, ref heading, next, radius);
        }
        path.Add(points[points.Length - 1]);
        return path;
    }

    // Circular arc of the given radius from the path's end, turning the
    // heading to toHeading.
    private static void AppendArc(
        List<Vector3> path, ref Vector3 heading, Vector3 toHeading, float radius)
    {
        float angle = Vector3.SignedAngle(heading, toHeading, Vector3.up);
        Vector3 start = path[path.Count - 1];
        Vector3 center = start +
            Vector3.Cross(Vector3.up, heading) * (radius * Mathf.Sign(angle));
        int steps = Mathf.Max(2, Mathf.CeilToInt(
            radius * Mathf.Abs(angle) * Mathf.Deg2Rad / 0.4f));
        for (int i = 1; i <= steps; i++)
        {
            path.Add(center + Quaternion.AngleAxis(
                angle * i / steps, Vector3.up) * (start - center));
        }
        heading = toHeading;
    }

    // S-curve of two opposite arcs; lateral is to the right of heading.
    private static float LaneChangeLength(float lateral, float radius) =>
        Mathf.Abs(lateral) < 0.05f ? 0f
            : 2f * radius * Mathf.Sin(Mathf.Acos(1f - Mathf.Abs(lateral) / (2f * radius)));

    private static void AppendLaneChange(
        List<Vector3> path, Vector3 heading, float lateral, float radius)
    {
        if (Mathf.Abs(lateral) < 0.05f) return;
        float angle = Mathf.Acos(1f - Mathf.Abs(lateral) / (2f * radius)) *
            Mathf.Rad2Deg * Mathf.Sign(lateral);
        Vector3 current = heading;
        AppendArc(path, ref current, Quaternion.AngleAxis(angle, Vector3.up) * heading, radius);
        AppendArc(path, ref current, heading, radius);
    }

    // Rounds each interior corner with a quadratic Bezier fillet.
    private static List<Vector3> BuildFilletedPath(Vector3[] points, float maxFillet)
    {
        List<Vector3> path = new List<Vector3>(points.Length * 9) { points[0] };
        for (int i = 1; i < points.Length - 1; i++)
        {
            Vector3 previous = points[i - 1];
            Vector3 corner = points[i];
            Vector3 next = points[i + 1];
            Vector3 inbound = corner - previous;
            Vector3 outbound = next - corner;
            float inLength = inbound.magnitude;
            float outLength = outbound.magnitude;
            if (inLength < 0.001f || outLength < 0.001f)
            {
                continue;
            }
            inbound /= inLength;
            outbound /= outLength;
            if (Vector3.Dot(inbound, outbound) > 0.996f)
            {
                path.Add(corner);
                continue;
            }
            float fillet = Mathf.Min(maxFillet, inLength * 0.5f, outLength * 0.5f);
            Vector3 filletStart = corner - inbound * fillet;
            Vector3 filletEnd = corner + outbound * fillet;
            for (int k = 0; k <= 8; k++)
            {
                float t = k / 8f;
                float u = 1f - t;
                path.Add(u * u * filletStart + 2f * u * t * corner + t * t * filletEnd);
            }
        }
        path.Add(points[points.Length - 1]);
        return path;
    }

    private static float ProjectOntoPath(
        List<Vector3> path, float[] lengths, Vector3 position, float progress)
    {
        float bestDistance = float.PositiveInfinity;
        float bestProgress = progress;
        for (int i = 1; i < path.Count; i++)
        {
            if (lengths[i] < progress - 0.5f || lengths[i - 1] > progress + 15f)
            {
                continue;
            }
            Vector3 a = path[i - 1];
            Vector3 segment = Vector3.ProjectOnPlane(path[i] - a, Vector3.up);
            float length = segment.magnitude;
            float t = length < 0.0001f
                ? 0f
                : Mathf.Clamp01(Vector3.Dot(
                    Vector3.ProjectOnPlane(position - a, Vector3.up), segment) / (length * length));
            float distance = Vector3.ProjectOnPlane(
                a + segment * t - position, Vector3.up).sqrMagnitude;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestProgress = lengths[i - 1] + (lengths[i] - lengths[i - 1]) * t;
            }
        }
        return Mathf.Max(progress, bestProgress);
    }

    // Point at arc length s; beyond the end it extends the final leg so the
    // lookahead keeps the nose aligned while the bus settles.
    internal static Vector3 SamplePath(List<Vector3> path, float[] lengths, float s)
    {
        int last = path.Count - 1;
        if (s >= lengths[last])
        {
            Vector3 direction = (path[last] - path[last - 1]).normalized;
            return path[last] + direction * (s - lengths[last]);
        }
        for (int i = 1; i <= last; i++)
        {
            if (lengths[i] >= s)
            {
                float span = Mathf.Max(0.0001f, lengths[i] - lengths[i - 1]);
                return Vector3.Lerp(path[i - 1], path[i], (s - lengths[i - 1]) / span);
            }
        }
        return path[last];
    }

    private bool IsDavieBusTurnaroundClear()
    {
        if (!UsesRoadsideBusRoute)
        {
            return true;
        }

        Vector3 center = GymRoadsideBusStop.DavieBusTurnaroundCenterPoint;
        float halfX = GymRoadsideBusStop.DavieBusTurnaroundRadiusX +
            DavieBusTargetLength * 0.5f + 0.75f;
        float halfZ = GymRoadsideBusStop.DavieBusTurnaroundRadiusZ +
            1.45f + 0.75f;
        for (int i = activeGroundTraffic.Count - 1; i >= 0; i--)
        {
            GymVisitorVehicle other = activeGroundTraffic[i];
            if (other == null)
            {
                activeGroundTraffic.RemoveAt(i);
                continue;
            }
            if (other == this || !other.IsDriving)
            {
                continue;
            }
            Vector3 relative = other.transform.position - center;
            if (Mathf.Abs(relative.x) <= halfX &&
                Mathf.Abs(relative.z) <= halfZ)
            {
                return false;
            }
        }

        Vector3 overlapCenter = center + Vector3.up * 1.0f;
        int overlapCount = Physics.OverlapBoxNonAlloc(
            overlapCenter,
            new Vector3(halfX, 1.35f, halfZ),
            nearPeople,
            Quaternion.identity,
            ~0,
            QueryTriggerInteraction.Ignore);
        for (int i = 0; i < overlapCount; i++)
        {
            Collider hit = nearPeople[i];
            if (hit == null || hit.transform.IsChildOf(transform) || IsOccupant(hit))
            {
                continue;
            }
            GymVisitorVehicle otherVehicle =
                hit.GetComponentInParent<GymVisitorVehicle>();
            if (otherVehicle != null && otherVehicle != this)
            {
                return false;
            }
            if (IsPerson(hit))
            {
                return false;
            }
        }
        return true;
    }

    private IEnumerator WaitForRuntimeVisualThenDriveIn(Action onParked)
    {
        float deadline = Time.time + 15f;
        while (!runtimeVisualReady && !runtimeVisualLoadFailed &&
            Time.time < deadline)
        {
            yield return null;
        }

        if (!runtimeVisualReady)
        {
            Debug.LogError(
                IsBus
                    ? $"GYMCHAOS_DAVIE_BUS_ROUTE_WITHOUT_VISUAL path={BusAsset}"
                    : $"GYMCHAOS_ARNOLD_HUMMER_ROUTE_WITHOUT_VISUAL path={ArnoldHummerAsset}",
                this);
            if (IsBus)
            {
                GymRoadsideBusStop.SetDavieDynamicBusActive(false);
            }
        }

        waitingForRuntimeVisual = false;
        driveRoutine = null;
        BeginDriveIn(onParked);
    }

    private IEnumerator WaitForRuntimeVisualThenDriveOut(Action onGone)
    {
        float deadline = Time.time + 15f;
        while (!runtimeVisualReady && !runtimeVisualLoadFailed &&
            Time.time < deadline)
        {
            yield return null;
        }

        waitingForRuntimeVisual = false;
        driveRoutine = null;
        BeginDriveOut(onGone);
    }

    /// <summary>
    /// Keeps the bus's own painted livery but drives the surface from a matte
    /// Lit material. Its glTF PBR material carries a packed metallic map that
    /// reads as chrome in URP, which lit the teal body up with blown-out white
    /// reflections that looked like torn decals stuck over the paint.
    /// </summary>
    private static void ApplyLiveryMaterial(GameObject visual)
    {
        Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(true);
        var replacements = new Dictionary<Material, Material>();
        string sourceShader = "none", sourceTexture = "none";
        for (int r = 0; r < renderers.Length; r++)
        {
            Material[] source = renderers[r].sharedMaterials;
            bool changed = false;
            for (int i = 0; i < source.Length; i++)
            {
                Material original = source[i];
                if (original == null) continue;
                if (!replacements.TryGetValue(original, out Material material))
                {
                    Texture livery = original.HasProperty("_BaseMap")
                        ? original.GetTexture("_BaseMap")
                        : original.GetTexture("_MainTex");
                    if (replacements.Count == 0)
                    {
                        sourceShader = original.shader != null ? original.shader.name : "none";
                        sourceTexture = livery != null ? livery.name : "none";
                    }
                    material = new Material(GymMaterialLibrary.LitShader) { name = "Davie Bus Livery" };
                    if (livery != null)
                    {
                        material.SetTexture("_BaseMap", livery);
                        material.SetTexture("_MainTex", livery);
                    }
                    material.SetColor("_BaseColor", Color.white);
                    material.color = Color.white;
                    material.SetFloat("_Metallic", 0.02f);
                    material.SetFloat("_Smoothness", 0.3f);
                    replacements[original] = material;
                }
                if (!ReferenceEquals(source[i], material))
                {
                    source[i] = material;
                    changed = true;
                }
            }
            if (changed)
            {
                renderers[r].sharedMaterials = source;
            }
        }
        Debug.Log($"GYMCHAOS_DAVIE_BUS_LIVERY renderers={renderers.Length} " +
            $"materials={replacements.Count} shader={sourceShader} texture={sourceTexture}");
    }

    private void FinalizeRuntimeBus(GameObject visual)
    {
        if (visual == null)
        {
            runtimeVisualLoadFailed = true;
            GymRoadsideBusStop.SetDavieDynamicBusActive(false);
            Debug.LogError(
                $"GYMCHAOS_VEHICLE_MODEL_MISSING identity={identity} " +
                $"path={BusAsset}", this);
            return;
        }

        visual.name = identity + " Vehicle Model";
        if (remakeAsset == null) ApplyLiveryMaterial(visual);
        else
        {
            // The DEFAULT bus GLB is one unit long and scaled by the target length;
            // the remade bus is modelled in metres and is fitted instead.
            GymRoadsideBusStop.FitRemakeBus(visual, DavieBusTargetLength);
            GymVehicleBodyRoll.Attach(visual.transform, transform);
        }
        AddPhysicalBody(visual);
        runtimeVisualReady = true;
        Debug.Log(
            $"GYMCHAOS_DAVIE_VISITOR_BUS_READY path={BusAsset} " +
            $"length={DavieBusTargetLength:F2} roadside=1 " +
            $"passengerPoint={PassengerPoint}",
            this);
    }

    private void FinalizeRuntimeRemake(GameObject visual)
    {
        if (visual == null)
        {
            runtimeVisualLoadFailed = true;
            Debug.LogError($"GYMCHAOS_VEHICLE_MODEL_MISSING identity={identity} path={remakeAsset}", this);
            return;
        }
        visual.name = identity + " Remake Vehicle Model";
        // The remade GLBs already face root +Z. Goku's cloud keeps its own
        // visitor length; the race fits every body to the bay length as before.
        FitVisual(visual, IsCloud && !raceVisual ? CloudTargetLength : GymOutdoorBuilder.ParkingVehicleTargetLength,
            centerHorizontally: true);
        AddPhysicalBody(visual);
        if (IsCloud && !raceVisual)
        {
            CreateRiderAnchor(visual);
            if (pendingRider != null) MountRider(pendingRider);
        }
        else AttachCabin(visual);
        if (!IsCloud) GymVehicleBodyRoll.Attach(visual.transform, transform);
        runtimeVisualReady = true;
        Debug.Log($"GYMCHAOS_REMAKE_VEHICLE_READY identity={identity} path={remakeAsset}", this);
    }

    private void FinalizeRuntimeArnold(GameObject visual)
    {
        if (visual == null)
        {
            runtimeVisualLoadFailed = true;
            Debug.LogError(
                $"GYMCHAOS_VEHICLE_MODEL_MISSING identity={identity} " +
                $"path={ArnoldHummerAsset}", this);
            return;
        }

        visual.name = identity + " Hummer Vehicle Model";
        AlignArnoldVisualAxis(visual);
        FitVisual(visual, ArnoldHummerTargetLength, centerHorizontally: true);
        AddPhysicalBody(visual);
        AttachCabin(visual);
        runtimeVisualReady = true;


        Debug.Log(
            $"GYMCHAOS_ARNOLD_HUMMER_READY path={ArnoldHummerAsset} " +
            $"length={ArnoldHummerTargetLength:F2} centered=1 verticalAxis=1",
            this);
    }

    private static void AlignArnoldVisualAxis(GameObject visual)
    {
        if (visual == null)
        {
            return;
        }

        // The authored GLB's long axis is local X and its nose points toward
        // local +X. Generated parking stalls use local Z as their depth/
        // forward axis, so local -90 degrees maps the nose to root +Z (or
        // root -Z for the opposite row). Rotate only the GLB content child;
        // route/root orientation remains unchanged.
        Transform content = visual.transform.Find("City GLB Content");
        if (content != null)
        {
            content.localRotation = Quaternion.Euler(0f, -90f, 0f);
        }
    }

    public bool ExpectsSeatedDriver => !IsCloud && !IsBus;
    /// <summary>
    /// The driver behind the car's glass at <paramref name="worldPoint"/>, if a
    /// throw or punch landing there reaches it: the point is
    /// above the seated driver's window line and close to the driver.
    /// </summary>
    private BoxCollider cabinBodyCollider;

    public EnemyFighter CabinOccupantAt(Vector3 worldPoint)
    {
        EnemyFighter occupant = driverSeat != null ? driverSeat.Driver : null;
        if (cabinBodyCollider == null)
        {
            cabinBodyCollider = GetComponent<BoxCollider>();
        }
        BoxCollider bodyCollider = cabinBodyCollider;
        if (occupant == null || occupant.IsDead || !occupant.IsInVehicleSeatMode || bodyCollider == null)
        {
            return null;
        }
        Vector3 local = transform.InverseTransformPoint(worldPoint);
        float top = bodyCollider.center.y + bodyCollider.size.y * 0.5f;
        // Window line from the seated body, not the box: remade bodies are taller.
        float sill = transform.InverseTransformPoint(occupant.transform.position).y + 0.65f;
        if (local.y < sill || local.y > top - bodyCollider.size.y * 0.06f)
        {
            return null;
        }
        Vector3 chest = occupant.transform.position + Vector3.up * 1.1f;
        return (chest - worldPoint).sqrMagnitude <= 1.8f * 1.8f ? occupant : null;
    }

    // A throw through the window hits the driver; the car body itself is one
    // box collider around the cabin.
    private void OnCollisionEnter(Collision collision)
    {
        PickupItem item = collision.rigidbody != null
            ? collision.rigidbody.GetComponentInParent<PickupItem>()
            : null;
        if (item == null || !item.WasThrownRecently || collision.contactCount == 0)
        {
            return;
        }
        ContactPoint contact = collision.GetContact(0);
        EnemyFighter occupant = CabinOccupantAt(contact.point);
        if (occupant != null)
        {
            Vector3 chest = occupant.transform.position + Vector3.up * 1.1f;
            occupant.ReceiveThrownItem(item, collision.relativeVelocity, chest,
                (contact.point - chest).normalized, occupant.transform);
        }
    }

    public bool HasSeatedDriver => driverSeat != null && driverSeat.Driver != null;
    public GymVehicleDriverSeat DriverSeat => driverSeat;

    private void AttachCabin(GameObject visual)
    {
        if (!ExpectsSeatedDriver) return;
        cabin = GymVehicleCabin.Attach(transform, visual);

        if (cabin == null || !cabin.IsReady)
        {
            Debug.LogWarning($"GYMCHAOS_VEHICLE_CABIN_MISSING identity={identity}", this);
            return;
        }
        driverSeat = gameObject.AddComponent<GymVehicleDriverSeat>();
        // The aisle end of the parked car, in its own frame: the driver walks
        // to and from the aisle along the driver side up to here.
        Vector3 aisleLocal = Quaternion.Inverse(ParkedRotation) * (PassengerPoint - parkingPoint);
        driverSeat.Initialize(this, cabin, -RouteHeightAboveFloor, aisleLocal);
        // Only while the car is still on its way in; a late GLB never seats
        // a visitor who already walked off.
        if (pendingDriver != null && !IsParked)
        {
            EnemyFighter waiting = pendingDriver;
            pendingDriver = null;
            SeatDriverNow(waiting);
        }
        pendingDriver = null;
    }

    /// <summary>
    /// Puts an arriving visitor behind the wheel (visible through the glass)
    /// before the car drives in. False when this car or rig has no cabin
    /// support; the caller then hides the visitor as before.
    /// </summary>
    public bool TrySeatArrivingDriver(EnemyFighter fighter)
    {
        if (!ExpectsSeatedDriver || !GymVehicleDriverSeat.SupportsDriver(fighter)) return false;
        if (driverSeat == null)
        {
            if (NeedsRuntimeVisual && !runtimeVisualReady && !runtimeVisualLoadFailed)
            {
                // The Hummer GLB is still loading: seat the driver once it is in.
                pendingDriver = fighter;
                fighter.gameObject.SetActive(false);
                return true;
            }
            return false;
        }
        return SeatDriverNow(fighter);
    }

    private bool SeatDriverNow(EnemyFighter fighter)
    {
        fighter.gameObject.SetActive(true);
        if (driverSeat.Mount(fighter)) return true;
        fighter.gameObject.SetActive(false);
        return false;
    }

    public bool BeginDriverExit(Action standing) =>
        driverSeat != null && driverSeat.BeginExit(standing);

    public bool CanBoardSeatedDriver(EnemyFighter fighter) =>
        driverSeat != null && GymVehicleDriverSeat.SupportsDriver(fighter) &&
        driverSeat.EnsureFit(fighter);

    /// <summary>Where a departing visitor walks to before getting in.</summary>
    public Vector3 BoardingPointFor(EnemyFighter fighter) =>
        CanBoardSeatedDriver(fighter) ? driverSeat.LanePointWorld : PassengerPoint;

    public float BoardingReachFor(EnemyFighter fighter) =>
        CanBoardSeatedDriver(fighter) ? 0.45f : BoardingReachDistance;

    public bool BeginDriverBoarding(EnemyFighter fighter, Action seated) =>
        driverSeat != null && driverSeat.BeginBoarding(fighter, seated);

    public void ClearPendingDriver() => pendingDriver = null;

    /// <summary>The car has left: stand the hidden driver down.</summary>
    public void ReleaseDriver()
    {
        pendingDriver = null;
        driverSeat?.Release();
    }

    public void MountRider(EnemyFighter fighter)
    {
        if (!IsCloud || fighter == null) return;
        // The remade cloud loads asynchronously: mount once its anchor exists.
        if (riderAnchor == null)
        {
            pendingRider = fighter;
            return;
        }
        pendingRider = null;
        mountedRider = fighter;
        mountedRider.BeginVisitorVehicleRide(riderAnchor);
    }

    /// <summary>The rider jumped off on its own (attacked mid-ride).</summary>
    public void ForgetRider(EnemyFighter fighter)
    {
        if (pendingRider == fighter) pendingRider = null;
        if (mountedRider == fighter)
        {
            mountedRider = null;
        }
    }

    public void DismountRider(Vector3 groundPoint, Quaternion rotation)
    {
        pendingRider = null;
        if (mountedRider == null) return;
        EnemyFighter rider = mountedRider;
        mountedRider = null;
        rider.EndVisitorVehicleRide(groundPoint, rotation);
    }

    private IEnumerator DriveCloudRoute(bool park, Action done)
    {
        SetEngineDriving(true);
        Vector3 start = transform.position;
        Vector3 end = park ? parkingPoint : roadPoint;
        Vector3 controlA = park ? Vector3.Lerp(start, end, 0.36f) + Vector3.up * 5f
            : start + new Vector3(10f, 15f, 7f);
        Vector3 controlB = park ? end + new Vector3(7f, 13f, 5f)
            : Vector3.Lerp(start, end, 0.72f) + Vector3.up * 7f;
        float lengthEstimate = Vector3.Distance(start, controlA) +
            Vector3.Distance(controlA, controlB) + Vector3.Distance(controlB, end);
        float duration = Mathf.Max(1.15f, lengthEstimate / CloudSpeed);
        float elapsed = 0f;
        Vector3 previous = start;
        while (elapsed < duration && !RaceSkip)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float eased = t * t * (3f - 2f * t);
            Vector3 position = CubicBezier(start, controlA, controlB, end, eased);
            Vector3 planarDirection = Vector3.ProjectOnPlane(position - previous, Vector3.up);
            if (planarDirection.sqrMagnitude > 0.001f)
                transform.rotation = Quaternion.Slerp(transform.rotation,
                    Quaternion.LookRotation(planarDirection.normalized, Vector3.up),
                    TurnSpeed * Time.deltaTime);
            transform.position = position;
            previous = position;
            UpdateEngineAudibility();
            yield return null;
        }
        transform.position = end;
        if (park) transform.rotation = ParkedRotation;
        SetEngineDriving(false);
        IsParked = park;
        driveRoutine = null;
        if (!park) HasCompletedDeparture = true;
        done?.Invoke();
        if (!park) gameObject.SetActive(false);
        Debug.Log($"GYMCHAOS_VEHICLE_{(park ? "PARKED" : "DEPARTED")} identity={identity}", this);
    }

    private static Vector3 CubicBezier(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        float inverse = 1f - t;
        return inverse * inverse * inverse * a + 3f * inverse * inverse * t * b +
            3f * inverse * t * t * c + t * t * t * d;
    }

    private bool drivingIntoParking;
    // Still standing in its bay, waiting for its turn to leave.
    private bool holdingInBay;
    // Clear aisle needed before backing, and the stop line other cars keep.
    private const float ReverseClearAlong = 12f;
    private const float ReverseClearAcross = 20f;
    private const float ReverserYieldAhead = 12f;
    private const float ReverserYieldSide = 6f;
    private const float ReverserStopGap = 7f;
    // Past the lot mouth (x): a leaving car crosses the arrival lane until
    // MouthClear while it changes into the outbound lane; an arriving car
    // waits at MouthStop, its nose still short of that crossing.
    private const float MouthClear = 11f;
    private const float MouthStop = 14f;
    private bool waitingAtLotMouth;

    public bool IsPedestrianClearForYield(Vector3 pedestrianPosition)
    {
        if (!IsDriving || !gameObject.activeInHierarchy)
        {
            return true;
        }

        Vector3 direction = Vector3.ProjectOnPlane(
            drivingReverse ? -transform.forward : transform.forward, Vector3.up);
        if (direction.sqrMagnitude < 0.01f)
        {
            return true;
        }

        direction.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, direction).normalized;
        Vector3 relative = Vector3.ProjectOnPlane(
            pedestrianPosition - transform.position, Vector3.up);
        float ahead = Vector3.Dot(relative, direction);
        float lateral = Mathf.Abs(Vector3.Dot(relative, right));
        return ahead < -1.6f || lateral > ForwardSensorHalfWidth + 1.15f;
    }

    private int CountIncomingTraffic()
    {
        int count = 0;
        for (int i = activeGroundTraffic.Count - 1; i >= 0; i--)
        {
            GymVisitorVehicle other = activeGroundTraffic[i];
            if (other == null)
            {
                activeGroundTraffic.RemoveAt(i);
            }
            else if (other != this && other.IsDriving && other.drivingIntoParking)
            {
                count++;
            }
        }
        return count;
    }

    private int CountOutgoingTraffic()
    {
        int count = 0;
        for (int i = activeGroundTraffic.Count - 1; i >= 0; i--)
        {
            GymVisitorVehicle other = activeGroundTraffic[i];
            if (other == null)
            {
                activeGroundTraffic.RemoveAt(i);
            }
            else if (other != this && other.IsDriving && !other.drivingIntoParking)
            {
                count++;
            }
        }
        return count;
    }

    private IEnumerator DriveRoute(
        List<Vector3>[] legs, bool firstLegReverse, bool park, Action done,
        float releaseDelay = 0f)
    {
        if (!IsCloud && !activeGroundTraffic.Contains(this))
            activeGroundTraffic.Add(this);
        if (park && !firstLegReverse && legs[0].Count > 1)
        {
            // A freshly spawned vehicle starts aligned with its first leg.
            Vector3 firstLeg = Vector3.ProjectOnPlane(legs[0][1] - legs[0][0], Vector3.up);
            if (firstLeg.sqrMagnitude > 0.01f)
            {
                transform.rotation = Quaternion.LookRotation(firstLeg, Vector3.up);
            }
        }
        travelDirection = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        if (firstLegReverse) travelDirection = -travelDirection;
        if (releaseDelay > 0f)
        {
            currentDriveSpeed = 0f;
            SetEngineDriving(false);
            holdingInBay = true;
            yield return new WaitForSeconds(releaseDelay);
        }
        SetEngineDriving(true);
        currentDriveSpeed = 0f;
        bool reverse = firstLegReverse;
        for (int i = 0; i < legs.Length; i++)
        {
            bool lastLeg = i == legs.Length - 1;
#if UNITY_EDITOR
            currentRouteWaypointIndex = i;
            currentRouteTarget = legs[i][legs[i].Count - 1];
#endif
            bool leavingBay = !park && i == 0;
            if (!IsCloud && !IsBus && (leavingBay || reverse))
            {
                currentDriveSpeed = 0f;
                holdingInBay = leavingBay;
                while (!RaceSkip && !IsAisleClear(leavingBay)) yield return null;
            }
            holdingInBay = false;
            yield return FollowPath(
                legs[i], reverse, park || !lastLeg, park, reverse ? ReverseSpeed : DriveSpeed);
            if (!lastLeg)
            {
                currentDriveSpeed = 0f;
                yield return new WaitForSeconds(GearChangePause);
            }
            reverse = !reverse;
        }
        if (park && IsBus)
        {
            transform.rotation = ParkedRotation;
        }
        SetEngineDriving(false);
        activeGroundTraffic.Remove(this);
        IsYieldingToPedestrian = false;
        IsParked = park;
        driveRoutine = null;
        if (!park) HasCompletedDeparture = true;
        if (!park)
        {
            if (IsBus)
            {
                // Keep both preview and dynamic bus hidden behind the corner.
                // The preview must not reappear at the stop until the next
                // pickup cycle explicitly drives a bus back in.
                GymRoadsideBusStop.SetDavieDynamicBusActive(true);
            }
            gameObject.SetActive(false);
        }
        done?.Invoke();
        Debug.Log($"GYMCHAOS_VEHICLE_{(park ? "PARKED" : "DEPARTED")} identity={identity}", this);
    }

    // Drivers and riders keep their body colliders (so they can be hit), but
    // whoever sits in a car is that car, not someone on foot in front of one.
    private bool IsOccupant(Collider collider)
    {
        EnemyFighter fighter = collider != null ? collider.GetComponentInParent<EnemyFighter>() : null;
        return fighter != null &&
            (fighter.IsSeatedInVehicle || fighter == mountedRider ||
             (driverSeat != null && fighter == driverSeat.Driver));
    }

    private bool IsPerson(Collider collider)
    {
        return collider != null && !collider.transform.IsChildOf(transform) && !IsOccupant(collider) &&
            (collider.GetComponentInParent<PlayerMovement>() != null ||
             collider.GetComponentInParent<EnemyFighter>() != null ||
             collider.GetComponentInParent<GymVisitorAgent>() != null);
    }

    private float TrafficClearance(
        Vector3 direction, float waypointDistance, out bool pedestrianAhead)
    {
        pedestrianAhead = false;
        lastTrafficBlocker = "none";
        lastTrafficClearanceSource = "none";
        float convoyClearance = SameDirectionConvoyClearance(
            direction, out string convoyBlocker);
        float mouthClearance = LotMouthClearance(out string mouthBlocker);
        if (mouthClearance < convoyClearance)
        {
            convoyClearance = mouthClearance;
            convoyBlocker = mouthBlocker;
            lastTrafficBlocker = mouthBlocker;
        }
        if (convoyClearance <= 0.01f)
        {
            lastTrafficBlocker = convoyBlocker;
            lastTrafficClearanceSource = "convoy:" + convoyBlocker;
            return 0f;
        }
        BoxCollider bodyCollider = GetComponent<BoxCollider>();
        float frontExtent = 1.7f;
        if (bodyCollider != null)
        {
            frontExtent = GetColliderExtentAlong(bodyCollider, direction);
        }
        // Start sensing just beyond the physical nose. A box centred on the
        // vehicle also covered neighbouring parking bays during a turn and
        // incorrectly treated a side-by-side parked car as one in this lane.
        Vector3 right = Vector3.Cross(Vector3.up, direction).normalized;
        Vector3 bumperCenter = transform.position +
            direction * (frontExtent * 0.55f) + Vector3.up * 0.9f;
        Vector3 bumperHalf = new Vector3(
            ForwardSensorHalfWidth, 0.78f, frontExtent * 0.55f + 0.16f);
        Quaternion orientation = Quaternion.LookRotation(direction, Vector3.up);
        int bumperCount = Physics.OverlapBoxNonAlloc(
            bumperCenter, bumperHalf, nearPeople, orientation,
            ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < bumperCount; i++)
        {
            Collider hit = nearPeople[i];
            if (IsAdjacentBusBayStop(hit)) continue;
            if (!IsTrafficObstacle(hit) ||
                ShouldIgnoreStaticObstacle(
                    hit, direction, waypointDistance, frontExtent)) continue;
            Vector3 relative = hit.bounds.center - transform.position;
            float ahead = Vector3.Dot(relative, direction);
            float lateral = Mathf.Abs(Vector3.Dot(relative, right));
            Vector3 hitExtents = hit.bounds.extents;
            float obstacleHalfWidth = Mathf.Abs(right.x) * hitExtents.x +
                Mathf.Abs(right.z) * hitExtents.z;
            if (ahead <= 0.08f ||
                lateral > ForwardSensorHalfWidth + obstacleHalfWidth * 0.65f)
                continue;
            pedestrianAhead |= IsPerson(hit);
            RequestPedestrianYield(hit, direction);
            lastTrafficBlocker = hit.name;
            lastTrafficClearanceSource = "bumper:" + hit.name;
            return 0f;
        }

        Vector3 center = transform.position + direction * (frontExtent + 0.18f) +
            Vector3.up * 0.9f;
        Vector3 half = new Vector3(ForwardSensorHalfWidth, 0.78f, 0.42f);
        int overlapCount = Physics.OverlapBoxNonAlloc(center, half, nearPeople,
            orientation, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < overlapCount; i++)
        {
            Collider hit = nearPeople[i];
            if (IsAdjacentBusBayStop(hit)) continue;
            if (!IsTrafficObstacle(hit) ||
                ShouldIgnoreStaticObstacle(
                    hit, direction, waypointDistance, frontExtent)) continue;
            pedestrianAhead |= IsPerson(hit);
            RequestPedestrianYield(hit, direction);
            lastTrafficBlocker = hit.name;
            lastTrafficClearanceSource = "overlap:" + hit.name;
            return 0f;
        }
        float distance = Mathf.Lerp(ForwardSensorMinimumDistance, ForwardSensorMaximumDistance,
            Mathf.Clamp01(currentDriveSpeed / DriveSpeed));
        int count = Physics.BoxCastNonAlloc(center, half, direction, roadHits,
            orientation, distance, ~0, QueryTriggerInteraction.Ignore);
        float clearance = convoyClearance;
        for (int i = 0; i < count; i++)
        {
            Collider hit = roadHits[i].collider;
            if (IsAdjacentBusBayStop(hit)) continue;
            if (!IsTrafficObstacle(hit) ||
                ShouldIgnoreStaticObstacle(
                    hit, direction, waypointDistance, frontExtent)) continue;
            pedestrianAhead |= IsPerson(hit);
            bool pedestrianYielded = RequestPedestrianYield(hit, direction);
            if (pedestrianYielded)
            {
                clearance = 0f;
                lastTrafficBlocker = hit.name;
                lastTrafficClearanceSource = "boxcast-pedestrian:" + hit.name;
                continue;
            }
            if (roadHits[i].distance < clearance)
            {
                clearance = roadHits[i].distance;
                lastTrafficBlocker = hit.name;
                lastTrafficClearanceSource = "boxcast:" + hit.name;
            }
        }
        float crossingClearance = PredictCrossingPedestrianClearance(direction);
        if (crossingClearance < clearance)
        {
            pedestrianAhead = true;
            clearance = crossingClearance;
            lastTrafficBlocker = "crossing pedestrian";
            lastTrafficClearanceSource = "crossing pedestrian";
        }
        if (lastTrafficClearanceSource == "none")
        {
            lastTrafficClearanceSource = "clear";
        }
        return clearance;
    }

    private bool ShouldIgnoreStaticObstacle(
        Collider collider, Vector3 direction, float waypointDistance,
        float vehicleFrontExtent)
    {
        if (collider == null ||
            IsPerson(collider))
        {
            return false;
        }
        if (collider.GetComponentInParent<GymVisitorVehicle>() != null)
        {
            return true;
        }
        // Authored routes are laid out clear of walls and fences (the bus and
        // manoeuvre verifiers check it); while the nose sweeps through a curve
        // the car must not brake for a fence the path turns away from.
        // Anything with a body (police car, dropped props) can move onto the
        // route, so cars still stop for it. The bus keeps ignoring all.
        if (followingAuthoredPath &&
            (UsesRoadsideBusRoute || collider.attachedRigidbody == null))
        {
            return true;
        }

        Vector3 relative = Vector3.ProjectOnPlane(
            collider.bounds.center - transform.position, Vector3.up);
        float ahead = Vector3.Dot(relative, direction);
        float obstacleHalfLength = Mathf.Abs(direction.x) *
                collider.bounds.extents.x +
            Mathf.Abs(direction.z) * collider.bounds.extents.z;
        float vehicleCollisionDistance = ahead -
            obstacleHalfLength - vehicleFrontExtent;
        Vector3 right = Vector3.Cross(Vector3.up, direction).normalized;
        BoxCollider bodyCollider = GetComponent<BoxCollider>();
        float vehicleHalfWidth = bodyCollider != null
            ? GetColliderExtentAlong(bodyCollider, right)
            : ForwardSensorHalfWidth;
        float obstacleHalfWidth = Mathf.Abs(right.x) *
                collider.bounds.extents.x +
            Mathf.Abs(right.z) * collider.bounds.extents.z;
        float lateral = Mathf.Abs(Vector3.Dot(relative, right));
        if (lateral > vehicleHalfWidth + obstacleHalfWidth + 0.08f ||
            ahead + obstacleHalfLength < -0.15f)
        {
            return true;
        }

        return waypointDistance < ForwardSensorMaximumDistance &&
            vehicleCollisionDistance > waypointDistance + 0.15f;
    }

    private float PredictCrossingPedestrianClearance(Vector3 forward)
    {
        Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
        int count = Physics.OverlapSphereNonAlloc(
            transform.position + forward * 1.7f + Vector3.up * 0.9f,
            2.25f, nearPeople, ~0, QueryTriggerInteraction.Ignore);
        float clearance = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            Collider candidate = nearPeople[i];
            if (!IsPerson(candidate)) continue;
            Vector3 relative = candidate.bounds.center - transform.position;
            float ahead = Vector3.Dot(relative, forward);
            float lateral = Vector3.Dot(relative, right);
            if (ahead < 0.15f || ahead > 3.7f || Mathf.Abs(lateral) > 1.75f)
                continue;
            Rigidbody personBody = candidate.GetComponentInParent<Rigidbody>();
            float lateralSpeed = personBody != null
                ? Vector3.Dot(personBody.linearVelocity, right)
                : 0f;
            float predictedLateral = lateral + lateralSpeed * CrossingPredictionSeconds;
            if (Mathf.Abs(lateral) <= 1.05f || Mathf.Abs(predictedLateral) <= 1.05f)
            {
                bool pedestrianYielded = RequestPedestrianYield(candidate, forward);
                float candidateClearance = pedestrianYielded
                    ? 0f
                    : Mathf.Max(0f, ahead - 0.55f);
                clearance = Mathf.Min(clearance, candidateClearance);
            }
        }
        return clearance;
    }

    private bool RequestPedestrianYield(Collider hit, Vector3 direction)
    {
        if (hit == null || !IsPerson(hit))
        {
            return false;
        }

        GymVisitorAgent agent = hit.GetComponentInParent<GymVisitorAgent>();
        return agent != null && agent.RequestVehicleYield(this, direction);
    }

    // How far an arriving car may still drive while another is on its way out.
    private float LotMouthClearance(out string blocker)
    {
        blocker = "none";
        waitingAtLotMouth = false;
        if (!drivingIntoParking || IsBus) return float.PositiveInfinity;
        float mouth = GymOutdoorBuilder.ParkingBounds.max.x;
        float room = transform.position.x - (mouth + MouthStop);
        if (room < 0f) return float.PositiveInfinity;
        foreach (GymVisitorVehicle other in activeGroundTraffic)
        {
            if (other == null || other == this || !other.IsDriving || other.IsBus ||
                other.drivingIntoParking || other.holdingInBay ||
                other.transform.position.x > mouth + MouthClear) continue;
            waitingAtLotMouth = room < 1f;
            blocker = other.name;
            return room;
        }
        return float.PositiveInfinity;
    }

    // A car leaving its bay waits for every moving car nearby and for every car
    // still on its way in; a car backing in already holds its followers, so it
    // waits only for departing ones.
    private bool IsAisleClear(bool leavingBay)
    {
        foreach (GymVisitorVehicle other in activeGroundTraffic)
        {
            if (other == null || other == this || !other.IsDriving || other.holdingInBay ||
                (!leavingBay && other.drivingIntoParking)) continue;
            // Along the aisle (x) and across it from bay row to bay row (z):
            // cars from opposite rows meet in the middle.
            Vector3 offset = other.transform.position - transform.position;
            // The road is toward +x: an arrival out there still has to pass.
            if (leavingBay && other.drivingIntoParking && !other.IsBus &&
                offset.x > -ReverseClearAlong) return false;
            if (Mathf.Abs(offset.x) < ReverseClearAlong &&
                Mathf.Abs(offset.z) < ReverseClearAcross) return false;
        }
        return true;
    }

    private float SameDirectionConvoyClearance(
        Vector3 direction, out string blocker)
    {
        blocker = "none";
        float clearance = float.PositiveInfinity;
        direction = Vector3.ProjectOnPlane(direction, Vector3.up);
        if (direction.sqrMagnitude < 0.01f)
        {
            return clearance;
        }
        direction.Normalize();
        // A car backing into or out of its bay has the right of way; the
        // cars behind it keep back far enough for its swing.
        if (drivingReverse)
        {
            return clearance;
        }
        Vector3 right = Vector3.Cross(Vector3.up, direction).normalized;
        for (int i = activeGroundTraffic.Count - 1; i >= 0; i--)
        {
            GymVisitorVehicle other = activeGroundTraffic[i];
            if (other == null)
            {
                activeGroundTraffic.RemoveAt(i);
                continue;
            }
            if (other == this || !other.IsDriving || other.holdingInBay ||
                (!other.drivingReverse && other.drivingIntoParking != drivingIntoParking))
                continue;
            Vector3 relative = Vector3.ProjectOnPlane(
                other.transform.position - transform.position, Vector3.up);
            float ahead = Vector3.Dot(relative, direction);
            float lateral = Mathf.Abs(Vector3.Dot(relative, right));
            if (other.drivingReverse && ahead > 0.05f && ahead < ReverserYieldAhead &&
                lateral < ReverserYieldSide)
            {
                // Everyone ahead of a backing car stops short of its swing.
                float stop = Mathf.Max(0f, ahead - ReverserStopGap);
                if (stop < clearance)
                {
                    clearance = stop;
                    blocker = other.name;
                }
                continue;
            }
            if (other.drivingIntoParking != drivingIntoParking) continue;
            float otherHalfWidth = other.IsBus ? 1.45f : 1.05f;
            if (ahead <= 0.05f || lateral > ForwardSensorHalfWidth +
                otherHalfWidth * 0.8f)
            {
                continue;
            }
            float requiredGap = Mathf.Max(
                4.5f,
                GetForwardExtent(direction) +
                other.GetForwardExtent(direction) + 0.45f);
            if (other.parksReversed && other.drivingIntoParking)
            {
                requiredGap += CarPathTurnRadius + 2f;
            }
            float candidate = Mathf.Max(0f, ahead - requiredGap);
            if (candidate < clearance)
            {
                clearance = candidate;
                blocker = other.name;
            }
        }
        return clearance;
    }

    private float GetColliderExtentAlong(
        BoxCollider bodyCollider, Vector3 direction)
    {
        if (bodyCollider == null || direction.sqrMagnitude < 0.0001f)
        {
            return 0f;
        }

        direction.Normalize();
        Transform colliderTransform = bodyCollider.transform;
        Vector3 halfSize = new Vector3(
            bodyCollider.size.x * Mathf.Abs(colliderTransform.lossyScale.x) *
                0.5f,
            bodyCollider.size.y * Mathf.Abs(colliderTransform.lossyScale.y) *
                0.5f,
            bodyCollider.size.z * Mathf.Abs(colliderTransform.lossyScale.z) *
                0.5f);
        return Mathf.Abs(Vector3.Dot(direction, colliderTransform.right)) *
                halfSize.x +
            Mathf.Abs(Vector3.Dot(direction, colliderTransform.up)) *
                halfSize.y +
            Mathf.Abs(Vector3.Dot(direction, colliderTransform.forward)) *
                halfSize.z;
    }

    private float GetForwardExtent(Vector3 direction)
    {
        BoxCollider bodyCollider = GetComponent<BoxCollider>();
        if (bodyCollider == null)
        {
            return IsBus ? DavieBusTargetLength * 0.5f : 1.7f * S;
        }
        return GetColliderExtentAlong(bodyCollider, direction);
    }

    private bool IsAdjacentBusBayStop(Collider collider)
    {
        if (collider == null || !GymRoadsideBusStop.IsBuilt)
        {
            return false;
        }

        GymVisitorVehicle bus = collider.GetComponentInParent<GymVisitorVehicle>();
        bool parkedBus = bus != null && bus.IsBus && bus.IsParked;
        bool previewBus = false;
        for (Transform current = collider.transform; current != null;
            current = current.parent)
        {
            if (current.name == "Davie Bus - Temporary Roadside Stop")
            {
                previewBus = true;
                break;
            }
        }
        if (!parkedBus && !previewBus)
        {
            return false;
        }

        Bounds busBounds = collider.bounds;
        if (busBounds.center.x < GymRoadsideBusStop.BusBayStartX - 0.75f ||
            busBounds.center.x > GymRoadsideBusStop.BusBayEndX + 0.75f ||
            busBounds.center.z < GymRoadsideBusStop.BusBayRoadEdgeZ)
        {
            return false;
        }

        // The bus is parked beyond the normal road edge. A car still on the
        // normal lane should not brake for the adjacent pull-off; once a
        // vehicle is actually in the bay envelope, normal obstacle handling
        // applies again.
        return transform.position.z <= GymRoadsideBusStop.BusBayRoadEdgeZ + 0.65f;
    }

    private bool IsTrafficObstacle(Collider collider)
    {
        if (collider == null || collider.isTrigger ||
            collider.transform.IsChildOf(transform) || IsOccupant(collider))
        {
            return false;
        }
        if (IsPerson(collider) ||
            collider.GetComponentInParent<GymVisitorVehicle>() != null)
        {
            return true;
        }

        // Ground, paint and the correctly placed wheel stop are route
        // surfaces. Anything rising into the vehicle body (walls, foliage,
        // lamps, props) remains a real blocker.
        if (collider.bounds.max.y <= transform.position.y + 0.38f)
        {
            return false;
        }
        string lowerName = collider.name.ToLowerInvariant();
        if (lowerName == "outdoor boundary - path outer" ||
            lowerName == "player road access blocker")
        {
            return false;
        }
        return !lowerName.Contains("vehicle road") &&
            !lowerName.Contains("parking lot") &&
            !lowerName.Contains("parking aisle") &&
            !lowerName.Contains("parking line") &&
            !lowerName.Contains("road center line") &&
            !lowerName.Contains("road shoulder") &&
            !lowerName.Contains("courtyard foundation") &&
            !lowerName.Contains("wheel stop");
    }

    private void UpdateHorn(bool blocked)
    {
        if (!blocked)
        {
            blockedSince = -1f;
            return;
        }

        if (!IsPlayerOutsideForAudio())
        {
            blockedSince = -1f;
            UpdateVehicleAudioAudibility();
            return;
        }

        if (blockedSince < 0f) blockedSince = Time.time;
        if (Time.time - blockedSince < 0.35f || Time.time < nextHornTime) return;
        nextHornTime = Time.time + 2.5f;
        if (horn == null)
        {
            horn = gameObject.AddComponent<AudioSource>();
            horn.playOnAwake = false; horn.spatialBlend = 1f;
            horn.rolloffMode = AudioRolloffMode.Logarithmic;
            horn.minDistance = 3f; horn.maxDistance = 35f; horn.volume = 0.3f;
            horn.mute = true;
            const int rate = 22050;
            float[] samples = new float[(int)(rate * 0.32f)];
            for (int i = 0; i < samples.Length; i++)
            {
                float t = i / (float)rate;
                float envelope = Mathf.Min(t * 80f, 1f) * Mathf.Clamp01((0.32f - t) * 35f);
                samples[i] = envelope * (Mathf.Sin(t * 440f * 2f * Mathf.PI) +
                    Mathf.Sin(t * 554f * 2f * Mathf.PI)) * 0.35f;
            }
            hornClip = AudioClip.Create("Vehicle warning horn", samples.Length, 1, rate, false);
            hornClip.SetData(samples, 0);
        }
        hornPlayCount++;
        horn.mute = false;
        horn.PlayOneShot(hornClip);
    }

    private void OnDestroy()
    {
        all.Remove(this);
        if (hornClip != null) Destroy(hornClip);
    }

    private void Awake() => all.Add(this);

    private void OnDisable()
    {
        followingAuthoredPath = false;
        activeGroundTraffic.Remove(this);
    }

    private void Update()
    {
        if (engine != null || horn != null) UpdateVehicleAudioAudibility();
    }

    private void UpdateEngineAudibility()
    {
        UpdateVehicleAudioAudibility();
    }

    private bool IsPlayerOutsideForAudio()
    {
        if (player == null)
        {
            player = FindAnyObjectByType<PlayerMovement>();
        }

        // The protein.com store is as closed as the gym: no traffic inside.
        return player != null &&
            GymOutdoorBuilder.IsPlayerOutsideGym(player.transform.position) &&
            !GymProteinStoreEnvironment.IsInsideStore(player.transform.position);
    }

    private void UpdateVehicleAudioAudibility()
    {
        bool outside = IsPlayerOutsideForAudio();
        bool audibleDrivingState = IsDriving && !IsParked &&
            !waitingForBusTurnaround && gameObject.activeInHierarchy;
        if (engine != null)
        {
            RefreshEngineClip(engine, IsCloud);
            // Inside the gym the loop is muted; driving state fades it in
            // and out (start/leave bay, park, despawn).
            engine.mute = !outside;
            if (engineFader != null)
            {
                engineFader.SetDriving(audibleDrivingState);
            }
        }

        if (horn != null)
        {
            horn.mute = !outside;
            if (!outside && horn.isPlaying)
            {
                horn.Stop();
            }
        }
    }

    private void ConfigureRoute(int slot)
    {
        Bounds parking = GymOutdoorBuilder.ParkingBounds;
        float floorY = parking.center.y + RouteHeightAboveFloor;
        if (IsBus && GymRoadsideBusStop.IsBuilt)
        {
            ConfigureDavieBusRoute(floorY);
            return;
        }

        int normalizedSlot = Mathf.Abs(slot) % 6;
        int bayCount = Mathf.Max(1, GymOutdoorBuilder.ParkingBayCount);
        // Spread the six lifecycle slots across the generated bays while
        // using the exact same center calculation as the painted lines.
        int column = Mathf.Clamp(
            Mathf.FloorToInt((normalizedSlot + 0.5f) * bayCount / 6f),
            0, bayCount - 1);
        float x = GymOutdoorBuilder.GetParkingBayCenterX(column);
        float rowSign = normalizedSlot % 2 == 0 ? -1f : 1f;
        // One bay per row (slots 1 and 4) is backed into. Those bays never
        // sit at the lot's west end, where there is no room to swing past.
        parksReversed = !IsCloud && !IsBus && normalizedSlot % 3 == 1;
        parkingPoint = new Vector3(
            x, floorY, GymOutdoorBuilder.GetParkingStallCenterZ(rowSign));
        aislePoint = new Vector3(x, floorY, parking.center.z);
        if (!IsCloud)
        {
            // Cars are drawn CarSizeBoost longer than the bay layout: park
            // that extra half length toward the aisle, off the back boundary.
            float extraHalf = 4.0f * S * (GymOutdoorBuilder.CarSizeBoost - 1f) * 0.5f;
            parkingPoint.z += Mathf.Sign(aislePoint.z - parkingPoint.z) * extraHalf;
        }
        junctionPoint = GymOutdoorBuilder.VehicleRoadJunctionPoint;
        junctionPoint.y = floorY;
        roadTurnPoint = GymOutdoorBuilder.VehicleRoadTurnPoint;
        roadTurnPoint.y = floorY;
        roadPoint = GymOutdoorBuilder.VehicleRoadSpawnPoint;
        if (IsCloud)
        {
            float side = parkingPoint.z >= parking.center.z ? 1f : -1f;
            roadPoint = parkingPoint + new Vector3(72f, 34f, side * 58f);
        }
        else
        {
            junctionPoint = GymOutdoorBuilder.VehicleArrivalRoadJunctionPoint;
            roadTurnPoint = GymOutdoorBuilder.VehicleArrivalRoadTurnPoint;
            roadPoint = GymOutdoorBuilder.VehicleArrivalRoadSpawnPoint;
            departureJunctionPoint = GymOutdoorBuilder.VehicleDepartureRoadJunctionPoint;
            departureRoadTurnPoint = GymOutdoorBuilder.VehicleDepartureRoadTurnPoint;
            departureRoadPoint = GymOutdoorBuilder.VehicleDepartureRoadSpawnPoint;
            roadPoint.y = floorY;
            departureJunctionPoint.y = floorY;
            departureRoadTurnPoint.y = floorY;
            departureRoadPoint.y = floorY;
        }
    }

    private void ConfigureDavieBusRoute(float fallbackFloorY)
    {
        float busFloorY = GymRoadsideBusStop.DavieBusCenterPoint.y;
        if (Mathf.Abs(busFloorY) < 0.001f)
        {
            busFloorY = fallbackFloorY;
        }

        parkingPoint = GymRoadsideBusStop.DavieBusCenterPoint;
        parkingPoint.y = busFloorY;
        aislePoint = GymRoadsideBusStop.DavieBusPedestrianExitPoint;
        aislePoint.y = busFloorY;
        junctionPoint = GymRoadsideBusStop.DavieBusArrivalApproachPoint;
        junctionPoint.y = busFloorY;
        busBayEntryPoint = GymRoadsideBusStop.DavieBusBayEntryPoint;
        busBayEntryPoint.y = busFloorY;
        busBayParkingTurnPoint = GymRoadsideBusStop.DavieBusBayParkingTurnPoint;
        busBayParkingTurnPoint.y = busFloorY;
        roadTurnPoint = GymOutdoorBuilder.VehicleArrivalRoadTurnPoint;
        roadTurnPoint.y = busFloorY;
        roadPoint = GymOutdoorBuilder.VehicleArrivalRoadSpawnPoint;
        roadPoint.y = busFloorY;
        busDepartureApproachPoint =
            GymRoadsideBusStop.DavieBusTurnaroundStartPoint;
        busDepartureApproachPoint.y = busFloorY;
        departureJunctionPoint = GymOutdoorBuilder.VehicleDepartureRoadJunctionPoint;
        departureJunctionPoint.y = busFloorY;
        departureRoadTurnPoint = GymOutdoorBuilder.VehicleDepartureRoadTurnPoint;
        departureRoadTurnPoint.y = busFloorY;
        departureRoadPoint = GymOutdoorBuilder.VehicleDepartureRoadSpawnPoint;
        departureRoadPoint.y = busFloorY;
    }

    private Quaternion ParkedRotation => Quaternion.LookRotation(
        IsBus && GymRoadsideBusStop.IsBuilt
            ? GymRoadsideBusStop.DavieBusRotation * Vector3.forward
            : (parkingPoint.z >= aislePoint.z) != parksReversed ? Vector3.forward : Vector3.back,
        Vector3.up);

    private void FitVisual(
        GameObject visual, float targetLength, bool centerHorizontally = false)
    {
        Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return;
        Bounds bounds = GymShared.CombinedBounds(renderers);
        float largestHorizontal = Mathf.Max(bounds.size.x, bounds.size.z);
        if (largestHorizontal > 0.001f)
        {
            visual.transform.localScale *= targetLength / largestHorizontal;
        }
        Physics.SyncTransforms();
        bounds = GymShared.CombinedBounds(renderers);
        if (centerHorizontally)
        {
            Vector3 horizontalOffset = new Vector3(
                transform.position.x - bounds.center.x,
                0f,
                transform.position.z - bounds.center.z);
            visual.transform.position += horizontalOffset;
            Physics.SyncTransforms();
            bounds = GymShared.CombinedBounds(renderers);
        }
        // Relative to the vehicle root: the old absolute y=0 target left the
        // body floating above the lowered asphalt.
        float groundY = transform.position.y - RouteHeightAboveFloor - TyreContactSink;
        visual.transform.position += Vector3.up * (groundY - bounds.min.y);
    }

    // The roadside bus route already runs on the asphalt top; every other
    // ground route is lifted by RouteHeightAboveFloor.
    private float VisualSupportY => (IsBus && UsesRoadsideBusRoute
        ? parkingPoint.y
        : parkingPoint.y - RouteHeightAboveFloor) - TyreContactSink;

    // Cloud top heights on a grid in vehicle space (max vertex height per
    // cell), so Goku's soles can rest on the cloud's uneven top.
    private const float CloudCell = 0.1f;
    private float[,] cloudTop;
    private Vector2 cloudTopMin;

    private void CreateRiderAnchor(GameObject visual)
    {
        Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return;
        Bounds bounds = GymShared.CombinedBounds(renderers);
        BuildCloudTop(visual);
        AddCloudSurface(visual);
        riderAnchor = new GameObject("Goku Rider Anchor").transform;
        riderAnchor.SetParent(transform, true);
        riderAnchor.rotation = transform.rotation;
        riderAnchor.position = new Vector3(bounds.center.x, bounds.max.y + 0.04f, bounds.center.z);
        if (cloudTop == null)
        {
            return;
        }
        // The cloud flies broadside: its puffy body is one half of its local
        // x extent, the tail the other. Goku stands over the middle of the
        // body (feet spread along x), on the cloud's height under his feet.
        float halfLength = (cloudTop.GetLength(0) - 1) * CloudCell * 0.5f;
        Vector3 localCenter = new Vector3(
            cloudTopMin.x + halfLength, 0f,
            cloudTopMin.y + (cloudTop.GetLength(1) - 1) * CloudCell * 0.5f);
        float plus = CloudLocalTop(localCenter.x + halfLength * 0.5f, localCenter.z);
        float minus = CloudLocalTop(localCenter.x - halfLength * 0.5f, localCenter.z);
        float bodySide = (float.IsNaN(minus) ? float.MinValue : minus) >
            (float.IsNaN(plus) ? float.MinValue : plus) ? -1f : 1f;
        float standX = localCenter.x + bodySide * halfLength * 0.45f;
        float footSpread = 0.56f;
        float footY = (CloudLocalTop(standX - footSpread, localCenter.z) + CloudLocalTop(standX + footSpread, localCenter.z)) * 0.5f;
        if (float.IsNaN(footY))
        {
            footY = float.IsNaN(plus) ? minus : float.IsNaN(minus) ? plus : Mathf.Max(plus, minus);
        }
        if (float.IsNaN(footY))
        {
            Debug.LogWarning("GYMCHAOS_GOKU_CLOUD_ANCHOR_FALLBACK no cloud top under the stance", this);
            return;
        }
        riderAnchor.localPosition = new Vector3(standX, footY, localCenter.z);
        Debug.Log($"GYMCHAOS_GOKU_CLOUD_ANCHOR local={riderAnchor.localPosition} bodySide={bodySide} plus={plus} minus={minus} footY={footY} half={halfLength} center={localCenter}", this);
    }

    private void BuildCloudTop(GameObject visual)
    {
        MeshFilter[] filters = visual.GetComponentsInChildren<MeshFilter>(true);
        Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
        Vector2 max = new Vector2(float.MinValue, float.MinValue);
        var points = new System.Collections.Generic.List<Vector3>();
        foreach (MeshFilter filter in filters)
        {
            if (filter.sharedMesh == null || !filter.sharedMesh.isReadable) continue;
            Vector3[] vertices = filter.sharedMesh.vertices;
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 local = transform.InverseTransformPoint(filter.transform.TransformPoint(vertices[i]));
                points.Add(local);
                min = Vector2.Min(min, new Vector2(local.x, local.z));
                max = Vector2.Max(max, new Vector2(local.x, local.z));
            }
        }
        if (points.Count == 0) return;
        int nx = Mathf.CeilToInt((max.x - min.x) / CloudCell) + 1;
        int nz = Mathf.CeilToInt((max.y - min.y) / CloudCell) + 1;
        float[,] top = new float[nx, nz];
        for (int x = 0; x < nx; x++)
            for (int z = 0; z < nz; z++)
                top[x, z] = float.NaN;
        foreach (Vector3 p in points)
        {
            int x = Mathf.Clamp((int)((p.x - min.x) / CloudCell), 0, nx - 1);
            int z = Mathf.Clamp((int)((p.z - min.y) / CloudCell), 0, nz - 1);
            if (float.IsNaN(top[x, z]) || p.y > top[x, z]) top[x, z] = p.y;
        }
        cloudTop = top;
        cloudTopMin = min;
        int filled = 0;
        foreach (float h in top) if (!float.IsNaN(h)) filled++;
        Debug.Log($"GYMCHAOS_GOKU_CLOUD_TOP filters={filters.Length} points={points.Count} grid={nx}x{nz} filled={filled} min={min} max={max} center={top[nx / 2, nz / 2]}", this);
    }

    // Highest cloud point within two cells of (x, z) in vehicle space.
    private float CloudLocalTop(float x, float z)
    {
        if (cloudTop == null) return float.NaN;
        int cx = (int)((x - cloudTopMin.x) / CloudCell);
        int cz = (int)((z - cloudTopMin.y) / CloudCell);
        float best = float.NaN;
        for (int dx = -2; dx <= 2; dx++)
        {
            for (int dz = -2; dz <= 2; dz++)
            {
                int ix = cx + dx, iz = cz + dz;
                if (ix < 0 || iz < 0 || ix >= cloudTop.GetLength(0) || iz >= cloudTop.GetLength(1)) continue;
                float h = cloudTop[ix, iz];
                if (!float.IsNaN(h) && (float.IsNaN(best) || h > best)) best = h;
            }
        }
        return best;
    }

    // The cloud's exact top for Goku's soles: a mesh collider on its own
    // layer that collides with nothing, used only by CloudSurfaceY rays.
    // (The grid above only places the rider anchor; its cells are coarse.)
    public const int CloudSurfaceLayer = 25;
    private static bool cloudSurfaceLayerIsolated;

    private void AddCloudSurface(GameObject visual)
    {
        if (!cloudSurfaceLayerIsolated)
        {
            for (int layer = 0; layer < 32; layer++)
            {
                Physics.IgnoreLayerCollision(CloudSurfaceLayer, layer, true);
            }
            cloudSurfaceLayerIsolated = true;
        }
        foreach (MeshFilter filter in visual.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null || !filter.sharedMesh.isReadable) continue;
            GameObject surface = new GameObject("Cloud Surface") { layer = CloudSurfaceLayer };
            surface.transform.SetParent(filter.transform, false);
            surface.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;
        }
    }

    /// <summary>World height of the cloud's top under <paramref name="world"/> (NaN off the cloud).</summary>
    public float CloudSurfaceY(Vector3 world)
    {
        if (this == null)
        {
            return float.NaN;
        }
        // The cloud moves in Update; its colliders follow only on sync.
        if (cloudSurfaceSyncFrame != Time.frameCount)
        {
            cloudSurfaceSyncFrame = Time.frameCount;
            Physics.SyncTransforms();
        }
        Vector3 from = new Vector3(world.x, world.y + 3f, world.z);
        int count = Physics.RaycastNonAlloc(from, Vector3.down, cloudSurfaceHits, 8f,
            1 << CloudSurfaceLayer, QueryTriggerInteraction.Ignore);
        float best = float.NaN;
        for (int i = 0; i < count; i++)
        {
            if (cloudSurfaceHits[i].collider.transform.IsChildOf(transform) &&
                (float.IsNaN(best) || cloudSurfaceHits[i].point.y > best))
            {
                best = cloudSurfaceHits[i].point.y;
            }
        }
        return best;
    }

    private readonly RaycastHit[] cloudSurfaceHits = new RaycastHit[8];
    private static int cloudSurfaceSyncFrame = -1;

    private void ApplyOriginalMaterial(GameObject visual)
    {
        Texture texture = ScanTextureMips.Limit(Resources.Load<Texture2D>(GetTextureResource(identity)));
        if (texture == null)
        {
            Debug.LogError($"GYMCHAOS_VEHICLE_TEXTURE_MISSING identity={identity}", this);
            return;
        }
        Shader shader = GymMaterialLibrary.LitShader;
        Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(true);
        var replacements = new Dictionary<Material, Material>();
        for (int r = 0; r < renderers.Length; r++)
        {
            // Cabin parts (glass, interior colours, markers) get their own
            // materials from GymVehicleCabin.
            if (!GymVehicleCabin.UsesScanTexture(renderers[r].name)) continue;
            Material[] source = renderers[r].sharedMaterials;
            for (int i = 0; i < source.Length; i++)
            {
                Material original = source[i];
                if (!replacements.TryGetValue(original, out Material material))
                {
                    material = new Material(shader) { name = identity + " Original GLB Material" };
                    material.SetTexture("_BaseMap", texture);
                    material.SetTexture("_MainTex", texture);
                    material.SetColor("_BaseColor", Color.white);
                    material.color = Color.white;
                    material.SetFloat("_Smoothness", IsCloud ? 0.2f : 0.48f);
                    material.SetFloat("_Metallic", IsCloud ? 0f : 0.22f);
                    replacements[original] = material;
                }
                source[i] = material;
            }
            renderers[r].sharedMaterials = source;
            if (renderers[r].TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null)
            {
                filter.sharedMesh = ScanUvInset.Apply(filter.sharedMesh, texture);
            }
        }
    }

    private void AddPhysicalBody(GameObject visual)
    {
        Bounds localBounds = default;
        bool measured = visual != null && TryGetOrientedLocalBounds(visual, transform, out localBounds);
        if (measured) measuredBody = localBounds;
        if (raceVisual)
        {
            // The race kart sphere owns the physics; keep only the shadow proxy.
            if (visual != null) GymShadowProxy.Apply(visual);
            return;
        }
        if (!measured)
        {
            return;
        }

        // Reuse what the spawn already put here: AddComponent would fail (and
        // hand back null) on the rigidbody a rebuilt car still carries.
        BoxCollider box = GetComponent<BoxCollider>();
        if (box == null) box = gameObject.AddComponent<BoxCollider>();
        box.center = localBounds.center;
        box.size = localBounds.size;
        Rigidbody rigidbody = GetComponent<Rigidbody>();
        if (rigidbody == null) rigidbody = gameObject.AddComponent<Rigidbody>();
        rigidbody.isKinematic = true;
        rigidbody.useGravity = false;
        rigidbody.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        // The car scans are ~145k triangles: cast shadows from clustered copies.
        GymShadowProxy.Apply(visual);
    }

    private static bool TryGetOrientedLocalBounds(
        GameObject visual, Transform root, out Bounds bounds)
    {
        bounds = default;
        bool hasBounds = false;
        MeshFilter[] filters = visual.GetComponentsInChildren<MeshFilter>(true);
        for (int filterIndex = 0; filterIndex < filters.Length; filterIndex++)
        {
            MeshFilter filter = filters[filterIndex];
            if (filter == null || filter.sharedMesh == null)
            {
                continue;
            }

            Bounds source = filter.sharedMesh.bounds;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 sourcePoint = new Vector3(
                    (corner & 1) == 0 ? source.min.x : source.max.x,
                    (corner & 2) == 0 ? source.min.y : source.max.y,
                    (corner & 4) == 0 ? source.min.z : source.max.z);
                Vector3 localPoint = root.InverseTransformPoint(
                    filter.transform.TransformPoint(sourcePoint));
                if (!hasBounds)
                {
                    bounds = new Bounds(localPoint, Vector3.zero);
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(localPoint);
                }
            }
        }
        if (hasBounds)
        {
            return true;
        }

        Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(true);
        for (int rendererIndex = 0; rendererIndex < renderers.Length; rendererIndex++)
        {
            Renderer renderer = renderers[rendererIndex];
            if (renderer == null) continue;
            Bounds source = renderer.bounds;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 worldPoint = new Vector3(
                    (corner & 1) == 0 ? source.min.x : source.max.x,
                    (corner & 2) == 0 ? source.min.y : source.max.y,
                    (corner & 4) == 0 ? source.min.z : source.max.z);
                Vector3 localPoint = root.InverseTransformPoint(worldPoint);
                if (!hasBounds)
                {
                    bounds = new Bounds(localPoint, Vector3.zero);
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(localPoint);
                }
            }
        }
        return hasBounds;
    }

    private void CreateEngineAudio()
    {
        engine = gameObject.AddComponent<AudioSource>();
        engine.mute = true;
        engine.loop = true;
        engine.playOnAwake = false;
        engine.spatialBlend = 1f;
        engine.minDistance = 3f;
        engine.maxDistance = IsCloud ? 36f : 30f;
        engine.rolloffMode = AudioRolloffMode.Logarithmic;
        engine.dopplerLevel = 0.35f;
        engine.clip = GetEngineLoopClip(IsCloud);
        engineFader = GymEngineAudioFader.Attach(engine, IsCloud ? 0.18f : 0.32f);
    }

    // Swaps the procedural fallback for the recorded loop when it finishes
    // loading after the source was created.
    public static void RefreshEngineClip(AudioSource source, bool cloud)
    {
        if (cloud || source == null || source.clip != carEngineLoopClip ||
            carEngineLoopClip == null)
        {
            return;
        }

        AudioClip clip = GetEngineLoopClip(false);
        if (clip == source.clip)
        {
            return;
        }

        bool wasPlaying = source.isPlaying;
        source.clip = clip;
        if (wasPlaying)
        {
            source.Play();
        }
    }

    // Start/stop the driving loop through its fader (fade in/out), never
    // by cutting the source.
    private void SetEngineDriving(bool driving)
    {
        if (engineFader != null)
        {
            engineFader.SetDriving(driving);
        }
        else if (engine != null)
        {
            if (driving) engine.Play();
            else engine.Stop();
        }
    }

    private static AudioClip carEngineLoopClip;
    private static bool loggedRecordedEngineLoop;
    private static AudioClip cloudEngineLoopClip;

    // Shared by visitor cars, the bus and the police car. Built once per
    // kind; every source plays the same in-memory loop.
    public static AudioClip GetEngineLoopClip(bool cloud)
    {
        if (!cloud)
        {
            // The recorded car loop replaces the procedural bed once loaded.
            AudioClip recorded = GymAudio.GetLoadedClip(GymSoundEffect.VehicleDriving);
            if (recorded != null)
            {
                recorded.name = "Car driving loop";
                if (!loggedRecordedEngineLoop)
                {
                    loggedRecordedEngineLoop = true;
                    Debug.Log(
                        $"GYMCHAOS_VEHICLE_RECORDED_ENGINE_LOOP_OK clip=car_driving.wav " +
                        $"length={recorded.length:F2} channels={recorded.channels}");
                }
                return recorded;
            }
        }

        AudioClip cached = cloud ? cloudEngineLoopClip : carEngineLoopClip;
        if (cached != null)
        {
            return cached;
        }
        const int sampleRate = 22050;
        const int sampleCount = sampleRate * 2;
        float[] samples = new float[sampleCount];
        for (int i = 0; i < sampleCount; i++)
        {
            float loop = i / (float)sampleCount;
            float phase = loop * Mathf.PI * 2f;
            if (cloud)
            {
                // A light, airy flight bed for the cloud. Every oscillator
                // completes an integer number of cycles, so the loop boundary
                // stays click-free without an imported asset.
                float wind = Mathf.Sin(phase * 5f) * 0.25f +
                    Mathf.Sin(phase * 11f + 0.7f) * 0.16f +
                    Mathf.Sin(phase * 23f + 1.9f) * 0.09f;
                float shimmer = Mathf.Sin(phase * 41f +
                    Mathf.Sin(phase * 2f) * 0.45f) * 0.06f;
                float swell = 0.72f + 0.28f * Mathf.Sin(phase * 2f - 0.8f);
                samples[i] = (wind + shimmer) * swell * 0.34f;
            }
            else
            {
                // Layered low-frequency engine harmonics plus road texture.
                // This is intentionally a looped effect, rather than a pure
                // sine tone, so parked cars never carry an artificial hum.
                float rumble = Mathf.Sin(phase * 2f) * 0.46f +
                    Mathf.Sin(phase * 4f + 0.25f) * 0.19f +
                    Mathf.Sin(phase * 7f + 1.1f) * 0.11f;
                float roadTexture = Mathf.Sin(phase * 29f + 0.4f) * 0.08f +
                    Mathf.Sin(phase * 47f + 2.3f) * 0.055f +
                    Mathf.Sin(phase * 71f + 0.9f) * 0.035f;
                float load = 0.84f + 0.16f * Mathf.Sin(phase * 2f - 0.5f);
                samples[i] = (rumble + roadTexture) * load * 0.25f;
            }
        }
        AudioClip clip = AudioClip.Create(
            cloud ? "Goku day flying loop" : "Car driving loop",
            sampleCount, 1, sampleRate, false);
        clip.SetData(samples, 0);
        if (cloud) cloudEngineLoopClip = clip;
        else carEngineLoopClip = clip;
        return clip;
    }

    private static string GetResource(BodybuilderIdentity value)
    {
        switch (value)
        {
            case BodybuilderIdentity.Cbum: return "Vehicles/cbum_vehicle";
            case BodybuilderIdentity.Zyzz: return "Vehicles/zyzz_vehicle";
            case BodybuilderIdentity.Arnold: return "Vehicles/arnold_vehicle";
            case BodybuilderIdentity.JayCutler: return "Vehicles/jaycutler_vehicle";
            case BodybuilderIdentity.Goku: return "Vehicles/goku_vehicle";
            case BodybuilderIdentity.Ronnie: return "Vehicles/ronnie_vehicle";
            case BodybuilderIdentity.Davie: return DavieBusAsset;
            default: return "Vehicles/cbum_vehicle";
        }
    }

    private static string GetTextureResource(BodybuilderIdentity value)
    {
        string resource = GetResource(value);
        string stem = resource.Substring(resource.LastIndexOf('/') + 1);
        return "Vehicles/Textures/" + stem;
    }
    /// <summary>
    /// Appearance menu: swaps this car's model in place. The old body, its
    /// colliders, cabin, seat and lamp/spinner helpers go; the new asset loads
    /// through the same path the spawn uses; the car keeps its transform.
    /// </summary>
    public bool RebuildVersionForAppearance()
    {
        string wanted = GymVisualStyle.RemakeVehicleAsset(identity);
        if (wanted == remakeAsset) return true;
        remakeAsset = wanted;
        Vector3 position = transform.position;
        Quaternion rotation = transform.rotation;
        // Goku's rider stands on the anchor the cloud carries: take him off it
        // for the rebuild and put him back on the new one.
        EnemyFighter rider = IsCloud ? mountedRider : null;
        if (rider != null) mountedRider = null;
        ClearModelForVersion();
        bool built = true;
        runtimeVisualReady = false;
        runtimeVisualLoadFailed = false;
        if (IsBus)
        {
            // The bus keeps its own visitor length: the DEFAULT GLB is one unit
            // long and scaled by it, the remade bus is fitted in metres.
            GymRoadsideBusStop.SetDavieDynamicBusActive(true);
            RuntimeGlbSceneLoader.Request(
                BusAsset,
                transform,
                position,
                rotation,
                remakeAsset != null ? Vector3.one : Vector3.one * DavieBusTargetLength,
                "Davie Bus Visitor Vehicle",
                gameObject.layer,
                settleOnSupport: true,
                supportY: VisualSupportY,
                onLoaded: FinalizeRuntimeBus);
        }
        else if (remakeAsset != null)
        {
            RuntimeGlbSceneLoader.Request(
                remakeAsset,
                transform,
                position,
                rotation,
                Vector3.one,
                identity + " Remake Visitor Vehicle",
                gameObject.layer,
                settleOnSupport: true,
                supportY: VisualSupportY,
                onLoaded: FinalizeRuntimeRemake);
        }
        else if (IsCloud)
        {
            // The cloud's DEFAULT body is a prefab facing backwards; it keeps
            // CloudTargetLength and its own rider anchor, as at spawn.
            GameObject cloudPrefab = Resources.Load<GameObject>(GetResource(identity));
            if (cloudPrefab == null)
            {
                runtimeVisualLoadFailed = true;
                built = false;
            }
            else
            {
                GameObject visual = Instantiate(cloudPrefab, transform);
                visual.name = identity + " Vehicle Model";
                visual.transform.localRotation =
                    Quaternion.Euler(0f, 180f, 0f) * visual.transform.localRotation;
                FitVisual(visual, CloudTargetLength);
                ApplyOriginalMaterial(visual);
                AddPhysicalBody(visual);
                CreateRiderAnchor(visual);
                runtimeVisualReady = true;
            }
        }
        else
        {
            GameObject prefab = Resources.Load<GameObject>(GetResource(identity));
            if (prefab == null)
            {
                runtimeVisualLoadFailed = true;
                built = false;
            }
            else
            {
                GameObject visual = Instantiate(prefab, transform);
                visual.name = identity + " Vehicle Model";
                FitVisual(visual, GymOutdoorBuilder.ParkingVehicleTargetLength);
                ApplyOriginalMaterial(visual);
                AddPhysicalBody(visual);
                AttachCabin(visual);
                runtimeVisualReady = true;
            }
        }
        if (rider != null) MountRider(rider);
        Debug.Log($"GYMCHAOS_VEHICLE_VERSION_REBUILD identity={identity} " +
            $"remake={remakeAsset != null} built={built}", this);
        return built;
    }

    /// <summary>The model child the spawn built, or null while it loads.</summary>
    public Transform VisualRootForVerification
    {
        get
        {
            for (int i = 0; i < transform.childCount; i++)
            {
                Transform child = transform.GetChild(i);
                if (child.name.IndexOf("Vehicle Model", System.StringComparison.Ordinal) >= 0 ||
                    child.name.IndexOf("Remake Vehicle", System.StringComparison.Ordinal) >= 0 ||
                    child.name.IndexOf("Visitor Vehicle", System.StringComparison.Ordinal) >= 0)
                {
                    return child;
                }
            }
            return null;
        }
    }

    /// <summary>The body's longest horizontal side, in metres (bus and cloud keep their own).</summary>
    public float BodyLengthForVerification
    {
        get
        {
            Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return 0f;
            Bounds bounds = GymShared.CombinedBounds(renderers);
            return Mathf.Max(bounds.size.x, bounds.size.z);
        }
    }

    public bool RiderAnchorForVerification => riderAnchor != null;


    // Everything the spawn added around the model, so a second load cannot
    // double colliders, cabins, seats, lamps or wheel spinners.
    private void ClearModelForVersion()
    {
        cabin = null;
        driverSeat = null;
        riderAnchor = null;
        cloudTop = null;
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            Transform child = transform.GetChild(i);
            if (child.name.IndexOf("Goku Rider Anchor", System.StringComparison.Ordinal) >= 0 ||
                child.name.IndexOf("Vehicle Model", System.StringComparison.Ordinal) >= 0 ||
                child.name.IndexOf("Remake Vehicle", System.StringComparison.Ordinal) >= 0 ||
                child.name.IndexOf("Visitor Vehicle", System.StringComparison.Ordinal) >= 0)
            {
                Destroy(child.gameObject);
            }
        }
        // The collider and rigidbody stay: the next body reuses and resizes them.
        GymVehicleCabin[] cabins = GetComponents<GymVehicleCabin>();
        for (int i = 0; i < cabins.Length; i++) Destroy(cabins[i]);
        GymVehicleDriverSeat[] seats = GetComponents<GymVehicleDriverSeat>();
        for (int i = 0; i < seats.Length; i++) Destroy(seats[i]);
        GymVehicleBodyRoll[] rolls = GetComponents<GymVehicleBodyRoll>();
        for (int i = 0; i < rolls.Length; i++) Destroy(rolls[i]);
        // Lamp and wheel helpers stay attached: they look the new renderers up
        // themselves and destroying them here would race the deferred Destroy.
    }

}

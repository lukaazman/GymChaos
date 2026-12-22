using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The two boom barriers on the player limit line of the parking road, one arm
/// per lane. They only watch traffic and people on foot: no colliders, nothing
/// waits for them. An arm lifts early enough for the fastest vehicle of its
/// kind and drops once nothing is under it or about to be.
/// </summary>
public sealed class GymRoadBarrier : MonoBehaviour
{
    private const string PostAsset = "BodyBuilders/outside/barrier/road_barrier_post.glb";
    private const string ArmAsset = "BodyBuilders/outside/barrier/road_barrier_arm.glb";
    // Keep in step with Tools/build_road_barrier.py.
    private const float HingeHeight = 1.14f;
    private const float HingeFromCentre = 5.12f;
    // The cabinet sits this far east of the line, so the arm stays inside the
    // invisible wall's thickness and the player never reaches into it.
    private const float CabinetOffset = 0.045f;

    private const float OpenAngle = 88f;
    // Spring of the boom: up in about a second with a slight settle.
    private const float Stiffness = 4f;
    private const float Damping = 0.8f;
    private const float LeadSeconds = 1.7f;
    // An open arm also waits for a follower that would be here before it could cycle.
    private const float HoldFactor = 1.8f;
    private const float Clearance = 0.9f;
    private const float SideMargin = 0.6f;
    private const float StandingLead = 5f;
    // Under the middle of the path (2.75 m west), so passing it keeps the arm down.
    private const float PersonReach = 2.2f;
    // A raised arm ends about this far above the road.
    private const float RaisedHeight = 6.5f;

    private sealed class Arm
    {
        public Transform Pivot;
        public Quaternion Rest;
        public float MinZ, MaxZ;
        public float Angle, Velocity;
        public bool Wanted;
        public Renderer Lamp;
        public bool LampGo;
    }

    private readonly Arm[] arms = { new Arm(), new Arm() };
    private readonly Dictionary<Transform, Vector3> lastPositions = new Dictionary<Transform, Vector3>();
    private float lineX, floorY;
    private Material lampStop, lampGo;

    public static void Build(Transform parent, float floorY, float lineX, float roadCentreZ)
    {
        var root = new GameObject("Road Barrier");
        root.transform.SetParent(parent, false);
        var barrier = root.AddComponent<GymRoadBarrier>();
        barrier.lineX = lineX;
        barrier.floorY = floorY;
        barrier.lampStop = GymMaterialLibrary.Lit("Barrier lamp stop", GymPalette.BarrierRed, 0f, 0.6f,
            GymPalette.BarrierRed * 2f);
        barrier.lampGo = GymMaterialLibrary.Lit("Barrier lamp go", GymPalette.BarrierGreen, 0f, 0.6f,
            GymPalette.BarrierGreen * 2f);
        barrier.BuildArm(0, "South", roadCentreZ - HingeFromCentre, roadCentreZ, false);
        barrier.BuildArm(1, "North", roadCentreZ + HingeFromCentre, roadCentreZ, true);
    }

    private void BuildArm(int index, string side, float z, float centreZ, bool north)
    {
        Arm arm = arms[index];
        arm.MinZ = Mathf.Min(z, centreZ);
        arm.MaxZ = Mathf.Max(z, centreZ);
        arm.Rest = Quaternion.Euler(0f, north ? 180f : 0f, 0f);
        float x = lineX + CabinetOffset;

        arm.Pivot = new GameObject("Road Barrier Arm Pivot " + side).transform;
        arm.Pivot.SetParent(transform, false);
        arm.Pivot.SetPositionAndRotation(new Vector3(x, floorY + HingeHeight, z), arm.Rest);

        // The north side is the mirror image, so both arms hang on the player side.
        var post = new GameObject("Road Barrier Post " + side).transform;
        post.SetParent(transform, false);
        post.SetPositionAndRotation(new Vector3(x, floorY, z), arm.Rest);
        var holder = new GameObject("Boom").transform;
        holder.SetParent(arm.Pivot, false);
        if (north)
        {
            post.localScale = new Vector3(-1f, 1f, 1f);
            holder.localScale = new Vector3(-1f, 1f, 1f);
        }

        Load(PostAsset, post, model =>
        {
            foreach (Renderer part in model.GetComponentsInChildren<Renderer>())
                if (part.sharedMaterial != null && part.sharedMaterial.name.Contains("signal lamp"))
                {
                    arm.Lamp = part;
                    part.sharedMaterial = lampStop;
                }
        });
        Load(ArmAsset, holder, null);
    }

    private static void Load(string asset, Transform parent, System.Action<GameObject> ready)
    {
        RuntimeGlbSceneLoader.Request(asset, parent, parent.position, parent.rotation, Vector3.one,
            "Road Barrier Model", 0, onLoaded: model =>
            {
                if (model == null)
                {
                    Debug.LogError($"GYMCHAOS_ROAD_BARRIER_MODEL_MISSING path={asset}");
                    return;
                }
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;
                model.transform.localScale = Vector3.one;
                ready?.Invoke(model);
            });
    }

    // After vehicles and people have moved this frame.
    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        foreach (Arm arm in arms) arm.Wanted = false;

        IReadOnlyList<GymVisitorVehicle> vehicles = GymVisitorVehicle.All;
        for (int i = 0; i < vehicles.Count; i++)
        {
            GymVisitorVehicle vehicle = vehicles[i];
            if (vehicle == null || !vehicle.gameObject.activeInHierarchy) continue;
            Bounds body = vehicle.BodyBox;
            if (body.size == Vector3.zero) continue;
            // A net guest's copy is disabled and keeps stale driving flags.
            Watch(vehicle.transform, body, GymVisitorVehicle.NormalDriveSpeed, vehicle.enabled && vehicle.IsDriving,
                vehicle.enabled && vehicle.IsArriving, dt);
        }
        GymPoliceDirector police = GymPoliceDirector.ActiveInstance;
        if (police != null && police.PoliceCar != null && police.PoliceCar.TryGetComponent(out BoxCollider car))
            Watch(car.transform, new Bounds(car.center, car.size), GymPoliceDirector.PoliceCarSpeed,
                police.IsCarDriving, false, dt);

        IReadOnlyList<EnemyFighter> fighters = EnemyFighter.RegisteredFighters;
        for (int i = 0; i < fighters.Count; i++)
        {
            EnemyFighter fighter = fighters[i];
            // A net guest switches the component off; the body still walks.
            if (fighter == null || !fighter.gameObject.activeInHierarchy) continue;
            Vector3 position = fighter.transform.position;
            if (Mathf.Abs(position.x - lineX) <= PersonReach)
                Want(position.z - SideMargin, position.z + SideMargin);
        }

        foreach (Arm arm in arms) Swing(arm, dt);
    }

    private void Watch(Transform root, Bounds body, float topSpeed, bool driving, bool arriving, float dt)
    {
        Vector3 position = root.position;
        bool known = lastPositions.TryGetValue(root, out Vector3 last);
        lastPositions[root] = position;
        Vector3 velocity = known ? (position - last) / dt : Vector3.zero;

        // World box of the body.
        Vector3 centre = root.TransformPoint(body.center);
        Vector3 half = body.size * 0.5f;
        Vector3 x = root.TransformVector(half.x, 0f, 0f);
        Vector3 y = root.TransformVector(0f, half.y, 0f);
        Vector3 z = root.TransformVector(0f, 0f, half.z);
        float halfX = Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x);
        float halfY = Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y);
        float halfZ = Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z);
        if (centre.y - halfY > floorY + RaisedHeight) return;

        float toLine = lineX - centre.x;
        float gap = Mathf.Max(0f, Mathf.Abs(toLine) - halfX);
        float minZ = centre.z - halfZ - SideMargin;
        float maxZ = centre.z + halfZ + SideMargin;
        if (gap <= Clearance)
        {
            Want(minZ, maxZ);
            return;
        }
        // Arriving traffic comes from the east: past the line it never returns,
        // however it manoeuvres in the lot.
        if (arriving && toLine > 0f) return;

        float closing = velocity.x * Mathf.Sign(toLine);
        float lead = topSpeed * LeadSeconds;
        for (int i = 0; i < arms.Length; i++)
        {
            float reach = arms[i].Angle > 1f ? lead * HoldFactor : lead;
            bool due = closing > 0.25f
                ? gap <= reach
                // Stopped on the way (or about to set off) close by.
                : driving && velocity.sqrMagnitude < 0.25f && gap <= (arms[i].Angle > 1f ? lead : StandingLead);
            if (!due) continue;
            // A car still merging into its lane is counted where it will cross.
            float drift = closing > 0.25f ? velocity.z * Mathf.Min(gap / closing, LeadSeconds) : 0f;
            Want(i, minZ + Mathf.Min(0f, drift), maxZ + Mathf.Max(0f, drift));
        }
    }

    private void Want(float minZ, float maxZ)
    {
        Want(0, minZ, maxZ);
        Want(1, minZ, maxZ);
    }

    private void Want(int index, float minZ, float maxZ)
    {
        if (maxZ >= arms[index].MinZ && minZ <= arms[index].MaxZ) arms[index].Wanted = true;
    }

    private void Swing(Arm arm, float dt)
    {
        float target = arm.Wanted ? OpenAngle : 0f;
        if (arm.Angle != target || arm.Velocity != 0f)
        {
            // Small steps keep the spring stable through a long frame.
            int steps = Mathf.CeilToInt(dt / 0.02f);
            float step = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                arm.Velocity += (Stiffness * Stiffness * (target - arm.Angle) -
                    2f * Damping * Stiffness * arm.Velocity) * step;
                arm.Angle += arm.Velocity * step;
            }
            if (Mathf.Abs(arm.Angle - target) < 0.02f && Mathf.Abs(arm.Velocity) < 0.1f)
            {
                arm.Angle = target;
                arm.Velocity = 0f;
            }
            arm.Pivot.rotation = arm.Rest * Quaternion.Euler(-arm.Angle, 0f, 0f);
        }
        bool go = arm.Wanted && arm.Angle >= OpenAngle - 8f;
        if (arm.Lamp != null && go != arm.LampGo)
        {
            arm.LampGo = go;
            arm.Lamp.sharedMaterial = go ? lampGo : lampStop;
        }
    }
}

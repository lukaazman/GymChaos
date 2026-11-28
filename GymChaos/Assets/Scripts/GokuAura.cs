using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Fits a camera-independent flame shell around Goku after his pose settles.</summary>
[DefaultExecutionOrder(1100)]
public sealed class GokuAura : MonoBehaviour
{
    private const string ShaderName = "GymChaos/GokuAura";
    private const float FadeInSeconds = 0.42f;
    private const int PointsPerTooth = 4;
    private const int TeethPerShell = 12;
    private const int RingSize = TeethPerShell * PointsPerTooth + 1;
    private const int RingsPerShell = 5;
    private const float CombatIntensity = 0.86f;
    private static readonly int BlendId = Shader.PropertyToID("_AuraBlend");
    private static readonly int FlowTimeId = Shader.PropertyToID("_FlowTime");

    // Each pair is (radius, height) measured in standing body heights. The tall inner
    // crown and the progressively wider skirts put the brightest peaks above the head.
    private static readonly Vector2[] Profile =
    {
        new Vector2(0.16f, 0.00f), new Vector2(0.34f, 0.24f), new Vector2(0.37f, 0.62f),
        new Vector2(0.24f, 1.01f), new Vector2(0.055f, 1.49f),
        new Vector2(0.24f, 0.00f), new Vector2(0.41f, 0.18f), new Vector2(0.47f, 0.48f),
        new Vector2(0.45f, 0.84f), new Vector2(0.51f, 1.20f),
        new Vector2(0.25f, 0.00f), new Vector2(0.43f, 0.13f), new Vector2(0.53f, 0.34f),
        new Vector2(0.55f, 0.58f), new Vector2(0.63f, 1.00f)
    };
    private static readonly float[] ToothHeight = { 0f, 0.24f, 1f, 0.38f };

    private static Mesh shell;
    private SkinnedMeshRenderer sourceRenderer;
    private BodybuilderEnemyVisual.Rig rig;
    private EnemyFighter fighter;
    private MeshRenderer flameRenderer;
    private Transform flameTransform;
    private Material material;
    private Vector3 lastRootPosition;
    private bool hasLastRoot;
    private float bodyHeight;
    private float combatBlend;
    private float flightBlend;
    private float ignition;
    private bool activated;
    private bool auraRequested;
    private bool audioPending;
    private float chargeTime;
    private AudioSource powerupSound;
    private AudioSource loopSound;
    private Vector3 groundedOrigin;

    internal float ChargeTime => !isActiveAndEnabled || fighter == null
        ? float.PositiveInfinity
        : activated
            ? (auraRequested ? chargeTime : float.PositiveInfinity)
            : (WantsAura ? 0f : float.PositiveInfinity);
    private bool WantsAura => fighter.isActiveAndEnabled && !fighter.IsDead &&
        flameRenderer != null && sourceRenderer != null && sourceRenderer.enabled &&
        (fighter.HasGokuCombatAura || fighter.IsGokuFlightActive);

    public float CurrentBlend { get; private set; }
    public bool IsShowing => flameRenderer != null && flameRenderer.enabled;
    public Vector3 FlameDirection { get; private set; } = Vector3.up;
    public Vector3 SmoothedVelocity { get; private set; }
    public Vector3 HeadPoint { get; private set; }
    public Vector3 FeetPoint { get; private set; }
    public string BoneNames => rig == null
        ? "unbound"
        : $"{rig.Head.name}/{(rig.LeftFoot != null ? rig.LeftFoot.name : "shin")}/" +
            $"{(rig.RightFoot != null ? rig.RightFoot.name : "shin")}";

    /// <summary>Rebinds the reusable shell to the current visual and its resolved rig.</summary>
    public void Configure(SkinnedMeshRenderer source, BodybuilderEnemyVisual.Rig bodyRig)
    {
        Hide();
        sourceRenderer = source;
        rig = bodyRig;
        fighter = GetComponent<EnemyFighter>();
        bodyHeight = source.bounds.size.y;
        if (flameRenderer == null) CreateRenderer();
        if (flameRenderer != null) flameRenderer.gameObject.layer = source.gameObject.layer;
    }

    // The arena installs the visual before it adds the fighter.
    private void Start()
    {
        fighter = GetComponent<EnemyFighter>();
        powerupSound = CreateAuraSound("powerup", 0.9f, false);
        loopSound = CreateAuraSound("aura_loop", 0.68f, true);
    }
    private void OnDisable() => Hide();

    private AudioSource CreateAuraSound(string clipName, float volume, bool loop)
    {
        AudioClip clip = Resources.Load<AudioClip>("Characters/GokuAura/" + clipName);
        if (clip == null) return null;

        AudioSource source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.clip = clip;
        source.loop = loop;
        source.volume = volume;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = 2f;
        source.maxDistance = 20f;
        source.dopplerLevel = 0f;
        return source;
    }

    private void OnDestroy()
    {
        if (flameRenderer != null) Destroy(flameRenderer.gameObject);
        if (material != null) Destroy(material);
        if (powerupSound != null) Destroy(powerupSound);
        if (loopSound != null) Destroy(loopSound);
    }

    private void CreateRenderer()
    {
        Shader shader = Shader.Find(ShaderName);
        if (shader == null)
        {
            Debug.LogWarning($"Could not find {ShaderName}; Goku aura is disabled.", this);
            return;
        }
        if (shell == null) shell = CreateShell();

        GameObject view = new GameObject("Goku Aura Flames");
        flameTransform = view.transform;
        flameTransform.SetParent(transform, false);
        view.AddComponent<MeshFilter>().sharedMesh = shell;
        flameRenderer = view.AddComponent<MeshRenderer>();
        material = new Material(shader) { name = "Goku Aura Gold" };
        flameRenderer.sharedMaterial = material;
        flameRenderer.shadowCastingMode = ShadowCastingMode.Off;
        flameRenderer.receiveShadows = false;
        flameRenderer.lightProbeUsage = LightProbeUsage.Off;
        flameRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        flameRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        flameRenderer.enabled = false;
    }

    /// <summary>Builds the three connected radial surfaces once for all visual variants.</summary>
    private static Mesh CreateShell()
    {
        int layerCount = Profile.Length / RingsPerShell;
        Vector3[] vertices = new Vector3[Profile.Length * RingSize];
        Vector3[] normals = new Vector3[vertices.Length];
        Vector2[] uv = new Vector2[vertices.Length];
        Vector2[] layers = new Vector2[vertices.Length];
        int[] indices = new int[layerCount * (RingsPerShell - 1) * (RingSize - 1) * 6];
        int triangle = 0;
        for (int ring = 0; ring < Profile.Length; ring++)
        {
            int layer = ring / RingsPerShell;
            int row = ring % RingsPerShell;
            for (int column = 0; column < RingSize; column++)
            {
                float around = column / (float)(RingSize - 1);
                float angle = 2f * Mathf.PI * (around + layer * 0.035f);
                Vector3 radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                Vector2 profile = Profile[ring];
                if (row == RingsPerShell - 1)
                {
                    float tooth = ToothHeight[column % PointsPerTooth];
                    int pair = column / PointsPerTooth % (TeethPerShell / 2);
                    profile.y += Mathf.Sin(pair * 2.15f + layer * 2.9f) * 0.065f;
                    profile = Vector2.Lerp(Profile[ring - 1] + new Vector2(0f, 0.035f), profile, tooth);
                }
                int index = ring * RingSize + column;
                vertices[index] = radial * profile.x + Vector3.up * profile.y;
                normals[index] = radial;
                uv[index] = new Vector2(around, row / (float)(RingsPerShell - 1));
                layers[index] = new Vector2(layer, profile.y);
                if (row != 0 && column != 0)
                {
                    indices[triangle++] = index - RingSize - 1;
                    indices[triangle++] = index - 1;
                    indices[triangle++] = index - RingSize;
                    indices[triangle++] = index - RingSize;
                    indices[triangle++] = index - 1;
                    indices[triangle++] = index;
                }
            }
        }
        Mesh mesh = new Mesh
        {
            name = "Goku Aura Radial Shell",
            hideFlags = HideFlags.DontSave,
            vertices = vertices,
            normals = normals,
            uv = uv,
            uv2 = layers,
            triangles = indices
        };
        Bounds bounds = mesh.bounds;
        bounds.Expand(0.5f);
        mesh.bounds = bounds;
        return mesh;
    }

    private void Update()
    {
        if (flameRenderer == null || sourceRenderer == null || !sourceRenderer.enabled ||
            fighter == null || !fighter.isActiveAndEnabled || fighter.IsDead)
        {
            Hide();
            return;
        }

        auraRequested = WantsAura;
        if (auraRequested && !activated)
        {
            activated = true;
            chargeTime = 0f;
            audioPending = true;
        }
        else if (activated)
        {
            chargeTime += Time.deltaTime;
        }
        if (audioPending && auraRequested) TryStartAudio();
    }

    private void TryStartAudio()
    {
        AudioClip cue = powerupSound != null ? powerupSound.clip : null;
        AudioClip loop = loopSound != null ? loopSound.clip : null;
        // Browser decoding can finish after Resources.Load returns.
        if ((cue != null && cue.loadState == AudioDataLoadState.Loading) ||
            (loop != null && loop.loadState == AudioDataLoadState.Loading)) return;

        audioPending = false;
        double start = AudioSettings.dspTime + 0.12d;
        float cueLength = cue != null ? cue.length : 0f;
        if (cueLength > 0f)
        {
            powerupSound.PlayScheduled(start);
            start += cueLength;
            powerupSound.SetScheduledEndTime(start);
        }
        if (loop != null && loop.length > 0f) loopSound.PlayScheduled(start);
    }

    private void LateUpdate()
    {
        if (!activated) return;

        float dt = Time.deltaTime;
        float combatTarget = fighter.HasGokuCombatAura ? CombatIntensity : 0f;
        combatBlend = Mathf.MoveTowards(combatBlend, combatTarget, dt * (combatTarget > 0f ? 8f : 5f));
        flightBlend = fighter.GokuFlightAuraBlend;
        ignition = Mathf.Min(1f, ignition + dt / FadeInSeconds);
        CurrentBlend = Mathf.Max(combatBlend,
            Mathf.Max(flightBlend, fighter.IsGokuRaceFlightActive ? 0.10f : 0f)) * ignition;
        if (CurrentBlend <= 0.001f)
        {
            if (!auraRequested) Hide();
            return;
        }

        SamplePose();
        SampleTravel(dt);
        FitShell();
        material.SetFloat(BlendId, CurrentBlend);
        material.SetFloat(FlowTimeId, Time.time);
        flameRenderer.enabled = true;
    }

    private void SamplePose()
    {
        Vector3 chest = rig.Chest.position;
        HeadPoint = rig.Head.position + (rig.Head.position - chest).normalized * (bodyHeight * 0.11f);
        Vector3 left = rig.LeftFoot != null ? rig.LeftFoot.position
            : rig.LeftShin.position + (rig.LeftShin.position - rig.LeftThigh.position) * 0.8f;
        Vector3 right = rig.RightFoot != null ? rig.RightFoot.position
            : rig.RightShin.position + (rig.RightShin.position - rig.RightThigh.position) * 0.8f;
        FeetPoint = (left + right) * 0.5f;
        groundedOrigin = rig.Hips.position;
        groundedOrigin.y = Mathf.Min(left.y, right.y) - bodyHeight * 0.07f;
    }

    private void SampleTravel(float dt)
    {
        Vector3 root = transform.position;
        Vector3 delta = root - lastRootPosition;
        float teleportDistance = Mathf.Max(bodyHeight * 1.8f, dt * 110f);
        if (!hasLastRoot || delta.sqrMagnitude > teleportDistance * teleportDistance)
        {
            SmoothedVelocity = Vector3.zero;
        }
        else if (dt > 0f)
        {
            SmoothedVelocity = Vector3.Lerp(SmoothedVelocity, delta / dt, 1f - Mathf.Exp(-12f * dt));
        }
        lastRootPosition = root;
        hasLastRoot = true;

        Vector3 standingUp = Vector3.Lerp(Vector3.up, (HeadPoint - FeetPoint).normalized, 0.16f).normalized;
        Vector3 travel = Vector3.ProjectOnPlane(SmoothedVelocity, Vector3.up);
        Vector3 back = travel.sqrMagnitude > 0.0225f ? -travel.normalized : -transform.forward;
        Vector3 streaming = (back + Vector3.up * 0.16f).normalized;
        FlameDirection = Vector3.Slerp(standingUp, streaming, flightBlend);
    }

    private void FitShell()
    {
        Vector3 front = rig.Head.position;
        if (flightBlend > 0f)
        {
            Vector3 left = rig.LeftHand.position;
            Vector3 right = rig.RightHand.position;
            if (Vector3.Dot(left - front, FlameDirection) < 0f) front = left;
            if (Vector3.Dot(right - front, FlameDirection) < 0f) front = right;
        }
        Vector3 flyingOrigin = front - FlameDirection * (bodyHeight * 0.28f);
        Vector3 origin = Vector3.Lerp(groundedOrigin, flyingOrigin, flightBlend);
        Quaternion rotation = Quaternion.FromToRotation(transform.up, FlameDirection) * transform.rotation;
        flameTransform.SetPositionAndRotation(origin, rotation);
        float scale = bodyHeight / Mathf.Max(0.001f, transform.lossyScale.y);
        float radius = scale * 0.82f * Mathf.Lerp(1f, 0.70f, flightBlend);
        float length = scale * 0.94f * Mathf.Lerp(1f, 1.14f, flightBlend);
        flameTransform.localScale = new Vector3(radius, length, radius);
    }

    private void Hide()
    {
        if (activated)
        {
            if (powerupSound != null) powerupSound.Stop();
            if (loopSound != null) loopSound.Stop();
        }
        activated = false;
        auraRequested = false;
        audioPending = false;
        ignition = 0f;
        if (flameRenderer != null) flameRenderer.enabled = false;
        CurrentBlend = 0f;
        combatBlend = 0f;
        hasLastRoot = false;
        SmoothedVelocity = Vector3.zero;
        FlameDirection = Vector3.up;
    }
}

using System.Collections.Generic;
using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

[RequireComponent(typeof(CharacterController))]
public partial class PlayerMovement : MonoBehaviour
{
    [Header("References")]
    public Camera playerCamera;

    [Header("Movement")]
    public float walkSpeed = 6f;
    public float runSpeed = 11f;
    public float jumpPower = 7f;
    private const float LandingMinAirTime = 0.2f;
    private const float LandingMinFallSpeed = 3.2f;
    private bool landingAirborne;
    private float landingAirborneSince;
    private float landingPeakFallSpeed;
    public int JumpSoundCountForVerification { get; private set; }
    public int LandSoundCountForVerification { get; private set; }
    public float gravity = 20f;
    public float lookSpeed = 2f;
    public float lookXLimit = 70f;
    public float defaultHeight = 2f;
    public float crouchHeight = 1.2f;
    public float crouchSpeed = 3f;
    public float groundAcceleration = 70f;
    public float airAcceleration = 28f;
    public float groundFriction = 9f;
    public float airStrafeMultiplier = 1.2f;
    public float maxAirSpeed = 13f;
    public float jumpGraceTime = 0.12f;

    [Header("Combat")]
    public float punchRange = 2.35f;
    public float punchRadius = 0.3f;
    public float punchForce = 15f;
    public float punchStun = 0.28f;
    public float shoveForce = 12f;
    public float shoveStun = 0.18f;
    public float heldBarShoveRange = 4.65f;
    public float heldBarShoveRadius = 0.39f;
    public float heldBarShoveForce = 27f;
    public float heldBarShoveDuration = 0.3f;
    public float heldBarShoveReach = 1.725f;
    public float heldPlateShoveRange = 2.7f;
    public float heldPlateShoveRadius = 0.32f;
    public float heldPlateShoveForce = 16f;
    public float heldPlateShoveDuration = 0.22f;
    public float heldPlateShoveReach = 0.95f;
    public float attackCooldown = 0.28f;

    [Header("Health")]
    [SerializeField] private float maxHealth = 200f;
    [SerializeField] private float currentHealth = 200f;
    // Out of combat the player slowly heals; any aggressive enemy or active
    // police dispatch pauses it, and every hit restarts the delay.
    [SerializeField] private float healthRegenDelay = 4f;
    [SerializeField] private float healthRegenPerSecond = 5f;
    [SerializeField] private float perfectRepHeal = 6f;

    [Header("Interaction")]
    public float interactRange = 5.5f;
    public float carryDistance = 1.45f;
    public float carrySmoothness = 16f;
    public float throwForce = 34f;
    public float upwardThrowForce = 5f;
    public float collisionRestoreDelay = 0.18f;
    public float pickupLookDotThreshold = 0.35f;

    private readonly Collider[] overlapHits = new Collider[64];
    private readonly Collider[] pickupHits = new Collider[256];
    private readonly HashSet<PickupItem> inspectedPickupItems =
        new HashSet<PickupItem>();
    private readonly List<Collider> pickupColliderScratch =
        new List<Collider>(16);

    private CharacterController characterController;
    private PlayerHandRig handRig;
    private Vector3 planarVelocity = Vector3.zero;
    private Vector3 impactVelocity = Vector3.zero;
    private float rotationX;
    private float lastAttackTime = -999f;
    private float verticalVelocity;
    private float lastGroundedTime = -999f;
    private float heldBarShoveTimer;
    private Vector3 heldItemShoveDirection = Vector3.zero;
    private float sprintEnergy = 100f;
    private bool showCursor;
    private bool cinematicLock;
    private bool suppressGameplayInputThisFrame;
    private bool useRightHandNext = false;
    private bool useRightThrowNext = true;
    private bool animationSprinting;
    private float crouchAmount;
    private Vector3 cameraBaseLocalPosition;
    private const float PlayerPunchAimLift = 0.16f;
    private const float ContextPromptMinWidth = 220f;
    private const float ContextPromptHeight = 56f;
    internal const bool PromptMessageWraps = false;
    private const float ContextPromptGap = 8f;
    private const float ContextPromptBottomInset = 28f;
    private const float ContextPromptViewportInset = 16f;
    private const float ContextPromptOuterInset = 12f;
    private const float ContextPromptInnerInset = 10f;
    private const float ContextPromptKeyColumnWidth = 60f;
    private const float ContextPromptMessageLeftPadding = 14f;
    private const float ContextPromptMessageRightPadding = 12f;

    private GUIStyle hudShadowStyle;
    private GUIStyle hudTitleStyle;
    private GUIStyle hudBodyStyle;
    private GUIStyle hudMetricStyle;
    private GUIStyle hudHintStyle;
    private GUIStyle hudAccentStyle;
    private GUIStyle hudPromptStyle;
    private GUIStyle hudPromptMessageStyle;

    private Transform carryAnchor;
    private PickupItem heldItem;
    private Collider[] playerColliders;
    private GymExerciseStation nearbyExerciseStation;
    private GymRadio nearbyRadio;
    private PickupItem nearbyPickup;
    private EnemyFighter nearbyTalkTarget;
    private bool nearbyHomelessTalk;
    private bool HasTalkTarget => nearbyTalkTarget != null || nearbyHomelessTalk;
    private GymBackRoomInteractable nearbyBackRoomInteractable;
    private float lastDamageTime = float.NegativeInfinity;
    private float nextCombatThreatScanTime;
    private bool combatThreatActive;
    private float nextPickupPromptScanTime;
    private GymExerciseStation activeExerciseStation;
    private GymExerciseStation pendingWeightStationValue;
    private GymExerciseStation pendingWeightStation
    {
        get => pendingWeightStationValue;
        set
        {
            pendingWeightStationValue = value;
            if (value == null)
            {
                GymWeightMenuUI.Hide();
            }
        }
    }
    private Vector3 positionBeforeExercise;
    private Quaternion rotationBeforeExercise;
    private Vector3 cameraPositionBeforeExercise;
    private Quaternion cameraRotationBeforeExercise;
    private float cameraFieldOfViewBeforeExercise;
    private bool pullUpMountTransitionActive;
    private GymExerciseStation pullUpMountStation;
    private float pullUpMountElapsed;
    private Vector3 pullUpMountStartPosition;
    private Quaternion pullUpMountStartRotation;
    private Vector3 pullUpMountTargetPosition;
    private Quaternion pullUpMountTargetRotation;
    private Vector3 pullUpMountStartCameraPosition;
    private Quaternion pullUpMountStartCameraRotation;
    private Vector3 pullUpMountTargetCameraPosition;
    private Quaternion pullUpMountTargetCameraRotation;

    private const float PullUpMountDuration = 0.82f;
    private const float PullUpMountJumpHeight = 0.38f;

#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")]
    private static extern int GymChaosDocumentHasFocus();

    [DllImport("__Internal")]
    private static extern void GymChaosInstallPointerLock();

    [DllImport("__Internal")]
    private static extern void GymChaosExitPointerLock();

    [DllImport("__Internal")]
    private static extern void GymChaosSetPointerLockAllowed(int allowed);

    [DllImport("__Internal")]
    private static extern int GymChaosIsPointerLocked();
#endif

    public bool IsExercising => activeExerciseStation != null ||
        pendingWeightStation != null || pullUpMountTransitionActive;
    public float MaxHealth => maxHealth;
    public float CurrentHealth => currentHealth;
    public float PerfectRepHealAmount => perfectRepHeal;
    public bool IsHealthRegenerating { get; private set; }
    public float MissingHealth01 => 1f - Mathf.Clamp01(currentHealth / Mathf.Max(1f, maxHealth));
    public float SprintEnergy => sprintEnergy;
    public bool IsDead { get; private set; }

    /// <summary>The floor under the player: the root sits at the controller's centre, not at the feet.</summary>
    public float FeetY => characterController != null ? characterController.bounds.min.y : transform.position.y;

    /// <summary>The body action other players should see (a <see cref="GymNetAction"/> id) and its clip phase.</summary>
    public int NetAction(out float phase)
    {
        phase = 0f;
        return handRig != null ? handRig.NetAction(out phase) : GymNetAction.None;
    }
    // Seconds the YOU DIED screen holds before the Load Game list opens.
    public const float DeathToLoadListSeconds = 3f;
    private float diedAtUnscaled;
    private bool deathReturnRequested;
    public bool IsCinematicLocked => cinematicLock;
    public bool CursorCaptured => IsCursorCaptured;
    public Vector3 StandingCameraLocalPosition => cameraBaseLocalPosition;
    /// <summary>
    /// True while a menu owns the mouse. The pointer must stay free so its buttons
    /// work, and a click there must not pull the player back into mouse look.
    /// </summary>
    internal static bool PointerOwnedByInterface =>
        GymStartScreen.IsMenuVisible || GymPauseMenu.IsVisible || GymProgressionJournal.IsOpen ||
        GymLevelUpMenuUI.IsMenuVisible || GymRadioSoundCloudPopup.IsAnyVisible ||
        (GymExperienceService.Active != null && GymExperienceService.Active.IsBlockingPlayerInput);

    public bool CanShowCursorRecapturePrompt
    {
        get
        {
            return GymArenaBootstrap.IsGameplayStarted &&
                !IsDead && !cinematicLock && !IsExercising &&
                !GymDialogueDirector.IsDialogueActive &&
                !PointerOwnedByInterface && !IsCursorCaptured;
        }
    }

    // isGrounded is only refreshed by Move(); the short probe also covers
    // frames where movement is suspended (menus, released cursor).
    public bool IsGroundedForSession =>
        characterController != null && characterController.enabled &&
        (characterController.isGrounded || Physics.Raycast(
            characterController.bounds.center, Vector3.down,
            characterController.bounds.extents.y + 0.3f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore));
    /// <summary>True while sprint is held but the stamina reserve is empty.</summary>
    public bool IsSprintExhausted { get; private set; }
    /// <summary>Stamina below which a held sprint cannot continue or restart.</summary>
    public const float SprintRestartThreshold = 0.01f;
    private const float SprintExhaustedReserve = 1f;
    public bool IsSprinting => animationSprinting && !IsSprintExhausted;
    public string HeldItemDisplayName => heldItem != null ? heldItem.DisplayName : null;
    public bool HudShowsVitals =>
        !IsDead && pendingWeightStation == null && !pullUpMountTransitionActive &&
        activeExerciseStation == null;

    /// <summary>
    /// Swaps the avatar for the class body. The rig is rebuilt only when the
    /// model actually changes, so reloads and HUD refreshes cost nothing.
    /// </summary>
    public void ApplyClassAppearance(GymClassDefinition definition)
    {
        if (playerCamera == null || definition == null)
        {
            return;
        }

        // One player body for every run: the DEFAULT class scan, scaled by height.
        GymCharacterSave look = GymSessionService.Active;
        string resource = string.IsNullOrEmpty(definition.appearance)
            ? PlayerHandRig.DefaultModelResource
            : "Player/Classes/player_" + definition.id;
        string lookKey = LookKey(resource, definition.id, look);
        // Eye line scales with the chosen height; the controller (collision) stays the same.
        if (playerCamera != null && characterController != null)
        {
            cameraBaseLocalPosition.y = characterController.height *
                (1.05f * PlayerAppearance.HeightScale(look) - 0.5f);
            playerCamera.transform.localPosition = cameraBaseLocalPosition;
        }
        if (handRig != null && handRig.LookKey == lookKey)
        {
            return;
        }

        bool wasActive = handRig == null || handRig.gameObject.activeSelf;
        if (handRig != null)
        {
            // Create() looks the rig up by name; retire the old one first.
            handRig.gameObject.name = "PlayerAvatarRig (retired)";
            handRig.gameObject.SetActive(false);
            PlayerAppearance.ReleaseMaterials(handRig.gameObject);
            Destroy(handRig.gameObject);
        }
        handRig = PlayerHandRig.Create(playerCamera.transform, resource);
        if (handRig != null)
        {
            // Height is one uniform scale on the body itself (around its feet),
            // so the outfit, the first-person arms and the seat fit all follow.
            handRig.SetHeightScale(PlayerAppearance.HeightScale(look));
            handRig.LookKey = lookKey;
            handRig.gameObject.SetActive(wasActive);
        }
        PlayerCosmeticLoadout cosmetics = GetComponent<PlayerCosmeticLoadout>();
        if (cosmetics != null)
        {
            cosmetics.InvalidateVisuals();
        }
        Debug.Log($"GYMCHAOS_CLASS_APPEARANCE class={definition.id} resource={resource}", this);
    }

    // The DEFAULT body takes only the height; everything else is the class scan.
    private static string LookKey(string resource, string classId, GymCharacterSave look) =>
        resource + "|" + PlayerAppearance.HeightScale(look);

    /// <summary>Places a loaded character and restores resources clamped to the derived maxima.</summary>
    public void RestoreSessionState(
        bool useSpawn, Vector3 spawn, float facingDegrees, float health, float stamina)
    {
        if (IsSeatedOnBench)
        {
            StandUpFromBench();
        }
        if (useSpawn)
        {
            bool controllerWasEnabled = characterController != null && characterController.enabled;
            if (characterController != null)
            {
                characterController.enabled = false;
            }
            transform.SetPositionAndRotation(spawn, Quaternion.Euler(0f, facingDegrees, 0f));
            if (characterController != null)
            {
                characterController.enabled = controllerWasEnabled;
            }
        }
        planarVelocity = Vector3.zero;
        impactVelocity = Vector3.zero;
        verticalVelocity = 0f;
        IsDead = false;
        currentHealth = Mathf.Clamp(health, 1f, maxHealth);
        float capacity = GymExperienceService.Active != null
            ? GymExperienceService.Active.GetSprintCapacity()
            : 100f;
        sprintEnergy = Mathf.Clamp(stamina, 0f, capacity);
    }

    public void SetCinematicLock(bool locked)
    {
        cinematicLock = locked;
        if (locked)
        {
            planarVelocity = Vector3.zero;
            impactVelocity = Vector3.zero;
            verticalVelocity = 0f;
        }
    }

    public void SetCursorCaptured(bool captured)
    {
        LockCursor(captured);
    }

    public void SetCinematicPose(
        Vector3 worldPosition, Quaternion worldRotation,
        Vector3 cameraLocalPosition, Quaternion cameraLocalRotation)
    {
        if (playerCamera == null)
        {
            return;
        }

        if (characterController != null)
        {
            characterController.enabled = false;
        }

        transform.SetPositionAndRotation(worldPosition, worldRotation);
        playerCamera.transform.localPosition = cameraLocalPosition;
        playerCamera.transform.localRotation = cameraLocalRotation;
        rotationX = NormalizeCameraPitch(cameraLocalRotation.eulerAngles.x);
        planarVelocity = Vector3.zero;
        impactVelocity = Vector3.zero;
        verticalVelocity = 0f;
    }

    public void RestoreCinematicPose(
        Vector3 worldPosition, Quaternion worldRotation,
        Vector3 cameraLocalPosition, Quaternion cameraLocalRotation)
    {
        SetCinematicPose(worldPosition, worldRotation, cameraLocalPosition, cameraLocalRotation);
        if (characterController != null)
        {
            characterController.enabled = true;
        }
    }

    private static float NormalizeCameraPitch(float angle)
    {
        if (angle > 180f)
        {
            angle -= 360f;
        }

        return angle;
    }

    // The browser locks the pointer from its own mousedown handler, before
    // Unity sees the click. Tell it whether this frame is one where desktop
    // would capture on click (gameplay, no menu, dialogue or overlay), so a
    // click on a menu button never hides the cursor in WebGL.
    private bool cursorCaptureAllowedThisFrame;
    private int publishedCursorCaptureAllowed = -1;

    public bool CursorCaptureAllowedForVerification => cursorCaptureAllowedThisFrame;

    private void LateUpdate()
    {
        // A menu or dialogue opened later in this frame (Esc, talk) wins.
        if (GymPauseMenu.IsVisible || GymDialogueDirector.IsDialogueActive ||
            GymRadioSoundCloudPopup.IsAnyVisible)
        {
            cursorCaptureAllowedThisFrame = false;
        }
        PublishCursorCaptureAllowed();
    }

    private void OnDisable()
    {
        ResetSeatClockOnDisable();
        // The start screen disables the player; its menu clicks must never
        // lock the pointer.
        cursorCaptureAllowedThisFrame = false;
        PublishCursorCaptureAllowed();
    }

    private void PublishCursorCaptureAllowed()
    {
        int allowed = cursorCaptureAllowedThisFrame ? 1 : 0;
        if (allowed == publishedCursorCaptureAllowed)
        {
            return;
        }
        publishedCursorCaptureAllowed = allowed;
#if UNITY_WEBGL && !UNITY_EDITOR
        GymChaosSetPointerLockAllowed(allowed);
#endif
    }

    public void CaptureCursorForGameplay()
    {
        if (playerCamera == null || IsDead)
        {
            return;
        }

        // PLAY is already a trusted user gesture. Capture the cursor here so
        // the first gameplay frame is immediately ready for mouse look, while
        // suppressing the same click from becoming a punch or shove.
        suppressGameplayInputThisFrame = true;
#if UNITY_WEBGL && !UNITY_EDITOR
        // The WebGL canvas mousedown handler requests pointer lock directly
        // from the browser gesture before Unity invokes this callback.
        bool webGlCaptured = IsCursorCaptured;
        Cursor.visible = !webGlCaptured;
        showCursor = !webGlCaptured;
#else
        LockCursor(true);
#endif
        Debug.Log("GYMCHAOS_CURSOR_CAPTURED_AFTER_PLAY", this);
    }

    private void Start()
    {
        maxHealth = 200f;
        currentHealth = maxHealth;
        IsDead = false;
        sprintEnergy = 100f;
        characterController = GetComponent<CharacterController>();
        ApplyGameplayCharacterScale();

        if (playerCamera == null)
        {
            playerCamera = GetComponentInChildren<Camera>();
        }

        if (playerCamera != null)
        {
            cameraBaseLocalPosition = playerCamera.transform.localPosition;
            // The player model and enemies are both about 2.30 m tall. With
            // the player root at the CharacterController centre, this places
            // the first-person camera at the average enemy eye line instead
            // of looking down from the old 2.75 m player height.
            cameraBaseLocalPosition.y = characterController.height * 0.55f;
            playerCamera.transform.localPosition = cameraBaseLocalPosition;
        }

        playerColliders = GetComponentsInChildren<Collider>(true);
        CreateCarryAnchor();
        handRig = PlayerHandRig.Create(playerCamera.transform);
        if (handRig != null)
            handRig.LookKey = LookKey(PlayerHandRig.DefaultModelResource, null, GymSessionService.Active);
        GymArenaBootstrap.EnsureExists(this);
#if UNITY_WEBGL && !UNITY_EDITOR
        // Install the request handler before the first click. The browser
        // must receive requestPointerLock directly from that DOM gesture;
        // Unity's deferred Cursor.lockState call is too late for some pages.
        GymChaosInstallPointerLock();
#endif
        // Browsers only permit pointer lock from a focused user gesture.
        // Do not request it during WebGL startup; TryCaptureCursor() retries
        // the lock from the first real click on the game canvas instead.
        if (!GymArenaBootstrap.IsGameplayStarted)
        {
            LockCursor(false);
        }
        else if (Application.platform == RuntimePlatform.WebGLPlayer)
        {
            LockCursor(false);
        }
        else
        {
            LockCursor(true);
        }
    }

    private void ApplyGameplayCharacterScale()
    {
        float scale = EnemyFighter.GameplayScale;
        defaultHeight *= scale;
        crouchHeight *= scale;
        characterController.height = defaultHeight;
        characterController.radius *= scale;
        characterController.center *= scale;
        characterController.stepOffset *= scale;
        characterController.skinWidth *= scale;

        CapsuleCollider[] capsules = GetComponentsInChildren<CapsuleCollider>(true);
        for (int index = 0; index < capsules.Length; index++)
        {
            CapsuleCollider capsule = capsules[index];
            if (capsule == null || capsule.transform == transform)
            {
                continue;
            }
            capsule.height *= scale;
            capsule.radius *= scale;
            capsule.center *= scale;
        }
    }
    private void Update()
    {
        TickDeathReturn();
        if (playerCamera == null)
        {
            return;
        }

        suppressGameplayInputThisFrame = false;
        cursorCaptureAllowedThisFrame = false;
        TickHealthRegeneration();

        if (GymDialogueDirector.IsDialogueActive)
        {
            GymDialogueDirector.TickActiveInput(
                this,
                ReadExerciseActionPressed(),
                ReadPauseToggle());
            return;
        }

        if (GymPauseMenu.IsVisible)
        {
            GymPauseMenu.HandlePauseInput();
            return;
        }

        if (GymRadioSoundCloudPopup.IsAnyVisible)
        {
            return;
        }

        if (GymRaceDirector.IsChoiceOpen)
        {
            // End-of-race popup: a free, visible pointer for its buttons; a
            // click there must not re-lock the cursor.
            if (Cursor.lockState != CursorLockMode.None || !Cursor.visible)
            {
                LockCursor(false);
            }
            return;
        }

        if (GymRaceDirector.IsRaceActive)
        {
            // The kart owns the controls; Esc still pauses and a click
            // re-locks the pointer (WebGL drops it on a browser Esc).
            cursorCaptureAllowedThisFrame = true;
            if (!TryCaptureCursor())
            {
                HandleCursorToggle();
            }
            return;
        }

        if (GymExperienceService.Active != null &&
            GymExperienceService.Active.IsBlockingPlayerInput)
        {
            return;
        }

        if (cinematicLock)
        {
            return;
        }

        // Browsers reject the initial lock request because Start is not a
        // user gesture. Wait for a real click, then retry the same request so
        // the deployed build behaves like the editor without stealing the
        // click as an attack or shove.
        cursorCaptureAllowedThisFrame = !IsDead && pendingWeightStation == null;
        if (!IsDead && pendingWeightStation == null && TryCaptureCursor())
        {
            return;
        }

        if (IsDead)
        {
            HandleCursorToggle();
            return;
        }

        if (pendingWeightStation != null)
        {
            HandleWeightSelectionMode();
            return;
        }

        HandleCursorToggle();

        if (showCursor)
        {
            return;
        }

        if (IsSeatedOnBench)
        {
            HandleSeated();
            return;
        }

        if (pullUpMountTransitionActive)
        {
            HandlePullUpMountTransition();
            return;
        }

        if (activeExerciseStation != null)
        {
            HandleExerciseMode();
            return;
        }

        nearbyExerciseStation = GymExerciseStation.FindClosest(transform.position, 3.15f);
        nearbyRadio = GymRadio.FindClosest(transform.position, 3.1f);
        if (Time.unscaledTime >= nextPickupPromptScanTime)
        {
            nearbyPickup = heldItem == null ? FindBestPickup() : null;
            nearbyCorpse = heldItem == null && carriedCorpse == null && nearbyPickup == null
                ? FindCarryableCorpse() : null;
            nearbyTalkTarget = GymDialogueDirector.Active != null
                ? GymDialogueDirector.Active.FindNearbyTalkTarget(this)
                : null;
            nearbyHomelessTalk = nearbyTalkTarget == null && GymDialogueDirector.Active != null &&
                GymDialogueDirector.Active.FindNearbyHomeless(this) != null;
            nearbyBackRoomInteractable = GymExperienceService.Active != null
                ? GymExperienceService.Active.FindNearbyInteractable(transform.position, 3.1f)
                : null;
            nearbyBenchIndex = heldItem == null ? FindNearbyParkBench() : -1;
            nextPickupPromptScanTime = Time.unscaledTime + 0.12f;
        }
        if (ReadInteractPressed() && PrefersSitOverTalk() && SitOnBench(nearbyBenchIndex))
        {
            return;
        }
        if (GymDialogueDirector.TryStartNearby(this, ReadInteractPressed()))
        {
            return;
        }
        if (GymExperienceService.TryHandlePlayerInteraction(this, ReadInteractPressed()))
        {
            return;
        }
        // F triggers exactly the action its prompt shows.
        ContextAction fPressed = ContextAction.None;
        if (ReadExerciseStartPressed())
        {
            ResolveReceptionFKey(out bool radioOnF, out bool callFixerOnF);
            fPressed = ResolveContextAction(ContextKey.F, false, false, false, false, radioOnF,
                nearbyExerciseStation != null, callFixerOnF, CanShopNearby,
                dealer: CanDealNearby, race: CanRaceNearby);
        }
        if (fPressed == ContextAction.Race)
        {
            GymRaceDirector.Instance.TryStartFromSign(this);
            return;
        }
        if (fPressed == ContextAction.Dealer)
        {
            GymDealerShopUI.Open(this);
            return;
        }
        if (fPressed == ContextAction.Shop)
        {
            GymProteinShopUI.Open(this);
            return;
        }
        if (fPressed == ContextAction.Radio)
        {
            nearbyRadio.ToggleMusic();
            return;
        }
        if (fPressed == ContextAction.CallFixer)
        {
            CallFixerFromReception();
            return;
        }

        if (fPressed == ContextAction.Workout)
        {
            if (nearbyExerciseStation.RequiresWeightSelection)
            {
                OpenWeightSelection(nearbyExerciseStation);
            }
            else
            {
                BeginExercise(nearbyExerciseStation);
            }
            return;
        }

        HandleLook();
        HandleMovement();
        HandleCombatAndInteraction();
        UpdateHeldItem();
        UpdateCarriedCorpse();
        UpdateHands();
    }

    public void ReceiveImpact(Vector3 impulse)
    {
        if (IsDead || IsExercising)
        {
            return;
        }

        impactVelocity += new Vector3(impulse.x, 0f, impulse.z);
        verticalVelocity = Mathf.Max(verticalVelocity, impulse.y * 0.2f);
    }

    public void ReceiveEnemyPunch(float damage, Vector3 impulse, EnemyFighter attacker)
    {
        if (IsDead || damage <= 0f)
        {
            return;
        }

        if (IsSeatedOnBench)
        {
            StandUpFromBench();
        }
        currentHealth = Mathf.Clamp(currentHealth - damage, 0f, maxHealth);
        lastDamageTime = Time.time;
        ReceiveImpact(impulse);
        if (currentHealth <= 0f)
        {
            Die(attacker);
        }
    }

    /// <summary>A punch from another player: it hurts like an enemy punch and can kill.</summary>
    public void ReceivePlayerPunch(float damage, Vector3 impulse)
    {
        if (IsDead || damage <= 0f) return;
        ReceiveEnemyPunch(damage, impulse, null);
    }

    /// <summary>Where the player last died (for a respawn in place).</summary>
    public Vector3 LastDeathPosition { get; private set; }

    /// <summary>Back on its feet at a place, rested: used after a death in a room that stays up.</summary>
    public void RespawnAt(Vector3 position, float facingDegrees)
    {
        float capacity = GymExperienceService.Active != null ? GymExperienceService.Active.GetSprintCapacity() : 100f;
        RestoreSessionState(true, position, facingDegrees, maxHealth, capacity);
        deathReturnRequested = false;
        lastDamageTime = Time.time - 100f;
        CaptureCursorForGameplay();
    }

    public void RestoreHealth(float amount)
    {
        if (IsDead || amount <= 0f)
        {
            return;
        }

        currentHealth = Mathf.Min(HealthCeiling, currentHealth + amount);
    }

    public void RestorePerfectRepHealth()
    {
        RestoreHealth(perfectRepHeal);
    }

    /// <summary>Max health after the gear toll (the bar cannot refill past it).</summary>
    public float HealthCeiling => maxHealth * (1f - GymBuffs.MaxHealthToll01);

    /// <summary>Drops health that sits above the gear-lowered ceiling.</summary>
    public void EnforceHealthCeiling()
    {
        currentHealth = Mathf.Min(currentHealth, HealthCeiling);
    }

    /// <summary>Gear side effects: health loss that never kills on its own.</summary>
    public void ApplySideEffectDamage(float amount)
    {
        if (IsDead || amount <= 0f)
        {
            return;
        }
        currentHealth = Mathf.Max(Mathf.Min(1f, currentHealth), currentHealth - amount);
    }

    private void TickHealthRegeneration()
    {
        IsHealthRegenerating = false;
        if (IsDead)
        {
            return;
        }
        float drain = GymBuffs.HealthDrainPerSecond;
        if (drain > 0f)
        {
            ApplySideEffectDamage(drain * Time.deltaTime);
        }
        float ceiling = HealthCeiling;
        if (currentHealth > ceiling)
        {
            currentHealth = ceiling;
        }
        if (currentHealth >= ceiling)
        {
            return;
        }

        if (Time.time >= nextCombatThreatScanTime)
        {
            combatThreatActive = IsAnyEnemyAttacking();
            nextCombatThreatScanTime = Time.time + 0.25f;
        }
        if (combatThreatActive || Time.time - lastDamageTime < healthRegenDelay)
        {
            return;
        }

        IsHealthRegenerating = true;
        currentHealth = Mathf.Min(ceiling,
            currentHealth + healthRegenPerSecond * GymBuffs.GetMultiplier(GymBuffStat.HealthRegen) *
            Time.deltaTime);
    }

    private static bool IsAnyEnemyAttacking()
    {
        if (GymPoliceDirector.IsDispatchActive)
        {
            return true;
        }

        IReadOnlyList<EnemyFighter> fighters = EnemyFighter.RegisteredFighters;
        for (int i = 0; i < fighters.Count; i++)
        {
            EnemyFighter fighter = fighters[i];
            if (fighter != null && fighter.isActiveAndEnabled &&
                !fighter.IsDead && fighter.IsAggressive)
            {
                return true;
            }
        }
        return false;
    }

    private void OnControllerColliderHit(ControllerColliderHit hit)
    {
        Rigidbody body = hit.rigidbody;
        if (body == null || body.isKinematic)
        {
            return;
        }

        PickupItem item = body.GetComponent<PickupItem>();
        if (item == null || item.ItemType != WeightType.Ball)
        {
            return;
        }

        Vector3 pushDirection = Vector3.ProjectOnPlane(hit.moveDirection, Vector3.up);
        if (pushDirection.sqrMagnitude < 0.01f)
        {
            pushDirection = Vector3.ProjectOnPlane(planarVelocity, Vector3.up);
        }
        if (pushDirection.sqrMagnitude < 0.01f)
        {
            return;
        }

        float speed = Mathf.Max(planarVelocity.magnitude,
            new Vector2(hit.moveDirection.x, hit.moveDirection.z).magnitude);
        float impulse = Mathf.Lerp(0.45f, 2.2f,
            Mathf.InverseLerp(0f, runSpeed, speed));
        body.WakeUp();
        body.AddForceAtPosition(pushDirection.normalized * impulse,
            hit.point, ForceMode.Impulse);
    }

#if UNITY_EDITOR
    public void ResetMovementForVerification()
    {
        planarVelocity = Vector3.zero;
        impactVelocity = Vector3.zero;
        verticalVelocity = 0f;
    }
#endif

    private void Die(EnemyFighter attacker)
    {
        if (IsDead)
        {
            return;
        }
        if (IsSeatedOnBench)
        {
            StandUpFromBench();
        }

        IsDead = true;
        LastDeathPosition = transform.position;
        diedAtUnscaled = Time.unscaledTime;
        deathReturnRequested = false;
        currentHealth = 0f;
        GymBuffs.Clear();
        planarVelocity = Vector3.zero;
        impactVelocity = Vector3.zero;
        verticalVelocity = 0f;
        nearbyExerciseStation = null;
        pendingWeightStation = null;
        if (activeExerciseStation != null || pullUpMountTransitionActive)
        {
            EndExercise();
        }
        LockCursor(false);
        // Player death is a global end-of-round state: every living combat
        // enemy enters its looping Celebration clip, not only the attacker.
        EnemyFighter.CelebrateAllLivingEnemies();
    }

    private void HandleMovement()
    {
        Vector2 moveInput = ReadMoveInput();
        bool sprintHeld = ReadSprintHeld();
        bool crouchHeld = ReadCrouchHeld();
        crouchAmount = Mathf.MoveTowards(crouchAmount, crouchHeld ? 1f : 0f, 10f * Time.deltaTime);
        bool jumpPressed = ReadJumpPressed();

        GymExperienceService progression = GymExperienceService.Active;
        float sprintCapacity = progression != null
            ? progression.GetSprintCapacity()
            : 100f;
        sprintEnergy = Mathf.Clamp(sprintEnergy, 0f, sprintCapacity);
        bool sprinting = sprintHeld && !crouchHeld && sprintEnergy > SprintRestartThreshold;
        // Holding sprint on an empty reserve only stutters: recovery refills a
        // sliver and the next frame spends it. The state starts when the reserve
        // actually runs out (the movement threshold) and lasts until sprint is
        // released or the reserve has visibly recovered; movement is unchanged.
        bool sprintRequested = sprintHeld && !crouchHeld;
        if (!sprintRequested || sprintEnergy > SprintExhaustedReserve)
        {
            IsSprintExhausted = false;
        }
        else if (sprintEnergy <= SprintRestartThreshold)
        {
            IsSprintExhausted = true;
        }
        animationSprinting = sprinting;
        if (sprinting && moveInput.sqrMagnitude > 0.01f)
        {
            float drain = progression != null
                ? progression.GetSprintDrainPerSecond()
                : 18f;
            sprintEnergy = Mathf.Max(0f, sprintEnergy - drain * Time.deltaTime);
        }
        else
        {
            float recovery = progression != null
                ? progression.GetSprintRecoveryPerSecond()
                : 14f;
            sprintEnergy = Mathf.Min(
                sprintCapacity, sprintEnergy + recovery * Time.deltaTime);
        }

        bool grounded = characterController.isGrounded;
        if (grounded)
        {
            lastGroundedTime = Time.time;
        }

        float runMultiplier = sprinting && progression != null
            ? progression.GetSprintMultiplier()
            : 1f;
        float targetSpeed = crouchHeld ? crouchSpeed :
            (sprinting ? runSpeed * runMultiplier : walkSpeed);
        Vector3 wishDirection = (transform.forward * moveInput.y) + (transform.right * moveInput.x);
        wishDirection = Vector3.ClampMagnitude(wishDirection, 1f);
        Vector3 desiredVelocity = wishDirection * targetSpeed;

        if (grounded)
        {
            ApplyGroundFriction(moveInput);
            planarVelocity = Vector3.MoveTowards(planarVelocity, desiredVelocity, groundAcceleration * Time.deltaTime);

            if (verticalVelocity < 0f)
            {
                verticalVelocity = -2f;
            }

            if (jumpPressed || (ReadJumpHeld() && Time.time - lastGroundedTime <= jumpGraceTime))
            {
                verticalVelocity = jumpPower;
                grounded = false;
                GymAudio.Play2D(GymSoundEffect.Jump, 0.5f);
                JumpSoundCountForVerification++;
            }
        }
        else
        {
            ApplyAirAcceleration(wishDirection, targetSpeed, moveInput);
        }

        verticalVelocity -= gravity * Time.deltaTime;

        float desiredHeight = crouchHeld ? crouchHeight : defaultHeight;
        characterController.height = Mathf.Lerp(characterController.height, desiredHeight, 12f * Time.deltaTime);

        Vector3 cameraPosition = playerCamera.transform.localPosition;
        cameraPosition.y = Mathf.Lerp(
            cameraPosition.y, cameraBaseLocalPosition.y - crouchAmount * 0.34f, 12f * Time.deltaTime);
        playerCamera.transform.localPosition = cameraPosition;

        Vector3 totalMotion = planarVelocity + impactVelocity;
        totalMotion.y = verticalVelocity;
        characterController.Move(totalMotion * Time.deltaTime);
        impactVelocity = Vector3.Lerp(impactVelocity, Vector3.zero, 6f * Time.deltaTime);
        UpdateLandingSound();
    }

    // Landing cue: only after a real airborne phase, so stair steps and the
    // grounded flicker on slopes stay silent. Louder for harder landings.
    private void UpdateLandingSound()
    {
        if (!characterController.isGrounded)
        {
            if (!landingAirborne)
            {
                landingAirborne = true;
                landingAirborneSince = Time.time;
                landingPeakFallSpeed = 0f;
            }
            landingPeakFallSpeed = Mathf.Min(landingPeakFallSpeed, verticalVelocity);
            return;
        }

        if (!landingAirborne)
        {
            return;
        }

        landingAirborne = false;
        if (Time.time - landingAirborneSince >= LandingMinAirTime &&
            landingPeakFallSpeed <= -LandingMinFallSpeed)
        {
            float impact = Mathf.InverseLerp(
                LandingMinFallSpeed, 14f, -landingPeakFallSpeed);
            GymAudio.Play2D(GymSoundEffect.Land, Mathf.Lerp(0.35f, 0.85f, impact));
            LandSoundCountForVerification++;
        }
    }

    private void ApplyGroundFriction(Vector2 moveInput)
    {
        Vector3 horizontal = Vector3.ProjectOnPlane(planarVelocity, Vector3.up);
        float speed = horizontal.magnitude;
        if (speed <= 0.001f)
        {
            planarVelocity = Vector3.zero;
            return;
        }

        float control = moveInput.sqrMagnitude > 0.01f ? 0.35f : 1f;
        float drop = speed * groundFriction * control * Time.deltaTime;
        float newSpeed = Mathf.Max(speed - drop, 0f);
        if (newSpeed == speed)
        {
            return;
        }

        planarVelocity = horizontal.normalized * newSpeed;
    }

    private void ApplyAirAcceleration(Vector3 wishDirection, float targetSpeed, Vector2 moveInput)
    {
        if (wishDirection.sqrMagnitude <= 0.0001f)
        {
            return;
        }

        float cappedWishSpeed = Mathf.Min(targetSpeed, maxAirSpeed);
        float currentSpeedInWishDir = Vector3.Dot(planarVelocity, wishDirection);
        float addSpeed = cappedWishSpeed - currentSpeedInWishDir;
        if (addSpeed <= 0f)
        {
            return;
        }

        float strafeFactor = Mathf.Abs(moveInput.x) > 0.01f ? airStrafeMultiplier : 1f;
        float accelSpeed = airAcceleration * cappedWishSpeed * strafeFactor * Time.deltaTime;
        accelSpeed = Mathf.Min(accelSpeed, addSpeed);
        planarVelocity += wishDirection * accelSpeed;

        float planarSpeed = planarVelocity.magnitude;
        if (planarSpeed > maxAirSpeed && Vector3.Dot(planarVelocity.normalized, wishDirection) > 0.5f)
        {
            planarVelocity = planarVelocity.normalized * maxAirSpeed;
        }
    }

    private void HandleLook()
    {
        if (showCursor || !IsCursorCaptured)
        {
            return;
        }

        Vector2 lookInput = ReadLookInput();
        rotationX += -lookInput.y * lookSpeed;
        rotationX = Mathf.Clamp(rotationX, -lookXLimit, lookXLimit);

        playerCamera.transform.localRotation = Quaternion.Euler(rotationX, 0f, 0f);
        transform.rotation *= Quaternion.Euler(0f, lookInput.x * lookSpeed, 0f);
    }

    private void HandleCombatAndInteraction()
    {
        if (suppressGameplayInputThisFrame)
        {
            return;
        }

        if (ReadInteractPressed())
        {
            if (carriedCorpse != null)
            {
                DropCarriedCorpse();
            }
            else if (heldItem != null)
            {
                DropHeldItem();
            }
            else
            {
                TryPickupItem();
            }
        }

        if (ReadAttackPressed() && Time.time >= lastAttackTime + attackCooldown)
        {
            lastAttackTime = Time.time;

            if (carriedCorpse != null)
            {
                ThrowCarriedCorpse();
            }
            else if (heldItem != null)
            {
                ThrowHeldItem();
            }
            else
            {
                PerformPunch();
            }
        }

        if (ReadSecondaryAttackPressed() && Time.time >= lastAttackTime + attackCooldown * 0.65f)
        {
            lastAttackTime = Time.time;
            PerformShove();
        }
    }

    private void PerformPunch()
    {
        Vector3 punchSoundPosition = transform.position +
            Vector3.up * (characterController.height * 0.58f) +
            transform.forward * 0.42f;
        GymAudio.Play(GymSoundEffect.PunchAction, punchSoundPosition, 0.58f);

        if (handRig != null)
        {
            handRig.TriggerPunch(useRightHandNext);
            useRightHandNext = !useRightHandNext;
        }

        Vector3 origin = playerCamera.transform.position;
        Vector3 aimPoint = origin + playerCamera.transform.forward * punchRange +
                           playerCamera.transform.up * PlayerPunchAimLift;
        Vector3 direction = (aimPoint - origin).normalized;
        GymNetPvp.LocalPunch(origin, direction);
        if (!TryResolvePunchHit(origin, ref direction, out RaycastHit hit))
        {
            return;
        }

        GymExperienceService progression = GymExperienceService.Active;
        float strengthForce = progression != null
            ? progression.GetStrengthForceMultiplier()
            : 1f;
        Vector3 impulse = direction * punchForce * strengthForce +
            Vector3.up * (1.2f * strengthForce);

        GymHomelessAgent hank = hit.collider.GetComponentInParent<GymHomelessAgent>();
        if (hank != null && !hank.IsDead)
        {
            GymAudio.Play(GymSoundEffect.PunchFeedback, hit.point, 1f);
            hank.KnockOut(impulse * 1.6f, hit.point);
            return;
        }

        EnemyFighter enemy = ResolvePunchedEnemy(hit);
        if (enemy != null)
        {
            GymAudio.Play(GymSoundEffect.PunchFeedback, hit.point, 1f);
            bool onePunch = progression != null &&
                progression.StrengthUltimateApplies(enemy);
            float damage = onePunch ? enemy.CurrentHealth :
                (progression != null
                    ? progression.ScaleStrengthDamage(5f)
                    : 5f);
            enemy.TakeMeleeHit(impulse, damage, punchStun);
            progression?.RegisterCombatHit(enemy);
            if (enemy.IsDead)
            {
                progression?.RegisterEnemyDefeat(enemy);
            }
            BloodSplatter.SpawnOnBody(enemy, hit.point, hit.normal, 0.82f, hit.collider.transform);
        }

        GymExperienceService service = progression;
        GlassShatterPanel unarmedPanel = hit.collider.GetComponentInParent<GlassShatterPanel>();
        if (service != null && service.HasStrengthUltimate && unarmedPanel != null &&
            unarmedPanel.ShatterFromPowerImpact(hit.point, hit.normal, impulse))
        {
            Debug.Log("GYMCHAOS_STRENGTH_MIRROR_BREAK", unarmedPanel);
        }

        PickupItem pickup = hit.collider.GetComponentInParent<PickupItem>();
        if (pickup != null)
        {
            pickup.MarkAsMeleePushed();
            pickup.ApplyImpact(impulse * 0.7f);
        }

        Rigidbody body = hit.rigidbody;
        if (body != null && enemy == null)
        {
            body.AddForceAtPosition(impulse, hit.point, ForceMode.Impulse);
        }

    }

    private void PerformShove()
    {
        if (heldItem != null && (heldItem.ItemType == WeightType.Barbell ||
            heldItem.ItemType == WeightType.EzBar || heldItem.ItemType == WeightType.Radio))
        {
            handRig?.TriggerHeldShove(GetHeldShoveVisualReach(), heldBarShoveDuration);
            PerformHeldBarShove();
            return;
        }

        if (heldItem != null && IsPlateType(heldItem.ItemType))
        {
            handRig?.TriggerHeldShove(GetHeldShoveVisualReach(), heldPlateShoveDuration);
            PerformHeldPlateShove();
            return;
        }

        handRig?.TriggerShove();

        Vector3 origin = transform.position + Vector3.up * (characterController.height * 0.45f);
        int hitCount = Physics.OverlapSphereNonAlloc(origin + transform.forward * 1.05f, 1.1f, overlapHits, ~0, QueryTriggerInteraction.Collide);
        GymExperienceService progression = GymExperienceService.Active;
        float strengthForce = progression != null
            ? progression.GetStrengthForceMultiplier()
            : 1f;
        Vector3 impulse = transform.forward * shoveForce * strengthForce +
            Vector3.up * (0.75f * strengthForce);
        HashSet<EnemyFighter> damagedFighters = new HashSet<EnemyFighter>();

        for (int i = 0; i < hitCount; i++)
        {
            Collider hit = overlapHits[i];
            if (hit == null || hit.transform.IsChildOf(transform))
            {
                continue;
            }

            EnemyFighter enemy = hit.GetComponentInParent<EnemyFighter>();
            if (!IsTightEnemySurface(enemy, hit))
            {
                enemy = null;
            }
            if (enemy != null && damagedFighters.Add(enemy))
            {
                float damage = GymExperienceService.Active != null
                    ? GymExperienceService.Active.ScaleStrengthDamage(2f)
                    : 2f;
                enemy.TakeMeleeHit(impulse, damage, shoveStun);
                GymExperienceService.Active?.RegisterCombatHit(enemy);
                if (enemy.IsDead)
                {
                    GymExperienceService.Active?.RegisterEnemyDefeat(enemy);
                }
            }

            PickupItem pickup = hit.GetComponentInParent<PickupItem>();
            if (pickup != null)
            {
                pickup.MarkAsMeleePushed();
                pickup.ApplyImpact(impulse * 0.65f);
            }

            Rigidbody body = hit.attachedRigidbody;
            if (body != null && enemy == null)
            {
                body.AddForce(impulse, ForceMode.Impulse);
            }
        }
    }

    private void PerformHeldBarShove()
    {
        heldBarShoveTimer = heldBarShoveDuration;
        heldItemShoveDirection = playerCamera.transform.forward;

        Vector3 origin = playerCamera.transform.position;
        Vector3 direction = heldItemShoveDirection;
        if (!Physics.SphereCast(origin, heldBarShoveRadius, direction, out RaycastHit hit, heldBarShoveRange, ~0, QueryTriggerInteraction.Collide))
        {
            return;
        }

        GymExperienceService progression = GymExperienceService.Active;
        float strengthForce = progression != null
            ? progression.GetStrengthForceMultiplier()
            : 1f;
        Vector3 impulse = direction * heldBarShoveForce * strengthForce +
            Vector3.up * (0.6f * strengthForce);
        EnemyFighter enemy = hit.collider.GetComponentInParent<EnemyFighter>();
        if (!IsTightEnemySurface(enemy, hit.collider))
        {
            enemy = null;
        }
        if (enemy != null)
        {
            float baseDamage = heldItem.ItemType == WeightType.Barbell
                ? 15f
                : heldItem.ItemType == WeightType.Radio
                    ? heldItem.GetImpactDamage(heldBarShoveForce) * 0.7f
                    : 5f;
            float damage = progression != null
                ? progression.ScaleStrengthDamage(baseDamage)
                : baseDamage;
            enemy.TakeMeleeHit(impulse, damage, shoveStun);
            progression?.RegisterCombatHit(enemy);
            if (enemy.IsDead)
            {
                progression?.RegisterEnemyDefeat(enemy);
            }
            BloodSplatter.SpawnOnBody(
                enemy, hit.point, hit.normal,
                BloodSplatter.GetHeldShoveScale(heldItem.ItemType, heldItem.BaseMass),
                hit.collider.transform);
        }

        PickupItem pickup = hit.collider.GetComponentInParent<PickupItem>();
        if (pickup != null && pickup != heldItem)
        {
            pickup.MarkAsMeleePushed();
            pickup.ApplyImpact(impulse * 0.65f);
        }

        TryShatterGlassFromHeldImpact(hit, impulse);

        Rigidbody body = hit.rigidbody;
        if (body != null && enemy == null)
        {
            body.AddForceAtPosition(impulse, hit.point, ForceMode.Impulse);
        }
    }

    private void PerformHeldPlateShove()
    {
        heldBarShoveTimer = heldPlateShoveDuration;
        heldItemShoveDirection = GetFlatThrowDirection();

        Vector3 origin = playerCamera.transform.position;
        Vector3 direction = heldItemShoveDirection;
        if (!Physics.SphereCast(origin, heldPlateShoveRadius, direction, out RaycastHit hit, heldPlateShoveRange, ~0, QueryTriggerInteraction.Collide))
        {
            return;
        }

        GymExperienceService progression = GymExperienceService.Active;
        float strengthForce = progression != null
            ? progression.GetStrengthForceMultiplier()
            : 1f;
        Vector3 impulse = direction * heldPlateShoveForce * strengthForce;
        EnemyFighter enemy = hit.collider.GetComponentInParent<EnemyFighter>();
        if (!IsTightEnemySurface(enemy, hit.collider))
        {
            enemy = null;
        }
        if (enemy != null)
        {
            float damage = progression != null
                ? progression.ScaleStrengthDamage(heldItem.BaseMass * 0.75f)
                : heldItem.BaseMass * 0.75f;
            enemy.TakeMeleeHit(impulse, damage, shoveStun);
            progression?.RegisterCombatHit(enemy);
            if (enemy.IsDead)
            {
                progression?.RegisterEnemyDefeat(enemy);
            }
            BloodSplatter.SpawnOnBody(
                enemy, hit.point, hit.normal,
                BloodSplatter.GetHeldShoveScale(heldItem.ItemType, heldItem.BaseMass),
                hit.collider.transform);
        }

        PickupItem pickup = hit.collider.GetComponentInParent<PickupItem>();
        if (pickup != null && pickup != heldItem)
        {
            pickup.MarkAsMeleePushed();
            pickup.ApplyImpact(impulse * 0.6f);
        }

        TryShatterGlassFromHeldImpact(hit, impulse);

        Rigidbody body = hit.rigidbody;
        if (body != null && enemy == null)
        {
            body.AddForceAtPosition(impulse, hit.point, ForceMode.Impulse);
        }
    }

    private void TryShatterGlassFromHeldImpact(RaycastHit hit, Vector3 impulse)
    {
        if (heldItem == null || !heldItem.IsThrowableWeapon || hit.collider == null)
        {
            return;
        }

        GlassShatterPanel panel = hit.collider.GetComponentInParent<GlassShatterPanel>();
        panel?.ShatterFromPlayerImpact(heldItem, hit.point, hit.normal, impulse);
    }

    private void TryPickupItem()
    {
        PickupItem candidate = FindBestPickup();
        if (candidate == null)
        {
            // Nothing to lift: a strong enough player lifts a body instead.
            TryPickupCorpse();
            return;
        }

        heldItem = candidate;
        heldItem.PickUp(carryAnchor, playerCamera.transform.forward, playerColliders);
        GymAudio.Play2D(GymSoundEffect.Pickup, 0.6f);
        if (handRig != null)
        {
            handRig.SetHolding(true);
        }
    }

    private void DropHeldItem()
    {
        if (heldItem == null)
        {
            return;
        }

        heldItem.Drop(transform.forward * 2f + Vector3.up, playerColliders, collisionRestoreDelay);
        heldItem = null;
        GymAudio.Play2D(GymSoundEffect.ItemDrop, 0.45f);
        if (handRig != null)
        {
            handRig.SetHolding(false);
        }
    }

    private void ThrowHeldItem()
    {
        if (heldItem == null)
        {
            return;
        }
        bool isPlateThrow = IsPlateType(heldItem.ItemType);

        if (handRig != null)
        {
            handRig.TriggerThrow(useRightThrowNext, isPlateThrow);
            handRig.SetHolding(false);
        }

        bool allowSpin = !isPlateThrow;
        Vector3 throwDirection = isPlateThrow ? GetFlatThrowDirection() : (playerCamera.transform.forward + Vector3.up * 0.12f).normalized;
        GymExperienceService progression = GymExperienceService.Active;
        float strengthForce = progression != null
            ? progression.GetStrengthForceMultiplier()
            : 1f;
        float scaledThrowForce = (throwForce + heldItem.BaseMass * 0.9f) * strengthForce;
        Vector3 throwImpulse = isPlateThrow
            ? GetPlateThrowImpulse(throwDirection, heldItem.BaseMass)
            : throwDirection * scaledThrowForce +
              Vector3.up * (upwardThrowForce * strengthForce);

        heldItem.Throw(throwImpulse, playerColliders, collisionRestoreDelay, allowSpin);
        heldItem = null;
        GymAudio.Play2D(GymSoundEffect.ItemDrop, 0.75f);
        useRightThrowNext = !useRightThrowNext;
    }

    private void UpdateHeldItem()
    {
        if (heldItem == null || carryAnchor == null)
        {
            return;
        }

        if (heldBarShoveTimer > 0f)
        {
            heldBarShoveTimer = Mathf.Max(0f, heldBarShoveTimer - Time.deltaTime);
        }

        float shoveOffset = 0f;
        Quaternion targetRotation = carryAnchor.rotation;
        if (heldBarShoveTimer > 0f && (heldItem.ItemType == WeightType.Barbell ||
            heldItem.ItemType == WeightType.EzBar || heldItem.ItemType == WeightType.Radio))
        {
            float normalized = 1f - (heldBarShoveTimer / heldBarShoveDuration);
            shoveOffset = Mathf.Sin(normalized * Mathf.PI) * GetHeldShoveVisualReach();
        }
        else if (heldBarShoveTimer > 0f && IsPlateType(heldItem.ItemType))
        {
            float normalized = 1f - (heldBarShoveTimer / heldPlateShoveDuration);
            shoveOffset = Mathf.Sin(normalized * Mathf.PI) * GetHeldShoveVisualReach();
            targetRotation = Quaternion.LookRotation(heldItemShoveDirection.sqrMagnitude > 0.001f ? heldItemShoveDirection : GetFlatThrowDirection(), Vector3.up);
        }

        Vector3 shoveDirection = heldItemShoveDirection.sqrMagnitude > 0.001f ? heldItemShoveDirection : playerCamera.transform.forward;
        Vector3 targetPosition = carryAnchor.position + shoveDirection * shoveOffset;
        heldItem.FollowCarryAnchor(targetPosition, targetRotation, carrySmoothness);
    }

    private float GetHeldShoveVisualReach()
    {
        if (heldItem == null)
        {
            return 0f;
        }
        return IsPlateType(heldItem.ItemType)
            ? Mathf.Min(heldPlateShoveReach, 0.58f)
            : Mathf.Min(heldBarShoveReach, 0.72f);
    }

    private void UpdateHands()
    {
        if (handRig == null)
        {
            return;
        }

        Vector3 planarVelocity = new Vector3(characterController.velocity.x, 0f, characterController.velocity.z);
        float moveAmount = Mathf.Clamp01(planarVelocity.magnitude / Mathf.Max(runSpeed, 0.01f));
        handRig.Tick(moveAmount, crouchAmount, animationSprinting, characterController.isGrounded);
        handRig.SetHolding(heldItem != null);
    }

    private Vector3 GetFlatThrowDirection()
    {
        Vector3 flatDirection = Vector3.ProjectOnPlane(playerCamera.transform.forward, Vector3.up).normalized;
        if (flatDirection.sqrMagnitude < 0.001f)
        {
            flatDirection = transform.forward;
        }

        return flatDirection;
    }

    private static bool IsPlateType(WeightType itemType)
    {
        return itemType == WeightType.Plate || itemType == WeightType.Plate5 ||
               itemType == WeightType.Plate10 || itemType == WeightType.Plate20;
    }

    private readonly RaycastHit[] punchCastHits = new RaycastHit[24];
    private const float PunchAssistRadius = 0.55f;
    private const float PunchAssistMaxAngle = 28f;

    // A single SphereCast stopped at the first collider, so loose props,
    // nametag triggers or the enemy's disabled root capsule swallowed many
    // punches that visibly connected. Collect every hit along the aim line
    // instead and take the nearest valid body; when the thin cast misses,
    // retry with a wider sphere and accept a body only inside a small aim
    // cone, so punches land without longer arms or retimed animation.
    private bool TryResolvePunchHit(Vector3 origin, ref Vector3 direction, out RaycastHit best)
    {
        if (FindPunchHit(origin, direction, punchRadius, punchRange, false, out best))
        {
            return true;
        }
        if (FindPunchHit(origin, direction, PunchAssistRadius, punchRange + 0.2f, true, out best))
        {
            Vector3 toTarget = best.point - origin;
            if (toTarget.sqrMagnitude > 0.0001f &&
                Vector3.Angle(direction, toTarget) <= PunchAssistMaxAngle)
            {
                direction = toTarget.normalized;
                return true;
            }
        }
        // Fall back to the first solid surface so props and glass still react.
        return Physics.SphereCast(origin, punchRadius, direction, out best, punchRange,
            ~0, QueryTriggerInteraction.Ignore) && !IsOwnCollider(best.collider);
    }

    private bool FindPunchHit(Vector3 origin, Vector3 direction, float radius, float range,
        bool bodiesOnly, out RaycastHit best)
    {
        best = default;
        int count = Physics.SphereCastNonAlloc(origin, radius, direction, punchCastHits, range,
            ~0, QueryTriggerInteraction.Collide);
        float bestDistance = float.MaxValue;
        bool found = false;
        for (int i = 0; i < count; i++)
        {
            RaycastHit candidate = punchCastHits[i];
            Collider collider = candidate.collider;
            if (collider == null || IsOwnCollider(collider) || candidate.distance <= 0f)
            {
                continue;
            }
            bool body = IsPunchBody(collider);
            if (!body && (bodiesOnly || collider.isTrigger))
            {
                continue;
            }
            // Bodies win ties against props a few centimetres in front of them.
            float distance = candidate.distance - (body ? 0.25f : 0f);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = candidate;
                found = true;
            }
        }
        return found;
    }

    private static bool IsPunchBody(Collider collider)
    {
        GymHomelessAgent hank = collider.GetComponentInParent<GymHomelessAgent>();
        if (hank != null)
        {
            return !hank.IsDead && (!collider.isTrigger || hank.IsHitVolume(collider));
        }
        EnemyFighter enemy = collider.GetComponentInParent<EnemyFighter>();
        return enemy != null && !enemy.IsDead && IsTightEnemySurface(enemy, collider);
    }

    private bool IsOwnCollider(Collider collider)
    {
        return collider.transform == transform || collider.transform.IsChildOf(transform);
    }

    private static bool IsTightEnemySurface(EnemyFighter enemy, Collider hitCollider)
    {
        if (enemy == null || hitCollider == null)
        {
            return false;
        }

        if (!hitCollider.enabled || hitCollider.isTrigger)
        {
            return false;
        }

        EnemyMeshHitboxRig hitboxRig = enemy.GetComponent<EnemyMeshHitboxRig>();
        if (hitboxRig != null)
        {
            // Once the animated rig exists, only its moving body-part
            // colliders are valid combat surfaces. The broad root capsule is
            // deliberately disabled and must never become a hidden damage
            // volume during external-model loading or animation handoff.
            return hitboxRig.IsTightCombatSurface(hitCollider);
        }

        // Keep the temporary fallback for enemies that have not produced an
        // animated rig yet, but never accept a collider on an unrelated
        // hierarchy or a disabled root.
        return hitCollider.transform != enemy.transform &&
               hitCollider.transform.IsChildOf(enemy.transform);
    }

    private Vector3 GetPlateThrowImpulse(Vector3 direction, float plateMass)
    {
        // Preserve the previous Plate5 throw exactly, then make heavier plates
        // travel only slightly less far and begin dropping a little sooner.
        float mass01 = Mathf.InverseLerp(5f, 20f, plateMass);
        float distanceScale = Mathf.Lerp(1f, 0.90f, mass01);
        float downwardSpeed = Mathf.Lerp(0f, 0.65f, mass01);
        float strengthForce = GymExperienceService.Active != null
            ? GymExperienceService.Active.GetStrengthForceMultiplier()
            : 1f;
        float plate5Speed = (throwForce + 5f * 0.9f + 8f) * strengthForce;
        return direction * (plate5Speed * distanceScale) + Vector3.down * downwardSpeed;
    }

    private PickupItem FindBestPickup()
    {
        Vector3 playerCenter = transform.position + Vector3.up * Mathf.Max(characterController.height * 0.45f, 0.9f);
        Vector3 viewOrigin = playerCamera.transform.position;
        Vector3 viewForward = playerCamera.transform.forward;
        PickupItem bestItem = null;
        float bestScore = float.MinValue;
        inspectedPickupItems.Clear();

        int hitCount = Physics.OverlapSphereNonAlloc(playerCenter, interactRange, pickupHits, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hitCount; i++)
        {
            Collider candidateCollider = pickupHits[i];
            if (candidateCollider == null || candidateCollider.transform.IsChildOf(transform))
            {
                continue;
            }

            PickupItem item = candidateCollider.GetComponentInParent<PickupItem>();
            item = ResolveMountedPickup(item);
            if (item == null || item.IsHeld || !item.IsThrowableWeapon ||
                !inspectedPickupItems.Add(item))
            {
                continue;
            }

            Vector3 closestPoint = GetClosestPickupPoint(item, playerCenter);
            Vector3 toItem = closestPoint - playerCenter;
            float distanceSqr = toItem.sqrMagnitude;
            if (distanceSqr > interactRange * interactRange)
            {
                continue;
            }

            Vector3 toViewPoint = GetClosestPickupPoint(item, viewOrigin) - viewOrigin;
            if (toViewPoint.sqrMagnitude <= 0.0001f)
            {
                toViewPoint = item.transform.position - viewOrigin;
            }

            float alignment = Vector3.Dot(viewForward, toViewPoint.normalized);
            bool weightStandPlate = IsWeightStandPlate(item);
            float requiredAlignment = weightStandPlate
                ? Mathf.Min(0.08f, pickupLookDotThreshold)
                : pickupLookDotThreshold;
            if (alignment < requiredAlignment)
            {
                continue;
            }

            // Proximity alone must never select props through locker-room or
            // gym walls. Only the candidate hierarchy may be first blocker.
            if (!HasPickupLineOfSight(item, viewOrigin, toViewPoint))
            {
                continue;
            }

            float score = alignment * (weightStandPlate ? 2f : 3f) -
                Mathf.Sqrt(distanceSqr) * (weightStandPlate ? 0.65f : 0.4f);
            if (score > bestScore)
            {
                bestScore = score;
                bestItem = item;
            }
        }

        return bestItem;
    }

    private bool HasPickupLineOfSight(
        PickupItem item, Vector3 origin, Vector3 directionToItem)
    {
        float distance = directionToItem.magnitude;
        if (item == null || distance <= 0.001f)
        {
            return item != null;
        }

        RaycastHit[] hits = Physics.RaycastAll(
            origin, directionToItem / distance, distance + 0.06f,
            ~0, QueryTriggerInteraction.Ignore);
        System.Array.Sort(hits, (left, right) =>
            left.distance.CompareTo(right.distance));
        for (int i = 0; i < hits.Length; i++)
        {
            Collider hit = hits[i].collider;
            if (hit == null || hit.transform.IsChildOf(transform))
            {
                continue;
            }
            PickupItem hitItem = hit.GetComponentInParent<PickupItem>();
            return hitItem == item;
        }
        return false;
    }

    private static PickupItem ResolveMountedPickup(PickupItem candidate)
    {
        if (candidate == null || !IsPlateType(candidate.ItemType))
        {
            return candidate;
        }

        GymMountedWeightMarker mountedMarker =
            candidate.GetComponentInParent<GymMountedWeightMarker>();
        PickupItem mountedBar = mountedMarker != null
            ? mountedMarker.GetComponent<PickupItem>()
            : null;
        if (mountedBar != null && mountedBar.IsWorkoutLocked)
        {
            // A gym member is lifting this bar: neither it nor its plates.
            return null;
        }
        return mountedBar != null && mountedBar.IsThrowableWeapon
            ? mountedBar
            : candidate;
    }

    private static bool IsWeightStandPlate(PickupItem item)
    {
        if (item == null || !IsPlateType(item.ItemType))
        {
            return false;
        }

        Transform current = item.transform;
        while (current != null)
        {
            if (ContainsNormalizedWeightStandFlat(current.name))
            {
                return true;
            }
            current = current.parent;
        }
        return false;
    }

    private static bool ContainsNormalizedWeightStandFlat(string value)
    {
        const string marker = "weightstandflat";
        int markerIndex = 0;
        for (int i = 0; i < value.Length; i++)
        {
            char character = value[i];
            if (character == ' ' || character == '_' || character == '-')
            {
                continue;
            }

            char normalizedCharacter = char.ToLowerInvariant(character);
            if (normalizedCharacter == marker[markerIndex])
            {
                markerIndex++;
                if (markerIndex == marker.Length)
                {
                    return true;
                }
            }
            else
            {
                markerIndex = normalizedCharacter == marker[0] ? 1 : 0;
            }
        }
        return false;
    }

    private Vector3 GetClosestPickupPoint(PickupItem item, Vector3 origin)
    {
        pickupColliderScratch.Clear();
        Transform itemTransform = item != null ? item.transform : null;
        if (itemTransform == null)
        {
            return origin;
        }

        Vector3 closest = itemTransform.position;
        float closestDistance = (closest - origin).sqrMagnitude;
        try
        {
            item.GetComponentsInChildren<Collider>(true, pickupColliderScratch);
            for (int i = 0; i < pickupColliderScratch.Count; i++)
            {
                Collider collider = pickupColliderScratch[i];
                if (collider == null || !collider.enabled)
                {
                    continue;
                }
                Vector3 point = collider.ClosestPoint(origin);
                float distance = (point - origin).sqrMagnitude;
                if (distance < closestDistance)
                {
                    closest = point;
                    closestDistance = distance;
                }
            }
        }
        finally
        {
            pickupColliderScratch.Clear();
        }

        return closest;
    }

    private void CreateCarryAnchor()
    {
        Transform existing = transform.Find("CarryAnchor");
        if (existing != null)
        {
            carryAnchor = existing;
            return;
        }

        GameObject anchor = new GameObject("CarryAnchor");
        carryAnchor = anchor.transform;
        carryAnchor.SetParent(playerCamera.transform, false);
        carryAnchor.localPosition = new Vector3(0.34f, -0.28f, carryDistance);
        carryAnchor.localRotation = Quaternion.identity;
    }

    private void HandleCursorToggle()
    {
        if (!ReadPauseToggle() || GymPauseMenu.IsVisible)
        {
            return;
        }

        if (IsDead)
        {
            if (IsCursorCaptured)
            {
                LockCursor(false);
            }
            return;
        }

        if (activeExerciseStation != null || pendingWeightStation != null ||
            pullUpMountTransitionActive ||
            (GymExperienceService.Active != null &&
             GymExperienceService.Active.IsBlockingPlayerInput))
        {
            return;
        }

        if (IsCursorCaptured)
        {
            LockCursor(false);
        }
        GymPauseMenu.Open(this);
    }

    private void BeginExercise(GymExerciseStation station)
    {
        if (station == null || activeExerciseStation != null ||
            pullUpMountTransitionActive)
        {
            return;
        }

        if (GymExperienceService.Active != null &&
            !GymExperienceService.Active.CanStartWorkout())
        {
            return;
        }

        // Reserve before moving the player into the authored exercise pose.
        // The nearby query normally filters occupied treadmills, but this
        // second check closes the race where an enemy claims the belt between
        // the query and the F key press.
        if (!station.TryReserveForPlayer(this))
        {
            nearbyExerciseStation = null;
            return;
        }

        if (heldItem != null)
        {
            DropHeldItem();
        }

        positionBeforeExercise = transform.position;
        rotationBeforeExercise = transform.rotation;
        cameraPositionBeforeExercise = playerCamera.transform.localPosition;
        cameraRotationBeforeExercise = playerCamera.transform.localRotation;
        cameraFieldOfViewBeforeExercise = playerCamera.fieldOfView;
        planarVelocity = Vector3.zero;
        impactVelocity = Vector3.zero;
        verticalVelocity = 0f;

        characterController.enabled = false;
        LockCursor(true);

        if (station.ExerciseType == GymExerciseType.PullUps)
        {
            BeginPullUpMountTransition(station);
            return;
        }

        activeExerciseStation = station;
        transform.SetPositionAndRotation(station.PlayerPosition, station.PlayerRotation);
        station.BeginSession(playerCamera.transform);
        station.GetCameraPose(out Vector3 cameraPosition, out Quaternion cameraRotation);
        playerCamera.transform.localPosition = cameraPosition;
        playerCamera.transform.localRotation = cameraRotation;
        if (handRig != null)
        {
            handRig.gameObject.SetActive(false);
        }
    }

    private void BeginPullUpMountTransition(GymExerciseStation station)
    {
        pullUpMountStation = station;
        pullUpMountTransitionActive = true;
        pullUpMountElapsed = 0f;
        pullUpMountStartPosition = transform.position;
        pullUpMountStartRotation = transform.rotation;
        pullUpMountTargetPosition = station.PlayerPosition;
        pullUpMountTargetRotation = station.PlayerRotation;
        pullUpMountStartCameraPosition = playerCamera.transform.localPosition;
        pullUpMountStartCameraRotation = playerCamera.transform.localRotation;
        station.GetCameraPose(
            out pullUpMountTargetCameraPosition,
            out pullUpMountTargetCameraRotation);

        // The controller is disabled only for this short authored mount so
        // input and collision resolution cannot fight the jump arc. The root
        // is still moved every frame, so the player sees the approach instead
        // of receiving the old instant teleport to the bar.
        if (handRig != null)
        {
            handRig.gameObject.SetActive(true);
        }
    }

    private void HandlePullUpMountTransition()
    {
        if (pullUpMountStation == null)
        {
            EndExercise();
            return;
        }

        if (ReadExerciseExitPressed())
        {
            EndExercise();
            return;
        }

        pullUpMountElapsed += Time.deltaTime;
        float rawT = Mathf.Clamp01(
            pullUpMountElapsed / Mathf.Max(0.01f, PullUpMountDuration));
        float easedT = Mathf.SmoothStep(0f, 1f, rawT);
        Vector3 mountPosition = Vector3.Lerp(
            pullUpMountStartPosition, pullUpMountTargetPosition, easedT);
        mountPosition.y += Mathf.Sin(rawT * Mathf.PI) * PullUpMountJumpHeight;
        Quaternion mountRotation = Quaternion.Slerp(
            pullUpMountStartRotation, pullUpMountTargetRotation, easedT);
        transform.SetPositionAndRotation(mountPosition, mountRotation);

        playerCamera.transform.localPosition = Vector3.Lerp(
            pullUpMountStartCameraPosition,
            pullUpMountTargetCameraPosition,
            easedT);
        Quaternion worldCameraRotation = Quaternion.Slerp(
            pullUpMountStartRotation * pullUpMountStartCameraRotation,
            pullUpMountTargetRotation * pullUpMountTargetCameraRotation,
            easedT);
        playerCamera.transform.localRotation = Quaternion.Inverse(mountRotation) *
            worldCameraRotation;

        if (rawT >= 1f)
        {
            FinishPullUpMountTransition();
        }
    }

    private void FinishPullUpMountTransition()
    {
        GymExerciseStation station = pullUpMountStation;
        pullUpMountTransitionActive = false;
        pullUpMountStation = null;
        pullUpMountElapsed = 0f;
        transform.SetPositionAndRotation(
            pullUpMountTargetPosition, pullUpMountTargetRotation);
        playerCamera.transform.localPosition = pullUpMountTargetCameraPosition;
        playerCamera.transform.localRotation = pullUpMountTargetCameraRotation;

        activeExerciseStation = station;
        station.BeginSession(playerCamera.transform);
        station.GetCameraPose(out Vector3 cameraPosition, out Quaternion cameraRotation);
        playerCamera.transform.localPosition = cameraPosition;
        playerCamera.transform.localRotation = cameraRotation;
        if (handRig != null)
        {
            handRig.gameObject.SetActive(false);
        }
    }

    private void OpenWeightSelection(GymExerciseStation station)
    {
        if (station == null || !station.RequiresWeightSelection)
        {
            return;
        }

        pendingWeightStation = station;
        GymWeightMenuUI.Ensure().Show(station, SelectWeightAndBegin);
        planarVelocity = Vector3.zero;
        impactVelocity = Vector3.zero;
        verticalVelocity = 0f;
        LockCursor(false);
    }

    private void HandleWeightSelectionMode()
    {
        if (pendingWeightStation == null)
        {
            return;
        }

        if (ReadExerciseExitPressed() || ReadPauseToggle())
        {
            pendingWeightStation = null;
            LockCursor(true);
        }
    }

    private void SelectWeightAndBegin(int totalWeight)
    {
        GymExerciseStation station = pendingWeightStation;
        if (station == null)
        {
            return;
        }

        station.SelectWeight(totalWeight);
        pendingWeightStation = null;
        BeginExercise(station);
    }

    private void HandleExerciseMode()
    {
        if (activeExerciseStation == null)
        {
            return;
        }

        if (ReadExerciseExitPressed())
        {
            EndExercise();
            return;
        }

        activeExerciseStation.TickSession(
            Time.deltaTime,
            ReadExerciseActionPressed(),
            ReadExerciseIncreasePressed(),
            ReadExerciseDecreasePressed());

        activeExerciseStation.GetCameraPose(out Vector3 cameraPosition, out Quaternion cameraRotation);
        playerCamera.transform.localPosition = Vector3.Lerp(playerCamera.transform.localPosition, cameraPosition, 10f * Time.deltaTime);
        playerCamera.transform.localRotation = Quaternion.Slerp(playerCamera.transform.localRotation, cameraRotation, 10f * Time.deltaTime);
        playerCamera.fieldOfView = Mathf.Lerp(playerCamera.fieldOfView, activeExerciseStation.GetCameraFieldOfView(cameraFieldOfViewBeforeExercise), 4f * Time.deltaTime);
    }

    private void EndExercise()
    {
        if (activeExerciseStation == null && !pullUpMountTransitionActive)
        {
            return;
        }

        if (activeExerciseStation != null)
        {
            activeExerciseStation.EndSession();
        }
        else if (pullUpMountStation != null)
        {
            pullUpMountStation.CancelPlayerReservation(this);
        }

        activeExerciseStation = null;
        pullUpMountTransitionActive = false;
        pullUpMountStation = null;
        pullUpMountElapsed = 0f;
        transform.SetPositionAndRotation(positionBeforeExercise, rotationBeforeExercise);
        playerCamera.transform.localPosition = cameraPositionBeforeExercise;
        playerCamera.transform.localRotation = cameraRotationBeforeExercise;
        playerCamera.fieldOfView = cameraFieldOfViewBeforeExercise;
        characterController.enabled = true;
        if (handRig != null)
        {
            handRig.gameObject.SetActive(true);
            handRig.SetHolding(false);
        }

        nearbyExerciseStation = null;
    }

    private void LockCursor(bool locked)
    {
        if (locked && !CanRequestCursorLock)
        {
            locked = false;
        }

        if (!locked)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            GymChaosExitPointerLock();
#else
            Cursor.lockState = CursorLockMode.None;
#endif
            Cursor.visible = true;
            showCursor = true;
            return;
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        bool webGlCaptured = IsCursorCaptured;
        Cursor.visible = !webGlCaptured;
        showCursor = !webGlCaptured;
        return;
#else
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
        bool captured = IsCursorCaptured;
        showCursor = !captured;
        if (!captured)
        {
            Cursor.visible = true;
        }
#endif
    }

    private bool TryCaptureCursor()
    {
        if (PointerOwnedByInterface)
        {
            // An open menu wants a free pointer: never snap the cursor back, and
            // release it if a menu opened while it was still locked.
            if (IsCursorCaptured)
            {
                LockCursor(false);
            }
            showCursor = true;
            return false;
        }
        if (IsCursorCaptured)
        {
            suppressGameplayInputThisFrame = showCursor;
            showCursor = false;
            Cursor.visible = false;
            return false;
        }

        showCursor = true;
        Cursor.visible = true;
        if (!ReadPointerCapturePressed())
        {
            return false;
        }

        // A browser click can reach Unity just before the WebGL document has
        // reported focus. Avoid issuing requestPointerLock in that window;
        // the next click will retry without raising WrongDocumentError.
        if (!CanRequestCursorLock)
        {
            return false;
        }

        suppressGameplayInputThisFrame = true;
#if UNITY_WEBGL && !UNITY_EDITOR
        // The canvas mousedown handler has already requested pointer lock in
        // the browser's trusted gesture. Do not call Cursor.lockState here:
        // Unity defers that request and can raise WrongDocumentError.
        bool webGlCaptured = IsCursorCaptured;
        Cursor.visible = !webGlCaptured;
        showCursor = !webGlCaptured;
        return true;
#else
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
        bool captured = IsCursorCaptured;
        showCursor = !captured;
        if (!captured)
        {
            Cursor.visible = true;
        }
        return true;
#endif
    }

    private bool CanRequestCursorLock
    {
        get
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return GymChaosDocumentHasFocus() != 0;
#else
            return Application.platform != RuntimePlatform.WebGLPlayer || Application.isFocused;
#endif
        }
    }

    private bool IsCursorCaptured
    {
        get
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return GymChaosIsPointerLocked() != 0;
#else
            return Cursor.lockState == CursorLockMode.Locked && !Cursor.visible;
#endif
        }
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus)
        {
            LockCursor(false);
        }
    }

    private void OnApplicationPause(bool pauseStatus)
    {
        if (pauseStatus)
        {
            LockCursor(false);
        }
    }

    private void OnGUI()
    {
        // The fullscreen start screen owns the frame until Play is selected.
        // Keep the legacy IMGUI HUD from leaking through the cinematic menu.
        if (GymStartScreen.IsMenuVisible || GymPauseMenu.IsVisible || GymProgressionJournal.IsOpen)
        {
            return;
        }

        GymExperienceService progressionService = GymExperienceService.Active;
        if (progressionService != null && progressionService.IsLockerMenuOpen)
        {
            return;
        }

        if (IsDead)
        {
            DrawDeathOverlay();
            return;
        }

        if (GymDialogueDirector.IsDialogueActive)
        {
            return;
        }

        DrawBloodyOverlay();
        EnsureHudStyles();

        if (pendingWeightStation != null)
        {
            return;
        }

        if (pullUpMountTransitionActive)
        {
            DrawHudText(
                new Rect(24f, 20f, 780f, 28f),
                "PULL UPS",
                hudTitleStyle);
            DrawHudText(
                new Rect(24f, 49f, 780f, 28f),
                "MOUNTING BAR...   [Q] CANCEL",
                hudHintStyle);
            return;
        }

        if (activeExerciseStation != null)
        {
            DrawActiveExerciseHud();
            if (activeExerciseStation.TechniqueCheck != null &&
                activeExerciseStation.TechniqueCheck.IsActive)
            {
                Rect ringRect = new Rect(
                    Screen.width * 0.5f - 118f,
                    Screen.height * 0.5f - 118f,
                    236f,
                    236f);
                activeExerciseStation.TechniqueCheck.DrawGUI(ringRect);
            }
            return;
        }

        if (GymHud.IsActive)
        {
            // The uGUI HUD owns vitals, members and the held item; only the
            // contextual prompts remain on this path.
            if (CanShowCursorRecapturePrompt)
            {
                DrawCursorRecapturePrompt();
            }

            DrawContextInteractionPrompts();
            return;
        }

        float sprintCapacity = GymExperienceService.Active != null
            ? GymExperienceService.Active.GetSprintCapacity()
            : 100f;
        float hudLeft = Mathf.Clamp(Screen.width * 0.02f, 18f, 32f);
        float labelWidth = Mathf.Clamp(Screen.width * 0.11f, 64f, 92f);
        float barX = hudLeft + labelWidth + 10f;
        float barWidth = Mathf.Clamp(Screen.width * 0.2f, 100f, 220f);
        float valueX = barX + barWidth + 10f;
        float valueWidth = Mathf.Max(42f, Screen.width - valueX - hudLeft);
        DrawHudText(new Rect(hudLeft, 18f, labelWidth, 20f), "HP", hudMetricStyle);
        DrawHudText(new Rect(hudLeft, 45f, labelWidth, 20f), "SPRINT", hudMetricStyle);
        DrawHudBar(
            new Rect(barX, 23f, barWidth, 8f),
            currentHealth / Mathf.Max(1f, maxHealth),
            new Color(0.84f, 0.24f, 0.18f, 1f));
        DrawHudBar(
            new Rect(barX, 50f, barWidth, 8f),
            sprintEnergy / Mathf.Max(1f, sprintCapacity),
            new Color(0.95f, 0.62f, 0.16f, 1f));
        DrawHudText(
            new Rect(valueX, 15f, valueWidth, 22f),
            $"{Mathf.CeilToInt(currentHealth):0}",
            hudMetricStyle);
        DrawHudText(
            new Rect(valueX, 42f, valueWidth, 22f),
            $"{Mathf.CeilToInt(sprintEnergy):0}",
            hudMetricStyle);
        DrawHudText(
            new Rect(hudLeft, 77f, 300f, 20f),
            $"MEMBERS  {GymMemberRoster.GetDisplayCount(this):00}",
            hudHintStyle);
        if (heldItem != null)
        {
            DrawHudText(
                new Rect(hudLeft, 101f, Mathf.Max(220f, Screen.width - hudLeft * 2f), 22f),
                $"HELD  {heldItem.DisplayName.ToUpperInvariant()}",
                hudAccentStyle);
        }

        if (CanShowCursorRecapturePrompt)
        {
            DrawCursorRecapturePrompt();
        }

        DrawContextInteractionPrompts();
    }

    public enum ContextKey { E, F }
    public enum ContextAction { None, Talk, BackRoom, Workout, Radio, Drop, Pickup, CallFixer, Shop, Sit, StandUp, Dealer, Race }

    // Priority per key, highest first. Talking to a person beats a workout,
    // which beats picking something up; only one action is shown per key.
    // Prompts for different keys are drawn E then F, left to right.
    private static readonly ContextAction[] ContextPriority =
    {
        ContextAction.StandUp, ContextAction.Talk, ContextAction.Sit, ContextAction.Shop,
        ContextAction.Dealer, ContextAction.Race, ContextAction.BackRoom, ContextAction.Workout,
        ContextAction.CallFixer, ContextAction.Radio, ContextAction.Drop, ContextAction.Pickup
    };

    public static ContextKey GetContextActionKey(ContextAction action) =>
        action == ContextAction.Workout || action == ContextAction.Radio ||
        action == ContextAction.CallFixer || action == ContextAction.Shop ||
        action == ContextAction.Dealer || action == ContextAction.Race ? ContextKey.F : ContextKey.E;

    /// <summary>The single action shown on (and triggered by) a key.</summary>
    public static ContextAction ResolveContextAction(ContextKey key, bool talk, bool backRoom,
        bool drop, bool pickup, bool radio, bool workout, bool callFixer = false, bool shop = false,
        bool sit = false, bool standUp = false, bool dealer = false, bool race = false)
    {
        for (int i = 0; i < ContextPriority.Length; i++)
        {
            ContextAction action = ContextPriority[i];
            bool available = action == ContextAction.Talk ? talk :
                action == ContextAction.BackRoom ? backRoom :
                action == ContextAction.Workout ? workout :
                action == ContextAction.Radio ? radio :
                action == ContextAction.CallFixer ? callFixer :
                action == ContextAction.Shop ? shop :
                action == ContextAction.Sit ? sit :
                action == ContextAction.StandUp ? standUp :
                action == ContextAction.Dealer ? dealer :
                action == ContextAction.Race ? race :
                action == ContextAction.Drop ? drop : pickup;
            if (available && GetContextActionKey(action) == key)
            {
                return action;
            }
        }
        return ContextAction.None;
    }

    private bool CanShopNearby => GymProteinShopUI.CanShopAt(this, nearbyTalkTarget);
    private bool CanDealNearby => nearbyTalkTarget == null && GymDealerShopUI.CanDealWith(this);
    public bool IsHoldingItem => heldItem != null;
    private bool CanRaceNearby => GymRaceDirector.Instance != null && GymRaceSign.IsNear(transform.position);

    // The radio sits on the reception counter, so the receptionist's call and
    // the radio share F there; the one the camera faces more gets the key.
    private void ResolveReceptionFKey(out bool radio, out bool callFixer)
    {
        radio = nearbyRadio != null;
        callFixer = nearbyTalkTarget != null &&
            nearbyTalkTarget.Identity == BodybuilderIdentity.Manwithsuit1 &&
            GymFixerDirector.Instance != null && !GymFixerDirector.Instance.IsVisitActive;
        if (!radio || !callFixer)
        {
            return;
        }
        Transform view = playerCamera != null ? playerCamera.transform : transform;
        float radioAngle = Vector3.Angle(view.forward, nearbyRadio.transform.position - view.position);
        float receptionAngle = Vector3.Angle(view.forward,
            nearbyTalkTarget.transform.position + Vector3.up * 1.4f - view.position);
        radio = radioAngle < receptionAngle;
        callFixer = !radio;
    }

#if UNITY_EDITOR
    internal void LookAtForVerification(Vector3 point)
    {
        Vector3 flat = Vector3.ProjectOnPlane(point - transform.position, Vector3.up);
        if (flat.sqrMagnitude > 0.0001f)
        {
            transform.rotation = Quaternion.LookRotation(flat.normalized, Vector3.up);
        }
        if (playerCamera != null)
        {
            Vector3 fromCamera = point - playerCamera.transform.position;
            float horizontal = Vector3.ProjectOnPlane(fromCamera, Vector3.up).magnitude;
            rotationX = Mathf.Clamp(-Mathf.Atan2(fromCamera.y, horizontal) * Mathf.Rad2Deg,
                -lookXLimit, lookXLimit);
            playerCamera.transform.localRotation = Quaternion.Euler(rotationX, 0f, 0f);
        }
    }

    /// <summary>The action F triggers right now, with fresh nearby targets.</summary>
    internal ContextAction ResolveFActionForVerification()
    {
        nearbyExerciseStation = GymExerciseStation.FindClosest(transform.position, 3.15f);
        nearbyRadio = GymRadio.FindClosest(transform.position, 3.1f);
        nearbyTalkTarget = GymDialogueDirector.Active != null
            ? GymDialogueDirector.Active.FindNearbyTalkTarget(this)
            : null;
        ResolveReceptionFKey(out bool radioOnF, out bool callFixerOnF);
        return ResolveContextAction(ContextKey.F, false, false, false, false, radioOnF,
            nearbyExerciseStation != null, callFixerOnF, CanShopNearby, dealer: CanDealNearby,
            race: CanRaceNearby);
    }

    internal GymRadio NearbyRadioForVerification => nearbyRadio;
    internal EnemyFighter NearbyTalkTargetForVerification => nearbyTalkTarget;

    /// <summary>Verifier: which enemy a punch from <paramref name="origin"/> along
    /// <paramref name="direction"/> would damage (the real punch resolution).</summary>
    internal EnemyFighter ResolvePunchEnemyForVerification(Vector3 origin, Vector3 direction)
    {
        direction = direction.normalized;
        if (!TryResolvePunchHit(origin, ref direction, out RaycastHit hit))
        {
            return null;
        }
        return ResolvePunchedEnemy(hit);
    }

    /// <summary>Verifier: the homeless man a punch along this line would knock out.</summary>
    internal GymHomelessAgent ResolvePunchHomelessForVerification(Vector3 origin, Vector3 direction)
    {
        direction = direction.normalized;
        if (!TryResolvePunchHit(origin, ref direction, out RaycastHit hit))
        {
            return null;
        }
        GymHomelessAgent hank = hit.collider.GetComponentInParent<GymHomelessAgent>();
        return hank != null && IsPunchBody(hit.collider) ? hank : null;
    }

    internal bool TryPickupCorpseForVerification() => TryPickupCorpse();
    internal void ThrowCarriedCorpseForVerification() => ThrowCarriedCorpse();

#endif

    private static EnemyFighter ResolvePunchedEnemy(RaycastHit hit)
    {
        EnemyFighter enemy = hit.collider.GetComponentInParent<EnemyFighter>();
        if (IsTightEnemySurface(enemy, hit.collider))
        {
            return enemy;
        }
        // A punch on a car window reaches the driver sitting behind it.
        GymVisitorVehicle car = hit.collider.GetComponentInParent<GymVisitorVehicle>();
        return car != null ? car.CabinOccupantAt(hit.point) : null;
    }

#if UNITY_EDITOR
    internal void PressCallFixerForVerification() => CallFixerFromReception();
#endif

    private void CallFixerFromReception()
    {
        GymFixerDirector director = GymFixerDirector.Instance;
        if (director == null)
        {
            return;
        }
        GymAudio.Play2D(GymSoundEffect.UiClick, 0.5f);
        switch (director.Summon())
        {
            case GymFixerDirector.SummonResult.NothingBroken:
                GymHud.Active?.PushNotice("Nothing is broken. " + GymFixerAgent.DisplayName + " stays home", 3f, 1);
                break;
            case GymFixerDirector.SummonResult.AlreadyHere:
                GymHud.Active?.PushNotice(GymFixerAgent.DisplayName + " is already here", 3f, 1);
                break;
            case GymFixerDirector.SummonResult.Unavailable:
                GymHud.Active?.PushNotice(GymFixerAgent.DisplayName + " cannot come right now", 3f, 1);
                break;
        }
    }

    private string GetContextActionMessage(ContextAction action)
    {
        switch (action)
        {
            case ContextAction.Talk: return nearbyHomelessTalk && nearbyTalkTarget == null ? "TALK" : "TALK TO MEMBER";
            case ContextAction.CallFixer: return "CALL " + GymFixerAgent.DisplayName.ToUpperInvariant();
            case ContextAction.Shop: return "SHOP SUPPLEMENTS";
            case ContextAction.Dealer: return "BUY FROM " + GymHomelessAgent.FirstName.ToUpperInvariant();
            case ContextAction.Race: return GymRaceDirector.Instance != null ? GymRaceDirector.Instance.SignPrompt : "START RACE";
            case ContextAction.Sit: return "SIT DOWN";
            case ContextAction.StandUp: return "STAND UP";
            case ContextAction.BackRoom:
                return string.IsNullOrWhiteSpace(nearbyBackRoomInteractable.DisplayName)
                    ? "INTERACT"
                    : nearbyBackRoomInteractable.DisplayName.ToUpperInvariant();
            case ContextAction.Drop: return carriedCorpse != null ? "DROP BODY" : "DROP " + GetPromptItemName(heldItem);
            case ContextAction.Pickup: return nearbyPickup == null && nearbyCorpse != null
                ? "PICK UP BODY" : "PICK UP " + GetPromptItemName(nearbyPickup);
            case ContextAction.Radio: return StripPromptKey(nearbyRadio.GetInteractionPrompt());
            case ContextAction.Workout: return StripPromptKey(nearbyExerciseStation.GetInteractionPrompt());
            default: return string.Empty;
        }
    }

    // Prompts are laid out on a 1080-row virtual screen and scaled by GUI.matrix,
    // so they take the same share of the screen at any resolution or aspect.
    private static float PromptScale => PromptScaleFor(Screen.height);
    internal static float PromptScaleFor(int screenHeight) => Mathf.Max(0.5f, screenHeight / 1080f);
    // Prompt plate height on a 1080-row screen; the message never wraps (one line).
    internal const float PromptVirtualHeight = ContextPromptHeight;
    private static float PromptScreenWidth => Screen.width / PromptScale;
    private static float PromptScreenHeight => Screen.height / PromptScale;

    private void DrawCursorRecapturePrompt()
    {
        Matrix4x4 previous = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(PromptScale, PromptScale, 1f));
        string message = "CLICK TO LOOK AROUND";
        float width = GetHudPromptWidth(message);
        DrawHudPrompt(new Rect((PromptScreenWidth - width) * 0.5f, PromptScreenHeight * 0.5f - ContextPromptHeight * 0.5f,
            width, ContextPromptHeight), "LMB", message);
        GUI.matrix = previous;
    }

    private void DrawContextInteractionPrompts()
    {
        Matrix4x4 previous = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(PromptScale, PromptScale, 1f));
        try
        {
            DrawContextInteractionPromptsScaled();
        }
        finally
        {
            GUI.matrix = previous;
        }
    }

    private void DrawContextInteractionPromptsScaled()
    {
        if (GymRaceDirector.IsRaceActive || GymExperienceService.Active != null &&
            GymExperienceService.Active.IsBlockingPlayerInput)
        {
            return;
        }

        ContextAction eAction;
        ContextAction fAction;
        if (IsSeatedOnBench)
        {
            eAction = ContextAction.StandUp;
            fAction = CanDealNearby ? ContextAction.Dealer : ContextAction.None;
        }
        else
        {
            bool sitPreferred = PrefersSitOverTalk();
            eAction = ResolveContextAction(ContextKey.E,
                HasTalkTarget && !sitPreferred, nearbyBackRoomInteractable != null, heldItem != null || carriedCorpse != null,
                nearbyPickup != null || nearbyCorpse != null, nearbyRadio != null,
                nearbyExerciseStation != null && nearbyExerciseStation.IsAvailableForPlayer,
                sit: sitPreferred);
            ResolveReceptionFKey(out bool radioOnF, out bool callFixerOnF);
            fAction = ResolveContextAction(ContextKey.F,
                HasTalkTarget, nearbyBackRoomInteractable != null, heldItem != null || carriedCorpse != null,
                nearbyPickup != null || nearbyCorpse != null, radioOnF,
                nearbyExerciseStation != null && nearbyExerciseStation.IsAvailableForPlayer, callFixerOnF,
                CanShopNearby, dealer: CanDealNearby, race: CanRaceNearby);
        }
        bool hasE = eAction != ContextAction.None;
        bool hasF = fAction != ContextAction.None;
        string eMessage = hasE ? GetContextActionMessage(eAction) : string.Empty;
        string fMessage = hasF ? GetContextActionMessage(fAction) : string.Empty;

        if (!hasE && !hasF)
        {
            return;
        }

        float eWidth = hasE ? GetHudPromptWidth(eMessage) : 0f;
        float fWidth = hasF ? GetHudPromptWidth(fMessage) : 0f;
        float eHeight = hasE ? GetHudPromptHeight(eMessage, eWidth) : 0f;
        float fHeight = hasF ? GetHudPromptHeight(fMessage, fWidth) : 0f;
        float promptHeight = Mathf.Max(eHeight, fHeight, ContextPromptHeight);
        float maxAllowedWidth = GetHudPromptViewportWidth();
        bool sideBySide = hasE && hasF && PromptScreenWidth >= 640f &&
            eWidth + ContextPromptGap + fWidth <= maxAllowedWidth;
        if (sideBySide)
        {
            float totalWidth = eWidth + ContextPromptGap + fWidth;
            float left = (PromptScreenWidth - totalWidth) * 0.5f;
            DrawHudPrompt(
                new Rect(left, PromptScreenHeight - ContextPromptBottomInset - promptHeight, eWidth, promptHeight),
                "E",
                eMessage);
            DrawHudPrompt(
                new Rect(left + eWidth + ContextPromptGap, PromptScreenHeight - ContextPromptBottomInset - promptHeight,
                    fWidth, promptHeight),
                "F",
                fMessage);
            return;
        }

        float stackedBottom = PromptScreenHeight - ContextPromptBottomInset;
        float stackedTotalHeight = (hasE ? eHeight : 0f) +
            (hasF ? fHeight : 0f) +
            (hasE && hasF ? ContextPromptGap : 0f);
        float stackedTop = stackedBottom - stackedTotalHeight;

        if (hasE)
        {
            DrawHudPrompt(
                new Rect(
                    (PromptScreenWidth - eWidth) * 0.5f,
                    stackedTop,
                    eWidth,
                    eHeight),
                "E",
                eMessage);
            stackedTop += eHeight + ContextPromptGap;
        }

        if (hasF)
        {
            DrawHudPrompt(
                new Rect(
                    (PromptScreenWidth - fWidth) * 0.5f,
                    stackedTop,
                    fWidth,
                    fHeight),
                "F",
                fMessage);
        }
    }

    private static float GetHudPromptViewportWidth()
    {
        return Mathf.Max(1f, PromptScreenWidth - ContextPromptViewportInset * 2f);
    }

    private float GetHudPromptWidth(string message)
    {
        string safeMessage = string.IsNullOrEmpty(message) ? " " : message;
        float measuredMessageWidth = hudPromptMessageStyle != null
            ? hudPromptMessageStyle.CalcSize(new GUIContent(safeMessage)).x
            : safeMessage.Length * 7f;
        float desiredWidth = ContextPromptOuterInset * 2f +
            ContextPromptKeyColumnWidth +
            ContextPromptMessageLeftPadding +
            ContextPromptMessageRightPadding +
            measuredMessageWidth;
        float availableWidth = GetHudPromptViewportWidth();
        float minimumWidth = Mathf.Min(ContextPromptMinWidth, availableWidth);
        // One line: the plate grows with the text up to the screen width.
        return Mathf.Clamp(desiredWidth, minimumWidth, availableWidth);
    }

    private float GetHudPromptHeight(string message, float promptWidth)
    {
        string safeMessage = string.IsNullOrEmpty(message) ? " " : message;
        float messageWidth = GetHudPromptMessageWidth(promptWidth);
        float measuredMessageHeight = hudPromptMessageStyle != null
            ? hudPromptMessageStyle.CalcHeight(new GUIContent(safeMessage), messageWidth)
            : 18f;
        return Mathf.Max(
            ContextPromptHeight,
            Mathf.Ceil(measuredMessageHeight) + ContextPromptInnerInset * 2f);
    }

    private static float GetHudPromptKeyWidth(float promptWidth)
    {
        float availableKeyWidth = promptWidth - ContextPromptOuterInset * 2f -
            ContextPromptMessageLeftPadding - ContextPromptMessageRightPadding;
        return Mathf.Min(ContextPromptKeyColumnWidth, Mathf.Max(1f, availableKeyWidth));
    }

    private static float GetHudPromptMessageWidth(float promptWidth)
    {
        return Mathf.Max(
            1f,
            promptWidth - ContextPromptOuterInset * 2f -
            GetHudPromptKeyWidth(promptWidth) -
            ContextPromptMessageLeftPadding -
            ContextPromptMessageRightPadding);
    }

    private static Rect GetHudPromptContentRect(Rect promptRect)
    {
        return new Rect(
            promptRect.x + ContextPromptOuterInset,
            promptRect.y + ContextPromptInnerInset,
            Mathf.Max(1f, promptRect.width - ContextPromptOuterInset * 2f),
            Mathf.Max(1f, promptRect.height - ContextPromptInnerInset * 2f));
    }

    private static string GetPromptItemName(PickupItem item)
    {
        return item == null || string.IsNullOrWhiteSpace(item.DisplayName)
            ? "ITEM"
            : item.DisplayName.ToUpperInvariant();
    }

    private static string StripPromptKey(string prompt)
    {
        if (string.IsNullOrEmpty(prompt))
        {
            return string.Empty;
        }

        return prompt.StartsWith("[F] ") || prompt.StartsWith("[E] ")
            ? prompt.Substring(4)
            : prompt;
    }

    private static void DrawHudPanel(Rect rect)
    {
        Color previousColor = GUI.color;
        if (GymSessionService.SessionMode)
        {
            // Upright plate in the menu palette: an even accent border around a dark face.
            GUI.color = PersonaMenuStyle.Accent;
            GUI.DrawTexture(new Rect(rect.x - 3f, rect.y - 3f, rect.width + 6f, rect.height + 6f),
                Texture2D.whiteTexture);
            GUI.color = new Color(
                PersonaMenuStyle.ButtonIdle.r, PersonaMenuStyle.ButtonIdle.g, PersonaMenuStyle.ButtonIdle.b, 0.96f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previousColor;
            return;
        }
        GUI.color = new Color(0.012f, 0.022f, 0.04f, 0.86f);
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = new Color(0.98f, 0.34f, 0.13f, 0.95f);
        GUI.DrawTexture(new Rect(rect.x, rect.y, 3f, rect.height), Texture2D.whiteTexture);
        GUI.color = previousColor;
    }

    private void DrawHudBar(Rect rect, float value, Color fillColor)
    {
        Color previousColor = GUI.color;
        GUI.color = new Color(0.08f, 0.11f, 0.16f, 0.9f);
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = fillColor;
        GUI.DrawTexture(
            new Rect(rect.x, rect.y, rect.width * Mathf.Clamp01(value), rect.height),
            Texture2D.whiteTexture);
        GUI.color = previousColor;
    }

    private void DrawHudPrompt(Rect rect, string key, string message)
    {
        DrawHudPanel(rect);
        Rect contentRect = GetHudPromptContentRect(rect);
        float keyWidth = GetHudPromptKeyWidth(rect.width);
        Rect keyRect = new Rect(
            contentRect.x,
            contentRect.y,
            keyWidth,
            contentRect.height);
        Color previousColor = GUI.color;
        GUI.color = new Color(0.95f, 0.62f, 0.16f, 0.95f);
        GUI.DrawTexture(keyRect, Texture2D.whiteTexture);
        GUI.color = previousColor;
        DrawHudText(keyRect, key, hudPromptStyle);
        Rect messageRect = new Rect(
            keyRect.xMax + ContextPromptMessageLeftPadding,
            contentRect.y,
            GetHudPromptMessageWidth(rect.width),
            contentRect.height);
        DrawHudText(
            messageRect,
            message,
            hudPromptMessageStyle);
    }
    private void EnsureHudStyles()
    {
        if (hudTitleStyle != null)
        {
            return;
        }

        hudShadowStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.UpperLeft,
            fontSize = 16,
            fontStyle = FontStyle.Bold,
            padding = new RectOffset(0, 0, 0, 0)
        };
        hudShadowStyle.normal.textColor = new Color(0f, 0f, 0f, 0.82f);

        hudTitleStyle = CreateHudStyle(20, FontStyle.Bold, TextAnchor.UpperLeft);
        hudTitleStyle.normal.textColor = Color.white;
        hudBodyStyle = CreateHudStyle(16, FontStyle.Bold, TextAnchor.UpperLeft);
        hudBodyStyle.normal.textColor = Color.white;
        hudMetricStyle = CreateHudStyle(15, FontStyle.Bold, TextAnchor.UpperLeft);
        hudMetricStyle.normal.textColor = new Color(0.72f, 0.84f, 1f);
        hudHintStyle = CreateHudStyle(13, FontStyle.Normal, TextAnchor.UpperLeft);
        hudHintStyle.normal.textColor = new Color(0.86f, 0.9f, 0.96f);
        hudAccentStyle = CreateHudStyle(14, FontStyle.Bold, TextAnchor.UpperLeft);
        hudAccentStyle.normal.textColor = new Color(1f, 0.82f, 0.35f);
        hudPromptStyle = CreateHudStyle(22, FontStyle.Bold, TextAnchor.MiddleCenter);
        hudPromptStyle.normal.textColor = new Color(1f, 0.82f, 0.35f);
        hudPromptMessageStyle = CreateHudStyle(19, FontStyle.Bold, TextAnchor.MiddleLeft);
        hudPromptMessageStyle.normal.textColor = Color.white;
        hudPromptMessageStyle.clipping = TextClipping.Clip;
        hudPromptMessageStyle.wordWrap = PromptMessageWraps;
    }

    private static GUIStyle CreateHudStyle(
        int fontSize, FontStyle fontStyle, TextAnchor alignment)
    {
        GUIStyle style = new GUIStyle(GUI.skin.label)
        {
            alignment = alignment,
            fontSize = fontSize,
            fontStyle = fontStyle,
            padding = new RectOffset(0, 0, 0, 0),
            wordWrap = true
        };
        style.normal.background = null;
        style.hover.background = null;
        style.active.background = null;
        style.focused.background = null;
        if (GymSessionService.SessionMode)
        {
            // Prompts and exercise panels share the menu typeface. The
            // condensed face is set a little larger and never faux-bold.
            Font menuFont = PersonaMenuStyle.LoadButtonFont(null);
            if (menuFont != null)
            {
                style.font = menuFont;
                style.fontStyle = FontStyle.Normal;
                style.fontSize = Mathf.RoundToInt(fontSize * 1.2f);
            }
        }
        return style;
    }

    // The shadow must mirror the label exactly. A different font or clipping
    // mode draws a second, misaligned copy of the text.
    internal static void MirrorShadowStyle(GUIStyle shadow, GUIStyle style)
    {
        shadow.font = style.font;
        shadow.fontSize = style.fontSize;
        shadow.fontStyle = style.fontStyle;
        shadow.alignment = style.alignment;
        shadow.wordWrap = style.wordWrap;
        shadow.clipping = style.clipping;
    }

    private void DrawHudText(Rect rect, string text, GUIStyle style)
    {
        MirrorShadowStyle(hudShadowStyle, style);
        GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), text, hudShadowStyle);
        GUI.Label(rect, text, style);
    }

    private void DrawBloodyOverlay()
    {
        if (MissingHealth01 <= 0.001f)
        {
            return;
        }

        // The damage feedback is visible during normal play and scales with
        // missing health; the death path adds its own translucent black layer.
        GUI.color = new Color(0.62f, 0f, 0f, Mathf.Lerp(0f, 0.68f, MissingHealth01));
        GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
        GUI.color = Color.white;
    }

    private void DrawDeathOverlay()
    {
        // The death menu brings its own veil and title.
        if (GymPauseMenu.IsDeathMenuVisible) return;
        // The overlay deliberately remains translucent so the enemy that
        // delivered the contact punch can continue its Celebration clip behind
        // the death screen.
        GUI.color = new Color(0.55f, 0f, 0f, Mathf.Lerp(0f, 0.68f, MissingHealth01));
        GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);

        GUI.color = new Color(0f, 0f, 0f, 0.76f);
        GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);

        GUIStyle deathStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = Mathf.Max(42, Screen.height / 14),
            fontStyle = FontStyle.Bold
        };
        deathStyle.normal.textColor = Color.white;
        GUI.color = Color.white;
        GUI.Label(new Rect(0f, Screen.height * 0.38f, Screen.width, 100f), "YOU DIED", deathStyle);

        if (!GymSessionService.SessionMode || !GymSessionService.HasActive)
        {
            return;
        }
        GUIStyle hintStyle = new GUIStyle(deathStyle)
        {
            fontSize = Mathf.Max(18, Screen.height / 40),
            fontStyle = FontStyle.Normal
        };
        hintStyle.normal.textColor = new Color(1f, 1f, 1f, 0.7f);
        GUI.Label(new Rect(0f, Screen.height * 0.38f + 96f, Screen.width, 40f),
            "Choose a save to continue", hintStyle);
    }

    // From Update, not OnGUI: the menu must open even when no GUI repaint runs.
    private void TickDeathReturn()
    {
        if (!IsDead || deathReturnRequested || !GymSessionService.SessionMode ||
            !GymSessionService.HasActive ||
            Time.unscaledTime - diedAtUnscaled < DeathToLoadListSeconds)
        {
            return;
        }
        deathReturnRequested = true;
        // In a room the death has its own way out (the guest's death menu, the host's reload).
        if (GymNetSession.HandleLocalDeath(this)) return;
        GymSessionService.ReturnToLoadList();
    }

    private void DrawActiveExerciseHud()
    {
        GymExerciseStation station = activeExerciseStation;
        if (station == null)
        {
            return;
        }

        float panelWidth = Mathf.Min(460f, Screen.width - 40f);
        Rect panel = new Rect(20f, 20f, panelWidth, 122f);
        DrawHudPanel(panel);
        DrawHudText(
            new Rect(panel.x + 22f, panel.y + 14f, panel.width - 44f, 24f),
            station.DisplayName.ToUpperInvariant(),
            hudTitleStyle);

        if (station.IsCardio)
        {
            DrawHudText(
                new Rect(panel.x + 22f, panel.y + 48f, 58f, 20f),
                "PACE",
                hudHintStyle);
            DrawHudText(
                new Rect(panel.x + 86f, panel.y + 45f, 92f, 26f),
                $"{station.CurrentTreadmillSpeed:0.0}",
                hudTitleStyle);
            DrawHudText(
                new Rect(panel.x + 180f, panel.y + 50f, 36f, 18f),
                "KM/H",
                hudHintStyle);
            DrawHudText(
                new Rect(panel.x + 236f, panel.y + 48f, panel.width - 258f, 20f),
                $"DIST  {station.CardioDistanceMetres / 1000f:0.00} KM",
                hudMetricStyle);
            DrawHudBar(
                new Rect(panel.x + 22f, panel.y + 80f, panel.width - 44f, 5f),
                station.TreadmillSpeed01(station.CurrentTreadmillSpeed),
                new Color(0.95f, 0.62f, 0.16f, 1f));
            DrawHudText(
                new Rect(panel.x + 22f, panel.y + 98f, panel.width - 44f, 16f),
                "W / S  SPEED     SPACE  START / STOP     Q  EXIT",
                hudHintStyle);
            return;
        }

        string load = station.SelectedWeight > 0
            ? $"{station.SelectedWeight} KG"
            : "BODYWEIGHT";
        DrawHudText(
            new Rect(panel.x + 22f, panel.y + 48f, 58f, 20f),
            "REPS",
            hudHintStyle);
        DrawHudText(
            new Rect(panel.x + 86f, panel.y + 45f, 76f, 26f),
            $"{station.Repetitions:00}",
            hudTitleStyle);
        DrawHudText(
            new Rect(panel.x + 190f, panel.y + 48f, 58f, 20f),
            "LOAD",
            hudHintStyle);
        DrawHudText(
            new Rect(panel.x + 252f, panel.y + 48f, panel.width - 274f, 20f),
            load,
            hudMetricStyle);
        DrawHudText(
            new Rect(panel.x + 22f, panel.y + 73f, 68f, 18f),
            "COMBO",
            hudHintStyle);
        DrawHudText(
            new Rect(panel.x + 96f, panel.y + 70f, 72f, 22f),
            $"x{station.ComboMultiplier:0}",
            hudAccentStyle);
        DrawHudBar(
            new Rect(panel.x + 190f, panel.y + 80f, panel.width - 212f, 5f),
            Mathf.Clamp01(station.ComboMultiplier / 5f),
            new Color(1f, 0.82f, 0.35f, 1f));
        DrawHudText(
            new Rect(panel.x + 22f, panel.y + 98f, panel.width - 44f, 16f),
            station.TechniqueCheck != null && station.TechniqueCheck.IsActive
                ? "SPACE  HIT TIMING     Q  EXIT"
                : "SPACE  START REP     Q  EXIT",
            hudHintStyle);
    }

    private bool ReadExerciseActionPressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame;
#else
        return Input.GetKeyDown(KeyCode.Space);
#endif
    }

    private bool ReadExerciseStartPressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.fKey.wasPressedThisFrame;
#else
        return Input.GetKeyDown(KeyCode.F);
#endif
    }

    private bool ReadExerciseIncreasePressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && (Keyboard.current.wKey.wasPressedThisFrame || Keyboard.current.upArrowKey.wasPressedThisFrame);
#else
        return Input.GetKeyDown(KeyCode.W) || Input.GetKeyDown(KeyCode.UpArrow);
#endif
    }

    private bool ReadExerciseDecreasePressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && (Keyboard.current.sKey.wasPressedThisFrame || Keyboard.current.downArrowKey.wasPressedThisFrame);
#else
        return Input.GetKeyDown(KeyCode.S) || Input.GetKeyDown(KeyCode.DownArrow);
#endif
    }

    private bool ReadExerciseExitPressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && (Keyboard.current.qKey.wasPressedThisFrame || Keyboard.current.eKey.wasPressedThisFrame);
#else
        return Input.GetKeyDown(KeyCode.Q) || Input.GetKeyDown(KeyCode.E);
#endif
    }

    private Vector2 ReadMoveInput()
    {
#if ENABLE_INPUT_SYSTEM
        Vector2 move = Vector2.zero;
        if (Keyboard.current != null)
        {
            if (Keyboard.current.wKey.isPressed) move.y += 1f;
            if (Keyboard.current.sKey.isPressed) move.y -= 1f;
            if (Keyboard.current.dKey.isPressed) move.x += 1f;
            if (Keyboard.current.aKey.isPressed) move.x -= 1f;
        }

        return Vector2.ClampMagnitude(move, 1f);
#else
        return new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
#endif
    }

    private Vector2 ReadLookInput()
    {
#if ENABLE_INPUT_SYSTEM
        return Mouse.current != null ? Mouse.current.delta.ReadValue() * 0.02f : Vector2.zero;
#else
        return new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y"));
#endif
    }

    private bool ReadAttackPressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
#else
        return Input.GetMouseButtonDown(0);
#endif
    }

    private bool ReadPointerCapturePressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Mouse.current != null &&
               (Mouse.current.leftButton.wasPressedThisFrame ||
                Mouse.current.rightButton.wasPressedThisFrame);
#else
        return Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1);
#endif
    }

    private bool ReadSecondaryAttackPressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;
#else
        return Input.GetMouseButtonDown(1);
#endif
    }

    private bool ReadInteractPressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame;
#else
        return Input.GetKeyDown(KeyCode.E);
#endif
    }

    private bool ReadJumpPressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame;
#else
        return Input.GetButtonDown("Jump");
#endif
    }

    private bool ReadJumpHeld()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.spaceKey.isPressed;
#else
        return Input.GetButton("Jump");
#endif
    }

    private bool ReadSprintHeld()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.leftShiftKey.isPressed;
#else
        return Input.GetKey(KeyCode.LeftShift);
#endif
    }

    private bool ReadCrouchHeld()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.cKey.isPressed;
#else
        return Input.GetKey(KeyCode.C);
#endif
    }

    private bool ReadPauseToggle()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
#else
        return Input.GetKeyDown(KeyCode.Escape);
#endif
    }
}

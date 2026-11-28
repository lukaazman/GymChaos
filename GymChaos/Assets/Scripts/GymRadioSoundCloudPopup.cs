using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Modal controls for the local playlist and the free SoundCloud Widget flow.
/// </summary>
public sealed class GymRadioSoundCloudPopup : MonoBehaviour
{
    private static GymRadioSoundCloudPopup activePopup;
    private GymRadio radio;
    private CanvasGroup canvasGroup;
    private GameObject page;
    private Text sourceText;
    private Text statusText;
    private Text localLabel;
    private Button musicButton;
    private Text musicLabel;
    private Button localButton;
    private Button openSoundCloudButton;
    private Button loadPlaylistButton;
    private Button playPauseButton;
    private Button nextButton;
    private Text playPauseLabel;
    private InputField playlistUrlInput;
    private Font font;
    private bool built;
    private float previousTimeScale = 1f;
    private CursorLockMode previousCursorLockState = CursorLockMode.None;
    private bool previousCursorVisible = true;
    private bool cursorWasCaptured;
    private bool popupStateActive;

    public bool IsVisible => canvasGroup != null && canvasGroup.blocksRaycasts;
    public static bool IsAnyVisible => activePopup != null && activePopup.IsVisible;

    public static GymRadioSoundCloudPopup CreateFor(GymRadio owner)
    {
        if (owner == null)
        {
            return null;
        }

        // Reuse the existing owner popup. Rebuilding the Canvas on every
        // interaction creates a second full-screen veil/page for one radio;
        // both surfaces then remain visible until Unity processes Destroy,
        // which is the overlapping radio-menu bug.
        if (activePopup != null && activePopup.radio == owner)
        {
            activePopup.BuildInterface();
            return activePopup;
        }
        GymRadioSoundCloudPopup[] ownerPopups =
            FindObjectsByType<GymRadioSoundCloudPopup>(
                FindObjectsInactive.Include);
        for (int i = 0; i < ownerPopups.Length; i++)
        {
            GymRadioSoundCloudPopup existing = ownerPopups[i];
            if (existing != null && existing.radio == owner)
            {
                activePopup = existing;
                existing.BuildInterface();
                return existing;
            }
        }

        // There is only ever one modal radio surface. A stale popup can be
        // left hidden after a scene/UI rebuild; remove that UI object without
        // touching the owner or its physical model.
        if (activePopup != null && activePopup.radio != owner)
        {
            GymRadioSoundCloudPopup stalePopup = activePopup;
            stalePopup.Close();
            Destroy(stalePopup.gameObject);
        }

        // Keep popup lifecycle independent from the physical radio/model.
        GameObject popupObject = new GameObject("Radio SoundCloud Popup");
        GymRadioSoundCloudPopup popup = popupObject.AddComponent<GymRadioSoundCloudPopup>();
        popup.radio = owner;
        popup.BuildInterface();
        popup.HideImmediate();
        return popup;
    }

    public void Open()
    {
        if (radio == null || !radio.CanInteractWithPlayer)
        {
            return;
        }

        BuildInterface();

        if (activePopup != null && activePopup != this)
        {
            GymRadioSoundCloudPopup stalePopup = activePopup;
            stalePopup.Close();
            Destroy(stalePopup.gameObject);
        }
        activePopup = this;
        transform.SetAsLastSibling();

        if (popupStateActive)
        {
            SetVisible(true);
            RefreshFromRadio();
            GymShared.Select(localButton != null ? localButton : closeButton);
            return;
        }

        previousTimeScale = Time.timeScale;
        previousCursorLockState = Cursor.lockState;
        previousCursorVisible = Cursor.visible;
        PlayerMovement player = FindAnyObjectByType<PlayerMovement>();
        cursorWasCaptured = player != null && player.CursorCaptured;
        popupStateActive = true;

        Time.timeScale = 0f;
        player?.SetCursorCaptured(false);
        SetVisible(true);
        RefreshFromRadio();
        GymShared.Select(localButton != null ? localButton : closeButton);
    }

    public void Close()
    {
        if (!popupStateActive && !IsVisible)
        {
            if (activePopup == this)
            {
                activePopup = null;
            }
            return;
        }

        if (IsVisible)
        {
            SetVisible(false);
        }

        RestorePopupState();
        if (activePopup == this)
        {
            activePopup = null;
        }
    }

    public void RefreshFromRadio()
    {
        if (!built || radio == null)
        {
            return;
        }

        if (!radio.CanInteractWithPlayer)
        {
            Close();
            return;
        }

        sourceText.text = radio.IsSoundCloudMode
            ? "SOUNDCLOUD"
            : "LOCAL PLAYLIST";
        statusText.text = radio.GetSoundCloudUiStatus();
        statusText.color = radio.IsSoundCloudError
            ? PersonaMenuStyle.Accent
            : PersonaMenuStyle.Muted;
        localLabel.text = radio.IsLocalMusicEnabled
            ? "LOCAL PLAYLIST ON"
            : "LOCAL PLAYLIST OFF";
        musicLabel.text = radio.IsMusicEnabled ? "MUSIC ON" : "MUSIC OFF";
        playPauseLabel.text = radio.IsSoundCloudWidgetPlaying
            ? "PAUSE"
            : "PLAY";
        if (playlistUrlInput != null && !playlistUrlInput.isFocused &&
            !string.Equals(playlistUrlInput.text, radio.SoundCloudPlaylistUrl,
                System.StringComparison.Ordinal))
        {
            playlistUrlInput.text = radio.SoundCloudPlaylistUrl;
        }
        openSoundCloudButton.interactable = true;
        loadPlaylistButton.interactable = true;
        playPauseButton.interactable = true;
        nextButton.interactable = true;
    }

    private void BuildInterface()
    {
        if (built)
        {
            return;
        }

        GymRuntimeSettings.EnsureEventSystem();
        font = PersonaMenuStyle.LoadButtonFont(PersonaMenuStyle.BuiltinFont);

        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 180;
        CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.55f;
        gameObject.AddComponent<GraphicRaycaster>();
        canvasGroup = gameObject.AddComponent<CanvasGroup>();

        page = new GameObject("Radio SoundCloud Page", typeof(RectTransform));
        page.transform.SetParent(transform, false);
        GymRuntimeSettings.Stretch(page.GetComponent<RectTransform>());
        Image veil = GymRuntimeSettings.CreateImage(
            "Radio Popup Veil", page.transform,
            PersonaMenuStyle.Veil);
        GymRuntimeSettings.Stretch(veil.rectTransform);

        GameObject surface = new GameObject(
            "Radio Popup Surface", typeof(RectTransform));
        surface.transform.SetParent(page.transform, false);
        RectTransform surfaceRect = surface.GetComponent<RectTransform>();
        surfaceRect.anchorMin = surfaceRect.anchorMax = new Vector2(0.5f, 0.5f);
        surfaceRect.sizeDelta = new Vector2(820f, 486f);
        PersonaShape edge = PersonaMenuStyle.CreateShape("Radio Sheet Edge", surface.transform, PersonaMenuStyle.Accent);
        GymShared.Stretch(edge.rectTransform);
        edge.SetCorners(new Vector2(-0.012f, -0.014f), new Vector2(-0.022f, 0.012f),
            new Vector2(0.024f, 0.025f), new Vector2(0.012f, -0.02f));
        PersonaShape plate = PersonaMenuStyle.CreateShape("Radio Sheet", surface.transform, PersonaMenuStyle.PlateBlack);
        GymShared.Stretch(plate.rectTransform);
        plate.SetCorners(Vector2.zero, Vector2.zero, new Vector2(0.013f, 0f), Vector2.zero);

        Text title = PersonaMenuStyle.CreateLayoutLabel(surface.transform, "Radio Popup Heading",
            PersonaMenuStyle.LoadTitleFont(font), "RADIO", new Vector2(34f, 20f),
            new Vector2(216f, 67f), 53, PersonaMenuStyle.Ink, TextAnchor.MiddleLeft);
        title.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 3f);
        sourceText = Label("Radio Popup Source", "", 277f, 37f, 330f, 36f, 20, PersonaMenuStyle.Muted);
        closeButton = MenuButton("Radio Close Button", "CLOSE", 642f, 30f, 144f, Close);
        musicButton = MenuButton("Radio Music Toggle Button", "MUSIC ON", 34f, 107f, 363f, ToggleMusicPlaybackFromUi);
        musicLabel = musicButton.GetComponentInChildren<Text>(true);
        localButton = MenuButton("Radio Local Button", "LOCAL PLAYLIST", 423f, 107f, 363f, ToggleLocalPlaybackFromUi);
        localLabel = localButton.GetComponentInChildren<Text>(true);

        Label("Radio Playlist URL Heading", "SOUNDCLOUD", 34f, 184f, 400f, 36f, 27, PersonaMenuStyle.Accent);
        GameObject inputObject = new GameObject("Radio SoundCloud URL Input",
            typeof(RectTransform), typeof(Image), typeof(InputField));
        inputObject.transform.SetParent(surface.transform, false);
        RectTransform inputRect = inputObject.GetComponent<RectTransform>();
        inputRect.anchorMin = inputRect.anchorMax = new Vector2(0f, 1f);
        inputRect.pivot = new Vector2(0f, 1f);
        inputRect.anchoredPosition = new Vector2(34f, -231f);
        inputRect.sizeDelta = new Vector2(572f, 52f);
        inputObject.GetComponent<Image>().color = PersonaMenuStyle.ButtonIdle;
        playlistUrlInput = inputObject.GetComponent<InputField>();
        playlistUrlInput.lineType = InputField.LineType.SingleLine;
        playlistUrlInput.characterLimit = 512;
        Text placeholder = GymRuntimeSettings.CreateText("Radio SoundCloud URL Placeholder", inputObject.transform,
            font, "Playlist link", 23, PersonaMenuStyle.Muted, FontStyle.Italic,
            TextAnchor.MiddleLeft, new Vector2(0.025f, 0f), new Vector2(0.975f, 1f));
        Text inputText = GymRuntimeSettings.CreateText("Radio SoundCloud URL Text", inputObject.transform,
            font, string.Empty, 23, PersonaMenuStyle.Ink, FontStyle.Normal,
            TextAnchor.MiddleLeft, new Vector2(0.025f, 0f), new Vector2(0.975f, 1f));
        inputText.supportRichText = false;
        playlistUrlInput.placeholder = placeholder;
        playlistUrlInput.textComponent = inputText;
        loadPlaylistButton = MenuButton("Radio Load Playlist Button", "CONNECT", 620f, 231f, 166f, LoadSoundCloudPlaylistFromUi);
        statusText = Label("Radio Popup Status", "", 34f, 293f, 752f, 69f, 20, PersonaMenuStyle.Muted);
        statusText.verticalOverflow = VerticalWrapMode.Truncate;
        playPauseButton = MenuButton("Radio Widget Play Pause Button", "PLAY", 34f, 389f, 238f, ToggleSoundCloudPlaybackFromUi);
        playPauseLabel = playPauseButton.GetComponentInChildren<Text>(true);
        nextButton = MenuButton("Radio Widget Next Button", "NEXT", 291f, 389f, 238f, NextSoundCloudTrackFromUi);
        openSoundCloudButton = MenuButton("Radio Open SoundCloud Button", "BROWSE", 548f, 389f, 238f, OpenSoundCloudFromUi);

        Button MenuButton(string name, string label, float x, float y, float width, UnityEngine.Events.UnityAction handler) =>
            PersonaMenuStyle.CreateLayoutButton(surface.transform, name, font, label,
                new Vector2(x, y), new Vector2(width, 52f), 26, handler);

        Text Label(string name, string label, float x, float y, float width, float height, int size, Color color) =>
            PersonaMenuStyle.CreateLayoutLabel(surface.transform, name, font, label,
                new Vector2(x, y), new Vector2(width, height), size, color, TextAnchor.MiddleLeft);
        built = true;
    }

    private Button closeButton;

    private void SetVisible(bool visible)
    {
        canvasGroup.alpha = visible ? 1f : 0f;
        canvasGroup.interactable = visible;
        canvasGroup.blocksRaycasts = visible;
        if (visible)
        {
            Cursor.lockState = CursorLockMode.None;
        }
        Cursor.visible = visible;
    }

    private void ToggleLocalPlaybackFromUi()
    {
        if (radio == null)
        {
            return;
        }
        radio.ToggleLocalPlayback();
        LogPhysicalRadioAction("local-playlist");
    }

    private void ToggleMusicPlaybackFromUi()
    {
        if (radio == null)
        {
            return;
        }
        radio.ToggleMusicPlayback();
        LogPhysicalRadioAction("music");
    }

    private void OpenSoundCloudFromUi()
    {
        if (radio == null)
        {
            return;
        }
        radio.OpenSoundCloudSite();
        LogPhysicalRadioAction("soundcloud-open");
    }

    private void LoadSoundCloudPlaylistFromUi()
    {
        if (radio == null)
        {
            return;
        }
        radio.LoadSoundCloudPlaylistUrl(
            playlistUrlInput != null ? playlistUrlInput.text : string.Empty);
        LogPhysicalRadioAction("soundcloud-load");
    }

    private void ToggleSoundCloudPlaybackFromUi()
    {
        if (radio == null)
        {
            return;
        }
        radio.ToggleSoundCloudWidgetPlayback();
        LogPhysicalRadioAction("soundcloud-play-pause");
    }

    private void NextSoundCloudTrackFromUi()
    {
        if (radio == null)
        {
            return;
        }
        radio.NextSoundCloudWidgetTrack();
        LogPhysicalRadioAction("soundcloud-next");
    }

    private void LogPhysicalRadioAction(string action)
    {
        if (radio == null)
        {
            return;
        }

        bool modelAlive = radio.HasPhysicalModel;
        Debug.Log(
            $"GYMCHAOS_RADIO_POPUP_ACTION action={action} " +
            $"physicalRadioAlive={radio != null} modelAlive={modelAlive}", this);
        if (!modelAlive)
        {
            Debug.LogError(
                $"GYMCHAOS_RADIO_MODEL_LOST_DURING_POPUP action={action}", this);
        }
    }

    private void HideImmediate()
    {
        if (canvasGroup == null)
        {
            return;
        }
        canvasGroup.alpha = 0f;
        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false;
    }

    private void Update()
    {
        if (!IsVisible)
        {
            return;
        }

        if (radio == null || !radio.CanInteractWithPlayer)
        {
            Close();
            return;
        }

        // Keep the modal surface authoritative even if another update path
        // requested cursor capture in the same frame as a UI click.
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        if (GymShared.ReadEscape())
        {
            GymAudio.Play2D(GymSoundEffect.UiBack, 0.55f);
            Close();
        }
    }

    private void RestorePopupState()
    {
        if (!popupStateActive)
        {
            return;
        }

        // Mark restored before invoking player callbacks so Close/OnDestroy
        // cannot apply the snapshot twice during teardown.
        popupStateActive = false;
        Time.timeScale = previousTimeScale;

        PlayerMovement player = FindAnyObjectByType<PlayerMovement>();
        if (cursorWasCaptured && player != null)
        {
            player.CaptureCursorForGameplay();
            return;
        }

        Cursor.lockState = previousCursorLockState;
        Cursor.visible = previousCursorVisible;
    }

    private void OnDestroy()
    {
        RestorePopupState();
        if (activePopup == this)
        {
            activePopup = null;
        }
    }
}

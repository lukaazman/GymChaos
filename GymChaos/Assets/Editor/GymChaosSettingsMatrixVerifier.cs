#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Needs -Graphics. Renders the player camera (with its post stack, mirrors
/// and first-person arms) at fixed views under every option preset, from
/// ultra to lowest, and compares each image with the ultra one on a coarse
/// grid. Lower presets may lose detail, never shapes or colours: a cell whose
/// mean colour moves more than the preset's limit (missing wall, wrong-colour
/// machine, hole) fails. Writes Logs/agent/matrix/{preset}-{view}.png and
/// logs GYMCHAOS_SETTINGS_MATRIX_OK or _FAIL. Restores the option prefs.
/// </summary>
[InitializeOnLoad]
public static class GymChaosSettingsMatrixVerifier
{
    private const string RequestedKey = "GymChaos.SettingsMatrixRequested";
    private const int Width = 960;
    private const int Height = 540;
    private const int GridX = 64;
    private const int GridY = 36;

    private static readonly string[] PrefKeys =
    {
        "GymChaos.UI.TextureQuality.v1", "GymChaos.UI.PostProcessing.v1", "GymChaos.UI.AntiAliasing.v1",
        "GymChaos.UI.RenderScale.v1", "GymChaos.UI.ShadowQuality.v1"
    };

    // name, texture, anti-aliasing, render scale index, shadows, post, allowed cell delta.
    // Texture, AA and scale are swept at ultra shadows; the shadow level is swept
    // alone with a looser limit, since coarser cascades move real shadow edges.
    // POST FX OFF changes the look on purpose (no ACES) and is judged by eye.
    private static readonly (string name, int texture, int aa, int scale, int shadows, bool post, float maxDelta)[] Presets =
    {
        ("ultra", 0, 4, 3, 2, true, 0f),
        ("high", 0, 2, 1, 2, true, 0.2f),
        // low: the post AA softens the high-contrast door frame in the start view (0.21 cell delta); lowest, with AA off, stays at 0.12.
        ("low", 1, 1, 0, 2, true, 0.25f),
        ("lowest", 2, 0, 0, 2, true, 0.2f),
        ("lowshadow", 0, 4, 3, 0, true, 0.3f)
    };

    // name, position, yaw, pitch; "start" keeps the boot framing of the start screen.
    private static readonly (string name, Vector3 position, float yaw, float pitch)[] Views =
    {
        ("start", Vector3.zero, 0f, 0f),
        ("startwide", Vector3.zero, 0f, 0f),
        ("gym", new Vector3(156f, 1.6f, 6f), -90f, 6f),
        ("machines", new Vector3(140f, 1.6f, -6f), 60f, 6f),
        ("corner", new Vector3(150f, 1.6f, -10f), 135f, 4f),
        ("locker", new Vector3(142.5f, 1.6f, -18f), 225f, 8f),
        ("mirror", Vector3.zero, -90f, 8f)
    };

    private static double started;
    private static double builtAt = -1d;
    private static int resultCode = 1;
    // -1 = not started; otherwise the preset being rendered after a few frames.
    private static int presetIndex = -1;
    private static int viewIndex;
    private static int renderAtFrame;
    private static Vector3 bootPosition;
    private static Quaternion bootRotation;
    private static Vector3 mirrorEye;
    private static PlayerMovement player;
    private static readonly Dictionary<string, Color[]> Reference = new Dictionary<string, Color[]>();
    private static readonly Dictionary<string, float> ReferenceSpecks = new Dictionary<string, float>();
    // Share of saturated yellow pixels (scan-atlas bleed on skin) a preset may add.
    private const float MaxSpeckIncrease = 0.002f;
    private static readonly List<string> Failures = new List<string>();
    private static (bool has, int value)[] savedPrefs;

    static GymChaosSettingsMatrixVerifier()
    {
        if (SessionState.GetBool(RequestedKey, false)) Hook();
    }

    [MenuItem("Tools/GymChaos/Run Settings Matrix Verification")]
    public static void Run()
    {
        SessionState.SetBool(RequestedKey, true);
        started = EditorApplication.timeSinceStartup;
        builtAt = -1d;
        presetIndex = -1;
        Reference.Clear();
        ReferenceSpecks.Clear();
        Failures.Clear();
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        Hook();
        EditorApplication.isPlaying = true;
    }

    private static void Hook() => GymChaosVerifierHooks.Hook(Tick, PlayModeChanged);

    private static void PlayModeChanged(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.EnteredPlayMode)
        {
            started = EditorApplication.timeSinceStartup;
            Application.runInBackground = true;
        }
        if (change != PlayModeStateChange.EnteredEditMode) return;
        EditorApplication.update -= Tick;
        EditorApplication.playModeStateChanged -= PlayModeChanged;
        SessionState.EraseBool(RequestedKey);
        if (Application.isBatchMode) GymChaosVerifierExit.Exit(resultCode);
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying) return;
        double now = EditorApplication.timeSinceStartup;
        bool done = false;
        try
        {
            // Preference logic only, so it runs before the graphics requirement.
            if (presetIndex < 0) CheckAntiAliasingDefaults();
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                throw new InvalidOperationException("Settings matrix needs -Graphics.");
            player = UnityEngine.Object.FindFirstObjectByType<PlayerMovement>();
            GameObject floor = GameObject.Find("Rubber Floor");
            if (player == null || player.playerCamera == null || !GymOutdoorBuilder.IsBuilt || floor == null)
            {
                if (now - started > 90d) throw new TimeoutException("Scene did not build.");
                return;
            }
            if (builtAt < 0d) builtAt = now;
            if (now - builtAt < 8d) return;
            Camera camera = player.playerCamera;

            if (presetIndex < 0)
            {
                savedPrefs = new (bool, int)[PrefKeys.Length];
                for (int i = 0; i < PrefKeys.Length; i++)
                    savedPrefs[i] = (PlayerPrefs.HasKey(PrefKeys[i]), PlayerPrefs.GetInt(PrefKeys[i]));
                bootPosition = camera.transform.position;
                bootRotation = camera.transform.rotation;
                // 3 m in front of the west mirror wall.
                Bounds gym = floor.GetComponent<Renderer>().bounds;
                Vector3 stand = new Vector3(gym.min.x + 3.2f, gym.max.y + 0.05f, gym.center.z);
                mirrorEye = stand + Vector3.up * 1.6f;
                // Captures are 16:9; the mirror cameras copy this aspect, so it must match.
                camera.aspect = (float)Width / Height;
                // Freeze NPCs and physics: only the options may change between presets.
                Time.timeScale = 0f;
                presetIndex = 0;
                viewIndex = 0;
                ApplyPreset(0);
                PoseCamera(camera, Views[0]);
                renderAtFrame = Time.frameCount + 6;
                return;
            }
            // Each view gets its own frames: mirror cameras reflect the pose of
            // the last rendered frame, so the camera must sit there first.
            if (Time.frameCount < renderAtFrame) return;

            var preset = Presets[presetIndex];
            var view = Views[viewIndex];
            string directory = Path.Combine(Directory.GetParent(Application.dataPath).Parent.FullName,
                "Logs", "agent", "matrix");
            Directory.CreateDirectory(directory);
            PoseCamera(camera, view);
            Color[] grid = Render(camera, Path.Combine(directory, $"{preset.name}-{view.name}.png"),
                out float speckRatio, out _);
            // The first-person arms idle-bob between captures: views that show them
            // compare only the top rows, and the arms are checked for specks instead.
            bool withArms = view.name.StartsWith("start", StringComparison.Ordinal);
            int firstCell = withArms ? GridX * (GridY * 2 / 5) : 0;
            if (presetIndex == 0)
            {
                Reference[view.name] = grid;
                ReferenceSpecks[view.name] = speckRatio;
            }
            else
            {
                if (withArms && speckRatio > ReferenceSpecks[view.name] + MaxSpeckIncrease)
                    Failures.Add($"{preset.name}/{view.name} skin specks {speckRatio:P2} vs {ReferenceSpecks[view.name]:P2}");
                Color[] baseline = Reference[view.name];
                float worst = 0f;
                int worstCell = firstCell;
                for (int c = firstCell; c < grid.Length; c++)
                {
                    float delta = Mathf.Max(Mathf.Abs(grid[c].r - baseline[c].r),
                        Mathf.Abs(grid[c].g - baseline[c].g), Mathf.Abs(grid[c].b - baseline[c].b));
                    if (delta > worst) { worst = delta; worstCell = c; }
                }
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "GYMCHAOS_SETTINGS_MATRIX_SAMPLE preset={0} view={1} worstDelta={2:F3} cell={3},{4} specks={5:P2}",
                    preset.name, view.name, worst, worstCell % GridX, worstCell / GridX, speckRatio));
                if (worst > preset.maxDelta)
                    Failures.Add($"{preset.name}/{view.name} delta={worst:F2} cell={worstCell % GridX},{worstCell / GridX}");
            }

            viewIndex++;
            if (viewIndex >= Views.Length)
            {
                viewIndex = 0;
                presetIndex++;
                if (presetIndex < Presets.Length) ApplyPreset(presetIndex);
            }
            if (presetIndex < Presets.Length)
            {
                PoseCamera(camera, Views[viewIndex]);
                renderAtFrame = Time.frameCount + (viewIndex == 0 ? 6 : 2);
                return;
            }
            done = true;
            CheckArmTextures();
            CheckAntiAliasingEffect(camera, directory);
            CheckPostOffLook(camera, directory);
            CheckLateCamera();
            if (Failures.Count > 0)
                throw new InvalidOperationException("GYMCHAOS_SETTINGS_MATRIX_FAIL " + string.Join("; ", Failures));
            Debug.Log($"GYMCHAOS_SETTINGS_MATRIX_OK presets={Presets.Length} views={Views.Length}");
            resultCode = 0;
        }
        catch (Exception exception)
        {
            done = true;
            Debug.LogException(exception);
            resultCode = 1;
        }
        if (!done) return;
        if (savedPrefs != null)
        {
            for (int i = 0; i < PrefKeys.Length; i++)
            {
                if (savedPrefs[i].has) PlayerPrefs.SetInt(PrefKeys[i], savedPrefs[i].value);
                else PlayerPrefs.DeleteKey(PrefKeys[i]);
            }
            PlayerPrefs.Save();
        }
        GymChaosVerifierExit.Record(resultCode);
        EditorApplication.update -= Tick;
        EditorApplication.isPlaying = false;
    }

    private static void PoseCamera(Camera camera, (string name, Vector3 position, float yaw, float pitch) view)
    {
        Vector3 position = view.name == "mirror" ? mirrorEye
            : view.name.StartsWith("start", StringComparison.Ordinal) ? bootPosition : view.position;
        Quaternion rotation = view.name.StartsWith("start", StringComparison.Ordinal) ? bootRotation
            : Quaternion.Euler(view.pitch, view.yaw, 0f);
        // The body stays put: moving it or toggling the cinematic lock sends the
        // first-person arms into pose transitions that freeze at timeScale 0.
        camera.transform.SetPositionAndRotation(position, rotation);
        // 21:9 for the start screen on an ultrawide monitor, 16:9 otherwise.
        camera.aspect = view.name == "startwide" ? 21f / 9f : (float)Width / Height;
    }

    // The arms share the body's scan atlas: with a mip chain, TEXTURE below FULL
    // drops them to mips that blend UV islands into specks and dark holes.
    private static void CheckArmTextures()
    {
        int checkedCount = 0;
        foreach (Renderer renderer in player.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer.gameObject.layer != PlanarGymMirror.FirstPersonPlayerLayer) continue;
            foreach (Material material in renderer.sharedMaterials)
            {
                Texture texture = material != null && material.HasProperty("_BaseMap") ? material.GetTexture("_BaseMap") : null;
                if (texture == null) continue;
                checkedCount++;
                if (texture.mipmapCount > ScanTextureMips.DefaultLevels)
                    Failures.Add($"arm texture {texture.name} keeps {texture.mipmapCount} mips");
            }
        }
        if (checkedCount == 0) Failures.Add("no first-person arm textures found");
        Debug.Log($"GYMCHAOS_SETTINGS_MATRIX_ARMS textures={checkedCount}");
    }

    // A first web visit starts on TAA, PC on SMAA, and a saved choice survives both.
    private static void CheckAntiAliasingDefaults()
    {
        var saved = new (bool has, int value)[PrefKeys.Length];
        for (int i = 0; i < PrefKeys.Length; i++)
        {
            saved[i] = (PlayerPrefs.HasKey(PrefKeys[i]), PlayerPrefs.GetInt(PrefKeys[i]));
            PlayerPrefs.DeleteKey(PrefKeys[i]);
        }
        int pc = GymRuntimeSettings.StoredAntiAliasing(false);
        GymRuntimeSettings.SeedFirstWebVisit();
        int web = GymRuntimeSettings.StoredAntiAliasing(true);
        PlayerPrefs.SetInt("GymChaos.UI.AntiAliasing.v1", 0);
        GymRuntimeSettings.SeedFirstWebVisit();
        int kept = GymRuntimeSettings.StoredAntiAliasing(true);
        for (int i = 0; i < PrefKeys.Length; i++)
        {
            if (saved[i].has) PlayerPrefs.SetInt(PrefKeys[i], saved[i].value);
            else PlayerPrefs.DeleteKey(PrefKeys[i]);
        }
        string result = $"webFirstVisit={web} webSavedOff={kept} pc={pc}";
        Debug.Log($"GYMCHAOS_SETTINGS_MATRIX_AA_DEFAULTS {result}");
        if (web != 3 || kept != 0 || pc != 2)
            throw new InvalidOperationException(
                $"GYMCHAOS_SETTINGS_MATRIX_FAIL anti-aliasing defaults {result}, expected 3 (TAA), 0, 2 (SMAA)");
    }

    // MSAA 4X (with SMAA) has to smooth geometry edges against AA off at the
    // same render scale; ultra and lowest once looked equally jagged.
    private static void CheckAntiAliasingEffect(Camera camera, string directory)
    {
        PoseCamera(camera, Views[3]);
        GymRuntimeSettings.ApplyForVerification(0, 0, 1, 2, true);
        Render(camera, Path.Combine(directory, "aaoff-machines.png"), out _, out float off);
        GymRuntimeSettings.ApplyForVerification(0, 4, 1, 2, true);
        Render(camera, Path.Combine(directory, "aaon-machines.png"), out _, out float on);
        Debug.Log(string.Format(CultureInfo.InvariantCulture,
            "GYMCHAOS_SETTINGS_MATRIX_AA hardEdges off={0:F3} msaa={1:F3}", off, on));
        if (on > off * 0.85f)
            Failures.Add($"AA has no visible effect: hard edges {on:F3} with MSAA vs {off:F3} off");
    }

    // POST FX OFF with a post AA keeps the post pass only for the AA: no tone
    // mapping, bloom, vignette or grade may come back through it. The code grade
    // also leaves the scene's saturation alone.
    private static void CheckPostOffLook(Camera camera, string directory)
    {
        PoseCamera(camera, Views[3]);
        GymRuntimeSettings.ApplyForVerification(0, 0, 1, 2, false);
        Color[] plain = Render(camera, Path.Combine(directory, "postoff-aaoff.png"), out _, out _);
        GymRuntimeSettings.ApplyForVerification(0, 2, 1, 2, false);
        Color[] smaa = Render(camera, Path.Combine(directory, "postoff-smaa.png"), out _, out _);
        double sum = 0d;
        for (int c = 0; c < plain.Length; c++)
            sum += Mathf.Abs(smaa[c].r - plain[c].r) + Mathf.Abs(smaa[c].g - plain[c].g) + Mathf.Abs(smaa[c].b - plain[c].b);
        double mean = sum / (plain.Length * 3);
        Debug.Log(string.Format(CultureInfo.InvariantCulture, "GYMCHAOS_SETTINGS_MATRIX_POSTOFF meanDelta={0:F4}", mean));
        if (mean > 0.01d) Failures.Add($"POST FX off with SMAA changes the look: mean cell delta {mean:F4}");
        if (GymRuntimeSettings.Grade == null || GymRuntimeSettings.Grade.saturation.overrideState)
            Failures.Add("the code grade overrides the scene saturation");
    }

    // A camera made after the options were applied (a new game reloads the
    // scene camera) takes them on its first frame; SMAA keeps its post pass
    // with POST FX off.
    private static void CheckLateCamera()
    {
        GymRuntimeSettings.ApplyForVerification(0, 2, 1, 2, false);
        GameObject host = new GameObject("Settings Matrix Late Camera") { tag = "MainCamera" };
        Camera late = host.AddComponent<Camera>();
        late.enabled = false;
        UniversalAdditionalCameraData data = host.AddComponent<UniversalAdditionalCameraData>();
        RenderTexture target = new RenderTexture(64, 64, 24);
        late.targetTexture = target;
        late.Render();
        late.targetTexture = null;
        Debug.Log($"GYMCHAOS_SETTINGS_MATRIX_LATE_CAMERA aa={data.antialiasing} post={data.renderPostProcessing}");
        if (data.antialiasing != AntialiasingMode.SubpixelMorphologicalAntiAliasing || !data.renderPostProcessing)
            Failures.Add($"camera created after the menu has aa={data.antialiasing} post={data.renderPostProcessing}, not SMAA with its post pass");
        UnityEngine.Object.DestroyImmediate(host);
        target.Release();
        UnityEngine.Object.DestroyImmediate(target);
    }

    private static void ApplyPreset(int index)
    {
        var preset = Presets[index];
        GymRuntimeSettings.ApplyForVerification(preset.texture, preset.aa, preset.scale, preset.shadows, preset.post);
    }

    // Renders the real player camera and returns a GridX x GridY grid of mean sRGB colours.
    private static Color[] Render(Camera camera, string png, out float speckRatio, out float hardEdges)
    {
        int width = Mathf.RoundToInt(Height * camera.aspect);
        // The capture target carries the pipeline's MSAA like the screen does;
        // a single-sample target silently dropped MSAA from every capture.
        int msaa = GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp ? urp.msaaSampleCount : 1;
        RenderTexture target = new RenderTexture(width, Height, 24, RenderTextureFormat.ARGB32) { antiAliasing = msaa };
        RenderTexture previousTarget = camera.targetTexture;
        camera.targetTexture = target;
        camera.Render();
        camera.targetTexture = previousTarget;
        RenderTexture previous = RenderTexture.active;
        RenderTexture.active = target;
        Texture2D image = new Texture2D(width, Height, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, width, Height), 0, 0);
        image.Apply();
        RenderTexture.active = previous;
        File.WriteAllBytes(png, image.EncodeToPNG());
        Color32[] pixels = image.GetPixels32();
        int specks = 0;
        for (int i = 0; i < pixels.Length; i++)
        {
            Color.RGBToHSV(pixels[i], out float h, out float sat, out float v);
            if (h > 0.1f && h < 0.18f && sat > 0.45f && v > 0.45f) specks++;
        }
        speckRatio = (float)specks / pixels.Length;
        // Share of strong edges (luma jump over two pixels) taken in one pixel:
        // an anti-aliased edge spreads its jump over both.
        int edges = 0, hard = 0;
        for (int y = 1; y < Height - 1; y++)
            for (int x = 1; x < width - 1; x++)
            {
                int i = y * width + x;
                CountEdge(pixels[i - 1], pixels[i], pixels[i + 1], ref edges, ref hard);
                CountEdge(pixels[i - width], pixels[i], pixels[i + width], ref edges, ref hard);
            }
        hardEdges = edges == 0 ? 0f : (float)hard / edges;
        Color[] grid = new Color[GridX * GridY];
        int cellW = width / GridX;
        int cellH = Height / GridY;
        for (int gy = 0; gy < GridY; gy++)
            for (int gx = 0; gx < GridX; gx++)
            {
                double r = 0d, g = 0d, b = 0d;
                for (int y = gy * cellH; y < (gy + 1) * cellH; y++)
                    for (int x = gx * cellW; x < (gx + 1) * cellW; x++)
                    {
                        Color32 p = pixels[y * width + x];
                        r += p.r; g += p.g; b += p.b;
                    }
                double n = cellW * cellH * 255d;
                grid[gy * GridX + gx] = new Color((float)(r / n), (float)(g / n), (float)(b / n));
            }
        UnityEngine.Object.DestroyImmediate(image);
        target.Release();
        UnityEngine.Object.DestroyImmediate(target);
        return grid;
    }

    private static void CountEdge(Color32 before, Color32 at, Color32 after, ref int edges, ref int hard)
    {
        int a = Luma(before), b = Luma(at), c = Luma(after);
        int total = Mathf.Abs(c - a);
        if (total <= 64) return;
        edges++;
        if (Mathf.Max(Mathf.Abs(b - a), Mathf.Abs(c - b)) * 20 > total * 17) hard++;
    }

    private static int Luma(Color32 p) => (p.r * 54 + p.g * 183 + p.b * 19) >> 8;
}
#endif

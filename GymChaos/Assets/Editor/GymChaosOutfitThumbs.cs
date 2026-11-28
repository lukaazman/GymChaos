#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Bakes the outfit screen's garment pictures from the game's own pipeline: the same
/// body, ScanUvInset, PlayerTopShell styles, fabrics and colours the player wears in
/// game, shown without the body. Tank top = only the cloth triangles of the scan.
/// Needs a graphics device (-Graphics). Output: Assets/Resources/UI/Outfit/{top,bottom}_{style}_{colour}.png.
/// </summary>
public static class GymChaosOutfitThumbs
{
    private const int Size = 256;
    private const int Layer = 30;
    private const string OutDir = "Assets/Resources/UI/Outfit/";
    private static IEnumerator routine;
    /// <summary>The same unmodified idle frame used throughout a bake.</summary>
    private static (AnimationClip Clip, float Time) thumbnailPose;
    private static double deadline;

    public static void Run()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        routine = Bake();
        EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        try
        {
            if (routine.MoveNext()) return;
            Debug.Log("GYMCHAOS_OUTFIT_THUMBS_OK");
            Finish(0);
        }
        catch (Exception exception)
        {
            Debug.LogError("GYMCHAOS_OUTFIT_THUMBS_FAILED " + exception);
            Finish(1);
        }
    }

    private static void Finish(int code)
    {
        EditorApplication.update -= Tick;
        AssetDatabase.Refresh();
        EditorApplication.Exit(code);
    }

    private static IEnumerator Bake()
    {
        Directory.CreateDirectory(OutDir);
        thumbnailPose = default;
        GameObject lightObject = new GameObject("Thumb Light");
        Light key = lightObject.AddComponent<Light>();
        key.type = LightType.Directional;
        key.intensity = 0.62f;
        key.color = Color.white;
        lightObject.transform.rotation = Quaternion.Euler(30f, -24f, 0f);
        GameObject fillObject = new GameObject("Thumb Fill");
        Light fill = fillObject.AddComponent<Light>();
        fill.type = LightType.Directional;
        fill.intensity = 0.24f;
        fill.color = Color.white;
        fillObject.transform.rotation = Quaternion.Euler(14f, 38f, 0f);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.58f, 0.58f, 0.58f);
        RenderSettings.fog = false;

        foreach (GymShirtColor colour in Enum.GetValues(typeof(GymShirtColor)))
        {
            foreach (GymTopStyle top in Enum.GetValues(typeof(GymTopStyle)))
            {
                GameObject model = NewModel(out SkinnedMeshRenderer body);
                IEnumerator dress = top == GymTopStyle.TankTop ? Tank(body, colour) : Shell(body, top, colour);
                while (dress.MoveNext()) yield return null;
                Save(model, "top_" + top.ToString().ToLowerInvariant() + "_" + colour.ToString().ToLowerInvariant());
                UnityEngine.Object.DestroyImmediate(model);
            }
            foreach (GymBottomStyle bottom in Enum.GetValues(typeof(GymBottomStyle)))
            {
                GameObject model = NewModel(out SkinnedMeshRenderer body);
                IEnumerator dress = Bottoms(body, bottom, colour);
                while (dress.MoveNext()) yield return null;
                Save(model, "bottom_" + bottom.ToString().ToLowerInvariant() + "_" + colour.ToString().ToLowerInvariant());
                UnityEngine.Object.DestroyImmediate(model);
            }
        }
        UnityEngine.Object.DestroyImmediate(lightObject);
        UnityEngine.Object.DestroyImmediate(fillObject);
    }

    private static GameObject NewModel(out SkinnedMeshRenderer body)
    {
        GameObject prefab = Resources.Load<GameObject>(PlayerHandRig.DefaultModelResource);
        if (prefab == null) throw new InvalidOperationException("no player model");
        GameObject model = UnityEngine.Object.Instantiate(prefab);
        model.transform.SetPositionAndRotation(new Vector3(0f, 0f, 0f), Quaternion.Euler(0f, 180f, 0f));
        foreach (Transform part in model.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = Layer;
        foreach (Animator animator in model.GetComponentsInChildren<Animator>(true)) animator.enabled = false;
        if (thumbnailPose.Clip == null) thumbnailPose = FindUprightIdle(model);
        GymClipSampler.Sample(thumbnailPose.Clip, model, thumbnailPose.Time);
        body = null;
        foreach (SkinnedMeshRenderer renderer in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (body == null || renderer.sharedMesh.vertexCount > body.sharedMesh.vertexCount) body = renderer;
        }
        return model;
    }

    /// <summary>Chooses the most upright sampled frame across the three gameplay idles.</summary>
    /// <param name="model">The gameplay outfit rig.</param>
    /// <returns>The clip and time to sample without modifying bone rotations.</returns>
    private static (AnimationClip, float) FindUprightIdle(GameObject model)
    {
        Transform hips = Bone(model, "DEF-spine"), chest = Bone(model, "DEF-spine.003");
        Transform shoulderL = Bone(model, "DEF-upper_arm.L"), shoulderR = Bone(model, "DEF-upper_arm.R");
        Transform thighL = Bone(model, "DEF-thigh.L"), thighR = Bone(model, "DEF-thigh.R");
        Transform footL = Bone(model, "DEF-foot.L"), footR = Bone(model, "DEF-foot.R");
        AnimationClip[] clips = Resources.LoadAll<AnimationClip>(PlayerHandRig.DefaultModelResource);
        AnimationClip selected = null;
        float selectedTime = 0f;
        float best = float.PositiveInfinity;
        for (int idle = 1; idle <= 3; idle++)
        {
            string name = "idle" + idle;
            AnimationClip clip = Array.Find(clips, candidate => candidate.name == name ||
                candidate.name.EndsWith("|" + name, StringComparison.OrdinalIgnoreCase));
            if (clip == null) throw new InvalidOperationException("Missing player " + name);
            float clipBest = float.PositiveInfinity;
            int frames = Mathf.CeilToInt(clip.length * clip.frameRate);
            for (int frame = 0; frame <= frames; frame++)
            {
                float time = Mathf.Min(clip.length, frame / clip.frameRate);
                GymClipSampler.Sample(clip, model, time);
                Vector3 torso = (chest.position - hips.position).normalized;
                Vector3 legs = (hips.position - (footL.position + footR.position) * 0.5f).normalized;
                float shoulderTilt = (shoulderR.position - shoulderL.position).normalized.y;
                float waistTilt = (thighR.position - thighL.position).normalized.y;
                float cost = 3f * (1f - torso.y) + (1f - legs.y) +
                    2f * shoulderTilt * shoulderTilt + 2f * waistTilt * waistTilt;
                clipBest = Mathf.Min(clipBest, cost);
                if (cost >= best) continue;
                best = cost;
                selected = clip;
                selectedTime = time;
            }
            Debug.Log($"GYMCHAOS_OUTFIT_IDLE_CANDIDATE clip={clip.name} samples={frames + 1} score={clipBest:F4}");
        }
        Debug.Log($"GYMCHAOS_OUTFIT_UPRIGHT_IDLE_OK clip={selected.name} seconds={selectedTime:F3} score={best:F4}");
        return (selected, selectedTime);
    }

    /// <summary>Looks up a required deform bone on the game rig.</summary>
    /// <param name="model">The gameplay outfit rig.</param>
    /// <param name="name">The imported deform bone name.</param>
    /// <returns>The required deform bone.</returns>
    private static Transform Bone(GameObject model, string name) =>
        GymShared.FindDescendant(model.transform, name) ?? throw new InvalidOperationException("Missing outfit bone " + name);

    private static Texture2D Load(string path) => Resources.Load<Texture2D>(path);

    private static void Skin(SkinnedMeshRenderer body, Texture texture)
    {
        foreach (SkinnedMeshRenderer renderer in body.transform.root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (PlayerTopShell.IsShellObject(renderer.name)) continue;
            Material material = renderer.material;
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", texture);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.12f);
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", 0.12f);
            material.DisableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
            renderer.sharedMaterial = material;
        }
    }

    private static IEnumerator Shell(SkinnedMeshRenderer body, GymTopStyle top, GymShirtColor colour)
    {
        Texture outfit = Load(PlayerCosmeticLoadout.GetOutfitTexturePath(top, colour));
        body.sharedMesh = ScanUvInset.Apply(body.sharedMesh, outfit);
        PlayerTopShell.Style style = top == GymTopStyle.Oversized ? PlayerTopShell.Oversized : PlayerTopShell.Onyx;
        Color band = top == GymTopStyle.Oversized ? PlayerCosmeticLoadout.GetShirtColor(colour) : new Color(0.03f, 0.03f, 0.034f);
        SkinnedMeshRenderer shell = null;
        deadline = EditorApplication.timeSinceStartup + 60d;
        while ((shell = PlayerTopShell.Attach(body, style, outfit, band)) == null)
        {
            if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("top shell " + top);
            yield return null;
        }
        body.enabled = false;
        foreach (SkinnedMeshRenderer other in body.transform.root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if (other != shell) other.enabled = false;
    }

    private static IEnumerator Bottoms(SkinnedMeshRenderer body, GymBottomStyle bottom, GymShirtColor colour)
    {
        Texture outfit = Load(PlayerCosmeticLoadout.GetOutfitTexturePath(GymTopStyle.TankTop, GymShirtColor.Black));
        body.sharedMesh = ScanUvInset.Apply(body.sharedMesh, outfit);
        PlayerTopShell.Style style = bottom == GymBottomStyle.Pants ? PlayerTopShell.Pants : PlayerTopShell.Shorts;
        Texture2D fabric = Load(bottom == GymBottomStyle.Pants
            ? PlayerCosmeticLoadout.PantsFabricTexture : PlayerCosmeticLoadout.BottomsFabricTexture);
        Color color = PlayerCosmeticLoadout.GetShirtColor(colour);
        Color tint = color / PlayerTopShell.BottomsFabricLevel;
        tint.a = 1f;
        SkinnedMeshRenderer shell = null;
        deadline = EditorApplication.timeSinceStartup + 60d;
        while ((shell = PlayerTopShell.Attach(body, style, fabric != null ? ScanTextureMips.Limit(fabric) : null,
                   color * 0.85f, tint)) == null)
        {
            if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("bottoms " + bottom);
            yield return null;
        }
        foreach (SkinnedMeshRenderer other in body.transform.root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if (other != shell) other.enabled = false;
    }

    // The tank top is painted on the scan: keep only the triangles where the coloured
    // shirt texture differs from the bare-skin body texture.
    private static IEnumerator Tank(SkinnedMeshRenderer body, GymShirtColor colour)
    {
        Texture2D shirt = Load(PlayerCosmeticLoadout.GetOutfitTexturePath(GymTopStyle.TankTop, colour));
        Texture2D skin = Load(PlayerCosmeticLoadout.UnderShellBodyTexture);
        Texture2D cutout = Load(PlayerCosmeticLoadout.GetOutfitTexturePath(GymTopStyle.TankTop, GymShirtColor.White));
        Color[] shirtPixels = Readable(cutout, out int width, out int height);
        Color[] skinPixels = Readable(skin, out int skinWidth, out int skinHeight);
        Mesh mesh = UnityEngine.Object.Instantiate(body.sharedMesh);
        Vector2[] uv = mesh.uv;
        Func<Vector2, bool> cloth = point =>
        {
            Color a = Sample(shirtPixels, width, height, point);
            Color b = Sample(skinPixels, skinWidth, skinHeight, point);
            return Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) > 0.12f;
        };
        List<List<int>> keptBySub = new List<List<int>>();
        for (int sub = 0; sub < mesh.subMeshCount; sub++)
        {
            int[] triangles = mesh.GetTriangles(sub);
            List<int> kept = new List<int>();
            for (int i = 0; i + 2 < triangles.Length; i += 3)
            {
                Vector2 a = uv[triangles[i]], b = uv[triangles[i + 1]], c = uv[triangles[i + 2]];
                if (!cloth((a + b + c) / 3f)) continue;
                int hits = (cloth(a) ? 1 : 0) + (cloth(b) ? 1 : 0) + (cloth(c) ? 1 : 0);
                if (hits >= 2) { kept.Add(triangles[i]); kept.Add(triangles[i + 1]); kept.Add(triangles[i + 2]); }
            }
            keptBySub.Add(kept);
        }
        KeepLargestPiece(mesh, keptBySub);
        for (int sub = 0; sub < mesh.subMeshCount; sub++) mesh.SetTriangles(keptBySub[sub], sub);
        body.sharedMesh = mesh;
        Skin(body, shirt);
        yield return null;
    }

    // Stray cloth-coloured specks elsewhere on the scan: keep the biggest welded piece only.
    private static void KeepLargestPiece(Mesh mesh, List<List<int>> keptBySub)
    {
        Vector3[] vertices = mesh.vertices;
        Dictionary<Vector3Int, int> weld = new Dictionary<Vector3Int, int>();
        int[] parent = new int[vertices.Length];
        int[] id = new int[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            parent[i] = i;
            Vector3Int key = Vector3Int.RoundToInt(vertices[i] * 10000f);
            if (weld.TryGetValue(key, out int other)) parent[i] = other; else weld[key] = i;
        }
        Func<int, int> find = null;
        find = x => parent[x] == x ? x : (parent[x] = find(parent[x]));
        foreach (List<int> kept in keptBySub)
            for (int i = 0; i + 2 < kept.Count; i += 3)
            {
                int a = find(kept[i]), b = find(kept[i + 1]), c = find(kept[i + 2]);
                parent[b] = a;
                parent[find(c)] = find(a);
            }
        Dictionary<int, int> size = new Dictionary<int, int>();
        foreach (List<int> kept in keptBySub)
            for (int i = 0; i < kept.Count; i += 3)
            {
                int root = find(kept[i]);
                size[root] = size.TryGetValue(root, out int n) ? n + 1 : 1;
            }
        int best = -1, bestSize = 0;
        foreach (KeyValuePair<int, int> pair in size) if (pair.Value > bestSize) { best = pair.Key; bestSize = pair.Value; }
        foreach (List<int> kept in keptBySub)
        {
            List<int> filtered = new List<int>();
            for (int i = 0; i + 2 < kept.Count; i += 3)
                if (find(kept[i]) == best) { filtered.Add(kept[i]); filtered.Add(kept[i + 1]); filtered.Add(kept[i + 2]); }
            kept.Clear();
            kept.AddRange(filtered);
        }
    }

    private static Color[] Readable(Texture2D texture, out int width, out int height)
    {
        width = texture.width;
        height = texture.height;
        RenderTexture target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Graphics.Blit(texture, target);
        RenderTexture previous = RenderTexture.active;
        RenderTexture.active = target;
        Texture2D copy = new Texture2D(width, height, TextureFormat.RGBA32, false);
        copy.ReadPixels(new Rect(0, 0, width, height), 0, 0);
        copy.Apply();
        RenderTexture.active = previous;
        RenderTexture.ReleaseTemporary(target);
        Color[] pixels = copy.GetPixels();
        UnityEngine.Object.DestroyImmediate(copy);
        return pixels;
    }

    private static Color Sample(Color[] pixels, int width, int height, Vector2 uv)
    {
        int x = Mathf.Clamp(Mathf.FloorToInt(uv.x * width), 0, width - 1);
        int y = Mathf.Clamp(Mathf.FloorToInt(uv.y * height), 0, height - 1);
        return pixels[y * width + x];
    }

    private static void Save(GameObject model, string name)
    {
        string pair = name.StartsWith("top_") ? "DEF-upper_arm" : "DEF-thigh";
        Vector3 axis = Bone(model, pair + ".R").position - Bone(model, pair + ".L").position;
        Vector3 forward = Vector3.Cross(axis, Vector3.up).normalized;
        if (Vector3.Dot(forward, model.transform.forward) < 0f) forward = -forward;
        Quaternion view = Quaternion.LookRotation(-forward, Vector3.up) * Quaternion.Euler(6f, 0f, 0f);
        Bounds bounds = ProjectGarment(model, Quaternion.Inverse(view), out Mesh bottomPreview);
        float distance = bounds.size.magnitude * 2f;
        GameObject cameraObject = new GameObject("Thumb Camera");
        Camera camera = cameraObject.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.clear;
        camera.cullingMask = 1 << Layer;
        camera.orthographic = true;
        camera.orthographicSize = Mathf.Max(bounds.extents.y, bounds.extents.x) * 1.16f;
        camera.nearClipPlane = 0.01f;
        camera.farClipPlane = distance * 3f;
        cameraObject.transform.SetPositionAndRotation(view * (bounds.center - Vector3.forward * distance), view);
        RenderTexture target = new RenderTexture(Size * 2, Size * 2, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
        {
            antiAliasing = 2,
            filterMode = FilterMode.Bilinear
        };
        camera.targetTexture = target;
        camera.Render();
        RenderTexture previous = RenderTexture.active;
        RenderTexture downsampled = RenderTexture.GetTemporary(Size, Size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Graphics.Blit(target, downsampled);
        RenderTexture.active = downsampled;
        Texture2D picture = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
        picture.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
        CleanPreviewEdges(picture, name.StartsWith("top_tanktop_", StringComparison.Ordinal));
        picture.Apply();
        RenderTexture.active = previous;
        RenderTexture.ReleaseTemporary(downsampled);
        File.WriteAllBytes(OutDir + name + ".png", picture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(picture);
        camera.targetTexture = null;
        target.Release();
        UnityEngine.Object.DestroyImmediate(target);
        UnityEngine.Object.DestroyImmediate(cameraObject);
        if (bottomPreview != null) UnityEngine.Object.DestroyImmediate(bottomPreview);
    }

    // An alpha opening smooths tiny silhouette fragments while preserving fabric detail.
    private static void CleanPreviewEdges(Texture2D picture, bool tank)
    {
        int radius = tank ? 2 : 1;
        Color32[] pixels = picture.GetPixels32();
        byte[] interior = new byte[pixels.Length];
        for (int y = radius; y < Size - radius; y++)
        for (int x = radius; x < Size - radius; x++)
        {
            byte alpha = 255;
            for (int offsetY = -radius; offsetY <= radius; offsetY++)
            for (int offsetX = -radius; offsetX <= radius; offsetX++)
                alpha = Math.Min(alpha, pixels[(y + offsetY) * Size + x + offsetX].a);
            interior[y * Size + x] = alpha;
        }
        for (int y = radius; y < Size - radius; y++)
        for (int x = radius; x < Size - radius; x++)
        {
            int index = y * Size + x;
            if (pixels[index].a == 0) continue;
            byte alpha = 0;
            for (int offsetY = -radius; offsetY <= radius; offsetY++)
            for (int offsetX = -radius; offsetX <= radius; offsetX++)
                alpha = Math.Max(alpha, interior[(y + offsetY) * Size + x + offsetX]);
            pixels[index].a = Math.Min(pixels[index].a, alpha);
        }
        if (tank) RemoveDetachedTankPixels(pixels, interior);
        picture.SetPixels32(pixels);
    }

    // The front panel crosses the thumbnail centre; detached back-neckline flecks do not.
    private static void RemoveDetachedTankPixels(Color32[] pixels, byte[] visited)
    {
        Array.Clear(visited, 0, visited.Length);
        int centre = Size / 2 * Size + Size / 2;
        if (pixels[centre].a == 0) throw new InvalidOperationException("No tank fabric at the frame centre.");
        Queue<int> connected = new Queue<int>();
        connected.Enqueue(centre);
        visited[centre] = 1;
        while (connected.Count > 0)
        {
            int index = connected.Dequeue();
            int x = index % Size;
            int y = index / Size;
            if (x > 0) Follow(index - 1);
            if (x < Size - 1) Follow(index + 1);
            if (y > 0) Follow(index - Size);
            if (y < Size - 1) Follow(index + Size);
        }
        for (int i = 0; i < pixels.Length; i++)
            if (visited[i] == 0) pixels[i].a = 0;

        void Follow(int index)
        {
            if (visited[index] != 0 || pixels[index].a == 0) return;
            visited[index] = 1;
            connected.Enqueue(index);
        }
    }

    /// <summary>Measures the visible garment triangles in camera space.</summary>
    /// <param name="model">The dressed outfit model.</param>
    /// <param name="worldToView">The rotation from world to thumbnail camera space.</param>
    /// <param name="bottomPreview">The temporary mesh used for editing the bottoms' presentation.</param>
    /// <returns>The bounds of the visible garment triangles.</returns>
    private static Bounds ProjectGarment(GameObject model, Quaternion worldToView, out Mesh bottomPreview)
    {
        bottomPreview = null;
        Bounds bounds = default;
        bool any = false;
        foreach (SkinnedMeshRenderer renderer in model.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            if (!renderer.enabled) continue;
            renderer.updateWhenOffscreen = true;
            Mesh baked = new Mesh();
            renderer.BakeMesh(baked, false);
            Vector3[] vertices = baked.vertices;
            int[] triangles = baked.triangles;
            bool pants = renderer.name == PlayerTopShell.PantsObjectName;
            bool shorts = renderer.name == PlayerTopShell.ShortsObjectName;
            Transform transform = renderer.transform;
            // The live skinned tops already include the imported rig's scale.
            Matrix4x4 localToWorld = pants || shorts ? transform.localToWorldMatrix :
                Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one);
            Matrix4x4 localToView = Matrix4x4.Rotate(worldToView) * localToWorld;
            foreach (int index in triangles)
            {
                // The baked mesh still contains unused body vertices.
                Vector3 point = localToView.MultiplyPoint3x4(vertices[index]);
                if (!any) { bounds = new Bounds(point, Vector3.zero); any = true; }
                else bounds.Encapsulate(point);
            }
            if (pants || shorts)
            {
                PolishBottomPreview(renderer, baked, vertices, localToView, bounds, pants);
                bottomPreview = baked;
            }
            else UnityEngine.Object.DestroyImmediate(baked);
        }
        if (!any) throw new InvalidOperationException("No garment triangles to render.");
        return bounds;
    }

    // Adjust only the outfit picture, after the game cloth has taken the authored pose.
    private static void PolishBottomPreview(SkinnedMeshRenderer source, Mesh mesh, Vector3[] vertices,
        Matrix4x4 localToView, Bounds bounds, bool pants)
    {
        Matrix4x4 viewToLocal = localToView.inverse;
        float hem = bounds.min.y + 0.033f * bounds.size.y;
        float inward = 0.05f * bounds.size.x;
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 point = localToView.MultiplyPoint3x4(vertices[i]);
            if (pants)
            {
                float belowHip = Mathf.InverseLerp(bounds.min.y + 0.70f * bounds.size.y,
                    bounds.min.y + 0.16f * bounds.size.y, point.y);
                float side = Mathf.Clamp((point.x - bounds.center.x) / (2f * inward), -1f, 1f);
                point.x -= side * inward * Mathf.SmoothStep(0f, 1f, belowHip);
            }
            else point.y = Mathf.Max(point.y, hem);
            vertices[i] = viewToLocal.MultiplyPoint3x4(point);
        }
        mesh.vertices = vertices;
        mesh.RecalculateBounds();

        GameObject preview = new GameObject("Bottoms Picture") { layer = Layer };
        preview.transform.SetParent(source.transform, false);
        preview.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = preview.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = source.sharedMaterials;
        renderer.shadowCastingMode = source.shadowCastingMode;
        renderer.receiveShadows = source.receiveShadows;
        source.enabled = false;
    }
}
#endif

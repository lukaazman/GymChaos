using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public static class GymInteriorBuilder
{
    private const string RootName = "Gym Interior (Runtime)";
    private static Bounds mainGymBounds;
    private static bool mainGymBoundsReady;

    public static bool TryGetMainGymBounds(out Bounds bounds)
    {
        if (!mainGymBoundsReady)
        {
            GameObject root = GameObject.Find(RootName);
            Transform floor = root != null ? root.transform.Find("Rubber Floor") : null;
            Renderer renderer = floor != null ? floor.GetComponent<Renderer>() : null;
            if (renderer != null)
            {
                Bounds floorBounds = renderer.bounds;
                mainGymBounds = new Bounds(
                    new Vector3(floorBounds.center.x, floorBounds.center.y + 4.25f,
                        floorBounds.center.z),
                    new Vector3(floorBounds.size.x, 8.5f, floorBounds.size.z));
                mainGymBoundsReady = true;
            }
        }

        bounds = mainGymBounds;
        return mainGymBoundsReady;
    }

    private struct PosterDefinition
    {
        public string ResourcePath;

        public PosterDefinition(string resourcePath)
        {
            ResourcePath = resourcePath;
        }
    }

    private static readonly PosterDefinition[] MeccaPosters =
    {
        new PosterDefinition("Environment/Posters/Flex_Wheeler_Reddit"),
        new PosterDefinition("Environment/Posters/Dorian_Yates_IronCompany"),
        new PosterDefinition("Environment/Posters/Frank_Zane_Squarespace"),
        new PosterDefinition("Environment/Posters/Phil_Heath_Google"),
        new PosterDefinition("Environment/Posters/Tom_Platz_Pinimg"),
        new PosterDefinition("Environment/Posters/Lee_Priest_Reddit"),
        new PosterDefinition("Environment/Posters/Lou_Ferrigno_Reddit"),
        new PosterDefinition("Environment/Posters/Markus_Ruhl_Google"),
        new PosterDefinition("Environment/Posters/Ronnie_Coleman_Pinimg"),
        new PosterDefinition("Environment/Posters/Kevin_Levrone_Pinimg")
    };

    public static void Build(PlayerMovement player)
    {
        RemoveLegacyExteriorHorizon();
        RemoveLegacyVisibleSun();
        if (GameObject.Find(RootName) != null)
        {
            return;
        }

        Bounds equipmentBounds = FindEquipmentBounds(player);
        float floorY = player != null ? player.transform.position.y - 1.05f : equipmentBounds.min.y;
        float width = Mathf.Clamp(equipmentBounds.size.x + 10f, 34f, 68f);
        float depth = Mathf.Clamp(equipmentBounds.size.z + 10f, 32f, 68f);
        float height = 8.5f;
        Vector3 center = new Vector3(equipmentBounds.center.x, floorY, equipmentBounds.center.z);
        mainGymBounds = new Bounds(
            center + Vector3.up * (height * 0.5f),
            new Vector3(width, height, depth));
        mainGymBoundsReady = true;

        GameObject root = new GameObject(RootName);
        Material floor = GymSurfaceMaterialFactory.CreateGymFloor("Gym rubber floor", GymPalette.GymRubber, new Vector2(width, depth));
        Material wall = GymMaterialLibrary.Lit("Warm concrete walls", new Color(0.36f, 0.39f, 0.41f), 0f, 0.25f);
        Material ceiling = GymMaterialLibrary.Lit("Ceiling", new Color(0.07f, 0.075f, 0.08f), 0.3f, 0.24f);
        Material accent = GymMaterialLibrary.Lit("Gym accent", new Color(0.78f, 0.13f, 0.07f), 0.05f, 0.45f);
        Material trim = GymMaterialLibrary.Lit("Dark trim", new Color(0.025f, 0.03f, 0.035f), 0.4f, 0.68f);
        Material mirror = GymMaterialLibrary.Lit("Mirror", new Color(0.62f, 0.7f, 0.74f), 1f, 1f);
        Material glass = GymMaterialLibrary.MakeTransparent(GymMaterialLibrary.NewLit(
            "Sunlit window glass", new Color(0.7f, 0.76f, 0.8f, 0.16f), 0f, 0.94f));
        Material lightMaterial = GymMaterialLibrary.Lit("Ceiling light", new Color(0.92f, 0.96f, 1f), 0f, 0.9f, emission: new Color(1.7f, 1.75f, 1.8f));

        CreateBox("Rubber Floor", root.transform, center + Vector3.down * 0.12f, new Vector3(width, 0.24f, depth), floor, true);
        CreateBox("Ceiling", root.transform, center + Vector3.up * height, new Vector3(width, 0.24f, depth), ceiling, true);
        CreateSouthWallWithBackRoomDoor(root.transform, center, width, depth, height, wall);
        CreateBox("West Wall", root.transform, center + new Vector3(-width * 0.5f, height * 0.5f, 0f), new Vector3(0.32f, height, depth), wall, true);
        CreateEastWallWithDoor(root.transform, center, width, depth, height, wall, trim, accent);

        CreateWindowWall(root.transform, center, width, depth, height, wall, trim, glass);
        const float visitorDoorWidth = 3.25f;
        float visitorDoorZ = GetReceptionDoorZ(center, depth, visitorDoorWidth);
        CreateWallBand(
            root.transform, center, width, depth, 0.18f, 0.18f, trim,
            visitorDoorZ, visitorDoorWidth);
        CreateMirrors(root.transform, center, width, depth, mirror, trim, player != null ? player.playerCamera : null);
        GymIndustrialCeiling.Build(root.transform, center, width, depth, height, lightMaterial);
        CreateLighting(root.transform, center, width, depth, height, lightMaterial);
        CreateRoomDetails(root.transform, center, width, depth, height, accent, trim, wall);
        GymBackRoomBuilder.Build(root.transform, center, width, depth, height, player);
        GymTimeOfDay.CreateForScene(root.transform, center, width, depth, 2.05f, 7.05f);
    }

    private static void RemoveLegacyExteriorHorizon()
    {
        GameObject legacyHorizon = GameObject.Find("Exterior green horizon");
        if (legacyHorizon != null)
        {
            Object.Destroy(legacyHorizon);
        }
    }

    private static void RemoveLegacyVisibleSun()
    {
        GameObject runtimeRoot = GameObject.Find(RootName);
        string[] legacySunObjects =
        {
            "Exterior visible sun",
            "Exterior sun halo",
            "Exterior visible moon",
            "Exterior moon halo"
        };
        for (int i = 0; i < legacySunObjects.Length; i++)
        {
            GameObject legacySun = GameObject.Find(legacySunObjects[i]);
            if (legacySun != null &&
                (runtimeRoot == null || !legacySun.transform.IsChildOf(runtimeRoot.transform)))
            {
                Object.Destroy(legacySun);
            }
        }
    }

    private static Bounds FindEquipmentBounds(PlayerMovement player)
    {
        Renderer[] renderers = Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
        bool hasBounds = false;
        Bounds bounds = new Bounds(player != null ? player.transform.position : Vector3.zero, Vector3.one * 10f);

        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null || renderer is ParticleSystemRenderer || renderer.GetComponentInParent<PlayerMovement>() != null)
            {
                continue;
            }

            string lower = renderer.name.ToLowerInvariant();
            if (lower.Contains("plane") || lower.Contains("flooring") || lower.Contains("global volume"))
            {
                continue;
            }

            if (!hasBounds)
            {
                bounds = renderer.bounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        return bounds;
    }

    private static void CreateWindowWall(
        Transform parent, Vector3 center, float width, float depth, float height,
        Material wall, Material frame, Material glass)
    {
        const float openingBottom = 2.05f;
        const float openingTop = 7.05f;
        float openingHeight = openingTop - openingBottom;
        float openingWidth = Mathf.Min(width - 6f, 28f);
        float sideWidth = Mathf.Max(1.5f, (width - openingWidth) * 0.5f);
        float wallZ = center.z + depth * 0.5f;

        CreateBox(
            "North Wall Lower",
            parent,
            new Vector3(center.x, center.y + openingBottom * 0.5f, wallZ),
            new Vector3(width, openingBottom, 0.32f),
            wall,
            true);
        CreateBox(
            "North Wall Upper",
            parent,
            new Vector3(center.x, center.y + openingTop + (height - openingTop) * 0.5f, wallZ),
            new Vector3(width, height - openingTop, 0.32f),
            wall,
            true);
        CreateBox(
            "North Wall West",
            parent,
            new Vector3(center.x - openingWidth * 0.5f - sideWidth * 0.5f,
                center.y + openingBottom + openingHeight * 0.5f, wallZ),
            new Vector3(sideWidth, openingHeight, 0.32f),
            wall,
            true);
        CreateBox(
            "North Wall East",
            parent,
            new Vector3(center.x + openingWidth * 0.5f + sideWidth * 0.5f,
                center.y + openingBottom + openingHeight * 0.5f, wallZ),
            new Vector3(sideWidth, openingHeight, 0.32f),
            wall,
            true);

        const int windowCount = 5;
        float mullionWidth = 0.13f;
        float panelWidth = (openingWidth - mullionWidth * (windowCount + 1)) / windowCount;
        float panelCenterY = center.y + openingBottom + openingHeight * 0.5f;
        const float glassInset = -0.015f;
        // The frame projects toward the gym interior. Put the glass just
        // behind that inner frame face and slightly into the wall so there
        // is no dark/green sliver between the pane, frame and wall at an
        // oblique camera angle.
        float glassZ = wallZ - 0.175f;
        float openingStartX = center.x - openingWidth * 0.5f;
        for (int i = 0; i < windowCount; i++)
        {
            // Centre each pane between the actual inner mullion faces. The
            // small overlap is intentional: the black frame hides the edge
            // instead of allowing a camera-facing gap to expose the wall.
            float panelX = openingStartX + mullionWidth + panelWidth * 0.5f +
                i * (panelWidth + mullionWidth);
            CreateBox(
                "Window glass",
                parent,
                new Vector3(panelX, panelCenterY, glassZ),
                new Vector3(
                    Mathf.Max(0.1f, panelWidth - glassInset * 2f),
                    openingHeight - glassInset * 2f,
                    0.035f),
                glass,
                true);
        }

        CreateBox("Window sill", parent,
            new Vector3(center.x, center.y + openingBottom, wallZ - 0.03f),
            new Vector3(openingWidth + 0.3f, 0.15f, 0.42f), frame, true);
        CreateBox("Window header", parent,
            new Vector3(center.x, center.y + openingTop, wallZ - 0.03f),
            new Vector3(openingWidth + 0.3f, 0.15f, 0.42f), frame, true);
        for (int i = 0; i <= windowCount; i++)
        {
            // Include half the mullion width in the boundary position so the
            // two outside mullions finish flush with the wall returns.
            float x = openingStartX + mullionWidth * 0.5f +
                i * (panelWidth + mullionWidth);
            CreateBox("Window mullion", parent,
                new Vector3(x, panelCenterY, wallZ - 0.03f),
                new Vector3(mullionWidth, openingHeight, 0.38f), frame, true);
        }

        CreateExteriorView(parent, center, width, depth, openingBottom, openingTop);
    }

    private static void CreateEastWallWithDoor(
        Transform parent,
        Vector3 center,
        float width,
        float depth,
        float height,
        Material wall,
        Material frame,
        Material accent)
    {
        const float doorWidth = 3.25f;
        const float doorHeight = 3.45f;
        float wallX = center.x + width * 0.5f;
        float minZ = center.z - depth * 0.5f;
        float maxZ = center.z + depth * 0.5f;
        // Reception and the generated player spawn are on the east/reception
        // side of the room. Keep the door on this wall and align its opening
        // with the reception desk instead of placing it across the room.
        float doorZ = GetReceptionDoorZ(center, depth, doorWidth);
        float southLength = Mathf.Max(0.5f, doorZ - doorWidth * 0.5f - minZ);
        float northLength = Mathf.Max(0.5f, maxZ - (doorZ + doorWidth * 0.5f));

        CreateBox(
            "East Wall South",
            parent,
            new Vector3(wallX, center.y + height * 0.5f, minZ + southLength * 0.5f),
            new Vector3(0.32f, height, southLength),
            wall,
            true);
        CreateBox(
            "East Wall North",
            parent,
            new Vector3(wallX, center.y + height * 0.5f, maxZ - northLength * 0.5f),
            new Vector3(0.32f, height, northLength),
            wall,
            true);
        CreateBox(
            "East Wall Above Visitor Door",
            parent,
            new Vector3(wallX, center.y + doorHeight + (height - doorHeight) * 0.5f, doorZ),
            new Vector3(0.32f, height - doorHeight, doorWidth),
            wall,
            true);

        GameObject doorwayObject = new GameObject("Gym Visitor Doorway");
        doorwayObject.transform.SetParent(parent, true);
        Vector3 doorCenter = new Vector3(wallX + 0.08f, center.y + doorHeight * 0.5f, doorZ);
        doorwayObject.transform.position = doorCenter;
        GymDoorway doorway = doorwayObject.AddComponent<GymDoorway>();

        // Satin aluminium frame and clear glass, like a commercial gym
        // entrance: two double-acting glass leaves under a glazed transom,
        // overhead closers on the inside and a green exit sign above.
        Material aluminium = GymMaterialLibrary.Lit(
            "Door satin aluminium", new Color(0.56f, 0.58f, 0.6f), 0.85f, 0.52f);
        Material darkSeal = GymMaterialLibrary.Lit(
            "Door rubber seal", new Color(0.03f, 0.03f, 0.035f), 0f, 0.3f);
        Material doorGlass = GymMaterialLibrary.MakeTransparent(GymMaterialLibrary.NewLit(
            "Door clear glass", new Color(0.78f, 0.88f, 0.92f, 0.14f), 0f, 0.96f));

        const float frameWidth = 0.1f;
        const float leafHeight = 2.62f;
        const float transomBar = 0.1f;
        float floorY = center.y;
        float jambMinZ = doorZ - doorWidth * 0.5f;
        float jambMaxZ = doorZ + doorWidth * 0.5f;

        CreateBox("Visitor Door Frame Left", doorwayObject.transform,
            new Vector3(wallX, floorY + doorHeight * 0.5f, jambMinZ + frameWidth * 0.5f),
            new Vector3(0.36f, doorHeight, frameWidth), aluminium, false);
        CreateBox("Visitor Door Frame Right", doorwayObject.transform,
            new Vector3(wallX, floorY + doorHeight * 0.5f, jambMaxZ - frameWidth * 0.5f),
            new Vector3(0.36f, doorHeight, frameWidth), aluminium, false);
        CreateBox("Visitor Door Frame Top", doorwayObject.transform,
            new Vector3(wallX, floorY + doorHeight - frameWidth * 0.5f, doorZ),
            new Vector3(0.36f, frameWidth, doorWidth), aluminium, false);
        CreateBox("Visitor Door Transom Bar", doorwayObject.transform,
            new Vector3(wallX, floorY + leafHeight + transomBar * 0.5f + 0.01f, doorZ),
            new Vector3(0.2f, transomBar, doorWidth - frameWidth * 2f), aluminium, false);
        GameObject transomGlass = CreateBox("Visitor Door Transom Glass", doorwayObject.transform,
            new Vector3(wallX, floorY + (leafHeight + transomBar + doorHeight - frameWidth) * 0.5f, doorZ),
            new Vector3(0.02f, doorHeight - frameWidth - leafHeight - transomBar,
                doorWidth - frameWidth * 2f), doorGlass, false);
        DisableShadows(transomGlass);
        CreateBox("Visitor Door Threshold", doorwayObject.transform,
            new Vector3(wallX, floorY + 0.006f, doorZ),
            new Vector3(0.36f, 0.012f, doorWidth - frameWidth * 2f), aluminium, false);

        GameObject leavesRoot = new GameObject("Visitor Door Leaves");
        leavesRoot.transform.SetParent(doorwayObject.transform, false);
        leavesRoot.transform.position = new Vector3(wallX, floorY, doorZ);
        GymAutoDoor autoDoor = doorwayObject.AddComponent<GymAutoDoor>();
        autoDoor.Configure(GymDoorway.AutoDoorName, GymAutoDoor.DoorKind.Swing,
            new Vector3(wallX, floorY + 1f, doorZ), Vector3.right, doorWidth, 0.62f, 0.95f);

        float leafWidth = (doorWidth - frameWidth * 2f) * 0.5f - 0.008f;
        for (int side = 0; side < 2; side++)
        {
            // +1: hinge on the south jamb, leaf runs north; -1: the reverse.
            float direction = side == 0 ? 1f : -1f;
            float hingeZ = side == 0 ? jambMinZ + frameWidth : jambMaxZ - frameWidth;
            GameObject pivot = new GameObject(side == 0 ? "Visitor Door Leaf South" : "Visitor Door Leaf North");
            pivot.transform.SetParent(leavesRoot.transform, false);
            pivot.transform.position = new Vector3(wallX, floorY, hingeZ);
            BuildDoorLeaf(pivot.transform, direction, leafWidth, leafHeight,
                aluminium, darkSeal, doorGlass);
            autoDoor.AddSwingLeaf(pivot.transform, direction, 86f);

            // Overhead closer on the gym side, on the transom bar by the hinge.
            CreateBox("Visitor Door Closer", doorwayObject.transform,
                new Vector3(wallX - 0.16f, floorY + leafHeight + 0.06f,
                    hingeZ + direction * 0.42f),
                new Vector3(0.09f, 0.08f, 0.5f), aluminium, false);
        }

        // Green running-man exit sign on the gym side above the door.
        Material exitGreen = GymMaterialLibrary.Lit("Exit sign green", new Color(0.02f, 0.55f, 0.2f), 0f, 0.6f, emission: new Color(0.05f, 1.6f, 0.5f));
        Material exitWhite = GymMaterialLibrary.Lit("Exit sign white", Color.white, 0f, 0.6f, emission: new Color(1.6f, 1.6f, 1.6f));
        float signY = floorY + doorHeight + 0.32f;
        float signX = wallX - 0.2f;
        DisableShadows(CreateBox("Visitor Door Exit Sign", doorwayObject.transform,
            new Vector3(signX, signY, doorZ), new Vector3(0.06f, 0.3f, 0.72f), exitGreen, false));
        DisableShadows(CreateBox("Visitor Door Exit Sign Door", doorwayObject.transform,
            new Vector3(signX - 0.032f, signY, doorZ + 0.2f), new Vector3(0.004f, 0.2f, 0.12f), exitWhite, false));
        DisableShadows(CreateBox("Visitor Door Exit Sign Arrow", doorwayObject.transform,
            new Vector3(signX - 0.032f, signY, doorZ - 0.14f), new Vector3(0.004f, 0.05f, 0.26f), exitWhite, false));
        DisableShadows(CreateBox("Visitor Door Exit Sign Arrow Head", doorwayObject.transform,
            new Vector3(signX - 0.032f, signY, doorZ - 0.26f), new Vector3(0.004f, 0.14f, 0.05f), exitWhite, false));
        CreateBox("Visitor Door Exit Sign Bracket", doorwayObject.transform,
            new Vector3(wallX - 0.17f, signY + 0.2f, doorZ), new Vector3(0.04f, 0.1f, 0.3f), aluminium, false);

        Vector3 interiorPoint = new Vector3(wallX - 1.45f, center.y, doorZ);
        Vector3 exteriorPoint = new Vector3(wallX + 3.25f, center.y, doorZ);
        doorway.Configure(doorCenter, interiorPoint, exteriorPoint, leavesRoot.transform, autoDoor);
    }

    /// <summary>One glass leaf under a hinge pivot; it runs along local +z * direction.</summary>
    private static void BuildDoorLeaf(Transform pivot, float direction, float width, float height,
        Material aluminium, Material seal, Material glass)
    {
        const float stile = 0.075f;
        const float depth = 0.055f;
        const float bottomRail = 0.2f;
        const float topRail = 0.09f;
        void Part(string name, float y, float z, Vector3 size, Material material, bool shadows = true)
        {
            GameObject part = CreateBox(name, pivot, pivot.TransformPoint(new Vector3(0f, y, z * direction)),
                size, material, false);
            part.transform.localRotation = Quaternion.identity;
            if (!shadows) DisableShadows(part);
        }

        Part("Leaf Hinge Stile", height * 0.5f, stile * 0.5f, new Vector3(depth, height, stile), aluminium);
        Part("Leaf Lock Stile", height * 0.5f, width - stile * 0.5f, new Vector3(depth, height, stile), aluminium);
        Part("Leaf Top Rail", height - topRail * 0.5f, width * 0.5f, new Vector3(depth, topRail, width), aluminium);
        Part("Leaf Kick Rail", bottomRail * 0.5f, width * 0.5f, new Vector3(depth, bottomRail, width), aluminium);
        Part("Leaf Meeting Seal", height * 0.5f, width + 0.002f, new Vector3(0.03f, height - 0.04f, 0.012f), seal, false);
        Part("Leaf Glass", (bottomRail + height - topRail) * 0.5f, width * 0.5f,
            new Vector3(0.016f, height - bottomRail - topRail, width - stile * 2f), glass, false);
        // Pull handles on both faces near the meeting edge.
        float handleZ = width - stile - 0.07f;
        for (int face = -1; face <= 1; face += 2)
        {
            Part("Leaf Pull Handle", 1.08f, handleZ, new Vector3(0.025f, 0.5f, 0.025f), aluminium, false);
            Transform handle = pivot.GetChild(pivot.childCount - 1);
            handle.localPosition += new Vector3(face * 0.075f, 0f, 0f);
            Part("Leaf Handle Standoff", 1.25f, handleZ, new Vector3(0.05f, 0.02f, 0.02f), aluminium, false);
            pivot.GetChild(pivot.childCount - 1).localPosition += new Vector3(face * 0.045f, 0f, 0f);
            Part("Leaf Handle Standoff", 0.91f, handleZ, new Vector3(0.05f, 0.02f, 0.02f), aluminium, false);
            pivot.GetChild(pivot.childCount - 1).localPosition += new Vector3(face * 0.045f, 0f, 0f);
        }
        // Closer arm, fixed to the top rail on the gym side.
        Part("Leaf Closer Arm", height - 0.02f, 0.38f, new Vector3(0.03f, 0.025f, 0.34f), aluminium, false);
        pivot.GetChild(pivot.childCount - 1).localPosition += new Vector3(-0.09f, 0f, 0f);
    }

    private static void DisableShadows(GameObject target)
    {
        Renderer renderer = target != null ? target.GetComponent<Renderer>() : null;
        if (renderer == null) return;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
    }

    private static void CreateSouthWallWithBackRoomDoor(
        Transform parent,
        Vector3 center,
        float width,
        float depth,
        float height,
        Material wall)
    {
        const float doorWidth = 2.8f;
        const float doorHeight = 3.6f;
        float wallZ = center.z - depth * 0.5f;
        float minX = center.x - width * 0.5f;
        float maxX = center.x + width * 0.5f;
        float doorMinX = center.x - doorWidth * 0.5f;
        float doorMaxX = center.x + doorWidth * 0.5f;
        float leftLength = doorMinX - minX;
        float rightLength = maxX - doorMaxX;

        if (leftLength > 0.1f)
        {
            CreateBox(
                "South Wall West of Locker Room",
                parent,
                new Vector3(minX + leftLength * 0.5f, center.y + height * 0.5f, wallZ),
                new Vector3(leftLength, height, 0.32f), wall, true);
        }
        if (rightLength > 0.1f)
        {
            CreateBox(
                "South Wall East of Locker Room",
                parent,
                new Vector3(doorMaxX + rightLength * 0.5f, center.y + height * 0.5f, wallZ),
                new Vector3(rightLength, height, 0.32f), wall, true);
        }
        CreateBox(
            "South Wall Above Locker Room Door",
            parent,
            new Vector3(center.x, center.y + doorHeight + (height - doorHeight) * 0.5f, wallZ),
            new Vector3(doorWidth, height - doorHeight, 0.32f), wall, true);
    }

    private static float GetReceptionDoorZ(Vector3 center, float depth, float doorWidth)
    {
        float minZ = center.z - depth * 0.5f;
        float maxZ = center.z + depth * 0.5f;
        float doorZ = maxZ - 5.4f;
        GameObject desk = GameObject.Find("Reception desk");
        if (desk != null)
        {
            Renderer[] renderers = desk.GetComponentsInChildren<Renderer>(true);
            bool hasBounds = false;
            Bounds deskBounds = default;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null)
                {
                    continue;
                }

                if (!hasBounds)
                {
                    deskBounds = renderers[i].bounds;
                    hasBounds = true;
                }
                else
                {
                    deskBounds.Encapsulate(renderers[i].bounds);
                }
            }

            if (hasBounds)
            {
                doorZ = deskBounds.center.z;
            }
        }

        return Mathf.Clamp(
            doorZ,
            minZ + doorWidth * 0.5f + 1f,
            maxZ - doorWidth * 0.5f - 1f);
    }

    private static void CreateExteriorView(
        Transform parent, Vector3 center, float width, float depth, float openingBottom, float openingTop)
    {
        float exteriorZ = center.z + depth * 0.5f + 8f;
        // GymTimeOfDay drives the disc colours and emission every frame.
        Material sunMaterial = GymMaterialLibrary.Lit("Visible sun glow", Color.white, 0f, 0.08f);
        Material moonMaterial = GymMaterialLibrary.Lit("Visible moon glow", Color.white, 0f, 0.12f);

        Vector3 moonStart = new Vector3(
            center.x - Mathf.Min(width * 0.24f, 8f),
            center.y + openingBottom + 2.6f,
            exteriorZ - 0.45f);
        Vector3 sunStart = new Vector3(
            center.x + Mathf.Min(width * 0.24f, 8f),
            center.y + openingBottom + 2.9f,
            exteriorZ - 0.6f);
        CreateCelestialSphere(parent, "Exterior visible sun", sunStart, 7.4f, sunMaterial);
        CreateCelestialSphere(parent, "Exterior visible moon", moonStart, 7.8f, moonMaterial);
        CreateCelestialGlowLight(
            parent, "Exterior sun glow", sunStart, Color.white, 11f, 46f);
        CreateCelestialGlowLight(
            parent, "Exterior moon glow", moonStart, Color.white, 6.5f, 42f);

        for (int i = -2; i <= 2; i++)
        {
            GameObject beamObject = new GameObject("Window sunlight");
            beamObject.transform.SetParent(parent, false);
            beamObject.transform.position = center + new Vector3(i * 4.2f, 6.5f, depth * 0.5f + 0.55f);
            Vector3 target = center + new Vector3(i * 3.2f - 2.2f, 0.2f, depth * 0.12f);
            beamObject.transform.rotation = Quaternion.LookRotation(target - beamObject.transform.position, Vector3.up);
            Light beam = beamObject.AddComponent<Light>();
            beam.type = LightType.Spot;
            beam.intensity = 1450f;
            beam.range = 18f;
            beam.spotAngle = 38f;
            beam.innerSpotAngle = 25f;
            // The directional sun supplies the window shadows. Extra realtime
            // spot shadows overflow URP's atlas and add avoidable Play Mode lag.
            beam.shadows = LightShadows.None;
        }
    }

    private static GameObject CreateCelestialSphere(
        Transform parent,
        string name,
        Vector3 position,
        float diameter,
        Material material)
    {
        GameObject celestialBody = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        celestialBody.name = name;
        celestialBody.transform.SetParent(parent, true);
        celestialBody.transform.position = position;
        celestialBody.transform.localScale = Vector3.one * diameter;
        Renderer renderer = celestialBody.GetComponent<Renderer>();
        if (renderer != null)
        {
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
        Object.Destroy(celestialBody.GetComponent<Collider>());
        return celestialBody;
    }

    private static void CreateWallBand(
        Transform parent,
        Vector3 center,
        float width,
        float depth,
        float y,
        float thickness,
        Material material,
        float visitorDoorZ,
        float visitorDoorWidth)
    {
        CreateBox("North wall stripe", parent, center + new Vector3(0f, y, depth * 0.5f - 0.19f), new Vector3(width - 0.5f, thickness, 0.05f), material, false);
        CreateInterruptedSouthWallStripe(
            parent, center, width, depth, y, thickness, material,
            center.x, 2.8f);
        CreateInterruptedEastWallStripe(
            parent, center, width, depth, y, thickness, material,
            visitorDoorZ, visitorDoorWidth);
        CreateBox("West wall stripe", parent, center + new Vector3(-width * 0.5f + 0.19f, y, 0f), new Vector3(0.05f, thickness, depth - 0.5f), material, false);
    }

    private static void CreateInterruptedEastWallStripe(
        Transform parent,
        Vector3 center,
        float width,
        float depth,
        float y,
        float thickness,
        Material material,
        float visitorDoorZ,
        float visitorDoorWidth)
    {
        float stripeMinZ = center.z - depth * 0.5f + 0.25f;
        float stripeMaxZ = center.z + depth * 0.5f - 0.25f;
        // Leave a small visual margin around the black inner panel and its
        // red jambs. No red line should draw through the doorway opening.
        float openingHalfWidth = visitorDoorWidth * 0.5f + 0.25f;
        float southEnd = visitorDoorZ - openingHalfWidth;
        float northStart = visitorDoorZ + openingHalfWidth;
        float stripeX = center.x + width * 0.5f - 0.19f;

        float southLength = southEnd - stripeMinZ;
        if (southLength > 0.05f)
        {
            CreateBox(
                "East wall stripe South of visitor door",
                parent,
                new Vector3(stripeX, center.y + y, stripeMinZ + southLength * 0.5f),
                new Vector3(0.05f, thickness, southLength),
                material,
                false);
        }

        float northLength = stripeMaxZ - northStart;
        if (northLength > 0.05f)
        {
            CreateBox(
                "East wall stripe North of visitor door",
                parent,
                new Vector3(stripeX, center.y + y, northStart + northLength * 0.5f),
                new Vector3(0.05f, thickness, northLength),
                material,
                false);
        }
    }

    private static void CreateInterruptedSouthWallStripe(
        Transform parent,
        Vector3 center,
        float width,
        float depth,
        float y,
        float thickness,
        Material material,
        float lockerDoorX,
        float lockerDoorWidth)
    {
        float stripeMinX = center.x - width * 0.5f + 0.25f;
        float stripeMaxX = center.x + width * 0.5f - 0.25f;
        // Keep the accent line clear of the locker-room door frame, matching
        // the intentional interruption at the gym entry.
        float openingHalfWidth = lockerDoorWidth * 0.5f + 0.25f;
        float westEnd = lockerDoorX - openingHalfWidth;
        float eastStart = lockerDoorX + openingHalfWidth;
        float stripeZ = center.z - depth * 0.5f + 0.19f;

        float westLength = westEnd - stripeMinX;
        if (westLength > 0.05f)
        {
            CreateBox(
                "South wall stripe West of locker room door",
                parent,
                new Vector3(stripeMinX + westLength * 0.5f, center.y + y, stripeZ),
                new Vector3(westLength, thickness, 0.05f),
                material,
                false);
        }

        float eastLength = stripeMaxX - eastStart;
        if (eastLength > 0.05f)
        {
            CreateBox(
                "South wall stripe East of locker room door",
                parent,
                new Vector3(eastStart + eastLength * 0.5f, center.y + y, stripeZ),
                new Vector3(eastLength, thickness, 0.05f),
                material,
                false);
        }
    }

    private static void CreateMirrors(
        Transform parent, Vector3 center, float width, float depth,
        Material mirror, Material frame, Camera playerCamera)
    {
        // The short west wall is the camera-facing wall beside the Smith
        // machines. Keep the north windows and the south poster wall clear,
        // and use four panels rotated onto the wall instead of filling the long
        // wall with a row of mirrors. Leave a margin at both ends and account
        // for every inter-panel gap so the panels never overlap.
        const int mirrorCount = 4;
        float panelGap = 0.18f;
        float usableDepth = Mathf.Max(
            4f, depth - 4f - panelGap * (mirrorCount - 1));
        float panelWidth = Mathf.Min(5.1f, usableDepth / mirrorCount);
        Renderer[] mirrorRenderers = new Renderer[mirrorCount];
        for (int i = 0; i < mirrorCount; i++)
        {
            float zOffset = (i - (mirrorCount - 1) * 0.5f) * (panelWidth + panelGap);
            Vector3 panelCenter = center + new Vector3(-width * 0.5f + 0.2f, 3.05f, zOffset);
            GameObject panel = CreateBox("Mirror panel", parent, panelCenter, new Vector3(panelWidth, 4.6f, 0.055f), mirror, true);
            panel.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            mirrorRenderers[i] = panel.GetComponent<Renderer>();
            GameObject topFrame = CreateBox("Mirror top frame", parent, panelCenter + Vector3.up * 2.36f, new Vector3(panelWidth + 0.12f, 0.09f, 0.09f), frame, false);
            topFrame.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            GameObject bottomFrame = CreateBox("Mirror bottom frame", parent, panelCenter - Vector3.up * 2.36f, new Vector3(panelWidth + 0.12f, 0.09f, 0.09f), frame, false);
            bottomFrame.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
        }

        Vector3 mirrorPlanePoint = center + new Vector3(-width * 0.5f + 0.23f, 3.05f, 0f);
        PlanarGymMirror.Create(parent, playerCamera, mirrorRenderers, mirrorPlanePoint, Vector3.right);
        Debug.Log(
            $"GYMCHAOS_MIRRORS_OK count={mirrorCount} wall=West normal=+X " +
            $"panelWidth={panelWidth:F2} panelGap={panelGap:F2}", parent);

        ReflectionProbe probe = new GameObject("Gym Reflection Probe").AddComponent<ReflectionProbe>();
        probe.transform.SetParent(parent, false);
        probe.transform.position = center + Vector3.up * 3.4f;
        probe.mode = ReflectionProbeMode.Realtime;
        probe.refreshMode = ReflectionProbeRefreshMode.OnAwake;
        probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
        probe.boxProjection = true;
        probe.size = new Vector3(width - 1f, 7f, depth - 1f);
        probe.intensity = 1.15f;
        probe.resolution = 128;
    }

    private static void CreateLighting(Transform parent, Vector3 center, float width, float depth, float height, Material lightMaterial)
    {
        int xCount = Mathf.Max(3, Mathf.RoundToInt(width / 10f));
        int zCount = Mathf.Max(3, Mathf.RoundToInt(depth / 10f));
        for (int x = 0; x < xCount; x++)
        {
            for (int z = 0; z < zCount; z++)
            {
                float px = Mathf.Lerp(-width * 0.42f, width * 0.42f, xCount == 1 ? 0.5f : (float)x / (xCount - 1));
                float pz = Mathf.Lerp(-depth * 0.4f, depth * 0.4f, zCount == 1 ? 0.5f : (float)z / (zCount - 1));
                // The hex LED grid is the visible fixture; the lights hang in it.
                Vector3 position = center + new Vector3(px, GymIndustrialCeiling.LightHeight(height), pz);

                GameObject lightObject = new GameObject("LED area light");
                lightObject.transform.SetParent(parent, false);
                lightObject.transform.position = position - Vector3.up * 0.08f;
                lightObject.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                Light light = lightObject.AddComponent<Light>();
                light.type = LightType.Spot;
                light.color = new Color(0.96f, 0.97f, 1f);
                light.intensity = 620f;
                light.range = 13f;
                light.spotAngle = 120f;
                light.innerSpotAngle = 45f;
                light.shadows = LightShadows.None;
            }
        }
    }

    private static void CreateRoomDetails(
        Transform parent, Vector3 center, float width, float depth, float height,
        Material accent, Material trim, Material wall)
    {
        // Keep reception in the far north-east corner. The old south-west
        // placement put the desk directly in the player's starting sightline
        // and left the locker wall visually disconnected from reception.
        // Leave a generous aisle to the east wall so the desk, receptionist,
        // and roaming characters never spawn inside the wall or lockers.
        Vector3 deskPosition = center + new Vector3(width * 0.5f - 4.6f, 0.65f, depth * 0.5f - 1.8f);
        CreateReceptionDesk(parent, deskPosition, center, trim);

        // The main-gym bank uses the same current double-door, vented cabinet
        // design as the locker room instead of the older single-box variant.
        GymBackRoomBuilder.CreateModernLockerBank(
            parent,
            center.z,
            center.y,
            center.x + width * 0.5f - 0.46f,
            1,
            5,
            1.65f,
            trim,
            accent);

        // Yoga mats, the foam roller, and the other recovery props are supplied
        // by GymLooseItemSpawner from BodyBuilders/items. Do not create a
        // second handmade recovery set here.
        RemoveTemporaryReceptionProps(parent, deskPosition);
        CreateMeccaPosterWall(parent, center, width, depth, height, trim, wall);
    }

    private static void CreateReceptionDesk(Transform parent, Vector3 position, Vector3 roomCenter, Material trim)
    {
        GameObject desk = new GameObject("Reception desk");
        desk.transform.SetParent(parent, true);
        desk.transform.position = position;
        desk.AddComponent<BoxCollider>().size = new Vector3(5.2f, 1.3f, 1.1f);

        Material slate = GymMaterialLibrary.Lit("Reception slate laminate", new Color(0.145f, 0.165f, 0.176f), 0.04f, 0.33f);
        Material worktop = GymMaterialLibrary.Lit("Reception graphite solid surface", new Color(0.058f, 0.065f, 0.071f), 0.02f, 0.28f);
        Vector2[] outline =
        {
            new Vector2(-2.60f, 0.55f), new Vector2(-2.60f, -0.05f),
            new Vector2(-2.47f, -0.28f), new Vector2(-2.19f, -0.44f),
            new Vector2(-1.77f, -0.53f), new Vector2(-1.33f, -0.55f),
            new Vector2(1.56f, -0.55f), new Vector2(2.01f, -0.51f),
            new Vector2(2.40f, -0.35f), new Vector2(2.60f, -0.11f), new Vector2(2.60f, 0.55f)
        };
        CreateReceptionSlab(desk.transform, "Recessed plinth", outline, 0.95f, 0.83f, 0.43f, -0.65f, -0.51f, trim);
        CreateReceptionSlab(desk.transform, "Radiused front", outline, 0.983f, 0.96f, -0.025f, -0.54f, 0.57f, slate);
        CreateReceptionSlab(desk.transform, "Countertop edge", outline, 0.995f, 0.985f, 0.55f, 0.53f, 0.57f, trim);
        CreateReceptionSlab(desk.transform, "Reception worktop", outline, 1f, 1f, 0.55f, 0.57f, 0.65f, worktop);

        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 support = position + new Vector3(side * 1.97f, -0.05f, 0.21f);
            CreateBox("Staff cabinet", desk.transform, support, new Vector3(0.72f, 1.02f, 0.46f), slate, false);
            CreateBox("Staff cabinet pull", desk.transform, support + new Vector3(0f, 0.29f, 0.241f),
                new Vector3(0.18f, 0.028f, 0.025f), trim, false);
        }
        RuntimeGlbSceneLoader.Request("BodyBuilders/items/fitness_king_crest.glb", desk.transform,
            position + new Vector3(0.23f, 0.035f, -0.541f), Quaternion.Euler(0f, 180f, 0f),
            Vector3.one, "Fitness King crest", onLoaded: ApplyCrestInk);

        Vector3 behind = Vector3.ProjectOnPlane(position - roomCenter, Vector3.up).normalized;
        Vector3 monitorPosition = position + new Vector3(0.56f, 0.65f, 0.11f);
        // Keep the equipment out of desk bounds used by the radio and navigation.
        GymCheckoutMonitor.Place(parent, "Reception checkout monitor", monitorPosition, position + behind * 1.13f);
    }

    private static void ApplyCrestInk(GameObject crest)
    {
        if (crest == null || GymMaterialLibrary.UnlitShader == null) return;
        foreach (MeshRenderer renderer in crest.GetComponentsInChildren<MeshRenderer>())
        {
            Material source = renderer.sharedMaterial;
            if (source == null) continue;
            // Keep the painted mark readable under the reception window's direct light.
            renderer.sharedMaterial = new Material(GymMaterialLibrary.UnlitShader)
            {
                name = source.name,
                color = source.color
            };
        }
    }

    private static void CreateReceptionSlab(Transform parent, string name, Vector2[] outline,
        float widthScale, float depthScale, float back, float bottom, float top, Material material)
    {
        int count = outline.Length;
        var vertices = new List<Vector3>(count * 6);
        var triangles = new List<int>(count * 12);
        for (int i = 0; i < count; i++)
        {
            Vector2 p = outline[i];
            float z = p.y > 0f ? back : p.y * depthScale;
            vertices.Add(new Vector3(p.x * widthScale, top, z));
            vertices.Add(new Vector3(p.x * widthScale, bottom, z));
        }
        for (int i = 1; i < count - 1; i++)
        {
            triangles.Add(0);
            triangles.Add((i + 1) * 2);
            triangles.Add(i * 2);
            triangles.Add(1);
            triangles.Add(i * 2 + 1);
            triangles.Add((i + 1) * 2 + 1);
        }
        for (int i = 0; i < count; i++)
        {
            int a = i * 2;
            int b = (i + 1) % count * 2;
            int side = vertices.Count;
            vertices.Add(vertices[a + 1]);
            vertices.Add(vertices[a]);
            vertices.Add(vertices[b]);
            vertices.Add(vertices[b + 1]);
            triangles.Add(side);
            triangles.Add(side + 1);
            triangles.Add(side + 2);
            triangles.Add(side);
            triangles.Add(side + 2);
            triangles.Add(side + 3);
        }

        Mesh mesh = new Mesh { name = name };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        GameObject part = new GameObject(name);
        part.transform.SetParent(parent, false);
        part.AddComponent<MeshFilter>().sharedMesh = mesh;
        part.AddComponent<MeshRenderer>().sharedMaterial = material;
    }

    private static void RemoveTemporaryReceptionProps(
        Transform parent,
        Vector3 deskPosition)
    {
        Transform[] children = parent.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < children.Length; i++)
        {
            Transform candidate = children[i];
            if (candidate == null || candidate == parent)
            {
                continue;
            }

            string name = candidate.name.ToLowerInvariant();
            bool temporaryRock = name.Contains("rock") ||
                name.Contains("stone") || name.Contains("breaking") ||
                name.Contains("chopping");
            if (!temporaryRock)
            {
                continue;
            }

            Vector3 delta = candidate.position - deskPosition;
            delta.y = 0f;
            if (delta.sqrMagnitude <= 16f)
            {
                Object.Destroy(candidate.gameObject);
            }
        }
    }
    private static void CreateMeccaPosterWall(
        Transform parent, Vector3 center, float width, float depth, float height,
        Material trim, Material wall)
    {
        const float lockerDoorWidth = 2.8f;
        const float wallInset = 0.25f;
        const float posterGap = 0.16f;
        const int postersPerSide = 5;

        float southWallZ = center.z - depth * 0.5f;
        float doorMinX = center.x - lockerDoorWidth * 0.5f;
        float doorMaxX = center.x + lockerDoorWidth * 0.5f;
        float wallMinX = center.x - width * 0.5f + wallInset;
        float wallMaxX = center.x + width * 0.5f - wallInset;
        float westMinX = wallMinX;
        float westMaxX = doorMinX - wallInset;
        float eastMinX = doorMaxX + wallInset;
        float eastMaxX = wallMaxX;

        Material yellow = GymMaterialLibrary.Lit(
            "Mecca mustard yellow wall", new Color(0.82f, 0.61f, 0.035f), 0.02f, 0.3f);
        Material cream = GymMaterialLibrary.Lit(
            "Mecca warm white header", new Color(0.9f, 0.88f, 0.77f), 0f, 0.24f);

        float lowerHeight = Mathf.Min(5.45f, Mathf.Max(4.2f, height - 2.1f));
        float lowerCenterY = center.y + lowerHeight * 0.5f;
        CreateBox(
            "Mecca yellow wall west", parent,
            new Vector3((westMinX + westMaxX) * 0.5f, lowerCenterY, southWallZ + 0.18f),
            new Vector3(Mathf.Max(0.2f, westMaxX - westMinX), lowerHeight, 0.08f),
            yellow, false);
        CreateBox(
            "Mecca yellow wall east", parent,
            new Vector3((eastMinX + eastMaxX) * 0.5f, lowerCenterY, southWallZ + 0.18f),
            new Vector3(Mathf.Max(0.2f, eastMaxX - eastMinX), lowerHeight, 0.08f),
            yellow, false);

        float posterBottom = center.y + 0.92f;
        float posterTop = center.y + lowerHeight - 0.42f;
        // The header starts where the yellow walls end: overlapping them in
        // the same depth plane made the paint flicker.
        float headerBottom = center.y + lowerHeight;
        float headerTop = center.y + height - 0.35f;
        float headerHeight = Mathf.Clamp(headerTop - headerBottom, 0.9f, 2.1f);
        float headerY = headerBottom + headerHeight * 0.5f;
        CreateBox(
            "Mecca white header", parent,
            new Vector3(center.x, headerY, southWallZ + 0.18f),
            new Vector3(width - 0.5f, headerHeight, 0.08f),
            cream, false);
        TextMesh title = CreateWorldText(
            "FITNESS KING", parent,
            new Vector3(center.x, headerY, southWallZ + 0.245f),
            1f,
            new Color(0.012f, 0.012f, 0.012f),
            Quaternion.Euler(0f, 180f, 0f));
        // As large as the header allows, a small margin inside its edges.
        FitLettering(title, width - 0.5f - 0.3f, headerHeight - 0.2f);

        float posterHeight = Mathf.Min(3.75f, posterTop - posterBottom);
        float posterCenterY = (posterBottom + posterTop) * 0.5f;
        float posterZ = southWallZ + 0.22f;

        float westSideWidth = westMaxX - westMinX;
        float eastSideWidth = eastMaxX - eastMinX;
        float westPosterWidth = (westSideWidth - posterGap * (postersPerSide - 1) - 0.34f) / postersPerSide;
        float eastPosterWidth = (eastSideWidth - posterGap * (postersPerSide - 1) - 0.34f) / postersPerSide;
        float westPadding = 0.17f;
        float eastPadding = 0.17f;

        for (int i = 0; i < postersPerSide; i++)
        {
            float westX = westMinX + westPadding + westPosterWidth * 0.5f +
                i * (westPosterWidth + posterGap);
            float eastX = eastMinX + eastPadding + eastPosterWidth * 0.5f +
                i * (eastPosterWidth + posterGap);
            CreatePersonalityPoster(
                parent, MeccaPosters[i],
                new Vector3(westX, posterCenterY, posterZ),
                Mathf.Max(0.5f, westPosterWidth), posterHeight, i, trim);
            CreatePersonalityPoster(
                parent, MeccaPosters[i + postersPerSide],
                new Vector3(eastX, posterCenterY, posterZ),
                Mathf.Max(0.5f, eastPosterWidth), posterHeight, i + postersPerSide, trim);
        }

        Debug.Log(
            "GYMCHAOS_MECCA_POSTERS_OK posters=10 west=5 east=5 " +
            "lockerDoorGap=2.8 yellowLower=1 whiteHeader=1 " +
            "textures=10 labels=0 title=FITNESS_KING");
    }

    private static void CreatePersonalityPoster(
        Transform parent, PosterDefinition definition, Vector3 position,
        float width, float height, int index, Material trim)
    {
        Material poster = CreatePosterMaterial(definition.ResourcePath, index);
        CreateBox(
            "Mecca personality poster print", parent, position,
            new Vector3(width, height, 0.055f), poster, false);
        CreateBox(
            "Mecca personality poster frame", parent,
            position + Vector3.forward * 0.035f,
            new Vector3(width + 0.14f, height + 0.14f, 0.035f), trim, false);
        CreateBox(
            "Mecca personality poster face", parent,
            position + Vector3.forward * 0.075f,
            new Vector3(width, height, 0.025f), poster, false);
    }

    private static Material CreatePosterMaterial(string resourcePath, int index)
    {
        Material material = GymMaterialLibrary.NewLit(
            $"Golden era poster {index + 1}", Color.white, 0f, 0.3f);
        if (string.IsNullOrWhiteSpace(resourcePath))
        {
            Debug.LogError($"Poster texture path is missing for poster {index + 1}.");
            material.color = new Color(0.64f, 0.47f, 0.25f);
            return material;
        }

        Texture2D texture = Resources.Load<Texture2D>(resourcePath);
        if (texture == null)
        {
            Debug.LogWarning($"Poster texture is missing at Resources/{resourcePath}.");
            material.color = new Color(0.32f, 0.2f, 0.08f);
            return material;
        }

        material.mainTexture = texture;
        material.SetTexture("_BaseMap", texture);
        material.SetTexture("_MainTex", texture);
        material.SetColor("_BaseColor", Color.white);
        material.SetColor("_Color", Color.white);
        return material;
    }

    /// <summary>Sizes a TextMesh so its capital glyph block fits the box (TextMesh maps one font pixel to characterSize / 10 m).</summary>
    private static void FitLettering(TextMesh label, float maxWidth, float maxHeight)
    {
        Font font = label.font != null ? label.font : PersonaMenuStyle.BuiltinFont;
        font.RequestCharactersInTexture(label.text, label.fontSize, label.fontStyle);
        float pixelsWide = 0f;
        float minY = float.MaxValue;
        float maxY = float.MinValue;
        foreach (char c in label.text)
        {
            if (!font.GetCharacterInfo(c, out CharacterInfo info, label.fontSize, label.fontStyle)) continue;
            pixelsWide += info.advance;
            if (c == ' ') continue;
            minY = Mathf.Min(minY, info.minY);
            maxY = Mathf.Max(maxY, info.maxY);
        }
        if (pixelsWide <= 0f || maxY <= minY) return;
        label.characterSize = Mathf.Min(maxWidth / (pixelsWide * 0.1f), maxHeight / ((maxY - minY) * 0.1f));
        // The glyph maths above ignores the mesh's own padding: rescale to the real rendered bounds.
        Bounds drawn = label.GetComponent<Renderer>().bounds;
        float shrink = Mathf.Min(maxWidth / Mathf.Max(0.01f, drawn.size.x), maxHeight / Mathf.Max(0.01f, drawn.size.y));
        if (shrink < 1f) label.characterSize *= shrink;
    }

    private static TextMesh CreateWorldText(
        string text, Transform parent, Vector3 position, float characterSize, Color color,
        Quaternion rotation)
    {
        GameObject labelObject = new GameObject("Gym wall lettering");
        labelObject.transform.SetParent(parent, true);
        labelObject.transform.SetPositionAndRotation(position, rotation);
        TextMesh label = labelObject.AddComponent<TextMesh>();
        label.text = text;
        label.characterSize = characterSize;
        label.fontSize = 72;
        label.fontStyle = FontStyle.Bold;
        label.anchor = TextAnchor.MiddleCenter;
        label.alignment = TextAlignment.Center;
        label.color = color;
        UseDepthTestedText(labelObject.GetComponent<MeshRenderer>(), color);
        return label;
    }

    internal static void UseDepthTestedText(MeshRenderer renderer, Color color)
    {
        if (renderer != null)
        {
            // TextMesh's built-in GUI material can use an always-pass depth
            // test, which makes the lettering leak through the opaque gym
            // walls. Rebind the font atlas to a normal transparent sprite
            // shader so opaque walls occlude it while transparent windows do
            // not add a second artificial barrier.
            Material sourceMaterial = renderer.sharedMaterial;
            Shader depthTestedShader = Shader.Find("Sprites/Default");
            if (sourceMaterial != null && depthTestedShader != null)
            {
                Material depthTestedMaterial = new Material(depthTestedShader)
                {
                    name = "Gym wall lettering depth-tested",
                    color = color,
                    renderQueue = (int)RenderQueue.Transparent
                };
                if (sourceMaterial.mainTexture != null)
                {
                    depthTestedMaterial.mainTexture = sourceMaterial.mainTexture;
                }
                if (depthTestedMaterial.HasProperty("_ZTest"))
                {
                    depthTestedMaterial.SetFloat(
                        "_ZTest", (float)CompareFunction.LessEqual);
                }
                renderer.sharedMaterial = depthTestedMaterial;
            }

            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
    }

    private static Light CreateCelestialGlowLight(
        Transform parent, string name, Vector3 position, Color color,
        float intensity, float range)
    {
        GameObject glowObject = new GameObject(name);
        glowObject.transform.SetParent(parent, true);
        glowObject.transform.position = position;
        Light glow = glowObject.AddComponent<Light>();
        glow.type = LightType.Point;
        glow.color = color;
        glow.intensity = intensity;
        glow.range = range;
        glow.shadows = LightShadows.None;
        return glow;
    }

    private static GameObject CreateBox(string name, Transform parent, Vector3 position, Vector3 scale, Material material, bool keepCollider)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        box.transform.SetParent(parent, true);
        box.transform.position = position;
        box.transform.localScale = scale;
        box.GetComponent<Renderer>().sharedMaterial = material;
        if (!keepCollider)
        {
            Object.Destroy(box.GetComponent<Collider>());
        }

        if (name == "Window glass" || name == "Mirror panel")
        {
            box.AddComponent<GlassShatterPanel>();
        }

        return box;
    }
}

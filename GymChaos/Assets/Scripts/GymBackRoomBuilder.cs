using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Builds the small physical space behind the main gym. It stays procedural so
/// it follows the same runtime scene path as the existing gym walls and floor.
/// </summary>
public static class GymBackRoomBuilder
{
    private const string RootName = "Gym Back Area (Runtime)";
    private const float BackWidth = 17.5f;
    private const float BackDepth = 13f;
    private const float BackHeight = 4.4f;
    private const float DoorWidth = 2.8f;
    /// <summary>The room sits this far behind the gym's south wall line so its own
    /// north wall clears the gym's; the floor runs that far north to meet it.</summary>
    private const float RoomRecess = 0.18f;
    private const string WoodenBenchAsset = "BodyBuilders/items/wooden_bench_lod.glb";
    // Built by Tools/build_toilet_v2.py: open bowl with water, hinged seat and lid.
    private const string ToiletAsset = "BodyBuilders/items/toilet_v2.glb";
    private const float ToiletScale = 1.45f;
    private const float BathroomSinkScale = 1.28f;
    private const float BathroomSinkPitch = 1.58f;
    private const float BathroomSinkBankOffset = -2.5f;
    private const int BathroomUrinalCount = 4;
    private const float ToiletHalfDepth = 0.415f;
    private const string SinkAsset = "BodyBuilders/items/sink_lod.glb";
    private const string ColorBagAsset = "BodyBuilders/items/color_bag_lod.glb";
    private const string BlackBagAsset = "BodyBuilders/items/black_bag_lod.glb";
    // The authored bench is imported at 2.7x and its runtime top is about
    // 0.51 m above the room floor.  Bags are settled onto that surface, not
    // onto an assumed standing-height marker.
    private const float BenchSeatSupportHeight = 0.52f;
    private const float BenchBagScale = 0.78f;
    private const float BenchOffsetX = -4.15f;
    private const float BenchOffsetZ = 2.65f;
    // Interaction reaches are measured from the edge of each trigger box.
    public const float PrepInteractionRange = 2.4f;
    public const float BenchPrepInteractionRange = 2.5f;
    private const float LockerInteractionRange = 1.0f;
    private const float MirrorInteractionRange = 1.0f;
    private const float ToiletInteractionRange = 2.5f;
    private const int LockerCount = 7;
    private const float LockerSpacing = 1.28f;
    private static Bounds roomBounds;
    private static bool roomBoundsReady;
    private static float roomFloorY;
    private static Vector3 roomCenter;
    private static Vector3 lockerVisitPoint;
    private static Quaternion lockerVisitRotation = Quaternion.identity;
    private const int LockerVisitSlotCount = 4;
    private static readonly bool[] lockerSlotReserved = new bool[LockerVisitSlotCount];
    private static readonly BodybuilderIdentity[] lockerSlotOwners = new BodybuilderIdentity[LockerVisitSlotCount];
    private static readonly System.Collections.Generic.List<GameObject>[] benchBags =
    {
        new System.Collections.Generic.List<GameObject>(2),
        new System.Collections.Generic.List<GameObject>(2)
    };
    private static readonly int[] visibleBagCounts = new int[2];
    private static readonly int[] visibleBagStartIndices = new int[2];
    private static readonly System.Collections.Generic.Dictionary<BodybuilderIdentity, int> bagOwnerBench =
        new System.Collections.Generic.Dictionary<BodybuilderIdentity, int>();
    private static readonly GameObject[] loadedBenches = new GameObject[2];
    private static readonly System.Collections.Generic.HashSet<BodybuilderIdentity> activeBagVisitors =
        new System.Collections.Generic.HashSet<BodybuilderIdentity>();
    private static int authoredLockerPropRequests;
    private static int authoredLockerPropsLoaded;

    public static bool HasAuthoredLockerProps =>
        authoredLockerPropRequests > 0 &&
        authoredLockerPropsLoaded >= authoredLockerPropRequests;
    public static int VisibleBenchBagCount
    {
        get
        {
            int visible = 0;
            for (int bench = 0; bench < benchBags.Length; bench++)
            {
                for (int i = 0; i < benchBags[bench].Count; i++)
                {
                    if (benchBags[bench][i] != null && benchBags[bench][i].activeSelf) visible++;
                }
            }
            return visible;
        }
    }
    public static int GetVisibleBagCountForBench(int benchIndex)
    {
        if (benchIndex < 0 || benchIndex >= benchBags.Length) return 0;
        int visible = 0;
        for (int i = 0; i < benchBags[benchIndex].Count; i++)
        {
            if (benchBags[benchIndex][i] != null && benchBags[benchIndex][i].activeSelf) visible++;
        }
        return visible;
    }
    public static bool HasActiveBagVisitor => activeBagVisitors.Count > 0;

    public static bool TryGetRoomBounds(out Bounds bounds)
    {
        if (!roomBoundsReady)
        {
            GameObject existingRoot = GameObject.Find(RootName);
            if (existingRoot != null)
            {
                RebuildBoundsFromExistingRoot(existingRoot);
            }
        }

        bounds = roomBounds;
        return roomBoundsReady;
    }

    public static bool IsInsideRoom(Vector3 position)
    {
        if (!roomBoundsReady)
        {
            GameObject existingRoot = GameObject.Find(RootName);
            if (existingRoot != null)
            {
                RebuildBoundsFromExistingRoot(existingRoot);
            }
            if (!roomBoundsReady)
            {
                return false;
            }
        }

        return position.x >= roomBounds.min.x && position.x <= roomBounds.max.x &&
            position.z >= roomBounds.min.z && position.z <= roomBounds.max.z &&
            position.y >= roomBounds.min.y - 1f && position.y <= roomBounds.max.y + 1f;
    }

    public static void Build(
        Transform parent, Vector3 mainCenter, float mainWidth, float mainDepth,
        float mainHeight, PlayerMovement player)
    {
        GameObject existingRoot = GameObject.Find(RootName);
        if (existingRoot != null)
        {
            RebuildBoundsFromExistingRoot(existingRoot);
            return;
        }

        float floorY = mainCenter.y;
        float mainSouth = mainCenter.z - mainDepth * 0.5f;
        roomCenter = new Vector3(mainCenter.x, floorY, mainSouth - BackDepth * 0.5f - RoomRecess);
        roomFloorY = floorY;
        roomBounds = new Bounds(
            roomCenter + Vector3.up * (BackHeight * 0.5f),
            new Vector3(BackWidth, BackHeight, BackDepth));
        roomBoundsReady = true;
        lockerVisitPoint = GetLockerSlotPosition(0);
        lockerVisitRotation = Quaternion.LookRotation(Vector3.left, Vector3.up);
        GameObject rootObject = new GameObject(RootName);
        rootObject.transform.SetParent(parent, true);

        Material floorMaterial = GymSurfaceMaterialFactory.CreateLockerFloor("Locker room rubber floor", GymPalette.LockerRubber, new Vector2(BackWidth, BackDepth + RoomRecess));
        Material wallMaterial = GymMaterialLibrary.Lit("Locker room wall", GymPalette.PaintedWall, 0f, 0.28f);
        Material trimMaterial = GymMaterialLibrary.Lit("Locker room trim", GymPalette.DarkMetal, 0.35f, 0.6f);
        Material accentMaterial = GymMaterialLibrary.NewLit("Locker room accent", new Color(0.82f, 0.13f, 0.08f), 0.05f, 0.42f);
        Material tileMaterial = GymSurfaceMaterialFactory.CreateBathroomTile("Bathroom tile", GymPalette.Tile);
        Material mirrorMaterial = GymMaterialLibrary.Lit("Locker room mirror", new Color(0.64f, 0.67f, 0.68f), 0.9f, 0.95f);
        Material metalMaterial = GymMaterialLibrary.Lit("Locker metal", GymPalette.LockerMetal, 0.72f, 0.48f);

        // The floor reaches the gym's south edge exactly: the two slabs share the
        // doorway line, so no strip of outside ground shows through the opening
        // and neither slab is laid over the other.
        CreateBox("Locker Room Floor", rootObject.transform,
            new Vector3(roomCenter.x, roomCenter.y - 0.12f, roomCenter.z + RoomRecess * 0.5f),
            new Vector3(BackWidth, 0.24f, BackDepth + RoomRecess), floorMaterial, true);
        CreateBox("Locker Room Ceiling", rootObject.transform,
            roomCenter + Vector3.up * BackHeight, new Vector3(BackWidth, 0.18f, BackDepth), trimMaterial, true);

        CreateCeilingLights(rootObject.transform, roomCenter);

        float northZ = roomCenter.z + BackDepth * 0.5f;
        float southZ = roomCenter.z - BackDepth * 0.5f;
        float minX = roomCenter.x - BackWidth * 0.5f;
        float maxX = roomCenter.x + BackWidth * 0.5f;
        float doorMinX = roomCenter.x - DoorWidth * 0.5f;
        float doorMaxX = roomCenter.x + DoorWidth * 0.5f;

        CreateBox("Locker Room West Wall", rootObject.transform,
            new Vector3(minX, floorY + BackHeight * 0.5f, roomCenter.z),
            new Vector3(0.24f, BackHeight, BackDepth), wallMaterial, true);
        CreateBox("Locker Room East Wall", rootObject.transform,
            new Vector3(maxX, floorY + BackHeight * 0.5f, roomCenter.z),
            new Vector3(0.24f, BackHeight, BackDepth), wallMaterial, true);
        CreateBox("Locker Room South Wall", rootObject.transform,
            new Vector3(roomCenter.x, floorY + BackHeight * 0.5f, southZ),
            new Vector3(BackWidth, BackHeight, 0.24f), wallMaterial, true);
        CreateBox("Locker Room North Wall Left", rootObject.transform,
            new Vector3((minX + doorMinX) * 0.5f, floorY + BackHeight * 0.5f, northZ),
            new Vector3(doorMinX - minX, BackHeight, 0.24f), wallMaterial, true);
        CreateBox("Locker Room North Wall Right", rootObject.transform,
            new Vector3((doorMaxX + maxX) * 0.5f, floorY + BackHeight * 0.5f, northZ),
            new Vector3(maxX - doorMaxX, BackHeight, 0.24f), wallMaterial, true);
        CreateBox("Locker Room Door Header", rootObject.transform,
            new Vector3(roomCenter.x, floorY + 3.55f, northZ),
            new Vector3(DoorWidth, BackHeight - 3.55f, 0.24f), wallMaterial, true);

        CreateLockerBays(rootObject.transform, roomCenter, floorY, minX, maxX, metalMaterial, accentMaterial);
        CreateBenches(rootObject.transform, roomCenter, floorY, trimMaterial, accentMaterial);
        CreateBathroom(
            rootObject.transform, roomCenter, floorY, tileMaterial, metalMaterial,
            accentMaterial, mirrorMaterial, player);
        CreateMirror(rootObject.transform, roomCenter, floorY, mirrorMaterial, trimMaterial, player);

        CreateInteractable(rootObject.transform, "Locker Room Prep Point",
            new Vector3(roomCenter.x, floorY + 1.0f, northZ - 1.0f),
            new Vector3(DoorWidth - 0.3f, 2f, 1.8f),
            GymBackRoomInteractionType.Prep, "Get ready", PrepInteractionRange);
        // Each bench is its own prep spot with a wide reach, so the player
        // can get ready anywhere around either bench, not only the door one.
        for (int benchIndex = 0; benchIndex < 2; benchIndex++)
        {
            CreateInteractable(rootObject.transform,
                "Locker Bench Prep Point " + (benchIndex == 0 ? "Left" : "Right"),
                GetBenchCenter(roomCenter, floorY, benchIndex) + Vector3.up * 1.0f,
                new Vector3(3.4f, 2f, 1.8f),
                GymBackRoomInteractionType.Prep, "Get ready", BenchPrepInteractionRange);
        }
        // The locker prompt covers the floor strip in front of the whole bank.
        CreateInteractable(rootObject.transform, "Changing Locker",
            new Vector3(minX + 1.45f, floorY + 1.1f, roomCenter.z),
            new Vector3(1.0f, 2.1f, LockerCount * LockerSpacing + 0.2f),
            GymBackRoomInteractionType.Locker, "Open locker", LockerInteractionRange);
        // The big changing-room mirror opens the same outfit menu.
        CreateInteractable(rootObject.transform, "Locker Mirror Outfit Point",
            new Vector3(roomCenter.x, floorY + 1.0f, southZ + 1.0f),
            new Vector3(3.6f, 2f, 1.2f),
            GymBackRoomInteractionType.Locker, "Change outfit", MirrorInteractionRange);

        Debug.Log(
            $"GYMCHAOS_BACK_ROOM_OK center={roomCenter} size={BackWidth:F1}x{BackDepth:F1} " +
            $"doorWidth={DoorWidth:F1} bathroom=1 lockerBanks=1 lockers=7 lockerDoors=14 lockerSlots=4 bags=4 " +
            $"benches=2 bathroomMirrors=3 mirror=1",
            rootObject);
    }

    private static void RebuildBoundsFromExistingRoot(GameObject rootObject)
    {
        Renderer[] renderers = rootObject.GetComponentsInChildren<Renderer>(true);
        bool hasBounds = false;
        Bounds bounds = default;
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null)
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

        if (hasBounds)
        {
            roomBounds = bounds;
            Renderer floorRenderer = null;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null && renderers[i].name == "Locker Room Floor")
                {
                    floorRenderer = renderers[i];
                    break;
                }
            }

            roomFloorY = floorRenderer != null
                ? floorRenderer.bounds.max.y
                : bounds.min.y + 0.24f;
            roomCenter = new Vector3(
                floorRenderer != null ? floorRenderer.bounds.center.x : bounds.center.x,
                roomFloorY,
                floorRenderer != null ? floorRenderer.bounds.center.z : bounds.center.z);
            roomBoundsReady = true;
        }
    }

    public static bool TryGetLockerPreviewPose(
        out Vector3 playerPosition, out Quaternion playerRotation)
    {
        playerPosition = default;
        playerRotation = Quaternion.identity;
        if (!roomBoundsReady)
        {
            GameObject existingRoot = GameObject.Find(RootName);
            if (existingRoot != null)
            {
                RebuildBoundsFromExistingRoot(existingRoot);
            }
            if (!roomBoundsReady)
            {
                return false;
            }
        }

        float mirrorZ = roomCenter.z - BackDepth * 0.5f + 0.18f;
        playerPosition = new Vector3(roomCenter.x, roomFloorY + 1.05f, mirrorZ + 2.25f);
        playerRotation = Quaternion.LookRotation(Vector3.back, Vector3.up);
        return true;
    }

    public static bool TryGetLockerVisitPose(
        out Vector3 visitorPosition, out Quaternion visitorRotation)
    {
        visitorPosition = lockerVisitPoint;
        visitorRotation = lockerVisitRotation;
        if (!roomBoundsReady)
        {
            GameObject existingRoot = GameObject.Find(RootName);
            if (existingRoot != null)
            {
                RebuildBoundsFromExistingRoot(existingRoot);
            }
        }

        if (!roomBoundsReady)
        {
            visitorPosition = default;
            visitorRotation = Quaternion.identity;
            return false;
        }

        if (visitorPosition == Vector3.zero)
        {
            visitorPosition = new Vector3(
                roomCenter.x - 5.65f,
                roomFloorY,
                roomCenter.z + 0.90f);
            visitorRotation = Quaternion.LookRotation(Vector3.left, Vector3.up);
        }
        return true;
    }

    public static bool TryGetLockerVisitPose(
        BodybuilderIdentity identity,
        out Vector3 visitorPosition,
        out Quaternion visitorRotation)
    {
        visitorPosition = default;
        visitorRotation = Quaternion.identity;
        Vector3 ignoredPosition;
        Quaternion ignoredRotation;
        if (!TryGetLockerVisitPose(out ignoredPosition, out ignoredRotation))
        {
            return false;
        }
        if (!TryReserveLockerSlot(identity, out int slot))
        {
            return false;
        }

        visitorPosition = GetLockerSlotPosition(slot);
        visitorRotation = Quaternion.LookRotation(Vector3.left, Vector3.up);
        return true;
    }

    // Clear gap between the two bathroom divider segments.
    public static float BathroomPassageWidthForVerification
    {
        get
        {
            GameObject root = GameObject.Find(RootName);
            if (root == null ||
                !TryGetNamedBounds(root.transform, "Bathroom divider south", out Bounds south) ||
                !TryGetNamedBounds(root.transform, "Bathroom divider north", out Bounds north))
            {
                return 0f;
            }
            return north.min.z - south.max.z;
        }
    }

    public static bool HasRequiredLockerLayoutForVerification(out string details)
    {
        GameObject root = GameObject.Find(RootName);
        if (root == null)
        {
            details = "root=missing";
            return false;
        }
        Transform[] nodes = root.GetComponentsInChildren<Transform>(true);
        int lockers = 0;
        int lockerDoors = 0;
        int benches = 0;
        int bathroomMirrors = 0;
        int sinks = 0;
        int toilets = 0;
        int stallDoors = 0;
        int urinals = 0;
        int bagObjects = 0;
        for (int index = 0; index < nodes.Length; index++)
        {
            string name = nodes[index].name;
            if (name == "Locker cabinet") lockers++;
            if (name == "Inset locker door") lockerDoors++;
            if (name.StartsWith("Authored wooden locker bench ")) benches++;
            if (name.StartsWith("Bathroom mirror ") && !name.Contains("frame")) bathroomMirrors++;
            if (name.StartsWith("Authored sink ")) sinks++;
            if (name.StartsWith("Authored toilet", System.StringComparison.Ordinal)) toilets++;
            if (name.StartsWith("Stall door", System.StringComparison.Ordinal)) stallDoors++;
            if (name.StartsWith("Wall urinal ", System.StringComparison.Ordinal)) urinals++;
            if (name.EndsWith("color bag") || name.EndsWith("black bag")) bagObjects++;
        }
        TryGetRoomBounds(out Bounds bounds);
        bool dimensions = bounds.size.x >= 17.4f && bounds.size.z >= 12.9f;
        bool centerClear = root.transform.Find("Central Locker Bank Header") == null;
        for (int index = 0; index < nodes.Length && centerClear; index++)
        {
            Transform node = nodes[index];
            if (node.name == "Locker cabinet" &&
                Mathf.Abs(node.position.x - roomCenter.x) < 1.2f)
            {
                centerClear = false;
            }
        }
        bool partition = TryGetNamedBounds(
            root.transform, "Bathroom divider south", out Bounds partitionSouth) &&
            TryGetNamedBounds(
                root.transform, "Bathroom divider north", out Bounds partitionNorth) &&
            partitionSouth.size.y >= BackHeight - 0.1f &&
            partitionNorth.size.y >= BackHeight - 0.1f &&
            // Full-run divider except the one entry passage (at most 2.3 m).
            partitionSouth.size.z + partitionNorth.size.z >= BackDepth - 2.3f;
        bool fixturesWallFlush = AreBathroomFixturesWallFlush(root.transform);
        bool fixturesGrounded = AreNamedPropsGrounded(
            root.transform, "Authored sink ", "Authored toilet");
        PlanarGymMirror[] mirrors =
            root.GetComponentsInChildren<PlanarGymMirror>(true);
        bool mirrorView = mirrors.Length >= 2;
        for (int index = 0; index < mirrors.Length && mirrorView; index++)
        {
            mirrorView &= mirrors[index] != null &&
                mirrors[index].ReflectionIncludesPlayerLayer;
        }
        bool bagsGrounded = AreBagsGrounded(root.transform);
        bool passed = dimensions && lockers >= 7 && lockerDoors >= 14 &&
            benches == 2 &&
            bathroomMirrors >= 3 && sinks >= 3 && toilets == 3 && stallDoors == 3 && urinals == BathroomUrinalCount &&
            root.transform.Find("Locker Room Ceiling") != null &&
            centerClear && partition && fixturesWallFlush &&
            fixturesGrounded && mirrorView &&
            bagObjects >= 4 && bagsGrounded;
        details = $"size={bounds.size} lockers={lockers} doors={lockerDoors} " +
            $"benches={benches} " +
            $"bathroomMirrors={bathroomMirrors} sinks={sinks} toilets={toilets} stallDoors={stallDoors} urinals={urinals} " +
            $"centerClear={centerClear} partition={partition} " +
            $"fixturesWallFlush={fixturesWallFlush} " +
            $"fixturesGrounded={fixturesGrounded} mirrorView={mirrorView} " +
            $"bagObjects={bagObjects} bagsGrounded={bagsGrounded}";
        return passed;
    }

    private static bool AreBathroomFixturesWallFlush(Transform root)
    {
        float eastWallInsideX = roomCenter.x + BackWidth * 0.5f - 0.12f;
        Transform[] nodes = root.GetComponentsInChildren<Transform>(true);
        int sinks = 0;
        int mirrors = 0;
        bool soapShelf = false;
        for (int index = 0; index < nodes.Length; index++)
        {
            Transform node = nodes[index];
            if (node.name.StartsWith("Authored sink "))
            {
                sinks++;
                if (eastWallInsideX - node.position.x > 1.15f)
                {
                    return false;
                }
            }
            else if (node.name.StartsWith("Bathroom mirror ") &&
                !node.name.Contains("frame"))
            {
                mirrors++;
                if (Mathf.Abs(node.position.x - eastWallInsideX) > 0.18f)
                {
                    return false;
                }
            }
            else if (node.name == "Bathroom soap shelf")
            {
                soapShelf = Mathf.Abs(node.position.x - eastWallInsideX) <= 0.75f;
            }
        }
        return sinks >= 3 && mirrors >= 3 && soapShelf;
    }

    private static bool TryGetNamedBounds(
        Transform root, string name, out Bounds bounds)
    {
        Transform target = root != null ? root.Find(name) : null;
        Renderer[] renderers = target != null
            ? target.GetComponentsInChildren<Renderer>(true)
            : new Renderer[0];
        if (renderers.Length == 0)
        {
            bounds = default;
            return false;
        }

        bounds = renderers[0].bounds;
        for (int index = 1; index < renderers.Length; index++)
        {
            bounds.Encapsulate(renderers[index].bounds);
        }
        return true;
    }

    private static bool AreNamedPropsGrounded(
        Transform root, string sinkPrefix, string toiletPrefix)
    {
        Transform[] nodes = root.GetComponentsInChildren<Transform>(true);
        int fixtureCount = 0;
        for (int index = 0; index < nodes.Length; index++)
        {
            Transform node = nodes[index];
            if (node == null ||
                (!node.name.StartsWith(sinkPrefix) && !node.name.StartsWith(toiletPrefix)))
            {
                continue;
            }

            if (!TryGetNamedBounds(root, node.name, out Bounds bounds) ||
                Mathf.Abs(bounds.min.y - roomFloorY) > 0.06f)
            {
                return false;
            }
            fixtureCount++;
        }

        return fixtureCount >= 6;
    }

    private static bool AreBagsGrounded(Transform root)
    {
        Transform[] nodes = root.GetComponentsInChildren<Transform>(true);
        bool leftBenchReady = TryGetNamedBounds(
            root, "Authored wooden locker bench Left", out Bounds leftBench);
        bool rightBenchReady = TryGetNamedBounds(
            root, "Authored wooden locker bench Right", out Bounds rightBench);
        int bagCount = 0;
        for (int index = 0; index < nodes.Length; index++)
        {
            Transform node = nodes[index];
            if (node == null ||
                (!node.name.EndsWith("color bag") &&
                 !node.name.EndsWith("black bag")))
            {
                continue;
            }

            Renderer[] renderers = node.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                return false;
            }
            Bounds bounds = renderers[0].bounds;
            for (int rendererIndex = 1;
                rendererIndex < renderers.Length; rendererIndex++)
            {
                bounds.Encapsulate(renderers[rendererIndex].bounds);
            }
            bool dimensions = bounds.size.x >= 0.10f &&
                bounds.size.y >= 0.10f && bounds.size.z >= 0.10f &&
                bounds.size.x <= 1.60f && bounds.size.y <= 1.60f &&
                bounds.size.z <= 1.60f;
            Bounds bench = node.name.StartsWith("Left ")
                ? leftBench : rightBench;
            bool horizontalSupport = (node.name.StartsWith("Left ")
                    ? leftBenchReady : rightBenchReady) &&
                bounds.max.x >= bench.min.x - 0.25f &&
                bounds.min.x <= bench.max.x + 0.25f &&
                bounds.max.z >= bench.min.z - 0.25f &&
                bounds.min.z <= bench.max.z + 0.25f;
            GameObject benchObject = loadedBenches[node.name.StartsWith("Left ") ? 0 : 1];
            float seatSurface = benchObject != null
                ? GetSeatSurfaceY(benchObject, bounds, bench.max.y)
                : bench.max.y;
            bool verticalSupport = Mathf.Abs(bounds.min.y - (seatSurface + 0.005f)) <= 0.02f;
            if (!dimensions || !horizontalSupport || !verticalSupport)
            {
                return false;
            }
            bagCount++;
        }

        return bagCount >= 4;
    }

    public static int LockerSlotCapacity => LockerVisitSlotCount;

    public static int ReservedLockerSlotCount
    {
        get
        {
            int count = 0;
            for (int index = 0; index < lockerSlotReserved.Length; index++)
            {
                if (lockerSlotReserved[index])
                {
                    count++;
                }
            }
            return count;
        }
    }

    public static bool TryReserveLockerSlot(
        BodybuilderIdentity identity, out int slot)
    {
        for (int index = 0; index < lockerSlotReserved.Length; index++)
        {
            if (lockerSlotReserved[index] &&
                lockerSlotOwners[index] == identity)
            {
                slot = index;
                return true;
            }
        }
        for (int index = 0; index < lockerSlotReserved.Length; index++)
        {
            if (!lockerSlotReserved[index])
            {
                lockerSlotReserved[index] = true;
                lockerSlotOwners[index] = identity;
                slot = index;
                Debug.Log(
                    $"GYMCHAOS_LOCKER_SLOT_RESERVED identity={identity} " +
                    $"slot={slot} reserved={ReservedLockerSlotCount}");
                return true;
            }
        }
        slot = -1;
        return false;
    }

    public static bool HasLockerSlot(BodybuilderIdentity identity)
    {
        for (int index = 0; index < lockerSlotReserved.Length; index++)
        {
            if (lockerSlotReserved[index] && lockerSlotOwners[index] == identity)
            {
                return true;
            }
        }
        return false;
    }

    public static bool IsBagVisitor(BodybuilderIdentity identity) =>
        activeBagVisitors.Contains(identity);

    public static void ReleaseLockerSlot(BodybuilderIdentity identity)
    {
        for (int index = 0; index < lockerSlotReserved.Length; index++)
        {
            if (lockerSlotReserved[index] &&
                lockerSlotOwners[index] == identity)
            {
                lockerSlotReserved[index] = false;
                Debug.Log(
                    $"GYMCHAOS_LOCKER_SLOT_RELEASED identity={identity} " +
                    $"slot={index} reserved={ReservedLockerSlotCount}");
                return;
            }
        }
    }

    private static Vector3 GetLockerSlotPosition(int slot)
    {
        int safeSlot = Mathf.Clamp(slot, 0, LockerVisitSlotCount - 1);
        float xOffset = -6.35f;
        float zOffset = (safeSlot - 1.5f) * 1.55f;
        return new Vector3(roomCenter.x + xOffset, roomFloorY, roomCenter.z + zOffset);
    }

    public static bool TryGetLockerVisitRoute(
        Vector3 destination,
        out Vector3[] route,
        out Quaternion visitorRotation)
    {
        return TryGetLockerVisitRoute(destination, false, out route, out visitorRotation);
    }

    // The door is 2.8 m wide but both directions used its centre line, so a
    // member walking in and one walking out met head-on in the frame and
    // pushed against each other forever. Each direction keeps to its own
    // right-hand lane; two bodybuilders pass side by side.
    public const float LockerDoorLaneOffset = 0.68f;

    /// <summary>Points 1.25 m either side of the locker door on its centre line.</summary>
    public static bool TryGetLockerDoorPoints(out Vector3 gymSide, out Vector3 roomSide)
    {
        gymSide = roomSide = default;
        if (!TryGetRoomBounds(out _))
        {
            return false;
        }
        float northWallZ = roomCenter.z + BackDepth * 0.5f;
        gymSide = new Vector3(roomCenter.x, roomFloorY, northWallZ + 1.25f);
        roomSide = new Vector3(roomCenter.x, roomFloorY, northWallZ - 1.25f);
        return true;
    }

    /// <summary>
    /// Next point for a chase between the locker room and the gym: the near
    /// side of the door, then the far side. False when both ends are on the
    /// same side of the door.
    /// </summary>
    public static bool TryGetLockerChaseWaypoint(Vector3 from, Vector3 to, out Vector3 waypoint)
    {
        waypoint = to;
        if (!TryGetLockerDoorPoints(out Vector3 gymSide, out Vector3 roomSide))
        {
            return false;
        }
        bool fromInside = IsInsideRoom(from);
        if (fromInside == IsInsideRoom(to))
        {
            return false;
        }
        Vector3 near = fromInside ? roomSide : gymSide;
        Vector3 far = fromInside ? gymSide : roomSide;
        float doorZ = (gymSide.z + roomSide.z) * 0.5f;
        bool inDoorBand = Mathf.Abs(from.z - doorZ) < 1.3f &&
            Mathf.Abs(from.x - gymSide.x) < DoorWidth * 0.5f;
        bool nearReached = Vector3.ProjectOnPlane(near - from, Vector3.up).magnitude < 0.6f;
        waypoint = inDoorBand || nearReached ? far : near;
        waypoint.y = from.y;
        return true;
    }
    // Verifier baseline: the old shared centre line.
#if UNITY_EDITOR
    internal static bool LockerDoorLanesDisabledForVerification;
#else
    private const bool LockerDoorLanesDisabledForVerification = false;
#endif

    /// <summary>Locker door route; <paramref name="exiting"/> picks the outbound lane
    /// (the caller walks the returned points in reverse order).</summary>
    public static bool TryGetLockerVisitRoute(
        Vector3 destination,
        bool exiting,
        out Vector3[] route,
        out Quaternion visitorRotation)
    {
        route = null;
        visitorRotation = lockerVisitRotation;
        if (!roomBoundsReady)
        {
            GameObject existingRoot = GameObject.Find(RootName);
            if (existingRoot != null)
            {
                RebuildBoundsFromExistingRoot(existingRoot);
            }
        }

        if (!roomBoundsReady)
        {
            return false;
        }

        float northWallZ = roomCenter.z + BackDepth * 0.5f;
        float floorY = roomFloorY;
        // Walking in faces -z (right hand -x); walking out faces +z.
        float lane = LockerDoorLanesDisabledForVerification ? 0f : LockerDoorLaneOffset;
        float laneX = roomCenter.x + (exiting ? lane : -lane);
        Vector3 gymSideOfDoor = new Vector3(
            laneX, floorY, northWallZ + 1.25f);
        Vector3 roomSideOfDoor = new Vector3(
            laneX, floorY, northWallZ - 1.25f);
        destination.y = floorY;
        // A bench hand-off spot sits in the aisle between the benches: come
        // in along the aisle from its open end so the line from the door
        // never cuts across a bench (walking out uses the same points).
        if (IsBagHandoffSpot(destination, out Vector3 aisleEntry))
        {
            aisleEntry.y = floorY;
            route = new[] { gymSideOfDoor, roomSideOfDoor, aisleEntry, destination };
        }
        else if (destination.x <= GetLockerSlotPosition(0).x)
        {
            // Reach the locker bank through the gap between the benches.
            Vector3 aisleMouth = new Vector3(roomCenter.x + BenchOffsetX + BenchAisleEntryOffset, floorY, roomCenter.z);
            Vector3 lockerLane = new Vector3(destination.x, floorY, roomCenter.z);
            route = new[] { gymSideOfDoor, roomSideOfDoor, aisleMouth, lockerLane, destination };
        }
        else
        {
            route = new[]
            {
                gymSideOfDoor,
                roomSideOfDoor,
                destination
            };
        }
        visitorRotation = lockerVisitRotation;
        Debug.Log(
            $"GYMCHAOS_LOCKER_ROUTE_OK points={route.Length} " +
            $"gymSide={gymSideOfDoor} roomSide={roomSideOfDoor} target={destination}");
        return true;
    }

    // Members leave their gym bag on a locker-room bench (one per bench, so
    // at most two) and collect it before they go home. A bench is reserved
    // first; the bag only appears once its owner stands next to the bench
    // and only disappears when the owner is back there to pick it up.
    public const int MaxMemberBags = 2;
    public const float BagHandoffRadius = 1.6f;
    private const float BagHandoffStandOff = 1.25f;
    private const float BenchAisleEntryOffset = 2.1f;
    internal static bool ForceLockerVisitBagForVerification;
    private static readonly System.Collections.Generic.HashSet<BodybuilderIdentity> bagRolledVisitors =
        new System.Collections.Generic.HashSet<BodybuilderIdentity>();
    private static readonly System.Collections.Generic.HashSet<BodybuilderIdentity> bagPickupRequests =
        new System.Collections.Generic.HashSet<BodybuilderIdentity>();
    // Bags brought along for a single locker visit (taken again at its end).
    private static readonly System.Collections.Generic.HashSet<BodybuilderIdentity> transientBagOwners =
        new System.Collections.Generic.HashSet<BodybuilderIdentity>();

    public static bool TryReserveMemberBag(BodybuilderIdentity identity)
    {
        if (bagOwnerBench.ContainsKey(identity))
        {
            bagPickupRequests.Remove(identity);
            transientBagOwners.Remove(identity);
            return true;
        }
        int bench = FindFreeBagBench();
        if (bench < 0)
        {
            return false;
        }
        bagOwnerBench.Add(identity, bench);
        Debug.Log(
            $"GYMCHAOS_LOCKER_MEMBER_BAG_RESERVED identity={identity} bench={bench} " +
            $"bags={bagOwnerBench.Count}");
        return true;
    }

    /// <summary>
    /// A locker visit sometimes brings a bag along: reserve a bench for it
    /// (dropped on arrival, taken again when the visit ends).
    /// </summary>
    public static void RequestLockerVisitBag(BodybuilderIdentity identity)
    {
        if (bagOwnerBench.ContainsKey(identity) ||
            (!ForceLockerVisitBagForVerification && Random.value > 0.15f)) return;
        if (TryReserveMemberBag(identity))
        {
            transientBagOwners.Add(identity);
        }
    }

    // Verification: this visit brings a bag that leaves with the visitor.
    internal static bool ReserveVisitBagForVerification(BodybuilderIdentity identity)
    {
        if (!TryReserveMemberBag(identity)) return false;
        transientBagOwners.Add(identity);
        return true;
    }

    private static int FindFreeBagBench()
    {
        if (bagOwnerBench.Count >= MaxMemberBags) return -1;
        for (int bench = 0; bench < visibleBagCounts.Length; bench++)
        {
            if (!bagOwnerBench.ContainsValue(bench)) return bench;
        }
        return -1;
    }

    /// <summary>Owner's bag is on the bench now (dropped, not yet taken).</summary>
    public static bool HasMemberBag(BodybuilderIdentity identity) =>
        activeBagVisitors.Contains(identity) && bagOwnerBench.ContainsKey(identity);

    /// <summary>A bench is reserved or holds this owner's bag.</summary>
    public static bool HasBagReservation(BodybuilderIdentity identity) =>
        bagOwnerBench.ContainsKey(identity);

    public static int MemberBagCount => bagOwnerBench.Count;

    public static void RequestBagPickup(BodybuilderIdentity identity)
    {
        if (!bagOwnerBench.ContainsKey(identity)) return;
        if (!activeBagVisitors.Contains(identity))
        {
            // Never dropped: nothing to collect.
            CancelBagReservation(identity);
            return;
        }
        bagPickupRequests.Add(identity);
    }

    /// <summary>
    /// Where the owner stands to drop or collect the bag, when a hand-off is
    /// still due (bag not yet dropped, or a pickup was requested).
    /// </summary>
    public static bool TryGetBagHandoffPoint(BodybuilderIdentity identity, out Vector3 point)
    {
        point = default;
        if (!bagOwnerBench.TryGetValue(identity, out int bench)) return false;
        bool dropDue = !activeBagVisitors.Contains(identity);
        bool pickupDue = bagPickupRequests.Contains(identity);
        if (!dropDue && !pickupDue) return false;
        point = GetBagHandoffPoint(bench);
        return true;
    }

    /// <summary>Returns the bag handoff on the aisle side of a bench.</summary>
    /// <param name="bench">The bench index.</param>
    /// <returns>The floor-level point shared by navigation and the handoff.</returns>
    private static Vector3 GetBagHandoffPoint(int bench)
    {
        Vector3 centre = GetBenchCenter(roomCenter, roomFloorY, bench);
        centre.z += Mathf.Sign(roomCenter.z - centre.z) * BagHandoffStandOff;
        return centre;
    }

    private static bool IsBagHandoffSpot(Vector3 point, out Vector3 aisleEntry)
    {
        for (int bench = 0; bench < 2; bench++)
        {
            Vector3 spot = GetBagHandoffPoint(bench);
            if (Vector2.Distance(new Vector2(point.x, point.z), new Vector2(spot.x, spot.z)) < 0.3f)
            {
                // The aisle's open end, towards the room centre and the door.
                aisleEntry = spot + Vector3.right * BenchAisleEntryOffset;
                return true;
            }
        }
        aisleEntry = default;
        return false;
    }

    public static float DistanceToOwnBench(BodybuilderIdentity identity, Vector3 position)
    {
        if (!bagOwnerBench.TryGetValue(identity, out int bench)) return float.PositiveInfinity;
        Vector3 benchCenter = GetBenchCenter(roomCenter, roomFloorY, bench);
        if (Mathf.Abs(position.y - benchCenter.y) > 1.5f) return float.PositiveInfinity;
        return Vector2.Distance(
            new Vector2(position.x, position.z), new Vector2(benchCenter.x, benchCenter.z));
    }

    /// <summary>
    /// Drops or collects the owner's bag when the owner is at the bench.
    /// Returns true when a hand-off happened this call.
    /// </summary>
    public static bool TickBagOwner(BodybuilderIdentity identity, Vector3 ownerPosition)
    {
        if (!bagOwnerBench.TryGetValue(identity, out int bench)) return false;
        float distance = DistanceToOwnBench(identity, ownerPosition);
        if (distance > BagHandoffRadius) return false;
        if (!activeBagVisitors.Contains(identity))
        {
            if (bagPickupRequests.Contains(identity)) return false;
            activeBagVisitors.Add(identity);
            visibleBagCounts[bench] = 1;
            visibleBagStartIndices[bench] = Random.Range(0, 2);
            RefreshBenchBagVisibility(0);
            RefreshBenchBagVisibility(1);
            Debug.Log(
                $"GYMCHAOS_LOCKER_MEMBER_BAG_PLACED identity={identity} bench={bench} " +
                $"ownerDistance={distance:F2} bags={bagOwnerBench.Count}");
            return true;
        }
        if (bagPickupRequests.Contains(identity))
        {
            RemoveBag(identity, bench);
            Debug.Log(
                $"GYMCHAOS_LOCKER_MEMBER_BAG_TAKEN identity={identity} bench={bench} " +
                $"ownerDistance={distance:F2}");
            return true;
        }
        return false;
    }

    private static void CancelBagReservation(BodybuilderIdentity identity)
    {
        if (bagOwnerBench.TryGetValue(identity, out int bench) &&
            !activeBagVisitors.Contains(identity))
        {
            bagOwnerBench.Remove(identity);
            bagPickupRequests.Remove(identity);
            transientBagOwners.Remove(identity);
            Debug.Log($"GYMCHAOS_LOCKER_MEMBER_BAG_RESERVATION_CANCELLED identity={identity} bench={bench}");
        }
    }

    private static void RemoveBag(BodybuilderIdentity identity, int bench)
    {
        bagOwnerBench.Remove(identity);
        activeBagVisitors.Remove(identity);
        bagPickupRequests.Remove(identity);
        transientBagOwners.Remove(identity);
        visibleBagCounts[bench] = 0;
        RefreshBenchBagVisibility(0);
        RefreshBenchBagVisibility(1);
    }

    /// <summary>
    /// The owner leaves the locker room (or the gym). An undropped bag is
    /// simply not brought; a single-visit bag is taken along, but only while
    /// the owner is still at the bench. A member's bag that is still on the
    /// bench waits for its owner's pickup walk.
    /// </summary>
    public static void HideBenchBagsForVisitor(BodybuilderIdentity identity, Vector3 ownerPosition)
    {
        if (!bagOwnerBench.ContainsKey(identity)) return;
        if (!activeBagVisitors.Contains(identity))
        {
            CancelBagReservation(identity);
            return;
        }
        if (transientBagOwners.Contains(identity))
        {
            bagPickupRequests.Add(identity);
        }
        TickBagOwner(identity, ownerPosition);
    }

    /// <summary>
    /// Removes an absent owner's bag (or reservation) when the player is not
    /// inside the locker room to see it go.
    /// </summary>
    public static bool ClearBagOutOfSight(BodybuilderIdentity identity, Vector3 playerPosition)
    {
        if (!bagOwnerBench.TryGetValue(identity, out int bench)) return false;
        if (activeBagVisitors.Contains(identity) && TryGetRoomBounds(out Bounds room))
        {
            room.Expand(new Vector3(1f, 2f, 1f));
            if (room.Contains(playerPosition)) return false;
        }
        RemoveBag(identity, bench);
        Debug.Log($"GYMCHAOS_LOCKER_MEMBER_BAG_CLEARED identity={identity} bench={bench} reason=owner_gone");
        return true;
    }

    // Verification/debug path: shows a bag at once, without an owner walk.
    public static void ShowBenchBagsForVisitor(BodybuilderIdentity identity)
    {
        // One roll per visit: asking again must not reroll the owner.
        if (bagOwnerBench.ContainsKey(identity) || !bagRolledVisitors.Add(identity)) return;
        if (Random.value > 0.15f) return;
        int bench = FindFreeBagBench();
        if (bench < 0) return;
        bagOwnerBench.Add(identity, bench);
        transientBagOwners.Add(identity);
        activeBagVisitors.Add(identity);
        visibleBagCounts[bench] = 1;
        visibleBagStartIndices[bench] = Random.Range(0, 2);
        RefreshBenchBagVisibility(0);
        RefreshBenchBagVisibility(1);
        Debug.Log($"GYMCHAOS_LOCKER_BAGS_VISIBLE identity={identity} left={visibleBagCounts[0]} right={visibleBagCounts[1]} owners={activeBagVisitors.Count}");
    }

    // Verification/debug path: removes the owner's bag at once.
    public static void HideBenchBagsForVisitor(BodybuilderIdentity identity)
    {
        bagRolledVisitors.Remove(identity);
        if (!bagOwnerBench.TryGetValue(identity, out int bench)) return;
        RemoveBag(identity, bench);
        Debug.Log($"GYMCHAOS_LOCKER_MEMBER_BAG_TAKEN identity={identity} bench={bench} ownerDistance=forced");
    }

    public static void HideBenchBags()
    {
        bool hadVisibleBags = VisibleBenchBagCount > 0 || activeBagVisitors.Count > 0;
        for (int bench = 0; bench < benchBags.Length; bench++)
        {
            visibleBagCounts[bench] = 0;
            visibleBagStartIndices[bench] = 0;
            RefreshBenchBagVisibility(bench);
        }
        activeBagVisitors.Clear();
        bagOwnerBench.Clear();
        bagPickupRequests.Clear();
        transientBagOwners.Clear();
        bagRolledVisitors.Clear();
        if (hadVisibleBags) Debug.Log("GYMCHAOS_LOCKER_BAGS_HIDDEN");
    }

    private static void CreateLockerBays(
        Transform parent, Vector3 center, float floorY, float minX, float maxX,
        Material metal, Material accent)
    {
        CreateModernLockerBank(parent, center.z, floorY, minX + 0.58f, -1, LockerCount, LockerSpacing, metal, accent);
    }

    public static void CreateModernLockerBank(
        Transform parent,
        float centerZ,
        float floorY,
        float lockerX,
        int side,
        int count,
        float spacing,
        Material metal,
        Material accent)
    {
        side = side < 0 ? -1 : 1;
        count = Mathf.Max(1, count);
        Material door = GymMaterialLibrary.Lit(
            "Locker enamel", new Color(0.19f, 0.24f, 0.25f), 0.45f, 0.32f);
        Material recess = GymMaterialLibrary.Lit(
            "Locker vents", new Color(0.022f, 0.029f, 0.03f), 0.1f, 0.2f);
        float firstOffset = (count - 1) * 0.5f;
        for (int i = 0; i < count; i++)
        {
            float z = centerZ + (i - firstOffset) * spacing;
            float front = lockerX - side * 0.37f;
            CreateBox("Locker cabinet", parent,
                new Vector3(lockerX, floorY + 1.15f, z),
                new Vector3(0.7f, 2.3f, 1.16f), metal, true);
            for (int bay = -1; bay <= 1; bay += 2)
            {
                float doorZ = z + bay * 0.285f;
                CreateBox("Inset locker door", parent,
                    new Vector3(front, floorY + 1.2f, doorZ),
                    new Vector3(0.035f, 2.08f, 0.545f), door, false);
                CreateBox("Locker pull handle", parent,
                    new Vector3(front - side * 0.055f,
                        floorY + 1.2f, doorZ + 0.17f),
                    new Vector3(0.06f, 0.18f, 0.035f), accent, false);
                CreateBox("Locker number plate", parent,
                    new Vector3(front - side * 0.023f,
                        floorY + 1.85f, doorZ),
                    new Vector3(0.015f, 0.09f, 0.13f), metal, false);
                for (int vent = 0; vent < 3; vent++)
                {
                    CreateBox("Locker ventilation slot", parent,
                        new Vector3(front - side * 0.025f,
                            floorY + 0.34f + vent * 0.055f, doorZ),
                        new Vector3(0.014f, 0.016f, 0.29f), recess, false);
                }
            }
        }
    }

    private static void CreateBenches(
        Transform parent, Vector3 center, float floorY, Material trim, Material accent)
    {
        _ = trim;
        _ = accent;
        float benchX = center.x + BenchOffsetX;
        for (int benchIndex = 0; benchIndex < 2; benchIndex++)
        {
            int slot = benchIndex;
            benchBags[slot].Clear();
            loadedBenches[slot] = null;
            float z = GetBenchCenter(center, floorY, benchIndex).z;
            string label = benchIndex == 0 ? "Left" : "Right";
            RequestLockerProp(WoodenBenchAsset, parent, new Vector3(benchX, floorY, z),
                Quaternion.identity, Vector3.one * 2.7f, "Authored wooden locker bench " + label,
                new Vector3(1f, 0.38f, 0.27f), settleOnSupport: true, addCollider: true,
                onLoaded: loaded =>
                {
                    loadedBenches[slot] = loaded;
                    RefreshBenchBagVisibility(slot);
                });
            CreateBenchBag(parent, benchIndex, new Vector3(benchX - 0.52f, floorY + 1.34f, z), ColorBagAsset, label + " color bag");
            CreateBenchBag(parent, benchIndex, new Vector3(benchX + 0.52f, floorY + 1.34f, z), BlackBagAsset, label + " black bag");
        }
        HideBenchBags();
    }

    internal static Vector3 GetBenchCenter(Vector3 center, float floorY, int benchIndex)
    {
        return new Vector3(center.x + BenchOffsetX, floorY,
            center.z + (benchIndex == 0 ? -BenchOffsetZ : BenchOffsetZ));
    }

    private static void CreateBenchBag(Transform parent, int benchIndex, Vector3 position, string assetPath, string objectName)
    {
        RequestLockerProp(assetPath, parent, position, Quaternion.Euler(0f, 90f, 0f),
            Vector3.one * BenchBagScale, objectName, Vector3.zero,
            settleOnSupport: true, addCollider: false,
            supportY: roomFloorY + BenchSeatSupportHeight,
            onLoaded: loaded =>
            {
                benchBags[benchIndex].Add(loaded);
                RefreshBenchBagVisibility(benchIndex);
            });
    }

    private static void RefreshBenchBagVisibility(int benchIndex)
    {
        if (benchIndex < 0 || benchIndex >= benchBags.Length) return;
        int visibleCount = activeBagVisitors.Count > 0 ? visibleBagCounts[benchIndex] : 0;
        int selectedSingleBag = visibleBagStartIndices[benchIndex];
        for (int index = 0; index < benchBags[benchIndex].Count; index++)
        {
            GameObject bag = benchBags[benchIndex][index];
            bool visible = visibleCount >= 2 ||
                (visibleCount == 1 && index == selectedSingleBag);
            if (bag == null)
            {
                continue;
            }
            bool show = visible && loadedBenches[benchIndex] != null;
            if (loadedBenches[benchIndex] != null)
            {
                // Measure only while active: an inactive renderer does not
                // report its real bounds, and the old refresh moved hidden
                // bags by that stale measurement on every call.
                bag.SetActive(true);
                RestBagOnSeat(bag, loadedBenches[benchIndex]);
            }
            bag.SetActive(show);
        }
    }

    private static void RestBagOnSeat(GameObject bag, GameObject bench)
    {
        if (!TryGetRendererBounds(bench, out Bounds seat) ||
            !TryGetRendererBounds(bag, out Bounds bounds))
        {
            return;
        }

        // Keep the authored left/right slot along the bench and only snap the
        // bag's base onto the seat top, centered across the seat depth.
        float depthShift = seat.center.z - bounds.center.z;
        Bounds footprint = bounds;
        footprint.center += new Vector3(0f, 0f, depthShift);
        Vector3 offset = new Vector3(
            0f,
            GetSeatSurfaceY(bench, footprint, seat.max.y) + 0.005f - bounds.min.y,
            depthShift);
        bag.transform.position += offset;
    }

    // The authored bench mesh has a stray raised spike at one end, so its
    // renderer bounds top sits ~0.24 m above the slats. Read the slat surface
    // from the vertices directly under the bag, trimming isolated outliers.
    private static float GetSeatSurfaceY(GameObject bench, Bounds footprint, float fallback)
    {
        List<float> heights = new List<float>();
        foreach (MeshFilter filter in bench.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh mesh = filter.sharedMesh;
            if (mesh == null || !mesh.isReadable) continue;
            Matrix4x4 matrix = filter.transform.localToWorldMatrix;
            Vector3[] vertices = mesh.vertices;
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 world = matrix.MultiplyPoint3x4(vertices[i]);
                if (world.x >= footprint.min.x && world.x <= footprint.max.x &&
                    world.z >= footprint.min.z && world.z <= footprint.max.z)
                {
                    heights.Add(world.y);
                }
            }
        }
        if (heights.Count < 8)
        {
            return fallback;
        }
        heights.Sort();
        return heights[Mathf.Min(heights.Count - 1, Mathf.FloorToInt(heights.Count * 0.995f))];
    }

    private static bool TryGetRendererBounds(GameObject root, out Bounds bounds)
    {
        bounds = default;
        bool found = false;
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(false))
        {
            if (!renderer.enabled) continue;
            if (!found)
            {
                bounds = renderer.bounds;
                found = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }
        return found;
    }

    internal static float MaxVisibleBenchBagSeatGapForVerification()
    {
        float worst = 0f;
        for (int bench = 0; bench < benchBags.Length; bench++)
        {
            if (loadedBenches[bench] == null ||
                !TryGetRendererBounds(loadedBenches[bench], out Bounds seat))
            {
                continue;
            }
            foreach (GameObject bag in benchBags[bench])
            {
                if (bag == null || !bag.activeInHierarchy ||
                    !TryGetRendererBounds(bag, out Bounds bounds))
                {
                    continue;
                }
                worst = Mathf.Max(worst, Mathf.Abs(bounds.min.y -
                    GetSeatSurfaceY(loadedBenches[bench], bounds, seat.max.y)));
            }
        }
        return worst;
    }

    private static GameObject RequestLockerProp(
        string assetPath,
        Transform parent,
        Vector3 position,
        Quaternion rotation,
        Vector3 scale,
        string objectName,
        Vector3 colliderSize,
        bool settleOnSupport,
        bool addCollider,
        float supportY = float.NaN,
        System.Action<GameObject> onLoaded = null)
    {
        authoredLockerPropRequests++;
        return RuntimeGlbSceneLoader.Request(
            assetPath,
            parent,
            position,
            rotation,
            scale,
            objectName,
            0,
            settleOnSupport,
            float.IsNaN(supportY) ? roomFloorY : supportY,
            loaded =>
            {
                if (loaded == null)
                {
                    Debug.LogError(
                        $"GYMCHAOS_LOCKER_PROP_LOAD_FAIL path={assetPath} " +
                        $"object={objectName}", parent);
                    return;
                }

                if (addCollider && colliderSize.sqrMagnitude > 0.001f)
                {
                    BoxCollider collider = loaded.AddComponent<BoxCollider>();
                    collider.size = colliderSize;
                    collider.isTrigger = false;
                }

                authoredLockerPropsLoaded++;
                onLoaded?.Invoke(loaded);
                Debug.Log(
                    $"GYMCHAOS_LOCKER_PROP_READY path={assetPath} " +
                    $"object={objectName} loaded={authoredLockerPropsLoaded}/" +
                    $"{authoredLockerPropRequests}", loaded);
            });
    }
    // Recessed ceiling panels, each with an unshadowed downlight: 2x2 over the
    // lockers, one over the sinks, one in the stall. Panels stay under the bloom threshold.
    private static void CreateCeilingLights(Transform parent, Vector3 center)
    {
        Material panel = GymMaterialLibrary.Lit("Locker ceiling panel light", new Color(0.93f, 0.95f, 0.97f),
            0f, 0.6f, emission: new Color(1.05f, 1.07f, 1.1f));
        Vector3[] spots =
        {
            new Vector3(-5.8f, 0f, -3.2f), new Vector3(0f, 0f, -3.2f),
            new Vector3(-5.8f, 0f, 3.2f), new Vector3(0f, 0f, 3.2f),
            new Vector3(5.9f, 0f, -2.5f), new Vector3(5.9f, 0f, 4.0f)
        };
        for (int i = 0; i < spots.Length; i++)
        {
            Vector3 position = center + spots[i] + Vector3.up * (BackHeight - 0.1f);
            bool bathroom = spots[i].x > 3f;
            CreateBox("Locker ceiling panel " + i, parent, position,
                bathroom ? new Vector3(0.9f, 0.03f, 0.9f) : new Vector3(1.6f, 0.03f, 0.7f), panel, false);
            GameObject lightObject = new GameObject("Locker downlight " + i);
            lightObject.transform.SetParent(parent, false);
            lightObject.transform.SetPositionAndRotation(position - Vector3.up * 0.05f,
                Quaternion.Euler(90f, 0f, 0f));
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Spot;
            light.color = new Color(1f, 0.97f, 0.93f);
            light.intensity = bathroom ? 39f : 85f;
            light.range = 9f;
            light.spotAngle = 130f;
            light.innerSpotAngle = 85f;
            light.shadows = LightShadows.None;
        }
    }

    private static void CreateBathroom(
        Transform parent, Vector3 center, float floorY,
        Material tile, Material metal, Material accent, Material mirror,
        PlayerMovement player)
    {
        float dividerX = center.x + 3.0f;
        float southZ = center.z - BackDepth * 0.5f;
        float northZ = center.z + BackDepth * 0.5f;
        float doorwayCenterZ = center.z + 1.65f;
        const float doorwayWidth = 2.0f;
        float doorwayMinZ = doorwayCenterZ - doorwayWidth * 0.5f;
        float doorwayMaxZ = doorwayCenterZ + doorwayWidth * 0.5f;
        float southLength = doorwayMinZ - southZ;
        float northLength = northZ - doorwayMaxZ;
        CreateBox("Bathroom divider south", parent,
            new Vector3(
                dividerX, floorY + BackHeight * 0.5f,
                southZ + southLength * 0.5f),
            new Vector3(0.18f, BackHeight, southLength), tile, true);
        CreateBox("Bathroom divider north", parent,
            new Vector3(
                dividerX, floorY + BackHeight * 0.5f,
                doorwayMaxZ + northLength * 0.5f),
            new Vector3(0.18f, BackHeight, northLength), tile, true);

        float eastWallInsideX = center.x + BackWidth * 0.5f - 0.12f;
        float westWallInsideX = dividerX + 0.09f;
        float bathroomWidth = eastWallInsideX - westWallInsideX;
        float bathroomX = westWallInsideX + bathroomWidth * 0.5f;
        Material floorTile = GymSurfaceMaterialFactory.CreateBathroomTile("Bathroom porcelain floor",
            new Color(0.41f, 0.45f, 0.47f), new Vector2(4f, 9f));
        CreateBox("Bathroom tile floor", parent, new Vector3(bathroomX, floorY - 0.002f, center.z),
            new Vector3(bathroomWidth, 0.021f, BackDepth - 0.22f), floorTile, false);
        CreateBox("Bathroom entrance threshold", parent, new Vector3(dividerX, floorY + 0.008f, doorwayCenterZ),
            new Vector3(0.19f, 0.02f, doorwayWidth), metal, false);
        CreateBox("Bathroom north tile lining", parent, new Vector3(bathroomX, floorY + 1.06f, northZ - 0.129f),
            new Vector3(bathroomWidth, 2.12f, 0.022f), tile, false);
        CreateBox("Bathroom east tile lining", parent, new Vector3(eastWallInsideX - 0.009f, floorY + 1.06f, center.z),
            new Vector3(0.022f, 2.12f, BackDepth - 0.23f), tile, false);

        float sinkBankZ = center.z + BathroomSinkBankOffset;
        for (int i = -1; i <= 1; i++)
        {
            float z = sinkBankZ + i * BathroomSinkPitch;
            RequestLockerProp(
                SinkAsset,
                parent,
                new Vector3(eastWallInsideX - 0.296f * BathroomSinkScale - 0.04f, floorY, z),
                Quaternion.Euler(0f, -90f, 0f),
                Vector3.one * BathroomSinkScale,
                "Authored sink " + (i + 2),
                new Vector3(0.76f, 1f, 0.59f),
                settleOnSupport: true,
                addCollider: true);
        }

        CreateBathroomStalls(parent, floorY, westWallInsideX, eastWallInsideX, northZ - 0.12f, metal);
        CreateUrinalBank(parent, floorY, westWallInsideX, doorwayMinZ, southZ + 0.46f, metal);

        CreateBox("Bathroom soap shelf", parent,
            new Vector3(eastWallInsideX - 0.16f, floorY + 1.48f, sinkBankZ),
            new Vector3(0.31f, 0.065f, 4.26f), metal, false);
        CreateBox("Bathroom towel shelf", parent,
            new Vector3(eastWallInsideX - 0.34f,
                floorY + 1.52f, center.z - 5.49f),
            new Vector3(0.58f, 0.05f, 0.72f), metal, false);
        for (int towel = 0; towel < 3; towel++)
        {
            CreateBox("Folded towel", parent,
                new Vector3(eastWallInsideX - 0.36f,
                    floorY + 1.58f + towel * 0.06f, center.z - 5.49f),
                new Vector3(0.42f, 0.055f, 0.55f), accent, false);
        }

        CreateBathroomMirrors(
            parent, sinkBankZ, floorY, eastWallInsideX, mirror, metal, player);
    }

    private static Material BathroomPartitionMaterial() =>
        GymMaterialLibrary.Lit("Bathroom slate laminate", new Color(0.18f, 0.235f, 0.25f), 0f, 0.38f);

    private static void CreateBathroomStalls(
        Transform parent, float floorY, float westX, float eastX, float backZ, Material metal)
    {
        const int stallCount = 3;
        const float stallDepth = 3.10f;
        const float panelHeight = 2.22f;
        const float floorGap = 0.16f;
        const float openingWidth = 1.33f;
        float frontZ = backZ - stallDepth;
        float stallWidth = (eastX - westX) / stallCount;
        float panelY = floorY + floorGap + panelHeight * 0.5f;
        Material partition = BathroomPartitionMaterial();
        Material paper = GymMaterialLibrary.Lit("Toilet paper", new Color(0.95f, 0.94f, 0.9f), 0f, 0.1f);
        Material core = GymMaterialLibrary.Lit("Toilet paper core", new Color(0.55f, 0.42f, 0.3f), 0f, 0.1f);

        for (int index = 0; index < stallCount; index++)
        {
            float left = westX + stallWidth * index;
            float x = left + stallWidth * 0.5f;
            string suffix = index == 0 ? string.Empty : " " + (index + 1);
            if (index > 0)
            {
                CreateBox("Stall side panel" + suffix, parent,
                    new Vector3(left, panelY, backZ - stallDepth * 0.5f),
                    new Vector3(0.055f, panelHeight, stallDepth), partition, true);
            }
            float cheekWidth = (stallWidth - openingWidth) * 0.5f;
            for (int side = -1; side <= 1; side += 2)
            {
                float jambX = x + side * (openingWidth + cheekWidth) * 0.5f;
                CreateBox("Stall front partition" + suffix, parent,
                    new Vector3(jambX, panelY, frontZ),
                    new Vector3(cheekWidth, panelHeight, 0.055f), partition, true);
                CreateBox("Stall partition foot", parent,
                    new Vector3(jambX, floorY + floorGap * 0.5f, frontZ),
                    new Vector3(0.048f, floorGap, 0.048f), metal, false);
            }

            float toiletZ = backZ - ToiletHalfDepth * ToiletScale - 0.025f;
            GymBackRoomInteractable interaction = CreateInteractable(parent, "Toilet Seat" + suffix,
                new Vector3(x, floorY + 1.0f, toiletZ - 0.80f),
                new Vector3(1.20f, 2.2f, 1.28f),
                GymBackRoomInteractionType.ToiletSeat, "Open toilet", ToiletInteractionRange);
            GymToiletSeat seat = interaction.gameObject.AddComponent<GymToiletSeat>();
            RequestLockerProp(ToiletAsset, parent, new Vector3(x, floorY, toiletZ),
                Quaternion.Euler(0f, 180f, 0f), Vector3.one * ToiletScale,
                "Authored toilet" + suffix, new Vector3(0.53f, 1f, 0.83f),
                settleOnSupport: true, addCollider: true, onLoaded: loaded => seat.Bind(loaded.transform));

            float wallX = left + stallWidth - (index == stallCount - 1 ? 0f : 0.028f);
            float rollY = floorY + 0.99f;
            float rollZ = toiletZ - 0.86f;
            CreateBox("Toilet paper holder plate" + suffix, parent, new Vector3(wallX - 0.012f, rollY, rollZ),
                new Vector3(0.024f, 0.075f, 0.20f), metal, false);
            CreateBox("Toilet paper holder arm" + suffix, parent, new Vector3(wallX - 0.067f, rollY, rollZ - 0.063f),
                new Vector3(0.11f, 0.021f, 0.025f), metal, false);
            CreateCylinderZ("Toilet paper roll" + suffix, parent,
                new Vector3(wallX - 0.10f, rollY, rollZ), 0.057f, 0.111f, paper);
            CreateCylinderZ("Toilet paper roll core" + suffix, parent,
                new Vector3(wallX - 0.10f, rollY, rollZ), 0.022f, 0.114f, core);

            const float doorWidth = openingWidth - 0.05f;
            Transform hinge = new GameObject("Stall hinge" + suffix).transform;
            hinge.SetParent(parent, true);
            hinge.SetPositionAndRotation(new Vector3(x - openingWidth * 0.5f + 0.025f, floorY, frontZ + 0.06f),
                Quaternion.Euler(0f, -103f, 0f));
            GameObject door = CreateBox("Stall door" + suffix, hinge, hinge.position,
                new Vector3(doorWidth, panelHeight - 0.015f, 0.04f), partition, true);
            door.transform.localPosition = new Vector3(doorWidth * 0.5f, floorGap + panelHeight * 0.5f, 0f);
            door.transform.localRotation = Quaternion.identity;
            GameObject latch = CreateBox("Stall latch" + suffix, hinge, hinge.position,
                new Vector3(0.09f, 0.051f, 0.055f), metal, false);
            latch.transform.localPosition = new Vector3(doorWidth - 0.09f, 1.16f, 0.027f);
            latch.transform.localRotation = Quaternion.identity;
        }
    }

    private static void CreateUrinalBank(Transform parent, float floorY, float wallX, float startZ, float endZ, Material metal)
    {
        Material partition = BathroomPartitionMaterial();
        const float scale = 1.35f;
        float pitch = (startZ - endZ) / BathroomUrinalCount;
        for (int index = 0; index < BathroomUrinalCount; index++)
        {
            float z = startZ - pitch * (index + 0.5f);
            RequestLockerProp("BodyBuilders/items/locker_urinal.glb", parent,
                new Vector3(wallX + 0.012f, floorY + 0.73f, z), Quaternion.Euler(0f, 90f, 0f),
                Vector3.one * scale, "Wall urinal " + (index + 1), Vector3.zero,
                settleOnSupport: false, addCollider: false,
                onLoaded: loaded =>
                {
                    BoxCollider fixture = loaded.AddComponent<BoxCollider>();
                    fixture.center = new Vector3(0f, 0.30f, 0.15f);
                    fixture.size = new Vector3(0.42f, 0.59f, 0.31f);
                });
            float screenZ = z + pitch * 0.5f - 0.10f;
            CreateBox("Urinal privacy screen", parent, new Vector3(wallX + 0.35f, floorY + 1.39f, screenZ),
                new Vector3(0.69f, 1.39f, 0.052f), partition, true);
            CreateBox("Urinal screen mount", parent, new Vector3(wallX + 0.023f, floorY + 1.39f, screenZ),
                new Vector3(0.05f, 1.32f, 0.085f), metal, false);
        }
    }

    private static GameObject CreateCylinderZ(
        string name, Transform parent, Vector3 position, float radius, float length,
        Material material)
    {
        GameObject cylinder = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        cylinder.name = name;
        cylinder.transform.SetParent(parent, true);
        cylinder.transform.position = position;
        cylinder.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        cylinder.transform.localScale = new Vector3(radius * 2f, length * 0.5f, radius * 2f);
        cylinder.GetComponent<Renderer>().sharedMaterial = material;
        Object.Destroy(cylinder.GetComponent<Collider>());
        return cylinder;
    }
    private static void CreateBathroomMirrors(
        Transform parent, float sinkBankZ, float floorY, float eastWallInsideX,
        Material mirror, Material frame, PlayerMovement player)
    {
        // Three low-cost reflective panels sit above the three sinks. They are
        // intentionally separate from the large changing-room mirror so the
        // bathroom reads as its own sub-space without stealing attention.
        Renderer[] renderers = new Renderer[3];
        for (int i = -1; i <= 1; i++)
        {
            float z = sinkBankZ + i * BathroomSinkPitch;
            Vector3 panelCenter = new Vector3(
                eastWallInsideX - 0.03f, floorY + 2.45f, z);
            GameObject panel = CreateBox("Bathroom mirror " + (i + 2), parent,
                panelCenter, new Vector3(0.055f, 1.72f, 1.19f), mirror, false);
            renderers[i + 1] = panel.GetComponent<Renderer>();
            CreateBox("Bathroom mirror frame top " + (i + 2), parent,
                panelCenter + Vector3.up * 0.89f,
                new Vector3(0.07f, 0.075f, 1.26f), frame, false);
            CreateBox("Bathroom mirror frame bottom " + (i + 2), parent,
                panelCenter - Vector3.up * 0.89f,
                new Vector3(0.07f, 0.075f, 1.26f), frame, false);
        }
        if (player != null && player.playerCamera != null)
        {
            PlanarGymMirror.Create(
                parent,
                player.playerCamera,
                renderers,
                new Vector3(eastWallInsideX - 0.06f,
                    floorY + 2.45f, sinkBankZ),
                Vector3.left);
        }
    }
    private static void CreateMirror(
        Transform parent, Vector3 center, float floorY,
        Material mirror, Material trim, PlayerMovement player)
    {
        Vector3 panelCenter = new Vector3(center.x, floorY + 2.35f, center.z - BackDepth * 0.5f + 0.18f);
        GameObject panel = CreateBox("Locker room mirror panel", parent, panelCenter,
            new Vector3(4.0f, 3.8f, 0.055f), mirror, true);
        panel.transform.rotation = Quaternion.identity;
        panel.AddComponent<GlassShatterPanel>();
        CreateBox("Locker room mirror top frame", parent,
            panelCenter + Vector3.up * 1.98f, new Vector3(4.2f, 0.1f, 0.1f), trim, false);
        CreateBox("Locker room mirror bottom frame", parent,
            panelCenter - Vector3.up * 1.98f, new Vector3(4.2f, 0.1f, 0.1f), trim, false);

        Renderer renderer = panel.GetComponent<Renderer>();
        if (player != null && player.playerCamera != null && renderer != null)
        {
            PlanarGymMirror.Create(parent, player.playerCamera, new[] { renderer },
                panelCenter + Vector3.forward * 0.03f, Vector3.forward);
        }
    }

    private static GymBackRoomInteractable CreateInteractable(
        Transform parent, string name, Vector3 position, Vector3 size,
        GymBackRoomInteractionType type, string displayName, float interactionRange)
    {
        GameObject objectRoot = new GameObject(name);
        objectRoot.transform.SetParent(parent, true);
        objectRoot.transform.position = position;
        BoxCollider trigger = objectRoot.AddComponent<BoxCollider>();
        trigger.size = size;
        trigger.isTrigger = true;
        GymBackRoomInteractable interactable = objectRoot.AddComponent<GymBackRoomInteractable>();
        interactable.Configure(type, displayName, interactionRange);
        return interactable;
    }

    private static GameObject CreateBox(
        string name, Transform parent, Vector3 position, Vector3 scale,
        Material material, bool keepCollider)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        box.transform.SetParent(parent, true);
        box.transform.position = position;
        box.transform.localScale = scale;
        Renderer renderer = box.GetComponent<Renderer>();
        if (renderer != null)
        {
            renderer.sharedMaterial = material;
        }
        if (!keepCollider)
        {
            Object.Destroy(box.GetComponent<Collider>());
        }
        return box;
    }
}

#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tutorial gate (edit mode, no play needed). Proves the two rules that keep an
/// old player out of the tutorial (arm only on a fresh save, migrate anything
/// with experience to done), the step machine (one signal per step, a stray
/// signal never skips a lesson, a reload resumes), the spawn pose (outside the
/// doors, facing in) and the marker (one column, chevrons only while far).
/// </summary>
public static class GymChaosTutorialVerifier
{
    [MenuItem("Tools/GymChaos/Run Tutorial Verification")]
    public static void Run()
    {
        int code = 0;
        GameObject markerRoot = null;
        GameObject doorObject = null;
        try
        {
            Require(GymTutorialSteps.Count == 9, "step count " + GymTutorialSteps.Count);
            StateRules();
            ReloadResumes();
            SignalGating();
            markerRoot = SpawnAndMarker(out doorObject);
            Capture(markerRoot);
            Debug.Log("GYMCHAOS_TUTORIAL_OK");
        }
        catch (Exception exception)
        {
            Debug.LogError("GYMCHAOS_TUTORIAL_FAIL " + exception);
            code = 1;
        }
        finally
        {
            if (markerRoot != null) UnityEngine.Object.DestroyImmediate(markerRoot);
            if (doorObject != null)
            {
                if (GymDoorway.Instance != null &&
                    GymDoorway.Instance.gameObject == doorObject)
                {
                    typeof(GymDoorway)
                        .GetProperty("Instance", System.Reflection.BindingFlags.Static |
                            System.Reflection.BindingFlags.Public)
                        .SetValue(null, null);
                }
                UnityEngine.Object.DestroyImmediate(doorObject);
            }
        }
        if (Application.isBatchMode) GymChaosVerifierExit.Quit(code);
    }

    // ------------------------------------------------------------ state rules

    private static void StateRules()
    {
        GymProgressionState fresh = new GymProgressionState();
        fresh.Normalize();
        Require(fresh.tutorialStep == 0, "a state nobody armed must stay at 0, was " + fresh.tutorialStep);

        GymTutorialDirector.ArmForNewSave(fresh, true);
        Require(fresh.tutorialStep == 1, "a new save must start at step 1, was " + fresh.tutorialStep);

        GymTutorialDirector.ArmForNewSave(fresh, false);
        Require(fresh.tutorialStep == 1, "re-arming a loaded save must not reset the step");

        GymProgressionState legacy = new GymProgressionState();
        legacy.totalExperience = 540;
        legacy.Normalize();
        Require(legacy.tutorialStep == GymTutorialSteps.Done,
            "a save with experience must migrate to done, was " + legacy.tutorialStep);

        GymProgressionState clamped = new GymProgressionState();
        clamped.tutorialStep = 99;
        clamped.Normalize();
        Require(clamped.tutorialStep == GymTutorialSteps.Done,
            "step must clamp to done, was " + clamped.tutorialStep);

        GymProgressionState skipped = new GymProgressionState();
        GymTutorialDirector.ArmForNewSave(skipped, true);
        skipped.experience = 25;
        GymTutorialDirector.SkipAll(skipped);
        Require(skipped.tutorialStep == GymTutorialSteps.Done, "skip must land on done");
        Require(skipped.experience == 25, "skip must keep the experience already earned");
        skipped.Normalize();
        Require(skipped.tutorialStep == GymTutorialSteps.Done, "a skipped save must stay done after a load");

        // Saves from the longer tutorial stopped on a removed step (10 or 11).
        foreach (int removed in new[] { 10, 11 })
        {
            GymProgressionState old = new GymProgressionState();
            old.tutorialStep = removed;
            old.Normalize();
            Require(!GymTutorialDirector.IsActive(old) && old.tutorialStep == GymTutorialSteps.Done,
                "old step " + removed + " must load as finished, was " + old.tutorialStep);
        }

        // Each step owns one key, one line and one signal; nothing is blank.
        for (int step = 1; step <= GymTutorialSteps.Count; step++)
        {
            GymTutorialStep definition = GymTutorialSteps.Get(step);
            Require(!string.IsNullOrEmpty(definition.Title), "step " + step + " has no title");
            Require(!string.IsNullOrEmpty(definition.Line), "step " + step + " has no line");
            Require(!string.IsNullOrEmpty(definition.Key), "step " + step + " has no key");
            Require(definition.Signal != GymTutorialSignal.None, "step " + step + " has no signal");
            Require(definition.Reward > 0, "step " + step + " pays nothing");
        }
    }

    private static void ReloadResumes()
    {
        GymProgressionState mid = new GymProgressionState();
        GymTutorialDirector.ArmForNewSave(mid, true);
        mid.tutorialStep = 6;
        mid.experience = 120;
        mid.Normalize();
        GymProgressionState reloaded =
            JsonUtility.FromJson<GymProgressionState>(JsonUtility.ToJson(mid));
        reloaded.Normalize();
        Require(reloaded.tutorialStep == 6,
            "a reload mid tutorial must resume the same step, was " + reloaded.tutorialStep);
    }

    private static void SignalGating()
    {
        GymProgressionState state = new GymProgressionState();
        GymTutorialDirector.ArmForNewSave(state, true);
        for (int step = 1; step <= GymTutorialSteps.Count; step++)
        {
            Require(state.tutorialStep == step, "expected step " + step + ", was " + state.tutorialStep);
            GymTutorialStep definition = GymTutorialSteps.Get(step);
            // A signal that belongs to another step must never move the chain.
            for (int other = 1; other <= (int)GymTutorialSignal.MetBodybuilder; other++)
            {
                GymTutorialSignal stray = (GymTutorialSignal)other;
                if (stray == definition.Signal) continue;
                bool advanced = GymTutorialDirector.CompleteStepFor(state, stray);
                Require(!advanced && state.tutorialStep == step,
                    "step " + step + " was moved by foreign signal " + stray);
            }
            Require(GymTutorialDirector.CompleteStepFor(state, definition.Signal),
                "step " + step + " did not accept its own signal " + definition.Signal);
            Require(state.tutorialStep == step + 1,
                "step " + step + " advanced to " + state.tutorialStep);
        }
        // A done save ignores every signal.
        Require(!GymTutorialDirector.IsActive(state), "a done save must not be active");
        Require(!GymTutorialDirector.CompleteStepFor(state, GymTutorialSignal.LookedAround),
            "a done save must ignore tutorial signals");
    }

    // --------------------------------------------------------- spawn + marker

    private static GameObject SpawnAndMarker(out GameObject doorObject)
    {
        doorObject = new GameObject("Tutorial verifier doorway");
        GymDoorway door = doorObject.AddComponent<GymDoorway>();
        Vector3 centre = new Vector3(4f, 0f, 10f);
        door.Configure(centre, centre + Vector3.forward * 5f, centre - Vector3.forward * 5f,
            null, null);
        // Awake does not run for a component added in edit mode: publish it by hand.
        typeof(GymDoorway)
            .GetProperty("Instance", System.Reflection.BindingFlags.Static |
                System.Reflection.BindingFlags.Public)
            .SetValue(null, door);

        Require(GymTutorialDirector.TryGetSpawnPose(out Vector3 position, out Quaternion rotation),
            "the spawn pose must come from the doorway");
        float offset = Vector3.Distance(new Vector3(position.x, centre.y, position.z), centre);
        Require(offset > 4f && offset < 8f,
            "the spawn must sit outside the doors, offset was " + offset);
        Require(Vector3.Dot(position - centre, door.ExteriorPoint - centre) > 0f,
            "the spawn is on the interior side");
        Vector3 towardDoor = centre - position;
        towardDoor.y = 0f;
        towardDoor.Normalize();
        float facing = Vector3.Dot(rotation * Vector3.forward, towardDoor);
        Require(facing > 0.8f, "the spawn must face the doors, dot was " + facing);

        GameObject root = new GameObject("Tutorial verifier marker");
        GymTutorialMarker marker = GymTutorialMarker.Create(root.transform);
        Vector3 target = position + rotation * Vector3.forward * 20f;
        marker.Show(target, position);
        Require(marker.IsVisible, "the marker must show");
        Require(marker.PillarActive && marker.RingActive, "the marker needs its column and ring");
        Require(marker.VisibleChevrons == GymTutorialMarker.ChevronTotal,
            "a far target needs every chevron, showed " + marker.VisibleChevrons);
        marker.UpdateChevrons(position, position + rotation * Vector3.forward * 2f);
        Require(marker.VisibleChevrons == 0,
            "a close target must hide the chevrons, showed " + marker.VisibleChevrons);

        // Standing on the spot: the column and the ring must step aside instead
        // of filling the camera.
        marker.Show(position + rotation * Vector3.forward * 1.5f, position);
        Require(!marker.IsVisible && !marker.PillarActive && !marker.RingActive,
            "standing on the spot must put the floor mark away");

        marker.Hide();
        Require(!marker.IsVisible && !marker.PillarActive,
            "hiding must take the column with it");
        marker.Show(target, position);
        Require(Mathf.Abs(marker.TargetPosition.y - position.y) < 0.3f,
            "the floor mark must stay on the floor, it sat at " +
            marker.TargetPosition.y.ToString("F2") + " against " + position.y.ToString("F2"));
        return root;
    }

    private static void Capture(GameObject root)
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
        {
            return;
        }
        GameObject cameraObject = new GameObject("Tutorial capture camera");
        Camera camera = cameraObject.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.02f, 0.04f, 0.09f, 1f);
        camera.transform.position = new Vector3(0f, 3f, -10f);
        camera.transform.LookAt(new Vector3(0f, 1.6f, 0f));
        RenderTexture target = new RenderTexture(1280, 720, 24);
        camera.targetTexture = target;
        camera.Render();
        RenderTexture.active = target;
        Texture2D picture = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        picture.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
        RenderTexture.active = null;
        string directory = System.IO.Path.Combine(
            System.IO.Directory.GetCurrentDirectory(), "..", "Logs", "agent", "tutorial");
        System.IO.Directory.CreateDirectory(directory);
        System.IO.File.WriteAllBytes(
            System.IO.Path.Combine(directory, "marker.png"), picture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(picture);
        UnityEngine.Object.DestroyImmediate(target);
        UnityEngine.Object.DestroyImmediate(cameraObject);
        Require(root != null, "marker root vanished");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
#endif

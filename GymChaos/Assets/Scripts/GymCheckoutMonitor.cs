using UnityEngine;

/// <summary>Places the shared checkout monitor on a counter facing the worker.</summary>
public static class GymCheckoutMonitor
{
    private const string Asset = "BodyBuilders/items/checkout_monitor.glb";

    public static void Place(Transform parent, string name, Vector3 position, Vector3 workerPosition)
    {
        Vector3 facing = workerPosition - position;
        facing.y = 0f;
        RuntimeGlbSceneLoader.Request(Asset, parent, position,
            Quaternion.LookRotation(facing), Vector3.one, name);
    }
}

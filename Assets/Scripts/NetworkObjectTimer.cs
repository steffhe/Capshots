using Fusion;

// The runner's object provider (added by NetworkSession on every runner, host and client): Fusion's
// default instantiation, timed for drones so the Performance Lab can tell creating a respawned
// Player object (prefab instantiate and every Awake) from setting it up in Player.Spawned.
public class NetworkObjectTimer : NetworkObjectProviderDefault
{
    protected override NetworkObject InstantiatePrefab(NetworkRunner runner, NetworkObject prefab)
    {
        if (!FpsCounter.Sampling || prefab.GetComponent<Player>() == null) return base.InstantiatePrefab(runner, prefab);
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        NetworkObject instance = base.InstantiatePrefab(runner, prefab);
        FpsCounter.RecordDroneCreate((System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000d / System.Diagnostics.Stopwatch.Frequency);
        return instance;
    }
}

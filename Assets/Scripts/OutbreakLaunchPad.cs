using UnityEngine;

// Marks a generated Outbreak launch-pad trigger with the deterministic impulse used by Player.Move.
// Counts the pads in the loaded map, so Player skips its per-tick pad query on maps without any.
public sealed class OutbreakLaunchPad : MonoBehaviour
{
    public Vector3 LaunchVelocity { get; set; }

    public static int Count { get; private set; }

    private void OnEnable() => Count++;
    private void OnDisable() => Count--;
}

using UnityEngine;

// Marks a launch-pad trigger (Outbreak's generated pads, Test Site 07's and Downtown's tower pads, Orbit's centre pads) with its launch
// and landing point. Player.Move keeps the upward speed and aims the horizontal one at the landing
// from where the body stands (Core/MovementRules.PadLaunch). Counts the pads in the loaded map, so Player skips its per-tick pad
// query on maps without any.
public sealed class OutbreakLaunchPad : MonoBehaviour
{
    public Vector3 LaunchVelocity { get; set; }
    public Vector3 Landing { get; set; }
    // Bots may plan through it (BotNavigation.Links adds a link up and one back down)
    public bool BotLink { get; set; }

    public static int Count { get; private set; }

    private void OnEnable() => Count++;
    private void OnDisable() => Count--;
}

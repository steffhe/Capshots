// Players who stop playing in a match (no movement, turning or buttons): the host warns them, then
// removes them, and a bot takes the place (Manager.Idle.cs). Kept here so the EditMode tests can check it.
public static class IdleRules
{
    // Seconds without input before the first and second warning, and before removal
    public const float FirstWarning = 60f, SecondWarning = 80f, Kick = 90f;

    public const int None = 0, Warned = 1, WarnedAgain = 2, Kicked = 3;

    // How far along an idle player is after this many seconds without input
    public static int Stage(float idleSeconds) =>
        idleSeconds >= Kick ? Kicked : idleSeconds >= SecondWarning ? WarnedAgain : idleSeconds >= FirstWarning ? Warned : None;

    // Whole seconds left before removal, for the warning
    public static int SecondsLeft(float idleSeconds) => (int)System.Math.Ceiling(System.Math.Max(0f, Kick - idleSeconds));

    // Input that shows someone is playing: moving, turning the view (more than a hair, so a drifting
    // stick or mouse jitter doesn't count) or holding any button
    public static bool IsActivity(float moveX, float moveY, float yawChange, float pitchChange, bool anyButton) =>
        anyButton || moveX * moveX + moveY * moveY > 0.01f || System.Math.Abs(yawChange) > 0.5f || System.Math.Abs(pitchChange) > 0.5f;
}

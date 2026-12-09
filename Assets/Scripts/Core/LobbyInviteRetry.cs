// Pure, bounded retry policy. Only an explicitly named existing room can use this.
// A closed room may be moving scenes; a missing room may briefly be migrating.
// Other errors (including full rooms/authentication) are not retryable.
public static class LobbyInviteRetry
{
    public const int MaxAttempts = 6;
    public const float Window = 24f;

    public static float Delay(bool closed, bool notFound, int attempts, float elapsed)
    {
        if (attempts < 1 || attempts >= MaxAttempts || elapsed < 0f || elapsed >= Window) return 0f;
        if (!closed && (!notFound || attempts >= 2)) return 0f;
        float delay = closed ? 4f : 2f;
        return elapsed + delay < Window ? delay : 0f;
    }
}

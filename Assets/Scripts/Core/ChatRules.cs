// Chat flood protection, kept here so the EditMode tests can check it. Each sender may post a burst of
// Burst messages, then one every SecondsPerMessage. The sender's game checks first so it can say
// SLOW DOWN; the host checks again (Manager.RPC_SendChat), so a modified client can't flood the room.
public static class ChatRules
{
    public const float Burst = 4f;
    public const float SecondsPerMessage = 1.5f;

    // spent: messages counted against the sender, draining at one per SecondsPerMessage since last.
    // Returns whether a message at now is allowed, and counts it if so.
    public static bool Allow(ref float spent, ref float last, float now)
    {
        float drained = spent - (now - last) / SecondsPerMessage;
        spent = drained > 0f ? drained : 0f;
        last = now;
        if (spent + 1f > Burst) return false;
        spent += 1f;
        return true;
    }
}

// The shared priority of the combat HUD's pop-ups (the message popup, Manager.ShowMessage, and the
// callout card, FeedbackUI.Callout), so less important feedback waits, or quietly drops, while the
// local player has something more pressing to watch. Pure logic for the EditMode tests; FeedbackUI
// works out the focus each frame and the Manager and FeedbackUI hold back what may not show yet.
//  - Focus: Calm; Pressure while hurt in the last HurtSeconds, low on health (LowHealth or less) or
//    while the Capshot stamp is up; Critical while downed (Outbreak).
//  - Priority: Low (XP, tips, minor co-op notes, records, upgrades the player just bought) shows only
//    when calm; Normal (match information, streaks, the clock) not while critical; High and Urgent
//    (match point, boss phases, objective failures, connection) always.
//  - Waiting: Low waits up to LowWaitSeconds and Normal up to NormalWaitSeconds before it is dropped
//    as out of date; kept ones (tutorial tips) wait for as long as it takes.
//  - Callouts: one card at a time; a new one replaces one of the same or lower priority and waits
//    behind a higher one. A kill's callout also lets the Capshot stamp land first (WaitsForCapshot).
public static class HudAttention
{
    public enum Focus { Calm, Pressure, Critical }
    public enum Priority { Low, Normal, High, Urgent }

    public const float HurtSeconds = 1.5f;
    public const float LowHealth = 0.3f;
    public const float LowWaitSeconds = 6f;
    public const float NormalWaitSeconds = 4f;
    public const int MaxHeld = 4;

    public static Focus FocusFor(bool downed, float healthFraction, float secondsSinceHurt, bool capshotShowing)
    {
        if (downed) return Focus.Critical;
        if (secondsSinceHurt < HurtSeconds || capshotShowing || (healthFraction > 0f && healthFraction <= LowHealth))
            return Focus.Pressure;
        return Focus.Calm;
    }

    public static bool CanShow(Priority priority, Focus focus)
    {
        switch (priority)
        {
            case Priority.Low: return focus == Focus.Calm;
            case Priority.Normal: return focus != Focus.Critical;
            default: return true;
        }
    }

    // Waited too long to still be worth showing (kept ones never are)
    public static bool Stale(Priority priority, float waited, bool keep)
    {
        if (keep) return false;
        if (priority == Priority.Low) return waited > LowWaitSeconds;
        if (priority == Priority.Normal) return waited > NormalWaitSeconds;
        return false;
    }

    // A new callout while another is up: true to replace it, false to wait behind it
    public static bool Replaces(Priority incoming, Priority showing) => incoming >= showing;

    // A kill's own callout (streak, multi-kill, first blood, shutdown, payback) follows the Capshot
    // stamp instead of landing on top of it: it waits while the stamp holds, for at most
    // CapshotLeadSeconds (a chain of Capshots keeps the stamp up), and shows as the stamp fades
    public const float CapshotLeadSeconds = 1.6f;
    public static bool WaitsForCapshot(bool stampHolding, float waited) => stampHolding && waited < CapshotLeadSeconds;

    // The message popup's kinds on this scale
    public static Priority Of(PopupQueue.Kind kind)
    {
        switch (kind)
        {
            case PopupQueue.Kind.Urgent: return Priority.Urgent;
            case PopupQueue.Kind.Info: return Priority.Normal;
            default: return Priority.Low;
        }
    }
}

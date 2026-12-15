using System.Collections.Generic;

// The order of the messages in the one popup under the callouts (Manager.ShowMessage), so one never
// silently wipes out another that matters more:
//  - Urgent (CONNECTION LOST, YOU'RE THE HOST NOW) shows at once and clears everything waiting.
//  - Info (YOU ARE ON BLUE TEAM, YOU'RE STUCK!, FIGHT!) waits its turn, but cuts an XP message short.
//  - Xp (+100 XP KILL) replaces an XP message showing or waiting (the newest is the one that counts),
//    and waits behind info.
//  - Tip (first-match and facility tutorials) queues like info and stays up long enough to read; info
//    cuts it short, and it is shown again in full after.
//  - Minor (a squadmate shared scrap, WEAPON ENERGY REFILLED) queues like info but is low priority on the
//    shared HUD scale (HudAttention), so it waits out a fight or drops.
// The same text as the one showing or one waiting is dropped. Pure logic, so the EditMode tests can
// check it, with how long each message stays up (HoldSeconds); the Manager does the showing.
public sealed class PopupQueue
{
    public enum Kind { Xp, Info, Urgent, Tip, Minor }

    public struct Popup
    {
        public string text;
        public Kind kind;
    }

    public const int MaxWaiting = 3;

    private readonly List<Popup> waiting = new List<Popup>();
    private bool showing;
    private Popup current;

    public bool Showing => showing;
    public Popup Current => current;
    public int Waiting => waiting.Count;

    // A new message. True if it should show now (it's the new Current); false if it waits or was dropped.
    public bool Push(Popup popup)
    {
        if (showing && current.text == popup.text) return false;
        foreach (Popup w in waiting) if (w.text == popup.text) return false;

        if (popup.kind == Kind.Urgent)
        {
            waiting.Clear();
            return Show(popup);
        }
        if (!showing) return Show(popup);

        if (popup.kind == Kind.Xp)
        {
            if (current.kind == Kind.Xp) return Show(popup);
            // Behind the info showing: only the newest XP message waits
            waiting.RemoveAll(w => w.kind == Kind.Xp);
            Add(popup);
            return false;
        }

        // Info cuts an XP message or a tip short (shown again after, if nothing newer came); a tip
        // only cuts an XP message short
        if (current.kind == Kind.Xp || (current.kind == Kind.Tip && popup.kind == Kind.Info))
        {
            if (current.kind == Kind.Xp) waiting.RemoveAll(w => w.kind == Kind.Xp);
            waiting.Insert(0, current);
            return Show(popup);
        }
        // Behind other info, ahead of any XP waiting
        int at = waiting.FindIndex(w => w.kind == Kind.Xp);
        if (at < 0) Add(popup);
        else waiting.Insert(at, popup);
        Trim();
        return false;
    }

    // Seconds a message stays up before it fades: XP briefly, info and tips long enough to read
    // (by word count, markup ignored), shorter for info while others are waiting
    public static float HoldSeconds(string text, Kind kind, bool othersWaiting)
    {
        float quick = othersWaiting ? 1f : 1.5f;
        if (kind == Kind.Xp || string.IsNullOrEmpty(text)) return quick;
        int words = 0;
        bool inWord = false, inTag = false;
        foreach (char c in text)
        {
            if (c == '<') inTag = true;
            else if (c == '>') { inTag = false; continue; }
            if (inTag) continue;
            bool letter = char.IsLetterOrDigit(c);
            if (letter && !inWord) words++;
            inWord = letter;
        }
        float reading = 0.8f + words * 0.3f;
        if (kind == Kind.Tip) return reading < 4f ? 4f : reading > 9f ? 9f : reading;
        float most = othersWaiting ? 3f : 5f;
        return reading < quick ? quick : reading > most ? most : reading;
    }

    // The message showing has finished. True with the next one to show, if any.
    public bool Next(out Popup next)
    {
        showing = false;
        if (waiting.Count == 0)
        {
            next = default;
            return false;
        }
        next = waiting[0];
        waiting.RemoveAt(0);
        Show(next);
        return true;
    }

    public void Clear()
    {
        waiting.Clear();
        showing = false;
    }

    private bool Show(Popup popup)
    {
        current = popup;
        showing = true;
        return true;
    }

    private void Add(Popup popup)
    {
        waiting.Add(popup);
        Trim();
    }

    // Too many waiting: the oldest goes
    private void Trim()
    {
        while (waiting.Count > MaxWaiting) waiting.RemoveAt(0);
    }
}

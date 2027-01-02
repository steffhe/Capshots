using UnityEngine;

// The lobby drones' hand gestures (DroneHands.Perform): a wave on arriving, each at its own moment, something cheerful
// on readying up, the one a player picks (EmoteWheel), an answer to somebody else's and one now and then while they wait.
// The others look round at whoever does something (DroneCompany). Stops at a shot, a launch or a close-up. Local looks
// only; which one comes next follows from who the drone is, so only a picked one is sent (as a pose, LobbyRoom).
public partial class LobbyShowcase
{
    private static readonly HandVariants.Gesture[] readyGestures =
        { HandVariants.Gesture.ThumbsUp, HandVariants.Gesture.Salute, HandVariants.Gesture.DoubleThumbs, HandVariants.Gesture.FingerGun };

    private sealed class GestureState
    {
        public int actor = -1, count;
        public bool ready;
        public float arrived, cheered, next;
    }

    private float gesturePreviewUntil = -1f;

    private readonly DroneCompany company = new DroneCompany(LobbyShowcaseRules.PageSize);
    private readonly GestureState[] gestures = new GestureState[LobbyShowcaseRules.PageSize];

    // Drones that arrive together don't wave as one: each place has its own turn, out of row order, and each
    // drone is a little early or late on it
    private static float WaveDelay(int index, int actor) =>
        index * 7 % LobbyShowcaseRules.PageSize * .28f + HandVariants.Seed(actor, 13, 0) % 100 * .002f;

    private void UpdateGestures(Slot slot, int index, float now, float dt, bool stopped)
    {
        if (slot.head != null && slot.shell != null)
        {
            company.Stand(index, slot.head, slot.shell, slot.displayHome.x, stopped || (slot.hands != null && slot.hands.Performing));
            slot.head.localRotation = company.Turn(index, slot.headRotation, stopped, now, dt);
        }
        else company.Leave(index);
        GestureState state = gestures[index] ?? (gestures[index] = new GestureState());
        bool arrived = state.actor != slot.actor || state.arrived != slot.arrived;
        bool readied = !arrived && slot.ready && !state.ready, cheered = !arrived && state.cheered != slot.cheerAt && now - slot.cheerAt < .5f;
        if (arrived) state.count = 0;
        state.actor = slot.actor;
        state.arrived = slot.arrived;
        state.ready = slot.ready;
        state.cheered = slot.cheerAt;
        if (arrived || readied) company.Notice(index, 1.6f, now);
        if (slot.hands == null) return;
        if (arrived) state.next = now + ArrivalDuration + .2f + WaveDelay(index, slot.actor);
        if (slot.local && now < gesturePreviewUntil) return;
        if (stopped || (now - slot.shotAt < 1.5f && slot.cheerAt <= slot.shotAt))
        {
            slot.hands.StopGesture();
            state.next = Mathf.Max(state.next, now + 3f);
            return;
        }
        bool answers = company.TakeReply(index, now, out HandVariants.Gesture answer, out int answerSeed);
        if (!readied && !cheered && !answers && now < state.next) return;
        bool picked = cheered && slot.emote >= 0;
        answers &= !readied && !cheered;
        int seed = picked ? slot.emoteSeed : answers ? answerSeed : slot.actor * 31 + state.count;
        HandVariants.Gesture gesture = picked ? (HandVariants.Gesture)slot.emote : answers ? answer : readied ? readyGestures[(seed & 0x7fffffff) % readyGestures.Length]
            : arrived || state.count == 0 && !cheered ? HandVariants.Gesture.Wave : HandVariants.GestureAt(slot.actor, state.count);
        slot.hands.Perform(gesture, seed, slot.head);
        // The round of waves on arriving is enough by itself; of their own later ones about half get an answer
        company.Played(index, gesture, seed, picked || (!answers && !readied && state.count > 0 && HandVariants.Seed(slot.actor, 14, state.count) % 2 == 0), now);
        state.count++;
        state.next = now + HandMoves.CelebrateTime + 7f + HandVariants.Seed(slot.actor, 12, state.count) % 8;
    }
}

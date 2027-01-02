using UnityEngine;

// The lobby drones' hand gestures (DroneHands.Perform): a wave on arriving, something cheerful on readying up or
// cheering, and one now and then while they wait. Stops at a shot, a launch or a close-up. Local looks only;
// which one comes next follows from who the drone is, so nothing is sent.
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

    private readonly GestureState[] gestures = new GestureState[LobbyShowcaseRules.PageSize];

    private void UpdateGestures(Slot slot, int index, float now, bool stopped)
    {
        GestureState state = gestures[index] ?? (gestures[index] = new GestureState());
        bool arrived = state.actor != slot.actor || state.arrived != slot.arrived;
        bool readied = !arrived && slot.ready && !state.ready, cheered = !arrived && state.cheered != slot.cheerAt && now - slot.cheerAt < .5f;
        if (arrived) state.count = 0;
        state.actor = slot.actor;
        state.arrived = slot.arrived;
        state.ready = slot.ready;
        state.cheered = slot.cheerAt;
        if (slot.hands == null) return;
        if (arrived) state.next = now + ArrivalDuration + .2f;
        if (stopped || now - slot.shotAt < 1.5f)
        {
            slot.hands.StopGesture();
            state.next = Mathf.Max(state.next, now + 3f);
            return;
        }
        if (!readied && !cheered && now < state.next) return;
        int seed = slot.actor * 31 + state.count;
        HandVariants.Gesture gesture = readied ? readyGestures[(seed & 0x7fffffff) % readyGestures.Length]
            : arrived || state.count == 0 && !cheered ? HandVariants.Gesture.Wave : HandVariants.GestureAt(slot.actor, state.count);
        slot.hands.Perform(gesture, seed, slot.head);
        state.count++;
        state.next = now + HandMoves.CelebrateTime + 7f + HandVariants.Seed(slot.actor, 12, state.count) % 8;
    }
}

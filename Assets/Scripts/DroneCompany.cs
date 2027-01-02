using UnityEngine;

// Drones that stand together (LobbyShowcase, AwardStage) notice each other: heads and eyes turn to whoever plays a
// gesture, readies up or arrives, the nearest one answers a gesture meant for somebody (a wave, a fist bump), and a
// round of rock paper scissors has a winner. The stage says who stands where and what they play, and plays the
// answers it is given. Looks only, on the menus' clock, never in a match.
public sealed class DroneCompany
{
    private const float MaxYaw = 38f, MaxPitch = 8f, BodyShare = 0.3f;

    private sealed class Member
    {
        public bool here, busy;
        public Transform head;
        public DroneBody shell;
        public float x;
        // Whose head it looks at, from and until when
        public Transform target;
        public float from, until;
        public Vector2 turn, speed;
        // The answer it owes
        public int reply = -1, replySeed;
        public float replyAt;
    }

    private readonly Member[] members;
    // The round being decided: who won, who lost, and when it shows
    private DroneBody winner, loser;
    private float verdictAt = -1f;

    public DroneCompany(int places)
    {
        members = new Member[places];
        for (int i = 0; i < places; i++) members[i] = new Member();
    }

    // Every frame. x: its place in the row. busy: playing a gesture, so it can't answer one.
    public void Stand(int index, Transform head, DroneBody shell, float x, bool busy)
    {
        Member member = members[index];
        member.here = head != null && shell != null;
        member.head = head;
        member.shell = shell;
        member.x = x;
        member.busy = busy;
    }

    public void Leave(int index)
    {
        Member member = members[index];
        member.here = false;
        member.head = null;
        member.shell = null;
        member.target = null;
        member.reply = -1;
        member.turn = member.speed = Vector2.zero;
    }

    // Everyone else looks round at this one, each a moment apart
    public void Notice(int index, float seconds, float now)
    {
        if (!members[index].here) return;
        for (int i = 0; i < members.Length; i++)
            if (i != index && members[i].here) Look(members[i], members[index].head, now + Random.Range(0.1f, 0.5f), seconds + Random.Range(0f, 0.5f));
    }

    private static void Look(Member member, Transform at, float from, float seconds)
    {
        member.target = at;
        member.from = from;
        member.until = from + seconds;
    }

    // This one plays a gesture. answered: somebody may answer it (never true for an answer, or they'd go on for ever).
    public void Played(int index, HandVariants.Gesture gesture, int seed, bool answered, float now)
    {
        Member by = members[index];
        by.reply = -1;
        by.busy = true;
        Notice(index, HandMoves.CelebrateTime, now);
        if (!answered || !by.here || !HandVariants.Answer(gesture, out HandVariants.Gesture reply, out float delay)) return;
        // The nearest free one; between two as near, the seed decides
        int best = -1;
        float nearest = float.MaxValue;
        for (int i = 0; i < members.Length; i++)
        {
            Member other = members[i];
            if (i == index || !other.here || other.busy || other.reply >= 0) continue;
            float distance = Mathf.Abs(other.x - by.x) + ((other.x > by.x) == ((seed & 1) == 0) ? 0f : 0.1f);
            if (distance >= nearest) continue;
            nearest = distance;
            best = i;
        }
        if (best < 0) return;
        Member answer = members[best];
        answer.reply = (int)reply;
        answer.replySeed = gesture == HandVariants.Gesture.RockPaperScissors ? HandVariants.AnswerThrow(seed) : seed + 1;
        answer.replyAt = now + delay;
        Look(answer, by.head, now, HandMoves.CelebrateTime + delay);
        Look(by, answer.head, now + 0.25f, HandMoves.CelebrateTime + delay);
        if (gesture != HandVariants.Gesture.RockPaperScissors) return;
        int result = HandVariants.Beats(seed, answer.replySeed);
        if (result == 0) return;
        winner = result > 0 ? by.shell : answer.shell;
        loser = result > 0 ? answer.shell : by.shell;
        verdictAt = now + delay + HandMoves.CelebrateTime * 0.66f;
    }

    // The answer this one owes, once it's time. The stage plays it, or not if it has something better to do.
    public bool TakeReply(int index, float now, out HandVariants.Gesture gesture, out int seed)
    {
        Member member = members[index];
        gesture = (HandVariants.Gesture)Mathf.Max(0, member.reply);
        seed = member.replySeed;
        if (member.reply < 0 || now < member.replyAt) return false;
        member.reply = -1;
        return true;
    }

    // Once a frame: the faces after a round of rock paper scissors
    public void Tick(float now)
    {
        if (verdictAt < 0f || now < verdictAt) return;
        verdictAt = -1f;
        if (winner != null) winner.Celebrate(1.6f);
        if (loser != null) loser.LoseCap();
        winner = loser = null;
    }

    // The head's rotation for this frame, from its rest. still: looking ahead (reduced motion, a launch, a close-up).
    public Quaternion Turn(int index, Quaternion rest, bool still, float now, float dt)
    {
        Member member = members[index];
        if (!member.here || member.head.parent == null) return rest;
        if (still)
        {
            member.target = null;
            member.turn = member.speed = Vector2.zero;
            return rest;
        }
        Transform parent = member.head.parent;
        Vector3 ahead = rest * (Quaternion.Inverse(member.head.rotation) * member.shell.FaceForward);
        Vector2 want = Vector2.zero;
        if (member.target != null && now >= member.from && now < member.until)
        {
            Vector3 to = Quaternion.Inverse(parent.rotation) * (member.target.position - member.head.position);
            float yaw = Vector3.SignedAngle(new Vector3(ahead.x, 0f, ahead.z), new Vector3(to.x, 0f, to.z), Vector3.up);
            float pitch = Mathf.Atan2(to.y, new Vector2(to.x, to.z).magnitude) * Mathf.Rad2Deg;
            // The body does its share, and the eyes the rest
            want = new Vector2(Mathf.Clamp(yaw * 0.7f, -MaxYaw, MaxYaw), Mathf.Clamp(pitch, -MaxPitch, MaxPitch));
            member.shell.Attend(member.target, member.until);
        }
        member.turn.x = Mathf.SmoothDamp(member.turn.x, want.x, ref member.speed.x, 0.16f, 400f, dt);
        member.turn.y = Mathf.SmoothDamp(member.turn.y, want.y, ref member.speed.y, 0.16f, 400f, dt);
        if (member.turn.sqrMagnitude < 0.0001f) return rest;
        return Quaternion.AngleAxis(member.turn.x, Vector3.up) * Quaternion.AngleAxis(-member.turn.y, Vector3.Cross(Vector3.up, ahead)) * rest;
    }

    // How far the body turns along with the head, in degrees
    public float BodyYaw(int index) => members[index].turn.x * BodyShare;
}

using UnityEngine;

// How drone movement sounds (PlayerSounds) compete for voices in a busy match: which tier a drone's
// dash, thrust, landing and hover belong to by side, distance and cover, the AudioSource priority of
// each tier, and when a one-shot is too quiet at the listener to be worth starting. Pure, for EditMode tests.
public static class AudioMixRules
{
    // Highest first: what is about to hit you, then your own feedback, then the rest by distance
    public enum Tier { NearEnemy, Own, NearTeammate, DistantEnemy, DistantTeammate }

    public enum Voice { Dash, Movement, Hover }

    // Within this many metres a drone counts as nearby; cover makes it count as this much further away
    public const float NearDistance = 18f, CoverDistanceScale = 1.5f;
    // A one-shot quieter than this at the listener (volume times distance fade) is not started
    public const float MinAudibleLevel = .0015f;

    public static Tier Classify(bool own, bool enemy, float distance, bool obstructed)
    {
        if (own) return Tier.Own;
        bool near = distance * (obstructed ? CoverDistanceScale : 1f) <= NearDistance;
        return enemy ? (near ? Tier.NearEnemy : Tier.DistantEnemy) : (near ? Tier.NearTeammate : Tier.DistantTeammate);
    }

    // Unity AudioSource priority: lower is more important, 0 to 256
    public static int Priority(Tier tier, Voice voice)
    {
        int rank = (int)tier;
        switch (voice)
        {
            case Voice.Dash: return 40 + rank * 20;
            case Voice.Movement: return 64 + rank * 18;
            default: return 130 + rank * 17;
        }
    }

    public static bool Audible(float volume, float distanceGain) => volume * Mathf.Max(0f, distanceGain) >= MinAudibleLevel;
}

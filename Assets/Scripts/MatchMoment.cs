using UnityEngine;

// A map's closing spectacle in the backdrop (RocketLaunch, MeteorShower): it starts with StartAt seconds
// left on the match clock, or when a side reaches match point if that comes first, once a match. Worked out
// on every peer from the replicated clock and scores, so everyone sees it together and a late joiner comes
// in part-way; nothing is sent. Outbreak and the shooting range have none. Cosmetic, no colliders.
public abstract class MatchMoment : MonoBehaviour
{
    public const float StartAt = 52f;

    // Seconds since it started, negative before
    private float at = -1f;

    protected abstract float Length { get; }
    // Draws it as it is at a time from the start; dt since the last call
    protected abstract void Show(float at, float dt);
    // As before the match
    protected abstract void Clear();

    protected virtual void Update()
    {
        Manager match = Manager.Instance;
        if (match != null)
        {
            if (match.BeforeMatch)
            {
                if (at >= 0f) Clear();
                at = -1f;
            }
            else if (at < 0f && match.MomentDue(StartAt, out float into))
            {
                at = into;
                Show(at, 0f);
            }
        }
        if (at < 0f || at >= Length) return;
        at = Mathf.Min(at + Time.deltaTime, Length);
        Show(at, Time.deltaTime);
    }
}

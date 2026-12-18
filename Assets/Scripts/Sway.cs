using UnityEngine;

// The first-person gun trailing the view as it turns (on each gun form's prefab; Weapon sets isMine for the
// local player's gun, other guns hold still). Mouse movement arrives per frame, so it's taken as a rate
// (per 60 FPS frame) and the easing uses LookRules.Ease: the sway looks the same at any frame rate.
// Also brings the gun back after kicks (Weapon.KickModel) by easing towards its resting rotation.
// Steadiness (set each frame by Weapon from how far the sights are up) takes the sway away while aiming,
// so the sights stay on where shots go, and settles the gun back faster.
public class Sway : MonoBehaviour
{
    #region Variables

    public float intensity;
    public float smooth;

    private Quaternion originRotation;
    public bool isMine;
    // 0 at the hip to 1 with the sights fully up: how much of the sway is taken away
    public float Steadiness { get; set; }

    #endregion

    #region MonoBehaviour Callbacks
    private void Start()
    {
        originRotation = transform.localRotation;
    }
    private void Update()
    {
        UpdateSway();
    }
    #endregion

    #region Private Methods

    private void UpdateSway()
    {
        //Controls
        float dt = Time.deltaTime;
        Vector2 mouse = GameInput.MouseLookValue;
        // Counts this frame as counts per 60 FPS frame, so a faster frame rate doesn't shrink the sway
        if (dt > 0f) mouse *= 1f / (60f * Mathf.Max(dt, 0.001f));
        Vector2 look = mouse + GameInput.StickLookValue * 0.5f;
        float xMouse = look.x;
        // The gun trails the way the view actually turns
        float yMouse = GameSettings.InvertY ? -look.y : look.y;
        if (!isMine)
        {
            xMouse = 0;
            yMouse = 0;
        }

        float steady = Mathf.Clamp01(Steadiness);
        float amount = intensity * (1f - steady) * (GameSettings.ReducedMotion ? .3f : 1f);
        // Bound one-frame mouse spikes (e.g. pointer recapture) without altering Look input.
        Vector2 tilt = Vector2.ClampMagnitude(new Vector2(xMouse, yMouse) * amount, 5f * (1f - steady));
        Quaternion xadj = Quaternion.AngleAxis(-tilt.x, Vector3.up);
        Quaternion yadj = Quaternion.AngleAxis(tilt.y, Vector3.right);

        Quaternion targetRotation = originRotation * xadj * yadj;

        //Rotate toward target rotation
        transform.localRotation = Quaternion.Slerp(transform.localRotation, targetRotation, LookRules.Ease(LookRules.SwayRate(smooth, steady), dt));

    }

    #endregion
}

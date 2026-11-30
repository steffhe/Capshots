using UnityEngine;

// The local viewmodel trails the player's look. Weapon composes this with recoil so one motion
// cannot overwrite the other. A gun placed in a scene can still run sway on its own.
public class Sway : MonoBehaviour
{
    public float intensity;
    public float smooth;
    public bool isMine;

    private Quaternion originRotation;
    private Quaternion offset = Quaternion.identity;

    private void Start() => originRotation = transform.localRotation;

    private void Update() => transform.localRotation = originRotation * Sample(0f, Time.deltaTime);

    internal Quaternion Sample(float aim, float dt)
    {
        if (!isMine) return Quaternion.identity;
        Vector2 look = GameInput.MouseLookValue + GameInput.StickLookValue * 0.5f;
        float amount = intensity * Mathf.Lerp(1f, 0.12f, aim);
        float pitch = amount * (GameSettings.InvertY ? -look.y : look.y);
        Quaternion target = Quaternion.AngleAxis(-amount * look.x, Vector3.up) * Quaternion.AngleAxis(pitch, Vector3.right);
        offset = Quaternion.Slerp(offset, target, LookRules.Ease(smooth, dt));
        return offset;
    }
}

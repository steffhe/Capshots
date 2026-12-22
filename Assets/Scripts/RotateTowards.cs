using UnityEngine;
using UnityEngine.EventSystems;

// Aim the menu mount after MenuScenery fits the camera and before DroneHands poses the hands.
[DefaultExecutionOrder(-50)]
public class RotateTowards : MonoBehaviour
{
    public float moveSpeed = 1f;
    public GameObject plane;

    // How quickly it turns to a newly selected button (the mouse is followed at once)
    private const float GamepadTurnSpeed = 10f;

    private Quaternion restingRotation;
    private Rect fitRegion;
    private Bounds weapon;
    private bool measured;
    private int fitFrame = -1;

    private Matrix4x4 Mount(Quaternion rotation)
    {
        Matrix4x4 local = Matrix4x4.TRS(transform.localPosition, rotation, transform.localScale);
        return transform.parent == null ? local : transform.parent.localToWorldMatrix * local;
    }

    internal Matrix4x4 RestingMatrix => Mount(restingRotation);

    internal void BeginFit(Rect region)
    {
        fitFrame = Time.frameCount;
        fitRegion = region;
        measured = false;
    }

    internal void IncludeWeapon(Bounds bounds, Matrix4x4 mounted)
    {
        for (int i = 0; i < 8; i++)
        {
            Vector3 point = mounted.MultiplyPoint3x4(Corner(bounds, i));
            if (!measured) weapon = new Bounds(point, Vector3.zero);
            else weapon.Encapsulate(point);
            measured = true;
        }
    }

    private static Vector3 Corner(Bounds bounds, int i) => bounds.center + Vector3.Scale(bounds.extents,
        new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));

    private bool Fits(Camera camera, Quaternion rotation)
    {
        Matrix4x4 mount = Mount(rotation);
        for (int i = 0; i < 8; i++)
        {
            Vector3 point = camera.WorldToScreenPoint(mount.MultiplyPoint3x4(Corner(weapon, i)));
            if (point.z <= camera.nearClipPlane || !fitRegion.Contains((Vector2)point)) return false;
        }
        return true;
    }

    internal bool RestOutside(Camera camera) =>
        measured && fitFrame == Time.frameCount && !Fits(camera, restingRotation);

    internal void IncludeRestBounds(Matrix4x4 restToModel, ref Bounds local, ref bool found)
    {
        if (!measured) return;
        for (int i = 0; i < 8; i++)
        {
            Vector3 point = restToModel.MultiplyPoint3x4(Corner(weapon, i));
            if (!found) local = new Bounds(point, Vector3.zero);
            else local.Encapsulate(point);
            found = true;
        }
    }

    // Hold the camera still. Ease the weapon back toward rest only at panel edges.
    private void LimitAim(Camera camera)
    {
        if (!measured || fitFrame != Time.frameCount || Fits(camera, transform.localRotation)) return;
        Quaternion safe = restingRotation, outside = transform.localRotation;
        if (!Fits(camera, safe))
        {
            // A transient layout can lack a valid rest pose. Only use a tested alternative.
            safe = Quaternion.Inverse(transform.parent != null ? transform.parent.rotation : Quaternion.identity)
                * Quaternion.LookRotation(-camera.transform.forward, camera.transform.up);
            if (!Fits(camera, safe)) return;
        }
        for (int i = 0; i < 5; i++)
        {
            Quaternion mid = Quaternion.Slerp(safe, outside, .5f);
            if (Fits(camera, mid)) safe = mid;
            else outside = mid;
        }
        transform.localRotation = safe;
    }
    private Quaternion transitionFrom;
    private bool customizing;
    private float transitionAge = TransitionTime;
    private const float TransitionTime = 0.35f;
    private void Awake()
    {
        restingRotation = transform.localRotation;
        // Hide the old scene aiming helper, including in wide camera views.
        if (plane != null)
            foreach (Renderer renderer in plane.GetComponentsInChildren<Renderer>(true))
                renderer.enabled = false;
    }

    // The lobby owns the mount pose while it borrows the authored menu drone. Do not
    // compete with its aim, crouch or recoil by following the main-menu pointer as well.
    internal bool SuspendForLobby()
    {
        bool wasEnabled=enabled;
        enabled=false;
        transform.localRotation=restingRotation;
        return wasEnabled;
    }

    internal void ResumeFromLobby(bool wasEnabled)
    {
        transform.localRotation=restingRotation;
        transitionFrom=restingRotation;
        transitionAge=0f;
        customizing=MenuScenery.Turnable;
        enabled=wasEnabled;
    }

    private void LateUpdate()
    {
        if (customizing != MenuScenery.Turnable)
        {
            customizing = MenuScenery.Turnable;
            transitionFrom = transform.localRotation;
            transitionAge = 0f;
        }
        transitionAge = GameSettings.ReducedMotion ? TransitionTime : transitionAge + Time.unscaledDeltaTime;
        if (customizing)
        {
            transform.localRotation = BlendPose(restingRotation);
            return;
        }
        Camera camera = Camera.main;
        if (camera == null) return;

        UpdateAim(camera);
        LimitAim(camera);
    }

    private void UpdateAim(Camera camera)
    {
        Vector2 screenPoint;
        bool smooth = false;
        if (MenuNavigation.UsingGamepad && SelectedOnScreen(out screenPoint))
        {
            smooth = !GameSettings.ReducedMotion;
        }
        else
        {
            var mouse = UnityEngine.InputSystem.Mouse.current;
            var touch = UnityEngine.InputSystem.Touchscreen.current;
            screenPoint = mouse != null ? mouse.position.ReadValue() : Vector2.zero;
            if (mouse == null || Browser.LastPointerType == Browser.PointerTouch ||
                (touch != null && touch.press.isPressed) || !camera.pixelRect.Contains(screenPoint))
            {
                transform.localRotation = Quaternion.Slerp(transform.localRotation, restingRotation,
                    GameSettings.ReducedMotion ? 1f : 1f - Mathf.Exp(-Time.unscaledDeltaTime * GamepadTurnSpeed));
                return;
            }
        }

        // A fixed world plane can end up behind the camera as the menu zooms.
        // Keep the cursor target between the rendered camera and the mount.
        float depth = camera.WorldToScreenPoint(transform.position).z;
        if (depth <= camera.nearClipPlane) return;
        float aimDepth = Mathf.Lerp(camera.nearClipPlane, depth, .58f);
        Vector3 look = camera.ScreenToWorldPoint(new Vector3(screenPoint.x, screenPoint.y, aimDepth)) - transform.position;
        if (look.sqrMagnitude < 1e-6f) return;
        // Let the face and hat stay readable even with the pointer above the drone.
        Vector3 flat = Vector3.ProjectOnPlane(look, Vector3.up);
        if (flat.sqrMagnitude < 1e-6f) flat = Vector3.ProjectOnPlane(-camera.transform.forward, Vector3.up);
        look = flat + Vector3.up * Mathf.Clamp(look.y, -.65f * flat.magnitude, .36f * flat.magnitude);
        if (look.sqrMagnitude < 1e-6f) return;
        Quaternion target = Quaternion.LookRotation(look);
        if (transitionAge < TransitionTime)
        {
            Quaternion localTarget = transform.parent != null ? Quaternion.Inverse(transform.parent.rotation) * target : target;
            transform.localRotation = BlendPose(localTarget);
        }
        else transform.rotation = smooth
            ? Quaternion.Slerp(transform.rotation, target, 1f - Mathf.Exp(-Time.unscaledDeltaTime * GamepadTurnSpeed))
            : target;
    }

    private Quaternion BlendPose(Quaternion target)
    {
        return transitionAge >= TransitionTime ? target :
            Quaternion.Slerp(transitionFrom, target, Mathf.SmoothStep(0f, 1f, transitionAge / TransitionTime));
    }

    // Where on the screen the selected button's middle is, if a button is selected and showing
    private static bool SelectedOnScreen(out Vector2 point)
    {
        point = Vector2.zero;
        EventSystem events = EventSystem.current;
        GameObject selected = events != null ? events.currentSelectedGameObject : null;
        if (selected == null || !selected.activeInHierarchy) return false;
        RectTransform rect = selected.transform as RectTransform;
        if (rect == null) return false;
        Canvas canvas = rect.GetComponentInParent<Canvas>();
        Camera uiCamera = canvas != null && canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.rootCanvas.worldCamera : null;
        point = RectTransformUtility.WorldToScreenPoint(uiCamera, rect.TransformPoint(rect.rect.center));
        return true;
    }
}

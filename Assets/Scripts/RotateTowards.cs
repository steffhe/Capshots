using UnityEngine;
using UnityEngine.EventSystems;

// Turns this object (the main menu model's gun holder) to point at the mouse cursor: at the point
// under it on the given plane. With a controller it points at the menu button that's selected
// instead, turning smoothly from one to the next as the selection moves.
public class RotateTowards : MonoBehaviour
{
    public float moveSpeed = 1f;
    public GameObject plane;

    // How quickly it turns to a newly selected button (the mouse is followed at once)
    private const float GamepadTurnSpeed = 10f;

    private Quaternion restingRotation;
    private Quaternion transitionFrom;
    private bool customizing;
    private float transitionAge = TransitionTime;
    private const float TransitionTime = 0.35f;
    // The mesh's first normal, read once: Mesh.normals copies the array on every read
    private bool hasMeshNormal;
    private Vector3 meshNormal;

    private void Awake()
    {
        restingRotation = transform.localRotation;
        // The plane is a mathematical aiming reference, not scenery. Leave its transform
        // available for ray/plane intersection but never draw the helper in a wide camera.
        if (plane != null)
            foreach (Renderer renderer in plane.GetComponentsInChildren<Renderer>(true))
                renderer.enabled = false;
        MeshFilter filter = GetComponent<MeshFilter>();
        Mesh mesh = filter != null ? filter.sharedMesh : null;
        if (mesh != null && mesh.vertexCount > 0 && mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Normal))
        {
            meshNormal = mesh.normals[0];
            hasMeshNormal = true;
        }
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

    void Update()
    {
        if (customizing != MenuScenery.Turnable)
        {
            customizing = MenuScenery.Turnable;
            transitionFrom = transform.localRotation;
            transitionAge = 0f;
        }
        transitionAge += Time.unscaledDeltaTime;
        if (customizing)
        {
            transform.localRotation = BlendPose(restingRotation);
            return;
        }
        if (Camera.main == null || plane == null) return;

        Vector2 screenPoint;
        bool smooth = false;
        if (MenuNavigation.UsingGamepad && SelectedOnScreen(out screenPoint))
        {
            smooth = true;
        }
        else
        {
            if (UnityEngine.InputSystem.Mouse.current == null) return;
            screenPoint = UnityEngine.InputSystem.Mouse.current.position.ReadValue();
        }

        Ray cameraRay = Camera.main.ScreenPointToRay(screenPoint);

        Vector3 normal = hasMeshNormal ? transform.TransformDirection(meshNormal) : plane.transform.position;

        Plane groundPlane = new Plane(normal, plane.transform.position);
        float rayLength;

        if (groundPlane.Raycast(cameraRay, out rayLength))
        {
            Vector3 pointToLook = cameraRay.GetPoint(rayLength);
            Debug.DrawLine(cameraRay.origin, pointToLook, Color.cyan);

            Vector3 look = pointToLook - transform.position;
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

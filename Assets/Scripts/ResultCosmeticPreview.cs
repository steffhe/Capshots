using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// One offscreen render per inspected cosmetic. The results screen owns the reusable texture.
internal sealed class ResultCosmeticPreview : MonoBehaviour
{
    private static readonly Vector3 Studio = new Vector3(0f, 3200f, 0f);
    private GameObject rig;
    private Camera camera;
    private RenderTexture texture;

    internal Texture Draw(int hat, int face, int skin = 0)
    {
        if (rig != null)
        {
            rig.SetActive(false);
            Destroy(rig);
        }

        rig = new GameObject("Result Cosmetic Studio");
        rig.transform.position = Studio;
        Transform head = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform;
        head.SetParent(rig.transform, false);
        head.localPosition = Vector3.up * 0.33f;
        head.localScale = Vector3.one * 0.68f;
        Destroy(head.GetComponent<Collider>());
        Transform body = GameObject.CreatePrimitive(PrimitiveType.Capsule).transform;
        body.SetParent(rig.transform, false);
        body.localScale = new Vector3(0.85f, 0.42f, 0.85f);
        Destroy(body.GetComponent<Collider>());
        DroneBody.Dress(body, head, PlayerCap.LogoColor, false, false, face, skin);
        PlayerCap.Attach(head, PlayerCap.LogoColor, false, hat);

        Light light = new GameObject("Preview Light").AddComponent<Light>();
        light.transform.SetParent(rig.transform, false);
        light.transform.localPosition = new Vector3(-0.75f, 1.5f, 1.45f);
        light.range = 4f;
        light.intensity = 8f;
        light.shadows = LightShadows.None;

        if (texture == null)
        {
            texture = new RenderTexture(224, 140, 24) { name = "Unlocked Cosmetic", antiAliasing = 1 };
            texture.Create();
        }

        Camera view = new GameObject("Cosmetic Camera").AddComponent<Camera>();
        view.enabled = false;
        view.transform.SetParent(rig.transform, false);
        view.transform.localPosition = new Vector3(0.81f, 0.66f, 2.15f);
        view.transform.LookAt(Studio + Vector3.up * 0.4f);
        view.orthographic = true;
        view.orthographicSize = 0.75f;
        view.nearClipPlane = 0.05f;
        view.farClipPlane = 6f;
        view.clearFlags = CameraClearFlags.SolidColor;
        view.backgroundColor = new Color(0.035f, 0.07f, 0.13f);
        view.useOcclusionCulling = false;
        view.GetUniversalAdditionalCameraData().renderPostProcessing = false;
        camera = view;
        StartCoroutine(DrawAtEndOfFrame(view));
        return texture;
    }

    private System.Collections.IEnumerator DrawAtEndOfFrame(Camera view)
    {
        // Reward animations finish during Update. Submit outside the main camera's render callbacks.
        yield return null;
        if (view != null && view == camera)
        {
            var request = new UniversalRenderPipeline.SingleCameraRequest { destination = texture };
            if (RenderPipeline.SupportsRenderRequest(view, request))
                RenderPipeline.SubmitRenderRequest(view, request);
            if (rig != null) rig.SetActive(false);
        }
    }

    private void OnDestroy()
    {
        if (rig != null) Destroy(rig);
        if (texture == null) return;
        texture.Release();
        Destroy(texture);
    }
}

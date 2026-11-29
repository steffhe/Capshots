using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

// Reconstructs a kill with a first-person camera and a cosmetic victim. Live simulation keeps running.
internal sealed class KillReplayView : MonoBehaviour
{
    private KillReplayClip clip;
    private Transform victim, gunModel;
    private DroneBody victimBody;
    private Camera replayCamera;
    private Gun gun;
    private PlayerSounds gunSounds;
    private AudioSource blastSound;
    private LineRenderer beam;
    private Transform blast;
    private RectTransform overlay;
    private float startedAt;
    private bool final, impactPlayed;

    public static KillReplayView Create(Transform parent, Transform canvas, Camera template, KillReplayClip clip,
        bool final, string killerName, Color victimColor, bool teamMode, int hat, int face, string playerPrefab)
    {
        var view = new GameObject("Kill Replay").AddComponent<KillReplayView>();
        view.transform.SetParent(parent, false);
        view.clip = clip;
        view.final = final;
        view.startedAt = Time.unscaledTime;
        view.BuildCamera(template);
        view.BuildVictim(victimColor, teamMode, hat, face);
        view.BuildGun(playerPrefab);
        view.BuildOverlay(canvas, killerName);
        view.Draw(0f);
        return view;
    }

    private void BuildCamera(Camera template)
    {
        replayCamera = gameObject.AddComponent<Camera>();
        if (template != null)
        {
            replayCamera.CopyFrom(template);
            var source = template.GetUniversalAdditionalCameraData();
            var data = replayCamera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = source.renderPostProcessing;
            data.antialiasing = source.antialiasing;
        }

        // Draw over the existing camera, which still owns the audio listener.
        replayCamera.depth += 20f;
        replayCamera.clearFlags = CameraClearFlags.Skybox;
        replayCamera.nearClipPlane = 0.025f;
        replayCamera.fieldOfView = GameSettings.Fov;
        replayCamera.cullingMask &= ~((1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer) |
            (1 << Layers.Gun) | (1 << Layers.LocalGun) | (1 << Layers.Hitbox) | (1 << Layers.Ragdoll));
        replayCamera.cullingMask |= 1; // Replay models use the default layer.
        replayCamera.enabled = true;
    }

    private void BuildVictim(Color color, bool teamMode, int hat, int face)
    {
        victim = new GameObject("Replay Victim").transform;
        victim.SetParent(transform, false);

        Transform body = Primitive(PrimitiveType.Capsule, "Body", victim);
        body.localPosition = new Vector3(0f, -0.34f, 0f);
        body.localScale = new Vector3(1f, 0.61387f, 1f);
        Transform head = Primitive(PrimitiveType.Sphere, "Head", body);
        head.localPosition = new Vector3(0f, 1.4498f, 0f);
        head.localScale = new Vector3(0.70853f, 1.1542f, 0.70853f);
        victimBody = DroneBody.Dress(body, head, color, teamMode, false, face);
        victimBody.showSparks = false;
        PlayerCap.Attach(head, color, false, hat);
    }

    private void BuildGun(string playerPrefab)
    {
        GameObject prefab = Resources.Load<GameObject>(playerPrefab);
        Weapon weapon = prefab != null ? prefab.GetComponent<Weapon>() : null;
        if (weapon != null && weapon.loadout != null && clip.GunForm >= 0 && clip.GunForm < weapon.loadout.Length)
            gun = weapon.loadout[clip.GunForm];

        if (gun != null && gun.prefab != null)
        {
            GameObject model = Instantiate(gun.prefab, transform, false);
            gunModel = model.transform;
            gunModel.localPosition = new Vector3(0.23f, -0.24f, 0.49f);
            GunModel.Build(model, gun);
            foreach (Transform part in model.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = 0;
            foreach (Collider collider in model.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            foreach (Sway sway in model.GetComponentsInChildren<Sway>(true)) sway.enabled = false;
            foreach (LineRenderer line in model.GetComponentsInChildren<LineRenderer>(true)) line.enabled = false;
        }

        if (clip.Grenade)
        {
            blastSound = gameObject.AddComponent<AudioSource>();
            blastSound.spatialBlend = 0f;
            blast = Primitive(PrimitiveType.Sphere, "Replay Blast", transform);
            var renderer = blast.GetComponent<Renderer>();
            renderer.sharedMaterial = DroneBody.GlowMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            blast.gameObject.SetActive(false);
        }
        else
        {
            if (gun != null) gunSounds = gameObject.AddComponent<PlayerSounds>();
            beam = new GameObject("Replay Shot").AddComponent<LineRenderer>();
            beam.transform.SetParent(transform, false);
            beam.sharedMaterial = DroneBody.GlowMaterial;
            beam.positionCount = 2;
            beam.widthMultiplier = 0.035f;
            beam.shadowCastingMode = ShadowCastingMode.Off;
            beam.enabled = false;
        }
    }

    private void BuildOverlay(Transform canvas, string killerName)
    {
        Image strip = UITheme.NewImage("Kill Replay", canvas, new Color(0.025f, 0.035f, 0.055f, 0.9f), 8f);
        strip.raycastTarget = false;
        overlay = strip.rectTransform;
        overlay.anchorMin = overlay.anchorMax = overlay.pivot = new Vector2(0.5f, 0f);
        overlay.anchoredPosition = new Vector2(0f, 62f);
        overlay.sizeDelta = new Vector2(540f, final ? 58f : 80f);

        Text title = UITheme.NewText("Replay Title", overlay, 24, UITheme.TextColor, TextAnchor.MiddleCenter);
        UITheme.Stretch(title.rectTransform);
        title.rectTransform.offsetMin = new Vector2(10f, final ? 0f : 24f);
        title.rectTransform.offsetMax = new Vector2(-10f, 0f);
        title.supportRichText = false;
        title.text = (final ? "FINAL KILL" : "KILLCAM") + "  ·  " + (string.IsNullOrEmpty(killerName) ? "KILLER" : killerName);

        if (final) return;
        Text skip = UITheme.NewText("Skip Hint", overlay, 17, UITheme.MutedText, TextAnchor.MiddleCenter);
        skip.rectTransform.anchorMin = Vector2.zero;
        skip.rectTransform.anchorMax = Vector2.right;
        skip.rectTransform.offsetMin = new Vector2(10f, 2f);
        skip.rectTransform.offsetMax = new Vector2(-10f, 28f);
        skip.text = "PRESS JUMP TO SKIP";
    }

    private static Transform Primitive(PrimitiveType type, string name, Transform parent)
    {
        GameObject obj = GameObject.CreatePrimitive(type);
        obj.name = name;
        obj.GetComponent<Collider>().enabled = false;
        obj.transform.SetParent(parent, false);
        return obj.transform;
    }

    private void Update()
    {
        float elapsed = Time.unscaledTime - startedAt;
        if (!final && (elapsed >= KillReplayClip.Duration || (elapsed > 0.2f && GameInput.Pressed(GameInput.Jump))))
        {
            Close();
            return;
        }
        if (final && elapsed > KillReplayClip.SlowMotionStart)
        {
            elapsed = KillReplayClip.SlowMotionStart +
                (elapsed - KillReplayClip.SlowMotionStart) * KillReplayClip.SlowMotionSpeed;
        }
        Draw(elapsed);
    }

    private void Draw(float elapsed)
    {
        float frame = Mathf.Clamp01(elapsed / KillReplayClip.LeadIn) * (KillReplayClip.FrameCount - 1);
        int first = Mathf.Min(Mathf.FloorToInt(frame), KillReplayClip.FrameCount - 2);
        int offset = first * 3;
        float blend = frame - first;
        Vector3 fromAngles = clip.Frames[offset + 2];
        Vector3 toAngles = clip.Frames[offset + 5];
        Vector3 eye = Vector3.Lerp(clip.Frames[offset], clip.Frames[offset + 3], blend);
        Quaternion aim = Quaternion.Euler(-Mathf.LerpAngle(fromAngles.x, toAngles.x, blend),
            Mathf.LerpAngle(fromAngles.y, toAngles.y, blend), 0f);
        transform.SetPositionAndRotation(eye, aim);
        float zoom = gun != null && gun.scopeFov > 0f ? gun.scopeFov : GameSettings.Fov * Player.AimFovMultiplier;
        float aimBlend = Mathf.Lerp(fromAngles.x > 180f ? 1f : 0f, toAngles.x > 180f ? 1f : 0f, blend);
        replayCamera.fieldOfView = Mathf.Lerp(GameSettings.Fov, zoom, aimBlend);
        if (gunModel != null)
        {
            gunModel.localPosition = Vector3.Lerp(new Vector3(0.23f, -0.24f, 0.49f), new Vector3(0.07f, -0.23f, 0.49f), aimBlend);
            gunModel.gameObject.SetActive(gun.scopeFov <= 0f || aimBlend < 0.95f);
        }

        float victimYaw = Mathf.LerpAngle(fromAngles.z, toAngles.z, blend);
        bool crouched = (blend < 0.5f ? fromAngles.z : toAngles.z) >= 360f;
        float aftermath = Mathf.Clamp01((elapsed - KillReplayClip.LeadIn) / KillReplayClip.Aftermath);
        victim.SetPositionAndRotation(Vector3.Lerp(clip.Frames[offset + 1], clip.Frames[offset + 4], blend) -
            Vector3.up * (0.45f * aftermath), Quaternion.Euler(0f, victimYaw, 38f * aftermath));
        victim.localScale = new Vector3(1f, crouched ? 0.7f : 1f, 1f);

        if (elapsed >= KillReplayClip.LeadIn && !impactPlayed)
        {
            impactPlayed = true;
            victimBody.Hit();
            if (clip.Grenade)
            {
                blast.position = clip.Impact;
                blastSound.PlayOneShot(PlasmaSounds.Boom, 0.13f);
            }
            else
            {
                beam.SetPosition(0, transform.TransformPoint(new Vector3(0.19f, -0.2f, 0.9f)));
                beam.SetPosition(1, clip.Impact);
                if (gunSounds != null) gunSounds.PlayShot(gun);
            }
        }

        if (beam != null) beam.enabled = impactPlayed && aftermath < 0.22f;
        if (blast != null)
        {
            blast.gameObject.SetActive(impactPlayed && aftermath < 0.4f);
            blast.localScale = Vector3.one * (0.2f + 7f * aftermath);
        }
        if (gunModel != null)
            gunModel.localRotation = Quaternion.Euler(-7f * (impactPlayed ? Mathf.Max(0f, 1f - aftermath * 3f) : 0f), 0f, 0f);
    }

    public void Close()
    {
        if (overlay != null) overlay.gameObject.SetActive(false);
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        if (overlay != null) Destroy(overlay.gameObject);
    }
}

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

// Reconstructs a kill with a first-person camera and a cosmetic victim. Live simulation keeps running.
internal sealed class KillReplayView : MonoBehaviour
{
    private KillReplayClip clip;
    private Transform victim, gunModel, victimGun, victimCap;
    private Vector3 capStart, deathDirection;
    private Quaternion capRotation;
    private DroneBody victimBody;
    private Camera replayCamera;
    private Gun gun;
    private Gun[] forms;
    private PlayerSounds gunSounds;
    private AudioSource blastSound;
    private readonly List<ReplayBeam> beams = new List<ReplayBeam>();
    private int nextShot;
    private float killerRecoilAt = -1f, victimRecoilAt = -1f;

    private struct ReplayBeam
    {
        public LineRenderer Line;
        public float Until;
    }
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
        victimCap = PlayerCap.Attach(head, color, false, hat).transform;
    }

    private void BuildGun(string playerPrefab)
    {
        GameObject prefab = Resources.Load<GameObject>(playerPrefab);
        Weapon weapon = prefab != null ? prefab.GetComponent<Weapon>() : null;
        forms = weapon != null ? weapon.loadout : null;
        gun = Form(clip.GunForm);
        gunModel = BuildGunModel(gun, transform);
        victimGun = BuildGunModel(Form(clip.VictimGunForm), victim);
        if (victimGun != null) victimGun.localPosition = new Vector3(-0.03f, 0.2f, 0.35f);
        if (clip.Shots.Length > 0) gunSounds = gameObject.AddComponent<PlayerSounds>();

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
    }

    private Gun Form(int index) => forms != null && index >= 0 && index < forms.Length ? forms[index] : null;

    private Transform BuildGunModel(Gun form, Transform parent)
    {
        if (form == null || form.prefab == null) return null;

        GameObject model = Instantiate(form.prefab, parent, false);
        GunModel.Build(model, form);
        foreach (Transform part in model.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = 0;
        foreach (Collider collider in model.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
        foreach (Sway sway in model.GetComponentsInChildren<Sway>(true)) sway.enabled = false;
        foreach (LineRenderer line in model.GetComponentsInChildren<LineRenderer>(true)) line.enabled = false;
        return model.transform;
    }

    private void PlayShots(float elapsed)
    {
        for (int i = 0; i < beams.Count; i++)
        {
            ReplayBeam beam = beams[i];
            if (beam.Line.enabled && elapsed >= beam.Until) beam.Line.enabled = false;
        }

        float clipTick = elapsed * (KillReplayClip.WindowTicks / KillReplayClip.LeadIn);
        while (nextShot < clip.Shots.Length && KillReplayClip.ShotTick(clip.Shots[nextShot]) <= clipTick)
        {
            Vector4 shot = clip.Shots[nextShot++];
            bool fromVictim = KillReplayClip.VictimShot(shot);
            if (fromVictim) victimRecoilAt = elapsed;
            else killerRecoilAt = elapsed;

            Vector3 muzzle = fromVictim
                ? victim.TransformPoint(new Vector3(-0.03f, 0.2f, 0.7f))
                : transform.TransformPoint(new Vector3(0.19f, -0.2f, 0.9f));
            DrawBeam(muzzle, new Vector3(shot.x, shot.y, shot.z), elapsed);
            if (gunSounds != null) gunSounds.PlayShot(Form(KillReplayClip.ShotForm(shot)));
        }
    }

    private void DrawBeam(Vector3 start, Vector3 end, float elapsed)
    {
        int index = beams.FindIndex(beam => !beam.Line.enabled);
        if (index < 0)
        {
            var line = new GameObject("Replay Tracer").AddComponent<LineRenderer>();
            line.transform.SetParent(transform, false);
            line.sharedMaterial = DroneBody.GlowMaterial;
            line.positionCount = 2;
            line.widthMultiplier = 0.035f;
            line.shadowCastingMode = ShadowCastingMode.Off;
            index = beams.Count;
            beams.Add(new ReplayBeam { Line = line });
        }
        ReplayBeam tracer = beams[index];
        tracer.Line.SetPosition(0, start);
        tracer.Line.SetPosition(1, end);
        tracer.Line.enabled = true;
        tracer.Until = elapsed + 0.09f;
        beams[index] = tracer;
    }

    private void BuildOverlay(Transform canvas, string killerName)
    {
        Image strip = UITheme.NewImage("Kill Replay", canvas, new Color(0.075f, 0.04f, 0.04f, 0.96f), 8f);
        strip.raycastTarget = false;
        overlay = strip.rectTransform;
        overlay.anchorMin = overlay.anchorMax = overlay.pivot = new Vector2(0.5f, 0f);
        overlay.anchoredPosition = new Vector2(0f, 90f);
        overlay.sizeDelta = new Vector2(660f, final ? 98f : 120f);

        Text title = UITheme.NewText("Replay Title", overlay, 40, new Color(1f, 0.58f, 0.51f), TextAnchor.MiddleCenter);
        title.rectTransform.anchorMin = new Vector2(0f, 1f);
        title.rectTransform.anchorMax = Vector2.one;
        title.rectTransform.offsetMin = new Vector2(10f, -58f);
        title.rectTransform.offsetMax = new Vector2(-10f, -8f);
        title.text = final ? "FINAL KILL REPLAY" : "KILLCAM";

        Text perspective = UITheme.NewText("Killer Perspective", overlay, 22, UITheme.TextColor, TextAnchor.MiddleCenter);
        perspective.rectTransform.anchorMin = new Vector2(0f, 1f);
        perspective.rectTransform.anchorMax = Vector2.one;
        perspective.rectTransform.offsetMin = new Vector2(10f, -89f);
        perspective.rectTransform.offsetMax = new Vector2(-10f, -58f);
        perspective.supportRichText = false;
        perspective.text = (string.IsNullOrEmpty(killerName) ? "KILLER" : killerName) + "  ·  FIRST PERSON";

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
        Vector3 victimPosition = Vector3.Lerp(clip.Frames[offset + 1], clip.Frames[offset + 4], blend);
        victim.SetPositionAndRotation(victimPosition, Quaternion.Euler(0f, victimYaw, 0f));
        victim.localScale = new Vector3(1f, crouched ? 0.7f : 1f, 1f);
        PlayShots(elapsed);

        if (elapsed >= KillReplayClip.LeadIn && !impactPlayed)
        {
            impactPlayed = true;
            victimBody.Hit();
            Vector3 push = clip.Grenade ? victim.position - clip.Impact : victim.position - transform.position;
            deathDirection = Vector3.ProjectOnPlane(push, Vector3.up).normalized;
            if (clip.Headshot)
            {
                capStart = victimCap.position;
                capRotation = victimCap.rotation;
                victimCap.SetParent(transform, true);
            }
            if (clip.Grenade)
            {
                blast.position = clip.Impact;
                blastSound.PlayOneShot(PlasmaSounds.Boom, 0.13f);
            }
        }

        if (impactPlayed)
        {
            float arc = 4f * aftermath * (1f - aftermath);
            victim.position = victimPosition + deathDirection * (1.1f * aftermath) +
                Vector3.up * (0.45f * arc - 0.52f * aftermath * aftermath);
            victim.rotation *= Quaternion.Euler(-105f * aftermath, 28f * aftermath, 58f * aftermath);
            if (clip.Headshot)
            {
                victimCap.position = capStart + deathDirection * (1.9f * aftermath) +
                    Vector3.up * (0.78f * arc + 0.27f * aftermath);
                victimCap.rotation = capRotation * Quaternion.Euler(325f * aftermath, 120f * aftermath, 90f * aftermath);
            }
        }

        if (blast != null)
        {
            blast.gameObject.SetActive(impactPlayed && aftermath < 0.4f);
            blast.localScale = Vector3.one * (0.2f + 7f * aftermath);
        }
        if (gunModel != null)
            gunModel.localRotation = Quaternion.Euler(-7f * Mathf.Clamp01(1f - (elapsed - killerRecoilAt) * 10f), 0f, 0f);
        if (victimGun != null)
            victimGun.localRotation = Quaternion.Euler(-9f * Mathf.Clamp01(1f - (elapsed - victimRecoilAt) * 10f), 0f, 0f);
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

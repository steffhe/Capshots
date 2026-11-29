using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

// Cosmetic drivers share the clip clock, including the slowed last second.
internal sealed class ReplayGunClock
{
    public float Time, Delta;
    public float LastShot = -1f;
    public bool Aiming;
}

// Reconstructs a kill with a first-person camera and a cosmetic victim. Live simulation keeps running.
internal sealed class KillReplayView : MonoBehaviour
{
    private KillReplayClip clip;
    private Transform victim, body, head;
    private Player playerTemplate;
    private float stanceProgress, slideProgress;
    private Camera gunCamera;
    private HeldGun attacker, defender;
    private Vector3 victimMountPosition;

    private sealed class HeldGun
    {
        public Transform Mount, Model, Anchor, Hip, Ads;
        public LineRenderer BeamTemplate;
        public Gun Form;
        public int Layer;
        public Color Color;
        public readonly ReplayGunClock Clock = new ReplayGunClock();
    }
    private Color victimColor;
    private bool teamMode;
    private int victimHat;
    private Scene deathScene;
    private PhysicsScene deathPhysics;
    private DeadPlayer ragdoll;
    private CapPickup replayCap;
    private float deathSimulated;
    private static int nextDeathScene;
    private Quaternion capRotation;
    private Camera replayCamera;
    private Gun[] forms;
    private PlayerSounds gunSounds;
    private AudioSource blastSound;
    private readonly List<ReplayBeam> beams = new List<ReplayBeam>();
    private int nextShot;
    private float killerRecoilAt = -1f, victimRecoilAt = -1f;

    private struct ReplayBeam
    {
        public BeamFade Fade;
        public float Started;
    }
    private Transform blast;
    private RectTransform overlay;
    private Text respawnLabel;
    private RectTransform progress;
    private ShotEffects replayImpacts;
    private float previousDrawTime;
    private System.Func<float> respawnSeconds;
    private int lastRespawnSeconds = -1;

    private const float LiveVolumeScale = 0.28f;
    private const float AudioScanInterval = 0.15f;
    private readonly List<DuckedSource> duckedSources = new List<DuckedSource>();
    private readonly HashSet<AudioSource> knownSources = new HashSet<AudioSource>();
    private float nextAudioScan;

    private struct DuckedSource
    {
        public AudioSource Source;
        public float BaseVolume;
        public float AppliedVolume;
    }
    private float startedAt;
    private bool final, impactPlayed;

    public static KillReplayView Create(Transform parent, Transform canvas, Camera template, KillReplayClip clip,
        bool final, string killerName, Color killerColor, Color victimColor, bool teamMode, int hat, int face, string playerPrefab, System.Func<float> respawnSeconds)
    {
        var view = new GameObject("Kill Replay").AddComponent<KillReplayView>();
        view.transform.SetParent(parent, false);
        view.clip = clip;
        view.final = final;
        view.respawnSeconds = respawnSeconds;
        view.startedAt = Time.unscaledTime;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        CombatFrameCapture.Replay();
#endif
        view.BuildCamera(template);
        view.BuildVictim(victimColor, teamMode, hat, face);
        view.BuildGun(playerPrefab, killerColor);
        view.BuildOverlay(canvas, killerName);
        view.Draw(0f);
        view.UpdateReplayAudio();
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

        body = Primitive(PrimitiveType.Capsule, "Body", victim);
        body.localPosition = new Vector3(0f, -0.34f, 0f);
        body.localScale = new Vector3(1f, 0.61387f, 1f);
        head = Primitive(PrimitiveType.Sphere, "Head", body);
        head.localPosition = new Vector3(0f, 1.4498f, 0f);
        head.localScale = new Vector3(0.70853f, 1.1542f, 0.70853f);
        DroneBody.Dress(body, head, color, teamMode, false, face).showSparks = false;
        PlayerCap.Attach(head, color, false, hat);
        victimColor = color;
        this.teamMode = teamMode;
        victimHat = hat;
    }

    private void BuildGun(string playerPrefab, Color killerColor)
    {
        GameObject prefab = Resources.Load<GameObject>(playerPrefab);
        Weapon weapon = prefab != null ? prefab.GetComponent<Weapon>() : null;
        forms = weapon != null ? weapon.loadout : null;
        playerTemplate = prefab != null ? prefab.GetComponent<Player>() : null;
        attacker = CreateMount(transform, Layers.ReplayGun, killerColor);
        defender = CreateMount(victim, 0, victimColor);
        if (playerTemplate != null && weapon != null && weapon.weaponParent != null)
        {
            Transform mount = weapon.weaponParent;
            attacker.Mount.localPosition = playerTemplate.normalCam.transform.InverseTransformPoint(mount.position);
            victimMountPosition = prefab.transform.InverseTransformPoint(mount.position);
            gunCamera = Player.CreateViewmodelCamera(replayCamera, Layers.ReplayGun, playerTemplate.viewmodelFov);
        }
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

    private static HeldGun CreateMount(Transform parent, int layer, Color color)
    {
        Transform mount = new GameObject("Replay Weapon Mount").transform;
        mount.SetParent(parent, false);
        return new HeldGun { Mount = mount, Layer = layer, Color = color };
    }

    private void Equip(HeldGun held, int index)
    {
        Gun form = Form(index);
        if (held.Form == form) return;
        if (held.Model != null)
        {
            held.Model.gameObject.SetActive(false);
            Destroy(held.Model.gameObject);
        }
        held.Form = form;
        held.BeamTemplate = null;
        held.Model = held.Anchor = held.Hip = held.Ads = null;
        held.Clock.LastShot = -1f;
        if (form == null || form.prefab == null) return;

        GameObject model = Instantiate(form.prefab, held.Mount, false);
        model.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        GunModel.Build(model, form);
        foreach (Transform part in model.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = held.Layer;
        foreach (Collider collider in model.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
        foreach (Sway sway in model.GetComponentsInChildren<Sway>(true)) sway.enabled = false;
        LineRenderer line = model.GetComponentInChildren<LineRenderer>(true);
        if (line != null) line.enabled = false;
        held.Model = model.transform;
        held.BeamTemplate = line;
        held.Anchor = held.Model.Find("Anchor");
        held.Hip = held.Model.Find("States/Hip");
        held.Ads = held.Model.Find("States/ADS");
        DroneHands.AttachToDisplay(held.Model, model, held.Color).ReplayClock = held.Clock;
        GunSatellites parts = GunSatellites.AttachToDisplay(held.Model, model, form, held.Color);
        parts.demoShots = false;
        parts.ReplayClock = held.Clock;
    }

    private void PoseAttacker(float blend)
    {
        attacker.Clock.Aiming = blend >= 0.5f;
        if (attacker.Anchor != null && attacker.Hip != null && attacker.Ads != null)
            attacker.Anchor.position = Vector3.Lerp(attacker.Hip.position, attacker.Ads.position, blend);
    }

    private void PlayShots(float elapsed, float aimBlend)
    {
        for (int i = 0; i < beams.Count; i++)
        {
            ReplayBeam beam = beams[i];
            if (beam.Fade.Line.enabled && beam.Fade.SampleAge(elapsed - beam.Started)) beam.Fade.Line.enabled = false;
        }

        float clipTick = elapsed * (KillReplayClip.WindowTicks / KillReplayClip.LeadIn);
        while (nextShot < clip.Shots.Length && KillReplayClip.ShotTick(clip.Shots[nextShot]) <= clipTick)
        {
            Vector4 shot = clip.Shots[nextShot++];
            bool fromVictim = KillReplayClip.VictimShot(shot);
            HeldGun held = fromVictim ? defender : attacker;
            Equip(held, KillReplayClip.ShotForm(shot));
            if (!fromVictim) PoseAttacker(aimBlend);
            float shotTime = KillReplayClip.ShotTick(shot) * (KillReplayClip.LeadIn / KillReplayClip.WindowTicks);
            held.Clock.LastShot = shotTime;
            if (fromVictim) victimRecoilAt = shotTime;
            else killerRecoilAt = shotTime;

            Vector3 end = new Vector3(shot.x, shot.y, shot.z);
            DrawBeam(held, end, shotTime, elapsed);
            ShotEffects.Surface surface = KillReplayClip.ShotSurface(shot);
            if (surface != ShotEffects.Surface.Default)
            {
                if (replayImpacts == null)
                {
                    replayImpacts = new GameObject("Replay impacts").AddComponent<ShotEffects>();
                    replayImpacts.enabled = false;
                }
                Gun shotForm = Form(KillReplayClip.ShotForm(shot));
                replayImpacts.Emit(end, KillReplayClip.ShotNormal(shot), Color.white, shotForm != null ? shotForm.impactSparks : 3, surface);
            }
            if (gunSounds != null && !KillReplayClip.ExtraPellet(shot)) gunSounds.PlayShot(held.Form);
        }
    }

    private void DrawBeam(HeldGun held, Vector3 end, float shotTime, float elapsed)
    {
        if (held.BeamTemplate == null || held.Form == null) return;
        float age = elapsed - shotTime;
        if (age >= Mathf.Max(0.01f, held.Form.beamTime)) return;

        int index = beams.FindIndex(candidate => !candidate.Fade.Line.enabled);
        if (index < 0)
        {
            var tracer = new GameObject("Replay Tracer", typeof(LineRenderer), typeof(BeamFade));
            tracer.transform.SetParent(transform, false);
            index = beams.Count;
            beams.Add(new ReplayBeam { Fade = tracer.GetComponent<BeamFade>() });
        }

        ReplayBeam beam = beams[index];
        Weapon.CopyLineSettings(held.BeamTemplate, beam.Fade.Line);
        Weapon.StartTracer(beam.Fade, held.BeamTemplate, held.Form, end, Weapon.TracerColor(held.Color));
        beam.Fade.enabled = false; // The replay samples its age explicitly.
        beam.Fade.SampleAge(age);
        beam.Started = shotTime;
        beams[index] = beam;
    }

    private void BuildOverlay(Transform canvas, string killerName)
    {
        Image strip = UITheme.NewImage("Kill Replay", canvas, new Color(0.075f, 0.04f, 0.04f, 0.96f), 8f);
        strip.raycastTarget = false;
        overlay = strip.rectTransform;
        overlay.anchorMin = overlay.anchorMax = overlay.pivot = new Vector2(0.5f, 0f);
        overlay.anchoredPosition = new Vector2(0f, 90f);
        overlay.sizeDelta = new Vector2(440f, final ? 82f : 102f);

        Text title = UITheme.NewText("Replay Title", overlay, 29, new Color(1f, 0.58f, 0.51f), TextAnchor.MiddleCenter);
        title.rectTransform.anchorMin = new Vector2(0f, 1f);
        title.rectTransform.anchorMax = Vector2.one;
        title.rectTransform.offsetMin = new Vector2(10f, -40f);
        title.rectTransform.offsetMax = new Vector2(-10f, -8f);
        title.text = final ? (clip.Headshot ? "FINAL CAPSHOT" : "FINAL KILL") : "KILLCAM";

        Text perspective = UITheme.NewText("Killer Perspective", overlay, 18, UITheme.TextColor, TextAnchor.MiddleCenter);
        perspective.rectTransform.anchorMin = new Vector2(0f, 1f);
        perspective.rectTransform.anchorMax = Vector2.one;
        perspective.rectTransform.offsetMin = new Vector2(10f, -66f);
        perspective.rectTransform.offsetMax = new Vector2(-10f, -40f);
        perspective.supportRichText = false;
        perspective.text = (string.IsNullOrEmpty(killerName) ? "KILLER" : killerName) + "  ·  FIRST PERSON";

        RectTransform track = Bar("Replay timeline", overlay, new Color(1f, 1f, 1f, 0.25f));
        track.anchorMin = Vector2.zero;
        track.anchorMax = Vector2.right;
        track.offsetMin = new Vector2(12f, 5f);
        track.offsetMax = new Vector2(-12f, 8f);
        progress = Bar("Elapsed", track, UITheme.TextColor);
        RectTransform marker = Bar("Lethal shot", track, new Color(1f, 0.80f, 0.32f));
        float at = KillReplayClip.LeadIn / KillReplayClip.Duration;
        marker.anchorMin = new Vector2(at, 0f);
        marker.anchorMax = new Vector2(at, 1f);
        marker.offsetMin = new Vector2(-1.5f, -3f);
        marker.offsetMax = new Vector2(1.5f, 3f);

        if (final) return;
        Text skip = respawnLabel = UITheme.NewText("Skip Hint", overlay, 17, UITheme.MutedText, TextAnchor.MiddleCenter);
        skip.rectTransform.anchorMin = Vector2.zero;
        skip.rectTransform.anchorMax = Vector2.right;
        skip.rectTransform.offsetMin = new Vector2(10f, 11f);
        skip.rectTransform.offsetMax = new Vector2(-10f, 28f);
        RefreshRespawnLabel();
    }

    private static RectTransform Bar(string name, Transform parent, Color color)
    {
        Image image = UITheme.NewImage(name, parent, color, 0f);
        image.raycastTarget = false;
        RectTransform r = image.rectTransform;
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = r.offsetMax = Vector2.zero;
        return r;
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
        if (!final) RefreshRespawnLabel();
        Draw(final ? KillReplayClip.FinalPlaybackTime(elapsed) : elapsed);
    }

    private void LateUpdate()
    {
        UpdateReplayAudio();
    }

    private void UpdateReplayAudio()
    {
        if (Time.unscaledTime >= nextAudioScan)
        {
            nextAudioScan = Time.unscaledTime + AudioScanInterval;
            foreach (AudioSource source in FindObjectsByType<AudioSource>(FindObjectsSortMode.None))
            {
                if (!knownSources.Add(source)) continue;
                if (source.transform.IsChildOf(transform) || source.gameObject.scene == deathScene)
                {
                    // The live listener may still be following the local player or the map camera.
                    source.spatialBlend = 0f;
                    continue;
                }

                duckedSources.Add(new DuckedSource
                {
                    Source = source,
                    BaseVolume = source.volume,
                    AppliedVolume = source.volume
                });
            }
        }

        for (int i = 0; i < duckedSources.Count; i++)
        {
            DuckedSource entry = duckedSources[i];
            if (entry.Source == null) continue;
            float volume = entry.Source.volume;
            // Hover loops and music fades can update their own levels while the clip is playing.
            if (!Mathf.Approximately(volume, entry.AppliedVolume)) entry.BaseVolume = volume;
            entry.AppliedVolume = entry.BaseVolume * LiveVolumeScale;
            entry.Source.volume = entry.AppliedVolume;
            duckedSources[i] = entry;
        }
    }

    private void OnDisable()
    {
        foreach (DuckedSource entry in duckedSources)
        {
            if (entry.Source != null && Mathf.Approximately(entry.Source.volume, entry.AppliedVolume))
                entry.Source.volume = entry.BaseVolume;
        }
        duckedSources.Clear();
        knownSources.Clear();
        nextAudioScan = 0f;
    }

    private void RefreshRespawnLabel()
    {
        if (respawnLabel == null || respawnSeconds == null) return;
        int seconds = Mathf.Max(0, Mathf.CeilToInt(respawnSeconds()));
        if (seconds == lastRespawnSeconds) return;
        lastRespawnSeconds = seconds;
        respawnLabel.text = seconds > 0 ? $"RESPAWN IN {seconds}  ·  PRESS JUMP TO SKIP" : "RESPAWNING  ·  PRESS JUMP TO SKIP";
    }

    private void Draw(float elapsed)
    {
        if (replayImpacts != null) replayImpacts.StepSparks(Mathf.Max(0f, elapsed - previousDrawTime));
        attacker.Clock.Delta = defender.Clock.Delta = Mathf.Max(0f, elapsed - previousDrawTime);
        attacker.Clock.Time = defender.Clock.Time = elapsed;
        previousDrawTime = elapsed;
        progress.anchorMax = new Vector2(Mathf.Clamp01(elapsed / KillReplayClip.Duration), 1f);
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
        float tickTime = Mathf.Clamp(elapsed * (KillReplayClip.WindowTicks / KillReplayClip.LeadIn), 0f, KillReplayClip.WindowTicks);
        int tick = Mathf.FloorToInt(tickTime);
        int nextTick = Mathf.Min(tick + 1, KillReplayClip.WindowTicks);
        float victimPitch = Mathf.LerpAngle(clip.VictimPitchAt(tick), clip.VictimPitchAt(nextTick), tickTime - tick);
        float aimBlend = Mathf.Lerp(fromAngles.x > 180f ? 1f : 0f, toAngles.x > 180f ? 1f : 0f, blend);
        float victimYaw = Mathf.LerpAngle(fromAngles.z, toAngles.z, blend);
        bool crouched = clip.VictimCrouchedAt(tick);
        bool sliding = clip.VictimSlidingAt(tick);
        if (elapsed == 0f)
        {
            stanceProgress = crouched ? 1f : 0f;
            slideProgress = sliding ? 1f : 0f;
        }
        Player.AdvanceStance(ref stanceProgress, ref slideProgress, crouched, sliding, defender.Clock.Delta);
        float crouch = Mathf.SmoothStep(0f, 1f, stanceProgress);
        float aftermath = Mathf.Clamp01((elapsed - KillReplayClip.LeadIn) / KillReplayClip.Aftermath);
        Vector3 victimPosition = Vector3.Lerp(clip.Frames[offset + 1], clip.Frames[offset + 4], blend);
        victim.SetPositionAndRotation(victimPosition, Quaternion.Euler(0f, victimYaw, 0f));
        if (playerTemplate != null)
        {
            Transform standing = playerTemplate.standingCollider.transform;
            Transform standingHead = playerTemplate.standingColliderHead.transform;
            Player.ApplyShellPose(body, head, standing.localRotation, standing.localPosition, standing.localScale,
                standingHead.localPosition, standingHead.localScale, playerTemplate.crouchingCollider.transform,
                playerTemplate.crouchingColliderHead.transform.localPosition, crouch, Mathf.SmoothStep(0f, 1f, slideProgress));
            defender.Mount.localPosition = victimMountPosition + Vector3.down * Mathf.Lerp(playerTemplate.crouchAmount * crouch, playerTemplate.slideAmount, slideProgress);
        }
        defender.Mount.localRotation = Quaternion.Euler(-victimPitch, 0f, 0f);
        PlayShots(elapsed, aimBlend);
        Equip(attacker, clip.FormAt(tick, false));
        Equip(defender, clip.FormAt(tick, true));
        PoseAttacker(aimBlend);
        Gun gun = attacker.Form;
        float zoom = gun != null && gun.scopeFov > 0f ? gun.scopeFov : GameSettings.Fov * Player.AimFovMultiplier;
        replayCamera.fieldOfView = Mathf.Lerp(GameSettings.Fov, zoom, aimBlend);
        if (gunCamera != null)
        {
            float fov = playerTemplate.viewmodelFov;
            float scoped = gun != null && gun.scopeViewmodelFov > 0f ? gun.scopeViewmodelFov : fov;
            gunCamera.fieldOfView = Mathf.Lerp(fov, scoped, aimBlend);
        }

        if (elapsed >= KillReplayClip.LeadIn && !impactPlayed)
        {
            impactPlayed = true;
            StartRagdoll(clip.LaunchPosition, clip.LaunchYaw);
            if (clip.Grenade)
            {
                blast.position = clip.Impact;
                blastSound.PlayOneShot(PlasmaSounds.Boom, 0.13f);
            }
        }

        if (ragdoll != null)
        {
            // Step in replay time only. The live physics world keeps its own clock.
            const float step = 0.01f;
            float deathTime = aftermath * KillReplayClip.Aftermath;
            if (replayCap != null) replayCap.ReplayFlight(deathTime);
            while (deathSimulated + step <= deathTime)
            {
                ragdoll.StepReplayPhysics();
                deathPhysics.Simulate(step);
                deathSimulated += step;
            }
        }

        if (blast != null)
        {
            blast.gameObject.SetActive(impactPlayed && aftermath < 0.4f);
            blast.localScale = Vector3.one * (0.2f + 7f * aftermath);
        }
        if (attacker.Model != null)
            attacker.Model.localRotation = Quaternion.Euler(-7f * Mathf.Clamp01(1f - (elapsed - killerRecoilAt) * 10f), 0f, 0f);
        if (defender.Model != null)
            defender.Model.localRotation = Quaternion.Euler(-9f * Mathf.Clamp01(1f - (elapsed - victimRecoilAt) * 10f), 0f, 0f);
    }

    private void StartRagdoll(Vector3 position, float yaw)
    {
        GameObject prefab = Resources.Load<GameObject>("Dead Player");
        if (prefab == null || prefab.GetComponent<DeadPlayer>() == null) return;

        deathScene = SceneManager.CreateScene("Replay Ragdoll " + ++nextDeathScene,
            new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        deathPhysics = deathScene.GetPhysicsScene();
        foreach (Collider surface in Physics.OverlapSphere(position, 12f, Player.WorldMask, QueryTriggerInteraction.Ignore))
            CopySurface(surface);

        GameObject body = Instantiate(prefab, position, Quaternion.Euler(0f, yaw, 0f));
        SceneManager.MoveGameObjectToScene(body, deathScene);
        ragdoll = body.GetComponent<DeadPlayer>();
        Vector3 impulse = clip.DeathImpulse;
        ragdoll.Dress(victimColor, teamMode);
        ragdoll.Launch(clip.DeathVelocity, impulse.normalized, clip.DeathHitOffset, impulse.magnitude,
            clip.Headshot, victimColor, clip.CapDrops ? DeadPlayer.NoHat : victimHat, clip.LaunchSeed, transform);
        if (clip.CapDrops)
        {
            replayCap = CapPickup.Create(0, clip.CapLanding, clip.Victim, victimHat, victimColor, float.PositiveInfinity,
                false, position + Vector3.up * Player.HeadHeight);
            replayCap.transform.SetParent(transform, true);
            replayCap.enabled = false;
        }
        ragdoll.ShowInReplay();
        if (!clip.Headshot) KillSpark.Spawn(position + clip.DeathHitOffset, impulse.normalized, victimColor, transform);
        victim.gameObject.SetActive(false);
        nextAudioScan = 0f;
    }

    // The replay ragdoll can bounce off nearby scenery without touching the live players or props.
    private void CopySurface(Collider source)
    {
        if (source.attachedRigidbody != null) return;
        if (!(source is BoxCollider || source is MeshCollider || source is CapsuleCollider || source is SphereCollider)) return;

        GameObject proxy = new GameObject("Replay Collision");
        SceneManager.MoveGameObjectToScene(proxy, deathScene);
        Transform pose = source.transform;
        proxy.transform.SetPositionAndRotation(pose.position, pose.rotation);
        proxy.transform.localScale = pose.lossyScale;

        Collider copy;
        switch (source)
        {
            case BoxCollider box:
                BoxCollider boxCopy = proxy.AddComponent<BoxCollider>();
                boxCopy.center = box.center;
                boxCopy.size = box.size;
                copy = boxCopy;
                break;
            case MeshCollider mesh:
                MeshCollider meshCopy = proxy.AddComponent<MeshCollider>();
                meshCopy.cookingOptions = mesh.cookingOptions;
                meshCopy.convex = mesh.convex;
                meshCopy.sharedMesh = mesh.sharedMesh;
                copy = meshCopy;
                break;
            case CapsuleCollider capsule:
                CapsuleCollider capsuleCopy = proxy.AddComponent<CapsuleCollider>();
                capsuleCopy.center = capsule.center;
                capsuleCopy.radius = capsule.radius;
                capsuleCopy.height = capsule.height;
                capsuleCopy.direction = capsule.direction;
                copy = capsuleCopy;
                break;
            default:
                SphereCollider sphere = (SphereCollider)source;
                SphereCollider sphereCopy = proxy.AddComponent<SphereCollider>();
                sphereCopy.center = sphere.center;
                sphereCopy.radius = sphere.radius;
                copy = sphereCopy;
                break;
        }
        copy.sharedMaterial = source.sharedMaterial;
    }

    private void ReleaseDeathScene()
    {
        if (!deathScene.IsValid() || !deathScene.isLoaded) return;
        foreach (GameObject root in deathScene.GetRootGameObjects()) root.SetActive(false);
        SceneManager.UnloadSceneAsync(deathScene);
        deathScene = default;
    }

    public void Close()
    {
        ReleaseDeathScene();
        if (overlay != null) overlay.gameObject.SetActive(false);
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        ReleaseDeathScene();
        if (replayImpacts != null) Destroy(replayImpacts.gameObject);
        if (overlay != null) Destroy(overlay.gameObject);
    }
}

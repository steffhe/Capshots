using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

// Local hangar studio. Four reusable pads, one camera/texture, no Player/Weapon NetworkBehaviours,
// no physics, no per-player cameras. Real drone shell/face/hat and display gun assets are reused.
// All network actions arrive via the authoritative lobby roster; aiming is local-only.
public sealed class LobbyShowcase : MonoBehaviour
{
    private const int Layer = Layers.IconRender;
    private const float Spacing = 2.25f;
    private const float RootHeight = 1.08f;
    private const float JumpDuration = .64f, JumpHeight = .32f;
    private static readonly Vector3 Studio = new Vector3(0, 1200, 0);
    private readonly Slot[] slots = new Slot[LobbyShowcaseRules.PageSize];
    private static readonly MaterialPropertyBlock ink = new MaterialPropertyBlock();

    private sealed class Slot
    {
        public Transform pad, ring, avatar, body, head, gun;
        public Renderer padInk, ringInk;
        public DroneBody shell;
        public PlayerCap cap;
        public DroneHands hands;
        public bool teamMode;
        public GunSatellites satellites;
        public LineRenderer flash;
        public int actor = -1, hat = -1, face = -1, poseRevision;
        public bool ready, crouched, local;
        public float arrived, jumpAt = -100, shotAt = -100, cheerAt = -100, departingAt = -1, crouch;
        public Vector3 home, bodyPosition, bodyScale, headPosition, headScale, gunPosition;
        public Quaternion bodyRotation, gunRotation;
        public Color color;
        public Color lastPadColor, lastRingColor;
        public float appliedStance = -1f;
    }

    private LobbyRoom room;
    private Transform rig;
    private Camera view;
    private RawImage image;
    private RectTransform inputRect;
    private RenderTexture target;
    private Transform lowBody, lowHead;
    private Gun displayForm;
    private float aspect = 3f, nextRender, deploymentAt = -1;
    private int count, previousFirst = -1;
    private bool localVisible, hasStage, wasObscured;
    private int avatarBuilds, avatarReuses, renderedFrames, skippedFrames;
    private float stageStarted, lastAnimation;
    private bool visualDirty = true;

    public void Build(LobbyRoom source, RawImage output, RectTransform input)
    {
        stageStarted = Time.unscaledTime;
        room = source;
        image = output;
        inputRect = input;
        rig = new GameObject("Squad hangar studio").transform;
        rig.SetParent(transform, false);
        rig.position = Studio;

        GameObject prefab = Resources.Load<GameObject>("Player");
        Player pose = prefab != null ? prefab.GetComponent<Player>() : null;
        if (pose != null && pose.crouchingCollider != null && pose.crouchingColliderHead != null)
        {
            lowBody = pose.crouchingCollider.transform;
            lowHead = pose.crouchingColliderHead.transform;
        }
        Weapon weapon = prefab != null ? prefab.GetComponent<Weapon>() : null;
        if (weapon != null && weapon.loadout != null && weapon.loadout.Length > 0)
        {
            int selected = Mathf.Clamp(weapon.PreferredStartingSlot, 0, weapon.loadout.Length - 1);
            displayForm = weapon.loadout[selected];
        }

        var cameraGo = new GameObject("Hangar camera", typeof(Camera));
        cameraGo.transform.SetParent(rig, false);
        view = cameraGo.GetComponent<Camera>();
        view.enabled = false;
        view.orthographic = true;
        view.nearClipPlane = .05f;
        view.farClipPlane = 30f;
        view.clearFlags = CameraClearFlags.SolidColor;
        view.backgroundColor = new Color(.025f, .05f, .085f);
        view.cullingMask = 1 << Layer;
        view.useOcclusionCulling = false;
        view.allowHDR = false;
        view.allowMSAA = false;
        UniversalAdditionalCameraData data = view.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = false;
        data.renderShadows = false;

        LightFor("Key", new Color(1, .94f, .86f), 1.3f, new Vector3(33, 155, 0));
        LightFor("Rim", new Color(.45f, .72f, 1), .9f, new Vector3(25, -20, 0));

        // Simple hangar architecture, outside the playable maps: matte deck, bulkhead and light rails.
        Part(PrimitiveType.Cube, "Flight deck", rig, new Vector3(0, -.12f, 0), new Vector3(18, .2f, 9), new Color(.065f, .10f, .15f));
        Part(PrimitiveType.Cube, "Bulkhead", rig, new Vector3(0, 2.1f, 2.8f), new Vector3(18, 4.5f, .2f), new Color(.07f, .12f, .19f));
        Part(PrimitiveType.Cube, "Upper light rail", rig, new Vector3(0, 3.25f, 2.65f), new Vector3(17, .045f, .045f), new Color(.18f, .55f, .8f), true);
        Part(PrimitiveType.Cube, "Deck light rail", rig, new Vector3(0, .06f, 2.2f), new Vector3(17, .025f, .05f), new Color(.15f, .35f, .5f), true);
        for (int i = -4; i <= 4; i++)
        {
            Part(PrimitiveType.Cube, "Bulkhead rib", rig, new Vector3(i * 2.1f, 1.65f, 2.62f), new Vector3(.10f, 3.2f, .12f), new Color(.13f, .19f, .26f));
            Part(PrimitiveType.Cube, "Navigation light", rig, new Vector3(i * 2.1f, 2.78f, 2.52f), new Vector3(.08f, .21f, .06f), new Color(.26f, .64f, .82f), true);
        }
        Part(PrimitiveType.Cube, "Lower bulkhead trim", rig, new Vector3(0, .64f, 2.51f), new Vector3(17, .12f, .09f), new Color(.18f, .25f, .32f));

        for (int i = 0; i < slots.Length; i++)
        {
            var slot = new Slot();
            slot.pad = new GameObject("Landing pad " + (i + 1)).transform;
            slot.pad.SetParent(rig, false);
            Part(PrimitiveType.Cylinder, "Platform", slot.pad, new Vector3(0, .055f, 0), new Vector3(1.83f, .055f, 1.65f), new Color(.15f, .22f, .3f));
            Transform baseInk = Part(PrimitiveType.Cylinder, "Platform light", slot.pad, new Vector3(0, .119f, 0), new Vector3(1.63f, .012f, 1.46f), UITheme.Border, true);
            slot.padInk = baseInk.GetComponent<Renderer>();
            Part(PrimitiveType.Cylinder, "Landing surface", slot.pad, new Vector3(0, .139f, 0), new Vector3(1.48f, .011f, 1.31f), new Color(.07f, .12f, .17f));
            slot.ring = Part(PrimitiveType.Cube, "Ready indicator", slot.pad, new Vector3(0, .20f, -.68f), new Vector3(.54f, .06f, .035f), UITheme.Border, true);
            slot.ringInk = slot.ring.GetComponent<Renderer>();
            slot.lastPadColor = slot.lastRingColor = UITheme.Border;
            slots[i] = slot;
        }
        SetAspect(aspect);
        hasStage = true;
    }

    public void SetAspect(float value)
    {
        value = Mathf.Clamp(value, 1.8f, 4f);
        if (view == null) return;
        if (target != null && target.width == LobbyTrafficRules.PreviewWidth(Browser.IsBrowser, GameSettings.Quality) && Mathf.Abs(value - aspect) < .025f) return;
        aspect = value;
        // Fixed small render budget, independent of screen resolution or WebGL render scale.
        int width = LobbyTrafficRules.PreviewWidth(Browser.IsBrowser, GameSettings.Quality);
        int height = Mathf.Clamp(Mathf.RoundToInt(width / aspect), 180, 480);
        var next = new RenderTexture(width, height, 16)
        {
            name = "Lobby squad preview", antiAliasing = 1, filterMode = FilterMode.Bilinear,
            useMipMap = false, autoGenerateMips = false
        };
        next.Create();
        view.targetTexture = next;
        view.aspect = (float)width / height;
        image.texture = next;
        if (target != null) { target.Release(); Destroy(target); }
        target = next;
        Frame();
        visualDirty = true;
    }

    private void Frame()
    {
        if (view == null) return;
        float visibleWidth = Mathf.Max(3.5f, (count - 1) * Spacing + 2.6f);
        view.orthographicSize = Mathf.Max(1.72f, visibleWidth / (2f * view.aspect));
        view.transform.position = Studio + new Vector3(0, 2.6f, -9f);
        view.transform.LookAt(Studio + Vector3.up * 1.36f);
    }

    public void Refresh(LobbyRoom.Roster state, int first, int capacity)
    {
        if (!hasStage || state == null) return;
        bool samePage = previousFirst == first;
        previousFirst = first;
        int newCount = LobbyShowcaseRules.SlotsOnPage(first, capacity);
        if (newCount != count) { count = newCount; Frame(); }
        localVisible = false;
        for (int i = 0; i < slots.Length; i++)
        {
            Slot slot = slots[i];
            bool visible = i < count;
            slot.pad.gameObject.SetActive(visible);
            if (!visible) { ClearAvatar(slot); continue; }
            slot.home = new Vector3(LobbyShowcaseRules.SlotX(i, count, Spacing), RootHeight, 0);
            slot.pad.localPosition = new Vector3(slot.home.x, 0, 0);
            int index = first + i;
            LobbyRoom.Member member = index < state.members.Length ? state.members[index] : null;
            if (member == null || !member.registered)
            {
                // Animate a vacant pad only when the old actor actually left this roster,
                // not when paging or reordering. Never allocate an extra preview model.
                bool gone = samePage && slot.actor >= 0 && slot.avatar != null &&
                    System.Array.FindIndex(state.members, entry => entry.actor == slot.actor) < 0;
                if (gone && !GameSettings.ReducedMotion)
                {
                    if (slot.departingAt < 0) slot.departingAt = Time.unscaledTime;
                    slot.local = false;
                }
                else ClearAvatar(slot);
                UpdatePad(slot, UITheme.Border, UITheme.Border);
                continue;
            }
            if (slot.departingAt >= 0) ClearAvatar(slot);
            bool local = member.actor == room.LocalActor;
            if (local) localVisible = true;
            Color desiredColor = member.team >= 0 && member.team < Manager.TeamColors.Length ? Manager.TeamColors[member.team] : PlayerCap.ColorFor(member.actor);
            if (slot.actor != member.actor || slot.avatar == null)
                BindAvatar(slot, member, local, desiredColor);
            else if (slot.color != desiredColor || slot.teamMode != (member.team >= 0))
                Recolor(slot, desiredColor, member.team >= 0);
            if (slot.hat != member.hat)
            {
                if (slot.cap != null) { slot.cap.gameObject.SetActive(false); Destroy(slot.cap.gameObject); }
                slot.cap = PlayerCap.Attach(slot.head, slot.color, false, member.hat);
                slot.hat = member.hat;
                if (slot.cap != null) SetLayer(slot.cap.transform);
            }
            if (slot.face != member.face)
            {
                slot.shell.SetFace(member.face);
                slot.face = member.face;
                SetLayer(slot.body);
            }
            if (member.ready != slot.ready)
            {
                if (member.ready) slot.shell.Celebrate(.9f);
                slot.ready = member.ready;
            }
            slot.crouched = member.crouched;
            if (member.poseRevision != slot.poseRevision)
            {
                slot.poseRevision = member.poseRevision;
                if (member.poseAction == LobbyShowcaseRules.Jump) slot.jumpAt = Time.unscaledTime;
                if (member.poseAction == LobbyShowcaseRules.Cheer) { slot.cheerAt = Time.unscaledTime; slot.shell.Celebrate(1.2f); }
                if (member.poseAction == LobbyShowcaseRules.Fire)
                {
                    slot.shotAt = Time.unscaledTime;
                    slot.satellites?.FireDisplayShot();
                    slot.shell.Celebrate(.35f);
                }
            }
            UpdatePad(slot, slot.color * .8f, slot.ready ? UITheme.Success : local ? UITheme.Accent : UITheme.Border);
        }
        if (state.countdown >= 0)
        {
            if (deploymentAt < 0) deploymentAt = Time.unscaledTime;
        }
        else deploymentAt = -1;
        visualDirty = true;
    }

    private void BindAvatar(Slot slot, LobbyRoom.Member member, bool local, Color color)
    {
        if (slot.avatar == null)
        {
            BuildAvatar(slot, member, local, color);
            avatarBuilds++;
            return;
        }
        avatarReuses++;
        slot.actor = member.actor;
        slot.local = local;
        slot.arrived = Time.unscaledTime;
        slot.departingAt = -1;
        slot.ready = member.ready;
        slot.crouched = member.crouched;
        slot.crouch = member.crouched ? 1 : 0;
        slot.appliedStance = -1;
        slot.poseRevision = member.poseRevision;
        slot.jumpAt = slot.shotAt = slot.cheerAt = -100;
        slot.avatar.localScale = Vector3.one;
        slot.avatar.localPosition = slot.home;
        slot.avatar.localRotation = Quaternion.Euler(0, 180, 0);
        slot.body.localPosition = slot.bodyPosition;
        slot.body.localScale = slot.bodyScale;
        slot.body.localRotation = slot.bodyRotation;
        slot.head.localPosition = slot.headPosition;
        slot.head.localScale = slot.headScale;
        if (slot.gun != null) { slot.gun.localPosition = slot.gunPosition; slot.gun.localRotation = slot.gunRotation; }
        if (slot.flash != null) slot.flash.enabled = false;
        slot.satellites?.ResetDisplayShot();
        slot.shell.ResetDisplayReaction();
        Recolor(slot, color, member.team >= 0);
        slot.avatar.gameObject.SetActive(true);
    }

    private static void Recolor(Slot slot, Color color, bool teamMode)
    {
        if (slot.color == color && slot.teamMode == teamMode) return;
        slot.color = color;
        slot.teamMode = teamMode;
        slot.shell.SetColor(color, teamMode);
        if (slot.cap != null) slot.cap.SetColor(color);
        if (slot.hands != null) slot.hands.SetColor(color);
        if (slot.satellites != null) slot.satellites.SetColor(color);
        if (slot.flash != null) slot.flash.startColor = slot.flash.endColor = color;
    }

    private void BuildAvatar(Slot slot, LobbyRoom.Member member, bool local, Color color)
    {
        slot.actor = member.actor;
        slot.departingAt = -1;
        slot.local = local;
        slot.color = color;
        slot.teamMode = member.team >= 0;
        slot.arrived = Time.unscaledTime;
        slot.ready = false;
        slot.crouched = member.crouched;
        slot.crouch = member.crouched ? 1 : 0;
        slot.appliedStance = -1f;
        slot.poseRevision = member.poseRevision; // don't replay old actions when changing pages
        slot.jumpAt = slot.shotAt = slot.cheerAt = -100;
        slot.avatar = new GameObject("Display drone " + member.actor).transform;
        slot.avatar.SetParent(rig, false);
        slot.avatar.localPosition = slot.home;
        slot.avatar.localRotation = Quaternion.Euler(0, 180, 0);
        slot.body = Primitive(PrimitiveType.Capsule, "Standing shell", slot.avatar);
        slot.body.localPosition = new Vector3(0, -.34f, 0);
        slot.body.localScale = new Vector3(1, .61387f, 1);
        slot.head = Primitive(PrimitiveType.Sphere, "Head", slot.body);
        slot.head.localPosition = new Vector3(0, 1.4498f, 0);
        slot.head.localScale = new Vector3(.70853f, 1.1542f, .70853f);
        slot.shell = DroneBody.Dress(slot.body, slot.head, slot.color, member.team >= 0, false, member.face);
        slot.shell.showSparks = false;
        slot.face = member.face;
        slot.cap = PlayerCap.Attach(slot.head, slot.color, false, member.hat);
        slot.hat = member.hat;
        slot.bodyPosition = slot.body.localPosition;
        slot.bodyScale = slot.body.localScale;
        slot.bodyRotation = slot.body.localRotation;
        slot.headPosition = slot.head.localPosition;
        slot.headScale = slot.head.localScale;

        if (displayForm != null && displayForm.prefab != null)
        {
            slot.gun = new GameObject("Display weapon").transform;
            slot.gun.SetParent(slot.avatar, false);
            slot.gun.localPosition = new Vector3(-.031f, .556f, 0);
            slot.gunPosition = slot.gun.localPosition;
            slot.gunRotation = slot.gun.localRotation;
            GameObject model = Instantiate(displayForm.prefab, slot.gun, false);
            GunModel.Build(model, displayForm);
            foreach (Sway sway in model.GetComponentsInChildren<Sway>(true)) sway.enabled = false;
            foreach (Collider c in model.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            foreach (LineRenderer line in model.GetComponentsInChildren<LineRenderer>(true)) line.enabled = false;
            slot.hands = DroneHands.AttachToDisplay(slot.avatar, model, slot.color);
            slot.satellites = GunSatellites.AttachToDisplay(slot.avatar, model, displayForm, slot.color);
            if (slot.satellites != null) slot.satellites.demoShots = false;

            // A short, strictly local decorative beam; no Weapon, projectile, collision or damage.
            var fx = new GameObject("Display pulse", typeof(LineRenderer));
            fx.transform.SetParent(slot.gun, false);
            slot.flash = fx.GetComponent<LineRenderer>();
            slot.flash.sharedMaterial = DroneBody.GlowMaterial;
            slot.flash.useWorldSpace = false;
            slot.flash.positionCount = 2;
            slot.flash.SetPosition(0, new Vector3(0, 0, .75f));
            slot.flash.SetPosition(1, new Vector3(0, 0, 1.65f));
            slot.flash.startWidth = .045f;
            slot.flash.endWidth = .008f;
            slot.flash.startColor = slot.flash.endColor = slot.color;
            slot.flash.shadowCastingMode = ShadowCastingMode.Off;
            slot.flash.enabled = false;
        }
        SetLayer(slot.avatar);
    }

    private void ClearAvatar(Slot slot)
    {
        // At most four constructed models, owned by their physical pad. Hide instead of
        // destroying when paging or leaving. Rebind and recolor the exact same shell and gun.
        if (slot.avatar != null && slot.avatar.gameObject.activeSelf)
        {
            if (slot.flash != null) slot.flash.enabled = false;
            slot.satellites?.ResetDisplayShot();
            slot.avatar.gameObject.SetActive(false);
        }
        slot.actor = -1;
        slot.departingAt = -1;
        slot.local = slot.ready = slot.crouched = false;
    }

    private bool CanInteract => room != null && room.Active && room.LocalRegistered && localVisible &&
        room.State.countdown < 0 && !room.State.deploying && !MenuDialog.IsOpen && !GameInput.Blocked;

    private void Update()
    {
        if (!hasStage || !CanInteract) return;
        // Gamepad south/east belong to menu navigation here; explicit buttons handle those devices.
        // Keyboard bindings work without stealing controller UI selection; pointer firing only on stage.
        if (!MenuNavigation.UsingGamepad && !TouchControls.UsingTouch)
        {
            if (GameInput.Pressed(GameInput.Jump)) room.RequestPose(LobbyShowcaseRules.Jump);
            if (GameInput.Pressed(GameInput.Crouch)) room.RequestPose(LobbyShowcaseRules.Crouch);
            var mouse = Mouse.current;
            if (mouse != null && RectTransformUtility.RectangleContainsScreenPoint(inputRect, mouse.position.ReadValue()) &&
                GameInput.Pressed(GameInput.Fire)) room.RequestPose(LobbyShowcaseRules.Fire);
        }
        else if (MenuNavigation.UsingGamepad && GameInput.Pressed(GameInput.Fire))
            room.RequestPose(LobbyShowcaseRules.Fire);
    }

    private void LateUpdate()
    {
        if (!hasStage || view == null) return;
        float now = Time.unscaledTime;
        bool obscured = room == null || !room.isActiveAndEnabled || MenuDialog.IsOpen || LoadingScreen.Visible || !image.isActiveAndEnabled;
        if (obscured)
        {
            view.enabled = false;
            if (!wasObscured && rig != null) rig.gameObject.SetActive(false);
            wasObscured = true;
            skippedFrames++;
            return;
        }
        if (wasObscured)
        {
            rig.gameObject.SetActive(true);
            visualDirty = true;
            wasObscured = false;
        }
        bool reduced = GameSettings.ReducedMotion;
        bool moving = localVisible || deploymentAt >= 0;
        for (int i = 0; i < slots.Length; i++)
            if (slots[i].actor >= 0) moving = true;
        float interval = 1f / LobbyTrafficRules.PreviewHz(Browser.IsBrowser, GameSettings.Quality, moving);
        // Update poses at the same rate as the rendered view. The main canvas and network tick
        // are independent. A new snapshot makes the next scheduled frame dirty, not extra frames.
        if (now < nextRender) { view.enabled = false; skippedFrames++; return; }
        float dt = Mathf.Clamp(now - lastAnimation, 0f, .1f);
        lastAnimation = now;
        // Preserve the sampling cadence instead of rounding every interval up to a main
        // frame; do not catch up with bursts after a hitch or a closed modal.
        nextRender = Mathf.Max(now, nextRender + interval);
        if (nextRender <= now) nextRender = now + interval;
        for (int i = 0; i < slots.Length; i++)
        {
            Slot slot = slots[i];
            if (slot.actor < 0 || slot.avatar == null || !slot.avatar.gameObject.activeSelf || !slot.pad.gameObject.activeSelf) continue;
            if (slot.departingAt >= 0)
            {
                float leave = Mathf.Clamp01((now - slot.departingAt) / .35f);
                if (leave >= 1 || reduced) { ClearAvatar(slot); continue; }
                slot.avatar.localScale = Vector3.one * Mathf.Lerp(1f, .15f, leave);
                slot.avatar.localPosition = slot.home + Vector3.up * (.5f * leave);
                continue;
            }
            float arrive = reduced ? 1 : Mathf.SmoothStep(0, 1, Mathf.Clamp01((now - slot.arrived) / .45f));
            float jumpAge = (now - slot.jumpAt) / JumpDuration;
            float jump = jumpAge >= 0 && jumpAge <= 1 ? Mathf.Sin(jumpAge * Mathf.PI) * JumpHeight : 0;
            slot.crouch = Mathf.MoveTowards(slot.crouch, slot.crouched ? 1 : 0, dt * 6);
            float blend = Mathf.SmoothStep(0, 1, slot.crouch);
            float bob = reduced ? 0 : Mathf.Sin(now * 2.15f + i * 1.7f) * .045f;
            float launch = deploymentAt >= 0 && !reduced ? Mathf.Clamp01((now - deploymentAt) / 3f) * .22f : 0;
            slot.avatar.localPosition = slot.home + Vector3.up * (jump + bob - .13f * blend + launch - (1 - arrive) * .5f);
            float cheerAge = (now - slot.cheerAt) / 1.1f;
            float cheer = !reduced && cheerAge >= 0 && cheerAge <= 1 ? Mathf.Sin(cheerAge * Mathf.PI) * Mathf.Sin(cheerAge * Mathf.PI * 4) * 12f : 0f;
            slot.avatar.localRotation = Quaternion.Euler(0, 180 + Mathf.Clamp(slot.home.x * 6f, -22, 22) + (reduced ? 0 : Mathf.Sin(now * .8f + i) * 3f), cheer);

            if (lowBody != null && lowHead != null && Mathf.Abs(slot.appliedStance - blend) > .001f)
            {
                Player.ApplyShellPose(slot.body, slot.head, slot.bodyRotation, slot.bodyPosition, slot.bodyScale,
                    slot.headPosition, slot.headScale, lowBody, lowHead.localPosition, blend, 0f);
                slot.appliedStance = blend;
            }

            if (slot.gun != null)
            {
                slot.gun.localPosition = slot.gunPosition + Vector3.down * (.25f * blend);
                Vector2 aim = Vector2.zero;
                if (slot.local && CanInteract)
                {
                    var pad = Gamepad.current;
                    if (MenuNavigation.UsingGamepad && pad != null) aim = pad.rightStick.ReadValue();
                    else if (Mouse.current != null && RectTransformUtility.ScreenPointToLocalPointInRectangle(inputRect, Mouse.current.position.ReadValue(), null, out Vector2 point))
                    {
                        Rect rect = inputRect.rect;
                        if (rect.Contains(point))
                            aim = new Vector2(Mathf.Clamp((point.x - rect.center.x) / Mathf.Max(1, rect.width * .5f), -1, 1),
                                Mathf.Clamp((point.y - rect.center.y) / Mathf.Max(1, rect.height * .5f), -1, 1));
                    }
                }
                float shot = Mathf.Clamp01(1 - (now - slot.shotAt) / .16f);
                Quaternion wanted = slot.gunRotation * Quaternion.Euler(-aim.y * 22 - 7 * shot, aim.x * -36, 0);
                slot.gun.localRotation = Quaternion.Slerp(slot.gun.localRotation, wanted, 1 - Mathf.Exp(-dt * 13));
                if (slot.flash != null) slot.flash.enabled = now - slot.shotAt < .10f;
            }
        }
        // Rendering is independent of networking and the main canvas. Cap preview refresh to
        // 30 Hz on WebGL and 45 Hz native; reduced-motion still supports explicit interactions.
        view.enabled = moving || visualDirty;
        visualDirty = false;
        if (view.enabled) renderedFrames++; else skippedFrames++;
    }

    private void LightFor(string name, Color color, float intensity, Vector3 rotation)
    {
        var go = new GameObject(name, typeof(Light));
        go.transform.SetParent(rig, false);
        go.transform.localRotation = Quaternion.Euler(rotation);
        var light = go.GetComponent<Light>();
        light.type = LightType.Directional;
        light.color = color;
        light.intensity = intensity;
        light.cullingMask = 1 << Layer;
        light.shadows = LightShadows.None;
    }

    private static Transform Primitive(PrimitiveType type, string name, Transform parent)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.layer = Layer;
        Collider collider = go.GetComponent<Collider>();
        if (collider != null) { collider.enabled = false; DestroyImmediate(collider); }
        go.transform.SetParent(parent, false);
        return go.transform;
    }

    private static Transform Part(PrimitiveType type, string name, Transform parent, Vector3 position, Vector3 scale, Color color, bool glow = false)
    {
        Transform t = Primitive(type, name, parent);
        t.localPosition = position;
        t.localScale = scale;
        Renderer renderer = t.GetComponent<Renderer>();
        renderer.sharedMaterial = glow ? DroneBody.GlowMaterial : DroneBody.ShellMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        Paint(renderer, color, glow);
        return t;
    }

    private static void Paint(Renderer renderer, Color color, bool glow)
    {
        if (renderer == null) return;
        ink.Clear();
        ink.SetColor("_BaseColor", color);
        ink.SetColor("_Color", color);
        if (glow) ink.SetColor("_EmissionColor", color * 1.4f);
        renderer.SetPropertyBlock(ink);
    }

    private static void UpdatePad(Slot slot, Color pad, Color ring)
    {
        if (slot.lastPadColor != pad)
        {
            Paint(slot.padInk, pad, true);
            slot.lastPadColor = pad;
        }
        if (slot.lastRingColor != ring)
        {
            Paint(slot.ringInk, ring, true);
            slot.lastRingColor = ring;
        }
    }

    private static void SetLayer(Transform root)
    {
        root.gameObject.layer = Layer;
        foreach (Transform child in root) SetLayer(child);
    }

    private void OnDestroy()
    {
        Debug.Log($"Lobby stage: {avatarBuilds} builds / {avatarReuses} rebinds / {renderedFrames} render frames / {skippedFrames} skipped / {Time.unscaledTime - stageStarted:F1}s");
        if (view != null) { view.enabled = false; view.targetTexture = null; }
        if (image != null) image.texture = null;
        if (target != null) { target.Release(); Destroy(target); }
        if (rig != null) Destroy(rig.gameObject);
    }
}

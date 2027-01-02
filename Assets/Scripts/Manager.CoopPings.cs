// Outbreak pings, local to every client apart from the relay: the Ping key (Q or the middle mouse
// button, D-pad left, the touch PING button; GameInput.Ping) marks what the local survivor looks at for the whole squad: an
// infected near the aim (the marker follows it until it dies) or a spot in the world. The pinger's game
// picks the target, the host checks the pinger is in the run and not pinging too fast, then tells
// everyone (RPC_ShowPing). Each ping is a HUD marker card (the golden cap's, Manager.CapObjectives.cs) in the
// pinger's colour with what it is, who sent it and the distance, held at the screen's edge with an arrow when
// out of view, for 8 seconds; one per player at a time. Also the card placement that every Outbreak marker
// (downed squadmates, the objective, the contract) and the team pings of team modes (Manager.TeamPings.cs) use.
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.UI;

public partial class Manager
{
    private const float PingRange = 150f, PingSeconds = 8f, PingCooldown = 0.6f, PingEnemyRadius = 1.6f;

    private enum PingCategory : byte { Position, Enemy, Objective, Energy, Door, Assistance, Regroup }
    private const float PingHoldSeconds = 0.35f;
    private float pingPressedAt = -1f;
    private PingWheel pingWheel;

    // The ping wheel: a ring of callouts round the screen's centre, no panel behind it. Opened by holding
    // Ping: moving the mouse or the right stick picks a callout and letting go sends it (letting go in
    // the middle cancels). Opened from Squad Command (or on touch) it stays up: tap a callout, or aim
    // and press Ping again; Pause closes it. The view doesn't turn while it's up (GameInput.LookCaptured).
    private const float WheelSize = 320f, WheelDeadZone = 0.35f, WheelMouseScale = 0.012f;
    private class PingWheel
    {
        public RectTransform root;
        public Image[] segments;
        public Text[] labels;
        public bool[] enabled;
        public System.Action[] send;
        public string[] names;
        public Image pointer;
        public Text centre, hint;
        public bool hold;
        public Vector2 aim;
        public int selected = -1;
    }

    private class Ping
    {
        public PlayerRef from;
        public Vector3 point;
        public NetworkId target;
        public bool enemy;
        public PingCategory category;
        public float shownAt;
        public ObjectiveHudMarker card;
        public CanvasGroup group;
        public int shownKey = -1;
    }

    private readonly List<Ping> pings = new List<Ping>();
    // Host: when each player last pinged, so nobody can flood the squad's screens
    private readonly Dictionary<PlayerRef, float> lastPingAt = new Dictionary<PlayerRef, float>();
    private float localPingAt = -10f;

    // The camera the local player sees through: their drone's, or the map camera (following a
    // squadmate while eliminated)
    private Camera CoopViewCamera() => Player.Local != null ? Player.Local.normalCam : mapCamera;

    // Local, every frame in Outbreak: a tap of the Ping key marks an infected near the aim, or the spot
    // looked at; holding it opens the ping wheel
    private void UpdateCoopPingInput()
    {
        if (pingWheel != null)
        {
            UpdatePingWheel();
            return;
        }
        if (MenuDialog.IsOpen || Pause.paused || GameInput.Blocked || EmoteWheel.IsOpen) { pingPressedAt = -1f; return; }
        if (GameInput.Pressed(GameInput.Ping)) pingPressedAt = Time.unscaledTime;
        if (pingPressedAt < 0f) return;
        if (GameInput.Held(GameInput.Ping))
        {
            if (Time.unscaledTime - pingPressedAt < PingHoldSeconds) return;
            pingPressedAt = -1f;
            OpenPingWheel(!TouchControls.UsingTouch);
            return;
        }
        pingPressedAt = -1f;
        PingAimedTarget();
    }

    private void PingAimedTarget()
    {
        Player me = Player.Local;
        if (me == null || me.IsDead || State != GameState.Playing || Object == null || !Object.IsValid || CoopMigrationPaused) return;
        if (Time.unscaledTime - localPingAt < PingCooldown) return;

        if (me.normalCam == null) return;
        Transform view = me.normalCam.transform;
        Vector3 origin = view.position, direction = view.forward;
        int mask = ~((1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer) | (1 << Layers.Hitbox) | (1 << Layers.Gun)
                     | (1 << Layers.LocalGun) | (1 << Layers.Glass) | (1 << Layers.Ragdoll));
        bool hitWorld = Physics.Raycast(origin, direction, out RaycastHit hit, PingRange, mask, QueryTriggerInteraction.Ignore);
        float reach = hitWorld ? hit.distance : PingRange;

        // The infected closest to the line of sight, in front of whatever it hit, with more leeway far away
        InfectedDrone enemy = null;
        float best = 1f;
        foreach (InfectedDrone infected in InfectedDrone.All)
        {
            if (infected == null || infected.IsDead) continue;
            Vector3 centre = infected.CombatTransform.position;
            float along = Vector3.Dot(centre - origin, direction);
            if (along <= 0f || along > reach + 1.5f) continue;
            float off = Vector3.Distance(centre, origin + direction * along) / (PingEnemyRadius * (1f + along / 40f));
            if (off >= best) continue;
            best = off;
            enemy = infected;
        }
        if (enemy == null && !hitWorld) return;

        localPingAt = Time.unscaledTime;
        RPC_RequestPing(enemy != null ? enemy.transform.position : hit.point, enemy != null ? enemy.Object.Id : default,
            (byte)(enemy != null ? PingCategory.Enemy : PingCategory.Position));
    }

    public void OpenPingWheel() => OpenPingWheel(false);

    private void OpenPingWheel(bool hold)
    {
        Player me = Player.Local;
        if (!CanOpenSquadTools || me == null || me.IsDead || pingWheel != null || MenuDialog.IsOpen) return;
        if (coopHudLayer == null && !BuildCoopHud()) return;
        Vector3 here = me.transform.position;
        Vector3 doorPoint = here;
        bool hasObjective = TryCurrentPingObjective(out _);
        bool hasDoor = false; float nearest = float.MaxValue;
        foreach (var door in coopDoors)
        {
            if (!door.ForSale || CoopRules.IsDoorOpen(OpenDoors, door.id)) continue;
            float distance = door.bounds.SqrDistance(here);
            if (distance >= nearest) continue;
            nearest = distance; doorPoint = door.bounds.center; hasDoor = true;
        }

        // Clockwise from the top
        var wheel = new PingWheel { hold = hold };
        wheel.names = new[] { "OBJECTIVE", "ENEMY / AIM", "ENERGY", "NEED HELP", "REGROUP", "LOCKED GATE" };
        string[] glyphs = { "O", "!", "E", "+", "R", "D" };
        wheel.enabled = new[] { hasObjective, true, coopAmmoStation.HasValue, true, true, hasDoor };
        wheel.send = new System.Action[]
        {
            PingCurrentObjective,
            PingAimedTarget,
            () => SendContextPing(coopAmmoStation.GetValueOrDefault(), PingCategory.Energy),
            () => SendContextPing(here, PingCategory.Assistance),
            () => SendContextPing(here, PingCategory.Regroup),
            () => SendContextPing(doorPoint, PingCategory.Door),
        };
        int count = wheel.names.Length;

        wheel.root = UITheme.NewRect("Ping Wheel", coopHudLayer);
        UITheme.Place(wheel.root, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(WheelSize, WheelSize));
        // Its own canvas, so the callouts take taps and clicks while the rest of the HUD doesn't
        Canvas canvas = wheel.root.gameObject.AddComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = 50;
        wheel.root.gameObject.AddComponent<GraphicRaycaster>();

        Image track = UITheme.NewImage("Track", wheel.root, new Color(1f, 1f, 1f, 0.18f), 0f);
        track.sprite = UITheme.ThinRing;
        UITheme.Stretch(track.rectTransform);

        wheel.segments = new Image[count];
        wheel.labels = new Text[count];
        Sprite segment = UITheme.WheelSegment(count);
        float half = WheelSize / 2f;
        for (int i = 0; i < count; i++)
        {
            int index = i;
            float angle = i * 360f / count;
            Image image = UITheme.NewImage(wheel.names[i], wheel.root, Color.white, 0f);
            image.sprite = segment;
            image.raycastTarget = true;
            UITheme.Stretch(image.rectTransform);
            image.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -angle);
            Button button = image.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(() => ChoosePingWheel(index));
            wheel.segments[i] = image;

            float radians = angle * Mathf.Deg2Rad;
            Vector2 at = new Vector2(Mathf.Sin(radians), Mathf.Cos(radians)) * half * 0.77f;
            Text label = UITheme.CreateHudLabel(wheel.root, "Label", $"<size={UITheme.HudLabelSize + 4}>{glyphs[i]}</size>\n{wheel.names[i]}",
                UITheme.HudCaptionSize, UITheme.HudText, TextAnchor.MiddleCenter);
            UITheme.SetFont(label, UITheme.FontRole.Data);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            UITheme.Place(label.rectTransform, new Vector2(0.5f, 0.5f), at, new Vector2(110f, 52f));
            UITheme.AddCombatOutline(label);
            wheel.labels[i] = label;
        }

        wheel.pointer = UITheme.NewImage("Pointer", wheel.root, UITheme.HudAccent, 7f);
        UITheme.Place(wheel.pointer.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(14f, 14f));
        wheel.centre = UITheme.CreateHudLabel(wheel.root, "Choice", "PING", UITheme.HudLabelSize, UITheme.HudText, TextAnchor.MiddleCenter);
        UITheme.SetFont(wheel.centre, UITheme.FontRole.Data);
        UITheme.Place(wheel.centre.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 12f), new Vector2(150f, 30f));
        UITheme.AddCombatOutline(wheel.centre);
        wheel.hint = UITheme.CreateHudLabel(wheel.root, "Hint", hold ? "RELEASE TO SEND" : "TAP OR PRESS PING",
            UITheme.HudCaptionSize - 2, UITheme.HudMuted, TextAnchor.MiddleCenter);
        UITheme.SetFont(wheel.hint, UITheme.FontRole.Data);
        UITheme.Place(wheel.hint.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -14f), new Vector2(150f, 24f));
        UITheme.AddCombatOutline(wheel.hint);

        // A dedicated close target is needed on touch while the normal controls are hidden.
        if (TouchControls.UsingTouch)
        {
            Button close = UITheme.NewButton(wheel.root, "CANCEL", UITheme.ButtonStyle.Secondary,
                () => ChoosePingWheel(-1), UITheme.MenuCaptionSize, 36f);
            UITheme.Place((RectTransform)close.transform, new Vector2(0.5f, 0f), new Vector2(0f, -48f), new Vector2(130f, 36f));
        }
        pingWheel = wheel;
        GameInput.LookCaptured = true;
        RefreshPingWheel();
        GameSfx.Play2D(GameSfx.Ping, 0.02f);
    }

    // Local, every frame the wheel is up
    private void UpdatePingWheel()
    {
        PingWheel wheel = pingWheel;
        Player me = Player.Local;
        if (me == null || me.IsDead || !CanOpenSquadTools || Pause.paused || MenuDialog.IsOpen || ChatUI.IsTyping)
        {
            ClosePingWheel();
            return;
        }
        // The mouse moves a pointer that stays inside the ring; the stick points straight at a callout
        wheel.aim = Vector2.ClampMagnitude(wheel.aim + GameInput.Look.ReadValue<Vector2>() * WheelMouseScale, 1f);
        Vector2 stick = GameInput.LookStick.ReadValue<Vector2>();
        if (stick.sqrMagnitude > 0.16f) wheel.aim = Vector2.ClampMagnitude(stick, 1f);
        int count = wheel.segments.Length;
        int selected = -1;
        if (wheel.aim.magnitude >= WheelDeadZone)
        {
            float angle = Mathf.Repeat(Mathf.Atan2(wheel.aim.x, wheel.aim.y) * Mathf.Rad2Deg + 180f / count, 360f);
            selected = Mathf.Clamp(Mathf.FloorToInt(angle / (360f / count)), 0, count - 1);
            if (!wheel.enabled[selected]) selected = -1;
        }
        if (selected != wheel.selected)
        {
            wheel.selected = selected;
            if (selected >= 0) GameSfx.Play2D(GameSfx.Ping, 0.012f);
            RefreshPingWheel();
        }
        wheel.pointer.rectTransform.anchoredPosition = wheel.aim * WheelSize * 0.25f;

        if (wheel.hold)
        {
            if (!GameInput.Ping.IsPressed() && !TouchControls.IsHeld(GameInput.Ping)) ChoosePingWheel(wheel.selected);
        }
        else if (GameInput.Ping.WasPressedThisFrame() || TouchControls.WasPressed(GameInput.Ping)) ChoosePingWheel(wheel.selected);
    }

    private void RefreshPingWheel()
    {
        PingWheel wheel = pingWheel;
        for (int i = 0; i < wheel.segments.Length; i++)
        {
            bool on = i == wheel.selected;
            wheel.segments[i].color = on ? new Color(UITheme.HudAccent.r, UITheme.HudAccent.g, UITheme.HudAccent.b, 0.85f)
                : new Color(UITheme.HudSurface.r, UITheme.HudSurface.g, UITheme.HudSurface.b, wheel.enabled[i] ? 0.55f : 0.22f);
            wheel.segments[i].rectTransform.localScale = Vector3.one * (on ? 1.05f : 1f);
            wheel.labels[i].color = !wheel.enabled[i] ? UITheme.HudMuted * new Color(1f, 1f, 1f, 0.5f) : on ? Color.white : UITheme.HudText;
        }
        wheel.centre.text = wheel.selected >= 0 ? wheel.names[wheel.selected] : "PING";
    }

    // Sends the callout (or nothing, for -1) and closes the wheel
    private void ChoosePingWheel(int index)
    {
        PingWheel wheel = pingWheel;
        if (wheel == null) return;
        ClosePingWheel();
        if (index >= 0 && index < wheel.send.Length && wheel.enabled[index]) wheel.send[index]();
    }

    private void ClosePingWheel()
    {
        if (pingWheel != null && pingWheel.root != null) Destroy(pingWheel.root.gameObject);
        pingWheel = null;
        pingPressedAt = -1f;
        GameInput.LookCaptured = false;
    }

    private bool TryCurrentPingObjective(out Vector3 destination)
    {
        destination = default;
        Player me = Player.Local;
        return CanOpenSquadTools && me != null && !me.IsDead &&
            TryFacilityObjective(me.transform.position, out destination, out _);
    }

    private void PingCurrentObjective()
    {
        // A teammate can advance the mission while the wheel or dialog is open.
        if (TryCurrentPingObjective(out Vector3 destination)) SendContextPing(destination, PingCategory.Objective);
    }

    private void SendContextPing(Vector3 point, PingCategory category)
    {
        RPC_RequestPing(point, default, (byte)category);
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_RequestPing(Vector3 point, NetworkId target, byte category, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!IsCoop || State != GameState.Playing || CoopMigrationPaused) return;
        Player body = Player.FindPlayer(player);
        if (body == null || body.IsDead || !float.IsFinite(point.x) || !float.IsFinite(point.y) || !float.IsFinite(point.z) || (point - body.transform.position).sqrMagnitude > PingRange * PingRange) return;
        if (category > (byte)PingCategory.Regroup) return;
        if (target.IsValid)
        {
            if (!Runner.TryFindObject(target, out NetworkObject obj)) return;
            InfectedDrone infected = obj.GetComponent<InfectedDrone>();
            if (infected == null || infected.IsDead || (infected.transform.position - body.transform.position).sqrMagnitude > PingRange * PingRange) return;
            point = infected.transform.position;
            category = (byte)PingCategory.Enemy;
        }
        else if (category == (byte)PingCategory.Enemy) category = (byte)PingCategory.Position;
        float now = Time.unscaledTime;
        if (lastPingAt.TryGetValue(player, out float at) && now - at < PingCooldown * 0.8f) return;
        lastPingAt[player] = now;
        RPC_ShowPing(player, point, target, category);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ShowPing(PlayerRef from, Vector3 point, NetworkId target, byte category)
    {
        if (coopHudLayer == null && !BuildCoopHud()) return;
        // One ping per player: a new one replaces their last
        Ping ping = pings.Find(p => p.from == from);
        if (ping == null)
        {
            ping = NewPing(coopMarkerLayer);
            pings.Add(ping);
        }
        ping.from = from;
        ping.point = point;
        ping.target = target;
        ping.enemy = target.IsValid;
        ping.category = (PingCategory)category;
        ping.shownAt = Time.unscaledTime;
        Color color = PlayerCap.ColorFor(from.PlayerId);
        StylePing(ping, ping.enemy || ping.category == PingCategory.Assistance ? UITheme.Danger
            : ping.category == PingCategory.Objective || ping.category == PingCategory.Door ? UITheme.Warning : color);
        GameSfx.Play2D(ping.enemy ? GameSfx.PingEnemy : GameSfx.Ping, 0.045f);
    }

    // Every client, from UpdateCoopMarkers (LateUpdate): each ping's marker, until it runs out (or its infected dies)
    private void UpdateCoopPings()
    {
        Camera cam = CoopViewCamera();
        for (int i = pings.Count - 1; i >= 0; i--)
        {
            Ping ping = pings[i];
            float age = Time.unscaledTime - ping.shownAt;
            Vector3 world = ping.point + Vector3.up * 0.4f;
            bool gone = age >= PingSeconds;
            if (!gone && ping.enemy)
            {
                InfectedDrone infected = Runner.TryFindObject(ping.target, out NetworkObject obj) ? obj.GetComponent<InfectedDrone>() : null;
                if (infected == null || infected.IsDead) gone = true;
                else world = infected.CombatTransform.position + Vector3.up * 1.2f;
            }
            if (gone)
            {
                Destroy(ping.card.Root.gameObject);
                pings.RemoveAt(i);
                continue;
            }
            UpdatePingMarker(ping, coopHudLayer, cam, world, age, PingSeconds);
        }
    }

    private Ping NewPing(RectTransform layer)
    {
        Ping ping = new Ping();
        ping.card = NewObjectiveHudMarker("Ping", layer);
        ping.group = ping.card.Root.gameObject.AddComponent<CanvasGroup>();
        ping.group.blocksRaycasts = false;
        return ping;
    }

    // A fresh ping on its card: its colour, and the icon for what it marks
    private static void StylePing(Ping ping, Color color)
    {
        ObjectiveHudMarker card = ping.card;
        card.Accent.color = card.Icon.color = card.Arrow.color = card.Fill.color = color;
        card.Icon.sprite = UITheme.OutbreakMarkerIcon(ping.enemy ? UITheme.MarkerIcon.Enemy
            : ping.category == PingCategory.Assistance ? UITheme.MarkerIcon.Revive
            : ping.category == PingCategory.Energy ? UITheme.MarkerIcon.Energy
            : ping.category == PingCategory.Door ? UITheme.MarkerIcon.Door
            : ping.category == PingCategory.Objective ? UITheme.MarkerIcon.Waypoint
            : ping.category == PingCategory.Regroup ? UITheme.MarkerIcon.Regroup : UITheme.MarkerIcon.Position);
        card.Positioned = false;
        ping.shownKey = -1;
    }

    // Every frame for each ping, Outbreak's and team modes': who sent it, what it is and how far, its track
    // running down over its life, a pop as it appears and a fade over its last second
    private void UpdatePingMarker(Ping ping, RectTransform layer, Camera cam, Vector3 world, float age, float life)
    {
        ObjectiveHudMarker card = ping.card;
        bool show = cam != null;
        if (card.Root.gameObject.activeSelf != show) card.Root.gameObject.SetActive(show);
        if (!show) { card.Positioned = false; return; }
        float distance = Vector3.Distance(cam.transform.position, world);
        PrepareMarker(card, cam, world, distance);
        int metres = Mathf.Min(9999, Mathf.RoundToInt(distance));
        int key = metres * 2 + (card.Compact ? 1 : 0);
        if (key != ping.shownKey)
        {
            ping.shownKey = key;
            string kind = ping.enemy ? "ENEMY" : ping.category == PingCategory.Position ? "MARKED" : ping.category.ToString().ToUpperInvariant();
            SetMarkerText(card, CoopName(ping.from), card.Compact ? metres + "m" : kind + " \u00B7 " + metres + "m");
        }
        card.Fill.fillAmount = Mathf.Clamp01(1f - age / life);
        float pop = 1f + (TouchControls.UsingTouch ? .08f : .2f) * Mathf.Clamp01(1f - age / .25f);
        PlaceMarker(layer, card, cam, world, true, HudFeedback.DecorativeMotion && GameSettings.HudAnimations ? pop : 1f);
        ping.group.alpha = Mathf.Clamp01(life - age);
    }

    #region Edge markers

    // Every Outbreak HUD marker (and team ping) is the golden cap's marker card (Manager.CapObjectives.cs),
    // over a point in the world or held at the screen's edge with its arrow pointing the way when the point
    // is out of view or behind. Per marker, each frame: PrepareMarker (full or compact), SetMarkerText, then
    // PlaceMarker. Cards placed earlier in the frame keep their spot and later ones step aside, as they do
    // round the HUD panels and touch controls (ClearMarkers resets this once a frame, so placement order is
    // priority). layer: a safe-area HUD layer, so markers keep clear of notches and rounded corners.
    private readonly Rect[] aimExclusion = new Rect[1];
    private readonly List<Rect> markerExclusions = new List<Rect>(16);
    private Camera hudCanvasCamera;
    private bool hudCanvasCameraKnown;

    private void ClearMarkers(RectTransform layer)
    {
        markerExclusions.Clear();
        Vector2 size = layer.rect.size;
        float top = size.y * .5f, right = size.x * .5f;
        // The kill feed, and the touch controls in the bottom corners
        markerExclusions.Add(FeedbackUI.FeedBounds(right, top));
        if (!TouchControls.UsingTouch) return;
        TouchControls.ReserveControls(markerExclusions, layer, HudCanvasCamera(layer));
    }

    // Keeps this frame's markers off a HUD panel (if it's showing)
    private void ExcludeFromMarkers(RectTransform layer, RectTransform panel) => AddHudExclusion(markerExclusions, layer, panel);

    // Full card near the point and looked at, compact (icon and distance) when far or off to the side;
    // fullWithin (when above 0): full only within that distance instead
    private void PrepareMarker(ObjectiveHudMarker marker, Camera cam, Vector3 world, float distance, float fullWithin = 0f)
    {
        Vector3 view = cam.WorldToViewportPoint(world);
        bool compact = fullWithin > 0f ? distance > fullWithin + (marker.Compact ? -1f : 1f)
            : ObjectiveMarkerCompact(marker.Compact, distance, MarkerDirection(view), view.z <= 0f);
        if (compact != marker.Compact || marker.Root.sizeDelta.x != (compact ? CompactMarkerWidth : marker.Width))
            LayoutObjectiveMarker(marker, compact, marker.Width);
    }

    // The card's two lines; a full card widens (in steps, so it doesn't twitch) to fit them
    private static void SetMarkerText(ObjectiveHudMarker marker, string title, string detail)
    {
        bool changed = false;
        if (marker.Title.text != title) { marker.Title.text = title; changed = true; }
        if (marker.Detail.text != detail) { marker.Detail.text = detail; changed = true; }
        if (marker.Compact || (!changed && marker.Root.sizeDelta.x == marker.Width)) return;
        float fit = 62f + Mathf.Max(marker.Title.preferredWidth, marker.Detail.preferredWidth);
        float width = Mathf.Clamp(Mathf.Ceil(fit / 16f) * 16f, ObjectiveMarkerWidth, 340f);
        if (width == marker.Width && marker.Root.sizeDelta.x == width) return;
        marker.Width = width;
        LayoutObjectiveMarker(marker, false, width);
    }

    private static Vector2 MarkerDirection(Vector3 view)
    {
        Vector2 dir = new Vector2(view.x - .5f, view.y - .5f);
        if (view.z <= 0f) dir = -dir;
        return dir.sqrMagnitude < .0001f ? Vector2.down : dir;
    }

    // As the golden cap's markers: clamped inside the layer, stepped aside from what's already placed,
    // eased into place, and the arrow shows the way when off screen or pushed away from the point.
    // edge false: hidden while off screen instead of held at the edge.
    private void PlaceMarker(RectTransform layer, ObjectiveHudMarker marker, Camera cam, Vector3 world, bool edge = true, float pulse = 1f)
    {
        Vector3 view = cam.WorldToViewportPoint(world);
        Vector2 dir = MarkerDirection(view);
        // Through screen space, so a layer inset for a notch still lines up with the world
        RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, new Vector2(view.x * Screen.width, view.y * Screen.height),
            HudCanvasCamera(layer), out Vector2 at);
        at -= layer.rect.center;
        Vector2 size = layer.rect.size;
        SizeMarker(marker, size, pulse);
        Vector2 half = Vector2.Max(Vector2.one * 20f, size * .5f - marker.Half - new Vector2(24f, 42f));
        bool offscreen = view.z <= 0f || Mathf.Abs(at.x) > half.x || Mathf.Abs(at.y) > half.y;
        if (offscreen && !edge) { HideMarker(marker); return; }
        if (!marker.Root.gameObject.activeSelf) marker.Root.gameObject.SetActive(true);
        if (offscreen)
        {
            Vector2 way = dir.normalized;
            at = way * Mathf.Min(half.x / Mathf.Max(.001f, Mathf.Abs(way.x)), half.y / Mathf.Max(.001f, Mathf.Abs(way.y)));
        }
        Vector2 margin = marker.Half + Vector2.one * 22f;
        Vector2 target = HudRules.ObjectiveMarkerPosition(at, margin, size, markerExclusions);
        if (!marker.Positioned || (target - marker.Smoothed).sqrMagnitude > 160000f) marker.Smoothed = target;
        else marker.Smoothed = Vector2.Lerp(marker.Smoothed, target, 1f - Mathf.Exp(-Time.unscaledDeltaTime / .035f));
        marker.Positioned = true;
        marker.Smoothed = HudRules.ObjectiveMarkerPosition(marker.Smoothed, margin, size, markerExclusions);
        // If every slot is occupied, keep the sight clear even when cards have to overlap.
        if (layer == coopHudLayer && aimExclusion[0].Overlaps(new Rect(marker.Smoothed - margin, margin * 2f)))
            marker.Smoothed = HudRules.ObjectiveMarkerPosition(marker.Smoothed, margin, size, aimExclusion);
        marker.Root.anchoredPosition = marker.Smoothed;
        markerExclusions.Add(new Rect(marker.Smoothed - marker.Half - Vector2.one * 12f, marker.Half * 2f + Vector2.one * 24f));
        Vector2 displacement = at - marker.Smoothed;
        bool point = offscreen || displacement.sqrMagnitude > 400f;
        if (marker.Arrow.gameObject.activeSelf != point) marker.Arrow.gameObject.SetActive(point);
        if (point) PointObjectiveMarkerArrow(marker, offscreen ? dir.normalized : displacement.normalized);
    }

    // Hides a marker; it snaps (rather than eases) into place when it next shows
    private static void HideMarker(ObjectiveHudMarker marker)
    {
        if (marker == null) return;
        marker.Positioned = false;
        if (marker.Root.gameObject.activeSelf) marker.Root.gameObject.SetActive(false);
    }

    private Camera HudCanvasCamera(RectTransform layer)
    {
        if (hudCanvasCameraKnown) return hudCanvasCamera;
        Canvas canvas = layer.GetComponentInParent<Canvas>();
        canvas = canvas != null ? canvas.rootCanvas : null;
        hudCanvasCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        hudCanvasCameraKnown = true;
        return hudCanvasCamera;
    }

    #endregion
}

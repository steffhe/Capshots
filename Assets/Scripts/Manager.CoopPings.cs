// Outbreak pings, local to every client apart from the relay: the Ping key (Q or the middle mouse
// button, D-pad left, the touch PING button; GameInput.Ping) marks what the local survivor looks at for the whole squad: an
// infected near the aim (the marker follows it until it dies) or a spot in the world. The pinger's game
// picks the target, the host checks the pinger is in the run and not pinging too fast, then tells
// everyone (RPC_ShowPing). Each ping is a HUD marker in the pinger's colour with what it is, who sent it
// and the distance, held at the screen's edge with an arrow when out of view, for 8 seconds; one per
// player at a time. Also the shared marker and edge-clamped placement that the downed squadmate markers
// and the team pings of team modes (Manager.TeamPings.cs) use.
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.UI;

public partial class Manager
{
    private const float PingRange = 150f, PingSeconds = 8f, PingCooldown = 0.6f, PingEnemyRadius = 1.6f;
    private const float PingMarkerSize = 26f, PingMarkerMargin = 70f;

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
        public RectTransform root;
        public Image back, arrow;
        public Text glyph, info;
        public string shown;
        public int shownMetres = -1;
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
        if (MenuDialog.IsOpen || Pause.paused || GameInput.Blocked) { pingPressedAt = -1f; return; }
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
        Vector3 objective, doorPoint = here;
        bool hasObjective = TryFacilityGuidance(here, out objective, out _);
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
            () => SendContextPing(objective, PingCategory.Objective),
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
            ping = NewPing(coopHudLayer);
            pings.Add(ping);
        }
        ping.from = from;
        ping.point = point;
        ping.target = target;
        ping.enemy = target.IsValid;
        ping.category = (PingCategory)category;
        ping.shownAt = Time.unscaledTime;
        ping.shown = null;
        Color color = PlayerCap.ColorFor(from.PlayerId);
        ping.back.color = ping.enemy || ping.category == PingCategory.Assistance ? UITheme.Danger
            : ping.category == PingCategory.Objective || ping.category == PingCategory.Door ? UITheme.Warning : color;
        ping.arrow.color = ping.back.color;
        ping.glyph.text = ping.enemy ? "!" : ping.category == PingCategory.Assistance ? "+" :
            ping.category == PingCategory.Energy ? "E" : ping.category == PingCategory.Door ? "D" :
            ping.category == PingCategory.Objective ? "O" : ping.category == PingCategory.Regroup ? "R" : "";
        GameSfx.Play2D(ping.enemy ? GameSfx.PingEnemy : GameSfx.Ping, 0.045f);
    }

    // Every client, from UpdateCoopHudPanels: each ping's marker, until it runs out (or its infected dies)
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
                Destroy(ping.root.gameObject);
                pings.RemoveAt(i);
                continue;
            }

            bool show = cam != null;
            if (ping.root.gameObject.activeSelf != show) ping.root.gameObject.SetActive(show);
            if (!show) continue;
            PlaceMarker(coopHudLayer, ping.root, ping.arrow, cam, world, PingMarkerMargin, PingMarkerSize);
            // A pop as it appears, and a fade over its last second
            float pop = 1f + 0.5f * Mathf.Clamp01(1f - age / 0.25f);
            ping.root.localScale = Vector3.one * (HudFeedback.DecorativeMotion && GameSettings.HudAnimations ? pop : 1f);
            float alpha = Mathf.Clamp01(PingSeconds - age);
            Color back = ping.back.color;
            back.a = alpha;
            ping.back.color = back;
            ping.info.color = new Color(UITheme.HudText.r, UITheme.HudText.g, UITheme.HudText.b, alpha);

            int metres = Mathf.RoundToInt(Vector3.Distance(cam.transform.position, world));
            if (ping.shown == null || ping.shownMetres != metres)
            {
                string kind = ping.category == PingCategory.Position ? "" : ping.category.ToString().ToUpperInvariant() + " / ";
                ping.shownMetres = metres;
                ping.shown = $"{kind}{CoopName(ping.from)}\n{metres} m";
                ping.info.text = ping.shown;
            }
        }
    }

    private Ping NewPing(RectTransform layer)
    {
        Ping ping = new Ping();
        ping.root = UITheme.NewRect("Ping", layer);
        UITheme.Place(ping.root, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(PingMarkerSize, PingMarkerSize));
        ping.back = UITheme.NewImage("Back", ping.root, Color.white, PingMarkerSize / 2f);
        UITheme.Stretch(ping.back.rectTransform);
        UITheme.AddShadow(ping.back, 0.5f);
        ping.glyph = UITheme.CreateHudLabel(ping.root, "Glyph", "", UITheme.HudCaptionSize + 4, Color.white, TextAnchor.MiddleCenter);
        UITheme.SetFont(ping.glyph, UITheme.FontRole.Data);
        UITheme.Stretch(ping.glyph.rectTransform);
        ping.info = UITheme.CreateHudLabel(ping.root, "Info", "", UITheme.HudCaptionSize, UITheme.HudText, TextAnchor.UpperCenter);
        UITheme.SetFont(ping.info, UITheme.FontRole.Data);
        ping.info.horizontalOverflow = HorizontalWrapMode.Overflow;
        UITheme.Place(ping.info.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, -24f), new Vector2(160f, 40f));
        UITheme.AddCombatOutline(ping.info);
        ping.arrow = NewMarkerArrow(ping.root);
        return ping;
    }

    #region Edge markers

    // Puts a HUD marker over a point in the world, or at the edge of the screen (margin in) with its
    // arrow pointing the way when the point is out of view or behind. layer: the safe-area Outbreak
    // HUD layer. Markers placed earlier in the frame keep their spot; later ones step aside
    // (ClearMarkers resets this once a frame, so placement order is priority).
    private void PlaceMarker(RectTransform layer, RectTransform root, Image arrow, Camera cam, Vector3 world, float margin, float size)
    {
        Vector2 half = layer.rect.size / 2f - new Vector2(margin, margin);
        if (TouchControls.UsingTouch) half = Vector2.Min(half, new Vector2(layer.rect.width * 0.24f, layer.rect.height * 0.27f));
        half = Vector2.Max(half, Vector2.one);
        Vector3 view = cam.WorldToViewportPoint(world);
        // Through screen space, so a layer inset for a notch still lines up with the world
        RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, new Vector2(view.x * Screen.width, view.y * Screen.height),
            HudCanvasCamera(layer), out Vector2 at);
        at -= layer.rect.center;
        bool inside = view.z > 0f && Mathf.Abs(at.x) <= half.x && Mathf.Abs(at.y) <= half.y;
        Vector2 way = Vector2.zero;
        if (!inside)
        {
            way = new Vector2(view.x - 0.5f, view.y - 0.5f);
            if (view.z < 0f) way = -way;
            if (way.sqrMagnitude < 0.0001f) way = Vector2.down;
            way.Normalize();
            float scale = Mathf.Min(Mathf.Abs(way.x) > 0.0001f ? half.x / Mathf.Abs(way.x) : float.MaxValue,
                                    Mathf.Abs(way.y) > 0.0001f ? half.y / Mathf.Abs(way.y) : float.MaxValue);
            at = way * scale;
        }
        root.anchoredPosition = Declutter(at, half);
        if (arrow.gameObject.activeSelf != !inside) arrow.gameObject.SetActive(!inside);
        if (inside) return;
        arrow.rectTransform.anchoredPosition = way * (size * 0.5f + 12f);
        arrow.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(way.y, way.x) * Mathf.Rad2Deg - 90f);
    }

    // Marker icon plus its two-line label underneath
    private const float MarkerClearX = 96f, MarkerClearY = 56f;
    private readonly List<Vector2> placedMarkers = new List<Vector2>();
    private Camera hudCanvasCamera;
    private bool hudCanvasCameraKnown;

    private void ClearMarkers() => placedMarkers.Clear();

    // Steps a marker vertically (down near the top edge, else up) until it no longer covers an
    // earlier one; it stays inside the layer even if that means a little overlap
    private Vector2 Declutter(Vector2 at, Vector2 half)
    {
        float step = at.y > half.y - MarkerClearY ? -MarkerClearY : MarkerClearY;
        for (int pass = 0; pass <= placedMarkers.Count; pass++)
        {
            bool moved = false;
            foreach (Vector2 other in placedMarkers)
            {
                if (Mathf.Abs(at.x - other.x) >= MarkerClearX || Mathf.Abs(at.y - other.y) >= MarkerClearY) continue;
                at.y = other.y + step;
                moved = true;
            }
            if (!moved) break;
        }
        at.y = Mathf.Clamp(at.y, -half.y, half.y);
        placedMarkers.Add(at);
        return at;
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

    private static Image NewMarkerArrow(RectTransform root)
    {
        Image arrow = UITheme.NewImage("Arrow", root, Color.white, 0f);
        arrow.sprite = ArrowSprite();
        RectTransform rect = arrow.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(18f, 18f);
        arrow.gameObject.SetActive(false);
        return arrow;
    }

    #endregion
}

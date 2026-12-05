// Outbreak pings, local to every client apart from the relay: the Ping key (Q or the middle mouse
// button, D-pad left, the touch PING button; GameInput.Ping) marks what the local survivor looks at for the whole squad: an
// infected near the aim (the marker follows it until it dies) or a spot in the world. The pinger's game
// picks the target, the host checks the pinger is in the run and not pinging too fast, then tells
// everyone (RPC_ShowPing). Each ping is a HUD marker in the pinger's colour with what it is, who sent it
// and the distance, held at the screen's edge with an arrow when out of view, for 8 seconds; one per
// player at a time. Also the shared edge-clamped marker placement the downed squadmate markers use.
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.UI;

public partial class Manager
{
    private const float PingRange = 150f, PingSeconds = 8f, PingCooldown = 0.6f, PingEnemyRadius = 1.6f;
    private const float PingMarkerSize = 26f, PingMarkerMargin = 70f;

    private class Ping
    {
        public PlayerRef from;
        public Vector3 point;
        public NetworkId target;
        public bool enemy;
        public float shownAt;
        public RectTransform root;
        public Image back, arrow;
        public Text glyph, info;
        public string shown;
    }

    private readonly List<Ping> pings = new List<Ping>();
    // Host: when each player last pinged, so nobody can flood the squad's screens
    private readonly Dictionary<PlayerRef, float> lastPingAt = new Dictionary<PlayerRef, float>();
    private float localPingAt = -10f;

    // The camera the local player sees through: their drone's, or the map camera (following a
    // squadmate while eliminated)
    private Camera CoopViewCamera() => Player.Local != null ? Player.Local.normalCam : mapCamera;

    // Local, every frame in Outbreak: the Ping key marks an infected near the aim, or the spot looked at
    private void UpdateCoopPingInput()
    {
        if (!GameInput.Pressed(GameInput.Ping) || MenuDialog.IsOpen || Pause.paused) return;
        Player me = Player.Local;
        if (me == null || me.IsDead || State != GameState.Playing || Object == null || !Object.IsValid || CoopMigrationPaused) return;
        if (Time.unscaledTime - localPingAt < PingCooldown) return;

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
        RPC_RequestPing(enemy != null ? enemy.transform.position : hit.point, enemy != null ? enemy.Object.Id : default);
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_RequestPing(Vector3 point, NetworkId target, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!IsCoop || State != GameState.Playing || CoopMigrationPaused) return;
        Player body = Player.FindPlayer(player);
        if (body == null || body.IsDead || !float.IsFinite(point.x) || !float.IsFinite(point.y) || !float.IsFinite(point.z) || (point - body.transform.position).sqrMagnitude > PingRange * PingRange) return;
        float now = Time.unscaledTime;
        if (lastPingAt.TryGetValue(player, out float at) && now - at < PingCooldown * 0.8f) return;
        lastPingAt[player] = now;
        RPC_ShowPing(player, point, target);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ShowPing(PlayerRef from, Vector3 point, NetworkId target)
    {
        if (coopHudLayer == null && !BuildCoopHud()) return;
        // One ping per player: a new one replaces their last
        Ping ping = pings.Find(p => p.from == from);
        if (ping == null)
        {
            ping = NewPing();
            pings.Add(ping);
        }
        ping.from = from;
        ping.point = point;
        ping.target = target;
        ping.enemy = target.IsValid;
        ping.shownAt = Time.unscaledTime;
        ping.shown = null;
        Color color = PlayerCap.ColorFor(from.PlayerId);
        ping.back.color = ping.enemy ? UITheme.Danger : color;
        ping.arrow.color = ping.back.color;
        ping.glyph.text = ping.enemy ? "!" : "";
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
            string label = $"{(ping.enemy ? "ENEMY" : CoopName(ping.from))}\n{metres} m";
            if (ping.shown != label)
            {
                ping.shown = label;
                ping.info.text = label;
            }
        }
    }

    private Ping NewPing()
    {
        Ping ping = new Ping();
        ping.root = UITheme.NewRect("Ping", coopHudLayer);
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
    // arrow pointing the way when the point is out of view or behind. layer: a full-screen rect.
    private static void PlaceMarker(RectTransform layer, RectTransform root, Image arrow, Camera cam, Vector3 world, float margin, float size)
    {
        Vector2 half = layer.rect.size / 2f - new Vector2(margin, margin);
        Vector3 view = cam.WorldToViewportPoint(world);
        Vector2 at = new Vector2((view.x - 0.5f) * layer.rect.width, (view.y - 0.5f) * layer.rect.height);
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
        root.anchoredPosition = at;
        if (arrow.gameObject.activeSelf != !inside) arrow.gameObject.SetActive(!inside);
        if (inside) return;
        arrow.rectTransform.anchoredPosition = way * (size * 0.5f + 12f);
        arrow.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(way.y, way.x) * Mathf.Rad2Deg - 90f);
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

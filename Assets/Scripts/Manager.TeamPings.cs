// Team pings in Team Deathmatch, Team Cap Grab and Domination, local to every client apart from the relay:
// a tap of the Ping key (as in Outbreak, Manager.CoopPings.cs) marks an enemy in sight near the aim, or the
// spot looked at, for the pinger's team only. The pinger's game picks the target; the host checks the pinger
// is alive, not pinging too fast, and that an enemy ping has a living opponent beside it, then tells each
// person on the team (RPC_ShowTeamPing). An enemy ping marks where they were seen, not where they go, so it
// never tracks anyone through walls. Markers share the Outbreak pings' look and edge placement.
using System.Collections.Generic;
using Fusion;
using UnityEngine;

public partial class Manager
{
    private const float TeamPingSeconds = 6f, TeamEnemyPingSeconds = 4f, TeamEnemyConfirmRadius = 3f;

    private RectTransform teamPingLayer;
    private readonly List<Ping> teamPings = new List<Ping>();

    private bool CanTeamPing => IsTeamMode && !InRange && Object != null && Object.IsValid && State == GameState.Playing && !matchEnded;

    // Local, every frame
    private void UpdateTeamPings()
    {
        if (!IsTeamMode) return;
        if (CanTeamPing && !MenuDialog.IsOpen && !Pause.paused && !GameInput.Blocked && GameInput.Pressed(GameInput.Ping))
            PingTeamTarget();

        if (teamPings.Count == 0) return;
        Player me = Player.Local;
        Camera cam = me != null && !me.IsDead && replayView == null && CanTeamPing ? me.normalCam : null;
        ClearMarkers();
        for (int i = teamPings.Count - 1; i >= 0; i--)
        {
            Ping ping = teamPings[i];
            float age = Time.unscaledTime - ping.shownAt;
            float life = ping.enemy ? TeamEnemyPingSeconds : TeamPingSeconds;
            if (age >= life)
            {
                Destroy(ping.root.gameObject);
                teamPings.RemoveAt(i);
                continue;
            }
            bool show = cam != null;
            if (ping.root.gameObject.activeSelf != show) ping.root.gameObject.SetActive(show);
            if (!show) continue;
            Vector3 world = ping.point + Vector3.up * 0.4f;
            PlaceMarker(teamPingLayer, ping.root, ping.arrow, cam, world, PingMarkerMargin, PingMarkerSize);
            float pop = 1f + 0.5f * Mathf.Clamp01(1f - age / 0.25f);
            ping.root.localScale = Vector3.one * (HudFeedback.DecorativeMotion && GameSettings.HudAnimations ? pop : 1f);
            float alpha = Mathf.Clamp01(life - age);
            Color back = ping.back.color;
            back.a = alpha;
            ping.back.color = back;
            ping.info.color = new Color(UITheme.HudText.r, UITheme.HudText.g, UITheme.HudText.b, alpha);
            int metres = Mathf.RoundToInt(Vector3.Distance(cam.transform.position, world));
            if (ping.shown == null || ping.shownMetres != metres)
            {
                ping.shownMetres = metres;
                ping.shown = $"{(ping.enemy ? "ENEMY / " : "")}{CoopName(ping.from)}\n{metres} m";
                ping.info.text = ping.shown;
            }
        }
    }

    private void PingTeamTarget()
    {
        Player me = Player.Local;
        if (me == null || me.IsDead || me.normalCam == null || Time.unscaledTime - localPingAt < PingCooldown) return;
        Transform view = me.normalCam.transform;
        Vector3 origin = view.position, direction = view.forward;
        int mask = ~((1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer) | (1 << Layers.Hitbox) | (1 << Layers.Gun)
                     | (1 << Layers.LocalGun) | (1 << Layers.Glass) | (1 << Layers.Ragdoll));
        bool hitWorld = Physics.Raycast(origin, direction, out RaycastHit hit, PingRange, mask, QueryTriggerInteraction.Ignore);
        float reach = hitWorld ? hit.distance : PingRange;

        // The opponent closest to the line of sight, in front of whatever it hit (so never through a wall)
        Player enemy = null;
        float best = 1f;
        foreach (Player other in Player.All)
        {
            if (other == null || other == me || other.IsDead || !AreEnemies(me.ActorId, other.ActorId)) continue;
            Vector3 centre = other.transform.position;
            float along = Vector3.Dot(centre - origin, direction);
            if (along <= 0f || along > reach + 1.5f) continue;
            float off = Vector3.Distance(centre, origin + direction * along) / (PingEnemyRadius * (1f + along / 40f));
            if (off >= best) continue;
            best = off;
            enemy = other;
        }
        if (enemy == null && !hitWorld) return;
        localPingAt = Time.unscaledTime;
        RPC_RequestTeamPing(enemy != null ? enemy.transform.position : hit.point, enemy != null);
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_RequestTeamPing(Vector3 point, bool enemy, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!CanTeamPing || !Stats.TryGet(player, out PlayerStats sender)) return;
        Player body = Player.FindPlayer(player);
        if (body == null || body.IsDead || !float.IsFinite(point.x) || !float.IsFinite(point.y) || !float.IsFinite(point.z)
            || (point - body.transform.position).sqrMagnitude > PingRange * PingRange) return;
        float now = Time.unscaledTime;
        if (lastPingAt.TryGetValue(player, out float at) && now - at < PingCooldown * 0.8f) return;
        if (enemy)
        {
            // Only a living opponent right there makes it an enemy ping; it marks where they are now
            Player found = null;
            float nearest = TeamEnemyConfirmRadius * TeamEnemyConfirmRadius;
            foreach (Player other in Player.All)
            {
                if (other == null || other.IsDead || !Stats.TryGet(other.Owner, out PlayerStats them) || them.Team == sender.Team) continue;
                float distance = (other.transform.position - point).sqrMagnitude;
                if (distance > nearest) continue;
                nearest = distance;
                found = other;
            }
            enemy = found != null;
            if (found != null) point = found.transform.position;
        }
        lastPingAt[player] = now;
        foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
        {
            if (!IsBot(entry.Key) && entry.Value.Team == sender.Team) RPC_ShowTeamPing(entry.Key, player, point, enemy);
        }
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ShowTeamPing([RpcTarget] PlayerRef target, PlayerRef from, Vector3 point, bool enemy)
    {
        if (teamPingLayer == null && !BuildTeamPingLayer()) return;
        // One ping per player: a new one replaces their last
        Ping ping = teamPings.Find(p => p.from == from);
        if (ping == null)
        {
            ping = NewPing(teamPingLayer);
            teamPings.Add(ping);
        }
        ping.from = from;
        ping.point = point;
        ping.enemy = enemy;
        ping.category = enemy ? PingCategory.Enemy : PingCategory.Position;
        ping.shownAt = Time.unscaledTime;
        ping.shown = null;
        ping.back.color = enemy ? UITheme.Danger : UITheme.HudAccent;
        ping.arrow.color = ping.back.color;
        ping.glyph.text = enemy ? "!" : "";
        GameSfx.Play2D(enemy ? GameSfx.PingEnemy : GameSfx.Ping, 0.045f);
    }

    private bool BuildTeamPingLayer()
    {
        Transform parent = clock != null && clock.transform.parent != null ? clock.transform.parent
            : Hud != null ? Hud.transform.parent : null;
        if (parent == null) return false;
        teamPingLayer = UITheme.NewRect("Team Pings", parent);
        UITheme.Stretch(teamPingLayer);
        teamPingLayer.gameObject.AddComponent<MenuSafeArea>();
        UITheme.IsolateCanvas(teamPingLayer);
        return true;
    }
}

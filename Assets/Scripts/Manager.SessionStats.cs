using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Client-side session stats and rivalries (Core/SessionStats): every machine counts its own
// head-to-head record from the kill feed and adds each finished match's final scoreboard, so the
// record carries from map to map in the same room. The results screen's SESSION tab shows the
// standings, the session MVP and the local player's rivals; the death card shows the session record
// against the killer from the second map on. Nothing is networked, so host migration and bots need
// no handling: names are the key.
public partial class Manager
{
    private bool sessionMatchCounted;

    private bool TracksSession => !IsCoop && !InRange;

    private void UseSession()
    {
        string key = Runner != null && Runner.SessionInfo != null && Runner.SessionInfo.IsValid ? Runner.SessionInfo.Name : "local";
        SessionStats.Use(key);
    }

    // From RPC_KillFeed, for a counted kill by another player
    private void CountSessionDuel(int killer, int victim, int me)
    {
        if (!TracksSession) return;
        UseSession();
        if (killer == me && victim != me) SessionStats.CountDuel(GetPlayerName(victim), true);
        else if (victim == me && killer >= 0 && killer != me) SessionStats.CountDuel(GetPlayerName(killer), false);
    }

    // The death card's tag: the session record against the killer, once an earlier map is in the books
    private string SessionDeathTag(int killer)
    {
        if (!TracksSession || SessionStats.Matches == 0) return null;
        UseSession();
        SessionStats.Entry entry = SessionStats.Find(GetPlayerName(killer));
        return entry == null ? null : "SESSION " + SessionStats.Record(entry);
    }

    // Once per match, as its results open
    private void CountSessionMatch()
    {
        if (sessionMatchCounted || !TracksSession) return;
        sessionMatchCounted = true;
        UseSession();
        var lines = new List<SessionStats.MatchLine>();
        foreach (PlayerInfo player in playerInfo)
        {
            lines.Add(new SessionStats.MatchLine
            {
                name = player.profile.username,
                won = IsMatchWinner(player.actor),
                points = player.kills,
                capshots = player.capshots,
                deaths = player.deaths,
            });
        }
        SessionStats.CountMatch(lines);
    }

    private bool HasSessionPage => TracksSession && SessionStats.Matches >= 2;

    private void BuildSessionPanel(RectTransform panel, int me)
    {
        string myName = GetPlayerName(me);
        SessionStats.Entry mvp = SessionStats.Mvp();
        string heading = $"SESSION  /  {SessionStats.Matches} MAPS" +
            (mvp != null ? $"  ·  MVP <color={UITheme.Hex(UITheme.Capshot)}>{TextRules.Escape(mvp.name).ToUpperInvariant()}</color>" : "");
        Text title = ResultText(panel, "Heading", heading, 22, UITheme.AccentText, 9f, 32f, right: .62f);
        title.supportRichText = true;
        title.rectTransform.offsetMin += new Vector2(20f, 0f);

        var rivals = new List<string>();
        SessionStats.Entry nemesis = SessionStats.Nemesis(myName), prey = SessionStats.Prey(myName);
        if (nemesis != null) rivals.Add($"NEMESIS {TextRules.Escape(nemesis.name).ToUpperInvariant()} {SessionStats.Record(nemesis)}");
        if (prey != null) rivals.Add($"FAVOURITE TARGET {TextRules.Escape(prey.name).ToUpperInvariant()} {SessionStats.Record(prey)}");
        Text rivalry = ResultText(panel, "Rivals", rivals.Count > 0 ? string.Join("  ·  ", rivals) : "NO RIVALRIES YET",
            16, UITheme.MutedText, 12f, 28f, TextAnchor.MiddleRight, .5f, 1f);
        rivalry.rectTransform.offsetMax -= new Vector2(20f, 0f);

        string[] labels = { "MAPS", "WINS", "POINTS", "CAPSHOTS", "DEATHS", "VS YOU" };
        const float firstColumn = .4f, columnWidth = .1f;
        for (int i = 0; i < labels.Length; i++)
        {
            float left = firstColumn + i * columnWidth;
            ResultText(panel, labels[i], labels[i], 15, UITheme.MutedText, 48f, 23f, TextAnchor.MiddleCenter, left, left + columnWidth);
        }

        List<SessionStats.Entry> standings = SessionStats.Standings();
        float viewportHeight = Mathf.Max(100f, panel.rect.height - 82f);
        Image viewport = UITheme.NewImage("Session Rows", panel, Color.clear, 0f);
        viewport.raycastTarget = true;
        UITheme.Row(viewport.rectTransform, 76f, viewportHeight);
        viewport.gameObject.AddComponent<RectMask2D>();
        const float rowHeight = 46f;
        RectTransform content = NewLayer("Content", new Vector2(0f, 1f), Vector2.zero, viewport.transform);
        UITheme.Row(content, 0f, Mathf.Max(viewportHeight, standings.Count * rowHeight));
        ScrollRect scroll = viewport.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport.rectTransform;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 38f;

        if (MenuNavigation.UsingGamepad && standings.Count * rowHeight > viewportHeight)
            title.text += $"<size=15><color={UITheme.Hex(UITheme.MutedText)}>  /  RIGHT STICK SCROLLS</color></size>";

        for (int i = 0; i < standings.Count; i++)
        {
            SessionStats.Entry entry = standings[i];
            bool mine = entry.name == myName;
            bool isMvp = entry == mvp;
            Image row = UITheme.NewImage("Session row", content, mine ? UITheme.Track : UITheme.Surface, 6f);
            UITheme.Row(row.rectTransform, i * rowHeight, rowHeight - 6f, .015f, .985f);
            string name = $"{i + 1}   {TextRules.Escape(entry.name)}" + (mine ? "  /  YOU" : "") + (isMvp ? "  ·  MVP" : "");
            Text nameText = ResultText(row.transform, "Name", name, 19, isMvp ? UITheme.Capshot : mine ? UITheme.AccentText : UITheme.TextColor,
                4f, 32f, right: firstColumn - .02f);
            nameText.rectTransform.offsetMin += new Vector2(14f, 0f);
            string[] values =
            {
                entry.matches.ToString(), entry.wins.ToString(), entry.points.ToString(), entry.capshots.ToString(), entry.deaths.ToString(),
                mine ? "—" : SessionStats.Record(entry),
            };
            for (int col = 0; col < values.Length; col++)
            {
                float left = (firstColumn + col * columnWidth - .015f) / .97f;
                Color color = col == 3 ? UITheme.Capshot : col == 5 && !mine && entry.beaten != entry.lostTo
                    ? (entry.beaten > entry.lostTo ? UITheme.Success : UITheme.DangerText) : UITheme.TextColor;
                Text value = ResultText(row.transform, labels[col], values[col], 20, color, 4f, 32f, TextAnchor.MiddleCenter, left, left + columnWidth / .97f);
                UITheme.SetFont(value, UITheme.FontRole.Data);
            }
        }
    }
}

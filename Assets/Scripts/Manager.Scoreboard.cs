using Fusion;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Both scoreboards use the same columns (per mode: Manager.ModeStats.cs), colors, player-tinted names and local-player marker. The live board
// reuses its rows as scores and pings change. The results board reveals the final rows in order.
public partial class Manager
{
    private const float ScoreboardRowHeight = 44f;
    private const float LiveBoardWidth = 896f;
    private static readonly Color LocalScoreboardRow = new Color(
        Mathf.Lerp(UITheme.Panel.r, UITheme.Accent.r, 0.18f), Mathf.Lerp(UITheme.Panel.g, UITheme.Accent.g, 0.18f), Mathf.Lerp(UITheme.Panel.b, UITheme.Accent.b, 0.18f), 0.98f);
    private RectTransform liveBoard;
    private Text liveBoardContext;
    private RectTransform liveUpgradePanel;
    private Text liveRunContribution, liveUpgradeTitle;
    private Text liveUpgradeSummary, liveWorkshopHeading, liveStationHeading, liveWorkshopEmpty, liveStationEmpty;
    private readonly List<Text> liveWorkshopCards = new List<Text>();
    private readonly List<Text> liveStationCards = new List<Text>();
    private const float UpgradeEntryHeight = 25f;
    private readonly List<ScoreboardRow> liveRows = new List<ScoreboardRow>();

    private class ScoreboardRow
    {
        public Image Plate;
        public Image LocalMarker;
        public Text[] Cells;
    }

    private void CreateLiveBoard()
    {
        Transform previous = leaderboard;
        Image background = UITheme.NewImage("Live Scoreboard", previous.parent, UITheme.Panel, UITheme.PanelRadius);
        liveBoard = background.rectTransform;
        liveBoard.SetSiblingIndex(previous.GetSiblingIndex());
        UITheme.Place(liveBoard, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(LiveBoardWidth, 0f));

        UITheme.PanelChrome(background);
        BuildBoardHeader(liveBoard, "SCOREBOARD");
        liveBoardContext = ResultText(liveBoard, "Context", "", 19, UITheme.MutedText, 10f, 38f,
            TextAnchor.MiddleRight, 0.27f);

        previous.gameObject.SetActive(false);
        leaderboard = liveBoard;
        liveBoard.gameObject.SetActive(false);
    }

    private int livePage, livePageCount;
    private bool liveTouch;

    internal void SwipeLiveBoard(int direction)
    {
        if (liveBoard == null || !liveBoard.gameObject.activeInHierarchy || !liveTouch || livePageCount < 2) return;
        livePage = (livePage + direction + livePageCount) % livePageCount;
        RefreshLiveBoard();
    }

    private void RefreshLiveBoard(bool opening = false)
    {
        string modeName = IsTeamMode ? TeamHeader() : LoadingScreen.ModeName((int)mode);
        string code = NetworkSession.RoomCode;
        liveTouch = TouchControls.UsingTouch;
        List<PlayerInfo> sorted = SortPlayers(playerInfo);
        int me = LocalActor;
        int pageSize = liveTouch ? (TouchControls.PhoneHud ? 6 : 9) : Mathf.Max(1, sorted.Count);
        livePageCount = Mathf.Max(1, (sorted.Count + pageSize - 1) / pageSize);
        if (opening)
        {
            livePage = 0;
            if (liveTouch)
                for (int i = 0; i < sorted.Count; i++)
                    if (sorted[i].actor == me) { livePage = i / pageSize; break; }
        }
        livePage = Mathf.Clamp(livePage, 0, livePageCount - 1);
        int first = livePage * pageSize;
        int count = Mathf.Min(pageSize, sorted.Count - first);
        liveBoardContext.text = liveTouch
            ? modeName + (livePageCount > 1 ? $"  ·  SWIPE  {livePage + 1}/{livePageCount}" : "") + "  ·  TAP TO CLOSE"
            : $"{modeName}  ·  {CurrentMapName()}" + (code != null ? $"  ·  CODE {code}" : "");
        for (int i = 0; i < count; i++)
        {
            if (i == liveRows.Count) liveRows.Add(CreateBoardRow(liveBoard, i, 82f));
            int rank = first + i;
            ScoreboardRow row = liveRows[i];
            FillBoardRow(row, sorted[rank], rank, sorted[rank].actor == me,
                liveTouch ? "" : PingLabel(sorted[rank].actor), liveTouch);
            row.Plate.gameObject.SetActive(true);
        }
        for (int i = count; i < liveRows.Count; i++)
            liveRows[i].Plate.gameObject.SetActive(false);

        float height = 94f + count * ScoreboardRowHeight;
        if (IsCoop && !InLobby) height += RefreshLiveUpgradePanel(height);
        else if (liveUpgradePanel != null) liveUpgradePanel.gameObject.SetActive(false);
        liveBoard.sizeDelta = new Vector2(liveTouch && !IsCoop ? 760f : LiveBoardWidth, height);
    }

    // Personal loadout ledger, deliberately separate from squad performance. Read the replicated
    // levels rather than keeping a purchase history that could become stale after a rejoin.
    private float RefreshLiveUpgradePanel(float top)
    {
        if (liveUpgradePanel == null)
        {
            Image panel = UITheme.NewImage("Personal upgrades", liveBoard, UITheme.Surface, UITheme.ControlRadius);
            liveUpgradePanel = panel.rectTransform;
            liveUpgradeTitle = ResultText(liveUpgradePanel, "Heading", "YOUR UPGRADES", 22, UITheme.AccentText, 4f, 32f, TextAnchor.MiddleLeft, 0f, 0.48f);
            UITheme.SetFont(liveUpgradeTitle, UITheme.FontRole.Display);
            liveUpgradeSummary = ResultText(liveUpgradePanel, "Summary", "", 16, UITheme.MutedText, 4f, 32f, TextAnchor.MiddleRight, 0.43f, 1f);
            liveWorkshopHeading = ResultText(liveUpgradePanel, "Workshop heading", "", 16, UITheme.AccentText, 37f, 24f, TextAnchor.MiddleLeft, 0f, 0.66f);
            liveStationHeading = ResultText(liveUpgradePanel, "Station heading", "", 16, UITheme.Capshot, 37f, 24f, TextAnchor.MiddleLeft, 0.66f, 1f);
            liveWorkshopEmpty = ResultText(liveUpgradePanel, "Workshop empty", "No upgrades acquired yet", 16, UITheme.MutedText, 64f, UpgradeEntryHeight, TextAnchor.MiddleLeft, 0f, 0.66f);
            liveStationEmpty = ResultText(liveUpgradePanel, "Stations empty", "No modifications installed", 16, UITheme.MutedText, 64f, UpgradeEntryHeight, TextAnchor.MiddleLeft, 0.66f, 1f);
        }

        PlayerRef inspected = spectating != PlayerRef.None ? spectating : Runner.LocalPlayer;
        Stats.TryGet(inspected, out PlayerStats stats);
        liveUpgradeTitle.text = inspected == Runner.LocalPlayer ? "YOUR UPGRADES" : TextRules.Escape(stats.Username.ToString()) + " / UPGRADES";
        int workshop = 0, stations = 0, tiers = 0;
        for (int i = 0; i < CoopRules.UpgradeCount; i++)
        {
            CoopUpgrade kind = (CoopUpgrade)i;
            int level = CoopRules.Level(stats.Upgrades, kind);
            if (level <= 0) continue;
            UpgradeDefinition definition = CoopRules.Definition(kind);
            SetLiveUpgradeEntry(liveWorkshopCards, workshop, definition.Name, level, definition.MaxLevel, workshop % 2, workshop / 2, false, i);
            workshop++;
            tiers += level;
        }
        for (int i = 0; i < StationRules.ModCount; i++)
        {
            CoopMod kind = (CoopMod)i;
            int level = StationRules.Level(stats.Mods, kind);
            if (level <= 0) continue;
            ModDefinition definition = StationRules.Definition(kind);
            SetLiveUpgradeEntry(liveStationCards, stations, definition.Name, level, definition.MaxLevel, 2, stations, true, i);
            stations++;
            tiers += level;
        }
        for (int i = workshop; i < liveWorkshopCards.Count; i++) liveWorkshopCards[i].gameObject.SetActive(false);
        for (int i = stations; i < liveStationCards.Count; i++) liveStationCards[i].gameObject.SetActive(false);
        liveWorkshopHeading.text = $"WORKSHOP  ·  {workshop}";
        liveStationHeading.text = $"STATIONS  ·  {stations}";
        liveWorkshopEmpty.gameObject.SetActive(workshop == 0);
        liveStationEmpty.gameObject.SetActive(stations == 0);
        liveUpgradeSummary.text = $"{tiers} TIERS  ·  {stats.Scrap} SCRAP" + (stats.FreePicks > 0 ? $"  ·  {stats.FreePicks} FREE PICKS" : "");
        if (liveRunContribution == null)
            liveRunContribution = ResultText(liveUpgradePanel, "Run contributions", "", 15, UITheme.MutedText, 0f, 24f, TextAnchor.MiddleCenter);
        Player inspectedBody = Player.FindPlayer(inspected);
        string repair = CoopRules.Level(stats.Upgrades, CoopUpgrade.EmergencyRepair) > 0
            ? inspectedBody != null && !inspectedBody.IsDead && !inspectedBody.CoopRepairUsed ? "  ·  REPAIR READY" : "  ·  REPAIR USED / UNAVAILABLE" : "";
        liveRunContribution.text = $"{stats.DamageDealt:N0} DAMAGE  ·  {stats.ScrapSpent:N0} SPENT  ·  {stats.DoorScrap:N0} GATE SCRAP" + repair;
        if (CoopRules.Level(stats.Upgrades, CoopUpgrade.ChainReaction) > 0 && StationRules.Level(stats.Mods, CoopMod.CapAmplifier) > 0)
            liveUpgradeSummary.text += "  ·  CAP SYNERGY +5%";
        if (CoopRules.Level(stats.Upgrades, CoopUpgrade.FieldMedic) > 0 && StationRules.Level(stats.Mods, CoopMod.Reboot) > 0)
            liveUpgradeSummary.text += " · MEDIC SYNERGY";
        if (CoopRules.Level(stats.Upgrades, CoopUpgrade.Supercapacitor) > 0 && StationRules.Level(stats.Mods, CoopMod.AmmoForge) > 0)
            liveUpgradeSummary.text += " · ENERGY SYNERGY";
        int rows = Mathf.Max(1, Mathf.Max((workshop + 1) / 2, stations));
        float height = 104f + rows * UpgradeEntryHeight;
        UITheme.Row(liveRunContribution.rectTransform, height - 32f, 24f);
        UITheme.Row(liveUpgradePanel, top, height);
        liveUpgradePanel.gameObject.SetActive(true);
        return height + 10f;
    }

    private void SetLiveUpgradeEntry(List<Text> entries, int index, string name, int level, int maxLevel,
        int column, int row, bool station, int kind)
    {
        if (entries.Count <= index)
        {
            Text created = ResultText(liveUpgradePanel, "Installed upgrade", "", 16, UITheme.TextColor, 0f, UpgradeEntryHeight);
            entries.Add(created);
        }
        Text label = entries[index];
        float left = column / 3f, right = (column + 1) / 3f;
        UITheme.Row(label.rectTransform, 64f + row * UpgradeEntryHeight, UpgradeEntryHeight, left, right);
        label.rectTransform.offsetMin += new Vector2(20f, 0f);
        label.rectTransform.offsetMax -= new Vector2(10f, 0f);
        string color = UITheme.Hex(station ? UITheme.Capshot : UITheme.AccentText);
        Image icon = label.transform.Find("Equipment icon")?.GetComponent<Image>();
        if (icon == null)
        {
            icon = UITheme.NewImage("Equipment icon", label.transform, Color.white, 0f);
            icon.type = Image.Type.Simple; icon.raycastTarget = false;
            UITheme.Place(icon.rectTransform, new Vector2(0f,.5f), new Vector2(-25f,0f), new Vector2(18f,18f));
        }
        icon.sprite = UITheme.EquipmentIcon(kind, station);
        icon.color = station ? StationColor((CoopMod)kind) : UITheme.AccentText;
        label.rectTransform.offsetMin += new Vector2(25f,0f);
        label.text = $"{name}  <color={color}>{level}/{maxLevel}{(level >= maxLevel ? " MAX" : "")}</color>";
        label.gameObject.SetActive(true);
    }

    private void ResizeLiveBoard()
    {
        if (liveTouch != TouchControls.UsingTouch) RefreshLiveBoard(true);
        Rect canvas = ((RectTransform)liveBoard.parent).rect;
        if (liveTouch)
        {
            Rect safe = Screen.safeArea;
            Vector2 unit = new Vector2(canvas.width / Mathf.Max(1, Screen.width), canvas.height / Mathf.Max(1, Screen.height));
            liveBoard.anchoredPosition = Vector2.Scale(safe.center, unit) - canvas.size * .5f;
            canvas.size = Vector2.Scale(safe.size, unit);
        }
        else liveBoard.anchoredPosition = Vector2.zero;
        float scale = Mathf.Clamp(Mathf.Min((canvas.width - 32f) / liveBoard.rect.width,
            (canvas.height - 32f) / liveBoard.rect.height), 0.01f, 1f);
        liveBoard.localScale = new Vector3(scale, scale, 1f);
    }

    private void BuildBoardHeader(RectTransform panel, string heading)
    {
        UITheme.SetFont(ResultText(panel, "Heading", heading, 24, UITheme.AccentText, 10f, 38f), UITheme.FontRole.Display);
        Text[] labels = CreateBoardCells(panel, 49f, 30f, UITheme.MutedText);
        string[] headings = BoardHeadings();
        SetBoardCells(labels, "#", "PLAYER", headings[0], headings[1], headings[2], headings[3]);
        Sprite capshot = UITheme.Sparkle;
        if (capshot != null && BoardShowsCapshots)
        {
            Image icon = UITheme.NewImage("Capshot Icon", panel, UITheme.Capshot, 0f);
            icon.sprite = capshot;
            icon.type = Image.Type.Simple;
            UITheme.Place(icon.rectTransform, new Vector2(0.57f, 1f), new Vector2(-65f, -55f), new Vector2(18f, 18f));
        }
    }

    private static ScoreboardRow CreateBoardRow(RectTransform parent, int index, float top = 0f)
    {
        Image plate = UITheme.NewImage("Player", parent, UITheme.Surface, UITheme.ControlRadius);
        UITheme.Row(plate.rectTransform, top + index * ScoreboardRowHeight, ScoreboardRowHeight - 2f);
        Image marker = UITheme.NewImage("Local Player", plate.transform, UITheme.AccentText, 0f);
        UITheme.Place(marker.rectTransform, new Vector2(0f, 0.5f), new Vector2(10f, 0f),
            new Vector2(4f, ScoreboardRowHeight - 2f));
        return new ScoreboardRow
        {
            Plate = plate,
            LocalMarker = marker,
            Cells = CreateBoardCells(plate.rectTransform, 0f, ScoreboardRowHeight - 2f, UITheme.TextColor)
        };
    }

    private void FillBoardRow(ScoreboardRow row, PlayerInfo player, int index, bool mine, string ping = "", bool compact = false)
    {
        row.Plate.color = mine ? LocalScoreboardRow : index % 2 == 0 ? UITheme.Surface : UITheme.SurfaceAlt;
        row.LocalMarker.gameObject.SetActive(mine);
        string team = IsTeamMode ? $"<color={TeamHex(player.team)}>{TeamNames[player.team]}</color>  " : "";
        string you = mine ? $"<color={UITheme.Hex(UITheme.AccentText)}>YOU</color>  " : "";
        // Tinted in the player's color (team color in team modes), like the killcam's killer name
        string tint = UITheme.Hex(FeedbackUI.KillerNameTint(IsTeamMode ? TeamColors[player.team] : PlayerCap.ColorFor(player.actor)));
        string name = compact
            ? $"{you}{team}<color={tint}>{TextRules.Escape(TextRules.Truncate(player.profile.username, IsTeamMode ? 12 : 18))}</color>"
            : $"{you}{team}<color={tint}>{TextRules.Escape(player.profile.username)}</color>  <size=17><color={UITheme.Hex(UITheme.MutedText)}>LVL {player.profile.level}</color></size>{ping}";
        string[] values = BoardValues(player);
        SetBoardCells(row.Cells, (index + 1).ToString(), name, values[0], values[1], values[2], values[3]);
    }

    private static readonly float[] BoardColumns = { 0f, 0.085f, 0.49f, 0.65f, 0.76f, 0.88f, 1f };

    private static Text[] CreateBoardCells(RectTransform parent, float top, float height, Color color)
    {
        Text[] cells = new Text[BoardColumns.Length - 1];
        for (int i = 0; i < cells.Length; i++)
        {
            cells[i] = ResultText(parent, "Cell", "", 20, color, top, height,
                i == 1 ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter, BoardColumns[i], BoardColumns[i + 1]);
            if (i != 1) UITheme.SetFont(cells[i], UITheme.FontRole.Data);
        }
        return cells;
    }

    private static void SetBoardCells(Text[] cells, params string[] values)
    {
        for (int i = 0; i < cells.Length; i++) cells[i].text = values[i];
    }

    private List<PlayerInfo> SortPlayers (List<PlayerInfo> info)
    {
        List<PlayerInfo> sorted = new List<PlayerInfo>(info);
        // Team mode: blue team first, then red, each by score. Free for all: by score. Ties go to
        // more cap shots, then fewer deaths, then join order, so every machine shows the same order.
        // Domination ranks each team by points captured, then time on points, before kills.
        sorted.Sort((x, y) =>
        {
            if (IsTeamMode && x.team != y.team) return x.team.CompareTo(y.team);
            if (IsDomination && x.captures != y.captures) return y.captures.CompareTo(x.captures);
            if (IsDomination && x.zoneSeconds != y.zoneSeconds) return y.zoneSeconds.CompareTo(x.zoneSeconds);
            if (x.kills != y.kills) return y.kills.CompareTo(x.kills);
            if (x.capshots != y.capshots) return y.capshots.CompareTo(x.capshots);
            if (x.deaths != y.deaths) return x.deaths.CompareTo(y.deaths);
            return x.actor.CompareTo(y.actor);
        });
        return sorted;
    }
}

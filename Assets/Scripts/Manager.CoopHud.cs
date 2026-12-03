// Outbreak's co-op HUD, built in code on every client: Patient Zero's health bar under the score strip
// (with its armour plates or exposed core), and the teammates panel on the left with each squadmate's
// health, DOWNED countdown or OUT until the next wave. Both sit beside the clock, not in the Hud, so
// they stay up while the local drone is down, eliminated or spectating, and go away for kill cams and
// the end of the match. Reads networked state only (Manager.Stats, Player, InfectedDrone).
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.UI;

public partial class Manager
{
    private const int MaxTeammateRows = WaveRules.MaxSurvivors - 1;
    private const float TeammateRowWidth = 250f;
    private const float TeammateRowHeight = 46f;
    private const float BossBarWidth = 560f;

    private class TeammateRow
    {
        public RectTransform root;
        public Text name;
        public Text status;
        public RectTransform fill;
        public Image fillImage;
    }

    private RectTransform coopHudLayer;
    private RectTransform bossBar;
    private RectTransform bossFill;
    private Text bossLabel;
    private TeammateRow[] teammateRows;
    private readonly List<PlayerRef> teammates = new List<PlayerRef>();

    private void UpdateCoopHudPanels()
    {
        if (!IsCoop || Object == null || !Object.IsValid) return;
        if (coopHudLayer == null && !BuildCoopHud()) return;
        bool show = !matchEnded && replayView == null && State == GameState.Playing;
        if (coopHudLayer.gameObject.activeSelf != show) coopHudLayer.gameObject.SetActive(show);
        if (!show) return;
        UpdateBossBar();
        UpdateTeammates();
    }

    private bool BuildCoopHud()
    {
        Transform parent = clock != null && clock.transform.parent != null ? clock.transform.parent
            : Hud != null ? Hud.transform.parent : null;
        if (parent == null) return false;
        coopHudLayer = UITheme.NewRect("Outbreak HUD", parent);
        UITheme.Stretch(coopHudLayer);
        UITheme.IsolateCanvas(coopHudLayer);

        // Boss bar: a caption over a track and fill, centred under the score strip
        bossBar = UITheme.NewRect("Boss Bar", coopHudLayer);
        UITheme.Place(bossBar, new Vector2(0.5f, 1f), new Vector2(0f, -(UITheme.ScoreStripHeight + 64f)), new Vector2(BossBarWidth, 40f));
        bossLabel = UITheme.CreateHudLabel(bossBar, "Label", "PATIENT ZERO", UITheme.HudCaptionSize + 2, UITheme.HudText, TextAnchor.LowerCenter);
        UITheme.SetFont(bossLabel, UITheme.FontRole.Data);
        UITheme.Place(bossLabel.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, 2f), new Vector2(BossBarWidth, 22f));
        UITheme.AddCombatOutline(bossLabel);
        Image track = UITheme.NewImage("Track", bossBar, UITheme.HudTrack, 6f);
        UITheme.Place(track.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 9f), new Vector2(BossBarWidth, 16f));
        UITheme.AddShadow(track, 0.5f);
        Image fill = UITheme.NewImage("Fill", track.rectTransform, new Color(0.68f, 0.24f, 1f), 6f);
        bossFill = fill.rectTransform;
        bossFill.anchorMin = Vector2.zero;
        bossFill.anchorMax = Vector2.one;
        bossFill.offsetMin = bossFill.offsetMax = Vector2.zero;
        bossBar.gameObject.SetActive(false);

        // Teammates: one row each, down the left edge
        teammateRows = new TeammateRow[MaxTeammateRows];
        for (int i = 0; i < MaxTeammateRows; i++)
        {
            TeammateRow row = new TeammateRow();
            row.root = UITheme.NewRect("Teammate " + i, coopHudLayer);
            UITheme.Place(row.root, new Vector2(0f, 0.5f), new Vector2(24f + TeammateRowWidth / 2f, 120f - i * (TeammateRowHeight + 10f)),
                new Vector2(TeammateRowWidth, TeammateRowHeight));
            Image back = UITheme.NewImage("Back", row.root, UITheme.HudPlate, 8f);
            UITheme.Stretch(back.rectTransform);
            row.name = UITheme.CreateHudLabel(row.root, "Name", "", UITheme.HudCaptionSize, UITheme.HudText, TextAnchor.MiddleLeft);
            UITheme.Place(row.name.rectTransform, new Vector2(0f, 1f), new Vector2(TeammateRowWidth * 0.3f + 10f, -13f), new Vector2(TeammateRowWidth * 0.6f, 20f));
            row.status = UITheme.CreateHudLabel(row.root, "Status", "", UITheme.HudCaptionSize - 2, UITheme.HudMuted, TextAnchor.MiddleRight);
            UITheme.SetFont(row.status, UITheme.FontRole.Data);
            UITheme.Place(row.status.rectTransform, new Vector2(1f, 1f), new Vector2(-TeammateRowWidth * 0.2f - 10f, -13f), new Vector2(TeammateRowWidth * 0.4f, 20f));
            Image barTrack = UITheme.NewImage("Track", row.root, UITheme.HudTrack, 3f);
            UITheme.Place(barTrack.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 10f), new Vector2(TeammateRowWidth - 20f, 8f));
            row.fillImage = UITheme.NewImage("Fill", barTrack.rectTransform, UITheme.HudAccent, 3f);
            row.fill = row.fillImage.rectTransform;
            row.fill.anchorMin = Vector2.zero;
            row.fill.anchorMax = Vector2.one;
            row.fill.offsetMin = row.fill.offsetMax = Vector2.zero;
            row.root.gameObject.SetActive(false);
            teammateRows[i] = row;
        }
        return true;
    }

    private void UpdateBossBar()
    {
        InfectedDrone boss = null;
        foreach (InfectedDrone enemy in InfectedDrone.All)
        {
            if (enemy != null && !enemy.IsDead && enemy.Kind == InfectedKind.PatientZero) boss = enemy;
        }
        bool show = boss != null && OutbreakPhase == CoopPhase.WaveActive;
        if (bossBar.gameObject.activeSelf != show) bossBar.gameObject.SetActive(show);
        if (!show) return;
        float fraction = Mathf.Clamp01((float)boss.Health / Mathf.Max(1, boss.CombatMaxHealth));
        bossFill.anchorMax = new Vector2(fraction, 1f);
        int plates = boss.ArmorPlates;
        string armor = plates > 0 ? $"ARMOR {plates}/{InfectedRules.BossArmorPlates}" : "CORE EXPOSED  ·  CAPSHOTS DEAL EXTRA";
        string phase = fraction <= InfectedRules.BossPhaseTwo ? "  ·  ENRAGED" : "";
        string text = $"PATIENT ZERO  ·  {Mathf.CeilToInt(fraction * 100f)}%  ·  {armor}{phase}";
        if (bossLabel.text != text) bossLabel.text = text;
    }

    private void UpdateTeammates()
    {
        teammates.Clear();
        foreach (PlayerRef player in StatsKeys())
        {
            if (player != Runner.LocalPlayer && !IsBot(player)) teammates.Add(player);
        }
        teammates.Sort((a, b) => a.PlayerId.CompareTo(b.PlayerId));
        for (int i = 0; i < teammateRows.Length; i++)
        {
            TeammateRow row = teammateRows[i];
            bool show = i < teammates.Count;
            if (row.root.gameObject.activeSelf != show) row.root.gameObject.SetActive(show);
            if (!show) continue;
            PlayerRef player = teammates[i];
            Player body = Player.FindPlayer(player);
            string name = Stats.TryGet(player, out PlayerStats stats) ? stats.Username.ToString() : "PLAYER";
            if (row.name.text != name) row.name.text = name;

            float fraction;
            string status;
            Color color;
            if (body == null || body.IsDead)
            {
                fraction = 0f;
                status = "OUT  ·  NEXT WAVE";
                color = UITheme.HudMuted;
            }
            else if (body.IsDowned)
            {
                fraction = 0f;
                status = $"DOWNED  ·  {Mathf.CeilToInt(body.DownedTimeLeft)}s";
                color = new Color(1f, 0.42f, 0.38f);
            }
            else
            {
                fraction = Mathf.Clamp01((float)body.currentHealth / Mathf.Max(1, body.MaxHealthNow));
                status = $"{body.currentHealth} HP";
                color = fraction < 0.35f ? new Color(1f, 0.62f, 0.3f) : UITheme.HudAccent;
            }
            row.fill.anchorMax = new Vector2(fraction, 1f);
            if (row.fillImage.color != color) row.fillImage.color = color;
            if (row.status.text != status) row.status.text = status;
            if (row.status.color != color) row.status.color = color;
        }
    }
}

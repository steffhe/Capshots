// Outbreak's co-op HUD, built in code on every client from the combat HUD's panels and announcement cards:
// a column under the score strip with Patient Zero's boss panel (its armour plates or exposed core, or the
// quest boss's phase) and the facility PA card, which callouts and popups hang below (CoopTopClearance); the
// main quest's tracker (Manager.CoopQuest.cs) and the teammates panel on the left with each squadmate's
// health, DOWNED countdown or OUT until the next wave. It sits beside the clock, not in the Hud, so it
// stays up while the local drone is down, eliminated or spectating, and goes away for kill cams and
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
    private Text bossLabel, bossPercent, bossStatus;
    private TeammateRow[] teammateRows;
    private readonly List<PlayerRef> teammates = new List<PlayerRef>();

    // The column under the score strip: the boss panel, then the facility PA card. The callouts and
    // popups (FeedbackUI) hang below whatever of it is showing (CoopTopClearance), so nothing overlaps.
    // The column starts where the callouts do (FeedbackUI.CalloutTop), clear of the strip and its goal line
    private const float CoopColumnTop = FeedbackUI.CalloutTop, BossPanelHeight = 84f, PaHeight = 112f;
    private float coopColumnBottom;
    internal float CoopTopClearance => coopHudLayer != null && coopHudLayer.gameObject.activeInHierarchy && coopColumnBottom > 0f
        ? Mathf.Max(0f, coopColumnBottom + UITheme.AnnounceRowGap - FeedbackUI.CalloutTop) : 0f;

    // The facility PA card (Containment 09): typed out, held, then faded
    private const float PaTypeRate = 30f, PaHoldSeconds = 11f, PaFadeSeconds = 1.2f, PaWidth = 960f;
    private RectTransform paBanner;
    private CanvasGroup paGroup;
    private Text paKicker, paMessage;
    private Image paLight;
    private string paText;
    private float paStarted = -1f;
    private float paJitter;

    // Everyone, from ContainmentAtmosphere: the PA speaks (the same message again while it shows is ignored)
    public void ShowFacilityPa(string message)
    {
        if (coopHudLayer == null && !BuildCoopHud()) return;
        if (paStarted >= 0f && paText == message) return;
        paText = message;
        paStarted = Time.unscaledTime;
        paBanner.gameObject.SetActive(true);
        UpdatePaBanner();
    }

    // An announcement card with the warning accent: a blinking speaker light and FACILITY PA over the
    // message, in the same type and surfaces as the rest of the combat announcements
    private void BuildPaBanner()
    {
        paBanner = UITheme.NewAnnounceCard("Facility PA", coopHudLayer, UITheme.Warning).rectTransform;
        UITheme.Place(paBanner, new Vector2(0.5f, 1f), new Vector2(0f, -CoopColumnTop), new Vector2(PaWidth, PaHeight));
        paBanner.pivot = new Vector2(0.5f, 1f);
        paGroup = paBanner.gameObject.AddComponent<CanvasGroup>();
        paGroup.blocksRaycasts = false;
        paGroup.interactable = false;
        paKicker = UITheme.CreateHudLabel(paBanner, "Kicker", "FACILITY PA  ·  ALL SECTIONS", UITheme.HudCaptionSize, UITheme.Warning, TextAnchor.MiddleCenter);
        UITheme.SetFont(paKicker, UITheme.FontRole.Data);
        UITheme.Place(paKicker.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -10f), new Vector2(PaWidth - 80f, 20f));
        paLight = UITheme.NewImage("Light", paBanner, UITheme.Warning, 5f);
        UITheme.Place(paLight.rectTransform, new Vector2(0.5f, 1f), new Vector2(-138f, -15f), new Vector2(10f, 10f));
        Image divider = UITheme.NewImage("Divider", paBanner, UITheme.AnnounceDivider, 0f);
        UITheme.Place(divider.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -38f), new Vector2(PaWidth - 80f, 1f));
        paMessage = UITheme.CreateHudLabel(paBanner, "Message", "", UITheme.HudClockSize, UITheme.HudText, TextAnchor.MiddleCenter);
        UITheme.SetFont(paMessage, UITheme.FontRole.Display);
        paMessage.horizontalOverflow = HorizontalWrapMode.Wrap;
        paMessage.verticalOverflow = VerticalWrapMode.Truncate;
        paMessage.resizeTextForBestFit = true;
        paMessage.resizeTextMinSize = 18;
        paMessage.resizeTextMaxSize = UITheme.HudClockSize;
        UITheme.Place(paMessage.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 8f), new Vector2(PaWidth - 64f, 62f));
        paBanner.gameObject.SetActive(false);
    }

    // Types the message out with a cursor, holds it, fades it; the speaker light blinks and the card
    // flickers now and then like a failing PA (steady with Reduced Motion)
    private void UpdatePaBanner()
    {
        if (paBanner == null || paStarted < 0f) return;
        float t = Time.unscaledTime - paStarted;
        float total = paText.Length / PaTypeRate + PaHoldSeconds;
        if (t > total + PaFadeSeconds)
        {
            paStarted = -1f;
            paBanner.gameObject.SetActive(false);
            return;
        }
        int shown = Mathf.Clamp(Mathf.FloorToInt((t - 0.3f) * PaTypeRate), 0, paText.Length);
        bool typing = shown < paText.Length;
        string cursor = typing || Mathf.Repeat(t, 0.9f) < 0.45f ? "_" : " ";
        string text = paText.Substring(0, shown) + (t < total ? cursor : "");
        if (paMessage.text != text) paMessage.text = text;
        float alpha = Mathf.Clamp01(t / 0.25f) * Mathf.Clamp01((total + PaFadeSeconds - t) / PaFadeSeconds);
        bool motion = HudFeedback.DecorativeMotion;
        if (motion && Mathf.PerlinNoise(t * 7f, 0.3f) > 0.8f) alpha *= 0.6f;
        paGroup.alpha = alpha;
        paLight.color = new Color(UITheme.Warning.r, UITheme.Warning.g, UITheme.Warning.b, Mathf.Repeat(t, 0.8f) < 0.4f || !motion ? 1f : 0.25f);
        paJitter = motion && Mathf.PerlinNoise(0.7f, t * 11f) > 0.9f ? Random.Range(-2f, 2f) : 0f;
    }

    // A single-line label that shrinks (down to min) rather than spilling out of its panel
    private static void FitHudText(Text text, int min)
    {
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = min;
        text.resizeTextMaxSize = text.fontSize;
    }

    // Stacks the boss panel and the PA card under the score strip, below its goal line as actually drawn
    private readonly Vector3[] goalCorners = new Vector3[4];
    private float placedCoopClearance;

    private void LayoutCoopColumn()
    {
        float y = CoopColumnTop;
        RectTransform goal = scoreGoalBackdrop != null && scoreGoalBackdrop.gameObject.activeInHierarchy ? scoreGoalBackdrop.rectTransform
            : scoreGoal != null && scoreGoal.gameObject.activeInHierarchy ? scoreGoal.rectTransform : null;
        if (goal != null)
        {
            goal.GetWorldCorners(goalCorners);
            float bottom = coopHudLayer.rect.yMax - coopHudLayer.InverseTransformPoint(goalCorners[0]).y;
            y = Mathf.Max(y, bottom + UITheme.AnnounceRowGap);
        }
        bool any = false;
        if (bossBar.gameObject.activeSelf)
        {
            bossBar.anchoredPosition = new Vector2(0f, -y);
            y += BossPanelHeight + UITheme.AnnounceRowGap;
            any = true;
        }
        if (paBanner.gameObject.activeSelf)
        {
            paBanner.anchoredPosition = new Vector2(paJitter, -y);
            y += PaHeight + UITheme.AnnounceRowGap;
            any = true;
        }
        coopColumnBottom = any ? y - UITheme.AnnounceRowGap : 0f;
        // A popup already showing moves down with the column (new ones are placed under it anyway)
        float clearance = CoopTopClearance;
        if (!Mathf.Approximately(clearance, placedCoopClearance))
        {
            placedCoopClearance = clearance;
            if (xpPopup != null && xpPopup.gameObject.activeSelf)
            {
                Vector2 position = new Vector2(0f, -FeedbackUI.CalloutBottom - FeedbackUI.TopInset);
                xpPopup.rectTransform.anchoredPosition = position - new Vector2(0f, 10f);
                xpPlate.anchoredPosition = position;
            }
        }
    }

    private void UpdateCoopHudPanels()
    {
        if (!IsCoop || Object == null || !Object.IsValid) return;
        if (coopHudLayer == null && !BuildCoopHud()) return;
        bool show = !matchEnded && replayView == null && State == GameState.Playing;
        if (coopHudLayer.gameObject.activeSelf != show) coopHudLayer.gameObject.SetActive(show);
        if (!show) return;
        UpdateBossBar();
        UpdateTeammates();
        UpdatePaBanner();
        LayoutCoopColumn();
    }

    private bool BuildCoopHud()
    {
        Transform parent = clock != null && clock.transform.parent != null ? clock.transform.parent
            : Hud != null ? Hud.transform.parent : null;
        if (parent == null) return false;
        coopHudLayer = UITheme.NewRect("Outbreak HUD", parent);
        UITheme.Stretch(coopHudLayer);
        UITheme.IsolateCanvas(coopHudLayer);

        // Boss panel: a combat panel like the health panel, PATIENT ZERO and its health over a slim
        // danger-red bar, its armour or phase under it
        Image bossBack = UITheme.StyleCombatPanel(UITheme.NewImage("Boss Panel", coopHudLayer, UITheme.HudSurface, UITheme.HudPanelRadius));
        bossBar = bossBack.rectTransform;
        UITheme.Place(bossBar, new Vector2(0.5f, 1f), new Vector2(0f, -CoopColumnTop), new Vector2(BossBarWidth, BossPanelHeight));
        float inner = BossBarWidth - UITheme.HudPadding * 2f;
        bossLabel = UITheme.CreateHudLabel(bossBar, "Label", "PATIENT ZERO", UITheme.HudCaptionSize, UITheme.HudMuted, TextAnchor.MiddleLeft);
        UITheme.SetFont(bossLabel, UITheme.FontRole.Data);
        UITheme.Place(bossLabel.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -UITheme.HudPadding + 2f), new Vector2(inner, 22f));
        bossPercent = UITheme.CreateHudLabel(bossBar, "Percent", "", UITheme.HudLabelSize, UITheme.HudText, TextAnchor.MiddleRight);
        UITheme.SetFont(bossPercent, UITheme.FontRole.Data);
        UITheme.Place(bossPercent.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -UITheme.HudPadding + 2f), new Vector2(inner, 22f));
        Image track = UITheme.NewImage("Track", bossBar, UITheme.HudTrack, UITheme.HudMeterRadius);
        UITheme.Place(track.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -(UITheme.HudPadding + 26f)), new Vector2(inner, UITheme.HudBarHeight));
        Image fill = UITheme.NewImage("Fill", track.rectTransform, UITheme.Danger, UITheme.HudMeterRadius);
        bossFill = fill.rectTransform;
        bossFill.anchorMin = Vector2.zero;
        bossFill.anchorMax = Vector2.one;
        bossFill.offsetMin = bossFill.offsetMax = Vector2.zero;
        bossStatus = UITheme.CreateHudLabel(bossBar, "Status", "", UITheme.HudCaptionSize, UITheme.HudMuted, TextAnchor.MiddleLeft);
        UITheme.SetFont(bossStatus, UITheme.FontRole.Data);
        UITheme.Place(bossStatus.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 8f), new Vector2(inner, 20f));
        FitHudText(bossStatus, 10);
        bossBar.gameObject.SetActive(false);

        // Teammates: one row each, down the left edge
        teammateRows = new TeammateRow[MaxTeammateRows];
        for (int i = 0; i < MaxTeammateRows; i++)
        {
            TeammateRow row = new TeammateRow();
            row.root = UITheme.NewRect("Teammate " + i, coopHudLayer);
            UITheme.Place(row.root, new Vector2(0f, 0.5f), new Vector2(UITheme.HudMargin, 120f - i * (TeammateRowHeight + UITheme.HudGap)),
                new Vector2(TeammateRowWidth, TeammateRowHeight));
            Image back = UITheme.StyleCombatPanel(UITheme.NewImage("Back", row.root, UITheme.HudSurface, UITheme.HudPanelRadius));
            UITheme.Stretch(back.rectTransform);
            row.name = UITheme.CreateHudLabel(row.root, "Name", "", UITheme.HudCaptionSize, UITheme.HudText, TextAnchor.MiddleLeft);
            UITheme.SetFont(row.name, UITheme.FontRole.Data);
            UITheme.Place(row.name.rectTransform, new Vector2(0f, 1f), new Vector2(12f, -8f), new Vector2(TeammateRowWidth * 0.5f - 12f, 20f));
            FitHudText(row.name, 10);
            row.status = UITheme.CreateHudLabel(row.root, "Status", "", UITheme.HudCaptionSize, UITheme.HudMuted, TextAnchor.MiddleRight);
            UITheme.SetFont(row.status, UITheme.FontRole.Data);
            UITheme.Place(row.status.rectTransform, new Vector2(1f, 1f), new Vector2(-12f, -8f), new Vector2(TeammateRowWidth * 0.5f - 12f, 20f));
            FitHudText(row.status, 10);
            Image barTrack = UITheme.NewImage("Track", row.root, UITheme.HudTrack, UITheme.HudMeterRadius);
            UITheme.Place(barTrack.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 10f), new Vector2(TeammateRowWidth - 24f, 6f));
            row.fillImage = UITheme.NewImage("Fill", barTrack.rectTransform, UITheme.HudAccent, UITheme.HudMeterRadius);
            row.fill = row.fillImage.rectTransform;
            row.fill.anchorMin = Vector2.zero;
            row.fill.anchorMax = Vector2.one;
            row.fill.offsetMin = row.fill.offsetMax = Vector2.zero;
            row.root.gameObject.SetActive(false);
            teammateRows[i] = row;
        }
        BuildPaBanner();
        return true;
    }

    private void UpdateBossBar()
    {
        InfectedDrone boss = null;
        int nodes = 0;
        foreach (InfectedDrone enemy in InfectedDrone.All)
        {
            if (enemy == null || enemy.IsDead) continue;
            if (enemy.Kind == InfectedKind.PatientZero) boss = enemy;
            else if (enemy.Kind == InfectedKind.EnergyNode) nodes++;
        }
        bool show = boss != null && OutbreakPhase == CoopPhase.WaveActive;
        if (bossBar.gameObject.activeSelf != show) bossBar.gameObject.SetActive(show);
        if (!show) return;
        float fraction = Mathf.Clamp01((float)boss.Health / Mathf.Max(1, boss.CombatMaxHealth));
        bossFill.anchorMax = new Vector2(fraction, 1f);
        int plates = boss.ArmorPlates;
        string text;
        if (boss.QuestBoss)
        {
            string phase = boss.BossPhase switch
            {
                2 => $"OVERLOAD  ·  DESTROY THE ENERGY NODES ({nodes} LEFT)",
                3 => "EXPOSED  ·  AIM FOR THE CAP",
                4 => "FINAL BREACH  ·  FINISH IT WITH A CAPSHOT",
                _ => $"ARMORED  ·  ARMOR {plates}/{InfectedRules.BossArmorPlates}",
            };
            text = phase;
        }
        else
        {
            string armor = plates > 0 ? $"ARMOR {plates}/{InfectedRules.BossArmorPlates}" : "CORE EXPOSED  ·  CAPSHOTS DEAL EXTRA";
            string phase = fraction <= InfectedRules.BossPhaseTwo ? "  ·  ENRAGED" : "";
            text = armor + phase;
        }
        if (bossStatus.text != text) bossStatus.text = text;
        string percent = $"{Mathf.CeilToInt(fraction * 100f)}%";
        if (bossPercent.text != percent) bossPercent.text = percent;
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
                color = UITheme.Danger;
            }
            else
            {
                fraction = Mathf.Clamp01((float)body.currentHealth / Mathf.Max(1, body.MaxHealthNow));
                status = $"{body.currentHealth} HP";
                color = fraction < 0.35f ? UITheme.Warning : UITheme.HudAccent;
            }
            row.fill.anchorMax = new Vector2(fraction, 1f);
            if (row.fillImage.color != color) row.fillImage.color = color;
            if (row.status.text != status) row.status.text = status;
            if (row.status.color != color) row.status.color = color;
        }
    }
}

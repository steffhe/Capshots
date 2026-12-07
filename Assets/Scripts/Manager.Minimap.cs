using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// An optional minimap in the HUD's top-left corner (GameSettings.ShowMinimap, on by default): a small
// square radar centred on you that turns with your view, with teammates (team modes) and dropped caps
// (Cap Grab) as dots, Domination's points as lettered badges in the owner's colour, pinned to the edge when they're out of its range (HudRules.RadarPoint). Enemies
// appear for three seconds after firing, from Weapon's host-confirmed reveal timer, with a ring pinging out
// from them as they show up; a cap about to vanish flickers. No camera or
// render texture: a few images on a canvas of their own, moved only while it's
// shown. Hidden in the lobby warmup and the shooting range, and with the HUD while dead. Runs locally on
// every peer, from Manager.Update; reads state only.
public partial class Manager
{
    private const float MinimapRange = 40f;
    private const float MinimapSize = 168f;
    private const float MinimapDotSize = 12f;

    private RectTransform minimap;
    private RectTransform minimapField;
    private readonly List<Image> minimapDots = new List<Image>();
    private readonly List<Text> minimapSquadSymbols = new List<Text>();
    private RectTransform minimapPointLayer;
    private Image[] minimapPoints;
    // Enemies on the radar and since when (for the ping), and the ping rings
    private readonly Dictionary<Player, float> minimapSeenAt = new Dictionary<Player, float>();
    private readonly HashSet<Player> minimapSeenNow = new HashSet<Player>();
    private readonly List<Image> minimapPings = new List<Image>();
    private const float MinimapPingTime = 0.6f;

    // Every frame, from Update
    private void UpdateMinimap()
    {
        Player local = Player.Local;
        bool show = GameSettings.ShowMinimap && local != null && Hud != null && Hud.activeInHierarchy && !InLobby && !InRange;
        if (!show)
        {
            if (minimap != null && minimap.gameObject.activeSelf) minimap.gameObject.SetActive(false);
            return;
        }
        if (minimap == null) BuildMinimap();
        if (!minimap.gameObject.activeSelf) minimap.gameObject.SetActive(true);
        RectTransform hudRect = (RectTransform)Hud.transform;
        float fit = TouchControls.UsingTouch ? HudRules.TouchSideHudScale(hudRect.rect.width, hudRect.rect.height) : 1f;
        minimap.localScale = new Vector3(fit, fit, 1f);

        Transform view = local.normalCam != null ? local.normalCam.transform : local.transform;
        Vector3 origin = local.transform.position;
        float yaw = view.eulerAngles.y;
        float half = MinimapSize * 0.5f - MinimapDotSize;
        int used = 0;

        UpdateMinimapPoints(origin, yaw, half);
        if (IsCoop && TryFacilityGuidance(origin, out Vector3 objective, out _))
            PlaceMinimapDot(used++, objective - origin, yaw, half, UITheme.Warning, true, "!");

        int me = LocalActor;
        int pings = 0;
        minimapSeenNow.Clear();
        foreach (Player other in Player.All)
        {
            if (other == null || other == local || other.Object == null || !other.Object.IsValid || other.IsDead) continue;
            bool teammate = IsCoop || (IsTeamMode && SameTeam(other.ActorId, me));
            if (!teammate)
            {
                Weapon weapon = other.OwnWeapon;
                if (weapon == null || !weapon.RevealedOnMinimap) continue;
            }
            Vector3 offset = other.transform.position - origin;
            bool downed = IsCoop && other.IsDowned;
            Color color = downed ? UITheme.Danger : teammate ? UITheme.HudAccent : UITheme.Opponent;
            string symbol = IsCoop ? (downed ? "+" : offset.y > 2.5f ? "↑" : offset.y < -2.5f ? "↓" : "") : "";
            Vector2 at = PlaceMinimapDot(used++, offset, yaw, half, color, false, symbol);
            if (teammate) continue;
            minimapSeenNow.Add(other);
            if (!minimapSeenAt.TryGetValue(other, out float seenAt)) minimapSeenAt[other] = seenAt = Time.unscaledTime;
            float age = Time.unscaledTime - seenAt;
            if (age < MinimapPingTime && HudFeedback.DecorativeMotion) PlaceMinimapPing(pings++, at, UITheme.Opponent, age / MinimapPingTime);
        }
        if (minimapSeenAt.Count > minimapSeenNow.Count)
        {
            List<Player> gone = null;
            foreach (Player p in minimapSeenAt.Keys) if (!minimapSeenNow.Contains(p)) (gone ??= new List<Player>()).Add(p);
            if (gone != null) foreach (Player p in gone) minimapSeenAt.Remove(p);
        }
        for (int i = pings; i < minimapPings.Count; i++)
        {
            if (minimapPings[i].gameObject.activeSelf) minimapPings[i].gameObject.SetActive(false);
        }
        if (IsObjectiveCapMode && CapObjectivesReady)
        {
            for (int i = 0; i < ObjectiveCount; i++)
                PlaceMinimapDot(used++, ObjectiveAt(i) - origin, yaw, half, ObjectiveColor(i), true, IsGoldenCap ? "G" : TeamNames[i].Substring(0, 1));
            int team = GetTeam(LocalActor);
            if (IsCapHeist && team >= 0 && team <= 1 && ObjectiveCarriers[1 - team] == LocalActor + 1)
                PlaceMinimapDot(used++, ObjectiveHomes[team] - origin, yaw, half, ObjectiveColor(team), true, "H");
        }
        if (IsCapGrab)
        {
            foreach (KeyValuePair<int, CapPickup> entry in caps)
            {
                CapPickup cap = entry.Value;
                if (cap == null) continue;
                Vector3 at = cap.Pivot != null ? cap.Pivot.position : cap.BasePosition;
                bool ours = cap.OwnerActor == LocalActor || SameTeam(cap.OwnerActor, LocalActor);
                Color capColor = ours ? Color.white : PlayerCap.ColorFor(cap.OwnerActor);
                // Flickering like the cap itself as it's about to vanish
                if (cap.Expiring && Mathf.Repeat(Time.time * 6f, 1f) < 0.35f) capColor.a = 0.3f;
                PlaceMinimapDot(used++, at - origin, yaw, half, capColor, true);
            }
        }
        for (int i = used; i < minimapDots.Count; i++)
        {
            if (minimapDots[i].gameObject.activeSelf) minimapDots[i].gameObject.SetActive(false);
        }
    }

    // A ring growing and fading from where an enemy just appeared; k is 0 to 1 through the ping
    private void PlaceMinimapPing(int index, Vector2 at, Color color, float k)
    {
        while (minimapPings.Count <= index)
        {
            Image created = UITheme.NewImage("Ping", minimapField, Color.white, 0f);
            created.sprite = UITheme.Ring;
            created.type = Image.Type.Simple;
            created.raycastTarget = false;
            created.rectTransform.anchorMin = created.rectTransform.anchorMax = created.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            minimapPings.Add(created);
        }
        Image ping = minimapPings[index];
        float size = MinimapDotSize * Mathf.Lerp(1f, 3.2f, 1f - (1f - k) * (1f - k));
        ping.rectTransform.sizeDelta = new Vector2(size, size);
        ping.rectTransform.anchoredPosition = at;
        color.a = 0.9f * (1f - k);
        ping.color = color;
        if (!ping.gameObject.activeSelf) ping.gameObject.SetActive(true);
    }

    private Vector2 PlaceMinimapDot(int index, Vector3 offset, float yaw, float half, Color color, bool cap, string squadSymbol = "")
    {
        while (minimapDots.Count <= index)
        {
            Image created = UITheme.NewImage("Dot", minimapField, Color.white, MinimapDotSize * 0.5f);
            created.rectTransform.anchorMin = created.rectTransform.anchorMax = created.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            minimapDots.Add(created);
            minimapSquadSymbols.Add(null);
        }
        Image dot = minimapDots[index];
        Vector2 p = HudRules.RadarPoint(new Vector2(offset.x, offset.z), yaw, MinimapRange, half, out bool atEdge);
        Sprite sprite = cap ? UITheme.Ring : UITheme.Rounded;
        if (dot.sprite != sprite)
        {
            dot.sprite = sprite;
            dot.type = cap ? Image.Type.Simple : Image.Type.Sliced;
            if (!cap) UITheme.Round(dot, MinimapDotSize * 0.5f);
        }
        bool symbolVisible = !string.IsNullOrEmpty(squadSymbol);
        float size = cap || symbolVisible ? MinimapDotSize + 4f : MinimapDotSize;
        dot.rectTransform.sizeDelta = new Vector2(size, size);
        if (symbolVisible && minimapSquadSymbols[index] == null)
        {
            Text marker = UITheme.CreateHudLabel(dot.transform, "Squad state", "", 12, Color.white, TextAnchor.MiddleCenter);
            UITheme.Stretch(marker.rectTransform);
            marker.raycastTarget = false;
            minimapSquadSymbols[index] = marker;
        }
        Text state = minimapSquadSymbols[index];
        if (state != null)
        {
            if (state.gameObject.activeSelf != symbolVisible) state.gameObject.SetActive(symbolVisible);
            if (state.text != squadSymbol) state.text = squadSymbol;
        }
        color.a *= atEdge ? (IsCoop ? 0.85f : 0.55f) : 1f;
        dot.color = color;
        dot.rectTransform.anchoredPosition = p;
        if (!dot.gameObject.activeSelf) dot.gameObject.SetActive(true);
        return p;
    }

    // Domination: A, B and C under the dots, in the owner's colour (dark while neutral)
    private void UpdateMinimapPoints(Vector3 origin, float yaw, float half)
    {
        if (!IsDomination || points.Count == 0) return;
        if (minimapPoints == null || minimapPoints.Length != points.Count)
        {
            minimapPoints = new Image[points.Count];
            for (int i = 0; i < points.Count; i++)
            {
                Image badge = UITheme.NewImage("Point " + DominationRules.Letter(i), minimapPointLayer, Color.white, 9f);
                UITheme.Place(badge.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(18f, 18f));
                Text letter = UITheme.CreateHudLabel(badge.transform, "Letter", DominationRules.Letter(i), UITheme.HudCaptionSize - 2, UITheme.HudText, TextAnchor.MiddleCenter);
                UITheme.SetFont(letter, UITheme.FontRole.Data);
                minimapPoints[i] = badge;
            }
        }
        for (int i = 0; i < points.Count; i++)
        {
            Vector3 offset = points[i].position - origin;
            Vector2 p = HudRules.RadarPoint(new Vector2(offset.x, offset.z), yaw, MinimapRange, half, out bool atEdge);
            int owner = PointOwner(i);
            Color color = owner >= 0 ? TeamColors[owner] : new Color(0.12f, 0.14f, 0.18f);
            color.a = atEdge ? 0.6f : 0.95f;
            minimapPoints[i].color = color;
            minimapPoints[i].rectTransform.anchoredPosition = p;
        }
    }

    private void BuildMinimap()
    {
        RectTransform hud = (RectTransform)Hud.transform;
        Image panel = UITheme.StyleCombatPanel(UITheme.NewImage("Minimap", hud, Color.black, UITheme.HudPanelRadius));
        minimap = panel.rectTransform;
        UITheme.Place(minimap, new Vector2(0f, 1f), new Vector2(UITheme.HudMargin, -UITheme.HudMargin), new Vector2(MinimapSize, MinimapSize));
        UITheme.IsolateCanvas(minimap);

        // A faint cross through the middle, so the frame reads as a radar with no map art behind it
        Color line = new Color(UITheme.HudMuted.r, UITheme.HudMuted.g, UITheme.HudMuted.b, 0.25f);
        UITheme.Place(UITheme.NewImage("Across", minimap, line, 0f).rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(MinimapSize - 16f, 1f));
        UITheme.Place(UITheme.NewImage("Down", minimap, line, 0f).rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1f, MinimapSize - 16f));

        minimapField = UITheme.NewRect("Field", minimap);
        UITheme.Stretch(minimapField);
        // Domination's points, first in the field so the dots draw over them
        minimapPointLayer = UITheme.NewRect("Points", minimapField);
        UITheme.Stretch(minimapPointLayer);

        // You: an arrow in the middle pointing the way you face
        Image you = UITheme.NewImage("You", minimap, UITheme.HudText, 0f);
        you.sprite = ArrowSprite();
        you.type = Image.Type.Simple;
        UITheme.Place(you.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(18f, 18f));
    }
}

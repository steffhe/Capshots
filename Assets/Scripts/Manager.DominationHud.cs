using UnityEngine;
using UnityEngine.UI;

// Domination's HUD (every client, from UpdateDomination): a marker over each capture point with its
// letter in the owner's colour and the distance to it in metres, held at the edge of the screen with
// an arrow pointing the way when the point is out of view, and pulsing while your team's point is
// being taken. Standing on a point swaps its marker for the capture status under the crosshair
// (CAPTURING / NEUTRALISING / CONTESTED / HOLDING, with a bar) on a combat panel like the rest of the
// HUD. Part of the HUD, so it goes away with it while dead and at the end of the match.
public partial class Manager
{
    private const float PointMarkerMargin = 60f;
    private const float PointMarkerSize = 34f;
    // How high over the point's floor the marker sits (about the floating letter)
    private const float PointMarkerHeight = 5f;

    private class PointMarker
    {
        public RectTransform root;
        public Image back;
        public Text letter;
        public Text distance;
        public Image arrow;
        public int shownMetres = -1;
    }

    private RectTransform pointMarkerLayer;
    private PointMarker[] pointMarkers;
    private RectTransform captureStatus;
    private Text captureLabel, captureNote;
    private Image captureFill, captureAccent;
    private const float CaptureCardWidth = 240f;
    private const float CaptureCardHeight = 60f;
    private const float CaptureCardWarmupHeight = 78f;

    private void UpdateDominationHud()
    {
        if (Hud == null || !Hud.activeInHierarchy) return;
        if (pointMarkerLayer == null) BuildDominationHud();

        Player me = Player.Local;
        Camera cam = me != null ? me.normalCam : null;
        int myTeam = GetTeam(LocalActor);
        int standingOn = -1;
        if (me != null && !me.IsDead)
        {
            for (int i = 0; i < points.Count; i++) if (OnPoint(i, me.transform.position)) { standingOn = i; break; }
        }

        RectTransform hud = (RectTransform)Hud.transform;
        Vector2 half = hud.rect.size / 2f - new Vector2(PointMarkerMargin, PointMarkerMargin);
        float time = Time.time;
        for (int i = 0; i < pointMarkers.Length; i++)
        {
            PointMarker marker = pointMarkers[i];
            bool show = cam != null && i != standingOn;
            if (marker.root.gameObject.activeSelf != show) marker.root.gameObject.SetActive(show);
            if (!show) continue;

            Vector3 target = points[i].position + Vector3.up * PointMarkerHeight;
            Vector3 view = cam.WorldToViewportPoint(target);
            Vector2 at = new Vector2((view.x - 0.5f) * hud.rect.width, (view.y - 0.5f) * hud.rect.height);
            bool inside = view.z > 0f && Mathf.Abs(at.x) <= half.x && Mathf.Abs(at.y) <= half.y;
            Vector2 way = Vector2.zero;
            if (!inside)
            {
                // Out of view: on the edge of the margin's rectangle, the way to it (flipped when it's behind)
                way = new Vector2(view.x - 0.5f, view.y - 0.5f);
                if (view.z < 0f) way = -way;
                if (way.sqrMagnitude < 0.0001f) way = Vector2.down;
                way.Normalize();
                float scale = Mathf.Min(Mathf.Abs(way.x) > 0.0001f ? half.x / Mathf.Abs(way.x) : float.MaxValue,
                                        Mathf.Abs(way.y) > 0.0001f ? half.y / Mathf.Abs(way.y) : float.MaxValue);
                at = way * scale;
            }
            marker.root.anchoredPosition = at;

            if (marker.arrow.gameObject.activeSelf != !inside) marker.arrow.gameObject.SetActive(!inside);
            if (!inside)
            {
                marker.arrow.rectTransform.anchoredPosition = way * (PointMarkerSize * 0.5f + 12f);
                marker.arrow.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(way.y, way.x) * Mathf.Rad2Deg - 90f);
            }

            int metres = Mathf.RoundToInt(Vector3.Distance(me.transform.position, points[i].position));
            if (metres != marker.shownMetres)
            {
                marker.shownMetres = metres;
                marker.distance.text = metres + " m";
            }

            int owner = PointOwner(i);
            int presence = PointPresenceOf(i);
            // Your team's point with the enemy (or both teams) on it: it pulses to call for help
            bool underAttack = myTeam >= 0 && owner == myTeam && presence >= 0 && presence != myTeam;
            float pulse = underAttack ? 0.5f + 0.5f * Mathf.Sin(time * 9f) : 0f;
            Color ownerColor = owner >= 0 ? TeamColors[owner] : new Color(0.12f, 0.14f, 0.18f);
            marker.back.color = new Color(ownerColor.r, ownerColor.g, ownerColor.b, Mathf.Lerp(0.82f, 1f, pulse));
            marker.root.localScale = Vector3.one * (1f + 0.15f * pulse);
            Color arrowColor = owner >= 0 ? ownerColor : UITheme.HudText;
            arrowColor.a = 0.9f;
            marker.arrow.color = arrowColor;
        }

        UpdateCaptureStatus(standingOn, myTeam);
    }

    // Under the crosshair while standing on a point: what is happening to it, and how far it has gone
    // The capture status's height while it shows under the crosshair, else 0 (FeedbackUI stacks the
    // objective card under it)
    public static float CaptureStatusHeight => Instance == null ? 0f :
        Instance.captureStatus != null && Instance.captureStatus.gameObject.activeInHierarchy ? Instance.captureStatus.sizeDelta.y :
        Instance.carrierStatus != null && Instance.carrierStatus.gameObject.activeInHierarchy ? Instance.carrierStatus.sizeDelta.y : 0f;

    private void UpdateCaptureStatus(int point, int myTeam)
    {
        bool show = point >= 0 && myTeam >= 0;
        if (captureStatus.gameObject.activeSelf != show) captureStatus.gameObject.SetActive(show);
        if (!show) return;

        string letter = DominationRules.Letter(point);
        int owner = PointOwner(point);
        int presence = PointPresenceOf(point);
        DominationPoint view = points[point].view;
        float shown = view != null ? view.DisplayedProgress : PointProgress[point];
        // Progress towards my team: -1 (the enemy owns it) .. +1 (we do)
        float mine = (myTeam == 0 ? shown : -shown) / DominationRules.FullCapture;
        Color myColor = TeamColors[myTeam];
        Color enemyColor = TeamColors[1 - myTeam];

        string text;
        float fill;
        Color color;
        if (presence == 2)
        {
            text = "CONTESTED " + letter;
            fill = Mathf.Abs(mine);
            color = mine >= 0f ? myColor : enemyColor;
        }
        else if (owner == myTeam && mine >= 0.999f)
        {
            text = "HOLDING " + letter;
            fill = 1f;
            color = myColor;
        }
        else if (mine < 0f)
        {
            text = "NEUTRALISING " + letter;
            fill = Mathf.Clamp01(-mine);
            color = enemyColor;
        }
        else
        {
            text = "CAPTURING " + letter;
            fill = Mathf.Clamp01(mine);
            color = myColor;
        }
        if (captureLabel.text != text) captureLabel.text = text;
        captureLabel.color = presence == 2 ? Color.Lerp(UITheme.HudText, enemyColor, 0.5f + 0.5f * Mathf.Sin(Time.time * 10f)) : UITheme.HudText;
        captureFill.color = color;
        captureAccent.color = color;
        captureFill.rectTransform.localScale = new Vector3(Mathf.Clamp01(fill), 1f, 1f);

        bool warmup = state == GameState.Waiting || state == GameState.Starting;
        if (captureNote.gameObject.activeSelf != warmup)
        {
            captureNote.gameObject.SetActive(warmup);
            captureStatus.sizeDelta = new Vector2(CaptureCardWidth, warmup ? CaptureCardWarmupHeight : CaptureCardHeight);
        }
    }

    private void BuildDominationHud()
    {
        pointMarkerLayer = UITheme.NewRect("Domination Markers", Hud.transform);
        UITheme.Stretch(pointMarkerLayer);
        UITheme.IsolateCanvas(pointMarkerLayer);

        pointMarkers = new PointMarker[points.Count];
        for (int i = 0; i < points.Count; i++)
        {
            PointMarker marker = new PointMarker();
            marker.root = UITheme.NewRect("Point " + DominationRules.Letter(i), pointMarkerLayer);
            UITheme.Place(marker.root, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(PointMarkerSize, PointMarkerSize));

            marker.back = UITheme.NewImage("Back", marker.root, UITheme.HudTrack, PointMarkerSize / 2f);
            UITheme.Stretch(marker.back.rectTransform);
            UITheme.AddShadow(marker.back, 0.5f);

            marker.letter = UITheme.CreateHudLabel(marker.root, "Letter", DominationRules.Letter(i), UITheme.HudCaptionSize + 6, UITheme.HudText, TextAnchor.MiddleCenter);
            UITheme.SetFont(marker.letter, UITheme.FontRole.Data);
            UITheme.Place(marker.letter.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 1f), new Vector2(PointMarkerSize, PointMarkerSize));

            marker.distance = UITheme.CreateHudLabel(marker.root, "Distance", "", UITheme.HudCaptionSize, UITheme.HudText, TextAnchor.UpperCenter);
            UITheme.SetFont(marker.distance, UITheme.FontRole.Data);
            UITheme.Place(marker.distance.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, -22f), new Vector2(80f, 20f));
            UITheme.AddCombatOutline(marker.distance);

            marker.arrow = UITheme.NewImage("Arrow", marker.root, Color.white, 0f);
            marker.arrow.sprite = ArrowSprite();
            RectTransform arrow = marker.arrow.rectTransform;
            arrow.anchorMin = arrow.anchorMax = arrow.pivot = new Vector2(0.5f, 0.5f);
            arrow.sizeDelta = new Vector2(18f, 18f);
            marker.arrow.gameObject.SetActive(false);

            pointMarkers[i] = marker;
        }

        // The capture status, under the crosshair: a combat panel like the rest of the HUD, its accent
        // bar in the colour of the side the point is going to
        Image card = UITheme.StyleCombatPanel(UITheme.NewAnnounceCard("Capture Status", pointMarkerLayer, UITheme.HudAccent));
        captureStatus = card.rectTransform;
        captureAccent = captureStatus.Find("Accent").GetComponent<Image>();
        // The second row under the crosshair, below the elimination line (objective cards go under it on touch screens)
        UITheme.Place(captureStatus, new Vector2(0.5f, 0.5f), new Vector2(0f, -UITheme.AnnounceSecondRow), new Vector2(CaptureCardWidth, CaptureCardHeight));
        captureStatus.pivot = new Vector2(0.5f, 1f);
        captureLabel = UITheme.CreateHudLabel(captureStatus, "Label", "", UITheme.HudCaptionSize + 2, UITheme.HudText, TextAnchor.MiddleCenter);
        UITheme.SetFont(captureLabel, UITheme.FontRole.Data);
        UITheme.Row(captureLabel.rectTransform, 12f, 22f);

        Image track = UITheme.NewImage("Track", captureStatus, UITheme.HudTrack, 3f);
        UITheme.Place(track.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -40f), new Vector2(CaptureCardWidth - UITheme.HudPadding * 2f, UITheme.HudBarHeight));
        captureFill = UITheme.NewImage("Fill", track.transform, Color.white, 3f);
        RectTransform f = captureFill.rectTransform;
        f.anchorMin = Vector2.zero;
        f.anchorMax = Vector2.one;
        f.pivot = new Vector2(0f, 0.5f);
        f.offsetMin = f.offsetMax = Vector2.zero;
        f.localScale = new Vector3(0f, 1f, 1f);

        captureNote = UITheme.CreateHudLabel(captureStatus, "Note", "WARMUP · NOT SCORED", UITheme.HudCaptionSize - 2, UITheme.HudMuted, TextAnchor.MiddleCenter);
        UITheme.SetFont(captureNote, UITheme.FontRole.Data);
        UITheme.Row(captureNote.rectTransform, 54f, 18f);
        captureNote.gameObject.SetActive(false);
        captureStatus.gameObject.SetActive(false);
    }

    private void DestroyDominationHud()
    {
        if (pointMarkerLayer != null) Destroy(pointMarkerLayer.gameObject);
        pointMarkerLayer = null;
        pointMarkers = null;
        captureStatus = null;
    }
}

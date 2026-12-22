using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// An optional minimap in the HUD's top-left corner (GameSettings.ShowMinimap, on by default): a small
// square radar centred on you that turns with your view, with teammates (team modes) and dropped caps
// (Cap Grab) as dots, Domination's points as lettered badges in the owner's colour, pinned to the edge when they're out of its range (HudRules.RadarPoint). Enemies
// appear for three seconds after firing, from Weapon's host-confirmed reveal timer, with a ring pinging out
// from them as they show up; a cap about to vanish flickers. No camera or
// render texture: a few images on a canvas of their own, moved only while it's
// shown. The map art is a per-floor raster of the static colliders (this floor's surfaces and walls strong,
// ramps gold, a faint footprint of the other floors, UpdateMinimapTerrain). Hidden in the lobby warmup and the shooting range, and with the HUD while dead. Runs locally on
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
    private RawImage minimapTerrain;
    private Text minimapDeckLabel;
    private readonly List<OfficeMapData.Box> minimapGeometry = new();
    private readonly Dictionary<int, Texture2D> minimapDeckTextures = new();
    // Office has hundreds of panes. Keep the static colour under each glass
    // pixel so opening a route never erases a neighbouring wall or desk.
    private sealed class GlassDeck
    {
        public int revision = -1;
        public readonly List<(int pixel, int pane, Color32 under)> pixels = new();
    }

    private OfficeGlass minimapGlass;
    private int firstMinimapPane;
    private readonly Dictionary<int, GlassDeck> glassDecks = new();
    private Vector2 minimapWorldCenter;
    private float minimapWorldSize;
    private int minimapDeck = int.MinValue;
    private const int TerrainResolution = 256;
    // The map art: this floor's surfaces strong, walls and glass lighter, ramps gold, other floors a faint footprint
    private static readonly Color32 MinimapFloor = new Color32(84, 112, 134, 205);
    private static readonly Color32 MinimapWall = new Color32(158, 178, 192, 240);
    private static readonly Color32 MinimapGlassPane = new Color32(103, 159, 174, 185);
    private static readonly Color32 MinimapRamp = new Color32(240, 190, 90, 240);
    private static readonly Color32 MinimapOtherFloor = new Color32(69, 92, 112, 112);
    private static readonly Color32 MinimapLowerCover = new Color32(117, 144, 165, 136);

    private bool expandedRadar;
    internal bool TouchRadarVisible => minimap != null && minimap.gameObject.activeInHierarchy && GameSettings.ShowMinimap;
    internal bool TouchRadarHit(Vector2 screen) => TouchRadarVisible &&
        RectTransformUtility.RectangleContainsScreenPoint(minimap, screen, null);

    internal void ToggleTouchRadar()
    {
        if (TouchRadarVisible) expandedRadar = !expandedRadar;
    }

    internal void PingTouchRadar(Vector2 screen)
    {
        Player local = Player.Local;
        if (!TouchRadarHit(screen) || local == null || local.IsDead || Object == null || !Object.IsValid ||
            State != GameState.Playing || (!IsCoop && !CanTeamPing) || Time.unscaledTime - localPingAt < PingCooldown ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(minimap, screen, null, out Vector2 point)) return;
        // Inverse of RadarPoint. Mark a location on the local floor, never an enemy lock.
        float half = MinimapSize * .5f - MinimapDotSize;
        Vector2 offset = point - minimap.rect.center;
        offset.x = Mathf.Clamp(offset.x, -half, half);
        offset.y = Mathf.Clamp(offset.y, -half, half);
        Transform view = local.normalCam != null ? local.normalCam.transform : local.transform;
        Vector3 world = local.transform.position + Quaternion.Euler(0f, view.eulerAngles.y, 0f) *
            new Vector3(offset.x, 0f, offset.y) * (MinimapRange / half);
        localPingAt = Time.unscaledTime;
        if (IsCoop) RPC_RequestPing(world, default, (byte)PingCategory.Position);
        else RPC_RequestTeamPing(world, false);
    }

    // Every frame, from Update
    private void UpdateMinimap()
    {
        Player local = Player.Local;
        bool show = GameSettings.ShowMinimap && local != null && Hud != null && Hud.activeInHierarchy && !InLobby && !InRange;
        if (!TouchControls.UsingTouch || !show || Pause.paused) expandedRadar = false;
        if (!show)
        {
            if (minimap != null && minimap.gameObject.activeSelf) minimap.gameObject.SetActive(false);
            return;
        }
        if (minimap == null) BuildMinimap();
        if (!minimap.gameObject.activeSelf) minimap.gameObject.SetActive(true);
        RectTransform hudRect = (RectTransform)Hud.transform;
        float fit = TouchControls.UsingTouch ? HudRules.TouchSideHudScale(hudRect.rect.width, hudRect.rect.height) : 1f;
        if (TouchControls.UsingTouch)
            fit = Mathf.Min(fit * TouchControls.HudFactor, hudRect.rect.height * .24f / MinimapSize);
        if (expandedRadar) fit = Mathf.Max(fit, Mathf.Min(fit * 2.35f,
            Mathf.Min(hudRect.rect.height * .42f, hudRect.rect.width * .32f) / MinimapSize));
        minimap.localScale = new Vector3(fit, fit, 1f);

        Transform view = local.normalCam != null ? local.normalCam.transform : local.transform;
        Vector3 origin = local.transform.position;
        float yaw = view.eulerAngles.y;
        float half = MinimapSize * 0.5f - MinimapDotSize;
        int used = 0;

        UpdateMinimapTerrain(local, origin, yaw, half);
        UpdateMinimapPoints(origin, yaw, half);
        if (IsCoop && TryFacilityGuidance(origin, out Vector3 objective, out _, out _))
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
            string symbol = downed ? "+" : offset.y > 2.5f ? "↑" : offset.y < -2.5f ? "↓" : "";
            // Someone on another floor is dimmer, so a marker on your own floor reads first
            if (symbol == "↑" || symbol == "↓") color.a = 0.75f;
            Vector2 at = PlaceMinimapDot(used++, offset, yaw, half, color, false, symbol, !teammate);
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
                {
                Vector3 offset = ObjectiveAt(i) - origin;
                string symbol = offset.y > 2.5f ? "↑" : offset.y < -2.5f ? "↓" : IsGoldenCap ? "G" : TeamNames[i].Substring(0, 1);
                PlaceMinimapDot(used++, offset, yaw, half, ObjectiveColor(i), true, symbol);
            }
            if (IsCapHeist)
                for (int i = 0; i < 2; i++)
                    if (!ObjectiveHome(i)) PlaceMinimapDot(used++, ObjectiveHomes[i] - origin, yaw, half, ObjectiveColor(i), true, "H");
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

    private Vector2 PlaceMinimapDot(int index, Vector3 offset, float yaw, float half, Color color, bool cap, string squadSymbol = "", bool enemy = false)
    {
        while (minimapDots.Count <= index)
        {
            Image created = UITheme.NewImage("Dot", minimapField, Color.white, MinimapDotSize * 0.5f);
            created.rectTransform.anchorMin = created.rectTransform.anchorMax = created.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            // A dark edge keeps a dot readable over a light floor as well as over dark space
            Outline edge = created.gameObject.AddComponent<Outline>();
            edge.effectColor = new Color(0f, 0f, 0f, 0.85f);
            edge.effectDistance = new Vector2(1f, -1f);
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
        float size = (cap || symbolVisible ? MinimapDotSize + 4f : MinimapDotSize) + (enemy ? 2f : 0f);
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

    // Static, deck-specific map art. Rasterize once per visited floor, not a second camera
    // or a per-frame physics scan. Enemy visibility still uses the host's reveal timer.
    // Build an extra ramp only for a connected run of matching treads. Keep the original
    // colliders as cover downstairs. This also works for rotated and reversed stairs.
    private void CollectStairRuns()
    {
        var steps = new List<OfficeMapData.Box>();
        foreach (var box in minimapGeometry)
        {
            if (box.glass || Mathf.Abs(box.pitch) > .1f) continue;
            var step = box;
            if (step.size.x < step.size.z)
            {
                step.size = new Vector3(box.size.z, box.size.y, box.size.x);
                step.yaw += 90f;
            }
            if (step.size.x < 1.2f || step.size.z < .15f || step.size.z > .8f) continue;
            step.center.y += step.size.y * .5f;
            steps.Add(step);
        }
        steps.Sort((a, b) => a.center.y.CompareTo(b.center.y));
        bool[] used = new bool[steps.Count];
        for (int i = 0; i < steps.Count; i++)
        {
            if (used[i]) continue;
            var start = steps[i];
            Quaternion inverse = Quaternion.Inverse(start.Rotation);
            int last = i, count = 1;
            float sign = 0f;
            for (int j = i + 1; j < steps.Count; j++)
            {
                var next = steps[j];
                if (next.center.y - steps[last].center.y > .36f) break;
                if (used[j] || Mathf.Abs(Vector3.Dot(start.Rotation * Vector3.right, next.Rotation * Vector3.right)) < .999f) continue;
                Vector3 delta = inverse * (next.center - steps[last].center);
                if (!HudRules.AdjacentTread(delta, start.size, next.size) || sign * delta.z < 0f) continue;
                sign = Mathf.Sign(delta.z);
                last = j;
                used[j] = true;
                count++;
            }
            if (count < 3) continue;
            Vector3 span = steps[last].center - start.center;
            float run = count * start.size.z;
            float rise = span.y * count / (count - 1);
            minimapGeometry.Add(new OfficeMapData.Box
            {
                center = start.center + span * .5f,
                size = new Vector3(start.size.x, .1f, Mathf.Sqrt(run * run + rise * rise)),
                yaw = start.yaw, pitch = -sign * Mathf.Atan2(rise, run) * Mathf.Rad2Deg
            });
        }
    }

    private readonly Dictionary<int, float> deckHeights = new();

    private System.Collections.IEnumerator PrewarmMinimap()
    {
        yield return null; // Allow scene geometry to finish installing.
        if (Hud == null || !GameSettings.ShowMinimap) yield break;
        if (minimap == null)
        {
            BuildMinimap();
            minimap.gameObject.SetActive(false);
        }
        // Budget one raster per frame, leaving uncommon decks lazy.
        foreach (int deck in new[] { 0, 1, 2, -1 })
        {
            yield return null;
            if (!GameSettings.ShowMinimap || !ready || state == GameState.Ending) yield break;
            if (deckHeights.ContainsKey(deck) && !minimapDeckTextures.ContainsKey(deck))
                minimapDeckTextures[deck] = RasterMinimapDeck(deck);
        }
    }

    private void FindDeckHeights()
    {
        var areas = new Dictionary<int, float>();
        foreach (var box in minimapGeometry)
        {
            if (box.glass || Mathf.Abs(box.pitch) > .1f || box.size.x < 2f || box.size.z < 2f) continue;
            float top = box.center.y + box.size.y * .5f;
            int deck = Mathf.RoundToInt(top / 3f);
            if (deck < -4 || deck > 5 || (box.size.y > .8f && box.size.x * box.size.z < 24f)) continue;
            areas.TryGetValue(deck, out float area);
            deckHeights.TryGetValue(deck, out float height);
            deckHeights[deck] = HudRules.DeckHeight(deck, top, box.size.x * box.size.z, ref area, height);
            areas[deck] = area;
        }
    }

    private void CollectMinimapGeometry()
    {
        var generated = FindFirstObjectByType<OfficeMap>();
        if (generated != null && generated.layout != null)
        {
            var layout = OfficeMapData.Parse(generated.layout.text);
            foreach (var b in layout.boxes)
                if (b.collider && !b.far && b.size.x < 240f && b.size.z < 240f) minimapGeometry.Add(b);
            CollectStairRuns();
            if (generated.layout.name == "Office")
            {
                minimapGlass = generated.GetComponent<OfficeGlass>();
                firstMinimapPane = minimapGeometry.Count;
            }
            foreach (var pane in layout.panes)
                minimapGeometry.Add(new OfficeMapData.Box { center = pane.center, size = pane.size, collider = true, glass = true });
        }
        else
        {
            // Authored arenas use static world colliders. Never include players, pickups or weapons.
            // Orbit's arena is the StarterAssets greybox placed at the scene root as "Environment_Prefab".
            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                if (root.name != "Map" && root.name != "Design" && root.name != "Ground" && root.name != "Environment_Prefab") continue;
                foreach (var box in root.GetComponentsInChildren<Collider>(false))
                {
                    if (!box.enabled || box.isTrigger || (Player.WorldMask & (1 << box.gameObject.layer)) == 0) continue;
                    Bounds b = box.bounds;
                    if (b.size.x > 240f || b.size.z > 240f || b.size.y > 30f) continue;
                    if (box is BoxCollider solid)
                    {
                        Vector3 scale = solid.transform.lossyScale;
                        Vector3 size = Vector3.Scale(solid.size, new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
                        Vector3 angles = solid.transform.rotation.eulerAngles;
                        float pitch = Mathf.DeltaAngle(0f, angles.x);
                        float roll = Mathf.DeltaAngle(0f, angles.z);
                        if (Mathf.Abs(roll) < .1f || (Mathf.Abs(pitch) < .1f && Mathf.Abs(roll) < 65f))
                        {
                            if (Mathf.Abs(roll) >= .1f)
                            {
                                size = new Vector3(size.z, size.y, size.x);
                                angles.y += 90f;
                                pitch = -roll;
                            }
                            minimapGeometry.Add(new OfficeMapData.Box { center = b.center, size = size, yaw = angles.y, pitch = pitch, collider = true });
                            continue;
                        }
                    }
                    // Approximate small static props only. An entire arena mesh's bounds would
                    // otherwise fill in open lanes and the spaces beneath bridges.
                    else if (!(box is CapsuleCollider) && !(box is MeshCollider && b.size.x <= 8f && b.size.z <= 8f)) continue;
                    minimapGeometry.Add(new OfficeMapData.Box { center = b.center, size = b.size, collider = true });
                }
            }
            CollectStairRuns();
        }
        if (minimapGeometry.Count == 0) return;
        FindDeckHeights();
        Bounds world = minimapGeometry[0].Bounds;
        foreach (var b in minimapGeometry) world.Encapsulate(b.Bounds);
        minimapWorldCenter = new Vector2(world.center.x, world.center.z);
        minimapWorldSize = Mathf.Max(40f, Mathf.Max(world.size.x, world.size.z) + 4f);
    }

    private Texture2D RasterMinimapDeck(int deck)
    {
        var pixels = new Color32[TerrainResolution * TerrainResolution];
        if (!deckHeights.TryGetValue(deck, out float floor)) floor = deck * 3f;
        float unit = minimapWorldSize / TerrainResolution;
        Vector2 min = minimapWorldCenter - Vector2.one * minimapWorldSize * .5f;
        GlassDeck glass = minimapGlass != null ? new GlassDeck() : null;
        // Draw other floors and lower cover first, then
        // this floor's walkable surfaces, then walls and cover, with connected ramps on top.
        for (int pass = 0; pass < 5; pass++)
        for (int i = 0; i < minimapGeometry.Count; i++)
        {
            var b = minimapGeometry[i];
            Bounds bounds = b.Bounds;
            bool ramp = Mathf.Abs(b.pitch) > 1f;
            bool flat = Mathf.Abs(b.pitch) < .1f && b.size.x > 1.8f && b.size.z > 1.8f;
            // A floor is a thin slab near this deck's height, or any broad solid whose top is level with it
            // (a 3 m maintenance deck, a stair block): those used to vanish once you stood on them
            bool surface = flat && (b.size.y < .8f ? Mathf.Abs(bounds.max.y - floor) < 1.6f : Mathf.Abs(bounds.max.y - floor) < .6f);
            bool wall = !surface && (ramp ? bounds.min.y < floor + 1.5f && bounds.max.y > floor - 1.5f
                : bounds.min.y < floor + 1.8f && bounds.max.y > floor + .25f);
            // Thin walls and crates below the player give an otherwise uniform slab landmarks.
            bool lowerCover = !b.glass && !ramp && bounds.max.y < floor && b.size.y >= .8f &&
                Mathf.Max(b.size.x, b.size.z) >= 1.8f && Mathf.Min(b.size.x, b.size.z) <= 4f;
            int kind = surface ? 2 : wall ? (ramp ? 4 : 3) : lowerCover ? 1 : flat ? 0 : -1;
            if (kind != pass) continue;
            Color32 color = kind == 0 ? MinimapOtherFloor : kind == 1 ? MinimapLowerCover : surface ? MinimapFloor :
                ramp ? MinimapRamp : b.glass ? MinimapGlassPane : MinimapWall;
            int x0 = Mathf.Clamp(Mathf.FloorToInt((bounds.min.x - min.x) / unit), 0, TerrainResolution - 1);
            int x1 = Mathf.Clamp(Mathf.CeilToInt((bounds.max.x - min.x) / unit), 0, TerrainResolution - 1);
            int y0 = Mathf.Clamp(Mathf.FloorToInt((bounds.min.z - min.y) / unit), 0, TerrainResolution - 1);
            int y1 = Mathf.Clamp(Mathf.CeilToInt((bounds.max.z - min.y) / unit), 0, TerrainResolution - 1);
            Quaternion inverse = Quaternion.Euler(0f, -b.yaw, 0f);
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                if (ramp || b.yaw != 0f)
                {
                    Vector3 q = inverse * (new Vector3(min.x + (x + .5f) * unit, b.center.y, min.y + (y + .5f) * unit) - b.center);
                    float depth = ramp ? Mathf.Abs(Mathf.Cos(b.pitch * Mathf.Deg2Rad)) * b.size.z : b.size.z;
                    if (Mathf.Abs(q.x) > b.size.x * .5f + unit * .5f || Mathf.Abs(q.z) > depth * .5f + unit * .5f) continue;
                    if (ramp)
                    {
                        float uphill = -Mathf.Sign(b.pitch) * q.z;
                        bool arrow = Mathf.Abs(q.x) < Mathf.Min(1.2f, b.size.x * .4f) &&
                            Mathf.Abs(uphill + Mathf.Abs(q.x) - .45f) < unit * .85f;
                        color = arrow ? new Color32(32, 43, 65, 255) : MinimapRamp;
                    }
                }
                int pixel = y * TerrainResolution + x;
                if (glass != null && i >= firstMinimapPane)
                    glass.pixels.Add((pixel, i - firstMinimapPane, pixels[pixel]));
                else pixels[pixel] = color;
            }
        }
        var texture = new Texture2D(TerrainResolution, TerrainResolution, TextureFormat.RGBA32, false);
        texture.name = "Minimap deck " + deck;
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        texture.SetPixels32(pixels);
        if (glass != null && glass.pixels.Count > 0) glassDecks[deck] = glass;
        else texture.Apply(false, true);
        return texture;
    }

    // Restore first, then draw the remaining glass. Adjacent panes can share a
    // pixel. Coalesce every state change since this deck was last visible.
    private void RefreshGlassDeck(GlassDeck deck, Texture2D texture)
    {
        if (deck.revision == minimapGlass.Revision) return;
        var pixels = texture.GetPixelData<Color32>(0);
        foreach (var p in deck.pixels) pixels[p.pixel] = p.under;
        foreach (var p in deck.pixels)
        {
            int state = minimapGlass.PaneState(p.pane);
            if (state == OfficeGlass.Broken) continue;
            pixels[p.pixel] = state == OfficeGlass.Cracked
                ? new Color32(255, 192, 94, 250) : new Color32(102, 197, 215, 215);
        }
        texture.Apply(false, false);
        deck.revision = minimapGlass.Revision;
    }

    private void UpdateMinimapTerrain(Player local, Vector3 origin, float yaw, float half)
    {
        if (minimapTerrain == null || minimapGeometry.Count == 0) return;
        int deck = Mathf.Clamp(Mathf.RoundToInt((origin.y + local.bodyBottom) / 3f), -4, 5);
        if (minimapDeck == int.MinValue || (local.IsGrounded && deck != minimapDeck))
        {
            minimapDeck = deck;
            if (!minimapDeckTextures.TryGetValue(deck, out Texture2D texture))
                minimapDeckTextures[deck] = texture = RasterMinimapDeck(deck);
            minimapTerrain.texture = texture;
            minimapDeckLabel.text = deck == 0 ? "GROUND" : deck > 0 ? "UPPER " + deck : "LOWER " + -deck;
        }
        if (minimapGlass != null && glassDecks.TryGetValue(minimapDeck, out GlassDeck glass))
            RefreshGlassDeck(glass, minimapDeckTextures[minimapDeck]);
        Vector2 offset = minimapWorldCenter - new Vector2(origin.x, origin.z);
        float angle = yaw * Mathf.Deg2Rad, c = Mathf.Cos(angle), s = Mathf.Sin(angle);
        float scale = half / MinimapRange;
        RectTransform rect = minimapTerrain.rectTransform;
        rect.sizeDelta = Vector2.one * minimapWorldSize * scale;
        rect.anchoredPosition = new Vector2(c * offset.x - s * offset.y, s * offset.x + c * offset.y) * scale;
        rect.localRotation = Quaternion.Euler(0f, 0f, yaw);
    }

    private void ReleaseMinimapTerrain()
    {
        foreach (var texture in minimapDeckTextures.Values) if (texture != null) Destroy(texture);
        minimapDeckTextures.Clear();
        glassDecks.Clear();
        minimapGlass = null;
    }

    private void BuildMinimap()
    {
        RectTransform hud = (RectTransform)Hud.transform;
        Image panel = UITheme.StyleCombatPanel(UITheme.NewImage("Minimap", hud, Color.black, UITheme.HudPanelRadius));
        minimap = panel.rectTransform;
        UITheme.Place(minimap, new Vector2(0f, 1f), new Vector2(UITheme.HudMargin, -UITheme.HudMargin), new Vector2(MinimapSize, MinimapSize));
        UITheme.IsolateCanvas(minimap);

        CollectMinimapGeometry();
        if (minimapGeometry.Count > 0)
        {
            var clip = UITheme.NewRect("Terrain clip", minimap);
            UITheme.Place(clip, new Vector2(.5f, .5f), Vector2.zero, Vector2.one * (MinimapSize - MinimapDotSize * 2f));
            clip.gameObject.AddComponent<RectMask2D>();
            var terrain = new GameObject("Deck geometry", typeof(RectTransform), typeof(RawImage));
            terrain.transform.SetParent(clip, false);
            minimapTerrain = terrain.GetComponent<RawImage>();
            minimapTerrain.raycastTarget = false;
            UITheme.Place(minimapTerrain.rectTransform, new Vector2(.5f, .5f), Vector2.zero, Vector2.one);
            minimapDeckLabel = UITheme.CreateHudLabel(minimap, "Deck", "", 10, UITheme.HudText, TextAnchor.MiddleCenter);
            UITheme.SetFont(minimapDeckLabel, UITheme.FontRole.Data);
            UITheme.Place(minimapDeckLabel.rectTransform, new Vector2(.5f, 0f), new Vector2(0f, 7f), new Vector2(110f, 14f));
        }

        // A faint cross through the middle, also useful when no terrain is available.
        Color line = new Color(UITheme.HudMuted.r, UITheme.HudMuted.g, UITheme.HudMuted.b, 0.25f);
        UITheme.Place(UITheme.NewImage("Across", minimap, line, 0f).rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(MinimapSize - 16f, 1f));
        UITheme.Place(UITheme.NewImage("Down", minimap, line, 0f).rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1f, MinimapSize - 16f));

        minimapField = UITheme.NewRect("Field", minimap);
        UITheme.Stretch(minimapField);
        // Domination's points, first in the field so the dots draw over them
        minimapPointLayer = UITheme.NewRect("Points", minimapField);
        UITheme.Stretch(minimapPointLayer);

        // Your facing: a faint line from the middle to the top (the map turns with your view, so ahead
        // is always up), under the arrow
        Image ahead = UITheme.NewImage("Facing", minimap, new Color(UITheme.HudText.r, UITheme.HudText.g, UITheme.HudText.b, 0.28f), 0f);
        RectTransform aheadRect = ahead.rectTransform;
        aheadRect.anchorMin = aheadRect.anchorMax = new Vector2(0.5f, 0.5f);
        aheadRect.pivot = new Vector2(0.5f, 0f);
        aheadRect.anchoredPosition = new Vector2(0f, 9f);
        aheadRect.sizeDelta = new Vector2(2f, MinimapSize * 0.5f - MinimapDotSize - 9f);
        ahead.raycastTarget = false;

        // You: an arrow in the middle pointing the way you face, with a dark edge
        Image you = UITheme.NewImage("You", minimap, UITheme.HudText, 0f);
        you.sprite = ArrowSprite();
        you.type = Image.Type.Simple;
        Outline youEdge = you.gameObject.AddComponent<Outline>();
        youEdge.effectColor = new Color(0f, 0f, 0f, 0.85f);
        youEdge.effectDistance = new Vector2(1f, -1f);
        UITheme.Place(you.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(22f, 22f));
    }
}

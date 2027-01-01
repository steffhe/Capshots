using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// The offline firing lane, built at runtime in its own scene. The target is a real player prefab driven by
// range input, so weapon spread, pellet aggregation, hit markers and the flying hat are shared.
// The first-time drill teaches a capshot, changing gun form, and collecting a dropped cap. Optional
// drills cover aiming and weapons, movement, close combat and grenades; a prompt offers them and a
// match against bots after each drill and from free practice (OpenRangePrompt). In free practice the target
// takes the same damage as a player in a match, and a line under the crosshair says what each hit did and
// how long the kill took.
public partial class Manager
{
    internal const string RangeMapName = "Shooting Range";
    public const string RangeScenePath = "Assets/Scenes/Shooting Range.unity";

    private Transform lane, shooterSpawn, targetSpawn;
    private readonly Dictionary<(Color color, bool lit), List<MeshFilter>> rangeDetailGroups = new();
    private readonly List<Mesh> rangeDetailMeshes = new();
    private static readonly Color RangeDeck = new Color(0.19f, 0.25f, 0.28f), RangeSteel = new Color(0.12f, 0.19f, 0.23f),
        RangeEnamel = new Color(0.25f, 0.43f, 0.44f), RangeImpact = new Color(0.55f, 0.64f, 0.63f),
        RangeCyan = new Color(0.12f, 0.91f, 1f), RangeViolet = new Color(0.64f, 0.46f, 1f);
    private readonly Dictionary<Color, Material> rangeSurfaces = new();
    private MapArtPass.LampPools rangeLight;
    private Text rangeTitle, rangeHint, backstopSign;
    // The coaching hint's dark plate, sized to the hint
    private Image rangeHintPlate;
    private int displayedCaps = -1, displayedDistance;
    private bool displayedMotion;
    private int rangeCaps;
    private int rangeLessonCapId;
    private int targetDistance = 8;
    private bool movingTarget, freeRange, changingScene, offerMatch, optionalDrill, optionalDrillComplete, rangeDrillSkippedLesson;
    // A drill just ended: ask what to do next once no menu is in the way
    private bool promptNext;
    private bool practiceCapTipShown;
    private float hintUntil, rangeStepActiveSeconds;
    private RectTransform rangePanel;
    private string rangeHintShown = "";
    private const float RangeHintWidth = 500f;
    private bool playDrillComplete, playDrillStep;
    private bool rangeHelpShown;
    private int rangeMisses;
    // Free practice: the hits on the current target since it was last at full health
    private int rangeHits, rangeFirstHitTick;
    private string rangeHitForm;
    // The input device the coaching text was written for (0 keyboard and mouse, 1 controller, 2 touch)
    private int displayedDevice = -1;
    private PlayerRef targetAwaitingPickup;
    // Steps are shared by the first-time basics and the optional drills.
    private enum RangeStep { None, FirstCap, AimMove, GunForms, LongShot, MovingTarget, CollectCap, SprintJump, Slide, SlideJump, Shove, Snatch, Grenade, AirDash }
    private enum RangeDrill { Basics, AimAndWeapons, Movement, CloseCombat, Grenade }
    private RangeDrill rangeDrill;
    private const RangeStep LastStep = RangeStep.AirDash;
    private const string LongShotForm = "Sniper Rifle";
    private RangeStep rangeStep;
    // Gun forms step: the loadout slots the player has held, as bits
    private int formsTried;
    private Weapon rangeWeapon;
    // Movement steps, from the local body each frame
    private float lastSlideAt = -10f;
    private bool rangeWasSliding, rangeWasAirborne, rangeWasCrouched;
    private int rangeDashBaseline;
    private string rangeHintText = "";
    public bool NeedsTutorialPickup => InRange && !freeRange && rangeDrill == RangeDrill.Basics && rangeStep == RangeStep.MovingTarget;
    public bool InRange => lane != null;
    public bool FreeRange => freeRange;
    public bool RangeLessonActive => InRange && !freeRange;
    internal bool RangeAllowsDash => InRange && !freeRange && rangeStep == RangeStep.AirDash;
    private int touchShots, touchHits;
    internal void RecordTouchShot(bool hit)
    {
        touchShots++;
        if (hit) touchHits++;
    }

    internal string TouchAccuracy => touchShots == 0 ? "No touch shots yet" :
        $"Hits   {touchHits} / {touchShots}   ·   {100f * touchHits / touchShots:0}%";
    internal void ResetTouchShots() => touchShots = touchHits = 0;

    public bool MovingTarget => movingTarget;
    public int TargetDistance => targetDistance;
    private int RangeHat { get; set; } = Hats.Cap;
    public bool IsRangeTarget(int actor) => InRange && IsBotActor(actor);

    public void TrackRangeLessonCap(int id)
    {
        if (NeedsTutorialPickup && id > 0) rangeLessonCapId = id;
    }

    public void ShowPracticeCapTip(PlayerRef shooter)
    {
        if (practiceCapTipShown || InRange || !PracticePvp || !IsCapGrab || shooter != Runner.LocalPlayer) return;
        practiceCapTipShown = true;
        ShowMessage("CAP DROPPED  ·  WALK INTO THE GLOWING RING TO COLLECT IT", PopupQueue.Kind.Tip);
    }

    private void BuildRange()
    {
        lane = new GameObject("Shooting Range").transform;
        lane.SetParent(transform, false);
        Color deck = RangeDeck, steel = RangeSteel, enamel = RangeEnamel;
        Color chalk = new Color(0.79f, 0.86f, 0.82f);
        Color amber = new Color(1f, 0.67f, 0.2f);
        LaneBlock("Deck", new Vector3(0, -0.5f, 9), new Vector3(12, 1, 26), deck, solid: true);
        LaneBlock("Backstop", new Vector3(0, 3, 22), new Vector3(12, 6, 1), steel, solid: true);
        LaneBlock("Rear wall", new Vector3(0, 3, -4), new Vector3(12, 6, 1), steel, solid: true);
        foreach (int side in new[] { -1, 1 })
        {
            LaneBlock("Side wall", new Vector3(side * 6, 3, 9), new Vector3(0.5f, 6, 26), enamel, solid: true);
            LaneBlock("Wall plinth", new Vector3(side * 5.76f, 0.32f, 9), new Vector3(0.08f, 0.64f, 25), steel);
            LaneBlock("Firing line guide", new Vector3(side * 4.7f, 0.012f, 9), new Vector3(0.05f, 0.012f, 18), chalk);
            // A training facility's lit floor channel along each wall's foot, in the side's neon colour
            LaneBlock("Floor channel", new Vector3(side * 5.68f, 0.02f, 9), new Vector3(0.06f, 0.025f, 25), side < 0 ? RangeCyan : RangeViolet, lit: true);
        }
        // A dark rubber mat at the firing position, with a light edge
        LaneBlock("Firing mat", new Vector3(0, 0.02f, -1.3f), new Vector3(3.2f, 0.01f, 2.2f), new Color(0.16f, 0.18f, 0.21f));
        LaneBlock("Firing mat edge", new Vector3(0, 0.006f, -1.3f), new Vector3(3.32f, 0.004f, 2.32f), chalk);
        LaneBlock("Firing line", new Vector3(0, 0.012f, 0), new Vector3(9.45f, 0.012f, 0.14f), amber);
        Color cyan = new Color(0.44f, 0.80f, 1f);
        for (int side = -1; side <= 1; side += 2)
        {
            for (int i = 0; i < 4; i++)
            {
                float z = 1.5f + i * 5f;
                LaneBlock("Equipment panel", new Vector3(side * 5.71f, 2.45f, z), new Vector3(0.06f, 1.1f, 1.8f), steel);
                LaneBlock("Equipment plate", new Vector3(side * 5.66f, 2.45f, z), new Vector3(0.03f, 0.82f, 1.5f), enamel);
                for (int row = 0; row < 3; row++)
                    LaneBlock("Panel vent", new Vector3(side * 5.63f, 2.22f + row * 0.13f, z - 0.18f), new Vector3(0.02f, 0.035f, 0.85f), steel);
                LaneBlock("Panel status", new Vector3(side * 5.62f, 2.7f, z + 0.48f), new Vector3(0.02f, 0.09f, 0.12f), cyan, lit: true);
            }
            for (int i = 0; i < 3; i++)
            {
                Transform stripe = LaneBlock("Firing line chevron", new Vector3(side * (3.3f + i * 0.32f), 0.022f, -0.38f), new Vector3(0.11f, 0.012f, 0.5f), cyan);
                stripe.localRotation = Quaternion.Euler(0f, side * 35f, 0f);
            }
        }
        LaneSign("Laboratory ID", new Vector3(0, 5.55f, 21.39f), new Vector2(820, 80), 0.008f, 52).text = "CAPSHOTS  /  WEAPON SYSTEMS LAB";

        BuildStationCeiling(steel);

        // Gantries frame each distance. Keep the centre clear for the moving target.
        for (int z = 8; z <= 18; z += 5)
        {
            LaneBlock("Crossbeam", new Vector3(0, 5.9f, z), new Vector3(12, 0.28f, 0.45f), steel);
            LaneBlock("Strip light", new Vector3(0, 5.75f, z - 0.12f), new Vector3(6, 0.06f, 0.16f), chalk, lit: true);
            foreach (int side in new[] { -1, 1 })
            {
                LaneBlock("Upright", new Vector3(side * 5.6f, 3, z), new Vector3(0.36f, 6, 0.45f), steel);
                LaneBlock("Brace", new Vector3(side * 5.12f, 5.38f, z), new Vector3(0.24f, 1.5f, 0.38f), steel)
                    .localRotation = Quaternion.Euler(0, 0, side * 45f);
                LaneBlock("Distance tick", new Vector3(side * 4.4f, 0.025f, z), new Vector3(0.65f, 0.015f, 0.1f), chalk);
            }
            LaneBlock("Distance plate", new Vector3(-5.2f, 1.85f, z - 0.25f), new Vector3(1.12f, 0.52f, 0.08f), steel);
            LaneSign("Distance", new Vector3(-5.2f, 1.85f, z - 0.30f), new Vector2(160, 65), 0.007f, 50).text = $"{z} m";
        }

        // A pale impact panel gives the hats a consistent background across map lighting setups.
        LaneBlock("Impact panel", new Vector3(0, 1.95f, 21.45f), new Vector3(9.4f, 3.8f, 0.1f), RangeImpact);
        LaneBlock("Scoreboard trim", new Vector3(0, 4.02f, 21.44f), new Vector3(9.4f, 0.065f, 0.1f), amber, lit: true);
        backstopSign = LaneSign("Lane scoreboard", new Vector3(0, 4.85f, 21.4f), new Vector2(820, 130), 0.011f, 64);

        BatchRangeDetails();
        LightRange();
        shooterSpawn = new GameObject("Firing line").transform;
        shooterSpawn.SetParent(lane, false);
        shooterSpawn.localPosition = Vector3.up;
        targetSpawn = new GameObject("Target mark").transform;
        targetSpawn.SetParent(lane, false);
        targetSpawn.localRotation = Quaternion.Euler(0, 180, 0);
        bool replay = NetworkSession.MatchProperties(Runner).ContainsKey("replaydrill");
        ProfileData profile = Launcher.myProfile;
        freeRange = profile.completedRangeDrill && !replay;
        if (freeRange) return;
        rangeDrill = RangeDrill.Basics;
        rangeDrillSkippedLesson = false;
        EnterRangeStep(NextRangeStep(RangeStep.None));
    }

    private void BuildStationCeiling(Color hull)
    {
        LaneBlock("Pressure hull", new Vector3(0, 6.18f, 9), new Vector3(12.5f, 0.36f, 27), hull, solid: true);
        Color cyan = RangeCyan, violet = RangeViolet;
        foreach (int side in new[] { -1, 1 })
        {
            Color neon = side < 0 ? cyan : violet;
            // Recessed strips along the ceiling shoulders, visible between the gantries.
            LaneBlock("Fixture housing", new Vector3(side * 4.2f, 5.90f, 9), new Vector3(0.6f, 0.18f, 26), hull);
            for (int bay = 0; bay < 5; bay++)
            {
                float z = -0.8f + bay * 5f;
                LaneBlock("Neon tube", new Vector3(side * 4.2f, 5.77f, z), new Vector3(0.21f, 0.08f, 4.5f), neon, lit: true);
            }
        }
        // Emissive strips stay visible at low quality. Two shadowless fixtures light the
        // shooter and drone without placing a realtime light on every tube.
        for (int bay = 0; bay < 2; bay++)
        {
            var fixture = new GameObject("Overhead fill");
            fixture.transform.SetParent(lane, false);
            fixture.transform.localPosition = new Vector3(0, 4.6f, 2 + bay * 13);
            Light light = fixture.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = Color.Lerp(Color.white, bay == 0 ? cyan : violet, 0.28f);
            light.intensity = 3.5f;
            light.range = 12f;
            light.shadows = LightShadows.None;
        }
    }

    private Text LaneSign(string label, Vector3 position, Vector2 size, float scale, int fontSize)
    {
        var sign = new GameObject(label, typeof(RectTransform), typeof(Canvas));
        var rect = (RectTransform)sign.transform;
        rect.SetParent(lane, false);
        sign.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        rect.localPosition = position;
        rect.sizeDelta = size;
        rect.localScale = Vector3.one * scale;
        return UITheme.SetFont(UITheme.NewText("Lettering", rect, fontSize, Color.white, TextAnchor.MiddleCenter), UITheme.FontRole.Display);
    }

    private Transform LaneBlock(string label, Vector3 position, Vector3 scale, Color color, bool solid = false, bool lit = false)
    {
        GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
        block.name = label;
        block.transform.SetParent(lane, false);
        block.transform.localPosition = position;
        block.transform.localScale = scale;
        if (!lit) block.GetComponent<MeshFilter>().sharedMesh = SetDressing.SceneryMesh(PrimitiveType.Cube, SetDressing.Outlined(PrimitiveType.Cube, Matrix4x4.Scale(scale)));
        Renderer renderer = block.GetComponent<Renderer>();
        if (!solid)
        {
            Collider collider = block.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        renderer.sharedMaterial = lit ? DroneBody.GlowMaterial : RangeSurface(color) ?? PlayerCap.SharedMaterial(renderer.sharedMaterial);
        var tint = new MaterialPropertyBlock();
        tint.SetColor("_BaseColor", color);
        if (lit) tint.SetColor("_EmissionColor", color * 1.4f);
        renderer.SetPropertyBlock(tint);
        if (!solid)
        {
            var key = (color, lit);
            if (!rangeDetailGroups.TryGetValue(key, out var group)) rangeDetailGroups[key] = group = new List<MeshFilter>();
            group.Add(block.GetComponent<MeshFilter>());
        }
        return block.transform;
    }

    // The maps' shared surfaces (MapSurface), one material per lane colour: a tiled deck, panelled walls
    // and painted steel. Lane markings stay plain. null: Lit in a plain colour
    private Material RangeSurface(Color color)
    {
        if (!MapSurface.Supported) return null;
        if (rangeSurfaces.TryGetValue(color, out Material made)) return made;
        string kind = color == RangeDeck ? "tile" : color == RangeEnamel ? "panels" : color == RangeSteel ? "metal" : color == RangeImpact ? "concrete" : null;
        if (kind != null)
        {
            made = MapSurface.Create(kind, color, kind == "concrete" ? 0.1f : 0.3f, 0f, false);
            made.name = "Range " + kind;
        }
        return rangeSurfaces[color] = made;
    }

    // Soft light painted round the ceiling strips and neon tubes: one additive mesh, no real lights
    private void LightRange()
    {
        Shader shader = Resources.Load<Shader>("LightPool");
        if (shader == null) return;
        Color white = new Color(0.86f, 0.93f, 1f).linear, deck = RangeDeck.linear, wall = RangeEnamel.linear;
        rangeLight = new MapArtPass.LampPools();
        for (int z = 8; z <= 18; z += 5)
        {
            var under = new Vector3(0, 0.004f, z - 0.12f);
            rangeLight.Add(under, Vector3.right, Vector3.forward, 5.7f, 5.7f, 2.6f, 2.6f, new Vector2(6.4f, 2.6f), deck * white * 1.1f);
            under.y = 5.996f;
            rangeLight.Add(under, Vector3.left, Vector3.forward, 3.9f, 3.9f, 1.9f, 1.9f, new Vector2(4.4f, 1.9f), white * 0.05f);
        }
        foreach (int side in new[] { -1, 1 })
        {
            Color neon = (side < 0 ? RangeCyan : RangeViolet).linear;
            // Down the wall from the tubes, onto the ceiling beside them and along the deck's edge
            rangeLight.Add(new Vector3(side * 5.744f, 5.6f, 9), side < 0 ? Vector3.forward : Vector3.back, Vector3.up, 12.4f, 12.4f, 4.4f, 0.4f, new Vector2(22f, 4.4f), wall * neon * 1.3f);
            rangeLight.Add(new Vector3(side * 4.2f, 5.995f, 9), Vector3.left, Vector3.forward, 1.5f, 1.5f, 12.4f, 12.4f, new Vector2(1.9f, 22f), neon * 0.07f);
            rangeLight.Add(new Vector3(side * 4.6f, 0.005f, 9), Vector3.right, Vector3.forward, side < 0 ? 1.1f : 2.4f, side < 0 ? 2.4f : 1.1f, 12.4f, 12.4f, new Vector2(2.4f, 22f), deck * neon * 0.9f);
        }
        rangeLight.Build(lane, "Range lamp light", shader);
    }

    // Merge non-solid lane decorations by tint and emission after their final rotations are set.
    private void BatchRangeDetails()
    {
        foreach (var entry in rangeDetailGroups)
        {
            if (entry.Value.Count < 2) continue;
            var combined = new CombineInstance[entry.Value.Count];
            Material material = entry.Value[0].GetComponent<Renderer>().sharedMaterial;
            for (int i=0;i<combined.Length;i++)
            {
                MeshFilter source = entry.Value[i];
                combined[i] = new CombineInstance { mesh = source.sharedMesh, transform = lane.worldToLocalMatrix * source.transform.localToWorldMatrix };
            }
            var mesh = new Mesh { name = "Range decoration batch" };
            mesh.CombineMeshes(combined, true, true);
            mesh.RecalculateBounds();
            var go = new GameObject("Range decoration batch", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(lane, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var tint = new MaterialPropertyBlock();
            tint.SetColor("_BaseColor", entry.Key.color);
            if (entry.Key.lit) tint.SetColor("_EmissionColor", entry.Key.color * 1.4f);
            renderer.SetPropertyBlock(tint);
            rangeDetailMeshes.Add(mesh);
            mesh.UploadMeshData(true);
            foreach (MeshFilter source in entry.Value)
            {
                source.gameObject.SetActive(false);
                Destroy(source.gameObject);
            }
        }
        rangeDetailGroups.Clear();
    }

    private void ReleaseRangeDetails()
    {
        foreach (Mesh mesh in rangeDetailMeshes) if (mesh != null) Destroy(mesh);
        rangeDetailMeshes.Clear();
        rangeDetailGroups.Clear();
        foreach (Material material in rangeSurfaces.Values) if (material != null) Destroy(material);
        rangeSurfaces.Clear();
        rangeLight?.Release();
        rangeLight = null;
    }

    private Transform RangeSpawn(bool bot)
    {
        if (bot && freeRange) RangeHat = (RangeHat + Random.Range(1, Hats.Count)) % Hats.Count;
        targetSpawn.localPosition = new Vector3(0, 1, targetDistance);
        return bot ? targetSpawn : shooterSpawn;
    }

    public PlayerInputData RangeTargetInput(Vector3 position)
    {
        Vector3 local = lane.InverseTransformPoint(position);
        float x = movingTarget ? Mathf.Sin((float)Runner.SimulationTime * 1.1f) * 2.8f : 0f;
        // Facing the shooter (+180 yaw), local right and forward are world left and back. For the snatch
        // step it turns its back (0 yaw), and they're the same as the world's.
        if (SnatchStep)
            return new PlayerInputData { Yaw = 0f, Move = Vector2.ClampMagnitude(new Vector2(x - local.x, targetDistance - local.z), 1f) };
        return new PlayerInputData { Yaw = 180f, Move = Vector2.ClampMagnitude(new Vector2(local.x - x, local.z - targetDistance), 1f) };
    }

    public void CycleRangeDistance() => targetDistance = targetDistance == 18 ? 8 : targetDistance + 5;
    public void ToggleRangeMotion() => movingTarget = !movingTarget;
    public void RangeBodyHit()
    {
        if (freeRange || (rangeStep != RangeStep.FirstCap && rangeStep != RangeStep.AimMove
            && rangeStep != RangeStep.LongShot && rangeStep != RangeStep.MovingTarget)) return;
        rangeMisses++;
        if (rangeMisses >= 3)
        {
            rangeHelpShown = true;
            ShowRangeHint("AIM AT THE GLOWING CAP ABOVE ITS BODY", 3f);
        }
        else ShowRangeHint("BODY HIT   ·   AIM UP AT THE CAP", 2f);
    }

    // Host (the range is offline): what a hit did to the free practice target, and how long the kill took from
    // the first hit. A kill with one form names it, so the forms can be compared.
    public void RangeTargetHit(string weaponName, int applied, int healthLeft, int maxHealth, bool capshot)
    {
        if (!freeRange || applied <= 0 || weaponName == SnatchWeaponName) return;
        if (healthLeft + applied >= maxHealth)
        {
            rangeHits = 0;
            rangeFirstHitTick = Runner.Tick.Raw;
            rangeHitForm = weaponName;
        }
        rangeHits++;
        if (rangeHitForm != weaponName) rangeHitForm = "MIXED FORMS";
        if (healthLeft > 0)
        {
            ShowRangeHint($"{(capshot ? "HEAD" : "BODY")} {applied}   ·   {healthLeft} HEALTH LEFT", 2f);
            return;
        }
        string seconds = ((Runner.Tick.Raw - rangeFirstHitTick) * Runner.DeltaTime).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        ShowRangeHint($"{rangeHitForm.ToUpperInvariant()}   ·   {(rangeHits == 1 ? "DOWN IN 1 HIT" : $"DOWN IN {rangeHits} HITS, {seconds} S")}", 3f);
    }

    // A coaching line under the crosshair, up at least long enough to read
    private void ShowRangeHint(string text, float seconds)
    {
        rangeHintText = text;
        hintUntil = Time.unscaledTime + Mathf.Max(seconds, PopupQueue.HoldSeconds(text, PopupQueue.Kind.Info, false));
    }

    // The coaching panel at the top, tall enough for its wrapped text
    private void FitRangePanel()
    {
        if (rangePanel == null || rangeTitle == null) return;
        float height = Mathf.Max(96f, rangeTitle.preferredHeight + 28f);
        rangePanel.sizeDelta = new Vector2(rangePanel.sizeDelta.x, height);
    }

    private bool SnatchStep => !freeRange && rangeStep == RangeStep.Snatch;

    private bool SkipsRangeStep(RangeStep step)
    {
        switch (rangeDrill)
        {
            case RangeDrill.Basics:
                return step == RangeStep.AimMove || step == RangeStep.LongShot || step == RangeStep.SprintJump
                    || step == RangeStep.Slide || step == RangeStep.SlideJump || step == RangeStep.Shove
                    || step == RangeStep.Snatch || step == RangeStep.Grenade || step == RangeStep.AirDash;
            case RangeDrill.AimAndWeapons:
                return step == RangeStep.FirstCap || step == RangeStep.SprintJump || step == RangeStep.Slide
                    || step == RangeStep.SlideJump || step == RangeStep.CollectCap || step == RangeStep.Shove
                    || step == RangeStep.Snatch || step == RangeStep.Grenade || step == RangeStep.AirDash;
            case RangeDrill.Movement:
                return step != RangeStep.SprintJump && step != RangeStep.Slide && step != RangeStep.SlideJump && step != RangeStep.AirDash;
            case RangeDrill.CloseCombat:
                return step != RangeStep.Shove && step != RangeStep.Snatch;
            case RangeDrill.Grenade:
                return step != RangeStep.Grenade;
            default:
                return true;
        }
    }

    // The step after 'step' this player gets, or past LastStep when the drill is done
    private RangeStep NextRangeStep(RangeStep step)
    {
        do step++; while (step <= LastStep && SkipsRangeStep(step));
        return step;
    }

    private void AdvanceRange(bool skipped = false)
    {
        if (!skipped)
        {
            playDrillStep = true;
            Telemetry.RangeStep((int)rangeStep, $"{rangeStep}:completed");
        }
        RangeStep next = NextRangeStep(rangeStep);
        if (next > LastStep) FinishRangeTutorial();
        else EnterRangeStep(next);
    }

    // Sets the target up for a step: where it stands (it walks there, or spawns there) and whether it strafes
    private void EnterRangeStep(RangeStep step)
    {
        rangeStep = step;
        if (step != RangeStep.None) Telemetry.RangeStep((int)step, step.ToString());
        hintUntil = 0f;
        rangeStepActiveSeconds = 0f;
        rangeHelpShown = false;
        rangeMisses = 0;
        displayedCaps = -1;
        movingTarget = step == RangeStep.MovingTarget;
        targetDistance = step == RangeStep.LongShot ? 18
            : step == RangeStep.GunForms || step == RangeStep.MovingTarget || step == RangeStep.Grenade ? 13 : 8;
        formsTried = 0;
        lastSlideAt = -10f;
        rangeDashBaseline = Player.Local != null ? Player.Local.AirDashTick : 0;
    }

    // Host (the range is offline): the local player grabbed the range target, from behind or not
    public void RangeGrab(bool behind)
    {
        if (freeRange) return;
        if (rangeStep == RangeStep.Shove)
        {
            if (behind) ShowRangeHint("THAT WAS A SNATCH   ·   SHOVE IT FROM THE FRONT", 2.5f);
            else AdvanceRange();
            return;
        }
        if (rangeStep != RangeStep.Snatch) return;
        if (!behind) ShowRangeHint("SHOVED   ·   GET BEHIND IT TO TAKE THE CAP", 2.5f);
        else AdvanceRange();
    }

    // The dropped cap was collected: the target comes back for the next step
    private void RangeCapCollected()
    {
        ScheduleSpawn(targetAwaitingPickup);
        targetAwaitingPickup = PlayerRef.None;
        rangeLessonCapId = 0;
        AdvanceRange();
    }

    private void CountRangeCap(string weaponName)
    {
        rangeCaps++;
        if (freeRange) return;
        hintUntil = 0f;
        if (rangeStep == RangeStep.FirstCap || rangeStep == RangeStep.AimMove || rangeStep == RangeStep.MovingTarget)
            AdvanceRange();
        else if (rangeStep == RangeStep.LongShot)
        {
            if (weaponName == LongShotForm) AdvanceRange();
            else ShowRangeHint("CAPSHOT   ·   NOW LAND ONE WITH THE SNIPER RIFLE", 2.5f);
        }
    }

    // Host: a plasma blast hurt the range target (the drill's grenade step counts a kill)
    public bool RangeTakesPlasma => freeRange || rangeStep == RangeStep.Grenade;

    public void RangeGrenadeHit(bool lethal)
    {
        if (!freeRange && rangeStep == RangeStep.Grenade && !lethal)
            ShowRangeHint("CLOSE   ·   STICK IT TO THE DRONE FOR A SURE KILL", 2.5f);
    }

    private void RangeGrenadeKill()
    {
        if (!freeRange && rangeStep == RangeStep.Grenade) AdvanceRange();
    }

    // The gun form and movement steps, read from the local body (the range is offline, so it's the host's own)
    private void TrackRangeMoves()
    {
        Player body = Player.Local;
        if (freeRange || body == null) return;
        if (rangeStep == RangeStep.GunForms) TrackGunForms(body);
        bool sliding = body.IsSliding, airborne = !body.IsGrounded, crouched = body.IsCrouched;
        bool takeOff = airborne && !rangeWasAirborne && body.CurrentVelocity.y > 1f;
        if (sliding) lastSlideAt = Time.unscaledTime;
        switch (rangeStep)
        {
            case RangeStep.SprintJump:
                if (!takeOff) break;
                if (body.HorizontalSpeed > body.WalkSpeed * 1.1f) AdvanceRange();
                else ShowRangeHint("JUMPED   ·   SPRINT FIRST, THEN JUMP", 2.5f);
                break;
            case RangeStep.Slide:
                if (sliding) AdvanceRange();
                else if (crouched && !rangeWasCrouched && !airborne) ShowRangeHint("CROUCHED   ·   SPRINT FIRST, THEN CROUCH TO SLIDE", 2.5f);
                break;
            case RangeStep.SlideJump:
                if (takeOff && Time.unscaledTime - lastSlideAt < 0.3f) AdvanceRange();
                else if (rangeWasSliding && !sliding && !airborne) ShowRangeHint("SLIDING   ·   JUMP BEFORE THE SLIDE ENDS", 2.5f);
                break;
            case RangeStep.AirDash:
                if (body.AirDashTick != 0 && body.AirDashTick != rangeDashBaseline) AdvanceRange();
                break;
        }
        rangeWasSliding = sliding;
        rangeWasAirborne = airborne;
        rangeWasCrouched = crouched;
    }

    private void TrackGunForms(Player body)
    {
        if (rangeWeapon == null || rangeWeapon.gameObject != body.gameObject) rangeWeapon = body.GetComponent<Weapon>();
        Gun gun = rangeWeapon != null ? rangeWeapon.CurrentGun : null;
        if (gun == null) return;
        int bit = 1 << rangeWeapon.EquippedIndex;
        if ((formsTried & bit) != 0) return;
        bool first = formsTried == 0;
        formsTried |= bit;
        displayedCaps = -1;
        int tried = 0;
        for (int i = 0; i < rangeWeapon.loadout.Length; i++)
            if ((formsTried & (1 << i)) != 0) tried++;
        int required = rangeDrill == RangeDrill.Basics ? 2 : rangeWeapon.loadout.Length;
        if (tried >= required) AdvanceRange();
        // The form held when the step starts is the one they know already
        if (!first) ShowRangeHint(FormTip(gun.gunName), 3f);
    }

    private static string FormTip(string form)
    {
        switch (form)
        {
            case "Shotgun": return "SHOTGUN   ·   DEVASTATING UP CLOSE, WEAK AT RANGE";
            case "Machine Gun": return "MACHINE GUN   ·   HOLD FIRE, BEST AT MID RANGE";
            case "Pistol": return "PISTOL   ·   ACCURATE ALL-ROUNDER";
            case LongShotForm: return "SNIPER RIFLE   ·   AIM TO SCOPE IN, CAPSHOTS AT ANY RANGE";
            default: return form.ToUpperInvariant();
        }
    }

    private void FinishRangeTutorial()
    {
        Telemetry.RangeStep((int)LastStep + 1, rangeDrillSkippedLesson ? "CompleteWithSkips" : "Complete");
        optionalDrillComplete = optionalDrill;
        freeRange = true;
        rangeStep = RangeStep.None;
        optionalDrill = false;
        movingTarget = false;
        targetDistance = 8;
        hintUntil = 0f;
        displayedCaps = -1;
        if (rangeDrill == RangeDrill.Basics) Launcher.myProfile.completedRangeDrill = true;
        else if (!rangeDrillSkippedLesson && rangeDrill == RangeDrill.Movement) Launcher.myProfile.completedMovesDrill = true;
        else if (!rangeDrillSkippedLesson && rangeDrill == RangeDrill.CloseCombat) Launcher.myProfile.completedGrabDrill = true;
        Data.SaveProfile(Launcher.myProfile);
        playDrillComplete = true;
        offerMatch = rangeDrill == RangeDrill.Basics;
        promptNext = true;
    }

    public void SkipRangeLesson()
    {
        if (!RangeLessonActive) return;
        Telemetry.RangeStep((int)rangeStep, $"{rangeStep}:skipped");
        rangeDrillSkippedLesson = true;
        if (rangeDrill == RangeDrill.Basics && rangeStep == RangeStep.MovingTarget)
        {
            Telemetry.RangeStep((int)RangeStep.CollectCap, $"{RangeStep.CollectCap}:skipped");
            rangeStep = RangeStep.CollectCap;
        }
        if (rangeStep == RangeStep.CollectCap)
        {
            if (rangeLessonCapId > 0)
            {
                capExpiry.Remove(rangeLessonCapId);
                RemoveCap(rangeLessonCapId);
            }
            rangeLessonCapId = 0;
            if (targetAwaitingPickup != PlayerRef.None)
            {
                ScheduleSpawn(targetAwaitingPickup);
                targetAwaitingPickup = PlayerRef.None;
            }
        }
        AdvanceRange(true);
    }

    // The optional drills as buttons in a dialog (the range prompt and the pause menu's picker)
    internal void AddRangeDrillButtons(MenuDialog dialog, System.Action chosen = null)
    {
        Add("AIM AND WEAPONS", RangeDrill.AimAndWeapons);
        Add("MOVEMENT", RangeDrill.Movement);
        Add("SHOVE AND SNATCH", RangeDrill.CloseCombat);
        Add("PLASMA GRENADE", RangeDrill.Grenade);

        void Add(string label, RangeDrill drill) => UITheme.NewButton(dialog.Content, label, UITheme.ButtonStyle.Secondary, () =>
        {
            dialog.Close();
            BeginRangeDrill(drill);
            chosen?.Invoke();
        }, UITheme.MenuBodySize, 48f);
    }

    // What to do next, asked on screen: the optional drills, a match against bots or more free
    // practice. Opens by itself when a drill ends, and from free practice with Ready (Tools on touch).
    public void OpenRangePrompt()
    {
        if (!InRange || !freeRange || changingScene || MenuDialog.IsOpen) return;
        string title = offerMatch ? "BASICS COMPLETE" : optionalDrillComplete ? "DRILL COMPLETE" : "OPTIONAL DRILLS";
        string message = offerMatch ? "Try an easy Cap Grab match against bots, pick an optional drill, or keep practicing."
            : optionalDrillComplete ? "Pick another optional drill, play a match against bots, or keep practicing."
            : "Pick a short lesson, or play a match against bots. You can skip any step from the pause menu.";
        offerMatch = optionalDrillComplete = false;
        MenuDialog dialog = MenuDialog.Open(title, message, "PLAY VS BOTS", UITheme.ButtonStyle.Primary, StartRangeMatch, "KEEP PRACTICING");
        AddRangeDrillButtons(dialog);
        // Frees the mouse for the dialog and keeps its presses out of the lane
        Pause pause = FindAnyObjectByType<Pause>();
        if (pause != null) pause.HoldForDialog(dialog);
    }

    private void BeginRangeDrill(RangeDrill drill)
    {
        if (!InRange || !freeRange) return;
        rangeDrill = drill;
        optionalDrill = true;
        optionalDrillComplete = false;
        rangeDrillSkippedLesson = false;
        freeRange = false;
        offerMatch = false;
        // Back to the firing line, facing the target, wherever the last drill or free practice ended
        if (Player.Local != null) Player.Local.ReturnTo(shooterSpawn);
        EnterRangeStep(NextRangeStep(RangeStep.None));
    }

    private void ShowRangeStepHelp()
    {
        switch (rangeStep)
        {
            case RangeStep.FirstCap:
            case RangeStep.AimMove:
            case RangeStep.LongShot:
            case RangeStep.MovingTarget:
                ShowRangeHint("AIM AT THE GLOWING CAP ABOVE ITS BODY", 3f);
                break;
            case RangeStep.GunForms:
                ShowRangeHint("CHANGE GUN FORM WITH SWAP OR THE WEAPON KEYS", 3f);
                break;
            case RangeStep.CollectCap:
                ShowRangeHint("WALK INTO THE GLOWING RING UNDER THE DROPPED CAP", 3f);
                break;
            case RangeStep.SprintJump:
                ShowRangeHint("SPRINT FIRST, THEN JUMP WHILE MOVING", 3f);
                break;
            case RangeStep.Slide:
                ShowRangeHint("SPRINT FIRST, THEN CROUCH TO SLIDE", 3f);
                break;
            case RangeStep.SlideJump:
                ShowRangeHint("JUMP BEFORE THE SLIDE ENDS", 3f);
                break;
            case RangeStep.AirDash:
                ShowRangeHint(TouchControls.UsingTouch && GameSettings.TouchSwipe
                    ? "JUMP, THEN SWIPE FROM DASH WHILE AIRBORNE"
                    : "JUMP, MOVE, THEN DASH WHILE AIRBORNE", 3f);
                break;
            case RangeStep.Shove:
                ShowRangeHint("GET IN FRONT OF THE DRONE AND USE GRAB", 3f);
                break;
            case RangeStep.Snatch:
                ShowRangeHint("GET BEHIND THE DRONE AND USE GRAB", 3f);
                break;
            case RangeStep.Grenade:
                ShowRangeHint("HOLD GRENADE TO COOK IT, THEN STICK IT TO THE DRONE", 3f);
                break;
        }
    }

    // The backstop sign during the drill, or null for the capshot count
    private string RangeSign()
    {
        switch (rangeStep)
        {
            case RangeStep.GunForms:
                int total = rangeWeapon != null && rangeWeapon.loadout != null ? rangeWeapon.loadout.Length : 4, tried = 0;
                for (int i = 0; i < total; i++) if ((formsTried & (1 << i)) != 0) tried++;
                return rangeDrill == RangeDrill.Basics ? $"CHANGE FORM  {tried} / 2" : $"FORMS TRIED  {tried} / {total}";
            case RangeStep.LongShot: return "18 m   ·   SNIPER";
            case RangeStep.CollectCap: return "COLLECT THE CAP";
            case RangeStep.SprintJump:
            case RangeStep.Slide:
            case RangeStep.SlideJump: return "MOVEMENT";
            case RangeStep.AirDash: return "AIR DASH";
            case RangeStep.Shove: return "SHOVE IT";
            case RangeStep.Snatch: return "SNATCH ITS CAP";
            case RangeStep.Grenade: return "STICK A GRENADE";
            default: return null;
        }
    }

    // The action whose binding dashes on this device: Jump's, until Air Dash is rebound separately
    private static InputAction DashAction(bool pad)
    {
        int index = pad ? GameInput.GamepadBindingIndex(GameInput.AirDash) : GameInput.KeyboardBindingIndex(GameInput.AirDash);
        return GameInput.DashFollowsJump(index) ? GameInput.Jump : GameInput.AirDash;
    }

    private string TutorialPrompt()
    {
        bool touch = TouchControls.UsingTouch;
        bool pad = !touch && ControlsHint.UsingGamepad();
        // The button for an action on the device in use: the touch button's label, the controller's or the key
        string Bind(InputAction action, string padDefault, string touchLabel) =>
            touch ? touchLabel : pad ? ControlsHint.PadKey(action, padDefault) : ControlsHint.Key(action);
        int number = 0, total = 0;
        for (RangeStep step = RangeStep.FirstCap; step <= LastStep; step++)
        {
            if (SkipsRangeStep(step)) continue;
            total++;
            if (step <= rangeStep) number++;
        }
        // "press" a key or button, "tap" a touch button
        string Press(InputAction action, string padDefault, string touchLabel) => (touch ? "tap " : "press ") + Bind(action, padDefault, touchLabel);
        string grab = Press(GameInput.Snatch, "R3", "GRAB");
        string jump = Press(GameInput.Jump, "A", "JUMP");
        string title, body;
        switch (rangeStep)
        {
            case RangeStep.FirstCap:
                string move = touch ? "Move on the left. Drag on the right or on FIRE to aim." : pad
                    ? "Move with the left stick and look with the right." : $"Move with {ControlsHint.MoveKeys()} and look with the mouse.";
                title = "FIRST CAP";
                body = $"{move}\nLine up the crosshair with the blue cap and {Press(GameInput.Fire, "RT", "FIRE")}.";
                break;
            case RangeStep.AimMove:
                title = "AIM ON THE MOVE";
                body = $"{(touch && !GameSettings.TouchHoldAim ? "Tap" : "Hold")} {Bind(GameInput.Aim, "LT", "AIM")} and step sideways. Keep the cap in your sights.\nLand another capshot while you practice tracking.";
                break;
            case RangeStep.GunForms:
                string swap = touch ? "SWAP (hold and slide to select)" : pad ? $"{ControlsHint.PadKey(GameInput.WeaponPrev, "LB")} and {ControlsHint.PadKey(GameInput.WeaponNext, "RB")}"
                    : $"{ControlsHint.Key(GameInput.Weapon1)}-{ControlsHint.Key(GameInput.Weapon4)} or the mouse wheel";
                title = "GUN FORMS";
                body = rangeDrill == RangeDrill.Basics
                    ? $"Your gun transforms. Change its form once with {swap}.\nEach form fits a different range. They share one energy cell."
                    : $"Your gun transforms. Change its form with {swap} and try all four.\nEach form fits a different range. They share one energy cell: {Bind(GameInput.Reload, "X", "RELOAD")} swaps in a fresh one.";
                break;
            case RangeStep.LongShot:
                title = "LONG SHOT";
                body = $"The drone has backed off to 18 m. Switch to the sniper rifle and {(touch && !GameSettings.TouchHoldAim ? "tap" : "hold")} {Bind(GameInput.Aim, "LT", "AIM")} to scope in.\nPick the form for the distance: land a capshot with the sniper.";
                break;
            case RangeStep.MovingTarget:
                title = "MOVING TARGET";
                body = "Follow the drone as it strafes. The pistol or machine gun make tracking easier.\nThis cap will drop for you to collect.";
                break;
            case RangeStep.CollectCap:
                title = "CAP GRAB";
                body = "Walk into the glowing ring under the fallen cap to score.\nIn a match, reclaim your own cap to deny the enemy that point.";
                break;
            case RangeStep.SprintJump:
                string sprint = touch ? (GameSettings.TouchRun ? "Push the left pad forward" : "Push well past the stick rim") : pad ? $"Click {ControlsHint.PadKey(GameInput.Sprint, "L3")}" : $"Hold {ControlsHint.Key(GameInput.Sprint)}";
                title = "SPRINT AND JUMP";
                body = $"{sprint} to sprint, then {jump} while running.\nA jump keeps your sprint speed in the air.";
                break;
            case RangeStep.Slide:
                string slide = pad ? $"press {ControlsHint.PadKey(GameInput.Crouch, "B")} (or {ControlsHint.PadKey(GameInput.Slide, "D-pad right")})" : Press(GameInput.Crouch, "B", touch && GameSettings.TouchContext ? "SLIDE" : "CROUCH");
                title = "SLIDE";
                body = $"While sprinting, {slide} to slide.\nA slide is a quick burst with a lower hitbox: dodge shots or close in fast.";
                break;
            case RangeStep.SlideJump:
                title = "SLIDE JUMP";
                body = touch && GameSettings.TouchSwipe
                    ? "Sprint, then swipe up on the slide button.\nCarry your speed into the jump."
                    : $"Slide, then {jump} before the slide ends.\nThe jump carries the slide's speed into the air.";
                break;
            case RangeStep.AirDash:
                title = "AIR DASH";
                body = touch && GameSettings.TouchSwipe
                    ? "Jump, then swipe from DASH in the direction you want to go.\nLand to recharge your dash."
                    : $"Jump while moving, then {Press(DashAction(pad), "A", "DASH")} in the air.\nLand to recharge your dash.";
                break;
            case RangeStep.Shove:
                title = "SHOVE";
                body = $"Fly up to the drone and {grab} to shove it from the front.\nA shove does a little damage and knocks enemies back.";
                break;
            case RangeStep.Snatch:
                title = "SNATCH";
                body = $"Now it has turned away. Get behind it and {grab} to snatch its cap.\nA snatch from behind is an instant kill, and scores at once in Cap Grab.";
                break;
            default:
                title = "PLASMA GRENADE";
                body = $"Hold {Bind(GameInput.Grenade, "Y", "NADE")} to cook a grenade, let go to throw. Stick it to the drone.\nA stuck grenade always kills. The blast hurts you too, so keep your distance.";
                break;
        }
        string label = optionalDrill ? "OPTIONAL   ·   " : "";
        return $"{title}   ·   {label}{number} / {total}\n<size=19>{body}</size>";
    }

    private void UpdateRangeHud()
    {
        if (playDrillComplete)
        {
            playDrillComplete = false;
            MenuAudio.DrillCompleted();
        }
        else if (playDrillStep) MenuAudio.DrillStep();
        playDrillStep = false;
        TrackRangeMoves();
        if (RangeLessonActive && !Pause.paused && !MenuDialog.IsOpen)
        {
            rangeStepActiveSeconds += Time.unscaledDeltaTime;
            if (!rangeHelpShown && rangeStepActiveSeconds >= 15f)
            {
                rangeHelpShown = true;
                ShowRangeStepHelp();
            }
        }
        if (rangeTitle == null)
        {
            rangePanel = NewLayer("Range score", new Vector2(0.5f, 0.9f), new Vector2(680f, 96f), Hud.transform);
            RectTransform top = rangePanel;
            // The announcement style: a dark card with a blue accent on its top edge
            Image plate = UITheme.NewAnnounceCard("Coaching panel", top, UITheme.HudAccent);
            UITheme.Stretch(plate.rectTransform);
            plate.raycastTarget = false;
            rangeTitle = UITheme.NewText("Caps", top, 24, UITheme.TextColor, TextAnchor.MiddleCenter);
            UITheme.SetFont(rangeTitle, UITheme.FontRole.Data);
            UITheme.Inset(rangeTitle.rectTransform, 20f, 20f);
            // Long coaching wraps; the panel grows to fit (FitRangePanel)
            rangeTitle.horizontalOverflow = HorizontalWrapMode.Wrap;
            UITheme.AddShadow(rangeTitle);
            var aim = NewLayer("Range coaching", new Vector2(0.5f, 0.43f), new Vector2(540f, 40f), Hud.transform);
            rangeHintPlate = UITheme.NewImage("Hint plate", aim, UITheme.AnnounceSurface, UITheme.AnnounceRadius);
            rangeHintPlate.raycastTarget = false;
            rangeHintPlate.gameObject.SetActive(false);
            rangeHint = UITheme.NewText("Hint", aim, 20, UITheme.HudAccent, TextAnchor.MiddleCenter);
            UITheme.SetFont(rangeHint, UITheme.FontRole.Body);
            UITheme.Place(rangeHint.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(RangeHintWidth, 40f));
            UITheme.AddShadow(rangeHint);
        }
        int device = TouchControls.UsingTouch ? 2 : ControlsHint.UsingGamepad() ? 1 : 0;
        if (displayedCaps != rangeCaps || displayedDistance != targetDistance || displayedMotion != movingTarget || displayedDevice != device)
        {
            displayedDevice = device;
            displayedCaps = rangeCaps;
            displayedDistance = targetDistance;
            displayedMotion = movingTarget;
            string score = rangeCaps == 1 ? "1 CAPSHOT" : $"{rangeCaps} CAPSHOTS";
            backstopSign.text = score;
            if (!freeRange)
            {
                string sign = RangeSign();
                if (sign != null) backstopSign.text = sign;
                rangeTitle.text = TutorialPrompt();
            }
            else
            {
                string motion = movingTarget ? "MOVING" : "STATIONARY";
                string dashKey = device == 2 ? (GameSettings.TouchContext ? "DASH" : "JUMP") : device == 1
                    ? ControlsHint.PadKey(GameInput.AirDash, "A") : ControlsHint.Key(GameInput.AirDash);
                string dashTip = device == 2 && GameSettings.TouchSwipe
                    ? "Swipe from the jump button in midair to choose a dash direction."
                    : $"Move and tap {dashKey} midair to dash once per jump.";
                string prompt = device == 2 ? "Tap TOOLS" : "Press " + (device == 1
                    ? ControlsHint.PadKey(GameInput.Ready, "D-pad up") : ControlsHint.Key(GameInput.Ready));
                rangeTitle.text = $"FREE PRACTICE   ·   {targetDistance} m   ·   {motion}\n<size=19>{dashTip}\n{prompt} for optional drills or a match against bots.</size>";
            }
            FitRangePanel();
        }
        string hint = Time.unscaledTime < hintUntil ? rangeHintText : "";
        if (rangeHintShown != hint)
        {
            rangeHintShown = hint;
            rangeHint.text = hint;
            rangeHintPlate.gameObject.SetActive(hint.Length > 0);
            // One line if it fits, otherwise its parts on lines of their own, wrapped to the hint's width
            rangeHint.horizontalOverflow = HorizontalWrapMode.Overflow;
            if (rangeHint.preferredWidth > RangeHintWidth) rangeHint.text = TipText(hint.Replace("   ·   ", "  ·  "));
            rangeHint.horizontalOverflow = HorizontalWrapMode.Wrap;
            float width = Mathf.Min(rangeHint.preferredWidth, RangeHintWidth), height = Mathf.Max(40f, rangeHint.preferredHeight + 14f);
            rangeHint.rectTransform.sizeDelta = new Vector2(RangeHintWidth, height);
            UITheme.Place(rangeHintPlate.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(width + 40f, height));
        }
        if ((promptNext || (freeRange && GameInput.Pressed(GameInput.Ready))) && !Pause.paused && !MenuDialog.IsOpen)
        {
            promptNext = false;
            OpenRangePrompt();
        }
    }

    public void StartRangeMatch() => ReloadRangeMap(false);
    public void ReplayRangeTutorial() => ReloadRangeMap(true);

    private void ReloadRangeMap(bool replay)
    {
        if (!InRange || changingScene) return;
        changingScene = true;
        var settings = new Dictionary<string, SessionProperty>();
        foreach (var item in NetworkSession.MatchProperties(Runner)) settings[item.Key] = item.Value;
        int sceneIndex;
        if (replay)
        {
            sceneIndex = gameObject.scene.buildIndex;
            settings["replaydrill"] = 1;
            LoadingScreen.Show("LOADING MAP", RangeMapName, "RANGE TUTORIAL");
        }
        else
        {
            var practiceMap = Launcher.Maps[(int)settings["map"]];
            sceneIndex = practiceMap.scene;
            settings["mapname"] = practiceMap.name;
            settings.Remove("replaydrill");
            settings["bots"] = settings["practicebots"];
            settings.Remove("practicebots");
            int mode = settings.TryGetValue("practicemode", out var practiceMode) ? (int)practiceMode : (int)MatchMode.CapGrab;
            settings.Remove("practicemode");
            settings["mode"] = mode;
            settings.Remove("killcount");
            settings.Remove("matchlength");
            if (settings.TryGetValue("practicelength", out var length)) settings["matchlength"] = length;
            else settings["killcount"] = settings.TryGetValue("practicekills", out var kills) ? (int)kills : 10;
            settings.Remove("practicelength");
            settings.Remove("practicekills");
            int skill = settings.TryGetValue("botskill", out var botSkill) ? (int)botSkill : BotLogic.Easy;
            string goal = mode == (int)MatchMode.CapGrab && settings.ContainsKey("killcount") && (int)settings["killcount"] > 0
                ? $"COLLECT {(int)settings["killcount"]} CAPS TO WIN" : LoadingScreen.ModeName(mode);
            LoadingScreen.Show("PRACTICE VS BOTS", goal, BotLogic.SkillNames[Mathf.Clamp(skill, 0, BotLogic.SkillNames.Length - 1)]);
        }
        NetworkSession.UpdateMatchProperties(Runner, settings);
        StartCoroutine(LoadMapAfter(sceneIndex, 0.6f));
    }
}

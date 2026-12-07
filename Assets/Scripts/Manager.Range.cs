using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.UI;

// The offline firing lane, built at runtime in its own scene. The target is a real player prefab driven by
// range input, so weapon spread, pellet aggregation, hit markers and the flying hat are shared.
// The drill: four capshots, collecting the last cap, then a shove from the front and a cap snatched from
// behind (RangeGrab: the target turns its back for that one).
public partial class Manager
{
    internal const string RangeMapName = "Shooting Range";
    public const string RangeScenePath = "Assets/Scenes/Shooting Range.unity";

    private Transform lane, shooterSpawn, targetSpawn;
    private readonly Dictionary<(Color color, bool lit), List<MeshFilter>> rangeDetailGroups = new();
    private readonly List<Mesh> rangeDetailMeshes = new();
    private Text rangeTitle, rangeHint, backstopSign;
    // The coaching hint's dark plate, sized to the hint
    private Image rangeHintPlate;
    private int displayedCaps = -1, displayedDistance;
    private bool displayedMotion;
    private int rangeCaps;
    private int targetDistance = 8;
    private bool movingTarget, freeRange, changingScene, offerMatch;
    private float hintUntil, offerAfter;
    private RectTransform rangePanel;
    private string rangeHintShown = "";
    private const float RangeHintWidth = 500f;
    private bool playDrillComplete;
    private PlayerRef targetAwaitingPickup;
    private const int TutorialShots = 4;
    private const int TutorialSteps = 7;
    // The drill's grab steps: 0 not reached, 1 shove the target, 2 snatch its cap from behind
    private int rangeGrabStep;
    private string rangeHintText = "";
    public bool NeedsTutorialPickup => InRange && !freeRange && rangeGrabStep == 0 && rangeCaps == TutorialShots - 1;
    public bool InRange => lane != null;
    public bool FreeRange => freeRange;
    public bool MovingTarget => movingTarget;
    public int TargetDistance => targetDistance;
    private int RangeHat { get; set; } = Hats.Cap;
    public bool IsRangeTarget(int actor) => InRange && IsBotActor(actor);

    private void BuildRange()
    {
        lane = new GameObject("Shooting Range").transform;
        lane.SetParent(transform, false);
        Color deck = new Color(0.19f, 0.25f, 0.28f);
        Color steel = new Color(0.12f, 0.19f, 0.23f);
        Color enamel = new Color(0.25f, 0.43f, 0.44f);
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
        }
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
        LaneBlock("Impact panel", new Vector3(0, 1.95f, 21.45f), new Vector3(9.4f, 3.8f, 0.1f), new Color(0.55f, 0.64f, 0.63f));
        LaneBlock("Scoreboard trim", new Vector3(0, 4.02f, 21.44f), new Vector3(9.4f, 0.065f, 0.1f), amber, lit: true);
        backstopSign = LaneSign("Lane scoreboard", new Vector3(0, 4.85f, 21.4f), new Vector2(820, 130), 0.011f, 64);

        BatchRangeDetails();
        shooterSpawn = new GameObject("Firing line").transform;
        shooterSpawn.SetParent(lane, false);
        shooterSpawn.localPosition = Vector3.up;
        targetSpawn = new GameObject("Target mark").transform;
        targetSpawn.SetParent(lane, false);
        targetSpawn.localRotation = Quaternion.Euler(0, 180, 0);
        bool replay = NetworkSession.MatchProperties(Runner).ContainsKey("replaydrill");
        freeRange = Launcher.myProfile.completedRangeDrill && !replay;
        // Finished the drill before it had the grab steps: just those
        if (freeRange && !Launcher.myProfile.completedGrabDrill)
        {
            freeRange = false;
            rangeGrabStep = 1;
        }
    }

    private void BuildStationCeiling(Color hull)
    {
        LaneBlock("Pressure hull", new Vector3(0, 6.18f, 9), new Vector3(12.5f, 0.36f, 27), hull, solid: true);
        Color cyan = new Color(0.12f, 0.91f, 1f);
        Color violet = new Color(0.64f, 0.46f, 1f);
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
            fixture.transform.localPosition = new Vector3(0, 5.35f, 2 + bay * 13);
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
        Renderer renderer = block.GetComponent<Renderer>();
        if (!solid)
        {
            Collider collider = block.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        renderer.sharedMaterial = lit ? DroneBody.GlowMaterial : PlayerCap.SharedMaterial(renderer.sharedMaterial);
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
        if (freeRange || rangeGrabStep > 0) return;
        ShowRangeHint("BODY HIT   ·   AIM UP AT THE HAT", 2f);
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

    private bool SnatchStep => !freeRange && rangeGrabStep == 2;

    // Host (the range is offline): the local player grabbed the range target, from behind or not
    public void RangeGrab(bool behind)
    {
        if (freeRange || rangeGrabStep == 0) return;
        if (rangeGrabStep == 1)
        {
            if (behind)
            {
                ShowRangeHint("THAT WAS A SNATCH   ·   SHOVE IT FROM THE FRONT", 2.5f);
                return;
            }
            rangeGrabStep = 2;
            hintUntil = 0f;
            displayedCaps = -1;
            return;
        }
        if (!behind)
        {
            ShowRangeHint("SHOVED   ·   GET BEHIND IT TO TAKE THE CAP", 2.5f);
            return;
        }
        FinishRangeTutorial();
    }

    // The cap was collected: on to the grab steps, the target back at the first mark and standing still
    private void StartGrabDrill()
    {
        ScheduleSpawn(targetAwaitingPickup);
        targetAwaitingPickup = PlayerRef.None;
        rangeGrabStep = 1;
        movingTarget = false;
        targetDistance = 8;
        hintUntil = 0f;
        displayedCaps = -1;
    }

    private void CountRangeCap()
    {
        rangeCaps++;
        hintUntil = 0f;
        if (freeRange || rangeGrabStep > 0) return;
        if (rangeCaps == 2) targetDistance = 13;
        if (rangeCaps == 3) movingTarget = true;
    }

    private void FinishRangeTutorial()
    {
        freeRange = true;
        rangeGrabStep = 0;
        hintUntil = 0f;
        displayedCaps = -1;
        Launcher.myProfile.completedRangeDrill = true;
        Launcher.myProfile.completedGrabDrill = true;
        Data.SaveProfile(Launcher.myProfile);
        playDrillComplete = true;
        offerMatch = true;
        offerAfter = Time.unscaledTime + 4f;
    }

    private string TutorialPrompt()
    {
        bool touch = TouchControls.UsingTouch;
        bool pad = !touch && ControlsHint.UsingGamepad();
        string grab = touch ? "tap GRAB" : pad ? "press D-pad right" : $"press {ControlsHint.Key(GameInput.Snatch)}";
        if (rangeGrabStep == 1)
            return $"SHOVE   ·   6 / {TutorialSteps}\n<size=19>Fly up to the drone and {grab} to shove it from the front.\nA shove does a little damage and knocks enemies back.</size>";
        if (rangeGrabStep == 2)
            return $"SNATCH   ·   7 / {TutorialSteps}\n<size=19>Now it has turned away. Get behind it and {grab} to snatch its cap.\nA snatch from behind is an instant kill, and scores at once in Cap Grab.</size>";
        switch (rangeCaps)
        {
            case 0:
                string move = touch ? "Use the left pad to move and drag on the right to look." : pad
                    ? "Move with the left stick and look with the right." : $"Move with {ControlsHint.MoveKeys()} and look with the mouse.";
                string fire = touch ? "tap FIRE" : pad ? "press RT" : $"press {ControlsHint.Key(GameInput.Fire)}";
                return $"FIRST CAP   ·   1 / {TutorialSteps}\n<size=19>{move}\nLine up the crosshair with the blue cap and {fire}.</size>";
            case 1:
                string aim = touch ? "Tap AIM" : pad ? "Hold LT" : $"Hold {ControlsHint.Key(GameInput.Aim)}";
                return $"AIM ON THE MOVE   ·   2 / {TutorialSteps}\n<size=19>{aim} and step sideways. Keep the cap in your sights.\nLand another capshot while you practice tracking.</size>";
            case 2:
                string reload = touch ? "RELOAD" : pad ? "X" : ControlsHint.Key(GameInput.Reload);
                string swap = touch ? "SWAP" : pad ? "a bumper" : "the mouse wheel";
                return $"GUN FORMS   ·   3 / {TutorialSteps}\n<size=19>Use {reload} to swap your energy cell, or try another gun with {swap}.\nTake a capshot at the 13 m mark.</size>";
            case 3:
                return $"MOVING TARGET   ·   4 / {TutorialSteps}\n<size=19>Follow the drone as it strafes. Fire when your crosshair meets its cap.\nThis cap will drop for you to collect.</size>";
            default:
                return $"CAP GRAB   ·   5 / {TutorialSteps}\n<size=19>Walk into the glowing ring under the fallen cap to score.\nIn a match, reclaim your own cap to deny the enemy that point.</size>";
        }
    }

    private void UpdateRangeHud()
    {
        if (playDrillComplete)
        {
            playDrillComplete = false;
            MenuAudio.DrillCompleted();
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
        if (displayedCaps != rangeCaps || displayedDistance != targetDistance || displayedMotion != movingTarget)
        {
            displayedCaps = rangeCaps;
            displayedDistance = targetDistance;
            displayedMotion = movingTarget;
            string score = rangeCaps == 1 ? "1 CAPSHOT" : $"{rangeCaps} CAPSHOTS";
            backstopSign.text = score;
            if (!freeRange)
            {
                if (rangeGrabStep == 1) backstopSign.text = "SHOVE IT";
                else if (rangeGrabStep == 2) backstopSign.text = "SNATCH ITS CAP";
                else if (rangeCaps == TutorialShots) backstopSign.text = "COLLECT THE CAP";
                rangeTitle.text = TutorialPrompt();
            }
            else if (offerMatch)
                rangeTitle.text = "DRILL COMPLETE\n<size=19>Collected and snatched caps both score. In bot practice, first to 10 caps wins.</size>";
            else
            {
                string motion = movingTarget ? "MOVING" : "STATIONARY";
                rangeTitle.text = $"FREE PRACTICE   ·   {targetDistance} m   ·   {motion}\n<size=19>Try another gun, or pause to change the target or start a match.</size>";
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
        if (offerMatch && Time.unscaledTime >= offerAfter)
        {
            offerMatch = false;
            displayedCaps = -1;
            Pause pause = FindAnyObjectByType<Pause>();
            if (pause != null && !Pause.paused) pause.TogglePause();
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
            LoadingScreen.Show("LOADING MAP", RangeMapName, "FIRST CAP TUTORIAL");
        }
        else
        {
            var practiceMap = Launcher.Maps[(int)settings["map"]];
            sceneIndex = practiceMap.scene;
            settings["mapname"] = practiceMap.name;
            settings.Remove("replaydrill");
            settings["bots"] = settings["practicebots"];
            settings.Remove("practicebots");
            settings["mode"] = (int)MatchMode.CapGrab;
            LoadingScreen.Show("PRACTICE VS BOTS", "COLLECT 10 CAPS TO WIN", "EASY");
        }
        NetworkSession.UpdateMatchProperties(Runner, settings);
        StartCoroutine(LoadMapAfter(sceneIndex, 0.6f));
    }
}

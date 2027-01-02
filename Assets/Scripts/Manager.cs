using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Fusion;

// The match: player list, game state and timer, and the end of the match.
// A network object in each map scene. The host owns it: it keeps everyone's stats, runs the
// match timer and spawns players; Fusion syncs that state to everyone else.
// Other parts of this class are in the Manager.*.cs files (teams, scoreboard, score strip, spawning,
// grenades, chat, XP, lobby and the rest; see docs/gameplay/match-and-modes.md).
[DefaultExecutionOrder(100)]
public partial class Manager : NetworkBehaviour, IPlayerJoined, IPlayerLeft
{
    public static Manager Instance { get; private set; }

    public const int MaxPlayers = 16;

    public int mainmenu = 0;
    // How the match is won, from the room's settings (these are the defaults for a map opened
    // without them). 0 means no limit: a match is won either on kills, with the clock counting up,
    // or on time, by whoever has the most kills when it runs out.
    public int killcount = 20;
    public int matchlength = 180;

    public bool HasKillLimit => killcount > 0;
    public bool HasTimeLimit => matchlength > 0;

    [Header("Match start")]
    public int minPlayersToStart = 2;
    public int startCountdown = 5;
    // Shorter on a private room's next map (NextMapName is set on every machine that came along)
    private int StartSeconds => fromDedicatedLobby && !string.IsNullOrEmpty(NextMapName)
        ? Mathf.Min(startCountdown, MatchPacingRules.NextMapStartSeconds) : startCountdown;
    // The deployment after the countdown (Manager.Deployment.cs): the squad's arrival, then the 3-2-1
    // card for its last seconds, with everyone held in place until FIGHT
    internal const int DeploymentSeconds = DeploymentRules.Seconds;
    internal const int CountdownCardSeconds = DeploymentRules.CountdownSeconds;
    internal bool Deploying => Object != null && Object.IsValid && State == GameState.Deploying;
    // The start countdown: warmup bodies get no spawn protection, so the only protection countdown is the
    // one after FIGHT (the host respawns everyone when it ends)
    internal bool CountingDown => Object != null && Object.IsValid && State == GameState.Starting;

    public GameObject mapcam;

    // A player who falls below this height (off the map, or through a gap) dies
    public float killHeight = -25f;

    public string playerPrefabString;
    public string playerPrefab;
    public Transform[] spawnPoints;

    // Everyone's stats, rebuilt from the networked Stats whenever they change
    public List<PlayerInfo> playerInfo = new List<PlayerInfo>();
    public int myind = -1;

    private Text myKills;
    private Text myDeaths;
    private Text timer;
    // The clock and score strip, moved out of the HUD so they stay up while the local player is dead
    private GameObject clock;
    private Camera mapCamera;

    public Transform leaderboard;
    private Transform endgame;

    public GameObject Hud;

    private Text uiUsername;
    private bool matchEnded = false;
    private bool ready;

    // This client's view of the match state, updated from the networked State
    private GameState state = GameState.Waiting;
    private int currentMatchTime;

    private ChangeDetector changes;

    public bool MatchOver => matchEnded;

    // The local player's accuracy, cap shots and favourite gun, for the results screen
    public static readonly MatchSummary Summary = new MatchSummary();
    // Whether shots and kills count towards it now: only while the match is being played
    internal bool ShowingAwards => activeAwardsStage != null;
    internal bool ShowingReplay => replayView != null || objectiveReplayActive || showingFinishView;
    public bool CountsForSummary => state == GameState.Playing && !matchEnded;

    #region Networked state

    [Networked, Capacity(MaxPlayers)] private NetworkDictionary<PlayerRef, PlayerStats> Stats => default;
    [Networked] private GameState State { get; set; }
    internal bool InPlay => State == GameState.Playing;
    [Networked] private int MatchTime { get; set; }
    // Ticks once a second on the host to run the match timer
    [Networked] private TickTimer Heartbeat { get; set; }

    #endregion

    private void Awake()
    {
        Instance = this;
        TestSiteRoutes.Install(gameObject.scene);
        OrbitalPlatform.InstallRoutes(gameObject.scene);
    }

    private static readonly Unity.Profiling.ProfilerMarker ShutdownMarker =
        new Unity.Profiling.ProfilerMarker("Capshots.Match.ManagerCleanup");

    private void OnDestroy()
    {
        using var sample = ShutdownMarker.Auto();
        GamePrewarmer.CancelMapWarmup(this);
        ReleaseMinimapTerrain();
        GameInput.LookCaptured = false;
        if (Instance == this) Instance = null;
        StopReplay();
        SavePlayTime();
        if (activeAwardsStage != null) Destroy(activeAwardsStage.gameObject);
        DestroyEndVolume();
        DestroyIntroVolume();
        BotNavigation.Clear();
        DestroyDominationPoints();
        ReleaseRangeDetails();
    }

    private void Start()
    {
        // A map scene opened without going through the menu has no session to be part of
        if (NetworkSession.Runner == null) SceneManager.LoadScene(mainmenu);
    }

    public override void Spawned()
    {
        // After a host migration the match carries on: keep the XP and accuracy so far
        MigrationCarry migrated = TakeCarry();
        if (migrated == null)
        {
            Summary.Reset();
            RememberStartingXp();
        }
        else RestoreXp(migrated);
        ReadMatchSettings();
        InitializeCoop();

        if (NetworkSession.IsPractice(Runner) && gameObject.scene.path == RangeScenePath) BuildRange();
        InitializeUI();
        InstallOrbitLayout();
        BuildDominationPoints();
        ResetIdleKick();
        MenuAudio.Create(playMusic: false);
        // The match's sound effects, made one a frame now rather than on first use mid-fight
        GamePrewarmer.Begin();
        // Scene-local effect objects cannot be kept across map changes.
        StartCoroutine(GamePrewarmer.PrepareMapEffects(IsCoop));
        if (GameSettings.ShowMinimap && !InRange) StartCoroutine(PrewarmMinimap());
        if (InRange) MatchMusic.PlayRange();
        // The map view directs itself around the map (see MapCamera)
        if (mapcam != null && !InRange)
        {
            MapCamera director = mapcam.GetComponent<MapCamera>();
            if (director == null) director = mapcam.AddComponent<MapCamera>();
            director.Init(spawnPoints);
        }
        changes = GetChangeDetector(ChangeDetector.Source.SimulationState);

        if (HasStateAuthority)
        {
            // Open again after the last map's results (a map voted for on the results screen)
            NetworkSession.SetOpen(Runner, true);
            // After a host migration the new host may be on another platform (QuickPlayRules)
            if (migrated != null) MarkHostPlatform();
            State = GameState.Waiting;
            MatchTime = matchlength;
            HostPlayer = Runner.LocalPlayer;
            HostKeyHash = KeyHash(PlayerKey);
            Heartbeat = TickTimer.CreateFromSeconds(Runner, 1f);
            if (migrated != null) ResumeMatch(migrated);
            foreach (PlayerRef player in Runner.ActivePlayers) AddPlayer(player);
            UpdateBots();
            if (migrated != null) RestoreGlass(migrated);
        }

        // Tell the host our name and level for the scoreboard, and the hat everyone sees us in. After
        // a host migration, also who we were before, so the new host can give us our score back.
        RPC_Register(Launcher.myProfile.username, Launcher.myProfile.level, GameSettings.Hat, GameSettings.Face, GameSettings.GunFinish, GameSettings.DroneSkin, GameSettings.HandStyle, migrated != null ? migrated.localActor : -1, PlayerKey);
        SendCard();
        NetworkSession.RememberRoom(Runner);
        GameSettings.HatChanged += SendHat;
        Friends.Changed += SendCard;
        GameSettings.FaceChanged += SendFace;
        GameSettings.GunFinishChanged += SendGunFinish;
        GameSettings.DroneSkinChanged += SendDroneSkin;
        GameSettings.HandStyleChanged += SendHandStyle;
        GameSettings.ColoursChanged += OnColoursChanged;

        state = State;
        currentMatchTime = MatchTime;
        if (state == GameState.Playing) StartPlayTime();
        OnStatsChanged();
        RefreshTimerUI();
        // Glass already broken when joining a match in progress
        SyncGlass(false);
        ready = true;

        // The map is in: lift the loading screen and introduce the map
        if (InRange) LoadingScreen.Hide(0.3f);
        else if (state == GameState.Deploying)
        {
            LoadingScreen.Hide();
            NoteDeploymentBegan();
            StartCoroutine(RevealDeployment());
        }
        else PlayIntro();
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        GamePrewarmer.CancelMapWarmup(this);
        StopReplay();
        EndWinnerShot();
        GameSettings.HatChanged -= SendHat;
        Friends.Changed -= SendCard;
        GameSettings.FaceChanged -= SendFace;
        GameSettings.GunFinishChanged -= SendGunFinish;
        GameSettings.DroneSkinChanged -= SendDroneSkin;
        GameSettings.HandStyleChanged -= SendHandStyle;
        GameSettings.ColoursChanged -= OnColoursChanged;
        ready = false;
        if (lobbyPanel != null) Destroy(lobbyPanel.gameObject);
        if (liveBoard != null) Destroy(liveBoard.gameObject);
    }

    private void ReadMatchSettings()
    {
        var properties = NetworkSession.MatchProperties(Runner);
        if (properties == null) return;

        SessionProperty value;
        // A room sends only the limit it's won on: the other one is off. (With neither, the
        // Inspector defaults stand.)
        bool hasKills = properties.TryGetValue("killcount", out SessionProperty kills);
        bool hasLength = properties.TryGetValue("matchlength", out SessionProperty length);
        if (hasKills || hasLength)
        {
            killcount = hasKills ? (int)kills : 0;
            matchlength = hasLength ? (int)length : 0;
        }
        if (properties.TryGetValue("mode", out value)) mode = (MatchMode)(int)value;
        if (properties.TryGetValue("bots", out value)) botSetting = (int)value;
        if (properties.TryGetValue("lobby", out value))
        {
            int flags = (int)value;
            // A standalone lobby already collected readiness; never ask again in the map.
            IsLobby = LobbyRules.NeedsReadyUp(flags) && !LobbyRules.IsDedicated(flags) && !NetworkSession.IsPractice(Runner) && string.IsNullOrEmpty(NextMapName);
            fromDedicatedLobby = LobbyRules.IsDedicated(flags) && !NetworkSession.IsPractice(Runner);
            if (HasStateAuthority && fromDedicatedLobby)
                Debug.Log($"Lobby match initialized: mode={mode} ({(int)mode}), scene={gameObject.scene.name}, flags={flags}, bots={botSetting}");
        }
        if (properties.TryGetValue("botskill", out value)) BotSkill = Mathf.Clamp((int)value, BotLogic.Easy, BotLogic.Hard);
        OutbreakDifficulty = properties.TryGetValue("coopdifficulty", out value)
            ? (CoopDifficulty)Mathf.Clamp((int)value, (int)CoopDifficulty.Normal, (int)CoopDifficulty.Nightmare)
            : CoopDifficulty.Normal;
        OutbreakEndless = properties.TryGetValue("coopendless", out value) && (int)value != 0
            && WaveRules.HasEndless(NetworkSession.MapName(properties));
        OutbreakFinalWave = WaveRules.FinalWaveFor(NetworkSession.MapName(properties));
        // An AUTO target: a stand-in until the host settles it from the player count (SettleTarget)
        autoTarget = killcount == CapObjectiveRules.AutoTarget && CapObjectiveRules.AllowsAutoTarget((int)mode);
        if (killcount == CapObjectiveRules.AutoTarget) killcount = autoTarget ? CapObjectiveRules.DefaultAutoTarget((int)mode) : 0;
        // A match needs some way to end
        if (!HasKillLimit && !HasTimeLimit) killcount = 20;
        // Gun Game always ends at the top of the ladder (and maybe on time as well)
        if (mode == MatchMode.GunGame) killcount = GunGameRules.KillsToWin;
        // Domination is won on team score, not kills: the room's number only says it isn't timed
        if (mode == MatchMode.Domination && HasKillLimit) killcount = DominationRules.ScoreToWin;
        if (IsGoldenCap && HasKillLimit) killcount = CapObjectiveRules.GoldenScoreToWin;
        if (IsCapHeist && HasKillLimit) killcount = CapObjectiveRules.HeistScoreToWin;
        if (IsCoop)
        {
            killcount = 0;
            matchlength = 0;
            // Bot squadmates: at most the places a squad has left, and as sharp as the run is hard
            botSetting = Mathf.Clamp(botSetting, 0, WaveRules.MaxSurvivors - 1);
            BotSkill = OutbreakDifficulty == CoopDifficulty.Hard || OutbreakDifficulty == CoopDifficulty.Nightmare
                ? BotLogic.Hard : BotLogic.Normal;
            minPlayersToStart = 1;
        }
    }

    private void Update()
    {
        if (!ready) return;
        FollowTarget();
        UpdateHostSilence();
        UpdateDeathReplay();
        UpdateWinnerShot();

        // The map camera shows while the local player is dead or the match is over, once the death
        // camera has finished lingering on the body
        bool alive = Player.Local != null;
        // Outbreak's last stand: your body stays down while the infected crowd round it
        if (localDeadBody != null && CoopOverrun) localDeadBody.Hold();
        // Capture during warmup, never in Render after Fusion may already have spawned the replacement.
        if (state == GameState.Starting && State == GameState.Starting)
            warmupBodyId = alive && Player.Local.Object != null && Player.Local.Object.IsValid ? (int)Player.Local.Object.Id.Raw : 0;
        UpdateArrivalShot();
        bool arrival = arrivalShot && alive;
        bool intro = (IntroCinematic || arrival) && alive;
        bool showMap = activeAwardsStage != null || objectiveReplayActive || (!alive && !DeathCam.Active) || intro;
        if (mapcam.activeSelf != showMap && (!matchEnded || showingFinishView)) mapcam.SetActive(showMap);
        // A kill replay or the awards stage draws the whole screen with its own camera: don't also draw
        // the map underneath (the camera only; its audio listener keeps running)
        if (mapCamera == null) mapCamera = mapcam.GetComponentInChildren<Camera>(true);
        bool covered = FramingWinner || replayView != null || activeAwardsStage != null;
        if (mapCamera != null && mapCamera.enabled == covered) mapCamera.enabled = !covered;
        // The final replays play while the local drone is still alive: its own camera (and the gun
        // overlay stacked on it) would otherwise draw the world again underneath the replay
        Camera localCamera = alive ? Player.Local.normalCam : null;
        bool viewCovered = FramingWinner || replayView != null || intro;
        // The arrival shot watches the local drone from outside: not a covered first-person view
        if (alive) Player.Local.ViewCovered = viewCovered && !arrival;
        if (localCamera != null && localCamera.enabled == viewCovered) localCamera.enabled = !viewCovered;
        // The HUD goes away for the end of match banner and results
        bool showHud = alive && !objectiveReplayActive && replayView == null && activeAwardsStage == null && !matchEnded;
        if (Hud.activeSelf != showHud) Hud.SetActive(showHud);
        // The clock and score strip stay up while dead, but give way to the kill cam and the results
        bool showClock = !MatchCountdown && activeAwardsStage == null && !objectiveReplayActive && (!matchEnded || showingFinalPlay) && replayView == null && !InRange;
        if (clock != null && clock.activeSelf != showClock) clock.SetActive(showClock);
        UpdateIntroHud();
        ChatUI.HideBotLines = matchEnded && (showingFinishView || activeAwardsStage != null || CinematicsPlaying);
        if (InRange) UpdateRangeHud();
        UpdateCapObjectiveView();
        UpdateDomination();
        UpdateMinimap();
        UpdateLobby();
        UpdateMatchMusic();
        UpdateScoreStripMotion();
        UpdateCoopHud();
        UpdateTeamPings();
        UpdateMatchEmotes();
        UpdateModeTips();
        UpdateHeldPopups();
        UpdateSkipVote();

        if (state == GameState.Ending) return;

        bool showBoard = GameInput.Held(GameInput.Scoreboard);
        if (leaderboard.gameObject.activeSelf != showBoard)
        {
            leaderboard.gameObject.SetActive(showBoard);
            if (showBoard) RefreshLiveBoard(true);
        }
        if (showBoard) ResizeLiveBoard();
    }

    private void LateUpdate()
    {
        if (!ready) return;
        UpdateCapArrows();
        // Look applies the final camera pose in LateUpdate, before this script.
        UpdateCoopMarkers();
        UpdateTeamPingMarkers();
        if (IsObjectiveCapMode && Object != null && Object.IsValid && CapObjectivesReady)
            UpdateCapObjectiveMarkers();
    }

    public override void Render()
    {
        bool statsChanged = false, stateChanged = false, timeChanged = false, glassChanged = false;
        foreach (string change in changes.DetectChanges(this))
        {
            switch (change)
            {
                case nameof(Stats): statsChanged = true; break;
                case nameof(State): stateChanged = true; break;
                case nameof(MatchTime): timeChanged = true; break;
                case nameof(GlassPanes): glassChanged = true; break;
                case nameof(VoteCounts):
                case nameof(VotingDecided): RefreshVotes(); break;
                case nameof(TeamScores):
                case nameof(HeistScores): RefreshScoreStrip(); break;
            }
        }

        if (glassChanged) SyncGlass(true);

        if (timeChanged)
        {
            currentMatchTime = MatchTime;
            RefreshTimerUI();
        }

        if (statsChanged) OnStatsChanged();

        if (stateChanged && State != state)
        {
            GameState previousState = state;
            state = State;
            OnStateChanged(previousState);
            StateCheck();
        }
    }

    // The map scene's canvas, found once (and again after a map change, when the old one is gone)
    private static Transform matchCanvas;
    private static Transform MatchCanvas
    {
        get
        {
            if (matchCanvas == null)
            {
                GameObject found = GameObject.Find(HudPaths.Canvas);
                matchCanvas = found != null ? found.transform : null;
            }
            return matchCanvas;
        }
    }

    public void InitializeUI()
    {
        // Restyle first: the XP popup, chat, kill feed and touch controls copy the HUD's font and style
        Transform canvas = MatchCanvas;
        UITheme.StyleHud(Hud != null ? Hud.transform : canvas.Find(HudPaths.Hud));
        UITheme.StyleEndGame(canvas.Find(HudPaths.EndGame));

        myKills = GameObject.Find(HudPaths.Kills).GetComponent<Text>();
        myDeaths = GameObject.Find(HudPaths.Deaths).GetComponent<Text>();
        timer = GameObject.Find(HudPaths.TimerText).GetComponent<Text>();
        // Out of the HUD (which hides while you're dead) so the scoreboard can be held up while waiting
        // to respawn too. Right above the HUD, as before: under the chat, pause menu and results.
        Transform hud = GameObject.Find(HudPaths.Hud).transform;
        leaderboard = hud.Find("Leaderboard");
        if (leaderboard != null)
        {
            leaderboard.SetParent(hud.parent, false);
            leaderboard.SetSiblingIndex(hud.GetSiblingIndex() + 1);
        }
        else leaderboard = hud.parent.Find("Leaderboard");
        // The clock (and the score strip built round it) out of the HUD too, so the time and score stay
        // up while waiting to respawn. Right above the HUD, under the scoreboard.
        clock = timer.transform.parent != null && timer.transform.parent.name == "Timer" ? timer.transform.parent.gameObject : null;
        if (clock != null && clock.transform.parent == hud)
        {
            clock.transform.SetParent(hud.parent, false);
            clock.transform.SetSiblingIndex(hud.GetSiblingIndex() + 1);
        }
        CreateLiveBoard();
        endgame = canvas.Find(HudPaths.EndGame);
        uiUsername = GameObject.Find(HudPaths.UsernameText).GetComponent<Text>();
        CreateXpPopup();
        FeedbackUI.Create(canvas, myKills.font);
        CreateScoreStrip();
        ChatUI.Create(canvas, myKills.font, this);
        TouchControls.Create(myKills.font);
        CreateLobbyPanel(canvas);

        RefreshMyStats();
    }

    private void RefreshTimerUI()
    {
        // The lobby's countdown line
        RefreshLobbyPanel();
        // One 3-2-1, at the end of the deployment: the seconds before it belong to the map intro
        // (IntroBanner) and the squad's arrival
        FeedbackUI.Countdown("GET READY", CountdownCardDue ? currentMatchTime : 0);
        if (timer == null) return;

        if (state == GameState.Waiting)
        {
            timer.text = ClockLabel;
            timer.color = UITheme.MutedText;
            return;
        }

        int time = Mathf.Max(0, currentMatchTime);
        timer.text = ClockLabel;
        TimerCues(time);

        // The countdown to the start in the accent colour; the last 30 seconds of a timed match in
        // amber and the last 10 in red, each second giving the clock a little pulse
        Color color = UITheme.TextColor;
        bool pulse = false;
        if (state == GameState.Starting || state == GameState.Deploying) color = UITheme.AccentText;
        else if (state == GameState.Playing && HasTimeLimit && time <= 30)
        {
            color = time <= 10 ? UITheme.TimerCritical : UITheme.TimerWarning;
            pulse = time <= 10 && time > 0;
        }
        timer.color = color;
        if (pulse && HudFeedback.DecorativeMotion)
        {
            if (timerPulse != null) StopCoroutine(timerPulse);
            timerPulse = StartCoroutine(PulseTimer());
        }
    }

    private Coroutine timerPulse;

    private System.Collections.IEnumerator PulseTimer()
    {
        Transform t = timer.transform;
        const float time = 0.35f;
        for (float e = 0f; e < time && t != null; e += Time.unscaledDeltaTime)
        {
            float k = 1f - e / time;
            t.localScale = Vector3.one * (1f + 0.18f * k * k);
            yield return null;
        }
        if (t != null) t.localScale = Vector3.one;
        timerPulse = null;
    }

    private void RefreshMyStats()
    {
        if (myKills == null) return;

        if (myind >= 0 && playerInfo.Count > myind)
        {
            myKills.text = $"{playerInfo[myind].kills} {PlayerScoreWord}";
            myDeaths.text = $"{playerInfo[myind].deaths} DEATHS";
        }
        else
        {
            myKills.text = $"0 {PlayerScoreWord}";
            myDeaths.text = "0 DEATHS";
        }

        RefreshScoreStrip();
        RefreshLobbyPanel();
        if (leaderboard.gameObject.activeSelf) RefreshLiveBoard();
    }

    private void StateCheck()
    {
        if (state == GameState.Ending)
        {
            EndGame();
        }
    }

    // Keep telemetry snapshots migration-safe, without rebuilding HUD, profile objects or
    // team-color caches every time the host flushes its per-trigger award counters.
    private bool RefreshTelemetryOnly()
    {
        if (IsCoop || Stats.Count != playerInfo.Count) return false;
        foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
        {
            int index = FindPlayerIndex(entry.Key.PlayerId);
            if (index < 0) return false;
            PlayerInfo p = playerInfo[index];
            PlayerStats s = entry.Value;
            if (p.profile.username != s.Username.ToString() || p.profile.level != s.Level ||
                p.kills != s.Kills || p.deaths != s.Deaths || p.team != s.Team || p.ping != s.Ping ||
                p.hat != s.Hat || p.face != s.Face || p.gunFinish != s.GunFinish || p.droneSkin != s.DroneSkin || p.handStyle != s.HandStyle || p.ready != (bool)s.Ready ||
                p.capshots != s.Capshots || p.assists != s.Assists || p.snatches != s.Snatches ||
                p.denies != s.Denies || p.captures != s.Captures || p.zoneSeconds != s.ZoneSeconds ||
                p.scrap != s.Scrap || p.upgrades != s.Upgrades || p.upgradeWave != s.UpgradeWave ||
                p.freePicks != s.FreePicks || p.rerolls != s.Rerolls || p.revives != s.Revives || p.downs != s.Downs ||
                p.scrapEarned != s.ScrapEarned || p.mods != s.Mods || p.damageDealt != s.DamageDealt ||
                p.scrapSpent != s.ScrapSpent || p.doorScrap != s.DoorScrap) return false;
        }
        foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
            playerInfo[FindPlayerIndex(entry.Key.PlayerId)].awardTelemetry = entry.Value.AwardTelemetry;
        return true;
    }

    // Rebuilds the local scoreboard list from the host's visible stats
    private void OnStatsChanged()
    {
        if (RefreshTelemetryOnly()) return;
        List<PlayerInfo> list = new List<PlayerInfo>();
        foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
        {
            PlayerStats s = entry.Value;
            PlayerInfo p = new PlayerInfo(new ProfileData(s.Username.ToString(), s.Level, 0, 150f, 150f), entry.Key.PlayerId, s.Kills, s.Deaths);
            p.team = s.Team;
            p.ping = s.Ping;
            p.hat = s.Hat;
            p.face = s.Face;
            p.gunFinish = s.GunFinish;
            p.droneSkin = s.DroneSkin;
            p.handStyle = s.HandStyle;
            p.ready = s.Ready;
            p.capshots = s.Capshots;
            p.assists = s.Assists;
            p.snatches = s.Snatches;
            p.denies = s.Denies;
            p.captures = s.Captures;
            p.zoneSeconds = s.ZoneSeconds;
            p.scrap = s.Scrap;
            p.upgrades = s.Upgrades;
            p.upgradeWave = s.UpgradeWave;
            p.freePicks = s.FreePicks;
            p.rerolls = s.Rerolls;
            p.revives = s.Revives;
            p.downs = s.Downs;
            p.scrapEarned = s.ScrapEarned;
            p.mods = s.Mods;
            p.damageDealt = s.DamageDealt; p.scrapSpent = s.ScrapSpent; p.doorScrap = s.DoorScrap;
            p.awardTelemetry = s.AwardTelemetry;
            list.Add(p);
        }
        list.Sort((a, b) => a.actor.CompareTo(b.actor));
        playerInfo = list;

        RecalculateMyIndex();
        TeamsVersion++;
        RefreshMyStats();
        AnnounceGunGameStep();
        AnnounceTeam();
        RosterCues();
    }

    public string GetPlayerName(int actor)
    {
        int index = FindPlayerIndex(actor);
        if (index >= 0 && !string.IsNullOrEmpty(playerInfo[index].profile.username)) return playerInfo[index].profile.username;
        return "Unknown";
    }

    public int GetPlayerLevel(int actor)
    {
        int index = FindPlayerIndex(actor);
        return index >= 0 ? playerInfo[index].profile.level : 1;
    }

    // The hat a player wears (see Hats); the cap for anyone not on the list
    public int GetPlayerHat(int actor)
    {
        if (InRange && IsBotActor(actor)) return RangeHat;
        int index = FindPlayerIndex(actor);
        return index >= 0 && Hats.IsValid(playerInfo[index].hat) ? playerInfo[index].hat : Hats.Cap;
    }

    private int FindPlayerIndex(int actor)
    {
        for (int i = 0; i < playerInfo.Count; i++)
        {
            if (playerInfo[i].actor == actor) return i;
        }
        return -1;
    }

    private void RecalculateMyIndex()
    {
        myind = Runner != null ? FindPlayerIndex(Runner.LocalPlayer.PlayerId) : -1;
    }

    private int LocalActor => Runner != null ? Runner.LocalPlayer.PlayerId : -1;

    #region Host: players joining and leaving

    public void PlayerJoined(PlayerRef player)
    {
        if (!HasStateAuthority) return;
        // A bot makes way for them first, so the player list never holds more than it has room for
        UpdateBots(1);
        AddPlayer(player);
        UpdateBots();
    }

    public void PlayerLeft(PlayerRef player)
    {
        if (!HasStateAuthority) return;

        // Kept for a while in case they come back (a dropped connection; Manager.Rejoin.cs)
        RememberDeparted(player);
        capRuns.Remove(player.PlayerId);
        foreach (int id in new List<int>(capShooters.Keys))
            if (capShooters[id] == player) capShooters.Remove(id);
        if (State != GameState.Ending) Stats.Remove(player);
        if (VoteIsOpen && votes.Remove(player)) RecountVotes();
        pendingSpawns.Remove(player);
        chatAllowance.Remove(player);
        RemovePvPDamage(player);
        rivalry.Remove(player);
        lastKillers.Remove(player);
        foreach (var victim in new List<PlayerRef>(lastKillers.Keys))
        {
            if (lastKillers[victim] != player) continue;
            lastKillers.Remove(victim);
            rivalry.Remove(victim);
        }
        pendingCoopPlayerRestore.Remove(player);
        pendingCoopReady.Remove(player);
        pendingScrapDonations.Remove(player);
        pendingCoopUpgradePicks.Remove(player);
        pendingDoorRequests.Remove(player);
        pendingPowerRequests.Remove(player);
        pendingAmmoRequests.Remove(player);
        pendingBarricades.Remove(player);
        pendingQuestRequests.Remove(player);
        pendingStationRequests.Remove(player);
        pendingTrapRequests.Remove(player);
        facilityRequests.Remove(player);
        secretRequests.Remove(player);
        NetworkObject body;
        if (Runner.TryGetPlayerObject(player, out body) && body != null) Runner.Despawn(body);
        // A bot takes their place in an active match.
        UpdateBots();
    }

    private void AddPlayer(PlayerRef player)
    {
        if (Stats.ContainsKey(player)) return;

        PlayerStats stats = new PlayerStats
        {
            Username = "PLAYER " + player.PlayerId,
            Level = 1,
            Team = IsTeamMode && NetworkSession.TakeLobbyTeam(Runner, player, out byte lobbyTeam) ? lobbyTeam : ChooseTeamForNewPlayer(),
            Ping = -1,
        };
        Stats.Set(player, stats);
        ScheduleSpawn(player);
    }

    // The face on a player's drone (see Faces); the classic face for anyone not on the list
    public int GetPlayerFace(int actor)
    {
        int index = FindPlayerIndex(actor);
        return index >= 0 && Faces.IsValid(playerInfo[index].face) ? playerInfo[index].face : Faces.Classic;
    }

    // A new face picked in the pause menu's Customize panel: everyone sees it at once
    internal int GetGunFinish(int actor)
    {
        int index = FindPlayerIndex(actor);
        return index >= 0 ? GunFinishes.Valid(playerInfo[index].gunFinish) : 0;
    }

    private void SendGunFinish()
    {
        if (Object != null && Object.IsValid) RPC_SetGunFinish(GameSettings.GunFinish);
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_SetGunFinish(int id, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!Stats.TryGet(player, out PlayerStats stats) || GunFinishes.Wearable(id, stats.Level) != id) return;
        stats.GunFinish = (byte)id;
        Stats.Set(player, stats);
    }

    // The drone skin a player wears (see DroneSkins); Ceramic for anyone not on the list
    internal int GetDroneSkin(int actor)
    {
        int index = FindPlayerIndex(actor);
        return index >= 0 ? DroneSkins.Valid(playerInfo[index].droneSkin) : 0;
    }

    private void SendDroneSkin()
    {
        if (Object != null && Object.IsValid) RPC_SetDroneSkin(GameSettings.DroneSkin);
    }

    // A new skin picked in the pause menu's Customize panel: everyone sees it at once
    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_SetDroneSkin(int id, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!Stats.TryGet(player, out PlayerStats stats) || DroneSkins.Wearable(id, stats.Level) != id) return;
        stats.DroneSkin = (byte)id;
        Stats.Set(player, stats);
    }

    // The hands a player wears (see HandStyles); Matching for anyone not on the list
    internal int GetHandStyle(int actor)
    {
        int index = FindPlayerIndex(actor);
        return index >= 0 ? HandStyles.Valid(playerInfo[index].handStyle) : 0;
    }

    private void SendHandStyle()
    {
        if (Object != null && Object.IsValid) RPC_SetHandStyle(GameSettings.HandStyle);
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_SetHandStyle(int id, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!Stats.TryGet(player, out PlayerStats stats) || HandStyles.Wearable(id, stats.Level) != id) return;
        stats.HandStyle = (byte)id;
        Stats.Set(player, stats);
    }

    private void SendFace()
    {
        if (Object != null && Object.IsValid) RPC_SetFace(GameSettings.Face);
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_SetFace(int face, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        PlayerStats stats;
        if (!Faces.IsValid(face) || !Stats.TryGet(player, out stats)) return;
        stats.Face = (byte)face;
        Stats.Set(player, stats);
    }

    // Each player tells the host its name, level, hat and face once it has joined
    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_Register(string username, int level, int hat, int face, int gunFinish, int droneSkin, int handStyle, int oldActor, int playerKey, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        // Removed from this room by the host (Manager.Moderation.cs): sent away again
        if (RejectRemoved(player, playerKey)) return;
        if (!Stats.ContainsKey(player)) AddPlayer(player);

        PlayerStats stats = Stats[player];
        // Cleaned here, on the host, so no client can put rich text tags into everyone's kill feed,
        // scoreboard or name tags (TextRules)
        username = TextRules.CleanName(username);
        stats.Username = username.Length == 0 ? "PLAYER " + player.PlayerId : username;
        stats.Level = Mathf.Max(1, level);
        // Exclusive hats and faces are earned in the sender's own profile (like RPC_SetHat, taken on trust)
        stats.Hat = (byte)Hats.Wearable(hat, level, Hats.IsExclusive(hat));
        stats.Face = (byte)Faces.Wearable(face, level, Faces.IsExclusive(face));
        stats.GunFinish = (byte)GunFinishes.Wearable(gunFinish, stats.Level);
        stats.DroneSkin = (byte)DroneSkins.Wearable(droneSkin, stats.Level);
        stats.HandStyle = (byte)HandStyles.Wearable(handStyle, stats.Level);
        RestoreReturningPlayer(ref stats, oldActor, player);
        if (oldActor < 0) RestoreDeparted(player, ref stats, playerKey);
        else if (playerKey != 0) playerKeys[player] = playerKey;
        Stats.Set(player, stats);
        if (IsCoop && resumed && returningSurvivors != null && returningSurvivors.Remove(oldActor))
            pendingSpawns[player] = TickTimer.CreateFromSeconds(Runner, 0.1f);
    }

    // A new hat picked in the pause menu's Customize panel: everyone sees it at once
    private void SendHat()
    {
        if (Object != null && Object.IsValid) RPC_SetHat(GameSettings.Hat);
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_SetHat(int hat, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        PlayerStats stats;
        if (!Hats.IsValid(hat) || !Stats.TryGet(player, out stats)) return;
        stats.Hat = (byte)hat;
        Stats.Set(player, stats);
    }

    #endregion

    #region Host: match flow

    // Host only. A timer, objective or unrelated elimination may end the game
    // between members of one sniper shot. Freeze the cutoff on the first request.
    private int? deferredFinishTick;
    internal bool CanGroupCollateral => State == GameState.Playing &&
        (!deferredFinishTick.HasValue || Runner.Tick.Raw <= deferredFinishTick.Value);

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority) return;

        // Retry even if a pending victim disconnected before FinishDeath.
        if (deferredFinishTick.HasValue && Runner.IsForward) EndMatch();

        if (Heartbeat.ExpiredOrNotRunning(Runner))
        {
            Heartbeat = TickTimer.CreateFromSeconds(Runner, 1f);
            FlushAwardShots();
            if (!InRange) TimerStep();
            UpdatePings();
            CheckIdle();
            TickEndPacing();
        }

        SpawnWaitingPlayers();
        SettleTarget();
        UpdateBotChat();
        DropCarriedCaps();
        CheckCaps();
        TickCapObjectives();
        if (!InRange) DominationCapture();
        UpdateGrenades();
        BotNavigation.Tick();
        TickCoop();

        // The match is over and everyone has cut away to the results: remove the bodies
        if (despawnTimer.Expired(Runner))
        {
            despawnTimer = TickTimer.None;
            DespawnPlayers();
        }
    }

    // Host only: when to remove the frozen players at the end of the match
    private TickTimer despawnTimer;

    // Runs once a second on the host. The squad deploys (arrival, then the 3-2-1) before the clock starts.
    private void TimerStep()
    {
        switch (State)
        {
            case GameState.Waiting:
                if (CanStartMatch())
                {
                    MatchTime = StartSeconds;
                    State = GameState.Starting;
                    foreach (Player p in Player.All) if (p != null) p.EndSpawnProtection();
                }
                break;

            case GameState.Starting:
                if (!CanStartMatch())
                {
                    MatchTime = matchlength;
                    State = GameState.Waiting;
                    break;
                }

                MatchTime -= 1;
                if (MatchTime <= 0)
                {
                    // Warmup is over: everyone starts the match on 0 kills and 0 deaths (and no streaks)
                    ResetHighlights();
                    weaponBalance.Clear();
                    streaks.Clear();
                    ClearCapRewards();
                    lastKillers.Clear();
                    rivalry.Clear();
                    firstBloodTaken = false;
                    assistDamage.Clear();
                    pendingAwardShots.Clear();
                    departedPlayers.Clear();
                    RPC_DepartedGone(0);
                    ResetDomination();
                    foreach (PlayerRef player in StatsKeys())
                    {
                        PlayerStats stats = Stats[player];
                        stats.Kills = 0;
                        stats.Deaths = 0;
                        stats.Capshots = 0;
                        stats.Assists = 0;
                        stats.AwardTelemetry = default;
                        stats.Snatches = stats.Denies = stats.Captures = stats.ZoneSeconds = 0;
                        ResetCoopProgress(ref stats);
                        Stats.Set(player, stats);
                    }
                    zoneSteps.Clear();
                    // The shooting range starts at once; everywhere else the squad deploys first
                    bool deploys = DeploysSquad;
                    MatchTime = deploys ? DeploymentSeconds : matchlength;
                    State = deploys ? GameState.Deploying : GameState.Playing;
                    if (!deploys) BotsSay(BotLogic.ChatMoment.MatchStart, 2);
                    forceStart = false;
                    if (deploys)
                    {
                        foreach (LiveGrenade grenade in liveGrenades) RPC_GrenadeGone(grenade.body, grenade.number);
                        liveGrenades.Clear();
                    }
                    if (deploys || IsCapGrab)
                    {
                        capExpiry.Clear();
                        RPC_ClearWarmupCaps();
                    }
                    // Replace all warmup bodies and bring everyone in at a fresh spawn point (during a
                    // deployment from the sky above it where there's room, ArrivalDrop).
                    pendingSpawns.Clear();
                    DespawnPlayers();
                    foreach (PlayerRef player in StatsKeys()) SpawnPlayer(player);
                }
                break;

            case GameState.Deploying:
                if (--MatchTime <= 0)
                {
                    MatchTime = matchlength;
                    State = GameState.Playing;
                    BotsSay(BotLogic.ChatMoment.MatchStart, 2);
                }
                break;

            case GameState.Playing:
                if (IsCoop)
                {
                    MatchTime++;
                    break;
                }
                // Domination's points score (and may end the match) once a second
                ScoreDominationPoints();
                if (State != GameState.Playing) break;
                // Won on kills only: the clock shows how long the match has been going
                if (!HasTimeLimit)
                {
                    MatchTime += 1;
                    break;
                }
                MatchTime -= 1;
                if (MatchTime < 0)
                {
                    MatchTime = 0;
                    EndMatch();
                }
                break;
        }
    }

    private bool EnoughPlayersToStart()
    {
        int needed = fromDedicatedLobby ? 1 : minPlayersToStart;
        int maxPlayers = Runner.SessionInfo.MaxPlayers;
        if (maxPlayers > 0) needed = Mathf.Min(needed, maxPlayers);
        return Stats.Count >= needed;
    }

    // Host only: a player died. Updates the score, tells everyone and schedules the respawn.
    internal void PlayerKilled(PlayerRef victim, PlayerRef killer, string weaponName, bool headshot, KillReplayClip replay,
        int remainingHp, int dealt, byte collateral = 0)
    {
        if (!HasStateAuthority) return;
        if (IsCoop)
        {
            if (State == GameState.Playing)
            {
                Player fallen = Player.FindPlayer(victim);
                if (fallen != null && CoopCombatActive) CoopFallPosition = fallen.transform.position;
                ChangeStats(victim, 0, 1);
                RPC_CoopDeath(victim, CoopCombatActive && LivingSurvivors() == 0);
            }
            if (!CoopCombatActive) ScheduleSpawn(victim, true);
            return;
        }

        if (InRange)
        {
            if (IsBot(victim) && !headshot && killer == Runner.LocalPlayer && weaponName == PlasmaWeaponName) RangeGrenadeKill();
            if (IsBot(victim) && headshot && killer == Runner.LocalPlayer)
            {
                bool waitForPickup = NeedsTutorialPickup;
                CountRangeCap(weaponName);
                if (waitForPickup)
                {
                    targetAwaitingPickup = victim;
                    return;
                }
            }
            ScheduleSpawn(victim);
            return;
        }

        // Kills and deaths during warmup and the countdown don't count
        int multiKill = 0, streak = 0, endedStreak = 0;
        byte extras = 0;
        bool counts = State == GameState.Playing;
        if (counts)
        {
            capRuns.Remove(victim.PlayerId);
            extras = KillEvents(victim, killer);
            ChangeStats(victim, 0, 1);
            // In Cap Grab a lethal capshot drops the cap: grabbing it is what scores, and a cap snatched
            // from behind scores at once (Manager.CapGrab.cs). In Gun Game gun kills move you up the ladder,
            // and a snatch or shove kill once unarmed (Manager.GunGame.cs).
            bool scores = IsObjectiveCapMode ? false : IsCapGrab ? weaponName == SnatchWeaponName : IsGunGame ? GunGameCounts(killer, weaponName) : true;
            if (killer.IsRealPlayer && killer != victim && scores)
            {
                if (IsCapGrab && weaponName == SnatchWeaponName) lastScoringSnatchActor = killer.PlayerId;
                ChangeStats(killer, 1, 0);
            }
            // Every cap shot kill counts on the scoreboard, whether or not the mode scores it
            if (killer.IsRealPlayer && killer != victim && headshot) CountCapshot(killer);
            if (killer.IsRealPlayer && killer != victim && weaponName == SnatchWeaponName) CountModeStat(killer, ModeStat.Snatches);
            CountStreaks(victim, killer, out multiKill, out streak, out endedStreak);
            BotChatOnKill(victim, killer, headshot);
            CountForAwards(killer, victim, weaponName, streak, multiKill, endedStreak, (extras & KillStreaks.PaybackFlag) != 0, (extras & KillStreaks.FirstBloodFlag) != 0);
            if (scores && killer.IsRealPlayer && killer != victim) lastKillReplay = replay;
            if (replay != null)
            {
                ConsiderBestPlay(replay, multiKill, endedStreak, headshot, weaponName == SnatchWeaponName);
            }
        }

        bool duel = counts && killer.IsRealPlayer && killer != victim;
        if (!duel)
        {
            remainingHp = -1;
            dealt = 0;
        }
        int repeats = duel && rivalry.TryGetValue(victim, out int run) ? run : 0;
        if (counts) AwardEliminationAssists(victim, killer);
        else ClearPvPDamage(victim);
        RPC_KillFeed(killer.IsRealPlayer ? killer.PlayerId : -1, victim.PlayerId, weaponName, headshot,
            (byte)Mathf.Min(multiKill, 255), (byte)Mathf.Min(streak, 255), (byte)Mathf.Min(endedStreak, 255), counts, extras, remainingHp, dealt, repeats, collateral);

        ScheduleSpawn(victim, true);
        if (deferredFinishTick.HasValue) EndMatch();
        else ScoreCheck();
        if (State != GameState.Ending && replay != null && victim.IsRealPlayer && !IsBot(victim))
            SendDeathReplay(victim, replay);
    }

    // Host only: kills in a row without dying, and kills in quick succession, for each player
    private struct StreakCount
    {
        public int streak, multiKill;
        public float lastKillAt;
    }
    private readonly Dictionary<PlayerRef, StreakCount> streaks = new Dictionary<PlayerRef, StreakCount>();

    // Host only: who last killed each player (for payback), and whether the match has had its first
    // kill. Cleared when the match starts, like the streaks; neither is carried through a host
    // migration (the new host counts first blood as taken once anyone has died).
    private readonly Dictionary<PlayerRef, PlayerRef> lastKillers = new Dictionary<PlayerRef, PlayerRef>();
    private bool firstBloodTaken;
    // Consecutive counted deaths to the same opponent, reset on revenge.
    private readonly Dictionary<PlayerRef, int> rivalry = new Dictionary<PlayerRef, int>();

    // Host only, for a kill that counts: KillStreaks' FirstBloodFlag and PaybackFlag for it
    private byte KillEvents(PlayerRef victim, PlayerRef killer)
    {
        bool byOther = killer.IsRealPlayer && killer != victim;
        if (!byOther)
        {
            rivalry.Remove(victim);
            return 0;
        }
        byte extras = 0;
        if (!firstBloodTaken && resumed)
        {
            foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
            {
                if (entry.Value.Deaths > 0) { firstBloodTaken = true; break; }
            }
        }
        if (!firstBloodTaken)
        {
            firstBloodTaken = true;
            extras |= KillStreaks.FirstBloodFlag;
        }
        if (lastKillers.TryGetValue(killer, out PlayerRef theirKiller) && theirKiller == victim)
        {
            extras |= KillStreaks.PaybackFlag;
            lastKillers.Remove(killer);
            rivalry.Remove(killer);
        }
        rivalry[victim] = lastKillers.TryGetValue(victim, out var previous) && previous == killer &&
            rivalry.TryGetValue(victim, out int run) ? run + 1 : 1;
        lastKillers[victim] = killer;
        return extras;
    }

    // The killer's multi-kill and streak after this kill (0 if there's no killer), and the streak the
    // victim had, which this death ends
    private void CountStreaks(PlayerRef victim, PlayerRef killer, out int multiKill, out int streak, out int endedStreak)
    {
        multiKill = streak = 0;
        streaks.TryGetValue(victim, out StreakCount lost);
        endedStreak = lost.streak;
        streaks.Remove(victim);

        if (!killer.IsRealPlayer || killer == victim) return;
        float now = Runner.SimulationTime;
        streaks.TryGetValue(killer, out StreakCount count);
        count.multiKill = count.multiKill > 0 && now - count.lastKillAt <= KillStreaks.MultiKillWindow ? count.multiKill + 1 : 1;
        count.streak++;
        count.lastKillAt = now;
        streaks[killer] = count;
        multiKill = count.multiKill;
        streak = count.streak;
    }

    private void CountCapshot(PlayerRef player)
    {
        PlayerStats stats;
        if (!Stats.TryGet(player, out stats)) return;
        stats.Capshots += 1;
        Stats.Set(player, stats);
    }

    private void ChangeStats(PlayerRef player, int kills, int deaths)
    {
        PlayerStats stats;
        if (!Stats.TryGet(player, out stats)) return;
        stats.Kills += (short)kills;
        stats.Deaths += (short)deaths;
        Stats.Set(player, stats);
    }

    private void ScoreCheck()
    {
        if (IsCoop || State != GameState.Playing) return;
        TrackAwardDeficits();
        if (!HasKillLimit) return;

        bool detectwin = false;
        if (IsTeamMode)
        {
            detectwin = HostTeamKills(0) >= killcount || HostTeamKills(1) >= killcount;
        }
        else foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
        {
            if (entry.Value.Kills >= killcount)
            {
                detectwin = true;
                break;
            }
        }

        if (detectwin) EndMatch();
    }

    private int HostTeamKills(int team)
    {
        if (IsDomination) return DominationScore(team);
        if (IsCapHeist) return HeistScore(team);
        int kills = TeamScoreCarried(team);
        foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
        {
            if (entry.Value.Team == team) kills += entry.Value.Kills;
        }
        return kills;
    }

    // Host only: closes the session to new players. Everyone freezes where they stand (Player and
    // Weapon stop using input once the state is Ending); the bodies are removed a few seconds
    // later, after everyone has cut away to the results.
    private void EndMatch()
    {
        if (State == GameState.Ending) return;
        if (State == GameState.Playing && !IsCoop && !InRange)
        {
            int cutoff = deferredFinishTick ?? Runner.Tick.Raw;
            foreach (Player p in Player.All)
            {
                if (p == null || !p.PendingCollateral || p.Runner != Runner || p.ReplayDeathTick > cutoff) continue;
                deferredFinishTick = cutoff;
                return;
            }
        }
        deferredFinishTick = null;
        FinishPacingRecord();
        FinishWeaponBalanceRecord();
        SelectMatchHighlights();
        PublishFinalReplay();
        State = GameState.Ending;
        pendingSpawns.Clear();
        BotsSay(BotLogic.ChatMoment.MatchEnd, 2);

        NetworkSession.SetOpen(Runner, false);
        ChooseVoteMaps();
        SendAwards();
        ScheduleResults();

        despawnTimer = TickTimer.CreateFromSeconds(Runner,
            (FinishViewDeadline.RemainingTime(Runner) ?? 0f) + PostFinishDespawnDelay);
    }

    // A copy of the keys, so Stats can be changed while going through them
    private List<PlayerRef> StatsKeys()
    {
        List<PlayerRef> keys = new List<PlayerRef>();
        foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats) keys.Add(entry.Key);
        return keys;
    }

    #endregion

    #region Everyone: match state

    private void EndGame()
    {
        state = GameState.Ending;

        if (matchEnded) return;
        matchEnded = true;

        // The host only stops the clock at zero when time runs out; a kill limit ends it early
        bool timeUp = HasTimeLimit && MatchTime <= 0;

        CaptureAwardWeapons();
        bool won = AwardMatchXp();
        // The results banner's winner (sole top scorer by mode score, or the winning team) unlocks
        // Practice's own settings; TrackMatchFinished saves the profile
        if (PracticePvp && !InRange && IsMatchWinner(LocalActor)) Launcher.myProfile.wonPractice = true;
        TrackMatchFinished(won);
        if (!InRange)
        {
            int humans = 0, bots = 0;
            foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
            {
                if (IsBot(entry.Key)) bots++;
                else humans++;
            }
            Telemetry.MatchEnded(won, humans, bots);
        }
        ShowWinnerFaces();

        // Show the authoritative final clock during the last play.
        currentMatchTime = MatchTime;
        RefreshTimerUI();

        // Banner, results, then back to the menu (Manager.Presentation.cs). The host stays on the
        // results a moment longer, so everyone else leaves on their own instead of seeing "host left".
        StartCoroutine(EndSequence(timeUp));
    }

    private void OnStateChanged(GameState previousState)
    {
        RefreshTimerUI();
        // The score plates show once the match is starting
        RefreshScoreStrip();

        switch (state)
        {
            case GameState.Waiting:
                if (!IsLobby) ShowMessage("WAITING FOR PLAYERS");
                // Someone in the lobby wasn't ready after all (or a new player came in)
                else if (previousState == GameState.Starting) ShowMessage("COUNTDOWN STOPPED");
                break;
            case GameState.Starting:
                // No countdown card until the deployment's 3-2-1: tell anyone still flying a warmup body
                if (IsLobby || (DeploysSquad && Player.Local != null)) ShowMessage("MATCH STARTING");
                break;
            case GameState.Deploying:
                ClearWarmupView();
                NoteDeploymentBegan();
                StartCoroutine(RevealDeployment());
                break;
            case GameState.Playing:
                if (previousState == GameState.Starting) ClearWarmupView();
                // The host replaced every warmup body: cut to the new spawn instead of showing the map camera
                if (previousState == GameState.Starting && !IsLobby && ready) StartCoroutine(RevealMatchStart(warmupBodyId));
                if (previousState == GameState.Starting || previousState == GameState.Deploying)
                {
                    FeedbackUI.Fight();
                    GameSfx.Play2D(GameSfx.Go, 0.092f);
                    Summary.Reset();
                }
                StartPlayTime();
                break;
        }
    }

    // The session ended without this player leaving (the host left or the connection dropped).
    // Returns true if a message is shown, so the menu loads a little later.
    public bool ShowDisconnected(ShutdownReason reason)
    {
        if (matchEnded) return false;
        string message = KickedForIdle ? "REMOVED FOR BEING AWAY" : RemovedByHost ? "REMOVED BY THE HOST"
            : IsConnectionLoss(reason) ? "CONNECTION LOST  ·  REJOIN FROM THE MENU" : "THE HOST LEFT THE MATCH";
        ShowMessage(message, PopupQueue.Kind.Urgent);
        GameSfx.Play2D(GameSfx.Alert, 0.024f);
        return true;
    }

    private string CurrentMapName()
    {
        string mapName = NextMapName;
        if (string.IsNullOrWhiteSpace(mapName))
            mapName = NetworkSession.MapName(NetworkSession.MatchProperties(Runner));

        // The intro can run before the session supplies a display name. Use this
        // manager's scene, since the active scene can still be changing during deployment.
        var scene = gameObject.scene;
        string sceneName = scene.name;
        if (!string.IsNullOrWhiteSpace(mapName) && mapName != sceneName) return mapName;
        if (Launcher.Maps != null)
        {
            foreach (MapData map in Launcher.Maps)
                if (map != null && map.scene == scene.buildIndex && !string.IsNullOrWhiteSpace(map.name) && map.name != sceneName)
                    return map.name;
        }

        // Legacy scene filenames when the menu catalogue is unavailable.
        switch (sceneName)
        {
            case "Map 2": return "Orbit";
            case "Prototype": return "Lunar Outpost";
            default: return sceneName;
        }
    }

    // For the pause menu's match summary (local presentation only)
    public string MapDisplayName => CurrentMapName();

    // The match clock as the HUD shows it: LOBBY / WAITING, FIGHT IN 3, or 2:45
    public string ClockLabel
    {
        get
        {
            if (state == GameState.Waiting) return IsLobby ? "LOBBY" : "WAITING";
            int time = Mathf.Max(0, currentMatchTime);
            return state == GameState.Deploying ? $"FIGHT IN {time}" : $"{time / 60:00}:{time % 60:00}";
        }
    }

    #endregion
}

using System;
using System.Collections.Generic;
using System.Text;
using Fusion;
using Fusion.Sockets;
using UnityEngine;
using UnityEngine.SceneManagement;

// Standalone social room. The Fusion runner stays alive when the host deploys the squad.
// Reliable messages carry only lobby data; the host derives every actor from the connection.
// No gameplay NetworkBehaviour, physics, AI, match statistics or progression are created here; members
// share a read-only summary of their profile for the player card (Member.card, PlayerCardRules).
public sealed partial class LobbyRoom : MonoBehaviour
{
    public const string ScenePath = "Assets/Scenes/Menu.unity";
    // Keep the old scene in Build Settings; no scene indices are renumbered.
    private const int Channel = 0x4341504C, Register = 1, Ready = 2, Snapshot = 3, Pose = 4, Team = 5, Chat = 6, Removed = 7, Delta = 8, Aim = 9;
    private const int MaxRequestBytes = 512, MaxSnapshotBytes = 16384, MaxMembers = 16;
    private const float CountdownSeconds = 3f;
    private readonly Dictionary<PlayerRef, float> nextAim = new Dictionary<PlayerRef, float>();
    private readonly Dictionary<PlayerRef, int> lastAimSequence = new Dictionary<PlayerRef, int>();
    private int sentAimX, sentAimY;
    private float nextLocalAim, aimRepeatUntil;

    [Serializable]
    public sealed class Member
    {
        public int actor, connection;
        public string name;
        public int level, hat, face, gunFinish, droneSkin, handStyle;
        public bool registered, ready, host;
        // Presentation only. Never consumed by the gameplay Manager.
        public int poseRevision, poseAction;
        public int jumpRevision, fireRevision, cheerRevision, stanceRevision;
        // The last chosen gesture (HandVariants.Gesture), or -1 for a plain cheer
        public int emote = -1;
        public int aimX, aimY;
        public bool crouched;
        public int teamPreference = -1, team = -1;
        // The player card's shared profile facts (PlayerCardRules), cleaned by the host; empty for bots
        public string card = "";
    }

    [Serializable]
    public sealed class Roster
    {
        public int revision;
        public int countdown = -1;
        // Remaining host countdown time sampled with each roster snapshot, including deltas.
        public int countdownRemainingMs;
        public int countdownSerial;
        public bool deploying, forced, unlisted;
        public Member[] members = Array.Empty<Member>();
        public LobbyMatchSetup settings;
        public int settingsRevision;
        public bool settingsPending;
        public string settingsNotice;
        public SocialLine[] social = Array.Empty<SocialLine>();
        public SocialLine[] chat = Array.Empty<SocialLine>();
        public int[] removedHashes = Array.Empty<int>();
        // Fill bots aren't members: every peer derives them from the settings and this seed (StageState).
        public int botSeed;
        public Roster CopyHeader() => (Roster)MemberwiseClone();
    }

    public static LobbyRoom Current { get; private set; }
    public static bool IsScene
    {
        get
        {
            bool menu=SceneManager.GetActiveScene().buildIndex==NetworkSession.MenuScene;
            NetworkRunner source=NetworkSession.Runner;
            if (!menu || source==null) return false;
            bool connected=source.IsRunning && source.SessionInfo.IsValid;
            return LobbyRules.IsMenuParty(menu,connected,connected?NetworkSession.LobbyFlags(source):0,Current!=null && Current.Owns(source), NetworkSession.HasHostPartyReturn(source));
        }
    }
    private NetworkRunner runner;
    private LobbyRoomUI ui;
    private readonly Dictionary<PlayerRef, Member> members = new Dictionary<PlayerRef, Member>();
    private readonly List<PlayerRef> removed = new List<PlayerRef>();
    private readonly Dictionary<PlayerRef, int> lastRequests = new Dictionary<PlayerRef, int>();
    private readonly Dictionary<PlayerRef, float> nextPose = new Dictionary<PlayerRef, float>();
    private readonly Dictionary<PlayerRef,float> nextFirePose=new Dictionary<PlayerRef,float>();
    private float nextLocalPose,nextLocalFirePose,nextTeamRequest;
    private LobbyMatchSetup hostSetup;
    private int rememberedScoreLimit=20, rememberedTimeLimit=5;
    internal int RememberedScoreLimit => rememberedScoreLimit;
    internal int RememberedTimeLimit => rememberedTimeLimit;
    internal void RememberEditorLimits(int score, int minutes)
    {
        rememberedScoreLimit=LobbySetupRules.ClampLimit(score,false,true);
        rememberedTimeLimit=LobbySetupRules.ClampLimit(minutes,true);
    }
    private int settingsRevision;
    private int generation;
    private readonly Dictionary<PlayerRef, float> registrationSince = new Dictionary<PlayerRef, float>();
    private readonly Dictionary<PlayerRef, float> nextRegistration = new Dictionary<PlayerRef, float>();
    private readonly List<PlayerRef> registrationScratch = new List<PlayerRef>();
    private float clientRegistrationUntil, nextHostRegistrationLog;
    private const float RegistrationTimeout = 45f, RegistrationInterval = .75f;
    private bool profileDirty;
    private string localCard = "";
    private bool wasSettingsPending;
    private float settingsDeadline, noticeUntil;
    private string settingsNotice = "";
    private readonly Dictionary<PlayerRef, float> nextTeam = new Dictionary<PlayerRef, float>();
    private Roster roster = new Roster();
    private int botSeed;
    private Roster stageState, stageSource;
    private int stageCapacity = -1;
    private bool suspended, deploying, forced, dirty = true;
    private int countdownSerial;
    private float countdownUntil = -1f, nextPoll, nextRegister, nextReadyRequest, nextHeartbeat, nextPublish;
    private int revision, sequence, lastCountdown = -1;
    public bool Owns(NetworkRunner source) => runner == source && !suspended;
    public bool IsHost => runner != null && runner.IsRunning && runner.IsServer && !suspended;
    public bool CanManage => IsHost && !deploying && countdownUntil < 0f && !SettingsPending && !NetworkSession.IsPartyTransitionPending(runner);
    private bool SettingsPending => IsHost && hostSetup != null && (!hostSetup.Matches(NetworkSession.MatchProperties(runner)) ||
        (!deploying && (LobbyRules.Generation(NetworkSession.LobbyFlags(runner)) != generation || !LobbyRules.NeedsReadyUp(NetworkSession.LobbyFlags(runner)))));
    public LobbyMatchSetup Setup => IsHost ? hostSetup : roster.settings;
    public bool CanEditPersonal => Active && LocalRegistered && roster.countdown < 0 && !roster.deploying && !roster.settingsPending;
    public bool Active => runner != null && runner.IsRunning && !suspended && !deploying;
    public int LocalActor => runner != null && runner.LocalPlayer.IsRealPlayer ? runner.LocalPlayer.PlayerId : -1;
    public Roster State => roster;
    public int MatchCapacity => Setup != null && Setup.coop ? Mathf.Min(Capacity, WaveRules.MaxSurvivors) : Capacity;

    // The hangar's squad: the members, then the fill bots the match will add for the empty places
    // (named and dressed as Manager.AddBot will, from the host's seed), so they deploy with everyone.
    // Bots are presentation only: never counted as members, ready or able to be managed.
    public Roster StageState
    {
        get
        {
            LobbyMatchSetup setup = Setup;
            int capacity = MatchCapacity;
            int count = setup == null || roster.botSeed == 0 ? 0 : BotLogic.DesiredBotCount(setup.bots, roster.members.Length, capacity);
            count = Mathf.Clamp(count, 0, MaxMembers - roster.members.Length);
            if (count == 0) return roster;
            if (stageSource == roster && stageCapacity == capacity && stageState != null &&
                stageState.members.Length == roster.members.Length + count) return stageState;
            stageSource = roster;
            stageCapacity = capacity;
            stageState = roster.CopyHeader();
            var entries = new Member[roster.members.Length + count];
            Array.Copy(roster.members, entries, roster.members.Length);
            bool teams = LobbySetupRules.IsTeamMode(setup.mode);
            int blue = 0, red = 0;
            foreach (Member member in roster.members)
            {
                if (member.team == 0) blue++;
                else if (member.team == 1) red++;
            }
            for (int i = 0; i < count; i++)
            {
                BotLogic.LobbyBotLook(roster.botSeed, i, setup.skill, out int hat, out int face, out int finish, out int skin, out int level);
                int team = -1;
                if (teams)
                {
                    team = blue <= red ? 0 : 1;
                    if (team == 0) blue++; else red++;
                }
                entries[roster.members.Length + i] = new Member
                {
                    actor = Manager.BotActorBase + i, name = BotLogic.BotName(i, BotLogic.LobbyBotNameStart(roster.botSeed)),
                    level = level, hat = hat, face = face, gunFinish = finish, droneSkin = skin, registered = true, ready = true, team = team, teamPreference = team,
                };
            }
            stageState.members = entries;
            return stageState;
        }
    }

    public static bool IsBot(Member member) => member != null && Manager.IsBotActor(member.actor);
    public int Capacity => runner != null && runner.SessionInfo.IsValid ? Mathf.Clamp(runner.SessionInfo.MaxPlayers, 1, MaxMembers) : MaxMembers;

    public static void Enter(NetworkRunner source)
    {
        if (source == null || source != NetworkSession.Runner || (Current != null && Current.Owns(source))) return;
        if (!IsScene || !source.IsRunning || !source.SessionInfo.IsValid || source.IsSceneManagerBusy || !NetworkSession.MenuSceneReady(source) || !MenuScenery.LobbyStageReady) return;
        if (Current != null)
        {
            Current.Suspend();
            Destroy(Current.gameObject);
        }
        var go = new GameObject("Standalone Match Lobby");
        Current = go.AddComponent<LobbyRoom>();
        try { Current.Initialize(source); }
        catch (System.Exception error)
        {
            // A partial UI or scenery handoff must not become a permanently owned lobby.
            Debug.LogException(error);
            Current.Suspend();
            Destroy(go);
            NetworkSession.FailParty("LOBBY PRESENTATION COULD NOT INITIALIZE");
        }
    }

    private static readonly Unity.Profiling.ProfilerMarker HangarBuildMarker =
        new Unity.Profiling.ProfilerMarker("Capshots.Hangar.BuildUI");

    private void Initialize(NetworkRunner source)
    {
        runner = source;
        clientRegistrationUntil = Time.realtimeSinceStartup + RegistrationTimeout + 15f;
        NetworkSession.RememberRoom(source);
        roster.unlisted = LobbyRules.IsUnlisted(NetworkSession.LobbyFlags(source));
        Manager.NextMapName = null;
        Manager.ClearHostMigration();
        NetworkSession.ClearLobbyTeams();
        generation = LobbyRules.Generation(NetworkSession.LobbyFlags(source));
        roster.settings = LobbyMatchSetup.Read(NetworkSession.MatchProperties(source));
        // RPC transition data is a local bridge while the Photon room properties catch up.
        if (NetworkSession.TryPartyReturn(source, out LobbyMatchSetup returned, out int epoch))
        {
            roster.settings = returned;
            if (LobbyRules.IsNewerGeneration(epoch, generation)) generation = epoch;
            NetworkSession.ClearPartyReturn();
        }
        if (IsHost)
        {
            hostSetup = roster.settings.Copy();
            // Back from a match: the same fill bots as before it (Publish keeps a seed once set)
            botSeed = NetworkSession.PartyBotSeed(source);
        }
        GameSettings.HatChanged += ProfileChanged;
        GameSettings.FaceChanged += ProfileChanged;
        GameSettings.GunFinishChanged += ProfileChanged;
        GameSettings.DroneSkinChanged += ProfileChanged;
        GameSettings.HandStyleChanged += ProfileChanged;
        localCard = PlayerCardRules.Clean(PlayerCardRules.FromProfile(Launcher.myProfile, Friends.MyTag));
        Friends.Changed += FriendsChanged;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        if (IsHost)
        {
            // A migration in the social room cancels the countdown and restores admissions.
            var properties = NetworkSession.MatchProperties(runner);
            if (properties != null)
            {
                var copy = new Dictionary<string, SessionProperty>();
                foreach (var p in properties) copy[p.Key] = p.Value;
                int flags = LobbyRules.EnterDedicated(NetworkSession.LobbyFlags(runner));
                copy["lobby"] = LobbyRules.WithTransition((flags & 7) | (generation << 3), NetworkSession.IsPartyTransitionPending(runner));
                // Return changes only the map and generation; retain the original property schema.
                // The prior Manager already applied match rules, including the inactive limit.
                if (hostSetup != null && !hostSetup.coop) copy["map"] = hostSetup.map;
                copy[NetworkSession.BrowserHostProperty] = NetworkSession.BrowserHostValue;
                NetworkSession.UpdateMatchProperties(runner, copy);
            }
            NetworkSession.SetOpen(runner, true);
            PollMembers();
            RegisterLocal();
            Publish(); // Never wait for a remote peer to display the local host.
        }
        Launcher.HideForParty();
        ui = gameObject.AddComponent<LobbyRoomUI>();
        using (HangarBuildMarker.Auto())
            ui.Build(this);
        MenuAudio.Create();
        GamePrewarmer.Begin(); // idempotent; shared assets already warm on the normal join path
        if (Setup != null && Setup.coop) StartCoroutine(GamePrewarmer.PrepareLobbyInfectedVisuals(this));
        // The loading screen stays until the hangar shows your drone (LobbyRoomUI reveals it)
    }

    private Member LocalProfile()
    {
        var profile = Launcher.myProfile;
        return new Member
        {
            name = profile != null ? profile.username : "PLAYER",
            level = profile != null ? profile.level : 0,
            hat = GameSettings.Hat,
            face = GameSettings.Face,
            gunFinish = GameSettings.GunFinish,
            droneSkin = GameSettings.DroneSkin,
            handStyle = GameSettings.HandStyle,
            teamPreference = NetworkSession.LobbyPreference(runner),
            card = localCard,
        };
    }

    private void ProfileChanged() { profileDirty = true; nextRegister = 0f; }

    // The friend tag can arrive after joining: share the card again when it changes
    private void FriendsChanged()
    {
        string card = PlayerCardRules.Clean(PlayerCardRules.FromProfile(Launcher.myProfile, Friends.MyTag));
        if (card == localCard) return;
        localCard = card;
        ProfileChanged();
    }

    // Fusion's host-local player is authoritative in this process. It can become available
    // after scene initialization, and must not depend on a remote connection commit callback.
    private bool IsLobbyPlayer(PlayerRef player) => LobbyRules.IsParticipant(player.IsRealPlayer,
        IsHost && player == runner.LocalPlayer, player.IsRealPlayer && runner.IsPlayerCommitted(player));

    private void RegisterLocal()
    {
        if (!runner.LocalPlayer.IsRealPlayer) return;
        Member profile = LocalProfile();
        var registration = new Registration { profile = profile, key = Manager.PlayerKey };
        profileDirty = false;
        if (IsHost) RegisterMember(runner.LocalPlayer, registration);
        else
        {
            byte[] bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(registration));
            // A long non-Latin name and a full card can pass the request limit: joining matters more
            if (bytes.Length > MaxRequestBytes)
            {
                profile.card = localCard = "";
                bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(registration));
            }
            SendToHost(Register, bytes);
        }
    }

    private void Update()
    {
        if (suspended || runner == null || !runner.IsRunning || !IsScene || deploying) return;
        float now = Time.realtimeSinceStartup;
        if (IsHost) ProcessRemovals(now);
        // The host has no ready toggle: its Ready key deploys, which readies it. On a controller the
        // D-pad navigates the lobby menus, so Ready is the View (select) button here instead of D-pad up.
        var pad = UnityEngine.InputSystem.Gamepad.current;
        bool readyPressed = (GameInput.Pressed(GameInput.Ready) && !(pad != null && pad.dpad.up.wasPressedThisFrame)) ||
                            (pad != null && !GameInput.Blocked && pad.selectButton.wasPressedThisFrame);
        if (!MenuDialog.IsOpen && !OptionPicker.Showing && !LobbyRoomUI.Typing && readyPressed)
        {
            if (!IsHost) ToggleReady();
            else if (countdownUntil < 0f) RequestStart();
        }
        if (profileDirty && now >= nextRegister)
        {
            nextRegister = now + .5f;
            RegisterLocal();
        }
        if (IsHost)
        {
            if (now >= nextPoll)
            {
                nextPoll = now + .2f;
                PollMembers();
                ExpireRegistrations(now);
                if (!LocalRegistered && now >= clientRegistrationUntil)
                { NetworkSession.FailParty("HOST REGISTRATION TIMED OUT"); return; }
                bool pending = SettingsPending;
                if (pending)
                {
                    if (settingsDeadline <= 0f) settingsDeadline = now + 8f;
                    if (now >= settingsDeadline)
                    {
                        // Do not leave the room stuck forever if the property write did not settle.
                        // Adopt the actual room metadata, not an unacknowledged local draft.
                        int actualFlags = NetworkSession.LobbyFlags(runner);
                        if (LobbyRules.Generation(actualFlags) != generation || !LobbyRules.NeedsReadyUp(actualFlags))
                        {
                            NetworkSession.FailParty("LOBBY SYNCHRONIZATION FAILED");
                            return;
                        }
                        var actual = LobbyMatchSetup.Read(NetworkSession.MatchProperties(runner));
                        if (actual.coop == hostSetup.coop && actual.SceneIndex > NetworkSession.MenuScene)
                        {
                            hostSetup = actual;
                            settingsRevision++;
                            foreach (Member entry in members.Values) entry.ready = false;
                            settingsNotice = "SETTINGS SYNC FAILED / REVIEW RULES";
                            noticeUntil = now + 6f;
                            CancelCountdown();
                            dirty = true;
                            pending = SettingsPending;
                        }
                        settingsDeadline = now + 8f;
                    }
                }
                else settingsDeadline = 0f;
                if (pending != wasSettingsPending) { wasSettingsPending = pending; dirty = true; }
                if (settingsNotice.Length > 0 && now >= noticeUntil) { settingsNotice = ""; dirty = true; }
                if (runner.LocalPlayer.IsRealPlayer && (!members.TryGetValue(runner.LocalPlayer, out Member local) || !local.registered))
                    RegisterLocal();
                if (!LocalRegistered && now >= nextHostRegistrationLog)
                {
                    nextHostRegistrationLog = now + 5f;
                    Debug.Log($"Lobby host registration waiting: local={runner.LocalPlayer}, real={runner.LocalPlayer.IsRealPlayer}, members={members.Count}, revision={revision}");
                }
                if (roster.unlisted != LobbyRules.IsUnlisted(NetworkSession.LobbyFlags(runner))) dirty = true;
            }
            if (countdownUntil >= 0f)
            {
                if (!CanDeploy(forced)) CancelCountdown();
                else if (now >= countdownUntil)
                {
                    Deploy();
                    return;
                }
                else if (Countdown != lastCountdown) dirty = true;
            }
            // Heartbeat also covers a client that received a snapshot before its UI was constructed.
            if ((dirty && now >= nextPublish) || now >= nextHeartbeat) Publish();
        }
        else if (!LocalRegistered && now >= clientRegistrationUntil && !roster.deploying)
        {
            NetworkSession.FailParty("LOBBY REGISTRATION TIMED OUT");
        }
        else if (!roster.deploying && !LocalProfileMatches() && now >= nextRegister)
        {
            nextRegister = now + 1.5f;
            RegisterLocal();
        }
    }

    private int Countdown => countdownUntil < 0f ? -1 : Mathf.Max(1, Mathf.CeilToInt(countdownUntil - Time.realtimeSinceStartup));

    // Cancel immediately on Fusion membership callbacks, not only on the next roster poll.
    public void MembershipChanged()
    {
        if (!IsHost || deploying) return;
        CancelCountdown();
        nextPoll = 0f;
        dirty = true;
    }

    private void PollMembers()
    {
        removed.Clear();
        foreach (var p in members)
            if (!IsLobbyPlayer(p.Key)) removed.Add(p.Key);
        bool changed = removed.Count > 0;
        foreach (PlayerRef p in removed)
        {
            if (members.TryGetValue(p, out Member departed) && departed.registered && !pendingRemovals.ContainsKey(p))
                AddSocial(departed.actor, departed.name, "LEFT THE SQUAD", LobbySocialRules.Departure);
            members.Remove(p);
            lobbyKeys.Remove(p);
            chatAllowance.Remove(p);
            pendingRemovals.Remove(p);
            lastRequests.Remove(p);
            nextPose.Remove(p);nextFirePose.Remove(p);
            nextAim.Remove(p);
            lastAimSequence.Remove(p);
            nextTeam.Remove(p);
            nextRegistration.Remove(p);
        }
        PlayerRef host = runner.LocalPlayer;
        if (host.IsRealPlayer && !members.ContainsKey(host) && members.Count < MaxMembers)
        {
            members.Add(host, new Member { actor = host.PlayerId, connection = ++connectionSerial, name = "CONNECTING", host = true });
            changed = true;
        }
        foreach (PlayerRef p in runner.ActivePlayers)
        {
            if (!IsLobbyPlayer(p) || members.ContainsKey(p) || members.Count >= MaxMembers) continue;
            members.Add(p, new Member { actor = p.PlayerId, connection = ++connectionSerial, name = "CONNECTING", host = p == runner.LocalPlayer });
            changed = true;
        }
        if (changed)
        {
            // A join/leave may change the auto-balanced roster. Nobody remains ready for
            // a different set of team assignments, and in-flight requests use the old revision.
            if (hostSetup != null && LobbySetupRules.IsTeamMode(hostSetup.mode))
            {
                settingsRevision++;
                foreach (Member entry in members.Values) entry.ready = false;
            }
            CancelCountdown();
            dirty = true;
        }
    }

    private void ExpireRegistrations(float now)
    {
        // Fusion ActivePlayers includes departed players pending deletion. Only committed
        // connections can register or be timed out; track them independently of roster rows.
        registrationScratch.Clear();
        foreach (var pair in registrationSince)
            if (!runner.IsPlayerCommitted(pair.Key) || (members.TryGetValue(pair.Key, out Member existing) && existing.registered))
                registrationScratch.Add(pair.Key);
        foreach (PlayerRef player in registrationScratch) registrationSince.Remove(player);
        foreach (PlayerRef player in runner.ActivePlayers)
        {
            if (!player.IsRealPlayer || !runner.IsPlayerCommitted(player) || player == runner.LocalPlayer || pendingRemovals.ContainsKey(player) ||
                (members.TryGetValue(player, out Member member) && member.registered)) continue;
            if (!registrationSince.TryGetValue(player, out float since)) registrationSince[player] = now;
            else if (LobbyRules.RegistrationExpired(since, now, RegistrationTimeout))
            {
                AddSocial(player.PlayerId, "CONNECTING PLAYER", "REGISTRATION TIMED OUT", LobbySocialRules.System);
                if (runner.IsPlayerValid(player)) ScheduleRemoval(player);
                registrationSince[player] = now;
            }
        }
    }

    private void ApplyRegistration(PlayerRef player, Member request)
    {
        if (!IsHost || deploying || request == null || !IsLobbyPlayer(player)) return;
        if (!members.TryGetValue(player, out Member member))
        {
            if (members.Count >= MaxMembers) return;
            member = new Member { actor = player.PlayerId, connection = ++connectionSerial, host = player == runner.LocalPlayer };
            members.Add(player, member);
            CancelCountdown();
        }
        bool joining = !member.registered;
        if (!member.registered && LobbySetupRules.ValidTeam(request.teamPreference))
            member.teamPreference = request.teamPreference;
        if (joining)
        {
            string name = TextRules.CleanName(request.name);
            member.name = string.IsNullOrEmpty(name) ? "PLAYER" : name;
            member.level = Mathf.Clamp(request.level, 0, 100000);
        }
        // Identity and progression remain fixed within one lobby visit. Subsequent registration
        // retries can update only cosmetics; unchanged profiles cause no broadcast.
        int hat = Hats.Wearable(request.hat, member.level, Hats.IsExclusive(request.hat));
        int gunFinish = GunFinishes.Wearable(request.gunFinish, member.level);
        int droneSkin = DroneSkins.Wearable(request.droneSkin, member.level);
        int handStyle = HandStyles.Wearable(request.handStyle, member.level);
        int face = Faces.Wearable(request.face, member.level, Faces.IsExclusive(request.face));
        string card = PlayerCardRules.Clean(request.card);
        if (!joining && member.hat == hat && member.face == face && member.gunFinish == gunFinish && member.droneSkin == droneSkin && member.handStyle == handStyle && member.card == card) return;
        member.hat = hat;
        member.face = face;
        member.gunFinish = gunFinish;
        member.droneSkin = droneSkin;
        member.handStyle = handStyle;
        member.card = card;
        member.registered = true;
        if (joining && member.host) member.ready = true; // initial host readiness only; later edits still reset it
        if (joining)
        {
            if (member.host) Debug.Log($"Lobby registered host actor {member.actor}");
            AddSocial(member.actor, member.name, "JOINED THE SQUAD", LobbySocialRules.Arrival);
        }
        dirty = true;
    }

    private bool LocalProfileMatches()
    {
        foreach (Member member in roster.members)
            if (member.actor == LocalActor)
                return member.registered && member.hat == GameSettings.Hat && member.face == GameSettings.Face && member.gunFinish == GameSettings.GunFinish && member.droneSkin == GameSettings.DroneSkin && member.handStyle == GameSettings.HandStyle && member.card == localCard;
        return false;
    }

    public bool LocalRegistered
    {
        get
        {
            foreach (Member member in roster.members)
                if (member.actor == LocalActor) return member.registered;
            return false;
        }
    }

    public bool LocalReady
    {
        get
        {
            foreach (Member member in roster.members)
                if (member.actor == LocalActor) return member.ready;
            return false;
        }
    }

    public void ToggleReady()
    {
        if (!Active || roster.deploying || roster.settingsPending || !LocalRegistered || Time.realtimeSinceStartup < nextReadyRequest) return;
        nextReadyRequest = Time.realtimeSinceStartup + .3f;
        bool value = !LocalReady;
        if (IsHost) ApplyReady(runner.LocalPlayer, value, settingsRevision);
        else
        {
            int rev = roster.settingsRevision;
            SendToHost(Ready, new[] { value ? (byte)1 : (byte)0, (byte)rev, (byte)(rev >> 8), (byte)(rev >> 16), (byte)(rev >> 24) });
        }
    }

    // A bounded, host-validated cosmetic action. No hit detection, projectiles or XP.
    public bool RequestPose(int action)
    {
        if (!Active || roster.deploying || roster.countdown >= 0 || !LocalRegistered ||
            !LobbyShowcaseRules.ValidAction(action)) return false;
        float now=Time.realtimeSinceStartup;
        bool fire=action==LobbyShowcaseRules.Fire;
        if(now<(fire?nextLocalFirePose:nextLocalPose)) return false;
        if(fire) nextLocalFirePose=now+LobbyShowcaseRules.ActionInterval;
        else nextLocalPose=now+LobbyShowcaseRules.ActionInterval;
        if (IsHost) ApplyPose(runner.LocalPlayer, action);
        else SendToHost(Pose, new[] { (byte)action });
        return true;
    }

    // Quantized, rate-limited orientation only. No simulation or gameplay input is sent.
    public void RequestAim(float x, float y)
    {
        if (!Active || !LocalRegistered || roster.countdown >= 0 || roster.settingsPending) return;
        int qx = LobbyShowcaseRules.QuantizeAim(x), qy = LobbyShowcaseRules.QuantizeAim(y);
        float now = Time.realtimeSinceStartup;
        if (now < nextLocalAim) return;
        bool changed=qx!=sentAimX || qy!=sentAimY;
        if (!changed && now>=aimRepeatUntil) return;
        if (changed) aimRepeatUntil=now+1.1f;
        nextLocalAim=now+(changed?LobbyShowcaseRules.AimInterval:.5f);
        sentAimX=qx; sentAimY=qy;
        if (IsHost) ApplyAim(runner.LocalPlayer, qx, qy);
        else SendToHost(Aim, new[] { (byte)(qx + LobbyShowcaseRules.AimSteps), (byte)(qy + LobbyShowcaseRules.AimSteps) });
    }

    private void ApplyAim(PlayerRef player, int x, int y)
    {
        if (!CanManage || !IsLobbyPlayer(player) || !members.TryGetValue(player, out Member member) || !member.registered ||
            !LobbyShowcaseRules.ValidAim(x) || !LobbyShowcaseRules.ValidAim(y)) return;
        float now = Time.realtimeSinceStartup;
        if (nextAim.TryGetValue(player, out float allowed) && now < allowed) return;
        nextAim[player] = now + LobbyShowcaseRules.AimInterval * .8f;
        if (member.aimX == x && member.aimY == y) return;
        member.aimX = x; member.aimY = y; dirty = true;
    }

    private void ApplyPose(PlayerRef player, int action)
    {
        if (!CanManage || !LobbyShowcaseRules.ValidAction(action) || !IsLobbyPlayer(player) ||
            !members.TryGetValue(player, out Member member) || !member.registered) return;
        float now = Time.realtimeSinceStartup;
        var cooldowns=action==LobbyShowcaseRules.Fire?nextFirePose:nextPose;
        if(cooldowns.TryGetValue(player,out float next)&&now<next) return;
        // Slack for network jitter, so a held trigger's steady repeats are not dropped (the client sends at most every ActionInterval).
        cooldowns[player]=now+LobbyShowcaseRules.ActionInterval*.8f;
        member.poseAction = action;
        member.poseRevision++;
        if(action==LobbyShowcaseRules.Jump) member.jumpRevision++;
        if(action==LobbyShowcaseRules.Fire) member.fireRevision++;
        if(action==LobbyShowcaseRules.Cheer||LobbyShowcaseRules.IsEmote(action))
        {
            member.emote=action==LobbyShowcaseRules.Cheer?-1:action-LobbyShowcaseRules.EmoteBase;
            member.cheerRevision++;
        }
        if(action==LobbyShowcaseRules.Jump||action==LobbyShowcaseRules.Crouch) member.stanceRevision++;
        member.crouched = LobbyShowcaseRules.NextCrouch(member.crouched, action);
        dirty = true;
    }

    private void ApplyReady(PlayerRef player, bool value, int revision)
    {
        if (revision != settingsRevision || SettingsPending || NetworkSession.IsPartyTransitionPending(runner) || !IsHost || deploying || !IsLobbyPlayer(player) || !members.TryGetValue(player, out Member member) || !member.registered) return;
        if (member.ready == value) return;
        member.ready = value;
        AddSocial(member.actor, member.name, value ? "IS READY" : "IS NOT READY", value ? LobbySocialRules.ReadyOn : LobbySocialRules.ReadyOff);
        if (!value && !forced) CancelCountdown();
        dirty = true;
    }

    public bool CanDeploy(bool allowUnready)
    {
        if (!IsHost || deploying || pendingRemovals.Count > 0 || SettingsPending || NetworkSession.IsPartyTransitionPending(runner) || !runner.IsSceneAuthority || runner.IsSceneManagerBusy) return false;
        int people = 0, registered = 0, ready = 0;
        // Count authoritative active connections, not the cached display roster.
        PlayerRef host = runner.LocalPlayer;
        if (!host.IsRealPlayer) return false;
        people++;
        if (members.TryGetValue(host, out Member local) && local.registered)
        {
            registered++;
            if (local.ready) ready++;
        }
        foreach (PlayerRef player in runner.ActivePlayers)
        {
            if (player == host || !IsLobbyPlayer(player)) continue;
            people++;
            if (members.TryGetValue(player, out Member member) && member.registered)
            {
                registered++;
                if (member.ready) ready++;
            }
        }
        return LobbyRules.CanDeploy(people, registered, ready, allowUnready);
    }

    public void RequestStart()
    {
        if (!CanManage || !CanDeploy(true) || MenuDialog.IsOpen) return;
        // Deploying is the host's ready: the lobby shows the host no separate ready toggle. Check the
        // others as if the host were ready, and mark it ready only when a countdown really starts.
        bool hasSelf = members.TryGetValue(runner.LocalPlayer, out Member self) && self.registered;
        bool wasReady = hasSelf && self.ready;
        if (hasSelf) self.ready = true;
        bool othersReady = CanDeploy(false);
        if (hasSelf) self.ready = wasReady;
        if (othersReady) DeployAsHost(false);
        else MenuDialog.Open("Deploy before everyone is ready?", "Everyone will load the selected map. Players still connecting must finish joining first.",
            "DEPLOY", UITheme.ButtonStyle.Primary, () => DeployAsHost(true), "WAIT");
    }

    private void DeployAsHost(bool allowUnready)
    {
        if (!CanManage || runner == null) return;
        ApplyReady(runner.LocalPlayer, true, settingsRevision);
        BeginCountdown(allowUnready);
    }

    private void BeginCountdown(bool allowUnready)
    {
        if (!CanManage || !CanDeploy(allowUnready)) return;
        forced = allowUnready;
        countdownSerial++;
        countdownUntil = Time.realtimeSinceStartup + CountdownSeconds;
        dirty = true;
        Publish();
    }

    public void CancelCountdown()
    {
        if (!IsHost || deploying || countdownUntil < 0f) return;
        countdownUntil = -1f;
        forced = false;
        dirty = true;
    }

    // Only the host can apply a complete, validated draft. Keep the room kind and capacity
    // fixed; the existing session property budget is ten. Both PvP limits are written with
    // the inactive one zeroed, avoiding reliance on Photon deleting omitted properties.
    public bool ApplySetup(LobbyMatchSetup draft, LobbyMatchSetup expected = null)
    {
        if (!CanManage || draft == null || hostSetup == null || draft.coop != hostSetup.coop ||
            (expected != null && !hostSetup.Same(expected))) return false;
        LobbyMatchSetup next = draft.Copy();
        if (!next.Validate(Capacity)) return false;
        if (next.Same(hostSetup)) return true;
        var current = NetworkSession.MatchProperties(runner);
        if (current == null) return false;
        var properties = new Dictionary<string, SessionProperty>();
        foreach (var p in current) properties[p.Key] = p.Value;
        next.Write(properties);
        if (properties.Count > 10) { Debug.LogError("Lobby settings exceed session property budget."); return false; }
        hostSetup = next;
        settingsRevision++;
        settingsDeadline = Time.realtimeSinceStartup + 8f;
        settingsNotice = "";
        AddSocial(-1, "HOST", "UPDATED MATCH RULES", LobbySocialRules.System);
        foreach (Member member in members.Values)
        {
            member.ready = false;
            // Preferences are retained across mode switches; only team modes use them.
        }
        CancelCountdown();
        NetworkSession.UpdateMatchProperties(runner, properties);
        dirty = true;
        Publish();
        return true;
    }

    public int LocalTeamPreference
    {
        get
        {
            foreach (Member member in roster.members)
                if (member.actor == LocalActor) return member.teamPreference;
            return -1;
        }
    }

    public void RequestTeam(int preference)
    {
        if (!CanEditPersonal || Setup == null || !LobbySetupRules.IsTeamMode(Setup.mode) ||
            !LobbySetupRules.ValidTeam(preference) || Time.realtimeSinceStartup < nextTeamRequest) return;
        nextTeamRequest = Time.realtimeSinceStartup + .4f;
        if (IsHost) ApplyTeam(runner.LocalPlayer, preference, settingsRevision);
        else
        {
            int rev = roster.settingsRevision;
            SendToHost(Team, new[] { (byte)(preference + 1), (byte)rev, (byte)(rev >> 8), (byte)(rev >> 16), (byte)(rev >> 24) });
        }
    }

    private void ApplyTeam(PlayerRef player, int preference, int revision)
    {
        if (!CanManage || revision != settingsRevision || hostSetup == null || !LobbySetupRules.IsTeamMode(hostSetup.mode) ||
            !LobbySetupRules.ValidTeam(preference) || !IsLobbyPlayer(player) ||
            !members.TryGetValue(player, out Member member) || !member.registered || member.teamPreference == preference) return;
        float now = Time.realtimeSinceStartup;
        if (nextTeam.TryGetValue(player, out float allowedAt) && now < allowedAt) return;
        nextTeam[player] = now + .4f;
        member.teamPreference = preference;
        // Other automatic assignments may move as well, so everybody reconfirms.
        settingsRevision++;
        foreach (Member entry in members.Values) entry.ready = false;
        dirty = true;
        Publish();
    }

    private List<Member> AssignTeams()
    {
        var entries = new List<Member>(members.Values);
        entries.Sort((a, b) => a.actor.CompareTo(b.actor));
        bool teams = hostSetup != null && LobbySetupRules.IsTeamMode(hostSetup.mode);
        if (!teams)
        {
            foreach (Member member in entries) member.team = -1;
            return entries;
        }
        var preferences = new int[entries.Count];
        for (int i = 0; i < entries.Count; i++) preferences[i] = entries[i].teamPreference;
        int[] assigned = LobbySetupRules.AssignTeams(preferences);
        for (int i = 0; i < entries.Count; i++) entries[i].team = assigned[i];
        return entries;
    }

    private int TargetScene()
    {
        return hostSetup != null ? hostSetup.SceneIndex : -1;
    }

    private void Deploy()
    {
        if (!CanDeploy(forced)) { CancelCountdown(); return; }
        int scene = TargetScene();
        if (scene <= NetworkSession.MenuScene || scene >= SceneManager.sceneCountInBuildSettings ||
            scene == SceneUtility.GetBuildIndexByScenePath(ScenePath))
        {
            CancelCountdown();
            MenuDialog.Open("Map unavailable", "The selected map is not present in this build.", "CLOSE", UITheme.ButtonStyle.Primary, null, null);
            return;
        }

        var current = NetworkSession.MatchProperties(runner);
        if (current == null) { CancelCountdown(); return; }
        var properties = new Dictionary<string, SessionProperty>();
        foreach (var p in current) properties[p.Key] = p.Value;
        properties["lobby"] = LobbyRules.AfterVote(NetworkSession.LobbyFlags(runner));
        var teams = new Dictionary<int, byte>();
        foreach (Member member in AssignTeams()) if (member.team >= 0) teams[member.actor] = (byte)member.team;
        NetworkSession.StageLobbyTeams(runner, teams);
        NetworkSession.StageLobbyBots(runner, botSeed);
        deploying = true;
        Publish();
        LoadingScreen.Show("DEPLOYING SQUAD");
        LoadingScreen.SetMatch(runner);
        if (!NetworkSession.BeginPartyLoad(runner, scene, hostSetup, properties, RestoreAfterFailedDeployment))
            RestoreAfterFailedDeployment();
    }

    private void RestoreAfterFailedDeployment()
    {
        if (this == null || !IsHost || NetworkSession.LeavingOrMigrating) return;
        NetworkSession.ClearLobbyTeams();
        deploying = false;
        countdownUntil = -1f;
        forced = false;
        settingsRevision++;
        foreach (Member member in members.Values) member.ready = false;
        settingsNotice = "DEPLOYMENT FAILED / TRY AGAIN";
        noticeUntil = Time.realtimeSinceStartup + 8f;
        LoadingScreen.Hide();
        dirty = true;
        Publish();
    }

    public void TransitionSettled()
    {
        if (IsHost && !deploying) { dirty = true; Publish(); }
    }

    private void Publish()
    {
        if (!IsHost) return;
        if (botSeed == 0) botSeed = roster.botSeed != 0 ? roster.botSeed : UnityEngine.Random.Range(1, int.MaxValue);
        var entries = AssignTeams();
        entries.Sort((a, b) => a.host != b.host ? (a.host ? -1 : 1) : a.actor.CompareTo(b.actor));
        roster = new Roster
        {
            revision = ++revision, countdown = Countdown, countdownSerial = countdownSerial, countdownRemainingMs = countdownUntil<0f?0:Mathf.Clamp(Mathf.RoundToInt((countdownUntil-Time.realtimeSinceStartup)*1000f),0,3000), deploying = deploying, forced = forced,
            unlisted = LobbyRules.IsUnlisted(NetworkSession.LobbyFlags(runner)), members = entries.ToArray(),
            settings = hostSetup != null ? hostSetup.Copy() : null, settingsRevision = settingsRevision, settingsPending = SettingsPending || NetworkSession.IsPartyTransitionPending(runner), settingsNotice = settingsNotice,
            social = social.ToArray(), chat = wireChat.ToArray(), removedHashes = Manager.LobbyRemovedHashes(runner), botSeed = botSeed,
        };
        lastCountdown = roster.countdown;
        float now = Time.realtimeSinceStartup;
        // Up to ten roster updates a second, so aim reaches peers at its send rate; larger rooms keep five.
        nextPublish = now + (members.Count > 8 ? .2f : .1f);
        dirty = false;
        RememberLocalPreference();
        ObserveSocial();
        SendRoster(now);
        // An ordinary delta must not postpone the next full reconciliation heartbeat.
        nextHeartbeat = Mathf.Max(now + .2f, nextFull);
        if (ui != null) ui.RefreshNetwork();
    }

    private void SendToHost(int kind, byte[] data)
    {
        if (Active && !IsHost && data.Length <= MaxRequestBytes)
            runner.SendReliableDataToServer(ReliableKey.FromInts(Channel, kind, ++sequence, generation), data);
    }

    public void Receive(PlayerRef player, ReliableKey key, ReadOnlySpan<byte> data)
    {
        if (!Active) return;
        key.GetInts(out int channel, out int kind, out int serial, out int reserved);
        if (channel != Channel || serial <= 0 || data.Length == 0) return;
        // A joining client may see the old room properties until Photon updates them. Only
        // accept a new generation advertised by the actual room, never by a client request.
        if (!IsHost && kind == Snapshot && LobbyRules.IsNewerGeneration(reserved, generation) &&
            reserved == LobbyRules.Generation(NetworkSession.LobbyFlags(runner)))
        {
            generation = reserved;
            roster = new Roster();
            baseline = null;
            sentAimX = sentAimY = 0;
            clientRegistrationUntil = Time.realtimeSinceStartup + RegistrationTimeout + 15f;
            ResetSocialHistory();
            nextRegister = 0f;
        }
        if (reserved != generation) return;
        try
        {
            if (IsHost)
            {
                if (!player.IsRealPlayer || player == runner.LocalPlayer || !runner.IsPlayerCommitted(player) || data.Length > MaxRequestBytes) return;
                if (pendingRemovals.ContainsKey(player)) return;
                // Aim is an independent latest-value channel, so an aim update arriving before
                // a ready/registration packet cannot discard that important request.
                if (kind == Aim)
                {
                    if (data.Length != 2 || data[0] > 2 * LobbyShowcaseRules.AimSteps || data[1] > 2 * LobbyShowcaseRules.AimSteps ||
                        (lastAimSequence.TryGetValue(player, out int lastAim) && serial <= lastAim)) return;
                    lastAimSequence[player] = serial;
                    ApplyAim(player, data[0] - LobbyShowcaseRules.AimSteps, data[1] - LobbyShowcaseRules.AimSteps);
                    return;
                }
                if ((kind != Register && kind != Ready && kind != Pose && kind != Team && kind != Chat)) return;
                if (lastRequests.TryGetValue(player, out int previous) && serial <= previous) return;
                if (kind == Register)
                {
                    float now = Time.realtimeSinceStartup;
                    if (nextRegistration.TryGetValue(player, out float allowed) && now < allowed) return;
                    nextRegistration[player] = now + RegistrationInterval;
                    Registration registration = JsonUtility.FromJson<Registration>(Encoding.UTF8.GetString(data.ToArray()));
                    if (registration == null || registration.profile == null || registration.key <= 0) return;
                    lastRequests[player] = serial;
                    RegisterMember(player, registration);
                }
                else if ((kind == Ready || kind == Team) && data.Length == 5 &&
                    data[0] <= (kind == Ready ? 1 : 2))
                {
                    lastRequests[player] = serial;
                    int rev = data[1] | data[2] << 8 | data[3] << 16 | data[4] << 24;
                    if (kind == Ready) ApplyReady(player, data[0] == 1, rev);
                    else ApplyTeam(player, data[0] - 1, rev);
                }
                else if (kind == Chat)
                {
                    lastRequests[player] = serial;
                    ApplyChat(player, Encoding.UTF8.GetString(data.ToArray()));
                }
                else if (kind == Pose && data.Length == 1 && LobbyShowcaseRules.ValidAction(data[0]))
                {
                    lastRequests[player] = serial;
                    ApplyPose(player, data[0]);
                }
                return;
            }
            // In Fusion Host mode client reliable data arrives from the server, not other clients.
            if (kind == Removed && data.Length == 1)
            {
                Manager.MarkLobbyRemoved();
                NetworkSession.Leave();
                return;
            }
            if ((kind != Snapshot && kind != Delta) || data.Length > MaxSnapshotBytes) return;
            string json = Encoding.UTF8.GetString(data.ToArray());
            Roster next = kind == Snapshot ? JsonUtility.FromJson<Roster>(json) : ExpandDelta(JsonUtility.FromJson<RosterDelta>(json));
            if (next == null || next.members == null || next.members.Length > MaxMembers || next.revision <= roster.revision) return;
            foreach (Member member in next.members) if (member == null || member.connection <= 0 || !LobbyShowcaseRules.ValidAim(member.aimX) || !LobbyShowcaseRules.ValidAim(member.aimY)) return;
            if (!ValidSocial(next.social, LobbySocialRules.HistoryLimit, false) || !ValidSocial(next.chat, LobbySocialRules.WireChatLimit, true) ||
                next.removedHashes == null || next.removedHashes.Length > LobbySocialRules.MaxRemovedHashes) return;
            Manager.MergeLobbyRemovedHashes(runner, next.removedHashes);
            if (kind == Snapshot) baseline = next;
            receivedPayloadBytes += data.Length;
            if (kind == Snapshot) receivedFull++; else receivedDelta++;
            roster = next;
            NetworkSession.RememberBotSeed(runner, next.botSeed);
            if (next.deploying) NetworkSession.ExpectPartyTransition(runner);
            else NetworkSession.CancelPartyExpectation(runner);
            ObserveSocial();
            RememberLocalPreference();
            if (ui != null) ui.RefreshNetwork();
        }
        catch (ArgumentException)
        {
            // Malformed/oversized application messages never enter the roster.
        }
    }

    private void RememberLocalPreference()
    {
        foreach (Member entry in roster.members)
            if (entry.actor == LocalActor && entry.registered)
            { NetworkSession.RememberLobbyPreference(runner, entry.teamPreference); break; }
    }

    public void Suspend()
    {
        if (suspended) return;
        suspended = true;
        // The original menu drone is parented to the showcase. Return it before
        // deactivating this hierarchy: Unity rejects reparenting during deactivation.
        if (ui != null)
        {
            ui.ReleaseStage();
            ui.gameObject.SetActive(false);
        }
    }

    private void OnDestroy()
    {
        LogTraffic();
        GameSettings.HatChanged -= ProfileChanged;
        GameSettings.FaceChanged -= ProfileChanged;
        GameSettings.GunFinishChanged -= ProfileChanged;
        GameSettings.DroneSkinChanged -= ProfileChanged;
        GameSettings.HandStyleChanged -= ProfileChanged;
        Friends.Changed -= FriendsChanged;
        if (Current == this) Current = null;
    }
}

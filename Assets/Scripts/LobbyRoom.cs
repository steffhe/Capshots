using System;
using System.Collections.Generic;
using System.Text;
using Fusion;
using Fusion.Sockets;
using UnityEngine;
using UnityEngine.SceneManagement;

// Standalone social room. The Fusion runner stays alive when the host deploys the squad.
// Reliable messages carry only lobby data; the host derives every actor from the connection.
// No gameplay NetworkBehaviour, physics, AI, match statistics or progression are created here.
public sealed class LobbyRoom : MonoBehaviour
{
    public const string ScenePath = "Assets/Scenes/Match Lobby.unity";
    private const int Channel = 0x4341504C, Register = 1, Ready = 2, Snapshot = 3, Pose = 4;
    private const int MaxRequestBytes = 512, MaxSnapshotBytes = 8192, MaxMembers = 16;
    private const float CountdownSeconds = 3f;

    [Serializable]
    public sealed class Member
    {
        public int actor;
        public string name;
        public int level, hat, face;
        public bool registered, ready, host;
        // Presentation only. Never consumed by the gameplay Manager.
        public int poseRevision, poseAction;
        public bool crouched;
    }

    [Serializable]
    public sealed class Roster
    {
        public int revision;
        public int countdown = -1;
        public bool deploying, forced, unlisted;
        public Member[] members = Array.Empty<Member>();
    }

    public static LobbyRoom Current { get; private set; }
    public static bool IsScene => SceneManager.GetActiveScene().path == ScenePath;
    private NetworkRunner runner;
    private LobbyRoomUI ui;
    private readonly Dictionary<PlayerRef, Member> members = new Dictionary<PlayerRef, Member>();
    private readonly List<PlayerRef> removed = new List<PlayerRef>();
    private readonly Dictionary<PlayerRef, int> lastRequests = new Dictionary<PlayerRef, int>();
    private readonly Dictionary<PlayerRef, float> nextPose = new Dictionary<PlayerRef, float>();
    private float nextLocalPose;
    private Roster roster = new Roster();
    private bool suspended, deploying, forced, dirty = true;
    private float countdownUntil = -1f, nextPoll, nextRegister, nextReadyRequest, nextHeartbeat, nextPublish;
    private int revision, sequence, lastCountdown = -1;
    public bool Owns(NetworkRunner source) => runner == source && !suspended;
    public bool IsHost => runner != null && runner.IsRunning && runner.IsServer && !suspended;
    public bool CanManage => IsHost && !deploying && countdownUntil < 0f;
    public bool Active => runner != null && runner.IsRunning && !suspended && !deploying;
    public int LocalActor => runner != null && runner.LocalPlayer.IsRealPlayer ? runner.LocalPlayer.PlayerId : -1;
    public Roster State => roster;
    public int Capacity => runner != null && runner.SessionInfo.IsValid ? Mathf.Clamp(runner.SessionInfo.MaxPlayers, 1, MaxMembers) : MaxMembers;

    public static void Enter(NetworkRunner source)
    {
        if (!IsScene || source == null || !source.IsRunning || !source.SessionInfo.IsValid) return;
        if (Current != null && Current.Owns(source)) return;
        if (Current != null)
        {
            Current.Suspend();
            Destroy(Current.gameObject);
        }
        var go = new GameObject("Standalone Match Lobby");
        Current = go.AddComponent<LobbyRoom>();
        Current.Initialize(source);
    }

    private void Initialize(NetworkRunner source)
    {
        runner = source;
        NetworkSession.RememberRoom(source);
        roster.unlisted = LobbyRules.IsUnlisted(NetworkSession.LobbyFlags(source));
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
                copy["lobby"] = LobbyRules.EnterDedicated(NetworkSession.LobbyFlags(runner));
                copy[NetworkSession.BrowserHostProperty] = NetworkSession.BrowserHostValue;
                NetworkSession.UpdateMatchProperties(runner, copy);
            }
            NetworkSession.SetOpen(runner, true);
            PollMembers();
            RegisterLocal();
        }
        ui = gameObject.AddComponent<LobbyRoomUI>();
        ui.Build(this);
        MenuAudio.Create();
        LoadingScreen.Hide(.15f);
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
        };
    }

    private void RegisterLocal()
    {
        if (!runner.LocalPlayer.IsRealPlayer) return;
        Member profile = LocalProfile();
        if (IsHost) ApplyRegistration(runner.LocalPlayer, profile);
        else SendToHost(Register, Encoding.UTF8.GetBytes(JsonUtility.ToJson(profile)));
    }

    private void Update()
    {
        if (suspended || runner == null || !runner.IsRunning || !IsScene || deploying) return;
        float now = Time.realtimeSinceStartup;
        if (!MenuDialog.IsOpen && GameInput.Pressed(GameInput.Ready)) ToggleReady();
        if (IsHost)
        {
            if (now >= nextPoll)
            {
                nextPoll = now + .2f;
                PollMembers();
                if (runner.LocalPlayer.IsRealPlayer && members.TryGetValue(runner.LocalPlayer, out Member local) && !local.registered)
                    RegisterLocal();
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
        else if (!LocalRegistered && now >= nextRegister)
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
            if (!runner.IsPlayerCommitted(p.Key)) removed.Add(p.Key);
        bool changed = removed.Count > 0;
        foreach (PlayerRef p in removed)
        {
            members.Remove(p);
            lastRequests.Remove(p);
            nextPose.Remove(p);
        }
        foreach (PlayerRef p in runner.ActivePlayers)
        {
            if (!p.IsRealPlayer || !runner.IsPlayerCommitted(p) || members.ContainsKey(p) || members.Count >= MaxMembers) continue;
            members.Add(p, new Member { actor = p.PlayerId, name = "CONNECTING", host = p == runner.LocalPlayer });
            changed = true;
        }
        if (changed)
        {
            // Membership changes invalidate a countdown, including an explicitly forced start.
            CancelCountdown();
            dirty = true;
        }
    }

    private void ApplyRegistration(PlayerRef player, Member request)
    {
        if (!IsHost || deploying || request == null || !player.IsRealPlayer || !runner.IsPlayerCommitted(player)) return;
        if (!members.TryGetValue(player, out Member member))
        {
            if (members.Count >= MaxMembers) return;
            member = new Member { actor = player.PlayerId, host = player == runner.LocalPlayer };
            members.Add(player, member);
            CancelCountdown();
        }
        string name = TextRules.CleanName(request.name);
        member.name = string.IsNullOrEmpty(name) ? "PLAYER" : name;
        member.level = Mathf.Clamp(request.level, 0, 100000);
        member.hat = Hats.IsValid(request.hat) ? request.hat : Hats.Cap;
        member.face = Faces.IsValid(request.face) ? request.face : Faces.Classic;
        member.registered = true;
        dirty = true;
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
        if (!Active || roster.deploying || !LocalRegistered || Time.realtimeSinceStartup < nextReadyRequest) return;
        nextReadyRequest = Time.realtimeSinceStartup + .3f;
        bool value = !LocalReady;
        if (IsHost) ApplyReady(runner.LocalPlayer, value);
        else SendToHost(Ready, new[] { value ? (byte)1 : (byte)0 });
    }

    // A bounded, host-validated cosmetic action. No hit detection, projectiles or XP.
    public void RequestPose(int action)
    {
        if (!Active || roster.deploying || roster.countdown >= 0 || !LocalRegistered ||
            !LobbyShowcaseRules.ValidAction(action) || Time.realtimeSinceStartup < nextLocalPose) return;
        nextLocalPose = Time.realtimeSinceStartup + LobbyShowcaseRules.ActionInterval;
        if (IsHost) ApplyPose(runner.LocalPlayer, action);
        else SendToHost(Pose, new[] { (byte)action });
    }

    private void ApplyPose(PlayerRef player, int action)
    {
        if (!CanManage || !LobbyShowcaseRules.ValidAction(action) || !runner.IsPlayerCommitted(player) ||
            !members.TryGetValue(player, out Member member) || !member.registered) return;
        float now = Time.realtimeSinceStartup;
        if (nextPose.TryGetValue(player, out float next) && now < next) return;
        nextPose[player] = now + LobbyShowcaseRules.ActionInterval;
        member.poseAction = action;
        member.poseRevision++;
        member.crouched = LobbyShowcaseRules.NextCrouch(member.crouched, action);
        dirty = true;
    }

    private void ApplyReady(PlayerRef player, bool value)
    {
        if (!IsHost || deploying || !runner.IsPlayerCommitted(player) || !members.TryGetValue(player, out Member member) || !member.registered) return;
        if (member.ready == value) return;
        member.ready = value;
        if (!value && !forced) CancelCountdown();
        dirty = true;
    }

    public bool CanDeploy(bool allowUnready)
    {
        if (!IsHost || deploying || !runner.IsSceneAuthority || runner.IsSceneManagerBusy) return false;
        int people = 0, registered = 0, ready = 0;
        // Count authoritative active connections, not the cached display roster.
        foreach (PlayerRef player in runner.ActivePlayers)
        {
            if (!player.IsRealPlayer) continue;
            people++;
            if (runner.IsPlayerCommitted(player) && members.TryGetValue(player, out Member member) && member.registered)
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
        if (CanDeploy(false)) BeginCountdown(false);
        else MenuDialog.Open("Deploy before everyone is ready?", "Everyone will load the selected map. Players still connecting must finish joining first.",
            "DEPLOY", UITheme.ButtonStyle.Primary, () => BeginCountdown(true), "WAIT");
    }

    private void BeginCountdown(bool allowUnready)
    {
        if (!CanManage || !CanDeploy(allowUnready)) return;
        forced = allowUnready;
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

    private int TargetScene()
    {
        var properties = NetworkSession.MatchProperties(runner);
        if (properties == null) return -1;
        bool coop = properties.TryGetValue("mode", out SessionProperty mode) && (int)mode == (int)MatchMode.Outbreak;
        if (coop) return Launcher.CoopSceneForName(NetworkSession.MapName(properties));
        if (!properties.TryGetValue("map", out SessionProperty map)) return -1;
        int index = (int)map;
        var maps = Launcher.Maps;
        if (maps == null || index < 0 || index >= maps.Length || !maps[index].enabled) return -1;
        return maps[index].scene;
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
        deploying = true;
        Publish();
        NetworkSession.SetOpen(runner, false);
        NetworkSession.UpdateMatchProperties(runner, properties);
        LoadingScreen.Show("DEPLOYING SQUAD");
        LoadingScreen.SetMatch(runner);
        try
        {
            runner.LoadScene(SceneRef.FromIndex(scene), LoadSceneMode.Single);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            deploying = false;
            countdownUntil = -1f;
            forced = false;
            properties["lobby"] = LobbyRules.EnterDedicated((int)properties["lobby"]);
            NetworkSession.UpdateMatchProperties(runner, properties);
            NetworkSession.SetOpen(runner, true);
            LoadingScreen.Hide();
            dirty = true;
            Publish();
        }
    }

    private void Publish()
    {
        if (!IsHost) return;
        var entries = new List<Member>(members.Values);
        entries.Sort((a, b) => a.host != b.host ? (a.host ? -1 : 1) : a.actor.CompareTo(b.actor));
        roster = new Roster
        {
            revision = ++revision, countdown = Countdown, deploying = deploying, forced = forced,
            unlisted = LobbyRules.IsUnlisted(NetworkSession.LobbyFlags(runner)), members = entries.ToArray(),
        };
        lastCountdown = roster.countdown;
        float now = Time.realtimeSinceStartup;
        nextPublish = now + .2f;
        nextHeartbeat = now + 2f;
        dirty = false;
        byte[] data = Encoding.UTF8.GetBytes(JsonUtility.ToJson(roster));
        var key = ReliableKey.FromInts(Channel, Snapshot, ++sequence, 0);
        foreach (PlayerRef p in members.Keys)
            if (p != runner.LocalPlayer && runner.IsPlayerCommitted(p))
                runner.SendReliableDataToPlayer(p, key, data);
        if (ui != null) ui.Refresh();
    }

    private void SendToHost(int kind, byte[] data)
    {
        if (Active && !IsHost && data.Length <= MaxRequestBytes)
            runner.SendReliableDataToServer(ReliableKey.FromInts(Channel, kind, ++sequence, 0), data);
    }

    public void Receive(PlayerRef player, ReliableKey key, ReadOnlySpan<byte> data)
    {
        if (!Active) return;
        key.GetInts(out int channel, out int kind, out int serial, out int reserved);
        if (channel != Channel || reserved != 0 || serial <= 0 || data.Length == 0) return;
        try
        {
            if (IsHost)
            {
                if (!player.IsRealPlayer || player == runner.LocalPlayer || !runner.IsPlayerCommitted(player) || data.Length > MaxRequestBytes) return;
                if (kind != Register && kind != Ready && kind != Pose) return;
                if (lastRequests.TryGetValue(player, out int previous) && serial <= previous) return;
                if (kind == Register)
                {
                    Member profile = JsonUtility.FromJson<Member>(Encoding.UTF8.GetString(data.ToArray()));
                    if (profile == null) return;
                    lastRequests[player] = serial;
                    ApplyRegistration(player, profile);
                }
                else if (data.Length == 1 && data[0] <= 1)
                {
                    lastRequests[player] = serial;
                    if (kind == Ready) ApplyReady(player, data[0] == 1);
                    else if (kind == Pose) ApplyPose(player, data[0]);
                }
                else if (kind == Pose && data.Length == 1 && LobbyShowcaseRules.ValidAction(data[0]))
                {
                    lastRequests[player] = serial;
                    ApplyPose(player, data[0]);
                }
                return;
            }
            // In Fusion Host mode client reliable data arrives from the server, not other clients.
            if (kind != Snapshot || data.Length > MaxSnapshotBytes) return;
            Roster next = JsonUtility.FromJson<Roster>(Encoding.UTF8.GetString(data.ToArray()));
            if (next == null || next.members == null || next.members.Length > MaxMembers || next.revision <= roster.revision) return;
            foreach (Member member in next.members) if (member == null) return;
            roster = next;
            if (ui != null) ui.Refresh();
        }
        catch (ArgumentException)
        {
            // Malformed/oversized application messages never enter the roster.
        }
    }

    public void Suspend()
    {
        suspended = true;
        if (ui != null) ui.gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        if (Current == this) Current = null;
    }
}

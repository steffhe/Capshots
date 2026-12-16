using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Fusion;
using Unity.Services.Authentication;
using Unity.Services.Friends;
using Unity.Services.Friends.Exceptions;
using Unity.Services.Friends.Models;
using UnityEngine;
using UnityEngine.Scripting;

// Friends and presence with the Unity Gaming Services Friends service, on the player's UGS account
// (CloudProfile signs in, as a guest or an account). Runs on every client, outside the network
// simulation; nothing here touches match state. Once signed in it sets the account's Unity player
// name from the game name (Unity adds "#1234": that is the friend tag others add), loads the friends
// list and keeps the player's presence up to date: what they are doing (menu, squad lobby, match,
// offline practice) with the room code, region and build of their room, so friends can join it, and
// their player card facts and looks (FriendsMenu's CARD)
// (FriendsMenu, Launcher.JoinFriend). Presence is republished when it changes and as a heartbeat, and
// the list is refetched now and then in case live notifications (experimental in the browser build)
// don't arrive; a new incoming request plays a soft blip. Without a Unity Cloud project with Friends enabled, or offline, Available stays false.
public class Friends : MonoBehaviour
{
    // The presence activity, sent to every friend as JSON. Short field names; add fields, never repurpose.
    [Preserve, Serializable]
    public class Activity
    {
        public int s;       // FriendRules.Status*
        public string c;    // room code
        public string r;    // Photon region
        public string v;    // build (Application.version); Photon only matches equal versions
        public string m;    // mode name
        public string map;  // map name
        public int n, x;    // players, max players
        public bool o;      // open to joins
        public string p;    // player card facts (PlayerCardRules)
        public int l, h, f; // level, worn cap and face, for the player card

        [Preserve] public Activity() { }

        public bool SameAs(Activity a) => a != null && s == a.s && c == a.c && r == a.r && v == a.v && m == a.m && map == a.map && n == a.n && x == a.x && o == a.o && p == a.p && l == a.l && h == a.h && f == a.f;
    }

    // A friend as the menu shows them
    public class Entry
    {
        public string Id, Tag, Name;
        public bool Online, CanJoin;
        public string Status;
        public Activity Activity;
    }

    public static bool Available { get; private set; }
    // "Name#1234", or empty until known
    public static string MyTag { get; private set; } = "";
    public static readonly List<Entry> FriendList = new List<Entry>();
    public static readonly List<Entry> Incoming = new List<Entry>();
    public static readonly List<Entry> Outgoing = new List<Entry>();
    public static int OnlineCount { get; private set; }
    // The lists, the tag or availability changed
    public static event Action Changed;
    // FriendsMenu open: refresh more often
    public static bool Watching;

    private static Friends instance;
    private bool busy;
    private string playerId, namedAs;
    private Activity published;
    private float nextPublish, nextHeartbeat, nextRefresh, nextRetry, nextPoll, nextName;
    private static string shown;
    // Incoming requests already known (null until the first list after signing in), for the new-request blip
    private static HashSet<string> knownIncoming;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        if (instance != null) return;
        GameObject go = new GameObject("Friends");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<Friends>();
    }

    private void Update()
    {
        if (busy) return;
        float now = Time.unscaledTime;
        if (!CloudProfile.SignedIn)
        {
            if (Available) SetAvailable(false);
            return;
        }
        string id = AuthenticationService.Instance.PlayerId;
        if (!Available || id != playerId)
        {
            if (now >= nextRetry) _ = StartUp(id);
            return;
        }
        if (now >= nextRefresh)
        {
            nextRefresh = now + (Watching ? FriendRules.RefreshOpen : FriendRules.RefreshClosed);
            _ = Run(() => FriendsService.Instance.ForceRelationshipsRefreshAsync());
            return;
        }
        if (now < nextPoll) return;
        nextPoll = now + 1f;
        if (Launcher.myProfile != null && FriendRules.TagName(Launcher.myProfile.username) != namedAs && now >= nextName)
        {
            // A rejected name isn't retried for a while, so it can't use up the rate limit
            nextName = now + 300f;
            _ = Run(UpdateName);
            return;
        }
        Activity current = Current();
        bool changed = !current.SameAs(published);
        if ((changed && now >= nextPublish) || now >= nextHeartbeat)
        {
            nextPublish = now + FriendRules.PublishInterval;
            nextHeartbeat = now + FriendRules.HeartbeatInterval;
            _ = Run(async () =>
            {
                await FriendsService.Instance.SetPresenceAsync(Availability.Online, current);
                // Only once it's out: a failed publish is tried again at the next interval
                published = current;
            });
        }
    }

    private async Task StartUp(string id)
    {
        busy = true;
        try
        {
            await FriendsService.Instance.InitializeAsync();
            if (playerId != null && id != playerId) await FriendsService.Instance.ForceRelationshipsRefreshAsync();
            playerId = id;
            Subscribe();
            try { await UpdateName(); }
            catch (Exception e) { Debug.LogWarning("Friends: couldn't set the player name: " + e.Message); }
            published = null;
            nextHeartbeat = 0f;
            nextRefresh = Time.unscaledTime + FriendRules.RefreshClosed;
            SetAvailable(true);
        }
        catch (Exception e)
        {
            Debug.LogWarning("Friends unavailable: " + e.Message);
            nextRetry = Time.unscaledTime + 60f;
        }
        finally
        {
            busy = false;
        }
    }

    private bool subscribed;
    private void Subscribe()
    {
        if (subscribed) return;
        subscribed = true;
        IFriendsService service = FriendsService.Instance;
        service.RelationshipAdded += _ => Rebuild();
        service.RelationshipDeleted += _ => Rebuild();
        service.PresenceUpdated += _ => Rebuild();
    }

    private async Task UpdateName()
    {
        string wanted = FriendRules.TagName(Launcher.myProfile != null ? Launcher.myProfile.username : "");
        string current = AuthenticationService.Instance.PlayerName;
        if (string.IsNullOrEmpty(current) || FriendRules.DisplayName(current).Replace(' ', '_') != wanted)
            current = await AuthenticationService.Instance.UpdatePlayerNameAsync(wanted);
        namedAs = wanted;
        MyTag = current ?? "";
        Changed?.Invoke();
    }

    // Runs a Friends call, then rebuilds the lists; a failure is logged and tried again later
    private async Task Run(Func<Task> call)
    {
        busy = true;
        try { await call(); }
        catch (Exception e) { Debug.LogWarning("Friends: " + e.Message); }
        finally { busy = false; }
        Rebuild();
    }

    private static void SetAvailable(bool available)
    {
        Available = available;
        if (!available)
        {
            FriendList.Clear();
            Incoming.Clear();
            Outgoing.Clear();
            OnlineCount = 0;
            MyTag = "";
            shown = null;
            knownIncoming = null;
            Changed?.Invoke();
        }
        else Rebuild();
    }

    // What this player is doing now
    private static Activity Current()
    {
        Activity a = new Activity { v = Application.version, s = FriendRules.StatusMenu, h = GameSettings.Hat, f = GameSettings.Face };
        ProfileData profile = Launcher.myProfile;
        if (profile != null)
        {
            a.l = profile.level;
            a.p = PlayerCardRules.Clean(PlayerCardRules.FromProfile(profile, MyTag));
        }
        NetworkRunner r = NetworkSession.Runner;
        if (NetworkSession.IsPractice(r))
        {
            a.s = FriendRules.StatusOffline;
            return a;
        }
        string code = NetworkSession.RoomCode;
        if (code == null) return a;
        // An unlisted room is invite only: friends see where they are, but get no code to join with
        bool unlisted = LobbyRules.IsUnlisted(NetworkSession.LobbyFlags(r));
        a.s = LobbyRoom.IsScene ? FriendRules.StatusLobby : FriendRules.StatusMatch;
        a.c = unlisted ? null : code;
        a.r = r.SessionInfo.Region;
        a.n = r.SessionInfo.PlayerCount;
        a.x = r.SessionInfo.MaxPlayers;
        a.o = r.SessionInfo.IsOpen && !unlisted;
        if (a.s == FriendRules.StatusMatch)
        {
            IReadOnlyDictionary<string, SessionProperty> properties = NetworkSession.MatchProperties(r);
            if (properties != null && properties.TryGetValue("mode", out SessionProperty mode)) a.m = LoadingScreen.ModeName((int)mode);
            a.map = NetworkSession.MapName(properties);
        }
        return a;
    }

    private static void Rebuild()
    {
        if (!Available) return;
        IFriendsService service = FriendsService.Instance;
        DateTime now = DateTime.UtcNow;
        FriendList.Clear();
        Incoming.Clear();
        Outgoing.Clear();
        OnlineCount = 0;
        foreach (Relationship rel in service.Friends)
        {
            Entry e = Make(rel.Member, now);
            FriendList.Add(e);
            if (e.Online) OnlineCount++;
        }
        foreach (Relationship rel in service.IncomingFriendRequests) Incoming.Add(Make(rel.Member, now));
        bool newRequest = false;
        if (knownIncoming != null) foreach (Entry e in Incoming) newRequest |= !knownIncoming.Contains(e.Id);
        knownIncoming = new HashSet<string>();
        foreach (Entry e in Incoming) knownIncoming.Add(e.Id);
        if (newRequest) GameSfx.Play2D(GameSfx.Join, 0.024f);
        foreach (Relationship rel in service.OutgoingFriendRequests) Outgoing.Add(Make(rel.Member, now));
        // Joinable first, then online, then by name
        FriendList.Sort((a, b) => a.CanJoin != b.CanJoin ? (a.CanJoin ? -1 : 1) : a.Online != b.Online ? (a.Online ? -1 : 1) : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        // Only a real change rebuilds the open list, so a refresh doesn't pull a button from under the pointer
        System.Text.StringBuilder key = new System.Text.StringBuilder(MyTag);
        foreach (List<Entry> group in new[] { FriendList, Incoming, Outgoing })
        {
            key.Append('|');
            foreach (Entry e in group) key.Append(e.Id).Append(e.Name).Append(e.Status).Append(e.CanJoin).Append(';');
        }
        if (key.ToString() == shown) return;
        shown = key.ToString();
        Changed?.Invoke();
    }

    private static Entry Make(Member member, DateTime now)
    {
        Entry e = new Entry { Id = member?.Id, Tag = member?.Profile?.Name ?? "" };
        e.Name = TextRules.CleanName(FriendRules.DisplayName(e.Tag));
        Presence presence = member?.Presence;
        DateTime seen = presence != null ? presence.LastSeen : default;
        if (seen != default && seen.Kind == DateTimeKind.Local) seen = seen.ToUniversalTime();
        e.Online = presence != null && FriendRules.IsOnline(presence.Availability == Availability.Online || presence.Availability == Availability.Busy || presence.Availability == Availability.Away, seen, now);
        try { e.Activity = presence?.GetActivity<Activity>(); }
        catch (Exception) { e.Activity = null; }
        Activity a = e.Activity ?? new Activity();
        bool sameVersion = string.Equals(a.v ?? "", Application.version ?? "", StringComparison.Ordinal);
        e.CanJoin = FriendRules.CanJoin(e.Online, a.s, a.c, a.v, Application.version, a.o, a.n, a.x) && RoomCodes.IsValid(a.c);
        e.Status = FriendRules.StatusText(e.Online, a.s, a.m, a.map, a.n, a.x, sameVersion, seen, now);
        return e;
    }

    #region Actions (FriendsMenu)

    // Sends a friend request to a tag (accepts theirs if they already sent one). done gets null or a problem.
    public static void Add(string typed, Action<string> done)
    {
        string tag = FriendRules.NormalizeTag(typed);
        if (tag == null) { done("Friend tags look like NAME#1234."); return; }
        if (string.Equals(tag, MyTag, StringComparison.OrdinalIgnoreCase)) { done("That's your own tag."); return; }
        Call("request", () => FriendsService.Instance.AddFriendByNameAsync(tag), done);
    }

    public static void Accept(Entry e, Action<string> done) => Call("accept", () => FriendsService.Instance.AddFriendAsync(e.Id), done);
    public static void Decline(Entry e, Action<string> done) => Call("decline", () => FriendsService.Instance.DeleteIncomingFriendRequestAsync(e.Id), done);
    public static void Cancel(Entry e, Action<string> done) => Call("cancel", () => FriendsService.Instance.DeleteOutgoingFriendRequestAsync(e.Id), done);
    public static void Remove(Entry e, Action<string> done) => Call("remove", () => FriendsService.Instance.DeleteFriendAsync(e.Id), done);

    // Refetch now (the friends list was opened)
    public static void Refresh()
    {
        if (instance != null && Available && !instance.busy) instance.nextRefresh = 0f;
    }

    private static async void Call(string action, Func<Task> call, Action<string> done)
    {
        if (!Available) { done("Friends aren't available right now."); return; }
        string problem = null;
        try { await call(); }
        catch (FriendsServiceException e) { problem = Problem(e); }
        catch (Exception e) { Debug.LogWarning("Friends: " + e.Message); problem = "Couldn't reach the friends service. Try again in a moment."; }
        Telemetry.Friend(action, problem == null);
        Rebuild();
        done?.Invoke(problem);
    }

    private static string Problem(FriendsServiceException e)
    {
        switch (e.ErrorCode)
        {
            case FriendsErrorCode.RelationshipAlreadyExists:
            case FriendsErrorCode.FriendshipAlreadyExists: return "You're already friends, or a request is waiting.";
            case FriendsErrorCode.UserTargetingSelf: return "That's your own tag.";
            case FriendsErrorCode.ActionUnauthorizedWhenBlocked: return "That player can't be added.";
            case FriendsErrorCode.InvalidCreateTooManyMembers: return "The friends list is full.";
            case FriendsErrorCode.ProjectNotEnabled: return "Friends aren't enabled for this game yet.";
        }
        if (e.StatusCode == System.Net.HttpStatusCode.NotFound) return "No player with that tag. Check the name and number.";
        Debug.LogWarning($"Friends: {e.ErrorCode} {e.Message}");
        return "Couldn't do that right now. Try again in a moment.";
    }

    #endregion

    // Before signing out (CloudProfile): this account stops showing as online to its friends
    public static async Task GoOffline()
    {
        if (!Available) return;
        try { await FriendsService.Instance.SetPresenceAvailabilityAsync(Availability.Offline); }
        catch (Exception e) { Debug.LogWarning("Friends: " + e.Message); }
        // Not back online as the old player while the sign-out finishes
        if (instance != null) instance.nextRetry = Time.unscaledTime + 10f;
        SetAvailable(false);
    }

    private void OnApplicationQuit()
    {
        if (Available) _ = FriendsService.Instance.SetPresenceAvailabilityAsync(Availability.Offline);
    }
}

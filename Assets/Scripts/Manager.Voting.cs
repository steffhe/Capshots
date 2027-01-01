using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Fusion;

// Voting for the next map. When the match ends the host picks the choices (this map first, to play
// again, then others at random), everyone votes with a key or a click during the replays and awards or
// on the results screen, and when the results time is up (or shortly after every human has voted) the
// host loads the winner for the whole session: same room, same settings, same people and bots. Private
// rooms do the same; their host can also go at once, play the map again or take everyone back to the
// lobby (Outbreak rooms, which have no vote, return there). Anyone can leave to the menu instead.
// Also the vote to skip the end-of-match cinematics: once a majority of the humans press Ready, the
// host moves the results forward and every machine cuts straight to them (MatchPacingRules).
public partial class Manager
{
    public const int VoteOptions = 3;
    // Host tick targets for the results screen and voting window.
    [Networked] private TickTimer FinishViewDeadline { get; set; }
    [Networked] private TickTimer ResultsOpen { get; set; }
    [Networked] private TickTimer ResultsDeadline { get; set; }

    // Open from the end of the match, so the choice can be made during the replays and awards
    private bool VoteIsOpen => VotingAvailable && State == GameState.Ending && !ResultsDeadline.ExpiredOrNotRunning(Runner);
    // Negative until the results open. From the opening itself: the deadline moves once everyone has voted.
    private float SinceResultsOpened => Object != null && Object.IsValid && ResultsOpen.TargetTick is int opened
        ? (Runner.Tick.Raw - opened) * Runner.DeltaTime : float.NegativeInfinity;
    private bool closingResults;
    private bool transitioningParty;
    private bool DedicatedParty => fromDedicatedLobby && !NetworkSession.IsPractice(Runner);
    // A private room goes on to the voted map by itself
    private bool PartyPlaysOn => DedicatedParty && VotingAvailable;
    private const float PartyResultsMinimum = 5f;

    // Host: every human has voted, so the vote closes shortly (shown on the vote heading)
    [Networked] private NetworkBool VotingDecided { get; set; }

    // The vote to skip the cinematics: the host's count and how many votes it needs, and whether it
    // passed (every machine then cuts to the results)
    [Networked] private byte SkipVotes { get; set; }
    [Networked] private byte SkipNeeded { get; set; }
    [Networked] private NetworkBool CinematicsSkipped { get; set; }
    private readonly HashSet<PlayerRef> skipVoters = new HashSet<PlayerRef>();
    private bool SkipRequested => Object != null && Object.IsValid && CinematicsSkipped;
    private bool SkipVoteOpen => Object != null && Object.IsValid && State == GameState.Ending && !CinematicsSkipped &&
        ResultsOpen.IsRunning && (ResultsOpen.RemainingTime(Runner) ?? 0f) > MatchPacingRules.SkipLeadSeconds;

    private void ScheduleResults()
    {
        float replay = HasFinalReplay ? lastKillReplay.EndReplayLength(false) : 0f;
        float awards = AwardCards > 0 ? AwardStage.Duration(AwardCards) + AwardsFadeIn + CutFadeTime : 0f;
        float finishView = HighlightRules.FinishSeconds(FinalPlayDuration, HighlightDuration, replay, BestPlayIntroDuration + BestPlaySeconds, BannerTime);
        FinishViewDeadline = TickTimer.CreateFromSeconds(Runner, finishView);
        float opens = finishView + CutFadeTime + awards + ResultsFadeIn;
        ResultsOpen = TickTimer.CreateFromSeconds(Runner, opens);
        ResultsDeadline = TickTimer.CreateFromSeconds(Runner, opens + ResultsTime);
        VotingDecided = false;
        CinematicsSkipped = false;
        skipVoters.Clear();
        SkipVotes = 0;
        SkipNeeded = (byte)Mathf.Min(255, MatchPacingRules.SkipVotesNeeded(HumansInMatch(out _)));
    }

    // Host: the humans still in the match (bots never vote), and how many of them have voted for a map
    private int HumansInMatch(out int mapVotes)
    {
        int humans = 0;
        mapVotes = 0;
        foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
        {
            PlayerRef player = entry.Key;
            if (!player.IsRealPlayer || IsBot(player)) continue;
            if (player != Runner.LocalPlayer && !Runner.IsPlayerCommitted(player)) continue;
            humans++;
            if (votes.ContainsKey(player)) mapVotes++;
        }
        return humans;
    }

    // Host, once a second while the match is ending (and after each vote): people leaving can complete
    // either vote
    private void TickEndPacing()
    {
        if (State != GameState.Ending) return;
        CheckSkipVote();
        CheckVotesComplete();
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_SkipVote(RpcInfo info = default)
    {
        if (!SkipVoteOpen) return;
        PlayerRef voter = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!voter.IsRealPlayer || IsBot(voter) || !Stats.ContainsKey(voter)) return;
        if (voter != Runner.LocalPlayer && !Runner.IsPlayerCommitted(voter)) return;
        skipVoters.Add(voter);
        CheckSkipVote();
    }

    private void CheckSkipVote()
    {
        if (!SkipVoteOpen) return;
        int humans = 0, count = 0;
        foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
        {
            PlayerRef player = entry.Key;
            if (!player.IsRealPlayer || IsBot(player)) continue;
            if (player != Runner.LocalPlayer && !Runner.IsPlayerCommitted(player)) continue;
            humans++;
            if (skipVoters.Contains(player)) count++;
        }
        SkipVotes = (byte)Mathf.Min(255, count);
        SkipNeeded = (byte)Mathf.Min(255, MatchPacingRules.SkipVotesNeeded(humans));
        if (count > 0 && MatchPacingRules.SkipPasses(count, humans)) SkipCinematics();
    }

    // Host: the vote passed. Bring the results forward (the vote keeps its full length) and let every
    // machine cut away from the replays and awards.
    private void SkipCinematics()
    {
        CinematicsSkipped = true;
        if (!FinishViewDeadline.ExpiredOrNotRunning(Runner))
        {
            FinishViewDeadline = TickTimer.CreateFromSeconds(Runner, 0.1f);
            if (despawnTimer.IsRunning)
                despawnTimer = TickTimer.CreateFromSeconds(Runner, 0.1f + PostFinishDespawnDelay);
        }
        float opens = MatchPacingRules.SkipToResultsSeconds;
        if ((ResultsOpen.RemainingTime(Runner) ?? 0f) <= opens) return;
        ResultsOpen = TickTimer.CreateFromSeconds(Runner, opens);
        ResultsDeadline = TickTimer.CreateFromSeconds(Runner, opens + ResultsTime);
    }

    // Everyone: Ready (or the on-screen button) votes to skip, once
    private bool mySkipVote;

    private void SkipVote()
    {
        if (mySkipVote || !SkipVoteOpen) return;
        mySkipVote = true;
        RPC_SkipVote();
        GameSfx.Play2D(GameSfx.Alert, 0.02f);
    }

    // Host: once every human has voted for a map, close the vote shortly (after a minimum on the results)
    private void CheckVotesComplete()
    {
        if (!VoteIsOpen || closingResults) return;
        int humans = HumansInMatch(out int voted);
        if (!MatchPacingRules.EveryoneVoted(voted, humans)) return;
        VotingDecided = true;
        float remaining = ResultsDeadline.RemainingTime(Runner) ?? 0f;
        float close = MatchPacingRules.EarlyVoteClose(remaining, SinceResultsOpened);
        if (close < remaining - 0.1f) ResultsDeadline = TickTimer.CreateFromSeconds(Runner, close);
    }

    // The choices: map index + 1 (in Launcher.Maps), 0 for none
    [Networked, Capacity(VoteOptions)] private NetworkArray<int> VoteMaps => default;
    [Networked, Capacity(VoteOptions)] private NetworkArray<byte> VoteCounts => default;

    // Host only: who voted for what
    private readonly Dictionary<PlayerRef, int> votes = new Dictionary<PlayerRef, int>();

    // This player's vote (it may have been cast before the results opened), and the buttons showing the choices
    private int myVote = -1;
    private readonly List<VoteButton> voteButtons = new List<VoteButton>();
    private Text voteInstruction;
    private bool voteAccepting;

    private class VoteButton
    {
        public Button button;
        public Text count, state;
        public GameObject selected;
        public string mapName;
        public RectTransform fill, art, track, name, status;
        public int option;
    }

    // The next map's name, from the host, until the session's properties catch up (they go through
    // the Photon cloud and can arrive after the new map has loaded). Cleared back in the menu.
    public static string NextMapName;

    private bool VotingAvailable => Object != null && Object.IsValid && Launcher.Maps != null && VoteMaps[0] > 0;

    // Host, when the match ends
    private void ChooseVoteMaps()
    {
        votes.Clear();
        for (int i = 0; i < VoteOptions; i++)
        {
            VoteMaps.Set(i, 0);
            VoteCounts.Set(i, 0);
        }
        if (IsCoop) return;
        MapData[] maps = Launcher.Maps;
        if (maps == null || maps.Length == 0) return;

        int current = CurrentMapIndex();
        List<int> options = new List<int>();
        if (current >= 0 && current < maps.Length && maps[current].enabled) options.Add(current);
        List<int> others = new List<int>();
        for (int i = 0; i < maps.Length; i++)
        {
            if (i != current && maps[i].enabled) others.Add(i);
        }
        while (options.Count < VoteOptions && others.Count > 0)
        {
            int pick = Random.Range(0, others.Count);
            options.Add(others[pick]);
            others.RemoveAt(pick);
        }
        for (int i = 0; i < options.Count; i++) VoteMaps.Set(i, options[i] + 1);
    }

    private int CurrentMapIndex()
    {
        var properties = NetworkSession.MatchProperties(Runner);
        if (properties != null && properties.TryGetValue("map", out SessionProperty map)) return (int)map;
        return -1;
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_Vote(byte option, RpcInfo info = default)
    {
        if (!VoteIsOpen || closingResults || option >= VoteOptions || VoteMaps[option] == 0) return;
        PlayerRef voter = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!voter.IsRealPlayer || !Stats.ContainsKey(voter)) return;
        if (voter != Runner.LocalPlayer && !Runner.IsPlayerCommitted(voter)) return;
        votes[voter] = option;
        RecountVotes();
    }

    private void RecountVotes()
    {
        int[] counts = new int[VoteOptions];
        foreach (KeyValuePair<PlayerRef, int> vote in votes) counts[vote.Value]++;
        for (int i = 0; i < VoteOptions; i++) VoteCounts.Set(i, (byte)Mathf.Min(counts[i], 255));
        CheckVotesComplete();
    }

    // Host, when the results time is up: the choice with the most votes (a tie, or no votes at all,
    // is settled at random among the leaders)
    private int WinningVote()
    {
        int[] counts = new int[VoteOptions];
        for (int i = 0; i < VoteOptions; i++)
            counts[i] = VoteMaps[i] > 0 ? VoteCounts[i] : -1;

        List<int> leaders = MatchResults.VoteLeaders(counts);
        return leaders.Count > 0 ? leaders[Random.Range(0, leaders.Count)] : 0;
    }

    // Host: loads the winning map for everyone in the session
    private void StartNextMap()
    {
        if (DedicatedParty) { BeginPartyTransition(PartyPlaysOn, false); return; }
        if (closingResults || !HasStateAuthority) return;
        closingResults = true;
        int map = VoteMaps[WinningVote()] - 1;
        MapData[] maps = Launcher.Maps;
        if (maps == null || map < 0 || map >= maps.Length)
        {
            NetworkSession.Leave();
            return;
        }

        RPC_NextMap(map, maps[map].name);

        // The room list and anyone joining see the new map
        Dictionary<string, SessionProperty> properties = new Dictionary<string, SessionProperty>();
        var current = NetworkSession.MatchProperties(Runner);
        if (current != null)
        {
            foreach (KeyValuePair<string, SessionProperty> entry in current) properties[entry.Key] = entry.Value;
        }
        properties["map"] = map;
        // A listed map is named by its number (NetworkSession.MapName)
        properties.Remove("mapname");
        // Everyone is already here: the next map starts as soon as enough are in, without the lobby
        properties["lobby"] = LobbyRules.AfterVote(NetworkSession.LobbyFlags(Runner));
        NetworkSession.UpdateMatchProperties(Runner, properties);

        StartCoroutine(LoadMapAfter(maps[map].scene, 0.6f));
    }

    // Offline Outbreak has neither a vote nor a lobby to go back to: PLAY AGAIN on its debrief starts
    // the same run over (map, difficulty, length and bots are in the room's properties)
    private bool OfflineRun => IsCoop && NetworkSession.IsPractice(Runner);

    private void RestartRun()
    {
        if (!OfflineRun || !Ending || closingResults || !HasStateAuthority) return;
        closingResults = true;
        LoadingScreen.Show("RESTARTING OUTBREAK", CurrentMapName(), LoadingScreen.ModeName((int)mode));
        StartCoroutine(LoadMapAfter(gameObject.scene.buildIndex, 0.6f));
    }

    private IEnumerator LoadMapAfter(int scene, float seconds)
    {
        // A leave, disconnect or host migration can retire this runner during the fade.
        NetworkRunner source = Runner;
        yield return new WaitForSecondsRealtime(seconds);
        if (source == null || source != NetworkSession.Runner || !source.IsRunning ||
            NetworkSession.LeavingOrMigrating || Object == null || !Object.IsValid ||
            Runner != source || !HasStateAuthority) yield break;
        source.LoadScene(SceneRef.FromIndex(scene), LoadSceneMode.Single);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_NextMap(int map, string mapName)
    {
        NextMapName = mapName;
        LoadingScreen.Show("LOADING NEXT MAP", mapName, LoadingScreen.ModeName((int)mode));
    }

    // Private rooms play on by default. Their host can move on at once, replay the map or return everyone
    // to the lobby from the results, after rewards have had time to show.
    private bool PartyActionsAvailable => DedicatedParty && HasStateAuthority && !closingResults &&
        !transitioningParty && SinceResultsOpened >= PartyResultsMinimum;

    // Playing on takes one click; only the way out of it, back to the lobby, asks first
    private void PartyAction(bool direct, bool rematch)
    {
        if (!PartyActionsAvailable || MenuDialog.IsOpen) return;
        if (direct)
        {
            BeginPartyTransition(true, rematch);
            return;
        }
        MenuDialog.Open("Return to lobby?", "Keep the same squad, room code and invitation." +
            (IsCoop ? "" : " The voted map will be selected in the lobby."), "RETURN", UITheme.ButtonStyle.Primary,
            () => { if (PartyActionsAvailable) BeginPartyTransition(false, false); }, "STAY");
    }

    private void BeginPartyTransition(bool direct, bool rematch)
    {
        if (!DedicatedParty || !HasStateAuthority || closingResults || transitioningParty) return;
        if (Runner == null || !Runner.IsSceneAuthority || Runner.IsSceneManagerBusy) return;
        var current = NetworkSession.MatchProperties(Runner);
        if (current == null) return;
        var setup = LobbyMatchSetup.Read(current);
        int voted = -1;
        if (!IsCoop && VotingAvailable)
        {
            // In a dedicated room, no votes means keep the current map rather than pick at random.
            for (int i = 0; i < VoteOptions; i++)
                if (VoteCounts[i] > 0) { voted = VoteMaps[WinningVote()] - 1; break; }
        }
        setup.map = LobbyRules.ReturnMap(setup.map, voted, rematch);
        if (setup.SceneIndex <= NetworkSession.MenuScene)
            setup = LobbyMatchSetup.Read(current);
        int lobbyScene = SceneUtility.GetBuildIndexByScenePath(LobbyRoom.ScenePath);
        int target = direct ? setup.SceneIndex : lobbyScene;
        if (target < NetworkSession.MenuScene || (direct && target == NetworkSession.MenuScene) || target >= SceneManager.sceneCountInBuildSettings)
        {
            Debug.LogError("Party transition target unavailable.");
            NetworkSession.Leave();
            return;
        }
        var properties = new Dictionary<string, SessionProperty>();
        foreach (var entry in current) properties[entry.Key] = entry.Value;
        // Only the selected map and lobby flag change. Preserve the existing settings schema.
        if (!setup.coop) properties["map"] = setup.map;
        int oldFlags = NetworkSession.LobbyFlags(Runner);
        int flags = direct ? LobbyRules.AfterVote(oldFlags) : LobbyRules.NextLobby(oldFlags);
        properties["lobby"] = flags;
        transitioningParty = true;
        closingResults = true;
        // Preserve even team assignments on the way to the next map; the next hangar instead gathers
        // everyone’s acknowledged preferences anew and balances them before deployment.
        NetworkSession.ClearLobbyTeams();
        // The same fill bots on the next map and back in the hangar (NetworkSession.PartyBotSeed)
        if (lobbyBotSeed != 0) NetworkSession.StageLobbyBots(Runner, lobbyBotSeed);
        if (direct && IsTeamMode)
        {
            var teams = new Dictionary<int, byte>();
            int blue = 0, red = 0;
            foreach (PlayerRef player in Runner.ActivePlayers)
            {
                if (!player.IsRealPlayer || (player != Runner.LocalPlayer && !Runner.IsPlayerCommitted(player)) ||
                    !Stats.TryGet(player, out PlayerStats stats)) continue;
                teams[player.PlayerId] = stats.Team;
                if (stats.Team == 0) blue++; else red++;
            }
            if (LobbyRules.KeepsTeams(blue, red)) NetworkSession.StageLobbyTeams(Runner, teams);
        }
        CloseResultEndDialog();
        CloseVoteControls();
        RPC_PartyTransition(direct, setup.map, LobbyRules.Generation(flags), setup.MapName);
        if (!NetworkSession.BeginPartyLoad(Runner, target, setup, properties, null))
            RPC_EndParty();
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_PartyTransition(NetworkBool direct, int nextMap, int generation, string mapName)
    {
        transitioningParty = true;
        closingResults = true;
        CloseResultEndDialog();
        CloseVoteControls();
        var setup = LobbyMatchSetup.Read(NetworkSession.MatchProperties(Runner));
        setup.map = nextMap;
        if (!direct)
        {
            NetworkSession.RememberPartyReturn(Runner, setup, generation);
            NextMapName = null;
        }
        else
        {
            NetworkSession.ClearPartyReturn();
            NextMapName = mapName;
        }
        NetworkSession.ExpectPartyTransition(Runner);
        if (direct) LoadingScreen.Show("DEPLOYING SQUAD", mapName, LoadingScreen.ModeName((int)mode));
        else LoadingScreen.ShowHangarReturn();
    }

    public void PreparePartyMigration()
    {
        closingResults = true;
        CloseResultEndDialog();
        CloseVoteControls();
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_EndParty()
    {
        closingResults = true;
        CloseResultEndDialog();
        CloseVoteControls();
        NetworkSession.EndParty();
    }

    private void EndResultsLobby()
    {
        if (!HasStateAuthority || closingResults) return;
        closingResults = true;
        CloseVoteControls();
        if (DedicatedParty) RPC_EndParty();
        else NetworkSession.Leave();
    }

    private void BuildVotePanel(RectTransform panel)
    {
        voteButtons.Clear();
        UITheme.SetFont(ResultText(panel, "Heading", "VOTE FOR THE NEXT MAP", 27, UITheme.TextColor, 6f, 44f, right: .44f), UITheme.FontRole.Display);
        voteInstruction = ResultText(panel, "Hint", "VOTING OPENS SHORTLY", 19, UITheme.MutedText, 6f, 44f, TextAnchor.MiddleRight, .44f, 1f);
        voteAccepting = false;

        MapData[] maps = Launcher.Maps;
        int currentMap = CurrentMapIndex();
        for (int option = 0; option < VoteOptions; option++)
        {
            int map = VoteMaps[option] - 1;
            if (map < 0 || map >= maps.Length) continue;

            Image background = UITheme.NewImage("Map Card", panel, UITheme.Surface, UITheme.ControlRadius);
            Button button = background.gameObject.AddComponent<Button>();
            button.targetGraphic = background;
            UITheme.StyleButtonBackground(button, UITheme.ButtonStyle.Secondary);
            background.raycastTarget = true;
            button.gameObject.AddComponent<MenuSoundHook>();
            int index = option;
            button.onClick.AddListener(() => Vote(index));

            MapData data = maps[map];
            Sprite thumbnail = UITheme.MapThumbnail(data.scene);
            RectTransform artRect;
            if (thumbnail != null)
            {
                Image preview = UITheme.NewImage("Map Thumbnail", background.transform, UITheme.Backdrop, 0f);
                artRect = preview.rectTransform;
                UITheme.Row(artRect, 8f, 146f, .025f, .975f);
                preview.gameObject.AddComponent<RectMask2D>();
                Image art = UITheme.NewImage("Art", preview.transform, Color.white, 0f);
                art.sprite = thumbnail;
                art.type = Image.Type.Simple;
                UITheme.Stretch(art.rectTransform);
                AspectRatioFitter fit = art.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
                fit.aspectRatio = thumbnail.rect.width / Mathf.Max(1f, thumbnail.rect.height);
                // Keep the whole card as the hit target, including the clipped artwork.
                preview.raycastTarget = art.raycastTarget = false;
            }
            else
            {
                Image placeholder = UITheme.NewImage("Map Thumbnail",background.transform,UITheme.Panel,UITheme.ControlRadius);
                placeholder.raycastTarget = false;
                artRect = placeholder.rectTransform;
                UITheme.Row(artRect, 8f, 146f, .025f, .975f);
                Text missing = UITheme.NewText("Preview unavailable",artRect,20,UITheme.MutedText,TextAnchor.MiddleCenter);
                UITheme.Stretch(missing.rectTransform);
                missing.text = "NO PREVIEW";
                missing.raycastTarget = false;
            }
            string name = TextRules.Escape((data.name ?? "").ToUpperInvariant());
            Text mapName = ResultText(background.transform, "Map Name", name, 30, UITheme.TextColor, 158f, 42f);
            UITheme.SetFont(mapName, UITheme.FontRole.Display);
            mapName.resizeTextMinSize = 16;
            Text mapStatus = ResultText(background.transform, "Status", map == currentMap ? "PLAY AGAIN" : "NEW MAP", 16, UITheme.MutedText, 200f, 24f);
            Text state = ResultText(background.transform, "Vote State", "", 17, UITheme.AccentText, 200f, 24f, TextAnchor.MiddleRight, .42f, 1f);
            Text count = ResultText(background.transform, "Votes", "", 24, UITheme.TextColor, 226f, 32f);
            UITheme.SetFont(count, UITheme.FontRole.Data);
            Image track = UITheme.NewImage("Vote Track", background.transform, UITheme.Track, 3f);
            UITheme.Row(track.rectTransform, 262f, 8f, .05f, .95f);
            RectTransform fill = UITheme.NewImage("Vote Share",track.transform,UITheme.AccentText,3f).rectTransform;
            UITheme.Stretch(fill);
            fill.anchorMax = new Vector2(0f,1f);
            // Attach the selection to the thumbnail so it never covers a compact row's name.
            Image selected = UITheme.NewImage("Selected Mark", artRect, UITheme.Accent, UITheme.ControlRadius);
            UITheme.Place(selected.rectTransform, new Vector2(0f, 1f), new Vector2(8f, -8f), new Vector2(124f, 32f));
            selected.raycastTarget = false;
            Text check = UITheme.NewText("Choice", selected.transform, 17, UITheme.AccentInk, TextAnchor.MiddleCenter);
            UITheme.Stretch(check.rectTransform);
            check.raycastTarget = false;
            check.text = "YOUR VOTE";
            selected.gameObject.SetActive(false);
            voteButtons.Add(new VoteButton
            {
                button = button, option = option, mapName = name, selected = selected.gameObject,
                count = count, state = state, fill = fill, art = artRect, track = track.rectTransform,
                name = mapName.rectTransform, status = mapStatus.rectTransform
            });
        }
        RefreshVotes();
    }

    private void LayoutVoteCards(bool compact)
    {
        int n = voteButtons.Count;
        for (int i = 0; i < n; i++)
        {
            VoteButton vote = voteButtons[i];
            RectTransform card = (RectTransform)vote.button.transform;
            float slot = .988f/Mathf.Max(1,n);
            if (compact)
            {
                float stride = 496f / n;
                float height = stride - 10f;
                UITheme.Row(card, 58f + i * stride, height, .012f, .988f);
                UITheme.Row(vote.art, 8f, height - 16f, .015f, n == 1 ? .54f : .345f);
                float start = n == 1 ? .54f : .36f;
                float offset = (height - 156f) * .5f;
                RowText(vote.name, offset + 8f, 44f, start, .99f);
                RowText(vote.status, offset + 53f, 27f, start, .76f);
                RowText(vote.state.rectTransform, offset + 53f, 27f, .76f, .99f);
                RowText(vote.count.rectTransform, offset + 85f, 38f, start, .99f);
                UITheme.Row(vote.track, offset + 135f, 8f, start + .02f, .96f);
            }
            else
            {
                float left = .012f+i*slot;
                UITheme.Row(card, 58f, 278f, left, left + slot - .012f);
                UITheme.Row(vote.art, 8f, 146f, .025f, .975f);
                RowText(vote.name, 158f, 42f, 0f, 1f);
                RowText(vote.status, 200f, 24f, 0f, .5f);
                RowText(vote.state.rectTransform, 200f, 24f, .5f, 1f);
                RowText(vote.count.rectTransform, 226f, 32f, 0f, 1f);
                UITheme.Row(vote.track, 262f, 8f, .05f, .95f);
            }
            vote.status.GetComponent<Text>().alignment = TextAnchor.MiddleLeft;
        }

        void RowText(RectTransform rect,float top,float height,float left,float right)
        {
            UITheme.Row(rect,top,height,left,right);
            rect.offsetMin += new Vector2(20f,0f);
            rect.offsetMax -= new Vector2(20f,0f);
        }
    }

    private void Vote(int option)
    {
        if (!VoteIsOpen || closingResults) return;
        // A repeated selection is a safe retry after packet loss or a host change.
        myVote = option;
        RPC_Vote((byte)option);
        RefreshVotes();
    }

    private void SetVoteControls(bool accepting, bool closed = false)
    {
        voteAccepting = accepting;
        foreach (VoteButton vote in voteButtons) vote.button.interactable = accepting;
        if (closed && voteInstruction != null)
        {
            voteInstruction.text = "VOTING CLOSED";
            UITheme.SetLabel(resultVoteTab, "NEXT MAP  ·  CLOSED");
            voteInstruction.color = UITheme.MutedText;
        }
        else RefreshVotes();
    }

    private void CloseVoteControls() => SetVoteControls(false, closingResults || (Object != null && Object.IsValid && ResultsDeadline.ExpiredOrNotRunning(Runner)));

    private void RefreshVotes()
    {
        if (voteButtons.Count == 0 || !VotingAvailable) return;
        int highest = 0, leaders = 0, total = 0;
        foreach (VoteButton vote in voteButtons)
        {
            int count = VoteCounts[vote.option];
            total += count;
            if (count > highest) { highest = count; leaders = 0; }
            if (count == highest) leaders++;
        }

        if (voteInstruction != null)
        {
            bool closed = closingResults || ResultsDeadline.ExpiredOrNotRunning(Runner);
            string choice = null;
            foreach (VoteButton vote in voteButtons)
                if (vote.option == myVote) choice = vote.mapName;
            string summary = total == 1 ? "1 VOTE" : $"{total} VOTES";
            voteInstruction.text = closed ? "VOTING CLOSED" : !voteAccepting ? "VOTING OPENS SHORTLY"
                : VotingDecided ? "EVERYONE HAS VOTED  ·  CLOSING"
                : choice != null ? $"{summary}  ·  SELECT ANOTHER MAP TO CHANGE" : $"{summary}  ·  SELECT A MAP";
            voteInstruction.color = voteAccepting && !closed && choice != null ? UITheme.Success : UITheme.MutedText;
            string tab = closed ? "NEXT MAP  ·  CLOSED" : choice != null ? "YOUR VOTE  ·  " + choice
                : voteAccepting ? "NEXT MAP  ·  VOTE NOW" : "NEXT MAP";
            UITheme.SetLabel(resultVoteTab, tab);
        }
        foreach (VoteButton vote in voteButtons)
        {
            int count = VoteCounts[vote.option];
            bool selected = vote.option == myVote;
            bool leading = count > 0 && count == highest;
            string lead = leading ? (leaders == 1 ? "LEADING" : "TIED LEAD") : "";
            vote.state.text = lead;
            vote.state.color = UITheme.Success;
            int share = total > 0 ? Mathf.RoundToInt(100f * count / total) : 0;
            vote.count.text = (count == 1 ? "1 VOTE" : $"{count} VOTES") + $"  ·  {share}%";
            if (vote.fill != null)
            {
                vote.fill.anchorMax = new Vector2(total > 0 ? count / (float)total : 0f, 1f);
                vote.fill.GetComponent<Image>().color = selected ? UITheme.AccentText : leading ? UITheme.Success : UITheme.MutedText;
            }
            ColorBlock colors = vote.button.colors;
            colors.normalColor = colors.selectedColor = selected ? UITheme.SurfaceHover : UITheme.Surface;
            vote.button.colors = colors;
            UITheme.SetSelected(vote.button, selected);
            vote.selected.SetActive(selected);
        }
    }
}

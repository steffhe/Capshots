using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Fusion;

// Voting for the next map on the results screen. When the match ends the host picks the choices
// (this map first, to play again, then others at random), everyone votes with a click, and when the
// results time is up the host loads the winner for the whole session: same room, same settings, same
// people and bots. Anyone can leave to the menu instead.
public partial class Manager
{
    public const int VoteOptions = 3;
    // Host tick targets for the results screen and voting window.
    [Networked] private TickTimer FinishViewDeadline { get; set; }
    [Networked] private TickTimer ResultsOpen { get; set; }
    [Networked] private TickTimer ResultsDeadline { get; set; }

    private bool VoteIsOpen => VotingAvailable && ResultsOpen.Expired(Runner) && !ResultsDeadline.ExpiredOrNotRunning(Runner);
    private bool closingResults;

    private void ScheduleResults()
    {
        float replay = HasFinalReplay ? lastKillReplay.EndReplayLength(false) : 0f;
        float awards = AwardCards > 0 ? AwardStage.Duration(AwardCards) + AwardsFadeIn + CutFadeTime : 0f;
        float finishView = HighlightRules.FinishSeconds(FinalPlayDuration, HighlightDuration, replay, BestPlayIntroDuration + BestPlaySeconds, BannerTime);
        FinishViewDeadline = TickTimer.CreateFromSeconds(Runner, finishView);
        float opens = finishView + CutFadeTime + awards + ResultsFadeIn;
        ResultsOpen = TickTimer.CreateFromSeconds(Runner, opens);
        ResultsDeadline = TickTimer.CreateFromSeconds(Runner, opens + ResultsTime);
    }

    // The choices: map index + 1 (in Launcher.Maps), 0 for none
    [Networked, Capacity(VoteOptions)] private NetworkArray<int> VoteMaps => default;
    [Networked, Capacity(VoteOptions)] private NetworkArray<byte> VoteCounts => default;

    // Host only: who voted for what
    private readonly Dictionary<PlayerRef, int> votes = new Dictionary<PlayerRef, int>();

    // This player's vote, and the buttons showing the choices
    private int myVote = -1;
    private readonly List<VoteButton> voteButtons = new List<VoteButton>();

    private class VoteButton
    {
        public Button button;
        public Text count;
        public GameObject selected;
        public RectTransform fill;
        public Text status;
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
        properties["lobby"] = 0;
        NetworkSession.UpdateMatchProperties(Runner, properties);

        StartCoroutine(LoadMapAfter(maps[map].scene, 0.6f));
    }

    private IEnumerator LoadMapAfter(int scene, float seconds)
    {
        // Time for everyone's loading screen to fade in
        yield return new WaitForSecondsRealtime(seconds);
        Runner.LoadScene(SceneRef.FromIndex(scene), LoadSceneMode.Single);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_NextMap(int map, string mapName)
    {
        NextMapName = mapName;
        LoadingScreen.Show("LOADING NEXT MAP", mapName, LoadingScreen.ModeName((int)mode));
    }

    private void EndResultsLobby()
    {
        if (!HasStateAuthority || closingResults) return;
        closingResults = true;
        CloseVoteControls();
        NetworkSession.Leave();
    }

    private void BuildVotePanel(RectTransform panel)
    {
        voteButtons.Clear();
        myVote = -1;
        ResultText(panel, "Heading", "CHOOSE THE NEXT BATTLEFIELD", 24, UITheme.AccentText, 4f, 32f);
        ResultText(panel, "Hint", "SELECT A MAP  ·  YOU CAN CHANGE YOUR VOTE", 18, UITheme.MutedText, 4f, 32f, TextAnchor.MiddleRight, .48f, 1f);

        MapData[] maps = Launcher.Maps;
        int currentMap = CurrentMapIndex();
        for (int option = 0; option < VoteOptions; option++)
        {
            int map = VoteMaps[option] - 1;
            if (map < 0 || map >= maps.Length) continue;

            Image background = UITheme.NewImage("Map Card", panel, UITheme.Surface, UITheme.ControlRadius);
            background.raycastTarget = true;
            float left = .012f + option * .33f;
            UITheme.Row(background.rectTransform,42f,218f,left,left+.316f);
            Button button = background.gameObject.AddComponent<Button>();
            button.targetGraphic = background;
            UITheme.StyleButtonBackground(button, UITheme.ButtonStyle.Secondary);
            int index = option;
            button.onClick.AddListener(() => Vote(index));

            MapData data = maps[map];
            Sprite thumbnail = Resources.Load<Sprite>($"MapThumbnails/{data.scene}");
            if (thumbnail != null)
            {
                Image art = UITheme.NewImage("Map Thumbnail", background.transform, Color.white, 0f);
                art.sprite = thumbnail;
                art.type = Image.Type.Simple;
                art.preserveAspect = true;
                UITheme.Row(art.rectTransform,6f,128f,.025f,.975f);
                art.raycastTarget = false;
            }
            string name = TextRules.Escape(data.name);
            ResultText(background.transform,"Map Name",name,28,UITheme.TextColor,134f,34f,right:.78f);
            Text status = ResultText(background.transform,"Status",map == currentMap ? "PLAY AGAIN" : "NEW MAP",16,UITheme.MutedText,134f,34f,TextAnchor.MiddleRight,.58f,1f);
            Text count = ResultText(background.transform,"Votes","",20,UITheme.AccentText,170f,28f);
            Image track = UITheme.NewImage("Vote Track",background.transform,UITheme.Track,3f);
            UITheme.Row(track.rectTransform,203f,6f,.05f,.95f);
            RectTransform fill = UITheme.NewImage("Vote Share",track.transform,UITheme.AccentText,3f).rectTransform;
            UITheme.Stretch(fill);
            fill.anchorMax = new Vector2(0f,1f);
            Image selected = UITheme.NewImage("Selected Mark", background.transform, UITheme.Accent, 12f);
            UITheme.Place(selected.rectTransform, new Vector2(1f, 1f), new Vector2(-12f, -12f), new Vector2(28f, 28f));
            Text check = UITheme.NewText("Check", selected.transform, 18, UITheme.AccentInk, TextAnchor.MiddleCenter);
            UITheme.Stretch(check.rectTransform);
            check.text = "✓";
            selected.gameObject.SetActive(false);
            voteButtons.Add(new VoteButton { button = button, count = count, selected = selected.gameObject, option = option, fill = fill, status = status });
        }
        RefreshVotes();
    }

    private void Vote(int option)
    {
        if (!VoteIsOpen || closingResults) return;
        myVote = option;
        RPC_Vote((byte)option);
        RefreshVotes();
    }

    private void CloseVoteControls()
    {
        foreach (VoteButton vote in voteButtons) vote.button.interactable = false;
    }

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

        foreach (VoteButton vote in voteButtons)
        {
            int count = VoteCounts[vote.option];
            bool selected = vote.option == myVote;
            string leading = count > 0 && count == highest ? (leaders == 1 ? "  ·  LEADING" : "  ·  TIED LEAD") : "";
            vote.count.text = (count == 1 ? "1 VOTE" : $"{count} VOTES") + leading + (selected ? "  ·  YOUR VOTE" : "");
            if (vote.fill != null) vote.fill.anchorMax = new Vector2(total > 0 ? count/(float)total : 0f,1f);
            ColorBlock colors = vote.button.colors;
            colors.normalColor = colors.selectedColor = selected ? UITheme.SurfaceHover : UITheme.Surface;
            vote.button.colors = colors;
            UITheme.SetSelected(vote.button, selected);
            vote.selected.SetActive(selected);
        }
    }
}

using UnityEngine;

// Match-flow sounds and music for the local player, on every client (local presentation only, worked out
// from the networked clock, state and scoreboard):
//  - Music (MatchMusic): the menu loop softly while waiting and counting down, silence while playing,
//    and the final stretch's loop for the last minute of a timed match or once a side reaches match point,
//    building (its peak layer) over the last 30 seconds, at a match point and most when both sides are on one.
//    Outbreak (every map) follows the waves instead: quiet between waves and in a lull, combat, critical.
//  - The clock: two beeps and a callout at 1:00 and 0:30 left, a tick each second of the last ten, and
//    ticks for the lobby's countdown (the countdown card's own ticks are FeedbackUI.Countdown's).
//  - The score: a chime when you (or your team) take the lead and a lower one when you lose it, and a
//    sting when either side is a score from winning (90% of Domination's target): in free
//    for all each rival triggers it once. While anyone is there, the score strip's goal line
//    says who needs how many more (MatchPointLine).
//  - The room: blips for players joining and leaving, and for ready changes in the lobby.
//  - Every match map but Containment 09 (its own areas): one quiet ambience loop for the map (effects volume).
// The shooting range has none of these.
public partial class Manager
{
    private int lastCueSecond = -1;
    // 1 ahead, 0 level, -1 behind; LeadUnknown until the first reading of a live match
    private const int LeadUnknown = -2;
    private int leadState = LeadUnknown;
    private bool matchPointUs, matchPointThem, finalStretch, matchPointShown;
    // Free for all: the rivals already announced at match point this match
    private readonly System.Collections.Generic.HashSet<int> matchPointRivals = new System.Collections.Generic.HashSet<int>();
    private int knownHumans = -1, knownReady = -1;

    // Each match map's own quiet ambience bed (Containment 09 has its per-area loops instead)
    private AudioSource mapAmbience;
    private bool mapAmbienceChecked;
    private float mapAmbienceLevel = 1f;

    private static string AmbienceFor(string scene) =>
        scene.Contains("Office") ? "office" : scene.Contains("Test Site") ? "testsite" : scene.Contains("Downtown") ? "downtown" :
        scene.Contains("Prototype") ? "lunar" : scene == "Map 2" ? "orbit" : null;

    private void UpdateMapAmbience()
    {
        if (InRange) return;
        if (!mapAmbienceChecked && state == GameState.Playing)
        {
            mapAmbienceChecked = true;
            string scene = gameObject.scene.name;
            if (scene.Contains("Containment") || FindAnyObjectByType<ContainmentAtmosphere>() != null) return;
            AudioClip clip = GameSfx.Ambience(AmbienceFor(scene));
            if (clip == null) return;
            // Test Site 07's open-air wind reads louder than the indoor beds at the same peak
            mapAmbienceLevel = scene.Contains("Test Site") ? 0.3f : 1f;
            mapAmbience = gameObject.AddComponent<AudioSource>();
            mapAmbience.clip = clip;
            mapAmbience.loop = true;
            mapAmbience.spatialBlend = 0f;
            mapAmbience.volume = 0f;
            mapAmbience.Play();
        }
        if (mapAmbience == null) return;
        // Under the fight in PvP; a little more present in Outbreak's quieter stretches (unmeasured, set by ear)
        float target = matchEnded || LoadingScreen.Visible ? 0f : (IsCoop ? 0.1f : 0.06f) * mapAmbienceLevel;
        mapAmbience.volume = Mathf.MoveTowards(mapAmbience.volume, target, Time.unscaledDeltaTime * 0.1f);
    }

    private void UpdateMatchMusic()
    {
        UpdateMapAmbience();
        if (InRange || matchEnded) return;
        // The final stretch's loop is made during the warmup (or on joining), long before it's needed
        MatchMusic.PrepareTension();
        if (IsCoop) MatchMusic.PrepareFacility();
        if (state == GameState.Waiting || state == GameState.Starting || state == GameState.Deploying) MatchMusic.PlayLobby();
        else if (state == GameState.Playing && IsCoop && Object != null && Object.IsValid)
        {
            // Every Outbreak map: the quiet score between waves and in a wave's lull, the combat one while
            // fighting, the final stretch's loop for bosses, the reactor, encounters and the final surge
            bool lull = WaveStage == WaveRules.StageLull, surge = WaveStage == WaveRules.StageSurge;
            bool quest = FacilityBalanceEnabled;
            MatchMusic.PlayFacility(AtmosphereRules.Mood(CoopCombatActive && !lull, (quest && CoopQuestWave) || OutbreakBossFight,
                quest && ReactorAssaultActive, ExtractionStarted, OutbreakEncounter != WaveEncounter.None || surge));
        }
        else if (state == GameState.Playing && (finalStretch || (HasTimeLimit && currentMatchTime > 0 && currentMatchTime <= 60)))
        {
            // Builds as the end nears: in over the last 30 to 10 seconds, halfway at a match point, full
            // when both sides are a score from winning
            float intensity = HasTimeLimit && currentMatchTime > 0 ? Mathf.InverseLerp(30f, 10f, currentMatchTime) : 0f;
            if (matchPointUs && matchPointThem) intensity = 1f;
            else if (matchPointUs || matchPointThem) intensity = Mathf.Max(intensity, 0.5f);
            MatchMusic.PlayTension(intensity);
        }
        else MatchMusic.Stop();
    }

    // For the backdrop's closing moment (MatchMoment). Before the match is played, warmup included
    internal bool BeforeMatch => state == GameState.Waiting || state == GameState.Starting || state == GameState.Deploying;

    // Whether it's time: 'lead' seconds or less left, or a side at match point. into: how far in it is,
    // by the clock
    internal bool MomentDue(float lead, out float into)
    {
        into = 0f;
        if (state != GameState.Playing || matchEnded || InRange || IsCoop) return false;
        if (HasTimeLimit && currentMatchTime > 0 && currentMatchTime <= lead)
        {
            into = lead - currentMatchTime;
            return true;
        }
        return finalStretch;
    }

    // From RefreshTimerUI, with the clock's whole seconds
    private void TimerCues(int time)
    {
        if (InRange || matchEnded || time == lastCueSecond) return;
        int previous = lastCueSecond;
        lastCueSecond = time;
        // The first reading (joining mid-match) announces nothing
        if (previous < 0) return;

        if (state == GameState.Playing && HasTimeLimit)
        {
            if (time == 60 || time == 30)
            {
                GameSfx.Play2D(GameSfx.TimeWarning, 0.025f);
                FeedbackUI.Callout(time == 60 ? "1 MINUTE LEFT" : "30 SECONDS LEFT", null, 0, false, sound: false);
            }
            else if (time > 0 && time <= 10)
            {
                GameSfx.Play2D(GameSfx.ClockTick, time <= 3 ? 0.085f : 0.06f, time <= 3 ? 1.25f : 1f);
            }
        }
        // The lobby panel's countdown (the deployment's 3-2-1 card ticks by itself)
        else if (IsLobby && state == GameState.Starting && time > 0 && time <= 5)
        {
            GameSfx.Play2D(time <= 3 ? GameSfx.TickFinal : GameSfx.Tick, time <= 3 ? 0.046f : 0.059f);
        }
    }

    // The score a side is "at match point" from (0 for no target, or one too small to have one)
    private int MatchPointFrom(int target) =>
        target <= 1 ? 0 : IsDomination ? Mathf.CeilToInt(target * 0.9f) : target - 1;

    private string ScoreUnit(int count)
    {
        string word = ScoreWord;
        return count == 1 && word.EndsWith("S") ? word.Substring(0, word.Length - 1) : word;
    }

    // The score strip's goal line while either side is at match point (null otherwise): gold, and who
    // needs how many more. rival is the other team's or leading rival's name.
    private string MatchPointLine(int mine, int theirs, int target, string rival)
    {
        int near = MatchPointFrom(target);
        bool live = state == GameState.Playing && !matchEnded && !InRange;
        bool us = live && near > 0 && mine >= near && mine < target, them = live && near > 0 && theirs >= near && theirs < target;
        matchPointShown = us || them;
        if (!matchPointShown) return null;
        string gold = UITheme.Hex(UITheme.Capshot);
        string line;
        if (us && them) line = IsDomination ? "BOTH SIDES NEARLY THERE" : $"NEXT {ScoreUnit(1)} WINS";
        else if (us) line = (IsTeamMode ? "YOUR TEAM NEEDS " : "YOU NEED ") + $"{target - mine} MORE {ScoreUnit(target - mine)}";
        else line = $"{rival ?? (IsTeamMode ? "THEY" : "THE LEADER")} NEEDS {target - theirs} MORE {ScoreUnit(target - theirs)}";
        return $"<color={gold}>MATCH POINT</color>   ·   {line}";
    }

    // From RefreshScoreStrip: your side's score, the best other side's, and the target (0 for none);
    private void ScoreCues(int mine, int theirs, int target, int rivalActor = -1)
    {
        bool live = state == GameState.Playing && !matchEnded && !InRange && (IsTeamMode || playerInfo.Count > 1);
        if (!live)
        {
            leadState = LeadUnknown;
            if (state != GameState.Playing)
            {
                matchPointUs = matchPointThem = finalStretch = false;
                matchPointRivals.Clear();
            }
            return;
        }

        int lead = mine > theirs ? 1 : mine < theirs ? -1 : 0;
        if (leadState != LeadUnknown)
        {
            if (lead == 1 && leadState != 1) GameSfx.Play2D(GameSfx.LeadTaken, 0.035f);
            else if (leadState == 1 && lead != 1) GameSfx.Play2D(GameSfx.LeadLost, 0.045f);
        }
        leadState = lead;

        int near = MatchPointFrom(target);
        if (near <= 0) return;
        if (!matchPointUs && mine >= near && mine < target)
        {
            matchPointUs = finalStretch = true;
            if (FeedbackUI.CanPlayMatchPoint) GameSfx.Play2D(GameSfx.MatchPointUs, 0.065f);
        }
        // Each rival in free for all, once; the other team once
        bool newRival = IsTeamMode ? !matchPointThem : rivalActor >= 0 && !matchPointRivals.Contains(rivalActor);
        if (newRival && theirs >= near && theirs < target)
        {
            matchPointThem = finalStretch = true;
            if (rivalActor >= 0) matchPointRivals.Add(rivalActor);
            if (FeedbackUI.CanPlayMatchPoint) GameSfx.Play2D(GameSfx.MatchPointThem, 0.108f);
        }
    }

    // From OnStatsChanged: people (not bots) coming and going, and readying up in the lobby
    private void RosterCues()
    {
        int humans = 0, ready = 0;
        foreach (PlayerInfo p in playerInfo)
        {
            if (IsBotActor(p.actor)) continue;
            humans++;
            if (p.ready) ready++;
        }
        if (knownHumans >= 0 && !matchEnded && state != GameState.Ending && !InRange)
        {
            if (humans > knownHumans) GameSfx.Play2D(GameSfx.Join, 0.024f);
            else if (humans < knownHumans) GameSfx.Play2D(GameSfx.Leave, 0.024f);
            else if (InLobby && ready != knownReady) GameSfx.Play2D(ready > knownReady ? GameSfx.ReadyOn : GameSfx.ReadyOff, ready > knownReady ? 0.024f : 0.031f);
        }
        knownHumans = humans;
        knownReady = ready;
    }
}

using UnityEngine;

// Match-flow sounds and music for the local player, on every client (local presentation only, worked out
// from the networked clock, state and scoreboard):
//  - Music (MatchMusic): the menu loop softly while waiting and counting down, silence while playing,
//    and the final stretch's loop for the last minute of a timed match or once a side reaches match point.
//    Outbreak (every map) follows the waves instead: quiet between waves and in a lull, combat, critical.
//  - The clock: two beeps and a callout at 1:00 and 0:30 left, a tick each second of the last ten, and
//    ticks for the lobby's countdown (the countdown card's own ticks are FeedbackUI.Countdown's).
//  - The score: a chime when you (or your team) take the lead and a lower one when you lose it, and a
//    sting with a message when either side is a score from winning (90% of Domination's target).
//  - The room: blips for players joining and leaving, and for ready changes in the lobby.
//  - Outbreak on maps without Containment 09's areas: one quiet ambience loop (effects volume).
// The shooting range has none of these.
public partial class Manager
{
    private int lastCueSecond = -1;
    // 1 ahead, 0 level, -1 behind; LeadUnknown until the first reading of a live match
    private const int LeadUnknown = -2;
    private int leadState = LeadUnknown;
    private bool matchPointUs, matchPointThem, finalStretch;
    private int knownHumans = -1, knownReady = -1;

    // Outbreak on a map without Containment 09's per-area ambience: one quiet background loop
    private AudioSource outbreakAmbience;
    private bool outbreakAmbienceChecked;

    private void UpdateOutbreakAmbience()
    {
        if (!IsCoop || InRange) return;
        if (!outbreakAmbienceChecked && state == GameState.Playing)
        {
            outbreakAmbienceChecked = true;
            string scene = gameObject.scene.name;
            if (scene.Contains("Containment") || FindAnyObjectByType<ContainmentAtmosphere>() != null) return;
            // Desert wind on Test Site 07, ventilation hum in the Office
            AudioClip clip = GameSfx.Ambience(scene.Contains("Office") ? "quarters" : "hangar");
            if (clip == null) return;
            outbreakAmbience = gameObject.AddComponent<AudioSource>();
            outbreakAmbience.clip = clip;
            outbreakAmbience.loop = true;
            outbreakAmbience.spatialBlend = 0f;
            outbreakAmbience.volume = 0f;
            outbreakAmbience.Play();
        }
        if (outbreakAmbience == null) return;
        float target = matchEnded || LoadingScreen.Visible ? 0f : 0.12f;
        outbreakAmbience.volume = Mathf.MoveTowards(outbreakAmbience.volume, target, Time.unscaledDeltaTime * 0.1f);
    }

    private void UpdateMatchMusic()
    {
        UpdateOutbreakAmbience();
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
                quest && ReactorAssaultActive, quest && ExtractionStarted, OutbreakEncounter != WaveEncounter.None || surge));
        }
        else if (state == GameState.Playing && (finalStretch || (HasTimeLimit && currentMatchTime > 0 && currentMatchTime <= 60))) MatchMusic.PlayTension();
        else MatchMusic.Stop();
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
        else if (IsLobby && (state == GameState.Starting || state == GameState.Deploying) && time > 0 && time <= 5)
        {
            GameSfx.Play2D(time <= 3 ? GameSfx.TickFinal : GameSfx.Tick, time <= 3 ? 0.046f : 0.059f);
        }
    }

    // From RefreshScoreStrip: your side's score, the best other side's, and the target (0 for none)
    private void ScoreCues(int mine, int theirs, int target)
    {
        bool live = state == GameState.Playing && !matchEnded && !InRange && (IsTeamMode || playerInfo.Count > 1);
        if (!live)
        {
            leadState = LeadUnknown;
            if (state != GameState.Playing) matchPointUs = matchPointThem = finalStretch = false;
            return;
        }

        int lead = mine > theirs ? 1 : mine < theirs ? -1 : 0;
        if (leadState != LeadUnknown)
        {
            if (lead == 1 && leadState != 1) GameSfx.Play2D(GameSfx.LeadTaken, 0.035f);
            else if (leadState == 1 && lead != 1) GameSfx.Play2D(GameSfx.LeadLost, 0.045f);
        }
        leadState = lead;

        if (target <= 0) return;
        int near = IsDomination ? Mathf.CeilToInt(target * 0.9f) : target - 1;
        if (!matchPointUs && mine >= near && mine < target)
        {
            matchPointUs = finalStretch = true;
            GameSfx.Play2D(GameSfx.MatchPointUs, 0.053f);
            FeedbackUI.Callout("MATCH POINT", IsDomination ? "NEARLY AT THE SCORE LIMIT" : "ONE MORE TO WIN", 1, true, sound: false, priority: HudAttention.Priority.High);
        }
        if (!matchPointThem && theirs >= near && theirs < target)
        {
            matchPointThem = finalStretch = true;
            GameSfx.Play2D(GameSfx.MatchPointThem, 0.04f);
            FeedbackUI.Callout(IsTeamMode ? "ENEMY MATCH POINT" : "RIVAL AT MATCH POINT", IsDomination ? "THEY'RE NEARLY AT THE LIMIT" : "ONE MORE AND THEY WIN", 0, false, sound: false, priority: HudAttention.Priority.High);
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

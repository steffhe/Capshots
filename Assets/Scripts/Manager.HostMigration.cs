using System.Collections.Generic;
using Fusion;
using UnityEngine;

// Host migration: when the host leaves mid-match, Photon picks one of the other players to host
// instead and everyone reconnects to them (NetworkSession.OnHostMigration). The map reloads and the
// match carries on where it was: the clock, everyone's kills, deaths and team, the bots and the
// broken glass, Domination's points and team score, an Outbreak run (wave, enemies, downed
// survivors, everyone's scrap and upgrades, Containment 09's doors, power and main quest), and the scores of players who had left (so they
// get them back if they rejoin). Everyone respawns at a spawn point.
//
// Fusion's snapshot of the old host's objects isn't used: players get new PlayerRefs from the new
// host, so the old host's state (keyed by the old PlayerRefs) wouldn't fit. Instead every player
// remembers the match as they last saw it, which is everything the host had synced, and the new
// host rebuilds it from that. Each returning player tells the new host who they were before
// (their old actor id) when they register, and gets their score and team back.
public partial class Manager
{
    private class MigrationCarry
    {
        // This player's actor id under the old host
        public int localActor;
        public GameState state;
        public int matchTime;
        public List<PlayerInfo> players;
        public int[] glass;
        public int xpStartLevel, xpStartXp, xpGained;
        public float activeMatchSeconds;
        // Domination: point owners, progress and team scores (Manager.Domination.cs), or null
        public int[] domination;
        public int[] heistScore;
        // Cap Grab's settled AUTO target, or 0
        public int capTarget;
        public Vector3[] capDrops;
        public float[] capDropSeconds;
        // Score each team kept from players moved to even the teams (Manager.Teams.cs)
        public int[] teamScoreAdjust;
        // The scores of players who left this match, by key hash (Manager.Rejoin.cs)
        public Dictionary<int, PlayerStats> departed;
        public int coopRunSeed;
        public long containmentRunId;
        public int containmentClearedWave, containmentBossCount;
        public int facilityFund, facilityFundedThroughWave;
        public bool facilityFundInitialized;
        public bool coopSoloReviveUsed;
        public CoopPhase coopPhase;
        public int coopWave, coopRemaining, coopSpawnIndex, coopSquadSize;
        public byte coopWaveStage;
        public int coopWaveLullTicks, coopStragglerTicks;
        // The AI Director's relaxes and specials this fight (Manager.CoopDirector.cs)
        public byte coopDirectorRelaxes;
        public int coopDirectorSpecials;
        public float coopPreparationLeft, coopSpawnLeft, coopExtractionSpawnLeft, coopLastStandLeft;
        public Vector3 coopFallPosition;
        public int ordinarySpawnFailures, reactorStallTicks;
        public bool coopExtracted;
        // Containment 09's opened doors and contributed Scrap (Manager.CoopMap.cs)
        public ushort coopDoors;
        public int[] coopDoorContributions;
        public byte[] barricades;
        public int[] entranceStages;
        public byte coopCoolingTerminals;
        public bool coopPowerDefenseStarted, coopPowerRestored, coopPoweredWave, dedicatedReactor;
        public int coopPowerDefenseTicks, reactorReinforcements;
        public byte reactorFault, reactorFaultsResolved;
        public float reactorReinforcementLeft;
        // Bought arc trap discharge cycles and their cooldowns, in ticks (Manager.CoopStations.cs)
        public int[] coopTrapBoost, coopTrapCooldown;
        public int[] facilityActive, facilityCooldown;
        public byte facilityContractsDone, facilityContractActive;
        public byte secretArchives, secretRelayProgress;
        public bool secretPuzzleComplete;
        public int secretRunTicks;
        public int facilityContractProgress, facilityContractTime, facilityContractKills, facilityContractReinforcements, facilityContractSpawnDelay;
        // Containment 09's main quest (Manager.CoopQuest.cs)
        public byte questLogs;
        public int extractionTicks;
        public bool extractionStarted, extractionBoarding;
        public Vector3 extractionRelay, extractionExit;
        public bool questDecoded, questComplete, questWave;
        public int vaultGatherTicks;
        // Containment 09's operation (Manager.CoopOperation.cs)
        public int operationProgress, holdTicks, holdStallTicks, deviceIntegrity;
        public OperationEncounter activeEncounter, pendingEncounter;
        public byte alarmStreak, conduitTripped, conduitFaultsResolved, holdFlags;
        public float operationTrickleLeft;
        public List<InfectedCarry> infected;
        public HashSet<int> coopSurvivors;
        public Dictionary<int, CoopPlayerCarry> coopPlayers;
    }

    // Survives the map reloading; read (and cleared) by the next Manager to spawn
    private static MigrationCarry carry;

    // Host only, after a migration: the people who were in the match, by their old actor id, until
    // they come back and register
    private readonly Dictionary<int, PlayerInfo> returningPlayers = new Dictionary<int, PlayerInfo>();

    // Whether this Manager is the match carrying on after a host migration
    private bool resumed;

    // Called on every player when the host has left, before the old session shuts down
    public void SaveForHostMigration()
    {
        carry = new MigrationCarry
        {
            localActor = LocalActor,
            state = state,
            matchTime = currentMatchTime,
            players = new List<PlayerInfo>(playerInfo),
            glass = (int[])glassShown.Clone(),
            xpStartLevel = xpStartLevel,
            xpStartXp = xpStartXp,
            xpGained = xpGained,
            activeMatchSeconds = ActiveMatchSeconds,
            domination = SaveDomination(),
            heistScore = IsCapHeist ? new[] { HeistScore(0), HeistScore(1) } : null,
            capTarget = autoCapTarget ? killcount : 0,
            teamScoreAdjust = new[] { TeamScoreCarried(0), TeamScoreCarried(1) },
            departed = new Dictionary<int, PlayerStats>(departedPlayers),
        };
        if (IsObjectiveCapMode && CapObjectivesReady)
        {
            carry.capDrops = new Vector3[ObjectiveCount];
            carry.capDropSeconds = new float[ObjectiveCount];
            for (int i=0;i<ObjectiveCount;i++)
            {
                // Old actor IDs cannot be trusted after reconnect. Preserve possession as a dropped cap.
                carry.capDrops[i]=ObjectiveAt(i);
                carry.capDropSeconds[i]=ObjectiveCarriers[i]!=0 ? CapObjectiveRules.ReturnSeconds :
                    Mathf.Max(0f,(ObjectiveReturnTicks[i]-Runner.Tick.Raw)*Runner.DeltaTime);
                if (ObjectiveCarriers[i]!=0) carry.capDrops[i] -= Vector3.up*.6f;
            }
        }
        SaveCoop(carry);
    }

    // The migration didn't work out (or the player left during it): nothing to carry over
    public static void ClearHostMigration()
    {
        carry = null;
    }

    // Takes what was carried over, if this match is a migrated one. Called first thing in Spawned.
    private MigrationCarry TakeCarry()
    {
        MigrationCarry taken = carry;
        carry = null;
        resumed = taken != null;
        return taken;
    }

    // Everyone: the results screen still shows the whole match's XP and accuracy
    private void RestoreXp(MigrationCarry from)
    {
        xpStartLevel = from.xpStartLevel;
        xpStartXp = from.xpStartXp;
        xpGained = from.xpGained;
        previousMatchSeconds = from.activeMatchSeconds;
    }

    // New host: the clock and the bots, before anyone is added. People get their scores back as
    // they register (RestoreReturningPlayer).
    private void ResumeMatch(MigrationCarry from)
    {
        // A match being played carries on; a warmup or countdown starts over
        if (from.state == GameState.Playing)
        {
            State = GameState.Playing;
            MatchTime = from.matchTime;
            RestoreDomination(from.domination);
            migratedCapDrops=from.capDrops;
            if (autoCapTarget && from.capTarget > 0) SettledCapTarget = killcount = from.capTarget;
            migratedCapSeconds=from.capDropSeconds;
            if (IsCapHeist && from.heistScore != null && from.heistScore.Length == 2)
                for (int i = 0; i < 2; i++) HeistScores.Set(i, from.heistScore[i]);
            if (from.teamScoreAdjust != null && from.teamScoreAdjust.Length == 2)
            {
                TeamScoreAdjust.Set(0, from.teamScoreAdjust[0]);
                TeamScoreAdjust.Set(1, from.teamScoreAdjust[1]);
            }
            RestoreCoop(from);
            departedPlayers.Clear();
            if (from.departed != null) foreach (KeyValuePair<int, PlayerStats> entry in from.departed) departedPlayers[entry.Key] = entry.Value;
        }

        returningPlayers.Clear();
        int botCount = 0;
        foreach (PlayerInfo p in from.players)
        {
            if (IsBotActor(p.actor))
            {
                if (bots.Count < MaxPlayers) RestoreBot(p);
                botCount++;
            }
            else returningPlayers[p.actor] = p;
        }
        // New bots get names the returning ones don't have
        botsAdded = botCount;
    }

    // Restore the words before SyncGlass applies pane colliders and navigation obstacles.
    private void RestoreGlass(MigrationCarry from)
    {
        if (from.glass == null) return;
        for (int word = 0; word < GlassWords && word < from.glass.Length; word++)
        {
            GlassPanes.Set(word, from.glass[word]);
        }
    }

    private void RestoreBot(PlayerInfo p)
    {
        PlayerRef bot = PlayerRef.FromEncoded(p.actor + 1);
        if (Stats.ContainsKey(bot)) return;

        PlayerStats stats = new PlayerStats
        {
            Username = p.profile.username,
            Level = p.profile.level,
            Kills = p.kills,
            Deaths = p.deaths,
            Capshots = p.capshots,
            Assists = p.assists,
            Snatches = p.snatches,
            Denies = p.denies,
            Captures = p.captures,
            ZoneSeconds = p.zoneSeconds,
            Scrap = p.scrap,
            Upgrades = p.upgrades,
            UpgradeWave = p.upgradeWave,
            FreePicks = p.freePicks,
            Rerolls = p.rerolls,
            Revives = p.revives,
            Downs = p.downs,
            ScrapEarned = p.scrapEarned,
            Mods = p.mods,
            DamageDealt = p.damageDealt, ScrapSpent = p.scrapSpent, DoorScrap = p.doorScrap,
            AwardTelemetry = p.awardTelemetry,
            Team = p.team,
            Ping = 0,
            Hat = (byte)p.hat,
            Face = (byte)p.face,
            GunFinish = (byte)GunFinishes.Valid(p.gunFinish),
            DroneSkin = (byte)DroneSkins.Valid(p.droneSkin),
        };
        Stats.Set(bot, stats);
        bots.Add(bot);
        if (IsCoop && returningSurvivors != null && returningSurvivors.Remove(p.actor))
        {
            if (returningCoopPlayers != null && returningCoopPlayers.TryGetValue(p.actor, out CoopPlayerCarry state))
            {
                pendingCoopPlayerRestore[bot] = state;
                returningCoopPlayers.Remove(p.actor);
            }
            pendingSpawns[bot] = TickTimer.CreateFromSeconds(Runner, 0.1f);
        }
        else ScheduleSpawn(bot);
    }

    // New host: a player registering after a migration gets back the score and team they had
    private void RestoreReturningPlayer(ref PlayerStats stats, int oldActor, PlayerRef player)
    {
        if (oldActor < 0 || IsBotActor(oldActor)) return;
        if (!returningPlayers.TryGetValue(oldActor, out PlayerInfo p)) return;
        returningPlayers.Remove(oldActor);
        if (IsCoop && returningCoopPlayers != null && returningCoopPlayers.TryGetValue(oldActor, out CoopPlayerCarry carry))
        {
            pendingCoopPlayerRestore[player] = carry;
            returningCoopPlayers.Remove(oldActor);
        }

        stats.Kills = p.kills;
        stats.Deaths = p.deaths;
        stats.Capshots = p.capshots;
        stats.Assists = p.assists;
        stats.Snatches = p.snatches;
        stats.Denies = p.denies;
        stats.Captures = p.captures;
        stats.ZoneSeconds = p.zoneSeconds;
        stats.Scrap = p.scrap;
        stats.Upgrades = p.upgrades;
        stats.UpgradeWave = p.upgradeWave;
        stats.FreePicks = p.freePicks;
        stats.Rerolls = p.rerolls;
        stats.Revives = p.revives;
        stats.Downs = p.downs;
        stats.ScrapEarned = p.scrapEarned;
        stats.Mods = p.mods;
        stats.DamageDealt = p.damageDealt; stats.ScrapSpent = p.scrapSpent; stats.DoorScrap = p.doorScrap;
        stats.AwardTelemetry = p.awardTelemetry;
        if (IsTeamMode) stats.Team = p.team;
        // Still ready in a lobby that starts over on the new host
        stats.Ready = p.ready;
    }
}

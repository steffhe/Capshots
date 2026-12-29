// Outbreak phases, difficulty, standard (10-wave) or Endless runs, deterministic enemy composition
// with Patient Zero every fifth wave and seeded elites late on, each wave's intensity curve (build-up,
// the AI Director's relax, final surge: Manager.CoopDirector.cs) and the last few infected marked for the squad (stragglers), infected entrances chosen out of the survivors' sight at a
// middle distance where possible (CoopRules.InfectedSpawnScore), and survivor recovery. Run progression (scrap, upgrades) is in
// Manager.CoopUpgrades.cs; sectioned maps' doors, section spawns, Workshop and boss arena in
// Manager.CoopMap.cs; Containment 09's main quest (the Vault encounter wave, extraction) in Manager.CoopQuest.cs. Enemies have their own network prefab and never consume player or bot slots.
using System.Collections.Generic;
using Fusion;
using UnityEngine;

public partial class Manager
{
    public bool IsCoop => mode == MatchMode.Outbreak;
    public bool CoopCombatActive => IsCoop && State == GameState.Playing && OutbreakPhase == CoopPhase.WaveActive;
    internal bool CoopMigrationPaused => Object != null && Object.IsValid && coopResumeGrace.IsRunning && !coopResumeGrace.Expired(Runner);
    internal float CoopMigrationGraceLeft => CoopMigrationPaused ? coopResumeGrace.RemainingTime(Runner) ?? 0f : 0f;
    private const float MigrationGraceSeconds = 12f;
    private float SaveEncounterTimer(TickTimer timer) => EncounterReliability.TimerRemaining(timer.IsRunning, timer.RemainingTime(Runner) ?? 0f, CoopMigrationGraceLeft);
    private TickTimer RestoreEncounterTimer(float remaining) => remaining < 0f ? TickTimer.None : TickTimer.CreateFromSeconds(Runner, Mathf.Max(Runner.DeltaTime, remaining + CoopMigrationGraceLeft));
    public CoopDifficulty OutbreakDifficulty { get; private set; }
    public WaveEncounter OutbreakEncounter => IsCoop && Object != null && Object.IsValid && OutbreakPhase == CoopPhase.WaveActive && !DedicatedReactor && !ExtractionStarted
        ? IsOperation ? OperationRules.FlavourFor(ActiveEncounter, ThreatLevel, OutbreakRunSeed, CoopPoweredWave, Mathf.Max(0, AlarmStreak - 1))
            : InfectedRules.EncounterFor(OutbreakWave, OutbreakRunSeed, OutbreakFinalWave == WaveRules.FacilityFinalWave, CoopPoweredWave, CoopQuestWave)
        : WaveEncounter.None;
    public BossVariant OutbreakBossVariant => IsOperation && Object != null && Object.IsValid ? OperationRules.BossFor(ActiveEncounter)
        : InfectedRules.BossVariantFor(OutbreakWave, OutbreakFinalWave == WaveRules.FacilityFinalWave, CoopQuestWave);
    // The current wave's twist, worked out from the wave on every machine (InfectedRules.WaveModifierFor)
    public WaveModifier OutbreakModifier => IsCoop && Object != null && Object.IsValid && OutbreakPhase == CoopPhase.WaveActive && !DedicatedReactor && !ExtractionStarted
        ? IsOperation ? OperationRules.ModifierFor(ActiveEncounter, ThreatLevel, OutbreakRunSeed, Mathf.Max(0, AlarmStreak - 1))
            : (OutbreakEncounter != WaveEncounter.None ? WaveModifier.None : InfectedRules.WaveModifierFor(OutbreakWave, CoopQuestWave, OutbreakRunSeed)) : WaveModifier.None;
    // Endless run (room property "coopendless"; never on Containment 09's operation): no final wave, until the squad is wiped out
    public bool OutbreakEndless { get; private set; }
    // The standard run's length on this map (WaveRules.FinalWaveFor, from the room's map)
    public int OutbreakFinalWave { get; private set; } = WaveRules.FinalWave;

    [Networked] public int OutbreakRunSeed { get; private set; }
    [Networked] private long ContainmentRunId { get; set; }
    [Networked] private int ContainmentClearedWave { get; set; }
    [Networked] private int ContainmentBossCount { get; set; }
    [Networked] public int FacilityFund { get; private set; }
    [Networked] private int FacilityFundedThroughWave { get; set; }
    [Networked] private NetworkBool FacilityFundInitialized { get; set; }
    public bool FacilityEvacuating => Object != null && Object.IsValid && IsCoop && ExtractionStarted;
    public bool FacilityReactorRunning => Object != null && Object.IsValid && IsCoop && ReactorAssaultActive;
    private bool FacilityBalanceEnabled => HasReactorPowerSystem && HasQuest;
    private int CoopActiveLimit => FacilityBalanceEnabled ? FacilityBalance.ActiveLimit(InfectedRules.MaxActive(OutbreakDifficulty), CoopSquadSize) : InfectedRules.MaxActive(OutbreakDifficulty);

    private int WaveSquadSize()
    {
        if (!FacilityBalanceEnabled) return Mathf.Clamp(Stats.Count, 1, WaveRules.MaxSurvivors);
        int humans = 0, bots = 0;
        foreach (Player body in Player.All)
        {
            if (body == null || body.Object == null || !body.Object.IsValid || body.IsDead) continue;
            if (body.IsBot) bots++; else humans++;
        }
        return FacilityBalance.EffectiveSquad(humans, bots);
    }

    // Host: the team fund's grant for a newly cleared objective; returns what was added (announced with
    // the objective, RPC_ObjectiveCleared)
    private int GrantFacilityFund()
    {
        if (!FacilityBalanceEnabled) return 0;
        if (!FacilityFundInitialized)
        {
            FacilityFundInitialized = true;
            FacilityFund = FacilityBalance.StartingFund;
        }
        if (OutbreakWave <= FacilityFundedThroughWave) return 0;
        FacilityFundedThroughWave = OutbreakWave;
        if (CoopQuestWave || ExtractionStarted) return 0;
        int before = FacilityFund;
        FacilityFund = FacilityBalance.AddFund(FacilityFund, FacilityBalance.WaveFund(ScalingWave, OutbreakDifficulty));
        scrapLedger.Earn(ScrapSource.Fund, FacilityFund - before, false);
        return FacilityFund - before;
    }
    private List<InfectedKind> coopWavePlan;
    private EliteAffix[] coopWaveElites;
    [Networked] private int ordinarySpawnFailures { get; set; }
    [Networked] private TickTimer extractionSpawnTimer { get; set; }
    private bool EncounterCanSpawn => BotNavigation.Ready && !CoopMigrationPaused && CoopCombatActive;
    private int SpawnSlots(int requested) => EncounterReliability.SpawnSlots(CoopActiveLimit, Mathf.Max(InfectedAlive, InfectedDrone.All.Count), requested);
    private int plannedWave = -1;
    private bool plannedQuest;
    private OperationEncounter plannedEncounter;
    private byte plannedStreak;
    private readonly Dictionary<PlayerRef, bool> pendingCoopReady = new Dictionary<PlayerRef, bool>();

    public bool CanReadyForCoop => IsCoop && !CoopMigrationPaused && State == GameState.Playing && OutbreakPhase == CoopPhase.Preparing
        && !ExtractionStarted && !CoopQuestWave && !DedicatedReactor && !ReactorSquadNearby()
        && (!IsOperation || (PendingEncounter == OperationEncounter.None && OperationRules.NextAuto(OperationProgress) != OperationEncounter.None));
    public bool LocalCoopReady => Object != null && Object.IsValid && Stats.TryGet(Runner.LocalPlayer, out PlayerStats stats) && stats.CoopReady;

    public void ToggleCoopReady()
    {
        if (Object == null || !Object.IsValid || !CanReadyForCoop) return;
        RPC_SetCoopReady(!LocalCoopReady, OutbreakWave);
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_SetCoopReady(NetworkBool ready, int wave, RpcInfo info = default)
    {
        if (!CanReadyForCoop || wave != OutbreakWave) return;
        PlayerRef actor = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!actor.IsRealPlayer || IsBotActor(actor.PlayerId)) return;
        pendingCoopReady[actor] = ready;
    }

    private void ApplyCoopReadyRequests()
    {
        foreach (var request in pendingCoopReady)
        {
            if (!CanReadyForCoop || !Stats.TryGet(request.Key, out PlayerStats stats)) continue;
            stats.CoopReady = request.Value;
            Stats.Set(request.Key, stats);
        }
        pendingCoopReady.Clear();
    }

    private readonly Dictionary<PlayerRef, PlayerRef> pendingScrapDonations = new Dictionary<PlayerRef, PlayerRef>();
    private const int ScrapDonation = OutbreakEconomy.Donation;
    // Scrap can be shared in any preparation (the Ready vote only exists before an automatic encounter)
    private bool CanDonateScrap => IsCoop && !CoopMigrationPaused && State == GameState.Playing && OutbreakPhase == CoopPhase.Preparing;
    public bool CanOpenSquadTools => IsCoop && Object != null && Object.IsValid && State == GameState.Playing && !CoopMigrationPaused;

    public void OpenSquadTools()
    {
        if (!CanOpenSquadTools || MenuDialog.IsOpen) return;
        var dialog = MenuDialog.Open("SQUAD COMMAND", "Share Scrap during preparation, or send an objective ping.", null,
            UITheme.ButtonStyle.Primary, null, "CLOSE", null, 680f);
        if (TryCurrentPingObjective(out _))
            UITheme.NewButton(dialog.Content, "PING CURRENT OBJECTIVE", UITheme.ButtonStyle.Secondary,
                () => { PingCurrentObjective(); dialog.Close(); }, UITheme.MenuBodySize, 48f);
        if (Player.Local != null)
        {
            Vector3 position = Player.Local.transform.position;
            UITheme.NewButton(dialog.Content, "REQUEST ASSISTANCE HERE", UITheme.ButtonStyle.Secondary,
                () => { SendContextPing(position, PingCategory.Assistance); dialog.Close(); }, UITheme.MenuBodySize, 48f);
        }
        if (coopAmmoStation.HasValue)
            UITheme.NewButton(dialog.Content, "PING ENERGY REFILL", UITheme.ButtonStyle.Secondary,
                () => { SendContextPing(coopAmmoStation.Value, PingCategory.Energy); dialog.Close(); }, UITheme.MenuBodySize, 48f);
        UITheme.NewButton(dialog.Content, "OPEN PING WHEEL", UITheme.ButtonStyle.Primary,
            () => { dialog.Close(); StartCoroutine(OpenPingWheelNextFrame()); }, UITheme.MenuBodySize, 48f);
        if (CanDonateScrap)
            foreach (var entry in Stats)
            {
                PlayerRef recipient = entry.Key;
                if (!recipient.IsRealPlayer || recipient == Runner.LocalPlayer || IsBotActor(recipient.PlayerId)) continue;
                var button = UITheme.NewButton(dialog.Content, $"GIVE {ScrapDonation} SCRAP TO {TextRules.Escape(entry.Value.Username.ToString())}",
                    UITheme.ButtonStyle.Secondary, () => { RPC_DonateScrap(recipient); dialog.Close(); }, UITheme.MenuBodySize, 48f);
                button.interactable = LocalScrap >= ScrapDonation;
            }
    }

    private System.Collections.IEnumerator OpenPingWheelNextFrame()
    {
        yield return null;
        // Squad Command is opened from the pause menu, and the wheel closes itself while paused
        if (Pause.paused)
        {
            Pause pause = FindAnyObjectByType<Pause>();
            if (pause != null) pause.TogglePause();
        }
        OpenPingWheel();
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_DonateScrap(PlayerRef recipient, RpcInfo info = default)
    {
        if (!CanDonateScrap) return;
        PlayerRef sender = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!sender.IsRealPlayer || !recipient.IsRealPlayer || sender == recipient || IsBotActor(sender.PlayerId) || IsBotActor(recipient.PlayerId)) return;
        pendingScrapDonations[sender] = recipient;
    }

    private void ApplyScrapDonations()
    {
        foreach (var request in pendingScrapDonations)
        {
            if (!CanDonateScrap || !Stats.TryGet(request.Key, out PlayerStats sender) || !Stats.TryGet(request.Value, out PlayerStats recipient)) continue;
            Player body = Player.FindPlayer(request.Key);
            if (body == null || body.IsDead || body.IsDowned || sender.Scrap < ScrapDonation || recipient.Scrap > int.MaxValue - ScrapDonation) continue;
            sender.Scrap -= ScrapDonation; recipient.Scrap += ScrapDonation;
            // Transfers do not count as newly earned Scrap.
            Stats.Set(request.Key, sender); Stats.Set(request.Value, recipient);
            RPC_ScrapDonated(request.Key, request.Value);
        }
        pendingScrapDonations.Clear();
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ScrapDonated(PlayerRef sender, PlayerRef recipient)
    {
        if (Runner.LocalPlayer == sender || Runner.LocalPlayer == recipient)
            ShowMessage($"{CoopName(sender)} SHARED {ScrapDonation} SCRAP WITH {CoopName(recipient)}", PopupQueue.Kind.Minor);
    }

    private int CoopReadyCount(out int humans)
    {
        humans = 0;
        int ready = 0;
        foreach (var entry in Stats)
        {
            if (IsBotActor(entry.Key.PlayerId)) continue;
            humans++;
            if (entry.Value.CoopReady) ready++;
        }
        return ready;
    }

    [Networked] public CoopPhase OutbreakPhase { get; set; }
    [Networked] public int OutbreakWave { get; set; }
    [Networked] private int InfectedToSpawn { get; set; }
    [Networked] private int InfectedAlive { get; set; }
    [Networked] private int InfectedSpawnIndex { get; set; }
    [Networked] private int CoopSquadSize { get; set; }
    // The wave started after Containment 09's Reactor power came back: its composition is the tougher one
    [Networked] private NetworkBool CoopPoweredWave { get; set; }
    [Networked] private TickTimer CoopDeadline { get; set; }
    [Networked] private TickTimer InfectedSpawnTimer { get; set; }
    // The wave's intensity curve (WaveRules.Stage*) and how long its lull has held, in ticks
    [Networked] public byte WaveStage { get; private set; }
    [Networked] private int WaveLullTicks { get; set; }
    // How long the wave's last few infected have been all that's left, in ticks (WaveRules.StragglerSeconds)
    [Networked] private int StragglerTicks { get; set; }
    public bool StragglersMarked => IsCoop && Object != null && Object.IsValid && OutbreakPhase == CoopPhase.WaveActive
        && StragglerTicks * Runner.DeltaTime >= WaveRules.StragglerSeconds;
    // The squad's last stand: once the last survivor falls, the run holds this long while the infected
    // swarm where it fell (CoopFallPosition) and every death camera stays on the body, then it's lost
    [Networked] private TickTimer CoopLastStand { get; set; }
    [Networked] public Vector3 CoopFallPosition { get; private set; }
    // This machine's latest ragdoll, kept from shrinking away during the last stand
    private DeadPlayer localDeadBody;
    public bool CoopOverrun => IsCoop && Object != null && Object.IsValid && CoopLastStand.IsRunning;
    private const float LastStandSeconds = 5.5f;

    private NetworkObject infectedPrefab;
    [Networked] private TickTimer coopResumeGrace { get; set; }
    private bool coopSetupErrorShown;
    private bool coopNavRetried;
    private TickTimer coopStartupDiagnostic;
    private List<InfectedCarry> pendingInfectedRestore;
    private HashSet<int> returningSurvivors;
    private Dictionary<int, CoopPlayerCarry> returningCoopPlayers;
    private readonly Dictionary<PlayerRef, CoopPlayerCarry> pendingCoopPlayerRestore = new Dictionary<PlayerRef, CoopPlayerCarry>();
    private string shownCoopLabel;
    private int shownAlarmSeconds, shownInfected;
    internal bool TouchFacilityHud => IsCoop && HasQuest && TouchControls.UsingTouch;
    internal bool TouchFacilityCombat => TouchFacilityHud && CoopCombatActive && HudFeedback.RecentCombat &&
        Player.Local != null && Player.Local.IsLocal && !Player.Local.IsDead && !Player.Local.IsDowned && !CoopMigrationPaused;

    // The preparation slot is free until the first infected spawn. Named encounters
    // and extraction retain their dedicated countdown and instructions.
    private int FacilityAlarmSeconds
    {
        get
        {
            if (!HasQuest || !IsOperation || OutbreakPhase != CoopPhase.Preparing || CoopMigrationPaused ||
                ExtractionStarted || DedicatedReactor || CoopQuestWave || PendingEncounter != OperationEncounter.None ||
                OperationRules.NextAuto(OperationProgress) != OperationEncounter.None) return 0;
            return Mathf.Max(0, Mathf.CeilToInt(CoopDeadline.RemainingTime(Runner) ?? 0f));
        }
    }
    private CoopPhase announcedCoopPhase;
    private int announcedCoopWave;

    private void InitializeCoop()
    {
        if (!IsCoop || !HasStateAuthority) return;
        infectedPrefab = Resources.Load<NetworkObject>(InfectedDrone.ResourceName);
        if (infectedPrefab == null)
            Debug.LogError("Outbreak: Infected Drone network prefab is missing. Reimport Assets/Editor/OutbreakSetup.cs.");
        BotNavigation.Build(CoopNavigationPoints());
    }

    private void TickCoop()
    {
        if (!IsCoop || !Runner.IsForward || State != GameState.Playing) return;
        // A missing enemy prefab is a setup error, not a lost match: say so once and hold the match
        // (it used to end it at once as a wave-0 defeat)
        if (infectedPrefab == null) infectedPrefab = Resources.Load<NetworkObject>(InfectedDrone.ResourceName);
        if (infectedPrefab == null)
        {
            if (!coopSetupErrorShown) RPC_CoopError("OUTBREAK ENEMY PREFAB IS MISSING (CAPSHOTS > SET UP OUTBREAK)");
            coopSetupErrorShown = true;
            return;
        }
        if (pendingInfectedRestore != null)
        {
            foreach (InfectedCarry enemy in pendingInfectedRestore)
            {
                Runner.Spawn(infectedPrefab, enemy.position, enemy.rotation, PlayerRef.None, (_, body) =>
                {
                    InfectedDrone infected = body.GetComponent<InfectedDrone>();
                    infected.Health = enemy.health;
                    infected.SpawnHealth = enemy.spawnHealth;
                    infected.BossAttack = enemy.bossAttack;
                    infected.ArmorPlates = enemy.armorPlates;
                    infected.PlateHealth = enemy.plateHealth;
                    infected.Kind = enemy.kind;
                    infected.QuestBoss = enemy.questBoss;
                    infected.BossPhase = enemy.bossPhase;
                    infected.Telegraphing = enemy.telegraphing;
                    infected.TelegraphTargetPosition = enemy.telegraphTargetPosition;
                    infected.AttackTimer = RestoreEncounterTimer(enemy.attackLeft);
                    infected.SummonTimer = RestoreEncounterTimer(enemy.summonLeft);
                    infected.PhaseGrace = RestoreEncounterTimer(enemy.phaseGraceLeft);
                    infected.Shielded = enemy.shielded;
                    infected.Elite = enemy.elite;
                    infected.NoScrap = enemy.noScrap;
                    infected.DirectorSpecial = enemy.directorSpecial;
                });
            }
            pendingInfectedRestore = null;
        }
        if (OutbreakRunSeed == 0) OutbreakRunSeed = UnityEngine.Random.Range(1, int.MaxValue);
        if (FacilityBalanceEnabled && ContainmentRunId == 0)
        {
            ContainmentRunId = System.BitConverter.ToInt64(System.Guid.NewGuid().ToByteArray(), 0);
            if (ContainmentRunId == 0) ContainmentRunId = 1;
        }
        InfectedAlive = InfectedDrone.All.Count;
        ApplyCoopDoors();
        if (CoopMigrationPaused) { pendingScrapDonations.Clear(); return; }
        ApplyScrapDonations();
        TickCoopPower();
        TickCoopTraps();
        TickCoopQuest();
        if (ExtractionStarted && OutbreakPhase == CoopPhase.WaveActive) TickExtraction();
        if (OutbreakPhase == CoopPhase.Victory || OutbreakPhase == CoopPhase.Defeat)
        {
            EndMatch();
            return;
        }

        if (OutbreakPhase == CoopPhase.Inactive)
        {
            ScrapLedgerRunStarted();
            GrantFacilityFund();
            BeginCoopPreparation();
            return;
        }

        if (OutbreakPhase == CoopPhase.Preparing)
        {
            if (CoopMigrationPaused) return;
            ApplyCoopReadyRequests();
            ApplyCoopUpgradeRequests();
            if (Runner.Tick.Raw % 40 == 0) TickBotUpgrades();
            int ready = CoopReadyCount(out int humans);
            bool allReady = CanReadyForCoop && humans > 0 && ready == humans;
            if (!allReady && !CoopDeadline.Expired(Runner)) return;
            if (pendingSpawns.Count > 0 || !BotNavigation.Ready || LivingSurvivors() == 0)
            {
                ReportCoopStartupWait();
                return;
            }
            // A completed async bake can still contain no useful ground (for example, if
            // scene colliders were not synchronized when first collected). Rebuild once,
            // after deployment, rather than starting a wave with no navigable survivor.
            if (OutbreakWave == 0 && !HasNavigableSurvivor())
            {
                if (!coopNavRetried)
                {
                    coopNavRetried = true;
                    Debug.LogWarning("Outbreak: first-wave navigation has no survivor ground; rebuilding from the deployed map.");
                    BotNavigation.Clear();
                    BotNavigation.Build(CoopNavigationPoints());
                }
                ReportCoopStartupWait();
                return;
            }
            coopStartupDiagnostic = TickTimer.None;
            if (IsOperation)
            {
                StartOperationEncounter();
                return;
            }
            if (DedicatedReactor)
            {
                CoopSquadSize = WaveSquadSize();
                InfectedToSpawn = 0; InfectedSpawnIndex = 0;
                OutbreakPhase = CoopPhase.WaveActive;
                return;
            }
            pendingCoopUpgradePicks.Clear();
            ordinarySpawnFailures = 0;
            OutbreakWave++;
            CoopSquadSize = WaveSquadSize();
            CoopPoweredWave = CoopPowerRestored;
            InfectedToSpawn = CoopWaveComposition().Count;
            InfectedSpawnIndex = 0;
            WaveStage = WaveRules.StageBuildUp;
            WaveLullTicks = 0;
            StragglerTicks = 0;
            DirectorFightStarted();
            OutbreakPhase = CoopPhase.WaveActive;
            InfectedSpawnTimer = TickTimer.None;
            if (InfectedRules.IsBossWave(OutbreakWave)) OpenBossDoors();
            PacingWaveStarted();
            return;
        }
        if (OutbreakPhase != CoopPhase.WaveActive) return;
        if (CoopMigrationPaused) return;
        if (LivingSurvivors() == 0)
        {
            // FinishDeath counts the final death and removes its body on the following tick.
            if (pendingSpawns.Count > 0 || Player.All.Count > 0) return;
            if (!CoopLastStand.IsRunning)
            {
                CoopLastStand = TickTimer.CreateFromSeconds(Runner, LastStandSeconds);
                return;
            }
            if (!CoopLastStand.Expired(Runner)) return;
            OutbreakPhase = CoopPhase.Defeat;
            EndMatch();
            return;
        }
        TickCoopDirector();
        if (IsOperation)
        {
            TickOperationWave();
            return;
        }
        // A standalone Reactor assault never advances the numbered wave or awards its fund.
        if (DedicatedReactor)
        {
            if (!ReactorAssaultActive && InfectedDrone.All.Count == 0)
            { DedicatedReactor = false; BeginCoopPreparation(); }
            return;
        }
        if (ExtractionStarted)
        {
            TickExtractionSpawns();
            return;
        }
        // Only survival waves reach here.
        StragglerTicks = !BossAlive() && WaveRules.IsStragglerPhase(InfectedToSpawn + DirectorHordePending, InfectedAlive) ? StragglerTicks + 1 : 0;
        if (InfectedToSpawn == 0 && InfectedAlive == 0 && !DirectorHordeComing)
        {
            if (!EncounterReliability.CanEndWave(InfectedToSpawn, InfectedAlive, ExtractionStarted, ReactorSquadNearby())) return;
            // The cleared-wave watermark also serves non-facility results and late joiners.
            ContainmentClearedWave = Mathf.Max(ContainmentClearedWave, OutbreakWave);
            PacingWaveCleared();
            GrantFacilityFund();
            if (WaveRules.IsFinalWave(OutbreakWave, OutbreakEndless, OutbreakFinalWave))
            {
                StragglerTicks = 0;
                WaveStage = WaveRules.StageBuildUp;
                StartExtractionRoute(SurvivalRelay());
            }
            else BeginCoopPreparation();
            return;
        }
        SpawnCoopWave(null, !InfectedRules.IsBossWave(OutbreakWave));
    }

    // Host: extraction replenishes a small group near the active zone, even if a surviving enemy is still
    // elsewhere. Extraction, Reactor and contracts all share the same active budget.
    private void TickExtractionSpawns()
    {
        if (ExtractionStarted && EncounterCanSpawn && extractionSpawnTimer.ExpiredOrNotRunning(Runner))
        {
            float interval = FacilityBalanceEnabled ? FacilityBalance.ExtractionInterval(CoopSquadSize, OutbreakDifficulty) : EncounterReliability.ExtractionReinforcementSeconds;
            // The run to the exit brings faster pursuit, easing off when the squad is at peak stress.
            bool rush = ExtractionBoarding && directorSquadStress < DirectorRules.PeakAt;
            extractionSpawnTimer = TickTimer.CreateFromSeconds(Runner, rush ? interval * 0.65f : interval);
            int target = Mathf.Min(CoopActiveLimit, Mathf.Clamp(CoopSquadSize + (rush ? 3 : 1), 2, 7));
            int burst = FacilityBalanceEnabled ? FacilityBalance.ExtractionBurst(CoopSquadSize) : 2;
            int reinforcementCount = EncounterReliability.SpawnSlots(target, Mathf.Max(InfectedAlive, InfectedDrone.All.Count), burst);
            for (int i = 0; i < reinforcementCount; i++)
            {
                if (!TryInfectedSpawn(out Vector3 reinforcement, ExtractionTarget)) break;
                bool rusher = rush ? i % 2 == 0 : i % 2 != 0;
                InfectedKind kind = rusher ? InfectedKind.Rusher : InfectedKind.Standard;
                if (!SpawnInfected(kind, reinforcement, InfectedRules.Health(kind, ScalingWave, OutbreakDifficulty, WaveModifier.None, OutbreakFinalWave))) break;
            }
        }
        else if (!ExtractionStarted) extractionSpawnTimer = TickTimer.None;
    }

    // Host: the next burst of the wave's (or encounter's) composition, drawn towards focus if given;
    // pacing: the intensity curve may apply (the Director's relax after a peak, then the last quarter as a surge)
    private void SpawnCoopWave(Vector3? focus, bool pacing)
    {
        List<InfectedKind> composition = CoopWaveComposition();
        int total = InfectedSpawnIndex + InfectedToSpawn;
        bool paced = pacing && WaveRules.IsPaced(ScalingWave, total, false);
        // The AI Director (Manager.CoopDirector.cs) relaxes the wave after a peak and sets the build-up's pace
        float interval = InfectedRules.SpawnInterval(ScalingWave, OutbreakDifficulty) * (OutbreakEncounter == WaveEncounter.Breach ? 0.65f : 1f);
        if (!DirectorPace(paced, total, ref interval)) return;
        bool surge = WaveStage == WaveRules.StageSurge;
        if (!BotNavigation.Ready || !InfectedSpawnTimer.ExpiredOrNotRunning(Runner)) return;
        InfectedSpawnTimer = TickTimer.CreateFromSeconds(Runner, interval);
        int active = Mathf.Max(InfectedAlive, InfectedDrone.All.Count);
        int count = InfectedRules.SpawnCount(InfectedToSpawn, active, OutbreakDifficulty, OutbreakEncounter, CoopActiveLimit);
        if (surge && count > 0)
            count = Mathf.Min(count + WaveRules.SurgeExtraBurst, Mathf.Min(InfectedToSpawn, Mathf.Min(CoopActiveLimit, InfectedRules.MaxActive(OutbreakDifficulty)) - active));
        for (int i = 0; i < count; i++)
        {
            InfectedKind kind = InfectedSpawnIndex < composition.Count
                ? composition[InfectedSpawnIndex]
                : InfectedKind.Standard;
            Vector3 position;
            if (!(kind == InfectedKind.PatientZero && (!IsOperation || CoopQuestWave) && TryArenaSpawn(out position)) && !TryInfectedSpawn(out position, focus, true, EncounterReliability.AllowFallback(ordinarySpawnFailures, InfectedAlive)))
            {
                if (spawnWaitingOnBreach)
                {
                    InfectedSpawnTimer = TickTimer.CreateFromSeconds(Runner, breachRetrySeconds);
                    break;
                }
                ordinarySpawnFailures++;
                if (ordinarySpawnFailures == 12)
                {
                    Debug.LogWarning($"Outbreak wave {OutbreakWave}: no reachable safe spawn after {ordinarySpawnFailures} attempts. Pending={InfectedToSpawn}, alive={InfectedAlive}, doors={OpenDoors}, navReady={BotNavigation.Ready}");
                    RPC_CoopError("INFECTED ROUTE BLOCKED / MOVE TO ANOTHER OPEN AREA");
                }
                break;
            }
            bool questBoss = kind == InfectedKind.PatientZero && CoopQuestWave;
            EliteAffix elite = coopWaveElites != null && InfectedSpawnIndex < coopWaveElites.Length ? coopWaveElites[InfectedSpawnIndex] : EliteAffix.None;
            int health = questBoss ? InfectedRules.QuestBossHealth(ScalingWave, CoopSquadSize, OutbreakDifficulty)
                : kind == InfectedKind.PatientZero ? Mathf.RoundToInt(InfectedRules.BossHealth(ScalingWave, CoopSquadSize, OutbreakDifficulty) * InfectedRules.BossVariantHealthScale(OutbreakBossVariant))
                : InfectedRules.Health(kind, ScalingWave, OutbreakDifficulty, OutbreakModifier, OutbreakFinalWave);
            if (elite != EliteAffix.None) health = Mathf.CeilToInt(health * InfectedRules.EliteHealthScale);
            if (!SpawnInfected(kind, position, health, questBoss, elite))
            {
                ordinarySpawnFailures++;
                if (ordinarySpawnFailures == 1 || ordinarySpawnFailures == 12)
                    Debug.LogWarning($"Outbreak wave {OutbreakWave}: network spawn failed for {kind} at {position}; pending={InfectedToSpawn}");
                break;
            }
            ordinarySpawnFailures = 0;
            InfectedSpawnIndex++;
            InfectedToSpawn--;
        }
    }

    // This wave's deterministic composition: the Vault encounter's, or the usual one
    private List<InfectedKind> CoopWaveComposition()
    {
        if (IsOperation)
        {
            if (coopWavePlan == null || plannedWave != OutbreakWave || plannedEncounter != ActiveEncounter || plannedStreak != AlarmStreak)
            {
                plannedWave = OutbreakWave;
                plannedEncounter = ActiveEncounter;
                plannedStreak = AlarmStreak;
                int streak = Mathf.Max(0, AlarmStreak - 1);
                coopWavePlan = OperationRules.BuildEncounter(ActiveEncounter, ThreatLevel, CoopSquadSize, OutbreakDifficulty, CoopPoweredWave,
                    OutbreakRunSeed, streak, OutbreakModifier, OutbreakEncounter);
                coopWaveElites = InfectedRules.ApplyElites(coopWavePlan, OperationRules.CompositionWave(ThreatLevel), OutbreakRunSeed + (int)ActiveEncounter,
                    OutbreakFinalWave, OperationRules.IsBoss(ActiveEncounter));
            }
            return coopWavePlan;
        }
        if (coopWavePlan == null || plannedWave != OutbreakWave || plannedQuest != CoopQuestWave)
        {
            plannedWave = OutbreakWave;
            plannedQuest = CoopQuestWave;
            WaveEncounter encounter = InfectedRules.EncounterFor(OutbreakWave, OutbreakRunSeed, OutbreakFinalWave == WaveRules.FacilityFinalWave, CoopPoweredWave, CoopQuestWave);
            coopWavePlan = CoopQuestWave
                ? InfectedRules.BuildQuestEncounter(OutbreakWave, CoopSquadSize, OutbreakDifficulty, CoopPoweredWave, OutbreakRunSeed)
                : InfectedRules.BuildWave(OutbreakWave, CoopSquadSize, OutbreakDifficulty, CoopPoweredWave,
                    encounter != WaveEncounter.None ? WaveModifier.None : InfectedRules.WaveModifierFor(OutbreakWave, CoopQuestWave, OutbreakRunSeed), OutbreakRunSeed, encounter);
            coopWaveElites = InfectedRules.ApplyElites(coopWavePlan, OutbreakWave, OutbreakRunSeed, OutbreakFinalWave, CoopQuestWave);
        }
        return coopWavePlan;
    }

    private bool BossAlive()
    {
        foreach (InfectedDrone enemy in InfectedDrone.All)
            if (enemy != null && !enemy.IsDead && enemy.Kind == InfectedKind.PatientZero) return true;
        return false;
    }

    // Host: a Splitter elite breaks into frail Standards where it fell (while there's room)
    internal void SplitInfected(Vector3 at)
    {
        if (!HasStateAuthority || !CoopCombatActive) return;
        int health = Mathf.Max(1, Mathf.RoundToInt(InfectedRules.Health(InfectedKind.Standard, ScalingWave, OutbreakDifficulty, WaveModifier.None, OutbreakFinalWave) * InfectedRules.SplitterHealth));
        for (int i = 0; i < InfectedRules.SplitterCount && SpawnSlots(1) > 0; i++)
        {
            float angle = (Runner.Tick.Raw * 53 + i * 180f) * Mathf.Deg2Rad;
            Vector3 point = at + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 1.2f;
            if (!BotNavigation.Snap(point, 2.5f, out Vector3 ground)) continue;
            SpawnInfected(InfectedKind.Standard, ground + Vector3.up * 0.1f, health);
        }
    }

    // Host: one infected (Patient Zero with its armour; the quest's in its first phase; an elite's affix)
    private bool SpawnInfected(InfectedKind kind, Vector3 position, int health, bool questBoss = false, EliteAffix elite = EliteAffix.None,
        bool noScrap = false, bool directorSpecial = false)
    {
        if (infectedPrefab == null) return false;
        NetworkObject spawned = Runner.Spawn(infectedPrefab, position, Quaternion.identity, PlayerRef.None, (_, body) =>
        {
            InfectedDrone infected = body.GetComponent<InfectedDrone>();
            if (infected == null)
            {
                Debug.LogError("Outbreak: Infected Drone prefab has no InfectedDrone component.");
                return;
            }
            infected.Kind = kind;
            infected.Health = health;
            infected.SpawnHealth = health;
            infected.Elite = elite;
            infected.NoScrap = noScrap;
            infected.DirectorSpecial = directorSpecial;
            if (kind == InfectedKind.PatientZero)
            {
                infected.ArmorPlates = InfectedRules.BossArmorPlates;
                infected.PlateHealth = Mathf.Max(1, Mathf.RoundToInt(InfectedRules.BossPlateHealth(health) * InfectedRules.BossVariantPlateScale(questBoss ? BossVariant.PatientZero : OutbreakBossVariant)));
                infected.QuestBoss = questBoss;
                infected.BossPhase = (byte)(questBoss ? 1 : 0);
            }
        });
        if (spawned == null) return false;
        InfectedAlive++;
        return true;
    }

    private bool HasNavigableSurvivor()
    {
        foreach (Player player in Player.All)
            if (player != null && player.Object != null && player.Object.IsValid && !player.IsDead
                && BotNavigation.Snap(player.transform.position, 4f, out _)) return true;
        return false;
    }

    private void ReportCoopStartupWait()
    {
        if (!coopStartupDiagnostic.ExpiredOrNotRunning(Runner)) return;
        coopStartupDiagnostic = TickTimer.CreateFromSeconds(Runner, 5f);
        string reason = pendingSpawns.Count > 0 ? "waiting for squad deployment"
            : !BotNavigation.Ready ? "building navigation"
            : LivingSurvivors() == 0 ? "no living survivor"
            : "no navigable survivor ground";
        Debug.LogWarning($"Outbreak wave {OutbreakWave + 1} startup: {reason}; pending players={pendingSpawns.Count}, living={LivingSurvivors()}, navReady={BotNavigation.Ready}, navRetried={coopNavRetried}");
    }

    private int LivingSurvivors()
    {
        int alive = 0;
        foreach (Player player in Player.All)
        {
            if (player != null && player.Object != null && player.Object.IsValid && !player.IsDead) alive++;
        }
        return alive;
    }

    private void BeginCoopPreparation()
    {
        OutbreakPhase = CoopPhase.Preparing;
        CoopLastStand = TickTimer.None;
        CoopDeadline = TickTimer.CreateFromSeconds(Runner, HasReactorPowerSystem ? WaveRules.FacilityPreparationSeconds : WaveRules.PreparationSeconds);
        VaultGatherTicks = TicksFor(QuestRules.VaultGatherBudgetSeconds);
        pendingCoopReady.Clear();
        pendingCoopUpgradePicks.Clear();
        foreach (PlayerRef player in StatsKeys())
        {
            if (Stats.TryGet(player, out PlayerStats stats))
            {
                stats.CoopReady = false;
                Stats.Set(player, stats);
            }
            Player body = Player.FindPlayer(player);
            if (body == null || body.IsDead) ScheduleSpawn(player);
            else body.RecoverForCoop();
        }
    }

    private bool TrySpawnGround(Transform marker, out Vector3 ground)
    {
        ground = default;
        if (marker == null) return false;
        // Containment generator authors every spawn at floor + SPAWN_LIFT (1.2 m).
        if (FacilityBalanceEnabled)
            return BotNavigation.SnapOnDeck(marker.position - Vector3.up * 1.2f, 2f, 0.45f, out ground);
        return BotNavigation.Snap(marker.position, 4f, out ground);
    }

    private static bool InfectedSpawnOccupied(Vector3 ground)
    {
        foreach (InfectedDrone enemy in InfectedDrone.All)
            if (enemy != null && !enemy.IsDead && (enemy.transform.position - ground).sqrMagnitude < 1f) return true;
        return false;
    }

    private bool TryInfectedSpawn(out Vector3 position, Vector3? focus = null, bool breach = true, bool fallback = false)
    {
        position = default;
        spawnWaitingOnBreach = false;
        float best = float.MinValue;
        bool found = false;
        int entrance = -1;
        // Existing spawn markers, snapped to the same walkable mesh used by competitive bots.
        foreach (Transform point in InfectedSpawnPoints())
        {
            if (!TrySpawnGround(point, out Vector3 ground) || InfectedSpawnOccupied(ground)) continue;
            // Cheap distance rejection first, then line of sight for the existing score.
            float nearest = float.MaxValue;
            foreach (Player player in Player.All)
            {
                if (player == null || player.IsDead || player.Object == null || !player.Object.IsValid) continue;
                nearest = Mathf.Min(nearest, (player.transform.position - ground).sqrMagnitude);
            }
            float min = fallback ? 2.5f : CoopRules.InfectedSpawnMinDistance;
            if (nearest == float.MaxValue || nearest < min * min) continue;
            bool seen = false;
            Vector3 body = ground + Vector3.up * 1.3f;
            foreach (Player player in Player.All)
            {
                if (player == null || player.IsDead || player.Object == null || !player.Object.IsValid) continue;
                if (!Physics.Linecast(player.EyePosition, body, Player.WorldMask, QueryTriggerInteraction.Ignore)) { seen = true; break; }
            }
            // Out of sight and at a middle distance first; seeded jitter breaks ties deterministically
            int jitter = Runner.Tick.Raw + InfectedToSpawn * 17 + point.GetSiblingIndex() * 31;
            float score = CoopRules.InfectedSpawnScore(Mathf.Sqrt(nearest), seen, jitter);
            if (focus.HasValue) score -= Vector3.Distance(ground, focus.Value) * 2f;
            int candidateEntrance = BreachEntranceIndex(point);
            if (breach && candidateEntrance >= 0) score += BreachStageRules.Priority(EntranceStage[candidateEntrance]);
            if (score <= best) continue;
            // A lower-scoring entrance cannot replace an already reachable winner.
            // Only now pay for full NavMesh path searches; ties retain the original order.
            if (!SpawnCanReachSurvivor(ground)) continue;
            if (!fallback && focus.HasValue && (!BotNavigation.FindPath(ground, focus.Value,
                coopSpawnPath ??= new UnityEngine.AI.NavMeshPath(), out bool focusReachable) || !focusReachable)) continue;
            best = score;
            entrance = candidateEntrance;
            position = ground + Vector3.up * 0.1f;
            found = true;
        }
        // If the authored entrances fail, use existing map spawn points only when reachable,
        // unoccupied and safely separated. Never consume a wave slot without a successful spawn.
        if (!found && fallback)
        {
            foreach (Transform point in spawnPoints)
            {
                if (!TrySpawnGround(point, out Vector3 ground) || InfectedSpawnOccupied(ground)) continue;
                if (!RecoverySpawnSafe(ground) || !SpawnCanReachSurvivor(ground)) continue;
                position = ground + Vector3.up * 0.1f;
                return true;
            }
            // All authored markers may be occupied or isolated by a locked gate. Search a
            // bounded ring on the same reachable deck as a survivor instead of stalling the wave.
            // Never open a door or decrement the remaining budget to recover.
            // Generic Outbreak maps (including Test Site 07) may have only player spawn anchors.
            if (TryNearbyRecoverySpawn(out position)) return true;
        }
        return found && (!breach || TryBreachEntrance(entrance));
    }

    private bool RecoverySpawnSafe(Vector3 ground)
    {
        if (InfectedSpawnOccupied(ground)) return false;
        foreach (Player player in Player.All)
        {
            if (player == null || player.IsDead || player.Object == null || !player.Object.IsValid) continue;
            Vector3 delta = player.transform.position - ground;
            // Measure horizontal separation so an airborne player cannot be spawned underneath.
            if (!EncounterReliability.RecoverySeparated(delta.x * delta.x + delta.z * delta.z, delta.y)) return false;
        }
        return !Physics.CheckCapsule(ground + Vector3.up * 0.55f, ground + Vector3.up * 1.55f,
            0.4f, Player.WorldMask, QueryTriggerInteraction.Ignore);
    }

    private bool TryNearbyRecoverySpawn(out Vector3 position)
    {
        position = default;
        foreach (Player survivor in Player.All)
        {
            if (survivor == null || survivor.IsDead || survivor.IsDowned || survivor.Object == null || !survivor.Object.IsValid) continue;
            if (!BotNavigation.Snap(survivor.transform.position, 3f, out Vector3 floor)) continue;
            for (int ring = 0; ring < 3; ring++)
            {
                float radius = 5f + 3f * ring;
                for (int i = 0; i < 12; i++)
                {
                    float angle = (i + (InfectedSpawnIndex % 12)) * Mathf.PI / 6f;
                    Vector3 probe = floor + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
                    if (!BotNavigation.SnapOnDeck(probe, 1.25f, 0.6f, out Vector3 ground) || !RecoverySpawnSafe(ground)) continue;
                    if (!BotNavigation.FindPath(ground, floor, coopSpawnPath ??= new UnityEngine.AI.NavMeshPath(), out bool complete) || !complete) continue;
                    position = ground + Vector3.up * 0.1f;
                    return true;
                }
            }
        }
        return false;
    }

    private bool SpawnCanReachSurvivor(Vector3 ground)
    {
        foreach (Player player in Player.All)
        {
            if (player == null || player.IsDead || player.Object == null || !player.Object.IsValid) continue;
            if (BotNavigation.FindPath(ground, player.transform.position,
                coopSpawnPath ??= new UnityEngine.AI.NavMeshPath(), out bool complete) && complete) return true;
        }
        return false;
    }

    private UnityEngine.AI.NavMeshPath coopSpawnPath; // Created on first use: Unity forbids NavMeshPath in field initializers.

    internal bool TryRecoverInfected(InfectedKind kind, out Vector3 position)
    {
        position = default;
        if (!HasStateAuthority || !CoopCombatActive) return false;
        return (kind == InfectedKind.PatientZero && TryArenaSpawn(out position)) || TryInfectedSpawn(out position, null, false, true);
    }

    internal void InfectedKilled(PlayerRef attacker, string weapon, bool capshot, InfectedKind kind, Vector3 position, bool questBoss = false, bool elite = false,
        bool noScrap = false)
    {
        if (!HasStateAuthority || !CoopCombatActive) return;
        FacilityContractKill(kind, position);
        if (kind == InfectedKind.PatientZero)
        {
            if (FacilityBalanceEnabled) ContainmentBossCount++;
            BossDefeated(questBoss ? BossVariant.PatientZero : OutbreakBossVariant);
        }
        if (questBoss) QuestBossDefeated();
        if (!Stats.ContainsKey(attacker)) return;
        ChangeStats(attacker, 1, 0);
        if (capshot) CountCapshot(attacker);
        // Overcharger arcs finish infected without breaking the attacker's Capshot Chain
        int scrap = AwardCoopKill(attacker, kind, capshot, weapon == SnatchWeaponName, KeepsChain(weapon), out int chain, elite ? InfectedRules.EliteBonusScrap : 0, noScrap);
        RPC_CoopElimination(attacker, weapon, capshot, scrap, (byte)Mathf.Min(chain, 255), kind, elite);
        // Bursts don't set off more bursts
        if (capshot && weapon != ChainReactionWeaponName && CoopRules.Level(CoopUpgradesOf(attacker), CoopUpgrade.ChainReaction) > 0)
            ChainReaction(attacker, position);
        if (capshot && CoopRules.Level(CoopUpgradesOf(attacker), CoopUpgrade.ArcCapshot) > 0)
            ArcCapshot(attacker, position);
        if (!KeepsChain(weapon)) SiphonHeal(attacker);
    }

    internal void PlayerDowned(PlayerRef player)
    {
        if (!HasStateAuthority || !CoopCombatActive) return;
        if (Stats.TryGet(player, out PlayerStats stats))
        {
            stats.Downs++;
            Stats.Set(player, stats);
        }
        RPC_CoopDowned(player);
    }

    // reviver: the teammate who brought them back (None for the solo self-revive)
    internal void PlayerRevived(PlayerRef player, PlayerRef reviver)
    {
        if (!HasStateAuthority || !CoopCombatActive) return;
        if (reviver != player && Stats.TryGet(reviver, out PlayerStats stats))
        {
            stats.Revives++;
            Stats.Set(reviver, stats);
        }
        Player revived = Player.FindPlayer(player);
        if (revived != null) RevivePulse(reviver, revived.transform.position);
        RPC_CoopRevived(player);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_CoopDowned(PlayerRef player)
    {
        // The local player's own prompt and countdown are on the downed overlay (FeedbackUI.Downed);
        // the squad hears a warning and is told who and how (the marker shows where, Manager.CoopHud.cs)
        if (player == Runner.LocalPlayer) return;
        ShowMessage($"{CoopName(player)} DOWNED  /  HOLD {SnatchKey()} NEAR THEM TO REVIVE");
        GameSfx.Play2D(GameSfx.SquadmateDown, 0.05f);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_CoopRevived(PlayerRef player)
    {
        bool me = player == Runner.LocalPlayer;
        ShowMessage(me ? "REVIVED / GET BACK IN THE FIGHT" : $"{CoopName(player)} REVIVED");
        Player body = Player.FindPlayer(player);
        if (me) GameSfx.Play2D(GameSfx.Revived, 0.06f);
        else if (body != null) GameSfx.PlayAt(GameSfx.Revived, body.transform.position, 0.092f, 30f);
    }

    // Eliminated during a wave: the map camera follows a living squadmate (MapCamera.Follow), Fire or Jump
    // moves on to the next. The directed shots come back once nobody is left to follow, and for the results.
    private PlayerRef spectating = PlayerRef.None;
    private MapCamera spectateCamera;
    private readonly List<Player> spectateCandidates = new List<Player>();

    private void UpdateCoopSpectate()
    {
        if (spectateCamera == null && mapcam != null) spectateCamera = mapcam.GetComponent<MapCamera>();
        Player target = null;
        if (Player.Local == null && !matchEnded && State == GameState.Playing && Object != null && Object.IsValid)
        {
            spectateCandidates.Clear();
            foreach (Player player in Player.All)
            {
                if (player != null && player.Object != null && player.Object.IsValid && !player.IsDead)
                    spectateCandidates.Add(player);
            }
            spectateCandidates.Sort((a, b) => a.Owner.PlayerId.CompareTo(b.Owner.PlayerId));
            int index = spectateCandidates.FindIndex(p => p.Owner == spectating);
            if (spectateCandidates.Count > 0)
            {
                bool next = !MenuDialog.IsOpen && !Pause.paused && (GameInput.Pressed(GameInput.Fire) || GameInput.Pressed(GameInput.Jump));
                if (index < 0) index = 0;
                else if (next) index = (index + 1) % spectateCandidates.Count;
                target = spectateCandidates[index];
            }
        }
        spectating = target != null ? target.Owner : PlayerRef.None;
        if (spectateCamera != null) spectateCamera.Follow = target != null ? target.transform : null;
    }

    // The spectating line for the prompt (UpdateCoopMap), or null
    private string CoopSpectatePrompt()
    {
        if (spectating == PlayerRef.None) return null;
        string next = TouchControls.UsingTouch ? "" : $"  ·  [{KeyFor(GameInput.Fire)}] NEXT";
        return $"SPECTATING {CoopName(spectating)}{next}";
    }

    // A squadmate's name for prompts and messages
    internal string CoopName(PlayerRef player) =>
        Stats.TryGet(player, out PlayerStats stats) && stats.Username.ToString().Length > 0 ? stats.Username.ToString() : "SQUADMATE";

    internal void ApplyPendingCoopPlayerState(PlayerRef player, Player body)
    {
        if (body == null || !pendingCoopPlayerRestore.TryGetValue(player, out CoopPlayerCarry carry)) return;
        pendingCoopPlayerRestore.Remove(player);
        body.RestoreHealthForMigration(carry.health, carry.repairUsed);
        if (carry.downed) body.RestoreDownedForMigration(carry.bleedOutLeft);
    }

    private float nextCoopScoreRefresh;

    // Local, every frame: the wave's lull, surge and marked stragglers, and each kind of elite the first
    // time it shows up in a wave, are announced once
    private int cuedWave = -1;
    // One fight: a wave, or on Containment an encounter (alarms in a row are separate fights)
    private int FightKey => OutbreakWave * 1024 + (int)ActiveEncounter * 32 + AlarmStreak;
    private byte cuedStage;
    private bool cuedStragglers;
    private int cuedElites;

    private void UpdateWaveCues()
    {
        if (OutbreakPhase != CoopPhase.WaveActive) return;
        if (cuedWave != FightKey)
        {
            cuedWave = FightKey;
            cuedStage = WaveRules.StageBuildUp;
            cuedStragglers = false;
            cuedElites = 0;
        }
        if (cuedStage != WaveStage)
        {
            cuedStage = WaveStage;
            if (WaveStage == WaveRules.StageLull)
            {
                ShowMessage("LULL / REGROUP, RELOAD AND REVIVE");
                GameSfx.Play2D(GameSfx.CapSaved, 0.038f, 0.9f);
            }
            else if (WaveStage == WaveRules.StageSurge)
            {
                FeedbackUI.Callout("FINAL SURGE", "THE REST OF THE WAVE IS COMING IN", 2, false, false, priority: HudAttention.Priority.High);
                GameSfx.Play2D(GameSfx.Alert, 0.04f, 0.85f);
            }
        }
        bool marked = StragglersMarked;
        if (marked && !cuedStragglers)
        {
            int left = InfectedDrone.All.Count;
            ShowMessage(left == 1 ? "LAST INFECTED MARKED / IT'S COMING FOR YOU" : $"LAST {left} INFECTED MARKED / THEY'RE COMING FOR YOU");
            GameSfx.Play2D(GameSfx.PingEnemy, 0.05f);
        }
        cuedStragglers = marked;
    }

    // Every machine, as a Latcher clings on: the victim is told how to shake it off, the squad to hit it
    internal void LatcherCue(PlayerRef victim)
    {
        if (!IsCoop || Object == null || !Object.IsValid) return;
        if (victim == Runner.LocalPlayer)
        {
            FeedbackUI.Callout("LATCHER ON YOUR BACK", $"SHOVE {SnatchKey()} x{InfectedRules.LatchShakes} TO SHAKE IT OFF, OR A SQUADMATE CAN HIT IT", 2, false, false, priority: HudAttention.Priority.Urgent);
            GameSfx.Play2D(GameSfx.Alert, 0.04f, 1.2f);
        }
        else ShowMessage($"{CoopName(victim)} HAS A LATCHER  /  SHOOT IT OFF THEIR BACK", PopupQueue.Kind.Urgent);
    }

    // Every machine, as an elite spawns: names its affix the first time this wave
    internal void NoteEliteSeen(EliteAffix affix)
    {
        if (!IsCoop || Object == null || !Object.IsValid) return;
        if (cuedWave != FightKey) { cuedWave = FightKey; cuedStage = WaveStage; cuedStragglers = false; cuedElites = 0; }
        int bit = 1 << (int)affix;
        if ((cuedElites & bit) != 0) return;
        cuedElites |= bit;
        ShowMessage($"ELITE {InfectedRules.EliteName(affix)} / {InfectedRules.EliteBlurb(affix)}");
        GameSfx.Play2D(GameSfx.PingEnemy, 0.045f, 0.8f);
    }

    private void UpdateCoopHud()
    {
        if (!IsCoop) return;
        UpdateCoopSpectate();
        UpdateCoopPingInput();
        UpdateCoopMap();
        UpdateCoopUpgrades();
        UpdateCoopHudPanels();
        ReconcileContainmentRewards(false);
        UpdateWaveCues();
        UpdateBileMarks();
        UpdateExtractionZone();
        if (Time.unscaledTime >= nextCoopScoreRefresh || announcedCoopPhase != OutbreakPhase || announcedCoopWave != FightKey)
        {
            nextCoopScoreRefresh = Time.unscaledTime + 0.1f;
            RefreshCoopScoreLabel();
        }
        if (announcedCoopPhase == OutbreakPhase && announcedCoopWave == FightKey) return;
        announcedCoopPhase = OutbreakPhase;
        announcedCoopWave = FightKey;
        // Encounter cards and cues are presented by the local HUD's replicated-state observer.
        // Keep the existing progression receipt path independent of presentation visibility.
        if (OutbreakPhase == CoopPhase.Preparing) RecordCoopWave(OutbreakWave);
    }

    private void RefreshCoopScoreLabel()
    {
        string label = OutbreakPhase == CoopPhase.Preparing
            ? IsOperation ? "PREPARATION" : $"NEXT WAVE IN {Mathf.CeilToInt(CoopDeadline.RemainingTime(Runner) ?? 0f)}"
            : OutbreakPhase == CoopPhase.WaveActive ? $"{InfectedAlive + InfectedToSpawn + DirectorHordePending} INFECTED REMAIN"
                + (OutbreakEncounter != WaveEncounter.None ? $"  ·  {InfectedRules.EncounterName(OutbreakEncounter)}" : OutbreakModifier != WaveModifier.None ? $"  ·  {InfectedRules.ModifierName(OutbreakModifier)}" : "")
                + (StragglersMarked ? "  ·  STRAGGLERS MARKED" : WaveStage == WaveRules.StageSurge ? "  ·  FINAL SURGE" : WaveStage == WaveRules.StageLull ? "  ·  LULL" : "")
            : OutbreakPhase == CoopPhase.Victory ? CoopExtracted ? "SQUAD EXTRACTED" : "CORRUPTION CONTAINED"
            : OutbreakPhase == CoopPhase.Defeat ? "SQUAD ELIMINATED" : "SURVIVE TOGETHER";
        if (OutbreakPhase == CoopPhase.Preparing && CoopDeadline.Expired(Runner)) label = "DEPLOYING SQUAD / PREPARING ENCOUNTER";
        // An operation's countdown card already shows it (UpdateEncounterStatus)
        if (CanReadyForCoop && !IsOperation)
        {
            int ready = CoopReadyCount(out int humans);
            label += $"  ·  READY {ready}/{humans}";
        }
        if (DedicatedReactor) label = OutbreakPhase == CoopPhase.Preparing ? "REACTOR ASSAULT INCOMING" : ReactorAssaultActive ? "REACTOR ASSAULT / " + ReactorDefenseSecondsRemaining + "s DEFENSE" : "REACTOR ASSAULT / CLEAR REMAINING INFECTED";
        if (ExtractionStarted && OutbreakPhase == CoopPhase.WaveActive) label = ExtractionLabel;
        if (CoopMigrationPaused) label = "RECONNECTING SQUAD / ENCOUNTER PAUSED";
        int alarm = FacilityAlarmSeconds;
        if (alarm > 0)
        {
            label = alarm <= 5 ? "START AN OBJECTIVE" : !promptWorkshop && LocalUpgradeReady(false)
                ? LocalFreePicks > 0 ? "FREE UPGRADE" : "UPGRADE AT WORKSHOP"
                : "PREPARATION";
        }
        // During an exchange the right side already counts the remaining infected.
        // Retain combat modifiers, rescue information and contextual purchase costs.
        bool hideDetails = TouchFacilityCombat && !GameInput.Held(GameInput.Scoreboard) && !Pause.paused && !MenuDialog.IsOpen &&
            !OutbreakPromptShown && !DedicatedReactor && !ExtractionStarted &&
            OutbreakEncounter == WaveEncounter.None && OutbreakModifier == WaveModifier.None && !StragglersMarked &&
            WaveStage != WaveRules.StageSurge && WaveStage != WaveRules.StageLull;
        if (hideDetails) label = "";
        else if (Stats.ContainsKey(Runner.LocalPlayer)) label += $"  ·  {LocalScrap} SCRAP";
        int remainingInfected = InfectedAlive + InfectedToSpawn + DirectorHordePending;
        if (shownCoopLabel != label || ExtractionStarted || shownAlarmSeconds != alarm || shownInfected != remainingInfected)
        {
            shownInfected = remainingInfected;
            shownAlarmSeconds = alarm;
            shownCoopLabel = label;
            RefreshScoreStrip();
        }
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_CoopElimination([RpcTarget] PlayerRef target, string weapon, NetworkBool capshot, int scrap, byte chain, InfectedKind kind, NetworkBool elite)
    {
        Summary.Kill(weapon, capshot);
        string title = elite ? "ELITE" : kind == InfectedKind.Standard ? null :
            kind == InfectedKind.PatientZero ? InfectedRules.BossName(OutbreakBossVariant) :
            kind == InfectedKind.EnergyNode ? "ENERGY NODE" : kind.ToString().ToUpperInvariant();
        // A normal kill can break the chain before the previous stamp has faded.
        // Passive kills that preserve it still carry the current count.
        if (chain == 0 || (capshot && chain == 1)) HudFeedback.ResetOutbreakChain();
        FeedbackUI.KillAnnounced(title, capshot, 0, weapon == SnatchWeaponName);
        if (capshot && chain >= 2)
        {
            float window = CoopRules.ChainWindow + StationRules.ChainWindowBonus(CoopModsOf(target));
            if (!HudFeedback.ShowChainReward(chain, scrap, window))
                FeedbackUI.Callout($"CAPSHOT CHAIN X{chain}", $"+{scrap} SCRAP  ·  {window:0}s TO CONTINUE", Mathf.Min(3, chain), true, false);
        }
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_CoopDeath([RpcTarget] PlayerRef target, NetworkBool overrun)
    {
        Summary.Died();
        FeedbackUI.Died();
        ShowMessage(overrun ? "SQUAD OVERRUN" : !CoopCombatActive ? "RECOVERING DRONE"
            : IsOperation ? "ELIMINATED / RETURNING IN THE NEXT PREPARATION" : "ELIMINATED / RETURNING NEXT WAVE", overrun ? PopupQueue.Kind.Urgent : PopupQueue.Kind.Info);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_CoopError(string message)
    {
        Debug.LogError(message);
        ShowMessage(message, PopupQueue.Kind.Urgent);
    }

    private struct InfectedCarry
    {
        public Vector3 position;
        public Quaternion rotation;
        public int health;
        public int spawnHealth;
        public InfectedAttack bossAttack;
        public byte armorPlates;
        public int plateHealth;
        public InfectedKind kind;
        public bool questBoss;
        public byte bossPhase;
        public bool telegraphing;
        public Vector3 telegraphTargetPosition;
        public float attackLeft, summonLeft, phaseGraceLeft;
        public bool shielded;
        public EliteAffix elite;
        public bool noScrap, directorSpecial;
    }

    private struct CoopPlayerCarry
    {
        public bool downed, repairUsed;
        public float bleedOutLeft;
        public int health;
        public Vector3 position;
        public Quaternion rotation;
    }

    private void SaveCoop(MigrationCarry saved)
    {
        if (!IsCoop) return;
        saved.coopRunSeed = OutbreakRunSeed;
        saved.containmentRunId = ContainmentRunId;
        saved.containmentClearedWave = ContainmentClearedWave;
        saved.containmentBossCount = ContainmentBossCount;
        saved.facilityFund = FacilityFund;
        saved.facilityFundedThroughWave = FacilityFundedThroughWave;
        saved.facilityFundInitialized = FacilityFundInitialized;
        saved.coopSoloReviveUsed = SoloReviveUsed;
        saved.coopPhase = OutbreakPhase;
        saved.coopWave = OutbreakWave;
        saved.coopRemaining = InfectedToSpawn;
        saved.coopSpawnIndex = InfectedSpawnIndex;
        saved.coopWaveStage = WaveStage;
        saved.coopWaveLullTicks = WaveLullTicks;
        saved.coopStragglerTicks = StragglerTicks;
        SaveCoopDirector(saved);
        saved.coopSquadSize = CoopSquadSize;
        saved.coopPoweredWave = CoopPoweredWave;
        saved.coopPreparationLeft = SaveEncounterTimer(CoopDeadline);
        saved.coopSpawnLeft = SaveEncounterTimer(InfectedSpawnTimer);
        saved.coopExtractionSpawnLeft = SaveEncounterTimer(extractionSpawnTimer);
        saved.coopLastStandLeft = SaveEncounterTimer(CoopLastStand);
        saved.coopFallPosition = CoopFallPosition;
        saved.ordinarySpawnFailures = ordinarySpawnFailures;
        saved.reactorStallTicks = ReactorStallTicks;
        saved.coopExtracted = CoopExtracted;
        saved.coopDoors = OpenDoors;
        saved.coopDoorContributions = new int[CoopRules.MaxDoorId + 1];
        for (int door = 0; door < saved.coopDoorContributions.Length; door++)
            saved.coopDoorContributions[door] = DoorContributions[door];
        saved.barricades = new byte[CoopRules.MaxBreachEntrances];
        saved.entranceStages = new int[CoopRules.MaxBreachEntrances];
        for (int i = 0; i < saved.barricades.Length; i++) { saved.barricades[i] = BarricadeIntegrity[i]; saved.entranceStages[i] = EntranceStage[i]; }
        saved.coopCoolingTerminals = CoolingTerminalsActivated;
        saved.coopPowerDefenseStarted = PowerDefenseStarted;
        saved.dedicatedReactor = DedicatedReactor;
        saved.coopPowerDefenseTicks = PowerDefenseTicks;
        saved.reactorFault = ReactorFault;
        saved.reactorFaultsResolved = ReactorFaultsResolved;
        saved.reactorReinforcements = ReactorReinforcements;
        saved.reactorReinforcementLeft = SaveEncounterTimer(ReactorReinforcementTimer);
        saved.coopPowerRestored = CoopPowerRestored;
        SaveCoopTraps(saved);
        SaveFacilitySystems(saved);
        saved.secretArchives = SecretArchives;
        saved.secretRelayProgress = SecretRelayProgress;
        saved.secretPuzzleComplete = SecretPuzzleComplete;
        saved.secretRunTicks = SecretRunTicks;
        SaveCoopQuest(saved);
        SaveOperation(saved);
        saved.coopSurvivors = new HashSet<int>();
        saved.coopPlayers = new Dictionary<int, CoopPlayerCarry>();
        foreach (Player player in Player.All)
        {
            if (player != null && !player.IsDead && player.Object != null && player.Object.IsValid)
            {
                saved.coopSurvivors.Add(player.ActorId);
                saved.coopPlayers[player.ActorId] = new CoopPlayerCarry
                {
                    downed = player.IsDowned,
                    bleedOutLeft = player.DownedTimeLeft,
                    health = player.Health,
                    repairUsed = player.CoopRepairUsed,
                    position = player.transform.position,
                    rotation = player.transform.rotation,
                };
            }
        }
        saved.infected = new List<InfectedCarry>();
        foreach (InfectedDrone enemy in InfectedDrone.All)
        {
            if (enemy == null || enemy.IsDead) continue;
            saved.infected.Add(new InfectedCarry
            {
                position = enemy.transform.position, rotation = enemy.transform.rotation, health = enemy.Health,
                spawnHealth = enemy.SpawnHealth, bossAttack = enemy.BossAttack,
                armorPlates = enemy.ArmorPlates, plateHealth = enemy.PlateHealth,
                telegraphing = enemy.Telegraphing, kind = enemy.Kind,
                questBoss = enemy.QuestBoss, bossPhase = enemy.BossPhase,
                telegraphTargetPosition = enemy.TelegraphTargetPosition,
                attackLeft = SaveEncounterTimer(enemy.AttackTimer),
                summonLeft = SaveEncounterTimer(enemy.SummonTimer), phaseGraceLeft = SaveEncounterTimer(enemy.PhaseGrace),
                shielded = enemy.Shielded, elite = enemy.Elite,
                noScrap = enemy.NoScrap, directorSpecial = enemy.DirectorSpecial,
            });
        }
    }

    private void RestoreCoop(MigrationCarry saved)
    {
        if (!IsCoop) return;
        coopResumeGrace = TickTimer.CreateFromSeconds(Runner, MigrationGraceSeconds);
        OutbreakRunSeed = saved.coopRunSeed;
        ContainmentRunId = saved.containmentRunId;
        ContainmentClearedWave = saved.containmentClearedWave;
        ContainmentBossCount = saved.containmentBossCount;
        FacilityFund = saved.facilityFund;
        FacilityFundedThroughWave = saved.facilityFundedThroughWave;
        FacilityFundInitialized = saved.facilityFundInitialized;
        SoloReviveUsed = saved.coopSoloReviveUsed;
        coopWavePlan = null;
        OutbreakPhase = saved.coopPhase;
        OutbreakWave = saved.coopWave;
        InfectedToSpawn = saved.coopRemaining;
        InfectedSpawnIndex = saved.coopSpawnIndex;
        WaveStage = saved.coopWaveStage;
        WaveLullTicks = saved.coopWaveLullTicks;
        StragglerTicks = saved.coopStragglerTicks;
        RestoreCoopDirector(saved);
        CoopSquadSize = saved.coopSquadSize;
        CoopPoweredWave = saved.coopPoweredWave;
        CoopDeadline = RestoreEncounterTimer(saved.coopPreparationLeft);
        InfectedSpawnTimer = RestoreEncounterTimer(saved.coopSpawnLeft);
        extractionSpawnTimer = RestoreEncounterTimer(saved.coopExtractionSpawnLeft);
        CoopLastStand = RestoreEncounterTimer(saved.coopLastStandLeft);
        CoopFallPosition = saved.coopFallPosition;
        ordinarySpawnFailures = saved.ordinarySpawnFailures;
        ReactorStallTicks = saved.reactorStallTicks;
        CoopExtracted = saved.coopExtracted;
        OpenDoors = saved.coopDoors;
        for (int door = 0; door <= CoopRules.MaxDoorId; door++)
        {
            int contribution = saved.coopDoorContributions != null && door < saved.coopDoorContributions.Length
                ? Mathf.Max(0, saved.coopDoorContributions[door])
                : 0;
            DoorContributions.Set(door, contribution);
        }
        for (int i = 0; i < CoopRules.MaxBreachEntrances; i++)
        {
            BarricadeIntegrity.Set(i, saved.barricades != null && i < saved.barricades.Length ? saved.barricades[i] : (byte)0);
            EntranceStage.Set(i, saved.entranceStages != null && i < saved.entranceStages.Length ? saved.entranceStages[i] : 0);
        }
        CoolingTerminalsActivated = saved.coopCoolingTerminals;
        PowerDefenseStarted = saved.coopPowerDefenseStarted;
        DedicatedReactor = saved.dedicatedReactor;
        PowerDefenseTicks = saved.coopPowerDefenseTicks;
        ReactorFault = saved.reactorFault;
        ReactorFaultsResolved = saved.reactorFaultsResolved;
        ReactorReinforcements = saved.reactorReinforcements;
        ReactorReinforcementTimer = RestoreEncounterTimer(saved.reactorReinforcementLeft);
        CoopPowerRestored = saved.coopPowerRestored;
        RestoreCoopTraps(saved);
        RestoreFacilitySystems(saved);
        SecretArchives = saved.secretArchives;
        SecretRelayProgress = saved.secretRelayProgress;
        SecretPuzzleComplete = saved.secretPuzzleComplete;
        SecretRunTicks = saved.secretRunTicks;
        secretRequests.Clear();
        RestoreCoopQuest(saved);
        RestoreOperation(saved);
        PowerConsoleContested = false;
        pendingInfectedRestore = saved.infected;
        returningSurvivors = saved.coopSurvivors;
        returningCoopPlayers = saved.coopPlayers;
        pendingCoopPlayerRestore.Clear();
        // Grace established before restoring deadlines.
    }
}

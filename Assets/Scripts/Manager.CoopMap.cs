// Outbreak on sectioned maps (Containment 09, built by OfficeMap, which hands the layout over in
// SetCoopMap): team-funded scrap doors (with Scrap for damage and objectives), blast doors that open
// when the first boss wave starts, the Vault's door sealed until the main quest unseals it
// (Manager.CoopQuest.cs), infected coming in only at spawn points in open sections, Patient
// Zero landing in the boss arena, Workshop terminals, a weapon-energy refill, the Reactor
// cooling/defense objective and what restored power switches on: powered doors, arc traps, launch
// pads and the containment failure's tougher waves. Stations, the Weapon Overcharger and bought trap
// discharges are in Manager.CoopStations.cs.
// Host validates and owns progress; networked objective and door state is carried through migration.
// Everyone follows synced door blocks, prompts and power indicators. A door's collider goes the
// moment it opens; its sinking animation and sounds, and the objective visuals, are cosmetic.
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.UI;

public class CoopMapDoor
{
    public int id;
    public int cost;
    // "route", "powered" (requires Reactor power), "vault" (sealed until the main quest decodes the
    // transmission, Manager.CoopQuest.cs), legacy "power", or "boss"
    public string effect;
    public string name;
    public Bounds bounds;
    // The door's unscaled root (block, labels and leaf detail) and where it stands when closed
    public GameObject body;
    public Collider collider;
    public Vector3 restPosition;
    // Sinking into the floor (cosmetic), run by this Manager
    public bool opening;
    public MonoBehaviour sinker;
    public bool ForSale => cost > 0 && effect != BossEffect;
    public const string BossEffect = "boss";
    public const string PowerEffect = "power";
    public const string PoweredEffect = "powered";
    public const string VaultEffect = "vault";
    public const int PowerVisualId = -1;
    public const int CoolingVisualStartId = -2;
    // Containment 09's spreading corruption: shown ("open") from infection stage 1, 2 and 3
    // (AtmosphereRules.InfectionStage) for ids -10, -11 and -12
    public const int InfectionVisualStartId = -10;
}

// Detail shown while a door is closed (status lights, emergency power) or once it's open
public class CoopMapDoorVisual
{
    public int id;
    public bool whenOpen;
    public GameObject body;
}

public struct CoopMapSpawn
{
    public Transform point;
    // The door that opens its section (0: open from the start)
    public int door;
    public Transform leaf;
    public Vector3 leafRest;
    public Vector3 leafTravel;
    public FacilityEntrance entrance;
    public GameObject breachCore;
    public GameObject warning;
    public GameObject[] bars;
}

public class CoopMapTrap
{
    public Bounds bounds;
    public int phaseOffsetTicks;
    // Only discharges once bought (Manager.CoopStations.cs); otherwise on its periodic cycle too
    public bool paidOnly;
    public GameObject warningVisual;
    public GameObject activeVisual;
}

public partial class Manager
{
    private struct CoopPowerRequest
    {
        public byte terminal;
        public bool startDefense;
    }

    // Doors opened so far: bit n for door id n (CoopRules.IsDoorOpen)
    [Networked] public ushort OpenDoors { get; set; }
    // Scrap contributed to each door, indexed by door id
    [Networked, Capacity(CoopRules.MaxDoorId + 1)] private NetworkArray<int> DoorContributions => default;
    [Networked] private byte CoolingTerminalsActivated { get; set; }
    [Networked] private NetworkBool PowerDefenseStarted { get; set; }
    [Networked] private NetworkBool DedicatedReactor { get; set; }
    [Networked] private int PowerDefenseTicks { get; set; }
    [Networked] private int ReactorStallTicks { get; set; }
    [Networked] private NetworkBool CoopPowerRestored { get; set; }
    [Networked] private NetworkBool PowerConsoleContested { get; set; }
    [Networked] private byte ReactorFaultsResolved { get; set; }
    // 0 = no fault; otherwise the affected cooling terminal index + 1.
    [Networked] private byte ReactorFault { get; set; }
    [Networked] private int ReactorReinforcements { get; set; }
    [Networked] private TickTimer ReactorReinforcementTimer { get; set; }
    private bool ReactorAssaultActive => HasReactorPowerSystem && PowerDefenseStarted && !PowerRestored;

    [Networked, Capacity(CoopRules.MaxBreachEntrances)] private NetworkArray<byte> BarricadeIntegrity => default;
    [Networked, Capacity(CoopRules.MaxBreachEntrances)] private NetworkArray<int> EntranceStage => default;
    private bool spawnWaitingOnBreach;
    private float breachRetrySeconds;
    private readonly Dictionary<PlayerRef, byte> pendingBarricades = new Dictionary<PlayerRef, byte>();
    private readonly float[] entranceFlashUntil = new float[CoopRules.MaxBreachEntrances];
    private readonly float[] entranceOpenUntil = new float[CoopRules.MaxBreachEntrances];
    private int promptBarricade = -1;

    private const float DoorSinkSeconds = 1.1f;
    private const int RequiredCoolingTerminals = 3;
    private const int ReactorDefenseSeconds = QuestRules.ReactorDefenseDuration;
    private const int TrapPeriodTicks = 320;
    private const int TrapWarningTicks = 60;
    private const int TrapActiveTicks = 40;
    private const int TrapPlayerDamage = 25;
    private const int TrapInfectedDamage = 40;
    private const string TrapWeaponName = "Arc Grid";
    private const float CoolingTerminalReach = 3.2f;
    private const float PowerConsoleReach = 5f;
    private const float PowerContestReach = 4.5f;
    private readonly List<CoopMapDoor> coopDoors = new List<CoopMapDoor>();
    private readonly List<CoopMapDoorVisual> coopDoorVisuals = new List<CoopMapDoorVisual>();
    // Whether the doors have been shown once: later changes are seen happening, so they animate
    private bool coopDoorsShown;
    private readonly List<CoopMapSpawn> coopInfectedSpawns = new List<CoopMapSpawn>();
    private readonly List<CoopMapTrap> coopTraps = new List<CoopMapTrap>();
    private readonly List<Vector3> coopWorkshops = new List<Vector3>();
    private readonly List<Vector3> coopCoolingTerminals = new List<Vector3>();
    private readonly Dictionary<PlayerRef, byte> pendingDoorRequests = new Dictionary<PlayerRef, byte>();
    private readonly Dictionary<PlayerRef, CoopPowerRequest> pendingPowerRequests = new Dictionary<PlayerRef, CoopPowerRequest>();
    private readonly HashSet<PlayerRef> pendingAmmoRequests = new HashSet<PlayerRef>();
    private readonly List<Transform> infectedSpawnCandidates = new List<Transform>();
    private Vector3? coopArena;
    private Vector3? coopPowerConsole;
    private Vector3? coopAmmoStation;
    private ushort appliedDoors;
    private byte appliedCoolingTerminals;
    private byte appliedReactorFault;
    private bool appliedPowerRestored;
    private int appliedInfectionStage;
    private bool coopMapStateApplied;
    private CoopMapDoor promptDoor;
    private byte? promptCoolingTerminal;
    private bool promptPowerConsole;
    private bool promptAmmoStation;
    // At a Workshop terminal: the interaction opens the Workshop menu
    private bool promptWorkshop;
    private Text coopPrompt;

    public bool HasWorkshop => coopWorkshops.Count > 0;
    // The map sells doors: damage and objectives pay Scrap too (CoopRules.DamageScrap)
    private bool hasScrapDoors;
    private readonly List<PlayerRef> scrapRecipients = new List<PlayerRef>();
    private bool HasReactorPowerSystem =>
        coopCoolingTerminals.Count == RequiredCoolingTerminals && coopPowerConsole.HasValue;

    internal void SetCoopMap(List<CoopMapDoor> doors, List<CoopMapDoorVisual> visuals, List<CoopMapSpawn> infected,
        List<CoopMapTrap> traps, List<CoopMapStation> stations, List<Vector3> workshops, List<Vector3> coolingTerminals, Vector3? powerConsole,
        Vector3? ammoStation, Vector3? arena)
    {
        coopDoors.Clear();
        coopDoors.AddRange(doors);
        hasScrapDoors = coopDoors.Exists(door => door.ForSale);
        coopDoorVisuals.Clear();
        coopDoorVisuals.AddRange(visuals);
        coopDoorsShown = false;
        coopInfectedSpawns.Clear();
        coopInfectedSpawns.AddRange(infected);
        coopTraps.Clear();
        coopTraps.AddRange(traps);
        SetCoopStations(stations);
        coopWorkshops.Clear();
        coopWorkshops.AddRange(workshops);
        coopCoolingTerminals.Clear();
        coopCoolingTerminals.AddRange(coolingTerminals);
        coopPowerConsole = powerConsole;
        coopAmmoStation = ammoStation;
        coopArena = arena;
        appliedDoors = 0;
        pendingPowerRequests.Clear();
        pendingAmmoRequests.Clear();
        pendingDoorRequests.Clear();
        pendingBarricades.Clear();
        System.Array.Clear(entranceFlashUntil, 0, entranceFlashUntil.Length);
        System.Array.Clear(entranceOpenUntil, 0, entranceOpenUntil.Length);
        coopMapStateApplied = false;
    }

    // Power is restored by the Reactor objective; maps with the older power-door format still work.
    public bool PowerRestored
    {
        get
        {
            if (!IsCoop || Object == null || !Object.IsValid) return false;
            if (HasReactorPowerSystem) return CoopPowerRestored;
            foreach (CoopMapDoor door in coopDoors)
            {
                if (door.effect == CoopMapDoor.PowerEffect && CoopRules.IsDoorOpen(OpenDoors, door.id)) return true;
            }
            return false;
        }
    }

    // Whether the map has power to restore at all (the Reactor objective or an older power door)
    public bool HasPowerObjective => HasReactorPowerSystem || coopDoors.Exists(door => door.effect == CoopMapDoor.PowerEffect);

    // Launch pads run on Reactor power where the map has it
    public bool LaunchPadsPowered => !HasReactorPowerSystem || PowerRestored;

    private byte RequiredCoolingMask => (byte)((1 << coopCoolingTerminals.Count) - 1);
    private int ReactorDefenseTicksRequired => Mathf.CeilToInt(ReactorDefenseSeconds / Runner.DeltaTime);
    private int ReactorDefenseSecondsRemaining => Mathf.CeilToInt(
        Mathf.Max(0, ReactorDefenseTicksRequired - PowerDefenseTicks) * Runner.DeltaTime);

    private static bool NearObjective(Vector3 position, Vector3 target, float reach)
    {
        Vector3 offset = position - target;
        return Mathf.Abs(offset.y) < 3f && offset.x * offset.x + offset.z * offset.z <= reach * reach;
    }

    private bool PlayerNearObjective(PlayerRef player, Vector3 target, float reach)
    {
        Player body = Player.FindPlayer(player);
        return body != null && !body.IsDead && !body.IsDowned && NearObjective(body.transform.position, target, reach);
    }

    // Host tick: cooling terminals can be activated during a run; console progress only advances
    // while a living survivor is nearby and no infected is contesting it.
    private void TickCoopPower()
    {
        if (!HasStateAuthority || !Runner.IsForward || CoopMigrationPaused) return;
        TickBreachStages();
        ProcessCoopDoorRequests();
        ProcessCoopPowerRequests();
        ProcessCoopAmmoRequests();
        ProcessCoopStationRequests();
        TickBotSupport();
        ProcessCoopQuestRequests();
        ProcessBarricadeRequests();
        TickFacilitySystems();
        TickContainmentSecrets();
        if (State != GameState.Playing || CoopMigrationPaused || !HasReactorPowerSystem
            || PowerRestored || !PowerDefenseStarted) return;

        Vector3 console = coopPowerConsole.Value;
        bool defended = false;
        foreach (Player player in Player.All)
        {
            if (player != null && !player.IsDead && !player.IsDowned
                && NearObjective(player.transform.position, console, PowerConsoleReach))
            {
                defended = true;
                break;
            }
        }
        bool contested = false;
        foreach (InfectedDrone infected in InfectedDrone.All)
        {
            if (infected != null && !infected.IsDead
                && NearObjective(infected.transform.position, console, PowerContestReach))
            {
                contested = true;
                break;
            }
        }
        PowerConsoleContested = contested;
        if (!CoopCombatActive) return;
        bool holding = DedicatedReactor || ReactorSquadNearby();
        ReactorStallTicks = EncounterReliability.NextStall(ReactorStallTicks, defended && !contested && ReactorFault == 0, true, holding);
        if (ReactorStallTicks >= TicksFor(EncounterReliability.ReactorStallSeconds))
        {
            // Abort the stalled attempt, preserving cooling terminals so the squad can restart.
            PowerDefenseStarted = false; PowerDefenseTicks = 0; ReactorFault = 0;
            ReactorFaultsResolved = 0; ReactorReinforcements = 0; ReactorStallTicks = 0;
            PowerConsoleContested = false;
            RPC_ReactorStalled();
            return;
        }
        // Bounded local reinforcements supplement ordinary waves, never exceed the active cap.
        if (ReactorSquadNearby() && ReactorReinforcements > 0 && ReactorReinforcementTimer.ExpiredOrNotRunning(Runner))
        {
            ReactorReinforcementTimer = TickTimer.CreateFromSeconds(Runner, QuestRules.ReactorReinforcementSeconds);
            int count = SpawnSlots(Mathf.Min(ReactorReinforcements, 2));
            for (int i = 0; i < count; i++)
            {
                if (!TryInfectedSpawn(out Vector3 entry, console, true, InfectedAlive == 0))
                {
                    if (spawnWaitingOnBreach) ReactorReinforcementTimer = TickTimer.CreateFromSeconds(Runner, breachRetrySeconds);
                    break;
                }
                InfectedKind kind = ScalingWave >= 3 && ReactorReinforcements % 3 == 0 ? InfectedKind.Rusher : InfectedKind.Standard;
                if (SpawnInfected(kind, entry, InfectedRules.Health(kind, ScalingWave, OutbreakDifficulty, WaveModifier.None, OutbreakFinalWave))) ReactorReinforcements--;
            }
        }
        if (!defended || contested || ReactorFault != 0) return;

        int required = ReactorDefenseTicksRequired;
        PowerDefenseTicks = Mathf.Min(required, PowerDefenseTicks + 1);
        int fault = QuestRules.ReactorFaultAt(ReactorFaultsResolved, PowerDefenseTicks, required);
        if (fault >= 0)
        {
            ReactorFault = (byte)(1 + (fault + OutbreakRunSeed % RequiredCoolingTerminals) % RequiredCoolingTerminals);
            RPC_ReactorFault(ReactorFault);
            return;
        }
        if (PowerDefenseTicks >= required)
        {
            CoopPowerRestored = true;
            PacingMark("power restored");
            ReactorReinforcements = 0;
            PowerConsoleContested = false;
            AwardTeamScrap(CoopRules.PowerRestoredScrap, ScrapSource.Objective);
            RPC_ReactorPowerRestored();
        }
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ReactorStalled() => ShowMessage("REACTOR DEFENSE TIMED OUT / RESTART AT THE CONSOLE", PopupQueue.Kind.Urgent);

    private bool ReactorSquadNearby()
    {
        if (!ReactorAssaultActive) return false;
        foreach (Player body in Player.All)
        {
            if (body == null || body.IsBot || body.IsDead || body.IsDowned) continue;
            if ((body.transform.position - coopPowerConsole.Value).sqrMagnitude <= QuestRules.ReactorAssaultRadius * QuestRules.ReactorAssaultRadius) return true;
        }
        return false;
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ReactorFault(byte terminal)
    {
        GameSfx.Play2D(GameSfx.Alert, 0.045f);
        ShowMessage($"COOLANT FAILURE / RESTART TERMINAL {terminal}", PopupQueue.Kind.Urgent);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ReactorFaultRepaired(byte terminal)
    {
        GameSfx.Play2D(GameSfx.StationInstall, 0.6f);
        ShowMessage($"COOLANT TERMINAL {terminal} RESTORED / HOLD THE CONSOLE");
    }

    // Traps use the shared simulation tick for phase, so the warning and discharge match on every peer.
    // Only the host applies damage; no trigger callbacks or local timers decide gameplay. A bought trap
    // (Manager.CoopStations.cs) discharges every TrapBoostPeriodTicks instead, harder against infected;
    // a paid-only trap discharges only then.
    private void TickCoopTraps()
    {
        if (!HasStateAuthority || !Runner.IsForward || State != GameState.Playing || CoopMigrationPaused) return;
        TickCoopTrapTimers();
        if (OutbreakPhase != CoopPhase.WaveActive || !PowerRestored) return;

        for (int i = 0; i < coopTraps.Count; i++)
        {
            CoopMapTrap trap = coopTraps[i];
            bool boosted = TrapBoosted(i);
            if (boosted ? Runner.Tick.Raw % StationRules.TrapBoostPeriodTicks != 0
                : trap.paidOnly || TrapPhase(trap) != TrapWarningTicks) continue;
            foreach (Player player in Player.All)
            {
                if (player == null || player.Object == null || !player.Object.IsValid || player.IsDead || player.IsDowned
                    || !trap.bounds.Contains(player.transform.position)) continue;
                player.TakeDamage(TrapPlayerDamage, PlayerRef.None, TrapWeaponName, false,
                    default, default, trap.bounds.center);
            }
            int infectedDamage = boosted ? StationRules.TrapBoostInfectedDamage : TrapInfectedDamage;
            // A bought discharge credits its buyer (kills and damage Scrap), like the facility consoles
            PlayerRef owner = boosted ? trapOwners[i] : PlayerRef.None;
            if (!Stats.ContainsKey(owner)) owner = PlayerRef.None;
            trapTargets.Clear();
            foreach (InfectedDrone infected in InfectedDrone.All)
                if (infected != null && !infected.IsDead && trap.bounds.Contains(infected.transform.position)) trapTargets.Add(infected);
            foreach (InfectedDrone infected in trapTargets)
            {
                if (infected == null || infected.IsDead) continue;
                infected.TakeDamage(infectedDamage, owner, TrapWeaponName, false,
                    default, default, trap.bounds.center);
            }
            trapTargets.Clear();
        }
    }

    private readonly List<InfectedDrone> trapTargets = new List<InfectedDrone>();

    private int TrapPhase(CoopMapTrap trap)
    {
        int phase = Runner.Tick.Raw % TrapPeriodTicks + trap.phaseOffsetTicks % TrapPeriodTicks;
        return (phase % TrapPeriodTicks + TrapPeriodTicks) % TrapPeriodTicks;
    }

    private void ApplyCoopTrapVisuals()
    {
        bool live = State == GameState.Playing && !CoopMigrationPaused
            && OutbreakPhase == CoopPhase.WaveActive && PowerRestored;
        if (trapWasActive.Length != coopTraps.Count) trapWasActive = new bool[coopTraps.Count];
        for (int i = 0; i < coopTraps.Count; i++)
        {
            CoopMapTrap trap = coopTraps[i];
            bool warning, active;
            if (live && TrapBoosted(i))
            {
                // Bought: a crackling discharge every TrapBoostPeriodTicks, armed in between
                active = Runner.Tick.Raw % StationRules.TrapBoostPeriodTicks < TrapBoostActiveTicks;
                warning = !active;
                if (active && !trapWasActive[i]) GameSfx.PlayAt(GameSfx.ArcZap, trap.bounds.center, 0.6f, 30f, Random.Range(0.85f, 1.1f));
            }
            else
            {
                int phase = TrapPhase(trap);
                warning = live && !trap.paidOnly && phase < TrapWarningTicks;
                active = live && !trap.paidOnly && phase >= TrapWarningTicks && phase < TrapWarningTicks + TrapActiveTicks;
            }
            trapWasActive[i] = active;
            if (trap.warningVisual != null && trap.warningVisual.activeSelf != warning)
                trap.warningVisual.SetActive(warning);
            if (trap.activeVisual != null && trap.activeVisual.activeSelf != active)
                trap.activeVisual.SetActive(active);
        }
    }

    private void ProcessCoopPowerRequests()
    {
        foreach (KeyValuePair<PlayerRef, CoopPowerRequest> request in pendingPowerRequests)
        {
            PlayerRef player = request.Key;
            CoopPowerRequest action = request.Value;
            if (!IsCoop || State != GameState.Playing || OutbreakPhase == CoopPhase.Victory
                || OutbreakPhase == CoopPhase.Defeat || !HasReactorPowerSystem || PowerRestored) continue;

            if (action.startDefense)
            {
                if (OutbreakPhase != CoopPhase.Preparing || CoolingTerminalsActivated != RequiredCoolingMask || PowerDefenseStarted
                    || !PlayerNearObjective(player, coopPowerConsole.Value, PowerConsoleReach)) continue;
                // On Containment's operation the defense is the Reactor objective's own encounter
                if (IsOperation && !RequestOperationEncounter(OperationEncounter.Reactor)) continue;
                PowerDefenseStarted = true;
                DedicatedReactor = true;
                PowerDefenseTicks = 0;
                ReactorStallTicks = 0;
                ReactorReinforcements = QuestRules.ReactorReinforcementBudget(WaveSquadSize());
                ReactorReinforcementTimer = TickTimer.None;
                ReactorFault = 0;
                ReactorFaultsResolved = 0;
                if (OutbreakPhase == CoopPhase.Preparing) CoopDeadline = TickTimer.CreateFromSeconds(Runner, 3f);
                PowerConsoleContested = false;
                RPC_ReactorDefenseStarted(player);
                continue;
            }

            if (ReactorFault != 0 && action.terminal + 1 == ReactorFault
                && action.terminal < coopCoolingTerminals.Count
                && PlayerNearObjective(player, coopCoolingTerminals[action.terminal], CoolingTerminalReach))
            {
                ReactorFault = 0;
                ReactorFaultsResolved++;
                ReactorStallTicks = 0;
                RPC_ReactorFaultRepaired((byte)(action.terminal + 1));
                continue;
            }
            if (action.terminal >= coopCoolingTerminals.Count
                || (CoolingTerminalsActivated & (1 << action.terminal)) != 0
                || !PlayerNearObjective(player, coopCoolingTerminals[action.terminal], CoolingTerminalReach)) continue;
            // On the operation the first terminal starts the coolant run; the rest are started during it
            if (IsOperation && !CoolantRunOpen
                && !RequestOperationEncounter(OperationEncounter.CoolantRun)) continue;
            CoolingTerminalsActivated |= (byte)(1 << action.terminal);
            AwardTeamScrap(CoopRules.CoolingTerminalScrap, ScrapSource.Objective);
            RPC_CoolingTerminalActivated(action.terminal, CoolingTerminalsActivated);
        }
        pendingPowerRequests.Clear();
    }

    // Host: an objective's Scrap, to every player in the run
    private void AwardTeamScrap(int scrap, ScrapSource source)
    {
        scrapRecipients.Clear();
        foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats) scrapRecipients.Add(entry.Key);
        foreach (PlayerRef player in scrapRecipients)
        {
            if (!Stats.TryGet(player, out PlayerStats stats)) continue;
            stats.Scrap += scrap;
            stats.ScrapEarned += scrap;
            Stats.Set(player, stats);
            LedgerEarn(player, source, scrap);
        }
    }

    // Host, from InfectedDrone.TakeDamage: the damage stat, and Scrap for the health a survivor's hit took
    // off below paidFrom (the lowest health already paid for, so regained health doesn't pay twice; the
    // health after the hit for an infected that pays nothing)
    internal void InfectedDamaged(PlayerRef attacker, int healthBefore, int healthAfter, int paidFrom)
    {
        if (!IsCoop || !HasStateAuthority || !Stats.TryGet(attacker, out PlayerStats stats)) return;
        int damage = Mathf.Max(0, healthBefore - Mathf.Max(0, healthAfter));
        if (damage == 0) return;
        stats.DamageDealt = (int)System.Math.Min(int.MaxValue, (long)stats.DamageDealt + damage);
        int scrap = hasScrapDoors && !RepeatedAlarm ? CoopRules.DamageScrap(paidFrom, healthAfter) : 0;
        stats.Scrap += scrap;
        stats.ScrapEarned += scrap;
        Stats.Set(attacker, stats);
        LedgerEarn(attacker, ScrapSource.Damage, scrap);
    }

    private void ProcessCoopAmmoRequests()
    {
        foreach (PlayerRef player in pendingAmmoRequests)
        {
            if (!IsCoop || State != GameState.Playing || OutbreakPhase == CoopPhase.Victory
                || OutbreakPhase == CoopPhase.Defeat || !coopAmmoStation.HasValue
                || !PlayerNearObjective(player, coopAmmoStation.Value, CoolingTerminalReach + CoopRules.ReachSlack)) continue;
            Player body = Player.FindPlayer(player);
            Weapon weapon = body != null ? body.OwnWeapon : null;
            if (weapon == null || weapon.Object == null || !weapon.Object.IsValid || !weapon.CanRefillOutbreakEnergy) continue;
            weapon.RefillOutbreakEnergy();
            RPC_AmmoRefilled(player);
        }
        pendingAmmoRequests.Clear();
    }

    private int UpgradeCost(CoopUpgrade upgrade) => CoopRules.Cost(upgrade, PowerRestored, OutbreakWave);

    // On a map with a Workshop, scrap upgrades are bought at a terminal (boss free picks anywhere)
    // Bots support the human-led objective, never initiate quest progression or extraction.
    internal bool TryBotDefenseObjective(out Vector3 position, out float radius)
    {
        position = default; radius = 4f;
        if (!CoopCombatActive || CoopMigrationPaused) return false;
        if (ExtractionStarted) { position = ExtractionTarget; return true; }
        if (!HasQuest) return false;
        if (TryOperationBotObjective(out position, out radius)) return true;
        if (ReactorSquadNearby() && coopPowerConsole.HasValue)
        {
            position = coopPowerConsole.Value; radius = 3f; return true;
        }
        if (CoopQuestWave && coopArena.HasValue)
        {
            position = coopArena.Value; radius = 7f; return true;
        }
        if (FacilityContractActive != 0 && FacilityContractActive != (int)FacilityContract.Recovery + 1
            && TryFacilityContractObjective(out position))
        {
            // Don't leave the humans to defend an abandoned optional contract.
            foreach (Player human in Player.All)
                if (human != null && !human.IsBot && !human.IsDead && !human.IsDowned && NearObjective(human.transform.position, position, 12f))
                { radius = 4f; return true; }
        }
        return false;
    }

    private bool AtWorkshop(PlayerRef player, float slack)
    {
        if (!HasWorkshop) return true;
        Player body = Player.FindPlayer(player);
        if (body == null || body.IsDead || body.IsDowned) return false;
        Vector3 position = body.transform.position;
        float reach = CoopRules.WorkshopReach + slack;
        foreach (Vector3 terminal in coopWorkshops)
        {
            Vector3 offset = position - terminal;
            if (Mathf.Abs(offset.y) < 3f && offset.x * offset.x + offset.z * offset.z <= reach * reach) return true;
        }
        return false;
    }

    private static bool NearDoor(CoopMapDoor door, Vector3 position, float slack)
    {
        float reach = CoopRules.DoorReach + slack;
        return door.bounds.SqrDistance(position) <= reach * reach;
    }

    // Navigation covers the squad spawns and every infected spawn, so the whole map gets a mesh
    private Transform[] CoopNavigationPoints()
    {
        if (coopInfectedSpawns.Count == 0) return spawnPoints;
        var points = new List<Transform>(spawnPoints);
        foreach (CoopMapSpawn spawn in coopInfectedSpawns)
        {
            if (spawn.point != null) points.Add(spawn.point);
        }
        return points.ToArray();
    }

    // Where infected may come in now: the map's infected spawns in open sections, or the squad spawns
    private int BreachEntranceIndex(Transform point)
    {
        if (!HasReactorPowerSystem) return -1;
        for (int i = 0; i < coopInfectedSpawns.Count && i < CoopRules.MaxBreachEntrances; i++)
            if (coopInfectedSpawns[i].point == point && coopInfectedSpawns[i].leaf != null) return i;
        return -1;
    }

    private void TickBreachStages()
    {
        if (!HasReactorPowerSystem) return;
        for (int i = 0; i < coopInfectedSpawns.Count && i < CoopRules.MaxBreachEntrances; i++)
        {
            int stage = EntranceStage[i];
            if (stage == 0) continue;
            if (!CoopCombatActive || !CoopRules.IsDoorOpen(OpenDoors, coopInfectedSpawns[i].door))
                EntranceStage.Set(i, 0);
            else EntranceStage.Set(i, BreachStageRules.Advance(stage, TicksFor(BreachStageRules.ReadySeconds)));
        }
    }

    // A reinforced hatch absorbs one attempted spawn, but is never an impassable NavMesh obstacle.
    private bool TryBreachEntrance(int index)
    {
        if (index < 0) return true;
        int integrity = BarricadeIntegrity[index];
        if (integrity > 0)
        {
            BarricadeIntegrity.Set(index, (byte)CoopRules.DamageBarricade(integrity));
            EntranceStage.Set(index, 0);
            RPC_EntranceBreach((byte)index, false);
            spawnWaitingOnBreach = true;
            breachRetrySeconds = 1.5f;
            return false;
        }
        int stage = EntranceStage[index];
        if (!BreachStageRules.Ready(stage))
        {
            if (stage == 0)
            {
                EntranceStage.Set(index, TicksFor(BreachStageRules.WarningSeconds));
                RPC_EntranceWarning((byte)index);
            }
            spawnWaitingOnBreach = true;
            breachRetrySeconds = 0.35f;
            return false;
        }
        EntranceStage.Set(index, 0);
        RPC_EntranceBreach((byte)index, true);
        return true;
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_EntranceWarning(byte index)
    {
        if (index >= coopInfectedSpawns.Count || index >= CoopRules.MaxBreachEntrances) return;
        var entry = coopInfectedSpawns[index];
        entranceFlashUntil[index] = Time.unscaledTime + BreachStageRules.WarningSeconds;
        if (entry.point != null) GameSfx.PlayAt(GameSfx.Alert, entry.point.position, 0.05f, 18f);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_EntranceBreach(byte index, NetworkBool opened)
    {
        if (index >= coopInfectedSpawns.Count || index >= CoopRules.MaxBreachEntrances) return;
        var entry = coopInfectedSpawns[index];
        entranceFlashUntil[index] = Time.unscaledTime + 0.85f;
        if (opened) entranceOpenUntil[index] = Time.unscaledTime + 0.65f;
        if (entry.point != null)
        {
            GameSfx.PlayAt(opened ? GameSfx.Breach(entry.entrance) : GameSfx.ArcZap, entry.point.position, 0.35f, 24f);
            if (!opened) PlasmaBlast.Spawn(entry.point.position + Vector3.up * 0.15f, new Color(1f, 0.58f, 0.15f));
        }
    }

    private void UpdateBreachEntrances()
    {
        if (!HasReactorPowerSystem) return;
        float now = Time.unscaledTime;
        for (int i = 0; i < coopInfectedSpawns.Count && i < CoopRules.MaxBreachEntrances; i++)
        {
            var entry = coopInfectedSpawns[i];
            if (entry.leaf == null) continue;
            bool accessible = CoopRules.IsDoorOpen(OpenDoors, entry.door);
            bool opened = accessible && (now < entranceOpenUntil[i] || BreachStageRules.Open(EntranceStage[i], TicksFor(BreachStageRules.OpeningSeconds)));
            Vector3 wanted = entry.leafRest + (opened ? entry.leafTravel : Vector3.zero);
            if (entry.breachCore != null && entry.breachCore.activeSelf != opened) entry.breachCore.SetActive(opened);
            entry.leaf.localPosition = Vector3.MoveTowards(entry.leaf.localPosition, wanted, Time.unscaledDeltaTime * 5f);
            bool warn = accessible && (EntranceStage[i] != 0 || now < entranceFlashUntil[i]);
            if (entry.warning != null && entry.warning.activeSelf != warn) entry.warning.SetActive(warn);
            int bars = accessible ? BarricadeIntegrity[i] : 0;
            for (int j = 0; j < entry.bars.Length; j++)
                if (entry.bars[j].activeSelf != j < bars) entry.bars[j].SetActive(j < bars);
        }
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_RepairBarricade(byte index, RpcInfo info = default)
    {
        if (!HasReactorPowerSystem || !CoopPurchasesOpen || OutbreakPhase != CoopPhase.Preparing || index >= CoopRules.MaxBreachEntrances) return;
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!player.IsRealPlayer || IsBotActor(player.PlayerId)) return;
        pendingBarricades[player] = index;
    }

    private void ProcessBarricadeRequests()
    {
        foreach (var request in pendingBarricades)
        {
            int index = request.Value;
            if (index >= coopInfectedSpawns.Count || index >= CoopRules.MaxBreachEntrances || !HasReactorPowerSystem || !CoopPurchasesOpen || CoopMigrationPaused) continue;
            var entry = coopInfectedSpawns[index];
            if (entry.leaf == null || !CoopRules.IsDoorOpen(OpenDoors, entry.door) || !Stats.TryGet(request.Key, out PlayerStats stats)) continue;
            if (!PlayerNearObjective(request.Key, entry.point.position, CoopRules.BarricadeReach + CoopRules.ReachSlack)) continue;
            if (!CoopRules.CanRepairBarricade(BarricadeIntegrity[index], stats.Scrap, OutbreakPhase == CoopPhase.Preparing)) continue;
            stats.Scrap -= CoopRules.BarricadeRepairCost;
            stats.ScrapSpent += CoopRules.BarricadeRepairCost;
            LedgerSpend(request.Key, ScrapSink.Barricade, CoopRules.BarricadeRepairCost);
            Stats.Set(request.Key, stats);
            BarricadeIntegrity.Set(index, (byte)CoopRules.BarricadeMaxIntegrity);
        }
        pendingBarricades.Clear();
    }

    private string BarricadePrompt(Player me)
    {
        if (!HasReactorPowerSystem || OutbreakPhase != CoopPhase.Preparing) return null;
        for (int i = 0; i < coopInfectedSpawns.Count && i < CoopRules.MaxBreachEntrances; i++)
        {
            var entry = coopInfectedSpawns[i];
            if (entry.leaf == null || !CoopRules.IsDoorOpen(OpenDoors, entry.door) || !NearObjective(me.transform.position, entry.point.position, CoopRules.BarricadeReach)) continue;
            int integrity = BarricadeIntegrity[i];
            if (integrity >= CoopRules.BarricadeMaxIntegrity) return "ENTRANCE REINFORCED  ·  3/3";
            if (LocalScrap < CoopRules.BarricadeRepairCost) return $"REINFORCE ENTRANCE  ·  {CoopRules.BarricadeRepairCost} SCRAP REQUIRED";
            promptBarricade = i;
            return $"{InteractKey()}  REINFORCE ENTRANCE  ·  {CoopRules.BarricadeRepairCost} SCRAP  ({integrity}/3)";
        }
        return null;
    }

    private List<Transform> InfectedSpawnPoints()
    {
        infectedSpawnCandidates.Clear();
        if (coopInfectedSpawns.Count == 0)
        {
            infectedSpawnCandidates.AddRange(spawnPoints);
            return infectedSpawnCandidates;
        }
        foreach (CoopMapSpawn spawn in coopInfectedSpawns)
        {
            if (spawn.point != null && CoopRules.IsDoorOpen(OpenDoors, spawn.door)) infectedSpawnCandidates.Add(spawn.point);
        }
        return infectedSpawnCandidates;
    }

    // Patient Zero lands in the arena, when the map has one
    private bool TryArenaSpawn(out Vector3 position)
    {
        position = default;
        if (!coopArena.HasValue) return false;
        Vector3 ground;
        bool snapped = FacilityBalanceEnabled
            ? BotNavigation.SnapOnDeck(coopArena.Value, 2f, 0.45f, out ground)
            : BotNavigation.Snap(coopArena.Value, 4f, out ground);
        if (!snapped || InfectedSpawnOccupied(ground)) return false;
        foreach (Player player in Player.All)
            if (player != null && !player.IsDead && (player.transform.position - ground).sqrMagnitude < 6.25f) return false;
        foreach (Player player in Player.All)
        {
            if (player == null || player.IsDead || player.IsDowned) continue;
            if (BotNavigation.FindPath(ground, player.transform.position, coopSpawnPath ??= new UnityEngine.AI.NavMeshPath(), out bool complete) && complete)
            {
                position = ground + Vector3.up * 0.1f;
                return true;
            }
        }
        return false;
    }

    // Host, as a boss wave starts: the blast doors open (and stay open)
    private void OpenBossDoors()
    {
        foreach (CoopMapDoor door in coopDoors)
        {
            if (door.effect != CoopMapDoor.BossEffect || CoopRules.IsDoorOpen(OpenDoors, door.id)) continue;
            OpenDoors = CoopRules.OpenDoor(OpenDoors, door.id);
            RPC_DoorOpened((byte)door.id, PlayerRef.None);
        }
        ApplyCoopDoors();
    }

    private CoopMapDoor DoorWithId(int id)
    {
        foreach (CoopMapDoor door in coopDoors)
        {
            if (door.id == id) return door;
        }
        return null;
    }

    private int DoorContribution(CoopMapDoor door) =>
        door.id >= 1 && door.id <= CoopRules.MaxDoorId
            ? Mathf.Clamp(DoorContributions[door.id], 0, door.cost)
            : 0;

    // Everyone: the door blocks and door detail follow OpenDoors. A door's collider follows it at once;
    // only the block's sinking is animated, and only for a change seen happening (not the state found
    // on joining). On the host, opened doors leave the navigation mesh.
    private void ApplyCoopDoors()
    {
        if (coopDoors.Count == 0 || Object == null || !Object.IsValid) return;
        bool animate = coopDoorsShown;
        coopDoorsShown = true;
        bool doorsChanged = !coopMapStateApplied || appliedDoors != OpenDoors;
        byte terminals = CoolingTerminalsActivated;
        bool powered = PowerRestored;
        int infection = AtmosphereRules.InfectionStage(ScalingWave);
        if (!doorsChanged && appliedCoolingTerminals == terminals && appliedReactorFault == ReactorFault && appliedPowerRestored == powered
            && appliedInfectionStage == infection) return;
        ushort open = OpenDoors;
        ushort cued = 0;
        if (doorsChanged)
        {
            foreach (CoopMapDoor door in coopDoors)
            {
                if (door.body == null) continue;
                bool isOpen = CoopRules.IsDoorOpen(open, door.id);
                if (door.collider != null) door.collider.enabled = !isOpen;
                // (A sink left unfinished by a Manager that's gone, after host migration, is finished here)
                if (isOpen && door.body.activeSelf && (!door.opening || door.sinker != this))
                {
                    if (animate)
                    {
                        StartCoroutine(SinkDoor(door));
                        GameSfx.PlayAt(GameSfx.DoorOpen, door.restPosition, 0.8f, 45f);
                        bool newlyOpen = !CoopRules.IsDoorOpen(appliedDoors, door.id);
                        if (newlyOpen && door.effect == CoopMapDoor.PowerEffect && !CoopRules.IsDoorOpen(cued, door.id))
                        {
                            cued = CoopRules.OpenDoor(cued, door.id);
                            GameSfx.Play2D(GameSfx.PowerRestored, 0.55f);
                        }
                    }
                    else
                    {
                        door.opening = false;
                        door.body.transform.position = door.restPosition;
                        door.body.SetActive(false);
                    }
                }
                else if (!isOpen && (!door.body.activeSelf || door.opening))
                {
                    // Closed again (a new run): back in place
                    door.opening = false;
                    door.body.transform.position = door.restPosition;
                    door.body.SetActive(true);
                }
                if (isOpen && HasStateAuthority) BotNavigation.RemoveObstacle(door.collider);
            }
        }
        foreach (CoopMapDoorVisual visual in coopDoorVisuals)
        {
            bool isOpen;
            if (visual.id == CoopMapDoor.PowerVisualId) isOpen = powered;
            else if (visual.id <= CoopMapDoor.CoolingVisualStartId
                && visual.id > CoopMapDoor.CoolingVisualStartId - RequiredCoolingTerminals)
            {
                int terminal = CoopMapDoor.CoolingVisualStartId - visual.id;
                isOpen = (terminals & (1 << terminal)) != 0 && ReactorFault != terminal + 1;
            }
            else if (visual.id <= CoopMapDoor.InfectionVisualStartId
                && visual.id > CoopMapDoor.InfectionVisualStartId - AtmosphereRules.MaxInfectionStage)
                isOpen = infection >= CoopMapDoor.InfectionVisualStartId - visual.id + 1;
            else isOpen = CoopRules.IsDoorOpen(open, visual.id);
            bool show = isOpen == visual.whenOpen;
            if (visual.body != null && visual.body.activeSelf != show) visual.body.SetActive(show);
        }
        appliedDoors = open;
        appliedCoolingTerminals = terminals;
        appliedReactorFault = ReactorFault;
        appliedPowerRestored = powered;
        appliedInfectionStage = infection;
        coopMapStateApplied = true;
    }

    // Cosmetic: the opened block sinks into the floor, then is hidden. Its collider is already off.
    private System.Collections.IEnumerator SinkDoor(CoopMapDoor door)
    {
        door.opening = true;
        door.sinker = this;
        Transform t = door.body.transform;
        float depth = door.bounds.size.y + 0.1f;
        for (float time = 0f; time < DoorSinkSeconds; time += Time.deltaTime)
        {
            if (!door.opening || t == null) yield break;
            float k = Mathf.SmoothStep(0f, 1f, time / DoorSinkSeconds);
            t.position = door.restPosition + Vector3.down * depth * k;
            yield return null;
        }
        if (!door.opening || t == null) yield break;
        door.opening = false;
        door.body.SetActive(false);
        t.position = door.restPosition;
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_ContributeDoor(byte id, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!IsCoop || State != GameState.Playing || OutbreakPhase == CoopPhase.Victory || OutbreakPhase == CoopPhase.Defeat) return;
        if (CoopMigrationPaused || !player.IsRealPlayer || IsBotActor(player.PlayerId)) return;
        pendingDoorRequests[player] = id;
    }

    private void ProcessCoopDoorRequests()
    {
        foreach (KeyValuePair<PlayerRef, byte> request in pendingDoorRequests)
            ContributeDoor(request.Key, request.Value);
        pendingDoorRequests.Clear();
    }

    private int AvailableBotDoorScrap()
    {
        int scrap = 0;
        foreach (Player bot in Player.All)
            if (bot != null && bot.IsBot && !bot.IsDead && !bot.IsDowned && Stats.TryGet(bot.Owner, out PlayerStats stats)) scrap += stats.Scrap;
        return scrap;
    }

    private void ContributeDoor(PlayerRef player, byte id)
    {
        if (!IsCoop || State != GameState.Playing || OutbreakPhase == CoopPhase.Victory || OutbreakPhase == CoopPhase.Defeat) return;
        if (CoopMigrationPaused || !player.IsRealPlayer || IsBotActor(player.PlayerId)) return;
        CoopMapDoor door = DoorWithId(id);
        if (door == null || !door.ForSale || !Stats.TryGet(player, out PlayerStats stats)) return;
        if (door.effect == CoopMapDoor.PoweredEffect && !PowerRestored) return;
        if (door.effect == CoopMapDoor.VaultEffect && !VaultUnsealed) return;
        if (CoopRules.IsDoorOpen(OpenDoors, door.id)) return;
        int contributed = DoorContribution(door);
        int remaining = door.cost - contributed;
        int amount = 0;
        Player body = Player.FindPlayer(player);
        if (body == null || body.IsDead || body.IsDowned) return;
        bool near = false;
        foreach (CoopMapDoor part in coopDoors)
        {
            if (part.id == door.id && NearDoor(part, body.transform.position, CoopRules.ReachSlack)) near = true;
        }
        if (!near) return;
        // Spend the dedicated team fund first, then otherwise idle bot scrap, then the initiating human's wallet.
        if (FacilityBalanceEnabled)
        {
            int shared = FacilityBalance.Contribution(FacilityFund, remaining);
            FacilityFund -= shared;
            scrapLedger.Spend(ScrapSink.DoorFund, shared, false);
            contributed += shared;
            amount += shared;
        }
        else
        {
            // Preserve the original personal-first ordering on other maps.
            int share = FacilityBalance.Contribution(stats.Scrap, remaining);
            stats.Scrap -= share;
            stats.ScrapSpent += share; stats.DoorScrap += share;
            LedgerSpend(player, ScrapSink.Door, share);
            contributed += share;
            amount += share;
        }
        // The human initiates the door purchase; living AI squadmates can help fund the remainder.
        foreach (Player bot in Player.All)
        {
            if (contributed >= door.cost) break;
            if (bot == null || !bot.IsBot || bot.IsDead || bot.IsDowned || !Stats.TryGet(bot.Owner, out PlayerStats botStats)) continue;
            int share = Mathf.Min(botStats.Scrap, door.cost - contributed);
            if (share <= 0) continue;
            botStats.Scrap -= share;
            botStats.ScrapSpent += share; botStats.DoorScrap += share;
            LedgerSpend(bot.Owner, ScrapSink.Door, share);
            Stats.Set(bot.Owner, botStats);
            contributed += share;
            amount += share;
        }
        int personal = FacilityBalance.Contribution(stats.Scrap, door.cost - contributed);
        stats.Scrap -= personal;
        stats.ScrapSpent += personal; stats.DoorScrap += personal;
        LedgerSpend(player, ScrapSink.Door, personal);
        Stats.Set(player, stats);
        contributed += personal;
        amount += personal;
        if (amount <= 0) return;
        DoorContributions.Set(door.id, contributed);
        if (contributed >= door.cost)
        {
            OpenDoors = CoopRules.OpenDoor(OpenDoors, door.id);
            ApplyCoopDoors();
            RPC_DoorOpened(id, player);
        }
        else RPC_DoorContribution(id, player, amount, contributed);
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_ActivateCoolingTerminal(byte terminal, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!IsCoop || State != GameState.Playing || OutbreakPhase == CoopPhase.Victory
            || OutbreakPhase == CoopPhase.Defeat || !HasReactorPowerSystem
            || terminal >= coopCoolingTerminals.Count || PowerRestored) return;
        pendingPowerRequests[player] = new CoopPowerRequest { terminal = terminal };
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_StartReactorDefense(RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!IsCoop || State != GameState.Playing || OutbreakPhase == CoopPhase.Victory
            || OutbreakPhase == CoopPhase.Defeat || !HasReactorPowerSystem || PowerRestored
            || CoolingTerminalsActivated != RequiredCoolingMask || PowerDefenseStarted) return;
        pendingPowerRequests[player] = new CoopPowerRequest { startDefense = true };
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_RequestAmmo(RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!IsCoop || State != GameState.Playing || OutbreakPhase == CoopPhase.Victory
            || OutbreakPhase == CoopPhase.Defeat || !coopAmmoStation.HasValue) return;
        pendingAmmoRequests.Add(player);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_AmmoRefilled([RpcTarget] PlayerRef player)
    {
        ShowMessage("WEAPON ENERGY REFILLED", PopupQueue.Kind.Minor);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_CoolingTerminalActivated(byte terminal, byte activated)
    {
        int total = 0;
        for (int i = 0; i < RequiredCoolingTerminals; i++)
        {
            if ((activated & (1 << i)) != 0) total++;
        }
        ShowMessage(total == RequiredCoolingTerminals
            ? $"COOLING SYSTEMS ONLINE  /  DEFEND THE REACTOR CONSOLE  /  +{CoopRules.CoolingTerminalScrap} SCRAP"
            : $"COOLING TERMINAL {terminal + 1} ONLINE  /  {total}/{RequiredCoolingTerminals}  /  +{CoopRules.CoolingTerminalScrap} SCRAP");
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ReactorDefenseStarted(PlayerRef player)
    {
        string who = player == Runner.LocalPlayer ? "YOU" : Stats.TryGet(player, out PlayerStats stats)
            ? stats.Username.ToString()
            : "A SQUADMATE";
        ShowMessage($"{who} STARTED REACTOR POWER-UP  /  INFECTED BREACH INCOMING");
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ReactorPowerRestored()
    {
        GameSfx.Play2D(GameSfx.PowerRestored, 0.55f);
        if (coopPowerConsole.HasValue) GameSfx.PlayAt(GameSfx.ReactorStartup, coopPowerConsole.Value, 0.65f, 48f);
        ShowFacilityPa("REACTOR SYNCHRONIZED / MAIN POWER RESTORED / FACILITY SYSTEMS ONLINE");
        ShowMessage(IsOperation ? "WARNING: CONTAINMENT FAILURE  /  STRONGER INFECTED FROM THE NEXT FIGHT"
            : "WARNING: CONTAINMENT FAILURE  /  STRONGER INFECTED FROM NEXT WAVE", PopupQueue.Kind.Urgent);
        ShowMessage($"REACTOR POWER RESTORED  /  +{CoopRules.PowerRestoredScrap} SCRAP  /  UPGRADES {Mathf.RoundToInt((1f - CoopRules.PoweredCostScale) * 100f)}% CHEAPER  /  LAUNCH PADS ONLINE",
            PopupQueue.Kind.Urgent);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_DoorContribution(byte id, PlayerRef contributor, int amount, int total)
    {
        CoopMapDoor door = DoorWithId(id);
        if (door == null) return;
        if (IsBot(contributor))
        {
            squadDoorContributor = contributor;
            squadDoorNote = $"+{amount} · {door.name}";
            squadDoorNoteUntil = Time.unscaledTime + 2.5f;
            return;
        }
        string who = contributor == Runner.LocalPlayer ? "YOU" : Stats.TryGet(contributor, out PlayerStats stats)
            ? stats.Username.ToString()
            : "A SQUADMATE";
        ShowMessage($"{who} AND SQUAD CONTRIBUTED {amount} SCRAP  /  {door.name} {total}/{door.cost}", PopupQueue.Kind.Minor);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_DoorOpened(byte id, PlayerRef opener)
    {
        CoopMapDoor door = DoorWithId(id);
        if (door == null) return;
        ApplyCoopDoors();
        foreach (CoopMapDoor part in coopDoors)
        {
            if (part.id == id) WarpFlash.Spawn(new Vector3(part.bounds.center.x, part.bounds.min.y, part.bounds.center.z), UITheme.Capshot, false);
        }
        if (door.effect == CoopMapDoor.BossEffect)
        {
            ShowMessage($"{door.name} BLAST DOORS OPEN  /  PATIENT ZERO IS IN THE ARENA", PopupQueue.Kind.Urgent);
            return;
        }
        if (door.effect == CoopMapDoor.VaultEffect && opener == PlayerRef.None) return;
        string who = opener == Runner.LocalPlayer ? "YOU" : Stats.TryGet(opener, out PlayerStats stats) ? stats.Username.ToString() : "A SQUADMATE";
        string effect = door.effect == CoopMapDoor.PowerEffect
            ? $"  /  POWER RESTORED: UPGRADES {Mathf.RoundToInt((1f - CoopRules.PoweredCostScale) * 100f)}% CHEAPER"
            : door.effect == CoopMapDoor.VaultEffect ? "  /  PATIENT ZERO WAKES WHEN THE WHOLE SQUAD IS INSIDE DURING A PREPARATION"
            : "";
        if (!TouchControls.UsingTouch || !HasQuest || opener != Runner.LocalPlayer || effect.Length > 0)
            ShowMessage($"{door.name} UNLOCKED BY {who}{effect}");
    }

    // Local, every frame in Outbreak: doors follow network state, with prompts for nearby interactions.
    // Facility tips show once per device (PlayerPrefs, like the mode tips), not once per match
    internal const string FacilityTipsKey = "FacilityTipsSeen";
    private HashSet<string> facilityTutorialsSeen;
    private void ShowFacilityContextTip(string id, string tip, Sprite icon)
    {
        if (facilityTutorialsSeen == null)
            facilityTutorialsSeen = new HashSet<string>(PlayerPrefs.GetString(FacilityTipsKey, "").Split(new[] { ',' }, System.StringSplitOptions.RemoveEmptyEntries));
        if (!facilityTutorialsSeen.Add(id)) return;
        PlayerPrefs.SetString(FacilityTipsKey, string.Join(",", facilityTutorialsSeen));
        PlayerPrefs.Save();
        ShowTip(TipText(tip), icon);
    }

    // The interaction prompt as last worked out (RefreshCoopPrompt)
    private float nextCoopPromptRefresh;
    private string coopPromptText;
    // Stay inside the host's existing movement tolerance. Reactor checks have no slack.
    private static float TouchReachBonus => TouchControls.UsingTouch ? Mathf.Min(.4f, CoopRules.ReachSlack * .3f) : 0f;
    private float coopPromptRevive = -1f;
    private bool coopPromptAble, passivePrompt;
    private bool HidePassivePrompt => passivePrompt && TouchFacilityCombat;
    internal bool HideWorkshopAction => promptWorkshop && HidePassivePrompt;

    // Something the Ready key acts on is in reach, so Ready doesn't also open the upgrade picker
    private bool OutbreakPromptShown => promptDoor != null || promptCoolingTerminal.HasValue || promptPowerConsole || promptQuest >= 0
        || promptAmmoStation || promptSecret >= 0 || promptFacility >= 0 || promptBarricade >= 0 || promptWorkshop
        || promptStation != null || promptTrap != null;

    // Local, every frame in Outbreak: the map's visuals, the interaction prompt and the Ready key
    private void UpdateCoopMap()
    {
        ApplyCoopDoors();
        ApplyCoopTrapVisuals();
        UpdateBreachEntrances();
        UpdateFacilitySystemsVisuals();
        UpdateContainmentSecretVisuals();
        UpdateStationVisuals();
        if (HasQuest)
        {
            UpdateQuestMarkers();
            UpdateQuestTracker();
        }
        // What's in reach and its text only need a few refreshes a second (formatting them every frame
        // churns garbage on WebGL); a revive's bar and a press of Ready always get a fresh one
        bool pressed = GameInput.Pressed(GameInput.Ready);
        if (pressed || coopPromptRevive >= 0f || Time.unscaledTime >= nextCoopPromptRefresh)
        {
            nextCoopPromptRefresh = Time.unscaledTime + 0.1f;
            RefreshCoopPrompt();
        }
        bool hide = MenuDialog.IsOpen || Pause.paused || HidePassivePrompt;
        SetCoopPrompt(hide ? null : coopPromptText, coopPromptRevive);
        if (!coopPromptAble || Pause.paused || MenuDialog.IsOpen || !pressed) return;
        InteractWithOutbreakPrompt();
    }

    private void RefreshCoopPrompt()
    {
        promptSecret = -1;
        promptFacility = -1;
        promptBarricade = -1;
        promptDoor = null;
        promptCoolingTerminal = null;
        promptPowerConsole = false;
        promptAmmoStation = false;
        promptWorkshop = false;
        string text = null;
        Player me = Player.FindPlayer(Runner.LocalPlayer);
        bool able = State == GameState.Playing && me != null && !me.IsDead && !me.IsDowned
            && !CoopMigrationPaused && OutbreakPhase != CoopPhase.Victory && OutbreakPhase != CoopPhase.Defeat;
        // A downed teammate in reach comes first: hold Snatch to revive them, with the revive's progress
        float revive = -1f;
        Player downed = able && CoopCombatActive ? me.FindDownedAllyInRange() : null;
        if (downed != null)
        {
            revive = downed.ReviveFraction;
            string name = CoopName(downed.Owner);
            text = revive > 0f ? $"REVIVING {name}  ·  {Mathf.RoundToInt(revive * 100f)}%"
                : $"HOLD {SnatchKey()}  REVIVE {name}";
        }
        if (text == null && able && coopDoors.Count > 0)
        {
            CoopMapDoor nearest = null;
            float best = float.MaxValue;
            foreach (CoopMapDoor door in coopDoors)
            {
                if (!door.ForSale || CoopRules.IsDoorOpen(OpenDoors, door.id) || !NearDoor(door, me.transform.position, TouchReachBonus)) continue;
                float distance = door.bounds.SqrDistance(me.transform.position);
                if (distance < best)
                {
                    best = distance;
                    nearest = door;
                }
            }
            if (nearest != null)
            {
                if (nearest.effect == CoopMapDoor.PoweredEffect && !PowerRestored)
                {
                    text = $"{nearest.name}  ·  RESTORE REACTOR POWER";
                }
                else if (nearest.effect == CoopMapDoor.VaultEffect && !VaultUnsealed)
                {
                    text = $"{nearest.name}  ·  SEALED  ·  OPENS WITH THE OBSERVATORY'S RELEASE CODE";
                }
                else
                {
                    int scrap = LocalScrap;
                    int contributed = DoorContribution(nearest);
                    int remaining = nearest.cost - contributed;
                    int amount = Mathf.Min(scrap + AvailableBotDoorScrap() + FacilityFund, remaining);
                    if (amount > 0)
                    {
                        promptDoor = nearest;
                        if (TouchControls.UsingTouch && HasQuest)
                            text = $"{nearest.name}  ·  FUND {amount} / {remaining} SCRAP";
                        else text = $"{InteractKey()}  CONTRIBUTE {amount} SQUAD SCRAP  ·  {nearest.name} ({contributed}/{nearest.cost})" + (FacilityBalanceEnabled ? $"  ·  FUND {FacilityFund}" : "");
                    }
                    else text = $"{nearest.name}  ·  {remaining} SCRAP REMAINING  ({contributed}/{nearest.cost})";
                }
            }
        }
        // Revives, reactor faults, quest progress and extraction always take precedence.
        bool doorHint = text != null && downed == null && promptDoor == null;
        if (text == null && able && HasReactorPowerSystem && !PowerRestored)
        {
            if (ReactorFault != 0 && ReactorFault <= coopCoolingTerminals.Count
                && NearObjective(me.transform.position, coopCoolingTerminals[ReactorFault - 1], CoolingTerminalReach))
            {
                promptCoolingTerminal = (byte)(ReactorFault - 1);
                text = $"{InteractKey()}  RESTART COOLANT TERMINAL {ReactorFault}";
            }
            else if (CoolingTerminalsActivated != RequiredCoolingMask && !(IsOperation && OperationHoldFailed))
            {
                float bestDistance = CoolingTerminalReach * CoolingTerminalReach;
                for (int i = 0; i < coopCoolingTerminals.Count; i++)
                {
                    if ((CoolingTerminalsActivated & (1 << i)) != 0) continue;
                    Vector3 offset = me.transform.position - coopCoolingTerminals[i];
                    float distance = offset.x * offset.x + offset.z * offset.z;
                    if (Mathf.Abs(offset.y) >= 3f || distance > bestDistance) continue;
                    bestDistance = distance;
                    promptCoolingTerminal = (byte)i;
                }
                // As the host takes it (ProcessCoopPowerRequests): on the operation the first terminal starts
                // the coolant run from a preparation, the rest are started during it
                if (promptCoolingTerminal.HasValue && IsOperation && !CoolantRunOpen
                    && !(OutbreakPhase == CoopPhase.Preparing && PendingEncounter == OperationEncounter.None
                        && OperationRules.Available(OperationProgress, OperationEncounter.CoolantRun)))
                {
                    promptCoolingTerminal = null;
                    text = PendingEncounter == OperationEncounter.CoolantRun ? "COOLANT RUN  ·  STARTING" : "COOLING TERMINAL  ·  START IT DURING PREPARATION";
                }
                else if (promptCoolingTerminal.HasValue)
                    text = $"{InteractKey()}  ACTIVATE COOLING TERMINAL {promptCoolingTerminal.Value + 1}/{RequiredCoolingTerminals}";
            }
            else if (coopPowerConsole.HasValue && NearObjective(me.transform.position, coopPowerConsole.Value, PowerConsoleReach))
            {
                promptPowerConsole = !PowerDefenseStarted && OutbreakPhase == CoopPhase.Preparing;
                text = !PowerDefenseStarted
                    ? (promptPowerConsole ? $"{InteractKey()}  START REACTOR DEFENSE" : "REACTOR READY / START DURING PREPARATION")
                    : ReactorFault != 0 ? $"COOLANT FAILURE  ·  RESTART TERMINAL {ReactorFault}"
                    : PowerConsoleContested
                        ? "REACTOR CONSOLE CONTESTED  ·  CLEAR INFECTED"
                        : !CoopCombatActive ? "REACTOR DEFENSE  ·  STARTING"
                        : $"DEFEND REACTOR CONSOLE  ·  {ReactorDefenseSecondsRemaining}s";
            }
        }
        text = UpdateCoopQuest(me, able, text);
        bool missionPrompt = text != null && !doorHint;
        if (text == null && able && coopAmmoStation.HasValue
            && NearObjective(me.transform.position, coopAmmoStation.Value, CoolingTerminalReach + TouchReachBonus))
        {
            Weapon weapon = me.OwnWeapon;
            if (weapon != null && weapon.Object != null && weapon.Object.IsValid && weapon.CanRefillOutbreakEnergy)
            {
                promptAmmoStation = true;
                text = $"{InteractKey()}  REFILL WEAPON ENERGY";
            }
            else text = "WEAPON ENERGY FULL";
        }
        text = UpdateCoopStations(me, able, text);
        if (text == null && able && HasWorkshop && AtWorkshop(Runner.LocalPlayer, TouchReachBonus))
        {
            promptWorkshop = true;
            if (TouchControls.UsingTouch && HasQuest)
                text = LocalUpgradeAvailable ? "WORKSHOP  ·  UPGRADE READY" : "WORKSHOP  ·  DRONE MODS";
            else text = LocalUpgradeAvailable ? $"{InteractKey()}  WORKSHOP  ·  CHOOSE UPGRADE  ·  MODIFICATIONS"
                : $"{InteractKey()}  WORKSHOP  ·  MODIFICATIONS"
                    + (OutbreakPhase == CoopPhase.Preparing ? "" : IsOperation ? "  ·  UPGRADE CARDS DURING PREPARATION" : "  ·  UPGRADE CARDS BETWEEN WAVES");
        }
        if (text == null && able) text = SecretPrompt(me);
        if (text == null && able) text = FacilityInteractionPrompt(me);
        if (text == null && able) text = BarricadePrompt(me);
        passivePrompt = !missionPrompt && text != null && (promptWorkshop || !OutbreakPromptShown ||
            (promptStation != null && !promptStationReady) || (promptTrap != null && !promptTrapReady));
        if (able && !Pause.paused && !MenuDialog.IsOpen && HasQuest && !TouchFacilityCombat)
        {
            if (promptStation != null) ShowFacilityContextTip("station", "STATIONS INSTALL PERMANENT RUN MODIFICATIONS / SPEND PERSONAL SCRAP", UITheme.EquipmentIcon((int)CoopMod.ShieldPlus, true));
            else if (promptPowerConsole || promptCoolingTerminal.HasValue) ShowFacilityContextTip("reactor", "ACTIVATE COOLANT TERMINALS, THEN DEFEND THE REACTOR DURING PREPARATION", UITheme.EquipmentIcon((int)CoopMod.QuickCharge, true));
            else if (promptWorkshop) ShowFacilityContextTip("workshop", "WORKSHOP: ONE UPGRADE CARD PER CLEARED OBJECTIVE / DRONE MODS SOLD AT EVERY WORKSHOP, ANY TIME", UITheme.UpgradeIcon);
            else if (OperationRules.IsDeviceStage(ActiveEncounter) && questDevicePoint >= 0 && NearObjective(me.transform.position, questPoints[questDevicePoint].position, QuestRules.ChargeRadius))
                ShowFacilityContextTip("device", "KEEP INFECTED OFF THE DEVICE / RESTART TRIPPED CONDUITS, OR IT LOSES INTEGRITY", UITheme.Sparkle);
        }
        if (text == null) text = CoopSpectatePrompt();
        if (CoopMigrationPaused) text = "RECONNECTING SQUAD / PLEASE WAIT";
        if (TouchFacilityHud && text != null && !CoopMigrationPaused)
        {
            // The on-screen action already supplies the input verb.
            if (promptAmmoStation) text = "REFILL ENERGY";
            else if (promptCoolingTerminal.HasValue)
                text = ReactorFault == promptCoolingTerminal.Value + 1 ? $"RESTART COOLANT {ReactorFault}"
                    : $"COOLANT {promptCoolingTerminal.Value + 1}/{RequiredCoolingTerminals}";
            else if (promptBarricade >= 0) text = $"REPAIR {BarricadeIntegrity[promptBarricade]}/3  ·  {CoopRules.BarricadeRepairCost} SCRAP";
            else if (promptTrapReady) text = $"ARC TRAP  ·  {StationRules.TrapCost} SCRAP";
            else if (text.StartsWith("USE:", System.StringComparison.Ordinal))
                text = text.Substring("USE:".Length).TrimStart();
        }
        coopPromptText = text;
        coopPromptRevive = revive;
        coopPromptAble = able;
    }

    // The grab (revive) key as the player is using it: touch's GRAB button, the controller's or the keyboard's binding
    internal static string SnatchKey() => TouchControls.UsingTouch ? "GRAB" : "[" + KeyFor(GameInput.Snatch) + "]";

    private static string InteractKey() => TouchControls.UsingTouch ? "USE:" : "[" + KeyFor(GameInput.Ready) + "]";

    // An action's binding on the device in use: the controller's while it's what's being used, else the keyboard's
    internal static string KeyFor(UnityEngine.InputSystem.InputAction action)
    {
        int index = MenuNavigation.UsingGamepad ? GameInput.GamepadBindingIndex(action) : -1;
        return GameInput.BindingText(action, index >= 0 ? index : GameInput.KeyboardBindingIndex(action));
    }

    // The pause menu's Outbreak interaction button (touch players have no Ready key)
    internal string TouchAction => promptDoor != null ? "FUND" :
        promptCoolingTerminal.HasValue ? "COOL" : promptPowerConsole && !PowerDefenseStarted ? "START" :
        LocalQuestActionLabel != null ? "USE" : promptAmmoStation ? "REFILL" :
        promptSecret >= 0 || promptFacility >= 0 ? "USE" : promptBarricade >= 0 ? "REPAIR" :
        promptWorkshop ? "SHOP" : "USE";

    public string LocalOutbreakActionLabel
    {
        get
        {
            if (promptDoor != null)
                return $"CONTRIBUTE {Mathf.Min(LocalScrap + AvailableBotDoorScrap() + FacilityFund, promptDoor.cost - DoorContribution(promptDoor))} SCRAP  ·  {promptDoor.name}";
            if (promptCoolingTerminal.HasValue && ReactorFault == promptCoolingTerminal.Value + 1) return $"RESTART COOLANT TERMINAL {ReactorFault}";
            if (promptCoolingTerminal.HasValue)
                return $"ACTIVATE COOLING TERMINAL {promptCoolingTerminal.Value + 1}/{RequiredCoolingTerminals}";
            if (promptPowerConsole && !PowerDefenseStarted) return "START REACTOR DEFENSE";
            if (LocalQuestActionLabel != null) return LocalQuestActionLabel;
            if (promptAmmoStation) return "REFILL WEAPON ENERGY";
            if (promptSecret >= 0) return SecretActionLabel(promptSecret);
            if (promptFacility >= 0) return FacilityActionLabel(promptFacility);
            if (promptBarricade >= 0) return $"REINFORCE ENTRANCE  ·  {CoopRules.BarricadeRepairCost} SCRAP";
            if (promptWorkshop) return "OPEN WORKSHOP";
            return LocalStationActionLabel;
        }
    }

    public void InteractWithOutbreakPrompt()
    {
        // Explicit pause-menu action remains available for touch; the gameplay shortcut is guarded above.
        if (Object == null || !Object.IsValid || !IsCoop || State != GameState.Playing || CoopMigrationPaused
            || OutbreakPhase == CoopPhase.Victory || OutbreakPhase == CoopPhase.Defeat) return;
        Player me = Player.FindPlayer(Runner.LocalPlayer);
        if (me == null || me.IsDead || me.IsDowned) return;
        if (promptDoor != null) RPC_ContributeDoor((byte)promptDoor.id);
        else if (promptCoolingTerminal.HasValue) RPC_ActivateCoolingTerminal(promptCoolingTerminal.Value);
        else if (promptPowerConsole && !PowerDefenseStarted) RPC_StartReactorDefense();
        else if (promptQuest >= 0) RPC_QuestInteract((byte)promptQuest);
        else if (promptAmmoStation) RPC_RequestAmmo();
        else if (promptSecret >= 0) RPC_SecretInteract((byte)promptSecret);
        else if (promptFacility >= 0) RPC_FacilityInteract((byte)promptFacility);
        else if (promptBarricade >= 0) RPC_RepairBarricade((byte)promptBarricade);
        else if (promptWorkshop) OpenUpgradePicker();
        else InteractWithStationPrompt();
    }

    // The interaction prompt: a combat panel sized to its text, under the crosshair above the HUD panels.
    // progress (0 to 1) fills a bar along its bottom edge (a revive under way); below 0 hides it.
    private RectTransform coopPromptPanel, coopPromptFill;

    private void SetCoopPrompt(string text, float progress = -1f)
    {
        if (coopPrompt == null)
        {
            if (text == null || coopHudLayer == null) return;
            Image panel = UITheme.StyleCombatPanel(UITheme.NewImage("Prompt", coopHudLayer, UITheme.HudSurface, UITheme.HudPanelRadius));
            coopPromptPanel = panel.rectTransform;
            UITheme.Place(coopPromptPanel, new Vector2(0.5f, 0f), new Vector2(0f, 222f), new Vector2(320f, 44f));
            coopPrompt = UITheme.CreateHudLabel(coopPromptPanel, "Text", "", UITheme.HudLabelSize, UITheme.HudText, TextAnchor.MiddleCenter);
            UITheme.SetFont(coopPrompt, UITheme.FontRole.Data);
            coopPrompt.horizontalOverflow = HorizontalWrapMode.Wrap;
            coopPrompt.verticalOverflow = VerticalWrapMode.Truncate;
            coopPrompt.resizeTextForBestFit = true;
            coopPrompt.resizeTextMinSize = 12;
            coopPrompt.resizeTextMaxSize = UITheme.HudLabelSize;
            UITheme.Stretch(coopPrompt.rectTransform);
            Image track = UITheme.NewImage("Progress", coopPromptPanel, new Color(UITheme.HudAccent.r, UITheme.HudAccent.g, UITheme.HudAccent.b, 0.2f), 0f);
            track.rectTransform.anchorMin = new Vector2(0f, 0f);
            track.rectTransform.anchorMax = new Vector2(1f, 0f);
            track.rectTransform.offsetMin = new Vector2(UITheme.HudPadding, 3f);
            track.rectTransform.offsetMax = new Vector2(-UITheme.HudPadding, 7f);
            Image fill = UITheme.NewImage("Fill", track.rectTransform, UITheme.HudAccent, 0f);
            coopPromptFill = fill.rectTransform;
            UITheme.Stretch(coopPromptFill);
        }
        bool show = text != null;
        if (coopPromptPanel.gameObject.activeSelf != show) coopPromptPanel.gameObject.SetActive(show);
        if (show)
        {
            RectTransform track = (RectTransform)coopPromptFill.parent;
            bool bar = progress >= 0f;
            if (track.gameObject.activeSelf != bar) track.gameObject.SetActive(bar);
            if (bar) coopPromptFill.anchorMax = new Vector2(Mathf.Clamp01(progress), 1f);
        }
        if (show)
        {
            float unit = coopHudLayer.lossyScale.y;
            float promptY = TouchControls.UsingTouch && unit > 0f ? Screen.height * 0.34f / unit : 222f;
            coopPromptPanel.anchoredPosition = new Vector2(0f, promptY);
        }
        if (!show) return;
        if (coopPrompt.text != text) coopPrompt.text = text;
        bool compact = TouchFacilityHud;
        float available = coopHudLayer.rect.width;
        float width = Mathf.Min(TouchControls.UsingTouch ? available * .48f : 900f, Mathf.Max(240f, available - 48f));
        float height = 58f;
        if (compact)
        {
            float preferred = coopPrompt.preferredWidth;
            width = Mathf.Min(Mathf.Min(width, 440f), Mathf.Max(156f, preferred + 32f));
            bool twoLines = text.IndexOf('\n') >= 0 || preferred > width - 20f;
            height = twoLines ? 54f : progress >= 0f ? 42f : 34f;
        }
        coopPromptPanel.sizeDelta = new Vector2(width, height);
    }
}

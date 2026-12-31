// Dedicated Outbreak enemy: the host simulates distinct infected attacks in network ticks, including
// Patient Zero's two-phase boss attacks and breakable armour, the main quest's four-phase Patient Zero
// (Armored with summons, Overload behind its energy nodes, Exposed cap, Final breach that only a
// capshot finishes) and its stationary energy nodes, Overloader blasts (chain reactions included),
// Corruptor shields, the Latcher clinging to a survivor's back until a squadmate knocks it off, the AI Director's
// specials (the Spitter's acid lobs and the Bloater's bile burst, Manager.CoopDirector.cs), late-wave elite affixes (Volatile, Splitter, Regenerating, Phasing), stragglers
// hunting the squad once marked, and the attackers' upgrades. Clients interpolate its NetworkTransform and build the
// familiar drone and cap locally (a glowing pylon for a node), made broken and twitching by
// InfectedLook (cosmetic, per peer); its telegraphs, strikes and powers are drawn by InfectedFx (the landing
// effects through the unreliable, cosmetic RPC_Strike); a quest boss finished by a capshot tumbles in slow motion.
// Its dead body and its bursts are shown from the Manager's RPCs (Manager.CoopDirector.cs: ShowDeath, ShowBurst),
// because it is despawned in the tick it dies. A boss shrugs off cap snatches for a while after one.
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.AI;

public class InfectedDrone : NetworkBehaviour, IDamageTarget
{
    private const int FieldSegments = 40;
    public const string ResourceName = "Infected Drone";
    public static readonly Color CorruptionColor = new Color(0.95f, 0.22f, 0.35f);
    public static readonly List<InfectedDrone> All = new List<InfectedDrone>();
    // Per kind: body plates, body cracks, head plates, head cracks (null when a kind has none)
    private static readonly Dictionary<int, Mesh[]> armorMeshes = new Dictionary<int, Mesh[]>();
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    [Networked] public int Health { get; set; }
    [Networked] public TickTimer AttackTimer { get; set; }
    [Networked] public NetworkBool Telegraphing { get; set; }
    [Networked] public InfectedKind Kind { get; set; }
    [Networked] public Vector3 TelegraphTargetPosition { get; set; }
    [Networked] private Vector3 PushVelocity { get; set; }
    // Health it spawned with (the boss's depends on the squad), for health bars and snatch damage
    [Networked] public int SpawnHealth { get; set; }
    // Patient Zero: the attack being telegraphed (shockwave, or a bolt from phase two)
    [Networked] public InfectedAttack BossAttack { get; set; }
    // Patient Zero: armour plates left and the current plate's health (InfectedRules.BossHullDamage)
    [Networked] public byte ArmorPlates { get; set; }
    [Networked] public int PlateHealth { get; set; }
    // Inside a living Corruptor's field: takes less damage and moves faster (set by the host)
    [Networked] public NetworkBool Shielded { get; set; }
    // A late-wave elite's affix (InfectedRules.ApplyElites), set when spawned
    [Networked] public EliteAffix Elite { get; set; }
    // A Latcher clinging to this survivor's back (not carried through host migration)
    [Networked] public NetworkBool Latched { get; set; }
    [Networked] public PlayerRef LatchedTo { get; set; }
    // The main quest's Patient Zero (Manager.CoopQuest.cs) and its phase (1-4, InfectedRules.NextQuestBossPhase)
    [Networked] public NetworkBool QuestBoss { get; set; }
    [Networked] public byte BossPhase { get; set; }
    [Networked] internal TickTimer SummonTimer { get; set; }
    // Overload can't end before its nodes have had a tick to appear
    [Networked] internal TickTimer PhaseGrace { get; set; }
    // A glitch dash (InfectedRules.TryDash): the tell, then the burst along MoveDirection. Not carried
    // through host migration (a restored infected starts without one).
    [Networked] public InfectedMove Move { get; set; }
    [Networked] private TickTimer MoveTimer { get; set; }
    [Networked] private Vector3 MoveDirection { get; set; }

    public bool IsDead => Object == null || !Object.IsValid || Health <= 0;
    public bool IsProtected => false;
    public int CombatMaxHealth => SpawnHealth > 0 ? SpawnHealth : InfectedRules.Health(Kind, CurrentWave, CurrentDifficulty, WaveModifier.None, CurrentFinalWave);
    private bool IsBoss => Kind == InfectedKind.PatientZero;
    public BossVariant Variant => IsBoss && !QuestBoss && Manager.Instance != null ? Manager.Instance.OutbreakBossVariant : BossVariant.PatientZero;
    public string BossDisplayName => InfectedRules.BossName(Variant);
    private float BossTempo => QuestBoss ? InfectedRules.QuestBossTempo(BossPhase) : InfectedRules.BossVariantTempo(Variant);
    private float AttackRadius => InfectedRules.Definition(Kind).AttackRange * (IsBoss ? InfectedRules.BossVariantShockwave(Variant) : 1f);
    private Color CurrentAccent
    {
        get
        {
            switch (Variant)
            {
                case BossVariant.Warden: return new Color(1f, 0.25f, 0.12f);
                case BossVariant.Overseer: return new Color(0.2f, 0.8f, 1f);
                case BossVariant.HiveMind: return new Color(0.3f, 1f, 0.5f);
                default: return Elite != EliteAffix.None ? Color.Lerp(AccentColor(Kind), EliteColor(Elite), 0.6f) : AccentColor(Kind);
            }
        }
    }
    private bool IsNode => Kind == InfectedKind.EnergyNode;
    private Renderer nodeGlow;
    private int shownPhase;
    private readonly List<Renderer> bossPlates = new List<Renderer>();
    private int shownPlates = -1;
    // Everyone, cosmetic (InfectedFx): a Corruptor's field rim, the sigil under a shielded infected, an
    // elite or a Latcher's victim, and the tether from a shielded infected (or a node) to its source
    private LineRenderer fieldRing, tether;
    private Renderer powerMark;
    private InfectedAttack CurrentAttack => IsBoss ? BossAttack : InfectedRules.Definition(Kind).Attack;
    public Transform CombatTransform => transform;
    // For squad bots' aim (BotBrain.Outbreak.cs): its head, and the middle of its body (a clinging
    // Latcher's body collider is off, so its bounds would be empty)
    internal Transform Head => head;
    internal Vector3 BodyCenter => controller != null && controller.enabled ? controller.bounds.center : CombatTransform.position + Vector3.up;

    private CharacterController controller;
    private DroneBody drone;
    // The colour last painted on the body: repainting every renderer each frame per infected added up
    private Color paintedColor;
    private bool painted;
    private Transform shell;
    private Transform head;
    private Renderer dangerMark;
    private LineRenderer aimLine;
    private Vector3 dashFrom;
    private Renderer corruptionLights, headCorruptionLights;
    private readonly List<Transform> bodyArmor = new List<Transform>();
    private InfectedLook look;
    private MaterialPropertyBlock corruptionBlock;
    private bool shownTelegraph;
    private Player target;
    private bool followingFacilityDecoy;
    private TickTimer facilityDecoyRetry;
    private NavMeshPath path; // Created on first use: Unity forbids NavMeshPath in field initializers.
    private Vector3[] corners;
    private int cornerCount;
    private int corner;
    private TickTimer decisionTimer, pathRefreshTimer, separationTimer;
    private Vector3 plannedPursuit, desiredPursuit, cachedSeparation;
    private InfectedDrone supportEscort;
    private bool completePursuit;
    private Player plannedTarget;
    private TickTimer strandedTimer;
    // Host only: elite timers (a Regenerating elite heals once regenerateHold runs out; a Phasing one can blink again)
    private TickTimer regenerateHold, phaseCooldown;
    private float regenerated;
    // Host only: a clinging Latcher's next drain and how many times its victim has shoved at it
    private TickTimer latchPulse;
    private int latchShakes;
    // Host only, set as it spawns (Manager.SpawnInfected) and carried through host migration by the Manager:
    // it pays no Scrap, and the AI Director sent it itself (it counts against the Director's special slots)
    internal bool NoScrap;
    internal bool DirectorSpecial;
    // Host only: the lowest its health has been (what a Regenerating elite heals back pays no damage Scrap again)
    private int lowestHealth;
    // Host only: a boss takes no health damage from snatches while this runs (not carried through host migration)
    private TickTimer snatchLockout;
    private TickTimer recoveryRetry;
    // Host only and host-local: when it may dash again and how long the dash it's telling lasts, and
    // its stutter-steps (the next one, the freeze, the lurch after it)
    private TickTimer dashCooldown, stutterNext, stutterHold, stutterBurst;
    private float dashSeconds;
    // Everyone: the move and telegraph last shown, for their one-off effects and sounds
    private InfectedMove shownMove;
    private bool heardTelegraph;
    // A Regenerating elite's health as last drawn, and when its healing was last heard
    private int heardHealth = -1;
    private float heardRegenerateAt = -10f;
    private Vector3 lastPosition;
    private float verticalSpeed;
    private int CurrentWave => Manager.Instance != null ? Manager.Instance.ScalingWave : 1;
    private int CurrentFinalWave => Manager.Instance != null ? Manager.Instance.OutbreakFinalWave : WaveRules.FinalWave;
    private CoopDifficulty CurrentDifficulty => Manager.Instance != null ? Manager.Instance.OutbreakDifficulty : CoopDifficulty.Normal;
    // A Swift wave's infected move faster (InfectedRules.ModifierSpeed); health is set when spawned
    private WaveModifier CurrentModifier => Manager.Instance != null ? Manager.Instance.OutbreakModifier : WaveModifier.None;

    public override void Spawned()
    {
        All.Add(this);
        painted = false;
        controller = GetComponent<CharacterController>();
        if (HasStateAuthority)
        {
            // Spawn callbacks can restore health before Spawned during migration.
            if (Health == 0) Health = CombatMaxHealth;
            if (SpawnHealth == 0) SpawnHealth = Mathf.Max(Health, CombatMaxHealth);
            lowestHealth = Health;
            decisionTimer = TickTimer.CreateFromSeconds(Runner, (Object.Id.Raw % 10) * Runner.DeltaTime);
            strandedTimer = TickTimer.CreateFromSeconds(Runner, 12f);
            lastPosition = transform.position;
            // Out of step with each other from the start
            dashCooldown = TickTimer.CreateFromSeconds(Runner, 2f + (Object.Id.Raw % 7) * 0.6f);
            stutterNext = TickTimer.CreateFromSeconds(Runner, 1.5f + (Object.Id.Raw % 5) * 0.7f);
        }
        shell = transform.Find("Body");
        head = transform.Find("Head");
        if (IsNode)
        {
            BuildEnergyNode();
            WarpFlash.Spawn(transform.position, CurrentAccent, true);
            return;
        }
        if (IsBoss) ResizeBoss();
        ApplyVisualShape();
        Color accent = CurrentAccent;
        drone = DroneBody.Dress(shell, head, accent, true, false, Faces.Glitch);
        PlayerCap.Attach(head, accent);
        BuildCorruptedArmor(accent);
        if (IsBoss) BuildBossPlates();
        foreach (Renderer plate in bossPlates) bodyArmor.Add(plate.transform);
        look = InfectedLook.Build(transform, shell, head, Kind, bodyArmor);
        BuildDangerMarkings();
        WarpFlash.Spawn(transform.position, accent, true);
        if (Elite != EliteAffix.None && Manager.Instance != null) Manager.Instance.NoteEliteSeen(Elite);
        if (DirectorRules.IsSpecial(Kind) && Manager.Instance != null) Manager.Instance.NoteSpecialSeen(Kind, transform.position);
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        All.Remove(this);
    }

    // Destroyed without Despawned (a scene unload or runner shutdown): it must not stay in All
    private void OnDestroy()
    {
        All.Remove(this);
    }

    private readonly DistantInk distantInk = new DistantInk();

    public override void Render()
    {
        if (IsNode)
        {
            RenderEnergyNode();
            return;
        }
        if (drone == null) return;
        Color accent = CurrentAccent;
        // Shielded by a Corruptor: tinted towards its green
        if (Shielded) accent = Color.Lerp(accent, AccentColor(InfectedKind.Corruptor), 0.45f);
        drone.SetHealth((float)Health / Mathf.Max(1, CombatMaxHealth));
        if (Elite == EliteAffix.Regenerating)
        {
            // Heard while it heals, at most every 2.5 s, not on every point
            if (heardHealth >= 0 && Health > heardHealth && Time.time - heardRegenerateAt > 2.5f)
            {
                heardRegenerateAt = Time.time;
                GameSfx.PlayAt(GameSfx.EliteRegenerate, transform.position + Vector3.up, 0.062f, 30f);
                Color heal = EliteColor(EliteAffix.Regenerating);
                InfectedFx.ShockRing(transform.position, 1.6f, heal, 0.6f);
                KillSpark.SpawnSmall(transform.position + Vector3.up * 1.2f, Vector3.up * 2.5f, heal, 4);
            }
            heardHealth = Health;
        }
        Color paint = Telegraphing ? Color.Lerp(accent, Color.white, 0.65f) : accent;
        if (!painted || paint != paintedColor)
        {
            painted = true;
            paintedColor = paint;
            drone.SetColor(paint, true, true);
        }
        drone.ShowEnemyRim(true);
        distantInk.Refresh(this);
        if (corruptionLights != null && shownTelegraph != (bool)Telegraphing)
            PaintCorruptionLights(accent, Telegraphing);
        if (IsBoss) UpdateBossPlates();
        if (QuestBoss && BossPhase != shownPhase) ShowBossPhase();
        RenderMoveAndVoice(accent);
        float progress = 0f;
        if (Telegraphing)
        {
            float duration = InfectedRules.TelegraphSeconds(Kind, CurrentWave, CurrentDifficulty)
                * BossTempo;
            progress = 1f - Mathf.Clamp01((AttackTimer.RemainingTime(Runner) ?? 0f) / Mathf.Max(0.01f, duration));
        }
        UpdateDanger(accent, progress);
        UpdatePowers();
        if (look != null) look.SetState(accent, Telegraphing, (float)Health / Mathf.Max(1, CombatMaxHealth), progress, Move);
    }

    // Everyone, cosmetic: a screech as an attack winds up, and the dash's glitch: a tear in the air
    // where it vanishes and where it lands, with a crackle (only near the camera)
    private void RenderMoveAndVoice(Color accent)
    {
        Camera view = Manager.ViewCamera;
        bool near = view != null && (view.transform.position - transform.position).sqrMagnitude < 40f * 40f;
        float pitch = Kind == InfectedKind.Brute ? 0.7f : Kind == InfectedKind.Rusher ? 1.3f : Kind == InfectedKind.Sentinel ? 1.15f
            : IsBoss ? 0.55f : Kind == InfectedKind.Overloader ? 1.45f : 1f;
        bool telegraph = Telegraphing;
        if (telegraph && !heardTelegraph && near)
            GameSfx.PlayAt(GameSfx.SpecialVoice(Kind), transform.position + Vector3.up, IsBoss ? 0.15f : 0.09f, 35f, pitch * Random.Range(0.93f, 1.07f));
        heardTelegraph = telegraph;
        InfectedMove move = Move;
        if (move == shownMove) return;
        if (near)
        {
            if (move == InfectedMove.Tell)
                GameSfx.PlayAt(GameSfx.InfectedChatter, transform.position + Vector3.up, 0.079f, 30f, pitch * 1.2f);
            else if (move == InfectedMove.Dash)
            {
                dashFrom = transform.position;
                WarpFlash.Spawn(transform.position, accent, false);
                GameSfx.PlayAt(GameSfx.InfectedBlink, transform.position + Vector3.up, 0.133f, 35f, pitch);
            }
            else if (shownMove == InfectedMove.Dash)
            {
                WarpFlash.Spawn(transform.position, accent, true);
                InfectedFx.Streak(dashFrom, transform.position, accent);
            }
        }
        shownMove = move;
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority || !Runner.IsForward || IsDead) return;
        Manager match = Manager.Instance;
        if (match == null || !match.CoopCombatActive || match.CoopMigrationPaused) return;
        if (transform.position.y < match.killHeight)
        {
            TryRecover(match);
            return;
        }
        // Energy nodes just stand there until they're destroyed
        if (IsNode) return;
        if (Elite == EliteAffix.Regenerating) Regenerate();
        if (Latched)
        {
            TickLatch();
            return;
        }

        InfectedDefinition definition = InfectedRules.Definition(Kind);
        int wave = CurrentWave;
        CoopDifficulty difficulty = CurrentDifficulty;
        // Decision cadence is stable per network object; full paths refresh only when
        // their destination changes meaningfully, expires, or the previous path was partial.
        if (decisionTimer.ExpiredOrNotRunning(Runner))
        {
            decisionTimer = TickTimer.CreateFromSeconds(Runner, SquadCombatRules.DecisionSeconds(Kind, (int)Object.Id.Raw));
            Shielded = Kind != InfectedKind.Corruptor && InCorruptorField() && !match.FacilitySuppressesShield(transform.position);
            if (!Telegraphing && Move == InfectedMove.None && !followingFacilityDecoy)
                UpdatePursuit(match, definition);
        }
        if (QuestBoss) TickQuestBoss(match);
        else if (IsBoss && Variant == BossVariant.HiveMind && !match.CoopOverrun)
        {
            float interval = InfectedRules.BossVariantSummonSeconds(Variant);
            if (SummonTimer.ExpiredOrNotRunning(Runner))
            {
                if (SummonTimer.IsRunning) match.SummonInfected(transform.position, 2);
                SummonTimer = TickTimer.CreateFromSeconds(Runner, interval);
            }
        }
        if (!IsBoss && !Telegraphing && Move == InfectedMove.None && (match.TryFacilityDecoy(transform.position, out Vector3 decoy) || match.TryOperationLure(Object.Id.Raw, transform.position, out decoy)))
        {
            if (!followingFacilityDecoy && facilityDecoyRetry.ExpiredOrNotRunning(Runner))
            {
                facilityDecoyRetry = TickTimer.CreateFromSeconds(Runner, 0.6f + ((int)Object.Id.Raw & 3) * 0.05f);
                followingFacilityDecoy = BotNavigation.FindPath(transform.position, decoy, path ??= new NavMeshPath(), out bool complete) && complete;
                if (followingFacilityDecoy) { cornerCount = BotNavigation.ReadCorners(path, ref corners); corner = cornerCount > 1 ? 1 : 0; }
            }
            if (followingFacilityDecoy) { Swarm(decoy, InfectedRules.Speed(Kind, wave, difficulty, CurrentModifier)); return; }
        }
        if (followingFacilityDecoy) { cornerCount = 0; completePursuit = false; decisionTimer = TickTimer.None; }
        followingFacilityDecoy = false;
        if (!IsLivingSurvivor(target))
        {
            // Committed area attacks resolve at their original location even if the target falls.
            // Cancel targeted attacks instead of silently changing their victim.
            if (Telegraphing && AttackTimer.ExpiredOrNotRunning(Runner))
            {
                if (InfectedRules.IsBurstAttack(CurrentAttack)) { SelfDestruct(); return; }
                Telegraphing = false;
                AttackTimer = TickTimer.CreateFromSeconds(Runner, InfectedRules.RecoverySeconds(Kind, wave, difficulty) * BossTempo);
                if (CurrentAttack == InfectedAttack.Shockwave || InfectedRules.IsRangedAttack(CurrentAttack))
                    ResolveAttack(definition, wave, difficulty);
            }
            if (Move != InfectedMove.None && MoveTimer.ExpiredOrNotRunning(Runner)) Move = InfectedMove.None;
            // A target that just fell is replaced at once. With nobody left to chase (the squad's last
            // stand) it keeps its staggered decisions instead of searching for a path every tick.
            if (target != null && !Telegraphing && Move == InfectedMove.None)
            {
                target = null;
                decisionTimer = TickTimer.None;
            }
            if (match.CoopOverrun && !Telegraphing) Swarm(match.CoopFallPosition, InfectedRules.Speed(Kind, wave, difficulty, CurrentModifier));
            return;
        }

        Vector3 delta = target.transform.position - transform.position;
        Vector3 flat = Vector3.ProjectOnPlane(delta, Vector3.up);
        float distance = flat.magnitude;
        if (flat.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(flat);
        InfectedAttack bossChoice = InfectedAttack.Shockwave;
        bool inRange = IsBoss
            ? QuestBoss
                ? InfectedRules.QuestBossAttack(BossPhase, distance, out bossChoice)
                : InfectedRules.VariantBossAttack(Variant, (float)Health / Mathf.Max(1, CombatMaxHealth), distance, out bossChoice)
            : distance <= definition.AttackRange && distance >= definition.MinimumRange;
        if (!IsBoss && !InfectedRules.IsRangedAttack(definition.Attack) && definition.Attack != InfectedAttack.Support && Mathf.Abs(delta.y) > 2.5f) inRange = false;
        bool visible = inRange && HasLineOfSight(target);
        bool canAttack = inRange && visible;
        bool support = definition.Attack == InfectedAttack.Support;
        bool isRanged = !IsBoss && (InfectedRules.IsRangedAttack(definition.Attack) || support);
        float speed = InfectedRules.Speed(Kind, wave, difficulty, CurrentModifier);
        float tempo = BossTempo;
        if (IsBoss && !QuestBoss) speed *= InfectedRules.BossVariantSpeed(Variant);
        // The wave's last few, once marked, come looking for the squad
        bool hunting = !IsBoss && match.StragglersMarked;
        if (hunting) speed *= 1.2f;
        if (QuestBoss) speed *= InfectedRules.QuestBossSpeedScale(BossPhase);
        else if (IsBoss && Health <= CombatMaxHealth * InfectedRules.BossPhaseTwo) speed *= 1.3f;
        if (Shielded) speed *= InfectedRules.ShieldedSpeedScale;
        if (!IsBoss && match.FacilitySlowsInfected(transform.position)) speed *= 0.6f;

        // A glitch dash holds it (the tell) or carries it (the burst) instead of walking or attacking
        Vector3 dashMove = Vector3.zero;
        bool dashing = !IsBoss && TickDash(flat, distance, difficulty, wave, out dashMove);
        if (dashing) canAttack = false;

        if (Telegraphing)
        {
            if (AttackTimer.Expired(Runner) && InfectedRules.IsBurstAttack(definition.Attack))
            {
                SelfDestruct();
                return;
            }
            if (AttackTimer.Expired(Runner))
            {
                Telegraphing = false;
                AttackTimer = TickTimer.CreateFromSeconds(Runner, InfectedRules.RecoverySeconds(Kind, wave, difficulty) * tempo);
                ResolveAttack(definition, wave, difficulty);
                // Reactive Plating can destroy it mid-attack; a Latcher that caught on rides from next tick
                if (IsDead || Latched) return;
            }
        }
        else if (canAttack && AttackTimer.ExpiredOrNotRunning(Runner))
        {
            Telegraphing = true;
            if (IsBoss) BossAttack = bossChoice;
            TelegraphTargetPosition = target.transform.position;
            AttackTimer = TickTimer.CreateFromSeconds(Runner, InfectedRules.TelegraphSeconds(Kind, wave, difficulty) * tempo);
        }

        Vector3 movement = Vector3.zero;
        if (dashing)
        {
            movement = dashMove;
        }
        else if (Telegraphing && definition.Attack == InfectedAttack.Lunge)
        {
            movement = flat.normalized * InfectedRules.LungeSpeed(Kind, wave, difficulty, CurrentModifier);
        }
        else if (!Telegraphing && IsBoss && !QuestBoss && SquadCombatRules.BossWantsSpace(Variant, distance) && Mathf.Abs(delta.y) < 2.5f)
        {
            // Reposition between volleys, but never cancel a telegraph or retreat off a ledge.
            Vector3 retreat = -flat.normalized;
            if (BotNavigation.CanWalkStraight(transform.position, transform.position + retreat * 2f)) movement = retreat * speed * 0.75f;
        }
        else if (!Telegraphing && !canAttack)
        {
            Vector3 goal = plannedTarget == target ? desiredPursuit : target.transform.position;
            if (isRanged && distance < definition.MinimumRange && Mathf.Abs(delta.y) < 2.5f)
            {
                Vector3 retreat = -flat.normalized;
                if (BotNavigation.CanWalkStraight(transform.position, transform.position + retreat * 2f)) movement = retreat * speed;
            }
            else if (isRanged && distance <= definition.AttackRange && visible)
            {
                movement = Vector3.zero;
            }
            // The Corruptor holds just outside the fight
            else if (support && !hunting && SupportHolding(target, definition))
            {
                movement = Vector3.zero;
            }
            if (cornerCount > 0)
            {
                while (corner < cornerCount - 1 && (corners[corner] - transform.position).sqrMagnitude < 1.5f)
                    corner++;
                goal = corners[corner];
            }
            if (movement == Vector3.zero && !(isRanged && distance <= definition.AttackRange && visible)
                && !(support && !hunting && SupportHolding(target, definition)))
            {
                Vector3 heading = Vector3.ProjectOnPlane(goal - transform.position, Vector3.up).normalized;
                // Weaving while closing in on open ground (not round corners or right on top of you)
                float weave = InfectedRules.Weave(Kind, Runner.Tick.Raw * Runner.DeltaTime, (Object.Id.Raw % 10) * 0.1f);
                if (weave != 0f && distance > 4f && Vector3.ProjectOnPlane(goal - transform.position, Vector3.up).sqrMagnitude > 6f)
                    heading = (heading + Vector3.Cross(Vector3.up, heading) * weave).normalized;
                movement = heading * speed * StutterScale(InfectedRules.StutterInterval(Kind));
            }
        }
        verticalSpeed = controller.isGrounded ? -2f : Mathf.Max(-30f, verticalSpeed - 22f * Runner.DeltaTime);
        if (!dashing && !IsBoss) movement += Separation();
        controller.Move((movement + PushVelocity + Vector3.up * verticalSpeed) * Runner.DeltaTime + StepOutOfPlayers());
        PushVelocity = Vector3.MoveTowards(PushVelocity, Vector3.zero, 25f * Runner.DeltaTime);

        // Recover unreachable enemies without awarding a kill or changing the wave composition.
        // The quest's Patient Zero stays: it holds still on purpose while overloaded.
        if (!QuestBoss && strandedTimer.Expired(Runner))
        {
            if (!canAttack && !(support && !hunting && SupportHolding(target, definition)) && (transform.position - lastPosition).sqrMagnitude < 1f)
            {
                TryRecover(match);
                return;
            }
            lastPosition = transform.position;
            strandedTimer = TickTimer.CreateFromSeconds(Runner, 12f);
        }
    }

    // Relocate the existing network object rather than replacing its kind with a Standard.
    // Boss identity, health, armour and quest state all survive recovery.
    private void TryRecover(Manager match)
    {
        if (!recoveryRetry.ExpiredOrNotRunning(Runner)) return;
        if (!match.TryRecoverInfected(Kind, out Vector3 position))
        {
            recoveryRetry = TickTimer.CreateFromSeconds(Runner, 2f);
            return;
        }
        controller.enabled = false;
        transform.position = position;
        controller.enabled = true;
        verticalSpeed = 0f;
        PushVelocity = Vector3.zero;
        Move = InfectedMove.None;
        MoveTimer = TickTimer.None;
        Telegraphing = false;
        AttackTimer = TickTimer.CreateFromSeconds(Runner, 0.5f);
        cornerCount = 0;
        target = null; plannedTarget = null; supportEscort = null; completePursuit = false;
        cachedSeparation = Vector3.zero; separationTimer = TickTimer.None;
        pathRefreshTimer = TickTimer.None;
        decisionTimer = TickTimer.None;
        lastPosition = position;
        strandedTimer = TickTimer.CreateFromSeconds(Runner, 12f);
    }

    // Host: the glitch dash. Holds still through the tell, then bursts along a straight line it checked
    // was walkable (no blinking through walls or off ledges); starts one when the target is in the
    // kind's range and in sight. True while it's telling or dashing; move is the dash's velocity.
    private bool TickDash(Vector3 flat, float distance, CoopDifficulty difficulty, int wave, out Vector3 move)
    {
        move = Vector3.zero;
        if (!InfectedRules.TryDash(Kind, out DashDefinition dash))
        {
            Move = InfectedMove.None;
            return false;
        }
        if (Move == InfectedMove.Tell)
        {
            if (!MoveTimer.Expired(Runner)) return true;
            Move = InfectedMove.Dash;
            MoveTimer = TickTimer.CreateFromSeconds(Runner, dashSeconds);
        }
        if (Move == InfectedMove.Dash)
        {
            if (!MoveTimer.Expired(Runner))
            {
                move = MoveDirection * dash.Speed;
                return true;
            }
            Move = InfectedMove.None;
            dashCooldown = TickTimer.CreateFromSeconds(Runner, InfectedRules.DashCooldown(dash, difficulty) * (0.8f + ((Runner.Tick.Raw + Object.Id.Raw) % 5) * 0.1f));
            return false;
        }
        if (Telegraphing || wave < dash.UnlockWave || !dashCooldown.ExpiredOrNotRunning(Runner)) return false;
        if (distance < dash.MinRange || distance > dash.MaxRange || flat.sqrMagnitude < 0.01f || !HasLineOfSight(target)) return false;
        float seconds = InfectedRules.DashSeconds(dash, distance);
        if (seconds < 0.08f) return false;
        Vector3 toward = flat.normalized;
        Vector3 direction = toward;
        Vector3 from = transform.position;
        bool clear;
        if (dash.Away)
        {
            // Back and to one side, or the other if that's blocked
            float side = (Object.Id.Raw + Runner.Tick.Raw / 40) % 2 == 0 ? 1f : -1f;
            direction = Quaternion.Euler(0f, side * 55f, 0f) * -toward;
            clear = BotNavigation.CanWalkStraight(from, from + direction * dash.Speed * seconds);
            if (!clear)
            {
                direction = Quaternion.Euler(0f, -side * 55f, 0f) * -toward;
                clear = BotNavigation.CanWalkStraight(from, from + direction * dash.Speed * seconds);
            }
        }
        else clear = BotNavigation.CanWalkStraight(from, from + direction * dash.Speed * seconds);
        if (!clear)
        {
            dashCooldown = TickTimer.CreateFromSeconds(Runner, 1f);
            return false;
        }
        Move = InfectedMove.Tell;
        MoveDirection = direction;
        dashSeconds = seconds;
        MoveTimer = TickTimer.CreateFromSeconds(Runner, InfectedRules.DashTell(dash, difficulty));
        return true;
    }

    // Host: the squad is overrun. Crowd round where the last survivor fell, each at its own distance,
    // facing the body (the death cameras are watching)
    private void Swarm(Vector3 point, float speed)
    {
        Vector3 goal = point;
        if (cornerCount > 0)
        {
            while (corner < cornerCount - 1 && (corners[corner] - transform.position).sqrMagnitude < 1.5f)
                corner++;
            goal = corners[corner];
        }
        Vector3 toBody = Vector3.ProjectOnPlane(point - transform.position, Vector3.up);
        float ring = (IsBoss ? 3.2f : 1.3f) + (Object.Id.Raw % 4) * 0.4f;
        Vector3 movement = Vector3.zero;
        if (toBody.magnitude > ring || Mathf.Abs(point.y - transform.position.y) > 2.5f)
        {
            Vector3 heading = Vector3.ProjectOnPlane(goal - transform.position, Vector3.up);
            if (heading.sqrMagnitude > 0.01f) movement = heading.normalized * speed;
        }
        if (toBody.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(toBody);
        if (!IsBoss) movement += Separation();
        verticalSpeed = controller.isGrounded ? -2f : Mathf.Max(-30f, verticalSpeed - 22f * Runner.DeltaTime);
        controller.Move((movement + PushVelocity + Vector3.up * verticalSpeed) * Runner.DeltaTime + StepOutOfPlayers());
        PushVelocity = Vector3.MoveTowards(PushVelocity, Vector3.zero, 25f * Runner.DeltaTime);
    }

    // Host: steering apart from other infected that overlap it (their bodies don't collide with each
    // other), harder the deeper the overlap; two in the very same spot part along an id-based direction
    private const float SeparationSpeed = 4.5f;

    private Vector3 Separation()
    {
        if (!separationTimer.ExpiredOrNotRunning(Runner)) return cachedSeparation;
        separationTimer = TickTimer.CreateFromSeconds(Runner, 0.10f + ((int)Object.Id.Raw & 3) * Runner.DeltaTime);
        Vector3 push = Vector3.zero;
        float radius = SpacingRadius;
        foreach (InfectedDrone other in All)
        {
            if (other == this || other == null || other.IsDead || other.controller == null) continue;
            Vector3 away = Vector3.ProjectOnPlane(transform.position - other.transform.position, Vector3.up);
            float spacing = radius + other.SpacingRadius;
            float distance = away.magnitude;
            if (distance >= spacing || Mathf.Abs(transform.position.y - other.transform.position.y) > 2f) continue;
            if (distance < 0.01f) away = Quaternion.Euler(0f, (Object.Id.Raw * 47) % 360, 0f) * Vector3.forward;
            push += away.normalized * ((spacing - distance) / spacing);
        }
        cachedSeparation = push.sqrMagnitude > 1f ? push.normalized * SeparationSpeed : push * SeparationSpeed;
        return cachedSeparation;
    }

    private float SpacingRadius => controller.radius * transform.lossyScale.x + 0.05f;

    // Patient Zero pushes through drones and energy nodes never move: a drone steps out of all of an overlap with them
    public bool HoldsGround => IsBoss || IsNode;

    // The body's capsule in world space (end sphere centres and radius), for drones stepping out of it
    public void BodyCapsule(out Vector3 bottom, out Vector3 top, out float radius)
    {
        CharacterController body = controller != null ? controller : GetComponent<CharacterController>();
        Vector3 scale = transform.lossyScale;
        radius = body.radius * Mathf.Max(scale.x, scale.z);
        float half = Mathf.Max(0f, body.height * 0.5f * scale.y - radius);
        Vector3 center = transform.TransformPoint(body.center);
        bottom = center - Vector3.up * half;
        top = center + Vector3.up * half;
    }

    // Host: stepping out of half of any overlap with a live drone, which steps out of the other half
    // (Player.StepApart). One that holds its ground leaves it all to the drone.
    private Vector3 StepOutOfPlayers()
    {
        if (HoldsGround) return Vector3.zero;
        BodyCapsule(out Vector3 bottom, out Vector3 top, out float radius);
        uint id = Object.Id.Raw;
        Vector2 push = Vector2.zero;
        foreach (Player player in Player.All)
        {
            if (player == null || player.Object == null || !player.Object.IsValid || player.IsDead || player.IsDowned) continue;
            player.BodyCapsule(out Vector3 otherBottom, out Vector3 otherTop, out float otherRadius);
            push += MovementRules.StepApart(bottom, top, radius, otherBottom, otherTop, otherRadius, 0.5f, id < player.Object.Id.Raw);
        }
        return new Vector3(push.x, 0f, push.y);
    }

    // Host: the speed share for a stutter-step right now (0 frozen, more in the lurch after, else 1)
    private float StutterScale(float interval)
    {
        if (interval <= 0f) return 1f;
        if (stutterHold.IsRunning)
        {
            if (!stutterHold.Expired(Runner)) return 0f;
            stutterHold = TickTimer.None;
            stutterBurst = TickTimer.CreateFromSeconds(Runner, InfectedRules.StutterBurstSeconds);
        }
        if (stutterBurst.IsRunning && !stutterBurst.Expired(Runner)) return InfectedRules.StutterBurstScale;
        if (!stutterNext.ExpiredOrNotRunning(Runner)) return 1f;
        float jitter = ((Object.Id.Raw * 31 + Runner.Tick.Raw) % 100) / 100f;
        stutterHold = TickTimer.CreateFromSeconds(Runner, InfectedRules.StutterSeconds);
        stutterNext = TickTimer.CreateFromSeconds(Runner, interval * (0.7f + 0.6f * jitter));
        return 0f;
    }

    private void UpdatePursuit(Manager match, InfectedDefinition definition)
    {
        target = NearestSurvivor(null);
        if (target == null)
        {
            cornerCount = 0; completePursuit = false; plannedTarget = null;
            if (match.CoopOverrun && BotNavigation.FindPath(transform.position, match.CoopFallPosition, path ??= new NavMeshPath(), out _))
            { cornerCount = BotNavigation.ReadCorners(path, ref corners); corner = cornerCount > 1 ? 1 : 0; }
            return;
        }
        supportEscort = Kind == InfectedKind.Corruptor || (IsBoss && !QuestBoss && Variant == BossVariant.HiveMind) ? FindSupportEscort(target) : null;
        Vector3 desired = PursuitPoint(target, definition);
        desiredPursuit = desired;
        bool targetChanged = target != plannedTarget;
        bool moved = (desired - plannedPursuit).sqrMagnitude >= 2.25f;
        // Unchanged unreachable targets used to trigger a full path search every decision.
        // Retry sooner than the ordinary refresh, staggered by object id; target changes and
        // meaningful movement still bypass the timer.
        if (!targetChanged && !moved && !pathRefreshTimer.ExpiredOrNotRunning(Runner)) return;
        float stagger = ((int)Object.Id.Raw & 7) * 0.06f;
        pathRefreshTimer = TickTimer.CreateFromSeconds(Runner, 1.2f + stagger);
        path ??= new NavMeshPath();
        bool found = BotNavigation.FindPath(transform.position, desired, path, out bool complete);
        // A flank/stand-off point may be obstructed; try the actual survivor before changing victim.
        if ((!found || !complete) && (desired - target.transform.position).sqrMagnitude > 1f)
        {
            desired = target.transform.position;
            found = BotNavigation.FindPath(transform.position, desired, path, out complete);
        }
        cornerCount = found ? BotNavigation.ReadCorners(path, ref corners) : 0;
        completePursuit = found && complete;
        if (!completePursuit)
        {
            // At most one alternative survivor path per decision.
            Player alternate = NearestSurvivor(target);
            if (alternate != null && BotNavigation.FindPath(transform.position, alternate.transform.position, path, out bool reachable) && reachable)
            {
                target = alternate; desired = alternate.transform.position;
                cornerCount = BotNavigation.ReadCorners(path, ref corners); completePursuit = true;
            }
        }
        plannedTarget = target; plannedPursuit = desired; desiredPursuit = desired;
        if (!completePursuit) pathRefreshTimer = TickTimer.CreateFromSeconds(Runner, 0.65f + stagger * 0.5f);
        corner = cornerCount > 1 ? 1 : 0;
    }

    private Player NearestSurvivor(Player excluded)
    {
        Player nearest = null;
        float distance = float.MaxValue;
        foreach (Player candidate in Player.All)
        {
            if (candidate == excluded || !IsLivingSurvivor(candidate)) continue;
            Vector3 offset = candidate.transform.position - transform.position;
            bool spreading = Kind == InfectedKind.Standard || Kind == InfectedKind.Rusher;
            int assigned = 0;
            if (spreading)
                foreach (InfectedDrone other in All)
                    if (other != this && other != null && !other.IsDead && other.target == candidate && ++assigned >= 4) break;
            float next = SquadCombatRules.PursuitScore(offset.sqrMagnitude, offset.y, assigned, candidate == target, spreading);
            if (Kind == InfectedKind.Overloader || Kind == InfectedKind.Bloater)
            {
                int clustered = 0;
                foreach (Player ally in Player.All)
                    if (ally != candidate && IsLivingSurvivor(ally) && (ally.transform.position - candidate.transform.position).sqrMagnitude < 25f) clustered++;
                next /= 1f + 0.25f * clustered;
            }
            // Bile: every infected goes for the survivor it marked first
            if (Manager.Instance != null && Manager.Instance.IsBiled(candidate.Owner)) next *= InfectedRules.BilePursuitScale;
            if (next >= distance) continue;
            distance = next; nearest = candidate;
        }
        return nearest;
    }

    // Host, every tick of the quest boss: moves through its phases (Overload calls up the energy
    // nodes; Exposed sheds the armour), stays shielded while overloaded, and summons infected in the
    // Armored and Final breach phases
    private void TickQuestBoss(Manager match)
    {
        if (BossPhase == 0) BossPhase = 1;
        bool overloadSettling = BossPhase == 2 && !PhaseGrace.ExpiredOrNotRunning(Runner);
        byte next = overloadSettling ? BossPhase : InfectedRules.NextQuestBossPhase(BossPhase, Health, CombatMaxHealth, LivingNodes());
        if (next != BossPhase)
        {
            BossPhase = next;
            Telegraphing = false;
            AttackTimer = TickTimer.CreateFromSeconds(Runner, 1f);
            PhaseGrace = TickTimer.CreateFromSeconds(Runner, 1f);
            SummonTimer = TickTimer.None;
            if (next == 2) match.SpawnBossNodes(transform.position);
            if (next == 3)
            {
                ArmorPlates = 0;
                PlateHealth = 0;
            }
        }
        Shielded = BossPhase == 2;
        float summon = InfectedRules.QuestBossSummonSeconds(BossPhase);
        if (summon <= 0f || !SummonTimer.ExpiredOrNotRunning(Runner)) return;
        if (SummonTimer.IsRunning) match.SummonInfected(transform.position, InfectedRules.QuestBossSummonCount(BossPhase, Player.All.Count));
        SummonTimer = TickTimer.CreateFromSeconds(Runner, summon);
    }

    private static int LivingNodes()
    {
        int nodes = 0;
        foreach (InfectedDrone other in All)
        {
            if (other != null && !other.IsDead && other.Kind == InfectedKind.EnergyNode) nodes++;
        }
        return nodes;
    }

    // Everyone: a phase change seen happening is announced (one found on joining just shows)
    private void ShowBossPhase()
    {
        bool first = shownPhase == 0;
        shownPhase = BossPhase;
        if (first || BossPhase <= 1) return;
        Color accent = CurrentAccent;
        PlasmaBlast.Spawn(transform.position + Vector3.up * 1.5f, BossPhase == 2 ? AccentColor(InfectedKind.EnergyNode) : accent);
        GameSfx.PlayAt(GameSfx.ArcZap, transform.position, 0.3f, 60f, 0.6f);
        switch (BossPhase)
        {
            case 2: FeedbackUI.Callout("PATIENT ZERO OVERLOADS", "DESTROY THE ENERGY NODES", 2, false, priority: HudAttention.Priority.High); break;
            case 3: FeedbackUI.Callout("SHIELD DOWN  ·  CAP EXPOSED", "CAPSHOTS DEAL FAR MORE", 2, false, priority: HudAttention.Priority.High); break;
            case 4: FeedbackUI.Callout("FINAL BREACH", "FINISH IT WITH A CAPSHOT", 3, true, priority: HudAttention.Priority.High); break;
        }
    }

    // Host: the quest is won; whatever infected are left collapse (no Scrap)
    internal void Collapse()
    {
        if (!HasStateAuthority || IsDead) return;
        Health = 0;
        Telegraphing = false;
        Manager.Instance?.InfectedDeath(this, Vector3.up, Vector3.zero, false, false);
        Runner.Despawn(Object);
    }

    // An energy node: a glowing crystal on a dark base where the drone would be (its hitboxes stay)
    private void BuildEnergyNode()
    {
        foreach (Renderer part in GetComponentsInChildren<Renderer>(true)) part.enabled = false;
        Material graphite = GunParts.MaterialOf(GunDesign.Finish.Graphite);
        Mesh cube = GunParts.MeshOf(GunDesign.Shape.Box);
        CreateNodePart("Node Base", cube, graphite, new Vector3(0f, 0.2f, 0f), new Vector3(1.1f, 0.4f, 1.1f), Quaternion.identity);
        CreateNodePart("Node Collar", cube, graphite, new Vector3(0f, 1.9f, 0f), new Vector3(0.8f, 0.15f, 0.8f), Quaternion.Euler(0f, 45f, 0f));
        nodeGlow = CreateNodePart("Node Crystal", cube, DroneBody.GlowMaterial, new Vector3(0f, 1.1f, 0f), new Vector3(0.5f, 1.5f, 0.5f), Quaternion.Euler(0f, 45f, 0f));
        nodeGlow.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        corruptionBlock = new MaterialPropertyBlock();
    }

    private Renderer CreateNodePart(string name, Mesh mesh, Material material, Vector3 position, Vector3 scale, Quaternion rotation)
    {
        Renderer part = CreateArmorRenderer(name, mesh, material, transform);
        part.transform.localPosition = position;
        part.transform.localRotation = rotation;
        part.transform.localScale = scale;
        return part;
    }

    // The crystal turns and breathes, dimming as it's damaged
    private void RenderEnergyNode()
    {
        if (nodeGlow == null) return;
        float health = (float)Health / Mathf.Max(1, CombatMaxHealth);
        Color color = CurrentAccent * (0.6f + 2.6f * health * (0.75f + 0.25f * Mathf.Sin(Time.time * 4f)));
        corruptionBlock.SetColor(BaseColorId, CurrentAccent);
        corruptionBlock.SetColor(ColorId, CurrentAccent);
        corruptionBlock.SetColor(EmissionColorId, color);
        nodeGlow.SetPropertyBlock(corruptionBlock);
        nodeGlow.transform.localRotation = Quaternion.Euler(0f, 45f + Time.time * 40f, 0f);
        // Feeding the overloaded boss: a crackling tether from the crystal to it
        InfectedDrone boss = null;
        foreach (InfectedDrone other in All)
            if (other != null && other.QuestBoss && !other.IsDead && other.BossPhase == 2) { boss = other; break; }
        DrawTether(ref tether, boss != null, transform.position + Vector3.up * 1.4f,
            boss != null ? boss.transform.position + Vector3.up * 1.8f : Vector3.zero, CurrentAccent, 0.12f);
    }

    private bool InCorruptorField()
    {
        float radius = InfectedRules.Definition(InfectedKind.Corruptor).BlastRadius;
        foreach (InfectedDrone other in All)
        {
            if (other == null || other == this || other.IsDead || (other.Kind != InfectedKind.Corruptor && other.Variant != BossVariant.HiveMind)) continue;
            if ((other.transform.position - transform.position).sqrMagnitude <= radius * radius) return true;
        }
        return false;
    }

    private Vector3 PursuitPoint(Player survivor, InfectedDefinition definition)
    {
        Vector3 destination = survivor.transform.position;
        Vector3 away = Vector3.ProjectOnPlane(transform.position - destination, Vector3.up).normalized;
        float distance = Vector3.Distance(transform.position, destination);
        if (Mathf.Abs(transform.position.y - destination.y) > 2.5f) return destination;
        if (Kind == InfectedKind.Rusher && distance > 9f)
            return destination + Quaternion.Euler(0f, ((int)Object.Id.Raw & 1) == 0 ? 65f : -65f, 0f) * away * 4f;
        if (Kind == InfectedKind.Standard && distance > 6f)
            return destination + Quaternion.Euler(0f, (((int)Object.Id.Raw % 5) - 2) * 22f, 0f) * away * 2.5f;
        if (IsBoss && !QuestBoss && Variant == BossVariant.Overseer) return destination + away * 12f;
        if (IsBoss && !QuestBoss && Variant == BossVariant.HiveMind && supportEscort != null && !supportEscort.IsDead)
        {
            Vector3 behind = Vector3.ProjectOnPlane(supportEscort.transform.position - destination, Vector3.up).normalized;
            return supportEscort.transform.position + behind * 4f;
        }
        if (!InfectedRules.IsRangedAttack(definition.Attack) && definition.Attack != InfectedAttack.Support) return destination;
        if (Kind == InfectedKind.Corruptor)
        {
            InfectedDrone escort = supportEscort != null && !supportEscort.IsDead ? supportEscort : null;
            if (escort != null)
            {
                Vector3 behind = Vector3.ProjectOnPlane(escort.transform.position - destination, Vector3.up).normalized;
                return escort.transform.position + behind * 3f;
            }
        }
        return destination + away * (definition.MinimumRange + 3f);
    }

    private InfectedDrone FindSupportEscort(Player survivor)
    {
        InfectedDrone escort = null; float best = 18f * 18f;
        foreach (InfectedDrone other in All)
        {
            if (other == null || other == this || other.IsDead || other.IsNode || other.Kind == InfectedKind.Corruptor
                || Mathf.Abs(other.transform.position.y - transform.position.y) > 2.5f) continue;
            float d = (other.transform.position - transform.position).sqrMagnitude;
            if (d >= best || (other.transform.position - survivor.transform.position).sqrMagnitude > 20f * 20f) continue;
            best = d; escort = other;
        }
        return escort;
    }

    private bool SupportHolding(Player survivor, InfectedDefinition definition)
    {
        if (Kind != InfectedKind.Corruptor || !IsLivingSurvivor(survivor)) return false;
        float d = Vector3.Distance(transform.position, survivor.transform.position);
        return d >= definition.MinimumRange && d <= definition.MinimumRange + 5f
            && (desiredPursuit - transform.position).sqrMagnitude < 9f;
    }

    private bool HasLineOfSight(Player survivor)
    {
        return !Physics.Linecast(transform.position + Vector3.up * 1.3f, survivor.EyePosition,
            Player.WorldMask, QueryTriggerInteraction.Ignore);
    }

    private void ResolveAttack(InfectedDefinition definition, int wave, CoopDifficulty difficulty)
    {
        int damage = InfectedRules.Damage(Kind, wave, difficulty, CurrentFinalWave);
        InfectedAttack attack = CurrentAttack;
        if (attack == InfectedAttack.Latch)
        {
            TryLatch(definition);
            return;
        }
        if (attack == InfectedAttack.Spit)
        {
            RPC_Strike((byte)attack, TelegraphTargetPosition);
            Manager.Instance?.SpawnAcid(TelegraphTargetPosition, definition.BlastRadius, InfectedRules.AcidSeconds, damage);
            return;
        }
        if (attack == InfectedAttack.Shockwave)
        {
            RPC_Strike((byte)attack, transform.position);
            foreach (Player survivor in Player.All)
            {
                if (!IsLivingSurvivor(survivor)) continue;
                Vector3 toSurvivor = survivor.transform.position - transform.position;
                float distance = Vector3.ProjectOnPlane(toSurvivor, Vector3.up).magnitude;
                if (distance > AttackRadius || Mathf.Abs(toSurvivor.y) > 2.5f || !HasLineOfSight(survivor)) continue;
                bool protectedSurvivor = survivor.IsProtected;
                DamageSurvivor(survivor, damage, IsBoss ? BossDisplayName : "BRUTE SHOCKWAVE", toSurvivor);
                if (!protectedSurvivor) survivor.Push(toSurvivor.normalized * 4f + Vector3.up * 2f);
            }
            return;
        }

        if (attack == InfectedAttack.Ranged)
        {
            RPC_Strike((byte)attack, TelegraphTargetPosition);
            foreach (Player survivor in Player.All)
            {
                if (!IsLivingSurvivor(survivor) ||
                    Mathf.Abs(survivor.transform.position.y - TelegraphTargetPosition.y) > 2.5f ||
                    Vector3.ProjectOnPlane(survivor.transform.position - TelegraphTargetPosition, Vector3.up).sqrMagnitude > definition.BlastRadius * definition.BlastRadius ||
                    !HasLineOfSight(survivor)) continue;
                DamageSurvivor(survivor, damage, IsBoss ? BossDisplayName + " BOLT" : "SENTINEL BOLT", survivor.transform.position - transform.position);
            }
            return;
        }

        if (attack == InfectedAttack.Melee || attack == InfectedAttack.Lunge)
            RPC_Strike((byte)attack, IsLivingSurvivor(target) ? target.transform.position : transform.position + transform.forward * 2f);
        if (!IsLivingSurvivor(target) || !HasLineOfSight(target)) return;
        Vector3 flat = Vector3.ProjectOnPlane(target.transform.position - transform.position, Vector3.up);
        float range = definition.Attack == InfectedAttack.Lunge ? 2.7f : definition.AttackRange;
        if (Mathf.Abs(target.transform.position.y - transform.position.y) > 2.5f || flat.sqrMagnitude > range * range) return;
        string attackName = definition.Attack == InfectedAttack.Lunge ? "RUSHER LUNGE" : "CORRUPTED DRONE";
        DamageSurvivor(target, damage, attackName, flat);
        Manager.Instance?.ReactivePlating(target);
    }

    // Host: the Latcher leaps onto its target's back, if it's still close, in sight and free of another
    private void TryLatch(InfectedDefinition definition)
    {
        if (!IsLivingSurvivor(target) || target.IsProtected || !HasLineOfSight(target)) return;
        Vector3 offset = target.transform.position - transform.position;
        float reach = definition.AttackRange + 0.6f;
        if (Mathf.Abs(offset.y) > 2.5f || Vector3.ProjectOnPlane(offset, Vector3.up).sqrMagnitude > reach * reach) return;
        foreach (InfectedDrone other in All)
            if (other != null && other != this && !other.IsDead && other.Latched && other.LatchedTo == target.Owner) return;
        Latched = true;
        LatchedTo = target.Owner;
        latchShakes = 0;
        latchPulse = TickTimer.CreateFromSeconds(Runner, InfectedRules.LatchPulseSeconds);
        Move = InfectedMove.None;
        if (controller != null) controller.enabled = false;
        RPC_Latch(true, target.Owner);
        Manager.Instance?.ReactivePlating(target);
    }

    // Host: clinging on, riding its victim's back and draining them, until they go down
    private void TickLatch()
    {
        Player victim = Player.FindPlayer(LatchedTo);
        if (!IsLivingSurvivor(victim))
        {
            Detach(Vector3.up * 2f);
            return;
        }
        Transform back = victim.transform;
        transform.position = back.position - back.forward * 0.7f + Vector3.up * 1.1f;
        transform.rotation = back.rotation;
        if (!latchPulse.ExpiredOrNotRunning(Runner)) return;
        latchPulse = TickTimer.CreateFromSeconds(Runner, InfectedRules.LatchPulseSeconds);
        DamageSurvivor(victim, InfectedRules.Damage(Kind, CurrentWave, CurrentDifficulty, CurrentFinalWave), "LATCHER", -back.forward);
    }

    // Host: knocked (or shaken) off; it reels for a moment before it can try again
    private void Detach(Vector3 velocity)
    {
        PlayerRef victim = LatchedTo;
        Latched = false;
        LatchedTo = PlayerRef.None;
        latchShakes = 0;
        Telegraphing = false;
        AttackTimer = TickTimer.CreateFromSeconds(Runner, InfectedRules.LatchStunSeconds);
        if (controller != null) controller.enabled = true;
        PushVelocity = velocity;
        decisionTimer = TickTimer.None;
        RPC_Latch(false, victim);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_Latch(NetworkBool on, PlayerRef victim)
    {
        GameSfx.PlayAt(on ? GameSfx.SpecialVoice(Kind) : GameSfx.InfectedBlink, transform.position + Vector3.up, 0.14f, 35f, on ? 1.35f : 0.9f);
        Player pinned = on ? Player.FindPlayer(victim) : null;
        InfectedFx.ShockRing(pinned != null ? pinned.transform.position : transform.position, on ? 2.2f : 1.4f, AccentColor(InfectedKind.Latcher), on ? 0.45f : 0.35f);
        KillSpark.SpawnSmall(transform.position + Vector3.up * 0.5f, Vector3.up * 2f, AccentColor(InfectedKind.Latcher), on ? 6 : 4);
        if (on) Manager.Instance?.LatcherCue(victim);
    }

    // An Overloader that reaches its target goes off: no scrap for anyone
    private void SelfDestruct()
    {
        Health = 0;
        Telegraphing = false;
        Manager.Instance?.InfectedDeath(this, Vector3.up, Vector3.zero, false, false);
        if (Kind == InfectedKind.Bloater) BileBurst();
        else Detonate(PlayerRef.None, true);
        if (Elite == EliteAffix.Splitter && Manager.Instance != null) Manager.Instance.SplitInfected(transform.position);
        Runner.Despawn(Object);
    }

    // The Overloader's blast: survivors (when it went off by itself) and every other infected nearby,
    // credited to whoever killed it, so one shot can set off a chain of them
    private void Detonate(PlayerRef credit, bool hurtSurvivors)
    {
        InfectedDefinition definition = InfectedRules.Definition(Kind);
        Vector3 center = transform.position + Vector3.up;
        float radius = definition.BlastRadius;
        Manager.Instance?.InfectedBurst(center, InfectedKind.Overloader);
        if (hurtSurvivors)
        {
            int damage = InfectedRules.Damage(Kind, CurrentWave, CurrentDifficulty, CurrentFinalWave);
            foreach (Player survivor in Player.All.ToArray())
            {
                if (!IsLivingSurvivor(survivor)) continue;
                Vector3 offset = survivor.transform.position - transform.position;
                if (offset.sqrMagnitude > radius * radius || !HasLineOfSight(survivor)) continue;
                DamageSurvivor(survivor, damage, "OVERLOADER", offset);
            }
        }
        foreach (InfectedDrone enemy in All.ToArray())
        {
            if (enemy == null || enemy == this || enemy.IsDead) continue;
            Vector3 offset = enemy.transform.position - transform.position;
            if (offset.sqrMagnitude > radius * radius) continue;
            enemy.TakeDamage(InfectedRules.OverloaderInfectedDamage, credit, Manager.OverloaderWeaponName, false, offset.normalized);
        }
    }

    // Everyone, cosmetic (Manager.RPC_InfectedBurst): a Volatile elite's burst, a Bloater's bile or an Overloader's blast
    internal static void ShowBurst(Vector3 center, InfectedKind kind, EliteAffix elite)
    {
        if (elite == EliteAffix.Volatile)
        {
            PlasmaBlast.Spawn(center, EliteColor(EliteAffix.Volatile));
            InfectedFx.ShockRing(center - Vector3.up, InfectedRules.VolatileRadius, EliteColor(EliteAffix.Volatile), 0.45f);
            return;
        }
        bool bile = kind == InfectedKind.Bloater;
        Color color = AccentColor(bile ? InfectedKind.Bloater : InfectedKind.Overloader);
        float radius = InfectedRules.Definition(bile ? InfectedKind.Bloater : InfectedKind.Overloader).BlastRadius;
        PlasmaBlast.Spawn(center, color);
        InfectedFx.ShockRing(center - Vector3.up, radius, color, bile ? 0.55f : 0.45f);
        if (!bile) return;
        KillSpark.SpawnSmall(center, Vector3.up * 4f, color, 10);
        GameSfx.PlayAt(GameSfx.InfectedScreech, center, 0.119f, 45f, 0.5f);
    }

    // Host: the Bloater bursts (by itself or killed): survivors close by in sight take a little damage and
    // are biled, which draws the infected and a horde onto them (Manager.BileSurvivors)
    private void BileBurst()
    {
        float radius = InfectedRules.Definition(Kind).BlastRadius;
        Manager.Instance?.InfectedBurst(transform.position + Vector3.up, InfectedKind.Bloater);
        int damage = InfectedRules.Damage(Kind, CurrentWave, CurrentDifficulty, CurrentFinalWave);
        List<PlayerRef> biled = null;
        foreach (Player survivor in Player.All.ToArray())
        {
            if (!IsLivingSurvivor(survivor)) continue;
            Vector3 offset = survivor.transform.position - transform.position;
            if (offset.sqrMagnitude > radius * radius || !HasLineOfSight(survivor)) continue;
            (biled ??= new List<PlayerRef>()).Add(survivor.Owner);
            DamageSurvivor(survivor, damage, "BLOATER BILE", offset);
        }
        if (biled != null) Manager.Instance?.BileSurvivors(biled, transform.position);
    }

    private static bool IsLivingSurvivor(Player survivor) =>
        survivor != null && survivor.Object != null && survivor.Object.IsValid && !survivor.IsDead && !survivor.IsDowned;

    private void DamageSurvivor(Player survivor, int damage, string attackName, Vector3 direction)
    {
        survivor.TakeDamage(damage, PlayerRef.None, attackName, false, direction.normalized, Vector3.up * 0.3f, transform.position);
    }

    private void ApplyVisualShape()
    {
        ApplyVisualShape(shell, head, Kind);
    }

    internal static void ApplyVisualShape(Transform shell, Transform head, InfectedKind kind)
    {
        if (shell == null || head == null) return;
        switch (kind)
        {
            case InfectedKind.Rusher:
                shell.localScale = Vector3.Scale(shell.localScale, new Vector3(0.85f, 0.8f, 0.85f));
                head.localScale *= 0.9f;
                break;
            case InfectedKind.Brute:
                shell.localScale = Vector3.Scale(shell.localScale, new Vector3(1.45f, 1.2f, 1.35f));
                head.localScale *= 1.12f;
                break;
            case InfectedKind.Sentinel:
                shell.localScale = Vector3.Scale(shell.localScale, new Vector3(0.9f, 1.35f, 0.9f));
                head.localScale *= 0.92f;
                break;
            case InfectedKind.PatientZero:
                shell.localScale = Vector3.Scale(shell.localScale, new Vector3(1.9f, 1.6f, 1.8f));
                head.localScale *= 1.45f;
                break;
            case InfectedKind.Overloader:
                shell.localScale = Vector3.Scale(shell.localScale, new Vector3(1.05f, 0.8f, 1.05f));
                head.localScale *= 0.95f;
                break;
            case InfectedKind.Corruptor:
                shell.localScale = Vector3.Scale(shell.localScale, new Vector3(0.95f, 1.25f, 0.95f));
                head.localScale *= 1.05f;
                break;
            case InfectedKind.Latcher:
                shell.localScale = Vector3.Scale(shell.localScale, new Vector3(0.8f, 0.7f, 1f));
                head.localScale *= 0.85f;
                break;
            case InfectedKind.Spitter:
                shell.localScale = Vector3.Scale(shell.localScale, new Vector3(0.85f, 1.15f, 0.85f));
                head.localScale *= 1.1f;
                break;
            case InfectedKind.Bloater:
                shell.localScale = Vector3.Scale(shell.localScale, new Vector3(1.55f, 1.3f, 1.55f));
                head.localScale *= 0.9f;
                break;
        }
    }

    internal static Color AccentColor(InfectedKind kind)
    {
        switch (kind)
        {
            case InfectedKind.Rusher: return new Color(1f, 0.42f, 0.12f);
            case InfectedKind.Brute: return new Color(0.72f, 0.12f, 0.24f);
            case InfectedKind.Sentinel: return new Color(0.2f, 0.78f, 1f);
            case InfectedKind.PatientZero: return new Color(0.68f, 0.24f, 1f);
            case InfectedKind.Overloader: return new Color(1f, 0.86f, 0.12f);
            case InfectedKind.Corruptor: return new Color(0.3f, 1f, 0.5f);
            case InfectedKind.EnergyNode: return new Color(0.45f, 0.92f, 1f);
            case InfectedKind.Latcher: return new Color(1f, 0.3f, 0.75f);
            case InfectedKind.Spitter: return new Color(0.72f, 1f, 0.08f);
            case InfectedKind.Bloater: return new Color(0.8f, 0.55f, 0.2f);
            default: return CorruptionColor;
        }
    }

    private void BuildCorruptedArmor(Color accent)
    {
        if (shell == null || head == null) return;
        int armorKey = (int)Kind * 4 + (int)Variant;
        if (!armorMeshes.TryGetValue(armorKey, out Mesh[] meshes) || meshes[0] == null)
        {
            // Head parts are built round the head's centre so they turn with it (InfectedLook twitches it)
            var plates = new List<CombineInstance>();
            var cracks = new List<CombineInstance>();
            var headPlates = new List<CombineInstance>();
            var headCracks = new List<CombineInstance>();
            Vector3 body = shell.localPosition;
            Vector3 face = Vector3.zero;
            for (int side = -1; side <= 1; side += 2)
            {
                AddArmorPart(plates, body + new Vector3(side * 0.22f, 0.10f, 0.21f),
                    new Vector3(0.15f, 0.38f, 0.10f), new Vector3(0f, side * 25f, side * 18f));
                AddArmorPart(headPlates, face + new Vector3(side * 0.18f, 0.12f, 0.29f),
                    new Vector3(0.25f, 0.045f, 0.07f), new Vector3(0f, side * 12f, -side * 18f));
                AddArmorPart(cracks, body + new Vector3(side * 0.19f, -0.06f, 0.29f),
                    new Vector3(0.025f, 0.25f, 0.018f), new Vector3(0f, 0f, side * 20f));

                if (Kind == InfectedKind.Rusher)
                {
                    AddArmorPart(plates, body + new Vector3(side * 0.29f, 0.06f, -0.10f),
                        new Vector3(0.08f, 0.38f, 0.18f), new Vector3(22f, side * 12f, -side * 30f));
                }
                else if (Kind == InfectedKind.Brute)
                {
                    AddArmorPart(plates, body + new Vector3(side * 0.30f, 0.27f, 0f),
                        new Vector3(0.19f, 0.28f, 0.40f), new Vector3(0f, 0f, -side * 12f));
                    AddArmorPart(cracks, body + new Vector3(side * 0.34f, 0.27f, 0.205f),
                        new Vector3(0.08f, 0.025f, 0.018f), Vector3.zero);
                }
                else if (Kind == InfectedKind.PatientZero)
                {
                    AddArmorPart(plates, body + new Vector3(side * 0.32f, 0.30f, 0f),
                        new Vector3(0.22f, 0.32f, 0.44f), new Vector3(0f, 0f, -side * 16f));
                    // Different silhouettes, with no additional colliders or hitboxes.
                    if (Variant == BossVariant.Warden)
                    {
                        AddArmorPart(plates, body + new Vector3(side * 0.59f, 0.18f, 0.03f),
                            new Vector3(0.27f, 0.48f, 0.65f), new Vector3(0f, side * 12f, -side * 12f));
                        AddArmorPart(cracks, body + new Vector3(side * 0.63f, 0.22f, 0.36f),
                            new Vector3(0.12f, 0.15f, 0.035f), Vector3.zero);
                    }
                    else if (Variant == BossVariant.Overseer)
                    {
                        AddArmorPart(plates, body + new Vector3(side * 0.48f, 0.50f, -0.10f),
                            new Vector3(0.13f, 0.78f, 0.18f), new Vector3(0f, 0f, -side * 12f));
                        AddArmorPart(cracks, body + new Vector3(side * 0.48f, 0.50f, 0.005f),
                            new Vector3(0.04f, 0.61f, 0.035f), new Vector3(0f, 0f, -side * 12f));
                    }
                    else if (Variant == BossVariant.HiveMind)
                    {
                        AddArmorPart(headPlates, face + new Vector3(side * 0.35f, 0.35f, -0.12f),
                            new Vector3(0.10f, 0.48f, 0.10f), new Vector3(0f, 0f, -side * 35f));
                        AddArmorPart(headCracks, face + new Vector3(side * 0.48f, 0.55f, -0.12f),
                            new Vector3(0.16f, 0.16f, 0.16f), new Vector3(45f, 45f, 0f));
                    }
                    else AddArmorPart(headPlates, face + new Vector3(side * 0.14f, 0.30f, 0f),
                        new Vector3(0.06f, 0.26f, 0.06f), new Vector3(0f, 0f, -side * 22f));
                    AddArmorPart(cracks, body + new Vector3(0f, 0.05f, side * 0.30f),
                        new Vector3(0.18f, 0.18f, 0.02f), new Vector3(0f, 0f, 45f));
                }
                else if (Kind == InfectedKind.Overloader)
                {
                    AddArmorPart(cracks, body + new Vector3(side * 0.24f, 0.02f, 0.12f),
                        new Vector3(0.06f, 0.30f, 0.06f), new Vector3(0f, 0f, side * 10f));
                    AddArmorPart(plates, body + new Vector3(0f, -0.18f, side * 0.24f),
                        new Vector3(0.36f, 0.08f, 0.08f), Vector3.zero);
                }
                else if (Kind == InfectedKind.Corruptor)
                {
                    AddArmorPart(headPlates, face + new Vector3(side * 0.12f, 0.36f, -0.04f),
                        new Vector3(0.04f, 0.34f, 0.04f), new Vector3(0f, 0f, -side * 14f));
                    AddArmorPart(headCracks, face + new Vector3(side * 0.16f, 0.55f, -0.04f),
                        new Vector3(0.07f, 0.07f, 0.07f), new Vector3(45f, 45f, 0f));
                }
                else if (Kind == InfectedKind.Sentinel)
                {
                    AddArmorPart(plates, body + new Vector3(side * 0.25f, 0.38f, -0.08f),
                        new Vector3(0.08f, 0.55f, 0.15f), new Vector3(0f, 0f, -side * 8f));
                    AddArmorPart(cracks, body + new Vector3(side * 0.25f, 0.38f, 0.005f),
                        new Vector3(0.025f, 0.38f, 0.018f), new Vector3(0f, 0f, -side * 8f));
                }
            }
            meshes = new[]
            {
                MergeArmorParts("Infected Armor", plates), MergeArmorParts("Corruption Cracks", cracks),
                MergeArmorParts("Infected Head Armor", headPlates), MergeArmorParts("Head Corruption Cracks", headCracks),
            };
            armorMeshes[armorKey] = meshes;
        }

        Material graphite = GunParts.MaterialOf(GunDesign.Finish.Graphite);
        // The head's parts sit under a child that undoes the head's scale
        var headArmor = new GameObject("Head Armor") { layer = gameObject.layer }.transform;
        headArmor.SetParent(head, false);
        Vector3 hs = head.localScale;
        headArmor.localScale = new Vector3(1f / hs.x, 1f / hs.y, 1f / hs.z);
        bodyArmor.Add(CreateArmorRenderer("Corrupted Armor", meshes[0], graphite, transform).transform);
        corruptionLights = CreateArmorRenderer("Corruption Cracks", meshes[1], DroneBody.GlowMaterial, transform);
        corruptionLights.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        bodyArmor.Add(corruptionLights.transform);
        CreateArmorRenderer("Corrupted Head Armor", meshes[2], graphite, headArmor);
        headCorruptionLights = CreateArmorRenderer("Head Corruption Cracks", meshes[3], DroneBody.GlowMaterial, headArmor);
        if (headCorruptionLights != null) headCorruptionLights.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        corruptionBlock = new MaterialPropertyBlock();
        PaintCorruptionLights(accent, Telegraphing);
    }

    private static void AddArmorPart(List<CombineInstance> parts, Vector3 position, Vector3 scale, Vector3 rotation)
    {
        parts.Add(new CombineInstance
        {
            mesh = GunParts.MeshOf(GunDesign.Shape.Box),
            transform = Matrix4x4.TRS(position, Quaternion.Euler(rotation), scale)
        });
    }

    private static Mesh MergeArmorParts(string name, List<CombineInstance> parts)
    {
        if (parts.Count == 0) return null;
        Mesh mesh = new Mesh { name = name };
        mesh.CombineMeshes(parts.ToArray(), true, true);
        return mesh;
    }

    private Renderer CreateArmorRenderer(string name, Mesh mesh, Material material, Transform parent)
    {
        if (mesh == null) return null;
        GameObject part = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        part.layer = gameObject.layer;
        part.transform.SetParent(parent, false);
        part.GetComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = part.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        return renderer;
    }

    private void PaintCorruptionLights(Color accent, bool telegraph)
    {
        shownTelegraph = telegraph;
        Color color = telegraph ? Color.Lerp(accent, Color.white, 0.65f) : accent;
        corruptionBlock.SetColor(BaseColorId, color);
        corruptionBlock.SetColor(ColorId, color);
        corruptionBlock.SetColor(EmissionColorId, color * 3f);
        corruptionLights.SetPropertyBlock(corruptionBlock);
        if (headCorruptionLights != null) headCorruptionLights.SetPropertyBlock(corruptionBlock);
    }

    // Everyone, cosmetic: the floor marking (and a Sentinel's or the boss's aim line) its area attacks charge on
    private void BuildDangerMarkings()
    {
        if (Kind != InfectedKind.Brute && Kind != InfectedKind.Sentinel && Kind != InfectedKind.Overloader
            && Kind != InfectedKind.Spitter && Kind != InfectedKind.Bloater && !IsBoss) return;
        dangerMark = InfectedFx.CreateMarking(transform, "Infected Danger Zone");
        if (Kind != InfectedKind.Sentinel && Kind != InfectedKind.Spitter && !IsBoss) return;
        aimLine = NewRibbon("Infected Aim Line", 2);
        aimLine.enabled = false;
    }

    private LineRenderer NewRibbon(string name, int points)
    {
        LineRenderer line = new GameObject(name, typeof(LineRenderer)) { layer = Layers.RemotePlayer }.GetComponent<LineRenderer>();
        line.transform.SetParent(transform, false);
        line.sharedMaterial = HoverVisuals.RibbonMaterial();
        line.positionCount = points;
        line.alignment = LineAlignment.View;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        return line;
    }

    internal bool TryDangerArea(out Vector3 center, out float radius)
    {
        center = transform.position; radius = 0f;
        if (!Telegraphing) return false;
        var definition = InfectedRules.Definition(Kind);
        switch (CurrentAttack)
        {
            case InfectedAttack.Shockwave: radius = AttackRadius; break;
            case InfectedAttack.Explode:
            case InfectedAttack.Bile: radius = definition.BlastRadius; break;
            case InfectedAttack.Ranged:
            case InfectedAttack.Spit: center = TelegraphTargetPosition; radius = definition.BlastRadius; break;
            default: return false;
        }
        return radius > 0f;
    }

    // The danger zone fills from the middle as the attack charges, whitening and pulsing faster towards
    // the hit; a slam's covers its whole reach from the start. A bolt's target gets crosshairs and a thin
    // aim line from the shooter that thickens as it's about to fire.
    private void UpdateDanger(Color accent, float progress)
    {
        if (dangerMark == null) return;
        bool visible = Telegraphing && (Kind == InfectedKind.Brute || Kind == InfectedKind.Sentinel || Kind == InfectedKind.Overloader
            || Kind == InfectedKind.Spitter || Kind == InfectedKind.Bloater || IsBoss);
        InfectedAttack attack = CurrentAttack;
        bool aiming = visible && aimLine != null && InfectedRules.IsRangedAttack(attack);
        if (aimLine != null && aimLine.enabled != aiming) aimLine.enabled = aiming;
        if (!visible)
        {
            if (dangerMark.enabled) dangerMark.enabled = false;
            return;
        }
        InfectedDefinition definition = InfectedRules.Definition(Kind);
        Vector3 center = transform.position;
        float radius = AttackRadius;
        float style = InfectedFx.Danger;
        if (InfectedRules.IsBurstAttack(attack)) radius = definition.BlastRadius;
        else if (InfectedRules.IsRangedAttack(attack))
        {
            center = TelegraphTargetPosition;
            radius = definition.BlastRadius;
            style = InfectedFx.Target;
        }
        Color hot = Color.Lerp(accent, Color.white, 0.5f * progress * progress) * (1.3f + 0.6f * progress);
        InfectedFx.Place(dangerMark, center + Vector3.up * 0.06f, radius, hot, style, progress, 0.9f, Object.Id.Raw % 7);
        if (!aiming) return;
        Vector3 muzzle = BoltMuzzle;
        aimLine.SetPosition(0, muzzle);
        aimLine.SetPosition(1, TelegraphTargetPosition + Vector3.up * 0.3f);
        aimLine.widthMultiplier = Mathf.Lerp(0.02f, IsBoss ? 0.11f : 0.07f, progress * progress);
        float flicker = 0.75f + 0.25f * Mathf.Sin(Time.time * InfectedFx.Motion * (20f + 40f * progress));
        aimLine.startColor = new Color(hot.r, hot.g, hot.b, 0.5f * flicker);
        aimLine.endColor = new Color(accent.r, accent.g, accent.b, (0.15f + 0.45f * progress) * flicker);
    }

    private Vector3 BoltMuzzle => head != null ? head.position : transform.position + Vector3.up * 1.5f;

    // Everyone, cosmetic: the attack landing, sent unreliably by the host as it resolves
    [Rpc(RpcSources.StateAuthority, RpcTargets.All, Channel = RpcChannel.Unreliable)]
    private void RPC_Strike(byte attack, Vector3 point)
    {
        Color accent = CurrentAccent;
        switch ((InfectedAttack)attack)
        {
            case InfectedAttack.Shockwave:
            {
                float radius = AttackRadius;
                InfectedFx.ShockRing(point, radius, accent, IsBoss ? 0.55f : 0.4f);
                if (IsBoss) InfectedFx.ShockRing(point, radius * 0.6f, Color.Lerp(accent, Color.white, 0.4f), 0.35f);
                KillSpark.SpawnSmall(point + Vector3.up * 0.2f, Vector3.up * 3f, accent, IsBoss ? 8 : 5);
                Player local = Player.Local;
                if (local != null)
                {
                    float distance = Vector3.Distance(local.transform.position, point);
                    float strength = Mathf.Clamp01(1f - distance / (radius * 1.6f)) * (IsBoss ? 1.6f : 1f);
                    Look view = strength > 0.1f ? local.GetComponent<Look>() : null;
                    if (view != null) view.Punch(strength);
                }
                break;
            }
            case InfectedAttack.Ranged:
            case InfectedAttack.Spit:
                InfectedFx.Bolt(BoltMuzzle, point + Vector3.up * 0.3f, InfectedRules.Definition(Kind).BlastRadius, accent, IsBoss ? 0.28f : Kind == InfectedKind.Spitter ? 0.24f : 0.16f);
                KillSpark.SpawnSmall(point + Vector3.up * 0.3f, Vector3.up * 2f, accent, 4);
                break;
            default:
                // As far as the attack really reaches (ResolveAttack)
                float reach = (InfectedAttack)attack == InfectedAttack.Lunge ? 2.7f : InfectedRules.Definition(Kind).AttackRange;
                InfectedFx.Swipe(transform.position, point - transform.position, reach, accent);
                break;
        }
    }

    // Patient Zero is drawn bigger, so its collision capsule and hitboxes grow to match (on every
    // machine, from Spawned, before any shot is checked against them)
    private void ResizeBoss()
    {
        if (controller != null)
        {
            controller.height = 2.9f;
            controller.radius = 0.75f;
            controller.center = Vector3.up * 1.45f;
        }
        if (shell != null) shell.localPosition += Vector3.up * 0.35f;
        if (head != null) head.localPosition += Vector3.up * 0.75f;
        foreach (Hitbox hitbox in GetComponentsInChildren<Hitbox>(true))
        {
            if (hitbox.Type == HitboxTypes.Sphere)
            {
                hitbox.SphereRadius *= 1.45f;
                hitbox.transform.localPosition += Vector3.up * 0.75f;
            }
            else
            {
                hitbox.BoxExtents = Vector3.Scale(hitbox.BoxExtents, new Vector3(1.9f, 1.6f, 1.8f));
                hitbox.transform.localPosition += Vector3.up * 0.35f;
            }
        }
        HitboxRoot root = GetComponent<HitboxRoot>();
        if (root != null)
        {
            root.BroadRadius = 2.4f;
            root.Offset = Vector3.up * 1.4f;
        }
    }

    // Four separate plates (shoulders, chest, back) that drop off as ArmorPlates counts down
    private void BuildBossPlates()
    {
        if (shell == null) return;
        Material material = GunParts.MaterialOf(GunDesign.Finish.Graphite);
        Vector3 body = shell.localPosition;
        Vector3[] positions =
        {
            body + new Vector3(-0.62f, 0.55f, 0f), body + new Vector3(0.62f, 0.55f, 0f),
            body + new Vector3(0f, 0.25f, 0.62f), body + new Vector3(0f, 0.25f, -0.62f),
        };
        Vector3[] sizes = { new Vector3(0.3f, 0.36f, 0.7f), new Vector3(0.3f, 0.36f, 0.7f), new Vector3(0.8f, 0.6f, 0.12f), new Vector3(0.8f, 0.6f, 0.12f) };
        for (int i = 0; i < InfectedRules.BossArmorPlates; i++)
        {
            GameObject plate = new GameObject("Boss Plate " + i, typeof(MeshFilter), typeof(MeshRenderer));
            plate.layer = gameObject.layer;
            plate.transform.SetParent(transform, false);
            plate.transform.localPosition = positions[i];
            plate.transform.localScale = sizes[i];
            plate.GetComponent<MeshFilter>().sharedMesh = GunParts.MeshOf(GunDesign.Shape.Box);
            MeshRenderer renderer = plate.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            bossPlates.Add(renderer);
        }
    }

    // Plates break off with sparks; with none left the core glows and everyone is told to aim for it
    private void UpdateBossPlates()
    {
        int plates = ArmorPlates;
        if (plates == shownPlates) return;
        bool first = shownPlates < 0;
        for (int i = 0; i < bossPlates.Count; i++)
        {
            bool show = i < plates;
            if (bossPlates[i].enabled == show) continue;
            bossPlates[i].enabled = show;
            if (!show && !first) KillSpark.Spawn(bossPlates[i].transform.position, Vector3.up * 3f, CurrentAccent);
        }
        if (!first && plates < shownPlates)
        {
            FeedbackUI.AddKillFeedNote(plates > 0 ? $"{BossDisplayName} ARMOR BROKEN  ·  {plates} LEFT" : $"{BossDisplayName} CORE EXPOSED  ·  CAPSHOTS DEAL EXTRA");
        }
        shownPlates = plates;
        if (corruptionLights != null && plates == 0)
        {
            Color core = Color.Lerp(CurrentAccent, Color.white, 0.4f);
            corruptionBlock.SetColor(EmissionColorId, core * 6f);
            corruptionLights.SetPropertyBlock(corruptionBlock);
            if (headCorruptionLights != null) headCorruptionLights.SetPropertyBlock(corruptionBlock);
        }
    }

    // A Corruptor's (or the Hive Mind's) field rim on the floor; a sigil under whoever it shields, with a
    // tether back to it; a sigil in an elite's colour (a Volatile's spans its burst); and, while a Latcher
    // clings on, a pulsing pin under its victim so the squad can spot who needs it knocked off
    private void UpdatePowers()
    {
        bool corruptor = Kind == InfectedKind.Corruptor || IsBoss && Variant == BossVariant.HiveMind;
        if (corruptor)
        {
            if (fieldRing == null)
            {
                fieldRing = NewRibbon("Corruptor Field", FieldSegments);
                fieldRing.useWorldSpace = false;
                fieldRing.loop = true;
                fieldRing.alignment = LineAlignment.TransformZ;
                fieldRing.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                fieldRing.widthMultiplier = 0.09f;
                float radius = InfectedRules.Definition(InfectedKind.Corruptor).BlastRadius;
                for (int i = 0; i < FieldSegments; i++)
                {
                    float angle = i * Mathf.PI * 2f / FieldSegments;
                    fieldRing.SetPosition(i, new Vector3(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius, -0.08f));
                }
            }
            Color green = AccentColor(InfectedKind.Corruptor);
            float pulse = 0.3f + 0.12f * Mathf.Sin(Time.time * 3f * InfectedFx.Motion);
            fieldRing.startColor = fieldRing.endColor = new Color(green.r, green.g, green.b, pulse);
        }

        Color color = default;
        Vector3 center = transform.position;
        float size = 0f, alpha = 0.85f;
        if (Latched)
        {
            Player victim = Player.FindPlayer(LatchedTo);
            if (victim != null)
            {
                center = victim.transform.position;
                color = AccentColor(InfectedKind.Latcher) * 1.8f;
                size = 1.3f;
                alpha = 0.7f + 0.3f * Mathf.Sin(Time.time * 10f * InfectedFx.Motion);
            }
        }
        else if (Kind == InfectedKind.Bloater)
        {
            // Its bile's reach, always shown: pop it from outside
            color = AccentColor(InfectedKind.Bloater) * 1.4f;
            size = InfectedRules.Definition(InfectedKind.Bloater).BlastRadius;
            alpha = 0.3f + 0.15f * Mathf.Sin(Time.time * 4f * InfectedFx.Motion);
        }
        else if (Shielded)
        {
            color = AccentColor(InfectedKind.Corruptor) * 1.6f;
            size = IsBoss ? 2f : 1.05f;
        }
        else if (Elite != EliteAffix.None)
        {
            color = EliteColor(Elite) * 1.5f;
            size = Elite == EliteAffix.Volatile ? InfectedRules.VolatileRadius : 1.1f;
            if (Elite == EliteAffix.Volatile) alpha = 0.45f + 0.2f * Mathf.Sin(Time.time * 6f * InfectedFx.Motion);
        }
        if (size > 0f && powerMark == null) powerMark = InfectedFx.CreateMarking(transform, "Infected Power");
        if (powerMark != null)
        {
            if (size > 0f) InfectedFx.Place(powerMark, center + Vector3.up * 0.05f, size, color, InfectedFx.Sigil, 0f, alpha, Object.Id.Raw % 5);
            else if (powerMark.enabled) powerMark.enabled = false;
        }

        InfectedDrone source = Shielded && !QuestBoss ? NearestCorruptor() : null;
        DrawTether(ref tether, source != null, source != null ? source.transform.position + Vector3.up * 1.3f : Vector3.zero,
            transform.position + Vector3.up * 1.1f, AccentColor(InfectedKind.Corruptor), 0.05f);
    }

    private InfectedDrone NearestCorruptor()
    {
        InfectedDrone best = null;
        float bestDistance = float.MaxValue;
        foreach (InfectedDrone other in All)
        {
            if (other == null || other == this || other.IsDead || (other.Kind != InfectedKind.Corruptor && other.Variant != BossVariant.HiveMind)) continue;
            float distance = (other.transform.position - transform.position).sqrMagnitude;
            if (distance < bestDistance) { bestDistance = distance; best = other; }
        }
        return best;
    }

    // A flickering line between two points (made on first use, hidden when not shown)
    private void DrawTether(ref LineRenderer line, bool show, Vector3 from, Vector3 to, Color color, float width)
    {
        if (!show)
        {
            if (line != null && line.enabled) line.enabled = false;
            return;
        }
        if (line == null)
        {
            line = NewRibbon("Infected Tether", 2);
            line.useWorldSpace = true;
        }
        if (!line.enabled) line.enabled = true;
        line.SetPosition(0, from);
        line.SetPosition(1, to);
        float flicker = 0.6f + 0.4f * Mathf.PerlinNoise(Time.time * 9f * InfectedFx.Motion, Object.Id.Raw * 0.37f);
        line.widthMultiplier = width * (0.7f + 0.6f * flicker);
        line.startColor = new Color(color.r, color.g, color.b, 0.7f * flicker);
        line.endColor = new Color(color.r, color.g, color.b, 0.25f * flicker);
    }

    public bool TakeDamage(int damage, PlayerRef attacker, string weaponName, bool headshot,
        Vector3 bulletDirection = default, Vector3 hitOffset = default, Vector3? damageSource = null)
    {
        if (!HasStateAuthority || !Runner.IsForward || IsDead || damage <= 0) return false;
        Manager match = Manager.Instance;
        if (match == null || !match.CoopCombatActive || match.CoopMigrationPaused) return false;
        // The Latcher's victim can't shoot it off their own back: only shoving it LatchShakes times does
        if (Latched && attacker == LatchedTo && weaponName != Manager.PlatingWeaponName)
        {
            if (weaponName == Manager.ShoveWeaponName && ++latchShakes >= InfectedRules.LatchShakes)
            {
                Player victim = Player.FindPlayer(LatchedTo);
                Detach(victim != null ? -victim.transform.forward * 6f + Vector3.up * 2f : Vector3.up * 2f);
            }
            return false;
        }
        damage = match.CoopOutgoingDamage(attacker, weaponName, damage, headshot, this);
        bool snatched = weaponName == Manager.SnatchWeaponName;
        if (Shielded && !IsBoss) damage = InfectedRules.ShieldedDamage(damage);
        if (IsBoss)
        {
            // The quest boss sheds its plates for good after Armored, and nothing gets through while it's overloaded
            int plates = QuestBoss && BossPhase > 1 ? 0 : ArmorPlates;
            if (QuestBoss && BossPhase == 2) return false;
            // Plates soak the hit at full strength while the hull takes half; a snatch skips them
            if (plates > 0 && !snatched)
            {
                PlateHealth -= damage;
                if (PlateHealth <= 0)
                {
                    ArmorPlates = (byte)(plates - 1);
                    PlateHealth = ArmorPlates > 0 ? Mathf.Max(1, Mathf.RoundToInt(InfectedRules.BossPlateHealth(CombatMaxHealth) * InfectedRules.BossVariantPlateScale(Variant))) : 0;
                }
            }
            damage = QuestBoss
                ? InfectedRules.QuestBossDamage(damage, BossPhase, plates, headshot)
                : InfectedRules.BossHullDamage(damage, plates, headshot);
            // The boss loses a share of its health to a snatch instead of dying outright, then shrugs
            // snatches off for a while (the one that finishes the quest boss's final breach always lands)
            if (snatched)
            {
                damage = InfectedRules.BossSnatchDamage(damage, Health, CombatMaxHealth, !snatchLockout.ExpiredOrNotRunning(Runner), QuestBoss && BossPhase == 4);
                if (damage <= 0) return false;
                snatchLockout = TickTimer.CreateFromSeconds(Runner, InfectedRules.BossSnatchLockoutSeconds);
            }
        }
        int before = Health;
        Health = QuestBoss
            ? InfectedRules.QuestBossHealthAfter(Health, damage, CombatMaxHealth, BossPhase, headshot || snatched)
            : Mathf.Max(0, Health - damage);
        // Damage Scrap only for health it hasn't lost before, and none from an infected that pays no Scrap
        match.InfectedDamaged(attacker, before, Health, NoScrap ? Health : Mathf.Min(before, lowestHealth));
        lowestHealth = Mathf.Min(lowestHealth, Health);
        if (Elite == EliteAffix.Regenerating) regenerateHold = TickTimer.CreateFromSeconds(Runner, InfectedRules.RegenerateDelay);
        // The attacker's Weapon Overcharger arcs, pierces or bursts on from this hit (Manager.CoopStations.cs)
        match.Overcharge(attacker, weaponName, headshot, this, bulletDirection, damage);
        if (Health > 0)
        {
            // Anyone else's hit knocks a Latcher off its victim
            if (Latched) Detach(Vector3.ProjectOnPlane(bulletDirection, Vector3.up).normalized * 6f + Vector3.up * 2f);
            else if (Elite == EliteAffix.Phasing && !snatched) Phase(bulletDirection);
            return false;
        }
        match.InfectedDeath(this, bulletDirection, hitOffset, headshot, snatched);
        if (!IsBoss) match.Overkill(attacker, weaponName, damage - before, transform.position);
        match.InfectedKilled(attacker, weaponName, headshot, Kind, transform.position, QuestBoss, Elite != EliteAffix.None, NoScrap);
        if (Kind == InfectedKind.Overloader) Detonate(attacker, false);
        else if (Kind == InfectedKind.Bloater) BileBurst();
        else if (Kind == InfectedKind.Spitter)
            match.SpawnAcid(transform.position, InfectedRules.AcidDeathRadius, InfectedRules.AcidDeathSeconds,
                InfectedRules.Damage(Kind, CurrentWave, CurrentDifficulty, CurrentFinalWave));
        if (Elite == EliteAffix.Volatile) VolatileBurst(attacker);
        else if (Elite == EliteAffix.Splitter) match.SplitInfected(transform.position);
        Runner.Despawn(Object);
        return true;
    }

    // Host: a Regenerating elite left alone heals RegeneratePerSecond of its health a second
    private void Regenerate()
    {
        if (Health >= SpawnHealth || !regenerateHold.ExpiredOrNotRunning(Runner)) { regenerated = 0f; return; }
        regenerated += SpawnHealth * InfectedRules.RegeneratePerSecond * Runner.DeltaTime;
        int whole = (int)regenerated;
        if (whole <= 0) return;
        regenerated -= whole;
        Health = Mathf.Min(SpawnHealth, Health + whole);
    }

    // Host: a Phasing elite blinks aside from a hit, along walkable ground (either side), then cools down
    private void Phase(Vector3 shot)
    {
        if (!phaseCooldown.ExpiredOrNotRunning(Runner) || Telegraphing || Move != InfectedMove.None || controller == null) return;
        Vector3 flat = Vector3.ProjectOnPlane(shot, Vector3.up);
        if (flat.sqrMagnitude < 0.01f) flat = transform.forward;
        Vector3 side = Vector3.Cross(Vector3.up, flat.normalized) * (((Runner.Tick.Raw + (int)Object.Id.Raw) & 1) == 0 ? 1f : -1f);
        Vector3 from = transform.position;
        for (int attempt = 0; attempt < 2; attempt++, side = -side)
        {
            Vector3 to = from + side * InfectedRules.PhaseDistance;
            if (!BotNavigation.CanWalkStraight(from, to) || !BotNavigation.Snap(to, 2f, out Vector3 ground)) continue;
            phaseCooldown = TickTimer.CreateFromSeconds(Runner, InfectedRules.PhaseCooldown);
            controller.enabled = false;
            transform.position = ground + Vector3.up * 0.1f;
            controller.enabled = true;
            PushVelocity = Vector3.zero;
            cornerCount = 0;
            decisionTimer = TickTimer.None;
            RPC_Phased(from, transform.position);
            return;
        }
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_Phased(Vector3 from, Vector3 to)
    {
        Color color = CurrentAccent;
        WarpFlash.Spawn(from, color, false);
        WarpFlash.Spawn(to, color, true);
        InfectedFx.Streak(from, to, EliteColor(EliteAffix.Phasing));
        GameSfx.PlayAt(GameSfx.InfectedBlink, to + Vector3.up, 0.133f, 35f, 1.15f);
    }

    // Host: a Volatile elite bursts as it's destroyed, hurting survivors close by (in sight) and other
    // infected, which are credited to whoever destroyed it
    private void VolatileBurst(PlayerRef credit)
    {
        Vector3 center = transform.position + Vector3.up;
        float radius = InfectedRules.VolatileRadius;
        Manager.Instance?.InfectedBurst(center, Kind, EliteAffix.Volatile);
        int damage = Mathf.RoundToInt(InfectedRules.Damage(Kind, CurrentWave, CurrentDifficulty, CurrentFinalWave) * InfectedRules.VolatileSurvivorDamage);
        foreach (Player survivor in Player.All.ToArray())
        {
            if (!IsLivingSurvivor(survivor)) continue;
            Vector3 offset = survivor.transform.position - transform.position;
            if (offset.sqrMagnitude > radius * radius || !HasLineOfSight(survivor)) continue;
            DamageSurvivor(survivor, damage, "VOLATILE BURST", offset);
        }
        foreach (InfectedDrone enemy in All.ToArray())
        {
            if (enemy == null || enemy == this || enemy.IsDead) continue;
            Vector3 offset = enemy.transform.position - transform.position;
            if (offset.sqrMagnitude > radius * radius) continue;
            enemy.TakeDamage(InfectedRules.VolatileInfectedDamage, credit, Manager.OverloaderWeaponName, false, offset.normalized);
        }
    }

    internal static Color EliteColor(EliteAffix affix)
    {
        switch (affix)
        {
            case EliteAffix.Volatile: return new Color(1f, 0.5f, 0.1f);
            case EliteAffix.Splitter: return new Color(0.75f, 0.35f, 1f);
            case EliteAffix.Regenerating: return new Color(1f, 0.85f, 0.25f);
            case EliteAffix.Phasing: return new Color(0.7f, 0.85f, 1f);
            default: return Color.white;
        }
    }

    public void Push(Vector3 velocity)
    {
        // Patient Zero and energy nodes can't be shoved, nor a Latcher that's still clinging on
        if (!HasStateAuthority || !Runner.IsForward || IsDead || IsBoss || IsNode || Latched) return;
        PushVelocity = velocity;
        Telegraphing = false;
        Move = InfectedMove.None;
        AttackTimer = TickTimer.CreateFromSeconds(Runner, 0.9f);
    }

    // Its visuals besides the drone's own shell and head, for its dead body: the armour, boss plates still
    // on, and InfectedLook's wounds, scrap and cables (all on InfectedLook's frame once that is built)
    private IEnumerable<Transform> DeadBodyParts()
    {
        Transform frame = shell != null ? shell.parent : null;
        if (frame != null && frame != transform)
        {
            foreach (Transform part in frame)
                if (part != shell) yield return part;
            yield break;
        }
        foreach (Transform part in bodyArmor)
            if (part != null) yield return part;
    }

    // Everyone, cosmetic (Manager.RPC_InfectedDeath, while this machine still has the enemy): its dead body
    internal void ShowDeath(Vector3 direction, Vector3 offset, bool capshot, bool snatched)
    {
        if (IsNode)
        {
            PlasmaBlast.Spawn(transform.position + Vector3.up * 1.1f, CurrentAccent);
            return;
        }
        GameObject prefab = Resources.Load<GameObject>("Dead Player");
        if (prefab == null)
        {
            Debug.LogError("Outbreak: Dead Player ragdoll resource is missing.");
            return;
        }
        DeadPlayer dead = Instantiate(prefab, transform.position + Vector3.up, transform.rotation).GetComponent<DeadPlayer>();
        if (dead == null)
        {
            Debug.LogError("Outbreak: Dead Player resource has no DeadPlayer component.");
            return;
        }
        // The body keeps its kind's shape, armour and wounds, and (with its cap and sparks) its colour
        Color accent = CurrentAccent;
        dead.DressAsInfected(shell, head, DeadBodyParts(),
            new[] { head != null ? head.Find("Head Armor") : null, head != null ? head.Find("Infected Face") : null }, accent);
        bool finale = QuestBoss && capshot;
        dead.Launch(Vector3.zero, direction, offset, finale ? 9f : 4f, capshot, accent,
            snatched ? DeadPlayer.NoHat : Hats.Cap, unchecked((int)Object.Id.Raw * 397 ^ Runner.Tick.Raw));
        if (!capshot) KillSpark.SpawnDestruction(transform.position + Vector3.up, direction, accent);
        // A Splitter tears apart into its smaller infected
        if (Elite == EliteAffix.Splitter)
        {
            GameSfx.PlayAt(GameSfx.InfectedChatter, transform.position + Vector3.up, 0.079f, 35f, 0.75f);
            InfectedFx.ShockRing(transform.position, 2.4f, EliteColor(EliteAffix.Splitter), 0.4f);
            KillSpark.SpawnSmall(transform.position + Vector3.up, Vector3.left * 3f + Vector3.up, EliteColor(EliteAffix.Splitter), 6);
            KillSpark.SpawnSmall(transform.position + Vector3.up, Vector3.right * 3f + Vector3.up, EliteColor(EliteAffix.Splitter), 6);
        }
        if (!finale) return;
        // The finishing capshot: the body and cap tumble in slow motion
        dead.PlaySlowMotion(2.5f, 0.2f);
        ShowFinale(transform.position, CurrentAccent);
    }

    // Everyone, cosmetic (Manager.RPC_InfectedDeath): this machine's copy was despawned before its death
    // arrived, so there is no body to dress; only the burst where it was
    internal static void ShowDeathAt(Vector3 position, Vector3 direction, InfectedKind kind, bool finale)
    {
        Color accent = AccentColor(kind);
        if (kind == InfectedKind.EnergyNode)
        {
            PlasmaBlast.Spawn(position + Vector3.up * 1.1f, accent);
            return;
        }
        KillSpark.SpawnDestruction(position + Vector3.up, direction, accent);
        if (finale) ShowFinale(position, accent);
    }

    private static void ShowFinale(Vector3 position, Color accent)
    {
        PlasmaBlast.Spawn(position + Vector3.up * 1.8f, accent);
        GameSfx.PlayAt(GameSfx.PowerRestored, position, 0.215f, 80f, 0.55f);
        FeedbackUI.Callout("PATIENT ZERO DESTROYED", "CAPSHOT FINISH", 3, priority: HudAttention.Priority.High);
    }
}

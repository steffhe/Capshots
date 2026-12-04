// Dedicated Outbreak enemy: the host simulates distinct infected attacks in network ticks, including
// Patient Zero's two-phase boss attacks and breakable armour, Overloader blasts (chain reactions
// included), Corruptor shields and the attackers' upgrades. Clients interpolate its
// NetworkTransform and build the familiar drone and cap locally, made broken and twitching by
// InfectedLook (cosmetic, per peer).
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.AI;

public class InfectedDrone : NetworkBehaviour, IDamageTarget
{
    private const int AttackWarningSegments = 32;
    public const string ResourceName = "Infected Drone";
    public static readonly Color CorruptionColor = new Color(0.95f, 0.22f, 0.35f);
    public static readonly List<InfectedDrone> All = new List<InfectedDrone>();
    private static Material attackWarningMaterial;
    // Per kind: body plates, body cracks, head plates, head cracks (null when a kind has none)
    private static readonly Dictionary<InfectedKind, Mesh[]> armorMeshes = new Dictionary<InfectedKind, Mesh[]>();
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

    public bool IsDead => Object == null || !Object.IsValid || Health <= 0;
    public bool IsProtected => false;
    public int CombatMaxHealth => SpawnHealth > 0 ? SpawnHealth : InfectedRules.Health(Kind, CurrentWave, CurrentDifficulty);
    private bool IsBoss => Kind == InfectedKind.PatientZero;
    private readonly List<Renderer> bossPlates = new List<Renderer>();
    private int shownPlates = -1;
    private LineRenderer shieldRing;
    private InfectedAttack CurrentAttack => IsBoss ? BossAttack : InfectedRules.Definition(Kind).Attack;
    public Transform CombatTransform => transform;

    private CharacterController controller;
    private DroneBody drone;
    private Transform shell;
    private Transform head;
    private LineRenderer attackWarning;
    private Renderer corruptionLights, headCorruptionLights;
    private readonly List<Transform> bodyArmor = new List<Transform>();
    private InfectedLook look;
    private MaterialPropertyBlock corruptionBlock;
    private bool shownTelegraph;
    private Player target;
    private readonly NavMeshPath path = new NavMeshPath();
    private Vector3[] corners;
    private int corner;
    private TickTimer decisionTimer;
    private TickTimer strandedTimer;
    private Vector3 lastPosition;
    private float verticalSpeed;
    private int CurrentWave => Manager.Instance != null ? Mathf.Max(1, Manager.Instance.OutbreakWave) : 1;
    private CoopDifficulty CurrentDifficulty => Manager.Instance != null ? Manager.Instance.OutbreakDifficulty : CoopDifficulty.Normal;

    public override void Spawned()
    {
        All.Add(this);
        controller = GetComponent<CharacterController>();
        if (HasStateAuthority)
        {
            // Spawn callbacks can restore health before Spawned during migration.
            if (Health == 0) Health = CombatMaxHealth;
            if (SpawnHealth == 0) SpawnHealth = Mathf.Max(Health, CombatMaxHealth);
            decisionTimer = TickTimer.CreateFromSeconds(Runner, (Object.Id.Raw % 10) * Runner.DeltaTime);
            strandedTimer = TickTimer.CreateFromSeconds(Runner, 12f);
            lastPosition = transform.position;
        }
        shell = transform.Find("Body");
        head = transform.Find("Head");
        if (IsBoss) ResizeBoss();
        ApplyVisualShape();
        Color accent = AccentColor(Kind);
        drone = DroneBody.Dress(shell, head, accent, true, false, Faces.Glitch);
        PlayerCap.Attach(head, accent);
        BuildCorruptedArmor(accent);
        if (IsBoss) BuildBossPlates();
        foreach (Renderer plate in bossPlates) bodyArmor.Add(plate.transform);
        look = InfectedLook.Build(transform, shell, head, Kind, bodyArmor);
        BuildAttackWarning();
        WarpFlash.Spawn(transform.position, accent, true);
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        All.Remove(this);
    }

    public override void Render()
    {
        if (drone == null) return;
        Color accent = AccentColor(Kind);
        // Shielded by a Corruptor: tinted towards its green
        if (Shielded) accent = Color.Lerp(accent, AccentColor(InfectedKind.Corruptor), 0.45f);
        drone.SetHealth((float)Health / Mathf.Max(1, CombatMaxHealth));
        drone.SetColor(Telegraphing ? Color.Lerp(accent, Color.white, 0.65f) : accent, true, true);
        drone.ShowEnemyRim(true);
        if (corruptionLights != null && shownTelegraph != (bool)Telegraphing)
            PaintCorruptionLights(accent, Telegraphing);
        UpdateAttackWarning(accent);
        UpdateShieldRing();
        if (IsBoss) UpdateBossPlates();
        if (look != null) look.SetState(accent, Telegraphing, (float)Health / Mathf.Max(1, CombatMaxHealth));
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority || !Runner.IsForward || IsDead) return;
        Manager match = Manager.Instance;
        if (match == null || !match.CoopCombatActive || match.CoopMigrationPaused) return;
        if (transform.position.y < match.killHeight)
        {
            match.ReplaceStrandedInfected();
            Runner.Despawn(Object);
            return;
        }

        InfectedDefinition definition = InfectedRules.Definition(Kind);
        int wave = CurrentWave;
        CoopDifficulty difficulty = CurrentDifficulty;
        if (decisionTimer.ExpiredOrNotRunning(Runner))
        {
            decisionTimer = TickTimer.CreateFromSeconds(Runner, 0.3f);
            Shielded = Kind != InfectedKind.Corruptor && InCorruptorField();
            target = NearestSurvivor();
            corners = null;
            if (target != null && BotNavigation.FindPath(transform.position, PursuitPoint(target, definition), path, out _))
            {
                corners = path.corners;
                corner = corners.Length > 1 ? 1 : 0;
            }
        }
        if (target == null || target.IsDead || target.IsDowned) return;

        Vector3 delta = target.transform.position - transform.position;
        Vector3 flat = Vector3.ProjectOnPlane(delta, Vector3.up);
        float distance = flat.magnitude;
        if (flat.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(flat);
        InfectedAttack bossChoice = InfectedAttack.Shockwave;
        bool inRange = IsBoss
            ? InfectedRules.BossAttack((float)Health / Mathf.Max(1, CombatMaxHealth), distance, out bossChoice)
            : distance <= definition.AttackRange && distance >= definition.MinimumRange;
        bool visible = inRange && HasLineOfSight(target);
        bool canAttack = inRange && visible;
        bool support = definition.Attack == InfectedAttack.Support;
        bool isRanged = !IsBoss && (definition.Attack == InfectedAttack.Ranged || support);
        float speed = InfectedRules.Speed(Kind, wave, difficulty);
        if (IsBoss && Health <= CombatMaxHealth * InfectedRules.BossPhaseTwo) speed *= 1.3f;
        if (Shielded) speed *= InfectedRules.ShieldedSpeedScale;

        if (Telegraphing)
        {
            if (AttackTimer.Expired(Runner) && definition.Attack == InfectedAttack.Explode)
            {
                SelfDestruct();
                return;
            }
            if (AttackTimer.Expired(Runner))
            {
                Telegraphing = false;
                AttackTimer = TickTimer.CreateFromSeconds(Runner, InfectedRules.RecoverySeconds(Kind, wave, difficulty));
                ResolveAttack(definition, wave, difficulty);
            }
        }
        else if (canAttack && AttackTimer.ExpiredOrNotRunning(Runner))
        {
            Telegraphing = true;
            if (IsBoss) BossAttack = bossChoice;
            TelegraphTargetPosition = target.transform.position;
            AttackTimer = TickTimer.CreateFromSeconds(Runner, InfectedRules.TelegraphSeconds(Kind, wave, difficulty));
        }

        Vector3 movement = Vector3.zero;
        if (Telegraphing && definition.Attack == InfectedAttack.Lunge)
        {
            movement = flat.normalized * InfectedRules.LungeSpeed(Kind, wave, difficulty);
        }
        else if (!Telegraphing && !canAttack)
        {
            Vector3 goal = PursuitPoint(target, definition);
            if (isRanged && distance < definition.MinimumRange)
            {
                movement = -flat.normalized * speed;
            }
            else if (isRanged && distance <= definition.AttackRange && visible)
            {
                movement = Vector3.zero;
            }
            // The Corruptor holds just outside the fight
            else if (support && distance <= definition.MinimumRange + 5f)
            {
                movement = Vector3.zero;
            }
            if (corners != null && corners.Length > 0)
            {
                while (corner < corners.Length - 1 && Vector3.ProjectOnPlane(corners[corner] - transform.position, Vector3.up).sqrMagnitude < 0.5f)
                    corner++;
                goal = corners[corner];
            }
            if (movement == Vector3.zero && !(isRanged && distance <= definition.AttackRange && visible)
                && !(support && distance >= definition.MinimumRange && distance <= definition.MinimumRange + 5f))
                movement = Vector3.ProjectOnPlane(goal - transform.position, Vector3.up).normalized * speed;
        }
        verticalSpeed = controller.isGrounded ? -2f : Mathf.Max(-30f, verticalSpeed - 22f * Runner.DeltaTime);
        controller.Move((movement + PushVelocity + Vector3.up * verticalSpeed) * Runner.DeltaTime);
        PushVelocity = Vector3.MoveTowards(PushVelocity, Vector3.zero, 25f * Runner.DeltaTime);

        // Recycle unreachable enemies without paying a kill, so a trapped spawn cannot stall a wave.
        if (strandedTimer.Expired(Runner))
        {
            if (!canAttack && (transform.position - lastPosition).sqrMagnitude < 1f)
            {
                match.ReplaceStrandedInfected();
                Runner.Despawn(Object);
                return;
            }
            lastPosition = transform.position;
            strandedTimer = TickTimer.CreateFromSeconds(Runner, 12f);
        }
    }

    private Player NearestSurvivor()
    {
        Player nearest = null;
        float distance = float.MaxValue;
        foreach (Player player in Player.All)
        {
            if (player == null || player.Object == null || !player.Object.IsValid || player.IsDead || player.IsDowned || player.IsBot) continue;
            float next = (player.transform.position - transform.position).sqrMagnitude;
            if (next >= distance) continue;
            distance = next;
            nearest = player;
        }
        return nearest;
    }

    private bool InCorruptorField()
    {
        float radius = InfectedRules.Definition(InfectedKind.Corruptor).BlastRadius;
        foreach (InfectedDrone other in All)
        {
            if (other == null || other == this || other.IsDead || other.Kind != InfectedKind.Corruptor) continue;
            if ((other.transform.position - transform.position).sqrMagnitude <= radius * radius) return true;
        }
        return false;
    }

    private Vector3 PursuitPoint(Player survivor, InfectedDefinition definition)
    {
        if (definition.Attack != InfectedAttack.Ranged && definition.Attack != InfectedAttack.Support) return survivor.transform.position;
        Vector3 awayFromSurvivor = Vector3.ProjectOnPlane(transform.position - survivor.transform.position, Vector3.up).normalized;
        return survivor.transform.position + awayFromSurvivor * (definition.MinimumRange + 3f);
    }

    private bool HasLineOfSight(Player survivor)
    {
        return !Physics.Linecast(transform.position + Vector3.up * 1.3f, survivor.EyePosition,
            Player.WorldMask, QueryTriggerInteraction.Ignore);
    }

    private void ResolveAttack(InfectedDefinition definition, int wave, CoopDifficulty difficulty)
    {
        int damage = InfectedRules.Damage(Kind, wave, difficulty);
        InfectedAttack attack = CurrentAttack;
        if (attack == InfectedAttack.Shockwave)
        {
            foreach (Player survivor in Player.All)
            {
                if (!IsLivingSurvivor(survivor)) continue;
                Vector3 toSurvivor = survivor.transform.position - transform.position;
                float distance = Vector3.ProjectOnPlane(toSurvivor, Vector3.up).magnitude;
                if (distance > definition.AttackRange || !HasLineOfSight(survivor)) continue;
                bool protectedSurvivor = survivor.IsProtected;
                DamageSurvivor(survivor, damage, IsBoss ? "PATIENT ZERO" : "BRUTE SHOCKWAVE", toSurvivor);
                if (!protectedSurvivor) survivor.Push(toSurvivor.normalized * 4f + Vector3.up * 2f);
            }
            return;
        }

        if (attack == InfectedAttack.Ranged)
        {
            foreach (Player survivor in Player.All)
            {
                if (!IsLivingSurvivor(survivor) ||
                    Vector3.ProjectOnPlane(survivor.transform.position - TelegraphTargetPosition, Vector3.up).sqrMagnitude > definition.BlastRadius * definition.BlastRadius ||
                    !HasLineOfSight(survivor)) continue;
                DamageSurvivor(survivor, damage, IsBoss ? "PATIENT ZERO BOLT" : "SENTINEL BOLT", survivor.transform.position - transform.position);
            }
            return;
        }

        if (!IsLivingSurvivor(target) || !HasLineOfSight(target)) return;
        Vector3 flat = Vector3.ProjectOnPlane(target.transform.position - transform.position, Vector3.up);
        float range = definition.Attack == InfectedAttack.Lunge ? 2.7f : definition.AttackRange;
        if (flat.sqrMagnitude > range * range) return;
        string attackName = definition.Attack == InfectedAttack.Lunge ? "RUSHER LUNGE" : "CORRUPTED DRONE";
        DamageSurvivor(target, damage, attackName, flat);
    }

    // An Overloader that reaches its target goes off: no scrap for anyone
    private void SelfDestruct()
    {
        Health = 0;
        Telegraphing = false;
        RPC_Death(Vector3.up, Vector3.zero, false, false);
        Detonate(PlayerRef.None, true);
        Runner.Despawn(Object);
    }

    // The Overloader's blast: survivors (when it went off by itself) and every other infected nearby,
    // credited to whoever killed it, so one shot can set off a chain of them
    private void Detonate(PlayerRef credit, bool hurtSurvivors)
    {
        InfectedDefinition definition = InfectedRules.Definition(Kind);
        Vector3 center = transform.position + Vector3.up;
        float radius = definition.BlastRadius;
        RPC_Blast(center);
        if (hurtSurvivors)
        {
            int damage = InfectedRules.Damage(Kind, CurrentWave, CurrentDifficulty);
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

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_Blast(Vector3 center)
    {
        PlasmaBlast.Spawn(center, AccentColor(InfectedKind.Overloader));
    }

    private static bool IsLivingSurvivor(Player survivor) =>
        survivor != null && survivor.Object != null && survivor.Object.IsValid && !survivor.IsDead && !survivor.IsDowned && !survivor.IsBot;

    private void DamageSurvivor(Player survivor, int damage, string attackName, Vector3 direction)
    {
        survivor.TakeDamage(damage, PlayerRef.None, attackName, false, direction.normalized, Vector3.up * 0.3f, transform.position);
    }

    private void ApplyVisualShape()
    {
        if (shell == null || head == null) return;
        switch (Kind)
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
        }
    }

    private static Color AccentColor(InfectedKind kind)
    {
        switch (kind)
        {
            case InfectedKind.Rusher: return new Color(1f, 0.42f, 0.12f);
            case InfectedKind.Brute: return new Color(0.72f, 0.12f, 0.24f);
            case InfectedKind.Sentinel: return new Color(0.2f, 0.78f, 1f);
            case InfectedKind.PatientZero: return new Color(0.68f, 0.24f, 1f);
            case InfectedKind.Overloader: return new Color(1f, 0.86f, 0.12f);
            case InfectedKind.Corruptor: return new Color(0.3f, 1f, 0.5f);
            default: return CorruptionColor;
        }
    }

    private void BuildCorruptedArmor(Color accent)
    {
        if (shell == null || head == null) return;
        if (!armorMeshes.TryGetValue(Kind, out Mesh[] meshes) || meshes[0] == null)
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
                    AddArmorPart(headPlates, face + new Vector3(side * 0.14f, 0.30f, 0f),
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
            armorMeshes[Kind] = meshes;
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

    private void BuildAttackWarning()
    {
        if (Kind != InfectedKind.Brute && Kind != InfectedKind.Sentinel && Kind != InfectedKind.Overloader && !IsBoss) return;
        if (attackWarningMaterial == null)
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null)
            {
                Debug.LogError("Outbreak: Built-in sprite shader is missing; enemy attack warnings cannot render.");
                return;
            }
            attackWarningMaterial = new Material(shader) { name = "Outbreak Attack Warning" };
        }

        GameObject marker = new GameObject("Infected Attack Warning", typeof(LineRenderer));
        marker.layer = Layers.RemotePlayer;
        marker.transform.SetParent(transform, false);
        attackWarning = marker.GetComponent<LineRenderer>();
        attackWarning.useWorldSpace = true;
        attackWarning.loop = true;
        attackWarning.positionCount = AttackWarningSegments;
        attackWarning.startWidth = 0.07f;
        attackWarning.endWidth = 0.07f;
        attackWarning.sharedMaterial = attackWarningMaterial;
        attackWarning.enabled = false;
    }

    private void UpdateAttackWarning(Color accent)
    {
        if (attackWarning == null) return;
        bool visible = Telegraphing && (Kind == InfectedKind.Brute || Kind == InfectedKind.Sentinel || Kind == InfectedKind.Overloader || IsBoss);
        attackWarning.enabled = visible;
        if (!visible) return;

        InfectedDefinition definition = InfectedRules.Definition(Kind);
        Vector3 center;
        float radius;
        if (CurrentAttack == InfectedAttack.Explode)
        {
            center = transform.position + Vector3.up * 0.08f;
            radius = definition.BlastRadius;
        }
        else if (CurrentAttack == InfectedAttack.Shockwave)
        {
            float duration = InfectedRules.TelegraphSeconds(Kind, CurrentWave, CurrentDifficulty);
            float remaining = AttackTimer.RemainingTime(Runner) ?? 0f;
            float progress = 1f - Mathf.Clamp01(remaining / Mathf.Max(0.01f, duration));
            center = transform.position + Vector3.up * 0.08f;
            radius = Mathf.Max(0.35f, definition.AttackRange * progress);
        }
        else
        {
            center = TelegraphTargetPosition + Vector3.up * 0.06f;
            radius = definition.BlastRadius;
        }

        Color warning = new Color(accent.r, accent.g, accent.b, 0.9f);
        attackWarning.startColor = warning;
        attackWarning.endColor = warning;
        for (int i = 0; i < AttackWarningSegments; i++)
        {
            float angle = i * Mathf.PI * 2f / AttackWarningSegments;
            attackWarning.SetPosition(i, center + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius));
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
            if (!show && !first) KillSpark.Spawn(bossPlates[i].transform.position, Vector3.up * 3f, AccentColor(Kind));
        }
        if (!first && plates < shownPlates)
        {
            FeedbackUI.AddKillFeedNote(plates > 0 ? $"PATIENT ZERO ARMOR BROKEN  ·  {plates} LEFT" : "PATIENT ZERO CORE EXPOSED  ·  CAPSHOTS DEAL EXTRA");
        }
        shownPlates = plates;
        if (corruptionLights != null && plates == 0)
        {
            Color core = Color.Lerp(AccentColor(Kind), Color.white, 0.4f);
            corruptionBlock.SetColor(EmissionColorId, core * 6f);
            corruptionLights.SetPropertyBlock(corruptionBlock);
            if (headCorruptionLights != null) headCorruptionLights.SetPropertyBlock(corruptionBlock);
        }
    }

    // A ring round a shielded infected's waist, in the Corruptor's colour
    private void UpdateShieldRing()
    {
        bool show = Shielded;
        if (shieldRing == null)
        {
            if (!show || attackWarningMaterial == null && !EnsureWarningMaterial()) return;
            GameObject ring = new GameObject("Corruptor Shield", typeof(LineRenderer));
            ring.layer = Layers.RemotePlayer;
            ring.transform.SetParent(transform, false);
            shieldRing = ring.GetComponent<LineRenderer>();
            shieldRing.useWorldSpace = false;
            shieldRing.loop = true;
            shieldRing.positionCount = AttackWarningSegments;
            shieldRing.startWidth = shieldRing.endWidth = 0.05f;
            shieldRing.sharedMaterial = attackWarningMaterial;
            Color color = AccentColor(InfectedKind.Corruptor);
            shieldRing.startColor = shieldRing.endColor = new Color(color.r, color.g, color.b, 0.8f);
            float radius = IsBoss ? 1.1f : 0.6f;
            for (int i = 0; i < AttackWarningSegments; i++)
            {
                float angle = i * Mathf.PI * 2f / AttackWarningSegments;
                shieldRing.SetPosition(i, new Vector3(Mathf.Cos(angle) * radius, 1.05f, Mathf.Sin(angle) * radius));
            }
        }
        if (shieldRing.enabled != show) shieldRing.enabled = show;
        if (show) shieldRing.transform.localRotation = Quaternion.Euler(0f, Time.time * 90f, 0f);
    }

    private static bool EnsureWarningMaterial()
    {
        if (attackWarningMaterial != null) return true;
        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null) return false;
        attackWarningMaterial = new Material(shader) { name = "Outbreak Attack Warning" };
        return true;
    }

    public bool TakeDamage(int damage, PlayerRef attacker, string weaponName, bool headshot,
        Vector3 bulletDirection = default, Vector3 hitOffset = default, Vector3? damageSource = null)
    {
        if (!HasStateAuthority || !Runner.IsForward || IsDead || damage <= 0) return false;
        Manager match = Manager.Instance;
        if (match == null || !match.CoopCombatActive) return false;
        damage = match.CoopOutgoingDamage(attacker, weaponName, damage, headshot);
        bool snatched = weaponName == Manager.SnatchWeaponName;
        if (Shielded && !IsBoss) damage = InfectedRules.ShieldedDamage(damage);
        if (IsBoss)
        {
            int plates = ArmorPlates;
            // Plates soak the hit at full strength while the hull takes half; a snatch skips them
            if (plates > 0 && !snatched)
            {
                PlateHealth -= damage;
                if (PlateHealth <= 0)
                {
                    ArmorPlates = (byte)(plates - 1);
                    PlateHealth = ArmorPlates > 0 ? InfectedRules.BossPlateHealth(CombatMaxHealth) : 0;
                }
            }
            damage = InfectedRules.BossHullDamage(damage, plates, headshot);
            // The boss loses a share of its health to a snatch instead of dying outright
            if (snatched) damage = Mathf.Min(damage, Mathf.CeilToInt(CombatMaxHealth * InfectedRules.BossSnatchShare));
        }
        int before = Health;
        Health = Mathf.Max(0, Health - damage);
        match.InfectedDamaged(attacker, before, Health);
        // The attacker's Weapon Overcharger arcs, pierces or bursts on from this hit (Manager.CoopStations.cs)
        match.Overcharge(attacker, weaponName, headshot, this, bulletDirection, damage);
        if (Health > 0) return false;
        RPC_Death(bulletDirection, hitOffset, headshot, snatched);
        match.InfectedKilled(attacker, weaponName, headshot, Kind, transform.position);
        if (Kind == InfectedKind.Overloader) Detonate(attacker, false);
        Runner.Despawn(Object);
        return true;
    }

    public void Push(Vector3 velocity)
    {
        // Patient Zero can't be shoved off its attacks
        if (!HasStateAuthority || !Runner.IsForward || IsDead || IsBoss) return;
        PushVelocity = velocity;
        Telegraphing = false;
        AttackTimer = TickTimer.CreateFromSeconds(Runner, 0.9f);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_Death(Vector3 direction, Vector3 offset, NetworkBool capshot, NetworkBool snatched)
    {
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
        dead.Dress(CorruptionColor, true);
        dead.Launch(Vector3.zero, direction, offset, 4f, capshot, CorruptionColor,
            snatched ? DeadPlayer.NoHat : Hats.Cap, unchecked((int)Object.Id.Raw * 397 ^ Runner.Tick.Raw));
        if (!capshot) KillSpark.Spawn(transform.position + Vector3.up, direction, CorruptionColor);
    }
}

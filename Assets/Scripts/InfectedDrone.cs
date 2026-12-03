// Dedicated Outbreak enemy: the host simulates distinct infected attacks in network ticks, including
// Patient Zero's two-phase boss attacks and the attackers' upgrades. Clients interpolate its
// NetworkTransform and build the familiar drone and cap locally.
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
    private static readonly Dictionary<InfectedKind, Mesh> armorMeshes = new Dictionary<InfectedKind, Mesh>();
    private static readonly Dictionary<InfectedKind, Mesh> corruptionMeshes = new Dictionary<InfectedKind, Mesh>();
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

    public bool IsDead => Object == null || !Object.IsValid || Health <= 0;
    public bool IsProtected => false;
    public int CombatMaxHealth => SpawnHealth > 0 ? SpawnHealth : InfectedRules.Health(Kind, CurrentWave, CurrentDifficulty);
    private bool IsBoss => Kind == InfectedKind.PatientZero;
    private InfectedAttack CurrentAttack => IsBoss ? BossAttack : InfectedRules.Definition(Kind).Attack;
    public Transform CombatTransform => transform;

    private CharacterController controller;
    private DroneBody drone;
    private Transform shell;
    private Transform head;
    private LineRenderer attackWarning;
    private Renderer corruptionLights;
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
        ApplyVisualShape();
        Color accent = AccentColor(Kind);
        drone = DroneBody.Dress(shell, head, accent, true, false, Faces.Glitch);
        PlayerCap.Attach(head, accent);
        BuildCorruptedArmor(accent);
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
        drone.SetHealth((float)Health / Mathf.Max(1, CombatMaxHealth));
        drone.SetColor(Telegraphing ? Color.Lerp(accent, Color.white, 0.65f) : accent, true, true);
        drone.ShowEnemyRim(true);
        if (corruptionLights != null && shownTelegraph != (bool)Telegraphing)
            PaintCorruptionLights(accent, Telegraphing);
        UpdateAttackWarning(accent);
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
        bool isRanged = !IsBoss && definition.Attack == InfectedAttack.Ranged;
        float speed = InfectedRules.Speed(Kind, wave, difficulty);
        if (IsBoss && Health <= CombatMaxHealth * InfectedRules.BossPhaseTwo) speed *= 1.3f;

        if (Telegraphing)
        {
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
            if (corners != null && corners.Length > 0)
            {
                while (corner < corners.Length - 1 && Vector3.ProjectOnPlane(corners[corner] - transform.position, Vector3.up).sqrMagnitude < 0.5f)
                    corner++;
                goal = corners[corner];
            }
            if (movement == Vector3.zero && !(isRanged && distance <= definition.AttackRange && visible))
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

    private Vector3 PursuitPoint(Player survivor, InfectedDefinition definition)
    {
        if (definition.Attack != InfectedAttack.Ranged) return survivor.transform.position;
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
            default: return CorruptionColor;
        }
    }

    private void BuildCorruptedArmor(Color accent)
    {
        if (shell == null || head == null) return;
        if (!armorMeshes.TryGetValue(Kind, out Mesh armor) || armor == null
            || !corruptionMeshes.TryGetValue(Kind, out Mesh lights) || lights == null)
        {
            var plates = new List<CombineInstance>();
            var cracks = new List<CombineInstance>();
            Vector3 body = shell.localPosition;
            Vector3 face = head.localPosition;
            for (int side = -1; side <= 1; side += 2)
            {
                AddArmorPart(plates, body + new Vector3(side * 0.22f, 0.10f, 0.21f),
                    new Vector3(0.15f, 0.38f, 0.10f), new Vector3(0f, side * 25f, side * 18f));
                AddArmorPart(plates, face + new Vector3(side * 0.18f, 0.12f, 0.29f),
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
                    AddArmorPart(plates, face + new Vector3(side * 0.14f, 0.30f, 0f),
                        new Vector3(0.06f, 0.26f, 0.06f), new Vector3(0f, 0f, -side * 22f));
                    AddArmorPart(cracks, body + new Vector3(0f, 0.05f, side * 0.30f),
                        new Vector3(0.18f, 0.18f, 0.02f), new Vector3(0f, 0f, 45f));
                }
                else if (Kind == InfectedKind.Sentinel)
                {
                    AddArmorPart(plates, body + new Vector3(side * 0.25f, 0.38f, -0.08f),
                        new Vector3(0.08f, 0.55f, 0.15f), new Vector3(0f, 0f, -side * 8f));
                    AddArmorPart(cracks, body + new Vector3(side * 0.25f, 0.38f, 0.005f),
                        new Vector3(0.025f, 0.38f, 0.018f), new Vector3(0f, 0f, -side * 8f));
                }
            }
            armor = MergeArmorParts("Infected Armor", plates);
            lights = MergeArmorParts("Corruption Cracks", cracks);
            armorMeshes[Kind] = armor;
            corruptionMeshes[Kind] = lights;
        }

        CreateArmorRenderer("Corrupted Armor", armor, GunParts.MaterialOf(GunDesign.Finish.Graphite));
        corruptionLights = CreateArmorRenderer("Corruption Cracks", lights, DroneBody.GlowMaterial);
        corruptionLights.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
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
        Mesh mesh = new Mesh { name = name };
        mesh.CombineMeshes(parts.ToArray(), true, true);
        return mesh;
    }

    private Renderer CreateArmorRenderer(string name, Mesh mesh, Material material)
    {
        GameObject part = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        part.layer = gameObject.layer;
        part.transform.SetParent(transform, false);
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
    }

    private void BuildAttackWarning()
    {
        if (Kind != InfectedKind.Brute && Kind != InfectedKind.Sentinel && !IsBoss) return;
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
        bool visible = Telegraphing && (Kind == InfectedKind.Brute || Kind == InfectedKind.Sentinel || IsBoss);
        attackWarning.enabled = visible;
        if (!visible) return;

        InfectedDefinition definition = InfectedRules.Definition(Kind);
        Vector3 center;
        float radius;
        if (CurrentAttack == InfectedAttack.Shockwave)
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

    public bool TakeDamage(int damage, PlayerRef attacker, string weaponName, bool headshot,
        Vector3 bulletDirection = default, Vector3 hitOffset = default, Vector3? damageSource = null)
    {
        if (!HasStateAuthority || !Runner.IsForward || IsDead || damage <= 0) return false;
        Manager match = Manager.Instance;
        if (match == null || !match.CoopCombatActive) return false;
        damage = match.CoopOutgoingDamage(attacker, weaponName, damage);
        bool snatched = weaponName == Manager.SnatchWeaponName;
        // The boss loses a share of its health to a snatch instead of dying outright
        if (IsBoss && snatched) damage = Mathf.Min(damage, Mathf.CeilToInt(CombatMaxHealth * InfectedRules.BossSnatchShare));
        Health = Mathf.Max(0, Health - damage);
        if (Health > 0) return false;
        RPC_Death(bulletDirection, hitOffset, headshot, snatched);
        match.InfectedKilled(attacker, weaponName, headshot, Kind, transform.position);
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

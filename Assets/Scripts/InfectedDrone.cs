// Dedicated Outbreak enemy: the host simulates chase, telegraphed melee and damage in network ticks.
// Clients interpolate its NetworkTransform and build the familiar drone and cap locally.
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.AI;

public class InfectedDrone : NetworkBehaviour, IDamageTarget
{
    public const string ResourceName = "Infected Drone";
    public const int StartingHealth = 600;
    public static readonly Color CorruptionColor = new Color(0.95f, 0.22f, 0.35f);
    public static readonly List<InfectedDrone> All = new List<InfectedDrone>();

    [Networked] public int Health { get; set; }
    [Networked] public TickTimer AttackTimer { get; set; }
    [Networked] public NetworkBool Telegraphing { get; set; }
    [Networked] private Vector3 PushVelocity { get; set; }

    public bool IsDead => Object == null || !Object.IsValid || Health <= 0;
    public bool IsProtected => false;
    public int CombatMaxHealth => StartingHealth;
    public Transform CombatTransform => transform;

    private CharacterController controller;
    private DroneBody drone;
    private Player target;
    private readonly NavMeshPath path = new NavMeshPath();
    private Vector3[] corners;
    private int corner;
    private TickTimer decisionTimer;
    private TickTimer strandedTimer;
    private Vector3 lastPosition;
    private float verticalSpeed;

    public override void Spawned()
    {
        All.Add(this);
        controller = GetComponent<CharacterController>();
        if (HasStateAuthority)
        {
            // Spawn callbacks can restore health before Spawned during migration.
            if (Health == 0) Health = StartingHealth;
            decisionTimer = TickTimer.CreateFromSeconds(Runner, (Object.Id.Raw % 10) * Runner.DeltaTime);
            strandedTimer = TickTimer.CreateFromSeconds(Runner, 12f);
            lastPosition = transform.position;
        }
        Transform shell = transform.Find("Body");
        Transform head = transform.Find("Head");
        drone = DroneBody.Dress(shell, head, CorruptionColor, true, false, Faces.Glitch);
        PlayerCap.Attach(head, CorruptionColor);
        WarpFlash.Spawn(transform.position, CorruptionColor, true);
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        All.Remove(this);
    }

    public override void Render()
    {
        if (drone == null) return;
        drone.SetHealth((float)Health / StartingHealth);
        drone.SetColor(Telegraphing ? Color.yellow : CorruptionColor, true);
        drone.ShowEnemyRim(true);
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

        if (decisionTimer.ExpiredOrNotRunning(Runner))
        {
            decisionTimer = TickTimer.CreateFromSeconds(Runner, 0.3f);
            target = NearestSurvivor();
            corners = null;
            if (target != null && BotNavigation.FindPath(transform.position, target.transform.position, path, out _))
            {
                corners = path.corners;
                corner = corners.Length > 1 ? 1 : 0;
            }
        }
        if (target == null || target.IsDead) return;

        Vector3 delta = target.transform.position - transform.position;
        Vector3 flat = Vector3.ProjectOnPlane(delta, Vector3.up);
        if (flat.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(flat);
        bool inRange = flat.sqrMagnitude <= 2.2f * 2.2f && Mathf.Abs(target.EyePosition.y - (transform.position.y + 1.5f)) < 2f;
        bool visible = inRange && !Physics.Linecast(transform.position + Vector3.up * 1.3f, target.EyePosition, Player.WorldMask, QueryTriggerInteraction.Ignore);
        bool canAttack = inRange && visible;

        if (Telegraphing)
        {
            if (AttackTimer.Expired(Runner))
            {
                Telegraphing = false;
                AttackTimer = TickTimer.CreateFromSeconds(Runner, 0.9f);
                if (canAttack)
                    target.TakeDamage(180, PlayerRef.None, "CORRUPTED DRONE", false, transform.forward, default, transform.position);
            }
        }
        else if (canAttack && AttackTimer.ExpiredOrNotRunning(Runner))
        {
            Telegraphing = true;
            AttackTimer = TickTimer.CreateFromSeconds(Runner, 0.65f);
        }

        Vector3 movement = Vector3.zero;
        if (!Telegraphing && !canAttack)
        {
            Vector3 goal = target.transform.position;
            if (corners != null && corners.Length > 0)
            {
                while (corner < corners.Length - 1 && Vector3.ProjectOnPlane(corners[corner] - transform.position, Vector3.up).sqrMagnitude < 0.5f)
                    corner++;
                goal = corners[corner];
            }
            movement = Vector3.ProjectOnPlane(goal - transform.position, Vector3.up).normalized * 4.2f;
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
            if (player == null || player.Object == null || !player.Object.IsValid || player.IsDead || player.IsBot) continue;
            float next = (player.transform.position - transform.position).sqrMagnitude;
            if (next >= distance) continue;
            distance = next;
            nearest = player;
        }
        return nearest;
    }

    public bool TakeDamage(int damage, PlayerRef attacker, string weaponName, bool headshot,
        Vector3 bulletDirection = default, Vector3 hitOffset = default, Vector3? damageSource = null)
    {
        if (!HasStateAuthority || !Runner.IsForward || IsDead || damage <= 0) return false;
        Manager match = Manager.Instance;
        if (match == null || !match.CoopCombatActive) return false;
        Health = Mathf.Max(0, Health - damage);
        if (Health > 0) return false;
        bool snatched = weaponName == Manager.SnatchWeaponName;
        RPC_Death(bulletDirection, hitOffset, headshot, snatched);
        match.InfectedKilled(attacker, weaponName, headshot);
        Runner.Despawn(Object);
        return true;
    }

    public void Push(Vector3 velocity)
    {
        if (!HasStateAuthority || !Runner.IsForward || IsDead) return;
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

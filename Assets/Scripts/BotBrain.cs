using UnityEngine;
using UnityEngine.AI;

// A bot's mind. Lives on a bot's body on the host only, and once per tick turns what the bot sees
// into the same input a person's game would send (PlayerInputData). Player and Weapon then run that
// input exactly like a person's, so bots move, shoot, reload and change gun form by the same rules.
//
// What it does: heads for the nearest enemy along the map's walkable paths (BotNavigation), and once
// it can see one, turns to aim (with a reaction delay and some aim error that settles the longer it
// tracks), sidesteps, keeps a sensible distance for its gun form and fires when its aim (error
// included, so it can miss) is on the target, with the odd
// plasma grenade at mid range, and grabs at enemies within reach (a cap from behind). It briefly
// ducks during fights and slides along clear approaches. Its paths may drop off ledges and jump up
// low ones or over short gaps (BotNavigation.Links.cs), and sprint-jump longer gaps between floors:
// it faces the way it's going from the run-up, jumps at the edge and air dashes if it would fall
// short (LongJumpSteer). Launch pads' links are left out while the pads have no power. Stuck
// against something mid-fight, it jumps, then breaks off along a walkable path for a moment
// (CheckBlocked).
// On Normal and Hard (BotLogic.Skill.tactical) it also backs off into cover to heal when badly hurt,
// and gets clear of a plasma grenade about to go off nearby. With the scoped form it holds its ground.
// It goes for the head (a cap shot) now and then, more often the better it is and in Cap Grab, where
// only cap shots drop caps. It hears enemies firing nearby (Weapon's minimap reveal) and turns to them.
// One with a grenade stuck to it charges the nearest enemy. While fighting it keeps to a Domination
// point it's taking or defending, and steps onto a dropped cap close by.
// In Outbreak it's a squadmate instead (BotBrain.Outbreak.cs).
[DisallowMultipleComponent]
public partial class BotBrain : MonoBehaviour
{
    private void Awake()
    {
        path = new NavMeshPath();
        coverPath = new NavMeshPath();
    }

    private Player player;
    private Weapon weapon;
    private Manager manager;

    // The input for the tick last asked about. Player and Weapon both ask once per tick.
    private int inputTick = -1;
    private PlayerInputData input;

    // Where the bot looks
    private float yaw, pitch;

    // The enemy being fought, and since when it has been in sight
    private Player target;
    private float targetSince;
    // Going for this target's head (a cap shot) rather than its body
    private bool aimHead;
    // How far it hears an enemy firing (Weapon.RevealedOnMinimap) and notices them anywhere round it
    private const float HearingRange = 30f;
    private float fireAllowedAt;
    private float nextScanAt;
    private Vector3 aimOffset;
    private float nextAimOffsetAt;
    private Vector3 lastSeenPosition;
    private float lastSeenAt = -100f;

    // Moving: the path being followed and where to
    // Made in Awake: Unity doesn't allow making a NavMeshPath in a field initializer (it throws, and
    // the fields after it are never set)
    private NavMeshPath path;
    private Vector3[] corners = new Vector3[16];
    private int cornerCount;
    private int cornerIndex;
    // The path stops short of where it was going: there's no walkable way all the way there
    private bool pathIncomplete;
    // The path leads to the enemy being fought, not to the roaming goal
    private bool pathForCombat;
    private Vector3 goal;
    private bool hasGoal;
    private float nextRepathAt;
    // Got as close as it could to an enemy it can't reach: wander instead of hunting until then
    private float wanderUntil;

    // Backing off into cover to heal: where to, and until when at the latest
    private bool retreating;
    private Vector3 coverPoint;
    private float retreatUntil;
    private float nextCoverSearchAt;
    private NavMeshPath coverPath;

    // Sidestepping while fighting
    private float strafeDirection = 1f;
    private float nextStrafeChangeAt;
    private float nextCrouchAt;
    private float crouchUntil;
    private float nextSlideAt;

    // Getting unstuck
    private Vector3 stuckCheckPosition;
    private float nextStuckCheckAt;
    private int stuckCount;
    private bool jumpNextTick;
    // A long gap's link (BotNavigation.LongJump): whether the path's current stretch is one (checked
    // once per stretch), where its edge is, whether this tick's movement follows it, and whether the
    // bot has jumped it and is still in the air (its path is kept until it lands)
    private int longCheckedIndex = -1;
    private bool longStretch, onLongJump, inLongJump;
    private Vector3 longTakeoff;
    // While fighting: how long it has been pushing against something without moving, where it was last
    // tick, and until when it's breaking off along a path instead (CheckBlocked)
    private float blockedFor;
    private Vector3 lastFightPosition;
    private float escapeUntil;

    // Gun handling. Outbreak uses its own switching schedule.
    private float nextGunChangeAt;
    private bool triggerWasDown;
    private float burstHeld, burstRest;
    private bool reloadNextTick;
    // Plasma grenades: not before this time (Time.time)
    private float nextGrenadeAt;
    // When the bot next considers grabbing an enemy within reach (Weapon.Snatch)
    private float nextSnatchAt;
    // Holding the grenade button (cooking) until this time (Time.time)
    private float grenadeHeldUntil;


    private int lastHealth;
    private Player lastAttacker;

    // How well it plays (the room's bot difficulty)
    private BotLogic.Skill skill = BotLogic.SkillFor(BotLogic.Normal);
    // How this bot likes to fight (BotLogic.Personality): by its slot in the room
    private BotLogic.Personality personality = BotLogic.Personality.Balanced;
    private BotLogic.Style style = BotLogic.StyleFor(BotLogic.Personality.Balanced);
    public BotLogic.Personality Personality => personality;

    // The layers a bot's view is blocked by: the same as a shot's (scenery), without player bodies
    private int sightMask;

    public void Initialize(Player body)
    {
        player = body;
        weapon = body.GetComponent<Weapon>();
        manager = Manager.Instance;
        int botSkill = manager != null ? manager.BotSkill : BotLogic.Normal;
        skill = manager != null && manager.IsCoop ? BotLogic.SquadmateSkill(botSkill) : BotLogic.SkillFor(botSkill);
        personality = BotLogic.PersonalityFor(body.BotId.RawEncoded - Manager.BotRawBase);
        style = BotLogic.StyleFor(personality);
        yaw = body.transform.eulerAngles.y;
        pitch = 0f;
        lastHealth = body.currentHealth;
        stuckCheckPosition = body.transform.position;
        nextStuckCheckAt = Time.time + 1f;
        // A short pause after spawning, like a person getting their bearings
        nextScanAt = Time.time + Random.Range(0.2f, 0.6f);
        nextGrenadeAt = Time.time + Random.Range(3f, 6f);
        nextCrouchAt = Time.time + Random.Range(0.5f, 1.5f);
        nextSlideAt = Time.time + Random.Range(1.5f, 3f);
        grenadeHeldUntil = 0f;
        burstHeld = burstRest = nextGunChangeAt = 0f;
        escapeUntil = 0f;
        blockedFor = 0f;

        int shootable = weapon != null ? weapon.canBeShot.value : ~0;
        sightMask = shootable & ~((1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer) | (1 << Layers.Hitbox) | (1 << Layers.Glass));
    }

    // Host only: this tick's input, worked out on the first call of the tick
    public PlayerInputData InputForTick(int tick, float deltaTime)
    {
        if (tick != inputTick)
        {
            inputTick = tick;
            input = Think(deltaTime);
        }
        return input;
    }

    // Host only: someone hit this bot. It turns to fight back if it can see them.
    public void OnDamaged(Player attacker)
    {
        if (attacker != null && attacker != player) lastAttacker = attacker;
    }

    private PlayerInputData Think(float dt)
    {
        PlayerInputData data = default;
        if (player == null || manager == null)
        {
            data.Yaw = yaw;
            data.Pitch = pitch;
            return data;
        }

        if (manager.IsCoop) return ThinkCoop(dt);

        float now = Time.time;
        Vector3 eye = player.EyePosition;

        UpdateTarget(now, eye);
        bool fighting = target != null;
        float targetDistance = fighting ? Vector3.Distance(eye, TargetPoint()) : -1f;

        Gun gun = weapon != null ? weapon.CurrentGun : null;
        bool closeForm = gun != null && gun.pellets > 1;

        // A form change cancels a cell swap. Finish committed actions before
        // considering a switch, and keep the current gun through brief occlusion.
        bool handling = weapon != null && (weapon.ReloadProgress >= 0f || weapon.MorphProgress >= 0f ||
            weapon.CookProgress >= 0f || weapon.ThrowProgress >= 0f || now < grenadeHeldUntil);
        if (weapon != null && weapon.loadout != null && !manager.IsGunGame && !handling && now >= nextGunChangeAt &&
            (fighting || now - lastSeenAt >= BotLogic.LostSightHold))
        {
            int wanted = BotLogic.CombatForm(weapon.loadout, gun, targetDistance, style);
            if (wanted != weapon.EquippedIndex && wanted < weapon.loadout.Length && weapon.loadout[wanted] != null)
            {
                data.WeaponSlot = (byte)(wanted + 1);
                nextGunChangeAt = fighting ? now + BotLogic.FormCommitment(skill) : now;
                handling = true;
            }
        }
        // Where to go and which way to move
        Vector3 moveDirection = Vector3.zero;
        bool sprint = false;
        onLongJump = false;
        UpdateRetreat(now);
        bool grenadeNear = manager.GrenadeThreat(player, out Vector3 grenadeAt, out bool grenadeOnMe);
        if (grenadeNear && grenadeOnMe)
        {
            // Stuck with a plasma grenade: nothing to lose, take someone with it
            Player victim = target != null ? target : NearestEnemy(player.transform.position);
            moveDirection = victim != null ? Flat(victim.transform.position - player.transform.position) : Vector3.zero;
            sprint = moveDirection != Vector3.zero;
            hasGoal = false;
        }
        else if (grenadeNear && skill.tactical)
        {
            // One about to go off nearby: get clear (sideways if straight away is blocked)
            Vector3 feet = player.transform.position + Vector3.up * player.bodyBottom;
            Vector3 away = Flat(player.transform.position - grenadeAt);
            if (away == Vector3.zero) away = player.transform.forward;
            if (!CanStep(feet, away)) away = Vector3.Cross(Vector3.up, away);
            if (!CanStep(feet, away)) away = -away;
            moveDirection = away;
            sprint = true;
            hasGoal = false;
        }
        else if (retreating)
        {
            moveDirection = RetreatMovement(now);
            hasGoal = false;
            sprint = moveDirection != Vector3.zero && !fighting;
        }
        else if (fighting && weapon != null && weapon.Unarmed)
        {
            // Gun Game's last step: no gun, so close in and get round behind the target to snatch its cap
            moveDirection = FlankMovement(target);
            sprint = true;
            hasGoal = false;
        }
        else if (fighting)
        {
            Vector3 position = player.transform.position;
            Vector3 feet = position + Vector3.up * player.bodyBottom;
            hasGoal = false;
            if (now < escapeUntil)
            {
                // Breaking off from something it was stuck against (CheckBlocked), still shooting
                moveDirection = FollowPath(feet);
            }
            else
            {
                moveDirection = CombatMovement(now, targetDistance, gun, target.transform.position);
                if (manager.IsGoldenCarrier(player.ActorId))
                {
                    Vector3 escape = Flat(position - target.transform.position);
                    if (CanStep(feet, escape)) moveDirection = escape;
                }
                if (manager.IsCapGrab && manager.NearestCap(feet, 7f, out Vector3 cap, player.ActorId) && CanWalkStraight(feet, cap))
                {
                    // A dropped cap within a few steps, with nothing in the way: onto it, still fighting
                    moveDirection = Flat(cap - position);
                }
                else if (manager.TryCapObjectiveGoal(player, out Vector3 objective) && (objective - position).sqrMagnitude < 49f && CanWalkStraight(feet, objective))
                {
                    moveDirection = Flat(objective - position);
                }
                else if (manager.IsDomination && manager.PointToHold(manager.GetTeam(player.ActorId), position, out Vector3 centre, out float radius))
                {
                    // Taking or defending a point: fight from inside its ring rather than wandering off it
                    Vector3 offset = position - centre;
                    offset.y = 0f;
                    if ((offset + moveDirection * 1.2f).magnitude > radius * 0.75f)
                        moveDirection = Flat(centre - position) * 0.7f;
                }
            }
            CheckBlocked(now, dt, position, moveDirection);
        }
        else
        {
            moveDirection = RoamMovement(now);
            sprint = moveDirection != Vector3.zero;
        }
        bool longJump = LongJumpSteer(ref moveDirection, ref sprint);

        // Where to look: at the target, or the way the bot is going (all the way over a long gap)
        Vector2 wantLook;
        if (longJump && moveDirection != Vector3.zero)
        {
            wantLook = new Vector2(Mathf.Atan2(moveDirection.x, moveDirection.z) * Mathf.Rad2Deg, 0f);
        }
        else if (fighting)
        {
            if (now >= nextAimOffsetAt)
            {
                float error = BotLogic.AimError(now - targetSince, skill);
                float metres = Mathf.Tan(error * Mathf.Deg2Rad) * Mathf.Max(targetDistance, 1f);
                // A fixed angular error used to shrink to almost nothing at point
                // blank. Keep a small, skill-scaled tracking error while acquiring.
                if (closeForm) metres = Mathf.Max(metres, Mathf.Tan(error * Mathf.Deg2Rad) * 4.5f);
                aimOffset = Random.insideUnitSphere * metres;
                nextAimOffsetAt = now + Random.Range(0.25f, 0.5f);
            }
            wantLook = BotLogic.LookAngles(eye, TargetPoint() + aimOffset);
        }
        else if (moveDirection != Vector3.zero)
        {
            wantLook = new Vector2(Mathf.Atan2(moveDirection.x, moveDirection.z) * Mathf.Rad2Deg, 0f);
        }
        else wantLook = new Vector2(yaw, 0f);

        yaw = BotLogic.TurnTowards(yaw, wantLook.x, dt, skill.turnSpeed, skill.aimSharpness);
        pitch = Mathf.Clamp(BotLogic.TurnTowards(pitch, wantLook.y, dt, skill.turnSpeed, skill.aimSharpness), -85f, 85f);
        data.Yaw = Mathf.Repeat(yaw + 180f, 360f) - 180f;
        data.Pitch = pitch;

        data.Move = BotLogic.MoveInput(yaw, moveDirection);
        // Sprinting only works going forwards
        sprint &= data.Move.y > 0.7f;
        data.Buttons.Set(InputButton.Sprint, sprint);
        ApplyMovementManeuvers(ref data, now, fighting, targetDistance, moveDirection);

        if (jumpNextTick)
        {
            data.Buttons.Set(InputButton.Jump, true);
            jumpNextTick = false;
        }

        // Shooting
        bool trigger = false;
        bool aim = false;
        // Never from inside a wall: the shot would start inside it and go straight through
        bool eyeInWall = Physics.CheckSphere(eye, EyeClearance, sightMask, QueryTriggerInteraction.Ignore);
        bool unarmed = weapon != null && weapon.Unarmed;
        float settle = fighting && closeForm ? BotLogic.CloseSettle(targetDistance, skill.reactionMin) : 0f;
        if (fighting && !unarmed && !handling && gun != null && now >= fireAllowedAt + settle && !eyeInWall)
        {
            // On where it's aiming, aim error included: the error is what makes a bot miss (a check
            // against the exact target would only hold its fire until the error happened to be small)
            Vector2 exact = BotLogic.LookAngles(eye, TargetPoint() + aimOffset);
            float yawError = Mathf.DeltaAngle(yaw, exact.x);
            float pitchError = Mathf.DeltaAngle(pitch, exact.y);
            if (BotLogic.OnTarget(yawError, pitchError, targetDistance))
            {
                // Automatic guns hold the trigger; the others need a fresh pull for each shot
                trigger = gun.burst == 1 || !triggerWasDown;
            }
            bool escaping = retreating || (grenadeNear && (grenadeOnMe || skill.tactical));
            bool wantsSights = BotLogic.WantsSights(gun, targetDistance, skill);
            aim = wantsSights && !escaping && !data.Buttons.IsSet(InputButton.Sprint) && !player.IsSliding;
            if (gun.scopeFov > 0f && wantsSights && (!aim || weapon.AimProgress < 1f)) trigger = false;
        }
        // Now and then a plasma grenade at an enemy in the middle distance, where the arc still reaches
        // them, while looking right at them
        if (fighting && !unarmed && !handling && !eyeInWall && weapon != null && weapon.GrenadeCount > 0 && now >= nextGrenadeAt
            && targetDistance >= style.grenadeMinRange && targetDistance <= style.grenadeMaxRange)
        {
            Vector2 exact = BotLogic.LookAngles(eye, AimPoint(target));
            bool lookingAtThem = Mathf.Abs(Mathf.DeltaAngle(yaw, exact.x)) < 4f && Mathf.Abs(Mathf.DeltaAngle(pitch, exact.y)) < 4f;
            if (lookingAtThem && Random.value < 0.4f)
            {
                // Cooked for a moment, so it doesn't give them the full fuse to get away
                grenadeHeldUntil = now + Random.Range(0.3f, 1.3f);
                nextGrenadeAt = now + Random.Range(style.grenadeIntervalMin, style.grenadeIntervalMax);
            }
            // Not this time: think about it again in a moment
            else nextGrenadeAt = now + Random.Range(0.8f, 1.6f);
        }

        // Holding a cooking grenade: keep the button down until it's time to throw (the gun can't
        // fire meanwhile)
        if (now < grenadeHeldUntil)
        {
            data.Buttons.Set(InputButton.Grenade, true);
            trigger = aim = false;
        }

        // At the edge of automatic range, break sustained fire into short
        // trigger holds. Count simulation time only, never bypass gun cooldowns.
        if (!fighting || gun == null || gun.burst != 1 || targetDistance < BotLogic.BurstRange || handling)
            burstHeld = burstRest = 0f;
        else if (burstRest > 0f)
        {
            burstRest -= dt;
            trigger = false;
        }
        else if (!trigger) burstHeld = 0f;
        else
        {
            burstHeld += dt;
            if (burstHeld + .0001f >= BotLogic.BurstDuration(gun, skill))
            {
                burstHeld = 0f;
                burstRest = BotLogic.BurstPause(skill);
            }
        }

        // An enemy within reach in front: always a grab from behind (it takes their cap), now and then
        // a shove from the front. Considered a few times a second, so it isn't instant.
        if (weapon != null && weapon.SnatchReady && now >= nextSnatchAt && now >= grenadeHeldUntil)
        {
            nextSnatchAt = now + Random.Range(skill.reactionMin, skill.reactionMax);
            Player grab = SnatchTarget(data.Yaw);
            // Unarmed in Gun Game, a shove kill wins too, so any grab is worth trying
            if (grab != null && (weapon.Unarmed || SnatchRules.FromBehind(player.transform.position, grab.transform.position, grab.transform.eulerAngles.y) || Random.value < 0.25f))
                data.Buttons.Set(InputButton.Snatch, true);
        }

        triggerWasDown = trigger;
        data.Buttons.Set(InputButton.Fire, trigger);
        data.Buttons.Set(InputButton.Aim, aim);

        // Top up the energy between fights
        if (!fighting && !unarmed && !handling && weapon != null && weapon.EnergyFraction < 0.3f && !reloadNextTick)
        {
            data.Buttons.Set(InputButton.Reload, true);
            reloadNextTick = true;
        }
        else reloadNextTick = false;

        return data;
    }

    private void ApplyMovementManeuvers(ref PlayerInputData data, float now, bool fighting, float targetDistance, Vector3 moveDirection)
    {
        if (jumpNextTick) return;
        if (onLongJump || inLongJump)
        {
            LongJumpDash(ref data);
            return;
        }
        if (!player.IsGrounded)
        {
            // Commit only near the apex on a long, clear approach. Keep the same
            // simulation checks, speed and one-use limit as a human pilot.
            if (fighting && !retreating && targetDistance > 12f && data.Move.y > .75f &&
                player.AirDashTick == 0 && player.CurrentVelocity.y is > 0f and <= 1f && BotNavigation.Ready)
            {
                Vector3 origin = player.transform.position + Vector3.up * player.bodyBottom;
                if (BotNavigation.Snap(origin, 3f, out Vector3 floor) &&
                    BotNavigation.ClearFromSnapped(floor, floor + moveDirection.normalized * 10f) &&
                    BotNavigation.ClearBodyTravel(origin, origin + moveDirection.normalized * 10f))
                    data.Buttons.Set(InputButton.AirDash, true);
            }
            return;
        }

        // Crouch is a toggle. Let the sprint input stand the bot up during a retreat or chase.
        if (crouchUntil > 0f)
        {
            if (!player.IsCrouched) crouchUntil = 0f;
            else if (now >= crouchUntil && !data.Buttons.IsSet(InputButton.Sprint))
            {
                data.Buttons.Set(InputButton.Crouch, true);
                crouchUntil = now + 0.2f; // Retry if a low ceiling blocked standing up.
            }
            return;
        }

        if (player.IsCrouched) return; // Includes an active slide.

        bool forward = data.Move.y >= 0.65f;
        bool slideOpportunity = fighting ? !retreating && targetDistance >= 6f && targetDistance <= 24f
            : data.Buttons.IsSet(InputButton.Sprint);
        if (now >= nextSlideAt && forward && slideOpportunity &&
            player.HorizontalSpeed >= player.WalkSpeed * 0.55f && BotNavigation.Ready)
        {
            Vector3 feet = player.transform.position + Vector3.up * player.bodyBottom;
            nextSlideAt = now + 0.3f;
            if (CanWalkStraight(feet, feet + moveDirection.normalized * 8f))
            {
                data.Buttons.Set(InputButton.Sprint, true);
                data.Buttons.Set(InputButton.Slide, true);
                nextSlideAt = now + Random.Range(3.5f, 6f) * skill.maneuverIntervalScale;
                nextCrouchAt = Mathf.Max(nextCrouchAt, now + 1.25f);
                return;
            }
        }

        if (fighting && !retreating && now >= Mathf.Max(nextCrouchAt, fireAllowedAt))
        {
            data.Buttons.Set(InputButton.Crouch, true);
            crouchUntil = now + Random.Range(0.55f, 0.95f);
            nextCrouchAt = now + Random.Range(2.4f, 4.2f) * skill.maneuverIntervalScale;
        }
    }

    #region Seeing enemies

    // Where on a player a bot aims: the middle of the body, a little below the head
    private static Vector3 AimPoint(Player p)
    {
        return p.EyePosition + Vector3.down * 0.45f;
    }

    // Where it aims at the target: the head for a cap shot, or the body
    private Vector3 TargetPoint() => aimHead ? target.EyePosition + Vector3.up * 0.05f : AimPoint(target);

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.zero;
    }

    private Player NearestEnemy(Vector3 from)
    {
        Player nearest = null;
        float best = float.MaxValue;
        foreach (Player p in Player.All)
        {
            if (!IsEnemy(p) || p.IsProtected) continue;
            float d = Vector3.Distance(from, p.transform.position);
            if (d < best) { best = d; nearest = p; }
        }
        return nearest;
    }

    private void UpdateTarget(float now, Vector3 eye)
    {
        // Lose the target the moment it's gone; check it can still be seen a few times a second
        if (target != null && (target.Object == null || !target.Object.IsValid || target.IsDead)) target = null;

        bool hurt = player.currentHealth < lastHealth;
        lastHealth = player.currentHealth;

        if (now < nextScanAt && !hurt) return;
        nextScanAt = now + 0.2f;

        // Keep fighting the current target while it's in sight
        if (target != null)
        {
            if (CanSee(eye, target, true))
            {
                lastSeenPosition = target.transform.position;
                lastSeenAt = now;
                return;
            }
            target = null;
        }

        Player best = null;
        float bestDistance = float.MaxValue;
        foreach (Player p in Player.All)
        {
            // Spawn-protected players can't be hurt, so they aren't worth starting a fight with
            if (!IsEnemy(p) || p.IsProtected) continue;
            // Being shot makes a bot look around, so it notices the attacker wherever they are; so does
            // hearing an enemy fire close by
            Weapon theirs = p.OwnWeapon;
            bool heard = theirs != null && theirs.RevealedOnMinimap && Vector3.Distance(eye, p.EyePosition) < HearingRange;
            bool anyDirection = (hurt && p == lastAttacker) || heard;
            if (!CanSee(eye, p, anyDirection)) continue;

            float distance = Vector3.Distance(eye, p.EyePosition);
            if (p == lastAttacker && hurt) distance *= 0.25f;
            if (manager.IsCapObjectiveCarrier(p.ActorId)) distance *= 0.45f;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = p;
            }
        }

        if (best != null)
        {
            target = best;
            targetSince = now;
            aimHead = Random.value < BotLogic.HeadAimChance(skill, manager.IsCapGrab);
            fireAllowedAt = now + Random.Range(skill.reactionMin, skill.reactionMax);
            nextAimOffsetAt = 0f;
            lastSeenPosition = best.transform.position;
            lastSeenAt = now;
        }
    }

    // Towards a spot just behind the target (flat), swinging wide round its side when in front of it
    private Vector3 FlankMovement(Player p)
    {
        Vector3 back = -p.transform.forward;
        back.y = 0f;
        Vector3 behind = p.transform.position + back.normalized * (SnatchRules.Reach * 0.6f);
        Vector3 toBehind = behind - player.transform.position;
        toBehind.y = 0f;
        // In front of it: go round the side rather than straight through its line of sight
        if (Vector3.Dot(player.transform.position - p.transform.position, p.transform.forward) > 0f)
            toBehind += Vector3.Cross(Vector3.up, back) * 2f;
        return toBehind.sqrMagnitude > 0.01f ? toBehind.normalized : Vector3.zero;
    }

    // The nearest enemy a grab would reach, looking viewYaw degrees
    private Player SnatchTarget(float viewYaw)
    {
        Player best = null;
        float bestDistance = float.MaxValue;
        foreach (Player p in Player.All)
        {
            if (!IsEnemy(p) || p.IsProtected) continue;
            if (!SnatchRules.InReach(player.transform.position, viewYaw, p.transform.position)) continue;
            float d = (p.transform.position - player.transform.position).sqrMagnitude;
            if (d >= bestDistance) continue;
            bestDistance = d;
            best = p;
        }
        return best;
    }

        private bool IsEnemy(Player p)
    {
        if (p == null || p == player || p.Object == null || !p.Object.IsValid || p.IsDead) return false;
        return manager.AreEnemies(player.ActorId, p.ActorId);
    }

    // Line of sight from the bot's eye to a player, within sight range. Unless anyDirection is set,
    // only players in front of the bot (or very close) are noticed.
    private bool CanSee(Vector3 eye, Player p, bool anyDirection)
    {
        Vector3 point = AimPoint(p);
        Vector3 toTarget = point - eye;
        float distance = toTarget.magnitude;
        if (distance > skill.sightRange) return false;

        if (!anyDirection && distance > BotLogic.NoticeRange)
        {
            Vector3 facing = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            Vector3 flat = new Vector3(toTarget.x, 0f, toTarget.z);
            if (Vector3.Angle(facing, flat) > BotLogic.SightHalfAngle) return false;
        }

        // A ray that starts inside a collider doesn't hit it. So with its eye inside or touching a
        // wall (pressed up against it, gun poking through), the bot would see, and shoot, straight
        // through the wall. It sees nothing from there.
        if (Physics.CheckSphere(eye, EyeClearance, sightMask, QueryTriggerInteraction.Ignore)) return false;

        // Clear to the body, or failing that to the head, with no frosted glass in the way...
        if (!ClearLine(eye, point) && !ClearLine(eye, p.EyePosition)) return false;

        // ...and the same line the other way, from the target's eye. This also catches walls the
        // first check started inside of: the bot can only see someone who could see it back.
        return !Physics.Linecast(p.EyePosition, eye, sightMask, QueryTriggerInteraction.Ignore);
    }

    private bool ClearLine(Vector3 from, Vector3 to) =>
        !Physics.Linecast(from, to, sightMask, QueryTriggerInteraction.Ignore) && !OfficeGlass.FrostBetween(from, to);

    // How close to the eye solid scenery may be before the bot counts as looking from inside it
    private const float EyeClearance = 0.12f;

    #endregion

    #region Moving

    // How close a bot gets to a corner of its path before heading for the next one
    private const float CornerReach = 0.5f;
    // How close to a jump link's start a bot takes off
    private const float LinkTakeoff = 1f;
    // How far ahead a sidestep or backing off is checked for walls and ledges
    private const float StepCheck = 1.5f;

    // While fighting: sidestep, and close in or back off to suit the gun. Closing in follows the
    // walkable path to the target, not a straight line: it may be seen (and shot) through glass, or
    // across a gap, that's in the way of walking straight there.
    private Vector3 CombatMovement(float now, float distance, Gun gun, Vector3 targetPosition)
    {
        Vector3 feet = player.transform.position + Vector3.up * player.bodyBottom;
        Vector3 toTarget = targetPosition - player.transform.position;
        toTarget.y = 0f;
        Vector3 forward = toTarget.sqrMagnitude > 0.01f ? toTarget.normalized : player.transform.forward;
        Vector3 right = Vector3.Cross(Vector3.up, forward);

        // With the scoped form it holds its ground: no closing in across open ground, and mostly
        // standing still between sidesteps, for a steadier aim
        bool scoped = gun != null && gun.scopeFov > 0f;
        if (now >= nextStrafeChangeAt)
        {
            strafeDirection = Random.value < 0.5f ? -1f : 1f;
            if (scoped && Random.value < 0.6f) strafeDirection = 0f;
            nextStrafeChangeAt = now + Random.Range(0.6f, 1.6f);
        }

        float preferred = 18f;
        if (gun != null && gun.pellets > 1) preferred = 5.75f;
        else if (scoped) preferred = 45f;
        else if (gun != null && gun.burst == 1) preferred = 12f;
        // A rusher gets in close, a sniper hangs back
        preferred *= style.distanceScale;

        Vector3 travel = Vector3.zero;
        bool closingIn = distance > preferred * 1.3f && !scoped;
        if (closingIn)
        {
            if (!pathForCombat || now >= nextRepathAt)
            {
                PlanPath(feet, targetPosition + Vector3.up * player.bodyBottom);
                pathForCombat = true;
                nextRepathAt = now + Random.Range(0.4f, 0.6f);
            }
            travel = FollowPath(feet);
            // Running up to a long gap or over it: straight on, no sidestep
            if (onLongJump) return travel;
        }
        else if (distance < preferred * 0.6f && CanStep(feet, -forward))
        {
            travel = -forward * 0.6f;
        }

        // Don't sidestep off a ledge or into a wall: try the other way, then don't
        Vector3 strafe = right * strafeDirection;
        if (strafeDirection != 0f && !CanStep(feet, strafe))
        {
            strafeDirection = -strafeDirection;
            strafe = -strafe;
            if (!CanStep(feet, strafe)) strafe = Vector3.zero;
        }
        // Going round something to get there: just go
        if (closingIn && travel != Vector3.zero && Vector3.Dot(travel, forward) < 0.5f) strafe = Vector3.zero;

        Vector3 move = strafe + travel;
        // The path's own way is walkable; the two together might not be
        if (move != Vector3.zero && !CanStep(feet, move)) move = travel;
        return move;
    }

    // Badly hurt (tactical bots): find somewhere close that the enemy can't see and wait there for
    // health to come back. Ends once healed, or after a while (health only comes back after a few
    // seconds without being hit, so a bot that keeps getting shot gives up and fights).
    private void UpdateRetreat(float now)
    {
        float health = player.maxHealth > 0 ? (float)player.currentHealth / player.maxHealth : 1f;
        if (retreating)
        {
            if (health >= 0.8f || now >= retreatUntil) retreating = false;
            return;
        }

        if (!skill.tactical || !style.retreats || health >= 0.35f || now < nextCoverSearchAt) return;
        Player threat = target != null ? target : lastAttacker;
        if (threat == null || threat.Object == null || !threat.Object.IsValid || threat.IsDead) return;
        nextCoverSearchAt = now + 1f;

        if (FindCover(threat, out coverPoint))
        {
            retreating = true;
            retreatUntil = now + Random.Range(7f, 10f);
            pathForCombat = false;
            hasGoal = false;
            PlanPath(player.transform.position + Vector3.up * player.bodyBottom, coverPoint);
        }
    }

    // Following the path to cover, then staying put
    private Vector3 RetreatMovement(float now)
    {
        Vector3 feet = player.transform.position + Vector3.up * player.bodyBottom;
        if (FlatDistance(feet, coverPoint) < 0.8f) return Vector3.zero;
        return FollowPath(feet);
    }

    // A walkable point a short way off, hidden from the threat's eye, with the shortest walk there
    private bool FindCover(Player threat, out Vector3 cover)
    {
        cover = Vector3.zero;
        Vector3 feet = player.transform.position + Vector3.up * player.bodyBottom;
        Vector3 eyeHeight = Vector3.up * (player.EyePosition.y - feet.y);
        Vector3 threatEye = threat.EyePosition;
        float best = 20f;
        bool found = false;
        for (int i = 0; i < 10; i++)
        {
            Vector2 offset = Random.insideUnitCircle.normalized * Random.Range(3f, 12f);
            if (!BotNavigation.Snap(feet + new Vector3(offset.x, 0f, offset.y), 2f, out Vector3 point)) continue;
            // Hidden: the threat's eye can't see where this bot's eye would be (or its body)
            if (!Physics.Linecast(threatEye, point + eyeHeight, sightMask, QueryTriggerInteraction.Ignore)) continue;
            if (!Physics.Linecast(threatEye, point + eyeHeight * 0.5f, sightMask, QueryTriggerInteraction.Ignore)) continue;
            if (!BotNavigation.PathDistance(feet, point, coverPath, out float length)) continue;

            if (length < best)
            {
                best = length;
                cover = point;
                found = true;
            }
        }
        return found;
    }

    private bool CanStep(Vector3 feet, Vector3 direction)
    {
        if (direction.sqrMagnitude < 0.0001f) return false;
        return CanWalkStraight(feet, feet + direction.normalized * StepCheck);
    }

    // BotNavigation.CanWalkStraight, with the feet snapped onto the mesh once per tick: a fighting bot
    // checks several directions (path corners, sidesteps, backing off, slides) from the same spot
    private int snappedTick = -1;
    private Vector3 snappedFrom, snappedFeet;
    private bool snappedOk;
    private bool CanWalkStraight(Vector3 feet, Vector3 to)
    {
        if (!BotNavigation.Ready) return true;
        if (snappedTick != inputTick || snappedFrom != feet)
        {
            snappedTick = inputTick;
            snappedFrom = feet;
            snappedOk = BotNavigation.Snap(feet, 3f, out snappedFeet);
        }
        return !snappedOk || BotNavigation.ClearFromSnapped(snappedFeet, to);
    }

    // Not fighting: follow a path to the last place an enemy was seen, or else to the nearest enemy,
    // or else anywhere
    private Vector3 RoamMovement(float now)
    {
        Vector3 position = player.transform.position;
        Vector3 feet = position + Vector3.up * player.bodyBottom;

        CheckStuck(now, position);

        // At the end of a path that couldn't get all the way: whoever it was heading for can't be
        // reached from here, so it goes elsewhere for a while instead of waiting against the wall
        if (hasGoal && pathIncomplete && (cornerCount == 0 || AtPathEnd(feet)))
        {
            // A fixed objective otherwise wins ChooseGoal again before the bot can escape.
            if (TryRecoveryRoute(now, feet)) return FollowPath(feet);
            wanderUntil = now + Random.Range(4f, 7f);
            lastSeenAt = -100f;
            hasGoal = false;
        }

        if (!hasGoal || pathForCombat || now >= nextRepathAt || ReachedGoal(feet))
        {
            ChooseGoal(now, feet);
            nextRepathAt = now + Random.Range(1.5f, 2.5f);
            PlanPath(feet, goal);
            pathForCombat = false;
        }

        return FollowPath(feet);
    }

    // A path from the bot's feet to a point. With no navigation mesh yet, straight there; with one
    // but no way there, nowhere until the next repath (walking straight at it would only end
    // against a wall).
    private void PlanPath(Vector3 feet, Vector3 to)
    {
        // In the air over a long gap: snapped from here, a new path would start on the floor below
        if (inLongJump && !player.IsGrounded && cornerCount > 0) return;
        cornerIndex = 0;
        longCheckedIndex = -1;
        // The Golden Cap carrier stays on the ground (Player.FindLaunchPad), and unpowered pads launch
        // nobody: no pad links then
        bool pads = manager == null || (!manager.IsGoldenCarrier(player.ActorId) && manager.LaunchPadsPowered);
        if (BotNavigation.FindPath(feet, to, path, out bool complete, true, pads))
        {
            cornerCount = BotNavigation.ReadCorners(path, ref corners);
            pathIncomplete = !complete || cornerCount == 0 ||
                Mathf.Abs(corners[cornerCount - 1].y - to.y) > 1.6f;
        }
        else if (!BotNavigation.Ready)
        {
            corners[0] = to;
            cornerCount = 1;
            pathIncomplete = false;
        }
        else
        {
            cornerCount = 0;
            pathIncomplete = true;
        }
    }

    // Which way to go along the path. A corner is passed once the bot is close to it, or as soon as
    // the one after it can be walked to in a straight line, so the bot doesn't turn back for a corner
    // it has cut or overshot.
    private Vector3 FollowPath(Vector3 feet)
    {
        if (cornerCount == 0) return Vector3.zero;
        while (cornerIndex < cornerCount - 1 &&
               ((FlatDistance(feet, corners[cornerIndex]) < CornerReach &&
                 Mathf.Abs(feet.y - corners[cornerIndex].y) < 1f) ||
                (Mathf.Abs(feet.y - corners[cornerIndex + 1].y) < 1f &&
                 CanWalkStraight(feet, corners[cornerIndex + 1]) &&
                 BotNavigation.ClearBodyTravel(feet, corners[cornerIndex + 1]))))
        {
            cornerIndex++;
        }

        // At the start of a jump link (a ledge up or a gap): jump towards its end
        // (or anywhere short of a ledge it's heading up, after a jump that fell short)
        if (cornerIndex > 0 && player.IsGrounded && !jumpNextTick &&
            Mathf.Abs(feet.y - corners[cornerIndex - 1].y) < 1f &&
            (FlatDistance(feet, corners[cornerIndex - 1]) < LinkTakeoff ||
             (corners[cornerIndex].y > feet.y + 0.5f && FlatDistance(feet, corners[cornerIndex]) < 4.5f)) &&
            BotNavigation.LinkNeedsJump(corners[cornerIndex - 1], corners[cornerIndex]))
            jumpNextTick = true;

        if (cornerIndex != longCheckedIndex)
        {
            longCheckedIndex = cornerIndex;
            longStretch = cornerIndex > 0 && BotNavigation.LongJump(corners[cornerIndex - 1], corners[cornerIndex], out longTakeoff);
        }
        if (longStretch && player.IsGrounded && !jumpNextTick)
        {
            Vector3 start = corners[cornerIndex - 1];
            if (feet.y < start.y - 1f)
            {
                // Fell short onto the floor below: plan again from here
                longStretch = false;
                nextRepathAt = 0f;
            }
            else if (Mathf.Abs(feet.y - start.y) < 1f)
            {
                // Along the run-up: jump at the edge
                Vector3 along = Flat(corners[cornerIndex] - start);
                Vector3 offset = feet - longTakeoff;
                offset.y = 0f;
                float past = Vector3.Dot(offset, along);
                if (past > -0.6f && past < 1.5f)
                {
                    jumpNextTick = true;
                    inLongJump = true;
                }
            }
        }
        onLongJump = longStretch;

        Vector3 toCorner = corners[cornerIndex] - feet;
        toCorner.y = 0f;
        if (toCorner.sqrMagnitude < CornerReach * CornerReach) return Vector3.zero;
        return toCorner.normalized;
    }

    // After the tick's movement is chosen: once a long gap is jumped, keep flying along the path
    // (whatever else is going on) until landing, and sprint up to it and over it
    private bool LongJumpSteer(ref Vector3 moveDirection, ref bool sprint)
    {
        if (inLongJump && player.IsGrounded && !jumpNextTick) inLongJump = false;
        if (inLongJump) moveDirection = FollowPath(player.transform.position + Vector3.up * player.bodyBottom);
        bool longJump = onLongJump || inLongJump;
        if (longJump && moveDirection != Vector3.zero) sprint = true;
        return longJump;
    }

    // In the air over a long gap: air dash towards the landing if the jump would come down short of it
    private void LongJumpDash(ref PlayerInputData data)
    {
        if (player.IsGrounded || player.AirDashTick != 0 || !player.DashEnabled || cornerIndex >= cornerCount) return;
        Vector3 feet = player.transform.position + Vector3.up * player.bodyBottom;
        Vector3 landing = corners[cornerIndex];
        Vector3 velocity = player.CurrentVelocity;
        float gravity = -Physics.gravity.y;
        float above = feet.y - landing.y;
        float rising = velocity.y * velocity.y + 2f * gravity * above;
        if (gravity <= 0f || rising < 0f) return;
        float time = (velocity.y + Mathf.Sqrt(rising)) / gravity;
        float reach = new Vector2(velocity.x, velocity.z).magnitude * time;
        // The landing point is 1.5 m in from the far lip
        if (reach < FlatDistance(feet, landing) - 1f) data.Buttons.Set(InputButton.AirDash, true);
    }

    private bool AtPathEnd(Vector3 feet)
    {
        return cornerCount > 0 && cornerIndex >= cornerCount - 1 &&
               Mathf.Abs(feet.y - corners[cornerCount - 1].y) < 1f &&
               FlatDistance(feet, corners[cornerCount - 1]) < 1f;
    }

    private void ChooseGoal(float now, Vector3 feet)
    {
        hasGoal = true;

        if (manager.TryCapObjectiveGoal(player, out Vector3 objective))
        {
            goal = objective;
            return;
        }

        // Cap Grab: a cap on the ground nearby is worth more than a fight (an enemy's scores, its own
        // denies it to them)
        if (manager.IsCapGrab && manager.NearestCap(feet, 25f, out Vector3 cap, player.ActorId))
        {
            goal = cap;
            return;
        }

        // Domination: most of the time, the point that suits it best (Manager.DominationGoal: one its
        // team doesn't hold or must defend, spread out from its teammates), somewhere inside the ring
        // so it keeps moving while it captures
        if (manager.IsDomination && Random.value < 0.75f &&
            manager.DominationGoal(manager.GetTeam(player.ActorId), player.ActorId, feet, out Vector3 point, out float radius))
        {
            Vector2 offset = Random.insideUnitCircle * (radius * 0.6f);
            if (BotNavigation.TryCaptureGoal(feet, point, radius, offset, coverPath, out goal)) return;
        }

        if (now >= wanderUntil)
        {
            // Go and check where an enemy was last seen
            if (now - lastSeenAt < 6f && FlatDistance(feet, lastSeenPosition) > 2f)
            {
                goal = lastSeenPosition;
                return;
            }

            // Hunt the nearest enemy, wherever they are
            Player nearest = null;
            float nearestDistance = float.MaxValue;
            foreach (Player p in Player.All)
            {
                if (!IsEnemy(p)) continue;
                float d = Vector3.Distance(feet, p.transform.position);
                if (d < nearestDistance) { nearestDistance = d; nearest = p; }
            }
            if (nearest != null)
            {
                goal = nearest.transform.position + Vector3.up * player.bodyBottom;
                return;
            }
        }

        // Nobody to fight (or nobody it can get to): wander to a spawn point or somewhere near by
        Transform[] spawns = manager.spawnPoints;
        if (spawns != null && spawns.Length > 0 && Random.value < 0.6f)
        {
            Transform spawn = spawns[Random.Range(0, spawns.Length)];
            if (spawn != null) { goal = spawn.position; return; }
        }
        if (!BotNavigation.RandomPoint(feet, 25f, out goal)) goal = feet + Random.insideUnitSphere * 10f;
    }

    private bool ReachedGoal(Vector3 feet)
    {
        return Mathf.Abs(feet.y - goal.y) < 1.6f && FlatDistance(feet, goal) < 1.5f;
    }

    // Barely moved in the last second while trying to: jump, and on the second time pick a new goal
    private void CheckStuck(float now, Vector3 position)
    {
        if (now < nextStuckCheckAt) return;
        nextStuckCheckAt = now + 1f;
        // Held in place for the deployment: not stuck
        if (manager != null && manager.Deploying)
        {
            stuckCheckPosition = position;
            stuckCount = 0;
            return;
        }

        bool moved = FlatDistance(position, stuckCheckPosition) > 0.6f;
        stuckCheckPosition = position;
        if (moved || !hasGoal)
        {
            stuckCount = 0;
            return;
        }

        stuckCount++;
        jumpNextTick = true;
        if (stuckCount >= 2)
        {
            stuckCount = 0;
            hasGoal = false;
            lastSeenAt = -100f;
            TryRecoveryRoute(now, position + Vector3.up * player.bodyBottom);
        }
    }

    private bool TryRecoveryRoute(float now, Vector3 feet)
    {
        if (!BotNavigation.Ready) return false;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (!BotNavigation.RandomPoint(feet, 12f, out Vector3 away) || FlatDistance(feet, away) < 2f) continue;
            PlanPath(feet, away);
            if (pathIncomplete) continue;
            goal = away;
            hasGoal = true;
            pathForCombat = false;
            nextRepathAt = wanderUntil = now + 2f;
            return true;
        }
        return false;
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b);
    }

    // While fighting: trying to move but not getting anywhere (pressed against a wall, gun poking
    // through it). After a moment it jumps; if that doesn't free it, it breaks off for a moment along
    // a walkable path to a spot near by, still aiming and shooting.
    private const float BlockedJumpAfter = 0.6f, BlockedEscapeAfter = 1.2f, EscapeSeconds = 1.5f;
    private void CheckBlocked(float now, float dt, Vector3 position, Vector3 moveDirection)
    {
        // Under about 0.4 m a second: a body walking into something, not one sliding along it
        bool moved = FlatDistance(position, lastFightPosition) > 0.01f;
        lastFightPosition = position;
        if (moved || moveDirection.sqrMagnitude < 0.01f || now < escapeUntil)
        {
            blockedFor = 0f;
            return;
        }

        blockedFor += dt;
        if (blockedFor >= BlockedJumpAfter && blockedFor - dt < BlockedJumpAfter) jumpNextTick = true;
        if (blockedFor < BlockedEscapeAfter) return;

        blockedFor = 0f;
        if (BotNavigation.RandomPoint(position, 8f, out Vector3 away))
        {
            PlanPath(position + Vector3.up * player.bodyBottom, away);
            pathForCombat = false;
            escapeUntil = now + EscapeSeconds;
        }
    }

    #endregion
}

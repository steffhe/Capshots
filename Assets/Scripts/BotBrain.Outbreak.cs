using UnityEngine;
using UnityEngine.AI;

// A bot's mind in Outbreak (host only): a squadmate against the infected rather than a rival.
// Downed, it keeps shooting the nearest infected it can see with the downed pistol. Up, it goes to
// revive a downed squadmate (person or bot) close by, holding Snatch beside them like a person would,
// unless infected are right on top of it; otherwise it fights the nearest infected in sight with the
// same aim error, reaction and gun-form rules as a competitive bot, aiming at the middle of the body (the
// quest boss's head from its third phase), and between fights it keeps near the nearest person in the
// squad (or hunts the infected when no person is up). A Latcher on its own back it shoves off with the
// grab, like a person. Between waves it walks to a Workshop for an upgrade or to the next scrap door to
// fund it (Manager.CoopBots.cs picks the door and does the paying, pinging, trap and modification buys);
// a new dangerous target gets pinged.
public partial class BotBrain
{
    private InfectedDrone infectedTarget;
    // The Latcher clinging to this bot (found by the target scan)
    private InfectedDrone ownLatcher;
    private float nextCoopTaskAt, nextReviveScanAt;
    private bool workshopWanted, doorWanted;
    private Vector3 workshopGoal, doorGoal;
    private Player reviveCandidate;
    private UnityEngine.AI.NavMeshPath coopTaskPath;
    private bool defendingObjective;
    private float nextHazardCheckAt;
    private Vector3 cachedEscape;
    // Goes to revive a downed squadmate this far away at most
    private const float CoopReviveSearch = 25f;
    // Infected this close leave a revive for later (unless it's already within reach)
    private const float CoopDangerClose = 5f;
    // Keeps this far from the person it follows
    private const float FollowNear = 4f, FollowFar = 8f;

    private PlayerInputData ThinkCoop(float dt)
    {
        PlayerInputData data = default;
        if (manager != null && manager.CoopMigrationPaused) return data;
        float now = Time.time;
        Vector3 eye = player.EyePosition;
        Vector3 position = player.transform.position;
        Vector3 feet = position + Vector3.up * player.bodyBottom;
        bool downed = player.IsDowned;

        UpdateInfectedTarget(now, eye);
        bool fighting = infectedTarget != null;
        float distance = fighting ? Vector3.Distance(eye, InfectedPoint(infectedTarget)) : -1f;

        // Gun form for the distance (downed, it's the pistol whatever it asks for)
        if (!downed && weapon != null && now >= nextGunChangeAt)
        {
            int wanted = BotLogic.ChooseGun(weapon.loadout, distance, style.shotgunRange, style.sniperRange);
            if (wanted != weapon.EquippedIndex)
            {
                data.WeaponSlot = (byte)(wanted + 1);
                nextGunChangeAt = now + Random.Range(2.5f, 4f);
            }
        }
        Gun gun = weapon != null ? weapon.CurrentGun : null;

        Vector3 moveDirection = Vector3.zero;
        bool sprint = false;
        bool reviving = false;
        onLongJump = false;
        Player ally = downed ? null : DownedAllyToRevive(now, position, fighting ? distance : float.MaxValue);
        if (now >= nextHazardCheckAt)
        {
            nextHazardCheckAt = now + 0.10f + (player.ActorId & 3) * 0.025f;
            cachedEscape = Vector3.zero;
            if (!downed) TryCoopHazardEscape(feet, out cachedEscape);
        }
        Vector3 escape = cachedEscape;
        bool danger = !downed && escape.sqrMagnitude > 0.01f;
        defendingObjective = false;
        Vector3 objective = default;
        float radius = 0f;
        bool hasDefense = !downed && !danger && ally == null && manager != null &&
            manager.TryBotDefenseObjective(out objective, out radius);
        bool insideDefense = hasDefense && (feet - objective).sqrMagnitude <= radius * radius &&
            Mathf.Abs(feet.y - objective.y) <= 1.8f;
        if (!downed) CheckStuck(now, position);
        if (downed) hasGoal = false;
        else if (danger)
        {
            moveDirection = escape; sprint = true; hasGoal = false;
        }
        else if (ally != null)
        {
            if (player.CanReachRevive(ally))
            {
                reviving = true;
                hasGoal = false;
            }
            else
            {
                moveDirection = CoopPathTo(now, feet, ally.transform.position + Vector3.up * player.bodyBottom);
                sprint = true;
            }
        }
        else if (hasDefense && !insideDefense && (!fighting || distance > 4f))
        {
            defendingObjective = true;
            moveDirection = CoopPathTo(now, feet, objective); sprint = !fighting;
        }
        else if (fighting)
        {
            moveDirection = CombatMovement(now, distance, gun, infectedTarget.transform.position);
            if (hasDefense)
            {
                defendingObjective = true;
                Vector3 predicted = feet + moveDirection * 2f;
                if (Vector3.Distance(predicted, objective) > radius && distance > 4f) moveDirection = Vector3.zero;
            }
            hasGoal = false;
        }
        else
        {
            if (now >= nextCoopTaskAt)
            {
                nextCoopTaskAt = now + 1f;
                workshopWanted = manager != null && manager.TryBotWorkshop(player, coopTaskPath ??= new UnityEngine.AI.NavMeshPath(), out workshopGoal);
                doorWanted = !workshopWanted && manager != null && manager.TryBotDoor(player, coopTaskPath, out doorGoal);
            }
            if (workshopWanted && manager != null && !manager.CoopCombatActive)
            {
                moveDirection = Vector3.Distance(feet, workshopGoal) > 1.5f ? CoopPathTo(now, feet, workshopGoal) : Vector3.zero;
                sprint = moveDirection != Vector3.zero;
            }
            else if (doorWanted && manager != null && !manager.CoopCombatActive)
            {
                moveDirection = Vector3.Distance(feet, doorGoal) > 1f ? CoopPathTo(now, feet, doorGoal) : Vector3.zero;
                sprint = moveDirection != Vector3.zero;
            }
            else if (hasDefense)
            {
                defendingObjective = true;
                moveDirection = Vector3.zero; hasGoal = false;
            }
            else moveDirection = FollowMovement(now, feet, out sprint);
        }

        // Give the human a clear firing lane without interrupting rescues, escapes or holds.
        if (!downed && !danger && ally == null && !jumpNextTick &&
            (defendingObjective ? insideDefense : fighting || (!doorWanted && !workshopWanted)) &&
            YieldToSquadmate(feet, objective, radius, out Vector3 sideStep))
        {
            moveDirection = sideStep;
            sprint = false;
        }

        bool longJump = LongJumpSteer(ref moveDirection, ref sprint);

        // Where to look: at the infected being fought, the ally being revived, or the way it's going
        Vector2 wantLook;
        if ((danger || longJump) && moveDirection != Vector3.zero) wantLook = new Vector2(Mathf.Atan2(moveDirection.x, moveDirection.z) * Mathf.Rad2Deg, 0f);
        else if (fighting)
        {
            if (now >= nextAimOffsetAt)
            {
                float error = BotLogic.AimError(now - targetSince, skill);
                if (infectedTarget.QuestBoss && infectedTarget.BossPhase >= 3) error *= 0.55f;
                float metres = Mathf.Tan(error * Mathf.Deg2Rad) * Mathf.Max(distance, 1f);
                aimOffset = Random.insideUnitSphere * metres;
                nextAimOffsetAt = now + Random.Range(0.25f, 0.5f);
            }
            wantLook = BotLogic.LookAngles(eye, InfectedPoint(infectedTarget) + aimOffset);
        }
        else if (reviving) wantLook = BotLogic.LookAngles(eye, ally.transform.position);
        else if (moveDirection != Vector3.zero) wantLook = new Vector2(Mathf.Atan2(moveDirection.x, moveDirection.z) * Mathf.Rad2Deg, 0f);
        else wantLook = new Vector2(yaw, 0f);

        yaw = BotLogic.TurnTowards(yaw, wantLook.x, dt, skill.turnSpeed, skill.aimSharpness);
        pitch = Mathf.Clamp(BotLogic.TurnTowards(pitch, wantLook.y, dt, skill.turnSpeed, skill.aimSharpness), -85f, 85f);
        data.Yaw = Mathf.Repeat(yaw + 180f, 360f) - 180f;
        data.Pitch = pitch;

        data.Move = BotLogic.MoveInput(yaw, moveDirection);
        sprint &= data.Move.y > 0.7f;
        data.Buttons.Set(InputButton.Sprint, sprint);
        if (longJump || (!downed && !reviving && !danger && !defendingObjective)) ApplyMovementManeuvers(ref data, now, fighting, distance, moveDirection);
        if (jumpNextTick)
        {
            data.Buttons.Set(InputButton.Jump, true);
            jumpNextTick = false;
        }

        // Reviving: hold Snatch beside them (Player.IsReviving); it can't shoot meanwhile. A Latcher on its
        // back: a fresh press each time the grab is ready, until InfectedRules.LatchShakes shoves throw it off
        bool shake = !downed && !reviving && weapon != null && weapon.SnatchReady && now >= nextSnatchAt
            && ownLatcher != null && !ownLatcher.IsDead && ownLatcher.Latched && ownLatcher.LatchedTo == player.Owner;
        if (shake) nextSnatchAt = now + Random.Range(0.1f, 0.25f);
        data.Buttons.Set(InputButton.Snatch, reviving || shake);

        bool trigger = false;
        bool aim = false;
        bool eyeInWall = Physics.CheckSphere(eye, EyeClearance, sightMask, QueryTriggerInteraction.Ignore);
        bool armed = weapon != null && !weapon.Unarmed && gun != null;
        if (fighting && !reviving && !danger && armed && now >= fireAllowedAt && !eyeInWall)
        {
            Vector2 exact = BotLogic.LookAngles(eye, InfectedPoint(infectedTarget));
            if (BotLogic.OnTarget(Mathf.DeltaAngle(yaw, exact.x), Mathf.DeltaAngle(pitch, exact.y), distance))
                trigger = gun.burst == 1 || !triggerWasDown;
            aim = !downed && gun.scopeFov > 0f && distance > 20f;
            if (aim && weapon.AimProgress < 1f) trigger = false;
        }

        // The odd plasma grenade at a mid-range infected it's looking right at
        if (fighting && !downed && !reviving && !danger && armed && !eyeInWall && !(infectedTarget.QuestBoss && infectedTarget.BossPhase == 4) && weapon.GrenadeCount > 0 && now >= nextGrenadeAt
            && distance >= style.grenadeMinRange && distance <= style.grenadeMaxRange)
        {
            Vector2 exact = BotLogic.LookAngles(eye, InfectedPoint(infectedTarget));
            bool lookingAtIt = Mathf.Abs(Mathf.DeltaAngle(yaw, exact.x)) < 4f && Mathf.Abs(Mathf.DeltaAngle(pitch, exact.y)) < 4f;
            if (lookingAtIt && Random.value < 0.3f)
            {
                grenadeHeldUntil = now + Random.Range(0.3f, 1f);
                nextGrenadeAt = now + Random.Range(style.grenadeIntervalMin, style.grenadeIntervalMax);
            }
            else nextGrenadeAt = now + Random.Range(0.8f, 1.6f);
        }
        if (now < grenadeHeldUntil && !downed && !reviving && !danger && !(fighting && infectedTarget.QuestBoss && infectedTarget.BossPhase == 4))
        {
            data.Buttons.Set(InputButton.Grenade, true);
            trigger = false;
        }

        triggerWasDown = trigger;
        data.Buttons.Set(InputButton.Fire, trigger);
        data.Buttons.Set(InputButton.Aim, aim);

        // Top up the energy between fights
        if (!fighting && !reviving && weapon != null && weapon.EnergyFraction < 0.3f && !reloadNextTick)
        {
            data.Buttons.Set(InputButton.Reload, true);
            reloadNextTick = true;
        }
        else reloadNextTick = false;

        return data;
    }

    // Keeps the infected it's fighting while it can see it; otherwise the nearest one in sight
    private void UpdateInfectedTarget(float now, Vector3 eye)
    {
        if (infectedTarget != null && (infectedTarget.IsDead || OnOwnBack(infectedTarget))) infectedTarget = null;
        if (now < nextScanAt) return;
        nextScanAt = now + 0.24f + (player.ActorId & 3) * 0.035f;

        InfectedDrone previous = infectedTarget;
        infectedTarget = null;

        InfectedDrone best = null, latcher = null;
        float bestDistance = float.MaxValue;
        foreach (InfectedDrone infected in InfectedDrone.All)
        {
            if (infected == null || infected.IsDead) continue;
            // Its own shots can't reach the Latcher on its back: that one is shoved off instead
            if (OnOwnBack(infected))
            {
                latcher = infected;
                continue;
            }
            float d = Vector3.Distance(eye, InfectedPoint(infected));
            float score = d * SquadCombatRules.TargetWeight(infected.Kind, infected.Shielded, infected.Telegraphing, d);
            if (infected == previous) score *= 0.8f;
            if (score >= bestDistance || !CanSeeInfected(eye, infected)) continue;
            bestDistance = score;
            best = infected;
        }
        // Newly latched: a moment to react before the first shove
        if (latcher != null && latcher != ownLatcher) nextSnatchAt = now + Random.Range(skill.reactionMin, skill.reactionMax);
        ownLatcher = latcher;
        if (best == null) return;

        infectedTarget = best;
        if (best != previous)
        {
            if (manager != null) manager.BotSpotted(player, best);
            targetSince = now;
            fireAllowedAt = now + Random.Range(skill.reactionMin, skill.reactionMax);
            nextAimOffsetAt = 0f;
        }
    }

    private bool OnOwnBack(InfectedDrone infected) => infected.Latched && infected.LatchedTo == player.Owner;

    // The middle of an infected's body (a clinging Latcher's: its collider is off), or the quest boss's
    // head from its third phase
    private static Vector3 InfectedPoint(InfectedDrone infected)
    {
        if (infected.QuestBoss && infected.BossPhase >= 3 && infected.Head != null) return infected.Head.position;
        return infected.BodyCenter;
    }

    // In sight range with a clear line to it (another infected in the way counts as clear: it's a
    // target too). Squadmates watch every way, so there's no field of view.
    private bool CanSeeInfected(Vector3 eye, InfectedDrone infected)
    {
        Vector3 point = InfectedPoint(infected);
        if (Vector3.Distance(eye, point) > skill.sightRange) return false;
        if (Physics.CheckSphere(eye, EyeClearance, sightMask, QueryTriggerInteraction.Ignore)) return false;
        if (!Physics.Linecast(eye, point, out RaycastHit hit, sightMask, QueryTriggerInteraction.Ignore)) return true;
        return hit.collider.GetComponentInParent<InfectedDrone>() != null;
    }

    // The nearest downed squadmate worth going to: within CoopReviveSearch, and not with infected
    // right here (threatDistance) unless it's already within reach
    private Player DownedAllyToRevive(float now, Vector3 position, float threatDistance)
    {
        if (reviveCandidate != null && (!reviveCandidate.IsDowned || reviveCandidate.IsDead || (threatDistance < CoopDangerClose && !player.CanReachRevive(reviveCandidate)))) reviveCandidate = null;
        if (now < nextReviveScanAt) return reviveCandidate;
        nextReviveScanAt = now + 0.45f + (player.ActorId & 3) * 0.06f;
        Player best = null;
        float bestDistance = CoopReviveSearch;
        foreach (Player p in Player.All)
        {
            if (p == null || p == player || p.Object == null || !p.Object.IsValid || p.IsDead || !p.IsDowned) continue;
            float d = Vector3.Distance(position, p.transform.position);
            if (d >= bestDistance) continue;
            if (threatDistance < CoopDangerClose && !player.CanReachRevive(p)) continue;
            if (!player.CanReachRevive(p) && (!BotNavigation.FindPath(position, p.transform.position, coopTaskPath ??= new UnityEngine.AI.NavMeshPath(), out bool complete) || !complete)) continue;
            bestDistance = d;
            best = p;
        }
        reviveCandidate = best;
        return best;
    }

    private bool TryCoopHazardEscape(Vector3 feet, out Vector3 movement)
    {
        movement = Vector3.zero;
        foreach (InfectedDrone enemy in InfectedDrone.All)
        {
            if (enemy == null || enemy.IsDead || !enemy.TryDangerArea(out Vector3 center, out float radius)) continue;
            Vector3 away = feet - center;
            if (Mathf.Abs(away.y) > 2.5f) continue;
            away.y = 0f;
            if (away.sqrMagnitude > (radius + 0.8f) * (radius + 0.8f)) continue;
            if (away.sqrMagnitude < 0.01f) away = Quaternion.Euler(0f, player.ActorId * 71f, 0f) * Vector3.forward;
            Vector3 direction = away.normalized;
            for (int i = 0; i < 3; i++)
            {
                Vector3 step = Quaternion.Euler(0f, i == 1 ? 60f : i == 2 ? -60f : 0f, 0f) * direction;
                if (!CanWalkStraight(feet, feet + step * 2.5f)) continue;
                movement = step; return true;
            }
        }
        // Out of a Spitter's acid
        Manager match = Manager.Instance;
        if (match != null && match.TryAcidHazard(feet, out Vector3 acid, out _))
        {
            Vector3 away = feet - acid;
            away.y = 0f;
            if (away.sqrMagnitude < 0.01f) away = Quaternion.Euler(0f, player.ActorId * 71f, 0f) * Vector3.forward;
            Vector3 direction = away.normalized;
            for (int i = 0; i < 3; i++)
            {
                Vector3 step = Quaternion.Euler(0f, i == 1 ? 60f : i == 2 ? -60f : 0f, 0f) * direction;
                if (!CanWalkStraight(feet, feet + step * 2.5f)) continue;
                movement = step; return true;
            }
        }
        return false;
    }

    private bool YieldToSquadmate(Vector3 feet, Vector3 objective, float radius, out Vector3 direction)
    {
        direction = Vector3.zero;
        foreach (Player human in Player.All)
        {
            if (human == null || human.IsBot || human.Object == null || !human.Object.IsValid ||
                human.IsDead || human.IsDowned) continue;
            Vector3 delta = feet - (human.transform.position + Vector3.up * human.bodyBottom);
            if (Mathf.Abs(delta.y) > 1.2f || delta.sqrMagnitude > 9f) continue;
            delta.y = 0f;
            float front = Vector3.Dot(delta, human.transform.forward);
            float lateral = Vector3.Dot(delta, human.transform.right);
            if (delta.sqrMagnitude > 1.65f * 1.65f && (front <= 0f || Mathf.Abs(lateral) > 1.05f)) continue;
            float sign = Mathf.Abs(lateral) < .05f ? ((player.ActorId & 1) == 0 ? 1f : -1f) : Mathf.Sign(lateral);
            Vector3 side = human.transform.right * sign;
            if (!NavMesh.SamplePosition(feet, out NavMeshHit start, .65f, NavMesh.AllAreas)) continue;
            // A narrow corridor may only have space ahead. Never back across the human.
            for (int i = 0; i < 2; i++)
            {
                Vector3 step = i == 0 ? side : delta.normalized;
                if (step.sqrMagnitude < .5f) continue;
                Vector3 offset = step * (defendingObjective ? .65f : .85f);
                if (defendingObjective)
                {
                    // Leave a braking margin near the boundary and stay on the objective's deck.
                    float limit = Mathf.Max(0f, radius - .2f);
                    if ((feet + offset - objective).sqrMagnitude > limit * limit ||
                        !NavMesh.SamplePosition(start.position + offset, out NavMeshHit end, .2f, NavMesh.AllAreas) ||
                        (end.position - objective).sqrMagnitude > limit * limit ||
                        Mathf.Abs(end.position.y - objective.y) > 1.8f) continue;
                }
                if (NavMesh.Raycast(start.position, start.position + offset, out _, NavMesh.AllAreas)) continue;
                direction = step;
                return true;
            }
        }
        return false;
    }

    // Keeps near the nearest person in the squad who's up; with nobody to follow, hunts the nearest infected
    private Vector3 FollowMovement(float now, Vector3 feet, out bool sprint)
    {
        sprint = false;
        Player leader = null;
        float leaderDistance = float.MaxValue;
        foreach (Player p in Player.All)
        {
            if (p == null || p == player || p.IsBot || p.Object == null || !p.Object.IsValid || p.IsDead || p.IsDowned) continue;
            float d = Vector3.Distance(feet, p.transform.position + Vector3.up * player.bodyBottom);
            if (d < leaderDistance) { leaderDistance = d; leader = p; }
        }

        Vector3 to;
        if (leader != null)
        {
            // Close enough: wait, until it's drifted out past the far edge
            bool sameDeck = Mathf.Abs(feet.y - (leader.transform.position.y + player.bodyBottom)) < 1.5f;
            if (sameDeck && (leaderDistance < FollowNear || (!hasGoal && leaderDistance < FollowFar)))
            {
                hasGoal = false;
                return Vector3.zero;
            }
            to = leader.transform.position + Vector3.up * player.bodyBottom;
            sprint = leaderDistance > FollowFar * 1.5f;
        }
        else
        {
            InfectedDrone nearest = null;
            float nearestDistance = float.MaxValue;
            foreach (InfectedDrone infected in InfectedDrone.All)
            {
                if (infected == null || infected.IsDead) continue;
                float d = Vector3.Distance(feet, infected.transform.position);
                if (d < nearestDistance) { nearestDistance = d; nearest = infected; }
            }
            if (nearest == null)
            {
                hasGoal = false;
                return Vector3.zero;
            }
            to = nearest.transform.position;
            sprint = true;
        }
        return CoopPathTo(now, feet, to);
    }

    // Along the walkable path to a point, planned again every so often as it moves
    private Vector3 CoopPathTo(float now, Vector3 feet, Vector3 to)
    {
        if (!hasGoal || pathForCombat || (goal - to).sqrMagnitude > 9f || now >= nextRepathAt)
        {
            PlanPath(feet, to);
            pathForCombat = false;
            hasGoal = true;
            goal = to;
            nextRepathAt = now + Random.Range(0.6f, 0.9f);
        }
        return FollowPath(feet);
    }
}

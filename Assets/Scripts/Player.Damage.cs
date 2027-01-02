using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Fusion;
using TMPro;
using UnityEngine.Rendering.Universal;

// Player health on the host: damage (TakeDamage), a death resolved one tick late (FinishDeath) so
// simultaneous kills trade, regeneration, falling out of the map, shoves and the end of spawn
// protection. The owner is told about damage by RPC (RPC_Damaged).
public partial class Player
{
    internal void RecoverForCoop()
    {
        if (!HasStateAuthority || !Runner.IsForward || manager == null || !manager.IsCoop || Dead) return;
        Downed = false;
        DownedTimer = TickTimer.None;
        ReviveProgress = 0f;
        ReviveTargetActor = -1;
        RepairUsed = false;
        Health = MaxHealthNow;
    }

    // Host: a new maximum health (an upgrade picked during preparation) is filled at once
    internal void FillHealth()
    {
        if (!HasStateAuthority || Object == null || !Object.IsValid || Dead || Downed) return;
        Health = MaxHealthNow;
    }

    // Host: restores health up to the maximum (Siphon Core)
    internal void HealBy(int amount)
    {
        if (!HasStateAuthority || Object == null || !Object.IsValid || Dead || Downed || amount <= 0) return;
        Health = Mathf.Min(MaxHealthNow, Health + amount);
    }

    // Host only. Falling off the map (or through a gap in it) kills, even during spawn protection.
    private void CheckFellOut()
    {
        if (Dead || manager == null || transform.position.y > manager.killHeight) return;
        ProtectionTimer = TickTimer.None;
        TakeDamage(maxHealth * 10, Owner, "Fell", false);
    }

    // Host only. Applies a hit and reports whether it killed. bulletDirection and hitOffset (where
    // the bullet hit, relative to this player's position) throw the ragdoll on a kill. Leave them out
    // for damage that isn't a bullet: the ragdoll is then knocked away from the attacker.
    // damageSource is where the damage came from, for the victim's damage direction marker, when that
    // isn't the attacker (a grenade's blast); left out, it's the attacker, and none for your own.
    // Local host sample, valid only for an uninterrupted full-health kill by one body and form.
    private Player balanceAttacker;
    private string balanceForm;
    private int balanceStart, balanceRemaining;
    internal float CleanKillSeconds { get; private set; } = -1f;

    public bool TakeDamage(int damage, PlayerRef attacker, string weaponName, bool headshot, Vector3 bulletDirection = default, Vector3 hitOffset = default, Vector3? damageSource = null)
    {
        return TakeDamage(damage, attacker, weaponName, headshot, bulletDirection, hitOffset, damageSource, null, null, null);
    }

    internal bool TakeDamage(int damage, PlayerRef attacker, string weaponName, bool headshot, Vector3 bulletDirection,
        Vector3 hitOffset, Vector3? damageSource, Vector3? shotAngles, Vector3? shotOrigin, KillReplayClip.Pose? shotVictim, Manager.LiveGrenade grenade = null)
    {
        return TakeDamageReported(damage, attacker, weaponName, headshot, bulletDirection, hitOffset,
            damageSource, shotAngles, shotOrigin, shotVictim, out _, out _, grenade);
    }

    // The legacy bool means killed, not hit. Keep it for existing callers, but report actual applied
    // damage and rejection separately to the authoritative weapon feedback and diagnostics.
    internal bool TakeDamageReported(int damage, PlayerRef attacker, string weaponName, bool headshot, Vector3 bulletDirection,
        Vector3 hitOffset, Vector3? damageSource, Vector3? shotAngles, Vector3? shotOrigin, KillReplayClip.Pose? shotVictim,
        out int appliedDamage, out string rejection, Manager.LiveGrenade grenade = null)
    {
        appliedDamage = 0;
        rejection = null;
        if (!HasStateAuthority || !Runner.IsForward) { rejection = "authority/tick"; return false; }
        if (Dead) { rejection = "dead"; return false; }
        if (IsProtected) { rejection = "spawn protection"; return false; }
        if (damage <= 0) { rejection = "zero damage"; return false; }
        if (manager != null && manager.IsCoop && attacker != Owner && attacker.IsRealPlayer)
        { rejection = "coop ally"; return false; }
        // All player damage paths share the authoritative team check, not just gun raycasts.
        if (manager != null && manager.IsTeamMode && attacker != Owner && attacker.IsRealPlayer &&
            !manager.AreEnemies(attacker.PlayerId, ActorId))
        { rejection = "same team"; return false; }
        if (Downed)
        {
            DownedTimer = TickTimer.CreateFromSeconds(Runner, Runner.DeltaTime);
            rejection = "downed";
            return false;
        }

        // In the range's lessons the target takes capshots and plasma blasts only; a snatch takes its cap like
        // anywhere else. In free practice every hit does what it does in a match.
        if (IsBot && manager != null && manager.RangeLessonActive && attacker == Runner.LocalPlayer && weaponName != Manager.SnatchWeaponName)
        {
            if (weaponName == Manager.PlasmaWeaponName)
            {
                // Before the drill's grenade step a blast doesn't count, so it can't spoil the step's setup
                if (!manager.RangeTakesPlasma)
                {
                    rejection = "range grenade drill";
                    return false;
                }
                manager.RangeGrenadeHit(damage >= Health);
            }
            else if (!headshot)
            {
                manager.RangeBodyHit();
                rejection = "range body drill";
                return false;
            }
            else damage = maxHealth;
        }
        RegenDelayTimer = TickTimer.CreateFromSeconds(Runner, regenDelay * StationRules.RegenDelayScale(Mods));
        RegenBuffer = 0f;
        appliedDamage = Mathf.Min(Health, damage);
        HitFrom = HitDirection.Pack(damageSource.HasValue ? damageSource.Value - transform.position : -bulletDirection);
        Health = Mathf.Max(0, Health - damage);
        manager?.RecordPvPDamage(Owner, attacker, appliedDamage);
        if (IsBot && manager != null && manager.FreeRange && attacker == Runner.LocalPlayer)
            manager.RangeTargetHit(weaponName, appliedDamage, Health, maxHealth, headshot);

        Player attackerPlayer = FindPlayer(attacker);
        if (manager != null && manager.RecordsWeaponBalance)
        {
            int before = Health + appliedDamage;
            if (before == MaxHealthNow)
            {
                balanceAttacker = attackerPlayer;
                balanceForm = weaponName;
                balanceStart = Runner.Tick.Raw;
            }
            else if (before != balanceRemaining || balanceAttacker != attackerPlayer || balanceForm != weaponName)
                balanceAttacker = null;
            balanceRemaining = Health;
            CleanKillSeconds = Health == 0 && balanceAttacker != null ? (Runner.Tick.Raw - balanceStart) * Runner.DeltaTime : -1f;
        }
        // Bots have no screen to flash; they turn to face whoever hit them instead
        if (IsBot) { if (brain != null) brain.OnDamaged(attackerPlayer); }
        else
        {
            bool fromOther = attackerPlayer != null && attackerPlayer != this;
            bool pvp = manager != null && !manager.IsCoop && !manager.InRange;
            Vector3 from = damageSource ?? (pvp && fromOther && shotOrigin.HasValue ? shotOrigin.Value :
                fromOther ? attackerPlayer.transform.position : transform.position);
            RPC_Damaged((float)(pvp ? appliedDamage : damage) / MaxHealthNow, from, damageSource.HasValue || fromOther);
        }

        if (Health > 0) return false;

        // Emergency Repair: once per wave, a lethal hit leaves the drone standing
        if (manager != null && manager.CoopCombatActive && !bleedingOut && !RepairUsed
            && CoopRules.Level(Upgrades, CoopUpgrade.EmergencyRepair) > 0)
        {
            RepairUsed = true;
            Health = Mathf.Max(1, Mathf.RoundToInt(MaxHealthNow * CoopRules.EmergencyRepairHealth));
            manager.EmergencyRepaired(Owner);
            return false;
        }

        // Downed only if someone could bring it back: a teammate still up, or the solo self-revive.
        // Otherwise it's simply eliminated.
        if (manager != null && manager.CoopCombatActive && !bleedingOut && CanBeRevived())
        {
            Downed = true;
            DownedTimer = TickTimer.CreateFromSeconds(Runner, BleedOutSecondsNow);
            ReviveProgress = 0f;
            ReviveTargetActor = -1;
            Sliding = false;
            SlideTimer = TickTimer.None;
            Crouched = false;
            SetControllerShape(false);
            SetHitboxes(false);
            Velocity = new Vector3(0f, Velocity.y, 0f);
            manager.PlayerDowned(Owner);
            return false;
        }

        // Dead from now (no more damage, no more moving), but the body is only removed, and the kill
        // counted, on the next tick (FinishDeath), so a shot this player fires in this same tick still
        // happens: a trade, whichever of the two the host simulated first
        Dead = true;
        DeathTick = Runner.Tick.Raw;
        if (manager != null && attacker != Owner && shotOrigin.HasValue && !damageSource.HasValue)
            manager.RecordAwardRange(attacker, Vector3.Distance(shotOrigin.Value, transform.position + hitOffset));

        // Thrown along the killing bullet's path, from the spot it hit. Without a bullet: away from the
        // killer, or backwards for a fall or a suicide.
        Vector3 hitDirection = bulletDirection;
        if (hitDirection == Vector3.zero)
        {
            hitDirection = -transform.forward;
            if (attackerPlayer != null && attackerPlayer != this)
            {
                hitDirection = transform.position - attackerPlayer.transform.position;
                hitDirection.y = 0f;
            }
        }
        if (hitOffset == Vector3.zero) hitOffset = Vector3.up * (headshot ? 0.75f : 0.3f);
        // Harder hits throw the body further: about 3 m/s for a machine gun bullet, 6 m/s for a sniper round
        float knockback = 2f + 4f * Mathf.Clamp01(damage / 800f);

        death = new PendingDeath
        {
            attacker = attacker, weaponName = weaponName, headshot = headshot,
            direction = hitDirection, offset = hitOffset, knockback = knockback,
        };
        var history = grenade?.shooterHistory ?? attackerPlayer?.ReplayHistory;
        int shooterActor = grenade != null ? grenade.ownerActor : attackerPlayer != null ? attackerPlayer.ActorId : -1;
        death.killerActor = shooterActor;
        // Grabs have no shot: the replay plays the grab (KillReplayClip.Grabbed)
        bool snatched = weaponName == Manager.SnatchWeaponName, shoved = weaponName == Manager.ShoveWeaponName;
        if (Runner.IsForward && manager != null && !manager.IsCoop && !manager.InRange && !manager.Ending && history != null && shooterActor != ActorId)
        {
            Vector3 impact = damageSource ?? (transform.position + hitOffset);
            death.attackerHistory = history;
            bool sameBody = attackerPlayer != null && (grenade == null || (int)attackerPlayer.Object.Id.Raw == grenade.body);
            var shooterPose = sameBody ? attackerPlayer.ReplayPose : history.At(DeathTick, grenade.releasePose);
            death.replay = KillReplayClip.Capture(shooterActor, history, shooterPose, this, DeathTick, impact, shotAngles, shotOrigin, damageSource.HasValue, headshot, shotVictim);
            if (grenade != null)
            {
                death.replay.GrenadePath = grenade.Flight();
                grenade.CopyStickInterval(death.replay, DeathTick);
            }
            death.replay.SetDeathLaunch(Velocity, hitDirection, hitOffset, knockback);
            // Ownership changes in FinishDeath; capture the worn objective at the lethal tick.
            if (manager.IsGoldenCarrier(ActorId)) death.replay.DeathFlags |= KillReplayClip.GoldenVictimFlag;
            if (snatched) death.replay.DeathFlags |= KillReplayClip.SnatchFlag;
            if (shoved) death.replay.DeathFlags |= KillReplayClip.ShoveFlag;
            if ((snatched || shoved) && manager.GunGameUnarmed(shooterActor)) death.replay.DeathFlags |= KillReplayClip.UnarmedFlag;
        }
        return true;
    }

    // The host finishes deaths next tick in object order. Only the last member
    // settles the trigger bonus. Match finalization waits for all groups.
    internal sealed class CollateralShot
    {
        public readonly byte result;
        public int remaining;
        public CollateralShot(int kills, int caps)
        {
            result = (byte)((kills << 2) | caps);
            remaining = kills;
        }
    }

    internal void MarkCollateral(CollateralShot shot)
    {
        if (!HasStateAuthority || !Runner.IsForward || !IsDead || DeathTick != Runner.Tick.Raw) return;
        death.shot = shot;
        if (death.replay != null)
            death.replay.DeathFlags |= ShotRules.CollateralTier(shot.result >> 2, shot.result & 3) << 6;
    }

    internal bool PendingCollateral => death.shot != null && IsDead;

    private struct PendingDeath
    {
        public PlayerRef attacker;
        public string weaponName;
        public bool headshot;
        public Vector3 direction, offset;
        public float knockback;
        public KillReplayClip replay;
        public CollateralShot shot;
        public KillReplayClip.History attackerHistory;
        public int killerActor;
        public bool duelCaptured;
        public int remainingHp, damageDealt;
    }

    // Host only, while dead and not yet removed: for other kill replays showing this body (Manager.AddReplayExtras)
    internal int ReplayDeathTick => DeathTick;
    internal int ReplayKillerActor => death.killerActor;
    internal bool ReplayDeathHeadshot => death.headshot;
    internal Vector3 ReplayDeathPush => death.direction.normalized * death.knockback;
    private PendingDeath death;
    private bool deathFinished;

    // Host only, the tick after the kill: the ragdoll, the dropped cap, the kill feed and score, and the
    // body removed. The body hasn't moved since (a dead body isn't simulated).
    private void FinishDeath()
    {
        if (deathFinished) return;
        deathFinished = true;

        if (manager != null)
        {
            // Freeze every death from the same simulation tick before any body despawns
            // or its damage ledger is consumed. A trade must show both opponents at 0 HP.
            if (!death.duelCaptured && !manager.IsCoop && !manager.InRange)
            {
                foreach (Player fallen in All)
                {
                    if (fallen == null || !fallen.IsDead || fallen.Runner != Runner || fallen.DeathTick != DeathTick ||
                        fallen.death.duelCaptured) continue;
                    PlayerRef killer = fallen.death.attacker;
                    Player opponent = killer.IsRealPlayer && killer != fallen.Owner ? FindPlayer(killer) : null;
                    fallen.death.remainingHp = opponent != null ? opponent.currentHealth : -1;
                    fallen.death.damageDealt = opponent != null ? manager.RecentDuelDamage(killer, fallen.Owner) : 0;
                    fallen.death.duelCaptured = true;
                }
            }
            Vector3 ground = GroundPosition();
            bool goldenVictim = manager.IsGoldenCarrier(ActorId);
            int hatAtDeath = WornHat();
            manager.ObjectiveCarrierKilled(Owner, death.attacker, death.weaponName, ground, transform.position, death.headshot, DeathTick);
            // In Cap Grab the cap leaves the body: knocked flying on a cap shot, gone otherwise
            bool lessonCap = manager.NeedsTutorialPickup && IsBot && death.headshot && death.attacker == Runner.LocalPlayer;
            bool capDrops = manager.CapDrops(ground, death.headshot, lessonCap);
            int launchSeed = unchecked(DeathTick * 397 ^ ActorId) & 0xffff;
            death.replay?.SetLaunchPose(transform.position, transform.eulerAngles.y, launchSeed);
            // A snatched cap goes to the snatcher's hand: it leaves the body as the hand reaches it
            bool snatched = death.weaponName == Manager.SnatchWeaponName;
            manager.SpawnRagdoll(transform.position, transform.rotation, Velocity, death.direction.normalized, death.offset, death.knockback, death.headshot, ActorId, launchSeed, capDrops || (goldenVictim && !snatched), snatched && !capDrops, hatAtDeath);
            int droppedCap = 0;
            if (capDrops)
            {
                Vector3 landing = manager.DropCap(ground, ActorId, transform.position + Vector3.up * HeadHeight, death.direction, lessonCap, death.attacker, out droppedCap, DeathTick);
                manager.TrackRangeLessonCap(droppedCap);
                manager.TrackBalanceDrop(droppedCap, death.weaponName, death.attacker);
                manager.ShowPracticeCapTip(death.attacker);
                death.replay?.SetCapLanding(landing);
            }
            if (goldenVictim && manager.TryGoldenReplayDrop(out Vector3 goldenLanding)) death.replay?.SetCapLanding(goldenLanding);
            // Capture after the killing tick so a trade includes the victim’s return shot.
            death.replay?.CaptureShots(death.attackerHistory, ReplayHistory, DeathTick);
            // Other drones the killer hit or killed just before, then this one for later replays
            if (death.replay != null)
            {
                manager.AddReplayExtras(death.replay, death.attackerHistory, DeathTick);
                manager.CaptureReplayPickups(death.replay, DeathTick, droppedCap > 0 ? droppedCap : goldenVictim ? -100 : int.MinValue);
            }
            manager.RememberReplayDeath(ActorId, death.killerActor, DeathTick, ReplayHistory, ReplayPose, death.headshot, ReplayDeathPush, goldenVictim);
            manager.RememberCapReplay(droppedCap, death.replay);
            manager.NoteSpawnDeath(transform.position);
            byte collateral = death.shot == null ? (byte)0 :
                --death.shot.remaining == 0 ? death.shot.result : byte.MaxValue;
            death.shot = null; // PlayerKilled credits this victim before checking the finish barrier.
            manager.PlayerKilled(Owner, death.attacker, death.weaponName, death.headshot, death.replay,
                death.duelCaptured ? death.remainingHp : -1, death.damageDealt, collateral);
        }

        Runner.Despawn(Object);
    }

    // On the victim's own game: screen flash, direction to the attacker and a small flinch
    [Rpc(RpcSources.StateAuthority, RpcTargets.InputAuthority)]
    private void RPC_Damaged(float fraction, Vector3 attackerPosition, NetworkBool hasAttacker)
    {
        FeedbackUI.Damaged(fraction, hasAttacker ? attackerPosition : (Vector3?)null, transform,
            manager != null && !manager.IsCoop && !manager.InRange);
        if (look != null) look.AddRecoil(Random.Range(0.5f, 1.5f), Random.Range(-1f, 1f));
    }

    private void RegenerateHealth()
    {
        if (Health >= MaxHealthNow || !RegenDelayTimer.ExpiredOrNotRunning(Runner)) return;

        float buffer = RegenBuffer + regenPerSecond * Runner.DeltaTime;
        int amount = (int)buffer;
        RegenBuffer = buffer - amount;
        if (amount > 0)
        {
            Health = Mathf.Min(MaxHealthNow, Health + amount);
            if (Health >= MaxHealthNow && HasStateAuthority && Runner.IsForward) manager?.ClearPvPDamage(Owner);
        }
    }

    // Host only: a shove (SnatchRules) knocks the body away; its owner's prediction is corrected to it
    public void Push(Vector3 velocity)
    {
        if (!HasStateAuthority || Object == null || !Object.IsValid || Dead) return;
        Velocity += velocity;
    }

    public void EndSpawnProtection()
    {
        if (Object == null || !Object.IsValid || !ProtectionTimer.IsRunning) return;
        ProtectionTimer = TickTimer.None;
    }
}

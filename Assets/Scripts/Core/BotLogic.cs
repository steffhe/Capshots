using UnityEngine;

// The parts of the bots' thinking that don't need a match running: how many bots to fill a room
// with, which gun form suits a distance, and the aiming and steering maths, plus a bot's callsign,
// shown level and chat lines (Manager.Bots, Manager.BotChat). BotBrain uses these every tick on the
// host; they're kept here so the EditMode tests can check them.
public static class BotLogic
{
    #region Skill

    // How a bot plays at Normal, the default. Easy and Hard (Skill below) are tuned from these.
    // Seconds between first seeing an enemy and the first shot
    public const float ReactionTimeMin = 0.55f;
    public const float ReactionTimeMax = 0.9f;
    // How fast a bot can turn, in degrees a second, and how quickly it closes in on where it wants to look
    public const float MaxTurnSpeed = 400f;
    public const float AimSharpness = 6f;
    // Aim error in degrees: large on first sight, settling to the smaller value the longer the bot
    // keeps its aim on the same target. Bots fire where they aim, error included, so it's what makes them miss.
    public const float AimErrorStart = 7f;
    public const float AimErrorSettled = 2.2f;
    public const float AimSettleTime = 2f;
    // How far a bot notices enemies: anywhere within close range, and ahead of it up to max range
    public const float NoticeRange = 10f;
    public const float SightRange = 110f;
    public const float SightHalfAngle = 75f;

    // The bot difficulty setting ("botskill" room property)
    public const int Easy = 0, Normal = 1, Hard = 2;
    public static readonly string[] SkillNames = { "EASY", "NORMAL", "HARD" };

    // Everything that differs between difficulties
    public struct Skill
    {
        public float reactionMin, reactionMax;
        public float turnSpeed, aimSharpness;
        public float aimErrorStart, aimErrorSettled, aimSettleTime;
        public float sightRange;
        public float maneuverIntervalScale;
        // Whether it backs off to heal when hurt (Hard and Normal)
        public bool tactical;
        // How often it goes for the head (a cap shot) rather than the body, 0 to 1
        public float headAim;
    }

    // How often a bot aims at the head: more where only cap shots drop caps (Cap Grab modes)
    public static float HeadAimChance(Skill skill, bool capshotsDropCaps) => Mathf.Clamp01(skill.headAim + (capshotsDropCaps ? 0.3f : 0f));

    public static Skill SkillFor(int difficulty)
    {
        switch (difficulty)
        {
            case Easy:
                return new Skill
                {
                    reactionMin = 0.85f, reactionMax = 1.35f, turnSpeed = 240f, aimSharpness = 3.5f,
                    aimErrorStart = 11f, aimErrorSettled = 4.5f, aimSettleTime = 3.5f, sightRange = 50f,
                    tactical = false, maneuverIntervalScale = 1.8f, headAim = 0.05f,
                };
            case Hard:
                return new Skill
                {
                    reactionMin = 0.35f, reactionMax = 0.6f, turnSpeed = 560f, aimSharpness = 9f,
                    aimErrorStart = 4.5f, aimErrorSettled = 1.2f, aimSettleTime = 1.5f, sightRange = SightRange,
                    tactical = true, maneuverIntervalScale = 0.85f, headAim = 0.3f,
                };
            default:
                return new Skill
                {
                    reactionMin = ReactionTimeMin, reactionMax = ReactionTimeMax, turnSpeed = MaxTurnSpeed, aimSharpness = AimSharpness,
                    aimErrorStart = AimErrorStart, aimErrorSettled = AimErrorSettled, aimSettleTime = AimSettleTime, sightRange = 80f,
                    tactical = true, maneuverIntervalScale = 1.25f, headAim = 0.15f,
                };
        }
    }

    // Outbreak squadmates (Normal or Hard, by the run's difficulty): sharper than the competitive bots,
    // as these fight on the players' side
    public static Skill SquadmateSkill(int difficulty)
    {
        if (difficulty == Hard)
        {
            return new Skill
            {
                reactionMin = 0.2f, reactionMax = 0.38f, turnSpeed = 720f, aimSharpness = 13f,
                aimErrorStart = 3f, aimErrorSettled = 0.7f, aimSettleTime = 1f, sightRange = SightRange,
                tactical = true, maneuverIntervalScale = 0.75f, headAim = 0.5f,
            };
        }
        return new Skill
        {
            reactionMin = 0.35f, reactionMax = 0.65f, turnSpeed = 540f, aimSharpness = 9f,
            aimErrorStart = 5f, aimErrorSettled = 1.4f, aimSettleTime = 1.5f, sightRange = SightRange,
            tactical = true, maneuverIntervalScale = 1f, headAim = 0.25f,
        };
    }

    #endregion

    #region Personality

    // How a bot likes to fight, on top of its skill. Each bot in a room has one, so a bot match is a
    // mix: Balanced is the all-rounder the bots were before; a Rusher closes in with the shotgun and
    // never backs off; a Sniper keeps its distance with the scoped form and holds its ground; a
    // Grenadier throws plasma grenades more often and from further away.
    public enum Personality { Balanced = 0, Rusher = 1, Sniper = 2, Grenadier = 3 }
    public static readonly string[] PersonalityNames = { "BALANCED", "RUSHER", "SNIPER", "GRENADIER" };

    public struct Style
    {
        // Gun choice: shotgun closer than this, the scoped form further than this
        public float shotgunRange, sniperRange;
        // Its preferred distance to the target, as a share of the gun's usual one
        public float distanceScale;
        // Whether it ever backs off to heal (tactical skill levels only)
        public bool retreats;
        // Seconds between grenades, and the distances it throws them at
        public float grenadeIntervalMin, grenadeIntervalMax, grenadeMinRange, grenadeMaxRange;
    }

    // Bots take the personalities in turn, by their slot in the room, so even two bots differ
    public static Personality PersonalityFor(int botSlot)
    {
        int count = PersonalityNames.Length;
        return (Personality)(((botSlot % count) + count) % count);
    }

    public static Style StyleFor(Personality personality)
    {
        Style style = new Style
        {
            shotgunRange = ShotgunRange, sniperRange = SniperRange, distanceScale = 1f, retreats = true,
            grenadeIntervalMin = 8f, grenadeIntervalMax = 14f, grenadeMinRange = 5f, grenadeMaxRange = 14f,
        };
        switch (personality)
        {
            case Personality.Rusher:
                // Further out than the others, but not so far the shotgun's spread wastes the blast
                // (rushers commit slightly earlier to close the remaining distance).
                style.shotgunRange = 11.5f;
                style.sniperRange = float.MaxValue;
                style.distanceScale = 0.5f;
                style.retreats = false;
                style.grenadeIntervalMin = 15f;
                style.grenadeIntervalMax = 25f;
                break;
            case Personality.Sniper:
                style.shotgunRange = 4f;
                style.sniperRange = 15f;
                style.distanceScale = 1.5f;
                break;
            case Personality.Grenadier:
                style.grenadeIntervalMin = 4f;
                style.grenadeIntervalMax = 7f;
                style.grenadeMinRange = 4f;
                style.grenadeMaxRange = 20f;
                break;
        }
        return style;
    }

    #endregion

    #region Room filling

    // How many bots a room should have: the host's setting, but never more than the room has space
    // for alongside the people in it. People always get the space: bots leave as they join.
    public static int DesiredBotCount(int botSetting, int humans, int maxPlayers)
    {
        if (botSetting <= 0 || maxPlayers <= 0) return 0;
        return Mathf.Clamp(maxPlayers - humans, 0, botSetting);
    }

    // Callsigns that read like people's, still marked BOT so nobody is misled
    private static readonly string[] Names =
    {
        "Anna", "Emma", "Roy", "Tina", "Nancy", "Runar", "Elin", "Linea",
        "Peder", "Håvard", "Solveig", "Asbjørn", "Kine", "Ruben", "Julia", "Martha",
        "Elen", "Ståle", "Erling", "Sten", "Veli", "Philip", "Erlend",
    };

    public static int BotNameCount => Names.Length;

    // A name for the nth bot added to a match, the list read from start (Manager picks a random
    // start each match); a number is added only once every name is taken
    public static string BotName(int n, int start = 0)
    {
        if (n < 0) n = -n;
        string name = Names[((n + start) % Names.Length + Names.Length) % Names.Length];
        int round = n / Names.Length;
        return "BOT " + name + (round > 0 ? " " + (round + 1) : "");
    }

    // The highest level a bot shows (Hard's top), so the highest any bot's looks unlock at
    public const int MaxBotLevel = 25;

    // The level a bot shows on the scoreboard, from its skill (roll 0-1): Easy 2-8, Normal 5-15, Hard 10-25
    public static int BotLevel(int skill, float roll)
    {
        int low = skill <= Easy ? 2 : skill >= Hard ? 10 : 5;
        int high = skill <= Easy ? 8 : skill >= Hard ? MaxBotLevel : 15;
        return low + Mathf.Clamp(Mathf.FloorToInt(Mathf.Clamp01(roll) * (high - low + 1)), 0, high - low);
    }

    // What a bot wears: a hat, face, gun finish and drone skin from those a player of its level has
    // unlocked by levelling (never an exclusive one), each picked by its own roll (0-1)
    public static void BotLook(int level, float hatRoll, float faceRoll, float finishRoll, float skinRoll,
        out int hat, out int face, out int finish, out int skin)
    {
        hat = UnlockedPick(Hats.Count, Hats.UnlockLevel, level, hatRoll);
        face = UnlockedPick(Faces.Count, Faces.UnlockLevel, level, faceRoll);
        finish = UnlockedPick(GunFinishes.Count, GunFinishes.UnlockLevel, level, finishRoll);
        skin = UnlockedPick(DroneSkins.Count, DroneSkins.UnlockLevel, level, skinRoll);
    }

    // One of the ids unlocked at this level, each as likely as the next; 0 (always unlocked) if none
    private static int UnlockedPick(int count, System.Func<int, int> unlockLevel, int level, float roll)
    {
        int unlocked = 0;
        for (int id = 0; id < count; id++)
            if (unlockLevel(id) <= level) unlocked++;
        int pick = Mathf.Min(Mathf.FloorToInt(Mathf.Clamp01(roll) * unlocked), unlocked - 1);
        for (int id = 0; id < count; id++)
            if (unlockLevel(id) <= level && pick-- == 0) return id;
        return 0;
    }

    // Fill bots shown in the lobby hangar (seed > 0, chosen by the lobby host) are the ones the match
    // then adds: callsigns read from this start, and the nth bot's looks and level from the same seed.
    public static int LobbyBotNameStart(int seed) => (seed & int.MaxValue) % Names.Length;

    public static void LobbyBotLook(int seed, int n, int skill, out int hat, out int face, out int finish, out int skin, out int level)
    {
        level = BotLevel(skill, LobbyBotRoll(seed, n, 3));
        BotLook(level, LobbyBotRoll(seed, n, 1), LobbyBotRoll(seed, n, 2), LobbyBotRoll(seed, n, 4), LobbyBotRoll(seed, n, 5),
            out hat, out face, out finish, out skin);
    }

    private static float LobbyBotRoll(int seed, int n, int salt) => (LobbyBotHash(seed, n, salt) % 1000u) / 1000f;

    private static uint LobbyBotHash(int seed, int n, int salt)
    {
        unchecked
        {
            uint h = (uint)seed * 0x9E3779B1u ^ (uint)n * 0x85EBCA77u ^ (uint)salt * 0xC2B2AE3Du;
            h ^= h >> 15;
            h *= 0x2C1B3C6Du;
            h ^= h >> 12;
            h *= 0x297A2D39u;
            h ^= h >> 15;
            return h;
        }
    }

    #endregion

    #region Chat

    // Moments a bot may say something in chat (Manager.BotChat, host only)
    public enum ChatMoment { MatchStart = 0, MatchEnd = 1, WasCapshot = 2, LandedCapshot = 3 }

    private static readonly string[][] ChatLines =
    {
        new[] { "glhf", "gl hf", "let's go", "good luck all", "hi :)" },
        new[] { "gg", "gg wp", "ggs", "good games", "gg, again?" },
        new[] { "nice shot", "wow", "how?!", "my cap :(", "ouch", "ok that was clean" },
        new[] { "cap secured", "got it", "sorry!", "heads up :)", "nice cap" },
    };

    // How likely one bot is to say something at this moment
    public static float ChatChance(ChatMoment moment) => moment switch
    {
        ChatMoment.MatchStart => .5f,
        ChatMoment.MatchEnd => .8f,
        ChatMoment.WasCapshot => .2f,
        _ => .12f,
    };

    public static string ChatLine(ChatMoment moment, int pick)
    {
        string[] lines = ChatLines[(int)moment];
        return lines[((pick % lines.Length) + lines.Length) % lines.Length];
    }

    #endregion

    #region Gun forms

    // Distances (metres) where a bot changes from the shotgun, and to the sniper
    public const float ShotgunRange = 9.5f;
    public const float SniperRange = 40f;
    // From here out the pistol out-kills the machine gun (the machine gun's damage falls off from 12 m
    // to 30% by 30 m), so a bot takes the pistol until its sniper range
    public const float PistolRange = 18f;

    // Keep the current form near the boundary. A rusher commits earlier than
    // a balanced pilot, while a sniper still reserves it for emergencies.
    public static float CloseFormRange(float preferred, bool held)
        => held ? preferred : preferred * .8f;

    // Additional settling time for a newly acquired close target. Retain skill
    // differences while giving a pilot crossing the sights a moment to react.
    public static float CloseSettle(float metres, float reactionMin)
        => Mathf.Lerp(.045f, .11f, Mathf.InverseLerp(.35f, .85f, reactionMin)) *
            Mathf.InverseLerp(10f, 3f, metres);

    // The loadout index of the form a bot wants at this distance to its target: shotgun up close,
    // the scoped form far away, the pistol (an ordinary form) in the middle distance, otherwise an
    // automatic one (or failing that the first ordinary form).
    // distance < 0 means no target: the all-round form.
    public static int ChooseGun(Gun[] loadout, float distance)
    {
        return ChooseGun(loadout, distance, ShotgunRange, SniperRange);
    }

    // The same, with a personality's own ranges for the shotgun and the scoped form
    public static int ChooseGun(Gun[] loadout, float distance, float shotgunRange, float sniperRange)
        => ChooseGun(loadout, distance, shotgunRange, sniperRange, PistolRange);

    // Keep the current form across small oscillations around a boundary. Only
    // lower the sniper exit threshold, so a rusher's disabled scope stays disabled.
    public static int CombatForm(Gun[] loadout, Gun held, float distance, Style style)
    {
        float close = CloseFormRange(style.shotgunRange, held != null && held.pellets > 1);
        float scope = style.sniperRange;
        float pistol = PistolRange;
        if (held != null)
        {
            if (held.scopeFov > 0f) scope *= .9f;
            else if (held.burst == 1) pistol += 1f;
            else if (held.pellets <= 1) pistol -= 1.5f;
        }
        return ChooseGun(loadout, distance, close, scope, pistol);
    }

    // Hold the form briefly after losing sight. Combat switches also commit for the morph and a reaction window.
    public const float LostSightHold = .85f;
    public static float FormCommitment(Skill skill) => .8f + skill.reactionMin;

    // Use short trigger holds near the limit of the automatic form.
    public const float BurstRange = 14f;
    public static float BurstDuration(Gun gun, Skill skill) => gun.fireRate * (skill.tactical ? 7 : 5);
    public static float BurstPause(Skill skill) => .08f + .2f * skill.reactionMin;

    // A scoped pilot needs a settled lens even in the sniper personality's
    // shorter range band. Other forms can fire while raising the sights.
    public static bool WantsSights(Gun gun, float metres, Skill skill)
    {
        if (gun == null || gun.pellets > 1) return false;
        if (gun.scopeFov > 0f) return metres >= 13f;
        return skill.tactical && metres >= (gun.burst == 1 ? BurstRange : 18f);
    }

    private static int ChooseGun(Gun[] loadout, float distance, float shotgunRange, float sniperRange, float pistolRange)
    {
        if (loadout == null || loadout.Length == 0) return 0;

        int shotgun = -1, sniper = -1, automatic = -1, plain = -1;
        for (int i = 0; i < loadout.Length; i++)
        {
            Gun gun = loadout[i];
            if (gun == null) continue;
            if (gun.pellets > 1) { if (shotgun < 0) shotgun = i; }
            else if (gun.scopeFov > 0f) { if (sniper < 0) sniper = i; }
            else if (gun.burst == 1) { if (automatic < 0) automatic = i; }
            else if (plain < 0) plain = i;
        }

        int allRound = automatic >= 0 ? automatic : plain >= 0 ? plain : 0;
        if (distance < 0f) return allRound;
        if (distance < shotgunRange && shotgun >= 0) return shotgun;
        if (distance > sniperRange && sniper >= 0) return sniper;
        if (distance >= pistolRange && plain >= 0) return plain;
        return allRound;
    }

    #endregion

    #region Aiming and steering

    // Yaw and pitch (degrees, the way PlayerInputData has them: positive pitch looks up) to look
    // from one point at another
    public static Vector2 LookAngles(Vector3 from, Vector3 to)
    {
        Vector3 d = to - from;
        float flat = new Vector2(d.x, d.z).magnitude;
        float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        float pitch = Mathf.Atan2(d.y, flat) * Mathf.Rad2Deg;
        return new Vector2(yaw, pitch);
    }

    // Turns smoothly from the current angle towards the wanted one: quickly when far off, easing in
    // when close, never faster than MaxTurnSpeed. Works across the -180/180 wrap.
    public static float TurnTowards(float current, float target, float deltaTime)
    {
        return TurnTowards(current, target, deltaTime, MaxTurnSpeed, AimSharpness);
    }

    public static float TurnTowards(float current, float target, float deltaTime, float maxTurnSpeed, float sharpness)
    {
        float difference = Mathf.DeltaAngle(current, target);
        float step = difference * (1f - Mathf.Exp(-sharpness * deltaTime));
        float maxStep = maxTurnSpeed * deltaTime;
        step = Mathf.Clamp(step, -maxStep, maxStep);
        // Snap the last tiny bit, so the bot can actually settle on its target
        if (Mathf.Abs(difference) < 0.05f) step = difference;
        return current + step;
    }

    // The aim error, in degrees, after keeping aim on one target for this many seconds
    public static float AimError(float trackingTime)
    {
        return AimError(trackingTime, SkillFor(Normal));
    }

    public static float AimError(float trackingTime, Skill skill)
    {
        return Mathf.Lerp(skill.aimErrorStart, skill.aimErrorSettled, Mathf.Clamp01(trackingTime / skill.aimSettleTime));
    }

    // Whether the gun points close enough to the target to be worth firing: within the target's own
    // size (about half a metre either side) or within a couple of degrees, whichever is wider
    public static bool OnTarget(float yawError, float pitchError, float distance)
    {
        float size = distance > 0.1f ? Mathf.Atan2(0.5f, distance) * Mathf.Rad2Deg : 90f;
        float tolerance = Mathf.Max(size, 2f);
        return Mathf.Abs(yawError) <= tolerance && Mathf.Abs(pitchError) <= tolerance;
    }

    // The movement input (x = strafe right, y = forward, as PlayerInputData.Move) that walks a body
    // facing 'yaw' in the world direction given. Only the horizontal part of the direction counts.
    public static Vector2 MoveInput(float yaw, Vector3 worldDirection)
    {
        Vector3 flat = new Vector3(worldDirection.x, 0f, worldDirection.z);
        if (flat.sqrMagnitude < 0.0001f) return Vector2.zero;
        Vector3 local = Quaternion.Euler(0f, -yaw, 0f) * flat.normalized;
        return new Vector2(local.x, local.z);
    }

    #endregion
}

// Types shared by the match code.

using Fusion;

// One player's entry on the scoreboard: a local copy of the host's networked PlayerStats,
// rebuilt whenever the host changes them.
public class PlayerInfo
{
    public ProfileData profile;
    // PlayerRef.PlayerId of the player this entry belongs to
    public int actor;
    public short kills;
    public short deaths;
    public byte team;
    // The hat they wear (see Hats)
    public int hat;
    // The face on their drone's screen (see Faces)
    public int face;
    public int gunFinish;
    // Their drone skin (see DroneSkins)
    public int droneSkin;
    // Their hands (see HandStyles)
    public int handStyle;
    // Round trip time in milliseconds, measured by the host. -1 if not known yet.
    public int ping = -1;
    // Ready to start, in a lobby room's warmup (Manager.Lobby.cs)
    public bool ready;
    // Cap shot kills this match (PlayerStats.Capshots)
    public short capshots;
    // The per-mode scoreboard counts (PlayerStats.Snatches and on)
    public short snatches, denies, captures, zoneSeconds, assists;
    // Outbreak run progression (PlayerStats.Scrap and on)
    public int scrap;
    public long upgrades;
    public short upgradeWave;
    public byte freePicks;
    public short rerolls;
    public short revives, downs;
    public int scrapEarned;
    public int mods;
    public int damageDealt, scrapSpent, doorScrap;
    public AwardTelemetry awardTelemetry;

    public PlayerInfo (ProfileData p, int a, short k, short d)
    {
        this.profile = p;
        this.actor = a;
        this.kills = k;
        this.deaths = d;
    }
}

// What the host keeps for each player in the match. Fusion syncs it to everyone (Manager.Stats).
public struct PlayerStats : INetworkStruct
{
    public NetworkString<_32> Username;
    public int Level;
    public short Kills;
    public short Deaths;
    public byte Team;
    public short Ping;
    // The hat they wear (see Hats)
    public byte Hat;
    // The face on their drone's screen (see Faces)
    public byte Face;
    public byte GunFinish;
    // Their drone skin (see DroneSkins)
    public byte DroneSkin;
    // Their hands (see HandStyles)
    public byte HandStyle;
    // Ready to start, in a lobby room's warmup (Manager.Lobby.cs)
    public NetworkBool Ready;
    // Cap shot kills this match, counted by the host (Manager.PlayerKilled), for the scoreboard
    public short Capshots;
    // Per-mode scoreboard counts this match, by the host (Manager.ModeStats.cs): caps snatched from
    // behind, caps denied (taken back), Domination points captured and whole seconds spent on a point
    public short Snatches;
    public short Denies;
    public short Captures;
    public short ZoneSeconds;
    public short Assists;
    // Outbreak, by the host (Manager.CoopUpgrades.cs): scrap to spend, the run's upgrades (CoopRules,
    // two bits each), the wave whose preparation the paid pick was made in, free picks from bosses and
    // this preparation's card rerolls (CoopRules.RerollsThisWave)
    public int Scrap;
    public long Upgrades;
    public short UpgradeWave;
    public byte FreePicks;
    public short Rerolls;
    // Outbreak, for the scoreboard and co-op awards: teammates revived, times downed, all scrap earned
    public short Revives;
    public short Downs;
    public int ScrapEarned;
    // Outbreak, by the host (Manager.CoopStations.cs): the drone modification stations' and Weapon
    // Overcharger's levels (StationRules, four bits each)
    public int Mods;
    // Transient per-preparation readiness; reset on new waves and host migration.
    public NetworkBool CoopReady;
    public int DamageDealt, ScrapSpent, DoorScrap;
    public AwardTelemetry AwardTelemetry;
}

// Host-written counters; no local summary or client-reported award statistics.
public struct AwardTelemetry : INetworkStruct
{
    public int Eliminations, GrenadeKills, BestStreak, BestMultiKill, Paybacks, FirstBlood;
    public int Shots, Hits, LongestKillDecimeters, Shutdowns, CarrierStops, Returns, LongestHold, Sticks, WeaponMask, Grabs;
    public int Deficit, DeficitContribution, DeficitTeam;
}

// The match's game mode. (Not "GameMode", which is Fusion's host/client mode.)
public enum MatchMode
{
    FreeForAll = 0,
    TeamDeathmatch = 1,
    // A lethal capshot drops the victim's cap. Collect an enemy cap to score.
    CapGrab = 2,
    // Everyone climbs the same ladder of gun forms, two kills on each (Manager.GunGame.cs)
    GunGame = 3,
    // Cap Grab in teams: a teammate's cap picked up is denied (Manager.CapGrab.cs)
    TeamCapGrab = 4,
    // Teams hold capture points A, B and C for score (Manager.Domination.cs)
    Domination = 5,
    Outbreak = 6,
    GoldenCap = 7,
    CapHeist = 8
}

public enum CoopPhase : byte
{
    Inactive,
    Preparing,
    WaveActive,
    Victory,
    Defeat
}

public enum GameState
{
    Waiting = 0,
    Starting = 1,
    Playing = 2,
    Ending = 3,
    Deploying = 4
}

// Physics layers, matching Project Settings > Tags and Layers
public static class Layers
{
    public const int LocalPlayer = 6;
    // Other players' guns (and, before LocalGun existed, every gun). Bullets don't hit it.
    public const int Gun = 7;
    // Other players' bodies
    public const int RemotePlayer = 8;
    // The local player's own gun, drawn by the viewmodel camera on top of everything so it
    // never clips into walls. Bullets don't hit it either.
    public const int LocalGun = 9;
    // Fusion hitboxes (body and head) that shots are checked against with lag compensation.
    // Nothing else lives on this layer, so a shot's raycast can include it without hitting colliders.
    public const int Hitbox = 10;
    // Glass walls (the Office map): they block players but shots go through (Weapon.canBeShot
    // leaves this layer out), and they don't hide a spawn point from enemies.
    public const int Glass = 11;
    // Dead players' bodies (DeadPlayer): local physics, different on every machine, so players walk
    // through them and shots, ground checks and grenades ignore them
    public const int Ragdoll = 12;
    public const int ReplayGun = 13;
    // Off-screen renders of the Customize menu's hat icons (CosmeticIcons): nothing else is on it,
    // and only the icon camera and its light see it. Unnamed in the Tags and Layers settings.
    public const int IconRender = 14;
}

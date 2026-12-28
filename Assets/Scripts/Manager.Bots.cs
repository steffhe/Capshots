using System.Collections.Generic;
using UnityEngine;
using Fusion;

// Bots: computer players that fill a room up to the number the host chose when creating it. They
// make way for people: when someone joins a full room a bot leaves, and when someone leaves a bot
// takes their place. In Outbreak they're squadmates filling a squad's empty places (BotBrain.Outbreak).
// Bots run on the host only (BotBrain); everyone else sees them as ordinary players.
//
// A bot is a scoreboard entry and a body like anyone else's, under a made-up PlayerRef of its own
// (from BotRawBase up, far above any real player's), so kills, the kill feed, teams and spawning work
// for bots unchanged. Those ids are never handed to Fusion as a player: a bot's body has no input
// authority and carries its id in Player.BotId.
public partial class Manager
{
    // Raw PlayerRef values for bots start here. Real players get 1 to the room's size (16 at most).
    public const int BotRawBase = 101;
    // So a bot's actor id (PlayerRef.PlayerId, the raw value minus one) is at least this
    public const int BotActorBase = BotRawBase - 1;

    // How many bots the host asked for (the "bots" room setting)
    private int botSetting;
    // How well they play (the "botskill" room setting, BotLogic.Easy to Hard)
    public int BotSkill { get; private set; } = BotLogic.Normal;
    // Host only: the bots in the match, oldest first
    private readonly List<PlayerRef> bots = new List<PlayerRef>();
    private int botsAdded;
    // Where this match's bot callsigns start in BotLogic's list, so matches don't all open with the same names
    private int botNameStart = -1;
    // Host only: the lobby's fill-bot seed when this match was deployed from the hangar (0: none),
    // so the bots added first have the names, looks and levels the hangar showed
    private int lobbyBotSeed;

    public static bool IsBot(PlayerRef player) => player.RawEncoded >= BotRawBase;
    public static bool IsBotActor(int actor) => actor >= BotActorBase;

    // How many drones the room holds, bots included. An Outbreak squad is four at most, whatever the
    // session allows (a solo run's included).
    internal int RoomSize => IsCoop ? WaveRules.MaxSurvivors
        : Runner.IsSinglePlayer ? NetworkSession.PracticeRoomSize
        : Runner.SessionInfo.MaxPlayers > 0 ? Mathf.Min(Runner.SessionInfo.MaxPlayers, MaxPlayers) : MaxPlayers;

    // Host only: adds or removes bots until the room has as many as it should. joining: people about
    // to be added to the player list, to make room for.
    private void UpdateBots(int joining = 0)
    {
        if (!HasStateAuthority || State == GameState.Ending) return;

        int humans = joining;
        foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
        {
            if (!IsBot(entry.Key)) humans++;
        }

        int wanted = BotLogic.DesiredBotCount(botSetting, humans, RoomSize);

        while (bots.Count > wanted) RemoveBot(ChooseBotToRemove());
        while (bots.Count < wanted && Stats.Count + joining < MaxPlayers)
        {
            if (!AddBot()) break;
        }

        // Outbreak builds its own navigation mesh (Manager.Coop)
        if ((wanted > 0 || IsObjectiveCapMode) && !InRange && !IsCoop) BotNavigation.Build(spawnPoints);
    }

    private bool AddBot()
    {
        PlayerRef bot = PlayerRef.None;
        for (int slot = 0; slot < MaxPlayers; slot++)
        {
            PlayerRef candidate = PlayerRef.FromEncoded(BotRawBase + slot);
            if (!Stats.ContainsKey(candidate)) { bot = candidate; break; }
        }
        if (bot == PlayerRef.None) return false;

        if (botNameStart < 0)
        {
            lobbyBotSeed = NetworkSession.TakeLobbyBotSeed(Runner);
            botNameStart = lobbyBotSeed != 0 ? BotLogic.LobbyBotNameStart(lobbyBotSeed) : Random.Range(0, BotLogic.BotNameCount);
        }
        string name = UnusedBotName(out int index);
        int level = BotLogic.BotLevel(BotSkill, Random.value);
        // What a player of that level has unlocked, so a bot's looks fit the level it shows
        BotLogic.BotLook(level, Random.value, Random.value, Random.value, Random.value, out int hat, out int face, out int finish, out int skin);
        if (lobbyBotSeed != 0) BotLogic.LobbyBotLook(lobbyBotSeed, index, BotSkill, out hat, out face, out finish, out skin, out level);
        PlayerStats stats = new PlayerStats
        {
            Username = name,
            Level = level,
            Team = ChooseTeamForNewPlayer(),
            Ping = 0,
            Hat = (byte)hat,
            Face = (byte)face,
            GunFinish = (byte)finish,
            DroneSkin = (byte)skin,
        };
        Stats.Set(bot, stats);
        bots.Add(bot);
        ScheduleSpawn(bot);
        return true;
    }

    // The next callsign nobody in the match has (bots restored after a host migration keep theirs):
    // a plain one while any is free, numbered only once all are in use
    // index: where the name sits in the rotation read from botNameStart (BotLogic.BotName's n), which
    // also picks a lobby bot's looks, so a name always comes with the looks the hangar showed for it
    private string UnusedBotName(out int index)
    {
        int count = BotLogic.BotNameCount;
        for (int n = 0; n < count * 3; n++)
        {
            index = n < count ? (botsAdded + n) % count : n;
            string name = BotLogic.BotName(index, botNameStart);
            if (BotNameTaken(name)) continue;
            botsAdded++;
            return name;
        }
        index = count * 3 + botsAdded++;
        return BotLogic.BotName(index, botNameStart);
    }

    private bool BotNameTaken(string name)
    {
        foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
            if (entry.Value.Username.ToString() == name) return true;
        return false;
    }

    private void RemoveBot(PlayerRef bot)
    {
        bots.Remove(bot);
        ForgetBotChat(bot);
        Stats.Remove(bot);
        pendingSpawns.Remove(bot);
        Player body = Player.FindPlayer(bot);
        if (body != null && body.Object != null && body.Object.IsValid) Runner.Despawn(body.Object);
    }

    // The newest bot, or in Team Deathmatch the newest on the bigger team, so the teams stay even
    private PlayerRef ChooseBotToRemove()
    {
        if (IsTeamMode)
        {
            int blue = 0, red = 0;
            foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
            {
                if (entry.Value.Team == 0) blue++; else red++;
            }
            if (blue != red)
            {
                byte bigger = (byte)(blue > red ? 0 : 1);
                for (int i = bots.Count - 1; i >= 0; i--)
                {
                    if (Stats.TryGet(bots[i], out PlayerStats s) && s.Team == bigger) return bots[i];
                }
            }
        }
        return bots[bots.Count - 1];
    }

    // Host only: a bot's body. Nobody has input authority over it; Player.BotId says whose it is.
    private void SpawnBot(PlayerRef bot, Transform spawn, Vector3 position)
    {
        if (Player.FindPlayer(bot) != null) return;
        Runner.Spawn(playerPrefabObject, position, InRange ? spawn.rotation : SpawnFacing(spawn), PlayerRef.None,
            (runner, obj) => obj.GetComponent<Player>().BotId = bot);
    }
}

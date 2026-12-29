using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.SceneManagement;

// Serializable settings snapshot; host uses the same validated representation when deploying.
[Serializable]
public sealed class LobbyMatchSetup
{
    public bool coop, timed, endless;
    public int map, mode, limit = 20, bots, skill = BotLogic.Normal, difficulty = (int)CoopDifficulty.Normal;
    public LobbyMatchSetup Copy() => (LobbyMatchSetup)MemberwiseClone();

    public static LobbyMatchSetup Read(IReadOnlyDictionary<string, SessionProperty> properties)
    {
        var s = new LobbyMatchSetup();
        if (properties == null) return s;
        s.mode = Get(properties, "mode", 0);
        s.coop = s.mode == (int)MatchMode.Outbreak;
        s.map = s.coop ? Array.IndexOf(Launcher.CoopMapNames(), NetworkSession.MapName(properties)) : Get(properties, "map", 0);
        int seconds = Get(properties, "matchlength", 0);
        s.timed = seconds > 0;
        s.limit = s.timed ? Mathf.Max(1, seconds / 60) : LobbySetupRules.LimitFromRoom(Get(properties, "killcount", 20), s.AutoAllowed);
        s.bots = Get(properties, "bots", 0);
        s.skill = Get(properties, "botskill", BotLogic.Normal);
        s.difficulty = Get(properties, "coopdifficulty", (int)CoopDifficulty.Normal);
        s.endless = Get(properties, "coopendless", 0) != 0;
        return s;
    }

    private static int Get(IReadOnlyDictionary<string, SessionProperty> p, string key, int fallback) =>
        p.TryGetValue(key, out SessionProperty value) ? (int)value : fallback;

    public string MapName
    {
        get
        {
            if (coop)
            {
                var names = Launcher.CoopMapNames();
                return map >= 0 && map < names.Length ? names[map] : "Unknown operation";
            }
            var maps = Launcher.Maps;
            return maps != null && map >= 0 && map < maps.Length ? maps[map].name : "Unknown map";
        }
    }

    public int SceneIndex
    {
        get
        {
            if (coop) return Launcher.CoopSceneForName(MapName);
            var maps = Launcher.Maps;
            return maps != null && map >= 0 && map < maps.Length && maps[map].enabled ? maps[map].scene : -1;
        }
    }

    public int FixedTarget => mode == (int)MatchMode.Domination ? DominationRules.ScoreToWin :
        mode == (int)MatchMode.GoldenCap ? CapObjectiveRules.GoldenScoreToWin :
        mode == (int)MatchMode.CapHeist ? CapObjectiveRules.HeistScoreToWin :
        mode == (int)MatchMode.GunGame ? GunGameRules.KillsToWin : 0;

    // Cap Grab's and Team Deathmatch's score limit can be AUTO (limit 0): the target follows the number of players and bots
    public bool AutoAllowed => !coop && CapObjectiveRules.AllowsAutoTarget(mode);

    public string WinRule => timed ? limit + " MIN" : mode == (int)MatchMode.GunGame ? "WEAPON LADDER" :
        FixedTarget == 0 && limit <= 0 ? "AUTO TARGET" : "TARGET " + (FixedTarget > 0 ? FixedTarget : limit);
    public string Summary => LoadingScreen.ModeName(mode) + " · " + Rules;
    // The rules line without the mode: the lobby shows the mode on its own, larger.
    public string Rules => (coop ? ((CoopDifficulty)difficulty).ToString().ToUpperInvariant() + " · " + WaveRules.RunLength(MapName, endless) : WinRule) +
        " · " + (bots == 0 ? "NO BOTS" : "UP TO " + bots + " BOTS");

    public bool Validate(int capacity)
    {
        if (SceneIndex <= NetworkSession.MenuScene || SceneIndex >= SceneManager.sceneCountInBuildSettings ||
            SceneIndex == SceneUtility.GetBuildIndexByScenePath(LobbyRoom.ScenePath)) return false;
        if (coop)
        {
            if (mode != (int)MatchMode.Outbreak || !Enum.IsDefined(typeof(CoopDifficulty), (CoopDifficulty)difficulty) ||
                difficulty < 0 || difficulty > (int)CoopDifficulty.Nightmare) return false;
        }
        else if (!LobbySetupRules.ValidPvP(mode)) return false;
        bots = Mathf.Clamp(bots, 0, LobbySetupRules.BotLimit(coop, capacity));
        skill = Mathf.Clamp(skill, BotLogic.Easy, BotLogic.Hard);
        limit = LobbySetupRules.ClampLimit(limit, timed, AutoAllowed);
        if (!coop && !timed && FixedTarget > 0) limit = FixedTarget;
        return true;
    }

    public bool Same(LobbyMatchSetup other) =>
        other != null && coop == other.coop && mode == other.mode && map == other.map && bots == other.bots &&
        (coop ? difficulty == other.difficulty && endless == other.endless :
            skill == other.skill && timed == other.timed && (timed || FixedTarget == 0 ? limit == other.limit : true));

    public bool Matches(IReadOnlyDictionary<string, SessionProperty> properties)
    {
        if (properties == null || !Same(Read(properties))) return false;
        // A previous timed limit must not remain active after a switch to a score limit,
        // or the reverse. Manager accepts both keys if they are nonzero.
        if (!coop && timed && Get(properties, "killcount", 0) != 0) return false;
        if (!coop && !timed && Get(properties, "matchlength", 0) != 0) return false;
        return true;
    }

    public void Write(Dictionary<string, SessionProperty> properties)
    {
        properties["mode"] = mode;
        properties["bots"] = bots;
        if (coop)
        {
            // Explicit name always wins, including when switching to a PvP-listed survival map.
            int index = Launcher.Maps != null ? Array.FindIndex(Launcher.Maps, entry => entry.scene == SceneIndex) : -1;
            properties["map"] = index;
            properties["mapname"] = MapName;
            properties["coopdifficulty"] = difficulty;
            properties["coopendless"] = endless ? 1 : 0;
            properties["title"] = "OUTBREAK / " + ((CoopDifficulty)difficulty).ToString().ToUpperInvariant() + (endless ? " / ENDLESS" : "");
        }
        else
        {
            properties["map"] = map;
            properties["botskill"] = skill;
            properties["matchlength"] = timed ? limit * 60 : 0;
            properties["killcount"] = timed ? 0 : FixedTarget > 0 ? FixedTarget : LobbySetupRules.RoomTarget(limit);
        }
    }
}

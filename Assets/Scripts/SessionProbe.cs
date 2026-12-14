// Three standalone development players coordinated by Tools/session_probe.py.
// No network test commands. Only observe replicated state and use normal menu actions.
#if UNITY_EDITOR || (DEVELOPMENT_BUILD && UNITY_STANDALONE)
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Fusion;
using UnityEngine;

public partial class Manager
{
    internal bool ProbePlaying(int expectedMode, int count)
    {
        if (Object == null || !Object.IsValid || State != GameState.Playing || (int)mode != expectedMode ||
            !Stats.ContainsKey(Runner.LocalPlayer) || Stats.Count != count) return false;
        if (IsObjectiveCapMode && !CapObjectivesReady) return false;
        if (IsCoop && OutbreakPhase == CoopPhase.Inactive) return false;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in Stats)
        {
            if (IsBot(entry.Key) || Player.FindPlayer(entry.Key) == null) return false;
            names.Add(entry.Value.Username.ToString());
        }
        return names.Count == count && names.Contains(SessionProbe.Name) &&
            names.Contains("PROBE2") && (count != 3 || (names.Contains("PROBE1") && names.Contains("PROBE3")));
    }
}

internal static class SessionProbe
{
    private static readonly string Folder = Environment.GetEnvironmentVariable("CAPSHOTS_PROBE");
    private static readonly string Role = Environment.GetEnvironmentVariable("CAPSHOTS_ROLE");
    internal static bool RejoinRestored;
    internal static bool Enabled => !Application.isEditor && !string.IsNullOrEmpty(Folder) && Directory.Exists(Folder)
        && (Role == "host" || Role == "peer" || Role == "late" || Role == "back");
    internal static string Name => Role == "host" ? "PROBE1" : Role == "peer" ? "PROBE2" : "PROBE3";
    internal static int Key => int.Parse(Environment.GetEnvironmentVariable("CAPSHOTS_KEY"));
    private static string FileAt(string item) => Path.Combine(Folder, item);

    private static void Mark(string stage, string value = "ok")
    {
        string path = FileAt(Role + "." + stage);
        File.WriteAllText(path + ".tmp", value);
        File.Move(path + ".tmp", path);
    }

    private static async Task Wait(string label, Func<bool> ready)
    {
        float until = Time.realtimeSinceStartup + 180f;
        while (!ready())
        {
            if (Time.realtimeSinceStartup >= until) throw new TimeoutException(label);
            await Task.Yield();
        }
    }

    private static async Task Deploy()
    {
        await Wait("registered in squad", () => LobbyRoom.Current != null && LobbyRoom.Current.Active &&
            LobbyRoom.Current.LocalRegistered && LobbyRoom.Current.CanEditPersonal);
        if (Role != "host")
        {
            if (!LobbyRoom.Current.LocalReady) LobbyRoom.Current.ToggleReady();
            return;
        }
        await Wait("ready partner", () =>
        {
            var room = LobbyRoom.Current;
            return room != null && room.CanManage && room.CanDeploy(true) &&
                Array.Exists(room.State.members, m => m != null && !m.host && m.ready && !LobbyRoom.IsBot(m));
        });
        LobbyRoom.Current.RequestStart();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static async void Run()
    {
        if (!Enabled) return;
        try
        {
            Application.runInBackground = true;
            await Task.Yield();
            int mode = int.Parse(Environment.GetEnvironmentVariable("CAPSHOTS_MODE"));
            bool rotation = Environment.GetEnvironmentVariable("CAPSHOTS_ROTATE") == "yes";
            bool host = Role == "host";
            bool original = host || Role == "peer";
            StartGameResult result;
            if (host)
            {
                bool coop = mode == (int)MatchMode.Outbreak;
                int map = coop ? Array.IndexOf(Launcher.CoopMapNames(), "Test Site 07") :
                    Array.FindIndex(Launcher.Maps, m => m.name == "Test Site 07");
                var setup = new LobbyMatchSetup { mode = mode, map = map, coop = coop, timed = !coop,
                    limit = rotation ? 1 : 10, bots = 0 };
                if (map < 0 || !setup.Validate(4)) throw new InvalidOperationException("Invalid setup");
                var props = new Dictionary<string, SessionProperty> { ["lobby"] = LobbyRules.FriendsLobby };
                setup.Write(props);
                result = await NetworkSession.Host(4, props, setup.SceneIndex);
            }
            else
            {
                string[] room = File.ReadAllLines(FileAt("host.room"));
                NetworkSession.UseRegion(room[1]);
                result = await NetworkSession.JoinByCode(room[0], false);
            }
            if (!result.Ok) throw new InvalidOperationException(result.ShutdownReason.ToString());
            if (host)
            {
                await Wait("room", () => NetworkSession.RoomCode != null && !string.IsNullOrEmpty(NetworkSession.RoomRegion));
                Mark("room", NetworkSession.RoomCode + "\n" + NetworkSession.RoomRegion);
            }
            if (original) await Deploy();
            bool Playing(int n) => Manager.Instance != null && Manager.Instance.ProbePlaying(mode, n);
            await Wait("initial play", () => Playing(original ? 2 : 3));
            Mark("playing");
            if (rotation)
            {
                var first = Manager.Instance;
                await Wait("results", () => first != null && first.MatchOver);
                await Wait("return to lobby", () => first == null && LobbyRoom.Current != null);
                await Deploy();
                await Wait("second match", () => Manager.Instance != first && Playing(2));
                Mark("second");
                return;
            }
            if (original)
            {
                await Wait("late join", () => Playing(3));
                Mark("three");
                await Wait("departure", () => Playing(2));
                Mark("two");
                await Wait("rejoin", () => Playing(3));
            }
            if (Role == "late") return;
            if (host) await Wait("host restored the returning player", () => RejoinRestored);
            var before = NetworkSession.Runner;
            Mark("ready");
            if (host) return;
            await Wait("migration", () => NetworkSession.Runner != before && !NetworkSession.Migrating && Playing(2));
            Mark("migrated", NetworkSession.Runner.IsServer ? "server" : "client");
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            Mark("failed", error.ToString());
            Application.Quit(1);
        }
    }
}
#endif

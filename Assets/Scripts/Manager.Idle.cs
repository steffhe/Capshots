using System.Collections.Generic;
using Fusion;
using UnityEngine;

// Idle players (IdleRules). In a match being played, the host notes when each person last moved, turned
// or pressed a button (Player marks it from their input) and checks once a second: after a minute
// without input they're warned, again ten seconds before the end, and after IdleRules.Kick seconds
// they're disconnected, so a bot takes their place as for anyone who leaves (PlayerLeft). Bots, the
// host and practice matches are left alone; warmup, the countdown and the end of the match don't
// count (the clock starts again when the match does). In Outbreak the same applies to a run being
// played (a bot squadmate fills the place if the run has bots), except that an eliminated survivor
// waiting to be brought back, or a paused migration, doesn't count as idle. After a host migration the
// new host starts everyone's clock afresh.
public partial class Manager
{
    // Host only: when each person last gave input (simulation time), and the last warning they got
    private readonly Dictionary<PlayerRef, float> lastActive = new Dictionary<PlayerRef, float>();
    private readonly Dictionary<PlayerRef, int> idleStage = new Dictionary<PlayerRef, int>();
    // Host only: removed players, disconnected a second after being told why, so the message gets there
    private readonly List<PlayerRef> idleKicks = new List<PlayerRef>();

    // Everyone: this player was removed for being idle (read when the session ends, ShowDisconnected)
    public static bool KickedForIdle { get; private set; }

    // Host only: input from this player that shows they're playing
    internal void MarkActive(PlayerRef player)
    {
        if (!HasStateAuthority || Runner == null) return;
        lastActive[player] = Runner.SimulationTime;
        idleStage.Remove(player);
    }

    // Host only, once a second
    private void CheckIdle()
    {
        foreach (PlayerRef kicked in idleKicks)
        {
            if (Runner.IsPlayerValid(kicked)) Runner.Disconnect(kicked, null);
        }
        idleKicks.Clear();

        if (State != GameState.Playing || matchEnded || InRange || NetworkSession.IsPractice(Runner) || (IsCoop && CoopMigrationPaused))
        {
            lastActive.Clear();
            idleStage.Clear();
            return;
        }

        float now = Runner.SimulationTime;
        foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
        {
            PlayerRef player = entry.Key;
            if (IsBot(player) || player == Runner.LocalPlayer) continue;
            // Eliminated in Outbreak: spectating until revived or the next wave, nothing to do
            if (IsCoop)
            {
                Player body = Player.FindPlayer(player);
                if (body == null || body.IsDead)
                {
                    lastActive[player] = now;
                    idleStage.Remove(player);
                    continue;
                }
            }
            if (!lastActive.TryGetValue(player, out float since))
            {
                lastActive[player] = now;
                continue;
            }
            float idle = now - since;
            int stage = IdleRules.Stage(idle);
            idleStage.TryGetValue(player, out int shown);
            if (stage <= shown) continue;
            idleStage[player] = stage;
            if (stage == IdleRules.Kicked)
            {
                RPC_IdleKick(player);
                idleKicks.Add(player);
            }
            else RPC_IdleWarning(player, (byte)IdleRules.SecondsLeft(idle));
        }
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_IdleWarning([RpcTarget] PlayerRef target, byte secondsLeft)
    {
        ShowMessage($"YOU SEEM AWAY  ·  MOVE OR BE REMOVED IN {secondsLeft}", PopupQueue.Kind.Urgent);
        GameSfx.Play2D(GameSfx.Alert, 0.024f);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_IdleKick([RpcTarget] PlayerRef target)
    {
        KickedForIdle = true;
    }

    // Everyone, as a match scene starts
    private static void ResetIdleKick()
    {
        KickedForIdle = false;
        RemovedByHost = false;
    }
}

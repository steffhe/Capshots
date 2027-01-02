using System.Collections.Generic;
using Fusion;
using UnityEngine;

// Hand gestures the players pick (EmoteWheel), in a match and on the awards screen. Your own plays at once; the host
// checks the request and passes it on to everyone else. Looks only: nothing in a match depends on one, and a drone
// that does anything else drops it (DroneHands.RunGesture).
public partial class Manager
{
    // Everyone: the latest gesture each player picked for their drone on the awards screen (AwardStage plays them)
    private readonly Dictionary<int, AwardStage.Emote> awardEmotes = new Dictionary<int, AwardStage.Emote>();
    // Host: when each player's last one was let through
    private readonly Dictionary<PlayerRef, float> lastEmote = new Dictionary<PlayerRef, float>();

    // Every frame: the emote key in a match. The awards screen listens for itself (AwardStage).
    private void UpdateMatchEmotes()
    {
        if (matchEnded || activeAwardsStage != null) return;
        Player me = Player.Local;
        bool free = me != null && !me.IsDead && !me.IsDowned && State == GameState.Playing && replayView == null && pingWheel == null
            && !MenuDialog.IsOpen && !Pause.paused && (EmoteWheel.IsOpen || !GameInput.Blocked)
            && !GameInput.Held(GameInput.Fire) && !GameInput.Held(GameInput.Aim) && me.Hands != null && me.Hands.FreeToGesture;
        EmoteWheel.Listen(MatchCanvas, SendMatchEmote, free, true);
    }

    private void SendMatchEmote(int gesture)
    {
        Player me = Player.Local;
        if (me == null || me.Hands == null || Object == null || !Object.IsValid) return;
        int seed = Random.Range(0, 256);
        me.Hands.Perform((HandVariants.Gesture)HandVariants.ValidGesture(gesture), seed, null);
        RPC_RequestEmote((byte)gesture, (byte)seed);
    }

    private void SendAwardEmote(int gesture)
    {
        if (Object == null || !Object.IsValid) return;
        // The seed goes along, so everyone sees the same throw
        int seed = Random.Range(0, 256);
        ShowAwardEmote(LocalActor, gesture, seed);
        RPC_RequestEmote((byte)gesture, (byte)seed);
    }

    private void ShowAwardEmote(int actor, int gesture, int seed) =>
        awardEmotes[actor] = new AwardStage.Emote { gesture = HandVariants.ValidGesture(gesture), seed = seed, at = Time.unscaledTime };

    [Rpc(RpcSources.All, RpcTargets.StateAuthority, TickAligned = false)]
    private void RPC_RequestEmote(byte gesture, byte seed, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        int actor = player.PlayerId;
        if (gesture >= HandVariants.Gestures) return;
        if (matchEnded)
        {
            if (awards == null || !awards.Exists(award => award.actor == actor)) return;
        }
        else
        {
            Player body = Player.FindPlayer(player);
            if (body == null || body.IsDead || body.IsDowned) return;
        }
        float now = Time.unscaledTime;
        if (lastEmote.TryGetValue(player, out float at) && now - at < EmoteWheel.Cooldown * 0.6f) return;
        lastEmote[player] = now;
        RPC_ShowEmote(player, gesture, seed, matchEnded);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All, TickAligned = false)]
    private void RPC_ShowEmote(PlayerRef player, byte gesture, byte seed, NetworkBool onAwards)
    {
        if (player == Runner.LocalPlayer) return;
        if (onAwards)
        {
            ShowAwardEmote(player.PlayerId, gesture, seed);
            return;
        }
        Player body = Player.FindPlayer(player);
        if (body != null && body.Hands != null) body.Hands.Perform((HandVariants.Gesture)HandVariants.ValidGesture(gesture), seed, body.GestureHead);
    }
}

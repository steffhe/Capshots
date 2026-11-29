using Fusion;
using UnityEngine;

// The host sends death replays only to the victim and publishes the last playable kill at match end.
public partial class Manager
{
    [Networked, Capacity(KillReplayClip.DataLength)] private NetworkArray<Vector3> FinalReplayFrames => default;
    [Networked] private NetworkBool HasFinalReplay { get; set; }
    [Networked] private Vector3 FinalReplayImpact { get; set; }
    [Networked] private int FinalReplayKiller { get; set; }
    [Networked] private int FinalReplayVictim { get; set; }
    [Networked] private int FinalReplayGun { get; set; }
    [Networked] private NetworkBool FinalReplayGrenade { get; set; }

    private KillReplayClip lastKillReplay;
    private KillReplayClip pendingDeathReplay;
    private float deathReplayExpires;
    private bool deathReplaySawDespawn;
    private KillReplayView replayView;
    internal bool IsReplaying => replayView != null;
    internal bool HasPendingDeathReplay => pendingDeathReplay != null;

    private void PublishFinalReplay()
    {
        if (lastKillReplay == null) return;
        for (int i = 0; i < KillReplayClip.DataLength; i++)
            FinalReplayFrames.Set(i, lastKillReplay.Frames[i]);
        FinalReplayImpact = lastKillReplay.Impact;
        FinalReplayKiller = lastKillReplay.Killer;
        FinalReplayVictim = lastKillReplay.Victim;
        FinalReplayGun = lastKillReplay.GunForm;
        FinalReplayGrenade = lastKillReplay.Grenade;
        HasFinalReplay = true;
    }

    private KillReplayClip ReadFinalReplay()
    {
        var frames = new Vector3[KillReplayClip.DataLength];
        for (int i = 0; i < frames.Length; i++) frames[i] = FinalReplayFrames[i];
        return new KillReplayClip
        {
            Frames = frames,
            Impact = FinalReplayImpact,
            Killer = FinalReplayKiller,
            Victim = FinalReplayVictim,
            GunForm = FinalReplayGun,
            Grenade = FinalReplayGrenade
        };
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_DeathReplay([RpcTarget] PlayerRef target, int killer, int victim, int form, NetworkBool grenade,
        Vector3 impact, Vector3[] frames)
    {
        if (Ending || MatchOver || frames == null || frames.Length != KillReplayClip.DataLength) return;
        pendingDeathReplay = new KillReplayClip
        {
            Frames = frames,
            Impact = impact,
            Killer = killer,
            Victim = victim,
            GunForm = form,
            Grenade = grenade
        };
        // The replay RPC and body despawn can arrive in either order.
        deathReplayExpires = Time.unscaledTime + 1f;
        deathReplaySawDespawn = Player.Local == null;
    }

    private void UpdateDeathReplay()
    {
        if (Ending || MatchOver) return;
        if (Player.Local != null)
        {
            StopReplay();
            if (deathReplaySawDespawn || Time.unscaledTime >= deathReplayExpires) pendingDeathReplay = null;
            return;
        }

        if (pendingDeathReplay == null) return;
        deathReplaySawDespawn = true;
        if (!DeathCam.ReadyForReplay) return;
        StartReplay(pendingDeathReplay, false);
        pendingDeathReplay = null;
    }

    private void StartReplay(KillReplayClip clip, bool final)
    {
        StopReplay();
        Camera template = mapcam.GetComponentInChildren<Camera>(true);
        int team = GetTeam(clip.Victim);
        Color color = team >= 0 ? TeamColors[team] : PlayerCap.ColorFor(clip.Victim);
        replayView = KillReplayView.Create(transform, MatchCanvas, template, clip, final, GetPlayerName(clip.Killer),
            color, team >= 0, GetPlayerHat(clip.Victim), GetPlayerFace(clip.Victim), playerPrefab);
    }

    private void StopReplay()
    {
        if (replayView != null) replayView.Close();
        replayView = null;
    }
}

using Fusion;
using UnityEngine;

// The host sends death replays only to the victim and publishes the last playable kill at match end.
public partial class Manager
{
    [Networked, Capacity(KillReplayClip.MaxFrameData)] private NetworkArray<Vector3> FinalReplayFrames => default;
    [Networked, Capacity(KillReplayClip.MaxShots)] private NetworkArray<Vector4> FinalReplayShots => default;
    [Networked] private int FinalReplayFrameCount { get; set; }
    [Networked] private int FinalReplayShotCount { get; set; }
    [Networked] private int FinalReplayVictimGun { get; set; }
    [Networked] private int FinalReplayDeathFlags { get; set; }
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
    private int deathReplayTick;
    private TickTimer deathReplayRespawn;
    private KillReplayView replayView;
    internal bool IsReplaying => replayView != null;
    internal bool HasPendingDeathReplay => pendingDeathReplay != null;

    private void PublishFinalReplay()
    {
        if (lastKillReplay == null) return;
        FinalReplayFrameCount = lastKillReplay.Frames.Length;
        for (int i = 0; i < FinalReplayFrameCount; i++)
            FinalReplayFrames.Set(i, lastKillReplay.Frames[i]);
        FinalReplayImpact = lastKillReplay.Impact;
        FinalReplayKiller = lastKillReplay.Killer;
        FinalReplayVictim = lastKillReplay.Victim;
        FinalReplayGun = lastKillReplay.GunForm;
        FinalReplayGrenade = lastKillReplay.Grenade;
        FinalReplayVictimGun = lastKillReplay.VictimGunForm;
        FinalReplayDeathFlags = lastKillReplay.DeathFlags;
        FinalReplayShotCount = lastKillReplay.Shots.Length;
        for (int i = 0; i < FinalReplayShotCount; i++)
            FinalReplayShots.Set(i, lastKillReplay.Shots[i]);
        HasFinalReplay = true;
    }

    private KillReplayClip ReadFinalReplay()
    {
        var frames = new Vector3[FinalReplayFrameCount];
        for (int i = 0; i < frames.Length; i++) frames[i] = FinalReplayFrames[i];
        var shots = new Vector4[FinalReplayShotCount];
        for (int i = 0; i < shots.Length; i++) shots[i] = FinalReplayShots[i];
        return new KillReplayClip
        {
            Frames = frames,
            Impact = FinalReplayImpact,
            Killer = FinalReplayKiller,
            Victim = FinalReplayVictim,
            GunForm = FinalReplayGun,
            VictimGunForm = FinalReplayVictimGun,
            DeathFlags = FinalReplayDeathFlags,
            Shots = shots,
            Grenade = FinalReplayGrenade
        };
    }

    private void SendDeathReplay(PlayerRef victim, KillReplayClip clip)
{
    int tick = Runner.Tick.Raw;

    pendingSpawns.TryGetValue(victim, out TickTimer respawn);

    RPC_DeathReplay(
        victim,
        tick,
        clip.Killer,
        clip.Victim,
        clip.GunForm,
        clip.VictimGunForm,
        clip.Grenade,
        clip.DeathFlags,
        clip.Impact,
        clip.Frames,
        clip.Shots,
        respawn
    );
}

[Rpc(RpcSources.StateAuthority, RpcTargets.All,
    Channel = RpcChannel.ReliableLargeData,
    TickAligned = false)]
private void RPC_DeathReplay(
    [RpcTarget] PlayerRef target,
    int tick,
    int killer,
    int victim,
    int form,
    int victimForm,
    NetworkBool grenade,
    int deathFlags,
    Vector3 impact,
    Vector3[] frames,
    Vector4[] shots,
    TickTimer respawn)
{
    if (Ending || MatchOver)
        return;

    if (frames == null ||
        frames.Length < KillReplayClip.DataLength || frames.Length > KillReplayClip.MaxFrameData ||
        (frames.Length - KillReplayClip.DataLength) % 3 != 0)
        return;

    if (shots == null ||
        shots.Length > KillReplayClip.MaxShots)
        return;

    // Ignore replays received after the respawn deadline.
    if (respawn.Expired(Runner))
        return;

    // Ignore older or duplicate replays.
    if (tick <= deathReplayTick)
        return;

    deathReplayTick = tick;
    deathReplayRespawn = respawn;

    pendingDeathReplay = new KillReplayClip
    {
        Frames = frames,
        Shots = shots,
        Impact = impact,
        Killer = killer,
        Victim = victim,
        GunForm = form,
        VictimGunForm = victimForm,
        DeathFlags = deathFlags,
        Grenade = grenade
    };

    deathReplayExpires = Time.unscaledTime + 1f;
    deathReplaySawDespawn = Player.Local == null;
}


private void UpdateDeathReplay()
{
    if (Ending || MatchOver)
    {
        pendingDeathReplay = null;
        return;
    }

    if (Player.Local != null)
    {
        StopReplay();

        if (deathReplaySawDespawn ||
            Time.unscaledTime >= deathReplayExpires)
        {
            pendingDeathReplay = null;
        }

        return;
    }

    if (pendingDeathReplay == null)
        return;

    if (deathReplayRespawn.Expired(Runner))
    {
        pendingDeathReplay = null;
        return;
    }

    deathReplaySawDespawn = true;

    if (!DeathCam.ReadyForReplay)
        return;

    StartReplay(pendingDeathReplay, false);
    pendingDeathReplay = null;
}

    private void StartReplay(KillReplayClip clip, bool final)
    {
        StopReplay();
        Camera template = mapcam.GetComponentInChildren<Camera>(true);
        int team = GetTeam(clip.Victim);
        Color color = team >= 0 ? TeamColors[team] : PlayerCap.ColorFor(clip.Victim);
        int killerTeam = GetTeam(clip.Killer);
        Color killerColor = killerTeam >= 0 ? TeamColors[killerTeam] : PlayerCap.ColorFor(clip.Killer);
        replayView = KillReplayView.Create(transform, MatchCanvas, template, clip, final, GetPlayerName(clip.Killer),
            killerColor, color, team >= 0, GetPlayerHat(clip.Victim), GetPlayerFace(clip.Victim), playerPrefab, final ? null : (System.Func<float>)DeathReplayRespawnSeconds);
    }

    private float DeathReplayRespawnSeconds() => deathReplayRespawn.RemainingTime(Runner) ?? 0f;

    private void StopReplay()
    {
        if (replayView != null) replayView.Close();
        replayView = null;
    }
}

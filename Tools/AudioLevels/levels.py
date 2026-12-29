"""Every measured clip's level against the sniper shot, and the play volume that puts it on its target.
Volumes for FeedbackUI include its 'volume' of 0.6, MenuAudio's its UiLevel of 0.5 (the 'mult' column).
Run: python3 levels.py   (about 10 s)"""
import clips, gamesfx
from measure import metrics, db

REF = metrics(clips.sniper())["max125"] + db(0.16)

def unit(x, loop=False):
    return metrics(x, loop)["max125"] - REF

FB, MA = 0.6, 0.5
# name, clip, target dB against the sniper shot, multiplier the code applies on top of the play volume
TARGETS = [
    ("FeedbackUI hit", clips.fb_hit, -10.5, FB), ("FeedbackUI head hit", clips.fb_headshot, -8.5, FB),
    ("FeedbackUI kill", clips.fb_kill, -7, FB), ("FeedbackUI cap shot kill", clips.fb_capshot_kill, -5, FB),
    ("FeedbackUI pickup", clips.fb_pickup, -10, FB), ("FeedbackUI shield hit", clips.fb_shield, -13, FB),
    ("FeedbackUI callout", clips.fb_callout, -7, FB), ("FeedbackUI hurt", clips.fb_hurt, -10, FB),
    ("FeedbackUI death", clips.fb_death, -6, FB), ("FeedbackUI level up", clips.fb_levelup, -6, FB),
    ("Glass shatter", clips.glass_shatter, -3, 1), ("Glass crack", clips.glass_crack, -9, 1),
    ("Grenade boom", clips.boom, 1, 1), ("Grenade crackle (kill zap)", clips.zap, -7, 1),
    ("Grenade stick", clips.stick, -11, 1), ("Grenade throw", clips.throw, -15, 1),
    ("Jump thrust", clips.thrust, -15, 1), ("Air dash", clips.dash, -9, 1), ("Grab swing", clips.swipe, -16, 1),
    ("Shove", clips.shove, -12, 0.02), ("Snatch", clips.snatch, -10, 0.02),
    # The two result themes' volumes were set by ear; their targets are what those volumes measure
    ("Match finish (draw)", clips.ma_finish, -6, MA), ("Match won", clips.ma_won, -11, MA), ("Match lost", clips.ma_lost, -14.5, MA),
]
GAMESFX = {
    "Tick": (-14, FB), "TickFinal": (-12, FB), "Go": (-8, 1), "TimeWarning": (-10, 1), "ClockTick": (-16, 1),
    "MatchPointUs": (-8, 1), "MatchPointThem": (-9, 1), "LeadTaken": (-12, 1), "LeadLost": (-13, 1), "Alert": (-10, 1),
    "Respawn": (-14, 1), "ShieldDown": (-15, 1), "Slide": (-16, 1), "AimIn": (-22, 1), "AimOut": (-22, 1),
    "ScopeIn": (-18, 1), "ScopeOut": (-18, 1), "DryFire": (-16, 1), "Heartbeat": (-12, FB),
    "ImpactHard": (-16, 1), "ImpactSoft": (-16, 1), "Whiz": (-12, 1),
    "CapLand": (-14, 1), "CapTick": (-18, 1), "CapVanish": (-15, 1), "CapCollected": (-14, 1), "CapLost": (-9, 1), "CapSaved": (-12, 1),
    "PointCaptured": (-8, 1), "TeamCapture": (-13, 1), "PointLost": (-9, 1), "PointAttack": (-10, 1),
    "CaptureLoop": (-20, 1), "ContestedLoop": (-19, 1),
    "Chat": (-18, 1), "Join": (-16, 1), "Leave": (-16, 1), "ReadyOn": (-16, 1), "ReadyOff": (-16, 1), "Award": (-9, FB),
}
# Outbreak and Containment 09: a row per place a clip plays from. 2D cues sit with the match's stings and
# interface cues; world sounds are measured at their source (within 2 m) like the match's, a little
# hotter so they still carry across a room. The special infected voices share one volume per use
# (0.09 ordinary, 0.15 a boss or the director's warning), set on the screech.
OUTBREAK = [
    ("PA chime, routine", "PaChime", -13), ("PA chime, intro", "PaChime", -12), ("PA chime, secret", "PaChime", -11), ("PA chime, operation", "PaChime", -9),
    ("Power restored", "PowerRestored", -5), ("Power restored, secret / stage", "PowerRestored", -7), ("Power restored, boss death (world)", "PowerRestored", 1),
    ("Station install", "StationInstall", -9), ("Station install, secret", "StationInstall", -12),
    ("Station install (world, station)", "StationInstall", -5), ("Station install (world, facility)", "StationInstall", -7.5),
    ("Boss alarm", "BossAlarm", -6), ("Screech, biled", "InfectedScreech", -6), ("Screech (world)", "InfectedScreech", -1),
    ("Special voice (world)", "InfectedScreech", -3.5), ("Special voice, boss (world)", "InfectedScreech", 1),
    ("Chatter (world)", "InfectedChatter", -5), ("Chatter, idle (world)", "InfectedChatter", -12),
    ("Blink (world)", "InfectedBlink", -6), ("Elite regenerate (world)", "EliteRegenerate", -8), ("Revived (world)", "Revived", -4),
    ("Door open (world)", "DoorOpen", -4), ("Breach, door (world)", "DoorOpen", -8.3), ("Reactor startup (world)", "ReactorStartup", -3),
    ("Area power on (world)", "AreaPowerOn", -4), ("Arc zap, loudest (world)", "ArcZap", 0), ("Acid pool (world)", "Slide", -8),
]

if __name__ == "__main__":
    rows = [(n, unit(f()), t, m) for n, f, t, m in TARGETS]
    rows += [("GameSfx." + n, unit(gamesfx.CLIPS[n](), n.endswith("Loop")), t, m) for n, (t, m) in GAMESFX.items()]
    made = {}
    for label, n, t in OUTBREAK:
        if n not in made: made[n] = unit(gamesfx.CLIPS[n]())
        rows.append((label, made[n], t, 1))
    print(f"{'clip':36s} {'at vol 1':>9s} {'target':>7s} {'volume':>8s}")
    for n, u, t, m in rows:
        print(f"{n:36s} {u:+8.1f}  {t:+6.1f}  {10 ** ((t - u) / 20) / m:8.4f}")

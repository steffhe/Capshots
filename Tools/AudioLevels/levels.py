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
    ("Jump thrust", clips.thrust, -15, 1), ("Grab swing", clips.swipe, -16, 1),
    ("Shove", clips.shove, -12, 0.02), ("Snatch", clips.snatch, -10, 0.02),
    ("Match finish (draw)", clips.ma_finish, -6, MA), ("Match won", clips.ma_won, -6, MA), ("Match lost", clips.ma_lost, -6, MA),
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

if __name__ == "__main__":
    rows = [(n, unit(f()), t, m) for n, f, t, m in TARGETS]
    rows += [("GameSfx." + n, unit(gamesfx.CLIPS[n](), n.endswith("Loop")), t, m) for n, (t, m) in GAMESFX.items()]
    print(f"{'clip':30s} {'at vol 1':>9s} {'target':>7s} {'volume':>8s}")
    for n, u, t, m in rows:
        print(f"{n:30s} {u:+8.1f}  {t:+6.1f}  {10 ** ((t - u) / 20) / m:8.4f}")

"""Python port of GameSfx's clips (Assets/Scripts/GameSfx.cs). Keep in step with the C#."""
import math
import numpy as np
from clips import R, TAU, tone, decay, clamp01, lerp, samples_for, NetRandom

class F:
    def __init__(self): self.l1 = self.b1 = self.b2 = self.ph = 0.0
    def low(self, x, k): self.l1 += (x - self.l1) * k; return self.l1
    def band(self, x, fast, slow):
        self.b1 += (x - self.b1) * fast; self.b2 += (x - self.b2) * slow; return self.b1 - self.b2
    def phase(self, f): self.ph += TAU * f / R; return self.ph

def build(length, wave, edges=True, seed=0):
    n = samples_for(length); data = np.zeros(n); rng = NetRandom(seed); f = F()
    for i in range(n):
        t = i / R; noise = rng.random() * 2 - 1
        e = clamp01(i / 32) * clamp01((n - i) / 256) if edges else 1.0
        data[i] = math.tanh(wave(t, noise, f)) * e
    m = np.max(np.abs(data))
    return data * (0.9 / m) if m > 0 else data

def make(length, wave, edges=True): return build(length, lambda t, n, f: wave(t), edges)
def noisy(length, seed, wave): return build(length, wave, True, seed)

def buzz(t, f0, b):
    s = tone(t, f0); return (s + b * math.tanh(4 * s)) / (1 + b)
def note(t, at, f0, d):
    if t < at: return 0
    c = t - at; return (tone(c, f0) + tone(c, f0 * 2) * 0.25) * clamp01(c / 0.004) * decay(c, d) * 0.5
def buzznote(t, at, f0, d):
    if t < at: return 0
    c = t - at; return buzz(c, f0, 0.6) * clamp01(c / 0.005) * decay(c, d) * 0.5
def beep(t, at, L, f0):
    if t < at or t > at + L: return 0
    c = t - at; return buzz(c, f0, 0.5) * clamp01(c / 0.004) * clamp01((L - c) / 0.01) * 0.5

def thump(t, at, lv):
    c = t - at
    if c < 0: return 0
    return (tone(c, 60 + 20 * decay(c, 30)) + tone(c, 120) * 0.5 + tone(c, 240) * 0.2) * clamp01(c / 0.004) * decay(c, 24) * lv

def go():
    def w(t, n, f):
        rush = f.band(n, 0.05 + 0.25 * clamp01(t / 0.18), 0.4) * 2.5 * clamp01(t / 0.15) * decay(max(0, t - 0.15), 10)
        ca = 0.12; chord = 0
        if t > ca:
            c = t - ca
            for f0 in (440, 554.37, 659.25, 880): chord += buzz(c, f0, 0.3)
            chord *= 0.25 * clamp01(c / 0.015) * decay(c, 3.2)
        thump = tone(t - ca, 65) * (decay(t - ca, 18) if t > ca else 0)
        return rush + chord + thump * 0.7
    return noisy(0.95, 5, w)

def respawn():
    def w(t, n, f):
        x = clamp01(t / 0.55)
        sweep = math.sin(f.phase(lerp(180, 900, x * x))) * clamp01(t / 0.05) * (0.5 + 0.5 * x if t < 0.55 else decay(t - 0.55, 18))
        sparkle = (n - f.low(n, 0.3)) * math.sin(math.pi * clamp01(t / 0.6)) * 0.5
        ping = (tone(t - 0.5, 1760) + tone(t - 0.5, 2640) * 0.4) * decay(t - 0.5, 9) * 0.6 if t > 0.5 else 0
        return sweep * 0.6 + sparkle + ping
    return noisy(0.85, 13, w)

def award():
    def w(t, n, f):
        v = sum((tone(t, f0) + tone(t, f0 * 2.76) * 0.15) * 0.25 for f0 in (783.99, 987.77, 1174.7, 1568))
        v *= clamp01(t / 0.006) * decay(t, 4)
        p = int(math.floor(t / 0.06))
        if p < 4:
            pt = t - p * 0.06; v += tone(pt, 2093 * (1 + p * 0.25)) * decay(pt, 25) * 0.2
        return v + (n - f.low(n, 0.3)) * decay(t, 25) * 0.15
    return noisy(0.9, 67, w)

def point_captured():
    def w(t):
        v = note(t, 0, 523.25, 16) + note(t, 0.07, 659.25, 16) + note(t, 0.14, 783.99, 16)
        if t > 0.21:
            c = t - 0.21
            v += (buzz(c, 523.25, 0.4) + buzz(c, 783.99, 0.4) + buzz(c, 1046.5, 0.4)) * 0.3 * clamp01(c / 0.01) * decay(c, 3)
        return v
    return make(1.0, w)

def whiz():
    def w(t, n, f):
        env = math.sin(math.pi * clamp01(t / 0.3)) ** 2 * (1 if t < 0.12 else decay(t - 0.12, 5))
        return (f.band(n, 0.35, 0.12) * 3 + math.sin(f.phase(lerp(1500, 700, t / 0.3))) * 0.35) * env
    return noisy(0.32, 53, w)

def match_point_us():
    def w(t):
        boom = (tone(t, 55) + tone(t, 110) * 0.6) * clamp01(t / 0.01) * decay(t, 6) * 0.8
        run = note(t, 0, 440, 12) + note(t, 0.08, 523.25, 12) + note(t, 0.16, 659.25, 12)
        land = 0 if t < 0.26 else (buzznote(t, 0.26, 880, 2.6) + note(t, 0.26, 1318.51, 3) * 0.6
            + note(t, 0.26, 659.25, 2.8) * 0.5) * (0.85 + 0.15 * tone(t - 0.26, 7))
        return boom + run + land
    return make(1.3, w)

def match_point_them():
    def w(t):
        pulse = 0
        for i in range(2):
            c = t - i * 0.32
            if c > 0: pulse += (tone(c, 55) + tone(c, 82.41) * 0.5) * clamp01(c / 0.01) * decay(c, 9)
        fall = buzznote(t, 0, 659.25, 9) + buzznote(t, 0.16, 523.25, 9) + buzznote(t, 0.32, 440, 3.5) + note(t, 0.32, 220, 3) * 0.6
        return (pulse + fall) * 0.8
    return make(1.2, w)

# ---------------- Outbreak and Containment 09 ----------------
def sign(x): return 1.0 if x >= 0 else -1.0

def power_restored():
    def w(t):
        rise = clamp01(t / 0.7)
        hum = (buzz(t, 50 + 70 * rise * rise, 0.4) * 0.5 + tone(t, 2 * (50 + 70 * rise * rise)) * 0.2) * rise * clamp01((1.4 - t) / 0.5)
        return hum + note(t, 0.72, 880, 7) + note(t, 0.86, 1318.5, 5)
    return make(1.4, w)

def station_install():
    def w(t):
        hum = buzz(t, 90 + 60 * clamp01(t / 0.4), 0.35) * 0.25 * clamp01((0.75 - t) / 0.3)
        return hum + note(t, 0, 523.25, 18) * 0.7 + note(t, 0.07, 659.25, 16) * 0.7 + note(t, 0.14, 783.99, 12) * 0.75 + note(t, 0.22, 1046.5, 6) * 0.8
    return make(0.75, w)

def door_open():
    def w(t, n, f):
        clunk = thump(t, 0, 1) + thump(t, 0.09, 0.6)
        hiss = (n - f.low(n, 0.35)) * clamp01((t - 0.08) / 0.05) * decay(max(0, t - 0.08), 9) * 0.5
        rumble = f.band(n, 0.02, 0.004) * 9 * clamp01((t - 0.15) / 0.2) * clamp01((1.3 - t) / 0.35)
        return clunk + hiss + rumble + tone(t, 55 + 10 * t) * 0.25 * clamp01((t - 0.15) / 0.2) * clamp01((1.3 - t) / 0.4)
    return noisy(1.3, 71, w)

def area_power_on():
    def w(t, n, f):
        clunk = thump(t, 0, 1) + thump(t, 0.06, 0.45) + f.band(n, 0.3, 0.05) * 1.5 * decay(t, 40)
        swell = clamp01((t - 0.08) / 0.5) * clamp01((1.2 - t) / 0.45)
        return clunk + (buzz(t, 100, 0.3) * 0.3 + tone(t, 200) * 0.12) * swell
    return noisy(1.2, 331, w)

def infected_chatter():
    f32 = np.float32
    def w(t, n, f):
        step = math.floor(t * 26)
        # The C# hash is in single precision: sin(step * 12.9898) * 43758.55, its fraction
        h = f32(f32(math.sin(float(f32(step) * f32(12.9898)))) * f32(43758.55))
        hash_ = float(h - f32(math.floor(float(h))))
        gate = 1 if hash_ > 0.3 else 0
        pitch = 180 + 620 * hash_
        voice = buzz(t, pitch, 0.6) * 0.55 + tone(t, pitch * 1.5) * 0.15
        crush = round(voice * 5) / 5
        hiss = f.band(n, 0.4, 0.1) * 1.6 * (1 - gate)
        return (crush * gate + hiss) * clamp01(t / 0.01) * clamp01((0.62 - t) / 0.08)
    return noisy(0.62, 79, w)

def infected_screech():
    def w(t, n, f):
        bend = 520 - 300 * clamp01(t / 0.6) + 25 * math.sin(t * 70)
        howl = max(-0.8, min(0.8, buzz(t, bend, 0.8) * 1.8)) + tone(t, bend * 0.5) * 0.3
        grit = f.band(n, 0.25, 0.05) * 2.2
        return (howl * 0.6 + grit * 0.35) * clamp01(t / 0.03) * clamp01((0.7 - t) / 0.2)
    return noisy(0.7, 83, w)

def bloater():
    def w(t):
        phase = t * (115 - 24 * t) + 0.15 * tone(t, 6)
        return (tone(phase, 1) + 0.45 * tone(phase, 3) + 0.2 * tone(phase, 5)) * math.sin(math.pi * t / 1.05)
    return make(1.05, w)

def latcher():
    def w(t, n, f):
        burst = t % 0.32; click = burst % 0.075
        return 0 if burst >= 0.225 else (tone(click, 1630) + 0.6 * tone(click, 2740) + n) * decay(click, 85)
    return noisy(0.64, 283, w)

CLIPS = {
    "Tick": lambda: make(0.07, lambda t: tone(t, 1250) * decay(t, 70) + tone(t, 2500) * decay(t, 140) * 0.3),
    "TickFinal": lambda: make(0.16, lambda t: (tone(t, 1870) + tone(t, 2805) * 0.35) * decay(t, 28)),
    "Go": go,
    "TimeWarning": lambda: make(0.5, lambda t: beep(t, 0, 0.14, 880) + beep(t, 0.2, 0.14, 880)),
    "ClockTick": lambda: make(0.06, lambda t: (tone(t, 1600) * 0.7 + tone(t, 820) * 0.5) * decay(t, 85)),
    "MatchPointUs": match_point_us,
    "MatchPointThem": match_point_them,
    "LeadTaken": lambda: make(0.4, lambda t: note(t, 0, 783.99, 16) + note(t, 0.08, 1174.7, 7)),
    "LeadLost": lambda: make(0.45, lambda t: note(t, 0, 587.33, 14) + note(t, 0.1, 392, 6)),
    "Alert": lambda: make(0.45, lambda t: beep(t, 0, 0.07, 1100) + beep(t, 0.12, 0.07, 1100) + beep(t, 0.24, 0.12, 1320)),
    "Respawn": respawn,
    "ShieldDown": lambda: noisy(0.4, 17, lambda t, n, f: math.sin(f.phase(lerp(1400, 480, math.sqrt(t / 0.4)))) * decay(t, 7) * (0.75 + 0.25 * tone(t, 31)) + (n - f.low(n, 0.2)) * decay(t, 40) * 0.4),
    "Slide": lambda: noisy(0.55, 19, lambda t, n, f: (f.band(n, 0.18, 0.03) * 4 * (0.8 + 0.2 * tone(t, 37)) + tone(t, 90) * 0.4) * clamp01(t / 0.025) * decay(t, 4.5)),
    "AimIn": lambda: noisy(0.1, 23, lambda t, n, f: f.band(n, 0.3, 0.05) * 2.5 * clamp01(t / 0.01) * decay(t, 45) + tone(t, 760) * decay(t, 70) * 0.4),
    "AimOut": lambda: noisy(0.1, 29, lambda t, n, f: f.band(n, 0.25, 0.05) * 2.5 * clamp01(t / 0.01) * decay(t, 50) + tone(t, 560) * decay(t, 70) * 0.35),
    "ScopeIn": lambda: noisy(0.26, 31, lambda t, n, f: math.sin(f.phase(lerp(420, 950, t / 0.2))) * 0.35 * (clamp01(t / 0.02) if t < 0.2 else 0) * (0.7 + 0.3 * tone(t, 60)) + ((n * 0.6 + tone(t, 2600)) * decay(t - 0.2, 120) if t > 0.2 else 0)),
    "ScopeOut": lambda: noisy(0.22, 37, lambda t, n, f: math.sin(f.phase(lerp(900, 380, t / 0.18))) * 0.3 * clamp01(t / 0.01) * clamp01((0.18 - t) / 0.01) * (0.7 + 0.3 * tone(t, 60)) + (n * 0.5 + tone(t, 1900)) * decay(t, 140) * 0.8),
    "DryFire": lambda: noisy(0.16, 41, lambda t, n, f: (n * 0.7 + tone(t, 3100) * 0.4) * decay(t, 260) + math.sin(f.phase(lerp(620, 200, t / 0.16))) * decay(t, 22) * 0.35),
    "Heartbeat": lambda: make(0.42, lambda t: thump(t, 0, 1) + thump(t, 0.16, 0.7)),
    "ImpactHard": lambda: noisy(0.2, 43, lambda t, n, f: (n - f.low(n, 0.15)) * decay(t, 110) * 0.9 + tone(t, 2450) * decay(t, 38) * 0.25 + math.sin(f.phase(lerp(900, 280, t / 0.12))) * decay(t, 30) * 0.3),
    "ImpactSoft": lambda: noisy(0.2, 47, lambda t, n, f: f.low(n, 0.08) * 4 * clamp01(t / 0.002) * decay(t, 32) + tone(t, 120 + 60 * decay(t, 40)) * decay(t, 28) * 0.5),
    "Whiz": whiz,
    "CapLand": lambda: make(0.45, lambda t: tone(t, 90) * clamp01(t / 0.003) * decay(t, 30) * 0.6 + (tone(t, 1318.5) + tone(t, 1975.5) * 0.5) * clamp01(t / 0.004) * decay(t, 8) * 0.5),
    "CapTick": lambda: make(0.08, lambda t: tone(t, 2100) * decay(t, 60)),
    "CapVanish": lambda: noisy(0.45, 59, lambda t, n, f: math.sin(f.phase(lerp(1600, 300, math.sqrt(t / 0.45)))) * decay(t, 6) * 0.6 + (n - f.low(n, 0.25)) * decay(t, 12) * 0.35),
    "CapCollected": lambda: noisy(0.32, 61, lambda t, n, f: math.sin(f.phase(lerp(600, 1700, clamp01(t / 0.12)))) * clamp01(t / 0.004) * decay(t, 11) * 0.6 + n * decay(t, 80) * 0.3),
    "CapLost": lambda: make(0.65, lambda t: buzznote(t, 0, 783.99, 12) + buzznote(t, 0.11, 622.25, 12) + buzznote(t, 0.22, 523.25, 5)),
    "CapSaved": lambda: make(0.4, lambda t: note(t, 0, 659.25, 14) + note(t, 0.08, 987.77, 7)),
    "PointCaptured": point_captured,
    "TeamCapture": lambda: make(0.5, lambda t: note(t, 0, 523.25, 14) * 0.8 + note(t, 0.09, 783.99, 7) * 0.8),
    "PointLost": lambda: make(0.75, lambda t: buzznote(t, 0, 392, 9) + buzznote(t, 0.16, 311.13, 3.5)),
    "PointAttack": lambda: make(0.6, lambda t: sum(beep(t, i * 0.13, 0.09, 880 if i % 2 == 0 else 660) * 0.8 for i in range(4))),
    "CaptureLoop": lambda: make(1.0, lambda t: (tone(t, 220) * 0.5 + tone(t, 330) * 0.3 + tone(t, 660) * 0.12) * (0.65 + 0.35 * tone(t, 8)), False),
    "ContestedLoop": lambda: make(1.0, lambda t: (buzz(t, 300, 0.5) + buzz(t, 318, 0.5)) * 0.5 * (0.55 + 0.45 * (1 if tone(t, 12) >= 0 else -1)), False),
    "Chat": lambda: make(0.09, lambda t: tone(t, lerp(1500, 1850, t / 0.09)) * clamp01(t / 0.004) * decay(t, 40)),
    "Join": lambda: make(0.22, lambda t: note(t, 0, 880, 30) + note(t, 0.07, 1318.5, 18)),
    "Leave": lambda: make(0.22, lambda t: note(t, 0, 1318.5, 30) + note(t, 0.07, 880, 18)),
    "ReadyOn": lambda: make(0.2, lambda t: note(t, 0, 1046.5, 30) + note(t, 0.06, 1568, 18)),
    "ReadyOff": lambda: make(0.2, lambda t: note(t, 0, 783.99, 30) + note(t, 0.06, 587.33, 18)),
    "Award": award,
    # Outbreak and Containment 09
    "PaChime": lambda: make(1.5, lambda t: note(t, 0, 659.25, 3.5) + note(t, 0.28, 523.25, 3.5) + note(t, 0.56, 392, 2.5)),
    "PowerRestored": power_restored,
    "StationInstall": station_install,
    "ReactorStartup": lambda: make(2.8, lambda t: (buzz(t, 55 + 55 * clamp01(t / 2), 0.35) * 0.5 + tone(t, 110) * 0.2)
        * clamp01(t / 0.7) * clamp01((2.8 - t) / 0.5) + note(t, 1.4, 440, 4) + note(t, 1.8, 660, 4)),
    "DoorOpen": door_open,
    "VentBreach": lambda: noisy(0.48, 113, lambda t, n, f: thump(t, 0, 0.7) + f.band(n, 0.2, 0.025) * 3 * decay(t, 8)),
    "PodBreach": lambda: noisy(0.65, 127, lambda t, n, f: f.band(n, 0.3, 0.035) * 3 * clamp01(t * 25) * decay(t, 6) + tone(t, 330) * decay(t, 12) * 0.25),
    "FabricatorBreach": lambda: make(0.55, lambda t: thump(t, 0, 0.7) + buzz(t, 90 + 160 * t, 0.35) * decay(t, 5) * 0.5 + note(t, 0.18, 660, 12)),
    "BossAlarm": lambda: make(1.6, lambda t: buzznote(t, 0, 110, 2) * 0.7 + buzznote(t, 0.36, 82.5, 2) * 0.6 + note(t, 0.8, 220, 4)),
    "AreaPowerOn": area_power_on,
    "ArcZap": lambda: noisy(0.32, 73, lambda t, n, f: f.band(n, 0.35, 0.1) * 3 * decay(t, 14) * (0.6 + 0.4 * sign(tone(t, 61)))
        + buzz(t, 140, 0.5) * 0.45 * decay(t, 18) + tone(t, 2400) * 0.15 * decay(t, 60)),
    "Revived": lambda: make(0.8, lambda t: note(t, 0, 523.25, 12) + note(t, 0.08, 659.25, 12) + note(t, 0.16, 783.99, 10) + note(t, 0.24, 1046.5, 5)),
    "EliteRegenerate": lambda: make(0.9, lambda t: (tone(t, 420 + 360 * t) * 0.6 + tone(t, 840 + 720 * t) * 0.25) * (0.65 + 0.35 * tone(t, 11))
        * clamp01(t / 0.15) * decay(t, 2.5) + note(t, 0.35, 1567.98, 9) * 0.3 + note(t, 0.5, 2093, 9) * 0.2),
    "InfectedChatter": infected_chatter,
    "InfectedScreech": infected_screech,
    "InfectedBlink": lambda: noisy(0.3, 89, lambda t, n, f: sign(tone(t, 90 + 900 * t)) * 0.3 * decay(t, 10)
        + (n - f.low(n, 0.3)) * 1.2 * decay(t, 16) + tone(t, 700 + 2600 * t) * 0.35 * decay(t, 9)),
    "Spitter": lambda: noisy(0.72, 281, lambda t, n, f: (tone(t % 0.24, 340 + 1800 * (t % 0.24)) * decay(t % 0.24, 16)
        + f.band(n, 0.6, 0.18) * 0.75) * math.sin(math.pi * t / 0.72)),
    "Bloater": bloater,
    "Latcher": latcher,
}

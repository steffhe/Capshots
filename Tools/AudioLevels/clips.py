"""Python ports of Capshots' synthesized clips (PlayerSounds, FeedbackUI, MenuAudio, OfficeGlass, PlasmaSounds,
KillSpark, CapshotBurst), for loudness measurement. Keep in step with the C#.
Each function returns a float64 numpy array at 44100 Hz, already normalized like the C# code."""
import math, random
import numpy as np

R = 44100
TAU = 2 * math.pi

def tone(t, f): return math.sin(TAU * f * t)
def decay(t, k): return math.exp(-t * k)
def clamp01(x): return 0.0 if x < 0 else 1.0 if x > 1 else x
def lerp(a, b, x): return a + (b - a) * clamp01(x)
def lerpu(a, b, x): return a + (b - a) * x
def smoothstep(a, b, x):
    x = clamp01(x); x = -2 * x * x * x + 3 * x * x
    return b * x + a * (1 - x)
def inverse_lerp(a, b, v): return clamp01((v - a) / (b - a)) if a != b else 0.0
def sign(x): return 1.0 if x >= 0 else -1.0

def normalize(data, peak=0.9):
    m = np.max(np.abs(data))
    return data * (peak / m) if m > 0 else data

def samples_for(length): return int(math.ceil(length * R))

# ---------------- PlayerSounds ----------------
def ps_make(length, wave, edges=True):
    n = samples_for(length)
    out = np.zeros(n)
    for i in range(n):
        t = i / R
        e = clamp01(i / 32) * clamp01((n - i) / 256) if edges else 1.0
        out[i] = max(-1, min(1, wave(t))) * e
    return out

def make_laser(seed, length, startF, endF, sweep, dec, buzz, thumpF, thumpD, crackleD, tailL, tailD, voices, detune, pitch):
    rng = random.Random(seed)
    n = samples_for(length)
    data = np.zeros(n); phases = [0.0] * voices
    thump_phase = cf = tf = tf2 = 0.0
    for i in range(n):
        t = i / R
        noise = rng.random() * 2 - 1
        f = lerp(endF, startF, decay(t, sweep)) * pitch
        zap = 0.0
        for v in range(voices):
            phases[v] += TAU * f * (1 + detune * v) / R
            s = math.sin(phases[v])
            zap += (s + buzz * math.tanh(4 * s)) / (1 + buzz)
        zap = zap / voices * decay(t, dec)
        thump_phase += TAU * thumpF * (1 + decay(t, 30)) / R
        thump = math.sin(thump_phase) * decay(t, thumpD)
        cf += (noise - cf) * 0.5
        crackle = cf * decay(t, crackleD)
        tf += (noise - tf) * 0.08; tf2 += (tf - tf2) * 0.08
        tail = tf2 * 8 * tailL * decay(t, tailD) * (0.6 + 0.4 * tone(t, 23))
        s = math.tanh(zap * 0.9 + thump * 0.7 + crackle * 0.5 + tail)
        data[i] = s * clamp01(i / 8) * clamp01((n - i) / 1024)
    return normalize(data)

def sniper(): return make_laser(400, 1.3, 4200, 110, 10, 3.2, 0.5, 55, 6, 60, 0.5, 2.6, 2, 0.012, 1.0)
def shotgun(): return make_laser(500, 0.6, 2000, 180, 22, 8, 0.7, 70, 10, 40, 0.7, 6, 3, 0.03, 1.0)
def pistol(): return make_laser(200, 0.3, 2600, 420, 28, 14, 0.3, 140, 22, 120, 0.15, 9, 1, 0, 1.0)
def machinegun(): return make_laser(300, 0.18, 1700, 360, 45, 26, 0.6, 95, 30, 150, 0.1, 16, 1, 0, 1.0)

def landing():
    rng = random.Random(7); st = [0.0, 0.0]
    def w(t):
        noise = rng.random() * 2 - 1
        st[0] += (noise - st[0]) * 0.1; st[1] += (st[0] - st[1]) * 0.1
        puff = st[1] * 6 * min(1, t / 0.015) * decay(t, 11)
        whomp = tone(t, 55 + 40 * decay(t, 20)) * min(1, t / 0.01) * decay(t, 14) * 0.6
        return puff + whomp
    return ps_make(0.35, w)

def make_sweep(length, f0, f1, shape, buzz, tr0, tr1, env):
    ph = [0.0]
    def w(t):
        x = t / length
        f = lerpu(f0, f1, x ** shape)
        ph[0] += TAU * f / R
        s = math.sin(ph[0])
        tn = (s + buzz * math.tanh(4 * s)) / (1 + buzz)
        trem = 0.7 + 0.3 * math.sin(TAU * lerpu(tr0, tr1, x) * t)
        return tn * trem * env(t, x)
    return ps_make(length, w)

def mag_out(): return make_sweep(0.28, 900, 220, 0.6, 0.5, 12, 6, lambda t, x: min(1, t / 0.005) * (1 - x) ** 1.5)
def mag_in(): return make_sweep(0.32, 280, 1500, 1.6, 0.35, 8, 30, lambda t, x: (0.3 + 0.7 * x) * min(1, (0.32 - t) / 0.02))

def hover_loop():
    n = int(round(2 * R)); fade = R // 4
    rng = random.Random(31); ff = sf = 0.0
    raw = np.zeros(n + fade)
    for i in range(n + fade):
        t = i / R; noise = rng.random() * 2 - 1
        hum = tone(t, 55) * 0.55 + tone(t, 110.5) * 0.35 + tone(t, 165) * 0.12
        warble = math.sin(TAU * 330 * t + 1.5 * tone(t, 5) + 60 * tone(t, 0.5)) * (0.88 + 0.12 * tone(t, 1))
        ring = tone(t, 880) * tone(t, 73) * (0.8 + 0.2 * tone(t, 1.5))
        sparkle = (tone(t, 1760) + tone(t, 1761.5)) * 0.5
        ff += (noise - ff) * 0.12; sf += (noise - sf) * 0.02
        swell = 0.85 + 0.15 * tone(t, 1) * math.sin(TAU * 0.5 * t + 1)
        woosh = (ff - sf) * swell * 2.2
        raw[i] = hum * 0.4 + warble * 0.26 + ring * 0.08 + sparkle * 0.03 + woosh * 0.3
    data = raw[:n].copy()
    for i in range(fade): data[i] = lerpu(raw[n + i], raw[i], i / fade)
    return normalize(data)

# ---------------- FeedbackUI ----------------
def fb_make(length, wave):
    n = samples_for(length); out = np.zeros(n)
    for i in range(n):
        t = i / R
        out[i] = max(-1, min(1, wave(t))) * clamp01(i / 64) * clamp01((n - i) / 256)
    return out

def fb_hit(): return fb_make(0.05, lambda t: tone(t, 1900) * decay(t, 60))
def fb_kill(): return fb_make(0.35, lambda t: (tone(t, 880) + (tone(t, 1320) if t > 0.09 else 0)) * 0.5 * decay(t, 9))
def fb_pickup(): return fb_make(0.2, lambda t: (tone(t, 660 if t < 0.07 else 990) * 0.5 + tone(t, 1320 if t < 0.07 else 1980) * 0.15) * decay(t, 12))
def fb_callout(): return fb_make(0.7, lambda t: (tone(t, 660) * (1 if t < 0.08 else 0) + tone(t, 880) * (1 if 0.08 <= t < 0.16 else 0) +
    (tone(t, 1100) + tone(t, 1320) * 0.6 + tone(t, 1650) * 0.35) * (decay(t - 0.16, 4.5) if t >= 0.16 else 0)) * 0.45)

# ---------------- MenuAudio ----------------
def ma_make(length, wave):
    n = samples_for(length); out = np.zeros(n)
    for i in range(n):
        t = i / R
        out[i] = wave(t) * clamp01((n - i) / (R * 0.004))
    return out
def chime(t, f): return 0 if t < 0 else 0.35 * math.sin(TAU * f * t) * math.exp(-t * 20) * clamp01(t / 0.012)
def ring_(t, f): return 0 if t < 0 else 0.3 * math.sin(TAU * f * t) * math.exp(-t * 3) * clamp01(t / 0.012)
def ma_finish(): return ma_make(0.5, lambda t: chime(t, 261.63) + chime(t - 0.1, 392) + chime(t - 0.18, 523.25))
def ma_won(): return ma_make(1.2, lambda t: chime(t, 523.25) + chime(t - 0.09, 659.25) + chime(t - 0.18, 783.99)
    + ring_(t - 0.27, 1046.5) + ring_(t - 0.27, 783.99) * 0.7 + ring_(t - 0.27, 659.25) * 0.6)
def ma_lost(): return ma_make(1.3, lambda t: chime(t, 440) + chime(t - 0.16, 349.23) + ring_(t - 0.32, 220) * 1.2 + ring_(t - 0.32, 261.63) * 0.8 + ring_(t - 0.32, 329.63) * 0.6)
def ma_click():
    def tap(t, s, e, L, a, d):
        ph = t * lerp(s, (s + e) * 0.5, t / L)
        return math.sin(TAU * ph) * math.exp(-t * d) * clamp01(t / a)
    return ma_make(0.045, lambda t: tap(t, 1150, 1450, 0.045, 0.004, 95))

# ---------------- World sounds ----------------
def glass(seconds, burst, tinkles, seed):
    n = samples_for(seconds); data = np.zeros(n); rnd = random.Random(seed); prev = 0.0
    for i in range(n):
        t = i / R; noise = rnd.random() * 2 - 1
        data[i] += (noise - prev) * 0.5 * math.exp(-t / burst * 4); prev = noise
    for _ in range(tinkles):
        u = rnd.random(); start = u * u * (seconds - 0.15)
        f = 2400 + 5200 * rnd.random(); amp = (0.15 + 0.35 * rnd.random()) * (1 - 0.5 * start / seconds)
        d = 30 + 50 * rnd.random(); first = int(math.floor(start * R))
        for i in range(first, n):
            t = (i - first) / R; env = math.exp(-t * d)
            if env < 0.001: break
            data[i] += math.sin(TAU * f * t) * amp * env
    return normalize(data, 0.85)
def glass_shatter(): return glass(1.4, 0.25, 45, 23)
def glass_crack(): return glass(0.25, 0.04, 3, 11)

def plasma_make(name, length, sample):
    n = samples_for(length); rng = random.Random(len(name) * 7919); data = np.zeros(n)
    for i in range(n):
        t = i / R
        data[i] = sample(t, rng) * clamp01(i / 64) * clamp01((n - i) / 1024)
    return normalize(data)
def boom(): return plasma_make("Plasma Boom", 1.4, lambda t, rng: (
    math.sin(TAU * lerp(110, 35, math.sqrt(clamp01(t / 0.6))) * t) * math.exp(-t * 3.5) * 1.1
    + (rng.random() * 2 - 1) * math.exp(-t * 5) * 0.6
    + sign(math.sin(TAU * lerp(700, 90, clamp01(t / 0.4)) * t)) * math.exp(-t * 9) * 0.35))
def stick():
    def s(t, rng):
        thunk = math.sin(TAU * lerp(220, 70, t / 0.12) * t) * math.exp(-t * 30)
        a = rng.random() * 2 - 1; b = rng.random()
        return thunk + a * (1 if b < 0.3 else 0.2) * math.exp(-t * 9) * 0.6
    return plasma_make("Plasma Stick", 0.35, s)
def throw():
    def s(t, rng):
        env = math.sin(math.pi * clamp01(t / 0.3)); noise = rng.random() * 2 - 1
        return (noise * 0.5 + math.sin(TAU * lerp(300, 900, t / 0.3) * t) * 0.3) * env
    return plasma_make("Plasma Throw", 0.3, s)

def zap():
    n = samples_for(0.3); rng = random.Random(11); data = np.zeros(n); ph = 0.0
    for i in range(n):
        t = i / R; noise = rng.random() * 2 - 1
        f = lerp(900, 120, math.sqrt(t / 0.3)); ph += TAU * f / R
        buzz = sign(math.sin(ph)) * 0.5 + math.sin(ph) * 0.3
        chop = 1 if math.sin(TAU * 47 * t) > -0.2 else 0.2
        data[i] = (buzz * chop + noise * 0.35) * math.exp(-t * 11) * clamp01(i / 32) * clamp01((n - i) / 512)
    return normalize(data)

def capshot_pop():
    n = samples_for(0.6); rng = random.Random(5); data = np.zeros(n); ph = nf = 0.0
    for i in range(n):
        t = i / R; noise = rng.random() * 2 - 1
        f = 250 + 650 * math.exp(-t * 60); ph += TAU * f / R
        body = math.sin(ph) * math.exp(-t * 28)
        nf += (noise - nf) * 0.6; click = nf * math.exp(-t * 220) * 0.8
        st = max(0, t - 0.03); sh = 0.75 + 0.25 * math.sin(TAU * 9 * t)
        ting = (math.sin(TAU * 2350 * t) * 0.5 + math.sin(TAU * 3520 * t) * 0.3) * math.exp(-st * 7) * sh * 0.45 if t > 0.03 else 0
        data[i] = math.tanh(body + click + ting) * clamp01(i / 16) * clamp01((n - i) / 1024)
    return normalize(data)

def fb_headshot(): return fb_make(0.18, lambda t: (tone(t, 1500) * decay(t, 40) + tone(t, 2250) * decay(max(0, t - 0.05), 25) * (1 if t > 0.05 else 0)) * 0.6)
def fb_capshot_kill(): return fb_make(0.6, lambda t: (tone(t, 880) + (tone(t, 1320) if t > 0.07 else 0) + (tone(t, 1760) if t > 0.14 else 0) * 0.9) * 0.4 * decay(t, 5.5)
    + tone(t, 3520 + 220 * math.sin(TAU * 18 * t)) * 0.12 * decay(max(0, t - 0.14), 6) * (1 if t > 0.14 else 0))
def fb_shield(): return fb_make(0.09, lambda t: (tone(t, 420) * 0.7 + tone(t, 630) * 0.3) * decay(t, 45))
def fb_hurt():
    rng = random.Random(3)
    return fb_make(0.18, lambda t: (tone(t, lerp(140, 55, t / 0.18)) * 0.8 + rng.uniform(-0.25, 0.25)) * decay(t, 18))
def fb_death():
    L = 1.1; st = {"ph": 0.0, "last": 0.0}; rng = random.Random(9)
    def w(t):
        dt = t - st["last"]; st["last"] = t; k = t / L
        f = lerpu(45, 520, (1 - k) ** 2.2); st["ph"] += TAU * f * dt
        ph = st["ph"]
        b = math.sin(ph) * 0.6 + math.sin(ph * 2) * 0.25 + sign(math.sin(ph * 3)) * 0.08
        down = clamp01(t / 0.02) * (1 - k) ** 1.4
        thump = (math.sin(TAU * lerp(110, 50, t / 0.12) * t) + rng.uniform(-0.4, 0.4)) * decay(t, 30)
        crackle = rng.uniform(-0.5, 0.5) * math.sin(math.pi * k) if rng.random() < 0.02 else 0
        return b * down * 0.55 + thump * 0.9 + crackle
    return fb_make(L, w)
def fb_levelup():
    step = 0.085; run = [523.25, 659.25, 783.99, 1046.5]; chord_at = step * 4
    chord = [523.25, 659.25, 783.99, 1046.5, 1318.5]; sparkle = [2093, 2637, 3136, 2637, 3520, 4186]
    def w(t):
        v = 0; n = int(math.floor(t / step))
        if n < 4:
            nt = t - n * step; f = run[n]
            v += (tone(t, f) + tone(t, f * 2) * 0.3 + tone(t, f * 3) * 0.12) * decay(nt, 14) * 0.55
        if t >= chord_at:
            ct = t - chord_at; vib = 1 + 0.006 * math.sin(TAU * 5.5 * ct) * clamp01(ct / 0.3)
            sw = clamp01(ct / 0.04) * decay(ct, 2.2); c = 0
            for i, f0 in enumerate(chord):
                f = f0 * vib; c += (tone(ct, f) + tone(ct, f * 2) * 0.2) * (1 if i == 0 else 0.7)
            v += c / 5 * sw * 0.9
            p = int(math.floor(ct / 0.07))
            if p < 6:
                pt = ct - p * 0.07; v += tone(pt, sparkle[p]) * decay(pt, 22) * 0.18
        return v * 0.8
    return fb_make(1.6, w)

def thrust():
    rng = random.Random(11); st = [0.0, 0.0]
    def w(t):
        noise = rng.random() * 2 - 1
        st[0] += (noise - st[0]) * 0.22; st[1] += (st[0] - st[1]) * 0.22
        rush = st[1] * 4 * min(1, t / 0.01) * decay(t, 10)
        lift = tone(t, 80 + 140 * (1 - decay(t, 9))) * min(1, t / 0.008) * decay(t, 12) * 0.5
        return rush + lift
    return ps_make(0.3, w)

def swipe():
    rng = random.Random(31); st = [0.0, 0.0]
    def w(t):
        noise = rng.random() * 2 - 1
        sweep = math.sin(math.pi * clamp01(t / 0.2))
        st[0] += (noise - st[0]) * (0.05 + 0.25 * sweep); st[1] += (st[0] - st[1]) * 0.3
        return (st[0] - st[1]) * 5 * sweep * sweep
    return ps_make(0.22, w)

def shove():
    rng = random.Random(37); st = [0.0]
    def w(t):
        noise = rng.random() * 2 - 1
        st[0] += (noise - st[0]) * 0.15
        thump = tone(t, 70 + 90 * decay(t, 30)) * min(1, t / 0.003) * decay(t, 16)
        slap = st[0] * 3 * decay(t, 40)
        crackle = noise * decay(t, 25) * (0.35 if math.sin(t * 900) > 0.6 else 0)
        return (thump + slap + crackle) * 0.8
    return ps_make(0.3, w)

def snatch():
    rng = random.Random(41)
    def w(t):
        noise = rng.random() * 2 - 1
        pop = (noise * 0.6 + tone(t, 900)) * min(1, t / 0.001) * decay(t, 90)
        body = tone(t, 220) * min(1, t / 0.002) * decay(t, 30) * 0.6
        chirp = tone(t, 1200 + 2600 * min(1, (t - 0.05) / 0.12)) * min(1, (t - 0.05) / 0.01) * decay(t - 0.05, 14) * 0.35 if t > 0.05 else 0
        return (pop + body + chirp) * 0.8
    return ps_make(0.32, w)

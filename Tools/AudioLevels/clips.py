"""Python ports of Capshots' synthesized clips (PlayerSounds, FeedbackUI, MenuAudio, OfficeGlass, PlasmaSounds,
KillSpark, CapshotBurst), for loudness measurement. Keep in step with the C#.
Each function returns a float64 numpy array at 44100 Hz, already normalized like the C# code."""
import math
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

class NetRandom:
    """System.Random(seed) as .NET and Unity's Mono make it (Knuth's subtractive generator), so seeded
    noise here is the game's noise sample for sample."""
    MBIG = 2147483647
    def __init__(self, seed):
        mj = 161803398 - (self.MBIG if seed == -2147483648 else abs(seed))
        a = [0] * 56; a[55] = mj; mk = 1; ii = 0
        for _ in range(54):
            ii += 21
            if ii >= 55: ii -= 55
            a[ii] = mk; mk = mj - mk
            if mk < 0: mk += self.MBIG
            mj = a[ii]
        for _ in range(4):
            for i in range(1, 56):
                n = i + 30
                if n >= 55: n -= 55
                a[i] -= a[1 + n]
                if a[i] < 0: a[i] += self.MBIG
        self.a = a; self.i = 0; self.p = 21
    def random(self):
        self.i = self.i + 1 if self.i < 55 else 1
        self.p = self.p + 1 if self.p < 55 else 1
        v = self.a[self.i] - self.a[self.p]
        if v == self.MBIG: v -= 1
        if v < 0: v += self.MBIG
        self.a[self.i] = v
        return v * (1.0 / self.MBIG)
    def uniform(self, lo, hi): return lo + (hi - lo) * self.random()

# GameSfx.SoftLimit: untouched up to 0.8, peaks beyond rounded off towards 1
def soft_limit(x):
    a = abs(x)
    return x if a <= 0.8 else math.copysign(0.8 + 0.2 * math.tanh((a - 0.8) / 0.2), x)

# Stateless noise from the sample index (FeedbackUI.Hiss, MenuAudio.Cymbal)
def hash_noise(t):
    h = (round(t * 44100) * 2654435761) & 0xFFFFFFFF
    h ^= h >> 15; h = (h * 2246822519) & 0xFFFFFFFF; h ^= h >> 13
    return (h & 0xFFFF) / 32767.5 - 1

# ---------------- PlayerSounds ----------------
def ps_make(length, wave, edges=True):
    n = samples_for(length)
    out = np.zeros(n)
    for i in range(n):
        t = i / R
        e = clamp01(i / 32) * clamp01((n - i) / 256) if edges else 1.0
        out[i] = soft_limit(wave(t)) * e
    return out

def make_laser(seed, length, startF, endF, sweep, dec, buzz, thumpF, thumpD, crackleD, tailL, tailD, voices, detune, pitch):
    rng = NetRandom(seed)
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
    rng = NetRandom(7); st = [0.0, 0.0]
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
    rng = NetRandom(31); ff = sf = 0.0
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
        out[i] = soft_limit(wave(t)) * clamp01(i / 64) * clamp01((n - i) / 256)
    return out

def fb_chime(t, delay, hz, d):
    age = t - delay
    return 0 if age <= 0 else min(1, age * 500) * tone(age, hz) * decay(age, d)
# CapshotBurst.Bell and its motif (E6 G6 C7)
def bell(t, f, d):
    if t <= 0: return 0
    return min(1, t / 0.002) * (math.sin(TAU * f * t) * math.exp(-t * d) + 0.3 * math.sin(TAU * f * 2 * t) * math.exp(-t * d * 2)
        + 0.12 * math.sin(TAU * f * 4 * t) * math.exp(-t * d * 3.5))
MOTIF = (1318.51, 1567.98, 2093)
def resolve(t): return fb_chime(t, 0, 220, 30) * .22 + fb_chime(t, 0, 440, 24) * .26 + fb_chime(t, 0, 880, 12) * .46 + fb_chime(t, .06, MOTIF[0], 11) * .32
def capshot_motif(t, start, gap, last=6):
    return bell(t - start, MOTIF[0], 16) * .22 + bell(t - start - gap, MOTIF[1], 16) * .24 + bell(t - start - gap * 2, MOTIF[2], last) * .3
def gate(t, a, b): return clamp01((t - a) * 250) * clamp01((b - t) * 250)
# FeedbackUI.LowNoise: seeded noise through four one-pole low-passes
def low_noise(seed, k):
    rng = NetRandom(seed); lows = [0.0] * 4
    def sample():
        x = rng.random() * 2 - 1
        for i in range(4):
            lows[i] += (x - lows[i]) * k; x = lows[i]
        return x * 8
    return sample

def fb_hit(): return fb_make(0.08, lambda t: fb_chime(t, 0, 1760, 65) * .58 + fb_chime(t, 0, 329.63, 46) * .37 + fb_chime(t, .008, 659.25, 80) * .18)
def fb_kill(): return fb_make(0.35, resolve)
def fb_pickup(): return fb_make(0.2, lambda t: fb_chime(t, 0, 659.25, 20) * .55 + fb_chime(t, .06, 987.77, 22) * .39)
def fb_callout(): return fb_make(0.7, lambda t: (tone(t, 659.25) * gate(t, 0, 0.08) + tone(t, 783.99) * gate(t, 0.08, 0.16) +
    (tone(t, 1046.5) + tone(t, 1318.51) * 0.6 + tone(t, 1567.98) * 0.35) * gate(t, 0.16, 1) * decay(max(0, t - 0.16), 4.5)) * 0.45)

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
# The result themes: synth brass, a drum hit and a cymbal (MenuAudio.Brass, Drum, Cymbal)
def brass(t, at, hold, f, bright=1.0):
    c = t - at
    if c < 0 or c > hold + 0.35: return 0
    env = clamp01(c / 0.025) * (math.exp(-(c - hold) * 14) if c > hold else 1) * (0.75 + 0.25 * math.exp(-c * 6))
    vibrato = 1 + 0.004 * math.sin(TAU * 5.5 * c) * clamp01((c - 0.3) * 3)
    opened = bright * (0.55 + 0.45 * math.exp(-c * 4))
    return sum(math.sin(TAU * f * h * vibrato * c) / h * opened ** (h - 1) for h in range(1, 7)) * env * 0.16
def drum(t): return 0 if t < 0 else math.sin(TAU * (70 * t + 18 * (1 - math.exp(-t * 25)))) * math.exp(-t * 7) * clamp01(t / 0.003) * 0.55
def cymbal(t, d): return 0 if t < 0 else hash_noise(t) * math.exp(-t * d) * clamp01(t / 0.004)
def ma_won():
    def w(t):
        v = (brass(t, 0, 0.09, 392) + brass(t, 0.12, 0.09, 392) + brass(t, 0.24, 0.09, 392)
            + brass(t, 0.36, 2.1, 523.25) + brass(t, 0.36, 2.1, 659.25) * 0.8 + brass(t, 0.36, 2.1, 783.99) * 0.7
            + brass(t, 0.36, 2.1, 261.63) * 0.8 + drum(t - 0.36) + cymbal(t - 0.36, 3.5) * 0.18)
        v += sum(bell(t - 0.5 - n * 0.07, MOTIF[n], 3 if n == 2 else 9) * 0.12 for n in range(3))
        return math.tanh(v * 0.9) * 0.75
    return ma_make(2.6, w)
def ma_lost():
    def w(t):
        v = (brass(t, 0, 0.3, 440, 0.5) + brass(t, 0.32, 0.3, 392, 0.5) + brass(t, 0.64, 0.3, 349.23, 0.5)
            + brass(t, 0.96, 1.2, 329.63, 0.5) + brass(t, 0.96, 1.2, 220, 0.5) * 0.9 + brass(t, 0.96, 1.2, 261.63, 0.5) * 0.7
            + drum(t - 0.96) * 0.7)
        return math.tanh(v * 0.9) * 0.75
    return ma_make(2.4, w)
def ma_click():
    def tap(t, s, e, L, a, d):
        ph = t * lerp(s, (s + e) * 0.5, t / L)
        return math.sin(TAU * ph) * math.exp(-t * d) * clamp01(t / a)
    return ma_make(0.045, lambda t: tap(t, 1150, 1450, 0.045, 0.004, 95))

# ---------------- World sounds ----------------
def glass(seconds, burst, tinkles, seed):
    n = samples_for(seconds); data = np.zeros(n); rnd = NetRandom(seed); prev = 0.0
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
    n = samples_for(length); rng = NetRandom(len(name) * 7919); data = np.zeros(n)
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
    n = samples_for(0.3); rng = NetRandom(11); data = np.zeros(n); ph = 0.0
    for i in range(n):
        t = i / R; noise = rng.random() * 2 - 1
        f = lerp(900, 120, math.sqrt(t / 0.3)); ph += TAU * f / R
        buzz = sign(math.sin(ph)) * 0.5 + math.sin(ph) * 0.3
        chop = 1 if math.sin(TAU * 47 * t) > -0.2 else 0.2
        data[i] = (buzz * chop + noise * 0.35) * math.exp(-t * 11) * clamp01(i / 32) * clamp01((n - i) / 512)
    return normalize(data)

def capshot_pop():
    n = samples_for(0.6); rng = NetRandom(5); data = np.zeros(n); ph = nf = 0.0
    for i in range(n):
        t = i / R; noise = rng.random() * 2 - 1
        f = 250 + 650 * math.exp(-t * 60); ph += TAU * f / R
        body = math.sin(ph) * math.exp(-t * 28)
        nf += (noise - nf) * 0.6; click = nf * math.exp(-t * 220) * 0.8
        st = max(0, t - 0.03); sh = 0.75 + 0.25 * math.sin(TAU * 9 * t)
        ting = (math.sin(TAU * 2350 * t) * 0.5 + math.sin(TAU * 3520 * t) * 0.3) * math.exp(-st * 7) * sh * 0.45 if t > 0.03 else 0
        data[i] = math.tanh(body + click + ting) * clamp01(i / 16) * clamp01((n - i) / 1024)
    return normalize(data)

def fb_headshot(): return fb_make(0.18, lambda t: fb_chime(t, 0, 1760, 40) * .65 + fb_chime(t, .035, 2637.02, 27) * .48)
def fb_capshot_kill(): return fb_make(0.7, lambda t: resolve(t) + capshot_motif(t, .1, .045))
def fb_shield(): return fb_make(0.09, lambda t: (tone(t, 440) * 0.7 + tone(t, 659.25) * 0.3) * decay(t, 45))
def fb_hurt():
    noise = low_noise(3, .08)
    return fb_make(0.18, lambda t: (tone(t, lerp(140, 55, t / 0.18)) * 0.8 + noise() * 0.25) * decay(t, 18))
def fb_death():
    L = 1.1; st = {"ph": 0.0, "last": 0.0, "c0": 0.0, "c1": 0.0}; thump_noise = low_noise(7, .08); sparks = NetRandom(11)
    def w(t):
        dt = t - st["last"]; st["last"] = t; k = t / L
        f = lerpu(45, 520, (1 - k) ** 2.2); st["ph"] += TAU * f * dt
        ph = st["ph"]
        b = math.sin(ph) * 0.6 + math.sin(ph * 2) * 0.25 + sign(math.sin(ph * 3)) * 0.08
        down = clamp01(t / 0.02) * (1 - k) ** 1.4
        thump = (math.sin(TAU * lerp(110, 50, t / 0.12) * t) + thump_noise() * 0.4) * decay(t, 30)
        spark = (sparks.random() - 0.5) * math.sin(math.pi * k) * 2.5 if sparks.random() < 0.02 else 0
        st["c0"] += (spark - st["c0"]) * 0.3; st["c1"] += (st["c0"] - st["c1"]) * 0.3
        return b * down * 0.55 + thump * 0.9 + st["c1"]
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
    rng = NetRandom(11); st = [0.0, 0.0]
    def w(t):
        noise = rng.random() * 2 - 1
        st[0] += (noise - st[0]) * 0.22; st[1] += (st[0] - st[1]) * 0.22
        rush = st[1] * 4 * min(1, t / 0.01) * decay(t, 10)
        lift = tone(t, 80 + 140 * (1 - decay(t, 9))) * min(1, t / 0.008) * decay(t, 12) * 0.5
        return rush + lift
    return ps_make(0.3, w)

def dash():
    rng = NetRandom(23); st = [0.0] * 5
    def w(t):
        noise = rng.random() * 2 - 1
        st[0] += (noise - st[0]) * 0.45; st[1] += (noise - st[1]) * 0.11
        st[2] += (st[1] - st[2]) * 0.11; st[3] += (noise - st[3]) * 0.004
        burn = min(1, t / 0.014) * (1 if t < 0.22 else decay(t - 0.22, 8))
        st[4] += TAU * (52 + 70 * decay(t, 7)) / R
        rumble = math.tanh(2.2 * math.sin(st[4])) * 0.42
        body = st[2] * 5.5 * (1 + 9 * st[3]) + (st[0] - st[1]) * 0.3
        return math.tanh(1.5 * ((body + rumble) * burn + (noise - st[0]) * 0.9 * decay(t, 38)))
    return ps_make(0.62, w)

def swipe():
    rng = NetRandom(31); st = [0.0, 0.0]
    def w(t):
        noise = rng.random() * 2 - 1
        sweep = math.sin(math.pi * clamp01(t / 0.2))
        st[0] += (noise - st[0]) * (0.05 + 0.25 * sweep); st[1] += (st[0] - st[1]) * 0.3
        return (st[0] - st[1]) * 5 * sweep * sweep
    return ps_make(0.22, w)

def shove():
    rng = NetRandom(37); st = [0.0]
    def w(t):
        noise = rng.random() * 2 - 1
        st[0] += (noise - st[0]) * 0.15
        thump = tone(t, 70 + 90 * decay(t, 30)) * min(1, t / 0.003) * decay(t, 16)
        slap = st[0] * 3 * decay(t, 40)
        crackle = noise * decay(t, 25) * (0.35 if math.sin(t * 900) > 0.6 else 0)
        return (thump + slap + crackle) * 0.8
    return ps_make(0.3, w)

def snatch():
    rng = NetRandom(41)
    def w(t):
        noise = rng.random() * 2 - 1
        pop = (noise * 0.6 + tone(t, 900)) * min(1, t / 0.001) * decay(t, 90)
        body = tone(t, 220) * min(1, t / 0.002) * decay(t, 30) * 0.6
        chirp = tone(t, 1200 + 2600 * min(1, (t - 0.05) / 0.12)) * min(1, (t - 0.05) / 0.01) * decay(t - 0.05, 14) * 0.35 if t > 0.05 else 0
        return (pop + body + chirp) * 0.8
    return ps_make(0.32, w)

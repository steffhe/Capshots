"""Python ports of the music loops (MenuMusic, VictoryMusic, TensionMusic, GameSfx.LoadingLoop), for loudness
measurement. Stereo loops return (left, right); keep in step with the C#."""
import math
import numpy as np

TAU = 2 * math.pi


def freq(note): return 440 * 2 ** ((note - 69) / 12)


class Loop:
    def __init__(self, rate, seconds, stereo=True, seed=12345):
        self.rate = rate
        self.n = int(round(seconds * rate))
        self.ducked = [np.zeros(self.n), np.zeros(self.n)]
        self.dry = [np.zeros(self.n), np.zeros(self.n)]
        self.noise_state = seed
        self.kicks = []

    def add(self, buf, start, values):
        idx = (np.arange(len(values)) + start) % self.n
        np.add.at(buf, idx, values)

    def noise(self, count):
        out = np.empty(count)
        x = self.noise_state
        for i in range(count):
            x ^= (x << 13) & 0xFFFFFFFF
            x ^= x >> 17
            x ^= (x << 5) & 0xFFFFFFFF
            out[i] = (x & 0xFFFFFF) / 0x7FFFFF - 1
        self.noise_state = x
        return out

    def mix(self, duck_depth, duck_time, peak=0.85):
        kick_samples = sorted(int(round(k * self.rate)) for k in self.kicks)
        since = np.zeros(self.n)
        last = kick_samples[-1] - self.n if kick_samples else -10 ** 9
        nxt = 0
        for i in range(self.n):
            while nxt < len(kick_samples) and kick_samples[nxt] <= i:
                last = kick_samples[nxt]; nxt += 1
            since[i] = (i - last) / self.rate
        duck = 1 - duck_depth * np.exp(-since / duck_time)
        l = self.ducked[0] * duck + self.dry[0]
        r = self.ducked[1] * duck + self.dry[1]
        g = peak / max(np.max(np.abs(l)), np.max(np.abs(r)), 1e-4)
        return l * g, r * g


def one_pole(x, a):
    from scipy.signal import lfilter
    return lfilter([a], [1, -(1 - a)], x)


def saw_voice(rate, f, count, phase0):
    phase = (phase0 + f / rate * np.arange(1, count + 1)) % 1.0
    return 2 * phase - 1


# ---------------- MenuMusic ----------------
def menu_music():
    rate, bpm, bars = 32000, 96, 16
    beat = 60 / bpm; bar = beat * 4
    L = Loop(rate, bars * bar, seed=12345)
    bass_notes = [45, 41, 48, 43]
    pads = [[57, 60, 64], [57, 60, 65], [55, 60, 64], [55, 59, 62]]
    arp = [0, 1, 2, 3, 2, 1, 2, 1]

    def pad(start, hold, note):
        attack, release, level = 0.9, 1.6, 0.045
        f = freq(note); count = int(round((hold + release) * rate)); s0 = int(round(start * rate))
        t = np.arange(count) / rate
        env = np.clip(t / attack, 0, 1) * np.where(t > hold, np.exp(-(t - hold) * 4 / release), 1)
        cutoff = 900 + 500 * np.sin((start + t) * 0.4)
        a = 1 - np.exp(-TAU * cutoff / rate)
        for v, (det, pan) in enumerate(zip((-0.006, 0, 0.006), (0.2, 0.5, 0.8))):
            saw = saw_voice(rate, f * (1 + det), count, v * 0.31)
            low = np.empty(count); y = 0.0
            for i in range(count):
                y += (saw[i] - y) * a[i]; low[i] = y
            s = low * env * level
            L.add(L.ducked[0], s0, s * math.sqrt(1 - pan)); L.add(L.ducked[1], s0, s * math.sqrt(pan))

    def bass_(start, dur, note):
        f = freq(note); count = int(round(dur * rate)); t = np.arange(count) / rate
        sine = np.sin(TAU * f / rate * np.arange(1, count + 1))
        warm = np.tanh(sine * 2.2) * 0.45 + sine * 0.55
        env = np.clip(t / 0.006, 0, 1) * (0.65 + 0.35 * np.exp(-t * 12)) * np.clip((dur - t) / 0.03, 0, 1)
        s = warm * env * 0.2; s0 = int(round(start * rate))
        L.add(L.ducked[0], s0, s); L.add(L.ducked[1], s0, s)

    def kick(start):
        count = int(round(0.35 * rate)); t = np.arange(count) / rate
        ph = np.cumsum((44 + 90 * np.exp(-t * 28)) / rate)
        s = np.sin(TAU * ph) * np.exp(-t * 9) * np.clip(t * 800, 0, 1) * 0.42; s0 = int(round(start * rate))
        L.add(L.dry[0], s0, s); L.add(L.dry[1], s0, s)

    def hat(start, accent):
        count = int(round(0.05 * rate)); t = np.arange(count) / rate
        n = L.noise(count); high = n - np.concatenate([[0], n[:-1]])
        s = high * np.exp(-t * 70) * 0.05 * accent; s0 = int(round(start * rate))
        L.add(L.dry[0], s0, s * 0.8); L.add(L.dry[1], s0, s)

    def clap(start):
        count = int(round(0.18 * rate)); t = np.arange(count) / rate
        n = L.noise(count); low = one_pole(n, 0.35); band = one_pole(low, 0.08)
        s = (low - band) * np.exp(-t * 22) * 0.07; s0 = int(round(start * rate))
        L.add(L.dry[0], s0, s); L.add(L.dry[1], s0, s)

    def pluck(start, note, scale):
        f = freq(note); count = int(round(0.45 * rate)); t = np.arange(count) / rate
        echo = int(round(beat * 0.75 * rate))
        phase = f / rate * np.arange(1, count + 1); p = phase % 1
        tri = 4 * np.abs(p - 0.5) - 1
        s = (tri * 0.75 + np.sin(4 * math.pi * phase) * 0.25) * np.exp(-t * 9) * np.clip(t * 1500, 0, 1) * 0.06 * scale
        s0 = int(round(start * rate))
        L.add(L.dry[0], s0, s * 0.75); L.add(L.dry[1], s0, s * 0.75)
        L.add(L.dry[0], s0 + echo, s * 0.4); L.add(L.dry[1], s0 + echo * 2, s * 0.22); L.add(L.dry[0], s0 + echo * 3, s * 0.12)

    for b in range(bars):
        chord = (b // 2) % 4; bs = b * bar
        if b % 2 == 0:
            for note in pads[chord]: pad(bs, bar * 2, note)
        for i in range(8): bass_(bs + i * beat * 0.5, beat * 0.5, bass_notes[chord] + (12 if i == 7 else 0))
        for bt in range(4):
            at = bs + bt * beat
            if bt % 2 == 0: kick(at); L.kicks.append(at)
            hat(at + beat * 0.5, 1 if bt % 2 == 1 else 0.7)
            if b >= 8 and bt % 2 == 1: clap(at)
        if b >= 8:
            pd = pads[chord]; notes = [pd[0] + 12, pd[1] + 12, pd[2] + 12, pd[0] + 24]
            for i in range(16):
                pluck(bs + i * beat * 0.25, notes[arp[i % 8]], 0.4 + 0.6 * i / 16 if b == 8 else 1)
    return L.mix(0.4, 0.12), rate


# ---------------- VictoryMusic ----------------
def victory_music():
    rate, bpm, bars = 32000, 120, 16
    beat = 60 / bpm; bar = beat * 4
    L = Loop(rate, bars * bar, seed=24680)
    prog = [0, 1, 2, 3, 0, 1, 3, 1]; bass_notes = [36, 43, 45, 41]
    pads = [[60, 64, 67], [59, 62, 67], [60, 64, 69], [60, 65, 69]]
    stabs = [0, 1.5, 2.5]
    melody = [(8, 0, 1, 67), (8, 1, 1, 72), (8, 2, 1.5, 76), (8, 3.5, 0.5, 74), (9, 0, 1.5, 74), (9, 1.5, 0.5, 71), (9, 2, 2, 67),
              (10, 0, 1, 69), (10, 1, 1, 72), (10, 2, 1, 76), (10, 3, 1, 79), (11, 0, 1.5, 77), (11, 1.5, 0.5, 76), (11, 2, 2, 74),
              (12, 0, 1, 76), (12, 1, 1, 79), (12, 2, 2, 84), (13, 0, 1, 83), (13, 1, 1, 79), (13, 2, 2, 74),
              (14, 0, 1, 77), (14, 1, 1, 81), (14, 2, 1, 79), (14, 3, 1, 77), (15, 0, 3, 79), (15, 3, 0.5, 74), (15, 3.5, 0.5, 71)]

    def pad(start, hold, note):
        attack, release, level, cutoff = 0.08, 0.5, 0.03, 1800
        f = freq(note); count = int(round((hold + release) * rate)); s0 = int(round(start * rate))
        t = np.arange(count) / rate; a = 1 - math.exp(-TAU * cutoff / rate)
        env = np.clip(t / attack, 0, 1) * np.where(t > hold, np.exp(-(t - hold) * 5 / release), 1)
        for v, (det, pan) in enumerate(zip((-0.007, 0, 0.007), (0.15, 0.5, 0.85))):
            low = one_pole(saw_voice(rate, f * (1 + det), count, v * 0.27), a)
            s = low * env * level
            L.add(L.ducked[0], s0, s * math.sqrt(1 - pan)); L.add(L.ducked[1], s0, s * math.sqrt(pan))

    def brass(start, hold, note, scale, pan):
        release, level = 0.12, 0.05
        f = freq(note); count = int(round((hold + release) * rate)); s0 = int(round(start * rate))
        t = np.arange(count) / rate
        vib = 1 + 0.004 * np.sin(TAU * 5.5 * t) * np.clip((t - 0.25) * 4, 0, 1)
        p1 = np.cumsum(f * vib / rate) % 1; p2 = (0.5 + np.cumsum(f * vib * 1.006 / rate)) % 1
        saw = (2 * p1 - 1) + (2 * p2 - 1)
        cutoff = np.minimum(f * 2.5 + 3200 * np.exp(-t * 7) * np.clip(t * 60, 0, 1), 9000)
        a = 1 - np.exp(-TAU * cutoff / rate)
        low2 = np.empty(count); y1 = y2 = 0.0
        for i in range(count):
            y1 += (saw[i] - y1) * a[i]; y2 += (y1 - y2) * a[i]; low2[i] = y2
        env = np.clip(t / 0.015, 0, 1) * np.where(t > hold, np.exp(-(t - hold) * 5 / release), 1)
        s = low2 * env * level * scale; pan = min(1, max(0, pan))
        L.add(L.ducked[0], s0, s * math.sqrt(1 - pan)); L.add(L.ducked[1], s0, s * math.sqrt(pan))

    def bass_(start, dur, note):
        f = freq(note); count = int(round(dur * rate)); t = np.arange(count) / rate
        sine = np.sin(TAU * f / rate * np.arange(1, count + 1))
        warm = np.tanh(sine * 2.5) * 0.5 + sine * 0.5
        env = np.clip(t / 0.005, 0, 1) * (0.6 + 0.4 * np.exp(-t * 14)) * np.clip((dur - t) / 0.02, 0, 1)
        s = warm * env * 0.18; s0 = int(round(start * rate))
        L.add(L.ducked[0], s0, s); L.add(L.ducked[1], s0, s)

    def kick(start):
        count = int(round(0.3 * rate)); t = np.arange(count) / rate
        ph = np.cumsum((48 + 120 * np.exp(-t * 32)) / rate)
        s = np.sin(TAU * ph) * np.exp(-t * 10) * np.clip(t * 800, 0, 1) * 0.45; s0 = int(round(start * rate))
        L.add(L.dry[0], s0, s); L.add(L.dry[1], s0, s)

    def hat(start, seconds, accent):
        count = int(round(seconds * rate)); t = np.arange(count) / rate
        n = L.noise(count); high = n - np.concatenate([[0], n[:-1]])
        s = high * np.exp(-t * 4 / seconds) * 0.045 * accent; s0 = int(round(start * rate))
        L.add(L.dry[0], s0, s * 0.85); L.add(L.dry[1], s0, s)

    def clap(start):
        count = int(round(0.2 * rate)); t = np.arange(count) / rate
        n = L.noise(count); low = one_pole(n, 0.4); band = one_pole(low, 0.08)
        flutter = np.where(t < 0.025, np.where((t % 0.0085) < 0.004, 1, 0.3), 1)
        s = (low - band) * np.exp(-t * 18) * flutter * 0.1; s0 = int(round(start * rate))
        L.add(L.dry[0], s0, s); L.add(L.dry[1], s0, s)

    def crash(start):
        count = int(round(1.8 * rate)); t = np.arange(count) / rate
        n = L.noise(count); high = n - np.concatenate([[0], n[:-1]])
        s = high * np.exp(-t * 2.6) * np.clip(t * 2000, 0, 1) * 0.05; s0 = int(round(start * rate))
        L.add(L.dry[0], s0, s); L.add(L.dry[1], s0, s * 0.9)

    for b in range(bars):
        chord = prog[b % len(prog)]; bs = b * bar; second = b >= bars // 2
        for note in pads[chord]: pad(bs, bar, note)
        for i in range(8): bass_(bs + i * beat * 0.5, beat * 0.5, bass_notes[chord] + (12 if i % 2 == 1 else 0))
        for bt in range(4):
            at = bs + bt * beat
            kick(at); L.kicks.append(at)
            if bt % 2 == 1: clap(at)
            hat(at + beat * 0.5, 0.12, 1); hat(at, 0.03, 0.45)
        if b % 8 == 0: crash(bs)
        for st in stabs:
            for note in pads[chord]:
                brass(bs + st * beat, beat * 0.35, note, 0.55 if second else 0.85, 0.5 + (note - 64) * 0.04)
    for (b, sb, ln, note) in melody:
        start = b * bar + sb * beat; hold = ln * beat
        brass(start, hold * 0.92, note, 1, 0.5); brass(start, hold * 0.92, note - 12, 0.35, 0.5)
    return L.mix(0.3, 0.08), rate


# ---------------- TensionMusic ----------------
def tension_music():
    rate, bpm, bars = 32000, 128, 8
    beat = 60 / bpm; bar = beat * 4
    L = Loop(rate, bars * bar, seed=13579)
    roots = [45, 45, 41, 43, 45, 45, 41, 40]
    chords = [[69, 72, 76], [69, 72, 76], [65, 69, 72], [67, 71, 74], [69, 72, 76], [69, 72, 76], [65, 69, 72], [64, 68, 71]]
    arp = [0, 1, 2, 1, 0, 2, 1, 2]
    D, Y = L.ducked[0], L.dry[0]

    def drone(start, hold, note):
        count = int(round(hold * rate)); t = np.arange(count) / rate; f = freq(note)
        env = np.clip(t / 0.05, 0, 1) * np.clip((hold - t) / 0.05, 0, 1)
        L.add(D, int(round(start * rate)), np.sin(TAU * f * t) * env * 0.12)

    def bass_(start, hold, note, level):
        count = int(round((hold + 0.03) * rate)); t = np.arange(count) / rate; f = freq(note)
        wave = np.sin(TAU * f * t) + 0.5 * np.sin(2 * TAU * f * t)
        env = np.clip(t / 0.004, 0, 1) * np.exp(-t * 6) * np.clip((hold + 0.03 - t) / 0.03, 0, 1)
        L.add(D, int(round(start * rate)), np.tanh(2.2 * wave) * env * 0.22 * level)

    def kick(start):
        count = int(round(0.25 * rate)); t = np.arange(count) / rate
        ph = np.cumsum(TAU * (48 + 110 * np.exp(-t * 35)) / rate)
        L.add(Y, int(round(start * rate)), np.sin(ph) * np.exp(-t * 14) * np.clip(t * 3000, 0, 1) * 0.5)

    def hat(start, level):
        count = int(round(0.05 * rate)); t = np.arange(count) / rate
        n = L.noise(count); high = n - np.concatenate([[0], n[:-1]])
        L.add(Y, int(round(start * rate)), high * np.exp(-t * 70) * 0.05 * level)

    def pluck(start, note):
        count = int(round(0.22 * rate)); t = np.arange(count) / rate; f = freq(note)
        wave = np.sin(TAU * f * t) + 0.3 * np.sin(3 * TAU * f * t)
        L.add(Y, int(round(start * rate)), wave * np.exp(-t * 18) * np.clip(t * 2000, 0, 1) * 0.05)

    for b in range(bars):
        bs = b * bar; root = roots[b]
        drone(bs, bar, root - 12)
        for i in range(8): bass_(bs + i * beat * 0.5, beat * 0.42, root, 1 if i % 2 == 0 else 0.7)
        for bt in range(4): kick(bs + bt * beat)
        for s in range(16): hat(bs + s * beat * 0.25, 1 if s % 4 == 2 else 0.45)
        if b >= bars // 2:
            for s in range(16): pluck(bs + s * beat * 0.25, chords[b][arp[s % 8]] + (12 if s % 8 >= 6 else 0))
    beat_samples = int(round(beat * rate))
    since = (np.arange(L.n) % beat_samples) / rate
    data = D * (1 - 0.4 * np.exp(-since / 0.07)) + Y
    data *= 0.85 / np.max(np.abs(data))
    return (data, data), rate


# ---------------- GameSfx.LoadingLoop ----------------
def loading_loop():
    rate = 44100; t = np.arange(int(math.ceil(4 * rate))) / rate
    tone = lambda f: np.sin(TAU * f * t)
    breathe = 0.75 + 0.25 * tone(0.5)
    pad = (tone(110) * 0.35 + tone(110.25) * 0.25 + tone(164.75) * 0.2 + tone(220) * 0.18
           + tone(261.75) * 0.14 * (0.5 + 0.5 * tone(0.25)) + tone(329.5) * 0.1 * (0.5 - 0.5 * tone(0.25)))
    data = np.tanh(pad * breathe)
    data *= 0.9 / np.max(np.abs(data))
    return (data, data), rate

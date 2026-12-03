import math, numpy as np
from scipy import signal
R = 44100
def a_weight_sos():
    f1, f2, f3, f4 = 20.598997, 107.65265, 737.86223, 12194.217
    A1000 = 1.9997
    nums = [(2*np.pi*f4)**2 * (10**(A1000/20)), 0, 0, 0, 0]
    dens = np.polymul([1, 4*np.pi*f4, (2*np.pi*f4)**2], [1, 4*np.pi*f1, (2*np.pi*f1)**2])
    dens = np.polymul(np.polymul(dens, [1, 2*np.pi*f3]), [1, 2*np.pi*f2])
    b, a = signal.bilinear(nums, dens, R)
    return signal.tf2sos(b, a)
SOS = a_weight_sos()
def db(x): return 20*math.log10(max(x, 1e-12))
def metrics(x, loop=False):
    y = signal.sosfilt(SOS, np.tile(x, 3) if loop else np.concatenate([x, np.zeros(R//10)]))
    if loop: y = y[len(x):2*len(x)]
    out = {"rms": db(np.sqrt(np.mean(y**2)))}
    for w in (0.05, 0.125, 0.4):
        n = int(w*R); c = np.convolve(y**2, np.ones(n)/n, mode='valid') if len(y) > n else np.array([np.mean(y**2)])
        out[f"max{int(w*1000)}"] = db(np.sqrt(c.max()))
    return out

"""The music loops' long-term loudness (A-weighted, both channels), against the sniper shot's loudest 125 ms
at default volumes, and the level each loop plays at in the game. Run: python3 music_levels.py (about a minute)"""
import numpy as np
from scipy import signal
import clips, music
from measure import SOS, db, metrics

REF = metrics(clips.sniper())["max125"] + db(0.16)

def long_term(channels, rate):
    total = 0.0
    for x in channels:
        if rate != 44100: x = signal.resample_poly(x, 441, rate // 100)
        y = signal.sosfilt(SOS, np.tile(x, 2))[len(x):]
        total += np.mean(y ** 2)
    return db(np.sqrt(total / len(channels))) - REF

if __name__ == "__main__":
    for name, make in [("menu", music.menu_music), ("victory", music.victory_music), ("tension", music.tension_music), ("loading", music.loading_loop)]:
        channels, rate = make()
        print(f"{name:8s} {long_term(channels, rate):+6.1f} dB at volume 1")

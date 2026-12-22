# Audio levels

Measures Capshots' synthesized sounds so the mix is set from loudness rather than by ear. The clips are
Python ports of the C# that makes them (`clips.py`, `gamesfx.py`): change both together.

The measure is the loudest 125 ms of the clip, A-weighted (`measure.py`), in dB against the sniper shot
at `PlayerSounds.shotVolume`. `calibrate.py` checks it against the targets documented in `PlayerSounds`
(guns, reload, landing, hover); it reproduces them to about 0.5 dB on average.

    python3 calibrate.py   # the measure against PlayerSounds' documented levels
    python3 levels.py      # every other clip: its level at volume 1, its target and the volume for it
                           # (Outbreak's cues one row per place they play from)
    python3 music_levels.py  # the music loops' long-term loudness (about a minute)

Seeded noise uses `clips.NetRandom`, the same generator as the game's `System.Random(seed)`, so noisy clips match
the game sample for sample; a port only drifts when the C# changes without it. Needs numpy and scipy. 3D sounds are measured as heard within 2 m (full volume). Music (`music.py`) is measured
over the whole loop (A-weighted, both channels) on the same scale; with the music volume at full the
menu and victory loops sit about 9 dB under a sniper shot's peak, the lobby, range and final-stretch loops
about 19 to 17 dB under, the loading pad about 14. The jump thrust and grab sounds are in `clips.py`.

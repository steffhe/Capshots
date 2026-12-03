# Audio levels

Measures Capshots' synthesized sounds so the mix is set from loudness rather than by ear. The clips are
Python ports of the C# that makes them (`clips.py`, `gamesfx.py`): change both together.

The measure is the loudest 125 ms of the clip, A-weighted (`measure.py`), in dB against the sniper shot
at `PlayerSounds.shotVolume`. `calibrate.py` checks it against the targets documented in `PlayerSounds`
(guns, reload, landing, hover); it reproduces them to about 0.5 dB on average.

    python3 calibrate.py   # the measure against PlayerSounds' documented levels
    python3 levels.py      # every other clip: its level at volume 1, its target and the volume for it

Needs numpy and scipy. 3D sounds are measured as heard within 2 m (full volume). Not covered: the music
loops (MenuMusic, VictoryMusic, TensionMusic, the loading pad), the jump thrust and the grab sounds.

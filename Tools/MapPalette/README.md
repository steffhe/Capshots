# Map palette

The shared colours for every stage. The rules are in [docs/gameplay/maps.md](../../docs/gameplay/maps.md#map-style).

- `palette.py`: the colours. Imported by `Tools/PrototypeMap/generate.py` and `Tools/OfficeMap/generate.py`; mirrored by hand in `Assets/Editor/TestSite07/Kit.cs`.
- `apply.py`: writes the palette into the saved assets (Test Site 07 materials from `Kit.cs`, Proving Ground and the StarterAssets grid materials, and the SimplePoly town texture). Needs Pillow.
- `source/sptp_Main_Texture.png`: the town texture as the asset pack shipped it. `apply.py` always recolours from this, so running it again doesn't compound. It's outside `Assets/` so Unity doesn't import it.

After changing the palette: `python3 Tools/PrototypeMap/generate.py --preview` and `python3 Tools/MapPalette/apply.py`.

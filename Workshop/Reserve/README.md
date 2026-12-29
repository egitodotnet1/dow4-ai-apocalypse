# Eldar and Tyranids · Reserve collection

[Download the models, offline viewer and tools](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/reserve-0.1.0/AIA-Workshop-Reserve-01.zip) · [SHA-256](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/reserve-0.1.0/SHA256SUMS) · [Credits](Notices/CREDITS.md)

Extract the ZIP outside the game. Open `Workshop/Reserve/Review.html` in a browser with WebGL 2. The file includes its own models, skins and paint masks. It works offline. You can also open the individual GLBs in a desktop model viewer.

These models are ready for art and motion review. The package leaves the separate Council .6 roster, costs, buildings and recruitment untouched. No live match has been tested for this set.

| Vyper | Fire Prism |
| --- | --- |
| ![Vyper preview](Portraits/eldar_vypers.png) | ![Fire Prism preview](Portraits/eldar_fire_prism.png) |
| **Trygon** | **Tervigon** |
| ![Trygon preview](Portraits/tyranids_trygon.png) | ![Tervigon preview](Portraits/tyranids_carnifex_tervigon.png) |

## Review a model

Drag or touch to orbit. Scroll or pinch to zoom. **Rig** overlays the skeleton. **Frame pose** recentres the current frame. Use the arrow buttons to step a paused animation. When the canvas has focus, Space controls playback, comma and period step through frames, and F frames the pose.

Try the Vyper's missile launcher with `fire_missile_launcher` or switch the Fire Prism to `fire_fire_prism`. Compare the Trygon's `move_1_1` with `idle_1`. Watch the Tervigon's front limbs with `fb_melee_attack_01` and the scything claws selected. The viewer presents the recorded keys at source frame times. Playback may skip displayed frames if a device is slow. Pause and scrub to inspect one frame at a time.

The part selector groups meshes using recorded visibility keys. **All exported parts** may overlap mutually exclusive upgrades. The original GLB default includes every exported part on both Eldar vehicles. The viewer starts with one weapon choice per vehicle. WHE conditions, markers, fine material detail, effects and combat state still need runtime review. The viewer shows illustrative team colours from five editable channels. **Original albedo** shows the source colour map under the same studio lighting. The shield on both Eldar vehicles has no separate team mask.

| GLB | Skeletal clips | Sidecar only | Frames checked | PNGs | Max vertex error |
| --- | ---: | ---: | ---: | ---: | ---: |
| [Vyper](eldar_vypers/eldar_vypers.glb) | 13 | 11 | 953 | 33 | 5.35e-07 |
| [Fire Prism](eldar_fire_prism/eldar_fire_prism.glb) | 14 | 4 | 611 | 32 | 3.71e-07 |
| [Trygon](tyranids_trygon/tyranids_trygon.glb) | 33 | 0 | 3,083 | 8 | 1.67e-06 |
| [Tervigon](tyranids_carnifex_tervigon/tyranids_carnifex_tervigon.glb) | 62 | 8 | 5,968 | 50 | 1.4e-06 |

[Clip index](clips.tsv) · [Unit records](units.json) · [Eight WHM/WHE fingerprints](Evidence/pairs.tsv) · [Readback](Evidence/readback.json) · [Browser checks](Evidence/browser.json)

## What was converted

- The Vyper and Fire Prism use twelve WHE references to the Falcon. The importer transfers the local motion relative to the original rest pose onto matching target joints. Seven provider-only tracks across the two death clips stay in `model.json`. They have no corresponding target joint.
- The Trygon's control box is rigidly attached to the neck. The checked profile omits only its untextured render surface. Its vertices, normals, UVs, triangles, joint and visibility information remain in `model.json`.
- The Tervigon keeps its own Lua assignment while sharing `carnifex_uber` with another entity. The selected pair comes from Ultimate Apocalypse 18955a Hotfix 2. The older Tyranids_Art variant stays separate.

The [strict restore](Evidence/strict.json) records the two unadapted binding failures. The [adapted restore](Evidence/adapted.json) checked all four pairs against trusted hashes, materials, local animation providers and entity assignments. The [independent Falcon comparison](Evidence/falcon.json) checked 625 joint frames and eleven rejection cases. The complete export compares 100,638,568 deformed vertices over 10,615 frames. The tolerance is 0.0005 source units per coordinate.

## Check your copy

From `Workshop/Reserve` with Python 3.10 or newer, run the following commands. The viewer builder requires a new output name.

```sh
python -I -B check.py
python -I -B build_viewer.py MyReview.html
```

The checker tests the GLB layout, joins every embedded albedo to its PNG, checks all converted file hashes, compares channel dimensions and verifies the recorded frame coverage. Each unit's `manifest.json` lists converted files and logical source names. Those source names document provenance. The original inputs are separate.

## Reproduce a conversion with local inputs

Use the [import guide](../../AIA/AIA-Sessions/Council/CloudImports/README.md) with NumPy, Pillow and your own authorized inputs. It documents `--aia-adapt`, `--require-active` and `--all-frames`. The [selective restore guide](../../AIA/AIA-Sessions/Council/RestoreAcceptance/README.md) covers complete local source checks. Point `--manifest` at `Evidence/pairs.tsv` for this revision. From the repository root, pass the original full local conversion directory to the separate comparison tool.

```sh
python -I -B Workshop/Reserve/compare_motion.py /path/to/full/local/conversion
```

Keep the [project terms](../../LICENSE), [component notices](../../THIRD-PARTY-NOTICES.md), [project credits](../../CREDITS.md) and [exporter credits](Notices/CREDITS.md) with the files.

# AIA CloudImports

Resolve a local Dawn of War WHM/WHE batch, copy only its dependencies, and export GLBs for offline review. The source bundle includes small **generated test fixtures**. Supply your own authorized assets. Nothing downloads, launches a game, installs content or publishes files.

## Reproduce the four workshop exports

The workshop uses `--aia-adapt` with the exact recorded pairs. Run the commands below from this folder with authorized local inputs. The W40k layer must supply the original `falcon_grav_tank.whm` and the required textures. `--require-active` enforces the selected Tervigon revision.

```sh
python -I -B import_wave.py convert --ua inputs/UltimateApocalypse_18955a_hotfix2 --tyranids inputs/Tyranids_Art --layer w40k=inputs/W40k --require-active --aia-adapt --all-frames --out work/units
python -I -B import_wave.py verify work/units --all-frames
```

By default the importer requires compatible source binds for external animations and a material for every surface. With `--aia-adapt` the two Eldar pairs and the Falcon provider must match their pinned hashes. Twelve external references transfer motion relative to the matching rest pose on the same joint chain. Seven provider-only tracks across two death clips stay in the sidecars. The option also allows the exact Trygon's rigid neck controller to stay in `model.json` without a visible proxy box. The Tervigon takes the standard path. For other sources, inspect the reported failure before adding any new profiles. The tool never changes the source modules.

The distributed converted-only set omits raw inputs. The `verify` command above reads your own complete local conversion, including its source subfolders. Use the independent converted file checker for the distributed set.

## Run the wave

Use Python 3.10 or newer. Conversion and the full tests need NumPy, Pillow and the included AIA `DoW4-UA-Port/tools` tree, including its `sm2` helpers. Put this folder at `AIA/AIA-Sessions/Council/CloudImports` or pass `--tools "path/to/DoW4-UA-Port/tools"` after the subcommand. Use a trusted copy of the scripts. Commands below run from the CloudImports folder.

Point `--ua` and `--tyranids` at separate loose mod roots, their `Data` folders, or individual ZIP or SGA files. Mixed-case `Data/art` paths and backslashes are supported. Repeat `--layer id=PATH` to supply additional local archives or loose dependency folders. Keep the output path short, new and outside source trees and game installations.

```sh
python -I -B import_wave.py scan --ua "inputs/UltimateApocalypse_18955a_hotfix2" --tyranids "inputs/Tyranids_Art"
python -I -B import_wave.py convert --ua "inputs/UltimateApocalypse_18955a_hotfix2" --tyranids "inputs/Tyranids_Art" --layer "base=inputs/base.sga" --out "work/wave01"
python -I -B import_wave.py verify "work/wave01" --all-frames
```

Omit the example `base` layer if the mod folders contain every dependency. Use `--only vyper --only fire_prism` or `--only trygon --only tervigon` to split the batch. `stage` accepts the same sources and output as `convert`, decodes and validates dependencies, and stops before GLB export. `scan` checks the actual pair bytes against the reference profile. It does not establish texture, clip or conversion success.

| Selector | Entity ID | Animator stem | Required source |
| --- | --- | --- | --- |
| `vyper` | `eldar_vypers` | `vyper_codex` | Ultimate Apocalypse |
| `fire_prism` | `eldar_fire_prism` | `fire_prism_codex` | Ultimate Apocalypse |
| `trygon` | `tyranids_trygon` | `trygon` | Tyranids_Art |
| `tervigon` | `tyranids_carnifex_tervigon` | `carnifex_uber` | Ultimate Apocalypse first, Tyranids_Art fallback |

`wave.json` pins full paths, uncompressed sizes and CRC32 for each WHM and WHE. A Tervigon keeps its own ID, Lua and output directory. Its shared animator never selects the Uber entity or its gameplay. `--require-active` rejects fallback use. A damaged override or mixed pair is an error. Use a reviewed custom `--profile` for another source revision. CRC and length identify the recorded revision, and SHA-256 fingerprints the selected bytes. Fingerprints do not establish ownership.

## Selection and provenance

- Sources are read-only. A case-insensitive virtual `Data` tree resolves paths before bytes are copied. Recognized UA content precedes Tyranids_Art, then additional layers in command-line order. The report lists displaced alternatives. Duplicate names at the winning priority fail. Separate full and flat candidates also fail. Point `--prefix id=Folder/Data` at a particular tree within a layer when a collection contains duplicate extracts.
- A folder indexes loose files only. Name each archive explicitly. SGA v2/v5 uses the project table reader and checks member size and CRC. Only the `data` drive is used. ZIP supports stored and deflated entries. `--index file.tsv` accepts the handoff columns `Archive`, `Path`, `Bytes`, `SHA256` in that order, checks selected payloads from matching ZIPs, and may be repeated. An inventory alone cannot satisfy a missing input. No installers, nested archives, whole restores or basename searches.
- Direct `GameData["entity_blueprint_ext"]["animator"]` assignments are checked with the project's non-executing Lua parser if the entity file is present. An absent Lua or inherited assignment is reported. Neither an absent Lua nor an inherited field replaces the pinned mapping. No Lua is executed.
- Lookup follows each used shader's reference. Within a layer an extensionless texture tries RSH, DDS, TGA, PNG in order. Optional team colour tries `_default.wtp` then `.wtp`. Missing or undecodable albedos block conversion. Missing optional masks are recorded. No gray placeholder or borrowed model is substituted.
- The importer resolves embedded clips, qualified `model.whm#clip` references, and bounded length-prefixed external model/clip records. For a known bare external motion, add a `clips` object to its unit in a **copy** of the profile. Each key names the requested clip, for example `"clips": {"swing": {"model": "art/ebps/races/lab/troops/motions.whm", "clip": "turn"}}`. An optional `"require_clips": ["idle", "swing"]` adds mandatory checks. The importer rejects unresolved references, cycles, incompatible supplied binds and ambiguous overrides. It never searches unrelated models for a clip by name. For unsupported layouts, retain the source and inspect it locally.
- `--credit "ua=Original author and release"` adds a layer credit. `--notice "ua=inputs/credits.txt"` attaches an original document and can be repeated. Recognized notices in the supplied roots and the project notices are retained. Check `unconfirmed_layer_credits` and all third-party terms before any redistribution. See [CREDITS.md](CREDITS.md).
- Unsafe relative paths, Windows device names, symlinks, junctions, encrypted ZIPs, bad checksums and invalid chunk ranges are refused. Selected files are limited to 128 MiB each and 512 MiB per unit. Use authorized, trusted source files. The format readers are not an isolation sandbox.

## What to inspect

Each successful unit has a `manifest.json` with source locations relative to the layer, SHA-256, CRC32, selections, credits and hashes of the outputs. `source/` contains unchanged selected bytes. `model.json` records raw bind poses, marker matrices, actions, visibility keys, clip origins and mesh groups. `convert` adds `<entity>.glb`, decoded `textures/` and `audit.json`. Keep the entire working directory private. It contains original material and diagnostic data. The source packaging command below never includes it.

The GLB uses the existing converter's X mirror and reversed triangle winding, with unit scale unchanged. It retains the source skeleton, rigid and skinned slices, original UVs and material groups. Separate scenes expose hidden slices and available embedded coarse meshes. No missing LOD is generated. Animation samples use the source parser's normalized frame times. Visibility-only clips remain in the sidecar. WHE logic and team-colour layers are not simulated in a viewer.

The audit reads GLB bytes back, compares positions, normals, UVs, indices, material bindings, weights, inverse binds, marker parents, image pixels and frame times, then compares bone and marker world transforms and deformed vertices at the first, middle and last frames of every skeletal clip. `--all-frames` compares each frame at every available level. The frame tolerance is 0.0005 source units per coordinate. `verify` repeats the comparisons from staged originals, without the input archives. Local review still covers marker orientation, surface fit, emitter placement, animation semantics and in-game behaviour. No detail fitting or live checks are implied.

Exit `0` means the requested operation succeeded for all selected units. Exit `1` means at least one unit failed. Other completed units are retained. Exit `2` indicates a setup, argument or batch error. Read the JSON on stdout or `report.json`. Setup errors go to stderr. Failed units do not leave partially published unit folders. Always choose a new output directory for a retry.

## Reproduce the tests and example

The example creates a small hinged card, an external clip in an SGA, an indexed ZIP of textures, and its own fixture profile. It never uses the wave's fingerprints. If installed separately, add `--tools "path/to/DoW4-UA-Port/tools"` to the tests, conversion and verification commands.

```sh
python -I -B tests/run.py
python -I -B examples/make_demo.py sample
python -I -B import_wave.py convert --profile sample/demo.json --layer card=sample/Loose --layer clips=sample/motions.sga --layer paint=sample/materials.zip --index sample/materials.tsv --out sample-result --all-frames
python -I -B import_wave.py verify sample-result --all-frames
python -I -B build_source_zip.py CloudImports.zip
```

The ZIP builder reads only its explicit text allowlist, with sorted paths, fixed timestamps and file modes. A new ZIP always contains a single `CloudImports/` folder. Preserve the notices unchanged.

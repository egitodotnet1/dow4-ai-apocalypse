# Building and inspecting the workshop

Start from the repository root or from an extracted `AIA-Workshop-Developer-01.zip`. The standalone archive includes the source tree, local indexes, motion controls and four Reserve GLBs. The larger unit packs, art, sounds, materials and model collections are separate downloads. Keep a separate, short working path for tests on Windows.

## A first offline check

Python 3.11 or newer can check every plugin source and the converter registry without loading the game.

```text
python -I -B tools/compile.py
python -I -B tools/check_models.py --source-only
python -I -B tools/materials.py
```

With NumPy and Pillow installed, run the full static mesh checks.

```text
python -I -B tools/check_models.py
python -I -B tools/budget.py Workshop/Reserve/eldar_fire_prism/eldar_fire_prism.glb
```

The [converter registry](../manifests/tools.tsv) records 83 source tools by group, byte size, hash and imports. Consult the imports for the tool you plan to use. Some pipelines also use OpenCV, Shapely, UnityPy or the Blender Python environment. Supply the authorized inputs those conversions require.

## Profile builds

The [source sets](../manifests/builds.json) record ordered inputs and embedded resources. The [build table](../manifests/profiles.tsv) lists the assembly for each profile and the kind of check performed. Pick **one revision of an assembly** for a test. Several profiles emit the same filename. A directory-wide compilation will mix incompatible generations.

| Profile | Purpose |
| --- | --- |
| `chaos-crown`, `vandea-map`, `vandea-terrain` | Matched Crown snapshot with its North Vandea map and snow terrain. Start here for this branch. |
| `chaos-undivided`, `chaos-legion` | Separate Chaos comparison builds. |
| `chaos-front`, `front-map`, `front-terrain` | Earlier coordinated front snapshot. |
| `classic-map`, `classic-terrain` | Earlier single-file implementations. Their source contains two unused map fields and one unassigned terrain field. |
| `titan-fit` | Titan visual alignment. The camera-frustum helper is included alongside the rig and pose code. |
| `titan-colours`, `titan-fixes`, `titan-walk`, `titan-warm` | Individual earlier Titan plugins for colour, adjustments, movement and warm-up. |

Use a local .NET 6 reference pack, a compatible Roslyn `csc.dll`, the `dotnet` host and BepInEx references corresponding to your game build. The BepInEx folder must contain both `core` and `interop`. The reference set used here had 369 interop DLLs and five core references. Game binaries, compiler binaries and SDK caches are excluded. Build into a fresh folder.

```text
python -I -B tools/compile.py chaos-crown --ref refs/net6.0 --csc compiler/csc.dll --bepinex refs/BepInEx --out builds/crown
```

The eight ordered Crown and front comparisons reproduced their recorded DLL hashes with the original references. The seven earlier plugin builds use a new workshop reference compiled from these sources. Different compiler and interop versions can change the result. The earlier SDK project files take a `GameDir` MSBuild property pointing to a folder with the required BepInEx references. The hash comparison uses `tools/compile.py`.

All profiles are for isolated development. Plugin compilation alone cannot validate game loading, animation transitions, effects, pathfinding or balance. Read [the separate helper guide](../Thunderhawk/README.md) for the two Chaos Thunderhawk replacements. The [Sunreach source and build guide](../AIA/AIA-Sessions/SunreachConquest/README.md) includes the separate runtime package, credits, controls, and the recipe for its mechanical sound layers.

## Models, paint and animation

The [Dawn of War conversion guide](../AIA/AIA-Sessions/Council/CloudImports/README.md) explains how to provide authorized sources and run the conversion and verification steps. The fitted vehicle profile uses `--aia-adapt`. Keep it separate from the original control. The [Reserve guide](../Workshop/Reserve/README.md) identifies the motion donors and remaining limits.

For a static scene export, choose a new output directory.

```text
python -I -B AIA/DoW4-UA-Port/tools/glb2mkm.py Workshop/Reserve/tyranids_carnifex_tervigon/tyranids_carnifex_tervigon.glb work/tervigon example --scene default
```

Specify `--scene default` or a zero-based index to isolate a scene. The original `all` behavior remains the default if the option is omitted. The Tervigon yields 6,014 triangles in its default scene and 10,717 across all roots including alternate equipment. Use the intended scene when planning costs. The exported static pose does not replace a skinned master.

[The motion auditor](../AIA/AIA-Sessions/Lead2/Labs/Motion/README.md) contains a working example, five expected failures and the configuration reference. [The performance guide](performance.md) explains projected size, degenerate faces, repeated indices and texture budgets. [The studio](studio.md) pairs models with original-resolution imagery. [The materials guide](materials.md) explains how to rebuild historical directories and shared files. [The audio guide](audio.md) lists event maps and the bank verifier.

## Unity editor sources

The [editor file list](../manifests/editors.tsv) identifies two optional source components under `AIA/DoW4-UA-Port/unity`. They require their own compatible project and authorized editor dependencies. Their Unity execution remains unverified.

- `AIA_MapTool/Assets/AIAMapTool/Editor` supplies the layout window, sidecar writer, validation, plan renderer and batch reader. The source expects paired map and blocker JSON inputs under `AIA/DoW4-UA-Port/maps`. Supply your own compatible pair. The two legacy example map stems referenced by the batch method are not bundled with this editor. Use a copy of a project because running the batch writes reports.
- `AIA_Titans/Assets/Editor/AIABuild.cs` needs Unity Addressables and the King Art Army Painter API. It resolves the `apdata`, `audio` and `aia_catalog` folders in a project-local `Staging` directory. Existing command-line overrides are supported. Its build step changes the chosen Unity project and writes the output catalogue. Use a disposable development project.

## Reuse

Retain the [project license](../LICENSE), [creator and donor credits](../CREDITS.md), [third-party notices](../THIRD-PARTY-NOTICES.md) and component-specific terms. The workshop provides source and converted mod content. Supply the original games and external runtimes separately.

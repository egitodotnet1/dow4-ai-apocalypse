# Workshop archive inventory

**These downloads have been withdrawn.** The links, file lists and checksums below document the last published ZIPs. Use `--verify` for existing files. The ZIPs contain the terms shipped with those archives. The current source uses the [Demeisen No Claude License 1.0](../LICENSE).

[GitHub release](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/tag/workshop-2026.12) · [ZIP hashes](../manifests/SHA256SUMS.txt) · [Member hashes](../manifests/contents.tsv) · [Credits](../CREDITS.md)

The 93 ZIPs total **43.13 GB**. The 33 individual studio packs overlap the project volumes. The `main` group leaves out those convenience packs and totals **38.33 GB**. A single project is usually enough. The table shows compressed sizes in decimal MB, followed by the first 16 characters of each hash. Use the full SHA-256 for verification.

## Using the optional client

The [download client](../download.py) runs from a Git checkout with Python 3.11 or newer. It reads [the release manifest](../manifests/downloads.json). Run it without arguments to list every archive. Listing a group never downloads files. A group fetch requires `--download`. `--verify` works offline. Verified files in the selected directory are reused.

```text
python -I -B download.py --groups
python -I -B download.py --group units-guard
python -I -B download.py --group units-guard --download --folder downloads
python -I -B download.py --group units-guard --verify --folder downloads
python -I -B download.py AIA-Workshop-Developer-01.zip --download --extract work/kit
```

The default folder is `Downloads` inside the checkout. Choose a new output folder when extracting an archive. Every ZIP includes credits and instructions for that project. For a multi-volume set, keep each README with its volume. The artwork gallery, Keeper, Originals 06 and Orks bundles each have their own `Artwork.tsv` at the root. Extract those bundles separately to preserve all four indexes. For material sets, use the [offline restorer](materials.md) with the original ZIPs.

## Workshop

Choose a standalone project or an offline reference kit.

Group `workshop` · 6 ZIPs · 2,068.9 MB

| Direct download | Contents | MB | SHA-256 prefix |
| --- | --- | ---: | --- |
| [AIA-Workshop-Developer-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Workshop-Developer-01.zip) | Developer source, 15 profiles, converters, editor tools, offline indexes, motion controls and Reserve GLBs. | 141.9 | `25176ee902ce62ca` |
| [AIA-Workshop-Artwork-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Workshop-Artwork-01.zip) | Model studio · full-resolution artwork, project views and offline comparison gallery | 443.1 | `016a3fd11c86e4a8` |
| [AIA-Workshop-Reserve-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Workshop-Reserve-01.zip) | Eldar and Tyranid reserve. Four converted GLBs, 122 clips, team masks, offline viewer, converter, tests and credits. | 38.3 | `edf33ea2803c071c` |
| [AIA-Workshop-Gunship-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Workshop-Gunship-01.zip) | Chaos gunship paint comparison with the nine legion palettes, two source skins, two texture versions, offline viewer, C# source and independent browser checks. | 7.7 | `47bd1482a8aafd2c` |
| [AIA-Workshop-Keeper-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Workshop-Keeper-01.zip) | Crowned Keeper · portable masters, Crown05 and historical Chitin08 source views | 600.7 | `a646be4edb9a8dd5` |
| [AIA-Workshop-Sunreach-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Workshop-Sunreach-01.zip) | Sunreach Conquest and F30 Castigator. Complete development snapshot with two rebuilt mechanical banks, 458 C# inputs, 135 runtime files and offline checks. | 837.2 | `c34dec3a10b3525d` |

## Chaos Thunderhawk

Check both supported profiles and keep your original helper outside the plugins folder.

Group `chaos` · 1 ZIP · 2.7 MB

| Direct download | Contents | MB | SHA-256 prefix |
| --- | --- | ---: | --- |
| [AIA-Chaos-Thunderhawk-0.8.104.2-0.8.105.2.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Chaos-Thunderhawk-0.8.104.2-0.8.105.2.zip) | Chaos Thunderhawk paint helper, two alternative builds with C# source and offline tests. | 2.7 | `982649ef411926bf` |

## Faction and environment volumes

Consult the [unit file index](../manifests/unit-files.tsv) for paths and hashes. Keep volume READMEs separate.

Group `units` · 9 ZIPs · 5,121.9 MB

| Direct download | Contents | MB | SHA-256 prefix |
| --- | --- | ---: | --- |
| [AIA-Units-Atlas-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Units-Atlas-01.zip) | Map workshop · 1/1 | 400.3 | `5f3a715dd90e243d` |
| [AIA-Units-Chaos-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Units-Chaos-01.zip) | Chaos Undivided · 1/2 | 1,134.7 | `ce7d0dbb607cff15` |
| [AIA-Units-Chaos-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Units-Chaos-02.zip) | Chaos Undivided · 2/2 | 117.3 | `dbe6c38a0acd2480` |
| [AIA-Units-Forge-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Units-Forge-01.zip) | Titan foundry · 1/1 | 44.3 | `ca1eda37cfab3aac` |
| [AIA-Units-Four-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Units-Four-01.zip) | Four individual projects · 1/1 | 400.1 | `e01ff181331a0c64` |
| [AIA-Units-Guard-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Units-Guard-01.zip) | Imperial Guard · 1/3 | 1,143.5 | `3b9f9a84e348ffcb` |
| [AIA-Units-Guard-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Units-Guard-02.zip) | Imperial Guard · 2/3 | 1,225.2 | `53f35a5a3d42dc11` |
| [AIA-Units-Guard-03.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Units-Guard-03.zip) | Imperial Guard · 3/3 | 426.1 | `5f451e3587aff99a` |
| [AIA-Units-Legion-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Units-Legion-01.zip) | Legion workshop · 1/1 | 230.4 | `6a0f037f2343c4c3` |

## Unit audio

See the [bank and event guide](audio.md) for the matching manifests.

Group `audio` · 3 ZIPs · 1,216.1 MB

| Direct download | Contents | MB | SHA-256 prefix |
| --- | --- | ---: | --- |
| [AIA-Audio-Chaos-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Audio-Chaos-01.zip) | Chaos · converted unit voices and effects | 803.2 | `c15db65a30ad67ce` |
| [AIA-Audio-Guard-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Audio-Guard-01.zip) | Guard · converted unit voices and effects | 302.5 | `55537c8bf0c29848` |
| [AIA-Audio-Legion-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Audio-Legion-01.zip) | Legion · converted unit voices | 110.4 | `4169b43435129570` |

## Model library

The [model register](../manifests/models.tsv) lists every editable model. Check [alternate paths](../manifests/alternate-paths.tsv) when a second name refers to an identical file.

Group `models` · 30 ZIPs · 21,663.7 MB

| Direct download | Contents | MB | SHA-256 prefix |
| --- | --- | ---: | --- |
| [AIA-Models-Castigator-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Castigator-01.zip) | Castigator · 1/3 | 478.9 | `b0778edc960f47f6` |
| [AIA-Models-Castigator-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Castigator-02.zip) | Castigator · 2/3 | 435.6 | `87d9824b5edf866f` |
| [AIA-Models-Castigator-03.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Castigator-03.zip) | Castigator · 3/3 | 334.2 | `667d245cf23257a9` |
| [AIA-Models-Dies-Irae-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Dies-Irae-01.zip) | Dies Irae · 1/6 | 1,124.3 | `113436321c9e9aec` |
| [AIA-Models-Dies-Irae-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Dies-Irae-02.zip) | Dies Irae · 2/6 | 414.0 | `ee42c933477897f0` |
| [AIA-Models-Dies-Irae-03.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Dies-Irae-03.zip) | Dies Irae · 3/6 | 1,179.9 | `d133568a4edd943b` |
| [AIA-Models-Dies-Irae-04.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Dies-Irae-04.zip) | Dies Irae · 4/6 | 1,145.5 | `e076a2a5edb3acb9` |
| [AIA-Models-Dies-Irae-05.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Dies-Irae-05.zip) | Dies Irae · 5/6 | 1,140.8 | `82e0dd2b33ca05b8` |
| [AIA-Models-Dies-Irae-06.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Dies-Irae-06.zip) | Dies Irae · 6/6 | 654.3 | `37b69388b4d82559` |
| [AIA-Models-Fittings-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Fittings-01.zip) | Fittings and workshop studies · 1/1 | 5.2 | `9cb3b96f3dfc6187` |
| [AIA-Models-Fleet-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Fleet-01.zip) | Fleet workshop · 1/4 | 382.4 | `7d76b10983e6d923` |
| [AIA-Models-Fleet-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Fleet-02.zip) | Fleet workshop · 2/4 | 1,129.9 | `424d113280c53f7e` |
| [AIA-Models-Fleet-03.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Fleet-03.zip) | Fleet workshop · 3/4 | 1,003.2 | `0456ffdacabbb9b4` |
| [AIA-Models-Fleet-04.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Fleet-04.zip) | Fleet workshop · 4/4 | 223.2 | `329e70ba08d6e1bf` |
| [AIA-Models-Imperial-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Imperial-01.zip) | Imperial Titans and aircraft · 1/2 | 976.5 | `a8335ea7930a887f` |
| [AIA-Models-Imperial-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Imperial-02.zip) | Imperial Titans and aircraft · 2/2 | 426.3 | `2eda602f424ffc8f` |
| [AIA-Models-Legion-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Legion-01.zip) | Chaos Legion and Keepers · 1/3 | 800.2 | `5b0d5118907dc008` |
| [AIA-Models-Legion-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Legion-02.zip) | Chaos Legion and Keepers · 2/3 | 860.1 | `9ad425fb1a67dfb2` |
| [AIA-Models-Legion-03.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Legion-03.zip) | Chaos Legion and Keepers · 3/3 | 97.7 | `10446c9392f3e45c` |
| [AIA-Models-Lucius-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Lucius-01.zip) | Lucius Warlord · 1/2 | 1,008.0 | `315735dbbd2f41f5` |
| [AIA-Models-Lucius-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Lucius-02.zip) | Lucius Warlord · 2/2 | 315.2 | `94b18e022739dea4` |
| [AIA-Models-Oracle-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Oracle-01.zip) | Oracle and Blackwing · 1/1 | 1,007.8 | `5effc6e46f76849b` |
| [AIA-Models-Originals-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Originals-01.zip) | Original model library · 1/6 | 879.9 | `70b04b206a07c2f6` |
| [AIA-Models-Originals-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Originals-02.zip) | Original model library · 2/6 | 542.1 | `cc64ce2a5ffb5bee` |
| [AIA-Models-Originals-03.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Originals-03.zip) | Original model library · 3/6 | 1,049.9 | `68695a8c52ef5ea8` |
| [AIA-Models-Originals-04.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Originals-04.zip) | Original model library · 4/6 | 850.1 | `42a5a38bd7f6f6de` |
| [AIA-Models-Originals-05.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Originals-05.zip) | Original model library · 5/6 | 993.2 | `387145e0111b6526` |
| [AIA-Models-Originals-06.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Originals-06.zip) | Original model library · 6/6 | 1,044.3 | `fa6ffe07f4995fb9` |
| [AIA-Models-Orks-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Orks-01.zip) | Orks and Krork · 1/1 | 967.7 | `bb29dd90625a7e50` |
| [AIA-Models-Terrain-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Terrain-01.zip) | North Vandea and terrain · 1/1 | 193.2 | `e2bc9458fc1da89d` |

## Materials and historical assemblies

Follow the [restore instructions](materials.md). Download all volumes of a selected material family into the same folder.

Group `materials` · 11 ZIPs · 8,252.0 MB

| Direct download | Contents | MB | SHA-256 prefix |
| --- | --- | ---: | --- |
| [AIA-Materials-Bind-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Bind-01.zip) | Infantry binding studies and converted materials. Volume 1 of 1. Restore with tools/materials.py. | 461.8 | `2eef9b4c9e1309f3` |
| [AIA-Materials-Castigator-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Castigator-01.zip) | Five Castigator hull assemblies with three distance levels each. Volume 1 of 2. Restore with tools/materials.py. | 443.1 | `8edd7e995cb1d47d` |
| [AIA-Materials-Castigator-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Castigator-02.zip) | Five Castigator hull assemblies with three distance levels each. Volume 2 of 2. Restore with tools/materials.py. | 332.3 | `e066909a9876bf25` |
| [AIA-Materials-Dies-Irae-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Dies-Irae-01.zip) | Original PBR maps, repaired sheets and part layers. Volume 1 of 3. Restore with tools/materials.py. | 1,593.7 | `020aff03ca8d7936` |
| [AIA-Materials-Dies-Irae-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Dies-Irae-02.zip) | Original PBR maps, repaired sheets and part layers. Volume 2 of 3. Restore with tools/materials.py. | 1,584.5 | `e5dafcc604e731ae` |
| [AIA-Materials-Dies-Irae-03.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Dies-Irae-03.zip) | Original PBR maps, repaired sheets and part layers. Volume 3 of 3. Restore with tools/materials.py. | 679.5 | `2c00492b145b61a6` |
| [AIA-Materials-Imperial-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Imperial-01.zip) | Imperial Titans, Lucius rig data and motion studies. Volume 1 of 1. Restore with tools/materials.py. | 689.9 | `da21d33cf254b1ff` |
| [AIA-Materials-Pilot-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Pilot-01.zip) | Chaos pilot build, unit meshes, sheets and portraits. Volume 1 of 1. Restore with tools/materials.py. | 497.6 | `aac6ac9282f0bbb8` |
| [AIA-Materials-Restoration-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Restoration-01.zip) | Converted Chaos surface and wing studies. Volume 1 of 1. Restore with tools/materials.py. | 162.0 | `d32b454fe936c1e0` |
| [AIA-Materials-Upscales-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Upscales-01.zip) | Original and processed surface comparisons. Volume 1 of 1. Restore with tools/materials.py. | 682.4 | `3dd446c9a5e2f870` |
| [AIA-Materials-Vandea-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Vandea-01.zip) | Large terrain tiles and four textured prop models. Volume 1 of 1. Restore with tools/materials.py. | 1,125.3 | `29bd4cea00ca61fe` |

## Individual studio packs

Optional. These are convenient groupings of models and images also represented in the larger projects. See the [artwork index](studio.md).

Group `studio` · 33 ZIPs · 4,802.9 MB

| Direct download | Contents | MB | SHA-256 prefix |
| --- | --- | ---: | --- |
| [AIA-Studio-Armored-Mech.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Armored-Mech.zip) | Armored Mech · model and full-resolution images | 159.3 | `de3378d2310a3613` |
| [AIA-Studio-banelord.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-banelord.zip) | Adrammelech · model and full-resolution images | 37.3 | `e05a3f0e63eaea30` |
| [AIA-Studio-bellum.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-bellum.zip) | Bellum Virgo · model and full-resolution images | 49.3 | `8de8429808a6a1a8` |
| [AIA-Studio-Blackwing.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Blackwing.zip) | Blackwing · model and full-resolution images | 274.5 | `5b989be4fe640ed1` |
| [AIA-Studio-Castigator.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Castigator.zip) | Castigator · model and full-resolution images | 166.0 | `a1471f3b60080530` |
| [AIA-Studio-Chaos-Daemon-Titan.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Chaos-Daemon-Titan.zip) | Chaos Daemon Titan · model and full-resolution images | 158.8 | `51975c3ba1470f5e` |
| [AIA-Studio-Chaos-Reaver.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Chaos-Reaver.zip) | Chaos Reaver · model and full-resolution images | 399.9 | `b2b66b0c9426da43` |
| [AIA-Studio-Crowned-Keeper.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Crowned-Keeper.zip) | Crowned Keeper · model and full-resolution images | 195.1 | `87b2b13a00ae72f5` |
| [AIA-Studio-Daemon-Engine.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Daemon-Engine.zip) | Four-legged Daemon Engine · model and full-resolution images | 200.1 | `e5f304b4d615438b` |
| [AIA-Studio-Dies-Irae.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Dies-Irae.zip) | Dies Irae · model and full-resolution images | 348.4 | `ab5d74ca0305ae66` |
| [AIA-Studio-Fulgrim-Ascended-v2.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Fulgrim-Ascended-v2.zip) | Fulgrim Ascended II · model and full-resolution images | 142.2 | `f3c4369e64c332b5` |
| [AIA-Studio-Fulgrim-Ascended.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Fulgrim-Ascended.zip) | Fulgrim Ascended I · model and full-resolution images | 141.7 | `87cb42c2573b9920` |
| [AIA-Studio-Horned-Walker-Ultra.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Horned-Walker-Ultra.zip) | Horned Walker · model and full-resolution images | 174.7 | `75ab0e23dca3e78a` |
| [AIA-Studio-Imperator-Titan.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Imperator-Titan.zip) | Slaaneshi Imperator · model and full-resolution images | 139.7 | `c3d4768142155632` |
| [AIA-Studio-Keeper-of-Secrets.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Keeper-of-Secrets.zip) | Chitin Keeper · model and full-resolution images | 102.6 | `571d6e61dda81c7a` |
| [AIA-Studio-Krork-Commando.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Krork-Commando.zip) | Krork Commando · model and full-resolution images | 75.9 | `5f3fef15e12610f2` |
| [AIA-Studio-Krork-Marine.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Krork-Marine.zip) | Krork Marine · model and full-resolution images | 122.0 | `c16506c8eee27f3d` |
| [AIA-Studio-Krork-Warlord.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Krork-Warlord.zip) | Krork Warlord · model and full-resolution images | 125.2 | `018bb294b1f5afaa` |
| [AIA-Studio-Looted-Ork-Knight.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Looted-Ork-Knight.zip) | Looted Ork Knight · model and full-resolution images | 201.4 | `d1b8dea6a07545db` |
| [AIA-Studio-lucius.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-lucius.zip) | Lucius Warlord · model and full-resolution images | 40.0 | `f2b9c3733510ec3c` |
| [AIA-Studio-movario.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-movario.zip) | Hektor · model and full-resolution images | 50.0 | `1166a8e23d063ece` |
| [AIA-Studio-Nurgle-Warlord-Titan.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Nurgle-Warlord-Titan.zip) | Nurgle Warlord · model and full-resolution images | 223.0 | `8b3d33eb9dc49b66` |
| [AIA-Studio-Primork.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Primork.zip) | Primork · model and full-resolution images | 125.5 | `05fea679397fdc3d` |
| [AIA-Studio-Psi-Titan.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Psi-Titan.zip) | Psi-Warmaster · model and full-resolution images | 362.7 | `b2f4c0be3dd33ff7` |
| [AIA-Studio-reaver.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-reaver.zip) | Praedo · model and full-resolution images | 14.9 | `6517b20b0aaec0b6` |
| [AIA-Studio-Red-Gobbo.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Red-Gobbo.zip) | Red Gobbo · model and full-resolution images | 169.9 | `3c909e73f4a0deca` |
| [AIA-Studio-sinister.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-sinister.zip) | Clamor Silens · model and full-resolution images | 48.3 | `fcf50bfc35a79907` |
| [AIA-Studio-Slaaneshi-Centaur-Lancer.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Slaaneshi-Centaur-Lancer.zip) | Slaaneshi Centaur Lancer · model and full-resolution images | 217.7 | `1bf553eb39667b59` |
| [AIA-Studio-Titan.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Titan.zip) | Khorne Titan · model and full-resolution images | 178.9 | `a340506dadbdea97` |
| [AIA-Studio-titania.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-titania.zip) | Titania · model and full-resolution images | 48.7 | `f680f48eb52e7fe2` |
| [AIA-Studio-warhound.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-warhound.zip) | Canis Rex · model and full-resolution images | 23.5 | `2a502b8ccaab5a50` |
| [AIA-Studio-warlord.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-warlord.zip) | Mars Warlord · model and full-resolution images | 23.2 | `bebd87ced5747a15` |
| [AIA-Studio-warmaster.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-warmaster.zip) | Imperator Immortalis · model and full-resolution images | 62.6 | `e0156dfc75570288` |


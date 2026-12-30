# Download the workshop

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

Group `workshop` · 6 ZIPs · 2,069.6 MB

| Direct download | Contents | MB | SHA-256 prefix |
| --- | --- | ---: | --- |
| [AIA-Workshop-Developer-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Workshop-Developer-01.zip) | Developer source, 15 profiles, converters, editor tools, offline indexes, motion controls and Reserve GLBs. | 142.1 | `bfd95ae4c0657f35` |
| [AIA-Workshop-Artwork-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Workshop-Artwork-01.zip) | Model studio · full-resolution artwork, project views and offline comparison gallery | 443.1 | `1ccf20bd776a3093` |
| [AIA-Workshop-Reserve-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Workshop-Reserve-01.zip) | Eldar and Tyranid reserve. Four converted GLBs, 122 clips, team masks, offline viewer, converter, tests and credits. | 38.7 | `cb016311b2c945ba` |
| [AIA-Workshop-Gunship-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Workshop-Gunship-01.zip) | Chaos gunship paint comparison with the nine legion palettes, two source skins, two texture versions, offline viewer, C# source and independent browser checks. | 7.8 | `0ecaea20cae069fa` |
| [AIA-Workshop-Keeper-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Workshop-Keeper-01.zip) | Crowned Keeper · portable masters, Crown05 and historical Chitin08 source views | 600.7 | `87a7855296e0f0aa` |
| [AIA-Workshop-Sunreach-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Workshop-Sunreach-01.zip) | Sunreach Conquest and F30 Castigator. Complete development snapshot with two rebuilt mechanical banks, 458 C# inputs, 135 runtime files and offline checks. | 837.2 | `bac3fc4f834fc6aa` |

## Chaos Thunderhawk

Check both supported profiles and keep your original helper outside the plugins folder.

Group `chaos` · 1 ZIP · 2.7 MB

| Direct download | Contents | MB | SHA-256 prefix |
| --- | --- | ---: | --- |
| [AIA-Chaos-Thunderhawk-0.8.104.2-0.8.105.2.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Chaos-Thunderhawk-0.8.104.2-0.8.105.2.zip) | Chaos Thunderhawk paint helper, two alternative builds with C# source and offline tests. | 2.7 | `b87d441fa644d86a` |

## Faction and environment volumes

Consult the [unit file index](../manifests/unit-files.tsv) for paths and hashes. Keep volume READMEs separate.

Group `units` · 9 ZIPs · 5,122.0 MB

| Direct download | Contents | MB | SHA-256 prefix |
| --- | --- | ---: | --- |
| [AIA-Units-Atlas-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Units-Atlas-01.zip) | Map workshop · 1/1 | 400.3 | `4b3c5f148cd163e4` |
| [AIA-Units-Chaos-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Units-Chaos-01.zip) | Chaos Undivided · 1/2 | 1,134.7 | `9d905b8a4ff57fa6` |
| [AIA-Units-Chaos-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Units-Chaos-02.zip) | Chaos Undivided · 2/2 | 117.3 | `f07e0e3b41d313c8` |
| [AIA-Units-Forge-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Units-Forge-01.zip) | Titan foundry · 1/1 | 44.3 | `ffc22b8e330171bf` |
| [AIA-Units-Four-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Units-Four-01.zip) | Four individual projects · 1/1 | 400.1 | `7f86aacffb9c1c63` |
| [AIA-Units-Guard-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Units-Guard-01.zip) | Imperial Guard · 1/3 | 1,143.5 | `bfdfdad3092e2218` |
| [AIA-Units-Guard-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Units-Guard-02.zip) | Imperial Guard · 2/3 | 1,225.2 | `50c3d0a97bc9c2c5` |
| [AIA-Units-Guard-03.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Units-Guard-03.zip) | Imperial Guard · 3/3 | 426.1 | `a924dd91ad84f5b2` |
| [AIA-Units-Legion-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Units-Legion-01.zip) | Legion workshop · 1/1 | 230.4 | `78c3eb82c0cc2c29` |

## Unit audio

See the [bank and event guide](audio.md) for the matching manifests.

Group `audio` · 3 ZIPs · 1,216.1 MB

| Direct download | Contents | MB | SHA-256 prefix |
| --- | --- | ---: | --- |
| [AIA-Audio-Chaos-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Audio-Chaos-01.zip) | Chaos · converted unit voices and effects | 803.2 | `f8599d669e8560f2` |
| [AIA-Audio-Guard-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Audio-Guard-01.zip) | Guard · converted unit voices and effects | 302.5 | `c5422c96c93fc52c` |
| [AIA-Audio-Legion-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Audio-Legion-01.zip) | Legion · converted unit voices | 110.4 | `8967d9fa464cf0a2` |

## Model library

The [model register](../manifests/models.tsv) lists every editable model. Check [alternate paths](../manifests/alternate-paths.tsv) when a second name refers to an identical file.

Group `models` · 30 ZIPs · 21,663.9 MB

| Direct download | Contents | MB | SHA-256 prefix |
| --- | --- | ---: | --- |
| [AIA-Models-Castigator-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Castigator-01.zip) | Castigator · 1/3 | 478.9 | `ea506bbb3cb046c3` |
| [AIA-Models-Castigator-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Castigator-02.zip) | Castigator · 2/3 | 435.7 | `b67e63d527a9141c` |
| [AIA-Models-Castigator-03.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Castigator-03.zip) | Castigator · 3/3 | 334.2 | `ee87c9633924707d` |
| [AIA-Models-Dies-Irae-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Dies-Irae-01.zip) | Dies Irae · 1/6 | 1,124.3 | `b4041252eefc0c66` |
| [AIA-Models-Dies-Irae-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Dies-Irae-02.zip) | Dies Irae · 2/6 | 414.0 | `036672759e2ea286` |
| [AIA-Models-Dies-Irae-03.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Dies-Irae-03.zip) | Dies Irae · 3/6 | 1,179.9 | `6dd16bd02d74ee67` |
| [AIA-Models-Dies-Irae-04.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Dies-Irae-04.zip) | Dies Irae · 4/6 | 1,145.5 | `0acf364670cc3a6e` |
| [AIA-Models-Dies-Irae-05.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Dies-Irae-05.zip) | Dies Irae · 5/6 | 1,140.8 | `2cd79cee380a5bec` |
| [AIA-Models-Dies-Irae-06.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Dies-Irae-06.zip) | Dies Irae · 6/6 | 654.3 | `7265b981f9285c32` |
| [AIA-Models-Fittings-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Fittings-01.zip) | Fittings and workshop studies · 1/1 | 5.2 | `73c86554228d5f14` |
| [AIA-Models-Fleet-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Fleet-01.zip) | Fleet workshop · 1/4 | 382.4 | `445f748a3dec8e9d` |
| [AIA-Models-Fleet-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Fleet-02.zip) | Fleet workshop · 2/4 | 1,129.9 | `8adf31d537c63ba7` |
| [AIA-Models-Fleet-03.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Fleet-03.zip) | Fleet workshop · 3/4 | 1,003.2 | `68e05fabc9384f11` |
| [AIA-Models-Fleet-04.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Fleet-04.zip) | Fleet workshop · 4/4 | 223.2 | `0d1fe943981f48d3` |
| [AIA-Models-Imperial-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Imperial-01.zip) | Imperial Titans and aircraft · 1/2 | 976.5 | `506d3e4331aae4a5` |
| [AIA-Models-Imperial-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Imperial-02.zip) | Imperial Titans and aircraft · 2/2 | 426.3 | `11f653c3750ca3fc` |
| [AIA-Models-Legion-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Legion-01.zip) | Chaos Legion and Keepers · 1/3 | 800.2 | `8932fd2e5cd9d33d` |
| [AIA-Models-Legion-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Legion-02.zip) | Chaos Legion and Keepers · 2/3 | 860.1 | `c0595b8517db1250` |
| [AIA-Models-Legion-03.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Legion-03.zip) | Chaos Legion and Keepers · 3/3 | 97.7 | `79c87886822216bb` |
| [AIA-Models-Lucius-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Lucius-01.zip) | Lucius Warlord · 1/2 | 1,008.0 | `e8833181ea188228` |
| [AIA-Models-Lucius-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Lucius-02.zip) | Lucius Warlord · 2/2 | 315.2 | `e187a067c59acfd4` |
| [AIA-Models-Oracle-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Oracle-01.zip) | Oracle and Blackwing · 1/1 | 1,007.8 | `69bb67d8c09740c3` |
| [AIA-Models-Originals-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Originals-01.zip) | Original model library · 1/6 | 879.9 | `f52a88439a7c9d11` |
| [AIA-Models-Originals-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Originals-02.zip) | Original model library · 2/6 | 542.1 | `bdf9a0f3925a9f1a` |
| [AIA-Models-Originals-03.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Originals-03.zip) | Original model library · 3/6 | 1,049.9 | `9d37de6468fabb51` |
| [AIA-Models-Originals-04.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Originals-04.zip) | Original model library · 4/6 | 850.1 | `a591ae3b24628adc` |
| [AIA-Models-Originals-05.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Originals-05.zip) | Original model library · 5/6 | 993.2 | `b8b3856e2936997e` |
| [AIA-Models-Originals-06.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Originals-06.zip) | Original model library · 6/6 | 1,044.3 | `a4ab2e08f37fbae1` |
| [AIA-Models-Orks-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Orks-01.zip) | Orks and Krork · 1/1 | 967.7 | `5fe5c800ff4f02ff` |
| [AIA-Models-Terrain-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Models-Terrain-01.zip) | North Vandea and terrain · 1/1 | 193.2 | `d257508b9743e75f` |

## Materials and historical assemblies

Follow the [restore instructions](materials.md). Download all volumes of a selected material family into the same folder.

Group `materials` · 11 ZIPs · 8,252.1 MB

| Direct download | Contents | MB | SHA-256 prefix |
| --- | --- | ---: | --- |
| [AIA-Materials-Bind-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Bind-01.zip) | Infantry binding studies and converted materials. Volume 1 of 1. Restore with tools/materials.py. | 461.9 | `13e7f23dccfc5a4b` |
| [AIA-Materials-Castigator-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Castigator-01.zip) | Five Castigator hull assemblies with three distance levels each. Volume 1 of 2. Restore with tools/materials.py. | 443.1 | `43ab2fbd45f439ec` |
| [AIA-Materials-Castigator-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Castigator-02.zip) | Five Castigator hull assemblies with three distance levels each. Volume 2 of 2. Restore with tools/materials.py. | 332.3 | `5c358e1e6bbf4372` |
| [AIA-Materials-Dies-Irae-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Dies-Irae-01.zip) | Original PBR maps, repaired sheets and part layers. Volume 1 of 3. Restore with tools/materials.py. | 1,593.7 | `bc43d57677f76c73` |
| [AIA-Materials-Dies-Irae-02.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Dies-Irae-02.zip) | Original PBR maps, repaired sheets and part layers. Volume 2 of 3. Restore with tools/materials.py. | 1,584.5 | `198e866582708ab8` |
| [AIA-Materials-Dies-Irae-03.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Dies-Irae-03.zip) | Original PBR maps, repaired sheets and part layers. Volume 3 of 3. Restore with tools/materials.py. | 679.5 | `6409afffbf1b4ebe` |
| [AIA-Materials-Imperial-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Imperial-01.zip) | Imperial Titans, Lucius rig data and motion studies. Volume 1 of 1. Restore with tools/materials.py. | 689.9 | `46db85a5ef8fe783` |
| [AIA-Materials-Pilot-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Pilot-01.zip) | Chaos pilot build, unit meshes, sheets and portraits. Volume 1 of 1. Restore with tools/materials.py. | 497.6 | `735a5bb08f80b48d` |
| [AIA-Materials-Restoration-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Restoration-01.zip) | Converted Chaos surface and wing studies. Volume 1 of 1. Restore with tools/materials.py. | 162.0 | `492300f29b961a0a` |
| [AIA-Materials-Upscales-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Upscales-01.zip) | Original and processed surface comparisons. Volume 1 of 1. Restore with tools/materials.py. | 682.4 | `48ec961e56a837cc` |
| [AIA-Materials-Vandea-01.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Vandea-01.zip) | Large terrain tiles and four textured prop models. Volume 1 of 1. Restore with tools/materials.py. | 1,125.4 | `77a58f3d4f24c78e` |

## Individual studio packs

Optional. These are convenient groupings of models and images also represented in the larger projects. See the [artwork index](studio.md).

Group `studio` · 33 ZIPs · 4,803.1 MB

| Direct download | Contents | MB | SHA-256 prefix |
| --- | --- | ---: | --- |
| [AIA-Studio-Armored-Mech.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Armored-Mech.zip) | Armored Mech · model and full-resolution images | 159.3 | `a0984ee3c684e23a` |
| [AIA-Studio-banelord.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-banelord.zip) | Adrammelech · model and full-resolution images | 37.3 | `e0cab9385991117a` |
| [AIA-Studio-bellum.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-bellum.zip) | Bellum Virgo · model and full-resolution images | 49.3 | `47fff2dd812c45a4` |
| [AIA-Studio-Blackwing.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Blackwing.zip) | Blackwing · model and full-resolution images | 274.5 | `cad54bca2d0a4a23` |
| [AIA-Studio-Castigator.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Castigator.zip) | Castigator · model and full-resolution images | 166.0 | `92e48442c3c47999` |
| [AIA-Studio-Chaos-Daemon-Titan.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Chaos-Daemon-Titan.zip) | Chaos Daemon Titan · model and full-resolution images | 158.8 | `82107109de1ab6c5` |
| [AIA-Studio-Chaos-Reaver.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Chaos-Reaver.zip) | Chaos Reaver · model and full-resolution images | 399.9 | `60d48956ea7ba8ff` |
| [AIA-Studio-Crowned-Keeper.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Crowned-Keeper.zip) | Crowned Keeper · model and full-resolution images | 195.1 | `bda6622171a2fde2` |
| [AIA-Studio-Daemon-Engine.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Daemon-Engine.zip) | Four-legged Daemon Engine · model and full-resolution images | 200.1 | `2c5dbe221d739dbb` |
| [AIA-Studio-Dies-Irae.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Dies-Irae.zip) | Dies Irae · model and full-resolution images | 348.4 | `c2ee993ada878285` |
| [AIA-Studio-Fulgrim-Ascended-v2.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Fulgrim-Ascended-v2.zip) | Fulgrim Ascended II · model and full-resolution images | 142.2 | `ef167a1e3f3f5dde` |
| [AIA-Studio-Fulgrim-Ascended.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Fulgrim-Ascended.zip) | Fulgrim Ascended I · model and full-resolution images | 141.7 | `10b756e3a1c3cf1b` |
| [AIA-Studio-Horned-Walker-Ultra.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Horned-Walker-Ultra.zip) | Horned Walker · model and full-resolution images | 174.7 | `8f6185ced9bf048a` |
| [AIA-Studio-Imperator-Titan.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Imperator-Titan.zip) | Slaaneshi Imperator · model and full-resolution images | 139.7 | `8ae82b57e2ed07a2` |
| [AIA-Studio-Keeper-of-Secrets.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Keeper-of-Secrets.zip) | Chitin Keeper · model and full-resolution images | 102.6 | `5b93a997ef45aa15` |
| [AIA-Studio-Krork-Commando.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Krork-Commando.zip) | Krork Commando · model and full-resolution images | 75.9 | `6397989fd7fb9340` |
| [AIA-Studio-Krork-Marine.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Krork-Marine.zip) | Krork Marine · model and full-resolution images | 122.0 | `470f099fed438fe0` |
| [AIA-Studio-Krork-Warlord.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Krork-Warlord.zip) | Krork Warlord · model and full-resolution images | 125.2 | `7ef3d361d296077d` |
| [AIA-Studio-Looted-Ork-Knight.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Looted-Ork-Knight.zip) | Looted Ork Knight · model and full-resolution images | 201.4 | `1114d4a9ac472961` |
| [AIA-Studio-lucius.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-lucius.zip) | Lucius Warlord · model and full-resolution images | 40.0 | `1494589beff230e6` |
| [AIA-Studio-movario.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-movario.zip) | Hektor · model and full-resolution images | 50.0 | `ed5c885115222adb` |
| [AIA-Studio-Nurgle-Warlord-Titan.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Nurgle-Warlord-Titan.zip) | Nurgle Warlord · model and full-resolution images | 223.0 | `08198fa37e73ed6e` |
| [AIA-Studio-Primork.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Primork.zip) | Primork · model and full-resolution images | 125.5 | `c7a02e9fd4437fce` |
| [AIA-Studio-Psi-Titan.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Psi-Titan.zip) | Psi-Warmaster · model and full-resolution images | 362.7 | `712d3abcd62531d2` |
| [AIA-Studio-reaver.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-reaver.zip) | Praedo · model and full-resolution images | 14.9 | `665cecb53fb560ff` |
| [AIA-Studio-Red-Gobbo.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Red-Gobbo.zip) | Red Gobbo · model and full-resolution images | 170.0 | `370df9829d677b78` |
| [AIA-Studio-sinister.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-sinister.zip) | Clamor Silens · model and full-resolution images | 48.3 | `56c84d35b7e4e7ea` |
| [AIA-Studio-Slaaneshi-Centaur-Lancer.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Slaaneshi-Centaur-Lancer.zip) | Slaaneshi Centaur Lancer · model and full-resolution images | 217.7 | `95c3a307ac649f6d` |
| [AIA-Studio-Titan.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-Titan.zip) | Khorne Titan · model and full-resolution images | 178.9 | `cba8b1f357e82847` |
| [AIA-Studio-titania.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-titania.zip) | Titania · model and full-resolution images | 48.7 | `a76a71ee720c1bb5` |
| [AIA-Studio-warhound.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-warhound.zip) | Canis Rex · model and full-resolution images | 23.5 | `7f32ec82402e1793` |
| [AIA-Studio-warlord.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-warlord.zip) | Mars Warlord · model and full-resolution images | 23.2 | `a65d4719e4aacba1` |
| [AIA-Studio-warmaster.zip](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Studio-warmaster.zip) | Imperator Immortalis · model and full-resolution images | 62.6 | `670596df42e24d7f` |


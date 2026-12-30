# AI Apocalypse · Dawn of War IV

Explore the factions, edit a model or build a plugin from Demeisen’s AI Apocalypse workshop.

**[Get the developer kit](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Workshop-Developer-01.zip)** · [All downloads](docs/downloads.md) · [Unit roster](docs/roster.tsv) · [Model and image pairs](docs/studio.md) · [Build guide](docs/developers.md) · [Credits](CREDITS.md)

| Adrammelech | Castigator | Krork Warlord |
| --- | --- | --- |
| [![Adrammelech front view](Artwork/banelord/Render/banelord-a.jpg)](docs/studio.md) | [![Castigator front view](Artwork/Castigator/Render/Castigator-a.jpg)](AIA/AIA-Sessions/SunreachConquest/README.md) | [![Krork Warlord front view](Artwork/Krork-Warlord/Render/Krork-Warlord-a.jpg)](docs/studio.md) |

The [workshop release](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/tag/workshop-2026.12) holds 93 ZIPs. **Pick a project first.** The archives contain overlapping versions, art studies and developer inputs. Keep them outside the game until you have chosen a matching build. You can inspect the catalogue, artwork and performance worksheet without installing a mod.

## Choose a starting point

| Goal | What to open |
| --- | --- |
| See the units, prices, production links and portraits | Unpack the [developer kit](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Workshop-Developer-01.zip) and open `index.html`. The catalogue distinguishes 257 Chaos and Imperial Guard unit definitions from 62 buildings. Recruitability and dependencies vary by profile. |
| Download one editable model with available artwork | Find the model in the [studio list](docs/studio.md). Each of 33 individual ZIPs groups a model or model family with its matched full-size images. |
| Work with the entire art collection | Start in the [model register](manifests/models.tsv) for 190 GLBs and 68 Blender files. Download the [artwork gallery](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Workshop-Artwork-01.zip) for 233 original-resolution images. Open `artwork.html` locally. [Repeated paths](manifests/alternate-paths.tsv) point to stored copies. |
| Restore a material project | Choose one family in [Materials](docs/materials.md). The offline restore tool checks 2,750 paths across eight projects, including five versions of the Castigator hull. |
| Develop Chaos, Guard or the environment | Look up the exact [content volume](manifests/unit-files.tsv), then follow the [source profiles](docs/developers.md). The Atlas covers map work, Forge holds rig and trim files, and Four holds Adrammelech, Heldrake, Lord of Change and Lucius. |
| Inspect historical Keeper revisions | Use [the Keeper project](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Workshop-Keeper-01.zip) and its included notes. The Crowned Keeper remains distinct from the earlier Chitin study. |
| Inspect unit responses and effects | The [audio guide](docs/audio.md) links Guard, Chaos and Legion banks. There are 5,185 distinct clips across 19,499 assignments. |
| Study Sunreach and the walkable Castigator | Get [the development download](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Workshop-Sunreach-01.zip). Follow [the build and controls guide](AIA/AIA-Sessions/SunreachConquest/README.md). It includes the vehicle, infantry, map, controls and mechanical effects. |
| Check performance and animation | Open `performance.html` in the developer kit. Read [how the costs were calculated](docs/performance.md) and [run the GLB motion auditor](AIA/AIA-Sessions/Lead2/Labs/Motion/README.md). |
| Build a profile | The [developer guide](docs/developers.md) covers 15 C# profiles, 83 converter tools, editor sources and repeatable offline tests. |

## Craftworld Eldar and Tyranids

| Faction | Source and releases | Workshop snapshot |
| --- | --- | --- |
| Craftworld Eldar | [Project](https://github.com/egitodotnet1/dow4-aia-eldar) · [Downloads](https://github.com/egitodotnet1/dow4-aia-eldar/releases/tag/v0.1.0-council.6) | 45 GLBs, 1,027 animation clips, team colours and seven building meshes |
| Tyranids | [Project](https://github.com/egitodotnet1/dow4-aia-tyranids) · [Downloads](https://github.com/egitodotnet1/dow4-aia-tyranids/releases/tag/v0.1.0-council.6) | 20 GLBs, 580 clips and seven building meshes |

Both faction releases include the **same [paired preview](https://github.com/egitodotnet1/dow4-aia-tyranids/releases/download/v0.1.0-council.6/AIA-Council-0.1.0-council.6.zip)**. Install just one copy in an isolated test profile following its README. The preview enables eight training profiles and four building overrides. The wider art catalogue includes held profiles.

[The Reserve collection](Workshop/Reserve/README.md) adds four models for review. [Download the viewer and files](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Workshop-Reserve-01.zip), extract and open `Workshop/Reserve/Review.html`. The four models have 122 skeletal clips and 123 PNGs. Their review package does not enable recruitment.

| Vyper | Fire Prism | Trygon | Tervigon |
| --- | --- | --- | --- |
| ![Vyper](Workshop/Reserve/Portraits/eldar_vypers.png) | ![Fire Prism](Workshop/Reserve/Portraits/eldar_fire_prism.png) | ![Trygon](Workshop/Reserve/Portraits/tyranids_trygon.png) | ![Tervigon](Workshop/Reserve/Portraits/tyranids_carnifex_tervigon.png) |

## Chaos Thunderhawk

[Check the two supported builds and rollback procedure](Thunderhawk/README.md) before trying the [experimental helper](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Chaos-Thunderhawk-0.8.104.2-0.8.105.2.zip). Match the current helper hash and select the right DLL for AIA 0.8.104 or 0.8.105. The HQ delivery route and the Machine Pit gunship have separate paint logic. [Preview nine Chaos liveries](Workshop/Gunship/README.md) in the [offline 3D viewer](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Workshop-Gunship-01.zip). A live skirmish is still needed to confirm the colour selected by the delivery sequence.

## Download and verify

The [file browser](docs/downloads.md) has the release links, sizes and checksums. The checkout also includes an optional download client for Python 3.11+. Run these commands from the repository root to list groups and retrieve just the developer kit.

```text
python -I -B download.py --groups
python -I -B download.py AIA-Workshop-Developer-01.zip --download --extract work/developer
python -I -B download.py --group materials-castigator
```

For scripting, see [archive metadata](manifests/downloads.json), [file-by-file paths and hashes](manifests/contents.tsv) and [SHA256SUMS](manifests/SHA256SUMS.txt). The downloads are development snapshots. The reported checks cover files, conversions, builds and isolated simulations. Live rendering and gameplay remain separate checks.

Read [the author and source register](CREDITS.md), [component notices](THIRD-PARTY-NOTICES.md), [Sunreach credits](AIA/AIA-Sessions/SunreachConquest/CREDITS.md) and [AIA terms](LICENSE) before reuse. Retain the applicable notices. The AIA license covers original contributions. Original games, third-party runtimes and upstream installers must be supplied separately.

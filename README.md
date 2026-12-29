# AI Apocalypse · Dawn of War IV

An open development workshop for **AI Apocalypse** by Demeisen. Explore individual factions, inspect the data or build a helper. These are development builds with offline checks. A live match is required to assess appearance and gameplay.

| Project | Where to start | Available now |
| --- | --- | --- |
| Craftworld Eldar | [Faction workshop](https://github.com/egitodotnet1/dow4-aia-eldar) · [Downloads](https://github.com/egitodotnet1/dow4-aia-eldar/releases/tag/v0.1.0-council.6) | 45 GLBs with 1,027 animation clips, team colour data and seven building meshes |
| Tyranids | [Faction workshop](https://github.com/egitodotnet1/dow4-aia-tyranids) · [Downloads](https://github.com/egitodotnet1/dow4-aia-tyranids/releases/tag/v0.1.0-council.6) | 20 GLBs with 580 clips and seven building meshes |
| Chaos Thunderhawk | [Source, build selection and rollback](Thunderhawk/README.md) · [Patch ZIP](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/chaos-colours-104.2-105.2/AIA-Chaos-Thunderhawk-0.8.104.2-0.8.105.2.zip) | HQ painter and Machine Pit gunship fixes for existing AIA 0.8.104 and 0.8.105 profiles |

The Eldar and Tyranid releases offer the same optional paired preview. Use it once. Unit cards distinguish source catalogue entries from units enabled for recruitment.

## Chaos colours

The [experimental patch](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/chaos-colours-104.2-105.2/AIA-Chaos-Thunderhawk-0.8.104.2-0.8.105.2.zip) contains two alternative helper DLLs, their C# source, two converted texture fixtures and a repeatable offline test. Match the current helper hash before trying a replacement on a separate test profile. The [build guide](Thunderhawk/README.md) explains the supported schemes and the remaining field checks. [Verify the ZIP](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/chaos-colours-104.2-105.2/SHA256SUMS).

## Model library

The [model register](manifests/models.tsv) lists workshop volumes in preparation. It covers original figures, Titans, Orks, Chaos and terrain studies. The archive column identifies the planned file name. [Identical copies](manifests/alternate-paths.tsv) use one stored path. The model volumes will appear in their own release after verification.

Read the [author and source register](CREDITS.md), [component notices](THIRD-PARTY-NOTICES.md) and [AIA terms](LICENSE) before reuse. The original game, third-party runtimes and upstream mod installers are separate.

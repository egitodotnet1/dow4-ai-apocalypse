# Unit audio

Unit responses and effects for the AIA workshop. The three downloads contain 5,185 distinct converted clips and 19,499 assignments. Each bank has a matching runtime index. A single clip can serve many actions.

| Bank | Unique clips | Unit IDs | Event groups | Assignments | Format |
| --- | ---: | ---: | ---: | ---: | --- |
| [Guard](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Audio-Guard-01.zip) | 1,467 | 82 | 1,999 | 8,513 | 44,100 Hz, mono or stereo |
| [Chaos](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Audio-Chaos-01.zip) | 2,714 | 98 | 1,360 | 4,862 | 44,100 Hz, mono or stereo |
| [Legion](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Audio-Legion-01.zip) | 1,004 | 18 | 1,544 | 6,124 | 22,050 Hz, mono |

## Editing one response

Extract a bank into a fresh folder. Run the included [inspection tool](../tools/voices.py) from that folder with Python 3.10 or later. The same commands work with the other two bank names. Choose a new output filename.

```sh
python -I -B tools/voices.py Chaos --verify
python -I -B tools/voices.py Chaos --find unit_cha_thunderhawk
python -I -B tools/voices.py Chaos --clip 59a700b5c567fe83 --out selection.wav
```

`--verify` checks the runtime table, the SHA-256 of every clip, exact coverage of the bank and the complete file digest. `--find` searches speaker and action names. `--clip` writes a standard PCM WAV at the original sample rate and channel count. It preserves the samples and refuses to overwrite a file.

Each `Clips.tsv` records byte offsets, frames, channels, rate and origin. Sort by offset to follow the original PCM order. Stereo frames are interleaved. `Events.tsv` maps a speaker or actor and action to each take. For Legion, [Speakers.tsv](../Workshop/Audio/Legion/Speakers.tsv) maps actor IDs to the speaker column. All three sets retain the original runtime formats.

### Guard

Imperial Guard unit responses and effects. Thirteen converted Banelord takes use the Dominus donor and drive 20 event assignments. The remaining matches trace to Ultimate Apocalypse and the original Dawn of War family.

[Clip inventory](../Workshop/Audio/Guard/Clips.tsv) · [Event assignments](../Workshop/Audio/Guard/Events.tsv) · [Bank metadata](../Workshop/Audio/Guard/Bank.json)

### Chaos

Chaos and Daemon responses and effects from the Ultimate Apocalypse and Dawn of War conversions. The event table uses the Crown profile, including the unit aliases.

[Clip inventory](../Workshop/Audio/Chaos/Clips.tsv) · [Event assignments](../Workshop/Audio/Chaos/Events.tsv) · [Bank metadata](../Workshop/Audio/Chaos/Bank.json)

### Legion

Chaos Rises speech by speaker group. Eighteen actor IDs resolve to nine speaker groups. One completely silent alternative in the source was skipped during conversion.

[Clip inventory](../Workshop/Audio/Legion/Clips.tsv) · [Event assignments](../Workshop/Audio/Legion/Events.tsv) · [Bank metadata](../Workshop/Audio/Legion/Bank.json)

## Source credits

UA denotes the Ultimate Apocalypse team and contributing mod authors. W40k and DXP2 denote the original Relic Dawn of War family and expansion audio. Dominus denotes Membraine Studios and its Titan material. Chaos Rises denotes zorelmo and the upstream contributors credited in the [component notice](../Notices/Chaos-Rises.txt). A plus sign records a clip that matched multiple banks byte for byte. Demeisen and the AIA team made the conversions, event assignments, indices and export tool. See [credits](../CREDITS.md) and [third-party notices](../THIRD-PARTY-NOTICES.md).

Each sample was matched to an identified conversion or the supplied unit-response source. No music, personal recordings, field captures, original game archives or donor packages are in these downloads. The event counts describe the files. Live playback depends on the matching profile and runtime.

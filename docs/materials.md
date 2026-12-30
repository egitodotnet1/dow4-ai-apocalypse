# Materials and historical assemblies

These eight sets restore 2,750 project paths including 2,239 PNG and JPEG paths. The [full file list](../manifests/materials.tsv) includes the exact volume and hash, along with image dimensions where available. For the original design images paired with editable models, start in the [studio](studio.md).

| File list | Contents | Volumes | Paths | Expanded |
| --- | --- | --- | ---: | ---: |
| [Dies-Irae](../Materials/Dies-Irae/files.tsv) | Original PBR maps, repaired sheets and part layers | [01](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Dies-Irae-01.zip) · [02](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Dies-Irae-02.zip) · [03](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Dies-Irae-03.zip) | 246 | 3.86 GB |
| [Imperial](../Materials/Imperial/files.tsv) | Imperial Titans, Lucius rig data and motion studies | [01](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Imperial-01.zip) | 265 | 1.83 GB |
| [Restoration](../Materials/Restoration/files.tsv) | Converted Chaos surface and wing studies | [01](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Restoration-01.zip) | 94 | 0.45 GB |
| [Vandea](../Materials/Vandea/files.tsv) | Large terrain tiles and four textured prop models | [01](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Vandea-01.zip) | 24 | 1.13 GB |
| [Bind](../Materials/Bind/files.tsv) | Infantry binding studies and converted materials | [01](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Bind-01.zip) | 458 | 0.67 GB |
| [Pilot](../Materials/Pilot/files.tsv) | Chaos pilot build, unit meshes, sheets and portraits | [01](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Pilot-01.zip) | 589 | 0.59 GB |
| [Upscales](../Materials/Upscales/files.tsv) | Original and processed surface comparisons | [01](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Upscales-01.zip) | 813 | 1.05 GB |
| [Castigator](../Materials/Castigator/files.tsv) | Five Castigator hull assemblies with three distance levels each | [01](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Castigator-01.zip) · [02](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Materials-Castigator-02.zip) | 261 | 5.42 GB |

Download **all volumes of one project** to the same directory. In a checkout use the script in `tools`. For a ZIP-only download, extract `tools/materials.py` from one volume first. Run it with Python 3.11 or newer. It reads the ZIPs directly, verifies each file and expands the repeated paths into a new folder. It can run offline. Choose a short output path on Windows. Keep the archives until the tool reports success.

Run `python -I -B tools/materials.py` to list sets and required filenames. There is no need to download any other family. The archive stores a single copy of repeated bytes per family. Extracting the ZIPs by hand skips the aliases in `Materials/<project>/files.tsv`. Rebuilding each project in its own folder keeps historical and later versions apart.

For example, put the Castigator ZIPs in `downloads` and run the following command at the repository root.

```text
python -I -B tools/materials.py Castigator --archives downloads --out restored-Castigator
```

## Dies-Irae

Keep the 8K base and 4K normal and metallic/roughness sheets with the Dies Irae scenes in `AIA-Models-Dies-Irae-*`. Start with `06_textures/source`, then compare `orig`, `parts` and `final`. Use the overrides and patch arrays with the corresponding iteration.

## Imperial

The exported sheets, BC7 mip chains, rig data and walk arrays complement `AIA-Models-Imperial-*` and `AIA-Models-Lucius-*`. A BC7 stream here is headerless. Its index gives the dimensions of the top level. The Adeptus Titanicus: Dominus attribution in `CREDITS.md` applies.

## Restoration

The `cb060hq` surface work, Heldrake wing trials and daemon alternatives are working assets for comparison with the Chaos and Legion packs. They include alternate bindings. Match the exact rig before applying a pose.

## Vandea

The two sets of ground quads preserve separate iterations. The tower, arch, bridge and cannon GLBs match the credited files in `AIA-Models-Terrain-01.zip`. Use `AIA-Units-Atlas-01.zip` for the map data.

## Bind

Inspect the infantry branches under `sm2_bind` to match skins with their nearby maps. These are converted workshop inputs with alternate equipment and materials. Preserve the Space Marine 2, Ultimate Apocalypse and other applicable upstream credits.

## Pilot

An earlier Chaos Daemons content pass, including the versioned pilot folder and a separate selection of portraits. For the later runtime data, use `AIA-Units-Chaos-*` and `AIA-Units-Legion-*`. Keep those revisions separate.

## Upscales

The available source images are under `textures_up/src`. The larger `out`, `chaos_out` and `pilot_chimera_out` sets also contain outputs for which a standalone input was unavailable. Treat a processing result as a derivative.

## Castigator

Start with `Vista02/Side/Assembly.json` for the Sunreach comparison. Work backwards through Vista01, Sculpt02, Sculpt01 and FeedBay01 for earlier edits. `PrivateReview` is the original offline assembly mode. The approved public copies have portable socket inputs and matching mount, texture and assembly checksums. Keep the 24 sheets and rig with the corresponding levels. Pair with `AIA-Models-Castigator-*` or `AIA-Workshop-Sunreach-01.zip`.

Demeisen and the AIA team prepared this collection with AI assistance. Meshy contributed generated source work, including the Dies Irae source maps and a Castigator sheet. Their metadata was removed without re-encoding the JPEGs. Keep `CREDITS.md`, `THIRD-PARTY-NOTICES.md`, `Notices` and the license files with the assets. The project license covers original contributions. Third-party rights and credits stay with their respective creators.

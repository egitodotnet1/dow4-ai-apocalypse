# AIA restore acceptance

This read-only check covers four WHM/WHE pairs in a **selective restore**. It is separate from production conversion. It never downloads, installs or launches anything. It does not certify gameplay or full faction parity.

## Run

Extract this directory beside the existing `CloudImports` directory, or inside it. Use the accompanying CloudImports code with target_profiles.py for the workshop pairs. Use trusted importer and reader scripts, separate from the restored data. Supply another importer with `--importer DIR`. Run these examples from `RestoreAcceptance` with Python 3.10 or newer.

```sh
python -I -B accept_restore.py "restore" --manifest "trusted/restore.tsv" --pairs-only
python -I -B accept_restore.py "restore" --faction eldar --manifest "trusted/restore.tsv" --extra "local/W40kData-Whm-High.sga"
python -I -B accept_restore.py "restore/AIA" --faction tyranids --manifest "trusted/restore.tsv"
python -I -B test_restore.py
```

The default selects both factions. Use `--faction eldar` or `--faction tyranids` for a single faction. The pair check uses the standard library and CloudImports. Full inspection needs the existing AIA tools, NumPy and Pillow. It decodes temporary copies of selected members and removes them on exit. Use `--scratch DIR` for a short writable temp parent outside the restore and source roots.

## Layout and trust

Under `AIA/Factions/Eldar` or `AIA/Factions/Tyranids` the required paths are `Models/<module>/Data/<animator>.whm` and `Animations/<module>/Data/<animator>.whe`. Case and slash direction are normalized. For earlier layouts, `--allow-colocated-whe` also permits a WHE under Models if its own hash is trusted.

| Entity | Active module | Animator under `art/ebps/races/<faction>/troops/` |
| --- | --- | --- |
| `eldar_vypers` | UltimateApocalypse_18955a_hotfix2 | vyper_codex |
| `eldar_fire_prism` | UltimateApocalypse_18955a_hotfix2 | fire_prism_codex |
| `tyranids_trygon` | Tyranids_Art | trygon |
| `tyranids_carnifex_tervigon` | UltimateApocalypse_18955a_hotfix2 | carnifex_uber |

The shared animator does not merge the Tervigon and Uber entities. Only the Tervigon's own Lua can corroborate its mapping. A complete, matching Tyranids_Art fallback can coexist and is excluded. A missing active half, an incomplete fallback or a mixed revision fails.

The original `wave.json` pins the lengths and CRC32 values. Supply independently trusted SHA-256 records with `--manifest` or `--sha256`, repeatable. Without them the tool measures digests, reports `observed` for a fingerprint match, and exits 1. Keep the trust source independent of the files being checked.

- TSV with `Path` and `SHA256` columns, optionally `Bytes` and eight-digit hexadecimal `CRC32`.
- SHA256SUMS using a digest followed by two spaces or a space and asterisk, then the relative path.
- JSON path-to-digest map, list of `{"path":"…","sha256":"…"}` records, or either under `files`. Records may also specify `bytes` and `crc32`.

Keys use `AIA/Factions/…`, `AIA/Shared/…`, the corresponding paths without `AIA/`, or original module-qualified `<module>/Data/…` paths. Bare filenames cannot certify a pair. Conflicting hashes, disagreeing duplicate copies, unsafe paths, links and ambiguous directory names fail. An extra source cannot supply an absent primary file.

## Dependencies and results

The selected faction's `Models`, `Animations`, `Materials` and `UI` trees are combined with optional `AIA/Shared` and repeated `--extra` loose roots, ZIPs or SGAs. Underlying limits and archive checks come from CloudImports. No files from an unselected faction are mounted automatically.

- `dependencies.missing` identifies albedo candidates, optional team masks and exact animation providers, source clips and local aliases. Use `--require-masks` to make missing WTPs fatal. Bare missing clips remain unresolved unless an exact `--clip-map FILE` maps the entity ID to its CloudImports `clips` dictionary.
- WHE `FOLDANIM` v3 / `DATAXREF` v1 links are followed on both importer versions. Original-mode Falcon providers must match SHA-256 `1d9ba8be7b4c3b9f1d01230aa496ae41ec9be7ba80d3fdc2482b9a5e9d36e2b0`. A present clip with incompatible binds is a reported error. The default checks strict source binds. Use `--aia-adapt` for the recorded Eldar transfers. This option requires original full checks with trusted hashes, the standard clip map and the supplied CloudImports version.
- The isolated Trygon helper is exempt from **material lookup only** when the active pair is SHA-verified and exactly one `trygon_head-ctrl` has 36 vertices, constant finite UVs, type 37, no vertex skin stream, and a single exclusive `08 - default` group with no texture or mask. A rigid binding must also pass the exact two-file pin and the complete neck-control geometry, visibility and joint checks in `target_profiles.py`. Evidence is recorded under `excluded_helper`. An actual texture is still decoded. All geometry remains intact. Missing evidence leaves normal material checks in force.

Stdout is one JSON line. Exit 0 means the selected scope succeeded, 1 indicates a failed or unverified unit, and 2 indicates a setup or argument error. Require `accepted:true` for full original-data acceptance. `--pairs-only` and `--fixture-profile` can never produce it. `pairs_verified` is independent of dependency status. Fixtures use generated cards and explicitly separate fingerprints. The test suite never certifies a donor.

**Credits.** AIA by Demeisen. This add-on uses the project's CloudImports, DoW4-UA-Port SGA, WHM, WHE, texture and Lua readers. The project credits 星辰StarrySky for the described C# review workflow. Retain the [project licence](LICENSE) and the existing CloudImports notices and credits. No original donor files are included.

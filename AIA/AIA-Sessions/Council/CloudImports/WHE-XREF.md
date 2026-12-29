# WHE external animation update

The current CloudImports package includes this update. Keep the existing notices and credits. The original profile and fingerprints stay unchanged.

The local source review identified two references on Vyper and ten on Fire Prism. WHE `FOLDANIM` v3 contains a `DATAXREF` v1 with two length-prefixed strings. The first is the provider stem, for example `art/ebps/races/eldar/troops/falcon_grav_tank`. The second is the provider's clip name, for example `death_1`. The enclosing animation's name is the local alias. The importer now resolves both WHM and WHE declarations before choosing motions. It records `whe_xref` alongside the source path, SHA-256 and exact clip in `model.json`.

Supply the original provider through an existing `--layer` loose root, SGA or ZIP. The provider contributes clip data only. Missing providers, missing clips, conflicting declarations, malformed lengths, unsupported versions, unresolved weighted links and incompatible binds still block conversion. These rules describe the strict mode. The [workshop option](README.md) enables a limited transfer for known source pairs.

Run `python -I -B tests/run.py --tools "path/to/DoW4-UA-Port/tools"`. The added tests generate card geometry and animation keys locally. They exercise the reported layout, an archive-backed provider, two and ten reference cases, readback and error handling. Genuine source validation and game checks remain separate.

The AIA project licence and accompanying notices apply. Credit the existing DoW4-UA-Port readers and the review method described by 星辰StarrySky.

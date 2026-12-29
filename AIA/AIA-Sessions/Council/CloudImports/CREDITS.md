# Credits and scope

AIA is a project by Demeisen. This importer works with the original **DoW4-UA-Port** readers and converter code from AIA.

| Existing component | Contribution |
| --- | --- |
| `sga_read.py` | Relic SGA v2 and v5 archive tables, data entries and CRC checks |
| `whm_chunks.py` and `whm_read.py` | Relic Chunky structures, meshes, skeletons, bind transforms, markers, animation keys and independent pose samples |
| `whm_whe.py` and `whm2mkm.py` | WHE action and motion interpretation, visibility selection |
| `whm_tex.py` | RSH texture and WTP team-colour decoding |
| `whm2glb.py` and `sm2/export_glb.py` | Axis conventions, matrix decomposition and GLB writing |
| `ua_attrib.py` | Non-executing Lua attribute parser |

**星辰StarrySky** is credited for the C# review workflow described by the project owner. It uses source meshes, binds, markers and clips, compares exact matched frames and available LODs offline, and checks fitted details against the surface and perimeter with rays. The importer implements offline comparisons. It fits no new detail and includes no third-party C# implementation.

The project recognises the original game creators, Ultimate Apocalypse contributors, Tyranids mod team and individual asset authors. Preserve each supplied author's credits, component identification and licence. Conversion does not transfer ownership. The project terms cover original AIA contributions only. Review separate permissions for the game, mods, dependencies and converted material.

- [Project licence](Notices/LICENSE)
- [Upstream licence text](Notices/MITNC-1.0.upstream.txt)
- [Third-party notices](Notices/THIRD-PARTY-NOTICES.md)
- [Project game-source notes](Notices/GAME-SOURCES.md)

No original game or mod asset, source archive, executable, model or fixture binary is part of this source bundle. The test geometry and pixels are generated locally from numerical examples.

## Credits for the four conversions

AIA by Demeisen. The Ultimate Apocalypse and Tyranids mod teams, the original Dawn of War and Soulstorm teams at Relic Entertainment and individual creators supplied the source material. Games Workshop and the respective publishers and creators retain their rights. These identifiers reproduce the recorded exporter fields as provenance. They can identify an export workstation or account and do not establish sole authorship.

| Conversion | Selected art and exporter field |
| --- | --- |
| Vyper | Ultimate Apocalypse 18955a Hotfix 2, `vyper_codex`, Marco Melo |
| Fire Prism | Ultimate Apocalypse 18955a Hotfix 2, `fire_prism_codex`, Luis Melo |
| Falcon movement references | Relic Entertainment, Dawn of War, `falcon_grav_tank`, Jschober |
| Trygon | Tyranids_Art, `trygon`, Marcos2_Admin |
| Tervigon | Ultimate Apocalypse 18955a Hotfix 2, `carnifex_uber`, Warsmith. The older Tyranids_Art version by export account Marcos2_Admin stays outside the conversion. |

Credit to 星辰StarrySky for the described C# review workflow. The tests here use AIA's own Python readers. The AIA parts of the GLB writer share utilities with its Space Marine 2 readers. Wildenhaus's [LibSaber](https://github.com/Wildenhaus/LibSaber) supplied a format reference for `tpl_reader.py`. The Falcon animation provider supplied motion tracks only. Keep these credits, the project license and the component notices with copies.

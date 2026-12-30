# Chaos and Daemons

[Catalogue](../../index.html) · [All roster rows](../../docs/roster.tsv) · [Source file](../../AIA/GameAssets/plugins/DoW4.ModKit.Packs/ChaosDaemonsUA/aia-chaos.modkit.json) · [Credits](../../CREDITS.md)

The `1.0.0-chaos.23-vandea.1.legion.7` definitions contain 178 units and 37 structures. 162 units appear in explicit recruit menus, and 27 structures have explicit construction options. These counts describe the operations in this source snapshot. Some entries require separate helpers or use inherited game behaviour.

| Files | Contents |
| --- | --- |
| [Pack](pack.json) · [Race](race.json) | Versions, supported game builds, requirements, faction configuration and start options |
| [Units](units.json) · [Buildings](buildings.json) | Cost, squad size, menu placement, declared prerequisites and original operation numbers |
| [Production](production.json) · [Research](research.json) | Construction and recruit operations, research menus, helper costs and research conditions |
| [Weapons](weapons.json) · [Abilities](abilities.json) · [Add-ons](addons.json) | Explicit weapon, ability, transport and equipment settings |
| [Names](names.json) · [Mapping](mapping.json) | Supplied text and template IDs. A recruit menu may use a different template from the cloned unit. |
| [Paint](paint.json) · [Schemes](schemes.json) | Material references and colour data. These lists include available companion maps. |
| [Sources](sources.json) · [All assets](../../manifests/unit-files.tsv) | The path, release ZIP, byte length and SHA-256 of each asset |

## Legion workshop

[Rigs](rigs.json) · [Loadouts](loadouts.json) · [Equipment and attachment paths](equipment.json) · [Research and balance helper](../../AIA/GameAssets/plugins/DoW4.ModKit.Packs/ChaosDaemonsUA/aia-research-costs.json)

The active catalogue uses 82 of the 86 rig and pose pairs directly. The 152 actual loadouts and 145 actors take precedence over the historical header totals in the [original armory](../../AIA/GameAssets/plugins/AIA.Chaos/Arms/Armory.json). The Crowned Keeper remains active. The Chitin designs are historical studies. The cultist mortar extends the 63-joint actor with a 68-joint pose and mounts equipment on joints 64 through 67.

The helper supplies prices for all 168 cloned research topics. Its separate requirements still apply when a menu operation alone suggests an earlier unlock. The three power node labels in the catalogue are derived from their IDs because the pack does not override those names.

The original faction definition has a Black Templars bootstrap value. The [Chaos helper](../../Thunderhawk/README.md) applies the selected legion or a Chaos fallback where a battle slot is available. See [all nine palettes](../../Workshop/Gunship/README.md). The converted Machine Pit gunship and the native HQ delivery use separate routes.

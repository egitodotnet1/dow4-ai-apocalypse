# Sunreach | Conquest · credits

**Demeisen / AI Apocalypse** developed the map integration, F30 Castigator assembly and interior, Conquest simulation, camera handoff, controls, flight and armour systems, conversions and testing tools with AI assistance. Thanks to 星辰StarrySky for describing the C# playback approach. AIA wrote its own tools for geometry and pose inspection.

## Models and equipment

- **ServoScribe** supplied Vindicare Assassin Origin 2.1. Twelve selected suit, equipment, weapon and texture files are retained. The AIA runtime binds the suit and gloves to the player, separates moving parts, adds weapon handling, uses the sheathed handle for the dagger and supplies the blade and motion.
- The pistol derives from [Exitus gun](https://sketchfab.com/3d-models/exitus-gun-205635ec16ce497c99bc2465530a0817) by [kornilov-lenya](https://sketchfab.com/kornilov-lenya), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). The source adaptation reduced the triangle count, removed the side logo and added a skull. AIA adds grip, firing, switching, aiming and reload motion at runtime. Preserve the original credit in `Crew/Origin/Credits.txt` with any permitted copies. CC BY 4.0 continues to govern that work.
- **Invictus 2.4**, [Workshop item 3860213812](https://steamcommunity.com/sharedfiles/filedetails/?id=3860213812) for Call to Arms – Gates of Hell, supplied the retained Valkyrie rig, ramp, doors and weapon parts. The aircraft finish also uses material from **Dawn of War II Elite**. Credit the Invictus and Elite contributors.
- **Warhammer 40,000: Gladius – Relics of War** supplied the Thunderbolt, Kill Bursta and Ork Battlewagon and Deffkopta material adapted for the Warkopta and its escorts. Credit the original developers and artists. The Baneblade uses the existing AIA heavy vehicle conversion and donor recoil.
- Credit the **Ultimate Apocalypse** team, the **Astra Militarum UA** contributors and the artists of the original Dawn of War games for source rules, the Guard fittings, converted infantry, equipment, terrain and materials. The flight crew uses a fitted Cadian. Dawn of War IV provides native effects, unit services and the Mechanicus attendant through the player's installed game.
- The F30 and its working interior use the project’s Castigator model, fitted parts and supplied material library. The earlier AIA collection also credits **Adeptus Titanicus: Dominus** as a Titan model, material and movement reference. That collection-wide credit does not identify every F30 component.

## Sound and images

**Invictus 2.4** provides aircraft, weapons, crew calls and the eleven non-musical effects used in the AIA mechanical mix. **The Crucible** provides the Kommando and Bursta cues. **Titanium Wars** provides the two Fly cues. **Ultimate Apocalypse** provides the Big shoota and Dual shoota effects. The [sound register](Sound.tsv) identifies the source and timing of each converted clip. [Effects.tsv](Effects.tsv) identifies the mechanical layers used to rebuild the cockpit and exterior cues. No music or personal recordings are included.

The project supplies the three embedded UI images in editable PNG form. Preserve all component terms when reusing the converted parts.

## Terms and requirements

Warhammer 40,000, its characters and marks belong to Games Workshop and the respective rights holders. Credit the relevant developers, including Relic Entertainment and KING Art Games. This is an independent fan project. BepInEx, Harmony, Il2CppInterop and the optional DoW4 ModKit and faction packs remain separate projects with their own notices. Supply your own game and loader.

Copyright © 2026 Demeisen for original AIA contributions. Preserve the complete Demeisen AI Apocalypse No Claude License 1.0 including section 2(e), the upstream MITNC-1.0 text and all component notices. The AIA license applies only to the original contributions covered by it. The source material, third-party programs and separately licensed assets retain their own terms. Credits record provenance and do not convey additional distribution permissions.

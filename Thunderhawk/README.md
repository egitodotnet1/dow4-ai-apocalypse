# Chaos Thunderhawk colours

**An experimental replacement for two AIA helpers.** Use a copy of a matching AIA profile. These files are for testing. They have no live skirmish signoff.

## Choose one build

Exit the game. Check the SHA-256 of `BepInEx/plugins/DoW4UAPort/DoW4UAPort.dll` in the test profile. Keep an untouched backup outside the plugins directory.

| Current helper | Existing SHA-256 | Replacement in the release ZIP |
| --- | --- | --- |
| 0.8.104 | `22cb12f96e715c24f495381065ba32844dd15619a6bc55e8e88725cd2ebedba7` | `104/DoW4UAPort.dll` (0.8.104.2) |
| 0.8.105 | `17fbf680ae80cc3322d7c49d83cbba3d89141cb8a6ffe498e955a33c2236dbf3` | `105/DoW4UAPort.dll` (0.8.105.2) |

Copy only the matching DLL over the original file in the test profile. If neither hash matches, keep your existing file. The DLLs use the same plugin ID and cannot be loaded together. Leave the `Thunderhawk` source and sample folders outside the game. To roll back, close the game and restore the original DLL from the backup.

This helper expects the existing Chaos faction with ID 6 and a working BepInEx IL2CPP environment. The tested DoW4 ModKit assembly has SHA-256 `b2aaf7a11f69d9267a2a1e11303d0e45e8dea6596aba7b1dc4a95a26f6af00d0`. The rest of the profile, game and ModKit remain separate.

## How the colours work

- HQ deliveries use the native painter. When the game supplies a Chaos battle slot, the helper copies the scheme, clears donor decals, colours armour and trim, and leaves the original material alone. The actual battle owner takes priority over the lobby. No slot means no safe way to distinguish Chaos from a genuine Space Marine player. The helper leaves fixed ownerless scheme IDs alone.
- The Machine Pit's `unit_cha_thunderhawk` uses a converted skin. The helper checks the skin rule, the actual unit, battle owner, material count and source texture hash. It colours a separate texture for the unit and restores the previous material on release. Unsupported source textures keep their original finish. A new lease picks up the current scheme.
- An explicit Chaos palette or a recognized custom Chaos scheme takes priority. Otherwise `[Chaos]` → `ChaosScheme` in `local.dow4.uaport.cfg` supplies the fallback. Its default is `blacklegion`. Ignore any old setting that selected a loyalist chapter. Leave the faction's bootstrap configuration intact.
- Supported profile names are `blacklegion`, `alphalegion`, `deathguard`, `emperorschildren`, `ironwarriors`, `nightlords`, `thousandsons`, `wordbearers` and `worldeaters`. The profile table alone does not add entries to the in-game picker.

## Field check

1. Start a skirmish with Chaos and a genuine Black Templars opponent. Choose a visibly different Chaos palette such as World Eaters.
2. Watch a delivery above the Chaos HQ, then recruit the Machine Pit gunship. Look for the correct armour and trim on both, with the loyalist white cross absent. Verify the opposing aircraft still has its own insignia.
3. Reuse the slot with a second palette in another match. Check the change on both paths and look for `AIA Chaos colours` in the BepInEx log. Check normal maps, exhaust and weapons while the camera moves and when the aircraft unloads.
4. A fixed native paint key, an unsupported ModKit lease or a material baked elsewhere could bypass these paths. A passing offline report cannot settle those cases.

## Repeat the checks

From the `Thunderhawk` source folder, use Python 3.11+, Roslyn, a .NET 6 targeting pack and the Windows Desktop 6 runtime. The two sample surfaces were converted for AIA from Gladius. Keep them in this source folder. The checks use stand-ins for game services and read both real converted images.

```powershell
python -I -B build.py check
python -I -B build.py 104 --bepinex "D:/TestProfile/BepInEx"
python -I -B build.py 105 --bepinex "D:/TestProfile/BepInEx"
```

Use `--csc` and `--ref` to point at the Roslyn compiler DLL and the .NET 6 reference directory if necessary. All output stays under `Build`. See `build.json` for every source and binary hash and `expected.json` for the measured results. The color tests run on the CPU and do not start Unity. The helper retains the upstream unused field warning for `WeaponFxSwap._calls`.

The nine colour triples are from narfman0's [Chaos scheme data](https://github.com/narfman0/dow4-chaos). See [the accompanying MIT notice](narfman0-MIT.txt). Keep the project terms, source credits and component notices with the download.

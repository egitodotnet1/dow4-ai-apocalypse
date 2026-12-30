# Sunreach Conquest and F30 Castigator

[Controls](CONTROLS.md) · [Credits and component terms](CREDITS.md) · [Plug-in](Plugin/Sunreach.cs) · [Lobby](Plugin/ConquestLobby.cs)

This development snapshot combines a two-player skirmish map, the walkable Castigator deck, vehicles, infantry and the Conquest score. The scenario uses `AIA_CalderaDuel_mp_2p_01` for the two-player layout. Press **V** to deploy in first person. Press it again for third person. **Shift+V** returns to RTS control and **F8** selects a deployment. The native match can continue past the local Conquest scorecard.

## Build a clean copy

Get **AIA-Workshop-Sunreach-01.zip** from the workshop release. Unpack it into an empty folder. Keep the root `LICENSE` and the full `AIA` tree together. These source files are also in Git. The larger art and sound files live in the ZIP. Use an isolated build folder and a local reference set corresponding to your own Dawn of War IV installation.

Run the following from `AIA/AIA-Sessions/SunreachConquest` using Python 3.11 or newer. The first command checks [458 source files](Sources.tsv) and [135 runtime files](Runtime-assets.tsv). Omit `--assets` to verify a source-only checkout. For the second command, replace the example paths with your own Roslyn compiler, .NET 6 reference assemblies and BepInEx 6 IL2CPP reference directory containing `core` and generated `interop` assemblies.

```powershell
python -I -B build.py --assets "../../GameAssets/plugins/AIA.Sunreach"
python -I -B build.py --assets "../../GameAssets/plugins/AIA.Sunreach" --csc "D:/Compiler/csc.dll" --ref "D:/References/net6.0" --bepinex "D:/References/BepInEx" --out "D:/Build/Sunreach-01"
dotnet run --project Checks/Sunreach.Checks.csproj
```

The final command uses the .NET 6 SDK and runtime. The [input checks](Checks/InputChecks.cs) simulate key presses against the desktop bindings. The [lobby checks](Checks/LobbyProbe.cs) exercise preset recovery with a simulated setup service. Use `--edits` for intentional changes to listed C# sources. It still checks the runtime digests. The build produces `AIA.Sunreach.dll` in your chosen scratch directory. No game, loader, compiler, player installer or donor archive is included.

## Work on the model

Open `City/Hull` under the asset folder for the Castigator assembly, three geometry levels, moving parts, surfaces, sockets and rig. The related code lives in `Castigator` and alongside the other shared modules in [Sources.tsv](Sources.tsv). See `Crew/Origin/Credits.txt` for the Exitus pistol attribution. Terrain textures live in `Map`. [Guard](Images/Guard.png), [Ork](Images/Ork.png) and [Regalia](Images/Regalia.png) are the original PNG streams embedded in the C# sources. Their dimensions and checksums are listed in [Images.tsv](Images.tsv).

## Work on the sound

[Sound.tsv](Sound.tsv) lists all 75 converted or mixed cues with source credits, rates, sample counts and SHA-256 of each signed 16-bit mono PCM payload. [Effects.tsv](Effects.tsv) identifies the eleven mechanical inputs. The **Rail** and **Transfer** banks use the workshop mix. All four inside/outside pairs and the firing report are built solely from named mechanical effects. The rail reader retains its 3,408-sample muzzle marker at 48 kHz. Charge, sonic crack and both impact cues match the earlier effect conversions exactly. Keep both banks with the corresponding `Charter.cs` and `KitFile.cs` checksum constants.

For optional sound editing, [mechanics.py](mechanics.py) accepts an effects directory laid out as in Effects.tsv and a new, empty destination path. It requires NumPy and SciPy. The reference build used Python 3.12, NumPy 2.5.4 and SciPy 1.18.1. The script reads only those eleven WAVs supplied by the artist. It writes the two replacement banks to a separate directory. Compare the output with Runtime-assets.tsv before using it. Different numerics or compression versions may change file hashes. If intentionally changing the sound, update the two C# constants and both manifests in your own copy.

## Test scope

This is a developer build. In-game checks remain for the map tile, native AI handoff, live rendering, memory, controls, transitions between camera modes, the interior sound mix and returning to the menu. Preserve [the project notices](../../../THIRD-PARTY-NOTICES.md) and the [component credits](CREDITS.md).

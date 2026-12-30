# The nine Chaos liveries

[Download the offline 3D viewer](https://github.com/egitodotnet1/dow4-ai-apocalypse/releases/download/workshop-2026.12/AIA-Workshop-Gunship-01.zip) · [Helper and build instructions](../../Thunderhawk/README.md)

![Nine Chaos colour schemes on the same converted Thunderhawk](Legions.png)

Extract the ZIP. Open `Workshop/Gunship/Review.html` in a recent browser with WebGL 2. Drag the craft or press the arrow keys to rotate. The wheel and plus or minus keys control zoom. Use **Original texture** to compare the selected legion with the converted albedo. **Reset** restores the camera. Everything runs locally.

The model is the **Machine Pit gunship**. Toggle between the one-joint ModKit mesh and the 49-joint Legion mesh in the rest pose. They have the same UVs and triangles. The two texture buttons select the original 0.8.104 and 0.8.105 inputs. Lighting is illustrative. A native HQ delivery uses a separate game painter. A live check still needs to establish that its owner slot reaches the painter and that donor markings are gone.

## Rebuild or audit

From the repository or the extracted ZIP, run `python Workshop/Gunship/rebuild.py`. Python 3.10 or newer suffices. The local script replaces `Review.html` beside it. Avoid opening the unbuilt `gunship.html` template directly.

- [Details](Details.json) lists the two material inputs, both converted skin hashes and 18 expected RGBA digests. Each represents all 1,048,576 texels in texture file row order. The code also checks that each alpha value remains unchanged.
- [The browser code](gunship.js) verifies the original textures and mesh surfaces, computes the selected palette and checks it against the offline [C# paint routine](../../Thunderhawk/Armour.cs). The backing data includes no runtime dependency on the game.
- [Test summary](tests.json) gives the viewport checks. Studio shading and camera position only affect the display. The checks compare unlit colour bytes.
- Each `MeshN.bin` is a little-endian stream of 30,209 vertices with eight 32-bit floats each, followed by 62,475 unsigned 32-bit indices. Each vertex stores position XYZ, normal XYZ and UV. The full rig files live with the Chaos and Legion unit assets.

The conversion uses Gladius by Proxy Studios and Slitherine. Colour profiles come from narfman0’s Chaos pack under the [MIT notice](../../Notices/narfman0-MIT.txt). See the [full credits](../../CREDITS.md) for the artwork and underlying IP.

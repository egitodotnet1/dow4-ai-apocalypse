# Model and texture budgets

Open [performance.html](../performance.html) locally to compare a roster, set the visible count and projected height, and inspect the cost of sharing textures. [The complete table](../manifests/performance.tsv) includes source paths and hashes for individual geometry files. The figures describe the workshop snapshots. They are estimates for a scene, before culling, additional passes and engine allocations.

## Build a comparison

1. Pick the specific geometry revision and visibility state you will use. Set the number actually in view. A static prop, a held unit and a recruitable unit can be compared without changing the game roster.
2. Look at the sum of visible triangles per frame. Move the projected height from close view to battle view. Prioritize meshes with many projected faces smaller than a pixel.
3. Compare the full mip chain in RGBA8 and BC7. The worksheet accounts for exact shared images once in a selection. Allocator overhead, material instances, texture streaming, platform fallback and resident mips require an engine capture.
4. Choose changes in a working copy. Keep the silhouette, attachment frames, joint order, hidden geometry choices and the original texture masks. Retest contact and motion before replacing a level.

For example, the paired preview’s Hormagaunt has 1,842 triangles. One hundred visible copies cost 184,200 triangles for one pass before culling. At a projected height of 128 pixels, 262 triangles per copy have an estimated projected area below one pixel. One shared 512 by 512 RGBA8 sheet with mipmaps costs 1,398,100 bytes, about 1.33 MiB. Duplicating the material on every instance can change the real allocation.

## Working targets

The following guidelines came from narfman0. Treat them as art targets. A recorded frame time or hardware limit needs a separate measurement.

| Asset | Triangle guideline |
| --- | ---: |
| General model | under 100,000 |
| Massed unit | under 20,000 |
| Commander | around 50,000–75,000 |
| Hormagaunt | around 10,000 |

Try three to six levels selected by projected size or distance. A starting sequence is 100,000, 50,000, then 25,000 triangles. Add levels if a commander needs a smoother transition. An asset already below a target can still benefit from fewer material changes or better small-scale readability.

## What was measured

- 33 paired-preview entries, including eight trainable profiles, 20 other rigs, an attachment and four building overrides.
- 69 workshop GLBs using their default scene, including the four Reserve models.
- 262 static files with geometry and 209 skinned files in the wider roster. The additional static file `Teething_Problems.mkmesh` carries material slots and no triangles. Mesh counts and unit counts describe different things.
- Three Sunreach Castigator hull levels. In this particular workshop snapshot the three levels contain 5,050,138, 3,738,007 and 1,384,503 triangles. The same 24 sheets budget about 600 MiB as RGBA8 or 150 MiB as BC7 with full mips. Other development revisions can use a different texture bank. These are large first-person hulls and historic experiments. Do not use them as targets for a massed unit.
- There are 200 roster paint pools whose candidate maps may exceed a single loadout. Nine skins have unresolved texture links. Their missing cost remains unknown. A zero in those rows means that no linked map was counted.

In the Castigator code for this snapshot, the close tier enters below 96 distance units and leaves at 121. The intermediate tier enters below 257 and leaves at 301. Being aboard forces the close tier. Choosing different entry and exit distances prevents repeated switches near a cutoff.

## Repeat a geometry check

From the workshop root, with Python 3.11+ and NumPy, run the following command.

```text
python -I -B tools/budget.py Workshop/Reserve/tyranids_trygon/tyranids_trygon.glb --copies 12
```

Pass `--texture image.png` once per sheet to include standalone images in the command-line calculation. It uses Pillow for image dimensions. The CLI counts explicitly supplied sheets only. The interactive worksheet adds its prepared texture links.

Zero-area faces are counted separately. A nonzero face up to 10⁻¹² times the square of the largest bounding-box span counts as near-zero. Repeated triples compare vertex indices without regard to winding. The tiny-face estimate uses a fixed orthographic view from (1, 1, 1) and heights from 32 through 1,024 pixels. It excludes zero-area geometry and includes edge-on faces. The estimate changes with camera and pose.

For example, the Gate of the Dark Mechanicum static mesh has 696 zero-area faces. The Trygon head includes repeated faces. Inspect duplicated surfaces and intentional two-sided effects before removing anything. Neither the worksheet nor the CLI edits the source.

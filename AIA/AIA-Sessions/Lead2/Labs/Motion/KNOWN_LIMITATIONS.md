# Known limitations

## What has not been shown

* **No real model has been audited.** Every test uses synthetic models generated in this project. Real exports bring habits these models may
  not have. Treat the first runs on a real model as a test of the tool as well.
* **Nothing about visibility.** The tool measures geometry. Whether a player can see a problem depends on camera, distance, lighting, materials
  and speed. Every geometric finding says `visibility: UNVERIFIED`.
* **Nothing about the game.** Engines blend clips, resample curves, limit bone influences, run inverse kinematics and attach weapons at run
  time. The audit describes the file as glTF 2.0 defines it, not what an engine makes of it.
* **No review by a person.** All parts were written by AI agents of one model family, and reviewed by others of the same family that had built
  nothing here: seven after the build (`worklog/E*.md`, 129 findings) and four more after the corrections (`worklog/V*.md`). The reference evaluator in `oracle/`, the test models and the
  checks were written separately, without looking at each other. Later the lead, who knew all sides, corrected the checks; after the first matrix run also the truth module and the expectations
  of seven cases. A misreading that all share would stay unnoticed.
* **One machine.** Windows 11, Python 3.12.10, NumPy 2.5.4. The sources contain nothing newer than Python 3.10, but were never run with it. Another
  NumPy or processor may round a last digit differently; then `python -m synth --check` reports a difference.

## What the tool cannot evaluate (reported as UNSUPPORTED, never as PASS)

| what | why |
|---|---|
| Draco compressed geometry. Node animation of such a file is still evaluated | there is no decoder in the standard library or NumPy, and installing one was not allowed |
| Meshopt compressed files. Usually their animation is compressed as well, then nothing can be said about motion | the same |
| Buffers outside the GLB file | the tool reads the one file it is given and never follows a path or address from it |
| `KHR_animation_pointer`. If a channel aims at a node, that node counts as unknown. If it aims at a place nobody can judge, such as a physics extension, every node does. If it aims at a material, texture, light or camera, all other results stand, but the model as a whole cannot PASS | the extension can animate any property of any extension. Only its aim is understood, so that nothing is called sound that it might move |
| GPU instancing, unknown extensions that could move or reshape something, unknown entries in `extensionsRequired` | nobody can say what they do to the pose |
| Channel paths other than translation, rotation, scale and weights, interpolation other than LINEAR, STEP and CUBICSPLINE | glTF 2.0 defines no others |
| Key times beyond one hour (usually milliseconds taken for seconds), more than 2 million samples or 4 million poses (samples x nodes) per clip, more than 1 GiB of morph data per primitive | memory. The largest animated file tried so far had 29 MB, the largest one that went through a whole audit about 2 MB |

Materials, textures, cameras, lights, normals and tangents are not checked at all. Extensions that only change those are named in a note.

## Limits of the measurements

**Time**
* Results hold at the sampled times: every frame at the chosen rate plus every keyframe. Something that happens only between two samples is
  missed. Raise `sampling.fps` or `sampling.subframes` for fast motion.
* **A wrong key is only called a jump if keys lie close together.** Where they lie several frames apart, interpolation turns the wrong key into a quick movement over all these frames. A person
  may see a twitch; the tool cannot tell it from a movement that is wanted, and passes it. With keys more than 1.5 frames apart (for example 15 per second, examined at 30) even a
  single wrong key can look like a movement of three frames. Every result of this check says so. A higher `sampling.fps` does not help, it spreads the wrong key over more frames; the rate of the keys is best.
* A joint that turns quickly by itself, faster than within three frames, is called a jump, for example the sole of a foot that comes down hard. List it under `rotation_continuity.ignore` or raise `min_spike_deg`.
  A jump of a whole chain in a frame in which one of its joints makes a quick movement of its own is not noticed.
* In clips of more than 4000 samples (over two minutes at 30 fps) the two farthest poses are searched from coarse to fine. Short movements are not lost, but the range that is reported may be smaller than the true one, at most by
  twice what the part moves within half a step of that search.
* Two rotation keys exactly 180 degrees apart have no defined direction in glTF. The tool takes one, an engine may take the other.
* A loop is judged by its first sample and its clip end. If the last key is meant to lie one frame before the loop point, the clip is
  reported although an engine may blend over it. A wheel with five equal spokes that ends a fifth of a turn further looks closed but is reported; list it under `loops.ignore`.
* glTF time starts at 0. If an exporter writes the first key at frame 1, the clip holds its first pose until then. For loops that is a warning; some engines cut
  this time off.

**Names and landmarks**
* Components are matched by node name, path or index. The tool cannot see that a node called `Jaw` is a jaw.
* Contact checks measure the points the configuration names. A badly placed point gives a precise answer to the wrong question.
* `suggest` describes the file as it is. It cannot notice what is missing. A mesh with one or two morph targets is drafted as one surface; if these are two eyes, use `unit: target`.
* Two clips with the same name cannot be told apart. The audit says so (UNKNOWN) and examines neither.

**Independent motion**
* What hangs below a component counts for it. A frozen arm that carries a spinning part passes; the result then says that the arm itself stands still. Name such
  a part as a component of its own. (Of a surface that an item of `surfaces` examines only the pulse is left out: that it turns or moves counts for the arm.)
* A part that is meant to do nothing but pulsate belongs under `surfaces` only. Under `independent_motion` it is called frozen, because its pulse is judged elsewhere.
* A part that moves for a moment and then stands still passes. If it stands still for more than half of the clip, the result says how long.
* Shared timing is not always a mistake. Legs repeat each other, jaws mirror each other. Declare intended relations, otherwise they are reported.
* A reversed pure sine looks the same as one that is late by half a period. It is called mirrored, and the record says so.
* Nodes of two components are paired by the distinguishing part of their names, otherwise by their order. If one node of a limb has a name without the word all others share, such as a lamp in one hand, the joints of that limb
  are paired by their order too.
* Arms with several hinges about different axes that are all reversed are no mirror image of each other: no plane does that. They are called synchronized, also if `mirrored` is allowed.
* A copy that is one frame late is called synchronized. In a slow movement one frame makes no difference, there it is called duplicated.
* In a file without a hierarchy the movement of the whole model is part of every curve. It is taken out only if `model.root` names a node that carries it.

**Surfaces**
* The pulse is that of the vertex that moves most. A surface whose vertices move one after the other is described by one of them.
* **Some surfaces in unison are put down to chance** unless `sync.max_cluster_size` is set: up to 4 of 24 in the same rhythm with the default tolerance, 5 of 37. Two exact copies are reported if the pulses begin at any time.
  If all of them begin on whole frames or keys, two of many share a frame by accident. Then it takes a larger group: of 24 eyes with 48 possible beginnings 5 in one frame; 2 to 4 are named in the result, but are no finding.
  If no two eyes may ever pulsate together, set `max_cluster_size` to 1, and expect alarms for models in which two of many meet by accident. With the default about one sound model in twenty is accused all the same.
* A pulse with fewer than about seven keys, or frames, is not known well: its peak is read from three of them.
* Pulses made by scaling a *parent* are not counted for the child. The record mentions it.
* Of a skinned mesh the best fitting rigid motion is removed and everything else counts as deformation, also a limb that bends. Its base shape is the pose in which
  it is largest, because the bind pose is not available. Eyes that are morph targets of one skinned body belong into a group with `unit: target`. A `probe` narrows the view to the connected piece of the
  mesh it lies on. Where the whole skin is one connected piece, the motion of the limbs cannot be told from a pulse; name the joints as components instead.
* Finding the most mobile vertex of a large skinned surface takes time: all its vertices are examined in every sample. A `probe` avoids that.

**Feet**
* The ground is one horizontal plane. Slopes, stairs and moving platforms are not modelled.
* Only the configured landmarks are tested, not the whole sole.
* **Declare `planted` intervals if you know them.** Without them planted phases are detected by height. Landing and lifting off are then left out, so a slide that only
  happens there is an observation and not a finding, and a foot that comes down less often than it should is not noticed. A foot that never stands at all gives
  UNKNOWN: whether it slides cannot be said.
* Where standing begins is read from how fast the height of the foot changes. Long steps that are hardly lifted, or put down very softly, can give a false `FOOT_SLIDING` in detected phases: in two studies with sound synthetic gaits
  4 of 108 and 18 of 144. Such findings have confidence *medium* and say so.
* What such a study missed: of 480 damaged gaits 27, mostly slides within the first or last frame of a short stance, and rolling feet of which every single landmark stays within its limit.
* The mode `forward` knows straight lines only. For a walk along a curve whose root travels, leave the mode `unspecified` and list the root under `loops.ignore`; otherwise the loop is called broken.
* If the last key of a loop lies one frame before the loop point, a standing foot seems to jump there. The result says so.
* A low swing below `contact_height` for at least 0.1 s can look like a slide. The private Lead 2 revision checks speed at the foot radius during a fixed-centre turn, as well as the usual travel speed on a walk. It needs a visible pivot, another lower contact and enough turn to measure. A changing pivot, a small turn, a clipped swing, a foot skimming the same height as a genuine plant, or an unconfigured yaw can still give a false alarm. Declare the foot's planted intervals when known. A fast elevated drag along exactly the same arc as a swing can fool this test.
* If the game itself turns the model while it steps on the spot, say so with `treadmill_yaw_deg_per_s`. Otherwise sound feet seem to slide.
* The height of the root is measured but only judged if `max_height_change` is set, because many models bob up and down.
* Without `treadmill_speed` the speed of the ground is estimated from the feet. An error all feet share stays unnoticed; confidence is lower. If only two feet give the speed and one slides, nobody can tell which, and the result says that.
* Stride symmetry assumes that neighbours in the list of feet are left and right partners.
* A hand and the object it holds: turning of the object about its own long axis is not measured. Swivelling is told, and judged only with `max_swivel_deg`.

**Clipping**
* Crossing triangles are proven at the examined frames only. Fast parts can pass through each other between two frames.
* Surfaces that sink into each other by less than 0.0001 of the size of the smaller part count as touching, and far from the origin by less than what 32 bits can store at the place where they meet (0.05 mm at 100 m, 5 mm at 10 km).
* If no examined clip shows a joint of the rest pose, for example because the only clip is the one in which the shoulder is torn out, a declared overlap covers everything between the two parts. Examine at least one clip in which they are together.
* "Inside" is only decided for closed meshes. An open shell cannot contain anything; the record says which mesh is open.
* The gap is exact when parts are close. Farther apart it is a proven lower bound, marked "at least".
* When more triangle pairs than `max_triangle_pairs` would have to be compared, the result is UNKNOWN, even if crossings were found already. They are listed.
  The search for parts that lie completely inside others does not count towards that limit, so with dense closed meshes it can take long.
* A hollow part that was modelled without an inner wall counts as solid: what is in it is "inside".
* For skinned meshes it is not known whether they overlap without animation.

**Reader**
* Joint weights that do not add up to 1 are divided by their sum and reported. A viewer that applies them as stored shows something else.
* A cubic spline that passes through a rotation of length zero between two samples is not noticed.
* `KHR_node_visibility` is taken as it is stored in the file: what is switched off is not examined. A node that a clip switches on or off through it is not judged in any clip, nor is anything below it, because nobody knows when it can be seen. Then
  the model cannot PASS.
* If a skinned node itself has a broken animation channel, its mesh counts as unknown, although glTF ignores the transform of that node. That is
  overcautious.

## Viewer

* Schematic: points, lines and bones, reduced for dense meshes. Lines of a strongly reduced mesh connect real vertices but are not always edges.
* Tested in headless Edge with software drawing at four window sizes, light and dark. Not in Firefox or Safari, not in a visible window, not on a
  tablet, not with a screen reader. Nobody but its authors and reviewers (AI agents) has used it.
* Very large results are thinned out until the page stays below 60 MB. Findings are never dropped, and the page states what was reduced.

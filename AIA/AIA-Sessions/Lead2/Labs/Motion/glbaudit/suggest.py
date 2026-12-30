"""Drafts a configuration from a GLB so that nobody has to start with an empty file.

A draft describes what the file *contains*. It cannot know what the file *should*
contain: a missing eye is missing in the draft as well, and an arm that is frozen
by mistake looks intentionally still. Every guess therefore carries a ``_todo``
note, and nothing is guessed that would silently hide a problem.
"""
from __future__ import annotations

import json
import re
from collections import Counter, OrderedDict
from typing import Any, Sequence

import numpy as np

from .config import SCHEMA_ID, LoopSpec, parse_config
from .engine import clip_length
from .interfaces import PoseTrack, SceneModel, TimeGrid, TooLarge
from .mathx import quat_angle_deg, transform_points

#: Checked in this order, so a Piston_Rod is a piston and not a weapon.
ROLES = (("foot", "foot|feet|hoof|paw|toe"), ("leg", "leg|thigh|shin|hip|knee|calf"), ("jaw", "jaw|mandible|mouth"),
         ("piston", "piston|hydraul|strut|shock"), ("wheel", "wheel|gear|rotor|fan"),
         ("arm", "arm|shoulder|elbow|claw|tentacle"), ("hand", "hand|wrist|finger|grip"),
         ("head", "head|skull|neck"), ("weapon", "staff|sword|gun|weapon|rod|axe|spear|blade|hammer|shield"),
         ("eye", "eye|pupil|lid"))


def _role(name: str) -> str:
    return next((role for role, words in ROLES if re.search(words, name, re.IGNORECASE)), "")


def _family(name: str) -> str:
    """Name without numbers and side words: Arm_L2 and Arm_R1 belong together."""
    base = re.sub(r"\d+", "#", name)
    parts = [p for p in re.split(r"[\s_.\-]+", base)
             if p and p.lower() not in {"l", "r", "left", "right", "front", "back", "rear", "upper", "lower", "fl", "fr",
                                        "bl", "br", "rl", "rr", "#"}]
    return "_".join(parts).lower() or base.lower()


def _height(scene: SceneModel) -> tuple[float, str]:
    """Height of the model, which scales the suggested tolerances, and the same in words. Rigid meshes are measured in the rest pose. A skinned
    one is where its joints put it, whatever its own node does, and its vertices may be stored in centimetres; so it is measured posed."""
    world: dict[int, np.ndarray] = {}
    levels, skinned = [], []
    for start in (n.index for n in scene.nodes if n.parent is None):
        for index in scene.descendants(start):
            node = scene.nodes[index]
            world[index] = (world[node.parent] if node.parent is not None else np.eye(4)) @ node.rest_local
            geometry = scene.geometry(index) if node.in_scene else None
            if geometry is None or not len(geometry.positions):
                continue
            if geometry.joints is not None:
                skinned.append(index)
            elif np.isfinite(world[index]).all():
                levels.append(transform_points(world[index], geometry.positions)[:, 1])
    levels += _posed_levels(scene, skinned)
    height = max(map(np.max, levels)) - min(map(np.min, levels)) if levels else 0.0
    if not height > 0:
        return 1.0, "nobody can tell how high the model is, so the tolerances are those for a height of 1"
    return float(height), f"the model is {height:.4g} high, skinned meshes as their joints hold them when a clip begins" if skinned else \
        f"rest pose is {height:.4g} high"


def _posed_levels(scene: SceneModel, nodes: Sequence[int]) -> list[np.ndarray]:
    """How high the vertices of the skinned meshes lie when a clip begins. Of the clips that tell most about them (channels that cannot be read
    leave some unknown) it is the one of middle height: a character may begin a clip scaled to nothing, or with raised arms."""
    found = []
    for clip in scene.clips if nodes else ():
        track = scene.evaluate(clip.index, TimeGrid(1.0, clip.duration, np.zeros(1), np.ones(1, dtype=bool), np.zeros(1, dtype=bool)))
        levels = np.concatenate([track.surface_points(node)[0, :, 1] for node in nodes])
        found.append(levels[np.isfinite(levels)])
    most = max(map(len, found), default=0)
    known = sorted((levels for levels in found if len(levels) == most), key=np.ptp) if most else []
    return known[len(known) // 2:][:1]


def _root(scene: SceneModel, animated: set[int]) -> int | None:
    """The topmost animated node that carries at least half of all animated nodes."""
    if not animated:
        return None
    order = [i for n in scene.nodes if n.parent is None for i in scene.descendants(n.index)]
    below = dict.fromkeys(order, 0)
    for i in reversed(order):                          # children come after their parents, so this counts from the leaves up
        below[i] += i in animated
        if scene.nodes[i].parent is not None:
            below[scene.nodes[i].parent] += below[i]
    carriers = [i for i in order if below[i] * 2 >= len(animated)]
    return next((i for i in carriers if i in animated), carriers[0] if carriers else None)


def _chains(scene: SceneModel, moving: set[int], root: int | None, surfaces: set[int]) -> list[list[int]]:
    """Split the animated hierarchy into limbs: runs of animated nodes without a branch. A limb ends before a foot, because the ground checks
    need that as a component of its own, and before an eye that is examined under surfaces: its motion must not pass for that of the arm."""
    def animated_parent(node: int) -> int | None:
        return next((a for a in scene.ancestors(node) if a in moving), None)

    children: dict[int | None, list[int]] = {}
    for node in sorted(moving):
        children.setdefault(animated_parent(node), []).append(node)
    chains = []
    for parent, starts in children.items():
        if parent is not None and parent != root and len(starts) == 1:
            continue                      # continues the chain of its parent
        for node in starts:
            chain = [node]
            while node != root and len(children.get(node, [])) == 1:
                node = children[node][0]
                if node in surfaces or _role(scene.nodes[node].name) == "foot" and _role(scene.nodes[chain[-1]].name) != "foot":
                    chains.append(chain)
                    chain = []
                chain.append(node)
            chains.append(chain)
    return sorted(chains)


def _travel(track: PoseTrack, root: int, tolerance: float) -> tuple[dict[str, Any], str]:
    """What the root does in the file, as the draft of an expectation, and the same in words."""
    shift = track.world[-1, root, :3, 3] - track.world[0, root, :3, 3]
    turn, flat = _yaw(track, root), np.array([shift[0], 0.0, shift[2]])
    length = float(np.linalg.norm(flat))
    words = f"from first to last frame the root moves by {np.round(shift, 4).tolist()} and turns by {turn:.1f} deg about the vertical axis"
    if length <= tolerance and abs(turn) > 5.0:
        return {"mode": "turning", "yaw_change_deg": round(turn, 1), "max_root_deviation": tolerance}, words
    if length > tolerance and abs(turn) <= 5.0:
        ahead = abs(flat[2]) >= 0.995 * length                # along the front of the model, or backwards
        return {"mode": "forward", "distance": float(f"{flat[2] if ahead else length:.4g}"), "distance_tolerance": tolerance,
                "max_root_deviation": tolerance, **({} if ahead else {"direction": (flat / length).tolist()})}, words
    return {"mode": "unspecified"}, words


def _seam(track: PoseTrack, travels: int | None, limits: LoopSpec) -> list[str]:
    """What keeps a clip from being a loop, in words: how far first and last pose are apart, of every property that the check of the seam would
    report. ``travels``: a node of which only size and shape have to close."""
    known = [n for n in track.clip.animated_nodes() if n not in track.poison]
    placed = [n for n in known if n != travels]
    shapes = [track.weights[n] for n in known if n in track.weights and track.weights[n].shape[1]]
    largest = lambda values: float(np.max(values, initial=0.0))
    apart = (("rotation", largest(quat_angle_deg(track.rotation[0, placed], track.rotation[-1, placed])), limits.max_rotation_deg, " deg"),
             ("translation", largest(np.linalg.norm(track.translation[0, placed] - track.translation[-1, placed], axis=-1)),
              limits.max_translation, ""),
             ("scale", largest(np.abs(track.scale[0, known] - track.scale[-1, known])), limits.max_scale, ""),
             ("a morph weight", max((largest(np.abs(w[-1] - w[0])) for w in shapes), default=0.0), limits.max_weight, ""))
    return [f"{what} by {value:.3g}{unit}" for what, value, limit, unit in apart if value > limit]


def _goes_one_way(values: np.ndarray) -> bool:
    """Whether a curve never turns back by a fifth of its range, like a mouth that opens and stays open. The check of surfaces sees no pulse then."""
    rise, fall = (values - np.minimum.accumulate(values)).max(), (np.maximum.accumulate(values) - values).max()
    return bool(min(rise, fall) < 0.2 * np.ptp(values))


def _pulses(scene: SceneModel, nodes: list[int], alive: dict[tuple[int, int], list[str]], one_way: dict[tuple[int, int], list[str]],
            clips: list[str]) -> list[dict[str, Any]]:
    """What a group of nodes with morph targets has to say about surfaces: a mesh for every eye, which may have several targets to pulsate
    and to blink, or one face with a target for every eye, mouth and brow. Of a face only the targets that move are surfaces, each in the
    clips in which it does. Where a shape only goes one way no pulse can be asked for, so these clips get an entry of their own."""
    def by_clip(item: dict[str, Any], where: Sequence[str], targets: Sequence[int]) -> list[dict[str, Any]]:
        ends = {clip for node in nodes for k in targets for clip in one_way.get((node, k), ())}
        halves = ([c for c in where if c not in ends], {}), ([c for c in where if c in ends], {"require_pulse": False})
        return [{**item, **more, **({"clips": some} if len(some) < len(clips) else {})} for some, more in halves if some]

    names = scene.geometry(nodes[0]).target_names
    if len(nodes) > 1 or len(names) < 3:
        return by_clip({"count": {"exact": len(nodes)}}, clips, range(len(names)))
    together: dict[tuple[str, ...], list[int]] = {}
    for k in range(len(names)):
        if where := tuple(clip for clip in alive.get((nodes[0], k), ()) if clip in clips):         # not one that nobody measured
            together.setdefault(where, []).append(k)
    if not together:                                   # it pulsates by its scale
        return [{"count": {"exact": 1}}]
    clear = lambda k: names[k] if names.count(names[k]) == 1 and names[k] != f"target#{k}" else {"index": k}
    return [entry for where, targets in together.items() for entry in by_clip(
        {"unit": "target", "targets": [clear(k) for k in targets], "count": {"exact": len(targets)}}, where, targets)]


def _note(item: dict[str, Any], targets: Sequence[str], idle: Sequence[str], resting: Sequence[str]) -> str:
    """What a person has to look at in the draft of a group of surfaces. ``idle``: targets that no clip changes, ``resting``: clips of the entry
    that change nothing of the group."""
    some = lambda names: ", ".join(names[:12]) + (" ..." if len(names) > 12 else "")
    out = [f"{item['count']['exact']} is the number found in this file. Replace it with the number the design calls for, otherwise a missing "
           "one cannot be noticed."]
    if item["count"]["exact"] > 1:
        out.append("Among many, some may pulsate in unison by chance, so small groups are not reported. If no two of them may ever do that, "
                   'add "sync": {"max_cluster_size": 1}.')
    if "require_pulse" in item:
        out.append("Here a shape goes one way and does not come back, so require_pulse is false. If it should rise and fall, remove that.")
    if "unit" in item:
        out.append("Every morph target listed here counts as one surface (unit target); if all of them shape one surface, leave unit and "
                   "targets out.")
        if "clips" in item:
            out.append("They are the ones that change in the clips listed here; if they should in others as well, add those.")
        if idle:
            out.append(f"No clip changes {some(idle)}. If one of them should, that is a fault of the file, and nobody will notice it before "
                       "you add it to targets.")
        return " ".join(out)
    if len(targets) > 1:
        out.append("If every morph target is a surface of its own, add unit: target and count the targets.")
    if resting:
        out.append(f"In {some(resting)} nothing of this group changes, so the audit will report it there. If it is meant to rest, name the "
                   "other clips under clips.")
    return " ".join(out)


def _yaw(track: PoseTrack, root: int) -> float:
    """Net turn of the root, counter-clockwise seen from above. More than half a turn is counted correctly."""
    frames = track.world[:, root, :3, :3]
    facing = (frames @ np.linalg.pinv(frames[0])) @ np.array([0.0, 0.0, 1.0])      # pinv: a root may be scaled to 0
    return float(np.degrees(np.unwrap(np.arctan2(facing[:, 0], facing[:, 2]))[-1]))


class NothingToSuggest(Exception):
    """The file has no clip that a configuration could name."""


def suggest_config(scene: SceneModel, fps: float = 30.0) -> dict[str, Any]:
    times_used = Counter(clip.name for clip in scene.clips)
    twins = [name for name, count in times_used.items() if count > 1]
    if not scene.clips or len(twins) == len(times_used):
        raise NothingToSuggest("the file contains no animation, so there is nothing to configure" if not scene.clips else
                               f"all clips share their name with another one ({', '.join(map(repr, twins))}), and a configuration "
                               "finds clips by name. Give every animation a name of its own first")
    channels = [c for clip in scene.clips for c in clip.channels if c.node is not None and scene.nodes[c.node].in_scene]
    moving = {c.node for c in channels if c.path in ("translation", "rotation", "scale")}
    morphing = {n.index for n in scene.nodes if n.in_scene and (g := scene.geometry(n.index)) is not None
                and len(g.target_names)}
    animated = moving | {c.node for c in channels if c.path == "weights"}
    height, measured = _height(scene)
    root = _root(scene, animated)
    names = [n.name for n in scene.nodes]

    def selector(node: int) -> Any:
        info = scene.nodes[node]
        if info.named and names.count(info.name) == 1:
            return info.name
        return {"path": info.path} if [n.path for n in scene.nodes].count(info.path) == 1 else {"index": node}

    def tolerance(share: float) -> float:
        return float(f"{height * share:.2g}")

    seam = LoopSpec(max_translation=tolerance(0.005), max_world_shift=tolerance(0.05))

    # -- clips
    clips, moving_clips = [], [c.name for c in scene.clips if c.name not in twins and c.duration > 0]
    alive: dict[tuple[int, int], list[str]] = {}       # node and morph target -> the clips in which its weight changes
    one_way: dict[tuple[int, int], list[str]] = {}     # the same for those in which it rises or falls and does not come back
    for clip in scene.clips:
        if clip.name in twins:
            continue
        unmeasured = "" if clip_length(clip) is not None else (
            f"Nobody knows how long this clip lasts or what it does, because not one of its keys can be read: {clip.channels[0].reason}. So no check "
            "of motion covers it here. Export it in a form that can be read and draft again.")
        try:
            track = None if unmeasured else scene.evaluate(clip.index, scene.time_grid(clip.index, fps))
        except TooLarge as exc:
            track, unmeasured = None, f"Not measured: {exc}. Is the duration of {clip.duration:g} s right? Otherwise lower sampling.fps."
        if track is None:
            clips.append({"name": clip.name, "loop": False, "locomotion": {"mode": "unspecified"}, "_todo": unmeasured})
            for node in {c.node for c in clip.channels if c.path == "weights"} & morphing:          # what nobody measured may well move
                for k in range(len(scene.geometry(node).target_names)):
                    alive.setdefault((node, k), []).append(clip.name)
            continue
        for node in sorted(morphing & set(track.weights)):
            for k in np.flatnonzero(~(np.ptp(track.weights[node], axis=0) < 0.01)):                 # nor is NaN a standstill
                alive.setdefault((node, int(k)), []).append(clip.name)
                if _goes_one_way(track.weights[node][:, k]):
                    one_way.setdefault((node, int(k)), []).append(clip.name)
        if clip.duration <= 0:                         # nothing can move in it, so it is left out of all checks of motion below
            clips.append({"name": clip.name, "loop": False, "duration_s": {"min": 0, "max": 0}, "locomotion": {"mode": "unspecified"},
                          "_todo": "This clip has keys at 0 s only, so it is a pose. If it should move, its keys got lost: remove duration_s."})
            continue
        known = root is not None and root not in track.poison
        mode, words = _travel(track, root, tolerance(0.03)) if known else ({"mode": "unspecified"}, "")
        # The audit leaves the travel of the root out of the loop seam only if the configuration declares it.
        apart = _seam(track, root if mode["mode"] in ("forward", "turning") else None, seam)
        entry: dict[str, Any] = {"name": clip.name, "loop": not apart, "locomotion": mode}
        if words:
            entry["_measured"] = words
        entry["_todo"] = ("State what the root should do: stationary, in_place, forward with distance, or turning with "
                          "yaw_change_deg. What stands here is what it does in this file."
                          + (f" First and last pose differ in {', '.join(apart)}. If the clip should loop, set loop to true and look at the "
                             "finding." if apart else ""))
        clips.append(entry)

    # -- pulsating surfaces, grouped by numbered names
    groups: "OrderedDict[str, list[int]]" = OrderedDict()
    for node in sorted(morphing):
        info = scene.nodes[node]
        groups.setdefault(re.sub(r"\d+", "\0", info.name) if info.named else "", []).append(node)
    in_clips = {} if len(moving_clips) == len(clips) else {"clips": moving_clips}          # without the poses
    lively = {node for node, _ in alive} | {c.node for c in channels if c.path == "scale"}
    surfaces, used, still, pulsating = [], set(), [], set()
    for pattern, members in groups.items():
        if not lively & set(members):
            still += [scene.nodes[n].name for n in members]
        if not moving_clips or not lively & set(members):
            continue
        pulsating.update(members)
        regex = "^" + r"\d+".join(re.escape(p) for p in pattern.split("\0")) + "$"
        name = re.sub(r"[^\w]+", "_", pattern.replace("\0", "")).strip("_").lower() or "surfaces"
        targets = scene.geometry(members[0]).target_names
        idle = [t for k, t in enumerate(targets) if (members[0], k) not in alive]
        busy = {clip for (node, _), where in alive.items() if node in members for clip in where}
        for item in _pulses(scene, members, alive, one_way, moving_clips):
            resting = [c for c in item.get("clips", moving_clips) if c not in busy] if busy else []          # if not, it pulsates by its scale
            while name in used:
                name += "_2"
            used.add(name)
            surfaces.append({"name": name, "nodes": [{"regex": regex}] if pattern else [selector(n) for n in members], **in_clips, **item,
                             "displacement": {"min": tolerance(0.0005)}, "_todo": _note(item, targets, idle, resting)})

    # -- limbs
    components, by_family, taken = [], OrderedDict(), set()
    for chain in _chains(scene, moving, root, pulsating):
        base = re.sub(r"[^\w]+", "_", scene.nodes[chain[0]].name).strip("_") or f"part_{chain[0]}"
        name, k = base, 2
        while name in taken:
            name, k = f"{base}_{k}", k + 1
        taken.add(name)
        own_translation = [scene.nodes[n].name for n in chain if n != root and any(
            c.node == n and c.path == "translation" for c in channels)]
        entry, notes = {"name": name, "role": _role(name), "nodes": [selector(n) for n in chain]}, []
        if chain[0] == root:
            entry["include_descendants"] = False
        elif own_translation:
            notes.append(f"{', '.join(own_translation[:4])} has an animated translation, so this part can separate "
                         "from its neighbour. Add a joint, grip or slider check under contacts.")
        if chain[0] in morphing and chain[0] != root:
            notes.append("Nothing here checks how this part turns or moves as a whole. If it has to, add it to independent_motion.")
        elif chain[0] != root:
            by_family.setdefault(_family(scene.nodes[chain[0]].name), []).append(name)
        components.append({**entry, **({"_todo": " ".join(notes)} if notes else {})})

    motion = []
    by_family = by_family if moving_clips else {}
    singles = [members[0] for members in by_family.values() if len(members) == 1]
    for family, members in by_family.items():
        if len(members) > 1:
            motion.append({"name": family, "components": members, **in_clips, "expect": "independent",
                           "_todo": "If some of these are meant to mirror or repeat each other, list them under "
                                    "allowed_relations. If they rest in some clips, name the clips."})
    if singles:
        motion.append({"name": "single_parts", "components": singles, **in_clips, "expect": "moving",
                       "_todo": "Parts that rest in some clips need their own entry with those clips left out."})

    config = {
        "schema": SCHEMA_ID, "title": scene.source,
        "_todo": [*(f"{times_used[name]} clips are named {name!r}. They cannot be told apart, so none of them is listed below. "
                    "Give every animation a name of its own." for name in twins),
                  *([f"These have morph targets that no clip changes, so they are not listed under surfaces: {', '.join(still[:20])}"
                     f"{' ...' if len(still) > 20 else ''}. If one of them should pulsate, that is a fault of the file, and nobody will notice "
                     "it before you add it."] if still else []),
                  *(["No clip has keys that can be read behind 0 s, so there is nothing yet under independent_motion and surfaces."]
                    if not moving_clips else []),
                  "This draft describes what the file contains, not what it should contain. Correct every _todo.",
                  "Names and roles of the components, the root node and all tolerances are guesses as well.",
                  "Add contacts (joint, grip, slider, rigid), locomotion with heel and toe points, and clipping pairs: "
                  "they cannot be guessed. The report lists every family that is not configured."],
        "model": {"root": selector(root) if root is not None else None, "ground_height": 0.0,
                  "_measured": measured},
        "sampling": {"fps": fps}, "clips": clips, "components": components,
        "checks": {"independent_motion": motion, "surfaces": surfaces,
                   "loops": {"max_translation": seam.max_translation, "max_world_shift": seam.max_world_shift}},
    }
    parse_config(json.dumps(config))      # a draft that does not load would be useless
    return config

"""Animation clips: channel validation, interpolation (glTF 2.0, appendix C) and sample times.

A channel that cannot be evaluated never falls back to the rest pose. It ends up in
``Clip.defects``, which names every (node, path) whose value is unknown, and why.
"""
from __future__ import annotations

import re
from dataclasses import dataclass, field, replace
from typing import Any, Iterable, Mapping, Sequence

import numpy as np

from .accessors import FLOAT, SMALL_INTEGERS, Accessor, AccessorReader, DataError, IssueLog, brief, index_in
from .document import POINTER, UNIT_TOLERANCE, VISIBILITY, is_visual, label, pointer_of, switched_node
from .interfaces import PATHS, ChannelInfo, ClipInfo, Issue, NodeInfo, TimeGrid, TooLarge
from .mathx import quat_normalize, quat_slerp

INTERPOLATIONS = ("LINEAR", "STEP", "CUBICSPLINE")
_OUTPUT = {"translation": ("VEC3", 3), "rotation": ("VEC4", 4), "scale": ("VEC3", 3), "weights": ("SCALAR", 1)}

#: Stands in place of a path for whether a node can be seen. No clip tells that, so it is unknown in all of them, see ``evaluator.Track``.
VISIBLE = "visible"
#: One absurd key time would stretch the whole clip beyond any memory, so such a channel counts as unreadable.
MAX_SECONDS = 3600.0
MAX_SAMPLES = 2_000_000


# ============================================================= interpolation
@dataclass(frozen=True)
class Location:
    """Where sample times lie between the keys of a channel. Shared by all channels with the same key times."""

    last: np.ndarray                   # (T,) last key at or before the sample; 0 before the first key
    start: np.ndarray                  # (T,) key at the start of the surrounding segment
    u: np.ndarray                      # (T,1) position in the segment, 0 .. 1; clamped outside the keys
    seconds: np.ndarray                # (T,1) length of the segment


def locate(keys: np.ndarray, times: np.ndarray) -> Location:
    last = np.maximum(np.searchsorted(keys, times, side="right") - 1, 0)
    if len(keys) == 1:
        return Location(last, last, np.zeros((len(times), 1)), np.zeros((len(times), 1)))
    start = np.minimum(last, len(keys) - 2)
    seconds = keys[start + 1] - keys[start]
    u = np.clip((times - keys[start]) / seconds, 0.0, 1.0)
    return Location(last, start, u[:, None], seconds[:, None])


@dataclass(frozen=True)
class Curve:
    """One readable channel."""

    node: int
    path: str
    channel: int                       # index in the clip
    interpolation: str
    times: np.ndarray                  # (M,) strictly increasing
    values: np.ndarray                 # (M,D); CUBICSPLINE: (M,3,D) = in-tangent, value, out-tangent

    def sample(self, at: Location) -> np.ndarray:
        """(T,D) values. All formulas are written so that key values are met exactly at u = 0 and u = 1."""
        v, i, u = self.values, at.start, at.u
        if self.interpolation == "STEP" or len(self.times) == 1:
            return v[at.last]
        if self.interpolation == "LINEAR":
            if self.path == "rotation":
                return quat_slerp(v[i], v[i + 1], u[:, 0])
            return (1.0 - u) * v[i] + u * v[i + 1]
        u2, u3 = u * u, u * u * u
        # Tangents are per second, so they are scaled with the length of the segment.
        out = ((2.0 * u3 - 3.0 * u2 + 1.0) * v[i, 1] + at.seconds * (u3 - 2.0 * u2 + u) * v[i, 2]
               + (3.0 * u2 - 2.0 * u3) * v[i + 1, 1] + at.seconds * (u3 - u2) * v[i + 1, 0])
        return quat_normalize(out) if self.path == "rotation" else out


# ===================================================================== clips
#: Properties of nodes: (node, path). A small file may have thousands of channels that affect thousands of them, so the same ones are
#: the same object, and nobody writes them out before a clip is evaluated.
Places = tuple[tuple[int, str], ...]


@dataclass(frozen=True)
class Clip:
    info: ClipInfo
    curves: tuple[Curve, ...]
    defects: tuple[tuple[Places, Issue], ...]               # whose values are unknown, and why; they count more than a curve


@dataclass(frozen=True)
class _Goal:
    """What a channel animates, or why that cannot be told."""

    node: int | None
    path: str
    affected: Places = ()                                   # what becomes NaN if the channel is unreadable
    error: DataError | None = None
    mesh: int | None = None
    harmless: bool = False                                  # animates a colour, a light ...
    pointer: bool = False                                   # names its target through KHR_animation_pointer


@dataclass
class _Draft:
    """A clip under construction."""

    clip: int
    who: str
    curves: list[Curve] = field(default_factory=list)
    defects: list[tuple[Places, Issue]] = field(default_factory=list)
    compressed: Issue | None = None                         # as it was found first
    packed: list[Places] = field(default_factory=list)                                    # what is unknown because it is compressed
    harmless: list[tuple[int, str]] = field(default_factory=list)
    reported: dict[tuple[Any, ...], Issue] = field(default_factory=dict)                  # defect and what it affects -> its first issue
    repeated: dict[tuple[Any, ...], list[Mapping[str, Any]]] = field(default_factory=dict)          # and where other channels have it as well


class AnimationReader:
    """Reads the animations of a file. ``targets`` holds the number of morph targets of every node's mesh."""

    def __init__(self, gltf: Mapping[str, Any], nodes: Sequence[NodeInfo], targets: Sequence[int | None],
                 reader: AccessorReader, log: IssueLog):
        self.gltf, self.nodes, self.targets, self.reader, self.log = gltf, nodes, targets, reader, log
        self._times: dict[int, np.ndarray | DataError] = {}
        self._doubts: dict[int, list[Issue]] = {}           # accessor of key times -> warnings about it
        self._aims: dict[tuple[str, int | None, str], Places] = {}
        self._report_empty_clips(gltf.get("animations", []))

    def read(self, index: int) -> Clip:
        data, pointer = self.gltf["animations"][index], f"/animations/{index}"
        draft = _Draft(index, label("clip", index, data))
        channels, samplers = _list(data.get("channels")), data.get("samplers")
        rows = [self._channel(draft, k, channel if isinstance(channel, dict) else {},
                              samplers if isinstance(samplers, list) else []) for k, channel in enumerate(channels)]
        infos = self._resolve_duplicates(draft, rows)
        if draft.compressed:
            issue = self.log.widen(draft.compressed)
            draft.defects += [(places, issue) for places in draft.packed]
        if draft.harmless:
            first, text = draft.harmless[0]
            count = len(draft.harmless)
            self.log.add("animation.appearance_unsupported",
                         f"{draft.who}: {count} channel{'s animate' if count > 1 else ' animates'} appearance only, "
                         f"{'the first is ' if count > 1 else ''}{brief(text)}. This tool does not evaluate that. It cannot "
                         "move anything, so all other results stand", f"{pointer}/channels/{first}", clip=index)
        for key, others in draft.repeated.items():
            first, more = draft.reported[key], len(others)
            common = {name: value for name, value in others[0].items() if all(place[name] == value for place in others)}
            self.log.add(first.code, f"{draft.who}: {more} more channel{'s have' if more > 1 else ' has'} the same defect as the one at "
                                     f"{first.pointer}", f"{pointer}/channels", **common)
        name = data.get("name")
        named = isinstance(name, str) and bool(name.strip())
        duration = max((float(c.key_times[-1]) for c in infos if len(c.key_times)), default=0.0)
        return Clip(ClipInfo(index, name if named else f"animation#{index}", named, duration, tuple(infos)),
                    tuple(draft.curves), tuple(draft.defects))

    def _report_empty_clips(self, clips: Sequence[Mapping[str, Any]]) -> None:
        """One issue, however many there are. It belongs to a clip only if there is no other."""
        empty = [i for i, data in enumerate(clips) if not _list(data.get("channels"))]
        if empty:
            some = [label("clip", i, clips[i]) for i in empty[:5]]
            self.log.add("animation.no_keys", f"{some[0]} has no channels" if len(empty) == 1 else
                         f"{len(empty)} of the {len(clips)} clips have no channels: {', '.join(some)}"
                         + (f" and {len(empty) - 5} more" if len(empty) > 5 else ""),
                         f"/animations/{empty[0]}/channels", clip=empty[0] if len(empty) == 1 else None)

    # -- one channel -----------------------------------------------------------
    def _channel(self, draft: _Draft, number: int, data: Mapping[str, Any], samplers: Sequence[Any]
                 ) -> tuple[_Goal, ChannelInfo]:
        where = f"/animations/{draft.clip}/channels/{number}"
        target = data.get("target")
        goal = self._goal(target if isinstance(target, dict) else {}, f"{where}/target")
        context = {"clip": draft.clip, "node": goal.node, "path": goal.path, "mesh": goal.mesh}
        who = f"{draft.who}, " + (f"channel {number}" if goal.node is None else
                                  f"{label('node', goal.node, self.gltf['nodes'][goal.node])} {goal.path}")
        times, token, error, curve = np.zeros(0), "LINEAR", goal.error, None
        try:
            index = data.get("sampler")
            if not index_in(index, len(samplers)) or not isinstance(samplers[index], dict):
                raise DataError("animation.sampler_out_of_range", f"sampler {brief(index)} does not exist, the clip "
                                                                  f"has {len(samplers)}", f"{where}/sampler")
            sampler, source = samplers[index], f"/animations/{draft.clip}/samplers/{index}"
            token = sampler.get("interpolation", "LINEAR")
            token = token if isinstance(token, str) else brief(token)
            times = self._key_times(sampler.get("input"), f"{source}/input", context)
            if error is None and not goal.harmless:
                curve = self._curve(goal, number, token, times, sampler.get("output"), source, who, context)
        except DataError as exc:
            error = error or exc                       # the first reason is enough

        status, reason = "ok", ""
        if goal.harmless:
            draft.harmless.append((number, goal.path))
            status, reason = "unsupported", "animates appearance only" + (f"; {error}" if error else "")
        elif error is not None:
            issue = self._report(draft, goal, error, who, context)
            status, reason = "unsupported" if issue.kind == "unsupported" else "malformed", issue.message
        elif curve is not None:
            draft.curves.append(curve)
        return goal, ChannelInfo(draft.clip, number, goal.node, goal.path, token, times, status, reason)

    def _report(self, draft: _Draft, goal: _Goal, error: DataError, who: str, context: Mapping[str, Any]) -> Issue:
        """Record a defect and what it makes unknown."""
        if error.code == "extension.geometry_compressed":
            # A compressed file compresses every channel. One issue per clip says it all.
            draft.packed.append(goal.affected)
            draft.compressed = draft.compressed or self.log.report(error, f"{draft.who}: ", **context)
            return self.log.widen(draft.compressed, **context)
        # A small file may repeat a defect thousands of times. It is the same one if it affects the same, see _aim.
        key = error.code, id(goal.affected) if goal.pointer else goal.affected
        if key in draft.reported:
            draft.repeated.setdefault(key, []).append(context)
            return draft.reported[key]
        issue = draft.reported[key] = self.log.report(error, f"{who}: ", **context)
        draft.defects.append((goal.affected, issue))
        return issue

    def _goal(self, target: Mapping[str, Any], where: str) -> _Goal:
        path, extensions = target.get("path"), target.get("extensions")
        if path == "pointer" or isinstance(extensions, dict) and POINTER in extensions:
            return self._pointer_goal(target, f"{where}/extensions/{POINTER}")
        path_text = path if isinstance(path, str) else brief(path)
        if "node" not in target:
            return _Goal(None, path_text, error=DataError("animation.target_missing", "the channel does not say which "
                                                                                      "node it animates", where))
        node = target["node"]
        if not index_in(node, len(self.nodes)):
            return _Goal(None, path_text, error=DataError(
                "animation.node_out_of_range", f"node {brief(node)} does not exist, the file has {len(self.nodes)}",
                f"{where}/node"))
        if path not in PATHS:
            # Nobody knows what such a channel moves, so nothing about the node is known.
            return _Goal(node, path_text, tuple((node, p) for p in PATHS), DataError(
                "animation.path_unknown", f"the path {brief(path)} is unknown", f"{where}/path"))
        error, count = None, self.targets[node]
        if path != "weights":
            if self.nodes[node].has_matrix:
                error = DataError("animation.node_has_matrix", "the node has a matrix, only translation, rotation and "
                                                               "scale can be animated", f"{where}/node")
        elif count is None:
            error = DataError("mesh.morph_count_mismatch", "the primitives of the mesh do not have the same number of "
                                                           "morph targets", f"{where}/node")
        elif count == 0:
            error = DataError("animation.weights_without_targets", "the node has no mesh with morph targets",
                              f"{where}/node")
        return _Goal(node, path, ((node, path),), error)

    def _pointer_goal(self, target: Mapping[str, Any], where: str) -> _Goal:
        """KHR_animation_pointer names its target with a JSON pointer such as ``/nodes/3/rotation``.

        It is not evaluated, only understood well enough to know what it would change.
        A pointer that names no particular place may mean every node, also if the channel names one beside it.
        """
        text = pointer_of(target)
        shown = text if isinstance(text, str) else brief(text)
        error = DataError("animation.pointer_extension", f"the channel animates {brief(text)} through {POINTER}, which "
                                                         "this tool does not evaluate", where)
        parts = text.split("/") if isinstance(text, str) and text.startswith("/") else [""]
        kind, index, name, extension = (*parts[1:], "", "", "", "")[:4]
        if (kind in ("materials", "textures", "images", "samplers", "cameras")
                or kind == "extensions" and is_visual(index)
                or kind in ("nodes", "meshes") and name == "extensions" and is_visual(extension)):
            return _Goal(None, shown, harmless=True, pointer=True)

        number = int(index) if re.fullmatch("[0-9]{1,9}", index) else None
        if kind == "nodes" and number is not None and number >= len(self.nodes):
            return _Goal(None, shown, pointer=True, error=DataError(
                "animation.node_out_of_range", f"{brief(text)}: the file has {len(self.nodes)} nodes", where))
        if switched_node(text) is not None:
            return _Goal(number, VISIBLE, self._aim(kind, number, VISIBLE), DataError(
                "animation.pointer_extension", f"the channel shows and hides the node through {POINTER} and {VISIBILITY}, which this tool does "
                                               "not evaluate, so nobody knows when it and what hangs below it can be seen. Nothing about them "
                                               "is judged, neither in this clip nor in any other", where), pointer=True)
        path = name if name in PATHS and kind == "nodes" or name == "weights" and kind == "meshes" else ""
        places = self._aim(kind, number, path)
        only = places[0][0] if places and places[0][0] == places[-1][0] else None             # sorted by node
        return _Goal(only, path or shown, places, error, mesh=number if kind == "meshes" else None, pointer=True)

    def _aim(self, kind: str, number: int | None, path: str) -> Places:
        """What a pointer may change: a property (``path``, "" = any) of one node or of all, or the weights of one mesh or of all. A skin,
        the scene, an unknown extension or an empty pointer could move anything. The same question always gets the same object."""
        key = kind if kind in ("nodes", "meshes") else "", number if kind in ("nodes", "meshes") else None, path
        if key not in self._aims:
            nodes, paths = range(len(self.nodes)) if key[1] is None else [number], (path,) if path else PATHS
            if kind == "meshes":
                # Nodes with their own weights do not use those of the mesh.
                nodes, paths = [n.index for n in self.nodes if n.mesh is not None and number in (None, n.mesh)
                                and not (path and "weights" in self.gltf["nodes"][n.index])], ("weights",)
            self._aims[key] = tuple((n, p) for n in nodes for p in paths)
        return self._aims[key]

    # -- sampler data ----------------------------------------------------------
    def _key_times(self, index: Any, pointer: str, context: Mapping[str, Any]) -> np.ndarray:
        """Key times. Many channels share one accessor, so each accessor is checked once."""
        acc = self.reader.accessor(index, pointer)
        for issue in self._doubts.get(acc.index, ()):
            self.log.widen(issue, **context)
        if acc.index not in self._times:
            try:
                self._times[acc.index] = self._read_times(acc, context)
            except DataError as exc:
                self._times[acc.index] = exc
        entry = self._times[acc.index]
        if isinstance(entry, DataError):
            raise entry
        return entry

    def _read_times(self, acc: Accessor, context: Mapping[str, Any]) -> np.ndarray:
        if acc.type != "SCALAR" or acc.component != FLOAT:
            raise DataError("animation.input_type", f"the key times are {acc}, they must be SCALAR of FLOAT",
                            acc.pointer)
        if not acc.count:
            raise DataError("animation.no_keys", "there are no keys", acc.pointer)
        raw = self.reader.raw(acc)
        times = self.reader.floats(acc, raw, "animation.non_finite")[:, 0]
        backwards = np.flatnonzero(np.diff(times) <= 0)
        if len(backwards):
            k = int(backwards[0]) + 1
            raise DataError("animation.input_not_increasing", f"key times must increase strictly, but key {k} is at "
                                                              f"{times[k]:g} s, after {times[k - 1]:g} s", acc.pointer)
        if times[0] < 0:
            raise DataError("animation.input_negative", f"the first key is at {times[0]:g} s, before the clip starts",
                            acc.pointer)
        if times[-1] > MAX_SECONDS:
            raise DataError("animation.too_long", f"the last key is at {times[-1]:g} s; key times are seconds, not "
                                                  "frames or milliseconds, and clips over "
                                                  f"{MAX_SECONDS:g} s are not evaluated", acc.pointer)
        self._doubts[acc.index] = self.reader.check_minmax(acc, raw, **context)
        times.flags.writeable = False
        return times

    def _curve(self, goal: _Goal, number: int, token: str, times: np.ndarray, output: Any, source: str, who: str,
               context: Mapping[str, Any]) -> Curve:
        if token not in INTERPOLATIONS:
            raise DataError("animation.interpolation_unknown", f"the interpolation {brief(token)} is unknown",
                            f"{source}/interpolation")
        assert goal.node is not None
        cubic, (kind, width) = token == "CUBICSPLINE", _OUTPUT[goal.path]
        if cubic and len(times) < 2:
            raise DataError("animation.cubic_too_few_keys", "CUBICSPLINE needs at least 2 keys, there is only 1",
                            f"{source}/input")
        acc = self.reader.accessor(output, f"{source}/output")
        integers = goal.path in ("rotation", "weights") and acc.normalized and acc.component in SMALL_INTEGERS
        if acc.type != kind or not (acc.component == FLOAT or integers):
            raise DataError("animation.output_type", f"the key values are {acc}, {goal.path} needs {kind} of FLOAT"
                            + (" or normalized integers" if goal.path in ("rotation", "weights") else ""), acc.pointer)
        if goal.path == "weights":
            width = self.targets[goal.node] or 0
        elements = len(times) * (3 if cubic else 1) * (width if goal.path == "weights" else 1)
        if acc.count != elements:
            raise DataError("animation.output_count", f"{len(times)} keys need {elements} key values"
                            + (f" ({width} morph targets)" if goal.path == "weights" else "")
                            + (" including tangents" if cubic else "") + f", there are {brief(acc.count)}", acc.pointer)
        values = self.reader.floats(acc, non_finite="animation.non_finite")
        values = values.reshape((len(times), 3, width) if cubic else (len(times), width))
        if goal.path == "rotation":
            length = np.linalg.norm(values[:, 1] if cubic else values, axis=1)
            if length.min() < 1e-6:
                raise DataError("animation.quaternion_zero", f"the quaternion of key {int(length.argmin())} at "
                                                             f"{times[length.argmin()]:g} s has no length", acc.pointer)
            wrong = np.flatnonzero(np.abs(length - 1.0) > UNIT_TOLERANCE)
            if len(wrong):
                self.log.add("animation.quaternion_not_normalized",
                             f"{who}: {len(wrong)} of {len(times)} keys are not unit quaternions, the first is key "
                             f"{wrong[0]} at {times[wrong[0]]:g} s with length {length[wrong[0]]:.4g}; they are "
                             "normalised here, other programs may distort the node", acc.pointer, **context)
            if not cubic:                              # a spline is normalised after the interpolation instead
                values = quat_normalize(values)
        return Curve(goal.node, goal.path, number, token, times, values)

    def _resolve_duplicates(self, draft: _Draft, rows: Sequence[tuple[_Goal, ChannelInfo]]) -> list[ChannelInfo]:
        """Two channels for one property contradict each other, so neither counts."""
        infos, channels = [info for _, info in rows], {}
        for k, (goal, _) in enumerate(rows):
            if goal.node is not None and goal.path in PATHS and not goal.pointer:
                channels.setdefault((goal.node, goal.path), []).append(k)
        for (node, path), numbers in channels.items():
            if len(numbers) == 1:
                continue
            issue = self.log.add("animation.duplicate_target",
                                 f"{draft.who}, {label('node', node, self.gltf['nodes'][node])} {path}: "
                                 + (f"channels {numbers[0]} and {numbers[1]} both animate it" if len(numbers) == 2 else
                                    f"{len(numbers)} channels animate it, the first are {numbers[0]} and {numbers[1]}"),
                                 f"/animations/{draft.clip}/channels/{numbers[1]}/target", clip=draft.clip, node=node, path=path)
            draft.defects.append((((node, path),), issue))
            for i in numbers:
                if infos[i].status == "ok":
                    infos[i] = replace(infos[i], status="malformed", reason=issue.message)
        return infos


def _list(value: Any) -> list[Any]:
    """A JSON array, or an empty one in place of anything else."""
    return value if isinstance(value, list) else []


# ================================================================= time grid
def make_grid(fps: float, duration: float, channels: Iterable[np.ndarray], include_keyframes: bool, subframes: int
              ) -> TimeGrid:
    """Merge frames, sub-frames, the clip end and key times into one sorted list.

    Key times are 32-bit floats, so the key of frame 3 at 30 fps is stored as
    0.10000000149 and not as 0.1. Frame and key are the same moment to the author,
    and sampling the frame a nanosecond before the key would show a STEP channel one
    frame late. Times closer than ``slack`` are therefore merged into **the key**; if
    several channels stored the moment differently, into the latest of their keys.

    Keys of the *same* channel are never merged. Two of them a rounding error apart
    are a deliberate jump, and both sides of it must be sampled.
    """
    if not (fps > 0 and subframes >= 0):
        raise ValueError("fps must be positive and subframes must not be negative")
    parts = subframes + 1
    if duration * fps * parts > MAX_SAMPLES:
        raise TooLarge(f"{duration:g} s at {fps * parts:g} samples per second are too many samples")
    # Four rounding steps of a 32-bit float at the clip end, at least a microsecond, at most a hundredth of a step.
    slack = min(max(1e-6, 4.0 * float(np.spacing(np.float32(duration)))), 0.01 / (fps * parts))

    arrays = list({id(t): t for t in channels if len(t)}.values())
    keys = np.unique(np.concatenate(arrays)) if arrays else np.zeros(1)
    keep = np.append(np.diff(keys) > slack, True)                       # the latest of each group
    for times in arrays:
        keep[np.searchsorted(keys, times[:-1][np.diff(times) <= slack])] = True
    keys = keys[keep]

    steps = np.arange(int((duration + slack) * fps * parts) + 1)
    frames = steps // parts / fps + steps % parts / (fps * parts)
    right = np.clip(np.searchsorted(keys, frames), 1, max(len(keys) - 1, 1))
    nearest = np.where(frames - keys[right - 1] <= keys[np.minimum(right, len(keys) - 1)] - frames, right - 1,
                       np.minimum(right, len(keys) - 1))
    on_key = np.abs(keys[nearest] - frames) <= slack
    uniform = steps % parts == 0

    wanted = np.full(len(keys), include_keyframes)
    wanted[-1] = True                                                   # the clip end
    wanted[nearest[on_key]] = True
    key_uniform = np.zeros(len(keys), dtype=bool)
    key_uniform[nearest[on_key & uniform]] = True

    free = ~on_key & (frames < duration)
    times = np.concatenate([keys[wanted], frames[free]])
    is_uniform = np.concatenate([key_uniform[wanted], uniform[free]])
    is_keyframe = np.concatenate([np.full(int(wanted.sum()), bool(arrays)), np.zeros(int(free.sum()), dtype=bool)])
    order = np.argsort(times, kind="stable")
    grid = TimeGrid(float(fps), float(duration), times[order], is_uniform[order], is_keyframe[order])
    for array in (grid.times, grid.is_uniform, grid.is_keyframe):
        array.flags.writeable = False
    return grid

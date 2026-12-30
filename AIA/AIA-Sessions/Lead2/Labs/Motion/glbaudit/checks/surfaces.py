"""B. Living surfaces: does every eye, membrane or gill really pulsate, and not all in unison?

A surface is measured in body space: after morphing and the node's own scale,
before its rotation and translation. A rigid movement is therefore no pulse, a
pulse made with node scale is one. The curve ``s(t)`` is the displacement of the
most mobile watched vertex along the line on which it moves farthest, positive
towards its largest distance from the base position. A constant weight shifts the
curve but adds nothing to the amplitude, which is always peak to peak.

A skinned mesh follows its joints instead of its node, and joints can make it
pulsate just as well as morph targets can. There the rigid motion of the mesh as
a whole is removed first, see ``deformation``.

A surface that is scaled to nothing is switched off. That is neither a pulse nor a
rest, so its curve is drawn straight on over these samples, and a rest ends there. How
many pulses it swallows nobody knows, so nothing is measured across such a stretch, and
a peak at its edge may go on rising where nobody sees it.

Timing is read at the keys where a curve was baked at even steps. Between two keys glTF
draws a straight line, so a frame that falls there cuts the peak off. Read from frames the
same file would show another timing at another rate of the audit.

Synchrony is a property of whole curves: either they are alike at the same time, or
every single peak of one coincides with a peak of the other. Pulses whose peaks only
meet now and then are not synchronized, and a cluster only contains surfaces that are
*all* in unison with each other: a wave that runs over a row of eyes in small steps is
not one big cluster.

Among many eyes some meet by chance, so unless the configuration sets a limit only groups
are reported that chance does not explain. If pulses can begin at any time, copies are
0 degrees apart, and even two of them are found among many. But who sets keys by hand or
moves an animation by frames can only choose whole frames, and then two of 24 eyes with a
pulse of 60 frames share one almost with certainty. How that is told apart and what is
asked then stands above ``rhythms``.

A clip without loop shows a cut-out of a rhythm. A peak right after its beginning
or before its end does not rise by the required share within the clip, so it is
no peak. The low half a period away is seen in full then, and the pulses are
counted by their lows. A ramp has neither, whatever ripples on it.
"""
from __future__ import annotations

import math
from dataclasses import dataclass, replace
from functools import cached_property
from typing import Any, Callable, NamedTuple, Sequence

import numpy as np

from ..config import SurfaceItem
from ..engine import AuditContext, Blocked, Surface
from ..interfaces import MeshGeometry, PoseTrack, TimeGrid
from ..mathx import quat_to_matrix
from ..records import MODEL_SCOPE
from ..geom.solid import Solid
from .common import (Extent, around, at, clips_to_run, clock_error, exceeds, finite, first_peak, fmt, is_loop, judge, largest_range,
                     linear_at_largest_scale, listing, mesh_lengths, most_mobile_vertex, rounding, runs, shown, some_vertices, visible_stretches)

CHECK = "surfaces"
#: Amplitudes below this share of the smallest allowed displacement (or this length without one) are no movement.
ZERO_SHARE, ZERO_LENGTH = 0.05, 1e-6
#: A local maximum is a peak if it rises this share of the amplitude above its surroundings.
PROMINENCE = 0.2
#: Correlation from which a curve counts as repeating itself.
REPEATS = 0.95
#: Up to this ratio of the two excursions the "largest" one is an accident and says nothing about direction.
TWO_SIDED = 1.5
#: A group in unison is explained by chance if random phases would show that many groups like it, or more. A closer group within a
#: loose one has to be much less likely: whoever looks at many distances finds something at one of them.
CHANCE, CHANCE_WITHIN = 0.05, 0.004
#: No two phases are known better than this, in degrees. Copies stored with 32 bits are equal to within 1e-5.
SAME_PHASE = 1e-4
#: No peak is known better than this, in frames, not even between two samples.
SAME_PEAK = 0.1
#: Where an end of a clip without loop or a hidden stretch cuts a rest off, the pulse next to it may be cut off as well. So what is left
#: may last this many times longer.
CUT_REST = 1.5
#: Even steps between keys up to this many seconds come from a program that baked the curve. Longer ones were set by hand.
BAKED_STEP = 0.1
#: Animations are made at these rates. Who sets a key by hand chooses a whole number of their steps.
COMMON_RATES = (24.0, 25.0, 30.0, 60.0)
#: Peaks lie whole steps apart if no more than this share of a step is missing. No distance is known better than ``SURE_STEP``.
ON_STEP, SURE_STEP = 0.02, 5e-4
#: Keys that were set by hand lie on whole steps up to this share of a step. A program or a person wrote them there exactly.
KEY_ON_STEP = 1e-3
#: If pulses that begin at any time would lie on whole steps like these less often than this, these pulses can only begin at whole steps.
ACCIDENT = 0.002
#: So many peaks of a pulse are looked at to find these steps. More of a long clip add nothing but accidents.
FIRST_PEAKS = 100
#: Two pulses have the same shape if all their harmonics have the same size up to this share of the whole.
SAME_SHAPE = 1e-3
#: From so many pulses on it is asked whether they begin at too few different moments.
MANY = 4
#: Pulses with periods that differ by no more than this share have the same rhythm.
SAME_RHYTHM = 0.02


class Keys(NamedTuple):
    """When the curve of a surface has keys."""

    times: np.ndarray
    baked: float | None                # keys per second if a program set them, at even steps of up to ``BAKED_STEP``

    def on_steps(self, rate: float) -> bool:
        """Whether all of them lie on whole steps of 1 / ``rate`` s."""
        steps = self.times * rate
        return bool((np.abs(steps - np.round(steps)) <= KEY_ON_STEP + rate * clock_error(self.times)).all())


@dataclass(frozen=True)
class Pulse:
    """What one surface does in one clip."""

    surface: Surface
    vertex: int                        # the most mobile watched vertex
    s: np.ndarray                      # (T,) displacement at every sample
    there: np.ndarray                  # (T,) False while the surface is scaled to nothing
    most: np.ndarray                   # the samples between two hidden stretches among which it moves farthest, as a rule all of them
    weight_range: float
    outward: float                     # +1 if s grows with the weights or the scale, -1 if it falls
    one_sided: bool                    # the vertex clearly leaves its base position to one side
    slack: float                       # how exactly these lengths are known, see ``rounding``
    keys: Keys
    rate: float                        # values per second from which its timing is read

    @property
    def amplitude(self) -> float:
        """From peak to peak. What a surface does to its shape while nobody sees it is no motion."""
        return float(np.ptp(self.s[self.most]))

    @property
    def hidden(self) -> int:
        return int(np.count_nonzero(~self.there))

    def gone(self, times: np.ndarray) -> list[tuple[float, float]]:
        """Last and next moment at which it can be seen, for every hidden stretch."""
        return [(float(times[max(first - 1, 0)]), float(times[min(last + 1, len(times) - 1)])) for first, last in runs(~self.there)]


def run(ctx: AuditContext) -> None:
    for item in ctx.config.checks.surfaces:
        clips = clips_to_run(ctx, item.clips)
        surfaces: list[Surface] = []
        skipped: list[str] = []
        problem: Blocked | None = None
        try:
            surfaces, skipped, absent = ctx.surfaces(item)
        except Blocked as exc:
            problem = exc
        else:
            _report_absent(ctx, item, absent)
        if item.count is not None:
            with ctx.attempt(check=CHECK, item=item.name, clip=MODEL_SCOPE, component=item.name):
                if problem:
                    raise problem
                _judge_count(ctx, item, surfaces, skipped)
        if not problem and not surfaces:
            problem = Blocked(f"no surface matches the selectors of {item.name!r}", evidence={
                "selectors": [str(s) for s in item.nodes], "matches_without_mesh": skipped[:20]})
        for clip in clips:
            with ctx.attempt(check=CHECK, item=item.name, clip=clip, component=item.name):
                if problem:
                    raise problem
                _run_clip(ctx, item, clip, surfaces)


def _report_absent(ctx: AuditContext, item: SurfaceItem, absent: list[tuple[str, str]]) -> None:
    """A surface that is named but not there would otherwise vanish without a word when no count is configured."""
    for selector, why in absent:
        ctx.recorder.add(
            check=CHECK, item=item.name, code="COMPONENT_MISSING", clip=MODEL_SCOPE, component=selector, measured=0, expected=">= 1",
            threshold=1, units="surfaces", time_note="not time-dependent",
            message=f"{selector}, which belongs to {item.name}, is no surface of this model: {why}",
            evidence={"selector": selector, "reason": why},
            limitations=["Matched by name only. A renamed surface looks like a missing one."])


def _judge_count(ctx: AuditContext, item: SurfaceItem, surfaces: list[Surface], skipped: list[str]) -> None:
    assert item.count is not None
    judge(ctx, not item.count.contains(len(surfaces)), "COMPONENT_COUNT_MISMATCH", check=CHECK, item=item.name,
          clip=MODEL_SCOPE, component=item.name, measured=len(surfaces), expected=str(item.count),
          threshold=item.count.exact, units="surfaces", time_note="not time-dependent",
          message=f"{len(surfaces)} surfaces belong to {item.name}, expected {item.count}"
                  + (f"; {len(skipped)} matching nodes have no mesh and do not count" if skipped else ""),
          evidence={"surfaces": [s.name for s in surfaces], "matches_without_mesh": skipped[:40],
                    "selectors": [str(s) for s in item.nodes]},
          limitations=["Counts what the selectors match by name. It cannot see whether a match looks like the intended "
                       "part."])


# ================================================================== measurement
def watched_vertices(ctx: AuditContext, item: SurfaceItem, surface: Surface) -> np.ndarray:
    geometry = ctx.geometry(surface.node)
    count = len(geometry.positions)
    if not count:
        raise Blocked(f"{surface.name} has no vertices", evidence={"vertices_available": 0})
    if item.probe is None:
        if surface.targets is None:
            return np.arange(count)
        moved = np.any(geometry.morph_deltas[list(surface.targets)] != 0, axis=(0, 2))
        return np.flatnonzero(moved) if moved.any() else np.arange(count)
    if item.probe.vertices is not None:
        if max(item.probe.vertices) >= count:
            raise Blocked(f"probe vertex {max(item.probe.vertices)} does not exist, {surface.name} has {count} vertices",
                          evidence={"vertex": max(item.probe.vertices), "vertices_available": count})
        return np.array(item.probe.vertices)
    return np.array([int(np.argmin(np.linalg.norm(geometry.positions - np.asarray(item.probe.nearest_to), axis=1)))])


def piece(ctx: AuditContext, node: int, watched: np.ndarray) -> np.ndarray:
    """Up to 200 vertices of the connected pieces of the mesh to which the watched vertices belong. An eye may be part of the same mesh
    as the wings, but it is a ball of its own, and what the wings do is no motion of the eye."""
    geometry = ctx.geometry(node)
    if len(watched) == len(geometry.positions):
        return some_vertices(ctx, node)
    shell = Solid.of(geometry.positions, geometry.triangles).shell
    found = np.unique(geometry.triangles[np.isin(shell, shell[np.isin(geometry.triangles, watched).any(axis=1)])])
    if len(found) <= 3:
        return some_vertices(ctx, node)
    return found[np.linspace(0, len(found) - 1, 200).astype(int)] if len(found) > 200 else found


def deformation(ctx: AuditContext, track: PoseTrack, node: int, rows: np.ndarray, some: np.ndarray
                ) -> tuple[Callable[[np.ndarray], np.ndarray], np.ndarray]:
    """How the vertices of a skinned mesh move apart from the rigid motion of the vertices ``some``, and how large these are, at the
    samples ``rows``.

    For each sample the rotation and translation that bring the undeformed mesh
    closest to its present shape are taken out (Kabsch). What remains was done by
    morph targets or by joints that move against each other or change their scale.
    A membrane that bulges to the other side fits its mirror image better than
    itself. But nothing turns inside out in the middle of a clip, so the handedness
    of the sample in which the mesh is thickest holds for all of them.
    """
    still = ctx.geometry(node).positions @ mesh_lengths(ctx, track, node, some).T
    centre = still[some].mean(axis=0)
    now = finite(track.surface_points(node, some, rows), "a skinned vertex")
    middle = now.mean(axis=1)
    u, spread, vt = np.linalg.svd(np.einsum("tvi,vj->tij", now - middle[:, None], still[some] - centre))
    side, thick = np.linalg.det(u @ vt), int(np.argmax(spread[:, 2]))
    known = side[thick] if spread[thick, 2] > 1e-6 * spread[thick, 0] else 1.0           # if it is always flat, it is not mirrored
    u[:, :, 2] *= (side * known)[:, None]
    turned = u @ vt

    def path_of(v: np.ndarray) -> np.ndarray:
        world = finite(track.surface_points(node, v, rows), "a skinned vertex")
        return np.einsum("tji,tvj->tvi", turned, world - middle[:, None]) + centre - still[v]

    return path_of, np.linalg.norm(now - middle[:, None], axis=(1, 2))


def normal_at(geometry: MeshGeometry, vertex: int) -> np.ndarray:
    """Direction in which the surface faces at a vertex of the undeformed mesh, zero if it belongs to no triangle."""
    corners = geometry.positions[geometry.triangles[np.any(geometry.triangles == vertex, axis=1)]]
    normal = np.cross(corners[:, 1] - corners[:, 0], corners[:, 2] - corners[:, 0]).sum(axis=0)
    length = np.linalg.norm(normal)
    return normal / length if length > 0 else np.zeros(3)


def keys_of(ctx: AuditContext, track: PoseTrack, surface: Surface, watched: np.ndarray) -> Keys:
    """The keys of all channels that can make this surface pulsate."""
    node, geometry, held_by = surface.node, ctx.geometry(surface.node), set()
    if geometry.joints is not None and surface.targets is None:
        joints = ctx.scene.joints.get(ctx.scene.nodes[node].skin, ())
        held_by = {joints[j] for j in np.unique(geometry.joints[watched][geometry.weights[watched] > 0]) if j < len(joints)}
    paths = ("weights",) if surface.targets is not None or held_by else ("weights", "scale")
    times = np.unique(np.concatenate([np.zeros(0), *(np.asarray(c.key_times, dtype=float) for c in track.clip.channels
                                                     if c.node == node and c.path in paths or c.node in held_by)]))
    step = float(times[-1] - times[0]) / (len(times) - 1) if len(times) > 1 else math.inf
    even = step <= BAKED_STEP and np.abs(np.diff(times) - step).max() <= ON_STEP * step
    return Keys(times, 1.0 / step if even else None)


def reading_rate(keys: Keys, grid: TimeGrid) -> float:
    """Values per second from which the timing of a surface is read.

    If its curve was baked, these are the keys. There it has the values of the curve that was baked, wherever the frames of the audit
    lie. Keys that were set by hand lie on whole frames of some rate; read at that rate the curve keeps its corners. Otherwise the frames
    of the audit have to do."""
    times = keys.times
    if len(times) < 3:
        return grid.fps
    after = np.clip(np.searchsorted(grid.times, times), 1, len(grid) - 1)
    if (np.minimum(np.abs(grid.times[after] - times), np.abs(grid.times[after - 1] - times)) > 1e-5 + 1e-6 * times).any():
        return grid.fps                                # the keys are no samples of this audit
    if keys.baked and np.abs(times * keys.baked - np.round(times * keys.baked)).max() <= ON_STEP:
        return keys.baked
    return next((rate for rate in (grid.fps, *COMMON_RATES) if keys.on_steps(rate)), grid.fps)


def measure(ctx: AuditContext, track: PoseTrack, surface: Surface, watched: np.ndarray, loop: bool) -> Pulse:
    """Find the most mobile watched vertex and its displacement curve."""
    node, geometry, info = surface.node, ctx.geometry(surface.node), ctx.scene.nodes[surface.node]
    there = shown(ctx, track, node, watched)
    rows, times = np.flatnonzero(there), track.grid.times
    if not len(rows):
        raise Blocked(f"{surface.name} is scaled to nothing during the whole clip", evidence={"node": info.path})
    stretches = [np.searchsorted(rows, np.sort(stretch)) for stretch in visible_stretches(there, loop)]          # as places in ``rows``
    weights = finite(track.weights.get(node, np.zeros((len(track.grid), 0))), "a morph weight")[rows]
    chosen = list(surface.targets) if surface.targets is not None else list(range(weights.shape[1]))
    w, deltas = weights[:, chosen], geometry.morph_deltas[chosen] if chosen else np.zeros((0, len(geometry.positions), 3))
    skinned, by_target = geometry.joints is not None, surface.targets is not None
    scale = finite(track.scale[:, node], "a scale")[rows]
    # What the node itself does to its mesh at rest, apart from turning it. A node given as a matrix may even shear it. What a single
    # target does is measured where the mesh is largest in the clip; the size in the file may be anything, also zero.
    rest = (np.eye(3) if skinned or by_target else quat_to_matrix(info.rest_rotation).T @ info.rest_local[:3, :3] if info.has_matrix
            else np.diag(info.rest_scale))
    if by_target:
        moved_by_it = np.flatnonzero(np.any(deltas != 0, axis=(0, 2)))
        lengths = mesh_lengths(ctx, track, node, around(ctx, node, moved_by_it))
    elif skinned:
        lengths = mesh_lengths(ctx, track, node)
    else:                                                # a stretched parent counts in the direction in which the node is turned below it
        lengths = linear_at_largest_scale(track, info.parent) @ quat_to_matrix(finite(track.rotation[rows[0], node], "a rotation"))
    fixed_size = by_target or skinned or info.has_matrix                  # the weights are all that can change the surface

    path_of: Callable[[np.ndarray], np.ndarray]
    size_now: np.ndarray | None = None
    if by_target:                                    # only what this target does, other targets may move the same vertex
        path_of = lambda v: np.einsum("tk,kvc->tvc", w, deltas[:, v]) @ (lengths @ rest).T
    elif skinned:
        path_of, size_now = deformation(ctx, track, node, rows, piece(ctx, node, watched))
    else:
        path_of = lambda v: (track.surface_points(node, v, rows, "body") - geometry.positions[v] @ rest.T) @ lengths.T

    # Bound on the range of each watched vertex, per axis: scale change times its size plus morph change times scale.
    base, moved = np.abs(geometry.positions[watched]), np.abs(deltas[:, watched])
    span = np.einsum("k,kvc->vc", np.ptp(w, axis=0), moved)
    if fixed_size:
        bound = span @ np.abs(rest).T
    else:
        size = base + np.einsum("k,kvc->vc", np.abs(w).max(axis=0, initial=0.0), moved)
        bound = np.ptp(scale, axis=0) * size + np.abs(scale).max(axis=0) * span
    upper = np.linalg.norm(bound, axis=1) * np.linalg.norm(lengths, 2)
    if size_now is not None:                         # the weights say nothing about what joints do: look at every vertex
        upper = np.full(len(watched), np.finfo(float).max)
    extent, most = Extent(0.0, 0, 0, int(np.argmax(upper))), stretches[0]
    for stretch in stretches:
        found = most_mobile_vertex(upper, lambda v: path_of(watched[v])[stretch])
        if found.value > extent.value or len(stretches) == 1:
            extent, most = found._replace(first=int(stretch[found.first]), second=int(stretch[found.second])), stretch
    vertex = int(watched[extent.point])
    path = path_of(np.array([vertex]))[:, 0]
    if skinned and not by_target:                    # these places come from the joints, wherever in the world they are
        slack = rounding(finite(track.surface_points(node, np.array([vertex]), rows), "a skinned vertex"))
    else:
        slack = rounding(path, geometry.positions[vertex] @ (lengths @ rest).T)

    line = path[extent.second] - path[extent.first]
    if extent.value <= 0:                            # it never moves; its constant offset is still worth reporting
        line = path[0]
    length = np.linalg.norm(line)
    line = line / length if length > 0 else line
    s = path @ line
    if -s.min() > s.max():
        s, line = -s, -line
    drive = w @ np.linalg.norm(deltas[:, vertex], axis=1) if size_now is None else size_now
    if not fixed_size:
        drive = drive + (scale / np.where(info.rest_scale == 0, 1.0, info.rest_scale)).mean(axis=1) \
            * np.linalg.norm(base.max(axis=0))
    follows = float((drive - drive.mean()) @ (s - s.mean()))
    outward = -1.0 if follows < 0 else 1.0
    if size_now is not None:             # no pose of a skinned mesh is known to be its base, so s has to follow its size: two eyes in
        together = np.linalg.norm(drive - drive.mean()) * np.linalg.norm(s - s.mean())       # opposite phase would otherwise be equal
        if abs(follows) < 0.5 * together:                    # a membrane that bulges to both sides: the side it faces is outside
            facing = float(line @ normal_at(geometry, vertex))
            outward = np.sign(facing) if abs(facing) > 0.1 else np.sign(line[int(np.argmax(np.abs(line)))]) or 1.0
        s, outward = s * outward, 1.0
    one_sided = bool(s.min() >= 0 or s.max() >= TWO_SIDED * -s.min())
    if len(rows) < len(times):
        s = np.interp(times, times[rows], s, period=float(times[-1]) if loop and times[-1] > 0 else None)
    change = max(float(np.ptp(w[stretch], axis=0).max(initial=0.0)) for stretch in stretches)
    keys = keys_of(ctx, track, surface, watched)
    return Pulse(surface, vertex, s, there, rows[most], change, outward, one_sided, slack, keys, reading_rate(keys, track.grid))


# ==================================================================== timing
def cycle(track: PoseTrack, s: np.ndarray, loop: bool, rate: float) -> tuple[np.ndarray, np.ndarray]:
    """Times and values of the curve at ``rate`` values per second. A loop gets exactly one period, without the repeated end."""
    grid = track.grid
    if not loop and rate == grid.fps:
        return grid.times[grid.uniform], s[grid.uniform]
    count = max(1, int(round(grid.duration * rate))) if loop else int(grid.duration * rate + 1e-3) + 1
    times = np.arange(count) * (grid.duration / count if loop else 1.0 / rate)
    return times, np.interp(times, grid.times, s)


def visible(track: PoseTrack, pulse: Pulse, loop: bool, rate: float) -> np.ndarray | None:
    """At which of these values the surface can be seen, None if at all of them."""
    return cycle(track, pulse.there.astype(float), loop, rate)[1] > 1.0 - 1e-9 if pulse.hidden else None


def share_of_range(x: np.ndarray) -> np.ndarray:
    """The curve from 0 at its lowest to 1 at its highest point, so that large and small pulses can be compared."""
    return (x - x.min()) / (np.ptp(x) or 1.0)


class Peak(NamedTuple):
    """A local maximum of a curve that is read at even steps."""

    at: int                            # which value is the highest, the middle one of a flat top
    time: float                        # where the curve is highest, as a rule between two values
    clear: bool                        # it can be seen how the curve rises to it and falls again


def find_peaks(when: np.ndarray, x: np.ndarray, loop: bool, prominence: float, seen: np.ndarray | None = None) -> list[Peak]:
    """Local maxima that rise at least ``prominence`` above their surroundings, in the order in which they come.

    In a loop the curve is cut open at its lowest point, so that a peak at the seam is an ordinary peak. Without a loop a maximum at the
    first or last value is no peak: the curve does not rise and fall there. The time is read from the top of the parabola through three
    values, because by value alone every thirtieth pair of pulses would seem to coincide exactly. A flat top lies in its middle.
    ``seen``: at which values the surface can be seen; a peak at the edge of a hidden stretch may go on rising there."""
    count, out = len(x), []
    if count < 3 or prominence <= 0:
        return out
    order = (np.arange(count + 1) + int(np.argmin(x))) % count if loop else np.arange(count)
    y, step, tiny = x[order], float(when[1] - when[0]), 1e-9 * (np.ptp(x) + 1e-300)
    i = 1
    while i < len(y) - 1:
        j = i
        while j < len(y) - 1 and abs(y[j + 1] - y[i]) <= tiny:
            j += 1
        if y[i - 1] < y[i] - tiny and j < len(y) - 1 and y[j + 1] < y[i] - tiny:
            higher_left = np.flatnonzero(y[:i] > y[i] + tiny)
            higher_right = np.flatnonzero(y[j:] > y[i] + tiny)
            left = y[(higher_left[-1] if len(higher_left) else 0):i + 1].min()
            right = y[j:(j + higher_right[0] + 1 if len(higher_right) else len(y))].min()
            if y[i] - max(left, right) >= prominence - tiny:
                before, here, after = y[i - 1], y[i], y[j + 1]
                past = 0.5 * (j - i) if j > i else 0.5 * float(before - after) / float(before - 2.0 * here + after)
                time = float(when[order[i]]) + past * step
                late = count * step if loop and time >= (count - 0.5) * step else 0.0                  # a flat top may lie across the seam
                out.append(Peak(int(order[(i + j) // 2]), time - late, seen is None or bool(seen[order[i - 1:j + 2]].all())))
        i = j + 1
    return sorted(out, key=lambda peak: peak.time)


def times_of(peaks: list[Peak]) -> np.ndarray:
    """When the peaks lie of which nothing is hidden."""
    return np.array([peak.time for peak in peaks if peak.clear])


class Rest(NamedTuple):
    """The time from one peak to the next, or the part of it that can be seen."""

    length: float
    start: float
    cut: bool                          # an end of the clip or a hidden stretch cuts it off, so nobody knows how long it really lasts


def rests_between(beats: Sequence[float], duration: float, loop: bool, gone: list[tuple[float, float]]) -> list[Rest]:
    """The times without a pulse. An end of a clip without loop cuts them off, and so do the stretches ``gone`` in which the surface is
    hidden: whether it pulsates there nobody can see. Without any beat these are the stretches in which it can be seen."""
    ends = [float(b) for b in beats]
    if not ends:
        begin = gone[0][1] if loop and gone else 0.0
        spans = [(begin, begin + duration, not loop)]
    else:
        spans = [(a, b, False) for a, b in zip(ends, ends[1:])]
        spans += [(ends[-1], ends[0] + duration, False)] if loop else [(0.0, ends[0], True), (ends[-1], duration, True)]
    away, out = sorted((a + turn, b + turn) for a, b in gone for turn in ((0.0, duration) if loop else (0.0,))), []
    for start, end, cut in spans:
        for a, b in away:
            if a < end and b > start:
                out.append(Rest(max(0.0, a - start), start, True))
                start, cut = b, True
        out.append(Rest(max(0.0, end - start), start, cut))
    return out


def find_period(x: np.ndarray, step: float, distances: list[float], duration: float, loop: bool, hidden: bool) -> tuple[float | None, str]:
    """Pulse period and how it was found, following section 3.B of the contract. ``distances``: from one peak to the next, as far as nothing
    is hidden between them.

    Shifts up to half the clip are tried. In a loop the correlation is symmetric,
    so longer shifts add nothing except the full circle, which maps every curve
    onto itself. Without a loop two complete periods must be visible.
    """
    count, y, last = len(x), x - x.mean(), len(x) // 2
    if loop:
        spectrum = np.abs(np.fft.rfft(y)) ** 2
        repeat = np.fft.irfft(spectrum, count) / max(float(y @ y), 1e-300)
    else:
        repeat = np.ones(min(last + 2, max(1, count - 1)))
        for lag in range(1, len(repeat)):
            a, b = x[:count - lag] - x[:count - lag].mean(), x[lag:] - x[lag:].mean()
            power = math.sqrt(float(a @ a) * float(b @ b))
            repeat[lag] = float(a @ b) / power if power > 1e-9 * float(y @ y) else 0.0
    below = np.flatnonzero(repeat < REPEATS)
    start = int(below[0]) + 1 if len(below) else len(repeat)                         # behind the lobe around lag 0
    for lag in range(start, min(last + 1, len(repeat) - 1)):
        before, here, after = repeat[lag - 1:lag + 2]
        if here < before or here < after:
            continue
        # The period need not be a whole number of frames. The top of the parabola through three neighbours lies between them.
        bend = before - 2 * here + after
        shift = 0.5 * (before - after) / bend if bend < 0 else 0.0
        if here - 0.25 * (before - after) * shift >= REPEATS:
            if loop:
                turns = max(1, round(count / (lag + shift)))
                if abs(count / turns - lag) <= 1.0:    # a loop contains a whole number of periods
                    return duration / turns, "repetition of the curve"
            return (lag + shift) * step, "repetition of the curve"
    if distances:
        return float(np.median(distances)), "median distance of its pulses"
    return (duration, "clip duration") if loop and duration > 0 and not hidden else (None, "unknown")


def fundamental_phase(times: np.ndarray, x: np.ndarray, period: float | None) -> float | None:
    """Phase of the first harmonic, s ~ c + a cos(2 pi t / P - phase), in degrees 0 .. 360."""
    if not period or len(x) < 4:
        return None
    angle = 2.0 * math.pi * times / period
    basis = np.stack([np.ones(len(x)), np.cos(angle), np.sin(angle)], axis=1)
    _, a, b = np.linalg.lstsq(basis, x, rcond=None)[0]
    if math.hypot(a, b) < 0.01 * np.ptp(x):
        return None
    return math.degrees(math.atan2(b, a)) % 360.0


@dataclass(frozen=True)
class Beat:
    """When a surface pulsates."""

    peaks: list[Peak]
    lows: list[Peak]                   # only of a clip without loop, see the text at the top
    period: float | None
    source: str                        # how the period was found
    phase: float | None
    rests: list[Rest]                  # from one pulse to the next
    seen_s: float                      # the longest time in which it can be seen without being hidden meanwhile
    step: float                        # nothing is known better than this: the time from one value to the next, at least a frame

    @property
    def word(self) -> str:
        """What is counted."""
        return "low" if len(self.lows) > len(self.peaks) else "peak"

    @property
    def counted(self) -> list[Peak]:
        return self.lows if self.word == "low" else self.peaks

    @property
    def comparable(self) -> bool:
        """Whether it can be seen for a whole period at a stretch. Two surfaces of which only a part of each pulse can be seen are soon alike."""
        return self.seen_s >= (math.inf if self.period is None else self.period - self.step - 1e-6)


def beat_of(track: PoseTrack, pulse: Pulse, loop: bool, still: bool) -> Beat:
    """Read from the curve of a surface when it pulsates."""
    duration, gone = track.grid.duration, pulse.gone(track.grid.times)
    unbroken = rests_between((), duration, loop, gone)
    beat = Beat([], [], None, "no pulse", None, unbroken, max(rest.length for rest in unbroken) if gone else math.inf,
                max(1.0 / track.grid.fps, 1.0 / pulse.rate))
    if still:
        return beat
    (when, x), seen = cycle(track, pulse.s, loop, pulse.rate), visible(track, pulse, loop, pulse.rate)
    least = PROMINENCE * min(float(np.ptp(x)), pulse.amplitude)
    beat = replace(beat, peaks=find_peaks(when, x, loop, least, seen), lows=[] if loop else find_peaks(when, -x, loop, least, seen))
    pulses = times_of(beat.counted)
    rests = rests_between(pulses, duration, loop, gone)
    distances = [rest.length for rest in rests if not rest.cut] if len(pulses) > 1 else []
    period, source = find_period(x, float(when[1] - when[0]) if len(when) > 1 else 0.0, distances, duration, loop, bool(gone))
    return replace(beat, period=period, source=source, phase=fundamental_phase(when, x, period), rests=rests)


# ====================================================================== records
def _run_clip(ctx: AuditContext, item: SurfaceItem, clip: str, surfaces: list[Surface]) -> None:
    track = ctx.track(clip)
    moving: list[tuple[Pulse, Beat]] = []
    loop = is_loop(ctx, clip)
    for surface in surfaces:
        with ctx.attempt(check=CHECK, item=item.name, clip=clip, component=surface.name):
            ctx.require_pose(track, [surface.node])
            watched = watched_vertices(ctx, item, surface)
            pulse = measure(ctx, track, surface, watched, loop)
            beat = beat_of(track, pulse, loop, is_still(item, pulse))
            if not is_still(item, pulse):
                moving.append((pulse, beat))
            _judge_surface(ctx, item, clip, track, pulse, beat, len(watched))
    _measure_phases(ctx, item, clip)
    with ctx.attempt(check=CHECK, item=item.name, clip=clip, component=item.name):
        _judge_sync(ctx, item, clip, track, moving, len(surfaces))


def is_still(item: SurfaceItem, pulse: Pulse) -> bool:
    return pulse.amplitude < (ZERO_SHARE * item.displacement.min if item.displacement.min else ZERO_LENGTH)


def _judge_surface(ctx: AuditContext, item: SurfaceItem, clip: str, track: PoseTrack, pulse: Pulse, beat: Beat, watched: int) -> None:
    """All records about a single surface."""
    times, unit, name = track.grid.times, ctx.config.model.length_unit, pulse.surface.name
    amplitude, allowed, still = pulse.amplitude, item.displacement, is_still(item, pulse)
    period, word, count, longest = beat.period, beat.word, len(beat.counted), item.period_s.max if item.period_s is not None else None
    room = lambda cut: (CUT_REST if cut else 1.0) * (longest or 1.0) + (beat.step if longest else 0.0)
    rest, since, cut = max(beat.rests, key=lambda r: round(r.length / room(r.cut), 6))              # of equal ones the first
    if is_loop(ctx, clip) and track.grid.duration > 0:
        since %= track.grid.duration
    when = cycle(track, pulse.s, is_loop(ctx, clip), pulse.rate)[0]
    peaks_at, lows_at = ([float(when[p.at]) for p in found] for found in (beat.peaks, beat.lows))
    cut_off = [float(when[p.at]) for p in beat.counted if not p.clear]
    pulses = f"{count} {word}{'s' if count != 1 else ''}"
    geometry = ctx.geometry(pulse.surface.node)
    low, high = (int(pulse.most[first_peak(side * pulse.s[pulse.most])]) for side in (-1.0, 1.0))
    evidence: dict[str, Any] = {
        "displacement_min": pulse.s.min(), "displacement_max": pulse.s.max(), "peak_to_peak": amplitude,
        "smallest_at_s": times[low], "largest_at_s": times[high], "vertex": pulse.vertex,
        "vertex_base_position": geometry.positions[pulse.vertex],
        "vertices_watched": watched, "weight_range": pulse.weight_range, "peaks_s": peaks_at[:20],
        **({"lows_s": lows_at[:20], "counted_by": f"{word}s"} if lows_at else {}),
        **({"cut_off_by_a_hidden_stretch_s": cut_off[:20]} if cut_off else {}),
        "period_s": period if period is not None else "unknown", "period_found_by": beat.source,
        "phase_deg": beat.phase if beat.phase is not None else "undefined", "longest_rest_s": rest, "rest_from_s": since,
        **({"samples_without_size": pulse.hidden, "seen_without_a_break_s": beat.seen_s} if pulse.hidden else {})}
    compared = {} if still or beat.comparable else {"not_compared": "cannot be seen for a whole period at a stretch"}
    ctx.recorder.measure("surfaces", {"item": item.name, "clip": clip, "component": name,
                                      "node": ctx.scene.nodes[pulse.surface.node].path, "units": unit,
                                      "verdict": "still" if still else "moving", "pulses": count, **evidence, **compared})
    ctx.recorder.add_series(family=CHECK, item=item.name, clip=clip, component=name, name="pulse displacement", times=times,
                            values=pulse.s, units=unit)
    for t in [t for t, p in zip(peaks_at, beat.peaks) if p.clear][:50]:
        ctx.recorder.observe(kind="pulse_peak", clip=clip, component=name, time_s=t, units=unit,
                             value=float(np.interp(t, times, pulse.s)), detail="peak of the pulse displacement")
    limits = [f"Follows the most mobile of {watched} watched vertices. Rigid motion of the node and pulses made by "
              "scaling a parent node are not counted."]
    if pulse.hidden:
        limits.append(f"In {pulse.hidden} of {len(times)} samples the surface is scaled to nothing. The curve is drawn straight on over them, so "
                      "switching it on and off is no pulse.")
    if compared:
        limits.append(f"It cannot be seen for a whole period at a stretch, at most for {fmt(beat.seen_s)} s, so it is not compared with others.")
    if geometry.joints is not None:
        limits.append("Skinned mesh: only what this morph target does is measured, movement by joints is not."
                      if pulse.surface.targets is not None else
                      "Skinned mesh: the rigid motion that fits the connected piece with the watched vertices best is removed. "
                      "Everything else counts as deformation, also a limb that bends.")
    # Of a surface that stands still nobody can say how it pulsates, and of one without a period or a limit for it, whether that is right.
    decided = ["displacement"]
    if not still and (item.require_pulse or count >= item.min_peaks):
        decided.append("SURFACE_NO_PULSE")
    if not still and item.period_s is not None and period is not None:
        decided.append("SURFACE_PERIOD_OUT_OF_RANGE")
    common = dict(check=CHECK, item=item.name, clip=clip, component=name, evidence=evidence, limitations=limits, answers=decided)
    expected = f"{allowed} {unit}"
    too_small = allowed.min is not None and exceeds(allowed.min, amplitude, pulse.slack)

    code = None
    if still:
        code = "SURFACE_MORPH_INEFFECTIVE" if pulse.weight_range >= item.min_weight_change else "SURFACE_FROZEN"
        evidence.update(_why_still(ctx, item, track, pulse))
        text = (f"a morph weight of {name} changes by {fmt(pulse.weight_range)}, but the watched vertices move only "
                f"{fmt(amplitude)} {unit}" if code == "SURFACE_MORPH_INEFFECTIVE" else
                f"{name} does not pulsate: its surface moves {fmt(amplitude)} {unit} and its weights stay constant"
                + (" while it can be seen" if pulse.hidden else ""))
        if "moves_elsewhere" in evidence:
            text += f"; vertex {evidence['moves_elsewhere']['vertex']}, which is not watched, moves " \
                    f"{fmt(evidence['moves_elsewhere']['peak_to_peak'])} {unit}"
        if "moves_as_a_whole" in evidence:
            text += f"; the node itself moves by {fmt(evidence['moves_as_a_whole'])} {unit} as a whole, which is no pulse"
        if "scaled_parent" in evidence:
            text += f"; its parent {evidence['scaled_parent']} changes its scale, which does not count for this surface"
    elif too_small or allowed.max is not None and exceeds(amplitude, allowed.max, pulse.slack):
        code = "SURFACE_DISPLACEMENT_OUT_OF_RANGE"
        text = f"{name} moves {fmt(amplitude)} {unit} from peak to peak, allowed is {allowed} {unit}"
    else:
        text = f"{name} pulsates by {fmt(amplitude)} {unit} with {pulses}" + (
            f" every {fmt(period)} s" if period and count else "")
        if count and period and rest > 3.0 * period:
            text += f", but there is no {word} for {fmt(rest)} s from {since:.3f} s on"
            ctx.recorder.observe(kind="pulse_rests", clip=clip, component=name, time_s=since, value=rest, units="s",
                                 detail="longest time without a pulse, more than three times its period")
    problems = 0
    if code:                                           # that is a matter of the whole clip, so there is no interval
        problems += 1
        ctx.recorder.add(code=code, measured=amplitude, expected=expected, threshold=allowed.min if still or too_small else allowed.max,
                         units=unit, time_s=float(times[high]), message=text, **common)
    no_pulse = not still and item.require_pulse and count < item.min_peaks
    if no_pulse:
        problems += 1
        ctx.recorder.add(
            code="SURFACE_NO_PULSE", measured=count, expected=f">= {item.min_peaks}", threshold=item.min_peaks,
            units="peaks", time_s=float(times[high]),
            message=f"{name} moves {fmt(amplitude)} {unit} but shows {pulses}, at least {item.min_peaks} expected", **common)
    asked = not still and item.period_s is not None and not (no_pulse and period is None)            # no pulse, so no period either
    if asked and period is not None:
        slack, shortest = SAME_PEAK * beat.step, item.period_s.min
        too_long = longest is not None and exceeds(period, longest, slack)
        if too_long or shortest is not None and exceeds(shortest, period, slack):
            problems += 1
            bound = longest if too_long else shortest
            ctx.recorder.add(
                code="SURFACE_PERIOD_OUT_OF_RANGE", measured=period, expected=f"{item.period_s} s", threshold=bound,
                units="s", time_s=peaks_at[0] if peaks_at else float(times[high]),
                message=f"{name} pulsates every {fmt(period)} s, allowed is {item.period_s} s (read from the {beat.source})", **common)
        elif longest and count and exceeds(rest, room(cut)):
            problems += 1
            ctx.recorder.add(
                code="SURFACE_PERIOD_OUT_OF_RANGE", measured=rest, expected=f"{item.period_s} s", threshold=item.period_s.max, units="s",
                time_s=since, interval_s=(since, min(since + rest, float(times[-1]))),
                message=f"{name} pulsates every {fmt(period)} s, but there is no {word} for {fmt(rest)} s from {since:.3f} s on; allowed is "
                        f"{item.period_s} s", **common)
    if not problems:
        ctx.recorder.ok(measured=amplitude, expected=expected, threshold=allowed.min, units=unit,
                        time_s=float(times[high]), message=text, **common)
    if asked and period is None:
        why = "it is hidden for a while and shows no two peaks in a row" if pulse.hidden else "fewer than two peaks"
        raise Blocked(f"the pulse period of {name} cannot be determined: {why} and no repetition in {times[-1]:g} s", evidence=evidence,
                      limitation="Only the period is unknown. How far the surface moves and whether it pulsates is told in a result of its own.")


def _never_hidden(ctx: AuditContext, track: PoseTrack, node: int) -> np.ndarray:
    """Vertices that can be seen all the time. Whoever switches off a part of a skin pulls its vertices together, which is no motion."""
    geometry, skin = ctx.geometry(node), ctx.scene.nodes[node].skin
    every = np.arange(len(geometry.positions))
    if geometry.joints is None:
        return every
    away = [k for k, joint in enumerate(ctx.scene.joints.get(skin, ())) if not shown(ctx, track, joint).all()]
    return every[~(np.isin(geometry.joints, away) & (geometry.weights > 0)).any(axis=1)]


def _why_still(ctx: AuditContext, item: SurfaceItem, track: PoseTrack, pulse: Pulse) -> dict[str, Any]:
    """Hints for a surface that does not move: is something moving where nobody looks?"""
    out: dict[str, Any] = {}
    node = pulse.surface.node
    others = _never_hidden(ctx, track, node) if item.probe is not None else ()
    if len(others):
        elsewhere = measure(ctx, track, pulse.surface, others, False)
        if elsewhere.amplitude > max(pulse.amplitude, ZERO_LENGTH):
            out["moves_elsewhere"] = {"vertex": elsewhere.vertex, "peak_to_peak": elsewhere.amplitude}
    if ctx.scene.nodes[node].skin is None:
        path = track.translation[:, node] @ linear_at_largest_scale(track, ctx.scene.nodes[node].parent).T
        way = largest_range(path[:, None]).value
        if way > max(pulse.amplitude, ZERO_LENGTH):
            out["moves_as_a_whole"] = way
    for carrier in ctx.scene.ancestors(node):
        if np.ptp(track.scale[:, carrier], axis=0).max() > 1e-3:
            out["scaled_parent"] = ctx.scene.nodes[carrier].name
            break
    return out


# ==================================================================== synchrony
def common_rate(track: PoseTrack, pulses: list[Pulse]) -> float:
    """The rate at which all these curves can be compared: their own if it is the same, otherwise that of the frames."""
    rates = [p.rate for p in pulses]
    return rates[0] if max(rates) - min(rates) <= 1e-4 * max(rates) else track.grid.fps


def unison_matrix(track: PoseTrack, pulses: list[Pulse], loop: bool) -> np.ndarray:
    """Zero-shift correlation of all pairs. Where a surface swings to both sides of its base position alike, the sign of
    ``s`` is arbitrary; such pairs are compared in the direction of growing weight or scale instead."""
    curves = np.stack([cycle(track, p.s, loop, common_rate(track, pulses))[1] for p in pulses])
    curves = curves - curves.mean(axis=1, keepdims=True)
    curves = curves / np.maximum(np.linalg.norm(curves, axis=1, keepdims=True), 1e-300)
    correlation = curves @ curves.T
    outward = np.array([p.outward for p in pulses])
    clear = np.array([p.one_sided for p in pulses])
    return np.where(np.logical_and.outer(clear, clear), correlation, correlation * np.outer(outward, outward))


def timing_apart(track: PoseTrack, pulses: list[Pulse], peaks: list[np.ndarray], correlation: np.ndarray, periods: np.ndarray, loop: bool
                 ) -> np.ndarray:
    """How far any two pulses are apart in time, in degrees of their period: by the correlation of their curves, or by the distance of
    their peaks if every peak of one has a partner in the other. Then the shape of the pulse does not matter, soft or sharp."""
    apart = np.degrees(np.arccos(np.clip(correlation, -1.0, 1.0)))
    sharp = np.array([SAME_PEAK * max(1.0 / p.rate, 1.0 / track.grid.fps) for p in pulses])
    for count in {len(p) for p in peaks} - {0}:
        same = np.array([i for i, p in enumerate(peaks) if len(p) == count])
        times = np.stack([peaks[i] for i in same])
        for i, own in zip(same, times):
            for k in (-1, 0, 1) if loop else (0,):     # in a loop the first peak of one may belong to the second or last one of the other
                partner = np.arange(count) + k
                distance = np.abs(own - times[:, partner % count] - track.grid.duration * (partner // count)).max(axis=1)
                known = np.maximum(distance, np.maximum(sharp[i], sharp[same]))
                apart[i, same] = np.minimum(apart[i, same], 360.0 * known / np.maximum(np.minimum(periods[i], periods[same]), 1e-300))
    return np.minimum(apart, apart.T)


# ------------------------------------------------------------------- what chance explains
# Of pulses that begin at random some begin together. Whether that explains a group in unison is decided for each rhythm by itself:
#
# 1. ``rhythms``: which pulses could meet at all? The 0.05 that a sound model may be accused with is shared by the rhythms.
# 2. ``grains``: can they begin at any time, or only at whole steps because somebody set keys by hand or moved an animation by frames?
# 3a. At any time (``Rhythm.too_close``): a group is too large, or a part of it is closer together than so many ever come by chance.
# 3b. At whole steps (``Rhythm.too_many``): then there is a certain number of different beginnings. Up to three questions are asked, and
#     they share the 0.05 again. Do too many begin at the same moment? Do too many lie within the tolerance? And do all pulses together
#     begin at so few different moments that somebody must have copied them, although no group is large?
class Group(NamedTuple):
    """Surfaces in unison that chance does not explain."""

    members: list[int]
    allowed: int                       # as many would have been put down to chance
    why: str = ""                      # the reason, if it is not simply their number


def rhythms(periods: Sequence[float], loop: bool) -> list[list[int]]:
    """Pulses that could meet: in a loop those with the same period, otherwise all of them, because a clip that shows only a few peaks of
    each cannot tell their periods apart."""
    if not loop:
        return [list(range(len(periods)))]
    out: list[list[int]] = []
    for i in np.argsort(periods, kind="stable").tolist():
        if out and periods[i] - periods[out[-1][0]] <= SAME_RHYTHM * periods[out[-1][0]]:
            out[-1].append(i)
        else:
            out.append([i])
    return out


# ---- at which moments can they begin?
@dataclass(frozen=True)
class Start:
    """What tells at which moments a pulse can begin."""

    rhythm: int
    peaks: tuple[np.ndarray, ...]      # the times of its peaks and, without a loop, of its lows, because a short clip often shows only one of both
    shape: np.ndarray                  # see ``shape_of``
    keys: Keys


def shape_of(x: np.ndarray, loop: bool, first: int | None) -> np.ndarray:
    """Numbers that are the same for equal pulses, wherever they begin.

    In a loop these are the sizes of the harmonics. Turned upside down or played backwards a pulse keeps them, so it is added, roughly, how
    much farther it goes up than down and how much faster. A clip without loop shows a cut-out, so only what lies beside the ``first`` peak
    can be compared: how the way down is shared out among the two values before and after it. Pulses that begin at any time hardly ever
    show the same shares there."""
    if not loop:
        if first is None or not 2 <= first < len(x) - 2:
            return np.full(4, np.nan)                  # like no other
        down = x[first] - x[[first - 2, first - 1, first + 1, first + 2]]
        return 10.0 * down / down.sum()

    def skew(y: np.ndarray) -> float:
        return 0.02 * float(np.mean(y ** 3) / max(float(np.mean(y ** 2)) ** 1.5, 1e-300))
    y = x - x.mean()
    sizes = np.abs(np.fft.rfft(y))
    return np.concatenate([sizes / max(float(np.linalg.norm(sizes)), 1e-300), [skew(y), skew(y - np.roll(y, 1))]])


def whole_steps(starts: list[Start], rate: float) -> list[np.ndarray] | None:
    """Whether the peaks of these pulses lie whole steps of 1 / ``rate`` s apart. If so, for every pulse that begins at a moment of its own,
    except the first one, the distances to those before it that could be meant, as parts of a step from -0.5 to 0.5. None if one does not.

    Which peak of one belongs to which of the other nobody knows. If the period is no whole number of steps, that makes a difference, and
    the more there are to choose from the easier one distance is whole by accident. A copy lies no steps apart, so it proves nothing. Only
    where within a step a peak lies matters, so what has to be kept does not grow with the clip or with the number of pulses."""
    parts = [[np.unique(np.round(kind[:FIRST_PEAKS] * rate % 1.0, 3)) for kind in start.peaks] for start in starts]
    copies, left, out = _copies(starts, 0.25 / rate), list(range(1, len(starts))), []
    known = parts[0] if parts else []
    while left:                                        # two pulses of which a short clip shows no common peak may both share one with a third
        waiting = []
        for i in left:
            away = np.concatenate([np.subtract.outer(own, others).ravel() for own, others in zip(parts[i], known)])
            away = np.unique(np.round(away - np.round(away), 3))
            if np.abs(away).min(initial=1.0) > ON_STEP:
                waiting.append(i)
                continue
            if i not in copies:
                out.append(away)
            known = [np.union1d(own, others) for own, others in zip(parts[i], known)]
        if len(waiting) == len(left):
            return None
        left = waiting
    return out


def _copies(starts: list[Start], within: float) -> set[int]:
    """Pulses that share a peak or a low with an earlier one of the same rhythm."""
    marks = [(kind, start.rhythm, float(t), i) for i, start in enumerate(starts) for kind, times in enumerate(start.peaks)
             for t in times[:FIRST_PEAKS]]
    out, together = set(), []
    for mark in sorted(marks):
        if together and (mark[:2] != together[-1][:2] or mark[2] - together[-1][2] > within):
            together = []
        together.append(mark)
        if len(together) > 1:
            out.update({i for *_, i in together} - {min(i for *_, i in together)})
    return out


def by_accident(distances: list[np.ndarray]) -> float:
    """How likely it is that pulses which can begin at any time lie that close to whole steps: 2 d for each distance that could be meant, d
    being the largest deviation found. Distances that differ by less than that count only once."""
    worst = max(SURE_STEP, max(float(np.abs(away).min()) for away in distances))
    return math.prod(float(np.minimum(np.diff(away, append=away[0] + 1.0), 2.0 * worst).sum()) for away in distances)


def grains(starts: list[Start], round_s: float | None) -> list[float]:
    """The steps, in seconds, at which these pulses may have been put, none if they can begin at any time. ``round_s``: how long a loop lasts.

    A common step, or that of the keys if all have the same, is one if one of three things holds: the keys were set by hand and lie on
    these steps; the peaks do; or the peaks of pulses of the same shape do. Where a peak seems to lie between two values depends on the
    shape, so peaks of different shapes need not fit each other. Peaks prove it only if they would hardly lie like that by accident, and
    nobody can move a loop by steps of which it is no whole number."""
    baked = [start.keys.baked for start in starts]
    own = {baked[0]} if None not in baked and max(baked) - min(baked) <= 1e-4 * max(baked) else set()
    by_hand = all(len(start.keys.times) and start.keys.baked is None for start in starts)
    beating = [start for start in starts if any(map(len, start.peaks))]                             # without a peak a pulse tells nothing
    alike: list[list[Start]] = []
    for start in beating:
        same = next((one for one in alike if one[0].rhythm == start.rhythm and len(one[0].shape) == len(start.shape)
                     and np.abs(one[0].shape - start.shape).max() <= SAME_SHAPE), None)
        if same is None:
            alike.append([start])
        else:
            same.append(start)

    def fits(rate: float) -> bool:
        if round_s and abs(round_s * rate - round(round_s * rate)) > ON_STEP:
            return False
        if by_hand and all(start.keys.on_steps(rate) for start in starts):
            return True
        for sets in ([beating], alike):
            found = [whole_steps(one, rate) for one in sets]
            distances = [away for one in found if one for away in one]
            if None not in found and len(distances) >= 2 and by_accident(distances) <= ACCIDENT:
                return True
        return False
    return [1.0 / rate for rate in sorted({*COMMON_RATES, *own}) if fits(rate)]


def beginnings(step: float, period: float, round_s: float | None) -> float:
    """How many different beginnings there are if pulses of this period begin every ``step`` s. A loop of F steps with b beats begins again
    after them, which makes F / gcd(F, b) different phases."""
    if not round_s:
        return period / step
    steps, beats = round(round_s / step), max(1, round(round_s / period))
    return steps / math.gcd(steps, beats)


# ---- how many are to be expected?
def at_least(count: int, size: int, p: float) -> float:
    """Probability that ``size`` or more of ``count`` events happen that each have the probability ``p``. By logarithms, because the number
    of ways to choose a few of a thousand is larger than the largest number."""
    if size <= 0 or p >= 1.0:
        return float(size <= count)
    if p <= 0.0:
        return 0.0
    m = np.arange(size, count + 1)
    ways = np.concatenate([[0.0], np.cumsum(np.log(np.arange(1, count + 1)))])                      # logarithm of the factorials
    return float(np.exp(ways[count] - ways[m] - ways[count - m] + m * math.log(p) + (count - m) * math.log1p(-p)).sum())


def groups_at_any_time(count: int, size: int, spread: float) -> float:
    """How many groups of at least ``size`` within ``spread`` degrees to expect among ``count`` pulses with random phases: every pulse that
    has at least ``size - 1`` others within ``spread`` degrees behind it begins one. The probability that there is one at all is smaller,
    but not by much."""
    return count * at_least(count - 1, size - 1, max(spread, SAME_PHASE) / 360.0)


def groups_on_steps(count: int, size: int, close: int, places: float) -> float:
    """The same if pulses can only begin at ``places`` different moments, and ``close`` neighbouring ones count as one group. Then several
    begin at the same moment. So the moments are counted at which a group begins: that one and the ``close - 1`` behind it hold enough
    pulses, and it is not empty itself."""
    if close >= places:
        return float(size <= count)
    begins_later = (1.0 - 1.0 / places) ** count * at_least(count, size, (close - 1) / (places - 1.0))
    return places * (at_least(count, size, close / places) - begins_later)


def tolerated(count: int, expected: Callable[[int], float], share: float) -> int:
    """Largest group that chance explains among ``count`` pulses: larger ones are to be expected less often than ``share``."""
    size = 1
    while size < count and expected(size + 1) >= share:
        size += 1
    return size


def different_moments(count: int, places: float) -> np.ndarray:
    """(count + 1,) probability that ``count`` pulses begin at no more than 0, 1, 2 ... different ones of ``places`` moments: that so many
    balls fill no more than so many boxes. The next ball falls into an empty box or into one that is taken already."""
    filled = np.zeros(count + 1)
    filled[0] = 1.0
    taken = np.minimum(np.arange(count + 1) / places, 1.0)
    for _ in range(count):
        filled = filled * taken + np.concatenate([[0.0], (filled * (1.0 - taken))[:-1]])
    return np.cumsum(filled)


@dataclass(frozen=True)
class Rhythm:
    """Pulses that could meet, and what chance explains among them."""

    members: list[int]
    period: float                      # the shortest one
    share: float                       # so often a sound model may be accused by one of the questions
    tolerance: float                   # phase difference in degrees up to which two pulses are in unison
    step: float = 0.0                  # seconds between two moments at which they can be put, 0: at any time
    places: float = math.inf           # so many different beginnings there are
    close: int = 1                     # so many of them lie within the tolerance, the first one included
    begun: tuple[list[int], ...] = ()  # those that begin at the same moment, in groups

    @staticmethod
    def of(members: list[int], periods: np.ndarray, apart: np.ndarray, share: float, tolerance: float, steps: list[float], round_s: float | None
           ) -> "Rhythm":
        """``apart``: how far any two pulses are apart, in degrees of the shorter period. ``steps``: see ``grains``. In a loop several may
        fit, because after a few beats a long step reaches every place that a shorter one does. Then the one with the fewest different
        beginnings was meant: the others only divide what lies between these."""
        shortest, longest = float(periods[members].min()), float(periods[members].max())
        if not steps:
            return Rhythm(members, shortest, share, tolerance)
        step = min(steps, key=lambda s: beginnings(s, shortest, round_s))
        places = beginnings(step, shortest, round_s)
        between, most = (shortest / places, places) if round_s else (step, longest / step)
        away = apart[np.ix_(members, members)] * np.minimum.outer(periods[members], periods[members]) / 360.0
        begun = tuple([members[i] for i in group] for group in clusters(away < 0.5 * between))
        close = math.floor(tolerance / 360.0 * most + 2.5 * ON_STEP) + 1
        return Rhythm(members, shortest, share / (1 + (close > 1) + (len(members) >= MANY)), tolerance, step, places, close, begun)

    @cached_property
    def in_unison(self) -> int:
        """Largest group within the tolerance that chance explains."""
        count = len(self.members)
        return tolerated(count, (lambda size: groups_on_steps(count, size, self.close, self.places)) if self.step else
                         (lambda size: groups_at_any_time(count, size, self.tolerance)), self.share)

    @cached_property
    def at_once(self) -> int:
        """Largest group that begins at the same moment that chance explains, if pulses begin at whole steps."""
        return tolerated(len(self.members), lambda size: groups_on_steps(len(self.members), size, 1, self.places), self.share)

    @cached_property
    def moments(self) -> int:
        """At how many different moments the pulses begin."""
        return len(self.members) - sum(len(group) - 1 for group in self.begun)

    @cached_property
    def fewest(self) -> int:
        """The smallest number of different moments that chance explains."""
        return int(np.argmax(different_moments(len(self.members), self.places) >= self.share)) if len(self.members) >= MANY else 1

    def unexplained(self, apart: np.ndarray, groups: list[list[int]]) -> list[Group]:
        """The groups in unison, or parts of them, that chance does not explain."""
        return self.too_many(groups) if self.step else [found for group in groups for found in self.too_close(apart, group)]

    def too_many(self, groups: list[list[int]]) -> list[Group]:
        """For pulses that begin at whole steps."""
        few = self.moments < self.fewest
        why = f"the {len(self.members)} pulses of this rhythm begin at only {self.moments} different moments, by chance it would be about " \
              f"{self.places * (1.0 - (1.0 - 1.0 / self.places) ** len(self.members)):.0f}" if few else ""
        found = [Group(group, self.in_unison, why) for group in groups if len(group) > self.in_unison]
        for group in self.begun:
            if (few or len(group) > self.at_once) and not any(set(group) <= set(larger.members) for larger in found):
                found.append(Group(group, self.at_once if len(group) > self.at_once else 1, why))
        return found

    def too_close(self, apart: np.ndarray, group: list[int]) -> list[Group]:
        """For pulses that can begin at any time: the whole group because it is so large, or parts of it because they are so close."""
        if len(group) > self.in_unison:
            return [Group(group, self.in_unison)]
        inside, count = apart[np.ix_(group, group)], len(self.members)
        spread, share = float(inside.max()), self.share * CHANCE_WITHIN / CHANCE
        while True:
            found = clusters(inside <= spread + 1e-9)
            close = [float(inside[np.ix_(part, part)].max()) for part in found]
            most = [tolerated(count, lambda size, own=own: groups_at_any_time(count, size, own), share) for own in close]
            out = [Group(sorted(group[i] for i in part), limit) for part, limit in zip(found, most) if len(part) > limit]
            if out or not found or spread <= SAME_PHASE:
                return out
            spread = max(SAME_PHASE, 0.5 * max(close))

    def told(self) -> list[str]:
        """For the limitations: what is put down to chance here, and why."""
        out = [f"Up to {self.in_unison} in unison are put down to chance: random phases would show such a group in more than one of "
               f"{1.0 / self.share:.3g} models. The closer a group is, the fewer it takes. Set max_cluster_size to forbid them."]
        if self.step:
            count, begin = len(self.members), f"The pulses begin whole steps of 1/{1.0 / self.step:g} s apart, as if they had been moved by frames. Then some share "
            if self.moments < self.fewest:
                out.append(f"{begin}a frame by chance. But {count} pulses that begin in only {self.moments} different frames are no chance, so every "
                           "group that begins in the same frame is reported.")
            elif self.at_once > 1:
                out.append(f"{begin}a frame by chance, so up to {self.at_once} that begin in the same frame are not reported."
                           + (f" {count} pulses of one rhythm begin in {self.moments} different frames, fewer than {self.fewest} would be no chance."
                              if count >= MANY else ""))
            else:
                out.append(f"{begin}a frame by chance, but here even two are too many for that.")
        return out

    def numbers(self) -> dict[str, Any]:
        """For the evidence."""
        out = {"surfaces": len(self.members), "period_s": self.period, "in_unison_by_chance": self.in_unison}
        return {**out, "pulses_begin_every_s": self.step, "different_beginnings_possible": self.places, "different_beginnings": self.moments,
                "fewest_beginnings_by_chance": self.fewest, "at_the_same_moment_by_chance": self.at_once} if self.step else {
                    **out, "pulses_begin": "at any time"}


def rhythms_of(track: PoseTrack, pulses: list[Pulse], periods: np.ndarray, apart: np.ndarray, peaks: list[list[Peak]], lows: list[list[Peak]],
               curves: list[tuple[np.ndarray, np.ndarray]], tolerance: float, loop: bool) -> list[Rhythm]:
    """All rhythms among these pulses. If one shows too little about when its pulses can begin, all of them together are asked."""
    could_meet, round_s = rhythms(periods, loop), track.grid.duration if loop else None
    share = CHANCE / max(1, sum(len(members) > 1 for members in could_meet))
    starts = {i: Start(k, (times_of(peaks[i]),) if loop else (times_of(peaks[i]), times_of(lows[i])),
                       shape_of(curves[i][1], loop, next((p.at for p in peaks[i] if p.clear), None)), pulses[i].keys)
              for k, members in enumerate(could_meet) for i in members}
    steps = [grains([starts[i] for i in members], round_s) if len(members) > 1 else [] for members in could_meet]
    if len(could_meet) > 1 and any(len(members) > 1 and not own for members, own in zip(could_meet, steps)):
        together = grains([starts[i] for i in sorted(starts)], round_s)
        steps = [own or together for own in steps]
    return [Rhythm.of(members, periods, apart, share, tolerance, own, round_s) for members, own in zip(could_meet, steps)]


# ---- which are in unison?
def clusters(unison: np.ndarray) -> list[list[int]]:
    """Disjoint groups in which every pair is in unison, largest first. Singles are left out.

    Repeatedly takes the largest clique (Bron-Kerbosch with pivoting on bit sets).
    The search is cut off after 50000 steps; the best group found until then is
    still a valid one, so a cluster is never invented, at worst reported smaller.
    """
    count = len(unison)
    linked = [sum(1 << j for j in np.flatnonzero(unison[i]).tolist() if j != i) for i in range(count)]
    left, out = (1 << count) - 1, []

    def bits(mask: int) -> list[int]:
        found = []
        while mask:
            found.append((mask & -mask).bit_length() - 1)
            mask &= mask - 1
        return found

    while left:
        best, steps = 0, 0
        stack = [(0, left, 0)]
        while stack and steps < 50_000:
            steps += 1
            group, open_, done = stack.pop()
            if not open_ and not done:
                if group.bit_count() > best.bit_count():
                    best = group
                continue
            if group.bit_count() + open_.bit_count() <= best.bit_count():
                continue
            pivot = max(bits(open_ | done), key=lambda i: (open_ & linked[i]).bit_count())
            for i in reversed(bits(open_ & ~linked[pivot])):
                stack.append((group | 1 << i, open_ & linked[i] & left, done & linked[i]))
                open_ &= ~(1 << i)
                done |= 1 << i
        if best.bit_count() < 2:
            break
        out.append(bits(best))
        left &= ~best
    return out


def _measure_phases(ctx: AuditContext, item: SurfaceItem, clip: str) -> None:
    """For every surface the one that is closest to it in phase, among those with the same period. A phase says nothing
    about pulses of different periods."""
    rows = [r for r in ctx.recorder.measurements.get("surfaces", []) if (r["item"], r["clip"]) == (item.name, clip)
            and isinstance(r["phase_deg"], float) and isinstance(r["period_s"], float)]
    for row in rows:
        others = [(abs((o["phase_deg"] - row["phase_deg"] + 180.0) % 360.0 - 180.0), o["component"]) for o in rows
                  if o is not row and abs(o["period_s"] - row["period_s"]) <= SAME_RHYTHM * row["period_s"]]
        apart, nearest = min(others, default=(None, None))
        ctx.recorder.measure("surface_phases", {
            "item": item.name, "clip": clip, "component": row["component"], "period_s": row["period_s"], "phase_deg": row["phase_deg"],
            "surfaces_with_this_period": len(others) + 1, "closest_in_phase": nearest or "none",
            "phase_difference_deg": apart if apart is not None else "no other surface has this period"})


def _judge_sync(ctx: AuditContext, item: SurfaceItem, clip: str, track: PoseTrack, moving: list[tuple[Pulse, Beat]], total: int) -> None:
    loop, sync = is_loop(ctx, clip), item.sync
    left_out = [pulse.surface.name for pulse, beat in moving if not beat.comparable]
    for pulse, beat in moving:
        if not beat.comparable:
            ctx.recorder.observe(kind="not_compared", clip=clip, component=pulse.surface.name, value=beat.seen_s, units="s",
                                 detail="cannot be seen for a whole period at a stretch, so nobody knows whether it pulsates in unison with "
                                        "others; value = the longest time in which it can be seen")
    pulses = [pulse for pulse, beat in moving if beat.comparable]
    if len(pulses) < 2:
        return                                         # nothing to compare; the surfaces have their own records
    periods = np.array([beat.period or track.grid.duration for _, beat in moving if beat.comparable])
    correlation = finite(unison_matrix(track, pulses, loop), "the correlation of two pulses")
    limit = math.cos(math.radians(sync.phase_tolerance_deg))
    curves = [cycle(track, p.s * (1.0 if p.one_sided else p.outward), loop, p.rate) for p in pulses]
    peaks, lows = ([find_peaks(when, side * x, loop, PROMINENCE * float(np.ptp(x)), visible(track, p, loop, p.rate))
                    for p, (when, x) in zip(pulses, curves)] for side in (1.0, -1.0))
    apart = timing_apart(track, pulses, list(map(times_of, peaks)), correlation, periods, loop)
    groups = clusters(apart <= sync.phase_tolerance_deg + 1e-6)
    _observe_coincidences(ctx, clip, track, pulses, groups, loop)
    common = dict(check=CHECK, item=item.name, clip=clip, component=item.name, units="surfaces")
    limits = [f"In unison means that two displacement curves have a correlation of at least {limit:.4f} at the same time, or that all their "
              f"peaks coincide, both within {sync.phase_tolerance_deg:g} deg of the period.",
              "Compares how the surfaces move, not whether they look alike."]
    if left_out:
        limits.append(f"Not compared, because they cannot be seen for a whole period at a stretch: {listing(left_out)}.")
    off = correlation[~np.eye(len(pulses), dtype=bool)].max()
    names = [p.surface.name for p in pulses]
    if sync.mode == "forbid":
        found: list[tuple[Rhythm | None, Group]]
        about: Rhythm | None = None                    # the one of which the result talks if nothing is wrong
        if sync.max_cluster_size is None:
            asked = rhythms_of(track, pulses, periods, apart, peaks, lows, curves, sync.phase_tolerance_deg, loop)
            of = {i: rhythm for rhythm in asked for i in rhythm.members}
            found = [(rhythm, group) for rhythm in asked for group in rhythm.unexplained(apart, [g for g in groups if of[g[0]] is rhythm])]
            about = of[groups[0][0]] if groups else max(asked, key=lambda rhythm: rhythm.in_unison)
            allowed = about.in_unison
        else:
            allowed = sync.max_cluster_size
            found = [(None, Group(group, allowed)) for group in groups if len(group) > allowed]
        for rhythm, group in sorted(found, key=lambda f: (-len(f[1].members), f[1].members)):
            part = np.ix_(group.members, group.members)
            _report_cluster(ctx, item, clip, track, [pulses[i] for i in group.members], correlation[part], float(apart[part].max()), group,
                            rhythm, loop, common, limits)
        if not found:
            largest = max((len(g) for g in groups), default=1)
            by_accident_ = f" ({listing([names[i] for i in groups[0]])}), as many as chance explains" if about and groups else ""
            ctx.recorder.ok(measured=largest, expected=f"<= {allowed}", threshold=allowed,
                            message=f"{len(pulses)} moving surfaces, at most {largest} of them in unison{by_accident_}",
                            evidence={"surfaces_compared": len(pulses), "surfaces_in_group": total,
                                      "highest_correlation": off, "correlation_limit": limit,
                                      "tolerated_groups": [[names[i] for i in g] for g in groups][:10],
                                      **({"rhythms": [r.numbers() for r in asked if len(r.members) > 1][:20]} if about else {})},
                            time_note="compares whole curves", limitations=limits + (about.told() if about else []), answers=("unison",),
                            **common)
    elif sync.mode == "allow":
        for group in groups:
            ctx.recorder.observe(kind="surfaces_in_unison", clip=clip, component=item.name, value=len(group),
                                 units="surfaces", detail=listing([names[i] for i in group], 40))
    else:
        inside = groups[0] if groups else [0]
        outside = [name for i, name in enumerate(names) if i not in inside]
        rate = common_rate(track, pulses)
        shares = np.stack([share_of_range(cycle(track, p.s * (1.0 if p.one_sided else p.outward), loop, rate)[1]) for p in pulses])
        apart = np.abs(shares - shares[inside].mean(axis=0)).max(axis=0)
        when = float(cycle(track, pulses[0].s, loop, rate)[0][first_peak(apart)])
        judge(ctx, bool(outside), "SURFACE_NOT_SYNCHRONIZED", related=outside, measured=len(inside),
              expected=f"== {len(pulses)}", threshold=len(pulses), time_s=when,
              message=f"only {len(inside)} of {len(pulses)} moving surfaces pulsate in unison; out of step: "
                      f"{listing(outside)}, farthest {at(ctx, when)}" if outside else
              f"all {len(pulses)} moving surfaces pulsate in unison" + (f", apart from {len(left_out)} that cannot be compared" if left_out else ""),
              evidence={"in_unison": [names[i] for i in inside], "out_of_step": outside,
                        "lowest_correlation": correlation.min(), "correlation_limit": limit},
              limitations=limits, **common)


def _report_cluster(ctx: AuditContext, item: SurfaceItem, clip: str, track: PoseTrack, members: list[Pulse], correlation: np.ndarray,
                    spread: float, group: Group, rhythm: Rhythm | None, loop: bool, common: dict[str, Any], limits: list[str]) -> None:
    rate = common_rate(track, members)
    curves = [cycle(track, p.s * (1.0 if p.one_sided else p.outward), loop, rate) for p in members]
    seen = [visible(track, p, loop, rate) for p in members]
    times = curves[0][0]
    shared = np.mean([share_of_range(x) for _, x in curves], axis=0)
    tops = find_peaks(times, shared, loop, PROMINENCE * float(np.ptp(shared)), np.all([s for s in seen if s is not None] or [np.ones(len(times), bool)], axis=0))
    peaks = [float(times[p.at]) for p in tops if p.clear]
    first = peaks[0] if peaks else float(times[first_peak(shared)])
    phases = {p.surface.name: [float(when[k.at]) for k in find_peaks(when, x, loop, PROMINENCE * float(np.ptp(x)), s) if k.clear][:4]
              for p, (when, x), s in zip(members, curves, seen)}
    names = [p.surface.name for p in members]
    ctx.recorder.add(
        code="SURFACE_SYNCHRONIZED_CLUSTER", related=names, measured=len(members),
        expected=f"<= {group.allowed}", threshold=group.allowed, time_s=first,
        message=f"{len(members)} of the {item.name} pulsate in unison: {listing(names, 8)}; first common peak {at(ctx, first)}"
                + (f"; {group.why}" if group.why else ""),
        evidence={"members": names, "lowest_correlation_in_cluster": correlation.min(), "farthest_apart_deg": spread,
                  "correlation_limit": math.cos(math.radians(item.sync.phase_tolerance_deg)),
                  "common_peaks_s": peaks[:20], "first_peaks_by_surface_s": phases, **({"rhythm": rhythm.numbers()} if rhythm else {})},
        confidence="high" if len(times) >= 10 else "medium", limitations=limits + (rhythm.told() if rhythm else []), **common)


def _observe_coincidences(ctx: AuditContext, clip: str, track: PoseTrack, pulses: list[Pulse], groups: list[list[int]],
                          loop: bool) -> None:
    """Peaks that several surfaces reach in the same frame by chance: worth seeing, but no synchrony."""
    group_of = {i: g for g, group in enumerate(groups) for i in group}
    meeting: dict[float, list[int]] = {}
    rate = common_rate(track, pulses)
    for i, pulse in enumerate(pulses):
        when, x = cycle(track, pulse.s, loop, rate)
        for p in find_peaks(when, x, loop, PROMINENCE * float(np.ptp(x)), visible(track, pulse, loop, rate)):
            if p.clear:
                meeting.setdefault(float(when[p.at]), []).append(i)
    chance = [(t, m) for t, m in sorted(meeting.items())
              if len(m) > 1 and len({group_of.get(i, -1 - i) for i in m}) > 1]
    for t, members in sorted(chance, key=lambda c: -len(c[1]))[:5]:
        ctx.recorder.observe(kind="coincident_peaks", clip=clip, component=listing([pulses[i].surface.name for i in members]),
                             time_s=t, value=len(members), units="surfaces",
                             detail="these surfaces peak in the same frame but do not pulsate in unison")

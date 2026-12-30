"""Helpers shared by all check families.

Two rules of the contract are implemented here once, so that no check can forget
them: a value that is not finite never passes a limit (``NaN > limit`` is False
in Python), and the range of a vector quantity is its diameter, the largest
distance between any two samples.
"""
from __future__ import annotations

import contextlib
from typing import Any, Callable, Iterable, NamedTuple, Sequence

import numpy as np

from ..config import ClipSelection, NodeSelector
from ..engine import AuditContext, Blocked
from ..interfaces import PoseTrack, TooLarge
from ..mathx import quat_angle_deg
from ..records import MODEL_SCOPE, Record, question_of

#: Up to this many samples every pair of them is compared.
FULL_SEARCH = 4000
#: Limits are inclusive. This much is granted for rounding in double precision, nothing more.
ROUNDING_ABS, ROUNDING_REL = 1e-9, 1e-9
#: Two values are equally large, and two pairs of samples equally far apart, if they differ by no more than this share. Which of them is talked
#: about must not hang on the last digits of a file.
EQUALLY_FAR = 1e-4


# ================================================================ comparisons
def finite(value: Any, what: str) -> np.ndarray:
    """The value as an array, or ``Blocked`` when any part of it is NaN or infinite."""
    array = np.asarray(value, dtype=float)
    bad = int(np.count_nonzero(~np.isfinite(array)))
    if bad:
        raise Blocked(f"{what} is not a finite number", evidence={"quantity": what, "non_finite_values": bad,
                                                                  "values": int(array.size)})
    return array


def exceeds(value: float, limit: float, slack: float = 0.0) -> bool:
    """``value > limit`` apart from rounding. Raises ``Blocked`` for NaN instead of quietly passing it."""
    finite((value, limit), "a measured value or its limit")
    return bool(exceeding(value, limit, slack))


def exceeding(values: Any, limit: float, slack: float = 0.0) -> np.ndarray:
    """``exceeds`` for every sample of a curve that is known to be finite. ``slack``: see ``rounding``."""
    return np.asarray(values) > limit + slack + ROUNDING_ABS + ROUNDING_REL * abs(limit)


def rounding(*places: Any) -> float:
    """How far a length may be off because files store 32 bits: four rounding steps at the largest of the coordinates it comes from.

    Without it a rod that just touches the bottom of its sleeve fails in one of three places of the world."""
    return 4.0 * 2.0 ** -23 * max((float(np.abs(finite(p, "a position")).max(initial=0.0)) for p in places), default=0.0)


def clock_error(times: np.ndarray) -> float:
    """How exactly a duration is known: files store times in 32 bits too. Without it one frame would be more than one frame in every other file."""
    return max(1e-6, rounding(times))


def ratio(value: float, limit: float) -> float:
    """How many times its limit a value is. A limit of zero is exceeded infinitely by anything above rounding."""
    finite((value, limit), "a measured value or its limit")
    if limit > 0:
        return float(value / limit)
    return float("inf") if value > ROUNDING_ABS else 0.0


# ============================================================= clips and time
def clips_to_run(ctx: AuditContext, selection: ClipSelection) -> list[str]:
    """Configured clips a check covers. An optional clip the file lacks is skipped; the inventory reports that."""
    present = {c.name for c in ctx.scene.clips}
    return [n for n in ctx.clip_names(selection) if n in present or ctx.clip_spec(n).required]


def is_loop(ctx: AuditContext, clip: str) -> bool:
    return ctx.clip_spec(clip).loop


def runs(mask: np.ndarray) -> list[tuple[int, int]]:
    """Contiguous stretches of True as (first, last) sample indices, both inclusive."""
    padded = np.concatenate([[False], np.asarray(mask, dtype=bool), [False]])
    edges = np.flatnonzero(padded[1:] != padded[:-1])
    return [(int(a), int(b) - 1) for a, b in zip(edges[::2], edges[1::2])]


def first_peak(values: np.ndarray, violating: np.ndarray | None = None) -> int:
    """Index of the largest value; the earliest one when several are equal.

    Files store single precision, so the peaks of a motion that repeats itself
    are only nearly equal. This tolerance must not decide a verdict: where
    ``violating`` tells which samples break a limit, the sample returned does so
    if and only if the true peak does."""
    values = finite(values, "a measured curve")
    peak = int(np.argmax(values))
    equal = values >= values[peak] - max(1e-6 * (1.0 + abs(values[peak])), EQUALLY_FAR * abs(values[peak]))
    if violating is not None:
        equal &= violating == violating[peak]
    return int(np.argmax(equal))


def interval_around(times: np.ndarray, mask: np.ndarray, index: int) -> tuple[float, float] | None:
    """Start and end time of the contiguous run of True samples that contains ``index``."""
    for first, last in runs(mask):
        if first <= index <= last:
            return float(times[first]), float(times[last])
    return None


def time_share(times: np.ndarray, mask: np.ndarray) -> float:
    """Share of the clip in which ``mask`` holds. Samples are unevenly spaced, so each counts for its surroundings."""
    weights = np.zeros(len(times))
    half = np.diff(times) / 2.0
    weights[:-1] += half
    weights[1:] += half
    total = weights.sum()
    return float(weights[mask].sum() / total) if total > 0 else float(np.mean(mask))


def violation(times: np.ndarray, mask: np.ndarray, index: int) -> dict[str, Any]:
    """The part of the evidence that is the same for every limit that is exceeded for some time."""
    if not np.any(mask):
        return {"share_of_time_in_violation": 0.0}
    return {"first_violation_s": float(times[int(np.argmax(mask))]),
            "share_of_time_in_violation": round(time_share(times, mask), 4),
            "violating_samples": int(np.count_nonzero(mask)), "samples": int(len(times)),
            "worst_sample_s": float(times[index])}


# ==================================================================== ranges
class Extent(NamedTuple):
    """The largest distance a point covers and the two samples between which it does."""

    value: float
    first: int
    second: int
    point: int = 0


def _diameter(p: np.ndarray) -> Extent:
    """Farthest pair of the samples (T,3), exactly."""
    a = int(np.argmax(np.linalg.norm(p - p[0], axis=1)))
    spread = np.linalg.norm(p - p[a], axis=1)
    b = int(np.argmax(spread))
    best = Extent(float(spread[b]), min(a, b), max(a, b))
    # A pair longer than ``best`` needs two samples far from the centre; all others can be left out.
    from_centre = np.linalg.norm(p - (p.min(axis=0) + p.max(axis=0)) / 2.0, axis=1)
    candidates = np.flatnonzero(from_centre >= best.value - from_centre.max() - 1e-12 * (1 + best.value))
    q = p[candidates]
    def farthest(rows: np.ndarray, others: np.ndarray) -> tuple[int, int, float]:
        found = int(rows[0]), int(others[0]), np.inf
        block = max(1, 200_000 // max(1, len(others)))              # bounds the memory for long clips
        for start in range(0, len(rows), block):
            distance = np.linalg.norm(q[rows[start:start + block], None] - q[None, others], axis=2)
            row, col = np.unravel_index(int(np.argmax(distance)), distance.shape)
            if -distance[row, col] < found[2]:
                found = int(rows[start + row]), int(others[col]), -float(distance[row, col])
        return found
    if len(q) > 1:
        i, j = _farthest_pair(len(q), farthest)
        value = float(np.linalg.norm(q[i] - q[j]))
        if value > best.value * (1 + 1e-12):
            best = Extent(value, int(candidates[i]), int(candidates[j]))
    return best


def largest_range(points: np.ndarray) -> Extent:
    """Over all P points of (T,P,3): the largest distance between two samples of the same point."""
    points = finite(points, "a position")
    if points.shape[1] == 0 or points.shape[0] == 0:
        return Extent(0.0, 0, 0, 0)
    upper = np.linalg.norm(points.max(axis=0) - points.min(axis=0), axis=1)     # box diagonal >= diameter
    far = np.argmax(np.linalg.norm(points - points[0], axis=2), axis=0)
    lower = np.linalg.norm(points - points[far, np.arange(points.shape[1])], axis=2).max(axis=0)
    best = Extent(0.0, 0, 0, int(np.argmax(upper)))
    # Start with the most promising point: usually its exact diameter already rules out all others.
    order = np.concatenate([[int(np.argmax(lower))], np.argsort(-upper, kind="stable")])
    for k, point in enumerate(order):
        if upper[point] <= best.value * (1 + 1e-12):
            if k == 0:
                continue
            break
        found = _diameter(points[:, point])
        if found.value > best.value:
            best = found._replace(point=int(point))
    return best


def most_mobile_vertex(upper: np.ndarray, path_of: Callable[[np.ndarray], np.ndarray]) -> Extent:
    """The vertex with the largest range, found exactly without computing the path of every vertex.

    ``upper`` is a bound (V,) that no vertex range can exceed, ``path_of(vertices)``
    returns their positions (T,P,3). Vertices are visited from the highest bound
    down until the bounds fall below the best range found.
    """
    finite(upper, "a morph target")
    order = np.argsort(-upper, kind="stable")
    best = Extent(0.0, 0, 0, int(order[0]) if len(order) else 0)
    start, block = 0, 32
    while start < len(order) and upper[order[start]] > best.value * (1 + 1e-9):
        chunk = order[start:start + block]
        found = largest_range(path_of(chunk))
        if found.value > best.value:
            best = found._replace(point=int(chunk[found.point]))
        start, block = start + block, min(4 * block, 2048)
    return best


def rotation_range(q: np.ndarray) -> Extent:
    """Largest angle in degrees between any two of the rotations (T,4). The sign of a quaternion does not matter."""
    q = finite(q, "a rotation")
    def farthest(rows: np.ndarray, others: np.ndarray) -> tuple[int, int, float]:
        best, pair = 2.0, (int(rows[0]), int(others[0]))
        block = max(1, 400_000 // max(1, len(others)))
        for start in range(0, len(rows), block):
            cosine = np.abs(q[rows[start:start + block]] @ q[others].T)       # cos of half the angle: smallest = farthest apart
            row, col = np.unravel_index(int(np.argmin(cosine)), cosine.shape)
            if cosine[row, col] < best:
                best, pair = float(cosine[row, col]), (int(rows[start + row]), int(others[col]))
        return (*pair, best)
    i, j = _farthest_pair(len(q), farthest)
    return Extent(float(quat_angle_deg(q[i], q[j])), i, j)


def _farthest_pair(count: int, farthest: Callable[[np.ndarray, np.ndarray], tuple[int, int, float]]) -> tuple[int, int]:
    """The two of ``count`` samples that are farthest apart. ``farthest(rows, others)`` finds them for two sets of samples.

    Comparing all with all takes hours for a clip of an hour. So in a long one the sample farthest from the first is looked up, and the
    one farthest from that: no short movement escapes these two sweeps. Then every k-th sample is compared, and all samples around the
    best pair of each part of the clip. A longer pair can only hide where nothing sticks out, by at most twice what the part moves in
    half a step."""
    every = np.arange(count)
    if count <= FULL_SEARCH:
        i, j, _ = farthest(every, every)
        return min(i, j), max(i, j)
    step = -(-count // (FULL_SEARCH // 2))
    coarse, best = np.append(every[::step], count - 1), farthest(every[farthest(every[:1], every)[1]][None], every)
    for part in np.array_split(coarse, 8):
        i, j, _ = farthest(part, coarse)
        near = [every[max(0, k - step):k + step + 1] for k in (i, j)]
        best = min(best, farthest(*near), key=lambda f: f[2])
    return min(best[:2]), max(best[:2])


def told_pair(extent: Extent, times: np.ndarray, away: Callable[[np.ndarray], np.ndarray]) -> Extent:
    """Of all pairs of samples that are equally far apart the one that is talked about.

    Where a part rests before and after it slips, thousands of pairs are equally far apart but for the last digits of the file. The two
    count that are closest together in time, because there it moves, and of several such pairs the earliest. ``away(rows)``: how far these
    samples (R,) are from all others, (R,T)."""
    count, enough = len(times), extent.value * (1.0 - EQUALLY_FAR)
    if extent.value <= ROUNDING_ABS:
        return extent
    if count > FULL_SEARCH:                            # not every pair, but this one as close together as it gets
        second = extent.first + int(np.argmax(away(np.array([extent.first]))[0, extent.first:extent.second + 1] >= enough))
        first = second - int(np.argmax(away(np.array([second]))[0, extent.first:second + 1][::-1] >= enough))
        return extent._replace(first=first, second=second)
    shortest, pair, block = np.inf, (extent.first, extent.second), max(1, 1_000_000 // count)
    for start in range(0, count, block):
        rows = np.arange(start, min(count, start + block))
        far = (away(rows) >= enough) & (np.arange(count) > rows[:, None])
        rows, far = rows[far.any(axis=1)], far[far.any(axis=1)]
        if len(rows):
            after = far.argmax(axis=1)
            gaps = times[after] - times[rows]
            k = int(np.argmax(gaps <= gaps.min() + 1e-9))
            if gaps[k] < shortest - 1e-9:
                shortest, pair = float(gaps[k]), (int(rows[k]), int(after[k]))
    return extent._replace(first=pair[0], second=pair[1])


def told_end(extent: Extent, first: float, second: float) -> int:
    """Which end of a sway is talked about: the one farther from the beginning, or the later one if both are equally far. ``first`` and
    ``second``: how far the two are from there."""
    return extent.first if first > second + EQUALLY_FAR * extent.value + ROUNDING_ABS else extent.second


def reference_sample(path: np.ndarray, times: np.ndarray) -> int:
    """The sample of (T,D) from which the largest movement is measured: one end of the farthest pair.

    Where a loop begins is arbitrary, so its first sample is no yardstick: a sway would count half as much for a clip that begins in
    the middle of it. The other end is the one that is talked about, see ``told_pair`` and ``told_end``."""
    extent = told_pair(largest_range(path[:, None]), times, lambda rows: np.linalg.norm(path[rows, None] - path[None], axis=2))
    return extent.first + extent.second - told_end(extent, *(float(np.linalg.norm(path[i] - path[0])) for i in (extent.first, extent.second)))


def reference_rotation(q: np.ndarray, times: np.ndarray) -> int:
    """The same for rotations (T,4)."""
    extent = told_pair(rotation_range(q), times, lambda rows: np.degrees(2.0 * np.arccos(np.clip(np.abs(q[rows] @ q.T), 0.0, 1.0))))
    return extent.first + extent.second - told_end(extent, *(float(quat_angle_deg(q[i], q[0])) for i in (extent.first, extent.second)))


# ================================================================== visibility
#: A part that is not larger than this share of its full size has been scaled away in order to hide it.
HIDDEN = 2e-3
#: A part is switched on or off within this time. On the way between two keys it passes through every size, so beside a hidden sample
#: everything that has not reached this share of the largest size within that time belongs to the switch. (Nearly all of it: at 0.96 of
#: its size a staff of a metre already misses the hand by 4 cm.) But what is this many times larger in as much time after that is still
#: growing. It is not switched, it grows or pulsates, and that can be seen.
SWITCH_S, SWITCHED, GROWING = 0.1, 0.999, 1.01


def shown(ctx: AuditContext, track: PoseTrack, node: int, vertices: np.ndarray | None = None) -> np.ndarray:
    """(T,) False while a node is scaled to practically nothing, by itself or by a node above it, and while it is being switched.

    Parts are switched off that way. What they do meanwhile can neither be seen nor judged, and switching them is no motion. Of a
    skinned mesh ``vertices`` can name the part in question: an eye may be hidden while the body it belongs to is not."""
    nodes = carriers(ctx, node, vertices)
    size = _size(track.world[:, nodes])
    if not np.isfinite(size).all():
        return np.ones(len(size), dtype=bool)          # a node above cannot be evaluated, so nobody knows; checks report that
    hidden, times = size <= HIDDEN * (1.0 + 1e-6) * max(float(size.max(initial=0.0)), full_size(ctx, nodes)), track.grid.times
    there, error = ~hidden, clock_error(times)
    for first, last in runs(hidden):
        for edge, rows in ((last, np.arange(last + 1, len(times))), (first, np.arange(first - 1, -1, -1))):
            rows = rows[:int(np.argmax(hidden[rows])) if hidden[rows].any() else len(rows)]
            away = np.abs(times[rows] - times[edge])
            soon, later = rows[away <= SWITCH_S + error], rows[(away > SWITCH_S + error) & (away <= 2.0 * SWITCH_S + error)]
            if len(soon) and not (len(later) and size[later].max() > GROWING * size[soon].max()):
                there[soon[:int(np.argmax(size[soon] >= SWITCHED * size[soon].max()))]] = False
    return there


def carriers(ctx: AuditContext, node: int, vertices: np.ndarray | None = None) -> list[int]:
    """The nodes that decide how large a node is drawn: itself, or the joints of a skinned mesh (that hold these vertices)."""
    skin = ctx.scene.nodes[node].skin
    joints = list(ctx.scene.joints.get(skin, ())) if skin is not None else []
    if not joints:
        return [node]
    geometry = ctx.scene.geometry(node) if vertices is not None else None
    if geometry is None or geometry.joints is None or geometry.weights is None:
        return joints
    return [joints[j] for j in np.unique(geometry.joints[vertices][geometry.weights[vertices] > 0]) if j < len(joints)] or joints


def _size(world: np.ndarray) -> np.ndarray:
    """(T,) size of the largest of several nodes, given their world matrices (T,N,4,4)."""
    return np.linalg.norm(world[..., :3, :3], axis=(2, 3)).max(axis=1)


def full_size(ctx: AuditContext, nodes: list[int]) -> float:
    """How large these nodes are when they are not hidden: in the rest pose or, if they are tiny there too, in the other clips."""
    key = tuple(nodes)
    if key in ctx.full_sizes:
        return ctx.full_sizes[key]
    scene, sizes = ctx.scene, []
    chains = [[n, *scene.ancestors(n)] for n in nodes]
    for chain in chains:
        world = np.eye(4)
        for n in chain:
            world = scene.nodes[n].rest_local @ world
        sizes.append(float(np.linalg.norm(world[:3, :3])))
    involved = {n for chain in chains for n in chain}
    if any(np.abs(scene.nodes[n].rest_local[:3, :3]).max() <= HIDDEN for n in involved):
        for clip in scene.clips:
            if any(c.node in involved and c.path == "scale" for c in clip.channels):
                sizes.append(float(_largest_sizes(ctx, clip.index)[nodes].max()))
    ctx.full_sizes[key] = max(sizes)
    return ctx.full_sizes[key]


def _largest_sizes(ctx: AuditContext, clip: int) -> np.ndarray:
    """(N,) the largest size of every node in a clip. Every part that is tiny in the rest pose asks for it, so a clip is evaluated only once."""
    if clip not in ctx.clip_sizes:
        ctx.clip_sizes[clip] = np.zeros(len(ctx.scene.nodes))
        with contextlib.suppress(TooLarge):
            linear = ctx.scene.evaluate(clip, ctx.scene.time_grid(clip, 1.0)).world[..., :3, :3]
            ctx.clip_sizes[clip] = np.fmax.reduce(np.linalg.norm(linear, axis=(2, 3)), axis=0, initial=0.0)          # without NaN
    return ctx.clip_sizes[clip]


def visible_stretches(there: np.ndarray, loop: bool) -> list[np.ndarray]:
    """The samples in which something can be seen, in pieces, each in the order in which it is played: in a loop what can be seen when the clip
    ends goes on where it begins. What a part does to its pose between two pieces is no motion, nobody sees it."""
    out = [np.arange(a, b + 1) for a, b in runs(there)]
    if loop and len(out) > 1 and there[0] and there[-1]:
        last = out.pop()
        out[0] = np.append(last, out[0])
    return out


def as_last_seen(there: np.ndarray) -> np.ndarray:
    """For every sample the last one before it in which a part was there, before its first appearance the first one."""
    rows = np.flatnonzero(there)
    return rows[np.maximum(np.searchsorted(rows, np.arange(len(there)), side="right") - 1, 0)]


# ============================================================ poses and lengths
def linear_at_largest_scale(track: PoseTrack, node: int | None) -> np.ndarray:
    """Linear part of a node's world matrix, taken where the node is scaled up most.

    It turns node-local vectors into world lengths (the rotation it contains does
    not change a length). One fixed sample is used for the whole clip, because a
    parent that changes its own scale must not look like motion of its child.
    """
    if node is None:
        return np.eye(3)
    linear = finite(track.world[:, node, :3, :3], "a world matrix")
    return linear[int(np.argmax(np.einsum("tij,tij->t", linear, linear)))]


def rotation_part(linear: np.ndarray) -> np.ndarray:
    """Nearest orthogonal matrices of (..., 3, 3): the rotation without scale. A mirrored node keeps its reflection."""
    u, _, vt = np.linalg.svd(finite(linear, "a world matrix"))
    return u @ vt


def mesh_lengths(ctx: AuditContext, track: PoseTrack, node: int, some: np.ndarray | None = None) -> np.ndarray:
    """Matrix (3,3) that turns displacements inside a node's mesh into world lengths.

    glTF ignores the node transform of a skinned mesh, and the interface does not
    expose the bind matrices. There the scale is measured: the usual (median) ratio
    of the lengths of edges after and before skinning, where it is largest. An edge
    inside one joint keeps its length however far the joints move apart, as lips do
    when a jaw opens. ``some``: the vertices in question; wings may be larger than
    the eyes of the same mesh.
    """
    geometry = ctx.geometry(node)
    if geometry.joints is None:
        return linear_at_largest_scale(track, node)
    some = some_vertices(ctx, node) if some is None or len(some) < 3 else some
    held = np.isin(geometry.triangles, some)
    corners = geometry.triangles[held.all(axis=1) if held.all(axis=1).any() else held.any(axis=1)]
    pairs = np.unique(np.sort(corners[:, [[0, 1], [1, 2], [2, 0]]].reshape(-1, 2), axis=1), axis=0)
    if not len(pairs):                                 # points without surface
        pairs = np.stack([some[:-1], some[1:]], axis=1)
    pairs = pairs[np.unique(np.linspace(0, len(pairs) - 1, 300).astype(int))]
    used, ends = np.unique(pairs, return_inverse=True)
    ends = ends.reshape(-1, 2)
    after, before = (np.linalg.norm(np.diff(finite(track.surface_points(node, used, None, space), "a skinned vertex")[:, ends], axis=2)[:, :, 0],
                                    axis=2) for space in ("world", "mesh"))
    known = before.min(axis=0) > 0
    return np.eye(3) * (float(np.median(after[:, known] / before[:, known], axis=1).max()) or 1.0 if known.any() else 1.0)


def around(ctx: AuditContext, node: int, vertices: np.ndarray) -> np.ndarray:
    """All vertices of the triangles that touch one of these."""
    triangles = ctx.geometry(node).triangles
    return np.unique(triangles[np.isin(triangles, vertices).any(axis=1)])


def some_vertices(ctx: AuditContext, node: int, count: int = 200) -> np.ndarray:
    """Up to ``count`` vertices spread evenly over the mesh of a node, enough to know where it is and how it is turned."""
    return np.unique(np.linspace(0, len(ctx.geometry(node).positions) - 1, count).astype(int))


def require_local(ctx: AuditContext, track: PoseTrack, node: int, *arrays: np.ndarray) -> None:
    """Raise ``Blocked`` unless these local curves of a node are finite.

    A defect of an ancestor poisons the world pose of everything below it, but
    not the local curves. Checks that only compare local curves stay possible.
    """
    if all(np.isfinite(a).all() for a in arrays):
        return
    ctx.require_pose(track, [node])
    raise Blocked(f"the animation of {ctx.scene.nodes[node].name} contains values that are not finite",
                  evidence={"node": ctx.scene.nodes[node].path})


def ignored_nodes(ctx: AuditContext, selectors: Sequence[NodeSelector], check: str) -> set[int]:
    """Nodes a check must leave out. A selector without a match is reported, because it does not ignore anything."""
    out: set[int] = set()
    for selector in selectors:
        try:
            out.update(ctx.select(selector))
        except Blocked as exc:
            ctx.recorder.observe(kind="ignore_without_effect", clip=MODEL_SCOPE, component=MODEL_SCOPE,
                                 detail=f"{check}: {exc}, so nothing is ignored")
    return out


def without_ignored(ctx: AuditContext, nodes: set[int], ignored: set[int]) -> set[int]:
    """``nodes`` without the ignored ones. Raises ``Blocked`` if nothing is left of something: that is no result."""
    left = nodes - ignored
    if nodes and not left:
        raise Blocked(f"the configuration ignores all {len(nodes)} nodes that could be examined",
                      evidence={"ignored_nodes": names(ctx, sorted(nodes)), "nodes_examined": 0})
    return left


def told_ignored(nodes: set[int], left: set[int]) -> str:
    count = len(nodes) - len(left)
    return f"; {count} {'nodes are' if count > 1 else 'node is'} ignored by the configuration" if count else ""


def told_not_shown(everywhere: set[int], examined: set[int]) -> list[str]:
    """The sentence for the limitations about animated nodes that are left out because nobody sees them."""
    count = len(everywhere) - len(examined)
    return [f"{count} animated {'nodes are' if count > 1 else 'node is'} not shown, and not examined."] if count else []


def by_component(ctx: AuditContext, nodes: Iterable[int]) -> dict[str, list[int]]:
    """Nodes grouped by the component they belong to, in file order."""
    groups: dict[str, list[int]] = {}
    for node in sorted(set(nodes)):
        groups.setdefault(ctx.component_of(node), []).append(node)
    return groups


def names(ctx: AuditContext, nodes: Iterable[int], limit: int = 20) -> list[str]:
    return [ctx.scene.nodes[n].name for n in list(nodes)[:limit]]


# ==================================================================== records
def judge(ctx: AuditContext, failed: bool, code: str, **fields: Any) -> Record:
    """A finding with ``code`` when ``failed``, otherwise a PASS record with the same numbers that answers the same question."""
    if failed:
        return ctx.recorder.add(code=code, **fields)
    fields.pop("interval_s", None)
    return ctx.recorder.ok(answers=(question_of(code),), **fields)


def moment(times: np.ndarray, first: int, second: int) -> str:
    """"between 0.5 s and 0.8 s"; in a loop the second sample may be one of the next round."""
    return f"between {times[first]:.3f} s and {times[second]:.3f} s" + (" across the loop seam" if times[second] < times[first] else "")


def fmt(value: float, digits: int = 3) -> str:
    """A number for a sentence: short, without exponent for ordinary sizes, and without the noise of rounding."""
    if abs(value) < ROUNDING_ABS:
        return "0"
    return f"{value:.{digits}g}" if abs(value) < 1000 else f"{value:.0f}"


def at(ctx: AuditContext, time_s: float) -> str:
    """"at 0.533 s (frame 16)" for messages."""
    return f"at {time_s:.3f} s (frame {ctx.recorder.frame_of(time_s)[0]})"


def listing(items: Sequence[str], limit: int = 6) -> str:
    """The first names of a list and how many more there are."""
    return ", ".join(items[:limit]) + (f" and {len(items) - limit} more" if len(items) > limit else "")

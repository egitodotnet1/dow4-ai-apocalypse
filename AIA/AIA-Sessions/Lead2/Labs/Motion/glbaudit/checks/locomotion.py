"""D. Feet, ground and root: does the model stand, step and travel as configured?

Feet are judged against the ground. In a clip that walks on the spot the ground
moves: planted feet slide back with the treadmill, so their position is taken
relative to it. Without a configured treadmill speed the median speed of all
planted feet is used, which cannot reveal an error all feet have in common.

If the game turns the model on the spot, the ground turns the other way as well.

A foot is a set of landmarks. While it rolls from heel to toe each landmark only
has to stay put as long as it touches the ground itself, so rolling is no slide.
Where planted phases are detected, a foot is already "touching" while it comes
down and still while it rises. That movement belongs to the step, see ``standing``.
A foot that never rises above ``near`` between two contacts has not been lifted. It
made no step but glided, so all of that is one stance. The other way round, feet of
people pass low over the ground in the middle of a swing. There they are much faster
than the model, which no foot is that stands or is dragged along, see ``passes_by``.

A loop has no beginning. A stance that is cut in two where the clip starts again is
one stance, and it does not matter in which half a foot slides, or whether it jumps
where the two halves meet.

A foot that is scaled to nothing is switched off. It neither stands nor steps then.
"""
from __future__ import annotations

import contextlib
from dataclasses import dataclass, replace
from typing import Any, Callable, NamedTuple

import numpy as np

from ..config import ClipSelection, FootSpec, GaitItem, LocomotionSpec
from ..engine import ROOT_ITEM, AuditContext, Blocked
from ..interfaces import PoseTrack
from ..mathx import angle_between_deg, transform_points
from .turn_swing import Pivot
from .common import (ROUNDING_ABS, as_last_seen, at, carriers, clips_to_run, clock_error, exceeding, exceeds, finite, first_peak, fmt, interval_around,
                     is_loop, judge, largest_range, listing, moment, ratio, reference_sample, rotation_part, rounding, runs, shown,
                     told_end, told_pair, violation)

CHECK = "locomotion"
#: Shortest contact that counts as a planted phase.
MIN_PLANTED_S = 0.1
#: A clip that is meant to walk but lasts no longer than this is not blamed for showing no step.
MIN_STEP_S = 0.5
#: A landmark can only be the anchor of a foot if it touches at least this long compared with the longest one.
ANCHOR_SHARE = 0.5
#: A landmark stands while its height changes by at most this many contact heights per second. One that comes down or lifts off
#: passes through the contact height much faster. (A height would be a bad yardstick: ground need not be equally high everywhere.)
RESTING_SPEED = 3.0
#: More than this many times as fast as the model a foot only gets on in the middle of a swing. One that is dragged along is as fast as the model.
PASSING = 2.0
#: A root that gets more than this many times ``max_root_deviation`` away travels, whatever the configuration calls it. What is less may be a sway.
TRAVELS = 5.0
#: Keys at even steps of up to this many seconds were baked by a program, not set by hand, and steps are even that differ by no more than this share.
BAKED_STEP, EVEN = 0.1, 0.02


def run(ctx: AuditContext) -> None:
    stepping: dict[str, bool] = {}
    for item in ctx.config.checks.locomotion:
        for clip in clips_to_run(ctx, item.clips):
            _run_feet(ctx, item, clip, stepping)
    for clip in clips_to_run(ctx, ClipSelection()):
        _run_root(ctx, clip, stepping.get(clip))


def travel_direction(ctx: AuditContext, clip: str) -> np.ndarray:
    """Horizontal unit vector in which a clip travels, or would travel."""
    spec, up = ctx.clip_spec(clip).locomotion, np.asarray(ctx.config.model.up)
    wanted = np.asarray(spec.direction if spec and spec.direction else ctx.config.model.forward)
    flat = wanted - up * float(wanted @ up)
    if np.linalg.norm(flat) < 1e-6:
        raise Blocked("the direction of travel is vertical", evidence={"direction": wanted, "up": up})
    return flat / np.linalg.norm(flat)


# ===================================================================== sways
class Sway(NamedTuple):
    """How far something gets from one end of its way to the other, and the two samples between which that is told."""

    value: float
    worst: int                         # the end that is talked about
    other: int                         # the one it is compared with
    away: np.ndarray                   # (T,) how far every sample is from that other end


def distance(a: np.ndarray, b: np.ndarray) -> np.ndarray:
    return np.linalg.norm(a - b, axis=-1)


def sway(path: np.ndarray, clock: np.ndarray, limit: float, slack: float = 0.0, rows: np.ndarray | None = None,
         apart: Callable[[np.ndarray, np.ndarray], np.ndarray] = distance) -> Sway:
    """The largest distance between two samples of a path (T,D), or between two of these ``rows``. ``apart`` measures it, in length or in degrees.

    Often many pairs are equally far apart, see ``told_pair``. If they break the limit only those count that do, or a hair would lead whoever
    reads the finding to a moment at which nothing is wrong."""
    rows = np.arange(len(path)) if rows is None else rows
    seen = path[rows]
    extent = largest_range(seen[:, None])
    value = float(apart(seen[extent.first], seen[extent.second]))
    broken = exceeds(value, limit, slack)

    def away(some: np.ndarray) -> np.ndarray:
        between = apart(seen[some, None], seen[None])
        return np.where(exceeding(between, limit, slack), between, 0.0) if broken else between
    extent = told_pair(extent._replace(value=value), clock[rows], away)
    worst = told_end(extent, *(float(apart(seen[i], seen[0])) for i in (extent.first, extent.second)))
    other = int(rows[extent.first + extent.second - worst])
    return Sway(value, int(rows[worst]), other, apart(path, path[other]))


# ===================================================================== turns
def turned(up: np.ndarray, vectors: np.ndarray, degrees: np.ndarray | float) -> np.ndarray:
    """Vectors (...,3) turned counter-clockwise about ``up``, each by its own angle (...)."""
    angle = np.radians(degrees)[..., None]
    return vectors * np.cos(angle) + np.cross(up, vectors) * np.sin(angle) + up * (vectors @ up)[..., None] * (1.0 - np.cos(angle))


def movement(up: np.ndarray, centre: np.ndarray, yaw: float, shift: np.ndarray) -> np.ndarray:
    """Matrix (4,4) of a turn by ``yaw`` degrees about the up direction, which leaves ``centre`` where it is, and of a shift after that."""
    out = np.eye(4)
    out[:3, :3] = turned(up, np.eye(3), yaw).T
    out[:3, 3] = centre + shift - out[:3, :3] @ centre
    return out


class Heading(NamedTuple):
    """How the root is turned in every sample, compared with the first one."""

    yaw: np.ndarray                    # (T,) deg, counter-clockwise seen from above, without a jump at 180
    upright: np.ndarray                # (T,3) its up direction as seen from its heading: a lean stays the same lean while it turns
    seen: np.ndarray                   # (T,) the sample whose pose counts: while the root is hidden the one in which it was seen last


def heading(ctx: AuditContext, track: PoseTrack, root: int) -> Heading:
    linear = finite(track.world[:, root, :3, :3], "the root rotation")
    there = shown(ctx, track, root) & (np.linalg.svd(linear, compute_uv=False)[:, 2] > 1e-9)          # pressed flat it faces nowhere
    if not there.any():
        raise Blocked(f"{ctx.scene.nodes[root].name} is scaled to nothing during the whole clip", evidence={"root": ctx.scene.nodes[root].path})
    seen, up, forward = as_last_seen(there), np.asarray(ctx.config.model.up), np.asarray(ctx.config.model.forward)
    turn = rotation_part(linear[seen])
    turn = turn @ turn[0].T
    facing = turn @ forward
    yaw = np.degrees(np.unwrap(np.arctan2(np.cross(forward, facing) @ up, facing @ forward)))
    return Heading(yaw, turned(up, turn @ up, -yaw), seen)


# ========================================================================= feet
def near(item: GaitItem) -> float:
    """A foot that never rises above this height has not been lifted."""
    return max(item.contact_height, item.max_float)


class Stance(NamedTuple):
    """One planted phase, with its samples in the order in which they are played: where a loop cuts a stance in two, the
    beginning of the clip follows its end."""

    rows: np.ndarray
    clock: np.ndarray                  # (R,) times that go on after the loop seam
    cut: bool                          # nobody sees where it begins or where it ends, so nobody knows how long it is
    reach: float                       # up to this height a landmark touches the ground
    early: float = 0.0                 # s by which it begins before its first sample
    late: float = 0.0                  # s by which it ends after its last one

    @property
    def again(self) -> np.ndarray:
        """(R,) True for the samples of the next round."""
        return np.cumsum(np.append(0, np.diff(self.rows) < 0)) > 0

    @property
    def seam(self) -> int:
        """The entry with which the next round begins, 0 if the stance does not reach it. It is the same moment as the entry before it."""
        return int(np.argmax(self.again))

    @property
    def endless(self) -> bool:
        """The foot stands all the time. Then the last entry is the first sample of the next round."""
        return len(self.rows) > 1 and self.rows[0] == self.rows[-1]

    @property
    def duration(self) -> float:
        """How long it stands. It touches down and lifts off somewhere between two samples. Counted from sample to sample the time would
        depend on the keys of other parts."""
        return float(self.clock[-1] - self.clock[0]) + (0.0 if self.endless else self.early + self.late)

    def part(self, times: np.ndarray, entry: int) -> tuple[float, float]:
        """When the part on the same side of the loop seam as this entry begins and ends, as the clock of the clip shows it."""
        rows = self.rows[:-1] if self.endless else self.rows[self.again == self.again[entry]]
        return float(times[rows[0]]), float(times[rows[-1]])


@dataclass(frozen=True)
class Foot:
    name: str
    labels: tuple[str, ...]            # heel, toe, extra 1 ...
    position: np.ndarray               # (T,L,3) horizontal part of the landmark positions
    height: np.ndarray                 # (T,L) above ground
    planted: list[Stance]
    declared: bool
    there: np.ndarray                  # (T,) False while it is hidden
    slack: float                       # how exactly its lengths are known, see ``rounding``
    remarks: tuple[str, ...]           # what has to be said with everything that is said about it
    passing: tuple[Stance, ...] = ()   # what looked like a planted phase, but belongs to a swing
    turning_pass: bool = False

    @property
    def clearance(self) -> np.ndarray:
        return self.height.min(axis=1)

    @property
    def raised(self) -> bool:
        """An empty list of planted intervals: in this clip it is not meant to stand."""
        return self.declared and not self.planted

    @property
    def seen(self) -> np.ndarray:
        """Indices of the samples in which it is there."""
        return np.flatnonzero(self.there)

    def rises_above(self, height: float) -> bool:
        return exceeds(float(self.clearance[self.there].max()), height, self.slack)


@dataclass(frozen=True)
class Ground:
    """How the ground moves below the model, and how well that is known."""

    up: np.ndarray
    along: np.ndarray                  # direction in which the game moves the model
    speed: float = 0.0
    turn: float = 0.0                  # deg/s by which the game turns the model
    centre: np.ndarray | None = None   # around this point
    source: str = "at rest"            # or "configured", "estimated"
    planted_phases: int = 0
    feet: tuple[str, ...] = ()         # those from which the speed was estimated

    @property
    def velocity(self) -> np.ndarray:
        return -self.along * self.speed

    def under(self, position: np.ndarray, times: np.ndarray) -> np.ndarray:
        """A path (T,L,3) as somebody sees it who stands on the ground, that is, where the game moves the model."""
        if not self.turn:
            return position + self.along * (self.speed * times)[:, None, None]
        angle, rate = self.turn * times, np.radians(self.turn)
        ahead, aside = np.sin(rate * times) / rate, (1.0 - np.cos(rate * times)) / rate               # it walks on a circle
        travel = self.speed * (ahead[:, None] * self.along + aside[:, None] * np.cross(self.up, self.along))
        return self.centre + turned(self.up, position - self.centre, angle[:, None]) + travel[:, None]


class Slide(NamedTuple):
    """Movement of one landmark over the ground during one planted phase. All places are entries of the stance."""

    value: float
    contact_s: float
    path: np.ndarray                   # (R,3)
    touching: np.ndarray
    counted: np.ndarray                # those of them that were judged
    whole: float                       # the same for the whole contact, landing and lifting off included

    def jump_at_the_seam(self, stance: Stance) -> float:
        """How far it is from the last place before the loop seam to the first one after it, which both are the same moment."""
        after = stance.seam
        return float(np.linalg.norm(self.path[after] - self.path[after - 1])) if after and np.isin([after - 1, after], self.counted).all() else 0.0


def _run_feet(ctx: AuditContext, item: GaitItem, clip: str, stepping: dict[str, bool]) -> None:
    feet: dict[str, Foot] = {}
    for spec in item.feet:
        with ctx.attempt(check=CHECK, item=item.name, clip=clip, component=spec.component):
            feet[spec.component] = _gather(ctx, item, clip, spec)
    if not feet:
        return
    track = ctx.track(clip)
    ground: Ground | None = None
    for name in list(feet):
        with ctx.attempt(check=CHECK, item=item.name, clip=clip, component=name):
            if ground is None:
                ground, feet = _on_the_ground(ctx, item, clip, track, feet)
            _judge_slide(ctx, item, clip, track, feet[name], ground)
        with ctx.attempt(check=CHECK, item=item.name, clip=clip, component=name):
            _judge_height(ctx, item, clip, track, feet[name])
            _observe_footfalls(ctx, clip, feet[name])
            stepping[clip] = stepping.get(clip, False) or steps(item, feet[name])
    # Where no foot is meant to stand, as in a clip for flying, nobody misses a support.
    if item.require_support and any(item.planted.get(clip, {}).get(f.component) != [] for f in item.feet if f.component not in ctx.absent):
        with ctx.attempt(check=CHECK, item=item.name, clip=clip, component=item.name, related=list(feet)):
            _judge_support(ctx, item, clip, track, feet)
    travel = ctx.clip_spec(clip).locomotion
    if travel and travel.mode in ("stationary", "in_place"):
        with ctx.attempt(check=CHECK, item=item.name, clip=clip, component=item.name, related=list(feet)):
            _judge_steps(ctx, item, clip, travel.mode, track, feet, ground)
    if travel and travel.mode in ("in_place", "forward"):
        for left, right in zip(item.feet[::2], item.feet[1::2]):
            if left.component in feet and right.component in feet:
                with ctx.attempt(check=CHECK, item=item.name, clip=clip, component=left.component,
                                 related=(right.component,)):
                    _judge_symmetry(ctx, item, clip, track, feet[left.component], feet[right.component])


def _gather(ctx: AuditContext, item: GaitItem, clip: str, spec: FootSpec) -> Foot:
    ctx.component(spec.component)
    track, up = ctx.track(clip), np.asarray(ctx.config.model.up)
    marks = [("heel", spec.heel), ("toe", spec.toe)] + [(f"extra {i + 1}", m) for i, m in enumerate(spec.extra)]
    for label, mark in marks:                          # such a point never moves, so the foot would seem to stand all the time
        node = ctx.scene.nodes[ctx.select_one(mark.node)]
        if node.skin is not None and mark.vertex is None and mark.vertices is None:
            raise Blocked(f"the {label} is a point of {node.name}, which is a skinned mesh. It is drawn where its joints are, not where this "
                          "node is. Use mesh vertices or a joint", evidence={"landmark": label, "node": node.path})
    points = finite(np.stack([ctx.landmark(track, m) for _, m in marks], axis=1), "a ground contact point")
    height = points @ up - ctx.config.model.ground_height
    there = np.logical_and.reduce([shown(ctx, track, ctx.select_one(m.node), None if m.vertex is None and m.vertices is None else
                                         np.array([m.vertex] if m.vertices is None else m.vertices)) for _, m in marks])
    if not there.any():
        raise Blocked(f"{spec.component} is hidden during the whole clip (scaled to nothing), so nobody can see what it does on the ground",
                      evidence={"nodes": sorted({ctx.scene.nodes[ctx.select_one(m.node)].path for _, m in marks})})
    hidden = int(np.count_nonzero(~there))
    remarks = [f"In {hidden} of {len(there)} samples {spec.component} is scaled to nothing. They were left out."] if hidden else []
    times, loop, slack = track.grid.times, is_loop(ctx, clip), rounding(points)
    declared = item.planted.get(clip, {}).get(spec.component)
    if declared is None:
        planted = planted_phases(times, height.min(axis=1), there, item, loop, slack)
    else:
        planted = declared_phases(times, declared, there, loop, near(item))
        late = max((end for _, end in declared), default=0.0)
        if not loop and late > times[-1] + 1.0 / track.grid.fps:
            remarks.append(f"A planted interval of {spec.component} ends at {late:g} s, the clip at {times[-1]:g} s. What lies behind is not in "
                           "the file.")
    flat = points - (points @ up)[..., None] * up
    return Foot(spec.component, tuple(n for n, _ in marks), flat, height, planted, declared is not None, there, slack, tuple(remarks))


def stretches(mask: np.ndarray, loop: bool) -> list[np.ndarray]:
    """The samples in which something holds, in pieces, each in the order in which it is played. In a loop the first sample follows the last
    one. What holds all the time comes back to it, because only that shows whether something jumps where the loop starts again."""
    out = [np.arange(a, b + 1) for a, b in runs(mask)]
    if loop and len(mask) > 1 and mask[0] and mask[-1]:
        last = out.pop()
        out.append(np.append(last, out.pop(0) if out else 0))
    return out


def _stance(times: np.ndarray, rows: np.ndarray, known: np.ndarray, loop: bool, reach: float, earlier: np.ndarray, later: np.ndarray) -> Stance:
    """``known``: samples in which it can be seen whether the foot stands. If the one before or after is not, the stance is cut. ``earlier`` and
    ``later``, (T,) each: how long before a sample a stance begins, and how long after one it ends."""
    return Stance(rows, times[rows] + times[-1] * np.cumsum(np.append(0, np.diff(rows) < 0)), any(_open(rows, known, loop)), reach,
                  float(earlier[rows[0]]), float(later[rows[-1]]))


def _open(rows: np.ndarray, known: np.ndarray, loop: bool) -> tuple[bool, bool]:
    """Whether nobody knows what is before, and what is after these samples: the clip ends there, or the foot is hidden."""
    last = len(known) - 1
    before = loop and known[last] if rows[0] == 0 else known[rows[0] - 1]
    after = loop and known[0] if rows[-1] == last else known[rows[-1] + 1]
    return not before, not after


def declared_phases(times: np.ndarray, declared: list[tuple[float, float]], there: np.ndarray, loop: bool, reach: float) -> list[Stance]:
    """The configured intervals as stances, without the samples in which the foot is hidden. What ends behind a loop goes on in the next round."""
    end, spans, error, out = float(times[-1]), sorted(declared), clock_error(times), []
    if loop and len(spans) > 1 and spans[0][0] <= error and spans[-1][1] >= end - error:       # one stance, written down in two parts
        start, stop = spans.pop()
        spans.append((start, max(stop, end + spans.pop(0)[1])))
    for start, stop in spans:
        inside = (times >= start - error) & (times <= stop + error)
        if not inside.any():
            raise Blocked(f"the planted interval {start:g} .. {stop:g} s contains no sample; the clip lasts {end:g} s",
                          evidence={"planted": [start, stop], "duration_s": end})
        earlier, later, last = np.zeros(len(times)), np.zeros(len(times)), min(stop, end)
        earlier[np.argmax(inside)] = max(0.0, float(times[np.argmax(inside)]) - start)
        if loop and stop > end + error:
            last = stop - end
            inside |= times <= last + error
        final = int(np.flatnonzero(times <= last + error)[-1])
        later[final] = max(0.0, last - float(times[final]))
        out += [_stance(times, rows, there | ~inside, loop, reach, earlier, later) for rows in stretches(inside & there, loop)]
    if spans and not out:
        raise Blocked("the foot is hidden (scaled to nothing) in all planted intervals of the configuration", evidence={"planted": spans})
    return out


def overhang(times: np.ndarray, clearance: np.ndarray, there: np.ndarray, low: np.ndarray, limit: float) -> tuple[np.ndarray, np.ndarray]:
    """How much earlier than at its first sample a contact begins, and how much later than at its last one it ends, (T,) each. The
    clearance is drawn straight between samples. Counting samples alone would make a stance of 0.11 s one of 0.1 s or 0.07 s."""
    earlier, later = np.zeros(len(times)), np.zeros(len(times))
    for k in np.flatnonzero(low[1:] != low[:-1]):
        if there[k] and there[k + 1]:
            inner, outer, out = (k + 1, k, earlier) if low[k + 1] else (k, k + 1, later)
            share = (limit - clearance[inner]) / (clearance[outer] - clearance[inner])
            out[inner] = max(0.0, share) * (times[k + 1] - times[k])
    return earlier, later


def planted_phases(times: np.ndarray, clearance: np.ndarray, there: np.ndarray, item: GaitItem, loop: bool, slack: float = 0.0
                   ) -> list[Stance]:
    """Detected stances. A contact lasts at least 0.1 s, or as long as the clip if that is shorter. Contacts between which the foot is not
    lifted are one stance with all that lies between them. So is what lies between a contact and the place where nobody sees any more."""
    low = there & ~exceeding(clearance, item.contact_height, slack)
    earlier, later = overhang(times, clearance, there, low, item.contact_height)
    needed = min(MIN_PLANTED_S, float(times[-1] - times[0])) - 1e-6
    contact = np.zeros(len(times), dtype=bool)
    for rows in stretches(low, loop):
        if _stance(times, rows, there, loop, 0.0, earlier, later).duration >= needed:
            contact[rows] = True
    out = []
    for rows in stretches(there & ~exceeding(clearance, near(item), slack), loop):
        inside = np.flatnonzero(contact[rows])
        if len(inside):
            before, after = _open(rows, there, loop)
            endless = len(rows) > 1 and rows[0] == rows[-1]
            rows = rows[0 if before or endless else inside[0]:len(rows) if after or endless else inside[-1] + 1]
            out.append(_stance(times, rows, there, loop, item.contact_height if low[rows].all() else near(item), earlier, later))
    return out


def unrecognised(item: GaitItem, foot: Foot) -> bool:
    """The foot is low enough not to be called floating, but no planted phase was found. So nobody knows what it does on the ground."""
    return not foot.declared and not foot.planted and not exceeds(float(foot.clearance[foot.there].min()), item.max_float, foot.slack)


def steps(item: GaitItem, foot: Foot) -> bool:
    """Whether a foot is put down and lifted again in this clip."""
    touches = any(not exceeds(float(foot.clearance[s.rows].min()), s.reach, foot.slack) for s in foot.planted)
    return touches and foot.rises_above(near(item))


def _pivot(ctx: AuditContext, clip: str, track: PoseTrack, ground: Ground) -> Pivot | None:
    """Only use deliberate turns. Do not infer a pivot from hip sway or a hidden root."""
    spec = ctx.clip_spec(clip).locomotion
    treadmill = bool(ground.turn and not ground.speed and ground.centre is not None)
    if not spec or not (treadmill or spec.mode == "turning") or ctx.config.model.root is None:
        return None
    root = ctx.select_one(ctx.config.model.root)
    ctx.require_pose(track, [root])
    facing = heading(ctx, track, root)
    if not np.array_equal(facing.seen, np.arange(len(facing.seen))):
        return None
    xyz = finite(track.world[:, root, :3, 3], "the turn centre")
    centre = xyz - (xyz @ ground.up)[:, None] * ground.up
    if np.max(np.linalg.norm(centre - centre[0], axis=1)) > ROUNDING_ABS:
        return None
    if treadmill:
        if float(np.ptp(facing.yaw)) > ROUNDING_ABS:
            return None
        return Pivot(centre[0], ground.turn * track.grid.times, ground.up)
    return Pivot(centre[0], facing.yaw, ground.up)


def _turn_passes(foot: Foot, ground: Ground, lap: np.ndarray | None, pivot: Pivot, item: GaitItem) -> list[bool]:
    """Compute the radial envelope once per foot. A low pass needs a lower contact elsewhere."""
    if len(foot.planted) < 2:
        return [False] * len(foot.planted)
    planted = np.concatenate([s.rows for s in foot.planted])
    clearance = foot.clearance
    floor = max(0., float(clearance[planted].min()))
    touching = planted[clearance[planted] <= floor + foot.slack + ROUNDING_ABS]
    anchors = np.linalg.norm(foot.position[touching] - pivot.centre, axis=2)
    band = np.stack((anchors.min(axis=0), anchors.max(axis=0)))

    def passes(phase):
        if not exceeds(float(clearance[phase.rows].min()), floor, foot.slack):
            return False
        path = over_ground(foot, ground, lap, phase)
        low = np.flatnonzero(foot.height[phase.rows].min(axis=0) <= item.contact_height + foot.slack)
        return bool(len(low)) and all(pivot.passes(path[:, k], band[:, k], phase, PASSING, item.max_slide, foot.slack) for k in low)

    return [passes(phase) for phase in foot.planted]


def _on_the_ground(ctx: AuditContext, item: GaitItem, clip: str, track: PoseTrack, feet: dict[str, Foot]) -> tuple[Ground, dict[str, Foot]]:
    """The ground, and the feet without the detected intervals in which they only pass low over it. A speed of the ground that is estimated from
    the feet is estimated again from those that are left."""
    ground, lap, out = _ground(ctx, item, clip, track, list(feet.values())), None, dict(feet)
    speed = model_speed(ctx, item, clip, track, ground, list(feet.values()))
    pivot = None
    if not speed:
        with contextlib.suppress(Blocked):
            pivot = _pivot(ctx, clip, track, ground)
    if not speed and pivot is None:
        return ground, out
    with contextlib.suppress(Blocked):
        lap = _lap(ctx, track)
    for name, foot in feet.items():
        # What is never lifted makes no swing. It glides, however fast it is.
        if foot.declared or not foot.rises_above(near(item)):
            continue
        swings = (_turn_passes(foot, ground, lap, pivot, item) if pivot is not None
                  else [passes_by(foot, ground, lap, s, speed) for s in foot.planted])
        if any(swings):
            out[name] = replace(foot, planted=[s for s, swing in zip(foot.planted, swings) if not swing], turning_pass=pivot is not None,
                                passing=tuple(s for s, swing in zip(foot.planted, swings) if swing))
            _observe_passing(ctx, item, clip, track.grid.times, out[name], pivot is not None)
    if ground.source == "estimated" and any(foot.passing for foot in out.values()):
        ground = _ground(ctx, item, clip, track, list(out.values()))
    return ground, out


def model_speed(ctx: AuditContext, item: GaitItem, clip: str, track: PoseTrack, ground: Ground, feet: list[Foot]) -> float:
    """How fast the model travels, 0 if it does not: the speed of the treadmill, or the length of the way of its root per second.

    Hips sway in an idle, and a treadmill that is estimated from feet is never quite at rest. That is no travel, or every foot that slips would
    be more than twice as fast and its slip be taken for a step. So a root only counts in a clip that is configured as ``forward``, or if two of
    its places are far apart, see ``TRAVELS``, and nothing counts that gets no farther during the longest stance than a planted foot may slide."""
    speed, spec, up = abs(ground.speed), ctx.clip_spec(clip).locomotion or LocomotionSpec(mode="unspecified"), np.asarray(ctx.config.model.up)
    if ground.source == "at rest" and ctx.config.model.root is not None:
        with contextlib.suppress(Blocked):             # of a root that cannot be read nobody knows how it moves
            root = ctx.select_one(ctx.config.model.root)
            ctx.require_pose(track, [root])
            place = finite(track.world[:, root, :3, 3], "the root position")
            place = place - (place @ up)[:, None] * up
            if spec.mode == "forward" or exceeds(largest_range(place[:, None]).value, TRAVELS * spec.max_root_deviation):
                speed = float(distance(place[1:], place[:-1]).sum()) / max(track.grid.duration, 1e-9)
    longest = max((s.duration for f in feet for s in f.planted), default=0.0)
    return speed if exceeds(speed * longest, item.max_slide) else 0.0


def passes_by(foot: Foot, ground: Ground, lap: np.ndarray | None, stance: Stance, speed: float) -> bool:
    """Whether a foot only passes low over the ground in this interval, as those of people do in the middle of a swing. Then it gets on more than
    twice as fast as the model travels, which is what ``speed`` says. One that slides or is dragged along does not.

    What it jumps at the loop seam is left out, because that takes no time. All the rest counts, on both sides of the seam: a foot that lands just
    before it is still fast there, and stands behind it."""
    lowest, seam = int(np.argmin(foot.height[stance.rows].min(axis=0))), stance.seam
    path = over_ground(foot, ground, lap, stance)[:, lowest]
    way = path[-1] - path[0] - (path[seam] - path[seam - 1] if seam else 0.0)
    twice = PASSING * speed
    return speed > 0 and exceeds(float(np.linalg.norm(way)), twice * float(np.ptp(stance.clock)), foot.slack + twice * clock_error(stance.clock))


def _observe_passing(ctx: AuditContext, item: GaitItem, clip: str, times: np.ndarray, foot: Foot, turn: bool = False) -> None:
    rows, count = np.concatenate([s.rows for s in foot.passing]), len(foot.passing)
    lowest = int(rows[first_peak(-foot.clearance[rows])])
    ctx.recorder.observe(
        kind="passes_low", clip=clip, component=foot.name, units=ctx.config.model.length_unit, value=float(foot.clearance[lowest]),
        time_s=float(times[lowest]), detail=(
            f"passes low over the ground in the middle of a step, {f'{count} times, first ' if count > 1 else ''}"
            f"{moment(times, *foot.passing[0].rows[[0, -1]])}: below {item.contact_height:g} {ctx.config.model.length_unit} it gets on more than "
            f"{PASSING:g} times as fast as the model {'at the same turn radius' if turn else 'there'}, so that is no planted phase; value = smallest clearance"))


def _ground(ctx: AuditContext, item: GaitItem, clip: str, track: PoseTrack, feet: list[Foot]) -> Ground:
    spec, up = ctx.clip_spec(clip).locomotion, np.asarray(ctx.config.model.up)
    phases = sum(len(f.planted) for f in feet)
    along = travel_direction(ctx, clip) if spec and spec.mode == "in_place" else np.zeros(3)
    if spec is None or spec.mode != "in_place":
        return Ground(up, along, planted_phases=phases)
    if spec.treadmill_yaw_deg_per_s:
        assert ctx.config.model.root is not None and spec.treadmill_speed is not None       # config validation: this key needs both
        root = ctx.select_one(ctx.config.model.root)
        ctx.require_pose(track, [root])
        there = shown(ctx, track, root)
        place = track.world[there if there.any() else slice(None), root, :3, 3]
        place = place - (place @ up)[:, None] * up
        ends = largest_range(place[:, None])           # hips sway; the first sample would be another centre for every start of the loop
        return Ground(up, along, spec.treadmill_speed, spec.treadmill_yaw_deg_per_s, (place[ends.first] + place[ends.second]) / 2.0,
                      "configured", phases)
    if spec.treadmill_speed is not None:
        return Ground(up, along, spec.treadmill_speed, source="configured", planted_phases=phases)
    speeds = [np.zeros(0)]
    for foot in feet:
        for stance in foot.planted:
            rows = stance.rows[np.isin(stance.rows, track.grid.uniform)]
            low = ~exceeding(foot.height[rows], near(item) if foot.declared else item.contact_height, foot.slack)
            velocity = np.diff(foot.position[rows] @ along, axis=0) * track.grid.fps
            speeds.append(-velocity[low[:-1] & low[1:] & (np.diff(rows) > 0)[:, None]])
    known = np.concatenate(speeds)
    return Ground(up, along, float(np.median(known)) if len(known) else 0.0, source="estimated", planted_phases=phases,
                  feet=tuple(f.name for f in feet if f.planted))


def _lap(ctx: AuditContext, track: PoseTrack) -> np.ndarray | None:
    """Where the next round of a loop begins: matrix (4,4) of the horizontal movement and the turn of the root from the first sample to the
    last. Without a configured root nothing is known to move."""
    if ctx.config.model.root is None:
        return None
    root, up = ctx.select_one(ctx.config.model.root), np.asarray(ctx.config.model.up)
    ctx.require_pose(track, [root])
    begin, end = track.world[0, root, :3, 3], track.world[-1, root, :3, 3]
    return movement(up, begin, float(heading(ctx, track, root).yaw[-1]), end - begin - up * float((end - begin) @ up))


def standing(item: GaitItem, clock: np.ndarray, height: np.ndarray, touching: np.ndarray, slack: float = 0.0) -> np.ndarray:
    """The entries of a detected stance in which a landmark stands: those in which it touches, without landing and lifting off.

    While it comes down or rises, its height changes quickly from one sample to the next. Everything from the first to the last place where
    it does not counts, so a foot that hovers from one place to the next in between does slide."""
    step, both = np.diff(clock), touching[:-1] & touching[1:]
    slow = both & (np.abs(np.diff(height)) <= item.contact_height * (RESTING_SPEED * step + 1e-4) + slack + ROUNDING_ABS)
    here = slow & (step > 1e-4)
    rests = np.append(here, False) | np.append(False, here)
    for k in np.flatnonzero(both & (step <= 1e-4)):    # the same moment, as at the loop seam: that tells no speed, but if one of them rests both do
        rests[k:k + 2] = rests[k:k + 2].any()
    if not rests.any():                                # it only taps the ground
        rests = touching & (height <= height[touching].min() + slack + ROUNDING_ABS)
    first, last = np.flatnonzero(rests)[[0, -1]]
    inside = np.flatnonzero(touching)
    return inside[(inside >= first) & (inside <= last)]


def over_ground(foot: Foot, ground: Ground, lap: np.ndarray | None, stance: Stance) -> np.ndarray:
    """Path (R,L,3) of all landmarks over the ground during one stance. After the loop seam it goes on where the next round begins: ``lap``
    takes the model there, and the ground has gone on. A foot that jumps at the seam slides."""
    path = foot.position[stance.rows]
    if lap is not None:
        path = np.where(stance.again[:, None, None], transform_points(lap, path), path)
    return ground.under(path, stance.clock)


def slides(item: GaitItem, foot: Foot, ground: Ground, lap: np.ndarray | None, stance: Stance) -> dict[str, Slide]:
    """Slide of every landmark that takes part in one planted phase."""
    paths, height = over_ground(foot, ground, lap, stance), foot.height[stance.rows]
    low, across = ~exceeding(height, stance.reach, foot.slack), lambda path: largest_range(path[:, None]).value
    out: dict[str, Slide] = {}
    for k, label in enumerate(foot.labels):
        path, touching = paths[:, k], np.flatnonzero(low[:, k])
        contact = float(stance.clock[touching[-1]] - stance.clock[touching[0]]) if len(touching) else 0.0
        if not len(touching):
            if low.any() or not foot.declared:
                continue                               # in the air while the foot stands on another landmark, like a raised heel
            touching = np.arange(len(stance.rows))     # it should be planted but hovers; judge its path all the same
        # A foot that is never lifted in a loop neither lands nor lifts off, and what it does must not depend on where the loop is cut.
        counted = touching if foot.declared or stance.endless else standing(item, stance.clock, height[:, k], low[:, k], foot.slack)
        out[label] = Slide(across(path[counted]), contact, path, touching, counted, across(path[touching]))
    return out


class Told(NamedTuple):
    """The two moments of a slide, as samples of the clip."""

    worst: int
    other: int                         # the one it is compared with
    first: int                         # the same two in the order in which they are played
    second: int
    arrives: bool                      # ``worst`` is the clip end, and it takes the jump at the seam to get that far
    interval_s: tuple[float, float] | None               # around ``worst``, as long as the landmark is too far from where it was at ``other``

    def when(self, times: np.ndarray) -> str:
        return moment(times, self.first, self.second) + (", where the loop starts again" if self.arrives else "")


class Case(NamedTuple):
    """What one planted phase shows: which landmark is talked about, and which one the foot stands on."""

    label: str
    anchor: str
    marks: dict[str, Slide]
    phase: Stance

    @property
    def slide(self) -> Slide:
        return self.marks[self.label]

    def beside_the_anchor(self) -> float:
        """How far the landmark moves while the anchor touches the ground as well."""
        both = np.intersect1d(self.slide.counted, self.marks[self.anchor].touching)
        return largest_range(self.slide.path[both][:, None]).value

    def told(self, times: np.ndarray, limit: float, slack: float) -> Told:
        """Between which two samples it slides. The clip end and the first sample of the next round are one moment. If it takes the jump there to
        get that far, that is told with the clip end."""
        path, counted, rows, again, seam = self.slide.path, self.slide.counted, self.phase.rows, self.phase.again, self.phase.seam
        way = sway(path, self.phase.clock, limit, slack, counted)
        worst, other = way.worst, way.other
        arrives = other < worst == seam
        if arrives:
            worst, other = seam - 1, other if other < seam - 1 else seam
        far, beside = np.zeros(len(times), dtype=bool), counted[again[counted] == again[worst]]
        far[rows[beside]] = exceeding(distance(path[beside], path[other]), limit, slack)
        far[rows[worst]] = True
        return Told(int(rows[worst]), int(rows[other]), *rows[sorted((worst, other))].tolist(), arrives and other < seam,
                    interval_around(times, far, int(rows[worst])))


def largest(cases: list[Case]) -> Case:
    """The case with the largest slide, of equally large ones the first."""
    return cases[first_peak(np.array([case.slide.value for case in cases]))]


def _judge_slide(ctx: AuditContext, item: GaitItem, clip: str, track: PoseTrack, foot: Foot, ground: Ground) -> None:
    times, unit = track.grid.times, ctx.config.model.length_unit
    if not foot.planted:
        clearance = foot.clearance[foot.there]
        lowest = int(foot.seen[first_peak(-clearance, exceeding(clearance, item.max_float, foot.slack))])
        height = float(foot.clearance[lowest])
        ctx.recorder.observe(kind="never_planted", clip=clip, component=foot.name, units=unit, value=height,
                             detail="no planted phase, so sliding could not be judged; value = smallest clearance")
        if unrecognised(item, foot):                   # otherwise it was configured, or is called floating
            _report_never_planted(ctx, item, clip, times, foot, lowest, height)
        return
    lap = _lap(ctx, track) if any(s.again.any() for s in foot.planted) else None
    found: dict[str, list[Case]] = {}
    calm: list[Case] = []
    landings: list[tuple[float, str, Stance]] = []     # movements that belong to landing or lifting off
    curve = np.zeros(len(times))
    table = []
    for phase in foot.planted:
        marks = slides(item, foot, ground, lap, phase)
        longest = max(s.contact_s for s in marks.values())
        steady = {n: s for n, s in marks.items() if s.contact_s >= ANCHOR_SHARE * longest - ROUNDING_ABS}
        anchor = min(steady, key=lambda n: steady[n].value)
        others = {n: s for n, s in marks.items() if n not in ("heel", anchor)}
        widest = max(others, key=lambda n: others[n].value, default=None)
        case, code = Case(anchor, anchor, marks, phase), None
        if exceeds(marks[anchor].value, item.max_slide, foot.slack):
            code = "FOOT_SLIDING"
        elif "heel" in marks and exceeds(marks["heel"].value, item.max_heel_drift, foot.slack):
            code, case = "FOOT_HEEL_DRIFT", case._replace(label="heel")
        elif widest and exceeds(marks[widest].value, item.max_slide, foot.slack):
            code, case = "FOOT_SLIDING", case._replace(label=widest)
        (found.setdefault(code, []) if code else calm).append(case)
        if not code and exceeds(marks[anchor].whole, item.max_slide, foot.slack):
            landings.append((marks[anchor].whole, anchor, phase))
        counted = marks[anchor].counted[::-1]          # backwards: of a sample that occurs in two rounds the first one is drawn
        curve[phase.rows[counted]] = np.linalg.norm(marks[anchor].path[counted] - marks[anchor].path[counted[-1]], axis=1)
        table.append({"start_s": phase.part(times, 0)[0], "end_s": phase.part(times, -1)[1], "anchor": anchor,
                      **({"across_loop_seam": True} if phase.again.any() and not phase.endless else {}),
                      "slide": {n: s.value for n, s in marks.items()},
                      **({} if foot.declared else {"with_landing_and_lift_off": {n: s.whole for n, s in marks.items()}})})
    ctx.recorder.add_series(family=CHECK, item=item.name, clip=clip, component=foot.name, name="slide while planted",
                            times=times[foot.there], values=curve[foot.there], units=unit, limit_high=item.max_slide)
    ctx.recorder.measure("feet", {
        "item": item.name, "clip": clip, "component": foot.name, "planted": table,
        "planted_source": "configured" if foot.declared else "detected", "planted_s": planted_time(foot),
        "ground_speed": ground.speed, "ground_speed_source": ground.source,
        **({"ground_turn_deg_per_s": -ground.turn} if ground.turn else {})})
    if landings:
        way, mark, phase = landings[first_peak(np.array([way for way, _, _ in landings]))]
        ctx.recorder.observe(
            kind="moves_while_stepping", clip=clip, component=foot.name, units=unit, value=way, time_s=float(phase.clock[0]),
            detail=f"including landing and lifting off below {phase.reach:g} {unit} its {mark} moves more than the "
                   f"{item.max_slide:g} {unit} allowed for a planted foot; that belongs to the step and is not judged")
    for code, case in ((code, largest(cases)) for code, cases in found.items()):
        label, slide = case.label, case.slide
        others = ", ".join(f"{n} {fmt(s.value)}" for n, s in case.marks.items() if n != label)
        moves, more, pivot = f"{fmt(slide.value)} {unit} over the ground", "", False
        limit = item.max_heel_drift if code == "FOOT_HEEL_DRIFT" else item.max_slide
        if code == "FOOT_HEEL_DRIFT":
            story = f"the heel of {foot.name} drifts {fmt(slide.value)} {unit} while the foot is planted"
        elif label == case.anchor:
            story = f"{foot.name} slides {moves} while planted"
        elif pivot := exceeds(case.beside_the_anchor(), item.max_slide, foot.slack):
            story = f"the {label} of {foot.name} swings {moves} around its planted anchor"
        else:
            story = f"the {label} of {foot.name} slips {moves}"
            more = f". While its {case.anchor} is on the ground too it moves by {fmt(case.beside_the_anchor())} {unit} at most"
        told = case.told(times, limit, foot.slack)
        _slide_record(ctx, item, clip, times, foot, ground, code, case, told, pivot,
                      f"{story} {told.when(times)}, allowed are {limit:g} {unit}"
                      + (f" (other landmarks: {others} {unit})" if others else "") + more)
    if not found:
        case, phases = largest(calm), f"all {len(foot.planted)} planted phases" if len(foot.planted) > 1 else "its planted phase"
        _slide_record(ctx, item, clip, times, foot, ground, None, case, case.told(times, item.max_slide, foot.slack), False,
                      f"{foot.name} stays put in {phases}; the largest slide of its anchor is {fmt(case.slide.value)} {unit}")


def _report_never_planted(ctx: AuditContext, item: GaitItem, clip: str, times: np.ndarray, foot: Foot, lowest: int,
                          height: float) -> None:
    """The foot is low enough not to be called floating, but it never stands. Saying nothing would look like a PASS."""
    unit = ctx.config.model.length_unit
    if foot.turning_pass:
        limits.append(f"An elevated pass around a fixed pivot counts as lifted only above {PASSING:g} times the turn speed at the same radius.")
    elif foot.passing:
        what = f"but only passes there, more than {PASSING:g} times as fast as the model"
    elif not exceeds(height, item.contact_height, foot.slack):
        what = f"but never stays below the contact height of {item.contact_height:g} {unit} for {MIN_PLANTED_S:g} s"
    else:
        what = f"but never below the contact height of {item.contact_height:g} {unit}"
    ctx.recorder.add(
        check=CHECK, item=item.name, code="FOOT_NEVER_PLANTED", clip=clip, component=foot.name, measured=height,
        expected=f"<= {item.contact_height:g} {unit} for at least {MIN_PLANTED_S:g} s", threshold=item.contact_height, units=unit,
        time_s=float(times[lowest]),
        message=f"{foot.name} comes down to {fmt(height)} {unit} above the ground, {what}. So no planted phase was found, and whether the foot "
                "slides is not known",
        evidence={"smallest_clearance": height, "largest_clearance": foot.clearance[foot.there].max(), "contact_height": item.contact_height,
                  "max_float": item.max_float, "lowest_landmark": foot.labels[int(np.argmin(foot.height[lowest]))],
                  **({"passes_low": len(foot.passing)} if foot.passing else {})},
        limitations=["Declare the planted intervals, raise contact_height, or move the landmarks to the sole. An empty list of "
                     "planted intervals says that the foot is not meant to stand in this clip.", *foot.remarks])


def _slide_record(ctx: AuditContext, item: GaitItem, clip: str, times: np.ndarray, foot: Foot, ground: Ground, code: str | None,
                  case: Case, told: Told, pivot: bool, message: str) -> None:
    unit, phase, slide = ctx.config.model.length_unit, case.phase, case.slide
    limit = item.max_heel_drift if code == "FOOT_HEEL_DRIFT" else item.max_slide
    k = foot.labels.index(case.label)
    limits = ["Measures the configured landmarks, not the whole sole."]
    if ground.source == "estimated":
        limits.append("The treadmill speed was estimated from the planted feet themselves. A slide that all feet share "
                      "stays unnoticed; configure treadmill_speed to detect it.")
        if len(ground.feet) == 2:
            limits.append(f"This speed comes from {' and '.join(ground.feet)} alone. If only one of them slides, nobody can tell which, and "
                          "the finding may name the wrong one.")
    if not foot.declared:
        limits.append(f"Planted phases were detected (clearance up to {item.contact_height:g} {unit} for {MIN_PLANTED_S:g} s). "
                      "Landing and lifting off belong to the step and are left out. Configure planted intervals if you know them.")
        if phase.reach > item.contact_height:
            limits.append(f"In this phase the foot also glides above {item.contact_height:g} {unit}, but never above {phase.reach:g} {unit}. So "
                          "it is not lifted, and what it does there counts.")
    if foot.passing:
        limits.append(f"Where it passes low over the ground more than {PASSING:g} times as fast as the model it counts as lifted, not as planted.")
    travel = ctx.clip_spec(clip).locomotion
    if code and not ground.turn and travel and travel.mode in ("stationary", "in_place"):
        limits.append("If the game itself turns the model in this clip, sound feet seem to slide. Say so with mode in_place and "
                      "treadmill_yaw_deg_per_s.")
    if code and exceeds(jump := slide.jump_at_the_seam(phase), 0.1 * limit, foot.slack):
        limits.append(f"Where the loop starts again it jumps by {fmt(jump)} {unit}. If the last key is meant to lie one frame before the loop point, "
                      "that may only be the missing frame.")
    # Where the foot also moves far while it lands or lifts off, a little more or less of that decides.
    vague = code is not None and not foot.declared and exceeds(slide.whole - slide.value, item.max_slide, foot.slack)
    if vague:
        limits.append(f"Landing and lifting off included it moves {fmt(slide.whole)} {unit}. Where standing begins was read from how fast its "
                      "height changes, so for flat steps that land hard this may be a false alarm.")
    estimated = ground.source == "estimated"
    judge(ctx, code is not None, code or "FOOT_SLIDING", check=CHECK, item=item.name, clip=clip, component=foot.name, measured=slide.value,
          expected=f"<= {limit:g}", threshold=limit, units=unit, time_s=float(times[told.worst]), interval_s=told.interval_s, message=message,
          evidence={"landmark": case.label, "pivot": pivot, "compared_with_s": times[told.other],
                    "slide_by_landmark": {n: s.value for n, s in case.marks.items()},
                    **({} if foot.declared else {"with_landing_and_lift_off": slide.whole}),
                    **{word: {"time_s": times[i], "horizontal_position": foot.position[i, k], "height": foot.height[i, k]}
                       for word, i in (("from", told.first), ("to", told.second))},
                    "ground_velocity": ground.velocity, "ground_velocity_source": ground.source,
                    **({"ground_turn_deg_per_s": -ground.turn} if ground.turn else {}),
                    "planted_phase_s": [phase.part(times, 0)[0], phase.part(times, -1)[1]],
                    **({"across_loop_seam": True} if phase.again.any() and not phase.endless else {}),
                    "planted_phases": len(foot.planted),
                    "planted_source": "configured" if foot.declared else "detected"},
          confidence="low" if estimated and ground.planted_phases <= 1 else "medium" if estimated or vague else "high",
          limitations=[*limits, *foot.remarks])


def _judge_height(ctx: AuditContext, item: GaitItem, clip: str, track: PoseTrack, foot: Foot) -> None:
    """Hovering and sinking in."""
    times, unit, clearance, seen = track.grid.times, ctx.config.model.length_unit, foot.clearance, foot.seen
    ctx.recorder.add_series(family=CHECK, item=item.name, clip=clip, component=foot.name, name="clearance", times=times[seen],
                            values=clearance[seen], units=unit, limit_low=-item.max_penetration, limit_high=item.max_float)
    planted, high = np.zeros(len(times), dtype=bool), foot.there & exceeding(clearance, item.max_float, foot.slack)
    for stance in foot.planted:
        planted[stance.rows] = True
    raised = foot.declared and not foot.planted        # an empty list: in this clip the foot has no planted phase at all
    if planted.any() and foot.declared:
        rows = np.flatnonzero(planted)                 # at any other time the foot may be as high as it likes
        worst, mask = int(rows[first_peak(clearance[rows], high[rows])]), planted & high
        text = f"{foot.name} should be planted but hovers up to {fmt(clearance[worst])} {unit} above the ground"
        good = f"{foot.name} is on the ground in all configured planted intervals (largest clearance " \
               f"{fmt(clearance[worst])} {unit})"
    else:
        worst, mask = int(seen[first_peak(-clearance[seen], high[seen])]), high
        text = f"{foot.name} never touches the ground: its smallest clearance is {fmt(clearance[worst])} {unit}"
        good = f"{foot.name} comes down to {fmt(clearance[worst])} {unit} above the ground" + (
            ", which is not judged: it is configured to have no planted phase in this clip" if raised else "")
    value = float(clearance[worst])
    failed = exceeds(value, item.max_float, foot.slack) and not raised
    mark = foot.labels[int(np.argmin(foot.height[worst]))]
    judge(ctx, failed, "FOOT_FLOATING", check=CHECK, item=item.name, clip=clip, component=foot.name, measured=value,
          expected="any" if raised else f"<= {item.max_float:g}", threshold=None if raised else item.max_float, units=unit,
          time_s=float(times[worst]), interval_s=interval_around(times, mask, worst),
          message=f"{text} {at(ctx, times[worst])}, allowed are {item.max_float:g} {unit}" if failed else good,
          evidence={"lowest_landmark": mark, "largest_clearance_in_clip": clearance[seen].max(),
                    "smallest_clearance_in_clip": clearance[seen].min(),
                    "planted_source": "configured" if foot.declared else "detected",
                    "ground_height": ctx.config.model.ground_height, **({} if raised else violation(times, mask, worst))},
          limitations=["The ground is a flat plane at the configured height." if foot.declared else
                       "Without configured planted intervals only a foot that never comes down is reported; whether it "
                       "comes down often enough is not judged here.", *foot.remarks])
    below = foot.there & exceeding(-clearance, item.max_penetration, foot.slack)
    lowest = int(seen[first_peak(-clearance[seen], below[seen])])
    depth = float(max(0.0, -clearance[lowest]))
    mark = foot.labels[int(np.argmin(foot.height[lowest]))]
    judge(ctx, bool(below[lowest]), "FOOT_GROUND_PENETRATION", check=CHECK, item=item.name, clip=clip,
          component=foot.name, measured=depth, expected=f"<= {item.max_penetration:g}", threshold=item.max_penetration,
          units=unit, time_s=float(times[lowest]), interval_s=interval_around(times, below, lowest),
          message=f"the {mark} of {foot.name} sinks {fmt(depth)} {unit} below the ground {at(ctx, times[lowest])}, allowed are "
                  f"{item.max_penetration:g} {unit}" if below[lowest] else
          f"{foot.name} goes at most {fmt(depth)} {unit} below the ground",
          evidence={"landmark": mark, "height": clearance[lowest], "ground_height": ctx.config.model.ground_height,
                    **violation(times, below, lowest)},
          limitations=["Only the configured landmarks are tested. Another part of the foot may be lower.", *foot.remarks])


def _observe_footfalls(ctx: AuditContext, clip: str, foot: Foot) -> None:
    for stance in foot.planted:
        if stance.endless:                             # it stands all the time and never lands
            continue
        mark = foot.labels[int(np.argmin(foot.height[stance.rows[0]]))]
        ctx.recorder.observe(kind="footfall", clip=clip, component=foot.name, time_s=float(stance.clock[0]), value=stance.duration, units="s",
                             detail=f"{'configured' if foot.declared else 'detected'} planted phase begins, {mark} lowest; "
                                    "value = how long it lasts")


def lost_support(times: np.ndarray, clearance: np.ndarray, limit: float, loop: bool, slack: float = 0.0, allowed: float = 0.0
                 ) -> tuple[float, float, float]:
    """Longest time all feet are above ``limit``: (duration, start, end), of equally long ones the first. The crossing is interpolated linearly.
    ``clearance`` is minus infinity while no foot is there: then nobody misses a support. ``allowed``: up to this duration nothing is wrong."""
    spans = []
    for a, b in runs(exceeding(clearance, limit, slack)):
        start, end = float(times[a]), float(times[b])
        if a > 0 and np.isfinite(clearance[a - 1]):
            start = float(np.interp(limit, clearance[a - 1:a + 1], times[a - 1:a + 1]))
        if b < len(times) - 1 and np.isfinite(clearance[b + 1]):
            end = float(np.interp(-limit, -clearance[b:b + 2], times[b:b + 2]))
        spans.append((a, b, start, end))
    if loop and len(spans) > 1 and spans[0][0] == 0 and spans[-1][1] == len(times) - 1:
        a, _, start, _ = spans.pop()
        spans.append((a, spans[0][1], start, float(times[-1]) + spans[0][3]))     # goes on after the seam
    if not spans:
        return 0.0, float(times[0]), float(times[0])
    lengths = np.array([end - start for _, _, start, end in spans])
    longest = first_peak(lengths, exceeding(lengths, allowed))
    return float(lengths[longest]), *spans[longest][2:]


def _unsupported(ctx: AuditContext, item: GaitItem, clip: str, names: list[str]) -> bool:
    """Whether one of these feet could not be judged because the file uses something that this tool cannot read. What is asked about all feet
    together is open for the same reason then."""
    return any(r.code == "BLOCKED_BY_UNSUPPORTED" and r.component in names and (r.check, r.item, r.clip) == (CHECK, item.name, clip)
               for r in ctx.recorder.records)


def _judge_support(ctx: AuditContext, item: GaitItem, clip: str, track: PoseTrack, feet: dict[str, Foot]) -> None:
    times = track.grid.times
    lowest = np.min([np.where(f.there, f.clearance, np.inf) for f in feet.values()], axis=0)       # a hidden foot carries nothing
    lowest[np.isinf(lowest)] = -np.inf
    frame, error = 1.0 / track.grid.fps, clock_error(times)
    duration, start, end = lost_support(times, lowest, item.max_float, is_loop(ctx, clip), max(f.slack for f in feet.values()), frame + error)
    lost = exceeds(duration, frame, error)
    unknown = [f.component for f in item.feet if f.component not in feet and f.component not in ctx.absent]
    if lost and unknown:
        raise Blocked(f"none of the evaluated feet touches the ground for {duration:.3f} s, but {', '.join(unknown)} could "
                      "not be evaluated", unsupported=_unsupported(ctx, item, clip, unknown),
                      evidence={"feet_not_evaluated": unknown, "duration_s": duration})
    before = np.isfinite(lowest) & (times >= start - ROUNDING_ABS) & (times <= end + ROUNDING_ABS)
    after = np.isfinite(lowest) & (times <= end - times[-1] + ROUNDING_ABS) & (end > times[-1])                # behind the loop seam
    inside = np.concatenate([np.flatnonzero(before), np.flatnonzero(after)])
    peak = int(inside[first_peak(lowest[inside])]) if len(inside) else 0
    span = f"from {start:.3f} s to {end:.3f} s" if end <= times[-1] else \
        f"from {start:.3f} s across the loop seam to {end - times[-1]:.3f} s"
    judge(ctx, lost, "SUPPORT_LOST", check=CHECK, item=item.name, clip=clip, component=item.name,
          related=list(feet) if lost else (), measured=duration, expected=f"<= {frame:.4g}", threshold=frame, units="s",
          time_s=float(times[peak]), interval_s=(start, min(end, float(times[-1]))) if before[peak] else (0.0, end - float(times[-1])),
          message=(f"no foot touches the ground for {duration:.3f} s, {span}; more than one frame is not allowed" if lost else
                   f"at least one of {len(feet)} feet is within {item.max_float:g} {ctx.config.model.length_unit} of the "
                   "ground at any time"),
          evidence={"feet": list(feet), "from_s": start, "to_s": end, "largest_clearance_of_lowest_foot": lowest.max(),
                    "clearance_limit": item.max_float},
          limitations=["A jump or a flight phase that is wanted looks the same; switch require_support off for such clips.",
                       *(remark for foot in feet.values() for remark in foot.remarks)])


def _judge_steps(ctx: AuditContext, item: GaitItem, clip: str, mode: str, track: PoseTrack, feet: dict[str, Foot], ground: Ground | None
                 ) -> None:
    """Do the feet do what the configured kind of locomotion says? A clip may be sound in itself and still be the wrong one. ``ground`` is
    None if nobody knows how it moves; whether a foot steps can be seen all the same."""
    unit, short = ctx.config.model.length_unit, track.grid.duration < MIN_STEP_S
    lifted, meant = [name for name, foot in feet.items() if steps(item, foot)], item.planted.get(clip, {})
    present = [f.component for f in item.feet if f.component not in ctx.absent]
    # A foot with an empty list of planted intervals is not meant to stand, whatever became of it.
    unknown = [n for n in present if meant.get(n) != [] and (n not in feet or unrecognised(item, feet[n]))]
    highest, seen = np.max([np.where(f.there, f.clearance, -np.inf) for f in feet.values()], axis=0), np.any([f.there for f in feet.values()], axis=0)
    when = float(track.grid.times[seen][first_peak(highest[seen])])
    longest = max((s.duration for f in feet.values() for s in f.planted), default=0.0)
    forwards = -ground.speed if ground and ground.source == "estimated" else 0.0        # the ground should run backwards
    backwards = mode == "in_place" and exceeds(forwards * longest, item.max_slide)
    fields: dict[str, Any] = dict(measured=len(lifted), units="feet", expected="<= 1", threshold=1)
    text = f"{len(lifted)} of {len(present)} feet are lifted and put down again"
    if mode == "stationary":
        wrong = len(lifted) > 1
        undecided = not wrong and len(lifted) + sum(n not in feet or feet[n].rises_above(near(item)) for n in unknown) > 1
    else:                                              # a clip that is shorter than a step cannot show one
        wrong = not lifted and not short and any(f.planted or not f.declared for f in feet.values())
        undecided = not lifted and not short and bool(unknown)
        fields = {**fields, "expected": ">= 1"}
        text += ", so it takes no step" if wrong else ""
    if backwards and (undecided or not wrong):
        wrong, undecided = True, False
        fields = dict(measured=forwards, units=f"{unit}/s", expected="<= 0", threshold=0)
        text = (f"the standing feet move along the direction of travel, with {fmt(forwards)} {unit}/s. So the model walks backwards, or "
                "it slides like a moonwalker")
    if undecided:
        raise Blocked(f"the clip is configured as {mode}, but nobody can tell whether the feet step: {listing(unknown)} could not be judged",
                      unsupported=_unsupported(ctx, item, clip, unknown),
                      evidence={"mode": mode, "feet_that_step": lifted, "feet_not_judged": unknown})
    judge(ctx, wrong, "GAIT_CONTRADICTS_MODE", check=CHECK, item=item.name, clip=clip, component=item.name, related=list(feet) if wrong else (),
          time_s=when, message=f"the clip is configured as {mode}{', but' if wrong else ':'} {text}"
                               + (f" ({listing(lifted)})" if lifted and not backwards else ""), **fields,
          evidence={"mode": mode, "feet_that_step": lifted, "largest_clearance": {n: f.clearance[f.there].max() for n, f in feet.items()},
                    "ground_speed": ground.speed if ground else "unknown", "ground_speed_source": ground.source if ground else "unknown",
                    "longest_stance_s": longest},
          limitations=[f"A foot steps if it stands and rises more than {near(item):g} {unit} above the ground. "
                       "One lifted foot, as when an animal paws, does not contradict a stationary clip.",
                       "Walking backwards is only noticed while the speed of the treadmill is estimated; set direction for a clip that is "
                       "meant to walk backwards.", *(remark for foot in feet.values() for remark in foot.remarks)])


def planted_time(foot: Foot) -> float:
    return float(sum(s.duration for s in foot.planted))


def _whole_swing(path: np.ndarray) -> bool:
    """Whether a foot that goes to and fro shows its full range between the ends of a clip: it turns round at both ends of its way,
    or the clip ends where it began."""
    ends = {0, len(path) - 1}
    return not ends & {int(np.argmin(path)), int(np.argmax(path))} or abs(path[-1] - path[0]) <= 0.05 * float(np.ptp(path))


def _sees_a_swing(foot: Foot, loop: bool) -> bool:
    """Whether a foot that is hidden for a while can be seen all the way from one stance to the next. The pieces of its way that are left
    may look like a whole one, but nobody knows how far it went in between."""
    count, following = len(foot.there), foot.planted[1:] + (foot.planted[:1] if loop else [])
    ways = [np.arange(s.rows[-1], n.rows[0] + (count if n.rows[0] <= s.rows[-1] else 0) + 1) % count for s, n in zip(foot.planted, following)]
    return any(foot.there[way].all() for way in ways)


def key_step(ctx: AuditContext, item: GaitItem, track: PoseTrack, names: tuple[str, ...]) -> float:
    """The longest step between the keys that move these feet, as far as they were baked at even steps, else 0. Between two keys a foot goes
    straight on, so nobody knows any better when it came down."""
    nodes, shapes = set(), set()
    for mark in (m for f in item.feet if f.component in names for m in (f.heel, f.toe, *f.extra)):
        node = ctx.select_one(mark.node)
        held = None if mark.vertex is None and mark.vertices is None else np.array([mark.vertex] if mark.vertices is None else mark.vertices)
        shapes.add(node)
        nodes.update(n for carrier in carriers(ctx, node, held) for n in (carrier, *ctx.scene.ancestors(carrier)))
    steps = [np.diff(c.key_times) for c in track.clip.channels
             if c.node in (shapes if c.path == "weights" else nodes) and len(c.key_times) > 2]
    return max((float(step.max()) for step in steps if step.max() <= BAKED_STEP * (1.0 + EVEN) and np.ptp(step) <= EVEN * step.max()), default=0.0)


def _judge_symmetry(ctx: AuditContext, item: GaitItem, clip: str, track: PoseTrack, a: Foot, b: Foot) -> None:
    times, unit, travel = track.grid.times, ctx.config.model.length_unit, ctx.clip_spec(clip).locomotion
    assert ctx.config.model.root is not None and travel is not None                     # config validation: these modes need a root
    if lost := [f.name for f in (a, b) if unrecognised(item, f)]:
        ctx.recorder.observe(kind="stride_not_compared", clip=clip, component=a.name, detail=(
            f"no planted phase of {' and '.join(lost)} was found, so the steps of {a.name} and {b.name} were not compared"))
        return
    if a.raised != b.raised:
        ctx.recorder.observe(kind="stride_not_compared", clip=clip, component=a.name, detail=(
            f"{(a if a.raised else b).name} is configured to have no planted phase in this clip, so the steps of {a.name} and {b.name} were "
            "not compared"))
        return
    root = ctx.select_one(ctx.config.model.root)
    ctx.require_pose(track, [root])
    along = travel_direction(ctx, clip)
    body = track.world[:, root, :3, 3] @ along
    paths = [(f.position[:, :2].mean(axis=1) @ along - body)[f.there] for f in (a, b)]           # middle of heel and toe
    stride = [float(np.ptp(path)) for path in paths]
    finite(stride, "a stride length")
    # What the ends of a clip cut off is no step of its own: a sound walk of 1.4 strides puts one foot down longer than the other.
    loop, whole = is_loop(ctx, clip) and a.there.all() and b.there.all(), [[s.duration for s in f.planted if not s.cut] for f in (a, b)]
    # Every stance is known to a frame. So are their means, but not their sums, which only tell whether a step is missing.
    single = not loop or len(whole[0]) == len(whole[1])
    stance = [sum(d) / max(1, len(d)) if single else sum(d) for d in whole]
    # Feet that move less than a planted foot may slide make no stride, and a phase is only known to a frame, or to a step of its keys. A
    # relative difference of such numbers says nothing.
    parts: dict[str, tuple[list[float], str, bool]] = {}
    swings = [len(f.planted) > 1 or _whole_swing(path) if f.there.all() else _sees_a_swing(f, is_loop(ctx, clip)) for f, path in zip((a, b), paths)]
    whole_way = all(f.there.all() or swing for f, swing in zip((a, b), swings))
    if whole_way and not travel.treadmill_yaw_deg_per_s:                                # on a curve the outer foot has to go farther
        parts["stride length"] = stride, unit, exceeds(max(stride), item.max_slide, max(a.slack, b.slack))
    known = max(1.0 / track.grid.fps, key_step(ctx, item, track, (a.name, b.name)))
    if loop or all(whole):
        parts["stance time"] = stance, "s", exceeds(abs(stance[0] - stance[1]), known, clock_error(times))
    if not parts or not loop and not all(d or swing for d, swing in zip(whole, swings)):
        ctx.recorder.observe(kind="stride_not_compared", clip=clip, component=a.name, detail=(
            f"{a.name} and {b.name} do not both show a whole stance or a whole swing between the ends of the clip, so their strides were not "
            "compared"))
        return
    differ = {k: abs(v[0] - v[1]) / max(v) if known else 0.0 for k, (v, _, known) in parts.items()}
    worst = max(differ, key=lambda k: differ[k])
    (first, second), units, _ = parts[worst]
    failed = exceeds(differ[worst], item.max_asymmetry)
    # A moment to look at: the shorter step at its foremost point, or the beginning of the longest stance.
    if worst == "stride length":
        shorter = int(np.argmin(stride))
        when = float(times[(a, b)[shorter].seen[first_peak(paths[shorter])]])
    else:
        longer = [s for s in (a, b)[int(np.argmax(stance))].planted if not s.cut]
        when = float(longer[first_peak(np.array([s.duration for s in longer]))].clock[0]) if longer else 0.0
    judge(ctx, failed, "STRIDE_ASYMMETRY", check=CHECK, item=item.name, clip=clip, component=a.name, related=(b.name,),
          measured=differ[worst], expected=f"<= {item.max_asymmetry:g}", threshold=item.max_asymmetry,
          units="relative difference", time_s=when,
          message=f"{a.name} and {b.name} {'differ' if failed else 'agree'} in {worst}: {fmt(first)} against {fmt(second)} {units}"
                  + (f", that is {differ[worst] * 100:.0f} % and {item.max_asymmetry * 100:g} % are allowed" if failed else ""),
          evidence={"stride_length": dict(zip((a.name, b.name), stride)) if whole_way else "a part of a swing is hidden",
                    "relative_difference": differ,
                    "stance_time_s": dict(zip((a.name, b.name), stance)) if "stance time" in parts else "no whole stance of both feet"},
          limitations=["The stride is the range of the foot relative to the root over the whole clip. In a clip with several "
                       "strides it is the longest one.",
                       f"Strides up to {item.max_slide:g} {unit} and stance times that differ by at most {fmt(known)} s count as equal, that is one "
                       f"{'frame' if known <= 1.0 / track.grid.fps else 'step between the keys that move these feet'}.",
                       "The stance time is the mean of all stances." if single else
                       "The feet stand a different number of times, so the stance time is the sum of all stances.",
                       "Assumes that neighbours in the list of feet are left and right partners.",
                       *([] if loop else [f"Stances that {'a hidden stretch' if is_loop(ctx, clip) else 'the beginning or the end of the clip'} "
                                          "cuts off do not count."]),
                       *(["The game turns the model, and on a curve the outer foot has to go farther. So the stride length is not judged."]
                         if travel.treadmill_yaw_deg_per_s else []),
                       "Compares whole strides. The time names the shorter step at its foremost point, or the longest stance.",
                       *a.remarks, *b.remarks])


# ========================================================================= root
def _run_root(ctx: AuditContext, clip: str, stepping: bool | None) -> None:
    selector, spec = ctx.config.model.root, ctx.clip_spec(clip).locomotion
    judged = spec is not None and spec.mode != "unspecified"
    if selector is None or not (judged or ctx.clip_index(clip) is not None):
        return
    try:
        name = ctx.component_of(ctx.select_one(selector))
    except Blocked:
        name = str(selector)                   # raised again below, where it becomes a record
        if not judged:
            return
    if not judged and ctx.track(clip).poison.get(ctx.select_one(selector)):
        return                                 # nothing was asked, and the integrity records name the defect
    with ctx.attempt(check=CHECK, item=ROOT_ITEM, clip=clip, component=name):
        _judge_root(ctx, clip, name, spec if judged else None, stepping)


def _judge_root(ctx: AuditContext, clip: str, name: str, spec: LocomotionSpec | None, stepping: bool | None) -> None:
    track, up = ctx.track(clip), np.asarray(ctx.config.model.up)
    root = ctx.select_one(ctx.config.model.root)
    ctx.require_pose(track, [root])
    times, unit = track.grid.times, ctx.config.model.length_unit
    along = travel_direction(ctx, clip)
    path = finite(track.world[:, root, :3, 3], "the root position")
    offset = path - path[0]
    flat = offset - (offset @ up)[:, None] * up
    travel, side = flat @ along, flat @ np.cross(up, along)
    facing, limits = heading(ctx, track, root), spec or LocomotionSpec(mode="unspecified")
    yaw, there = facing.yaw, facing.seen == np.arange(len(times))
    # For a loop any sample may be the first one. So a sway is measured between its two ends, not from where the clip begins.
    lean = limits.max_yaw_deviation_deg if limits.max_tilt_deg is None else limits.max_tilt_deg
    tilt = sway(facing.upright, times, lean, rows=np.flatnonzero(there), apart=angle_between_deg)
    for label, values, bound in (("travel along direction", travel, None), ("sideways offset", side, limits.max_root_deviation)):
        middle = float(values[reference_sample(values[:, None], times)])
        ctx.recorder.add_series(family=CHECK, item=ROOT_ITEM, clip=clip, component=name, name=f"root {label}", times=times,
                                values=values, units=unit, limit_low=None if bound is None else middle - bound,
                                limit_high=None if bound is None else middle + bound)
    ctx.recorder.add_series(family=CHECK, item=ROOT_ITEM, clip=clip, component=name, name="root yaw", times=times,
                            values=yaw, units="deg")
    net = float(np.linalg.norm(flat[-1]))
    observed = [word for word, true in (("traveling", net > TRAVELS * limits.max_root_deviation),
                                        ("turning", abs(yaw[-1]) > limits.max_yaw_deviation_deg)) if true]
    if not observed:
        observed = ["stepping in place" if stepping else "stationary"]
    ctx.recorder.measure("root", {
        "clip": clip, "component": name, "observed": " and ".join(observed), "configured": limits.mode,
        "net_displacement": net, "travel_along_direction": travel[-1], "largest_sideways_offset": np.abs(side).max(),
        "largest_distance_from_start": np.linalg.norm(flat, axis=1).max(), "final_yaw_deg": yaw[-1],
        "yaw_range_deg": [yaw.min(), yaw.max()], "largest_tilt_deg": tilt.value,
        "height_range": float(np.ptp(offset @ up)), "feet_known": stepping is not None, "units": unit})
    if spec is None:
        return
    common: dict[str, Any] = dict(check=CHECK, item=ROOT_ITEM, clip=clip, component=name)
    hidden = int(np.count_nonzero(~there))
    remarks = [f"In {hidden} of the {len(times)} samples the root is scaled to nothing. They count with the pose that was seen last, or "
               "first."] if hidden else []
    _judge_path(ctx, spec, track, name, offset, there, along, rounding(path), remarks, common)
    _judge_facing(ctx, spec, track, name, yaw, there, tilt, lean, remarks, common)


def _judge_path(ctx: AuditContext, spec: LocomotionSpec, track: PoseTrack, name: str, offset: np.ndarray, there: np.ndarray, along: np.ndarray,
                rounded: float, remarks: list[str], common: dict[str, Any]) -> None:
    """``offset``: (T,3) places compared with that of the first sample. A sway is only seen while the root is ``there``, but where it really
    gets to is where it is in the last sample, hidden or not."""
    times, unit, limit, up = track.grid.times, ctx.config.model.length_unit, spec.max_root_deviation, np.asarray(ctx.config.model.up)
    end, seen, rise, flat = float(times[-1]), np.flatnonzero(there), offset @ up, offset - (offset @ up)[:, None] * up
    net = float(np.linalg.norm(flat[-1]))
    moved = spec.mode != "forward" and exceeds(net, TRAVELS * limit, rounded)
    course = (flat @ np.cross(up, along))[:, None] if spec.mode == "forward" else flat
    way = sway(course, times, limit, rounded, seen)
    worst, start = way.worst, 0 if moved else way.other         # a net travel has a declared start
    mask = there & exceeding(distance(course, course[start]), limit, rounded)
    if spec.mode == "forward":
        assert spec.distance is not None
        got, wanted, slack = float(flat[-1] @ along), spec.distance, spec.distance_tolerance
        share = got / wanted if wanted else 1.0
        stays, bad = share < 0.25, exceeds(abs(got - wanted), slack, rounded)
        judge(ctx, bad, "LOCOMOTION_MODE_MISMATCH" if stays else "ROOT_DISTANCE_MISMATCH", **common, measured=got,
              expected=f"{wanted:g} +- {slack:g}", threshold=wanted, units=unit, time_s=end,
              message=(f"{name} should travel {wanted:g} {unit} but "
                       f"{'goes the opposite way' if share <= -0.25 else 'practically stays in place'} ({fmt(got)} {unit})"
                       if bad and stays else
                       f"{name} travels {fmt(got)} {unit} along the direction of travel, {wanted:g} +- {slack:g} {unit} expected"),
              evidence={"net_travel": got, "expected_travel": wanted, "tolerance": slack,
                        "start": track.world[0, ctx.select_one(ctx.config.model.root), :3, 3],
                        "end": track.world[-1, ctx.select_one(ctx.config.model.root), :3, 3]},
              limitations=["Net travel of the root node between first sample and clip end. Travel authored on another node is "
                           "not seen."])
    value = net if moved else way.value
    what = "leaves the straight line by" if spec.mode == "forward" else "moves horizontally by"
    judge(ctx, exceeds(value, limit, rounded), "LOCOMOTION_MODE_MISMATCH" if moved else "ROOT_UNEXPECTED_DISPLACEMENT", **common,
          measured=value, expected=f"<= {limit:g}", threshold=limit, units=unit, time_s=end if moved else float(times[worst]),
          interval_s=interval_around(times, mask, len(times) - 1 if moved else worst),
          message=(f"{name} travels {fmt(net)} {unit} although the clip is configured as {spec.mode}" if moved else
                   f"{name} {what} {fmt(value)} {unit} at most"
                   + (f" ({moment(times, *sorted((start, worst)))})" if value > ROUNDING_ABS else "") + f", allowed are {limit:g} {unit}"),
          evidence={"mode": spec.mode, "net_displacement": net, "largest_distance": way.value, "compared_with_s": times[start],
                    "offset_at_worst_sample": flat[worst], "offset_at_comparison": flat[start], "offset_at_end": flat[-1],
                    **violation(times, mask, worst)},
          limitations=["Horizontal movement of the root node only. " + (
              "Its height is judged on its own." if spec.max_height_change is not None else
              f"It moves up and down by {fmt(float(np.ptp(rise[seen])))} {unit}, which is not judged unless max_height_change is set."), *remarks])
    if spec.max_height_change is None:
        return
    bound = spec.max_height_change
    way = sway(rise[:, None], times, bound, rounded, seen)
    top, start, high = way.worst, way.other, there & exceeding(way.away, bound, rounded)
    judge(ctx, exceeds(way.value, bound, rounded), "ROOT_UNEXPECTED_DISPLACEMENT", **common, measured=way.value,
          expected=f"<= {bound:g}", threshold=bound, units=unit, time_s=float(times[top]), interval_s=interval_around(times, high, top),
          message=f"{name} is {fmt(way.value)} {unit} {'higher' if rise[top] >= rise[start] else 'lower'} {at(ctx, times[top])} than "
                  f"{at(ctx, times[start])}, allowed are {bound:g} {unit}" if way.value > ROUNDING_ABS else
          f"{name} keeps its height",
          evidence={"direction": "vertical", "compared_with_s": times[start], "highest": float(rise[seen].max()), "lowest": float(rise[seen].min()),
                    **violation(times, high, top)},
          limitations=["Height of the root node only.", *remarks])


def _judge_facing(ctx: AuditContext, spec: LocomotionSpec, track: PoseTrack, name: str, yaw: np.ndarray, there: np.ndarray, tilt: Sway,
                  lean: float, remarks: list[str], common: dict[str, Any]) -> None:
    """``there``: whether the root can be seen. ``lean``: the limit of its tilt."""
    times, limit, wanted, seen = track.grid.times, spec.max_yaw_deviation_deg, spec.yaw_change_deg or 0.0, np.flatnonzero(there)
    low, high, last = min(0.0, wanted), max(0.0, wanted), int(seen[-1])
    if spec.mode == "turning":                         # this has a declared start, so it is compared with no other sample
        off = np.maximum(np.maximum(low - yaw, yaw - high), 0.0)
        off[last] = max(off[last], abs(yaw[last] - wanted))
        worst = int(seen[first_peak(off[seen], exceeding(off[seen], limit))])
        turn, base = Sway(float(off[worst]), worst, 0, off), 0.0
    else:
        turn = sway(yaw[:, None], times, limit, rows=seen)
        base = float(yaw[turn.other])
    tilts = ratio(tilt.value, lean) >= ratio(turn.value, limit)                  # one record, for the worse of both
    way, limit = (tilt, lean) if tilts else (turn, limit)
    value, worst, start, mask = way.value, way.worst, way.other, there & exceeding(way.away, limit)
    when = at(ctx, times[worst])
    begin, end = sorted((start, worst))
    if tilts:
        text = f"{name} tilts by {fmt(value)} deg {moment(times, begin, end)}"
    elif spec.mode != "turning":
        text = f"{name} turns by {fmt(yaw[end] - yaw[begin])} deg {moment(times, begin, end)} although the clip is configured as {spec.mode}"
    elif worst == last:
        text = f"{name} ends at a yaw of {fmt(yaw[-1])} deg, {wanted:g} deg expected"
    else:
        text = f"{name} is turned to a yaw of {fmt(yaw[worst])} deg {when}, {low:g} .. {high:g} deg expected"
    failed = exceeds(value, limit)
    judge(ctx, failed, "ROOT_UNEXPECTED_ROTATION", **common, measured=value, expected=f"<= {limit:g}", threshold=limit,
          units="deg", time_s=float(times[worst]), interval_s=interval_around(times, mask, worst),
          message=f"{text}; {limit:g} deg are tolerated" if failed else
          f"{name} keeps its expected facing within {fmt(value)} deg (final yaw {fmt(yaw[-1])} deg)",
          evidence={"mode": spec.mode, "yaw_at_worst_sample_deg": yaw[worst], "tilt_at_worst_sample_deg": tilt.away[worst],
                    **({"compared_with_s": times[start]} if tilts or spec.mode != "turning" else {}),
                    "final_yaw_deg": yaw[-1], "allowed_yaw_deg": [base + low, base + high],
                    "expected_final_yaw_deg": wanted, **violation(times, mask, worst)},
          limitations=["Rotation of the root node since the first sample. A model that already faces the wrong way in its "
                       "first frame is not detected.", "Positive yaw is counter-clockwise seen from above.",
                       "The tilt is that of the up direction as seen from the heading, so a lean stays the same lean while the model turns.",
                       *([] if spec.mode == "turning" else [
                           "A sway counts from one end to the other, wherever in it the clip begins."]), *remarks])

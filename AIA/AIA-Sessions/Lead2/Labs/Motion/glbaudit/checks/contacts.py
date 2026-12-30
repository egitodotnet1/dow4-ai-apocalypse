"""C. Mechanical contact: joints stay closed, grips hold, rods stay in their sleeves, fixed parts stay fixed.

Every kind compares points or lines that are attached to different nodes, in
world space and at every sample. They are the centres and centre lines named in
the configuration, not the surfaces around them. A landmark in the wrong place
therefore shows up as a gap that is open during the whole clip; the messages say
so, because that is a different thing to repair than a joint that opens in the
middle of a swing.

A part that is scaled to nothing is switched off. All its points fall into one then,
far from where they belong, so these samples are left out and counted. Nobody sees
either how a part is put into another hand meanwhile. So whatever is compared between two
moments (slip, swivel, drift) is only compared within a stretch in which all parts are there.

Files store positions in 32 bits, so a rod that just touches the bottom of its
sleeve may be found a millionth of a metre too deep. That much is granted, and
nothing more (``rounding``).
"""
from __future__ import annotations

from typing import Any, Callable, Iterable, NamedTuple

import numpy as np

from ..config import Axis, Contact, GripContact, JointContact, Landmark, RigidContact, SliderContact
from ..engine import AuditContext, Blocked
from ..interfaces import PoseTrack
from ..mathx import angle_between_deg
from .common import (EQUALLY_FAR, ROUNDING_ABS, ROUNDING_REL, at, clips_to_run, exceeding, exceeds, finite, first_peak, fmt, interval_around, is_loop,
                     judge, largest_range, listing, ratio, rotation_part, rounding, shown, told_end, told_pair, violation,
                     visible_stretches)

CHECK = "contacts"
#: How far apart two opposite directions are, as unit vectors, and two orientations 180 degrees apart, as matrices. See ``_sway``.
OPPOSITE_DIRECTIONS, OPPOSITE_ORIENTATIONS = 2.0, 8.0 ** 0.5


def run(ctx: AuditContext) -> None:
    kinds: dict[type, Callable[[AuditContext, Any, str], None]] = {
        JointContact: _joint, GripContact: _grip, SliderContact: _slider, RigidContact: _rigid}
    for item in ctx.config.checks.contacts:
        for clip in clips_to_run(ctx, item.clips):
            with ctx.attempt(check=CHECK, item=item.name, clip=clip, component=item.component, related=_other(item)):
                for name in ctx.absent & {item.component, *_other(item)}:
                    ctx.component(name)                # an optional part that is not there has no contact to lose
                kinds[type(item)](ctx, item, clip)


def _other(item: Contact) -> tuple[str, ...]:
    return (item.other,) if item.other else ()


class Seen(NamedTuple):
    """The samples in which all parts of a contact are there."""

    rows: np.ndarray                   # their numbers among all samples of the clip
    times: np.ndarray
    clock: np.ndarray                  # the times of all samples of the clip
    stretches: list[np.ndarray]        # numbers of the seen ones, piece by piece without a gap, in the order in which they are played
    doubts: list[str]
    remarks: list[str]                 # about the samples that were left out

    def without(self, some: np.ndarray, remark: str) -> "Seen":
        """The same without ``some`` samples in which nothing can be measured, although the parts can be seen. They end no stretch."""
        new = np.cumsum(~some) - 1
        return self._replace(rows=self.rows[~some], times=self.times[~some], remarks=[*self.remarks, remark],
                             stretches=[new[s[~some[s]]] for s in self.stretches if not some[s].all()])


def _vertices(place: Landmark | Axis | int) -> np.ndarray | None:
    """The mesh vertices a landmark is made of. None for a point, an axis or a whole node."""
    if not isinstance(place, Landmark) or place.vertex is None and place.vertices is None:
        return None
    return np.array([place.vertex] if place.vertex is not None else place.vertices)


def _seen(ctx: AuditContext, track: PoseTrack, *places: Landmark | Axis | int) -> Seen:
    nodes = [p if isinstance(p, int) else ctx.select_one(p.node) for p in places]
    there = np.logical_and.reduce([shown(ctx, track, n, _vertices(p)) for n, p in zip(nodes, places)])
    # Vertices of a skin may be hidden with the joint that holds them, while the rest of the mesh stays.
    names = list(dict.fromkeys(ctx.label(n) if _vertices(p) is None or ctx.scene.nodes[n].skin is None else
                               f"the part of {ctx.label(n)} with the landmark" for n, p in zip(nodes, places)))
    if not there.any():
        raise Blocked(f"{' and '.join(names)} are never there at the same time, one of them is always scaled to nothing",
                      evidence={"nodes": [ctx.scene.nodes[n].path for n in nodes]})
    hidden = int(np.count_nonzero(~there))
    remarks = [f"In {hidden} of {len(there)} samples {listing(names, 4)} {'is' if len(names) == 1 else 'are not all there: a part is'} scaled "
               "to nothing or being switched on or off. They were left out."] if hidden else []
    rows, clock = np.flatnonzero(there), track.grid.times
    stretches = [np.searchsorted(rows, s) for s in visible_stretches(there, is_loop(ctx, track.clip.name))]
    return Seen(rows, clock[there], clock, stretches, _doubts(ctx, *places), remarks)


class Sway(NamedTuple):
    """How far something moves from one end to the other, in each stretch in which it can be seen."""

    size: np.ndarray                   # (T,) how far each sample is from the other end of the sway of its stretch
    other: np.ndarray                  # (T,) the sample at that other end
    told: int                          # the sample at the end of the largest sway that is talked about
    remarks: list[str]


def _sway(seen: Seen, path: np.ndarray, limit: float, slack: float = 0.0, opposite: float | None = None) -> Sway:
    """The largest distance between two samples of the path (T,D). With ``opposite``, the distance of what is turned by 180 degrees against
    each other, it is an angle in degrees.

    Which of several pairs that are equally far apart is told (``told_pair``) must not decide the verdict. So where the farthest pair breaks
    the limit, only one that breaks it too can stand for it."""
    def measure(chord: Any) -> Any:
        return chord if opposite is None else np.degrees(2.0 * np.arcsin(np.minimum(chord / opposite, 1.0)))

    def apart(p: np.ndarray, some: np.ndarray, broken: bool = False) -> np.ndarray:
        far = measure(np.sqrt(sum((p[some, d, None] - p[:, d]) ** 2 for d in range(p.shape[1]))))
        return np.where(exceeding(far, limit, slack), far, 0.0) if broken else far

    size, other, found = np.zeros(len(path)), np.zeros(len(path), dtype=int), []
    for rows in seen.stretches:
        p, times = path[rows], seen.times[rows]
        clock = times + seen.clock[-1] * np.cumsum(np.diff(times, prepend=times[0]) < 0)             # behind the seam of a loop time goes on
        widest = largest_range(p[:, None])
        widest = widest._replace(value=float(measure(widest.value)))
        broken = bool(exceeding(widest.value, limit, slack))
        pair = told_pair(widest, clock, lambda some: apart(p, some, broken))
        end = told_end(pair, *apart(p, np.array([pair.first, pair.second]))[:, 0])
        start = pair.first + pair.second - end
        size[rows], other[rows] = apart(p, np.array([start]))[0], rows[start]
        found.append((broken, widest.value, round(float(clock[pair.second] - clock[pair.first]), 9), int(rows[end])))
    broken, most, _, _ = max(found)
    _, end = min((gap, end) for b, value, gap, end in found if b == broken and value >= most * (1.0 - EQUALLY_FAR))
    return Sway(size, other, end, [f"What happens to a pose while something is hidden is no motion, so the {len(found)} stretches in which all "
                                   "parts are there were measured one by one."] if len(found) > 1 else [])


def _judge(ctx: AuditContext, item: Contact, clip: str, seen: Seen, *, code: str, quantity: str, values: np.ndarray,
           limit: float | np.ndarray, units: str, at_least: bool = False, text: Callable[[int, bool], str], slack: float = 0.0,
           points: dict[str, np.ndarray], limitations: Iterable[str], evidence: dict[str, Any] | None = None, told: int | None = None) -> None:
    """One record and one table row: the worst sample of a curve against its limit, which may vary over time.

    ``text(worst, failed)`` words the message, ``points`` are the world positions a person needs to check the number. ``slack`` is what
    files lose of a length by rounding the positions it comes from. ``told``: the worst sample if that is known already, see ``_sway``.
    """
    times = seen.times
    values, limit = finite(values, quantity), np.broadcast_to(np.asarray(limit, dtype=float), np.shape(values))
    excess = limit - values if at_least else values - limit
    exact = ROUNDING_ABS + ROUNDING_REL * np.abs(limit)
    outside = excess > slack + exact
    worst = first_peak(excess, outside) if told is None else told
    failed = bool(outside[worst])
    violated, row = np.zeros(len(seen.clock), dtype=bool), int(seen.rows[worst])            # among all samples: a hidden one violates nothing
    violated[seen.rows[outside]] = True
    granted = {"granted_for_rounding": slack} if not failed and excess[worst] > exact[worst] else {}
    judge(ctx, failed, code, check=CHECK, item=item.name, clip=clip, component=item.component, related=_other(item),
          measured=values[worst], expected=f"{'>=' if at_least else '<='} {fmt(limit[worst], 6)} {units}",
          threshold=float(limit[worst]), units=units, time_s=times[worst],
          interval_s=interval_around(seen.clock, violated, row), message=text(worst, failed),
          evidence={**{k: v[worst] for k, v in points.items()}, "smallest": values.min(), "largest": values.max(),
                    **violation(seen.clock, violated, row), **granted, **(evidence or {})},
          confidence="low" if seen.doubts else "high", limitations=[*limitations, *seen.remarks, *seen.doubts])
    ctx.recorder.measure("contacts", {
        "item": item.name, "type": item.type, "clip": clip, "component": item.component, "other": item.other or "",
        "quantity": quantity, "smallest": values.min(), "largest": values.max(), "limit": float(limit[worst]),
        "limit_is": "minimum" if at_least else "maximum", "units": units, "worst_at_s": times[worst],
        "verdict": "outside" if failed else "inside"})


def _series(ctx: AuditContext, item: Contact, clip: str, seen: Seen, name: str, values: np.ndarray, units: str,
            low: float | None = None, high: float | None = None) -> None:
    ctx.recorder.add_series(family=CHECK, item=item.name, clip=clip, component=item.component, name=name,
                            times=seen.times, values=values, units=units, limit_low=low, limit_high=high)


def _name(ctx: AuditContext, place: Landmark | Axis) -> str:
    return ctx.label(ctx.select_one(place.node))


def _doubts(ctx: AuditContext, *places: Landmark | Axis | int) -> list[str]:
    """Points that are fixed to a node (or the node itself) although the visible surface of that node is elsewhere."""
    out = []
    for place in places:
        node = place if isinstance(place, int) else ctx.select_one(place.node)
        if ctx.scene.nodes[node].skin is not None and _vertices(place) is None:
            out.append(f"{ctx.label(node)} is a skinned mesh. It is drawn where its joints are, not where this node is, so the "
                       "result may not match what is seen. Use mesh vertices or a joint node as landmark.")
    return out


def _line(ctx: AuditContext, track: PoseTrack, axis: Axis, seen: Seen) -> tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray]:
    """World positions of both ends, unit direction and length of a configured axis at every sample in which it is there."""
    node = ctx.select_one(axis.node)
    ctx.require_pose(track, [node], weights=False)
    ends = finite(track.world_points(node, np.array([axis.start, axis.end], dtype=float), seen.rows), "the end of an axis")
    along = ends[:, 1] - ends[:, 0]
    length = np.linalg.norm(along, axis=1)
    if length.min() < 1e-9:
        when = float(seen.times[int(np.argmin(length))])
        raise Blocked(f"{ctx.label(node)} is scaled to nothing {at(ctx, when)}, so its axis has no direction",
                      evidence={"node": ctx.scene.nodes[node].path, "time_s": when, "shortest_length": length.min()})
    return ends[:, 0], ends[:, 1], along / length[:, None], length


# ======================================================================== joint
def _joint(ctx: AuditContext, item: JointContact, clip: str) -> None:
    track, unit = ctx.track(clip), ctx.config.model.length_unit
    a, b = (finite(ctx.landmark(track, mark), "a joint landmark") for mark in (item.a, item.b))
    seen = _seen(ctx, track, item.a, item.b)
    a, b = a[seen.rows], b[seen.rows]
    gap, slack = np.linalg.norm(b - a, axis=1), rounding(a, b)
    pair = f"{_name(ctx, item.a)} and {_name(ctx, item.b)}"

    def text(worst: int, failed: bool) -> str:
        if not failed:
            return f"{pair} stay together, the gap is {fmt(gap[worst])} {unit} at most"
        always = f". It is never closed, the smallest gap is {fmt(gap.min())} {unit}" if exceeds(gap.min(), item.max_gap, slack) else ""
        return (f"{pair} come apart: {fmt(gap[worst])} {unit} {at(ctx, seen.times[worst])}, allowed are "
                f"{fmt(item.max_gap)} {unit}{always}")

    _series(ctx, item, clip, seen, "contact gap", gap, unit, high=item.max_gap)
    _judge(ctx, item, clip, seen, code="CONTACT_DETACHED", quantity="gap", values=gap, limit=item.max_gap, units=unit,
           text=text, slack=slack, points={"position_a": a, "position_b": b},
           evidence={"gap_in_first_sample": gap[0]},
           limitations=["Distance between the two configured points. It cannot tell a joint that opens from a landmark that "
                        "was placed beside the joint, and two parts whose points coincide may still be twisted."])


# ========================================================================= grip
def _grip(ctx: AuditContext, item: GripContact, clip: str) -> None:
    track, unit = ctx.track(clip), ctx.config.model.length_unit
    hand = finite(ctx.landmark(track, item.hand), "the grip centre")
    seen = _seen(ctx, track, item.hand, item.shaft)
    hand = hand[seen.rows]
    start, end, direction, length = _line(ctx, track, item.shaft, seen)
    along = np.einsum("ti,ti->t", hand - start, direction)                 # not limited to the shaft: this is what slides
    nearest = start + np.clip(along, 0.0, length)[:, None] * direction
    distance = np.linalg.norm(hand - nearest, axis=1)
    beyond, slack = np.maximum(-along, along - length), rounding(hand, start, end)
    sway = _sway(seen, along[:, None], item.max_slip, slack) if item.grip_at is None else None
    reference = np.full(len(along), item.grip_at) if sway is None else along[sway.other]
    slip = along - reference
    times, holder, held = seen.times, _name(ctx, item.hand), _name(ctx, item.shaft)
    swivel = _swivel(ctx, track, item, seen, direction)

    def separated(worst: int, failed: bool) -> str:
        if not failed:
            return f"{holder} keeps hold of {held}, its distance from the shaft is {fmt(distance[worst])} {unit} at most"
        past = f" and is {fmt(beyond[worst])} {unit} past the end of the shaft" if exceeds(beyond[worst], 0.0, slack) else ""
        return (f"{holder} is {fmt(distance[worst])} {unit} away from the centre line of {held} {at(ctx, times[worst])}"
                f"{past}, allowed are {fmt(item.max_gap)} {unit}")

    def slides(worst: int, failed: bool) -> str:
        origin = "the configured position" if sway is None else f"its position {at(ctx, times[sway.other[worst]])}"
        if not failed:
            return f"{held} does not slide through {holder}: at most {fmt(abs(slip[worst]))} {unit} from {origin}"
        end_name = "end" if slip[worst] > 0 else "start"
        return (f"{held} slides through {holder}: the grip is {fmt(abs(slip[worst]))} {unit} from {origin}, towards the "
                f"{end_name} of the shaft, {at(ctx, times[worst])}; allowed are {fmt(item.max_slip)} {unit}")

    def swivels(worst: int, failed: bool) -> str:
        assert swivel is not None
        return f"{held} turns by {fmt(swivel.size[worst])} deg in {holder} " + (
            f"{at(ctx, times[worst])}, allowed are {fmt(item.max_swivel_deg)} deg" if failed else "at most")

    _series(ctx, item, clip, seen, "contact gap", distance, unit, high=item.max_gap)
    _series(ctx, item, clip, seen, "slip along the shaft", slip, unit, low=-item.max_slip, high=item.max_slip)
    _judge(ctx, item, clip, seen, code="GRIP_SEPARATED", quantity="distance from the shaft", values=distance,
           limit=item.max_gap, units=unit, text=separated, slack=slack,
           points={"hand": hand, "nearest_point_of_shaft": nearest, "position_along_shaft": along, "shaft_length": length},
           limitations=["The shaft is a line without thickness and the hand a single point. Whether the fingers close around "
                        "the object, or sink into it, is not examined."])
    turning = ["Turning of the object about its own axis is not measured."]
    if swivel is None:
        turning.append(f"How far the object swivels in the hand is not known: {holder} is a skinned mesh and has no direction of its own.")
    elif item.max_swivel_deg is None:
        turning.append(f"The object swivels by up to {fmt(float(swivel.size.max()))} deg in the hand. That is not judged unless max_swivel_deg "
                       "is set.")
    _judge(ctx, item, clip, seen, code="GRIP_SLIDING", quantity="slip along the shaft", values=np.abs(slip),
           limit=item.max_slip, units=unit, text=slides, slack=slack, told=sway.told if sway else None,
           points={"hand": hand, "shaft_start": start, "shaft_end": end, "position_along_shaft": along, "reference_position": reference},
           evidence={"reference": "grip_at" if sway is None else f"{times[sway.other[sway.told]]:g} s",
                     **({"compared_with_s": times[sway.other[sway.told]]} if sway else {}),
                     "lowest_position": along.min(), "highest_position": along.max(),
                     "largest_swivel_deg": float(swivel.size.max()) if swivel is not None else "unknown"},
           limitations=(["Compared with the configured position. A constant offset counts as well as sliding."] if sway is None else
                        ["Only changes of the grip are judged. An object that is held in the wrong place all the time is not noticed; set "
                         "grip_at to check that.", *sway.remarks]) + turning)
    if item.max_swivel_deg is None:
        return
    if swivel is None:
        raise Blocked(f"{holder} is a skinned mesh and has no direction of its own, so nobody can tell how far {held} swivels in it",
                      evidence={"hand": holder})
    _series(ctx, item, clip, seen, "swivel in the hand", swivel.size, "deg", high=item.max_swivel_deg)
    _judge(ctx, item, clip, seen, code="GRIP_SWIVELS", quantity="swivel in the hand", values=swivel.size, limit=item.max_swivel_deg,
           units="deg", text=swivels, told=swivel.told, points={"hand": hand, "shaft_start": start, "shaft_end": end},
           evidence={"compared_with_s": times[swivel.other[swivel.told]]},
           limitations=["The angle between the directions of the shaft at two moments, as seen from the hand node.", *swivel.remarks, turning[0]])


def _swivel(ctx: AuditContext, track: PoseTrack, item: GripContact, seen: Seen, direction: np.ndarray) -> Sway | None:
    """How far the shaft turns against the hand. None if the hand has no direction."""
    node = ctx.select_one(item.hand.node)
    if ctx.scene.nodes[node].skin is not None:
        return None
    ctx.require_pose(track, [node], weights=False)
    held = np.einsum("tji,tj->ti", rotation_part(track.world[seen.rows, node, :3, :3]), direction)
    return _sway(seen, held, item.max_swivel_deg if item.max_swivel_deg is not None else np.inf, opposite=OPPOSITE_DIRECTIONS)


# ======================================================================= slider
def _slider(ctx: AuditContext, item: SliderContact, clip: str) -> None:
    track, unit = ctx.track(clip), ctx.config.model.length_unit
    seen = _seen(ctx, track, item.rod, item.socket)
    outer, tip, _, _ = _line(ctx, track, item.rod, seen)
    bottom, mouth, out, depth = _line(ctx, track, item.socket, seen)       # ``out`` points from the bottom to the mouth
    insertion = np.einsum("ti,ti->t", mouth - tip, out)
    from_mouth = tip - mouth
    lateral = np.linalg.norm(from_mouth - np.einsum("ti,ti->t", from_mouth, out)[:, None] * out, axis=1)
    angle = angle_between_deg(outer - tip, out)
    deepest = np.full(len(depth), item.max_insertion) if item.max_insertion is not None else depth
    times, rod, sleeve = seen.times, _name(ctx, item.rod), _name(ctx, item.socket)
    turned = "; the rod points the other way during the whole clip, start and end of an axis may be swapped in the " \
             "configuration" if angle.min() > 90 else ""

    def left(worst: int, failed: bool) -> str:
        if not failed:
            return f"{rod} stays in {sleeve}, at least {fmt(insertion[worst])} {unit} deep"
        where = (f"its tip is {fmt(-insertion[worst])} {unit} outside the mouth" if insertion[worst] < 0 else
                 f"only {fmt(insertion[worst])} {unit} of it are left inside")
        return (f"{rod} is pulled out of {sleeve}: {where} {at(ctx, times[worst])}, at least "
                f"{fmt(item.min_insertion)} {unit} must stay in{turned}")

    def bottomed(worst: int, failed: bool) -> str:
        if not failed:
            return f"{rod} does not hit the bottom of {sleeve}, it goes {fmt(insertion[worst])} {unit} deep at most"
        return (f"{rod} goes {fmt(insertion[worst])} {unit} into {sleeve} {at(ctx, times[worst])}, there is room for "
                f"{fmt(deepest[worst])} {unit}{turned}")

    def beside(worst: int, failed: bool) -> str:
        return (f"the tip of {rod} is {fmt(lateral[worst])} {unit} beside the axis of {sleeve} "
                + (f"{at(ctx, times[worst])}, allowed are {fmt(item.max_lateral)} {unit}" if failed else "at most"))

    def tilted(worst: int, failed: bool) -> str:
        return (f"{rod} is tilted by {fmt(angle[worst])} deg against {sleeve} "
                + (f"{at(ctx, times[worst])}, allowed are {fmt(item.max_angle_deg)} deg{turned}" if failed else "at most"))

    _series(ctx, item, clip, seen, "insertion", insertion, unit, low=item.min_insertion, high=float(deepest.min()))
    _series(ctx, item, clip, seen, "lateral offset", lateral, unit, high=item.max_lateral)
    _series(ctx, item, clip, seen, "tilt", angle, "deg", high=item.max_angle_deg)
    shared: dict[str, Any] = dict(points={"rod_tip": tip, "rod_outer_end": outer, "socket_bottom": bottom, "socket_mouth": mouth})
    slack = rounding(tip, bottom, mouth)
    along = ["Measured along the configured centre lines. Collars, stops and the thickness of the parts are not known."]
    across = ["Whether the rod still fits through the opening depends on the radii of both parts, which are not known here."]
    travel = {"insertion_range": float(max(np.ptp(insertion[s]) for s in seen.stretches)), "socket_length": depth.min()}
    _judge(ctx, item, clip, seen, code="SLIDER_LEFT_SOCKET", quantity="least insertion", values=insertion, at_least=True,
           limit=item.min_insertion, units=unit, text=left, slack=slack, limitations=along, evidence=travel, **shared)
    _judge(ctx, item, clip, seen, code="SLIDER_BOTTOMED_OUT", quantity="deepest insertion", values=insertion, limit=deepest,
           units=unit, text=bottomed, slack=slack, limitations=along, evidence=travel, **shared)
    _judge(ctx, item, clip, seen, code="SLIDER_LATERAL_OFFSET", quantity="lateral offset", values=lateral,
           limit=item.max_lateral, units=unit, text=beside, slack=slack, limitations=across, **shared)
    _judge(ctx, item, clip, seen, code="SLIDER_MISALIGNED", quantity="tilt", values=angle, limit=item.max_angle_deg,
           units="deg", text=tilted, limitations=across + ["Turning of the rod about its own axis is not measured."], **shared)


# ================================================================ rigid attachment
def _rigid(ctx: AuditContext, item: RigidContact, clip: str) -> None:
    track, unit = ctx.track(clip), ctx.config.model.length_unit
    carrier, part = ctx.select_one(item.carrier), ctx.select_one(item.part)
    ctx.require_pose(track, [carrier, part], weights=False)
    seen = _seen(ctx, track, carrier, part)
    carrier_pose, part_pose = (finite(track.world[seen.rows, n], "a world matrix") for n in (carrier, part))
    # A part that is pressed flat has no orientation at that moment.
    solid = np.logical_and(*(np.linalg.svd(p[:, :3, :3], compute_uv=False)[:, 2] > 1e-9 for p in (carrier_pose, part_pose)))
    if not solid.any():
        raise Blocked(f"{ctx.label(carrier)} or {ctx.label(part)} is pressed flat during the whole clip",
                      evidence={"carrier": ctx.scene.nodes[carrier].path, "part": ctx.scene.nodes[part].path})
    flat = int(np.count_nonzero(~solid))
    if flat:
        seen = seen.without(~solid, f"In {flat} samples one of the parts is pressed flat. They were left out.")
        carrier_pose, part_pose = carrier_pose[solid], part_pose[solid]
    attached = np.linalg.inv(carrier_pose) @ part_pose                      # the part as seen from its carrier
    slack = rounding(carrier_pose[:, :3, 3], part_pose[:, :3, 3])
    # The shift in world length. A carrier that changes its size would change that too, so in each stretch one size counts, the largest one.
    grown, path = np.linalg.norm(carrier_pose[:, :3, :3], axis=(1, 2)), np.empty((len(seen.rows), 3))
    for s in seen.stretches:
        path[s] = attached[s, :3, 3] @ carrier_pose[s[grown[s].argmax()], :3, :3].T
    shift = _sway(seen, path, item.max_translation, slack)
    # A part that is turned inside out is a mirror image of itself. No rotation does that, so it is farther away than any other orientation.
    relative = attached[:, :3, :3]
    facing = rotation_part(relative)
    inside_out = np.linalg.det(facing) < 0
    turn = _sway(seen, np.column_stack([facing.reshape(len(facing), 9), 10.0 * inside_out]), item.max_rotation_deg, opposite=OPPOSITE_ORIENTATIONS)
    use_turn = ratio(turn.size.max(), item.max_rotation_deg) > ratio(shift.size.max(), item.max_translation + slack)
    sway = turn if use_turn else shift                                      # what decides also names the two moments that are compared
    expected, size = carrier_pose @ attached[sway.other], np.linalg.norm(relative, axis=(1, 2))
    growth = float(max(size[s].max() / size[s].min() for s in seen.stretches) - 1.0)
    mirrored = int(np.count_nonzero(inside_out != inside_out[turn.other]))
    attached_name, carrier_name = ctx.label(part), ctx.label(carrier)

    def text(worst: int, failed: bool) -> str:
        both = f"{fmt(shift.size.max())} {unit} and {fmt(turn.size.max())} deg"
        if not failed:
            return f"{attached_name} stays fixed to {carrier_name}, it moves {both} at most"
        value = f"turns by {fmt(turn.size[worst])} deg" if use_turn else f"moves by {fmt(shift.size[worst])} {unit}"
        allowed = f"{fmt(item.max_rotation_deg)} deg" if use_turn else f"{fmt(item.max_translation)} {unit}"
        return f"{attached_name} {value} against {carrier_name} {at(ctx, seen.times[worst])}, allowed are {allowed}"

    limits = ["Only changes are judged. A part that sits in the wrong place during the whole clip is not noticed.", *sway.remarks]
    if growth > 1e-3:
        limits.append(f"The size of the part changes by {fmt(100 * growth)} % against its carrier, which is not judged here.")
    if any(np.ptp(grown[s]) > 1e-3 * grown[s].max() for s in seen.stretches):
        limits.append("The carrier changes its size. The shift is told in the length it has where the carrier is largest.")
    if mirrored:
        limits.append(f"In {mirrored} samples the part is a mirror image of itself; that counts as a turn of 180 deg.")
    _series(ctx, item, clip, seen, "shift against the carrier", shift.size, unit, high=item.max_translation)
    _series(ctx, item, clip, seen, "turn against the carrier", turn.size, "deg", high=item.max_rotation_deg)
    _judge(ctx, item, clip, seen, code="ATTACHMENT_DRIFT", quantity="turn" if use_turn else "shift",
           values=sway.size, limit=item.max_rotation_deg if use_turn else item.max_translation,
           units="deg" if use_turn else unit, text=text, slack=0.0 if use_turn else slack, limitations=limits, told=sway.told,
           points={"part_origin": part_pose[:, :3, 3], "expected_part_origin": expected[:, :3, 3]},
           evidence={"compared_with_s": seen.times[sway.other[sway.told]], "largest_shift": shift.size.max(),
                     "allowed_shift": item.max_translation, "largest_turn_deg": turn.size.max(),
                     "allowed_turn_deg": item.max_rotation_deg, "size_change": growth,
                     "samples_without_size": len(track.grid) - len(seen.rows)})

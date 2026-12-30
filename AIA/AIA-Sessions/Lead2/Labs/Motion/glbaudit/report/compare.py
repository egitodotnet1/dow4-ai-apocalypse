"""Before/after comparison of two audits of the same model.

The dangerous mistake here is to take silence for a repair. A finding counts as
resolved only if the later audit answered the same question again: about the same
parts, in the same clip, and with an answer that is no problem itself. Everything else
is listed as not comparable. In the same way a finding is only new if the earlier audit
had answered its question.

Every record names in ``answers`` the questions it decides, a finding its own one
first. Some checks, however, only name what is wrong: which parts share a motion,
which surfaces pulsate in unison, what snaps at a loop seam. Whether somebody who is
not named was fine or was not looked at is told by the table of that check.
"""
from __future__ import annotations

import re
from collections import defaultdict
from typing import Any, Callable, Iterable

from ..config import NodeSelector
from ..records import MODEL_SCOPE, OF_A_CHAIN

Report = dict[str, Any]
Entry = dict[str, Any]
DECIDED = ("PASS", "WARN", "FAIL")
#: Checks that look at all nodes of a clip at once. They name the parts with a problem or an obstacle and nobody else.
WHOLE_CLIP = ("loops", "rotation_continuity")
#: Items about one node only, the root of the model, however it is called in either version.
ROOT_ITEMS = ("root", "root_motion")
#: Findings about an item as a whole. The parts they name besides may be others in the next version.
WHOLE_ITEM = ("SUPPORT_LOST", "GAIT_CONTRADICTS_MODE", "SURFACE_NOT_SYNCHRONIZED")
#: Findings about a group, of which an item may have several. Two members in common make it the same group.
GROUPS = ("SURFACE_SYNCHRONIZED_CLUSTER", "COMPONENTS_OVERLAP")


# ========================================================== what a finding is about
def _place(record: Entry) -> tuple[str, str, str]:
    return record["check"], record["item"], record["clip"]


def _parts(record: Entry) -> set[str]:
    return {record["component"], *record["related"]}


def _question(finding: Entry) -> str:
    return finding["answers"][0]


def _is_open(finding: Entry) -> bool:
    """A question that stayed open. Whatever answers it later settles it, also a problem: now one knows."""
    return finding["verdict"] not in DECIDED


def _is_obstacle(finding: Entry) -> bool:
    """Something stood in the way of a check: it could not run. That is no question of its own, unlike a foot that never stands."""
    return _is_open(finding) and _question(finding) == finding["code"]


def _last(path: str) -> str:
    """Name of the node at the end of a path, without the number that tells brothers apart."""
    return re.sub(r"\[\d+\]$", "", path.rpartition("/")[2])


def _is_number(name: str) -> bool:
    """Whether a node, or a part or surface that is called like it, has no name of its own but the number it has in this file."""
    return re.search(r"(^|[:/])node#\d+(/|$)", name) is not None


def _shown_by(defect: Entry) -> list[str]:
    """The paths of the nodes that show a defect of the file, none if it is one of the whole file."""
    evidence = defect["evidence"]
    return [path for path in evidence.get("shown_by") or [evidence.get("node_path")] if path]


def _is_called_by_number(finding: Entry) -> bool:
    """Whether nothing but the number of a node tells what a finding is about. Of the root the configuration says which node it is."""
    if finding["check"] == "integrity":
        nodes = _names(_shown_by(finding))
        return bool(nodes) and all(map(_is_number, nodes))
    if (finding["check"], finding["item"]) == ("inventory", "channels"):
        return _is_number(str(finding["evidence"].get("selector")))
    return finding["item"] not in ROOT_ITEMS and any(map(_is_number, _parts(finding)))


def _subject(record: Entry) -> Any:
    """Whom a result is about: its parts, unless something else identifies it better. The name of a part may change where the item or the
    configuration says which node is meant, and the number of a mesh changes with every export."""
    evidence = record["evidence"]
    if record["check"] == "integrity":                 # where it is, which property it spoils, and what is wrong
        return (("not listed",), None, None) if "not_listed" in evidence else (tuple(_shown_by(record)), evidence.get("path"), record["measured"])
    if record["item"] in ROOT_ITEMS:
        return "the root"
    if (record["check"], record["item"]) == ("inventory", "channels"):
        return evidence.get("selector"), evidence.get("path")
    if any(question.endswith(OF_A_CHAIN) for question in record["answers"][:1]):
        return frozenset(_parts(record)), evidence.get("node")         # one component may contain several chains
    return frozenset(_parts(record))


def _names(paths: Iterable[str]) -> set[str]:
    return {_last(path) for path in paths}


def _joints(chain: Entry) -> set[str]:
    evidence = chain["evidence"]
    return {*evidence.get("steps_of_single_joints_deg", ()), *evidence.get("rotation_mismatch_of_the_chain_deg", ())}


def _goes_on(a: Entry, b: Entry) -> bool:
    """Whether a finding is the same problem as another one with the same question that differs in its code or its parts: a copied motion that
    is mirrored now, a group that gained or lost members, a chain whose errors add up to most at another node, a contact of which only one
    version names the other side, a defect of a mesh that one more node shows, or that hangs below another node now."""
    one, two = _subject(a), _subject(b)
    if a["check"] == "integrity":
        return one[1:] == two[1:] and bool(_names(one[0]) & _names(two[0]))
    if one == two:
        return True
    if a["check"] == "contacts":
        return one < two or two < one
    if _question(a).endswith(OF_A_CHAIN):
        joints, others = _joints(a), _joints(b)
        return joints <= others or others <= joints if joints and others else a["component"] == b["component"]
    if a["code"] != b["code"]:
        return False
    if a["code"] in WHOLE_ITEM:
        return a["component"] == b["component"]
    member = lambda r: set(r["related"]) if r["code"] == "SURFACE_SYNCHRONIZED_CLUSTER" else _parts(r)
    return len(member(a) & member(b)) > 1


# ================================================================ finding pairs
def _key(finding: Entry) -> tuple[Any, ...]:
    return (*_place(finding), finding["code"], _question(finding), _subject(finding))


def _topic(finding: Entry) -> tuple[Any, ...]:
    """Findings that differ in this have nothing to do with each other. A problem and an open question are two things."""
    return (*_place(finding), _question(finding), finding["verdict"] in DECIDED)


def _one_by_one(old: list[Entry], new: list[Entry], label: Callable[[Entry], Any], same: Callable[[Entry, Entry], bool]
                ) -> tuple[list[tuple[Entry, Entry]], list[Entry], list[Entry]]:
    """Pairs of findings with equal labels that are the same problem, each finding once, and what is left of both lists."""
    waiting: dict[Any, list[Entry]] = defaultdict(list)
    for b in new:
        waiting[label(b)].append(b)
    pairs, left = [], []
    for a in old:
        rows = waiting[label(a)]
        k = next((k for k, b in enumerate(rows) if same(a, b)), None)
        if k is None:
            left.append(a)
        else:
            pairs.append((a, rows.pop(k)))
    found = {id(b) for _, b in pairs}
    return pairs, left, [b for b in new if id(b) not in found]


def _match(old: list[Entry], new: list[Entry]) -> tuple[list[tuple[Entry, Entry]], list[Entry], list[Entry]]:
    """Findings that are in both versions, and what is only in the earlier or only in the later one."""
    pairs, gone, added = [], old, new
    # Of several equal findings those with the same words belong together. Then the rest in order, then what goes on in another way.
    for label, same in ((lambda r: (*_key(r), r["message"]), lambda a, b: True), (_key, lambda a, b: True), (_topic, _goes_on)):
        found, gone, added = _one_by_one(gone, added, label, same)
        pairs += found
    # A group that was joined with another one, or split, goes on in a counterpart that is taken already. So does the defect of a mesh of
    # which every node has a copy now.
    for a in list(gone):
        if b := _group_of(a, new):
            pairs.append((a, b)), gone.remove(a)
    for b in list(added):
        if a := _group_of(b, old):
            pairs.append((a, b)), added.remove(b)
    order = {id(b): k for k, b in enumerate(new)}
    return sorted(pairs, key=lambda pair: order[id(pair[1])]), gone, added


def _group_of(finding: Entry, others: list[Entry]) -> Entry | None:
    """The first group of the other version that shares members with this one."""
    several = lambda r: finding["code"] in GROUPS or "shown_by" in finding["evidence"] or "shown_by" in r["evidence"]
    return next((r for r in others if several(r) and _topic(r) == _topic(finding) and _goes_on(finding, r)), None)


# ======================================================== what an audit has answered
class _Audit:
    """One of the two audits: what it found, and which questions it answered at all."""

    other: "_Audit"                    # the audit of the other version

    def __init__(self, report: Report):
        self.report, self.at = report, defaultdict(list)
        for record in report["records"]:
            self.at[_place(record)].append(record)
        model = report["model"]
        self.parts = {part["name"]: part for part in (*model.get("components", ()), *model.get("damaged_components", ()),
                                                      *model.get("parts_in_no_component", ()))}
        self.names = {name: _names(part["nodes"]) for name, part in self.parts.items()}
        #: The names of all nodes of the file, shown or not.
        self.nodes = set().union(*self.names.values(), _names(report["coverage"].get("nodes_outside_the_scene", ())))
        self.count = model.get("stats", {}).get("nodes")
        self.clips = [clip["name"] for clip in model.get("clips", ())]
        self.seconds = {clip["name"]: clip["duration_s"] or 0.0 for clip in model.get("clips", ())}          # nobody knows: 0 as well

    @property
    def findings(self) -> list[Entry]:
        return [r for r in self.report["records"] if r["verdict"] != "PASS"]

    def nameless(self) -> list[Entry]:
        """Findings about nodes that are only called by their number. If the other file has more nodes, that number is another node there, so
        they meet nobody."""
        return [] if self.count == self.other.count else [r for r in self.findings if _is_called_by_number(r)]

    def decided(self, place: tuple[str, str, str], question: str | None = None) -> list[Entry]:
        """Results of an item in a clip that answer a question. One that names none answers all that were asked."""
        return [r for r in self.at[place] if r["verdict"] in DECIDED and (question is None or not r["answers"] or question in r["answers"])]

    def rows(self, table: str, finding: Entry) -> Iterable[Entry]:
        """Rows of a measurement table about the clip, and if the table has items also about the item, of a finding."""
        return (r for r in self.report.get("measurements", {}).get(table, ())
                if r["clip"] == finding["clip"] and r.get("item", finding["item"]) == finding["item"])

    def good(self, finding: Entry) -> list[Entry]:
        """Results in the same place that settle what a finding of the other audit is about. Whoever answers with a problem of the same
        question has not solved it."""
        question = _question(finding)
        return [r for r in self.decided(_place(finding), None if _is_obstacle(finding) else question)
                if r["verdict"] == "PASS" or _is_open(finding) or _question(r) != question]

    def answers(self, finding: Entry) -> bool:
        """Whether this audit decided what a finding of the other one is about: the same question about the same parts."""
        question, clip = _question(finding), finding["clip"]
        if self.count != self.other.count and _is_called_by_number(finding):
            return False                               # node#7 is another node here
        if finding["check"] == "integrity":
            return self._was_read(finding)
        # A clip that lost its keys shows one pose. That nothing slides or jumps in it is no answer about the motion it had.
        if finding["check"] != "inventory" and self.seconds.get(clip) == 0 and self.other.seconds.get(clip, 0) > 0:
            return False
        if finding["code"] == "NOTHING_EXAMINED" or finding["item"] == "(family)":           # or a whole family of checks crashed
            family = finding["check"] if finding["item"] == "(family)" else None
            return any(r["verdict"] in DECIDED and r["clip"] != MODEL_SCOPE and r["check"] == (family or r["check"])
                       and r["check"] not in ("inventory", "integrity") for r in self.report["records"])
        if finding["check"] in WHOLE_CLIP:
            return self._looked_at(finding)
        if question == "shared motion":
            return self._compared(finding)
        if question == "unison":
            return self._all_pulsate(finding)
        if (finding["check"], finding["code"]) == ("surfaces", "COMPONENT_MISSING"):
            return self._is_there(finding)
        return self._says(finding)

    def _says(self, finding: Entry) -> bool:
        """Results that say themselves what they decide. An obstacle that is gone was no question: any result about these parts will do,
        unless something about them alone is still open."""
        place, parts, obstacle, decided = _place(finding), _parts(finding), _is_obstacle(finding), self.good(finding)
        undecided = [r for r in self.at[place] if _is_open(r)]
        if finding["item"] in ROOT_ITEMS:
            return any(r["code"] != "COMPONENT_MISSING" for r in decided) and not (obstacle and undecided)
        if place[:2] == ("inventory", "channels"):
            return any(_subject(r) == _subject(finding) for r in decided)
        if obstacle and any(_parts(r) <= parts for r in undecided):
            return False
        if any(parts <= _parts(r) or r["component"] == MODEL_SCOPE or finding["check"] == "contacts" and _parts(r) <= parts for r in decided):
            return True
        # Parts that have a result each, and items as a whole. Whether two parts cut into each other only a result about both can say.
        named = {p for r in (decided if finding["check"] == "inventory" else self.decided(place)) for p in _parts(r)}
        return finding["check"] != "clipping" and finding["component"] in {r["component"] for r in decided} and parts <= named

    def _compared(self, finding: Entry) -> bool:
        """Two parts are only compared if both move on their own. A copy that is late is another problem than one at the same time, and
        what was only observed was not judged."""
        for row in self.rows("motion_pairs", finding):
            if {row["component"], row["related"]} == _parts(finding):
                return row["relation"] == "independent" or row["intended"] or (
                    row["relation"] == "phase_shifted" and finding["code"] != "MOTION_PHASE_SHIFTED_COPY")
        return False

    def _all_pulsate(self, finding: Entry) -> bool:
        """Only surfaces that pulsate can be in unison, or out of step, and one that is hidden nearly all the time is compared with nobody."""
        members = {*finding["related"], *finding["evidence"].get("in_unison", ())}
        return bool(self.decided(_place(finding), "unison")) and members <= {
            row["component"] for row in self.rows("surfaces", finding)
            if row.get("verdict") == "moving" and row.get("pulses") and not row.get("not_compared")}

    def _is_there(self, finding: Entry) -> bool:
        """A surface that was missing is there if anything is said about it. A path or an index may have become a name, but as long as the
        configuration asks for it and the check does not miss it, it was found."""
        item = [r for place, rows in self.at.items() if place[:2] == _place(finding)[:2] for r in rows]
        if any(finding["component"] in _parts(r) and r["code"] != finding["code"] for r in item):
            return True
        if any(finding["component"] in row["what"] for row in self.report["coverage"].get("left_out_with_optional_parts", ())
               if (row["check"], row["item"]) == _place(finding)[:2]):
            return False                               # nobody misses it, because it belongs to an optional part that is absent
        checks = self.report.get("effective_config", {}).get("checks", {})
        asked = {str(NodeSelector.from_json(s, "")) for i in checks.get("surfaces", ()) if i["name"] == finding["item"]
                 for s in (*i["nodes"], *(i["targets"] or ()))}
        return finding["component"] in asked and bool(item) and not any(
            r["component"] == finding["item"] and r["verdict"] not in DECIDED for r in item)

    def _was_read(self, finding: Entry) -> bool:
        """The reader looks at the whole file. It stops at the first defect of a channel or mesh, so while there is one, nobody knows about
        others at the same place. Nor does anybody know those that are not listed, or whether a node that is not here was repaired and
        renamed, or only renamed: then the same defect shows up at a node that the other file does not have."""
        if not self.report["model"].get("readable") or self._elsewhere(finding, _names(_shown_by(finding))):
            return False
        where, *what = _subject(finding)
        nodes, defects = _names(where), [r for r in self.findings if r["check"] == "integrity" and r["clip"] in (finding["clip"], MODEL_SCOPE)]
        if any("not_listed" in r["evidence"] and r["code"] == finding["code"] for r in defects):
            return False
        for there, *found in (_subject(r) for r in defects if r["clip"] == finding["clip"]):
            if found[0] == what[0] and (nodes & _names(there) or where == there and what[0] is not None):
                return False
            if found == what and nodes and there and not nodes & self.nodes and not _names(there) & self.other.nodes:
                return False
        return True

    # -- loop seams, sudden rotations and defects are told of nodes
    def _elsewhere(self, finding: Entry, nodes: set[str]) -> bool:
        """Whether one of these nodes, which had the problem or the obstacle, belonged to the part that is blamed and belongs to another one here.
        Then nothing is said under the old name."""
        here, before = (audit.names.get(finding["component"], set()) for audit in (self, self.other))
        gone = {node for node in (nodes & before) - here if self.count == self.other.count or not _is_number(node)}
        return any(gone & names for names in self.names.values())

    def _looked_at(self, finding: Entry) -> bool:
        """Who is not named had no problem, if the table names him. A part that is not animated in the clip has no row; it can neither snap nor
        jump. One that is not in the file, or has another name now, says nothing."""
        check, _, clip = place = _place(finding)
        part, question = finding["component"], _question(finding)
        undecided = [r for r in self.at[place] if _is_open(r)]
        if not self.decided(place) or any(r["component"] in (part, MODEL_SCOPE) for r in undecided):
            return False
        if part == MODEL_SCOPE:
            return True
        ignored = set(self.report["coverage"].get("ignored_nodes", {}).get(check, ()))
        node = _last(finding["evidence"].get("node") or "")
        if part not in self.parts or node in ignored or self._elsewhere(finding, {node, *(_nodes(finding) or ())}):
            return False
        if question.endswith(OF_A_CHAIN):
            return self._looked_at_the_chain(finding, ignored)
        row = next((r for r in self.rows("loops" if check == "loops" else "rotation", finding) if r["component"] == part), None)
        if row is None:                                # what is animated but hidden at the seam has none either; whatever turns has one
            still = check != "loops" or clip in self.clips and self.clips.index(clip) not in self.parts[part]["animated_in_clips"]
            return still and not ignored & self.names[part]
        if question == "LOOP_VELOCITY_JUMP":           # a pose that snaps back makes the speed at the seam meaningless
            snaps = any(r["component"] == part and _question(r) == "LOOP_BROKEN" for r in self.at[place] if r["verdict"] != "PASS")
            return not snaps and (row.get("speed_ratio_at_seam") is not None
                                  or any(r["component"] in (part, MODEL_SCOPE) for r in self.decided(place, question)))
        return True

    def _looked_at_the_chain(self, finding: Entry, ignored: set[str]) -> bool:
        """What hangs at a node that is reported itself, cannot be read or is ignored is left out. Of all chains that miss their place at the
        seam only the worst is told, and of several rotations that jump along one chain as well."""
        end = finding["evidence"].get("node") or ""
        paths = [p for p in self.parts[finding["component"]]["nodes"] if _last(p) == _last(end)] or [end]
        chain = {_last(step) for path in paths for step in path.split("/")}
        for r in self.at[_place(finding)]:
            if r["verdict"] == "PASS" or _question(r) == "LOOP_VELOCITY_JUMP":
                continue
            if _question(r).endswith(OF_A_CHAIN):
                if r["check"] == "loops" or _last(r["evidence"].get("node") or "") in chain or _last(end) in _joints(r):
                    return False
            elif (nodes := _nodes(r)) is None or nodes & chain:
                return False
        return not ignored & chain


def _nodes(record: Entry) -> set[str] | None:
    """Names of the nodes that have a problem or an obstacle of their own, None if the result does not name them all."""
    evidence = record["evidence"]
    rows = evidence.get("mismatches") or evidence.get("jumps") or []
    affected = [name for issue in evidence.get("issues", ()) if isinstance(issue, dict) for name in issue.get("affects", ())]
    return {*(row["node"] for row in rows), *affected} if (rows or affected) and len(rows) < 20 else None


# ====================================================================== comparison
def _brief(record: Entry) -> Entry:
    return {k: record[k] for k in ("id", "verdict", "code", "clip", "component", "related", "time_s", "measured",
                                   "expected", "units", "message")}


def compare_reports(before: Report, after: Report) -> dict[str, Any]:
    """Which findings are gone, new or still there. See the module text for what "gone" takes; "new" takes the same the other way
    round. A finding whose question the earlier audit did not answer may have been there all the time."""
    earlier, later = _Audit(before), _Audit(after)
    earlier.other, later.other = later, earlier
    nameless = [audit.nameless() for audit in (earlier, later)]
    apart = {id(r) for rows in nameless for r in rows}
    pairs, gone, added = _match(*([r for r in audit.findings if id(r) not in apart] for audit in (earlier, later)))
    gone, added = gone + nameless[0], added + nameless[1]
    gone_known, added_known = [(r, later.answers(r)) for r in gone], [(r, earlier.answers(r)) for r in added]
    return {
        "baseline": before["input"]["glb"], "baseline_verdict": before["overall"]["verdict"],
        "verdict": after["overall"]["verdict"],
        # With other limits a finding may be gone, or new, although the model did not change there.
        "configurations_differ": before.get("effective_config") != after.get("effective_config"),
        "resolved": [_brief(r) for r, yes in gone_known if yes],
        "not_comparable": [_brief(r) for r, yes in gone_known if not yes],
        "new": [_brief(r) for r, yes in added_known if yes],
        "not_examined_before": [_brief(r) for r, yes in added_known if not yes],
        "unchanged": [{**_brief(b), "measured_before": a["measured"], "units_before": a["units"], "code_before": a["code"],
                       "related_before": a["related"]} for a, b in pairs],
    }

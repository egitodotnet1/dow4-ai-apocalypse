"""Command line interface.

    python -m glbaudit audit MODEL.glb --config CONFIG.json --out REPORT_DIR
    python -m glbaudit inspect MODEL.glb
    python -m glbaudit suggest MODEL.glb --out CONFIG.json
    python -m glbaudit reference

Exit codes of ``audit``: 0 PASS, 1 FAIL, 2 WARN, 3 UNKNOWN, 4 UNSUPPORTED,
64 wrong usage or configuration, or results that cannot be written or would
replace a file of somebody else, 70 internal error. Only 0 means that everything
that was asked for was checked and is within its limits.
"""
from __future__ import annotations

import argparse
import dataclasses
import json
import os
import sys
import tempfile
import traceback
import typing
from collections import Counter
from pathlib import Path
from typing import Any

from . import __version__
from .records import CODES, EXIT_CODES, EXIT_INTERNAL, EXIT_USAGE, limit_text, printable, unit_text

EXIT_HELP = "\n".join(__doc__.split("\n\n")[-1].splitlines()) if __doc__ else ""


class UsageError(Exception):
    pass


class _Parser(argparse.ArgumentParser):
    """argparse exits with 2 on errors, which here would mean WARN."""

    def error(self, message: str) -> typing.NoReturn:
        self.print_usage(sys.stderr)
        self.exit(EXIT_USAGE, f"{self.prog}: error: {message}\n")


def _target(text: str) -> Path:
    if not text.strip():                         # an empty variable in a script; it would mean the current folder
        raise argparse.ArgumentTypeError("the name is empty")
    return Path(text)


def build_parser() -> argparse.ArgumentParser:
    parser = _Parser(prog="python -m glbaudit", description="Offline motion audit for GLB models.", epilog=EXIT_HELP,
                     formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--version", action="version", version=__version__)
    commands = parser.add_subparsers(dest="command", required=True, parser_class=_Parser)

    audit = commands.add_parser("audit", help="audit one GLB against a configuration")
    audit.add_argument("glb", type=Path)
    audit.add_argument("--config", "-c", type=Path, required=True, help="JSON file with the expected parts and motion")
    audit.add_argument("--out", "-o", type=_target, required=True, help="folder for the four result files")
    audit.add_argument("--fps", type=float, help="override sampling.fps of the configuration")
    audit.add_argument("--baseline", type=Path, help="earlier version of the model for a before/after comparison")
    audit.add_argument("--baseline-config", type=Path, help="configuration for the baseline, default is --config")
    audit.add_argument("--no-viewer", action="store_true", help="skip viewer.html")
    audit.add_argument("--quiet", "-q", action="store_true", help="print only the verdict line")

    inspect = commands.add_parser("inspect", help="list nodes, clips and channels of a GLB")
    inspect.add_argument("glb", type=Path)
    inspect.add_argument("--json", action="store_true", help="machine-readable output")

    suggest = commands.add_parser("suggest", help="draft a configuration from a GLB, to be corrected by a person")
    suggest.add_argument("glb", type=Path)
    suggest.add_argument("--out", "-o", type=_target, help="file to write, default is the console")
    suggest.add_argument("--force", action="store_true", help="overwrite an existing file")

    reference = commands.add_parser("reference", help="print the reference of all configuration keys and finding codes")
    reference.add_argument("--out", "-o", type=_target, help="file to write, default is the console")
    return parser


def main(argv: list[str] | None = None) -> int:
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):       # node names may contain any character
            stream.reconfigure(encoding="utf-8", errors="replace")
    opts = build_parser().parse_args(argv)
    try:
        return {"audit": _audit, "inspect": _inspect, "suggest": _suggest, "reference": _reference}[opts.command](opts)
    except UsageError as exc:
        print(f"error: {exc}", file=sys.stderr)
        return EXIT_USAGE
    except Exception:  # noqa: BLE001 - the exit code must say that no verdict was reached
        traceback.print_exc()
        print("INTERNAL ERROR: the audit did not finish. There is no verdict.", file=sys.stderr)
        return EXIT_INTERNAL


# ----------------------------------------------------------------------- audit
def _need_file(path: Path) -> Path:
    if not path.is_file():
        raise UsageError(f"file not found: {path}")
    return path


def _load(path: Path, fps: float | None) -> Any:
    from .config import ConfigError, load_config

    try:
        config = load_config(_need_file(path))
        if fps is not None:
            sampling = dataclasses.replace(config.sampling, fps=fps)
            sampling.check("--fps")
            config = dataclasses.replace(config, sampling=sampling)
        return config
    except ConfigError as exc:
        raise UsageError(f"configuration {path}: {exc}") from exc


def _spare(targets: list[Path], sources: list[Path | None]) -> None:
    """Refuse to write a result over a file that is read."""
    for target in targets:
        if target.exists() and any(source is not None and source.exists() and target.samefile(source) for source in sources):
            raise UsageError(f"{target} is an input and would be overwritten. Choose another --out")


def _respect(files: list[Path]) -> None:
    """Refuse to replace what this tool did not write, and what somebody protected. Both may be in the output folder under these names."""
    from .report import is_result

    for path in filter(Path.exists, files):
        try:
            ours = is_result(path)
        except OSError as exc:
            raise UsageError(f"{path} cannot be read, is it open in another program? ({exc.strerror})") from exc
        if not ours:
            raise UsageError(f"{path} was not written by this tool, so it is not replaced. Move it away or choose another --out")
        if not os.access(path, os.W_OK):
            raise UsageError(f"{path} is write-protected, so it is not replaced. Remove the protection or choose another --out")


def _clear(files: list[Path]) -> None:
    """Remove the results of an earlier run, all of them or none, so that they are never taken for those of this one."""
    from .report import free_name

    aside: list[tuple[Path, Path]] = []
    try:
        for path in filter(Path.exists, files):
            aside.append((path, path.replace(free_name(path, "old"))))
        for path, moved in aside:
            moved.unlink()
    except OSError as exc:
        for original, moved in aside:
            if moved.exists():
                moved.replace(original)
        raise UsageError(f"{path} cannot be replaced, is it open in another program? ({exc.strerror})") from exc


def _audit(opts: argparse.Namespace) -> int:
    from .engine import run_audit
    from .report import OUTPUTS, compare_reports, write_reports

    config = _load(opts.config, opts.fps)
    _need_file(opts.glb)
    baseline = None
    if opts.baseline_config and not opts.baseline:
        raise UsageError("--baseline-config needs --baseline")
    before = opts.baseline_config or opts.config
    earlier = _load(before, opts.fps) if opts.baseline and _need_file(opts.baseline) else None
    # A wrong call leaves no trace. And all of this comes before the audit, so that nobody waits for a result that cannot be written.
    if opts.out.exists() and not opts.out.is_dir():
        raise UsageError(f"--out is not a folder: {opts.out}")
    try:
        opts.out.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryFile(dir=opts.out):
            pass
    except (OSError, ValueError) as exc:
        raise UsageError(f"--out cannot be created or written to: {opts.out} ({getattr(exc, 'strerror', None) or exc})") from exc
    outputs = [opts.out / name for name in OUTPUTS]
    _spare(outputs, [opts.glb, opts.config, opts.baseline, opts.baseline_config])
    _respect(outputs)
    if earlier:
        baseline = run_audit(opts.baseline, earlier, before)
    _clear(outputs)

    result = run_audit(opts.glb, config, opts.config)
    if baseline:
        result.report["comparison"] = compare_reports(baseline.report, result.report)
    try:
        files = write_reports(result.report, opts.out)
    except OSError as exc:
        raise UsageError(f"the results cannot be written to {opts.out} ({exc.strerror})") from exc
    viewer = opts.out / "viewer.html"
    if not opts.no_viewer:
        from .interfaces import ViewerOptions
        from .viewer import build_viewer

        try:
            build_viewer(viewer, result, ViewerOptions(title=result.report["title"],
                                                       notes=result.report["overall"]["changed_by_policy"]), baseline=baseline)
        except Exception:  # noqa: BLE001 - the reports are written and valid, only the page is missing
            traceback.print_exc()
            _print_summary(result.report, files, opts.quiet)
            print("INTERNAL ERROR: the viewer could not be written. The other reports are complete and the verdict above is valid.",
                  file=sys.stderr)
            return EXIT_INTERNAL
        files["viewer"] = viewer
    _print_summary(result.report, files, opts.quiet)
    return EXIT_CODES[result.verdict]


def _print_summary(report: dict[str, Any], files: dict[str, Path], quiet: bool) -> None:
    counts = report["overall"]["counts"]
    short: typing.Callable[[str], str] = lambda name: name if len(name) <= 100 else f"{name[:97]}..."         # the reports have all of it
    if not quiet:
        for r in report["records"]:
            if r["verdict"] != "PASS":
                where = f"{r['time_s']:.3f} s, frame {r['frame']}" if r["time_s"] is not None else r["time_note"]
                measured = f"{r['measured']:.4g}" if isinstance(r["measured"], float) else r["measured"]
                related = f" + {', '.join(map(short, r['related'][:3]))}{' ...' if len(r['related']) > 3 else ''}" if r["related"] else ""
                print(printable(f"{r['verdict']:<11} {r['code']:<34} {short(r['component'])}{related} [{short(r['clip'])}, {where}] "
                                f"measured {measured}{unit_text(r['units'])}, expected {limit_text(r)}"))
        for family, state in report["coverage"]["families"].items():
            if state != "examined":
                print(f"not examined: {family}: {state}")
        for sentence in report["coverage"].get("left_out", []):
            print(printable(f"left out: {sentence if len(sentence) < 300 else sentence[:297] + '...'}"))
        for change in report["overall"].get("changed_by_policy", []):
            print(printable(f"policy: {change}"))
        for kind, path in files.items():
            print(f"{kind + ':':<10} {path}")
    print(f"VERDICT {report['overall']['verdict']}  " + "  ".join(f"{k} {v}" for k, v in counts.items()))


# --------------------------------------------------------------------- inspect
def _open_scene(path: Path) -> Any:
    from .evaluator import load_scene
    from .interfaces import GlbError

    try:
        return load_scene(_need_file(path))
    except GlbError as exc:
        raise UsageError(f"{path} cannot be read: {exc.issue.code}: {exc.issue.message}") from exc


def _inspect(opts: argparse.Namespace) -> int:
    from .engine import clip_length

    scene = _open_scene(opts.glb)
    nodes = [{"index": n.index, "name": n.name, "path": n.path, "in_scene": n.in_scene, "mesh": n.mesh,
              "skin": n.skin, "morph_targets": list(g.target_names) if (g := scene.geometry(n.index)) else []}
             for n in scene.nodes]
    seconds = [clip_length(c) for c in scene.clips]
    clips = [{"name": c.name, "duration_s": None if length is None else round(length, 6), "channels": [
        {"node": scene.nodes[ch.node].name if ch.node is not None else None,
         "node_path": scene.nodes[ch.node].path if ch.node is not None else None, "path": ch.path,
         "interpolation": ch.interpolation, "keys": len(ch.key_times), "status": ch.status, "reason": ch.reason}
        for ch in c.channels]} for c, length in zip(scene.clips, seconds)]
    issues = [{"kind": i.kind, "code": i.code, "message": i.message, "pointer": i.pointer} for i in scene.issues]
    if opts.json:
        print(json.dumps({"stats": dict(scene.stats), "nodes": nodes, "clips": clips, "issues": issues}, indent=1,
                         ensure_ascii=False, default=str))
        return 0
    print("stats: " + ", ".join(f"{k}={v}" for k, v in scene.stats.items()))
    print("\nnodes, each with the index by which a configuration can select it")
    deep: dict[int, int] = {}
    for level in (scene.descendants(n.index) for n in scene.nodes if n.parent is None):
        for index in level:                      # parents come before their children
            parent = scene.nodes[index].parent
            deep[index] = 0 if parent is None else deep[parent] + 1
    names = Counter(n.name for n in scene.nodes)
    for info in nodes:
        depth = min(deep.get(info["index"], 0), 40)                # the output of a long chain would grow with its square
        extra = [] if info["mesh"] is None else [f"mesh {info['mesh']}"]
        extra += [f"skin {info['skin']}"] if info["skin"] is not None else []
        extra += [f"{len(info['morph_targets'])} morph targets"] if info["morph_targets"] else []
        extra += [] if info["in_scene"] else ["NOT SHOWN"]
        print(printable(f"{info['index']:>5}  {'  ' * depth}{info['name']}" + (f"  ({', '.join(extra)})" if extra else "")))
    for clip in clips:
        print()
        length = "length unknown" if clip["duration_s"] is None else f"{clip['duration_s']} s"
        print(printable(f"clip {clip['name']!r}, {length}, {len(clip['channels'])} channel{'' if len(clip['channels']) == 1 else 's'}"))
        for ch in clip["channels"]:
            bad = "" if ch["status"] == "ok" else f"  {ch['status'].upper()}: {ch['reason']}"
            who = ch["node"] if ch["node"] is None or names[ch["node"]] == 1 else ch["node_path"]
            print(printable(f"  {who}.{ch['path']}  {ch['interpolation']}, {ch['keys']} keys{bad}"))
    for issue in issues:
        print()
        print(printable(f"{issue['kind'].upper()} {issue['code']}: {issue['message']} {issue['pointer']}"))
    return 0


def _suggest(opts: argparse.Namespace) -> int:
    from .suggest import NothingToSuggest, suggest_config

    try:
        text = json.dumps(suggest_config(_open_scene(opts.glb)), indent=2, ensure_ascii=False) + "\n"
    except NothingToSuggest as exc:
        raise UsageError(str(exc)) from exc
    if opts.out is None:
        print(text, end="")
        return 0
    if opts.out.exists() and not opts.force:
        raise UsageError(f"{opts.out} exists, use --force to overwrite it")
    _spare([opts.out], [opts.glb])
    _write(opts.out, text)
    print(f"draft written to {opts.out}. Go through every _todo note before you trust a result.")
    return 0


def _write(path: Path, text: str) -> None:
    """Write a file that the user named, with its folder. That it cannot be written is a wrong call and no defect of the tool."""
    try:
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8", newline="\n", errors="backslashreplace")
    except (OSError, ValueError) as exc:
        raise UsageError(f"{path} cannot be written ({getattr(exc, 'strerror', None) or exc})") from exc


# ------------------------------------------------------------------- reference
def reference_text() -> str:
    """All configuration keys and finding codes, generated from the code so that it cannot go stale."""
    from . import config as cfg

    lines = ["# Configuration reference", "", "Generated by `python -m glbaudit reference`. Do not edit by hand.", "",
             "Unknown keys, duplicate keys and references to undefined components are errors. Keys that start with an "
             "underscore are comments.", "",
             "Points, vertices and axes are given in the coordinates of their node, as they are stored in the file. All other lengths, "
             "limits as well as `grip_at` and `distance`, are lengths in the world. They differ wherever a node above is scaled, for "
             "example by the 0.01 of many exporters.", ""]
    seen: list[type] = []

    def type_name(tp: Any) -> str:
        origin, args = typing.get_origin(tp), typing.get_args(tp)
        if tp == cfg.Vec3:
            return "[x, y, z]"
        if origin is typing.Literal:
            return " or ".join(f"`{json.dumps(a)}`" for a in args)
        if origin is list:
            return f"list of {type_name(args[0])}"
        if origin is tuple:
            return "[" + ", ".join(type_name(a) for a in args) + "]"
        if origin is dict:
            return f"object: name → {type_name(args[1])}"
        if args and type(None) in args:
            return type_name(next(a for a in args if a is not type(None)))
        if args:
            return " or ".join(type_name(a) for a in args)
        if dataclasses.is_dataclass(tp):
            return f"[{tp.__name__}](#{tp.__name__.lower()})"
        return {"str": "text", "float": "number", "int": "integer", "bool": "true/false"}.get(tp.__name__, tp.__name__)

    def children(tp: Any) -> list[type]:
        if dataclasses.is_dataclass(tp) and isinstance(tp, type):
            return [tp]
        return [c for a in typing.get_args(tp) for c in children(a)]

    def describe(cls: type) -> None:
        if cls in seen:
            return
        seen.append(cls)
        lines.extend([f"## {cls.__name__}", ""])
        doc = (cls.__doc__ or "").strip()
        if doc and not doc.startswith(cls.__name__ + "("):
            lines.extend([" ".join(doc.split()), ""])
        if cls is cfg.NodeSelector:
            lines.extend(['`"Name"`, `{"regex": "^Eye_"}`, `{"index": 12}`, `{"path": "Root/Body/Arm"}` or `{"path": "Root/Eye[2]"}`.', ""])
            return
        if cls is cfg.ClipSelection:
            return
        hints = cfg.type_hints(cls)
        lines.extend(["| Key | Type | Default | Meaning |", "|---|---|---|---|"])
        for f in dataclasses.fields(cls):
            if f.default is not dataclasses.MISSING:
                default = json.dumps(cfg.to_json(f.default), ensure_ascii=False)
            elif f.default_factory is not dataclasses.MISSING:
                value = cfg.to_json(f.default_factory())
                default = json.dumps(value, ensure_ascii=False) if len(json.dumps(value)) < 40 else "see its section"
            else:
                default = "**required**"
            doc = f.metadata.get("doc", "").replace("|", "\\|")
            lines.append(f"| `{f.name}` | {type_name(hints[f.name])} | {default} | {doc} |")
        lines.append("")
        for f in dataclasses.fields(cls):
            for child in children(hints[f.name]):
                describe(child)

    describe(cfg.AuditConfig)
    lines += ["# Finding codes", "", "| Code | Check | Verdict | Severity | Meaning |", "|---|---|---|---|---|"]
    lines += [f"| `{code}` | {i.family} | {i.verdict} | {i.severity} | {i.summary} |" for code, i in CODES.items()]
    return "\n".join(lines) + "\n"


def _reference(opts: argparse.Namespace) -> int:
    text = reference_text()
    if opts.out is None:
        print(text, end="")
        return 0
    if opts.out.is_file() and not opts.out.read_text(encoding="utf-8", errors="replace").startswith(text.partition("\n")[0]):
        raise UsageError(f"{opts.out} exists and is no reference of this tool, so it is not replaced")
    _write(opts.out, text)
    print(f"written to {opts.out}")
    return 0

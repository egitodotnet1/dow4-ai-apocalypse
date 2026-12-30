"""The interactive inspection viewer: one HTML file that works offline, straight from disk.

``build_viewer`` is the only entry point. ``model.py`` collects parts, poses and
curves of a model, ``wire.py`` thins out its meshes, ``pack.py`` stores arrays,
``compare.py`` measures how two versions differ, and ``page.py`` puts everything
into the page and keeps it below the size limit. The page itself consists of
``template.html``, ``viewer.css`` and the scripts listed in ``page.SCRIPTS``.
"""
from __future__ import annotations

from pathlib import Path
from typing import Any

from ..engine import AuditResult
from ..interfaces import ViewerOptions
from ..report import free_name
from .page import Page

__all__ = ["build_viewer"]


def build_viewer(out_path: str | Path, result: AuditResult, options: ViewerOptions | None = None,
                 baseline: AuditResult | None = None) -> dict[str, Any]:
    """Write the viewer page of an audit and return its statistics.

    With ``baseline``, the audit of an earlier version of the model, the page also
    compares the two. An unreadable model still gives a page with its findings.
    ``statistics["reductions"]`` lists everything that was thinned out or rounded;
    the page shows the same list.
    """
    pieces, statistics = Page(result, options or ViewerOptions(), baseline).render()
    out_path = Path(out_path)
    out_path.parent.mkdir(parents=True, exist_ok=True)
    temporary = free_name(out_path, "part")
    try:
        with open(temporary, "w", encoding="ascii", newline="\n") as page:
            page.writelines(pieces)
        temporary.replace(out_path)       # nobody ever opens a half-written page
    finally:
        temporary.unlink(missing_ok=True)
    return statistics

"""Low mid-swing clearances on a configured, fixed-centre turn, in ground coordinates."""
from __future__ import annotations

from dataclasses import dataclass
import numpy as np

from .common import clock_error, exceeds


@dataclass(frozen=True)
class Pivot:
    centre: np.ndarray
    yaw_deg: np.ndarray
    up: np.ndarray

    def sweep(self, rows: np.ndarray, seam: int) -> float:
        """Signed radians. The last sample and first sample of a loop share an instant."""
        steps = np.diff(np.radians(self.yaw_deg[rows]))
        if seam:
            steps[seam - 1] = 0.0
        if np.min(steps) < -1e-9 and np.max(steps) > 1e-9:
            return 0.0
        return float(steps.sum())

    def passes(self, path: np.ndarray, anchors: np.ndarray, phase, speed_ratio: float, max_slide: float, slack: float) -> bool:
        """Require a directed sweep of every tested landmark, with no across-track slide.

        The tangential component of each chord is no greater than the arc. Use
        the largest radius for the reference speed so radial drift cannot help.
        A reversal, a jump at the seam or an imperceptible turn gives no waiver.
        """
        if len(path) < 2 or phase.cut or phase.endless:
            return False
        sweep = self.sweep(phase.rows, phase.seam)
        if sweep == 0:
            return False
        radii = path - self.centre
        radius = np.linalg.norm(radii, axis=1)
        outer = float(radius.max())
        # When the planted foot slipped, its return to the original radius is part of the swing.
        # Require the sweep to stay inside the radial band measured at floor contacts, plus tolerance.
        outside = max(0., float(anchors.min() - radius.min())) + max(0., float(outer - anchors.max()))
        if float(radius.min()) <= max_slide + slack or exceeds(outside, max_slide, slack):
            return False
        travel = abs(sweep) * outer
        if not exceeds(travel, max_slide, slack):
            return False
        chord = (np.cross(radii[:-1], radii[1:]) @ self.up) * np.sign(sweep) / outer
        if phase.seam:
            if exceeds(float(np.linalg.norm(path[phase.seam] - path[phase.seam - 1])), max_slide, slack):
                return False
            chord[phase.seam - 1] = 0
        if np.any(chord < -slack):
            return False
        span = float(np.ptp(phase.clock))
        if span <= clock_error(phase.clock):
            return False
        required = speed_ratio * travel
        return exceeds(float(chord.sum()), required, slack + required * clock_error(phase.clock) / span)

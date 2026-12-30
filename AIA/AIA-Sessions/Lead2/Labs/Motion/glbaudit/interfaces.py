"""The boundary between the glTF evaluator and everything that consumes it.

``evaluator.py`` implements :class:`SceneModel` and :class:`PoseTrack`. The
checks and the viewer only ever use what is declared here, so they can be tested
against hand-made tracks, and a mutated evaluator can be swapped in underneath.

Conventions (they follow glTF 2.0)
----------------------------------
* Right-handed coordinates, +Y up, model front is +Z, lengths in metres, seconds.
* Column vectors: ``p_world = M @ p_local``. Arrays are indexed ``[row, col]``,
  so the translation is ``M[..., :3, 3]``.
* Quaternions are ``(x, y, z, w)``. ``q`` and ``-q`` are the same rotation.
  ``PoseTrack.rotation`` is normalised but its sign is NOT canonicalised:
  consumers must use sign-invariant functions (``mathx.quat_angle_deg``).
* ``T`` samples, ``N`` nodes, ``V`` vertices, ``K`` morph targets, ``P`` points.

The poison rule
---------------
If a channel cannot be evaluated (malformed or unsupported), the affected
property is filled with **NaN**, never with the rest pose. NaN then spreads
through the matrices of the node and all its descendants, and
``PoseTrack.poison`` names the reason. A consumer that forgets to look at
``poison`` gets NaN, not a plausible wrong number.
"""
from __future__ import annotations

import abc
from dataclasses import dataclass, field
from typing import Mapping, Sequence

import numpy as np

PATHS = ("translation", "rotation", "scale", "weights")


@dataclass(frozen=True)
class Issue:
    """A defect or limitation found while reading or evaluating the file."""

    kind: str                  # "malformed" | "unsupported" | "warning" | "note"
    code: str                  # short stable token, e.g. "animation.interpolation_unknown"
    message: str
    pointer: str = ""          # JSON pointer into the glTF JSON, "" for the container
    clip: int | None = None    # animation index, when the issue is limited to one clip
    node: int | None = None    # node index whose motion or geometry is affected
    path: str | None = None    # translation / rotation / scale / weights, or visible (KHR_node_visibility)
    mesh: int | None = None

    KINDS = ("malformed", "unsupported", "warning", "note")


class GlbError(Exception):
    """The file cannot be read at all. Carries the Issue that explains why."""

    def __init__(self, issue: Issue):
        super().__init__(issue.message)
        self.issue = issue


class TooLarge(ValueError):
    """The requested poses would not fit into a reasonable amount of memory. A limit of the tool, not a defect of the file."""


@dataclass(frozen=True)
class NodeInfo:
    index: int
    name: str                          # "node#7" when the file gives no name
    named: bool                        # False when the name was synthesised
    parent: int | None
    children: tuple[int, ...]
    path: str                          # "Root/Body/Arm_L"
    mesh: int | None
    skin: int | None
    in_scene: bool                     # shown: reachable from the evaluated scene, and not switched off by KHR_node_visibility
    has_matrix: bool                   # authored as a matrix instead of TRS
    rest_translation: np.ndarray       # (3,)
    rest_rotation: np.ndarray          # (4,) xyzw
    rest_scale: np.ndarray             # (3,)
    rest_local: np.ndarray             # (4,4)


@dataclass(frozen=True)
class ChannelInfo:
    clip: int
    index: int
    node: int | None                   # None when the channel has no node target
    path: str                          # one of PATHS, or the raw unsupported path
    interpolation: str                 # LINEAR / STEP / CUBICSPLINE, or the raw unsupported token
    key_times: np.ndarray              # (M,) seconds; empty when unreadable
    status: str                        # "ok" | "unsupported" | "malformed"
    reason: str = ""


@dataclass(frozen=True)
class ClipInfo:
    index: int
    name: str                          # "animation#2" when the file gives no name
    named: bool
    duration: float                    # last keyframe time over all readable channels
    channels: tuple[ChannelInfo, ...]

    def animated_nodes(self) -> tuple[int, ...]:
        return tuple(sorted({c.node for c in self.channels if c.node is not None}))

    def channel(self, node: int, path: str) -> ChannelInfo | None:
        return next((c for c in self.channels if c.node == node and c.path == path), None)


@dataclass(frozen=True)
class TimeGrid:
    """The sample times of one clip.

    ``times`` is sorted and unique. It is the union of the uniform frames
    ``k / fps`` (k = 0 .. floor(duration*fps)), the clip end, every keyframe time,
    and optional sub-frames. Use ``uniform`` for spectra, correlations and
    velocities, and all samples for minima, maxima and limits.
    """

    fps: float
    duration: float
    times: np.ndarray                  # (T,) float64
    is_uniform: np.ndarray             # (T,) bool: lies on k / fps
    is_keyframe: np.ndarray            # (T,) bool: at least one channel has a key here

    def __len__(self) -> int:
        return int(self.times.shape[0])

    @property
    def uniform(self) -> np.ndarray:
        """Indices of the samples on the uniform frame grid."""
        return np.flatnonzero(self.is_uniform)


@dataclass(frozen=True)
class MeshGeometry:
    """All primitives of one mesh, concatenated in file order.

    Vertex indices used in configuration files refer to this concatenation.
    Points and lines contribute vertices but no triangles.
    """

    mesh: int
    name: str
    positions: np.ndarray              # (V,3) mesh-local base positions
    triangles: np.ndarray              # (F,3) int, strips and fans already expanded
    morph_deltas: np.ndarray           # (K,V,3); K may be 0
    target_names: tuple[str, ...]      # len K
    default_weights: np.ndarray        # (K,)
    joints: np.ndarray | None = None   # (V,J) indices into skin.joints
    weights: np.ndarray | None = None  # (V,J)
    primitives: tuple[tuple[int, int, int, int], ...] = ()   # (v0, v1, f0, f1) per primitive


class PoseTrack(abc.ABC):
    """The evaluated pose of every node of one clip at every sample time."""

    clip: ClipInfo
    grid: TimeGrid
    translation: np.ndarray            # (T,N,3) local
    rotation: np.ndarray               # (T,N,4) local, normalised xyzw, sign not canonicalised
    scale: np.ndarray                  # (T,N,3) local
    local: np.ndarray                  # (T,N,4,4)
    world: np.ndarray                  # (T,N,4,4)
    weights: Mapping[int, np.ndarray]  # node index -> (T,K); only nodes whose mesh has morph targets
    poison: Mapping[int, tuple[Issue, ...]]
    # ^ node index -> why its world pose or weights are NaN (inherited from ancestors too)

    @abc.abstractmethod
    def world_points(self, node: int, points: np.ndarray, samples: Sequence[int] | np.ndarray | None = None
                     ) -> np.ndarray:
        """(S,P,3) world positions of node-local points (rigid: no morph, no skin)."""

    @abc.abstractmethod
    def surface_points(self, node: int, vertices: Sequence[int] | np.ndarray | None = None,
                       samples: Sequence[int] | np.ndarray | None = None, space: str = "world") -> np.ndarray:
        """(S,P,3) positions of mesh vertices after morphing and skinning.

        space="world": final position. For skinned meshes the node transform is
            ignored, as glTF requires.
        space="body": after morphing and the node's own scale, before the node's
            rotation and translation. Rigid motion is absent, so any change here
            is deformation. Not defined for skinned meshes (raises ValueError).
        space="mesh": after morphing only.
        Calls can be large; pass ``samples`` in chunks for big meshes.
        """

    @abc.abstractmethod
    def morph_offsets(self, node: int, vertices: Sequence[int] | np.ndarray | None = None,
                      samples: Sequence[int] | np.ndarray | None = None) -> np.ndarray:
        """(S,P,3) mesh-local displacement caused by the morph weights alone."""


class SceneModel(abc.ABC):
    """A parsed GLB that can be posed."""

    source: str                        # file name, for messages only
    nodes: Sequence[NodeInfo]
    clips: Sequence[ClipInfo]
    issues: Sequence[Issue]            # everything found so far, in a stable order
    joints: Mapping[int, tuple[int, ...]]   # skin index -> joint node indices
    stats: Mapping[str, object]        # counts for the report: nodes, meshes, skins, vertices ...

    @abc.abstractmethod
    def time_grid(self, clip: int, fps: float, include_keyframes: bool = True, subframes: int = 0) -> TimeGrid:
        """``subframes`` extra samples are inserted between neighbouring frames."""

    @abc.abstractmethod
    def evaluate(self, clip: int, grid: TimeGrid) -> PoseTrack: ...

    @abc.abstractmethod
    def geometry(self, node: int) -> MeshGeometry | None:
        """The mesh of a node, or None if it has none or it cannot be decoded.

        Undecodable geometry is explained by ``geometry_issues(node)``."""

    @abc.abstractmethod
    def geometry_issues(self, node: int) -> tuple[Issue, ...]: ...

    # Implemented here because every SceneModel resolves names the same way.
    def find_by_name(self, name: str) -> list[int]:
        return [n.index for n in self.nodes if n.named and n.name == name]

    def descendants(self, node: int) -> list[int]:
        """The node itself and everything below it, parents before children."""
        order, stack = [], [node]
        while stack:
            current = stack.pop()
            order.append(current)
            stack.extend(reversed(self.nodes[current].children))
        return order

    def ancestors(self, node: int) -> list[int]:
        """Parent, grandparent, ... up to the root."""
        out, current = [], self.nodes[node].parent
        while current is not None:
            out.append(current)
            current = self.nodes[current].parent
        return out


@dataclass
class ViewerOptions:
    """What the command line passes to the viewer builder."""

    title: str = "GLB motion audit"
    max_points_per_mesh: int = 400
    max_edges_per_mesh: int = 600
    max_total_megabytes: float = 60.0
    notes: list[str] = field(default_factory=list)

"""Reduces a mesh to the few points and lines a schematic needs.

What is kept are real vertices of the mesh, never averaged ones, so that morph
targets and skins can be applied to them exactly as to the full mesh. Lines are
chosen the way a draughtsman would: borders and creases first, then the gently
curved rest, and never the diagonals that only exist because quads were split
into triangles.
"""
from __future__ import annotations

from dataclasses import dataclass
from typing import Iterable

import numpy as np

from ..interfaces import MeshGeometry

CREASE_DEG = 25.0            # from this angle between two faces an edge is drawn as an outline
FLAT_DEG = 0.05              # below it the faces are coplanar and the edge says nothing about the shape. Dense
#                              round meshes have less than one degree per edge, so this must stay far below that.


@dataclass(frozen=True)
class Wire:
    vertices: np.ndarray     # (P,) indices into the mesh vertices
    edges: np.ndarray        # (E,2) indices into ``vertices``, outlines first
    outlines: int            # number of leading edges that are borders or creases
    dots: np.ndarray         # indices into ``vertices`` that belong to no triangle and are drawn as dots
    total_vertices: int      # of the mesh
    total_edges: int         # distinct edges of the mesh that show its shape
    reduced: bool            # True when the limits forced points or lines to be left out


def build_wire(geometry: MeshGeometry, max_points: int, max_edges: int, keep: Iterable[int] = ()) -> Wire:
    """At most ``max_points`` vertices and ``max_edges`` lines, plus the vertices in ``keep``.

    ``keep`` holds vertices that must not disappear: landmarks of the configuration
    and the vertex each morph target moves most.
    """
    positions = np.asarray(geometry.positions, dtype=float)
    count = len(positions)
    usable = np.isfinite(positions).all(axis=1)
    deltas = np.asarray(geometry.morph_deltas).reshape(-1, count, 3)
    reach = np.nan_to_num(np.linalg.norm(deltas, axis=2))        # (K,V) how far each target moves each vertex
    travel = reach.max(axis=0, initial=0.0)
    deforms = len(deltas) > 0 or geometry.joints is not None

    faces = np.asarray(geometry.triangles, dtype=np.int64).reshape(-1, 3)
    loose = np.setdiff1d(np.flatnonzero(usable), faces)
    first = _merge_copies(geometry, positions, deltas, usable)
    faces = _proper_faces(first[faces], positions, usable)

    edges, angles = _edges(positions, faces)
    if not deforms:                       # a flat part of a deforming surface may bulge, so its lines stay
        edges, angles = edges[angles > FLAT_DEG], angles[angles > FLAT_DEG]
    total_edges = len(edges)
    crowded = total_edges > max_edges or len(np.unique(edges)) > max_points
    if crowded:
        edges, angles = _simplify(positions, faces, travel, deforms, max_points, max_edges)
    ranking = np.argsort(-angles, kind="stable")
    edges, angles = edges[ranking][:max_edges], angles[ranking][:max_edges]
    edges, angles = _limit_points(edges, angles, max_points)

    room = max(0, max_points - len(np.unique(edges)))
    dots = loose[:: max(1, -(-len(loose) // room))] if room else loose[:0]
    strongest = [int(r.argmax()) for r in reach if r.max(initial=0.0) > 0]
    extra = first[np.array([v for v in (*keep, *strongest) if 0 <= v < count and usable[v]], dtype=np.int64)]
    vertices = np.unique(np.concatenate([edges.ravel(), dots, extra]))
    return Wire(vertices=vertices, edges=np.searchsorted(vertices, edges), outlines=int((angles >= CREASE_DEG).sum()),
                dots=np.searchsorted(vertices, dots), total_vertices=count, total_edges=total_edges,
                reduced=crowded or len(dots) < len(loose))


def _merge_copies(geometry: MeshGeometry, positions: np.ndarray, deltas: np.ndarray, usable: np.ndarray) -> np.ndarray:
    """For every vertex the first vertex that lies in the same place and always moves with it.

    Exporters store a vertex several times where normals or texture coordinates
    differ. Without merging, every such seam would look like an open border. Two
    lips that touch in the base pose but part when a target is applied stay separate.
    """
    size = float(np.ptp(positions[usable], axis=0).max(initial=0.0)) if usable.any() else 0.0
    columns = [positions / (size or 1.0), ~usable[:, None]]
    mix = np.random.default_rng(1)        # fixed random projections: different motion gives different numbers
    if len(deltas):
        columns.append(np.tensordot(mix.uniform(0.5, 1.5, len(deltas)), deltas, axes=1) / (size or 1.0))
    if geometry.joints is not None and geometry.weights is not None:
        label = mix.uniform(0.5, 1.5, int(np.max(geometry.joints, initial=0)) + 1)
        columns.append((label[np.asarray(geometry.joints, dtype=np.int64)] * geometry.weights).sum(axis=1)[:, None])
    table = np.nan_to_num(np.concatenate(columns, axis=1), nan=9.0, posinf=9.0, neginf=9.0)
    _, first, inverse = np.unique(np.round(table * 1e6).astype(np.int64), axis=0, return_index=True,
                                  return_inverse=True)
    return first[inverse.reshape(-1)]


def _proper_faces(faces: np.ndarray, positions: np.ndarray, usable: np.ndarray) -> np.ndarray:
    """Drop triangles with an unusable or repeated corner."""
    a, b, c = faces.T
    return faces[usable[faces].all(axis=1) & (a != b) & (b != c) & (c != a)]


def _edges(positions: np.ndarray, faces: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    """Distinct edges and the angle between their two faces in degrees; 180 at borders and where three faces meet."""
    if not len(faces):
        return np.zeros((0, 2), dtype=np.int64), np.zeros(0)
    a, b, c = (positions[faces[:, i]] for i in range(3))
    normals = np.cross(b - a, c - a)
    with np.errstate(invalid="ignore", divide="ignore"):
        normals = np.nan_to_num(normals / np.linalg.norm(normals, axis=1, keepdims=True))
    start, end = faces.ravel(), faces[:, [1, 2, 0]].ravel()
    face = np.repeat(np.arange(len(faces)), 3)
    span = len(positions)
    codes, inverse, count = np.unique(np.minimum(start, end) * span + np.maximum(start, end),
                                      return_inverse=True, return_counts=True)
    order = np.argsort(inverse.reshape(-1), kind="stable")
    offset = np.cumsum(count) - count
    angles = np.full(len(codes), 180.0)
    pair = count == 2
    i, j = order[offset[pair]], order[offset[pair] + 1]
    # Neighbours with consistent winding run through their common edge in opposite directions.
    sign = np.where((start[i] < end[i]) == (start[j] < end[j]), -1.0, 1.0)
    cosine = (normals[face[i]] * normals[face[j]]).sum(axis=1) * sign
    angles[pair] = np.degrees(np.arccos(np.clip(cosine, -1.0, 1.0)))
    return np.stack([codes // span, codes % span], axis=1), angles


def _simplify(positions: np.ndarray, faces: np.ndarray, travel: np.ndarray, deforms: bool, max_points: int,
              max_edges: int) -> tuple[np.ndarray, np.ndarray]:
    """Merge neighbouring vertices on ever coarser grids until the wireframe is small enough.

    The vertex that stands for a grid cell is the one that a morph moves most, else an
    outermost one, else the one on the sharpest crease, so pulses, size and corners
    survive the reduction.
    """
    edges, angles = _edges(positions, faces)
    sharpness = np.zeros(len(positions))
    np.maximum.at(sharpness, edges.ravel(), np.repeat(angles, 2) / 180.0)
    low, high = (limit(positions[np.unique(faces)], axis=0) for limit in (np.min, np.max))
    size = float((high - low).max()) or 1.0
    outermost = (positions - low < 1e-6 * size) | (high - positions < 1e-6 * size)
    score = sharpness + outermost.sum(axis=1) + 3.0 * travel / (travel.max() or 1.0)
    cells = 64.0
    while cells >= 2.0:
        used = np.unique(faces)
        grid = np.floor((positions[used] - low) / size * cells).astype(np.int64)
        _, cell = np.unique(grid, axis=0, return_inverse=True)
        cell = cell.reshape(-1)
        best = np.lexsort((used, -score[used], cell))
        leader = used[best[np.unique(cell[best], return_index=True)[1]]]
        target = np.arange(len(positions))
        target[used] = leader[cell]
        faces = _unique_faces(target[faces])
        edges, angles = _edges(positions, faces)
        if not deforms:
            edges, angles = edges[angles > FLAT_DEG], angles[angles > FLAT_DEG]
        # Half as many lines again may remain: the flattest third is cut by the caller and is hardly missed.
        if len(edges) <= 1.5 * max_edges and len(np.unique(edges)) <= max_points:
            break
        cells /= 1.4
    return edges, angles


def _unique_faces(faces: np.ndarray) -> np.ndarray:
    """Faces that still have three corners, each set of corners once."""
    a, b, c = faces.T
    faces = faces[(a != b) & (b != c) & (c != a)]
    if not len(faces):
        return faces
    _, first = np.unique(np.sort(faces, axis=1), axis=0, return_index=True)
    return faces[np.sort(first)]


def _limit_points(edges: np.ndarray, angles: np.ndarray, max_points: int) -> tuple[np.ndarray, np.ndarray]:
    """Cut the list of edges where it would need more than ``max_points`` different vertices."""
    if not len(edges):
        return edges, angles
    first_use = np.unique(edges.ravel(), return_index=True)[1] // 2
    fits = np.cumsum(np.bincount(first_use, minlength=len(edges))) <= max_points
    return edges[fits], angles[fits]

"""Geometry for the clipping check, in plain NumPy.

``triangles``  do two triangles cross, how far are they apart
``tree``       bounding volume hierarchy: crossing triangles and smallest gap of two moving meshes
``solid``      shells of a mesh, whether they are closed, and whether a point is inside

Nothing in here knows about glTF. Lengths are those of the coordinates passed in.
"""

"""The GLB container: header, chunks, the JSON, and byte ranges of the binary chunk.

Only the JSON chunk is kept in memory. The BIN chunk of a textured model can have
hundreds of megabytes, of which motion and geometry need a small part, so
:class:`GlbFile` hands out byte ranges on request. The file is open only inside a
``with file.reading()`` block, because Windows cannot replace or delete an open file.

This module also holds the table of issue codes (docs/CONTRACT.md, section 2),
so that a code and its kind cannot drift apart and a typo cannot create a new code.
"""
from __future__ import annotations

import contextlib
import json
import os
import re
import struct
from pathlib import Path
from typing import Any, Callable, Iterator

from .interfaces import GlbError, Issue

ISSUE_KINDS: dict[str, str] = {
    **dict.fromkeys((
        "container.bad_version", "asset.version_unsupported", "extension.required_unsupported",
        "extension.optional_unsupported",      # see check_extensions() in document.py
        "mesh.too_large",                      # see MAX_MORPH_BYTES in document.py
        "animation.too_long",                  # see MAX_SECONDS in animation.py
        "animation.appearance_unsupported",    # blocks no node, but no model with such a channel can PASS
        "extension.geometry_compressed", "extension.instancing", "buffer.external_uri", "animation.path_unknown",
        "animation.pointer_extension", "animation.target_missing", "animation.interpolation_unknown",
    ), "unsupported"),
    **dict.fromkeys((
        "accessor.minmax_mismatch", "animation.quaternion_not_normalized", "skin.weights_not_normalized",
    ), "warning"),
    "extension.optional_ignored": "note",
    **dict.fromkeys((
        "container.too_short", "container.bad_magic", "container.length_mismatch", "container.chunk_truncated",
        "container.json_missing", "container.json_invalid",
        "buffer.missing_bin", "buffer.too_short", "buffer.bad_data_uri",
        "bufferview.out_of_bounds", "bufferview.bad_stride",
        "accessor.index_out_of_range", "accessor.out_of_bounds", "accessor.bad_component_type", "accessor.bad_type",
        "accessor.misaligned", "accessor.sparse_invalid", "accessor.non_finite",
        "node.index_out_of_range", "node.multiple_parents", "node.cycle", "node.bad_transform",
        "animation.node_out_of_range", "animation.sampler_out_of_range", "animation.input_type",
        "animation.input_not_increasing", "animation.input_negative", "animation.no_keys", "animation.output_type",
        "animation.output_count", "animation.non_finite", "animation.duplicate_target", "animation.node_has_matrix",
        "animation.weights_without_targets", "animation.quaternion_zero", "animation.cubic_too_few_keys",
        "mesh.index_out_of_range", "mesh.position_missing", "mesh.morph_count_mismatch",
        "mesh.weights_count_mismatch", "mesh.indices_invalid", "mesh.mode_unknown",
        "skin.index_out_of_range", "skin.joint_out_of_range", "skin.ibm_count", "skin.influence_out_of_range",
        "skin.attributes_missing",
    ), "malformed"),
}

#: Top-level arrays this tool reads. Their entries must be objects, otherwise the JSON is not glTF.
_ARRAYS = ("accessors", "animations", "buffers", "bufferViews", "meshes", "nodes", "scenes", "skins")


def make_issue(code: str, message: str, pointer: str = "", **where: Any) -> Issue:
    """An Issue whose kind follows from its code. ``where``: clip, node, path, mesh."""
    return Issue(kind=ISSUE_KINDS[code], code=code, message=message, pointer=pointer, **where)


def _fail(code: str, message: str, pointer: str = "") -> GlbError:
    return GlbError(make_issue(code, message, pointer))


class GlbFile:
    """A GLB whose container is intact: the parsed JSON and access to the BIN chunk."""

    def __init__(self, path: str | Path):
        self.path = Path(path)
        with open(self.path, "rb") as handle:
            self._stamp = _stamp(handle)
            raw, self._bin_start, self.bin_length = _read_chunks(handle, self._stamp[0])
        self.json = _parse_json(raw)

    @property
    def has_bin(self) -> bool:
        return self._bin_start is not None

    @contextlib.contextmanager
    def reading(self) -> Iterator[Callable[[int, int], bytes]]:
        """Open the file and yield ``read(offset, length)`` for ranges inside the BIN chunk."""
        with open(self.path, "rb") as handle:
            if _stamp(handle) != self._stamp:
                raise OSError(f"{self.path.name} was changed while it was being audited")

            def read(offset: int, length: int) -> bytes:
                assert self._bin_start is not None and 0 <= offset and offset + length <= self.bin_length
                handle.seek(self._bin_start + offset)
                return handle.read(length)

            yield read


def _stamp(handle: Any) -> tuple[int, int]:
    status = os.fstat(handle.fileno())
    return status.st_size, status.st_mtime_ns


def _read_chunks(handle: Any, size: int) -> tuple[bytes, int | None, int]:
    """Check header and chunk table. Returns the JSON bytes and position and length of the BIN chunk."""
    head = handle.read(12)
    if len(head) < 12:
        raise _fail("container.too_short", f"the file has {size} bytes, a GLB header alone has 12")
    magic, version, length = struct.unpack("<4sII", head)
    if magic != b"glTF":
        hint = "; it looks like a text file, perhaps a .gltf that must be exported as .glb" \
            if head.lstrip(b"\xef\xbb\xbf \t\r\n").startswith(b"{") else ""
        raise _fail("container.bad_magic", f"the file starts with {magic!r} instead of b'glTF'{hint}")
    if version != 2:
        raise _fail("container.bad_version", f"GLB container version {version}, only version 2 is supported")
    if length != size:
        raise _fail("container.length_mismatch",
                    f"the header announces {length} bytes, the file has {size}"
                    + (" (it was probably cut off)" if size < length else ""))

    raw_json, bin_start, bin_length = b"", None, 0
    position, number = 12, 0
    while position < length or number == 0:
        if position == length:
            raise _fail("container.json_missing", "the file has a header but no chunks")
        if length - position < 8:
            raise _fail("container.chunk_truncated",
                        f"{length - position} bytes follow chunk {number - 1}, too few for a chunk header")
        handle.seek(position)
        chunk_length, kind = struct.unpack("<I4s", handle.read(8))
        start = position + 8
        if start + chunk_length > length:
            raise _fail("container.chunk_truncated", f"chunk {number} ({kind!r}) announces {chunk_length} bytes, "
                                                     f"only {length - start} are left")
        if chunk_length % 4:
            raise _fail("container.chunk_truncated", f"chunk {number} ({kind!r}) has {chunk_length} bytes; its padding "
                                                     "to a multiple of 4 is missing")
        if number == 0:
            if kind != b"JSON":
                raise _fail("container.json_missing", f"the first chunk has type {kind!r}, it must be b'JSON'")
            raw_json = handle.read(chunk_length)
        elif kind == b"BIN\0" and bin_start is None:
            bin_start, bin_length = start, chunk_length
        # Any other chunk belongs to an extension and must be ignored (glTF 2.0, 4.4.3).
        position, number = start + chunk_length, number + 1
    return raw_json, bin_start, bin_length


#: Escape sequences of a JSON text: a complete surrogate pair, half of one (group 1), or anything else.
_ESCAPE = re.compile(r"\\(?:u[dD][89abAB][0-9a-fA-F]{2}\\u[dD][c-fC-F][0-9a-fA-F]{2}|"
                     r"(u[dD][89a-fA-F][0-9a-fA-F]{2})|.)")


def _parse_json(raw: bytes) -> dict[str, Any]:
    try:
        # The specification forbids a byte order mark but allows readers to ignore it. Half a surrogate pair, such as
        # an emoji cut in two at the end of a name, could not be written to any report and is replaced here.
        text = _ESCAPE.sub(lambda found: r"\ufffd" if found[1] else found[0], raw.decode("utf-8-sig"))
        data = json.loads(text, object_pairs_hook=_unique_keys, parse_constant=_no_constants)
    except RecursionError:
        raise _fail("container.json_invalid", "the JSON chunk is nested too deeply") from None
    except ValueError as exc:                          # includes UnicodeDecodeError and JSONDecodeError
        raise _fail("container.json_invalid", f"the JSON chunk cannot be parsed: {exc}") from None
    if not isinstance(data, dict):
        raise _fail("container.json_invalid", "the JSON chunk does not contain an object")
    for key in _ARRAYS:
        entries = data.get(key, [])
        if not isinstance(entries, list):
            raise _fail("container.json_invalid", f"{key} must be an array", f"/{key}")
        for i, entry in enumerate(entries):
            if not isinstance(entry, dict):
                raise _fail("container.json_invalid", f"{key}[{i}] must be an object", f"/{key}/{i}")
    for key in ("extensionsUsed", "extensionsRequired"):
        names = data.get(key, [])
        if not isinstance(names, list) or not all(isinstance(n, str) for n in names):
            raise _fail("container.json_invalid", f"{key} must be an array of strings", f"/{key}")
    return data


def _unique_keys(pairs: list[tuple[str, Any]]) -> dict[str, Any]:
    """glTF 2.0, 2.7: keys must be unique. Which of two values counts would differ between programs."""
    out: dict[str, Any] = {}
    for key, value in pairs:
        if key in out:
            raise ValueError(f"key {key[:100]!r} occurs twice in the same object")
        out[key] = value
    return out


def _no_constants(token: str) -> Any:
    raise ValueError(f"{token} is not a JSON number")

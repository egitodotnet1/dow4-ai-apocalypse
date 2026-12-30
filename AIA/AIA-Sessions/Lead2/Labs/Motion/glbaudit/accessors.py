"""Buffers, buffer views and accessors: from file bytes to checked NumPy arrays.

JSON numbers are hostile until proven otherwise. Sizes and offsets are compared as
Python integers, so nothing can overflow, and nothing is allocated before the file
is known to contain that much data.

Problems are raised as :class:`DataError`. Only the caller knows which clip, node
or mesh suffers, so the caller turns them into an ``Issue`` through :class:`IssueLog`.
"""
from __future__ import annotations

import base64
import binascii
import contextlib
import reprlib
from dataclasses import dataclass, replace
from typing import Any, Callable, Iterator

import numpy as np

from .glb import GlbFile, make_issue
from .interfaces import Issue

#: componentType -> (name, little-endian dtype, divisor of the normalized form)
COMPONENTS: dict[int, tuple[str, str, float]] = {
    5120: ("BYTE", "<i1", 127.0),
    5121: ("UNSIGNED_BYTE", "<u1", 255.0),
    5122: ("SHORT", "<i2", 32767.0),
    5123: ("UNSIGNED_SHORT", "<u2", 65535.0),
    5125: ("UNSIGNED_INT", "<u4", 4294967295.0),
    5126: ("FLOAT", "<f4", 1.0),
}
FLOAT = 5126
UNSIGNED = (5121, 5123, 5125)
SMALL_INTEGERS = (5120, 5121, 5122, 5123)          # the types that may be normalized

#: type -> (rows, columns); glTF stores matrices column by column
SHAPES = {"SCALAR": (1, 1), "VEC2": (2, 1), "VEC3": (3, 1), "VEC4": (4, 1),
          "MAT2": (2, 2), "MAT3": (3, 3), "MAT4": (4, 4)}

COMPRESSED_VIEW = ("EXT_meshopt_compression", "KHR_meshopt_compression")

#: An accessor without data means zeros. No file size limits its count, so this does (240 MB as float64).
MAX_IMPLICIT_VALUES = 30_000_000


class DataError(Exception):
    """Data that cannot be used, and why. ``file_wide`` errors do not belong to a single clip, node or mesh."""

    def __init__(self, code: str, message: str, pointer: str, file_wide: bool = False):
        super().__init__(message)
        self.code, self.message, self.pointer, self.file_wide = code, message, pointer, file_wide


class IssueLog:
    """Issues in the order they were found, each one once."""

    def __init__(self) -> None:
        self._issues: dict[Issue, Issue] = {}               # as it was found first -> as it is told, see ``widen``

    def add(self, code: str, message: str, pointer: str, **where: Any) -> Issue:
        issue = make_issue(code, message, pointer, **where)
        self._issues.setdefault(issue, issue)
        return issue

    def report(self, error: DataError, prefix: str = "", **where: Any) -> Issue:
        """Record an error for the clip, node, path or mesh it affects; ``prefix`` names it in words.

        One damaged buffer can affect thousands of channels. It is one defect, so it
        is recorded once, and everything affected refers to the same Issue.
        """
        if error.file_wide:
            return self.add(error.code, error.message, error.pointer)
        return self.add(error.code, prefix + error.message, error.pointer, **where)

    def widen(self, first: Issue, **where: Any) -> Issue:
        """The same defect affects another place as well. An issue only names a clip, node, path or mesh if there is no other, so what differs
        is dropped. ``first``: the issue as ``add`` returned it. Returns it as it is told now."""
        told = self._issues[first]
        self._issues[first] = told = replace(told, **{key: None for key, value in where.items() if getattr(told, key) != value})
        return told

    def all(self) -> tuple[Issue, ...]:
        return tuple(dict.fromkeys(self._issues.values()))


# ============================================================== JSON values
_SHORT = reprlib.Repr()
_SHORT.maxstring = _SHORT.maxother = 100


def brief(value: Any) -> str:
    """A JSON value for a message. It may be megabytes long, or an integer Python refuses to print."""
    if type(value) is int and value.bit_length() > 100:
        return f"{'-' if value < 0 else ''}(an integer with {value.bit_length()} bits)"
    return _SHORT.repr(value)


def index_in(value: Any, size: int) -> bool:
    """True for a JSON integer in 0 .. size-1. ``True`` and ``1.0`` are not integers in glTF."""
    return type(value) is int and 0 <= value < size


def finite_numbers(value: Any, count: int) -> np.ndarray | None:
    """A JSON array of exactly ``count`` numbers as float64, or None.

    Numbers beyond the range of a 32-bit float are refused: every renderer would turn them into infinity.
    """
    if not isinstance(value, list) or len(value) != count:
        return None
    if any(type(v) not in (int, float) for v in value):
        return None
    try:
        out = np.array([float(v) for v in value])
    except OverflowError:                              # an integer with hundreds of digits
        return None
    return out if (np.abs(out) <= np.finfo(np.float32).max).all() else None


# ================================================================ accessors
@dataclass(frozen=True)
class View:
    """A validated bufferView."""

    index: int
    buffer: int
    offset: int
    length: int
    stride: int | None


@dataclass(frozen=True)
class Accessor:
    """The validated description of an accessor. Reading the data is a separate step."""

    index: int
    type: str
    component: int
    normalized: bool
    count: int
    view: View | None
    offset: int
    sparse: Any                                        # the unchecked JSON of accessor.sparse, or None
    min: Any
    max: Any

    @property
    def pointer(self) -> str:
        return f"/accessors/{self.index}"

    def __str__(self) -> str:
        return f"{self.type} of {'normalized ' if self.normalized else ''}{COMPONENTS[self.component][0]}"


def _layout(kind: str, component: int) -> tuple[np.dtype, int, int, int, int]:
    """dtype, rows, columns, distance between columns, element size.

    Every matrix column starts on a 4-byte boundary, so small matrices contain padding bytes.
    """
    dtype = np.dtype(COMPONENTS[component][1])
    rows, columns = SHAPES[kind]
    column = rows * dtype.itemsize
    if columns > 1:
        column = (column + 3) // 4 * 4
    return dtype, rows, columns, column, column * columns


class AccessorReader:
    """Reads accessors of one file. Data can only be read inside ``with reader.open():``."""

    def __init__(self, file: GlbFile, log: IssueLog):
        self._file, self._log, self._json = file, log, file.json
        self._read: Callable[[int, int], bytes] | None = None
        self._buffers: dict[int, tuple[bytes | None, int, int] | DataError] = {}

    @contextlib.contextmanager
    def open(self) -> Iterator["AccessorReader"]:
        with self._file.reading() as read:
            self._read = read
            try:
                yield self
            finally:
                self._read = None

    # -- description -----------------------------------------------------------
    def accessor(self, index: Any, pointer: str) -> Accessor:
        """Validate accessor ``index``. ``pointer`` is the place that refers to it."""
        accessors = self._json.get("accessors", [])
        if not index_in(index, len(accessors)):
            raise DataError("accessor.index_out_of_range", f"accessor {brief(index)} does not exist, the file "
                                                           f"has {len(accessors)}", pointer)
        data, where = accessors[index], f"/accessors/{index}"
        component, kind, count = data.get("componentType"), data.get("type"), data.get("count")
        normalized, offset = data.get("normalized", False), data.get("byteOffset", 0)
        if type(component) is not int or component not in COMPONENTS:
            raise DataError("accessor.bad_component_type", f"accessor {index} has the unknown componentType "
                                                           f"{brief(component)}", f"{where}/componentType")
        if type(normalized) is not bool:
            raise DataError("accessor.bad_component_type", f"accessor {index}: normalized must be true or false, not "
                                                           f"{brief(normalized)}", f"{where}/normalized")
        if normalized and component not in SMALL_INTEGERS:
            raise DataError("accessor.bad_component_type", f"accessor {index}: only integers of 8 or 16 bits can be normalized",
                            f"{where}/normalized")
        if not isinstance(kind, str) or kind not in SHAPES:
            raise DataError("accessor.bad_type", f"accessor {index} has the unknown type {brief(kind)}",
                            f"{where}/type")
        for name, value, least in (("count", count, 1), ("byteOffset", offset, 0)):
            if type(value) is not int or value < least:
                raise DataError("accessor.out_of_bounds", f"accessor {index}: {name} is {brief(value)}, it must be an integer of at least "
                                                          f"{least}", f"{where}/{name}")
        view = self._view(data["bufferView"], f"{where}/bufferView") if "bufferView" in data else None
        result = Accessor(index, kind, component, normalized, count, view, offset, data.get("sparse"),
                          data.get("min"), data.get("max"))
        if view is None:
            if count * SHAPES[kind][0] * SHAPES[kind][1] > MAX_IMPLICIT_VALUES:
                raise DataError("accessor.out_of_bounds", f"accessor {index} announces {brief(count)} elements but has "
                                                          "no data", f"{where}/count")
        elif count:
            self._check_range(result, view)
        return result

    def _check_range(self, acc: Accessor, view: View) -> None:
        dtype, _, _, _, size = _layout(acc.type, acc.component)
        stride = size if view.stride is None else view.stride
        if stride < size:
            raise DataError("bufferview.bad_stride", f"bufferView {view.index} has byteStride {stride}, less than the "
                                                     f"{size} bytes of one element of accessor {acc.index} ({acc})",
                            f"/bufferViews/{view.index}/byteStride")
        end = acc.offset + stride * (acc.count - 1) + size
        if end > view.length:
            raise DataError("accessor.out_of_bounds", f"accessor {acc.index} ({brief(acc.count)} x {acc}) needs "
                                                      f"{brief(end)} bytes, bufferView {view.index} has {view.length}",
                            acc.pointer)
        if acc.offset % dtype.itemsize or (view.offset + acc.offset) % dtype.itemsize:
            raise DataError("accessor.misaligned", f"accessor {acc.index} starts at byte {view.offset + acc.offset} of "
                                                   f"its buffer, which is not a multiple of its {dtype.itemsize}-byte "
                                                   "components", f"{acc.pointer}/byteOffset")

    def _view(self, index: Any, pointer: str) -> View:
        views = self._json.get("bufferViews", [])
        if not index_in(index, len(views)):
            raise DataError("bufferview.out_of_bounds", f"bufferView {brief(index)} does not exist, the file has "
                                                        f"{len(views)}", pointer)
        data, where = views[index], f"/bufferViews/{index}"
        extensions = data.get("extensions")
        for name in COMPRESSED_VIEW:
            if isinstance(extensions, dict) and name in extensions:
                raise DataError("extension.geometry_compressed", f"bufferView {index} is compressed with {name}, "
                                                                 "which this tool cannot decode",
                                f"{where}/extensions/{name}")
        buffer, offset, length = data.get("buffer"), data.get("byteOffset", 0), data.get("byteLength")
        if not index_in(buffer, len(self._json.get("buffers", []))):
            raise DataError("bufferview.out_of_bounds", f"bufferView {index} refers to buffer {brief(buffer)}, which "
                                                        "does not exist", f"{where}/buffer")
        for name, value, least in (("byteOffset", offset, 0), ("byteLength", length, 1)):
            if type(value) is not int or value < least:
                raise DataError("bufferview.out_of_bounds", f"bufferView {index}: {name} is {brief(value)}, it must be "
                                                            f"an integer of at least {least}", f"{where}/{name}")
        declared = self._buffer(buffer)[1]
        if offset + length > declared:
            raise DataError("bufferview.out_of_bounds", f"bufferView {index} ends at byte {brief(offset + length)}, "
                                                        f"buffer {buffer} has {brief(declared)}", where)
        stride = data.get("byteStride")
        if "byteStride" in data and (type(stride) is not int or not 4 <= stride <= 252 or stride % 4):
            raise DataError("bufferview.bad_stride", f"bufferView {index} has byteStride {brief(stride)}, allowed are "
                                                     "multiples of 4 from 4 to 252", f"{where}/byteStride")
        return View(index, buffer, offset, length, stride)

    # -- buffers ---------------------------------------------------------------
    def _buffer(self, index: int) -> tuple[bytes | None, int, int]:
        """Embedded data (None: the BIN chunk), announced length, length that really exists."""
        if index not in self._buffers:
            try:
                self._buffers[index] = self._load_buffer(index)
            except DataError as exc:
                self._buffers[index] = exc
        entry = self._buffers[index]
        if isinstance(entry, DataError):
            raise entry
        return entry

    def _load_buffer(self, index: int) -> tuple[bytes | None, int, int]:
        data, where = self._json["buffers"][index], f"/buffers/{index}"
        length, content = data.get("byteLength"), None
        if type(length) is not int or length < 1:
            raise DataError("buffer.too_short", f"buffer {index}: byteLength is {brief(length)}, it must be a positive "
                                                "integer", f"{where}/byteLength", file_wide=True)
        if "uri" in data:
            content = self._decode_uri(index, data["uri"], f"{where}/uri")
        elif index > 0 or not self._file.has_bin:
            raise DataError("buffer.missing_bin", f"buffer {index} has no uri and "
                            + ("only buffer 0 can use the binary chunk" if index else "the file has no binary chunk"),
                            where, file_wide=True)
        available = self._file.bin_length if content is None else len(content)
        if available < length:
            self._log.report(self._too_short(index, length, available))
        return content, length, available

    @staticmethod
    def _too_short(index: int, declared: int, available: int) -> DataError:
        return DataError("buffer.too_short", f"buffer {index} announces {brief(declared)} bytes, only {available} "
                                             "exist", f"/buffers/{index}", file_wide=True)

    @staticmethod
    def _decode_uri(index: int, uri: Any, pointer: str) -> bytes:
        if not isinstance(uri, str) or not uri[:5].lower() == "data:":
            raise DataError("buffer.external_uri", f"buffer {index} is stored outside the GLB ({brief(uri)}); "
                                                   "external files are not read", pointer, file_wide=True)
        head, comma, body = uri.partition(",")
        try:
            if not comma or not head.lower().endswith(";base64"):
                raise ValueError("it is not base64 encoded")
            return base64.b64decode(body, validate=True)
        except (ValueError, binascii.Error) as exc:
            raise DataError("buffer.bad_data_uri", f"the data URI of buffer {index} cannot be decoded: {exc}", pointer,
                            file_wide=True) from None

    def _bytes(self, view: View, offset: int, length: int) -> bytes:
        content, declared, available = self._buffer(view.buffer)
        start = view.offset + offset
        if start + length > available:
            raise self._too_short(view.buffer, declared, available)
        if content is not None:
            return content[start:start + length]
        assert self._read is not None, "accessor data was requested outside 'with reader.open()'"
        return self._read(start, length)

    # -- data ------------------------------------------------------------------
    def raw(self, acc: Accessor) -> np.ndarray:
        """Stored values: (count, rows) for scalars and vectors, (count, row, column) for matrices."""
        dtype, rows, columns, _, size = _layout(acc.type, acc.component)
        if acc.view is None or not acc.count:
            values = np.zeros((acc.count, columns, rows), dtype)
        else:
            values = self._elements(acc, acc.view, acc.offset, acc.count, acc.view.stride or size)
        if acc.sparse is not None:
            values = self._substitute(acc, values)
        return values[:, 0, :] if columns == 1 else values.transpose(0, 2, 1)

    def _elements(self, acc: Accessor, view: View, offset: int, count: int, stride: int) -> np.ndarray:
        dtype, rows, columns, column, size = _layout(acc.type, acc.component)
        data = self._bytes(view, offset, stride * (count - 1) + size)
        return np.ndarray((count, columns, rows), dtype, data, 0, (stride, column, dtype.itemsize))

    def _substitute(self, acc: Accessor, base: np.ndarray) -> np.ndarray:
        """Apply accessor.sparse: a few elements replace those of the base data (or of zeros)."""
        where = f"{acc.pointer}/sparse"

        def invalid(message: str, pointer: str = where) -> DataError:
            return DataError("accessor.sparse_invalid", f"accessor {acc.index}, sparse data: {message}", pointer)

        sparse = acc.sparse if isinstance(acc.sparse, dict) else {}
        count, indices, values = sparse.get("count"), sparse.get("indices"), sparse.get("values")
        if not isinstance(indices, dict) or not isinstance(values, dict):
            raise invalid("indices and values are required")
        if type(count) is not int or not 1 <= count <= acc.count:
            raise invalid(f"count is {brief(count)}, it must be an integer from 1 to {acc.count}", f"{where}/count")
        component = indices.get("componentType")
        if type(component) is not int or component not in UNSIGNED:
            raise invalid(f"the indices have componentType {brief(component)}, they must be unsigned integers",
                          f"{where}/indices/componentType")

        def part(name: str, data: dict[str, Any], like: Accessor) -> np.ndarray:
            view, offset = self._view(data.get("bufferView"), f"{where}/{name}/bufferView"), data.get("byteOffset", 0)
            dtype, _, _, _, size = _layout(like.type, like.component)
            if type(offset) is not int or offset < 0 or offset + size * count > view.length:
                raise invalid(f"the {name} (offset {brief(offset)}, {size * count} bytes) do not fit into bufferView "
                              f"{view.index} with {view.length} bytes", f"{where}/{name}")
            if (view.offset + offset) % dtype.itemsize:
                raise invalid(f"the {name} are not aligned to {dtype.itemsize} bytes", f"{where}/{name}")
            return self._elements(like, view, offset, count, size)

        scalar = Accessor(acc.index, "SCALAR", component, False, count, None, 0, None, None, None)
        positions = part("indices", indices, scalar)[:, 0, 0].astype(np.int64)
        if positions[-1] >= acc.count or (np.diff(positions) <= 0).any():
            raise invalid(f"the indices must increase strictly and stay below {acc.count}", f"{where}/indices")
        out = base.copy()
        out[positions] = part("values", values, acc)
        return out

    def floats(self, acc: Accessor, raw: np.ndarray | None = None, non_finite: str = "accessor.non_finite"
               ) -> np.ndarray:
        """The values as float64, normalized integers converted with the formulas of glTF 2.0, 3.6.2.2."""
        raw = self.raw(acc) if raw is None else raw
        with np.errstate(invalid="ignore"):            # NumPy would warn about some NaNs; they are reported below
            out = raw.astype(np.float64)
        if acc.component == FLOAT:
            bad = ~np.isfinite(out).all(axis=tuple(range(1, out.ndim)))
            if bad.any():
                raise DataError(non_finite, f"accessor {acc.index} contains NaN or infinity in {int(bad.sum())} of "
                                            f"{acc.count} elements, first in element {int(bad.argmax())}", acc.pointer)
        elif acc.normalized:
            out = np.maximum(out / COMPONENTS[acc.component][2], -1.0)
        return out

    def check_minmax(self, acc: Accessor, raw: np.ndarray, **where: Any) -> list[Issue]:
        """Warn when the stored bounds are wrong: engines take bounding boxes and clip lengths from them. Returns the warnings."""
        found: list[Issue] = []
        if not len(raw):
            return found
        for name, stated, actual in (("min", acc.min, raw.min(axis=0)), ("max", acc.max, raw.max(axis=0))):
            if stated is None:
                continue
            values, actual = finite_numbers(stated, len(actual)), actual.astype(np.float64)
            # Exporters print bounds as shortened decimals, so rounding in the sixth digit is no defect.
            slack = 1e-6 + 1e-5 * float(np.abs(actual).max())
            if values is None or not np.allclose(values, actual, rtol=0.0, atol=slack):
                shown = [float(f"{v:.7g}") for v in actual]
                found.append(self._log.add("accessor.minmax_mismatch", f"accessor {acc.index} states {name} {brief(stated)}, the "
                                                                       f"data has {shown}", f"{acc.pointer}/{name}", **where))
        return found

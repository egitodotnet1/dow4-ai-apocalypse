"""Read-only Relic SGA reader for Dawn of War 1 (SGA v2) and Dawn of War II / Chaos Rising /
Retribution (SGA v5). Archives are opened read-only and treated as data; nothing is run.

    python -I sga_read.py info    <archive.sga>
    python -I sga_read.py list    <archive.sga> [glob ...]
    python -I sga_read.py extract <archive.sga> [glob ...] --out DIR [--no-drive] [--quiet]
    python -I sga_read.py verify  <archive.sga|folder> [...]

glob: fnmatch, case-insensitive, against the full path inside the archive ('/' == '\\').
extract writes <out>/<drive alias>/<path> (alias usually "data"); --no-drive drops the alias.
Every file is checked on read: unpacked size against the table and CRC-32 against the value
stored in front of the file's data.

Shared layout (little-endian):
  0x00 char[8] "_ARCHIVE", 0x08 u16 major, u16 minor, 0x0C u8[16] file MD5,
  0x1C u16[64] archive name (UTF-16LE), 0x9C u8[16] header MD5, 0xAC u32 data header size
  v2 (DoW1):  0xB0 u32 data offset; data header starts at 0xB4.
  v5 (DoW2):  0xB0 u32 data offset, 0xB4 u32 data header offset (the header sits at the END
              of the file), 0xB8 u32 platform (1).
  Data header (offsets inside it are relative to its own start):
    u32 toc_off, u16 toc_n, u32 folder_off, u16 folder_n, u32 file_off, u16 file_n,
    u32 string_off, u16 string_n
  drive 138 B: char[64] alias, char[64] name, u16 first_folder, last_folder, first_file,
               last_file, root_folder (last = exclusive)
  folder 12 B: u32 name off (full path from the drive root; '' = root), u16 first_sub,
               last_sub, first_file, last_file
  file v2 20 B: u32 name off, u32 flags (0 stored, 0x10/0x20 zlib), u32 data off, u32 stored,
               u32 size
  file v5 22 B: u32 name off, u32 data off, u32 stored, u32 size, u32 unix time,
               u16 flags (0x100 or 0x200 on every file seen; zlib when stored != size)
  In front of each file's data: v2 264 B = char[256] name, u32 time, u32 CRC-32;
                                v5 260 B = char[256] name, u32 CRC-32.
  Data offsets in file entries are relative to the archive's data offset.
"""
import argparse
import fnmatch
import os
import struct
import sys
import time
import zlib

sys.dont_write_bytecode = True

MAGIC = b'_ARCHIVE'


class SgaError(Exception):
    pass


def _cstr(b):
    return b.split(b'\0', 1)[0].decode('latin-1')


class Entry:
    __slots__ = ('index', 'alias', 'path', 'flags', 'offset', 'stored', 'size', 'mtime')

    def __init__(self, **kw):
        for k, v in kw.items():
            setattr(self, k, v)


class Sga:
    def __init__(self, path):
        self.path = path
        self.f = open(path, 'rb')
        try:
            self._parse()
        except Exception:
            self.f.close()
            raise

    def close(self):
        self.f.close()

    def __enter__(self):
        return self

    def __exit__(self, *a):
        self.close()

    def _parse(self):
        f = self.f
        f.seek(0, 2)
        self.file_size = f.tell()
        f.seek(0)
        h = f.read(0xBC)
        if len(h) < 0xB4 or h[:8] != MAGIC:
            raise SgaError('%s: not an SGA archive' % self.path)
        self.major, self.minor = struct.unpack_from('<HH', h, 8)
        self.archive_name = h[0x1C:0x9C].decode('utf-16-le', 'replace').split('\0', 1)[0]
        self.dh_size = struct.unpack_from('<I', h, 0xAC)[0]
        if self.major == 2:
            self.data_offset = struct.unpack_from('<I', h, 0xB0)[0]
            self.dh_offset = 0xB4
            self.pre, fsize = 264, 20
        elif self.major == 5:
            self.data_offset, self.dh_offset, self.platform = struct.unpack_from('<III', h, 0xB0)
            self.pre, fsize = 260, 22
        else:
            raise SgaError('%s: SGA version %d.%d not supported (2 and 5 only)' % (self.path, self.major, self.minor))
        if self.dh_offset + self.dh_size > self.file_size or self.data_offset > self.file_size:
            raise SgaError('%s: header points past the end of the file' % self.path)
        f.seek(self.dh_offset)
        dh = f.read(self.dh_size)
        (toc_off, toc_n, fo_off, fo_n, fi_off, fi_n, s_off, s_n) = struct.unpack_from('<IHIHIHIH', dh, 0)
        for off, n, sz in ((toc_off, toc_n, 138), (fo_off, fo_n, 12), (fi_off, fi_n, fsize)):
            if off + n * sz > len(dh):
                raise SgaError('%s: table runs past the data header' % self.path)
        strings = dh[s_off:]

        def s(o):
            e = strings.find(b'\0', o)
            if e < 0:
                raise SgaError('%s: bad string offset %d' % (self.path, o))
            return strings[o:e].decode('latin-1')

        self.counts = dict(drives=toc_n, folders=fo_n, files=fi_n, strings=s_n)
        folders = [struct.unpack_from('<IHHHH', dh, fo_off + i * 12) for i in range(fo_n)]
        folders = [(s(t[0]),) + t[1:] for t in folders]
        raw = []
        for i in range(fi_n):
            o = fi_off + i * fsize
            if self.major == 2:
                no, flags, doff, stored, size = struct.unpack_from('<5I', dh, o)
                mt = None
            else:
                no, doff, stored, size, mt, flags = struct.unpack_from('<5IH', dh, o)
            raw.append((s(no), flags, doff, stored, size, mt))
        self.entries, self.problems = [], []
        owner = [False] * fi_n
        for i in range(toc_n):
            o = toc_off + i * 138
            alias = _cstr(dh[o:o + 64])
            ff, lf, _fi, _li, _root = struct.unpack_from('<5H', dh, o + 128)
            for k in range(ff, min(lf, fo_n)):
                fname, _fs, _ls, a, b = folders[k]
                for j in range(a, min(b, fi_n)):
                    if owner[j]:
                        self.problems.append('file #%d listed twice' % j)
                        continue
                    owner[j] = True
                    name, flags, doff, stored, size, mt = raw[j]
                    self.entries.append(Entry(index=j, alias=alias, path=(fname + '\\' + name) if fname else name,
                                              flags=flags, offset=doff, stored=stored, size=size, mtime=mt))
        if not all(owner):
            self.problems.append('%d file entries belong to no folder' % owner.count(False))
        self.entries.sort(key=lambda e: e.index)

    def crc_stored(self, e):
        if e.offset < self.pre:
            return None
        self.f.seek(self.data_offset + e.offset - 4)
        return struct.unpack('<I', self.f.read(4))[0]

    def read(self, e, check=True):
        a = self.data_offset + e.offset
        if a + e.stored > self.file_size:
            raise SgaError('%s: data runs past the end of the archive' % e.path)
        self.f.seek(a)
        rawb = self.f.read(e.stored)
        # v2: flags 0x10/0x20 = zlib. v5: flags seen are 0x100 / 0x200 on every file (both
        # zlib-capable); a file is packed when its stored size differs from its real size.
        packed = (e.flags != 0) if self.major == 2 else (e.stored != e.size)
        if packed:
            if self.major == 2 and e.flags not in (0x10, 0x20):
                raise SgaError('%s: unknown flags 0x%X' % (e.path, e.flags))
            data = zlib.decompress(rawb)
        else:
            data = rawb
        if len(data) != e.size:
            raise SgaError('%s: unpacked %d bytes, table says %d' % (e.path, len(data), e.size))
        if check:
            c = self.crc_stored(e)
            if c is not None and c != (zlib.crc32(data) & 0xFFFFFFFF):
                raise SgaError('%s: CRC-32 mismatch' % e.path)
        return data

    def match(self, globs):
        if not globs:
            return list(self.entries)
        pats = [g.replace('\\', '/').lower() for g in globs]
        return [e for e in self.entries if any(fnmatch.fnmatchcase(e.path.replace('\\', '/').lower(), p) for p in pats)]


def _archives(paths):
    for p in paths:
        if os.path.isdir(p):
            for root, dirs, files in os.walk(p):
                dirs.sort()
                for fn in sorted(files):
                    if fn.lower().endswith('.sga'):
                        yield os.path.join(root, fn)
        else:
            yield p


def cmd_info(a):
    with Sga(a.archive) as s:
        print('file          %s (%d bytes)' % (os.path.abspath(a.archive), s.file_size))
        print('version       %d.%d' % (s.major, s.minor))
        print('archive name  %s' % s.archive_name)
        print('data header   %d bytes at 0x%X; data at 0x%X' % (s.dh_size, s.dh_offset, s.data_offset))
        print('tables        %s' % s.counts)
        fl = {}
        for e in s.entries:
            fl[e.flags] = fl.get(e.flags, 0) + 1
        print('flags         %s' % ', '.join('0x%X: %d' % kv for kv in sorted(fl.items())))
        print('files         %d, %d bytes unpacked, %d stored' % (len(s.entries), sum(e.size for e in s.entries), sum(e.stored for e in s.entries)))
        for p in s.problems:
            print('PROBLEM       %s' % p)


def cmd_list(a):
    with Sga(a.archive) as s:
        sel = s.match(a.globs)
        for e in sel:
            print('%10d %10d  0x%-3X %s' % (e.size, e.stored, e.flags, e.path))
        print('# %d of %d files, %d bytes unpacked' % (len(sel), len(s.entries), sum(e.size for e in sel)))


def cmd_extract(a):
    src_dir = os.path.dirname(os.path.abspath(a.archive)).lower()
    out = os.path.abspath(a.out)
    if (out.lower() + os.sep).startswith(src_dir + os.sep):
        raise SystemExit('refusing to write inside the archive\'s own folder')
    with Sga(a.archive) as s:
        sel = s.match(a.globs)
        n = nb = 0
        bad = []
        for e in sel:
            parts = ([] if a.no_drive else [e.alias or 'data']) + e.path.split('\\')
            if any(p in ('', '.', '..') or ':' in p for p in parts):
                bad.append('unsafe path %r' % e.path)
                continue
            dst = os.path.join(out, *parts)
            try:
                data = s.read(e)
            except (SgaError, zlib.error) as ex:
                bad.append('%s: %s' % (e.path, ex))
                continue
            os.makedirs(os.path.dirname(dst), exist_ok=True)
            with open(dst, 'wb') as fo:
                fo.write(data)
            if e.mtime:
                try:
                    os.utime(dst, (e.mtime, e.mtime))
                except OSError:
                    pass
            n += 1
            nb += len(data)
            if not a.quiet:
                print('%10d  %s' % (len(data), dst))
        for b in bad:
            print('FAIL %s' % b)
        print('# %s (v%d): %d of %d files written to %s, %d bytes; %d failures' % (
            os.path.basename(a.archive), s.major, n, len(sel), out, nb, len(bad)))
        if bad:
            sys.exit(1)


def cmd_verify(a):
    total = 0
    for arc in _archives(a.paths):
        t0 = time.time()
        with Sga(arc) as s:
            bad = []
            for e in s.entries:
                try:
                    s.read(e)
                except (SgaError, zlib.error) as ex:
                    bad.append('%s: %s' % (e.path, ex))
            print('%-40s v%d files %6d ok %6d bad %d problems %d (%.1fs)' % (
                os.path.basename(arc), s.major, len(s.entries), len(s.entries) - len(bad), len(bad), len(s.problems), time.time() - t0))
            for b in bad[:10]:
                print('   BAD %s' % b)
            total += len(bad) + len(s.problems)
    print('# %s' % ('all good' if not total else '%d problems' % total))


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split('\n\n')[0])
    sub = ap.add_subparsers(dest='cmd', required=True)
    p = sub.add_parser('info'); p.add_argument('archive'); p.set_defaults(fn=cmd_info)
    p = sub.add_parser('list'); p.add_argument('archive'); p.add_argument('globs', nargs='*'); p.set_defaults(fn=cmd_list)
    p = sub.add_parser('extract'); p.add_argument('archive'); p.add_argument('globs', nargs='*')
    p.add_argument('--out', required=True); p.add_argument('--no-drive', action='store_true')
    p.add_argument('--quiet', action='store_true'); p.set_defaults(fn=cmd_extract)
    p = sub.add_parser('verify'); p.add_argument('paths', nargs='+'); p.set_defaults(fn=cmd_verify)
    a = ap.parse_args(argv)
    try:
        a.fn(a)
    except SgaError as ex:
        raise SystemExit('error: %s' % ex)


if __name__ == '__main__':
    main()

r"""ua_attrib.py - text parser / inheritance resolver for Dawn of War 1 attribute
.lua files (Ultimate Apocalypse), plus the Imperial Guard JSON export.

Never executes Lua: every file is tokenised and interpreted as data.  Supported
statements are the ones the Relic AttributeEditor / Corsix Mod Studio write:

    GameData = Inherit([[ebps\races\guard\troops\x.nil]])
    GameData["a"]["b"] = Reference([[ebpextensions\health_ext.lua]])
    GameData["a"]["b"]["c"] = 12.5 | "string" | [[string]] | true | false | nil | {}
    MetaData = InheritMeta(...) / MetaData[...] = {...}          (ignored)

Semantics (same as the game's attribute loader):
  * Inherit(p)   -> GameData starts as a deep copy of p's fully resolved GameData
                    (Inherit([[]]) = empty root table)
  * Reference(p) -> the sub-table becomes a deep copy of p's resolved GameData; the
                    path is kept as the key "$REF" (Corsix convention)
  * later assignments override; "= nil" deletes
  * x.nil / x.lua / x.rgd all name the same blueprint: x.lua is used (x.rgd is the
    compiled binary, not decoded here)

usage (python -I):
  ua_attrib.py export <attrib_root> <out_data_dir> [ua_list.txt]
        write data/ig/... + data/ig_index.json  (listing: marks which files have an .rgd)
  ua_attrib.py show <attrib_root> <rel_path> [key.path]  print a resolved file (or one subtree)
  ua_attrib.py chain <attrib_root> <rel_path>            print the inheritance chain
  ua_attrib.py parsecheck <attrib_root>                  parse + resolve every staged .lua, report failures
"""
import os
import re
import sys
import json
import copy
import collections

# --------------------------------------------------------------------------- tokens

TOKEN_RX = re.compile(r"""
    (?P<ws>[ \t\r\n\f\v]+)
  | (?P<lcomment>--\[(?P<lceq>=*)\[.*?\](?P=lceq)\])
  | (?P<comment>--[^\n]*)
  | (?P<lstring>\[(?P<lseq>=*)\[.*?\](?P=lseq)\])
  | (?P<number>0[xX][0-9a-fA-F]+|(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?)
  | (?P<name>[A-Za-z_][A-Za-z0-9_]*)
  | (?P<string>"(?:[^"\\\n]|\\.)*"|'(?:[^'\\\n]|\\.)*')
  | (?P<op>\.\.\.|\.\.|==|~=|<=|>=|[=\[\]{}(),;.:+\-*/%^#<>])
""", re.S | re.X)

ESCAPES = {"n": "\n", "t": "\t", "r": "\r", "a": "\a", "b": "\b", "f": "\f", "v": "\v",
           "\\": "\\", '"': '"', "'": "'", "\n": "\n"}


def unescape(body):
    out, i, n = [], 0, len(body)
    while i < n:
        c = body[i]
        if c != "\\":
            out.append(c)
            i += 1
            continue
        i += 1
        if i >= n:
            break
        c = body[i]
        if c in ESCAPES:
            out.append(ESCAPES[c])
            i += 1
        elif c.isdigit():
            j = i
            while j < n and j < i + 3 and body[j].isdigit():
                j += 1
            out.append(chr(int(body[i:j])))
            i = j
        else:
            out.append(c)
            i += 1
    return "".join(out)


class LuaSyntaxError(Exception):
    pass


def tokenize(text):
    toks = []
    pos, n = 0, len(text)
    line = 1
    while pos < n:
        m = TOKEN_RX.match(text, pos)
        if not m:
            raise LuaSyntaxError(f"line {line}: cannot tokenise {text[pos:pos+30]!r}")
        kind = m.lastgroup
        s = m.group(0)
        if kind in ("lceq", "lseq"):
            kind = "lcomment" if s.startswith("--") else "lstring"
        if kind == "lstring":
            eq = len(m.group("lseq") or "")
            body = s[2 + eq:-(2 + eq)]
            if body.startswith("\r\n"):
                body = body[2:]
            elif body.startswith("\n"):
                body = body[1:]
            toks.append(("str", body, line))
        elif kind == "string":
            toks.append(("str", unescape(s[1:-1]), line))
        elif kind == "number":
            if s.lower().startswith("0x"):
                toks.append(("num", int(s, 16), line))
            elif any(ch in s for ch in ".eE"):
                toks.append(("num", float(s), line))
            else:
                toks.append(("num", int(s), line))
        elif kind == "name":
            toks.append(("name", s, line))
        elif kind == "op":
            toks.append(("op", s, line))
        line += s.count("\n")
        pos = m.end()
    toks.append(("eof", None, line))
    return toks


# --------------------------------------------------------------------------- parser
# AST:  ("lit", value) ("call", fname, [args]) ("table", [(keyexpr|None, valexpr)])
#       ("neg", expr) ("var", name, [keys...]) ("concat", a, b)
# stmt: ("assign", (name, [keyexprs]), expr, line) | ("call", expr, line)

class Parser:
    def __init__(self, toks):
        self.t = toks
        self.i = 0

    def peek(self, k=0):
        return self.t[self.i + k]

    def next(self):
        tok = self.t[self.i]
        self.i += 1
        return tok

    def accept(self, kind, val=None):
        tok = self.t[self.i]
        if tok[0] == kind and (val is None or tok[1] == val):
            self.i += 1
            return tok
        return None

    def expect(self, kind, val=None):
        tok = self.accept(kind, val)
        if tok is None:
            got = self.t[self.i]
            raise LuaSyntaxError(f"line {got[2]}: expected {val or kind}, got {got[1]!r}")
        return tok

    def chunk(self):
        stmts = []
        while self.peek()[0] != "eof":
            if self.accept("op", ";"):
                continue
            stmts.append(self.statement())
        return stmts

    def statement(self):
        line = self.peek()[2]
        self.accept("name", "local")
        tok = self.expect("name")
        name = tok[1]
        keys = []
        while True:
            if self.accept("op", "["):
                keys.append(self.expr())
                self.expect("op", "]")
            elif self.peek()[0] == "op" and self.peek()[1] == "." and self.peek(1)[0] == "name":
                self.next()
                keys.append(("lit", self.next()[1]))
            else:
                break
        if self.accept("op", "="):
            return ("assign", (name, keys), self.expr(), line)
        if self.peek()[0] == "op" and self.peek()[1] == "(" or self.peek()[0] == "str":
            return ("call", ("call", name, self.args()), line)
        got = self.peek()
        raise LuaSyntaxError(f"line {got[2]}: unexpected {got[1]!r} after {name}")

    def args(self):
        if self.peek()[0] == "str":
            return [("lit", self.next()[1])]
        if self.peek()[0] == "op" and self.peek()[1] == "{":
            return [self.table()]
        self.expect("op", "(")
        out = []
        if not self.accept("op", ")"):
            out.append(self.expr())
            while self.accept("op", ","):
                out.append(self.expr())
            self.expect("op", ")")
        return out

    def expr(self):
        left = self.simple()
        while self.peek()[0] == "op" and self.peek()[1] == "..":
            self.next()
            left = ("concat", left, self.simple())
        return left

    def simple(self):
        tok = self.peek()
        if tok[0] == "num":
            self.next()
            return ("lit", tok[1])
        if tok[0] == "str":
            self.next()
            return ("lit", tok[1])
        if tok[0] == "op" and tok[1] == "-":
            self.next()
            return ("neg", self.simple())
        if tok[0] == "op" and tok[1] == "{":
            return self.table()
        if tok[0] == "op" and tok[1] == "(":
            self.next()
            e = self.expr()
            self.expect("op", ")")
            return e
        if tok[0] == "name":
            self.next()
            if tok[1] == "nil":
                return ("lit", None)
            if tok[1] == "true":
                return ("lit", True)
            if tok[1] == "false":
                return ("lit", False)
            nxt = self.peek()
            if (nxt[0] == "op" and nxt[1] in ("(", "{")) or nxt[0] == "str":
                return ("call", tok[1], self.args())
            keys = []
            while True:
                if self.accept("op", "["):
                    keys.append(self.expr())
                    self.expect("op", "]")
                elif self.peek()[0] == "op" and self.peek()[1] == "." and self.peek(1)[0] == "name":
                    self.next()
                    keys.append(("lit", self.next()[1]))
                else:
                    break
            return ("var", tok[1], keys)
        raise LuaSyntaxError(f"line {tok[2]}: unexpected token {tok[1]!r}")

    def table(self):
        self.expect("op", "{")
        fields = []
        while not self.accept("op", "}"):
            if self.accept("op", "["):
                k = self.expr()
                self.expect("op", "]")
                self.expect("op", "=")
                fields.append((k, self.expr()))
            elif self.peek()[0] == "name" and self.peek(1)[0] == "op" and self.peek(1)[1] == "=":
                k = ("lit", self.next()[1])
                self.next()
                fields.append((k, self.expr()))
            else:
                fields.append((None, self.expr()))
            if not (self.accept("op", ",") or self.accept("op", ";")):
                self.expect("op", "}")
                break
        return ("table", fields)


def parse_text(text):
    return Parser(tokenize(text)).chunk()


# --------------------------------------------------------------------------- paths

ATTRIB_DIRS = ("ebps", "sbps", "weapon", "research", "abilities", "addons", "ebpextensions",
               "sbpextensions", "tables", "racebps", "formations", "requirements", "tuning",
               "modifiers", "test_folder")
PATH_VALUE_RX = re.compile(
    r"^(?:(?:data[\\/]+)?attrib[\\/]+)?(?:" + "|".join(ATTRIB_DIRS) + r"|type_[a-z_]+)[\\/].+\.(?:lua|nil|rgd)$", re.I)


def norm_rel(p):
    """'Ebps\\Races\\Guard\\x.nil' -> 'ebps/races/guard/x.nil'
    (a leading 'Data\\attrib\\' or 'attrib\\', which a few UA values carry, is dropped)"""
    p = p.strip().replace("\\", "/").lower()
    p = re.sub(r"/+", "/", p)
    if p.startswith("./"):
        p = p[2:]
    if p.startswith("data/attrib/"):
        p = p[12:]
    if p.startswith("attrib/"):
        p = p[7:]
    return p


def base_of(rel):
    rel = norm_rel(rel)
    for ext in (".lua", ".nil", ".rgd"):
        if rel.endswith(ext):
            return rel[: -len(ext)]
    return rel


def is_path_value(v):
    return isinstance(v, str) and bool(PATH_VALUE_RX.match(v.strip()))


OTHER_RACE_PREFIX = ("space_marine", "marines_", "marine_", "chaos_", "eldar_", "dark_eldar",
                     "inquisition", "ork_", "orks_", "sisters_", "tau_", "necron", "daemon",
                     "tyranid", "sob_")


def race_of(rel):
    rel = norm_rel(rel)
    m = re.match(r"^(?:ebps|sbps)/races/([^/]+)/", rel)
    if m:
        return m.group(1)
    name = rel.rsplit("/", 1)[-1]
    if name.startswith(("guard_", "addon_guard_")):
        return "guard"
    for p in OTHER_RACE_PREFIX:
        if name.startswith(p):
            return p.rstrip("_")
    return "neutral"


# Which race(s) this run exports. Default = the Imperial Guard (unchanged behaviour).
# Set UA_RACES=chaos,daemons (comma list) to export other races; folder names as in UA's
# ebps/sbps/races/<folder>/, name prefixes as UA uses them for research/abilities/weapons/addons.
RACE_DEFS = {
    "guard":   ("guard",   ("guard_",)),
    "chaos":   ("chaos",   ("chaos_",)),
    "daemons": ("daemons", ("daemon_", "daemons_")),
    "eldar":   ("eldar",   ("eldar_",)),
    "tau":     ("tau",     ("tau_",)),
    "necrons": ("necrons", ("necron_", "necrons_")),
}
HOME_RACES = [r.strip() for r in os.environ.get("UA_RACES", "guard").split(",") if r.strip()]
OUT_TAG = os.environ.get("UA_OUT_TAG", "ig" if HOME_RACES == ["guard"] else "_".join(HOME_RACES))
# race_of() tags that count as "home" (not another race's file)
HOME_TAGS = set()
for _r in HOME_RACES:
    _folder, _prefs = RACE_DEFS[_r]
    HOME_TAGS.add(_folder)
    HOME_TAGS.update(p.rstrip("_") for p in _prefs)
    HOME_TAGS.update(p.rstrip("_") for p in OTHER_RACE_PREFIX if any(q.startswith(p) for q in _prefs))


def _seed_rx():
    folders = "|".join(re.escape(RACE_DEFS[r][0]) for r in HOME_RACES)
    prefs = "|".join(re.escape(p) for r in HOME_RACES for p in RACE_DEFS[r][1])
    return re.compile(rf"^((ebps|sbps)/races/({folders})/|(research|abilities|weapon)/({prefs})|addons/(addon_)?({prefs}))")


IG_SEED_RX = _seed_rx()   # name kept; for the default run it is the Guard pattern


def is_ig_seed(rel):
    return bool(IG_SEED_RX.match(norm_rel(rel)))


# --------------------------------------------------------------------------- store

class AttribStore:
    """Files under <attrib_root> (the folder that holds ebps/, sbps/, weapon/ ...)."""

    def __init__(self, root):
        self.root = root
        self.files = {}  # rel (lower, '/') -> real path
        for dp, dn, fn in os.walk(root):
            for f in fn:
                full = os.path.join(dp, f)
                rel = os.path.relpath(full, root).replace("\\", "/").lower()
                self.files[rel] = full
        self._parsed = {}
        self._resolved = {}

    def find(self, ref):
        """blueprint reference -> rel path of the .lua (or None).  Returns (rel, kind)
        kind: 'lua' | 'rgd' (only the binary exists) | None"""
        b = base_of(ref)
        if b + ".lua" in self.files:
            return b + ".lua", "lua"
        if b + ".rgd" in self.files:
            return b + ".rgd", "rgd"
        return None, None

    def lua_files(self):
        return sorted(r for r in self.files if r.endswith(".lua"))

    def parse(self, rel):
        if rel not in self._parsed:
            with open(self.files[rel], "rb") as fh:
                raw = fh.read()
            if raw.startswith(b"\xef\xbb\xbf"):
                raw = raw[3:]
            text = raw.decode("utf-8", errors="replace") if _looks_utf8(raw) else raw.decode("cp1252", errors="replace")
            self._parsed[rel] = parse_text(text)
        return self._parsed[rel]

    def raw_lines(self, rel):
        with open(self.files[rel], "rb") as fh:
            raw = fh.read()
        return raw.decode("utf-8", errors="replace").splitlines()

    # ---------------------------------------------------------------- resolution
    def resolve(self, rel, _stack=()):
        """Return a Resolved record for a .lua blueprint (rel = 'ebps/.../x.lua')."""
        rel = norm_rel(rel)
        if rel in self._resolved:
            return self._resolved[rel]
        if rel in _stack:
            raise RecursionError("inheritance cycle: " + " -> ".join(_stack + (rel,)))
        rec = Resolved(rel)
        stack = _stack + (rel,)
        try:
            stmts = self.parse(rel)
        except (LuaSyntaxError, OSError) as e:
            rec.errors.append(f"parse error: {e}")
            rec.data = {}
            self._resolved[rel] = rec
            return rec
        env = {"GameData": {}}
        for st in stmts:
            try:
                if st[0] == "assign":
                    (name, keys), expr, line = st[1], st[2], st[3]
                    if name in ("MetaData",):
                        continue
                    if name != "GameData":
                        rec.warnings.append(f"line {line}: assignment to {name} ignored")
                        continue
                    if not keys:
                        val = self.eval(expr, rec, stack, top=True)
                        env["GameData"] = val if isinstance(val, dict) else {}
                        continue
                    keyvals = [self.eval(k, rec, stack) for k in keys]
                    val = self.eval(expr, rec, stack)
                    self.assign(env["GameData"], keyvals, val, rec, line)
                else:
                    rec.warnings.append(f"line {st[2]}: bare call ignored")
            except RecursionError as e:
                rec.errors.append(str(e))
        rec.data = env["GameData"]
        self._resolved[rel] = rec
        return rec

    def eval(self, expr, rec, stack, top=False):
        kind = expr[0]
        if kind == "lit":
            return expr[1]
        if kind == "neg":
            v = self.eval(expr[1], rec, stack)
            return -v if isinstance(v, (int, float)) else v
        if kind == "concat":
            return f"{self.eval(expr[1], rec, stack)}{self.eval(expr[2], rec, stack)}"
        if kind == "table":
            out, auto = {}, 1
            for k, v in expr[1]:
                if k is None:
                    out[auto] = self.eval(v, rec, stack)
                    auto += 1
                else:
                    out[self.eval(k, rec, stack)] = self.eval(v, rec, stack)
            return out
        if kind == "call":
            fname, args = expr[1], expr[2]
            argv = [self.eval(a, rec, stack) for a in args]
            target = argv[0] if argv else ""
            if fname in ("InheritMeta",):
                return {}
            if fname in ("Inherit", "Reference"):
                if not target:
                    if fname == "Inherit":
                        rec.chain_root = True
                    return {}
                found, ftype = self.find(target)
                if fname == "Inherit":
                    rec.parent = norm_rel(target)
                else:
                    rec.references.append(norm_rel(target))
                if found is None:
                    rec.missing.append(norm_rel(target))
                    out = {}
                elif ftype == "rgd":
                    rec.rgd_only.append(found)
                    out = {}
                else:
                    sub = self.resolve(found, stack)
                    rec.absorb(sub, as_parent=(fname == "Inherit"))
                    out = copy.deepcopy(sub.data)
                if fname == "Reference":
                    out["$REF"] = target.replace("/", "\\")
                return out
            rec.warnings.append(f"unknown function {fname}() ignored")
            return None
        if kind == "var":
            rec.warnings.append(f"variable read {expr[1]} not supported")
            return None
        raise ValueError(kind)

    @staticmethod
    def assign(root, keys, val, rec, line):
        t = root
        for k in keys[:-1]:
            nxt = t.get(k)
            if not isinstance(nxt, dict):
                rec.warnings.append(f"line {line}: created missing table {k!r} on the way to {keys!r}")
                nxt = {}
                t[k] = nxt
            t = nxt
        last = keys[-1]
        if val is None:
            t.pop(last, None)
        else:
            t[last] = val


def _looks_utf8(raw):
    try:
        raw.decode("utf-8")
        return True
    except UnicodeDecodeError:
        return False


class Resolved:
    def __init__(self, rel):
        self.rel = rel
        self.data = None
        self.parent = None          # direct Inherit target (normalised, as written)
        self.chain = [rel]          # self, parent, grandparent ... (real .lua rels)
        self.chain_root = False     # True when the chain ends in Inherit([[]])
        self.references = []        # Reference(...) targets used directly in this file
        self.all_refs = set()       # every file pulled in (Inherit + Reference, transitively)
        self.missing = []           # referenced but absent
        self.rgd_only = []          # referenced, only the binary .rgd exists
        self.errors = []
        self.warnings = []

    def absorb(self, sub, as_parent):
        if as_parent:
            self.chain = [self.rel] + sub.chain
            self.chain_root = sub.chain_root
        self.all_refs.add(sub.rel)
        self.all_refs |= sub.all_refs
        self.missing += [m for m in sub.missing if m not in self.missing]
        self.rgd_only += [m for m in sub.rgd_only if m not in self.rgd_only]
        self.errors += [f"via {sub.rel}: {e}" for e in sub.errors]

    @property
    def status(self):
        if self.errors:
            return "failed"
        if self.rgd_only or any(m not in KNOWN_GAPS for m in self.missing):
            return "partial"
        if self.missing:
            return "resolved_known_gap"
        return "resolved"


# templates UA does not ship (they live in the base game's archives).  A file whose only
# missing pieces are listed here is complete for every field it sets itself.
KNOWN_GAPS = {
    "squadtrooper/squad_trooper.nil":
        "base-game template for squad_loadout_ext.trooper_base / squad_leader_detail.leader; "
        "UA's own template files set its only used field ('type') right after the Reference, "
        "and every squad sets type itself",
}


# --------------------------------------------------------------------------- walking helpers

def walk_values(node, path=()):
    if isinstance(node, dict):
        for k, v in node.items():
            yield from walk_values(v, path + (k,))
    else:
        yield path, node


def path_values(node):
    return sorted({norm_rel(v) for _, v in walk_values(node) if is_path_value(v)})


def get(node, dotted, default=None):
    cur = node
    for part in dotted.split("."):
        if not isinstance(cur, dict) or part not in cur:
            return default
        cur = cur[part]
    return cur


# --------------------------------------------------------------------------- dependency scan (extractor)

# bare blueprint names (no folder, no extension) that point at other attrib files
BARE_REF_RULES = {
    "fired_projectile": ("ebps/game/projectiles/", "ebps/game/", "ebps/"),
    "projectile_name": ("ebps/game/projectiles/", "ebps/game/", "ebps/"),
    "child_ability_name": ("abilities/",),
    "spawned_entity_name": ("ebps/game/", "ebps/races/guard/", "ebps/"),
    "deep_strike_object_name": ("ebps/game/deepstrike/", "ebps/game/", "ebps/"),
}


def raw_deps(store, rel):
    """structural (Inherit/Reference), value (attrib path strings) and bare-name refs
    of one file, from its text only (no resolution)."""
    structural, values, bare = [], [], []

    def visit(expr):
        k = expr[0]
        if k == "call":
            if expr[1] in ("Inherit", "Reference") and expr[2] and expr[2][0][0] == "lit" and expr[2][0][1]:
                structural.append(norm_rel(expr[2][0][1]))
            for a in expr[2]:
                visit(a)
        elif k == "lit":
            if is_path_value(expr[1]):
                values.append(norm_rel(expr[1]))
        elif k == "table":
            for kk, vv in expr[1]:
                if kk is not None:
                    visit(kk)
                visit(vv)
        elif k in ("neg",):
            visit(expr[1])
        elif k == "concat":
            visit(expr[1])
            visit(expr[2])

    for st in store.parse(rel):
        if st[0] == "assign":
            if st[1][0] == "MetaData":
                continue
            visit(st[2])
            keys = st[1][1]
            if keys and keys[-1][0] == "lit" and keys[-1][1] in BARE_REF_RULES and st[2][0] == "lit":
                v = st[2][1]
                if isinstance(v, str) and v.strip() and not re.search(r"[\\/.]", v):
                    bare.append((keys[-1][1], v.strip().lower()))
        else:
            visit(st[1])
    return structural, values, bare


def bare_index(paths):
    idx = collections.defaultdict(list)
    for r in paths:
        if r.endswith((".lua", ".rgd")):
            idx[r.rsplit("/", 1)[-1][:-4]].append(r[:-4] + ".lua")
    return idx


def resolve_bare(idx, key, name):
    cands = sorted(set(idx.get(name, ())))
    for prefix in BARE_REF_RULES[key]:
        for c in cands:
            if c.startswith(prefix):
                return c
    return None


def scan_dependencies(store, archive_has, archive_paths=()):
    """archive_has(rel) -> True if that exact rel file exists in the archive;
    archive_paths = every attrib rel path in the archive (for bare-name lookups).
    Returns the files still to extract so that every IG-scoped blueprint resolves,
    plus the IG scope itself (seeds + everything they point at, not cascading
    through other races' files)."""
    parse_errors = {}
    deps_cache = {}
    bidx = bare_index(list(store.files) + list(archive_paths))
    unresolved_bare = set()

    def deps(rel):
        if rel not in deps_cache:
            try:
                st, vals, bare = raw_deps(store, rel)
            except LuaSyntaxError as e:
                parse_errors[rel] = str(e)
                st, vals, bare = [], [], []
            for key, name in bare:
                hit = resolve_bare(bidx, key, name)
                if hit:
                    vals.append(hit)
                else:
                    unresolved_bare.add(f"{key}={name}")
            deps_cache[rel] = (st, vals)
        return deps_cache[rel]

    def locate(ref):
        """-> ('staged', rel) | ('archive', rel_lua) | ('rgd', rel_rgd) | ('absent', ref)"""
        b = base_of(ref)
        if b + ".lua" in store.files:
            return "staged", b + ".lua"
        if archive_has(b + ".lua"):
            return "archive", b + ".lua"
        if b + ".rgd" in store.files or archive_has(b + ".rgd"):
            return "rgd", b + ".rgd"
        return "absent", ref

    missing, rgd_only, absent = set(), set(), set()
    ig = set(r for r in store.lua_files() if is_ig_seed(r))
    borrowed = set()
    queue = sorted(ig)
    seen_local = set()

    def ancestors(rel):
        """structural closure (Inherit + Reference) of one staged file"""
        out, todo = [], [rel]
        while todo:
            r = todo.pop()
            if r in seen_local:
                continue
            seen_local.add(r)
            out.append(r)
            for s in deps(r)[0]:
                where, f = locate(s)
                if where == "staged":
                    todo.append(f)
                elif where == "archive":
                    missing.add(f)
                elif where == "rgd":
                    rgd_only.add(f)
                else:
                    absent.add(f)
        return out

    while queue:
        rel = queue.pop()
        seen_local = set()
        for anc in ancestors(rel):
            for v in deps(anc)[1]:
                where, f = locate(v)
                if f in ig:
                    continue
                other = race_of(f) not in (HOME_TAGS | {"neutral"})
                if other and rel in borrowed:
                    continue          # do not cascade through another race's files
                if where == "absent":
                    absent.add(f)
                    continue
                if where == "rgd":
                    rgd_only.add(f)
                    continue
                if where == "archive":
                    missing.add(f)
                    continue
                ig.add(f)
                if other:
                    borrowed.add(f)
                queue.append(f)
    return {
        "scanned": len(deps_cache),
        "ig_scoped": sorted(ig),
        "borrowed": sorted(borrowed),
        "missing": sorted(missing),
        "rgd_only": sorted(rgd_only),
        "absent": sorted(absent),
        "unresolved_bare_names": sorted(unresolved_bare),
        "parse_errors": parse_errors,
    }


# --------------------------------------------------------------------------- export

CATEGORY_OF = {"ebps": "ebps", "sbps": "sbps", "weapon": "weapon", "research": "research",
               "abilities": "abilities", "addons": "addons"}


def category(rel):
    return CATEGORY_OF.get(norm_rel(rel).split("/", 1)[0])


def archive_paths_from_listing(listing):
    """attrib-relative lower-case paths of every file in the archive (from 7z l -slt)"""
    if not listing:
        return None
    import importlib.util
    sys.dont_write_bytecode = True   # no .pyc next to the tools
    spec = importlib.util.spec_from_file_location(
        "ua_attrib_list", os.path.join(os.path.dirname(os.path.abspath(__file__)), "ua_attrib_list.py"))
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    pre = mod.PREFIX
    return {f["low"][len(pre):] for f in mod.load(listing) if f["low"].startswith(pre)}


def export(attrib_root, out_dir, listing=None):
    store = AttribStore(attrib_root)
    arch = archive_paths_from_listing(listing)
    scan = scan_dependencies(store, (lambda rel: rel in arch) if arch else (lambda rel: False),
                             arch or ())
    ig = [r for r in scan["ig_scoped"] if category(r)]
    used_names = collections.defaultdict(set)
    index = {"attrib_root": attrib_root, "counts": {}, "entities": {}}
    stats = collections.Counter()
    for rel in sorted(ig):
        cat = category(rel)
        rec = store.resolve(rel)
        name = rel.rsplit("/", 1)[-1][:-4]
        key = name
        if key in used_names[cat]:
            key = rel[len(cat) + 1:-4].replace("/", "__")
        used_names[cat].add(key)
        has_rgd = ((rel[:-4] + ".rgd") in arch) if arch else None
        doc = {
            "name": name,
            "category": cat,
            "file": rel.replace("/", "\\"),
            "seed": is_ig_seed(rel),
            "race_folder": race_of(rel),
            "status": rec.status,
            "has_rgd_in_archive": has_rgd,
            "inherit_chain": [c.replace("/", "\\") for c in rec.chain],
            "chain_ends_at_root": rec.chain_root,
            "references": sorted(r.replace("/", "\\") for r in rec.all_refs - set(rec.chain)),
            "missing": rec.missing,
            "known_gap_notes": {m: KNOWN_GAPS[m] for m in rec.missing if m in KNOWN_GAPS},
            "rgd_only": rec.rgd_only,
            "errors": rec.errors,
            "warnings": rec.warnings[:50],
            "GameData": rec.data,
        }
        d = os.path.join(out_dir, OUT_TAG, cat)
        os.makedirs(d, exist_ok=True)
        with open(os.path.join(d, key + ".json"), "w", encoding="utf-8") as fh:
            json.dump(doc, fh, indent=1, ensure_ascii=False, default=str)
        stats[(cat, rec.status)] += 1
        index["entities"][f"{cat}/{key}"] = {
            "file": doc["file"], "status": rec.status, "seed": doc["seed"], "has_rgd": has_rgd,
            "parent": rec.parent, "chain_len": len(rec.chain), "json": f"{OUT_TAG}/{cat}/{key}.json",
            "missing": rec.missing, "errors": rec.errors,
        }
    for (cat, st), n in sorted(stats.items()):
        index["counts"].setdefault(cat, {})[st] = n
    index["absent_from_archive"] = scan["absent"]
    index["rgd_only_refs"] = scan["rgd_only"]
    index["parse_errors"] = scan["parse_errors"]
    index["borrowed_from_other_races"] = scan["borrowed"]
    with open(os.path.join(out_dir, f"{OUT_TAG}_index.json"), "w", encoding="utf-8") as fh:
        json.dump(index, fh, indent=1, ensure_ascii=False, default=str)
    return index, store


# --------------------------------------------------------------------------- cli

def _jsonable(x):
    return json.dumps(x, indent=1, ensure_ascii=False, default=str)


def main():
    a = sys.argv[1:]
    if not a:
        print(__doc__)
        return 1
    if a[0] == "export":
        index, _ = export(a[1], a[2], a[3] if len(a) > 3 else None)
        print(_jsonable(index["counts"]))
        print("absent:", len(index["absent_from_archive"]), "rgd_only:", len(index["rgd_only_refs"]),
              "parse_errors:", len(index["parse_errors"]))
    elif a[0] == "show":
        store = AttribStore(a[1])
        rel, kind = store.find(a[2])
        rec = store.resolve(rel)
        node = get(rec.data, a[3]) if len(a) > 3 else rec.data
        print(_jsonable({"file": rel, "status": rec.status, "chain": rec.chain, "missing": rec.missing,
                         "errors": rec.errors, "data": node}))
    elif a[0] == "parsecheck":
        # parse + resolve every staged .lua (not only the IG scope) and report problems
        store = AttribStore(a[1])
        bad, roots, depth = {}, collections.Counter(), collections.Counter()
        for rel in store.lua_files():
            try:
                stmts = store.parse(rel)
            except LuaSyntaxError as e:
                bad[rel] = str(e)
                continue
            for st in stmts:
                if st[0] == "assign" and st[1][0] == "GameData" and not st[1][1]:
                    arg = st[2][2][0][1] if st[2][0] == "call" and st[2][2] else None
                    roots["Inherit([[]])" if not arg else "Inherit(parent)"] += 1
            rec = store.resolve(rel)
            if rec.errors:
                bad[rel] = "; ".join(rec.errors)

        def ref_depth(node, d=0):
            m = d
            if isinstance(node, dict):
                dd = d + 1 if "$REF" in node else d
                for v in node.values():
                    m = max(m, ref_depth(v, dd))
                m = max(m, dd)
            return m
        for rel in store.lua_files():
            if rel not in bad:
                depth[ref_depth(store.resolve(rel).data)] += 1
        print(_jsonable({"lua_files": len(store.lua_files()), "failed": bad, "root_statements": roots,
                         "max_nested_Reference_depth_histogram": dict(sorted(depth.items()))}))
    elif a[0] == "chain":
        store = AttribStore(a[1])
        rel, kind = store.find(a[2])
        rec = store.resolve(rel)
        print("\n".join(rec.chain), "\nroot:", rec.chain_root, "\nmissing:", rec.missing)
    return 0


if __name__ == "__main__":
    sys.exit(main() or 0)

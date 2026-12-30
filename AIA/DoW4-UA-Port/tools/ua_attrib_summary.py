r"""ua_attrib_summary.py - readable Imperial Guard tables (data/ig_summary.md) from the
resolved JSON written by ua_attrib.py export.

Reads only: data/ig/**/*.json, data/ig_index.json, the English .ucs string tables and
(for the worked examples) the staged attribute .lua files as plain text.

usage:
  python -I ua_attrib_summary.py <data_dir> <locale_english_dir> <attrib_root> [rgd_spotcheck.json]
"""
import os
import re
import sys
import json
import collections

BS = "\\"


# --------------------------------------------------------------------------- basics

def norm(p):
    p = (p or "").strip().replace(BS, "/").lower()
    p = re.sub(r"/+", "/", p)
    if p.startswith("data/attrib/"):
        p = p[12:]
    if p.startswith("attrib/"):
        p = p[7:]
    return p


def table_values(t):
    """string values of a slot table (squad_table, research_table, addons ...), no $REF"""
    if not isinstance(t, dict):
        return []
    return [v for k, v in sorted(t.items()) if k != "$REF" and isinstance(v, str) and v.strip()]


def base(p):
    p = norm(p)
    for ext in (".lua", ".nil", ".rgd"):
        if p.endswith(ext):
            p = p[: -len(ext)]
    return p


def bn(p):
    return base(p).rsplit("/", 1)[-1] if p else ""


def ref_of(x):
    if isinstance(x, dict):
        return norm(x.get("$REF", ""))
    if isinstance(x, str):
        return norm(x)
    return ""


def g(node, dotted, default=None):
    cur = node
    for part in dotted.split("."):
        if not isinstance(cur, dict) or part not in cur:
            return default
        cur = cur[part]
    return cur


def num(v, nd=2):
    if v is None or v == "":
        return "-"
    if isinstance(v, bool):
        return "yes" if v else "no"
    if isinstance(v, float):
        if abs(v - round(v)) < 1e-4:
            return str(int(round(v)))
        s = f"{v:.{nd}f}".rstrip("0").rstrip(".")
        return s
    return str(v)


def md(s):
    return str(s).replace("|", "/").replace("\n", " ")


def table(headers, rows):
    out = ["| " + " | ".join(headers) + " |", "|" + "|".join("---" for _ in headers) + "|"]
    for r in rows:
        out.append("| " + " | ".join(md(c) for c in r) + " |")
    return "\n".join(out)


# --------------------------------------------------------------------------- UCS

def load_ucs(folder):
    strings = {}
    if not folder or not os.path.isdir(folder):
        return strings
    for f in sorted(os.listdir(folder)):
        if not f.lower().endswith(".ucs"):
            continue
        raw = open(os.path.join(folder, f), "rb").read()
        try:
            text = raw.decode("utf-16")
        except UnicodeDecodeError:
            text = raw.decode("utf-8", "replace")
        for line in text.splitlines():
            m = re.match(r"^\s*(\d+)\s*\t?(.*)$", line)
            if m and m.group(2).strip():
                strings.setdefault(int(m.group(1)), m.group(2).strip())
    return strings


class Names:
    def __init__(self, ucs):
        self.ucs = ucs

    def text(self, sid):
        if not isinstance(sid, str) or not sid.strip():
            return None
        sid = sid.strip()
        m = re.match(r"^\$(\d+)$", sid)
        if m:
            n = int(m.group(1))
            if n == 0:
                return None
            return self.ucs.get(n, f"${n} (not in UA locale)")
        return sid  # UA sometimes typed the text itself

    def ui(self, gd, path="ui_info"):
        return self.text(g(gd, path + ".screen_name_id"))


# --------------------------------------------------------------------------- data access

class IG:
    def __init__(self, data_dir):
        self.data_dir = data_dir
        self.index = json.load(open(os.path.join(data_dir, "ig_index.json"), encoding="utf-8"))
        self.docs = {}       # (cat, key) -> doc
        self.by_file = {}    # normalised rel path -> doc
        self.by_base = collections.defaultdict(list)
        for key, meta in self.index["entities"].items():
            cat, name = key.split("/", 1)
            doc = json.load(open(os.path.join(data_dir, meta["json"]), encoding="utf-8"))
            doc["_key"] = key
            self.docs[(cat, name)] = doc
            self.by_file[norm(doc["file"])] = doc
            self.by_base[(cat, bn(doc["file"]))].append(doc)

    def cat(self, cat):
        return sorted((d for (c, _), d in self.docs.items() if c == cat), key=lambda d: d["file"])

    def find(self, path, cat=None):
        """path as written in the data -> (doc, note).  Falls back to the same file
        name inside the IG data when the written path does not exist."""
        if not path:
            return None, None
        p = norm(path)
        for cand in (base(p) + ".lua",):
            if cand in self.by_file:
                raw = path.strip().replace(BS, "/").lower()
                if raw.startswith("data/attrib/"):
                    return self.by_file[cand], f"path written with a 'Data\\attrib\\' prefix ({path})"
                return self.by_file[cand], None
        c = cat or p.split("/", 1)[0]
        hits = self.by_base.get((c, bn(p)), [])
        if len(hits) == 1:
            return hits[0], f"path in data ({path}) does not exist; matched by file name"
        return None, f"dangling reference {path}"


# --------------------------------------------------------------------------- interpretation helpers

def cost_of(tc):
    tc = tc or {}
    c = tc.get("cost", {}) if isinstance(tc, dict) else {}
    out = {k: c.get(k, 0) for k in ("requisition", "power", "population", "faith", "souls")}
    out["time"] = tc.get("time_seconds", 0) if isinstance(tc, dict) else 0
    return out


def cost_str(c, with_time=True, mult=1):
    parts = []
    for k, lab in (("requisition", "R"), ("power", "P"), ("population", "Pop"), ("faith", "F"), ("souls", "S")):
        v = c.get(k) or 0
        if v:
            parts.append(f"{num(v * mult)}{lab}")
    s = " ".join(parts) if parts else "0"
    if with_time and c.get("time"):
        s += f" / {num(c['time'] * mult)}s"
    return s


def requirements(req_table):
    """non-'none' requirement entries -> list of dicts"""
    out = []
    if not isinstance(req_table, dict):
        return out
    for k in sorted(req_table, key=lambda x: (len(x), x)):
        v = req_table[k]
        if not isinstance(v, dict):
            continue
        kind = bn(ref_of(v))
        if kind in ("required_none", ""):
            continue
        fields = {kk: vv for kk, vv in v.items() if kk != "$REF" and vv not in ("", 0, False, None)}
        display = bool(fields.pop("is_display_requirement", False))
        out.append({"kind": kind, "fields": fields, "display_only": display})
    return out


def req_text(r):
    k, f = r["kind"], r["fields"]
    short = {
        "required_structure": lambda: "bld " + bn(f.get("structure_name")),
        "required_research": lambda: ("NOT " if f.get("research_must_not_be_complete") else "") + "res " + bn(f.get("research_name")),
        "global_required_addon": lambda: "addon " + bn(f.get("global_addon_name")),
        "local_required_addon": lambda: "local addon " + bn(f.get("addon_name")),
        "local_required_addon_exclusive": lambda: "not with " + bn(f.get("mutually_exclusive_with")),
        "required_squad_cap": lambda: f"squad cap {num(f.get('max_squad_cap'))}",
        "required_cumulative_squad_cap": lambda: f"max {num(f.get('max_cumulative_squad_cap'))} (shared)",
        "required_structure_either": lambda: f"bld {bn(f.get('structure_name_either'))} or {bn(f.get('structure_name_or'))}",
        "required_research_either": lambda: f"res {bn(f.get('research_name_either'))} or {bn(f.get('research_name_or'))}",
        "required_structure_ratio": lambda: f"{num(f.get('this_structure_count'))} per {num(f.get('required_structure_count'))} {bn(f.get('required_structure_name'))}",
        "required_ownership": lambda: f"own {num(f.get('owned_count'))} {f.get('own_name')}",
        "required_cap": lambda: f"cap {num(f.get('max_cap'))}",
        "required_squad": lambda: f"{num(f.get('min_count'))}x squad {bn(f.get('squad_name'))}",
    }
    fn = short.get(k)
    return fn() if fn else k + str({kk: (bn(vv) if isinstance(vv, str) else num(vv)) for kk, vv in f.items()})


def gate(reqs):
    real = [r for r in reqs if not r["display_only"]]
    return "; ".join(req_text(r) for r in real) if real else "-"


# UA's own tier steps for the Guard (names from UA's .ucs: "Battle Command (Tier I)",
# "Regimental Command (Tier II)", "Full Scale War (Tier III)", "Imperial Victory (Tier IV)",
# "Apocalypse (Tier V)").  Tier 0 = needs none of them.
TIER_GATES = {"addon_guard_hq_1": 1, "addon_guard_hq_2": 2, "guard_full_scale_war": 3,
              "guard_research_strafing_run": 4, "guard_apocalypse_research": 5}
TIER_LABEL = {0: "0", 1: "I", 2: "II", 3: "III", 4: "IV", 5: "V"}


class Tiers:
    """Tier of a blueprint = highest UA tier step reachable through its enforced
    requirements, followed transitively (addon -> its own requirements -> ...)."""

    def __init__(self, ig):
        self.ig = ig
        self.memo = {}

    def reqs_of(self, doc):
        gd = doc["GameData"]
        for path in ("requirements", "requirement_ext.requirements", "squad_requirement_ext.requirements"):
            t = g(gd, path)
            if isinstance(t, dict):
                return requirements(t)
        return []

    def of_name(self, path, cat, stack):
        n = bn(path)
        t = TIER_GATES.get(n, 0)
        doc, _ = self.ig.find(path, cat)
        if doc is not None:
            t = max(t, self.of_doc(doc, stack))
        return t

    def of_doc(self, doc, stack=()):
        key = doc["_key"]
        if key in self.memo:
            return self.memo[key]
        if key in stack:
            return 0
        stack = stack + (key,)
        t = TIER_GATES.get(doc["name"], 0)
        for r in self.reqs_of(doc):
            if r["display_only"]:
                continue
            f = r["fields"]
            if r["kind"] == "required_research" and f.get("research_must_not_be_complete"):
                continue
            pairs = {"structure_name": "ebps", "research_name": "research", "global_addon_name": "addons",
                     "addon_name": "addons", "squad_name": "sbps"}
            for k, cat in pairs.items():
                if isinstance(f.get(k), str) and f.get(k):
                    t = max(t, self.of_name(f[k], cat, stack))
            for a, b, cat in (("structure_name_either", "structure_name_or", "ebps"),
                              ("research_name_either", "research_name_or", "research")):
                if isinstance(f.get(a), str) and isinstance(f.get(b), str):
                    t = max(t, min(self.of_name(f[a], cat, stack), self.of_name(f[b], cat, stack)))
        self.memo[key] = t
        return t


def tier_label(t):
    return TIER_LABEL.get(t, str(t))


USAGE = {"tp_mod_usage_addition": "+", "tp_mod_usage_multiplication": "x", "tp_mod_usage_enable": "enable ",
         "tp_mod_usage_set": "=", "tp_mod_usage_sum": "+"}


def modifier_list(mod_table):
    """modifier table (research/addon: modifier_NN = modifier) or weapon-damage style
    (modifier_NN = {max_lifetime, modifier = {...}}) -> short strings"""
    out = []
    if not isinstance(mod_table, dict):
        return out
    for k in sorted(mod_table):
        v = mod_table[k]
        if not isinstance(v, dict):
            continue
        life = None
        if "modifier" in v and isinstance(v["modifier"], dict):
            life = v.get("max_lifetime")
            v = v["modifier"]
        name = bn(ref_of(v))
        if not name or name == "no_modifier":
            continue
        usage = bn(ref_of(v.get("usage_type")))
        app = bn(ref_of(v.get("application_type"))).replace("tp_mod_apply_to_", "")
        val = v.get("value")
        tgt = v.get("target_type_name")
        s = f"{name.replace('_modifier', '')} {USAGE.get(usage, usage + ' ')}{num(val, 3)}"
        if tgt:
            s += f" on {tgt}"
        elif app and app != "entity":
            s += f" ({app})"
        if life:
            s += f" for {num(life)}s"
        out.append(s)
    return out


def armour_types(gd):
    t = gd.get("type_ext") or {}
    a1 = bn(ref_of(t.get("type_armour"))).replace("tp_", "")
    a2 = bn(ref_of(t.get("type_armour_2"))).replace("tp_", "")
    return a1, a2


SUPER_HEAVY_RX = re.compile(r"baneblade|shadowsword|stormlord|stormblade|stormsword|stormhammer|firesword|banehammer|banesword|doomhammer|hellhammer")
TITAN_RX = re.compile(r"(^|_)(titan|warhound|reaver|warlord|imperator)(_|$)")
AIR_RX = re.compile(r"valkyrie|vulture|marauder|thunderbolt|lightning")


def unit_type(doc):
    gd = doc["GameData"]
    f = norm(doc["file"])
    name = bn(f)
    a1, a2 = armour_types(gd)
    abil = [bn(v) for v in (g(gd, "ability_ext.abilities") or {}).values() if isinstance(v, str) and v]
    if "/game/projectiles/" in f:
        return "projectile"
    if "/game/deepstrike/" in f:
        return "deep-strike carrier"
    if f.startswith("ebps/environment/") or "/game/" in f:
        return "spawned object"
    if not gd.get("health_ext"):
        return "dummy/effect"
    if a1 == "titan" or TITAN_RX.search(name) and "facility" not in name:
        return "titan"
    if "/structures/" in f or a1.startswith("building"):
        return "building"
    if a1.startswith("air") or g(gd, "moving_ext.air_unit") is True or "all_aircraftproperties" in abil:
        return "aircraft"
    if SUPER_HEAVY_RX.search(name):
        return "super-heavy vehicle"
    if a1.startswith("vehicle"):
        return "vehicle"
    if a1 == "commander":
        return "infantry (commander)"
    if a1.startswith("infantry") or a1.startswith("monster"):
        return "infantry"
    return a1 or "?"


DUMMY_RX = re.compile(r"dummy_weapon|_dummy$")


def hardpoints(gd):
    """-> list of (hardpoint, [weapon rel paths in slot order])"""
    out = []
    hps = g(gd, "combat_ext.hardpoints") or {}
    for hk in sorted(hps):
        hv = hps[hk]
        if not isinstance(hv, dict):
            continue
        wt = hv.get("weapon_table") or {}
        ws = []
        for wk in sorted(wt):
            wv = wt[wk]
            if isinstance(wv, dict) and isinstance(wv.get("weapon"), str) and wv["weapon"].strip():
                ws.append(norm(wv["weapon"]))
        if ws:
            out.append((hk.replace("hardpoint_", "hp"), ws))
    return out


def weapons_text(gd):
    parts = []
    for hk, ws in hardpoints(gd):
        names = [bn(w) for w in ws]
        real = [n for n in names if not DUMMY_RX.search(n)]
        if not real:
            continue
        default = names[0] if not DUMMY_RX.search(names[0]) else "(empty)"
        opts = [n for n in real if n != default]
        s = f"{hk}: {default}"
        if opts:
            s += " (upgr: " + ", ".join(opts) + ")"
        parts.append(s)
    return "; ".join(parts) if parts else "-"


# --------------------------------------------------------------------------- provenance (worked examples)

ASSIGN_RX = re.compile(r'^\s*GameData((?:\["[^"]*"\])+)\s*=\s*(.*?)\s*$')
KEY_RX = re.compile(r'\["([^"]*)"\]')
REF_RX = re.compile(r"Reference\(\[\[([^\]]*)\]\]\)")


class Prov:
    def __init__(self, root):
        self.root = root
        self.cache = {}

    def lines(self, rel):
        rel = norm(rel)
        if rel not in self.cache:
            path = os.path.join(self.root, *rel.split("/"))
            if not os.path.exists(path) and path.endswith(".nil"):
                path = path[:-4] + ".lua"
            idx = {}
            if os.path.exists(path):
                for n, line in enumerate(open(path, encoding="utf-8", errors="replace").read().splitlines(), 1):
                    m = ASSIGN_RX.match(line)
                    if m:
                        keys = tuple(KEY_RX.findall(m.group(1)))
                        idx[keys] = (n, line.strip())
            self.cache[rel] = idx
        return self.cache[rel]

    def trace(self, rel, keys, depth=0):
        """-> list of (file, line_no, text) from the unit file down to the line that
        finally sets 'keys' (following Reference(...) templates)."""
        idx = self.lines(rel)
        keys = tuple(keys)
        best = None
        if keys in idx:
            best = ("exact", idx[keys][0], keys)
        for i in range(len(keys) - 1, 0, -1):
            pre = keys[:i]
            if pre in idx and "Reference(" in idx[pre][1]:
                if best is None or idx[pre][0] > best[1]:
                    best = ("ref", idx[pre][0], pre)
                break
        if best is None:
            return [(rel, None, "(not set in this file or any Reference it makes)")]
        kind, line, k = best
        here = (rel, line, idx[k][1])
        if kind == "exact" or depth > 6:
            return [here]
        target = REF_RX.search(idx[k][1]).group(1)
        return [here] + self.trace(target.replace(BS, "/"), keys[len(k):], depth + 1)


# --------------------------------------------------------------------------- report

def main():
    data_dir, loc_dir, attrib_root = sys.argv[1:4]
    spot = sys.argv[4] if len(sys.argv) > 4 else None
    ig = IG(data_dir)
    names = Names(load_ucs(loc_dir))
    prov = Prov(attrib_root)
    tiers = Tiers(ig)
    out = []
    w = out.append

    ebps, sbps = ig.cat("ebps"), ig.cat("sbps")
    weapons, research, abilities, addons = ig.cat("weapon"), ig.cat("research"), ig.cat("abilities"), ig.cat("addons")

    # cross references -------------------------------------------------------
    weapon_users = collections.defaultdict(set)
    for d in ebps:
        for hk, ws in hardpoints(d["GameData"]):
            for wpath in ws:
                weapon_users[base(wpath)].add(d["name"])
    squads_of_entity = collections.defaultdict(set)
    squad_info = {}
    for s in sbps:
        gd = s["GameData"]
        tr_path = g(gd, "squad_loadout_ext.trooper_base.type")
        tr_doc, tr_note = ig.find(tr_path, "ebps")
        leaders = []
        for lk, lv in sorted((g(gd, "squad_leader_ext") or {}).items()):
            if isinstance(lv, dict) and isinstance(g(lv, "leader.type"), str) and g(lv, "leader.type"):
                ld, ln = ig.find(g(lv, "leader.type"), "ebps")
                leaders.append((lk, g(lv, "leader.type"), ld, ln, cost_of(lv.get("cost_time"))))
                if ld:
                    squads_of_entity[ld["name"]].add(s["name"])
        if tr_doc:
            squads_of_entity[tr_doc["name"]].add(s["name"])
        squad_info[s["name"]] = (tr_path, tr_doc, tr_note, leaders)
    producers = collections.defaultdict(set)
    for d in ebps:
        for v in table_values(g(d["GameData"], "spawner_ext.squad_table")):
            producers[bn(v)].add(d["name"])

    def projectile_doc(name):
        if not name:
            return None
        hits = ig.by_base.get(("ebps", name.lower()), [])
        return hits[0] if hits else None

    # header -----------------------------------------------------------------
    idx = ig.index
    w("# Ultimate Apocalypse (DoW1) - Imperial Guard attribute summary\n")
    w("Generated by `tools/ua_attrib_summary.py` from the resolved JSON in `data/ig/` "
      "(written by `tools/ua_attrib.py export`). Source: archive folder "
      "`UltimateApocalypse_18955a_hotfix2/data/attrib/*.lua`, "
      "read as text; every value below is the fully resolved value (file + all `Reference(...)` "
      "templates). Names come from UA's `Locale/English/*.ucs`; `$id (not in UA locale)` means the "
      "string id is not in UA's shipped tables. Costs: R = requisition, P = power, Pop = population "
      "(UA uses it for titans / super-heavies), s = build seconds.\n")
    w("Tier = UA's own Guard tier steps (names from its .ucs): 0 = none needed, I = Battle Command "
      "(`addon_guard_hq_1`), II = Regimental Command (`addon_guard_hq_2`), III = Full Scale War "
      "(`guard_full_scale_war`), IV = Imperial Victory (`guard_research_strafing_run`), V = Apocalypse "
      "(`guard_apocalypse_research`). Worked out by following enforced requirements transitively "
      "(addon -> its requirements -> ...); for squads also the cheapest building that builds them. "
      "Armour type `armour` = UA's generic placeholder `tp_armour`.\n")
    w("## Coverage\n")
    rows = []
    for cat, cnt in sorted(idx["counts"].items()):
        rows.append([cat, sum(cnt.values()), ", ".join(f"{k}: {v}" for k, v in sorted(cnt.items()))])
    w(table(["category", "entities", "status"], rows))
    w("\n`resolved_known_gap` = everything resolved except the base-game template "
      "`squadtrooper\\squad_trooper.nil`, which UA does not ship; its only field (`type`) is set by "
      "UA's own templates and by every squad, so no value in these files depends on it.\n")
    no_rgd = sorted(k for k, v in idx["entities"].items() if v.get("has_rgd") is False)
    no_rgd_seed = [k for k in no_rgd if idx["entities"][k]["seed"]]
    no_rgd_other = [k for k in no_rgd if not idx["entities"][k]["seed"]]
    w(f"- {len(no_rgd)} exported files have **no compiled .rgd twin** in UA's archive (marked `(lua only)` "
      f"below): {len(no_rgd_seed)} are Guard campaign / single-player variants (`*_sp*`, `*_dxp3*`, "
      f"`*_advance_sp`, `*_prisoner`, ...); {len(no_rgd_other)} are projectiles / effect objects that live "
      "weapons and abilities do use (" + ", ".join(f"`{k.split('/', 1)[1]}`" for k in no_rgd_other) +
      "). Every other exported file has a .rgd with the same name.")
    if idx.get("absent_from_archive"):
        w("- References to files that exist nowhere in the archive (lua nor rgd): " +
          ", ".join(f"`{a}`" for a in idx["absent_from_archive"]))
    if idx.get("borrowed_from_other_races"):
        w("- IG files point at these other-race files (included, not followed further): " +
          ", ".join(f"`{bn(a)}`" for a in idx["borrowed_from_other_races"]))
    if spot and os.path.exists(spot):
        sp = json.load(open(spot, encoding="utf-8"))
        pairs = {k: v for k, v in sp.items() if "note" not in v}
        clean = [k for k, v in pairs.items() if not v["paths_only_in_lua"] and not v["n_numbers_not_found"]]
        w(f"- lua vs rgd spot check ({len(pairs)} pairs, byte search, not a decoder): {len(clean)} pairs have "
          "every lua path and every lua number present in the .rgd; " +
          "; ".join(f"`{bn(k)}`: {v['n_numbers_not_found']} number(s) not found ({', '.join(v['numbers_not_found_in_rgd'][:1])})"
                    for k, v in pairs.items() if k not in clean))
    w("")

    def tag(doc):
        return doc["name"] + (" (lua only)" if doc.get("has_rgd_in_archive") is False else "")

    # squads -------------------------------------------------------------------
    w("## Squads (sbps)\n")
    w("Per-model cost is the trooper entity's `cost_ext`; **squad cost = unit_min x per-model** "
      "(derived, DoW1 charges the members a squad spawns with). Leaders are bought separately "
      "(their own cost shown). Caps: squad cap / support cap usage from `squad_cap_ext`.\n")
    def squad_tier(sdoc):
        own = tiers.of_doc(sdoc)
        prods = [ig.docs.get(("ebps", p)) for p in producers.get(sdoc["name"], [])]
        prods = [tiers.of_doc(p) for p in prods if p]
        return max(own, min(prods)) if prods else own

    rows = []
    for s in sbps:
        gd = s["GameData"]
        tr_path, tr_doc, tr_note, leaders = squad_info[s["name"]]
        lo = gd.get("squad_loadout_ext") or {}
        umin, umax = lo.get("unit_min"), lo.get("unit_max")
        pc = cost_of(g(tr_doc["GameData"], "cost_ext.time_cost")) if tr_doc else None
        cap = gd.get("squad_cap_ext") or {}
        rein = cost_of(g(gd, "squad_reinforce_ext.cost"))
        lead_txt = ", ".join(f"{bn(lp)} [{cost_str(lc)}]" for lk, lp, ld, ln, lc in leaders)
        maxl = g(gd, "squad_leader_ext.max_leaders")
        reqs = requirements(g(gd, "squad_requirement_ext.requirements"))
        troop = (tr_doc["name"] if tr_doc else bn(tr_path) or "-") + (" (!)" if tr_note else "")
        rows.append([
            tag(s), names.ui(gd, "squad_ui_ext.ui_info") or "-",
            f"{num(umin)}-{num(umax)}", f"{num(maxl) if maxl else 0}: {lead_txt or '-'}",
            cost_str(pc) if pc else "-", cost_str(pc, mult=umin or 1) if pc else "-",
            cost_str(rein) if any(rein.values()) else "-",
            f"{num(cap.get('squad_cap_usage'))}/{num(cap.get('support_cap_usage'))}",
            troop, ", ".join(sorted(producers.get(s["name"], []))) or "-",
            tier_label(squad_tier(s)) + (" | " + gate(reqs) if gate(reqs) != "-" else ""),
        ])
    w(table(["squad file", "UI name", "size", "max leaders: options [cost]", "per model",
             "squad cost (derived)", "reinforce", "squad/support cap", "troop entity", "built at",
             "tier / gate"], rows))
    notes = [(s["name"], squad_info[s["name"]][2]) for s in sbps if squad_info[s["name"]][2]]
    if notes:
        w("\n(!) trooper path problems in the UA data:\n")
        for n, note in notes:
            w(f"- `{n}`: {note}")
    w("")

    # units ----------------------------------------------------------------------
    groups = collections.defaultdict(list)
    for d in ebps:
        groups[unit_type(d)].append(d)
    w("## Units (ebps, non-building)\n")
    w("Armour = `type_ext.type_armour` (UA adds a second `type_armour_2`, shown after the slash); "
      "`armour%` = `health_ext.armour`. Weapons: per hardpoint the default weapon, then upgrade "
      "options; dummy/empty slots omitted.\n")
    order = ["infantry", "infantry (commander)", "vehicle", "aircraft", "super-heavy vehicle", "titan"]
    for ut in order + sorted(k for k in groups if k not in order and k not in
                             ("building", "projectile", "spawned object", "deep-strike carrier", "dummy/effect")):
        if ut not in groups:
            continue
        w(f"### {ut} ({len(groups[ut])})\n")
        rows = []
        for d in groups[ut]:
            gd = d["GameData"]
            a1, a2 = armour_types(gd)
            c = cost_of(g(gd, "cost_ext.time_cost"))
            rows.append([
                tag(d), names.ui(gd, "ui_ext.ui_info") or "-",
                num(g(gd, "health_ext.hitpoints")), f"{a1}/{a2}", num(g(gd, "health_ext.armour")),
                num(g(gd, "moving_ext.speed_max")),
                f"{num(g(gd, 'sight_ext.sight_radius'))} ({num(g(gd, 'sight_ext.keen_sight_radius'))})",
                cost_str(c), weapons_text(gd), ", ".join(sorted(squads_of_entity.get(d["name"], []))) or "-",
            ])
        w(table(["entity", "UI name", "HP", "armour type", "armour%", "speed", "sight (keen)",
                 "cost", "weapons", "in squads"], rows))
        w("")

    # buildings ------------------------------------------------------------------
    w("## Buildings\n")
    w("Tier = UA tier step (see top); gate = the enforced (non-display) requirements as written.\n")
    rows = []
    for d in groups.get("building", []):
        gd = d["GameData"]
        a1, a2 = armour_types(gd)
        reqs = requirements(g(gd, "requirement_ext.requirements"))
        squads = [bn(v) for v in table_values(g(gd, "spawner_ext.squad_table"))]
        res = [bn(v) for v in table_values(g(gd, "research_ext.research_table"))]
        ads = [bn(v) for v in table_values(g(gd, "addon_ext.addons"))]
        rows.append([
            tag(d), names.ui(gd, "ui_ext.ui_info") or "-", num(g(gd, "health_ext.hitpoints")), f"{a1}/{a2}",
            cost_str(cost_of(g(gd, "cost_ext.time_cost"))), tier_label(tiers.of_doc(d)), gate(reqs),
            ", ".join(squads) or "-", ", ".join(res) or "-", ", ".join(ads) or "-", weapons_text(gd),
        ])
    w(table(["building", "UI name", "HP", "armour", "cost", "tier", "gate", "produces (squads)",
             "researches", "addons", "weapons"], rows))
    w("")

    other = [(ut, d) for ut in ("projectile", "deep-strike carrier", "spawned object", "dummy/effect")
             for d in groups.get(ut, [])]
    w("### Other entities (projectiles, deep-strike carriers, ability-spawned objects)\n")
    rows = []
    for ut, d in other:
        gd = d["GameData"]
        extra = []
        if g(gd, "projectile_ext.artillery.is_artillery"):
            extra.append("artillery")
        if g(gd, "projectile_ext.speed"):
            extra.append(f"speed {num(g(gd, 'projectile_ext.speed'))}")
        if g(gd, "health_ext.hitpoints"):
            extra.append(f"HP {num(g(gd, 'health_ext.hitpoints'))}")
        rows.append([tag(d), ut, d["file"], ", ".join(extra) or "-"])
    w(table(["entity", "kind", "file", "notes"], rows))
    w("")

    # weapons ----------------------------------------------------------------------
    w("## Weapons\n")
    w("Damage = `area_effect.weapon_damage.armour_damage` min-max (per shot, before armour piercing); "
      "range = min-max; AoE = `area_effect_information.radius`; indirect = the fired projectile "
      "has `projectile_ext.artillery.is_artillery = true`. Armour-piercing values are in the matrix "
      "below.\n")
    rows = []
    ap_cols = collections.OrderedDict()
    ap_rows = []
    for d in weapons:
        gd = d["GameData"]
        ad = g(gd, "area_effect.weapon_damage.armour_damage") or {}
        proj = gd.get("fired_projectile") or ""
        pdoc = projectile_doc(proj)
        indirect = bool(pdoc and g(pdoc["GameData"], "projectile_ext.artillery.is_artillery"))
        kind = "melee" if gd.get("melee_weapon") else ("indirect" if indirect else ("projectile" if proj else "direct"))
        aps = {}
        for ek, ev in (ad.get("armour_piercing_types") or {}).items():
            if isinstance(ev, dict) and ev.get("armour_type"):
                at = bn(ref_of(ev.get("armour_type"))).replace("tp_", "")
                aps[at] = ev.get("armour_piercing_value")
                ap_cols.setdefault(at, None)
        users = sorted(weapon_users.get(base(d["file"]), []))
        rows.append([
            tag(d), names.ui(gd) or "-", f"{num(ad.get('min_damage'))}-{num(ad.get('max_damage'))}",
            num(ad.get("morale_damage")), f"{num(gd.get('min_range'))}-{num(gd.get('max_range'))}",
            num(gd.get("reload_time")), num(gd.get("accuracy")), num(gd.get("accuracy_reduction_when_moving")),
            num(g(gd, "area_effect.area_effect_information.radius")), num(ad.get("armour_piercing")),
            kind + (f" ({proj})" if proj else ""), num(gd.get("setup_time")),
            ("air+ground" if gd.get("can_attack_air_units") and gd.get("can_attack_ground_units")
             else "air only" if gd.get("can_attack_air_units") else "ground"),
            ", ".join(users[:6]) + (f" +{len(users) - 6}" if len(users) > 6 else "") if users else "-",
        ])
        ap_rows.append((d, aps))
    w(table(["weapon", "UI name", "damage", "morale dmg", "range", "reload s", "accuracy",
             "acc. loss moving", "AoE radius", "base AP", "type", "setup s", "targets", "used by"], rows))
    w("")
    w("### Armour-piercing matrix (% of damage that goes through, per target armour type)\n")
    canon = ["infantry_low", "infantry_med", "infantry_high", "infantry_heavy_med", "infantry_heavy_high",
             "commander", "monster_low", "monster_med", "monster_high", "vehicle_low", "vehicle_med",
             "vehicle_high", "titan", "air_low", "air_med", "air_high", "building_low", "building_med",
             "building_high", "building_super", "daemon_low", "daemon_med", "daemon_high", "living_metal"]
    cols = [c for c in canon if c in ap_cols] + [c for c in ap_cols if c not in canon]
    abbrev = {c: re.sub(r"infantry_heavy_", "hvy_", c).replace("infantry_", "inf_").replace("vehicle_", "veh_")
              .replace("building_", "bld_").replace("monster_", "mon_").replace("daemon_", "dmn_").replace("commander", "cmdr")
              for c in cols}
    rows = [[tag(d)] + [num(aps.get(c)) if c in aps else "" for c in cols] for d, aps in ap_rows]
    w(table(["weapon"] + [abbrev[c] for c in cols], rows))
    w("\nEmpty cell = no entry for that armour type (the weapon's base AP applies).\n")

    # research ---------------------------------------------------------------------
    w("## Research\n")
    rows = []
    for d in research:
        gd = d["GameData"]
        reqs = requirements(gd.get("requirements"))
        c = cost_of(gd.get("time_cost"))
        mods = modifier_list(gd.get("modifiers"))
        rows.append([tag(d), names.ui(gd) or "-", cost_str(c, with_time=False), num(c["time"]),
                     gate(reqs), "; ".join(mods[:8]) + (f" (+{len(mods) - 8} more)" if len(mods) > 8 else "") if mods else "-"])
    w(table(["research", "UI name", "cost", "time s", "requires", "effects (modifiers)"], rows))
    w("")

    # abilities ----------------------------------------------------------------------
    w("## Abilities\n")
    rows = []
    for d in abilities:
        gd = d["GameData"]
        act = bn(ref_of(gd.get("activation"))).replace("tp_ability_activation_", "")
        ad = g(gd, "area_effect.weapon_damage.armour_damage") or {}
        mods = modifier_list(g(gd, "area_effect.weapon_damage.modifiers"))
        eff = []
        if (ad.get("max_damage") or 0) > 0:
            eff.append(f"damage {num(ad.get('min_damage'))}-{num(ad.get('max_damage'))}")
        eff += mods[:6]
        for key, lab in (("projectile_name", "projectile"), ("child_ability_name", "child"),
                         ("spawned_entity_name", "spawns")):
            if gd.get(key):
                eff.append(f"{lab} {gd[key]}")
        fc = cost_of({"cost": gd.get("fire_cost") or {}})
        rows.append([tag(d), names.ui(gd) or "-", act or "-", num(gd.get("recharge_time")),
                     num(gd.get("duration_time")), num(gd.get("range")),
                     num(g(gd, "area_effect.area_effect_information.radius")),
                     cost_str(fc, with_time=False), gate(requirements(gd.get("requirements"))),
                     "; ".join(eff) or "-"])
    w(table(["ability", "UI name", "activation", "cooldown s", "duration s", "range", "radius",
             "cost", "requires", "effect summary"], rows))
    w("")

    # addons -------------------------------------------------------------------------
    w("## Addons (building upgrades)\n")
    rows = []
    for d in addons:
        gd = d["GameData"]
        c = cost_of(gd.get("time_cost"))
        mods = modifier_list(gd.get("modifiers"))
        on = sorted(x["name"] for x in groups.get("building", []) + groups.get("titan", [])
                    if any(isinstance(v, str) and base(v) == base(d["file"])
                           for v in (g(x["GameData"], "addon_ext.addons") or {}).values()))
        rows.append([tag(d), names.ui(gd) or "-", cost_str(c), gate(requirements(gd.get("requirements"))),
                     ", ".join(on) or "-", "; ".join(mods[:6]) + (f" (+{len(mods) - 6})" if len(mods) > 6 else "") if mods else "-"])
    w(table(["addon", "UI name", "cost", "requires", "on", "effects"], rows))
    w("")

    # titans / super-heavies ----------------------------------------------------------
    w("## Titans and super-heavies (every place they appear)\n")
    fam = re.compile(r"baneblade|shadowsword|stormlord|stormblade|stormsword|stormhammer|firesword|banehammer|"
                     r"banesword|doomhammer|hellhammer|imperator|warhound|reaver|warlord|(^|_)titan(_|$|ic)|titanicus")
    rows = []
    for d in groups.get("titan", []) + groups.get("super-heavy vehicle", []):
        gd = d["GameData"]
        sq = sorted(squads_of_entity.get(d["name"], []))
        sqcap = []
        for sname in sq:
            sd = ig.docs.get(("sbps", sname))
            if sd:
                cap = sd["GameData"].get("squad_cap_ext") or {}
                sqcap.append(f"{sname} ({names.ui(sd['GameData'], 'squad_ui_ext.ui_info') or '-'}; cap {num(cap.get('squad_cap_usage'))}/{num(cap.get('support_cap_usage'))})")
        built = sorted({p for sname in sq for p in producers.get(sname, [])})
        sq_tiers = [squad_tier(ig.docs[("sbps", sname)]) for sname in sq if ("sbps", sname) in ig.docs]
        rows.append([tag(d), unit_type(d), names.ui(gd, "ui_ext.ui_info") or "-", num(g(gd, "health_ext.hitpoints")),
                     "/".join(armour_types(gd)), num(g(gd, "moving_ext.speed_max")),
                     cost_str(cost_of(g(gd, "cost_ext.time_cost"))), "; ".join(sqcap) or "-",
                     ", ".join(built) or "-", "/".join(tier_label(t) for t in sq_tiers) or "-", weapons_text(gd)])
    w(table(["entity", "kind", "UI name", "HP", "armour", "speed", "cost", "squad (UI name; caps)",
             "built at", "tier", "weapons"], rows))
    w("")
    w("Related files by name:\n")
    for cat, docs in (("sbps", sbps), ("weapon", weapons), ("abilities", abilities), ("addons", addons),
                      ("research", research), ("ebps (other)", [d for ut, d in other])):
        hits = [d["name"] for d in docs if fam.search(d["name"])]
        if hits:
            w(f"- **{cat}** ({len(hits)}): " + ", ".join(f"`{h}`" for h in hits))
    w("")

    # worked examples -----------------------------------------------------------------
    w("## Worked examples: raw lua -> resolved value\n")
    w("Each row follows one field: the line in the unit's own .lua file, then (if the value is not "
      "written there) the `Reference(...)` line and the template line that supplies it. All UA attribute "
      "files start with `GameData = Inherit([[]])` (no parent file), so templates are the only "
      "inheritance. The resolved value is what `data/ig/...json` holds.\n")

    examples = [
        ("Guardsmen squad", [
            ("sbps/races/guard/guard_squad_guardsmen.lua", ["squad_loadout_ext.unit_min", "squad_loadout_ext.unit_max",
             "squad_loadout_ext.trooper_base.type", "squad_leader_ext.max_leaders", "squad_leader_ext.leader_2.leader.type",
             "squad_cap_ext.squad_cap_usage", "squad_reinforce_ext.cost.cost.requisition", "squad_ui_ext.ui_info.screen_name_id",
             "squad_morale_ext.max", "squad_loadout_ext.cause_transformation"]),
            ("ebps/races/guard/troops/guard_infantry_guardsmen.lua", ["health_ext.hitpoints", "type_ext.type_armour",
             "moving_ext.speed_max", "sight_ext.sight_radius", "sight_ext.keen_sight_radius", "cost_ext.time_cost.cost.requisition",
             "cost_ext.time_cost.time_seconds", "combat_ext.hardpoints.hardpoint_01.weapon_table.weapon_01.weapon"]),
            ("weapon/guard_lasgun_guardsmen.lua", ["area_effect.weapon_damage.armour_damage.min_damage",
             "area_effect.weapon_damage.armour_damage.max_damage", "max_range", "reload_time", "accuracy",
             "area_effect.weapon_damage.armour_damage.armour_piercing_types.entry_01.armour_piercing_value",
             "area_effect.weapon_damage.armour_damage.armour_piercing_types.entry_10.armour_piercing_value",
             "area_effect.area_effect_information.radius"]),
        ]),
        ("Leman Russ", [
            ("sbps/races/guard/guard_squad_lemanruss.lua", ["squad_loadout_ext.unit_min", "squad_loadout_ext.trooper_base.type",
             "squad_cap_ext.support_cap_usage", "squad_cap_ext.squad_cap_usage",
             "squad_requirement_ext.requirements.required_1.addon_name"]),
            ("ebps/races/guard/troops/guard_vehicles_lemanruss.lua", ["health_ext.hitpoints", "health_ext.armour",
             "type_ext.type_armour", "moving_ext.speed_max", "sight_ext.sight_radius", "cost_ext.time_cost.cost.requisition",
             "cost_ext.time_cost.cost.power", "cost_ext.time_cost.time_seconds",
             "combat_ext.hardpoints.hardpoint_01.weapon_table.weapon_01.weapon", "health_ext.regeneration_rate"]),
        ]),
        ("Basilisk", [
            ("sbps/races/guard/guard_squad_basilisk.lua", ["squad_loadout_ext.trooper_base.type", "squad_cap_ext.support_cap_usage"]),
            ("ebps/races/guard/troops/guard_vehicles_basilisk.lua", ["health_ext.hitpoints", "type_ext.type_armour",
             "moving_ext.speed_max", "cost_ext.time_cost.cost.requisition", "cost_ext.time_cost.cost.power",
             "combat_ext.hardpoints.hardpoint_01.weapon_table.weapon_01.weapon"]),
            ("weapon/guard_earthshaker_cannon_basilisk.lua", ["area_effect.weapon_damage.armour_damage.min_damage",
             "area_effect.weapon_damage.armour_damage.max_damage", "min_range", "max_range", "reload_time",
             "area_effect.area_effect_information.radius", "fired_projectile",
             "area_effect.weapon_damage.armour_damage.armour_piercing_types.entry_10.armour_piercing_value"]),
            ("ebps/game/projectiles/guard_basilisk_projectile.lua", ["projectile_ext.artillery.is_artillery",
             "projectile_ext.speed"]),
        ]),
    ]
    for title, files in examples:
        w(f"### {title}\n")
        for rel, keys in files:
            doc = ig.by_file.get(norm(rel))
            if not doc:
                w(f"`{rel}`: not exported\n")
                continue
            w(f"`{doc['file']}` -> `data/{ig.index['entities'][doc['_key']]['json']}` (status {doc['status']})\n")
            rows = []
            for key in keys:
                val = g(doc["GameData"], key)
                if isinstance(val, dict):
                    val = val.get("$REF", "{table}")
                steps = prov.trace(rel, key.split("."))
                src = " => ".join(f"{s[0].replace('/', BS)}:{s[1]} `{s[2]}`" if s[1] else f"{s[0]}: {s[2]}" for s in steps)
                shown = num(val, 4) if not isinstance(val, str) else val
                if key.endswith("screen_name_id") and names.text(val):
                    shown = f"{val} = '{names.text(val)}'"
                rows.append([key, src, shown])
            w(table(["field", "raw lua source (file:line `text`)", "resolved"], rows))
            w("")
        if title == "Guardsmen squad":
            s = ig.docs.get(("sbps", "guard_squad_guardsmen"))
            e = ig.docs.get(("ebps", "guard_infantry_guardsmen"))
            if s and e:
                umin = g(s["GameData"], "squad_loadout_ext.unit_min")
                pc = cost_of(g(e["GameData"], "cost_ext.time_cost"))
                w(f"Derived squad cost: unit_min {num(umin)} x {cost_str(pc)} per guardsman = "
                  f"**{cost_str(pc, mult=umin)}**; UI name `{names.ui(s['GameData'], 'squad_ui_ext.ui_info')}`.\n")

    path = os.path.join(data_dir, "ig_summary.md")
    with open(path, "w", encoding="utf-8") as fh:
        fh.write("\n".join(out) + "\n")
    print("wrote", path, sum(len(x) for x in out), "chars")


if __name__ == "__main__":
    main()

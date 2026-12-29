# SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""All data are generated cards. The real wave is used for metadata and rejection tests only."""
import argparse
import contextlib
import io
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
import zipfile

sys.dont_write_bytecode = True
HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
from accept_restore import DEFAULT, cli

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--importer", type=Path, default=DEFAULT)
parser.add_argument("--tools", type=Path)
options = parser.parse_args() if __name__ == "__main__" else parser.parse_args([])
BASE = options.importer.resolve()
TOOLS = (options.tools or BASE.parent.parent.parent / "DoW4-UA-Port/tools").resolve()
sys.path[1:1] = [str(BASE), str(BASE / "tests"), str(TOOLS)]

import fixtures as f
from restore_check import FALCON, FALCON_SHA, Restore
from sources import Problem, dump, fingerprint, load_json, sha


def helper_model(count=36, uv=False, rigid=-1, label="trygon_head-ctrl", shared=False,
                 shader="08 - default", skinned=False):
    """Add a real vt37 or vt39 control slice to the simple generated card."""
    payload = f.pack("iBiii", 0, 0, 12, 0, 0) + f.pack("ii", count, 39 if skinned else 37)
    payload += b"".join(f.pack("3f", n, n % 2, 3) for n in range(count))
    if skinned:
        payload += f.pack("3f4B", 1, 0, 0, 0, 255, 255, 255) * count
    payload += f.pack("3f", 0, 1, 0) * count
    payload += b"".join(f.pack("2f", n % 2 if uv else 0, n % 3 if uv else 0) for n in range(count))
    payload += f.num(0) + f.num(1) + f.string(shader) + f.num(36)
    payload += f.pack("36H", *range(36)) + f.pack("HHi", 0, 36, 0)
    control = f.chunk("FOLDMSLC", f.chunk("DATADATA", payload, version=2), label)
    table = f.num(2) + f.string("front") + f.pack("ii", 0, 1) + f.string(label) + f.pack("ii", 0, rigid)
    group = f.mesh("front", False, False) + control + f.chunk("DATADATA", table)
    ref = shader if shared else "art/textures/lab/swatch"
    return f.document(f.skeleton(), f.chunk("DATASSHR", f.string(ref), "paper", 2),
                      f.chunk("FOLDMSGR", group), f.clip("idle"), f.clip("vis_base", True))


def whe_refs(alias, n):
    blocks = []
    for i in range(n):
        ref = f.string(FALCON[:-4]) + f.string(f"death_{i+1}")
        item = f.chunk("DATAXREF", ref, version=1)
        blocks.append(f.chunk("FOLDANIM", item, alias if not i else f"slot_{i+1}", 3))
    return f.whe_bytes(alias) + b"".join(blocks)


def provider(offset=1., count=10):
    return f.document(f.skeleton(offset), *(f.clip(f"death_{i+1}") for i in range(count)))


class RestoredCards(unittest.TestCase):
    def setUp(self):
        work = tempfile.TemporaryDirectory(dir=HERE)
        self.addCleanup(work.cleanup)
        self.work = Path(work.name)
        self.root = self.work / "selective restore"
        self.aia = self.root / "AiA"
        self.root.mkdir()
        self.wave = load_json(BASE / "wave.json")
        self.wave["source"] = "Generated regression cards only"
        self.profile = self.work / "fixtures.json"
        self.trust = self.work / "trusted.json"
        self.units = self.wave["units"]
        self.paths, self.pins = {}, {}
        self.mats = {}
        for i, unit in enumerate(self.units):
            for slot, pair in enumerate(unit["pairs"]):
                model = helper_model() if i == 2 else f.model_bytes(ref=False, revision=f"toy {i} {slot}")
                whe = (whe_refs("idle_1_hull", 2) if i == 0 else
                       whe_refs("aim_vertical_main", 10) if i == 1 else
                       f.whe_bytes(None, event=f"toy_event_{i}_{slot}"))
                for kind, branch, data in (("whm", "Models", model), ("whe", "Animations", whe)):
                    path = self.source(i, branch, slot) / (unit["animator"] + "." + kind)
                    self.paths[i, slot, kind] = path
                    self.write(path, data)
                    self.pin(path)
                    pair[kind] = fingerprint(data)
        for i in (0, 2):
            self.mats[i, "albedo"] = self.source(i, "Materials") / f.ALBEDO
            self.mats[i, "mask"] = self.source(i, "UI") / f.WTP
            self.write(self.mats[i, "albedo"], f.rsh())
            self.write(self.mats[i, "mask"], f.wtp())
        self.falcon = self.aia / "sHaReD" / "DATA" / FALCON
        self.write(self.falcon, provider())
        self.pin(self.falcon)
        self.save()

    def source(self, i, branch, slot=0):
        mod = self.units[i]["pairs"][slot]["mod"]
        return (self.aia / "factions" / ("ELDAR" if i < 2 else "Tyranids") /
                branch / mod / ("data" if i < 2 else "DaTa"))

    def pin(self, path):
        self.pins[path.relative_to(self.root).as_posix()] = sha(path.read_bytes())

    @staticmethod
    def write(path, data):
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)

    def save(self):
        dump(self.profile, self.wave)
        dump(self.trust, self.pins)

    def replace(self, i, data, kind="whm"):
        path = self.paths[i, 0, kind]
        self.write(path, data)
        self.pin(path)
        self.units[i]["pairs"][0][kind] = fingerprint(data)
        self.save()

    def run_audit(self, *args, faction="both", status=0, original=False, trust=True, sub=False, root=None):
        argv = [root or self.root, "--importer", BASE, "--tools", TOOLS, "--scratch", self.work, "--faction", faction]
        if not original:
            argv.extend(["--fixture-profile", self.profile])
        if trust:
            argv.extend(["--sha256", self.trust])
        argv = list(map(str, [*argv, *args]))
        if sub:
            proc = subprocess.run([sys.executable, "-I", "-B", str(HERE / "accept_restore.py"), *argv],
                                  cwd=self.work, capture_output=True, text=True, timeout=40)
            code, out = proc.returncode, proc.stdout
            self.assertFalse(proc.stderr, proc.stderr)
        else:
            output = io.StringIO()
            with contextlib.redirect_stdout(output):
                code = cli(argv)
            out = output.getvalue()
        self.assertEqual(code, status, out)
        self.assertEqual(len(out.splitlines()), 1)
        self.assertNotIn(str(self.work), out)
        self.assertFalse(list(self.work.glob("aia-*")))
        result = json.loads(out)
        self.assertEqual(result["ok"], status == 0)
        self.assertEqual(result["mode"], "original" if original else "fixture")
        self.assertFalse(result["accepted"], "generated bytes cannot certify originals")
        return result

    def test_both_splits_and_all_references(self):
        before = {p: sha(p.read_bytes()) for p in self.root.rglob("*") if p.is_file()}
        result = self.run_audit(sub=True)
        self.assertEqual(result, self.run_audit(root=self.aia))
        self.assertEqual(before, {p: sha(p.read_bytes()) for p in self.root.rglob("*") if p.is_file()})
        self.assertEqual(len(result["units"]), 4)
        for i, unit in enumerate(result["units"]):
            self.assertEqual(unit["pair"], "verified")
            self.assertEqual(unit["dependencies"]["state"], "checked")
            self.assertEqual(unit["dependencies"]["missing"], [])
            for ext in ("whm", "whe"):
                data = self.paths[i, 0, ext].read_bytes()
                found = unit["files"][ext]
                self.assertEqual(found["sha256"], sha(data))
                self.assertEqual([found["bytes"], found["crc32"]], fingerprint(data))
                self.assertTrue(found["pinned"])
        vyper, prism, trygon, tervigon = result["units"]
        self.assertEqual(vyper["dependencies"]["whe_xrefs"], 2)
        self.assertEqual(prism["dependencies"]["whe_xrefs"], 10)
        self.assertEqual(vyper["dependencies"]["providers"][FALCON], sha(provider()))
        self.assertEqual(trygon["dependencies"]["excluded_helper"]["vertices"], 36)
        self.assertEqual(tervigon["excluded_variant"], f.TYR)
        self.assertEqual(tervigon["id"], "tyranids_carnifex_tervigon")
        self.assertTrue(tervigon["animator"].endswith("/carnifex_uber"))
        self.assertIn("shared_animator", tervigon)

    def test_each_faction_is_independent(self):
        for name, other in (("eldar", "Tyranids"), ("tyranids", "ELDAR")):
            folder = self.aia / "factions" / other
            absent = self.work / other
            folder.rename(absent)
            self.assertEqual(len(self.run_audit(faction=name)["units"]), 2)
            self.assertFalse(self.run_audit(status=1)["ok"])
            absent.rename(folder)

    def test_fixture_digests_cannot_pass_wave(self):
        data = self.run_audit(original=True, status=1)
        self.assertTrue(all(r["pair"] == "rejected" for r in data["units"]))

    def test_observations_are_not_trusted_pins(self):
        result = self.run_audit(trust=False, status=1)
        self.assertTrue(all(r["pair"] == "observed" for r in result["units"]))
        self.assertNotIn("excluded_helper", result["units"][2]["dependencies"])

    def test_missing_or_wrong_digest_blocks_acceptance(self):
        path = self.paths[0, 0, "whm"].relative_to(self.root).as_posix()
        self.pins[path] = "0" * 64
        self.save()
        result = self.run_audit("--pairs-only", status=1)
        self.assertIn("SHA-256 mismatch", str(result["units"][0]["issues"]))
        del self.pins[path]
        self.save()
        self.assertEqual(self.run_audit("--pairs-only", status=1)["units"][0]["pair"], "observed")

    def test_tsv_sums_and_json_trust_formats(self):
        tsv = self.work / "records.tsv"
        tsv.write_text("Archive\tPath\tBytes\tSHA256\n" +
                       "".join(f"local.zip\t{p}\t{(self.root/p).stat().st_size}\t{h}\n"
                               for p, h in self.pins.items()), encoding="utf-8-sig")
        sums = self.work / "SHA256SUMS"
        sums.write_text("".join(h + " *" + p.upper().replace("/", "\\") + "\n"
                                for p, h in self.pins.items()), encoding="utf-8")
        dump(self.trust, {"files": [dict(path=p, sha256=h) for p, h in self.pins.items()]})
        for src in (tsv, sums, self.trust):
            self.run_audit("--pairs-only", "--manifest", src, trust=False)

    def test_rejected_mixed_fallback_and_swaps(self):
        for kind in ("whm", "whe"):
            p = self.paths[3, 0, kind]
            original = p.read_bytes()
            self.write(p, self.paths[3, 1, kind].read_bytes())
            self.pin(p)
            self.save()
            data = self.run_audit("--pairs-only", faction="tyranids", status=1)
            self.assertIn("mixed", str(data["units"][1]["issues"]))
            self.write(p, original)
            self.pin(p)
        for ext in ("whm", "whe"):
            p = self.paths[3, 0, ext]
            self.write(p, self.paths[3, 1, ext].read_bytes())
            self.pin(p)
        self.save()
        self.assertIn("fallback", str(self.run_audit("--pairs-only", status=1)["units"][3]["issues"]))

    def test_no_search_across_factions_modules_or_folders(self):
        path = self.paths[0, 0, "whe"]
        for folder in (self.source(2, "Animations"), self.source(0, "Models"), self.aia / "sHaReD",
                       self.source(0, "Animations").parent.parent / "unknown" / "data"):
            wrong = folder / (self.units[0]["animator"] + ".whe")
            wrong.parent.mkdir(parents=True, exist_ok=True)
            path.rename(wrong)
            report = self.run_audit("--pairs-only", status=1)
            self.assertIn("missing_active_whe", report["units"][0]["issues"])
            if folder == self.source(0, "Models"):
                # Moving a file never moves the trusted digest at the old key.
                self.run_audit("--pairs-only", "--allow-colocated-whe", status=1)
                self.pin(wrong)
                self.save()
                self.run_audit("--pairs-only", "--allow-colocated-whe")
            wrong.rename(path)

    def test_extra_can_corrob_or_conflict_but_not_supply_primary(self):
        path = self.paths[0, 0, "whm"]
        extra = self.work / "external"
        member = extra / (self.units[0]["animator"] + ".whm")
        self.write(member, path.read_bytes())
        report = self.run_audit("--extra", extra, "--pairs-only")
        self.assertEqual(len(report["units"][0]["files"]["whm"]["copies"]), 1)
        self.write(member, b"!" + path.read_bytes()[1:])
        report = self.run_audit("--extra", extra, status=1)
        self.assertIn("duplicate disagreement", str(report["units"][0]["issues"]))
        self.write(member, path.read_bytes())
        path.unlink()
        self.assertIn("missing_active_whm",
                      self.run_audit("--extra", extra, status=1)["units"][0]["issues"])

    def test_missing_assets_reported_together_even_if_first_unavailable(self):
        self.mats[0, "albedo"].unlink()
        self.mats[0, "mask"].unlink()
        self.falcon.unlink()
        result = self.run_audit(status=1, faction="eldar")
        for row, count, alias in zip(result["units"], (2, 10), ("idle_1_hull", "aim_vertical_main")):
            gaps = row["dependencies"]["missing"]
            self.assertEqual(len(gaps), count + 2)
            self.assertEqual(gaps[0]["any_of"], [f.ALBEDO[:-4] + ext for ext in (".rsh", ".dds", ".tga", ".png")])
            self.assertEqual(gaps[1]["any_of"], [f.WTP, f.ALBEDO[:-4] + ".wtp"])
            self.assertEqual(gaps[2], {"kind": "external_animation", "model": FALCON, "alias": alias,
                                       "clip": "death_1", "required": True})

    def test_mask_optional_or_required(self):
        self.mats[2, "mask"].unlink()
        self.assertFalse(self.run_audit()["units"][2]["dependencies"]["missing"][0]["required"])
        result = self.run_audit("--require-masks", status=1)
        self.assertTrue(result["units"][2]["dependencies"]["missing"][0]["required"])

    def test_extra_sga_and_zip_provider(self):
        self.falcon.unlink()
        for method, ext in ((f.sga, "sga"), (f.archive, "zip")):
            path = method(self.work / ("extra." + ext), {FALCON.upper(): provider()})
            result = self.run_audit("--extra", path, faction="eldar")
            self.assertEqual(result["units"][1]["dependencies"]["providers"][FALCON], sha(provider()))

    def test_known_falcon_pin_cannot_be_replaced_by_a_local_one(self):
        with Restore({}) as real:
            real.mount("shared", self.falcon.parents[5])
            self.assertEqual(FALCON_SHA, "1d9ba8be7b4c3b9f1d01230aa496ae41ec9be7ba80d3fdc2482b9a5e9d36e2b0")
            with self.assertRaisesRegex(Problem, "SHA-256 mismatch"):
                real.pick([FALCON])

    def test_missing_provider_clip_distinguished_from_bad_bind(self):
        for data, phrase in ((provider(1., 1), "animation_clip"), (provider(3.), "incompatible external bind")):
            self.write(self.falcon, data)
            self.pin(self.falcon)
            self.save()
            report = self.run_audit(status=1, faction="eldar")
            self.assertIn(phrase, str(report["units"][0]))
            self.assertEqual(report["units"][0]["pair"], "verified")

    def test_wrong_control_evidence_cannot_hide_missing_shader(self):
        for kw in (dict(count=37), dict(uv=True), dict(label="other"), dict(rigid=0), dict(skinned=True),
                   dict(shader="08 - other"), dict(shared=True)):
            with self.subTest(**kw):
                self.replace(2, helper_model(**kw))
                report = self.run_audit(faction="tyranids", status=1)
                dep = report["units"][0]["dependencies"]
                self.assertNotIn("excluded_helper", dep)
                self.assertEqual(dep["missing"][0]["kind"], "albedo")

    def test_helper_never_global_by_name_or_shader(self):
        self.replace(3, helper_model())
        result = self.run_audit(status=1, faction="tyranids")
        self.assertNotIn("excluded_helper", result["units"][1]["dependencies"])
        self.assertIn("08 - default", str(result["units"][1]["dependencies"]["missing"]))

    def test_conflicting_shared_texture_detected(self):
        self.write(self.aia / "sHaReD" / "DATA" / f.ALBEDO, b"corrupt")
        report = self.run_audit(status=1)
        self.assertIn("duplicate disagreement", str(report["units"][0]["issues"]))

    def test_unsafe_hash_paths_and_disagreeing_index(self):
        for name in ("../asset", "//host/asset", "x:ads", r"data\..\escape", "nul.whm", "a/."):
            dump(self.trust, {name: "1" * 64})
            self.assertIn("unsafe", self.run_audit(status=2)["error"])
        path = next(iter(self.pins))
        dump(self.trust, {path: "0"*64, path.upper(): "1"*64})
        self.assertIn("conflicting", self.run_audit(status=2)["error"])

    def test_zip_traversal_unsafe_even_when_unreferenced(self):
        path = self.work / "bad.zip"
        with zipfile.ZipFile(path, "w") as z:
            z.writestr("../escape.txt", b"unsafe")
        self.assertIn("unsafe", self.run_audit("--extra", path, status=2)["error"])
        self.assertFalse((self.work / "escape.txt").exists())

    def test_reject_symlink_inside_restored_subtree(self):
        path = self.paths[2, 0, "whm"]
        moved = self.work / "external.whm"
        path.rename(moved)
        try:
            path.symlink_to(moved)
        except OSError as exc:
            self.skipTest(str(exc))
        self.assertIn("non-regular", self.run_audit(status=2)["error"])

    def test_incomplete_restore_returns_all_missing_paths(self):
        self.aia.rename(self.work / "unused")
        self.aia.mkdir()
        report = self.run_audit(status=1, original=True)
        self.assertEqual(len(report["units"]), 4)
        for row in report["units"]:
            self.assertIn("/Models/", row["files"]["whm"]["path"])
            self.assertIn("/Animations/", row["files"]["whe"]["path"])
            self.assertEqual(row["issues"], ["missing_active_whm", "missing_active_whe"])
            self.assertEqual(row["dependencies"]["state"], "unavailable")


    def test_tervigon_only_validates_its_own_entity(self):
        unit = self.units[3]
        own = self.source(3, "Models") / unit["entity"]
        uber = own.with_name("tyranids_carnifex_uber.lua")
        self.write(uber, f.lua("races/tyranids/troops/unrelated"))
        first = self.run_audit(faction="tyranids")["units"][1]
        self.assertNotIn("entity_check", first)
        self.write(own, f.lua("Races/tyranids/Troops/carnifex_uber"))
        second = self.run_audit(faction="tyranids")["units"][1]
        self.assertEqual(second["entity_check"], "direct Lua assignment matched")
        self.write(own, f.lua("races/tyranids/troops/trygon"))
        bad = self.run_audit(faction="tyranids", status=1)["units"][1]
        self.assertIn("disagrees", str(bad["issues"]))
        self.assertEqual(uber.read_bytes(), f.lua("races/tyranids/troops/unrelated"))

    def test_has_an_albedo_even_on_helper_do_not_exclude(self):
        self.write(self.aia / "sHaReD/08 - default.rsh", f.rsh())
        dep = self.run_audit(faction="tyranids")["units"][0]["dependencies"]
        self.assertEqual(dep["materials"], 2)
        self.assertNotIn("excluded_helper", dep)
        self.assertEqual(dep["missing"][0]["shader"], "08 - default")

    def test_manifest_metadata_checked_in_addition_to_sha256(self):
        path = self.paths[0, 0, "whm"].relative_to(self.root).as_posix()
        sha256 = self.pins[path]
        size, crc = self.units[0]["pairs"][0]["whm"]
        for wrong in ({"Bytes": size + 1}, {"CRC32": "AAAAAAAA"}):
            self.pins[path] = {"SHA256": sha256, "Bytes": size, "CRC32": crc, **wrong}
            self.save()
            result = self.run_audit("--pairs-only", status=1)
            self.assertIn("mismatch", str(result["units"][0]["issues"]))
        self.pins[path] = {"SHA256": sha256, "Bytes": size, "CRC32": crc.lower()}
        self.save()
        self.assertEqual(self.run_audit("--pairs-only")["pairs_verified"], 4)

    def test_module_qualified_pins_and_sums_disagreements(self):
        path = self.paths[3, 0, "whe"].relative_to(self.root).as_posix()
        module_key = path.split("/Animations/")[1]
        self.pins[module_key] = self.pins.pop(path)
        self.save()
        self.run_audit("--pairs-only")
        self.pins[path] = "1" * 64
        self.save()
        self.assertIn("SHA-256 mismatch", str(self.run_audit("--pairs-only", status=1)["units"][3]))

    def test_unexpected_fallback_corruption_or_missing_half(self):
        path = self.paths[3, 1, "whm"]
        path.write_bytes(b"unknown fallback")
        self.assertIn("unrecognized excluded revision", str(self.run_audit("--pairs-only", status=1)))
        path.unlink()
        self.assertIn("incomplete excluded revision", str(self.run_audit("--pairs-only", status=1)))

    def test_checked_pair_does_not_excuse_provider_digest_mismatch(self):
        self.falcon.write_bytes(provider(count=11))
        report = self.run_audit(faction="eldar", status=1)
        self.assertEqual(report["pairs_verified"], 2)
        self.assertIn("SHA-256 mismatch", str(report["units"][0]["issues"]))

    def test_scratch_cannot_be_in_the_restore(self):
        report = self.run_audit("--scratch", self.aia, status=1)
        self.assertIn("scratch must be outside", str(report["units"][0]["issues"]))

    def test_unqualified_clip_needs_an_explicit_reference(self):
        self.replace(0, f.whe_bytes("idle_1_hull"), "whe")
        report = self.run_audit(faction="eldar", status=1)
        gap = report["units"][0]["dependencies"]["missing"][0]
        self.assertEqual(gap["clip"], "idle_1_hull")
        self.assertEqual(gap["kind"], "animation_clip")
        maps = self.work / "clips.json"
        dump(maps, {"eldar_vypers": {"idle_1_hull": {"model": FALCON, "clip": "death_1"}}})
        self.run_audit("--clip-map", maps, faction="eldar")
        dump(maps, {"eldar_vypers": {"idle_1_hull": {"model": "../unsafe.whm", "clip": "death_1"}}})
        self.assertIn("unsafe", self.run_audit("--clip-map", maps, status=2)["error"])

    def test_standard_library_pair_check_without_site_packages(self):
        cmd = [sys.executable, "-I", "-B", "-S", str(HERE / "accept_restore.py"), str(self.root),
               "--importer", str(BASE), "--tools", str(self.work / "absent"),
               "--manifest", str(self.trust), "--fixture-profile", str(self.profile), "--pairs-only"]
        proc = subprocess.run(cmd, cwd=self.work, capture_output=True, text=True, timeout=20, check=True)
        output = json.loads(proc.stdout)
        self.assertEqual(output["pairs_verified"], 4)
        self.assertFalse(output["accepted"])

    def test_corrupt_whe_ref_and_case_clashes(self):
        payload = f.chunk("DATAXREF", f.string(FALCON[:-4]) + f.string("death_1") + b"?")
        self.replace(0, f.whe_bytes("swing") + f.chunk("FOLDANIM", payload, "swing", version=3), "whe")
        self.assertIn("animations:", str(self.run_audit(faction="eldar", status=1)["units"][0]["issues"]))
        badzip = f.archive(self.work / "duplicate.zip", {FALCON: provider(), FALCON.upper(): provider(2.)})
        row = self.run_audit("--extra", badzip, status=1)["units"][1]
        self.assertIn("duplicate disagreement", str(row["issues"]))


if __name__ == "__main__":
    suite = unittest.defaultTestLoader.loadTestsFromTestCase(RestoredCards)
    sys.exit(not unittest.TextTestRunner(verbosity=2).run(suite).wasSuccessful())

# SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
from pathlib import Path
import struct
import tempfile
import unittest
import zipfile

import fixtures as f
from selection import detect_aliases, profile, record_matches, select
from sources import Catalog, Problem, TYR, UA, animator, key, safe, virtual

HERE = Path(__file__).resolve().parents[1]


class ReferenceRecords(unittest.TestCase):
    """These are metadata tests, never asserted to mean a local donor passed."""
    def test_owner_mapping_and_all_ten_fingerprints(self):
        _, units = profile(HERE / "wave.json")
        expected = [
            ("eldar_vypers", "eldar", "vyper_codex", [(UA, 362954, "287A4EE1", 20720, "FDB711BB")]),
            ("eldar_fire_prism", "eldar", "fire_prism_codex", [(UA, 321606, "0F44EA46", 25963, "FE3C4A16")]),
            ("tyranids_trygon", "tyranids", "trygon", [(TYR, 1211681, "F96BB93D", 18262, "DFCCED88")]),
            ("tyranids_carnifex_tervigon", "tyranids", "carnifex_uber",
             [(UA, 3586975, "52FBD126", 20385, "F8F17CB7"), (TYR, 975409, "FF91FA2B", 21643, "0A23E0DA")])
        ]
        for unit, (ident, race, stem, refs) in zip(units, expected, strict=True):
            self.assertEqual(unit["id"], ident)
            self.assertEqual(unit["entity"], f"attrib/ebps/races/{race}/troops/{ident}.lua")
            self.assertEqual(unit["animator"], f"art/ebps/races/{race}/troops/{stem}")
            self.assertEqual(len(unit["pairs"]), len(refs))
            for rank, (mod, size_m, crc_m, size_e, crc_e) in enumerate(refs):
                self.assertEqual(unit["pairs"][rank]["mod"], mod)
                self.assertEqual(record_matches(unit, {"whm": [size_m, crc_m], "whe": [size_e, crc_e]}), rank)
        with self.assertRaises(Problem):
            record_matches(units[-1], {"whm": [3586975, "52FBD126"], "whe": [21643, "0A23E0DA"]})

    def test_aliases_select_distinct_entities_without_uber_gameplay(self):
        _, units = profile(HERE / "wave.json", ["VYPER", "Fire Prism", "tervigon", "Trygon", "fire-prism", "eldar_vypers.LUA"])
        self.assertEqual(len(units), 4)
        self.assertIn("shared_animator", units[-1])
        with self.assertRaises(Problem):
            profile(HERE / "wave.json", ["carnifex_uber"])

    def test_missing_records_do_not_pass_from_an_index(self):
        with tempfile.TemporaryDirectory(dir=HERE) as d, Catalog() as cat:
            units = profile(HERE / "wave.json")[1]
            inventory = Path(d) / "index.tsv"
            rows = ["Archive\tPath\tBytes\tSHA256"]
            for unit in units:
                for ext in ("whm", "whe"):
                    name = unit["animator"] + "." + ext
                    rows.append("sample.zip\tData/" + name + "\t0\t" + "0" * 64)
            inventory.write_text("\n".join(rows), encoding="utf-8")
            cat.add_index(inventory)
            for unit in units:
                with self.assertRaisesRegex(Problem, "inventory is not payload"):
                    select(cat, unit, {})

    def test_duplicate_mesh_is_rejected_unless_declared_and_same_animator(self):
        for marked in (False, True):
            rows = [dict(id=x, status="pair_verified", files={"whm": {"sha256": "same"}},
                         animator="same_model", shared_animator=marked) for x in ("a", "b")]
            detect_aliases(rows)
            self.assertEqual(rows[0]["same_mesh_as"], ["b"])
            self.assertEqual(rows[1]["status"], "pair_verified" if marked else "failed")

    def test_path_normalization(self):
        self.assertEqual(virtual(r"UltimateApocalypse_18955a_hotfix2\DaTa\ART\Units\X.WHM"), "art/units/x.whm")
        self.assertEqual(animator(r"Races\tyranids\Troops\carnifex_uber"), "art/ebps/races/tyranids/troops/carnifex_uber")
        self.assertEqual(key("test/E\u0301"), key("Test/É"))

    def test_unsafe_names_before_normalization(self):
        for value in ("", "/", "../a", r"\root", "//server/file", r"C:\Data\art\x", "b:stream",
                      r"X\..\Data\Art\x", "a//b", "a/./b", "a/..", "x\x00.ext", "x/f. ", "x.",
                      "lPt1.txt", "com¹.whm", "CONOUT$", "ab?/x", "x*file", 'file"name', "ab\n"):
            with self.subTest(value=value), self.assertRaises(Problem):
                safe(value)


class CatalogTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory(dir=HERE)
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.cat = Catalog()
        self.addCleanup(self.cat.close)
        self.data = f.inputs()
        self.unit = f.specification(self.data)["units"][0]

    def test_mod_and_data_roots_accept_mixed_case(self):
        paths = {k.upper(): v for k, v in self.data.items()}
        folder = f.loose(self.root / UA / "DaTA", paths)
        for root in (self.root, folder.parent, folder, folder / "ART", folder / "ART/EBPS/RACES/LAB/TROOPS"):
            with self.subTest(root=root), Catalog() as cat:
                cat.mount("source", root)
                row = {}
                got = select(cat, self.unit, row)
                self.assertEqual(got["whm"].data, self.data[f.MODEL + ".whm"])
                self.assertEqual(row["variant"], UA)
                self.assertEqual(row["files"]["whm"]["mod_root"], UA)

    def test_flat_folder_uses_exact_stem_only(self):
        files = {Path(k).name.upper(): v for k, v in self.data.items() if k.endswith((".whm", ".whe"))}
        self.cat.mount("cards", f.loose(self.root / "flat", files))
        self.assertEqual(select(self.cat, self.unit, {})["whe"].data, f.whe_bytes())

    def test_no_pairing_across_different_folders(self):
        whe = self.data.pop(f.MODEL + ".whe")
        self.data["art/ebps/races/other/troops/card.whe"] = whe
        self.cat.mount("loose", f.loose(self.root / "m", self.data))
        row = {}
        with self.assertRaisesRegex(Problem, "missing .*card.whe"):
            select(self.cat, self.unit, row)
        self.assertIn("other_paths_not_selected", row)

    def test_lua_identity_check_does_not_execute_code(self):
        self.data[f.ENTITY] = f.lua("Races/Lab/Troops/another")
        self.cat.mount("loose", f.loose(self.root / "m", self.data))
        with self.assertRaisesRegex(Problem, "disagrees"):
            select(self.cat, self.unit, {})
        (self.root / "m" / f.ENTITY).write_bytes(f.lua().replace(b"Troops", b"..    "))
        with self.assertRaises(Problem):
            select(self.cat, self.unit, {})

    def test_colliding_case_in_zip_fails_closed(self):
        self.data[f.MODEL.upper() + ".WHM"] = f.model_bytes()
        self.cat.mount("a", f.archive(self.root / "a.zip", self.data))
        with self.assertRaisesRegex(Problem, "collision"):
            select(self.cat, self.unit, {})

    def test_known_mod_order_is_independent_of_input_order(self):
        fallback = {f.MODEL + ".whm": f.model_bytes(revision="previous"),
                    f.MODEL + ".whe": f.whe_bytes(event="other_event")}
        unit = f.specification(self.data, fallback)["units"][0]
        for order in ([UA, TYR], [TYR, UA]):
            with self.subTest(order=order), Catalog() as cat:
                for i, mod in enumerate(order):
                    cat.mount(f"root{i}", f.loose(self.root / mod, self.data if mod == UA else fallback))
                report = {}
                selected = select(cat, unit, report)
                self.assertFalse(report["fallback"])
                for ext in ("whm", "whe"):
                    self.assertEqual(selected[ext].entry.mod, UA)
                    self.assertEqual(selected[ext].shadowed[0]["mod_root"], TYR)

    def test_incomplete_override_cannot_mix_revisions(self):
        fallback = {f.MODEL + ".whm": f.model_bytes(revision="older"),
                    f.MODEL + ".whe": f.whe_bytes(event="other_event")}
        unit = f.specification(self.data, fallback)["units"][0]
        self.cat.mount("base", f.loose(self.root / TYR, fallback))
        report = {}
        select(self.cat, unit, report)
        self.assertTrue(report["fallback"])
        with self.assertRaisesRegex(Problem, "only the fallback"):
            select(self.cat, unit, {}, require_active=True)
        self.cat.mount("patch", f.loose(self.root / UA, {f.MODEL + ".whm": f.model_bytes()}))
        with self.assertRaisesRegex(Problem, "mixed"):
            select(self.cat, unit, {})

    def test_strongest_layer_wins_and_shadowed_source_not_read(self):
        self.cat.mount("mod", f.loose(self.root / "mod", {"art/test.png": b"selected"}))
        self.cat.mount("stock", f.sga(self.root / "stock.sga", {"art/test.rsh": b"unused"}, bad_crc=True))
        item, alternatives = self.cat.pick(["art/test.rsh", "art/test.png"])
        self.assertEqual(item.read(), b"selected")
        self.assertEqual(alternatives[0]["layer"], "stock")

    def test_inventory_sha_checked_on_read_and_listing_is_never_payload(self):
        index = self.root / "contents.tsv"
        archive = f.archive(self.root / "data.zip", self.data, index)
        old = self.data[f.MODEL + ".whm"]
        f.archive(archive, {**self.data, f.MODEL + ".whm": old[:-1] + bytes([old[-1] ^ 1])})
        self.cat.add_index(index)
        with self.assertRaisesRegex(Problem, "inventory is not payload"):
            select(self.cat, self.unit, {})
        self.cat.mount("a", archive)
        with self.assertRaisesRegex(Problem, "SHA-256 mismatch"):
            select(self.cat, self.unit, {})

    def test_archive_prefix_disambiguates_nested_sets(self):
        wrapped = {f"{k}/DATA/{p}": v for k in ("a", "b") for p, v in self.data.items()}
        path = f.archive(self.root / "packed.zip", wrapped)
        self.cat.mount("a", path, prefix="B/data")
        self.assertTrue(select(self.cat, self.unit, {})["whm"].entry.member.startswith("b/"))

    def test_mismatching_content_of_same_size(self):
        self.data[f.MODEL + ".whm"] = f.model_bytes(revision="fIxture")
        self.cat.mount("loose", f.loose(self.root / "m", self.data))
        with self.assertRaisesRegex(Problem, "wrong"):
            select(self.cat, self.unit, {})

    def test_sga_2_and_5_stored_and_zlib(self):
        for version in (2, 5):
            for packed in (False, True):
                with self.subTest(version=version, packed=packed), Catalog() as cat:
                    path = f.sga(self.root / "a.sga", self.data, version, packed)
                    cat.mount("sga", path)
                    for name, data in self.data.items():
                        self.assertEqual(cat.pick([name])[0].read(), data)

    def test_unselected_broken_sga_entry_and_nondata_drive(self):
        path = f.sga(self.root / "a.sga", {"art/a.png": b"bad"}, bad_crc=True)
        self.cat.mount("sga", path)
        self.cat.mount("b", f.sga(self.root / "b.sga", self.data, drive="locale"))
        self.assertNotIn(f.MODEL + ".whm", self.cat.entries)
        with self.assertRaisesRegex(Problem, "CRC-32"):
            self.cat.pick(["art/a.png"])[0].read()

    def test_compressed_sga_cannot_expand_past_declared_size(self):
        self.cat.mount("a", f.sga(self.root / "a.sga", {"x.whm": b"a" * 4096}, wrong_size=-4000))
        with self.assertRaisesRegex(Problem, "oversized"):
            self.cat.pick(["x.whm"])[0].read()

    def test_traversal_rejected_even_before_selection(self):
        for i, (method, name) in enumerate(((f.archive, "../DATA/art/x.whm"), (f.sga, r"..\data\art\x.whm"))):
            path = self.root / ("a.zip" if method is f.archive else "a.sga")
            with self.subTest(method=method), self.assertRaisesRegex(Problem, "unsafe"):
                self.cat.mount("layer" + str(i), method(path, {name: b"bad"}))
        self.assertFalse((self.root.parent / "DATA").exists())

    def test_link_in_zip_rejected(self):
        path = self.root / "link.zip"
        info = zipfile.ZipInfo("x.whm")
        info.create_system = 3
        info.external_attr = 0o120777 << 16
        with zipfile.ZipFile(path, "w") as z:
            z.writestr(info, b"../x")
        with self.assertRaisesRegex(Problem, "unsafe ZIP"):
            self.cat.mount("link", path)

    def test_loose_symlink_rejected(self):
        d = f.loose(self.root / "m", self.data)
        try:
            (d / "indirect").symlink_to(self.root, target_is_directory=True)
        except OSError as e:
            self.skipTest(str(e))
        with self.assertRaisesRegex(Problem, "symlink"):
            self.cat.mount("a", d)

    def test_malformed_or_oversized_sga_header(self):
        path = f.sga(self.root / "file.sga", self.data)
        b = bytearray(path.read_bytes())
        b[0xAC:0xB0] = struct.pack("<I", 0xffffffff)
        path.write_bytes(b)
        with self.assertRaisesRegex(Problem, "oversized"):
            self.cat.mount("a", path)

    def test_profile_rejects_duplicate_keys_alias_or_unsafe_destinations(self):
        path = self.root / "profile.json"
        path.write_text('{"units": [], "units": []}', encoding="utf-8")
        with self.assertRaisesRegex(Problem, "duplicate JSON"):
            profile(path)
        for changes in ({"aliases": ["Test Card"]}, {"id": "../escape"}, {"entity": "/bad"},
                        {"animator": "C:/outside"}, {"pairs": []}):
            with self.subTest(changes=changes), self.assertRaises(Problem):
                f.write_profile(path, self.data, **changes)
                profile(path)

# SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
import contextlib
import io
import json
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
import unittest

import numpy as np
from PIL import Image

import fixtures as f
from audit import Glb, compare
from glb_export import export_glb
from import_wave import DEFAULT_TOOLS, HERE, NOTICES, digest, main
from relic_data import Asset
from selection import select
from sources import Catalog, Problem, Staging, dump, load_json, sha


class Workspace(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory(dir=HERE)
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.src = self.root / "src"
        self.out = self.root / "out"
        self.profile = self.root / "fixture.json"
        self.data = f.inputs()

    def invoke(self, *args, code=0, subprocess_cli=False):
        argv = [*map(str, args), "--tools", str(DEFAULT_TOOLS)]
        if subprocess_cli:
            job = subprocess.run([sys.executable, "-I", "-B", str(HERE / "import_wave.py"), *argv],
                                 cwd=self.root, capture_output=True, text=True, timeout=30)
            status, out, err = job.returncode, job.stdout, job.stderr
        else:
            stdout, stderr = io.StringIO(), io.StringIO()
            with contextlib.redirect_stdout(stdout), contextlib.redirect_stderr(stderr):
                status = main(argv)
            out, err = stdout.getvalue(), stderr.getvalue()
        self.assertEqual(status, code, out + err)
        return json.loads(err if code == 2 else out)

    def prepare(self, **extra):
        f.loose(self.src, self.data)
        f.write_profile(self.profile, self.data, **extra)

    def convert(self, *args, code=0, command="convert", **extra):
        self.prepare(**extra)
        return self.invoke(command, "--ua", self.src, "--profile", self.profile, "--out", self.out,
                           *args, code=code)

    def asset(self, **extra):
        cat = Catalog()
        self.addCleanup(cat.close)
        cat.mount("cards", f.loose(self.src, self.data))
        unit = f.specification(self.data, **extra)["units"][0]
        selected = select(cat, unit, {})
        return Asset(Staging(cat, self.out), unit, selected)


class EndToEnd(Workspace):
    def test_cli_loose_zip_sga_full_roundtrip_and_credit_preservation(self):
        active = {k.upper(): v for k, v in self.data.items() if k not in (f.ALBEDO, f.WTP, f.PROVIDER)}
        f.loose(self.src / "dATa", {**active, "Credits.txt": b"Original credit text\r\n"})
        f.write_profile(self.profile, self.data)
        index = self.root / "index.tsv"
        textures = f.archive(self.root / "textures.zip", {
            "Wrapped/Data/" + f.ALBEDO.upper(): self.data[f.ALBEDO],
            "Wrapped/Data/" + f.WTP.upper(): self.data[f.WTP],
            "Wrapped/Data/art/textures/other.png": b"must never be extracted",
        }, index)
        clips = f.sga(self.root / "clips.sga", {f.PROVIDER: self.data[f.PROVIDER]})
        notice = self.root / "LICENCE.txt"
        notice.write_bytes("Original rights holder · test\n".encode("utf-8"))
        args = ["--ua", self.src, "--profile", self.profile, "--index", index,
                "--layer", "patterns=" + str(textures), "--layer", "motions=" + str(clips),
                "--credit", "motions=Test author", "--only", "CARD"]
        report = self.invoke("scan", *args, subprocess_cli=True)
        self.assertEqual(report["units"][0]["status"], "pair_verified")
        self.assertFalse(self.out.exists())
        converted = self.invoke("convert", *args, "--out", self.out, "--all-frames",
                                "--notice", "patterns=" + str(notice), subprocess_cli=True)
        self.assertEqual(converted["failed"], 0)
        self.assertEqual(converted["unconfirmed_layer_credits"], [])
        self.assertEqual(converted["units"][0]["entity_check"], "direct Lua assignment matched")
        self.assertEqual(converted["units"][0]["input_count"], len(self.data))
        self.assertEqual(load_json(self.out / "report.json"), converted)
        self.assertIn("星辰StarrySky", converted["review_credit"])
        unit = self.out / "test_card"
        for name in NOTICES:
            self.assertEqual((self.out / "Notices" / name).read_bytes(),
                             (HERE / "Notices" / name).read_bytes())
        self.assertEqual(next((self.out / "Notices/Sources/ua").iterdir()).read_bytes(),
                         b"Original credit text\r\n")
        self.assertEqual(next((self.out / "Notices/Sources/patterns").iterdir()).read_bytes(),
                         notice.read_bytes())
        receipt = load_json(unit / "manifest.json")
        self.assertEqual(set(receipt["inputs"]), set(self.data))
        for name, data in self.data.items():
            self.assertEqual((unit / "source" / name).read_bytes(), data)
            self.assertEqual(receipt["inputs"][name]["sha256"], sha(data))
        self.assertTrue(receipt["inputs"][f.ALBEDO]["inventory_verified"])
        self.assertEqual(receipt["inputs"][f.PROVIDER]["layer"], "motions")
        self.assertNotIn(str(self.root), json.dumps(receipt))
        meta = load_json(unit / "model.json")
        self.assertEqual(meta["clips"]["external"]["source_clip"], "turn")
        self.assertEqual(meta["clips"]["external"]["source"], f.PROVIDER)
        self.assertEqual(meta["motions"]["m_turn"], ["external"])
        self.assertEqual(meta["default_state"][:2], [["vis_base"], "idle"])
        self.assertEqual(meta["materials"]["paper"]["layers"], [0, 3])
        self.assertEqual(meta["markers"][0]["parent"], "hinge")
        with Image.open(unit / "textures/000_albedo.png") as im:
            self.assertEqual(im.getpixel((0, 0)), (128, 32, 6, 255))
        with Image.open(unit / "textures/000_layer_3.png") as im:
            self.assertEqual(im.getpixel((1, 1)), 8)
        audit = load_json(unit / "audit.json")
        self.assertEqual(set(audit["matched"]), {"idle", "external"})
        self.assertEqual(audit["visibility_only"], ["vis_base"])
        self.assertEqual(audit["matched"]["external"]["frames"], list(range(7)))
        self.assertLess(audit["matched"]["external"]["max_marker_error"], 1e-6)
        self.assertEqual(audit["lod"]["0"]["vertices"], 8)
        self.assertEqual(audit["lod"]["1"]["vertices"], 3)
        self.assertLess(audit["lod"]["0"]["max_vertex_error"], 1e-6)
        self.assertEqual(audit["live_check"], "not run")
        glb = Glb(unit / "test_card.glb")
        self.assertEqual(len(glb.g["scenes"]), 3)
        self.assertEqual(glb.g["skins"][0]["joints"], [0, 1])
        self.assertEqual(len(glb.g["meshes"]), 3)
        self.assertEqual(len(glb.g["animations"]), 2)
        self.assertEqual(len(glb.g["images"]), 1)
        self.assertEqual(len(glb.g["nodes"]), 6)
        # Fresh process with only the exported directory. No source layers are passed.
        verified = self.invoke("verify", self.out, "--all-frames", subprocess_cli=True)
        self.assertEqual(verified["units"][0]["mode"], "all")
        self.assertEqual(verified["units"][0]["status"], "verified")

    def test_independent_stock_converter_overlap(self):
        """Check the common fine bind geometry independently against the stock CLI."""
        self.data[f.MODEL + ".whm"] = f.model_bytes(ref=False, texture="art/textures/lab/swatch")
        self.data[f.MODEL + ".whe"] = f.whe_bytes(external=None)
        self.convert()
        mine = Glb(self.out / "test_card/test_card.glb")
        stock = self.root / "stock"
        result = subprocess.run([sys.executable, "-I", "-B", str(DEFAULT_TOOLS / "whm2glb.py"),
                                 str(self.src / (f.MODEL + ".whm")), str(stock), "untouched",
                                 "--tex-root", str(self.src)], capture_output=True, text=True, timeout=30)
        self.assertEqual(result.returncode, 0, result.stderr)
        reference = Glb(stock / "untouched.glb")
        src = reference.g["meshes"][0]["primitives"][0]
        dst = mine.g["meshes"][0]["primitives"][0]
        for attr in ("POSITION", "NORMAL", "TEXCOORD_0", "WEIGHTS_0"):
            np.testing.assert_array_equal(mine.array(dst["attributes"][attr]), reference.array(src["attributes"][attr]))
        np.testing.assert_array_equal(mine.array(dst["indices"]), reference.array(src["indices"]))
        weights = mine.array(dst["attributes"]["WEIGHTS_0"])
        mask = weights > 0
        np.testing.assert_array_equal(mine.array(dst["attributes"]["JOINTS_0"])[mask],
                                      reference.array(src["attributes"]["JOINTS_0"])[mask])
        self.assertEqual(load_json(stock / "untouched_info.json")["triangles"], 2)

    def test_reproducible_after_reordering_and_relocation(self):
        self.convert()
        new = self.root / "relocated/src"
        f.loose(new, dict(reversed(list(self.data.items()))))
        other = self.root / "relocated/out"
        self.invoke("convert", "--ua", new, "--profile", self.profile, "--out", other)
        self.assertEqual({x.relative_to(self.out): digest(x) for x in self.out.rglob("*") if x.is_file()},
                         {x.relative_to(other): digest(x) for x in other.rglob("*") if x.is_file()})

    def test_partial_batch_fails_nonzero_keeps_only_complete_unit(self):
        self.prepare()
        spec = load_json(self.profile)
        spec["units"].append({**spec["units"][0], "id": "second_card", "aliases": ["second"],
                              "entity": f.ENTITY.replace("test_card", "second_card"),
                              "animator": f.MODEL + "_missing"})
        dump(self.profile, spec)
        result = self.invoke("convert", "--ua", self.src, "--profile", self.profile, "--out", self.out, code=1)
        self.assertEqual([u["status"] for u in result["units"]], ["converted", "failed"])
        self.assertTrue((self.out / "test_card/test_card.glb").is_file())
        self.assertFalse((self.out / "second_card").exists())
        self.assertFalse(list(self.out.glob(".working-*")))
        self.assertEqual(self.invoke("verify", self.out, code=1)["failed"], 1)

    def test_same_animator_explicitly_shared_entities_get_separate_outputs(self):
        self.prepare()
        spec = load_json(self.profile)
        spec["units"].append({**spec["units"][0], "id": "distinct_card", "aliases": ["distinct"],
                              "entity": f.ENTITY.replace("test_card", "distinct_card"),
                              "shared_animator": "Two test entities intentionally share a mesh."})
        dump(self.profile, spec)
        result = self.invoke("convert", "--ua", self.src, "--profile", self.profile, "--out", self.out)
        self.assertEqual(result["units"][0]["same_mesh_as"], ["distinct_card"])
        self.assertEqual(result["units"][1]["same_mesh_as"], ["test_card"])
        self.assertEqual(result["units"][1]["entity_check"], "source record only (Lua absent)")
        for ident in ("test_card", "distinct_card"):
            self.assertEqual(Glb(self.out / ident / (ident + ".glb")).g["asset"]["extras"]["entity"], ident)
        self.assertFalse((self.out / "distinct_card/source" / f.ENTITY).exists())
        self.invoke("verify", self.out)

    def test_stage_is_honest_without_glb_or_optional_wtp(self):
        del self.data[f.WTP]
        result = self.convert(command="stage")
        self.assertEqual(result["units"][0]["status"], "staged")
        self.assertFalse(list(self.out.rglob("*.glb")))
        self.assertIsNone(load_json(self.out / "test_card/model.json")["materials"]["paper"]["wtp"])
        self.assertEqual(self.invoke("verify", self.out)["units"][0]["status"], "verified_staging_only")

    def test_qualified_external_and_explicit_external(self):
        self.data[f.MODEL + ".whm"] = f.model_bytes(ref=False, coarse=False)
        self.data[f.MODEL + ".whe"] = f.whe_bytes(external=f.PROVIDER + "#turn")
        result = self.convert("--all-frames")
        self.assertNotIn("1", result["units"][0]["audit"]["lod"])
        self.assertEqual(result["units"][0]["audit"]["skeletal_clips"], 2)
        self.out = self.root / "explicit"
        self.data[f.MODEL + ".whe"] = f.whe_bytes(external="listed")
        self.convert(clips={"listed": {"model": f.PROVIDER, "clip": "turn"}}, require_clips=["listed"])
        self.invoke("verify", self.out)

    def test_detect_replaced_glb_extra_file_and_changed_license(self):
        self.convert()
        glb = self.out / "test_card/test_card.glb"
        original = glb.read_bytes()
        glb.write_bytes(original[:-1])
        self.assertIn("changed unit files", self.invoke("verify", self.out, code=1)["units"][0]["error"])
        glb.write_bytes(original)
        (self.out / "test_card/extra").write_bytes(b"added")
        self.assertIn("extra", self.invoke("verify", self.out, code=1)["units"][0]["error"])
        (self.out / "Notices/LICENSE").write_bytes(b"tampered")
        self.assertIn("notice changed", self.invoke("verify", self.out, code=2)["error"])

    def test_existing_or_overlapping_output_never_overwritten(self):
        self.prepare()
        for dst in (self.src, self.src / "inner", self.root / "game/out"):
            (self.root / "game").mkdir(exist_ok=True)
            (self.root / "game/Mod.module").write_text("fixture")
            with self.subTest(dst=dst):
                self.invoke("stage", "--ua", self.src, "--profile", self.profile, "--out", dst, code=2)
        self.assertFalse((self.src / "inner").exists())
        self.assertFalse((self.root / "game/out").exists())
        self.assertEqual((self.src / f.ENTITY).read_bytes(), self.data[f.ENTITY])

    def test_missing_texture_blocks_gray_fallback_and_partial_output(self):
        del self.data[f.ALBEDO]
        result = self.convert(code=1)
        self.assertIn("missing source: art/textures/lab/swatch.rsh", result["units"][0]["error"])
        self.assertFalse((self.out / "test_card").exists())
        self.assertFalse(list(self.out.rglob("*.whm")))

    def test_unsafe_shader_reference_fails_before_access(self):
        self.data[f.MODEL + ".whm"] = f.model_bytes(texture="../../other_root/secret")
        result = self.convert(code=1)
        self.assertIn("unsafe member path", result["units"][0]["error"])
        self.assertFalse((self.out / "test_card").exists())

    def test_bad_motion_reference_is_not_resolved_by_searching_other_models(self):
        self.data[f.MODEL + ".whe"] = f.whe_bytes(external="turn")
        result = self.convert(code=1)
        self.assertIn("unresolved clip 'turn'", result["units"][0]["error"])

    def test_malformed_chunk_is_rejected(self):
        bad = bytearray(f.model_bytes())
        struct.pack_into("<i", bad, 24 + 12, -20)
        self.data[f.MODEL + ".whm"] = bad
        result = self.convert(code=1)
        self.assertIn("chunk bounds", result["units"][0]["error"])

    def test_explicit_config_cannot_replace_native_clip(self):
        result = self.convert(code=1, clips={"idle": {"model": f.PROVIDER, "clip": "turn"}})
        self.assertIn("conflicts with embedded", result["units"][0]["error"])

    def test_nested_reference_inherits_only_its_own_animation_name(self):
        ref = f.chunk("DATAXREF", f.string(f.PROVIDER) + f.string("turn"))
        self.data[f.MODEL + ".whm"] = f.model_bytes(ref=False) + f.chunk("FOLDANIM", ref, "external", 3)
        self.convert("--all-frames")
        desc = load_json(self.out / "test_card/model.json")
        self.assertEqual(desc["clips"]["external"]["source"], f.PROVIDER)
        self.assertEqual(desc["clips"]["external"]["source_clip"], "turn")
        self.invoke("verify", self.out)

    def test_no_external_clip_cycles(self):
        self.data[f.PROVIDER] = f.document(f.chunk("DATAANIM", f.string(f.PROVIDER) + f.string("turn"), "turn"))
        self.assertIn("cycle", self.convert(code=1)["units"][0]["error"])

    def test_no_external_clip_from_incompatible_bind(self):
        self.data[f.PROVIDER] = f.provider(offset=3.5)
        self.assertIn("incompatible external bind", self.convert(code=1)["units"][0]["error"])

    def test_missing_external_provider(self):
        del self.data[f.PROVIDER]
        self.assertIn("missing source: " + f.PROVIDER, self.convert(code=1)["units"][0]["error"])

    def test_invalid_triangle(self):
        self.data[f.MODEL + ".whm"] = f.model_bytes(bad_index=True)
        self.assertIn("out of range triangle", self.convert(code=1)["units"][0]["error"])

    def test_invalid_bone(self):
        self.data[f.MODEL + ".whm"] = f.model_bytes(bad_bone=True)
        self.assertIn("unmapped weighted", self.convert(code=1)["units"][0]["error"])

    def test_cycle_in_motion_graph(self):
        self.data[f.MODEL + ".whe"] = f.whe_bytes(cycle=True)
        self.assertIn("cycle", self.convert(code=1)["units"][0]["error"])


class ReadbackTests(Workspace):
    def test_independent_frame_and_geometry_checks_reject_changes(self):
        asset = self.asset()
        path = self.out / "fixture.glb"
        export_glb(asset, path)
        original = path.read_bytes()
        glb = Glb(path)
        g = glb.g
        start = struct.unpack_from("<I", original, 12)[0] + 28
        first = g["meshes"][0]["primitives"][0]
        lod = g["meshes"][1]["primitives"][0]
        animation = g["animations"][0]
        # Modification is applied to actual binary bytes, independently of manifest checks.
        for index, offset, fmt, value, error in (
            (first["attributes"]["POSITION"], 0, "f", 4., "vertex stream"),
            (lod["indices"], 0, "I", 0, "triangle indices"),
            (first["attributes"]["WEIGHTS_0"], 0, "f", .5, "skin weights"),
            (g["skins"][0]["inverseBindMatrices"], 48, "f", -4., "inverse bind"),
            (animation["samplers"][0]["input"], 4, "f", .36, "frame times"),
            (animation["samplers"][0]["output"], 12, "f", .77, "frame 1"),
            (animation["samplers"][0]["output"], 36, "f", .77, "frame 3"),
        ):
            with self.subTest(error=error):
                accessor = g["accessors"][index]
                view = g["bufferViews"][accessor["bufferView"]]
                changed = bytearray(original)
                struct.pack_into("<" + fmt, changed, start + view["byteOffset"] + offset, value)
                path.write_bytes(changed)
                with self.assertRaisesRegex(Problem, error):
                    compare(asset, path, all_frames=True)

    def test_animator_and_marker_parent_read_back(self):
        asset = self.asset()
        path = self.out / "example.glb"
        export_glb(asset, path)
        glb = Glb(path)
        marker = next(i for i, node in enumerate(glb.g["nodes"]) if node["name"] == "pin")
        self.assertEqual(glb.parents[marker], 1)
        self.assertAlmostEqual(glb.g["nodes"][marker]["matrix"][12], -.2)
        np.testing.assert_allclose(glb.array(glb.g["meshes"][1]["primitives"][0]["attributes"]["POSITION"]),
                                   [[0., 0., 0.], [-1., 0., 0.], [-1., 1., 0.]])


class Delivery(Workspace):
    def test_four_unit_batch_with_override_and_split_layers(self):
        spec = {"source": "Four generated geometric cards, no donor files", "units": []}
        base = {f.ALBEDO: f.rsh(), f.WTP: f.wtp(), f.PROVIDER: f.provider()}
        active, fallback = {}, {}
        for i in range(4):
            name = f"card_{i}"
            stem = f.MODEL + str(i)
            data = {stem + ".whm": f.model_bytes(revision=f"card{i}"), stem + ".whe": f.whe_bytes()}
            mod = f.TYR if i == 2 else f.UA
            (active if mod == f.UA else fallback).update(data)
            pair = [f.signature(data, mod, stem)]
            if i == 3:
                older = {stem + ".whm": f.model_bytes(revision="earlier"), stem + ".whe": f.whe_bytes(event="old")}
                fallback.update(older)
                pair.append(f.signature(older, f.TYR, stem))
            spec["units"].append({"id": name, "entity": f.ENTITY.replace("test_card", name),
                                  "animator": stem, "pairs": pair, "aliases": []})
        dump(self.profile, spec)
        f.loose(self.src / f.UA / "DaTa", active)
        f.loose(self.src / f.TYR / "DATA", fallback)
        f.sga(self.root / "base.sga", base)
        result = self.invoke("convert", "--layer", "mods=" + str(self.src), "--layer",
                             "base=" + str(self.root / "base.sga"), "--profile", self.profile,
                             "--out", self.out, "--all-frames")
        self.assertEqual([u["variant"] for u in result["units"]], [f.UA, f.UA, f.TYR, f.UA])
        self.assertEqual(result["units"][3]["files"]["whm"]["shadowed"][0]["mod_root"], f.TYR)
        self.assertEqual(len(list(self.out.rglob("*.glb"))), 4)
        self.assertEqual([u["status"] for u in self.invoke("verify", self.out)["units"]], ["verified"] * 4)

    def test_new_example_from_an_unrelated_working_folder(self):
        sample = self.root / "example"
        command = [sys.executable, "-I", "-B", str(HERE / "examples/make_demo.py"), str(sample)]
        subprocess.run(command, cwd=self.root, check=True, timeout=15, capture_output=True)
        args = ["--profile", sample / "demo.json", "--layer", "card=" + str(sample / "Loose"), "--layer",
                "clips=" + str(sample / "motions.sga"), "--layer", "paint=" + str(sample / "materials.zip"),
                "--index", sample / "materials.tsv"]
        self.invoke("convert", *args, "--all-frames", "--out", self.out, subprocess_cli=True)
        self.invoke("verify", self.out, subprocess_cli=True)
        meta = load_json(self.out / "test_card/model.json")
        self.assertEqual(meta["clips"]["swing"]["source"], f.PROVIDER)
        self.assertEqual(meta["clips"]["swing"]["source_clip"], "turn")

    def test_public_bundle_is_an_exact_reproducible_text_allow_list(self):
        import zipfile
        from build_source_zip import bundle, PUBLIC
        data = bundle()
        self.assertEqual(bundle(), data)
        with zipfile.ZipFile(io.BytesIO(data)) as z:
            self.assertEqual(z.namelist(), ["CloudImports/" + path for path in sorted(PUBLIC)])
            for name in z.namelist():
                self.assertTrue(name.endswith((".py", ".md", ".txt", ".json", "/LICENSE", "/.gitignore")))
                self.assertEqual(z.getinfo(name).date_time, (1980, 1, 1, 0, 0, 0))
                text = z.read(name).decode("utf-8")
                self.assertNotIn("\0", text)
                self.assertNotIn(str(HERE), text)

# SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Synthetic cards exercise the WHE layout reported from the local source check."""
import fixtures as f
from test_import import Workspace
from sources import load_json, sha

STEM = "art/ebps/races/eldar/troops/falcon_grav_tank"


def xref(alias="swing", clip="death_1", stem=STEM, *, body=None, folder=3, version=1, count=1):
    if body is None:
        body = f.string(stem) + f.string(clip)
    item = f.chunk("DATAXREF", body, "", version)
    return f.chunk("FOLDANIM", item * count, alias, folder)


class WheReferences(Workspace):
    def setUp(self):
        super().setUp()
        self.data[f.MODEL + ".whm"] = f.model_bytes(ref=False)
        self.data.pop(f.PROVIDER)
        self.data[STEM + ".whm"] = f.document(f.skeleton(), f.clip("death_1"))
        self.base = f.whe_bytes(external="swing")
        self.data[f.MODEL + ".whe"] = self.base + xref()

    def test_two_refs_to_one_provider_from_sga(self):
        data = self.data.pop(STEM + ".whm")
        f.sga(self.root / "base.sga", {STEM.upper() + ".WHM": data})
        self.data[f.MODEL + ".whe"] += xref("other_alias", stem=STEM.upper().replace("/", "\\") + ".WhM")
        self.convert("--layer", "base=" + str(self.root / "base.sga"), "--all-frames")
        folder = self.out / "test_card"
        meta = load_json(folder / "model.json")
        self.assertEqual(meta["motions"]["m_turn"], ["swing"])
        for name in ("swing", "other_alias"):
            self.assertEqual(meta["clips"][name]["whe_xref"], {"model": STEM + ".whm", "clip": "death_1"})
            self.assertEqual(meta["clips"][name]["source_clip"], "death_1")
            self.assertEqual(meta["clips"][name]["sha256"], sha(data))
        inputs = load_json(folder / "manifest.json")["inputs"]
        self.assertEqual(inputs[STEM + ".whm"]["roles"], ["external_clips"])
        self.assertEqual(len(list(folder.rglob("falcon_grav_tank.whm"))), 1)
        self.invoke("verify", self.out, "--all-frames", subprocess_cli=True)

    def test_ten_exact_refs_no_whm_refs_or_manual_map(self):
        names = [f"death_{i}" for i in range(1, 11)]
        self.data[STEM + ".whm"] = f.document(f.skeleton(), *(f.clip(name) for name in names))
        refs = b"".join(xref("slot_" + name, name) for name in names)
        self.data[f.MODEL + ".whe"] = f.whe_bytes("slot_death_1") + f.chunk("FOLDWRAP", refs)
        result = self.convert("--all-frames")
        self.assertEqual(result["units"][0]["audit"]["skeletal_clips"], 11)
        meta = load_json(self.out / "test_card/model.json")
        self.assertEqual([meta["clips"]["slot_" + name]["source_clip"] for name in names], names)
        self.invoke("verify", self.out)

    def test_unnamed_folder_uses_explicit_source_clip(self):
        self.data[f.MODEL + ".whe"] = f.whe_bytes("death_1") + xref("")
        self.assertEqual(self.asset().bank.info["death_1"]["source"], STEM + ".whm")

    def test_missing_provider_keeps_exact_path(self):
        del self.data[STEM + ".whm"]
        self.assertIn(STEM + ".whm", self.convert(code=1)["units"][0]["error"])

    def test_absent_clip_rejected_even_if_local_alias_exists_in_provider(self):
        self.data[STEM + ".whm"] = f.document(f.skeleton(), f.clip("swing"))
        self.assertIn("unresolved clip 'death_1'", self.convert(code=1)["units"][0]["error"])

    def test_malformed_or_ambiguous_record_is_fatal(self):
        for i, record in enumerate((
            xref(body=f.string(STEM)), xref(body=f.string(STEM) + f.string("death_1") + b"!"),
            xref(body=b""), xref(stem="../outside"), xref(stem="C:/outside"),
            xref(stem="art/ebps/../outside"), xref(count=2), xref(folder=2), xref(version=3),
            xref() + xref("SWING"), xref("idle"), xref(body=f.string(STEM) + f.num(1000) + b"x")
        )):
            with self.subTest(i=i):
                self.out = self.root / f"bad{i}"
                self.data[f.MODEL + ".whe"] = self.base + record
                self.assertEqual(self.convert(code=1)["units"][0]["status"], "failed")
                self.assertFalse((self.out / "test_card").exists())

    def test_conflicting_manual_mapping(self):
        self.assertIn("conflicts", self.convert(code=1, clips={"swing": {"model": f.PROVIDER,
                                                                         "clip": "turn"}})["units"][0]["error"])

    def test_conflicting_whm_reference(self):
        self.data[f.MODEL + ".whm"] = f.model_bytes(ref=True)
        self.data[f.MODEL + ".whe"] = self.base + xref("external")
        self.assertIn("conflicting WHM/WHE", self.convert(code=1)["units"][0]["error"])

    def test_original_bind_guard_still_applies(self):
        self.data[STEM + ".whm"] = f.document(f.skeleton(2.), f.clip("death_1"))
        self.assertIn("incompatible external bind", self.convert(code=1)["units"][0]["error"])

    def test_source_self_cycle_rejected(self):
        self.data[f.MODEL + ".whe"] = self.base + xref("swing", "swing", f.MODEL)
        self.assertIn("cycle", self.convert(code=1)["units"][0]["error"])

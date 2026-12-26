#!/usr/bin/env python3
"""Tests for the full-surface C# generator (tools/readmodel_gen/full_surface_gen.py).

Run from the repository root:
    python -m unittest tools.readmodel_gen.test_full_surface_gen
    python tools/readmodel_gen/test_full_surface_gen.py
"""
from __future__ import annotations

import copy
import collections
import json
import re
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.path.insert(0, str(HERE))

import full_surface_gen as fsg  # noqa: E402
import readmodel_gen as gen  # noqa: E402

PROD_MODEL_DIR = ROOT / "extensions" / "readmodel" / "src"
PROD_INVENTORY_PATH = ROOT / "specs" / "readmodel" / "inventory.full.v1.json"
PROD_OVERLAY_PATH = ROOT / "specs" / "readmodel" / "inventory-overlay.v1.json"
PROD_SPEC_PATH = ROOT / "specs" / "readmodel" / "full-surface.v1.json"
SDK_FULL_RELDIR = "extensions/src/Oreo.Extensions.Sdk/Generated/FullSurface"
BINDINGS_FULL_RELDIR = "extensions/src/Oreo.Extensions.Bindings/Generated/FullSurface"
COVERAGE_RELPATH = "docs/generated/full-surface-coverage.md"


def _run(cmd: list[str], *, cwd: Path = ROOT, timeout: int = 300) -> subprocess.CompletedProcess[str]:
    return subprocess.run(cmd, cwd=str(cwd), capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=timeout)


class FullSurfaceGeneratorTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        cls.spec_text = PROD_SPEC_PATH.read_text(encoding="utf-8")
        cls.spec = json.loads(cls.spec_text)
        cls.inventory = json.loads(PROD_INVENTORY_PATH.read_text(encoding="utf-8"))
        cls.legacy_outputs = gen.generate_outputs(PROD_MODEL_DIR)
        cls.base_outputs = gen.generate_outputs(
            PROD_MODEL_DIR, PROD_INVENTORY_PATH, PROD_OVERLAY_PATH, include_full_surface=False
        )
        cls.full_generate = gen.generate_outputs(PROD_MODEL_DIR, PROD_INVENTORY_PATH, PROD_OVERLAY_PATH)
        cls.outputs, cls.report = fsg._build_outputs(
            cls.spec_text, cls.inventory, cls.base_outputs, ROOT, include_rows=True
        )
        cls.implemented = [a for a in cls.spec["accessors"] if a.get("state") == "implemented"]
        cls.deferred = [a for a in cls.spec["accessors"] if a.get("state") != "implemented"]
        cls.catalog = fsg.EnumCatalog(cls.inventory, ROOT)
        cls.rows_by_id = {r["accessor_id"]: r for r in cls.report["rows"]}

    # ------------------------------------------------------------------ determinism / API
    def test_generator_is_deterministic_and_public_api_agrees(self) -> None:
        rendered = fsg.render_full_surface(self.spec_text, self.inventory, self.base_outputs, ROOT)
        self.assertEqual(rendered, self.outputs)
        report = fsg.analyze_surface(self.spec_text, self.inventory, self.base_outputs, ROOT)
        self.assertEqual(report["accessors"], self.report["accessors"])
        self.assertEqual(report["rows"], self.report["rows"])
        self.assertEqual(report["handles"], self.report["handles"])
        summary = fsg.summarize_outputs(self.outputs)
        self.assertEqual(summary["implemented"], len(self.implemented))
        self.assertEqual(summary["emitted_property"], self.report["accessors"]["emitted_property"])
        self.assertEqual(summary["emitted_method"], self.report["accessors"]["emitted_method"])
        self.assertEqual(summary["files"], len(self.outputs))

    # ------------------------------------------------------------------ counts / mapping
    def test_counts_match_implemented_accessors_and_deferred_are_absent(self) -> None:
        accessors = self.report["accessors"]
        self.assertEqual(accessors["implemented"], len(self.implemented))
        self.assertEqual(accessors["skipped"], 0, self.report["skipped"][:10])
        self.assertEqual(
            accessors["emitted_property"] + accessors["emitted_method"] + accessors["satisfied_existing"]
            + accessors.get("helper_only", 0) + accessors.get("promoted_alias", 0),
            len(self.implemented),
        )
        rows = self.report["rows"]
        self.assertEqual(len(rows), len(self.implemented))
        self.assertEqual([r["accessor_id"] for r in rows], [a["accessor_id"] for a in self.implemented])
        self.assertEqual(sum(1 for r in rows if r["status"] == "emitted" and r["member_kind"] == "property"), accessors["emitted_property"])
        self.assertEqual(sum(1 for r in rows if r["status"] == "emitted" and r["member_kind"] == "method"), accessors["emitted_method"])
        self.assertEqual(sum(1 for r in rows if r["status"] == "existing"), accessors["satisfied_existing"])
        self.assertEqual(sum(1 for r in rows if r["status"] == "helper"), accessors.get("helper_only", 0))
        self.assertEqual(sum(1 for r in rows if r["status"] == "promoted"), accessors.get("promoted_alias", 0))
        # Every emitter signature is represented by exactly one generated public member.
        emitted = [r for r in rows if r["status"] == "emitted"]
        self.assertEqual(len(emitted), accessors["emitted_property"] + accessors["emitted_method"])
        self.assertEqual(len({(r["handle"], r["member"]) for r in emitted if r["member_kind"] == "property"}), accessors["emitted_property"])
        # No deferred accessor id leaks into the mapping or generated C#.
        deferred_ids = {a["accessor_id"] for a in self.deferred}
        emitted_ids = {r["accessor_id"] for r in emitted}
        self.assertFalse(deferred_ids & emitted_ids)
        all_sdk = "\n".join(v for k, v in self.outputs.items() if k.startswith(SDK_FULL_RELDIR))
        for row in emitted:
            self.assertIn(f"public {row['cs_type']} {row['member']}", row["cs_signature"])
            self.assertTrue(f"{row['accessor_id']}u" in all_sdk, f"accessor id missing from SDK: {row['key']}")
        # Deferred counts and reasons reflect the spec exactly.
        self.assertEqual(self.report["spec_counts"]["total_accessors"], len(self.spec["accessors"]))
        self.assertEqual(self.report["spec_counts"]["deferred"], len(self.deferred))
        self.assertEqual(sum(self.report["deferred_reasons"].values()), len(self.deferred))
        # Handles partition the implemented accessors and only non-empty handles exist.
        self.assertEqual(sum(h["implemented"] for h in self.report["handles"]), len(self.implemented))
        for h in self.report["handles"]:
            self.assertEqual(
                h["emitted_property"] + h["emitted_method"] + h["satisfied_existing"]
                + h.get("helper", 0) + h.get("promoted", 0) + h["skipped"],
                h["implemented"],
            )
            self.assertTrue(h["implemented"] > 0)
            self.assertIn(f"{h['handle']}.g.cs", "\n".join(self.outputs))

    def test_generated_public_members_match_rows_and_avoid_duplicates(self) -> None:
        seen: set[tuple[str, str, str]] = set()
        for row in self.report["rows"]:
            if row["status"] != "emitted":
                continue
            key = (row["handle"], row["member"], row["cs_signature"])
            self.assertNotIn(key, seen, row["cs_signature"])
            seen.add(key)
            text = self.outputs[f"{SDK_FULL_RELDIR}/{row['handle']}.g.cs"]
            self.assertIn(f"accessor id <c>{row['accessor_id']}</c>", text)
            self.assertTrue(
                row["cs_signature"].replace(" { get; }", "") in text.replace("    public ", "public "),
                f"signature missing in handle file: {row['handle']}.{row['member']}",
            )
        # Public signatures expose only Oreo.Extensions types and primitives.
        forbidden_public = (
            "Oreo.Extensions.Bindings", "ReadTarget", "ReadSlotRequest", "ReadSourceFamily",
            "FullSurfaceValue", "FullSurfaceTarget", "BatchPort",
        )
        for rel, text in self.outputs.items():
            if not rel.startswith(SDK_FULL_RELDIR):
                continue
            for line in text.splitlines():
                stripped = line.strip()
                if not stripped.startswith("public "):
                    continue
                for token in forbidden_public:
                    self.assertNotIn(token, stripped, f"{rel}: {stripped}")
        # Existing members are not redeclared: each existing-satisfied member is
        # absent from the generated full-surface handle file.
        for item in self.report["satisfied_existing"]:
            rel = f"{SDK_FULL_RELDIR}/{item['handle']}.g.cs"
            if rel in self.outputs:
                self.assertIsNone(
                    re.search(rf"^\s*public\s+[^\n]*\b{re.escape(item['member'])}\b\s*(?:\{{|\(|=>|$)", self.outputs[rel], re.M),
                    f"existing member redeclared: {item}",
                )

    # ------------------------------------------------------------------ handles / enums
    def test_public_handles_factories_and_partials(self) -> None:
        self.assertEqual(
            {h["handle"] for h in self.report["handles"]},
            {"Techno", "House", "ObjectType", "Weapon", "Warhead", "Art", "Projectile", "Anim", "MapCell", "TerrainGrid", "Rules", "World", "ArtRegistry"},
        )
        for handle in ("TerrainGrid", "Rules", "World", "ArtRegistry"):
            text = self.outputs[f"{SDK_FULL_RELDIR}/{handle}.g.cs"]
            self.assertIn(f"public static {handle} Global() => default;", text)
            self.assertIn(f"public readonly partial struct {handle} : IEquatable<{handle}>", text)
        for handle in ("Techno", "House", "ObjectType", "Weapon", "Warhead", "Art", "Projectile", "Anim", "MapCell"):
            text = self.outputs[f"{SDK_FULL_RELDIR}/{handle}.g.cs"]
            self.assertIn(f"public readonly partial struct {handle}", text)
            self.assertNotIn(f"partial struct {handle} :", text)
        # ArtEntry maps onto the existing Art handle rather than a new ArtEntry type.
        self.assertNotIn("ArtEntry", {h["handle"] for h in self.report["handles"]})
        self.assertNotIn(f"{SDK_FULL_RELDIR}/ArtEntry.g.cs", self.outputs)
        # Bindings internal helper uses the generic Custom accessor seam.
        bindings = self.outputs[f"{BINDINGS_FULL_RELDIR}/FullSurfaceBatch.g.cs"]
        self.assertIn("ReadSlotRequest.Provider(target, ReadSourceFamily.Custom, 0u, ReadConversion.Identity, auxIndex: accessorId, customArg: customArg)", bindings)
        self.assertIn("ReadModelBatchRuntime.BatchPort", bindings)
        sdk_runtime = self.outputs[f"{SDK_FULL_RELDIR}/FullSurfaceRuntime.g.cs"]
        self.assertIn("new ReadTarget(subject: subject)", sdk_runtime)
        self.assertIn("new ReadTarget(typeNameHash: typeNameHash)", sdk_runtime)
        self.assertIn("new ReadTarget(cellX: (ushort)x, cellY: (ushort)y)", sdk_runtime)
        self.assertIn("internal readonly struct FullSurfaceTarget", sdk_runtime)
        self.assertIn("internal static string ReadString(", sdk_runtime)
        self.assertIn("internal static string? CombineArgs(", sdk_runtime)
        if self.report["accessors"].get("view_types", 0):
            self.assertIn(f"{SDK_FULL_RELDIR}/Views.g.cs", self.outputs)
        for rel in self.outputs:
            self.assertIn("DO NOT EDIT", self.outputs[rel].splitlines()[0], rel)

    def test_fieldless_public_enums_are_source_verified_and_collision_free(self) -> None:
        entries = self.report["enums"]["entries"]
        self.assertEqual(len(entries), len(self.catalog.entries))
        self.assertGreater(len(entries), 0)
        self.assertEqual(len({e["public_name"] for e in entries}), len(entries))
        self.assertEqual(len({e["type_id"] for e in entries}), len(entries))
        self.assertFalse({e["public_name"] for e in entries} & set(fsg._RESERVED_PUBLIC_TYPE_NAMES))
        public_names = {e["public_name"] for e in entries}
        for required in ("ObjectTypeObjectCategory", "MissionDataMissionType", "ExtUiWireUiProp", "ExtUiWireUiNodeKind", "CombatVeterancyRank"):
            self.assertIn(required, public_names)
            self.assertIn(f"public enum {required} : long\n", self.outputs[f"{SDK_FULL_RELDIR}/Enums.g.cs"])
        # Discriminants follow Rust source order (inventory's alphabetical
        # variant list is NOT used): ObjectCategory = Infantry, Vehicle, Aircraft, Building.
        objcat = self.catalog.by_id["vera20k_core::rules::object_type::ObjectCategory"]
        self.assertEqual(objcat["public_name"], "ObjectTypeObjectCategory")
        self.assertEqual(objcat["variants"], [("Infantry", 0), ("Vehicle", 1), ("Aircraft", 2), ("Building", 3)])
        pip = self.catalog.by_id["vera20k_core::rules::object_type::PipScale"]
        self.assertEqual(pip["variants"], [("None", 0), ("Ammo", 1), ("Tiberium", 2), ("Passengers", 3), ("Power", 4), ("MindControl", 5)])
        mission = self.catalog.by_id["vera20k_core::rules::mission_data::MissionType"]
        self.assertEqual(mission["variants"][0], ("Sleep", 0))
        self.assertEqual(dict(mission["variants"])["Attack"], 1)
        self.assertEqual(dict(mission["variants"])["SpyplaneOverfly"], 31)
        # Every implemented enum-typed accessor resolves to an emitted public enum.
        enum_accessors = 0
        for a in self.implemented:
            semantic = str(a.get("semantic") or "")
            if (
                a.get("cs_type") in ("long", "long?")
                and "->" not in semantic
                and self.catalog.is_known_enum(semantic)
            ):
                enum_accessors += 1
                entry = self.catalog.resolve_semantic(semantic)
                self.assertIsNotNone(entry, f"unresolved enum semantic {semantic!r} for {a['key']}")
                self.assertIn(f"public enum {entry['public_name']} : long", self.outputs[f"{SDK_FULL_RELDIR}/Enums.g.cs"])
                row = self.rows_by_id[a["accessor_id"]]
                if row["status"] in ("emitted", "existing", "promoted"):
                    self.assertTrue(row["cs_type"].startswith(entry["public_name"]), (row["cs_type"], entry["public_name"]))
        self.assertGreater(enum_accessors, 0)
        # Data-carrying/generic enums are not emitted as public enums.
        emitted_ids = {e["type_id"] for e in entries}
        self.assertNotIn("vera20k_core::assets::csf_file::CsfArg", emitted_ids)  # data-carrying + generic
        self.assertNotIn("vera20k_core::map::authored_overlay::AuthoredOverlayFinalizeError", emitted_ids)
        self.assertEqual(sum(self.report["enums"]["deferred_reasons"].values()), self.report["enums"]["deferred"])
        self.assertEqual(len(entries) + self.report["enums"]["deferred"], self.report["enums"]["inventory_total"])

    # ------------------------------------------------------------------ phase2 views
    def test_phase2_views_cover_composite_codecs_and_parameterized_members(self) -> None:
        accessors = self.report["accessors"]
        if not accessors.get("view_types"):
            self.skipTest("scalar-only spec has no phase2 composite view rows")
        view_rows = [
            r for r in self.report["rows"]
            if r["status"] == "emitted" and str((r.get("return") or {}).get("kind", "")).startswith("view:")
        ]
        self.assertGreater(len(view_rows), 0)
        self.assertEqual(len([r for r in self.report["rows"] if r["status"] == "helper"]), accessors["helper_only"])
        self.assertGreater(accessors["helper_only"], 0, "expanded spec should carry helper leaf/index rows")
        views = self.outputs[f"{SDK_FULL_RELDIR}/Views.g.cs"]
        declared = set(re.findall(r"public readonly partial struct ([A-Za-z_][A-Za-z0-9_]*)", views))
        self.assertEqual(len(declared), accessors["view_types"])
        self.assertEqual(len(declared), len(self.report["view_types"]))
        # View names are unique and never collide with public enums/handles/reserved names.
        enum_names = {e["public_name"] for e in self.report["enums"]["entries"]}
        handles = {h["handle"] for h in self.report["handles"]}
        self.assertFalse(declared & enum_names)
        self.assertFalse(declared & handles)
        self.assertFalse(declared & set(fsg._RESERVED_PUBLIC_TYPE_NAMES))
        # Every emitted view-root member has a generated view type and appears in its handle file.
        for row in view_rows:
            ret = row["return"]
            if ret.get("codec") != "string":
                self.assertTrue(ret["base"] in declared, f"view type not declared: {ret['base']}")
            self.assertIn(f"public {ret['public_type']} {row['member']}", row["cs_signature"])
            handle_text = self.outputs[f"{SDK_FULL_RELDIR}/{row['handle']}.g.cs"].replace("    public ", "public ")
            self.assertTrue(
                row["cs_signature"].replace(" { get; }", "") in handle_text,
                f"view member missing in handle file: {row['handle']}.{row['member']}",
            )
        # Helper-only derived rows are never standalone handle members.
        for row in self.report["rows"]:
            if row["status"] == "helper":
                self.assertEqual(row["member"], "")
                self.assertEqual(row["reason"], "view-helper")
                self.assertEqual(row["cs_signature"], "")
                self.assertEqual(row["cs_type"], "")
        # All exposed root composite codecs are covered by an emitted member or an
        # alias to an already emitted exposed derived member.
        root_rows = [
            a for a in self.implemented
            if (a.get("exposed") is True or not a.get("derived"))
            and str(a.get("codec") or "scalar") not in ("scalar", "None", "none")
        ]
        root_codecs = collections.Counter(str(a.get("codec")) for a in root_rows)
        emitted_codecs = collections.Counter(str((r.get("return") or {}).get("codec")) for r in view_rows)
        covered_codecs: collections.Counter[str] = collections.Counter()
        for row in self.report["rows"]:
            if row["status"] == "promoted":
                target = self.rows_by_id.get(row.get("promoted_alias_of"))
                ret = (target or {}).get("return") or {}
            elif row["status"] == "emitted":
                ret = row.get("return") or {}
            else:
                continue
            codec = ret.get("codec")
            if codec:
                covered_codecs[str(codec)] += 1
        for codec, count in root_codecs.items():
            self.assertEqual(covered_codecs.get(codec, 0), count, f"codec {codec} root rows not all emitted/aliased")
        # Phase3 promoted rows: aliases reuse an existing exposed derived member;
        # promoted rows whose target is helper-only become normal public members.
        promoted_rows = [
            r for r in self.report["rows"] if r.get("promoted_from_accessor_id") is not None
        ]
        if promoted_rows:
            self.assertEqual(len(promoted_rows), accessors.get("promoted_rows", 0))
            self.assertEqual(
                accessors.get("promoted_alias", 0),
                sum(1 for r in promoted_rows if r["status"] == "promoted"),
            )
            self.assertEqual(
                accessors.get("promoted_emitted", 0),
                sum(1 for r in promoted_rows if r["status"] == "emitted"),
            )
            self.assertEqual(
                accessors["promoted_rows"],
                accessors.get("promoted_alias", 0) + accessors.get("promoted_emitted", 0),
            )
            emitted_members = {
                (r["handle"], r["member"], r["cs_signature"])
                for r in self.report["rows"] if r["status"] == "emitted"
            }
            for row in promoted_rows:
                if row["status"] != "promoted":
                    continue
                target = self.rows_by_id.get(row.get("promoted_alias_of"))
                self.assertIsNotNone(target, row.get("promoted_alias_of"))
                self.assertIn(target["status"], ("emitted", "existing"))
                self.assertEqual(row["member"], target["member"])
                self.assertEqual(row["cs_signature"], target["cs_signature"])
                self.assertIn((row["handle"], row["member"], row["cs_signature"]), emitted_members)
        # Codec-specific public shapes.
        for codec in ("view", "string", "vec", "array", "tuple", "enum", "result"):
            if not emitted_codecs.get(codec):
                continue
            if codec == "string":
                runtime_text = self.outputs[f"{SDK_FULL_RELDIR}/FullSurfaceRuntime.g.cs"]
                self.assertIn("internal static string ReadString(", runtime_text)
                self.assertIn("internal static string? TryReadString(", runtime_text)
                self.assertTrue(any(
                    row["cs_signature"].startswith("public string")
                    for row in view_rows if (row.get("return") or {}).get("codec") == "string"
                ))
            elif codec == "vec":
                self.assertIn("public int Count", views)
                self.assertIn("this[int index]", views)
                self.assertIn("ToArray()", views)
            elif codec == "array":
                self.assertIn("public int Length =>", views)
                self.assertIn("public int Count => Length;", views)
                self.assertIn("this[int index]", views)
            elif codec == "tuple":
                self.assertIn("public int Arity =>", views)
                self.assertIn("public int Length => Arity;", views)
                self.assertIn("Component0 =>", views)
            elif codec == "enum":
                self.assertIn("public long Discriminant", views)
                self.assertIn("public string Variant", views)
            elif codec == "result":
                self.assertIn("public long Discriminant", views)
                self.assertIn("public string Variant", views)
                self.assertIn("public bool IsOk => Discriminant == 1L;", views)
                self.assertIn("public bool IsErr => Discriminant == 0L;", views)
        # Parameterized composite/string rows become public methods; views carry encoded parent args.
        param_rows = [r for r in view_rows if (r.get("params") or [])]
        if param_rows:
            self.assertIn("private readonly string? _customArg;", views)
            self.assertIn("FullSurfaceReads.CombineArgs(_customArg", views)
            for row in param_rows:
                args = ", ".join(f"{p['cs_type']} {p['cs_name']}" for p in row["params"])
                expected = f"public {row['cs_type']} {row['member']}({args})"
                self.assertEqual(row["member_kind"], "method")
                self.assertEqual(row["cs_signature"], expected)
                self.assertTrue(expected in self.outputs[f"{SDK_FULL_RELDIR}/{row['handle']}.g.cs"], expected)
        # Existing scalar primary member stays while a colliding composite view uses a suffix.
        art = self.outputs[f"{SDK_FULL_RELDIR}/Art.g.cs"]
        if any(r["handle"] == "Art" and r["member"] == "CameoText" for r in view_rows):
            self.assertIn("public string? CameoText", art)

    # ------------------------------------------------------------------ legacy / check integration
    def test_runtime_fix_hidden_arg_deferrals_and_optional_payloads(self) -> None:
        # Hidden intermediate getter args are deferred by the spec; they must
        # never reappear as parameterless public C# members.
        requires = [
            a for a in self.spec["accessors"]
            if a.get("state") == "deferred" and a.get("reason") == "requires-parent-arguments"
        ]
        emitted_ids = {r["accessor_id"] for r in self.report["rows"]}
        for a in requires:
            self.assertNotIn(a["accessor_id"], emitted_ids)
        # Optional traversal chains are nullable, not throwing non-nullables.
        expected_nullable = {
            "PassengerCargoPassengers": "TechnoPassengerCargoPassengersView?",
            "ShieldStateTypeName": "string?",
            "ModelDeclFile": "string?",
            "PictureDeclFile": "string?",
        }
        for member, expected_type in expected_nullable.items():
            row = next((r for r in self.report["rows"] if r["status"] == "emitted" and r["member"] == member), None)
            if row is None:
                continue
            self.assertEqual(row["cs_type"], expected_type)
            self.assertIn(f"public {expected_type} {member}", row["cs_signature"])
        # Data-carrying enum / Result payload members are variant-gated and
        # therefore nullable TryRead members even when the descriptor says
        # optional=false for the active branch.
        views = self.outputs.get(f"{SDK_FULL_RELDIR}/Views.g.cs", "")
        if views:
            payload_checked = 0
            for block in re.finditer(r"public readonly partial struct (\w+)\n\{(.*?)\n\}", views, re.S):
                body = block.group(2)
                if "public long Discriminant" not in body:
                    continue
                for p in re.finditer(
                    r"public ([A-Za-z0-9_\.\?]+) (\w+)\n\s*\{\n\s*get\n\s*\{\n\s*var __fullSurfaceSlot = _target\.Read\(\d+u, _customArg\);\n\s*return FullSurfaceReads\.(TryRead\w+)\(",
                    body,
                ):
                    payload_checked += 1
                    self.assertTrue(p.group(1).endswith("?"), f"{block.group(1)}.{p.group(2)} should be nullable")
            self.assertGreater(payload_checked, 0, "expected at least one nullable enum/Result payload member")
            if "public readonly partial struct TerrainGridNativeCellIdentityView" in views:
                block = re.search(
                    r"public readonly partial struct TerrainGridNativeCellIdentityView\n\{(.*?)\n\}", views, re.S
                )
                self.assertIn("public ulong? Item0", block.group(1))

    # ------------------------------------------------------------------ legacy / check integration
    def test_legacy_and_inventory_outputs_stay_byte_identical(self) -> None:
        self.assertEqual(len(self.legacy_outputs), 49)
        self.assertEqual(len(self.base_outputs), 76)
        combined = dict(self.base_outputs)
        combined.update(self.outputs)
        self.assertEqual(len(combined), 76 + len(self.outputs))
        for rel, content in self.base_outputs.items():
            self.assertEqual(combined[rel], content, rel)
        for rel in self.outputs:
            self.assertNotIn(rel, self.base_outputs, f"full-surface output collides with legacy output: {rel}")
        # generate_outputs() includes the full-surface projection automatically
        # for the production/fixture inventory pair; include_full_surface=False
        # keeps the historical 76-output legacy+inventory+primary-handle set.
        self.assertEqual(set(self.full_generate), set(combined))
        for rel, content in combined.items():
            self.assertEqual(self.full_generate[rel], content, rel)
        full = gen.load_model(PROD_MODEL_DIR)
        operations = gen.load_operation_model(PROD_MODEL_DIR, {nt.name: nt for nt in full.newtypes})
        inventory, inv_digest = gen.inventory_gen.load_inventory(PROD_INVENTORY_PATH)
        overlay, overlay_digest = gen.inventory_gen.load_overlay(PROD_OVERLAY_PATH)
        rendered = gen.render_outputs(
            full, operations, inventory, overlay, inv_digest, overlay_digest,
            include_full_surface=True, repo_root=ROOT,
        )
        for rel, content in self.base_outputs.items():
            self.assertEqual(rendered[rel], content, rel)
        for rel, content in self.outputs.items():
            self.assertEqual(rendered[rel], content, rel)
        base_only = gen.render_outputs(
            full, operations, inventory, overlay, inv_digest, overlay_digest,
            include_full_surface=False, repo_root=ROOT,
        )
        self.assertEqual(base_only, self.base_outputs)

    def test_check_covers_full_surface_files_and_cli_check_passes(self) -> None:
        combined = dict(self.base_outputs)
        combined.update(self.outputs)
        self.assertEqual(gen.check_outputs(combined, ROOT), [])
        # Missing or stale full-surface outputs are detected by check_outputs.
        missing_rel = f"{SDK_FULL_RELDIR}/Rules.g.cs"
        missing = {k: v for k, v in combined.items() if k != missing_rel}
        # With the real root, omitting an expected file leaves the on-disk file
        # reported as extra (missing-file detection lives in the same check).
        missing_problems = gen.check_outputs(missing, ROOT)
        self.assertTrue(any(missing_rel in p for p in missing_problems), missing_problems)
        self.assertIn(f"extra generated file: {missing_rel}", missing_problems)
        stale = dict(combined)
        stale[missing_rel] = stale[missing_rel] + "\n// drift\n"
        self.assertIn(f"out-of-date generated file: {missing_rel}", gen.check_outputs(stale, ROOT))
        stale_doc = dict(combined)
        stale_doc[COVERAGE_RELPATH] = stale_doc[COVERAGE_RELPATH] + "\n"
        self.assertIn(f"out-of-date generated file: {COVERAGE_RELPATH}", gen.check_outputs(stale_doc, ROOT))
        result = _run([sys.executable, str(HERE / "readmodel_gen.py"), "--check"])
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("--check OK", result.stdout)
        self.assertIn("full-surface:", result.stdout)
        self.assertIn("fieldless enums", result.stdout)

    # ------------------------------------------------------------------ builds / consumer
    def test_bindings_and_sdk_release_builds_have_zero_warnings(self) -> None:
        for rel in (
            "extensions/src/Oreo.Extensions.Bindings/Oreo.Extensions.Bindings.csproj",
            "extensions/src/Oreo.Extensions.Sdk/Oreo.Extensions.Sdk.csproj",
        ):
            result = _run([
                "dotnet", "build", str(ROOT / rel), "-c", "Release", "--nologo",
                "-v:q", "-p:TreatWarningsAsErrors=true",
            ])
            self.assertEqual(result.returncode, 0, f"{rel}\n{result.stdout}\n{result.stderr}")

    def test_temp_consumer_compiles_with_only_using_oreo_extensions(self) -> None:
        consumer = r'''using Oreo.Extensions;

internal static class FullSurfaceConsumerProbe
{
    internal static void Probe()
    {
        Techno techno = default;
        _ = techno.AiFrozen;
        _ = techno.AirSpatialBucket;
        _ = techno.VeterancyRankValue;
        _ = techno.BodyFacingByte(0u);
        _ = techno.HasLiveContactWith(1UL);
        TechnoHealthView health = techno.HealthView;
        _ = health.Current;
        _ = health.IsFull(100);
        TechnoAmmoView? ammo = techno.AmmoView;
        _ = ammo?.Current;
        TechnoStorageBalesView bales = techno.StorageBales;
        _ = bales.Count;
        _ = bales.Length;
        _ = bales.IsEmpty;
        _ = bales.ToArray();
        _ = bales[0];
        TechnoBuildingConstructionControlView controls = techno.BuildingConstructionControl;
        _ = controls.Length;
        _ = controls.Item0;
        _ = controls[0];
        TechnoAirSlotCellView airSlot = techno.AirSlotCell;
        _ = airSlot.Item1;
        _ = airSlot.Item2;
        _ = airSlot.Component0;
        _ = techno.BodyFacingView.Current(0u);

        House house = default;
        _ = house.HouseTargetingObservationsHasEnemy;
        _ = house.EconomyCredits;
        _ = house.EconomyWeedStorageTotal;
        _ = house.Difficulty;
        _ = house.ProducedCount(ObjectTypeObjectCategory.Infantry, 0);
        _ = house.NativeScenarioName;
        HouseScenarioTeamRatiosView teamRatios = house.ScenarioTeamRatios;
        _ = teamRatios.Length;
        _ = teamRatios.ToArray();

        ObjectType objectType = ObjectType.FromTypeNameHash(1UL);
        _ = objectType.AbsorbsPassengers;
        _ = objectType.AirRangeBonus;
        ObjectTypeObjectCategory category = objectType.CategoryValue;
        PipScale pipScale = objectType.PipScaleValue;
        _ = objectType.AllowsAirstrike(true);
        _ = objectType.OwnerMask();
        _ = category == ObjectTypeObjectCategory.Infantry && pipScale == PipScale.Ammo;
        ObjectTypeFoundationView foundation = objectType.Foundation;
        _ = foundation.Discriminant;
        _ = foundation.Variant;

        Weapon weapon = Weapon.FromTypeNameHash(1UL);
        _ = weapon.BeamLightIntensity;
        _ = weapon.AresApplyDamage;
        _ = weapon.AresAbductor;

        Warhead warhead = Warhead.FromTypeNameHash(1UL);
        _ = warhead.AffectsOwner;
        _ = warhead.PhobosWarheadAnimRulesAnimListCreateAll;
        _ = warhead.Web;

        Art art = Art.FromTypeNameHash(1UL);
        _ = art.CanBeHidden;
        _ = art.DeployFrames;
        _ = art.CameoText;
        ArtModelView? model = art.Model;
        _ = model;

        MapCell cell = MapCell.At(1, 2);
        _ = cell.AcceptsSmudge;
        _ = cell.CanonicalRamp;
        _ = cell.BridgeCellFactsDirection;
        _ = cell.BridgeFacts;

        TerrainGrid grid = TerrainGrid.Global();
        _ = grid.Width;
        _ = grid.CellGridValue;
        _ = grid.Index(1, 2);
        _ = grid.PavementDamagedAt(1, 2);
        TerrainGridCellView? cellView = grid.Cell(1, 2);
        _ = cellView;
        _ = grid.CurrentTileRadarMetadata(1, 2);

        Rules rules = Rules.Global();
        _ = rules.Ares;
        _ = rules.AresFindBuilding("X");
        _ = rules.AiBaseSpacing;
        _ = rules.AlphaImage("X");

        World world = World.Global();
        _ = world.InputDelayTicks;
        _ = world.ActiveWaveId(1UL);
        _ = world.SpecialFlagsSectionFogOfWar;
        WorldAirSlotsView airSlots = world.AirSlots;
        _ = airSlots;
        _ = world.AreaGuardKeyCommand(1UL);

        Projectile projectile = Projectile.FromSubject(1UL);
        _ = projectile.AwaitingAnim;
        _ = projectile.FuseFramesRemaining;
        _ = projectile.TargetExpiry;
        _ = projectile.GetProjectileCollisionPolicyExplodesAirburst();
        ProjectileTargetView target = projectile.Target;
        _ = target.Discriminant;
        _ = target.Variant;

        Anim anim = Anim.FromSubject(1UL);
        _ = anim.DeathUnitHasTurret;
        _ = anim.DeathUnitFacing;
        _ = anim.WorldCoord;

        ArtRegistry artRegistry = ArtRegistry.Global();
        _ = artRegistry.IsEmpty;
        _ = artRegistry.DeclaresPicture("X");
        _ = artRegistry.AnimPresentationOnly("X");
        _ = artRegistry.ResolveAnimImageId("X");
        _ = artRegistry.ResolveDeclaredCameoId("X", "Y");
        ArtRegistryDrawOffsetsView offsets = artRegistry.DrawOffsets("X");
        _ = offsets.Length;
    }
}
'''
        csproj = f'''<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>disable</ImplicitUsings>
    <LangVersion>latest</LangVersion>
    <OutputType>Library</OutputType>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AssemblyName>FullSurfaceConsumerProbe</AssemblyName>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="{ROOT / 'extensions/src/Oreo.Extensions.Sdk/Oreo.Extensions.Sdk.csproj'}" />
  </ItemGroup>
</Project>
'''
        with tempfile.TemporaryDirectory(prefix="oreo_full_consumer_") as tmp:
            tmp_path = Path(tmp)
            (tmp_path / "Consumer.csproj").write_text(csproj, encoding="utf-8")
            (tmp_path / "Probe.cs").write_text(consumer, encoding="utf-8")
            result = _run([
                "dotnet", "build", str(tmp_path / "Consumer.csproj"), "-c", "Release",
                "--nologo", "-v:q", "-p:TreatWarningsAsErrors=true",
            ])
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)


if __name__ == "__main__":
    unittest.main(verbosity=2)

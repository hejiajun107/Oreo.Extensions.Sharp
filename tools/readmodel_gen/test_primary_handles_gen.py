#!/usr/bin/env python3
"""Primary-handle inventory projection tests (RFC 0002 R29/G15).

Run from the repository root:
    python -m unittest tools/readmodel_gen/test_primary_handles_gen.py -v
or together with the existing generator suite:
    python -m unittest discover -s tools/readmodel_gen -p "test_*.py"

Coverage:
  * model facts: ONLY executable inventory-model fields become public
    properties; unbound structural fields never leak as fake API;
  * naming/collisions: existing Techno legacy/generated members are skipped,
    duplicate public members are rejected, unsupported field types are skipped
    with a reported reason;
  * generated public API shape: factories, readonly live properties routed
    through the internal inventory batch runtime, no Bindings/Inventory types
    in public signatures, no public setters, no public inventory records/enums;
  * deferred honesty: models without a reviewed primary-handle mapping or
    without an executable internal runtime reader emit no public handle;
  * integration: readmodel_gen --check includes/owns the new SDK files and
    coverage doc; temp-root check detects altered/missing/extra primary files;
  * normal-consumer proof: extensions/tests/PrimaryHandleCompileProbe imports
    ONLY `using Oreo.Extensions;`, compiles all generated handle properties and
    factories, and runs host-free factory/unbound/equality checks.
"""
from __future__ import annotations

import copy
import json
import re
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.path.insert(0, str(HERE))

import readmodel_gen as gen  # noqa: E402
import primary_handles_gen as ph  # noqa: E402

PROD_MODEL_DIR = ROOT / "extensions" / "readmodel" / "src"
PROD_INVENTORY = ROOT / "specs" / "readmodel" / "inventory.full.v1.json"
PROD_OVERLAY = ROOT / "specs" / "readmodel" / "inventory-overlay.v1.json"
INVENTORY_MODEL = ROOT / "specs" / "readmodel" / "inventory-model.v1.json"
INVENTORY_BATCH = ROOT / "extensions" / "src" / "Oreo.Extensions.Bindings" / "Generated" / "Inventory" / "InventoryBatch.g.cs"
DOMAIN_OPS = ROOT / "extensions" / "src" / "Oreo.Extensions.Sdk" / "Generated" / "Operations" / "DomainOperations.g.cs"
TYPED_API = ROOT / "extensions" / "src" / "Oreo.Extensions.Sdk" / "TypedApi.cs"
PRIMARY_DIR_REL = ph.PRIMARY_HANDLES_GENERATED_RELDIR
PRIMARY_DOC_REL = ph.PRIMARY_HANDLES_COVERAGE_RELPATH
PROBE_PROJECT = ROOT / "extensions" / "tests" / "PrimaryHandleCompileProbe" / "PrimaryHandleCompileProbe.csproj"
PROBE_SOURCE = ROOT / "extensions" / "tests" / "PrimaryHandleCompileProbe" / "ConsumerProbe.cs"
PROBE_PROGRAM = ROOT / "extensions" / "tests" / "PrimaryHandleCompileProbe" / "Program.cs"

EXPECTED_PUBLIC_PROPERTIES: dict[str, list[str]] = {
    "Techno": ["BodyFacing", "Cloak"],
    "ObjectType": [
        "Cost", "Points", "Strength", "DontScore", "Speed",
        "Sight", "TechLevel", "Insignificant", "Passengers", "SizeLimit",
    ],
    "Weapon": [
        "Damage", "RangeLeptons", "Rof", "Speed", "Burst",
        "AmbientDamage", "MinimumRangeLeptons", "RadLevel", "NoMoneyNoTalk", "DontNeedMoney",
    ],
    "Warhead": [
        "CellSpreadF64", "CellInsetF32", "PercentAtMaxF64", "Wall", "Wood", "Fire",
        "PenetratesBunker", "InfDeath", "Conventional", "Rocker", "DirectRocker", "ProneDamageF64",
    ],
    "Art": ["Cameo", "AltCameo"],
    "Projectile": ["SourceId", "SpeedLeptonsPerFrame", "TracksTarget", "OnBridge"],
    "Anim": ["DrawFlags", "ZAdjust", "EffectiveEnd", "EffectiveLoopEnd", "Completed"],
    "MapCell": [
        "FinalTileIndex", "FinalSubTile", "Level", "LandType", "SlopeType",
        "TemplateHeight", "HeightInPixels", "GroundWalkBlocked", "OverlayBlocks",
        "OutsidePlayfield", "ZoneType", "BaseGroundWalkBlocked", "BaseBuildBlocked",
        "BaseLandType", "HasBridgeDeck", "BridgeWalkable", "BridgeTransition",
        "BridgeDeckLevel", "BridgeFlags",
    ],
}
EXPECTED_RUNTIME_METHODS: dict[str, str] = {
    "Techno": "ReadTechnoInventory",
    "ObjectType": "ReadObjectTypeInventory",
    "Weapon": "ReadWeaponTypeInventory",
    "Warhead": "ReadWarheadTypeInventory",
    "Art": "ReadArtEntryInventory",
    "Projectile": "ReadProjectileInventory",
    "Anim": "ReadAnimInventory",
    "MapCell": "ReadMapCellInventory",
}
EXPECTED_FACTORIES: dict[str, str] = {
    "Weapon": "public static Weapon FromTypeNameHash(ulong typeNameHash)",
    "Warhead": "public static Warhead FromTypeNameHash(ulong typeNameHash)",
    "Art": "public static Art FromTypeNameHash(ulong typeNameHash)",
    "ObjectType": "public static ObjectType FromTypeNameHash(ulong typeNameHash)",
    "Projectile": "public static Projectile FromSubject(ulong subject)",
    "Anim": "public static Anim FromSubject(ulong subject)",
}
PUBLIC_SCALARS = {"bool", "byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong", "float", "double"}


def _run(cmd: list[str], *, timeout: int = 240) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        cmd, cwd=str(ROOT), capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=timeout,
    )


class PrimaryHandleProjectionTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        cls.model_text = INVENTORY_MODEL.read_text(encoding="utf-8")
        cls.model = json.loads(cls.model_text)
        cls.batch_text = INVENTORY_BATCH.read_text(encoding="utf-8")
        cls.existing = {
            DOMAIN_OPS.relative_to(ROOT).as_posix(): DOMAIN_OPS.read_text(encoding="utf-8"),
        }
        cls.report = ph.analyze_primary_handles(cls.model_text, cls.batch_text, cls.existing)
        cls.outputs = ph.render_primary_handles(cls.model_text, cls.batch_text, existing_outputs=cls.existing)

    def test_only_executable_inventory_fields_are_projected(self) -> None:
        report = self.report
        actual = {h["handle"]: [f["cs_name"] for f in h["fields"]] for h in report["handles"]}
        self.assertEqual(actual, EXPECTED_PUBLIC_PROPERTIES)
        self.assertEqual(sum(len(v) for v in actual.values()), 64)
        self.assertEqual(report["deferred"], [{
            "model": "Terrain", "handle": None, "reason": "no-reviewed-primary-handle-policy",
        }])
        self.assertEqual(report["deferred_handles"], [])
        # Every projected property corresponds to an executable model field, and
        # no non-executable structural field name is ever emitted.
        models = {m["canonical"]: m for m in self.model["models"]}
        for handle in report["handles"]:
            model = models[handle["model"]]
            executable = {f["cs_name"] for f in model["fields"] if f.get("executable")}
            structural = {f["cs_name"] for f in model["fields"] if not f.get("executable")}
            emitted = {f["cs_name"] for f in handle["fields"]}
            self.assertTrue(emitted <= executable, handle["handle"])
            self.assertEqual(emitted & structural, set(), handle["handle"])
            # Skipped fields must be executable collisions or explicitly unsupported types.
            for skipped in handle["skipped_fields"]:
                self.assertIn(skipped["cs_name"], executable)
                self.assertIn(skipped["reason"], {
                    "existing-or-reserved-public-member",
                    "duplicate-public-property-name",
                    "unsupported-public-field-type:" + next(
                        (f["cs_type"] for f in model["fields"] if f["cs_name"] == skipped["cs_name"]), ""),
                    "missing-or-invalid-companion-status",
                    "invalid-public-property-name",
                })
        # Techno's executable inventory fields that already exist on the primary
        # Techno surface are skipped rather than redeclared.
        techno = next(h for h in report["handles"] if h["handle"] == "Techno")
        self.assertEqual(
            [(s["cs_name"], s["reason"]) for s in techno["skipped_fields"]],
            [
                ("Health", "existing-or-reserved-public-member"),
                ("Mission", "existing-or-reserved-public-member"),
                ("Ammo", "existing-or-reserved-public-member"),
                ("Owner", "existing-or-reserved-public-member"),
                ("Category", "existing-or-reserved-public-member"),
            ],
        )
        techno_file = self.outputs[f"{PRIMARY_DIR_REL}/Techno.g.cs"]
        for skipped in techno["skipped_fields"]:
            self.assertNotRegex(
                techno_file,
                rf"\bpublic\s+[\w<>\[\]\?]+\s+{re.escape(skipped['cs_name'])}\b",
                f"Techno.{skipped['cs_name']} must not be redeclared by the generated partial",
            )
        # Deferred structural fields on projected models never become public.
        for handle in report["handles"]:
            model = models[handle["model"]]
            emitted = {f["cs_name"] for f in handle["fields"]}
            structural = {f["cs_name"] for f in model["fields"] if not f.get("executable")}
            content = self.outputs[f"{PRIMARY_DIR_REL}/{handle['handle']}.g.cs"]
            for name in sorted(structural - emitted):
                self.assertNotRegex(content, rf"\bpublic\s+[\w<>\[\]\?]+\s+{re.escape(name)}\b")
        for name in ("BuildingOnline", "StableId", "NewTheater"):
            self.assertNotRegex(
                "".join(v for k, v in self.outputs.items() if k.startswith(PRIMARY_DIR_REL + "/")),
                rf"\bpublic\s+[\w<>\[\]\?]+\s+{re.escape(name)}\b",
            )
        self.assertEqual(sum(h["fields_deferred_structural"] for h in report["handles"]), 564)

    def test_generated_public_surface_is_scalar_only_and_has_no_bindings_leak(self) -> None:
        expected_files = {
            f"{PRIMARY_DIR_REL}/{name}.g.cs"
            for name in ["PrimaryHandleRuntime", *EXPECTED_PUBLIC_PROPERTIES]
        }
        gcs_files = {rel for rel in self.outputs if rel.startswith(PRIMARY_DIR_REL + "/")}
        self.assertEqual(gcs_files, expected_files)
        public_types: set[str] = set()
        for rel in sorted(gcs_files):
            content = self.outputs[rel]
            self.assertTrue(content.startswith("// <auto-generated> DO NOT EDIT."), rel)
            self.assertIn("regenerate with tools/readmodel_gen/readmodel_gen.py", content.splitlines()[0], rel)
            self.assertIn("namespace Oreo.Extensions;", content, rel)
            self.assertNotIn("#nullable disable", content, rel)
            for line in content.splitlines():
                stripped = line.strip()
                if stripped.startswith("///") or stripped.startswith("//"):
                    continue
                if re.match(r"^public\s+(?:readonly\s+partial\s+struct|static\s+class|sealed\s+class|class|record|enum|interface)\b", stripped):
                    m = re.search(r"\b(?:struct|class|record|enum|interface)\s+([A-Za-z_]\w*)", stripped)
                    if m:
                        public_types.add(m.group(1))
                if stripped.startswith("public "):
                    for forbidden in ("Bindings", "Inventory", "ReadOnlySpan", "IBatch", "ReadTarget", "Oreo.Extensions.Bindings"):
                        self.assertNotIn(forbidden, stripped, f"{rel}: public member leaks {forbidden}: {stripped}")
                    self.assertNotIn(" set ", stripped, f"{rel}: public setter leaked")
                    self.assertNotIn("set =>", stripped, f"{rel}: public setter leaked")
                    self.assertNotRegex(stripped, r"\{\s*get;\s*set;\s*\}", rel)
            if not rel.endswith("PrimaryHandleRuntime.g.cs"):
                self.assertIn("using System;", content, rel)
                self.assertIn("using InventoryRuntime = global::Oreo.Extensions.Bindings.Generated.Inventory.InventoryBatchRuntime;", content, rel)
                self.assertIn("using InventoryRecords = global::Oreo.Extensions.Bindings.Inventory;", content, rel)
        self.assertEqual(public_types, set(EXPECTED_PUBLIC_PROPERTIES))
        # Internal runtime helper must not expose any public type/member.
        runtime_helper = self.outputs[f"{PRIMARY_DIR_REL}/PrimaryHandleRuntime.g.cs"]
        self.assertIn("internal static class PrimaryHandleReads", runtime_helper)
        self.assertNotRegex(runtime_helper, r"(?m)^\s*public\s+(?:sealed\s+|static\s+)?(?:class|struct|record|enum|interface)\b")
        # Every projected property has the expected getter/status-gate pattern.
        for handle, props in EXPECTED_PUBLIC_PROPERTIES.items():
            rel = f"{PRIMARY_DIR_REL}/{handle}.g.cs"
            content = self.outputs[rel]
            for prop in props:
                m = re.search(
                    rf"public ([A-Za-z_]\w*) {prop}\s*\n\s*\{{\s*\n\s*get\s*\n\s*\{{\s*\n"
                    rf"\s*InventoryRecords\.\w+ state = ReadPrimaryState\(\);\s*\n"
                    rf'\s*PrimaryHandleReads\.RequirePresent\(state\.Status, "{re.escape(handle)}.{prop}"\);\s*\n'
                    rf'\s*PrimaryHandleReads\.RequirePresent\(state\.{prop}Status, "{re.escape(handle)}.{prop}"\);\s*\n'
                    rf"\s*return state\.{prop};\s*\n\s*\}}\s*\n\s*\}}",
                    content,
                )
                self.assertIsNotNone(m, f"{handle}.{prop} getter shape")
                assert m is not None
                self.assertIn(m.group(1), PUBLIC_SCALARS, f"{handle}.{prop} type {m.group(1)}")
                self.assertIn(f'PrimaryHandleReads.RequirePresent(state.Status, "{handle}.{prop}");', content)
        # Coverage doc is DO NOT EDIT and names every public handle/deferred model.
        doc = self.outputs[PRIMARY_DOC_REL]
        self.assertTrue(doc.startswith("<!-- <auto-generated> DO NOT EDIT."))
        self.assertIn("regenerate with tools/readmodel_gen/readmodel_gen.py", doc.splitlines()[0])
        self.assertIn("Projected public primary handles: **8**", doc)
        self.assertIn("Projected executable public properties: **64** of **69**", doc)
        self.assertIn("Deferred model `Terrain`: no-reviewed-primary-handle-policy", doc)
        for handle in EXPECTED_PUBLIC_PROPERTIES:
            self.assertIn(f"`{handle}`", doc)

    def test_factories_and_internal_routes_are_generated(self) -> None:
        for handle, expected_method in EXPECTED_RUNTIME_METHODS.items():
            rel = f"{PRIMARY_DIR_REL}/{handle}.g.cs"
            content = self.outputs[rel]
            self.assertIn(f"InventoryRuntime.{expected_method}(", content, handle)
            if handle in EXPECTED_FACTORIES:
                self.assertIn(EXPECTED_FACTORIES[handle], content, handle)
                self.assertIn("== 0UL", content, handle)
                self.assertIn("throw new ArgumentOutOfRangeException", content, handle)
                self.assertIn("public ulong TypeNameHash =>", content, handle) if handle in {
                    "Weapon", "Warhead", "Art", "ObjectType"} else self.assertIn("public ulong Subject =>", content, handle)
                self.assertNotRegex(content, r"public\s+\w+\s+FromIndex\(", handle)
            else:
                self.assertNotIn("public static", content, handle)
        # Read calls route one key through the internal runtime batch reader.
        self.assertIn("ReadObjectTypeInventory([_typeNameHash])[0]", self.outputs[f"{PRIMARY_DIR_REL}/ObjectType.g.cs"])
        self.assertIn("ReadWeaponTypeInventory([_typeNameHash])[0]", self.outputs[f"{PRIMARY_DIR_REL}/Weapon.g.cs"])
        self.assertIn("ReadProjectileInventory([_subject])[0]", self.outputs[f"{PRIMARY_DIR_REL}/Projectile.g.cs"])
        self.assertIn("ReadAnimInventory([_subject])[0]", self.outputs[f"{PRIMARY_DIR_REL}/Anim.g.cs"])
        self.assertIn("ReadTechnoInventory([Subject])[0]", self.outputs[f"{PRIMARY_DIR_REL}/Techno.g.cs"])
        self.assertIn("ReadMapCellInventory([PrimaryCellKey])[0]", self.outputs[f"{PRIMARY_DIR_REL}/MapCell.g.cs"])
        self.assertIn("private ulong PrimaryCellKey => (((ulong)(uint)X) << 32) | (uint)Y;", self.outputs[f"{PRIMARY_DIR_REL}/MapCell.g.cs"])
        # Negative factory/unbound checks are generated for every new handle.
        for handle in ("Weapon", "Warhead", "Art", "Projectile", "Anim"):
            content = self.outputs[f"{PRIMARY_DIR_REL}/{handle}.g.cs"]
            self.assertIn("handle is unbound (the default value has no", content, handle)
        self.assertIn("create a handle with Weapon.FromTypeNameHash(...)", self.outputs[f"{PRIMARY_DIR_REL}/Weapon.g.cs"])
        self.assertIn("create a handle with Projectile.FromSubject(...)", self.outputs[f"{PRIMARY_DIR_REL}/Projectile.g.cs"])
        self.assertIn("ObjectType.FromTypeNameHash(...)", self.outputs[f"{PRIMARY_DIR_REL}/ObjectType.g.cs"])
        # Existing Observable/handwritten identity requirements: MapCell remains
        # partial (needed to add generated members), ObjectType declares the hash
        # field inside the handwritten part so no CS0282 partial-field warning.
        typed_api = TYPED_API.read_text(encoding="utf-8")
        self.assertIn("public readonly partial struct MapCell : IEquatable<MapCell>", typed_api)
        self.assertIn("private readonly ulong _typeNameHash;", typed_api)
        self.assertIn("public bool Equals(ObjectType other) => Index == other.Index && _typeNameHash == other._typeNameHash;", typed_api)

    def test_deferred_structural_fields_unsupported_types_and_missing_runtime_stay_closed(self) -> None:
        model = copy.deepcopy(self.model)
        weapon = next(m for m in model["models"] if m["canonical"] == "WeaponType")
        # A structural (non-executable) field must never appear even if named plausibly.
        weapon["fields"].append({
            "name": "not_executable_fake", "source_member": "not_executable_fake",
            "cs_name": "NotExecutableFake", "status_name": "not_executable_fake_status",
            "status_cs_name": "NotExecutableFakeStatus", "cs_type": "int", "executable": False,
        })
        # An executable field with an unsupported public type is skipped and reported.
        weapon["fields"].append({
            "name": "fake_enum", "source_member": "fake_enum",
            "cs_name": "FakeEnum", "status_name": "fake_enum_status",
            "status_cs_name": "FakeEnumStatus", "cs_type": "InventoryFakeEnum", "executable": True,
        })
        model_text = json.dumps(model)
        report = ph.analyze_primary_handles(model_text, self.batch_text, self.existing)
        outputs = ph.render_primary_handles(model_text, self.batch_text, existing_outputs=self.existing)
        weapon_file = outputs[f"{PRIMARY_DIR_REL}/Weapon.g.cs"]
        self.assertNotIn("NotExecutableFake", weapon_file)
        self.assertNotIn("FakeEnum", weapon_file)
        self.assertNotIn("InventoryFakeEnum", weapon_file)
        skipped = next(h for h in report["handles"] if h["handle"] == "Weapon")["skipped_fields"]
        self.assertEqual(
            [(s["cs_name"], s["reason"]) for s in skipped],
            [("FakeEnum", "unsupported-public-field-type:InventoryFakeEnum")],
        )
        self.assertIn("unsupported-public-field-type:InventoryFakeEnum", outputs[PRIMARY_DOC_REL])
        # Missing internal runtime reader: entire new handle is deferred, no file emitted.
        # Keep the replacement method name outside the generated Read*Inventory
        # naming contract so runtime-method discovery sees no route for Anim.
        batch_without_anim = self.batch_text.replace("ReadAnimInventory", "ReadAnimMissing")
        report_missing = ph.analyze_primary_handles(self.model_text, batch_without_anim, self.existing)
        outputs_missing = ph.render_primary_handles(self.model_text, batch_without_anim, existing_outputs=self.existing)
        self.assertNotIn(f"{PRIMARY_DIR_REL}/Anim.g.cs", outputs_missing)
        self.assertIn("Deferred model `Anim`", outputs_missing[PRIMARY_DOC_REL])
        self.assertIn("no-internal-runtime-reader-for-AnimInventoryRecord", outputs_missing[PRIMARY_DOC_REL])
        self.assertIn("Deferred handle `Anim`", outputs_missing[PRIMARY_DOC_REL])
        self.assertNotIn("Anim", {h["handle"] for h in report_missing["handles"]})
        # Tolerate the extracted struct canonical name AnimObject -> public Anim.
        model_anim_object = json.loads(
            self.model_text
            .replace('"canonical": "Anim"', '"canonical": "AnimObject"')
            .replace('"AnimInventoryRecord"', '"AnimObjectInventoryRecord"')
        )
        batch_anim_object = self.batch_text.replace("AnimInventoryRecord", "AnimObjectInventoryRecord")
        report_alt = ph.analyze_primary_handles(json.dumps(model_anim_object), batch_anim_object, self.existing)
        anim_alt = next(h for h in report_alt["handles"] if h["handle"] == "Anim")
        self.assertEqual(anim_alt["model"], "AnimObject")
        self.assertEqual(anim_alt["record"], "AnimObjectInventoryRecord")
        self.assertEqual([f["cs_name"] for f in anim_alt["fields"]], EXPECTED_PUBLIC_PROPERTIES["Anim"])
        # A model with only structural fields never creates a public handle file.
        model_no_exec = copy.deepcopy(self.model)
        artifact = next(m for m in model_no_exec["models"] if m["canonical"] == "ArtEntry")
        for field in artifact["fields"]:
            field["executable"] = False
        outputs_no_exec = ph.render_primary_handles(json.dumps(model_no_exec), self.batch_text, existing_outputs=self.existing)
        self.assertNotIn(f"{PRIMARY_DIR_REL}/Art.g.cs", outputs_no_exec)
        self.assertIn("no-executable-inventory-fields", outputs_no_exec[PRIMARY_DOC_REL])


class PrimaryHandleIntegrationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        cls.outputs = gen.generate_outputs(PROD_MODEL_DIR, PROD_INVENTORY, PROD_OVERLAY)

    def test_committed_primary_handles_and_coverage_match_generator(self) -> None:
        primary = {rel: text for rel, text in self.outputs.items()
                   if rel.startswith(PRIMARY_DIR_REL + "/") or rel == PRIMARY_DOC_REL}
        self.assertEqual(len(primary), 10)
        for rel, text in primary.items():
            path = ROOT / rel
            self.assertTrue(path.is_file(), f"missing committed generated primary-handle file: {rel}")
            self.assertEqual(path.read_bytes(), text.encode("utf-8"), f"drifted primary-handle output: {rel}")
        self.assertEqual(gen.check_outputs(self.outputs, ROOT), [])
        result = _run([sys.executable, str(HERE / "readmodel_gen.py"), "--check"])
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("--check OK", result.stdout)
        self.assertRegex(result.stdout, r"--check OK \((\d+) generated files in sync", )
        self.assertGreaterEqual(int(re.search(r"--check OK \((\d+)", result.stdout).group(1)), 62)

    def test_temp_out_root_check_owns_primary_handles(self) -> None:
        with tempfile.TemporaryDirectory(prefix="primary_handles_check_") as tmp:
            out = Path(tmp)
            written, removed = gen.write_outputs(self.outputs, out)
            self.assertEqual(removed, [])
            self.assertIn(f"{PRIMARY_DIR_REL}/Weapon.g.cs", written)
            self.assertIn(PRIMARY_DOC_REL, written)
            self.assertEqual(gen.check_outputs(self.outputs, out), [])
            # Changed generated primary file is reported as out-of-date.
            weapon = out / PRIMARY_DIR_REL / "Weapon.g.cs"
            original = weapon.read_text(encoding="utf-8")
            weapon.write_text(original + "\n// drift\n", encoding="utf-8")
            self.assertEqual(
                gen.check_outputs(self.outputs, out),
                [f"out-of-date generated file: {PRIMARY_DIR_REL}/Weapon.g.cs"],
            )
            weapon.write_text(original, encoding="utf-8")
            # Missing generated primary file is reported.
            weapon.unlink()
            self.assertEqual(
                gen.check_outputs(self.outputs, out),
                [f"missing generated file: {PRIMARY_DIR_REL}/Weapon.g.cs"],
            )
            # Stale file inside the new generated directory is reported and pruned.
            stale = out / PRIMARY_DIR_REL / "Stale.g.cs"
            stale.write_text("// stale\n", encoding="utf-8")
            self.assertIn(f"extra generated file: {PRIMARY_DIR_REL}/Stale.g.cs", gen.check_outputs(self.outputs, out))
            gen.write_outputs(self.outputs, out)
            self.assertFalse(stale.exists())
            self.assertEqual(gen.check_outputs(self.outputs, out), [])

    def test_consumer_compile_probe_uses_only_oreo_extensions_and_passes(self) -> None:
        source = PROBE_SOURCE.read_text(encoding="utf-8")
        program = PROBE_PROGRAM.read_text(encoding="utf-8")
        for label, text in (("ConsumerProbe.cs", source), ("Program.cs", program)):
            self.assertIn("using Oreo.Extensions;", text, label)
            for forbidden in ("Oreo.Extensions.Bindings", "using Bindings", "Oreo.Extensions.Bindings.Inventory", "ReadModelRuntime"):
                self.assertNotIn(forbidden, text, f"{label}: normal consumer probe must not reference {forbidden}")
        # Every generated public property is exercised by the compile probe.
        for handle, props in EXPECTED_PUBLIC_PROPERTIES.items():
            for prop in props:
                self.assertRegex(source, rf"\b{re.escape(prop)}\b", f"probe lacks {handle}.{prop}")
        result = _run(["dotnet", "run", "--project", str(PROBE_PROJECT), "-c", "Release", "-v:minimal"])
        self.assertEqual(result.returncode, 0, result.stdout + "\n" + result.stderr)
        self.assertIn("primary-handle probe: 28 passed, 0 failed", result.stdout)
        self.assertNotIn("warning CS", result.stdout + result.stderr)
        self.assertNotIn("error CS", result.stdout + result.stderr)


if __name__ == "__main__":
    unittest.main(verbosity=2)

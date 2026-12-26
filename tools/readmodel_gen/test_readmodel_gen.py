#!/usr/bin/env python3
"""ReadModel + Operation/EventModel generator tests (RFC 0002 Phase 1).

Run from the repository root:
    python -m unittest discover -s tools/readmodel_gen -p "test_*.py"

Coverage:
  * baseline: committed generated outputs match the generator (--check),
    schema hashes are reproducible, headers are DO NOT EDIT;
  * fixture (1): add one fixture-only read field sourced from an existing
    generic Reader property; only the model declaration changes (zero provider
    edits); regenerate and assert the C#/Rust descriptors, fillers, fake-host
    stubs, schema/docs change mechanically (plus compile the temp output);
  * fixture (2): add one adapter-derived gap field with custom("fixture_gap")
    requiring one small fixture handler registration only; regenerate and assert
    every generated layer changes mechanically and the fixture adapter compiles;
  * fixture (3): add one fixture-only operation to the fixture OperationModel
    and update only its handwritten effect-handler stub; assert the typed C#
    method/request/receipt/result/ids/descriptor, contract stub, schema JSON and
    coverage docs change mechanically (plus compile the temp output);
  * R25/G11 shape: generated C# uses generic IReadModelPort/router/fillers and
    no per-model IReadModelProvider; generated Rust source tables/fillers exist;
  * architecture guard: generated files are DO NOT EDIT and the frozen manual
    read-only / operation surface (TypedApi.cs, ext_native.rs, native ABI
    schema + lock) has not gained any hand-written property or action ids;
  * --check failure modes: diff, missing file, extra generated file, stray
    handwritten C# in the generated binding project, and unrelated files in
    specs/readmodel (freeze-baseline.json) must be ignored/never deleted.
"""
from __future__ import annotations

import copy
import difflib
import hashlib
import json
import os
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

import readmodel_gen as gen  # noqa: E402
import inventory_gen  # noqa: E402

PROD_MODEL_DIR = ROOT / "extensions" / "readmodel" / "src"
FIXTURES = HERE / "fixtures"
INVENTORY_FIXTURES = FIXTURES / "inventory"
PROD_INVENTORY = ROOT / "specs" / "readmodel" / "inventory.full.v1.json"
PROD_OVERLAY = ROOT / "specs" / "readmodel" / "inventory-overlay.v1.json"
INVENTORY_SCHEMA = "specs/readmodel/inventory-model.v1.json"
INVENTORY_DOCS = "docs/generated/readmodel-inventory-coverage.md"
# 49 legacy outputs + 17 inventory outputs (incl. Projectile/Anim/MapCell/Terrain
# runtime records after the 1.5.0 runtime fill) + 9 generated primary-handle SDK
# files + 1 primary-handle coverage doc.
# Legacy (49) + inventory (27) + primary-handle projection (10) + full-surface
# projection (17: 15 SDK files + 1 internal Bindings helper + coverage doc).
INVENTORY_OUTPUT_COUNT = 95
BINDINGS_CSPROJ = ROOT / gen.BINDINGS_RELDIR / "Oreo.Extensions.Bindings.csproj"
EXT_NATIVE = ROOT / "Oreo" / "src" / "sim" / "ext_native.rs"

READMODEL_SCHEMA = "specs/readmodel/readmodel.v1.json"
OPERATION_SCHEMA = "specs/readmodel/operation-model.v1.json"
READMODEL_DOCS = "docs/generated/readmodel-coverage.md"
OPERATION_DOCS = "docs/generated/operation-model-coverage.md"
NAMING_MAP_DOCS = "docs/generated/readmodel-naming-map.md"
GENERATED = gen.GENERATED_RELDIR
INVENTORY_GENERATED = f"{GENERATED}/Inventory"
INVENTORY_RUST = f"{gen.RUST_GENERATED_RELDIR}/inventory_model.rs"
INVENTORY_EXTRACTED = f"{INVENTORY_GENERATED}/InventoryExtracted.g.cs"
# R29/G15 baseline guard for the quarantined internal inventory layer: the
# structural extracted layer, enums and raw registries stay byte-identical while
# reviewed existing typed-wire families auto-bind the type-resolved rules roots.
# M1 visibility change: records/enums are internal (C#) and pub(crate) (Rust).
INVENTORY_BASELINE_UNCHANGED_FILE_HASHES = {
    f"{INVENTORY_GENERATED}/InventoryEnums.g.cs": "ec469b88ce62512aa2dc05fe21e1de68aa8e76f8438942acdbc8f3bd0f574525",
    f"{INVENTORY_GENERATED}/InventoryRegistries.g.cs": "b12e597b440f2b3a0201d23b3c7cd2bd068814533bfba2ece55821e90b1a69d6",
    f"{INVENTORY_GENERATED}/InventoryExtracted.g.cs": "b489e02da0e247275552d9668a52c6e8b0eb10ab584eb73d298bf3cf8df64bbe",
    f"{INVENTORY_GENERATED}/TechnoInventoryRecord.g.cs": "998bd1655019585b3b8206194bb7468d0f7dea344946aca5406b2dd90c1b3392",
}
INVENTORY_WAVE3_SUBSET_DIGEST = "ca0f7e7f2475f7fd489329d19e2fb4a69ee1e7420ac21dd22d8249e992805bac"
READ_TECHNO_LIVE = f"{GENERATED}/techno/FixtureTechno.g.cs"
READ_TECHNO = f"{GENERATED}/techno/FixtureTechnoRecord.g.cs"
READ_TRANSPORT_LIVE = f"{GENERATED}/transport/FixtureTransport.g.cs"
READ_TRANSPORT_RECORD = f"{GENERATED}/transport/FixtureTransportRecord.g.cs"
READ_DESCRIPTORS = f"{GENERATED}/ModelDescriptors.g.cs"
CONTRACT_STUBS = f"{GENERATED}/ReadModelContractStubs.g.cs"
READ_PROVIDER = f"{GENERATED}/ReadModelProvider.g.cs"
READ_FILLERS = f"{GENERATED}/ReadModelFillers.g.cs"
READ_BATCH = f"{GENERATED}/ReadModelBatch.g.cs"
RUST_MOD = f"{gen.RUST_GENERATED_RELDIR}/mod.rs"
RUST_SOURCE_TABLE = f"{gen.RUST_GENERATED_RELDIR}/source_table.rs"
RUST_SNAPSHOTS = f"{gen.RUST_GENERATED_RELDIR}/snapshots.rs"
OP_ACTIONS = f"{GENERATED}/Operations/Actions.g.cs"
OP_COMMON = f"{GENERATED}/Operations/Common.g.cs"
OP_COMMANDS = f"{GENERATED}/Operations/Commands.g.cs"
OP_QUERIES = f"{GENERATED}/Operations/Queries.g.cs"
OP_HOOKS = f"{GENERATED}/Events/Hooks.g.cs"
SDK_HOOK_DISPATCH = f"{gen.SDK_GENERATED_RELDIR}/Events/HookDispatch.g.cs"
SDK_DOMAIN_OPS = f"{gen.SDK_GENERATED_RELDIR}/Operations/DomainOperations.g.cs"


def run_cli(*args: object) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        [sys.executable, str(HERE / "readmodel_gen.py"), *[str(a) for a in args]],
        cwd=str(ROOT), capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=180,
    )


def line_diff(old: str, new: str) -> tuple[list[str], list[str]]:
    """Returns (removed_lines, added_lines) from a zero-context unified diff."""
    removed: list[str] = []
    added: list[str] = []
    for line in difflib.unified_diff(old.splitlines(), new.splitlines(), lineterm="", n=0):
        if line.startswith("---") or line.startswith("+++") or line.startswith("@@"):
            continue
        if line.startswith("-"):
            removed.append(line[1:])
        elif line.startswith("+"):
            added.append(line[1:])
    return removed, added


def changed_paths(old: dict[str, str], new: dict[str, str]) -> set[str]:
    return {path for path in set(old) | set(new) if old.get(path) != new.get(path)}


def sha256_text(text: str) -> str:
    return hashlib.sha256(text.encode("utf-8")).hexdigest()


def copy_fixture_tree(destination: Path) -> Path:
    shutil.copytree(FIXTURES, destination)
    # The fixture provider compiles against the real handwritten generic adapter
    # shape without duplicating it in the fixture source tree.
    shutil.copy2(ROOT / "extensions" / "readmodel" / "src" / "provider.rs", destination / "provider" / "generic_adapter.rs")
    return destination


def snapshot_tree(root: Path) -> dict[str, str]:
    return {
        path.relative_to(root).as_posix(): sha256_text(path.read_text(encoding="utf-8"))
        for path in sorted(root.rglob("*")) if path.is_file()
    }


def compile_generated_bindings(test: unittest.TestCase, out_root: Path) -> None:
    """Compiles a temp generated binding tree with the real handwritten csproj."""
    dotnet = shutil.which("dotnet")
    if not dotnet:
        return
    project_dir = out_root / gen.BINDINGS_RELDIR
    project_dir.mkdir(parents=True, exist_ok=True)
    shutil.copy2(BINDINGS_CSPROJ, project_dir / "Oreo.Extensions.Bindings.csproj")
    env = dict(os.environ)
    env.update({"DOTNET_CLI_TELEMETRY_OPTOUT": "1", "DOTNET_NOLOGO": "1", "DOTNET_CLI_UI_LANGUAGE": "en"})
    result = subprocess.run(
        [dotnet, "build", str(project_dir / "Oreo.Extensions.Bindings.csproj"), "-c", "Release", "--nologo", "-v:q"],
        cwd=str(out_root), env=env, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=300,
    )
    test.assertEqual(result.returncode, 0, f"temp generated bindings failed to compile:\n{result.stdout}\n{result.stderr}")
    test.assertIn("0 Warning(s)", result.stdout, result.stdout)
    test.assertIn("0 Error(s)", result.stdout, result.stdout)


def compile_rust_fixture(test: unittest.TestCase, source: Path, output: Path) -> None:
    """Compiles a handwritten fixture provider/handler against the fixture model with rustc."""
    rustc = shutil.which("rustc")
    if not rustc:
        return
    result = subprocess.run(
        [rustc, "--edition", "2024", "--crate-type", "lib", str(source), "-o", str(output), "-D", "warnings"],
        cwd=str(source.parent), capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=180,
    )
    test.assertEqual(result.returncode, 0, f"fixture rustc compile failed for {source}:\n{result.stdout}\n{result.stderr}")


class BaselineTests(unittest.TestCase):
    def test_check_passes_on_committed_outputs(self) -> None:
        result = run_cli("--check")
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("--check OK", result.stdout)
        outputs = gen.generate_outputs(PROD_MODEL_DIR, PROD_INVENTORY, PROD_OVERLAY)
        self.assertEqual(gen.check_outputs(outputs, ROOT), [])

    def test_committed_outputs_match_generator_byte_for_byte(self) -> None:
        outputs = gen.generate_outputs(PROD_MODEL_DIR, PROD_INVENTORY, PROD_OVERLAY)
        self.assertEqual(len(outputs), INVENTORY_OUTPUT_COUNT)
        for rel, content in outputs.items():
            path = ROOT / rel
            self.assertTrue(path.is_file(), f"missing committed generated file {rel}")
            self.assertEqual(path.read_bytes(), content.encode("utf-8"), f"committed generated file drifted: {rel}")

    def test_legacy_outputs_stay_byte_identical_when_inventory_is_added(self) -> None:
        legacy = gen.generate_outputs(PROD_MODEL_DIR)
        self.assertEqual(len(legacy), 50)
        full = gen.generate_outputs(PROD_MODEL_DIR, PROD_INVENTORY, PROD_OVERLAY)
        for rel, content in legacy.items():
            if rel == RUST_MOD:
                # Only the generated module wiring gains the minimal inventory module exposure.
                self.assertEqual(full[rel], content.replace("pub mod source_table;\n", "pub mod source_table;\npub mod inventory_model;\n"))
            else:
                self.assertEqual(full[rel], content, f"legacy generated output changed: {rel}")
        for rel in (
            INVENTORY_SCHEMA, INVENTORY_DOCS, INVENTORY_RUST,
            f"{INVENTORY_GENERATED}/InventoryBatch.g.cs",
            f"{INVENTORY_GENERATED}/InventoryDescriptors.g.cs",
            f"{INVENTORY_GENERATED}/InventoryEnums.g.cs",
            f"{INVENTORY_GENERATED}/InventoryRegistries.g.cs",
            f"{INVENTORY_GENERATED}/TechnoInventoryRecord.g.cs",
        ):
            self.assertIn(rel, full)
            self.assertNotIn(rel, legacy)

    def test_schema_hashes_are_reproducible(self) -> None:
        for rel in (READMODEL_SCHEMA, OPERATION_SCHEMA):
            schema = json.loads((ROOT / rel).read_text(encoding="utf-8"))
            body = {key: value for key, value in schema.items() if key != "schema_hash"}
            self.assertEqual(schema["schema_hash"], hashlib.sha256(gen.canonical_json(body).encode("utf-8")).hexdigest(), rel)
            self.assertRegex(schema["schema_hash"], r"^[0-9a-f]{64}$")
        read_schema = json.loads((ROOT / READMODEL_SCHEMA).read_text(encoding="utf-8"))
        op_schema = json.loads((ROOT / OPERATION_SCHEMA).read_text(encoding="utf-8"))
        self.assertEqual((read_schema["version"], read_schema["major"]), ("1.0.0", 1))
        self.assertEqual((op_schema["version"], op_schema["major"]), ("1.0.0", 1))
        self.assertEqual(len(read_schema["domains"]), 12)
        self.assertEqual(len(read_schema["models"]), 13)
        self.assertEqual(len(read_schema["fields"]), 166)
        optional_fields = [field for field in read_schema["fields"] if field["optional"]]
        self.assertEqual(
            [field["name"] for field in optional_fields],
            ["turret_facing", "door_open", "animating", "disguise_type_reference", "mission", "rank", "owner"],
        )
        self.assertTrue(all(field["optional"] is False for field in read_schema["fields"] if field not in optional_fields))
        self.assertEqual(len(read_schema["types"]), 12)  # 7 newtypes + ReadStatus + 4 shared semantic enums
        self.assertEqual(len(read_schema["enums"]), 5)
        self.assertEqual([e["name"] for e in read_schema["enums"]],
                         ["ReadStatus", "MissionType", "VeterancyRank", "ModifierStat", "ModifierOp"])
        self.assertEqual(len(read_schema["enums"][0]["values"]), 8)
        self.assertEqual([(m["canonical_name"], m["record_name"]) for m in read_schema["models"]], [
            ("Techno", "TechnoRecord"), ("Transport", "TransportRecord"),
            ("PassengerRoster", "PassengerRosterRecord"), ("ObjectType", "ObjectTypeRecord"),
            ("Art", "ArtRecord"), ("House", "HouseRecord"), ("Weapon", "WeaponRecord"),
            ("Warhead", "WarheadRecord"), ("Projectile", "ProjectileRecord"), ("Anim", "AnimRecord"),
            ("SuperWeapon", "SuperWeaponRecord"),
            ("MapCell", "MapCellRecord"), ("ConfigSection", "ConfigSectionRecord"),
        ])
        self.assertEqual(read_schema["docs"]["naming_map"], NAMING_MAP_DOCS)
        self.assertEqual(read_schema["docs"]["helper_visibility"], "internal")
        self.assertEqual(op_schema["docs"]["operation_count"], 20)
        self.assertEqual(op_schema["docs"]["local_action_count"], 18)
        self.assertEqual(op_schema["docs"]["replicated_command_count"], 1)
        self.assertEqual(op_schema["docs"]["read_query_count"], 1)
        self.assertEqual(op_schema["docs"]["hook_count"], 14)

    def test_operation_model_seeds_and_semantics(self) -> None:
        outputs = gen.generate_outputs(PROD_MODEL_DIR)
        schema = json.loads(outputs[OPERATION_SCHEMA])
        operations = {op["name"]: op for op in schema["operations"]}
        self.assertEqual(len(operations), 20)
        damage = operations["Damage"]
        self.assertEqual((damage["id"], damage["class"], damage["target"], damage["receipt"]), (1006, "LocalDeferredAction", "Techno", "QueuedOnly"))
        self.assertEqual(damage["params"][0]["range"], "0..=2147483647")
        self.assertEqual(damage["proxy"], "LocalActionProxy.Damage")
        self.assertEqual(damage["request_type"], "DamageOpRequest")
        self.assertEqual(damage["receipt_type"], "DamageOpReceipt")
        self.assertEqual(damage["result_type"], "DamageOpResult")
        grant = operations["GrantCredits"]
        self.assertEqual((grant["id"], grant["class"], grant["target"], grant["schema_version"], grant["receipt"], grant["authority"]),
                         (1, "ReplicatedPlayerCommand", "House", 1, "AcceptedTentative", "LocalIssuer"))
        self.assertEqual(grant["params"][0]["range"], "1..=500")
        self.assertEqual(grant["proxy"], "ReplicatedCommandProxy.SubmitGrantCredits")
        can_enter = operations["CanEnter"]
        self.assertEqual((can_enter["id"], can_enter["class"], can_enter["target"], can_enter["receipt"], can_enter["synchronous"]),
                         (2001, "ReadQuery", "None", "Synchronous", True))
        self.assertEqual(can_enter["returns"]["type"], "bool")
        self.assertEqual(can_enter["receipt_type"], "")
        self.assertEqual([p["name"] for p in can_enter["params"]], ["passenger", "transport"])
        self.assertEqual({op["id"] for op in schema["operations"]},
                         {1000, 1001, 1002, 1003, 1004, 1005, 1006, 1007, 1008, 1009, 1010, 1015, 1016, 1017, 1022, 1024, 1026, 1035, 1, 2001})
        hooks = {hook["name"]: hook for hook in schema["hooks"]}
        self.assertEqual({name: (hook["id"], hook["kind"], hook["category"]) for name, hook in hooks.items()}, {
            "FrameEnd": (1, "Event", "Global"),
            "ObjectCreated": (4, "Event", "Global"),
            "TechnoUpdate": (6, "Event", "Techno"),
            "HouseUpdate": (12, "Event", "House"),
            "TechnoReceiveDamage": (16, "Decision", "Techno"),
            "TakeDamage": (17, "Decision", "Techno"),
            "TechnoFireAt": (18, "Event", "Techno"),
            "LogicUpdate": (20, "Event", "Global"),
            "LogicLateUpdate": (21, "Event", "Global"),
            "ObjectDestroyed": (5, "Event", "Global"),
            "TechnoLateUpdate": (7, "Event", "Techno"),
            "TechnoPut": (14, "Event", "Techno"),
            "TechnoRemove": (15, "Event", "Techno"),
            "BulletDetonate": (19, "Event", "Bullet"),
        })
        self.assertEqual({name: hook["dispatch"] for name, hook in hooks.items()}, {
            "FrameEnd": "handwritten",
            "ObjectCreated": "handwritten",
            "TechnoUpdate": "handwritten",
            "TechnoReceiveDamage": "handwritten",
            "TakeDamage": "handwritten",
            "HouseUpdate": "generic",
            "TechnoFireAt": "generic",
            "LogicUpdate": "generic",
            "LogicLateUpdate": "generic",
            "ObjectDestroyed": "generic",
            "TechnoLateUpdate": "generic",
            "TechnoPut": "generic",
            "TechnoRemove": "generic",
            "BulletDetonate": "generic",
        })
        self.assertEqual(
            [(w["field"], w["wire_type"], w["offset"], w["conversion"]) for w in hooks["TechnoFireAt"]["wire_fields"]],
            [("Subject", "ulong", 0, "newtype"), ("Target", "ulong", 8, "newtype"), ("WeaponIndex", "int", 16, "direct")],
        )
        self.assertEqual(hooks["TechnoFireAt"]["wire_struct"], "TechnoFireAtPayload")
        self.assertEqual(hooks["TechnoFireAt"]["legacy_call"], "TechnoFireAtCall")
        self.assertEqual([f["name"] for f in hooks["TechnoReceiveDamage"]["payload"]],
                         ["subject", "attacker", "warhead", "damage", "distance", "ignore_defenses", "prevent_passenger_escape", "attacking_house"])
        self.assertEqual([f["name"] for f in hooks["TechnoReceiveDamage"]["result"]], ["damage", "handled", "has_result"])
        self.assertEqual(hooks["FrameEnd"]["payload"], [])
        self.assertEqual(hooks["FrameEnd"]["result"], None)
        actions = outputs[OP_ACTIONS]
        for snippet in [
            "public const uint Damage = 1006u;",
            "public sealed record DamageOpRequest(ObjectId Target, int Amount);",
            "public sealed record DamageOpReceipt(ulong Sequence, ReceiptKind Kind, OperationStatus Status, string Detail)",
            "public const bool IsQueuedOnly = true;",
            "public sealed record DamageOpResult(ulong Sequence, ReceiptKind Kind, OperationStatus Status, string Detail)",
            "public static DamageOpReceipt Damage(ILocalActionHost host, ObjectId target, int amount)",
            "OperationGuards.RequireRange((long)amount, 0L, 2147483647L, nameof(amount));",
            'new OperationDescriptor(1006u, "Damage", ExecutionClass.LocalDeferredAction, TargetKind.Techno, AuthorityKind.LocalWorld, 1u, ReceiptSemantics.QueuedOnly, "local-action.Damage", false,',
        ]:
            self.assertIn(snippet, actions)
        commands = outputs[OP_COMMANDS]
        for snippet in [
            "public sealed record GrantCreditsOpRequest(HouseId Target, int Amount);",
            "public const bool IsTentative = true;",
            "public static GrantCreditsOpReceipt Accepted(ulong sequence)",
            "public static GrantCreditsOpReceipt Executed(ulong sequence)",
            "public static GrantCreditsOpReceipt Refused(OperationStatus status, string detail)",
            "public static GrantCreditsOpReceipt SubmitGrantCredits(IReplicatedCommandHost host, HouseId target, int amount)",
            "OperationGuards.RequireRange((long)amount, 1L, 500L, nameof(amount));",
        ]:
            self.assertIn(snippet, commands)
        queries = outputs[OP_QUERIES]
        for snippet in [
            "public sealed record CanEnterOpRequest(ObjectId Passenger, ObjectId Transport);",
            "public sealed record CanEnterOpResult(bool Value, OperationStatus Status, string Detail)",
            "public static CanEnterOpResult Present(bool value)",
            "public static CanEnterOpResult Failed(OperationStatus status, string detail)",
            "public static CanEnterOpResult CanEnter(IReadQueryHost host, ObjectId passenger, ObjectId transport)",
        ]:
            self.assertIn(snippet, queries)
        hooks_cs = outputs[OP_HOOKS]
        for snippet in [
            "public sealed record TechnoReceiveDamageHookPayload(ObjectId subject, ObjectId attacker, WarheadRef warhead, long damage, int distance, bool ignoreDefenses, bool preventPassengerEscape, HouseId attackingHouse)",
            "    public ObjectId Subject { get; set; } = subject;",
            "    public long Damage { get; set; } = damage;",
            "    public HouseId AttackingHouse { get; set; } = attackingHouse;",
            "public sealed record TechnoReceiveDamageHookResult(long damage, bool handled, bool hasResult)",
            "    public bool Handled { get; set; } = handled;",
            "    public bool HasResult { get; set; } = hasResult;",
            "public delegate void TechnoReceiveDamageHookCallback(TechnoReceiveDamageHookPayload payload, TechnoReceiveDamageHookResult result);",
            "public delegate void FrameEndHookCallback(FrameEndHookPayload payload);",
            "public sealed record FrameEndHookPayload();",
            "public const uint TechnoReceiveDamage = 16u;",
        ]:
            self.assertIn(snippet, hooks_cs)
        stubs = outputs[CONTRACT_STUBS]
        for snippet in [
            "internal static class OperationContract",
            "public const int OperationCount = 20;",
            "internal sealed class FakeLocalActionHost : ILocalActionHost",
            "public DamageOpReceipt EnqueueDamage(DamageOpRequest request)",
            "internal sealed class FakeReplicatedCommandHost : IReplicatedCommandHost",
            "public GrantCreditsOpReceipt SubmitGrantCredits(GrantCreditsOpRequest request)",
            "internal sealed class FakeReadQueryHost : IReadQueryHost",
            "public CanEnterOpResult ExecuteCanEnter(CanEnterOpRequest request)",
            "internal static class ReadModelContract",
            "internal sealed class FakeTechnoRecordHost",
        ]:
            self.assertIn(snippet, stubs)
        self.assertIn("internal interface IReadModelPort", outputs[READ_PROVIDER])
        self.assertIn("internal sealed class FakeReadModelPort : IReadModelPort", outputs[READ_PROVIDER])
        self.assertNotIn("IReadModelProvider", outputs[READ_PROVIDER] + outputs[CONTRACT_STUBS])
        self.assertIn("internal static class ReadModelFillers", outputs[READ_FILLERS])
        # Canonical public names and explicit secondary DTOs (RFC 0002 R21/R22).
        for canonical, record, domain in [
            ("Techno", "TechnoRecord", "techno"), ("House", "HouseRecord", "house"),
            ("ObjectType", "ObjectTypeRecord", "object_type"), ("MapCell", "MapCellRecord", "map"),
            ("Weapon", "WeaponRecord", "weapon"), ("Warhead", "WarheadRecord", "warhead"),
            ("Projectile", "ProjectileRecord", "projectile"),
            ("Anim", "AnimRecord", "anim"), ("SuperWeapon", "SuperWeaponRecord", "superweapon"),
            ("ConfigSection", "ConfigSectionRecord", "config"), ("Transport", "TransportRecord", "transport"),
            ("Art", "ArtRecord", "art"),
        ]:
            live = outputs[f"{GENERATED}/{domain}/{canonical}.g.cs"]
            dto = outputs[f"{GENERATED}/{domain}/{record}.g.cs"]
            self.assertIn(f"public readonly struct {canonical} : IEquatable<{canonical}>", live)
            self.assertIn(f"public {record} ReadState()", live)
            self.assertIn(f"public {record} ToRecord()", live)
            self.assertIn(f"public readonly struct {record} : IEquatable<{record}>", dto)
            self.assertIn(f"internal static class {record}Fields", dto)
        self.assertIn("public int Health => ReadState().Health;", outputs[f"{GENERATED}/techno/Techno.g.cs"])
        self.assertIn("public ObjectId Subject => _subject;", outputs[f"{GENERATED}/techno/Techno.g.cs"])
        self.assertIn("public long Credits => ReadState().Credits;", outputs[f"{GENERATED}/house/House.g.cs"])
        self.assertIn("public ushort CellX => _cellX;", outputs[f"{GENERATED}/map/MapCell.g.cs"])
        self.assertIn(NAMING_MAP_DOCS, outputs)
        self.assertIn("| `TechnoSnapshot` | `techno` | `Techno` | `TechnoRecord` | `subject` |", outputs[NAMING_MAP_DOCS])


class FixtureReadFieldTests(unittest.TestCase):
    """R25/G11 fixture proofs: existing generic source needs zero provider code; a custom gap needs one handler."""

    def _baseline(self, tmp: Path) -> tuple[Path, Path, dict[str, str]]:
        fixtures = copy_fixture_tree(tmp / "fixtures")
        source = fixtures / "readmodel" / "src"
        outputs = gen.generate_outputs(source)
        gen.write_outputs(outputs, tmp / "baseline-out")
        return fixtures, source, outputs

    def test_fixture_baseline_generation_is_deterministic_and_separate(self) -> None:
        with tempfile.TemporaryDirectory(prefix="readmodel-fixture-") as td:
            tmp = Path(td)
            fixtures = copy_fixture_tree(tmp / "fixtures")
            source = fixtures / "readmodel" / "src"
            first = gen.generate_outputs(source)
            second = gen.generate_outputs(source)
            self.assertEqual(first, second)
            self.assertEqual(len(first), 26)
            gen.write_outputs(first, tmp / "out-a")
            self.assertEqual(gen.check_outputs(first, tmp / "out-a"), [])
            prod = gen.generate_outputs(PROD_MODEL_DIR)
            self.assertNotEqual(json.loads(first[READMODEL_SCHEMA])["schema_hash"], json.loads(prod[READMODEL_SCHEMA])["schema_hash"])
            self.assertNotEqual(json.loads(first[OPERATION_SCHEMA])["schema_hash"], json.loads(prod[OPERATION_SCHEMA])["schema_hash"])
            self.assertIn("FixtureTechnoRecord", first[READ_TECHNO])
            self.assertIn("public readonly struct FixtureTechno : IEquatable<FixtureTechno>", first[READ_TECHNO_LIVE])
            self.assertIn("FixtureHealOpRequest", first[OP_ACTIONS])
            # R25/G11 baseline: generic port/router/fillers, never a per-model provider trait.
            for rel in first:
                self.assertNotIn("fixture_read_provider", rel)
                self.assertNotIn("fixture_effect_handler", rel)
                self.assertNotIn("fixture_read_provider", first[rel])
                self.assertNotIn("fixture_effect_handler", first[rel])
            self.assertIn("internal interface IReadModelPort", first[READ_PROVIDER])
            self.assertNotIn("IReadModelProvider", first[READ_PROVIDER])
            self.assertIn("internal static class ReadModelFillers", first[READ_FILLERS])
            self.assertIn("internal static FixtureTechnoRecord FillFixtureTechno(IReadModelPort port, ReadTarget target)", first[READ_FILLERS])
            self.assertIn("internal static class ReadModelPortRouter", first[READ_FILLERS])
            self.assertIn('FieldSource::new("FixtureTechnoSnapshot", "health", 2, SourceSpec::reader(3, Conversion::NarrowI32))', first[RUST_SOURCE_TABLE])
            self.assertIn("pub fn collect_fixture_techno(adapter: &Adapter<'_>, subject: ObjectId) -> FixtureTechnoSnapshot", first[RUST_SNAPSHOTS])

    def test_add_one_existing_source_reader_field_needs_only_model_edit_and_regenerate(self) -> None:
        with tempfile.TemporaryDirectory(prefix="readmodel-fixture-reader-") as td:
            tmp = Path(td)
            fixtures, source, base = self._baseline(tmp)
            before = snapshot_tree(fixtures)
            provider_before = (fixtures / "provider" / "fixture_read_provider.rs").read_bytes()

            # (1) Model-only change: append one fixture field sourced from the existing generic Reader family.
            techno = source / "techno.rs"
            text = techno.read_text(encoding="utf-8")
            self.assertTrue(text.rstrip().endswith("}"))
            added_field = (
                "    /// @id 4 Resolved type's bound armor index.\n"
                "    /// @source reader(29) narrow_u8\n"
                "    pub armor_type: u8,\n"
                "}\n"
            )
            techno.write_text(text.rstrip()[:-1] + added_field, encoding="utf-8", newline="\n")
            after = snapshot_tree(fixtures)
            changed_inputs = {path for path in set(before) | set(after) if before.get(path) != after.get(path)}
            self.assertEqual(changed_inputs, {"readmodel/src/techno.rs"}, "existing-source field must not need handwritten provider edits")
            self.assertEqual((fixtures / "provider" / "fixture_read_provider.rs").read_bytes(), provider_before)

            out_root = tmp / "out"
            result = run_cli("--model-dir", source, "--out-root", out_root)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            new = gen.generate_outputs(source)
            self.assertEqual(set(new), set(base))
            self.assertEqual(changed_paths(base, new), {
                READ_TECHNO, READ_TECHNO_LIVE, READ_PROVIDER, READ_FILLERS, READ_BATCH, READ_DESCRIPTORS, CONTRACT_STUBS,
                READMODEL_SCHEMA, READMODEL_DOCS, RUST_SOURCE_TABLE, RUST_SNAPSHOTS,
            })
            for rel in changed_paths(base, new):
                self.assertEqual((out_root / rel).read_bytes(), new[rel].encode("utf-8"), rel)
            for rel in (OPERATION_SCHEMA, OPERATION_DOCS, OP_ACTIONS, OP_COMMON, OP_COMMANDS, OP_QUERIES, OP_HOOKS,
                        READ_TRANSPORT_RECORD, READ_TRANSPORT_LIVE, NAMING_MAP_DOCS, RUST_MOD,
                        f"{GENERATED}/Ids.g.cs", f"{GENERATED}/Status.g.cs"):
                self.assertEqual(base[rel], new[rel], rel)

            # C# record + live handle: mechanical additions only.
            self.assertIn("    public byte ArmorType { get; }", new[READ_TECHNO])
            self.assertIn("    public const int ArmorType = 4;", new[READ_TECHNO])
            self.assertIn("    public byte ArmorType => ReadState().ArmorType;", new[READ_TECHNO_LIVE])
            self.assertIn(
                "var armorType = ReadSlotReader.ReadU8(ReadModelPortRouter.Read(port, target, ReadModelDescriptors.FixtureTechnoSnapshotFieldDescriptors[4]));",
                new[READ_FILLERS],
            )
            self.assertIn("UnavailableFixtureTechno(ObjectId subject) => new FixtureTechnoRecord(subject, default, default, ReadStatus.HostUnavailable, default);", new[READ_PROVIDER])

            # Descriptors carry canonical source family/arg/conversion/custom id.
            old_schema = json.loads(base[READMODEL_SCHEMA])
            new_schema = json.loads(new[READMODEL_SCHEMA])
            self.assertIn(
                'new FieldDescriptor("FixtureTechnoSnapshot", "techno", "ArmorType", 4, "u8", "byte", "reader(29) narrow_u8", "reader", "29", "narrow_u8", 0u, false, "Resolved type\'s bound armor index."),',
                new[READ_DESCRIPTORS],
            )

            # Schema: canonical source metadata appears on every field; appended field is exact.
            expected_field = {
                "id": 4, "name": "armor_type", "field": "ArmorType", "type": "u8", "csharp_type": "byte",
                "doc": "Resolved type's bound armor index.", "optional": False, "source": "reader(29) narrow_u8",
                "source_kind": "reader", "source_arg": "29", "source_id": 0, "conversion": "narrow_u8",
            }
            self.assertEqual(new_schema["models"][0]["fields"][:4], old_schema["models"][0]["fields"])
            self.assertEqual(new_schema["models"][0]["fields"][4], expected_field)
            self.assertEqual(new_schema["fields"][4], {"model": "FixtureTechnoSnapshot", "domain": "techno", **expected_field})
            self.assertEqual(new_schema["fields"][5:], old_schema["fields"][4:])
            for field in new_schema["fields"]:
                self.assertIn("source", field)
            self.assertEqual(len(new_schema["fields"]), 8)
            self.assertEqual(new_schema["schema_hash"], hashlib.sha256(gen.canonical_json({k: v for k, v in new_schema.items() if k != "schema_hash"}).encode("utf-8")).hexdigest())

            # Coverage docs gain the canonical source columns/row.
            self.assertIn(
                "| 4 | `armor_type` | `u8` | `byte` | `ArmorType` | no | `reader(29) narrow_u8` | reader | `narrow_u8` | Resolved type's bound armor index. |",
                new[READMODEL_DOCS],
            )
            self.assertIn("| Fields | 8 |", new[READMODEL_DOCS])

            # Generated Rust source table + filler change mechanically; mod.rs is untouched.
            self.assertIn('FieldSource::new("FixtureTechnoSnapshot", "armor_type", 4, SourceSpec::reader(29, Conversion::NarrowU8))', new[RUST_SOURCE_TABLE])
            self.assertIn("let armor_type = adapter.read_slot(&target, &FIXTURE_TECHNO_FIELD_SOURCES[4].source).to_u8()?;", new[RUST_SNAPSHOTS])
            self.assertIn("        armor_type: 0,", new[RUST_SNAPSHOTS])

            compile_generated_bindings(self, out_root)
            compile_rust_fixture(self, fixtures / "provider" / "fixture_read_provider.rs", tmp / "fixture_read_provider.rlib")

    def test_add_one_custom_gap_field_needs_one_handler_and_regenerates(self) -> None:
        with tempfile.TemporaryDirectory(prefix="readmodel-fixture-custom-") as td:
            tmp = Path(td)
            fixtures, source, base = self._baseline(tmp)
            before = snapshot_tree(fixtures)

            # (1) Model declaration: one fixture gap sourced by custom("fixture_gap").
            techno = source / "techno.rs"
            text = techno.read_text(encoding="utf-8")
            added_field = (
                "    /// @id 4 Fixture-only adapter-derived gap value.\n"
                "    /// @source custom(\"fixture_gap\") narrow_i32\n"
                "    pub fixture_gap_value: i32,\n"
                "}\n"
            )
            techno.write_text(text.rstrip()[:-1] + added_field, encoding="utf-8", newline="\n")
            # (2) The only handwritten edit: one small custom handler registered once in the fixture adapter.
            provider = fixtures / "provider" / "fixture_read_provider.rs"
            provider_text = provider.read_text(encoding="utf-8")
            marker = "pub fn register_fixture_sources(_adapter: &mut Adapter<'_>) {}"
            self.assertIn(marker, provider_text)
            replacement = (
                "fn fixture_gap_handler(ctx: &dyn generic_adapter::CustomSourceContext, target: ReadTarget, arg: &str) -> ValueSlot {\n"
                "    if arg != \"fixture_gap\" {\n"
                "        return ValueSlot::invalid_argument();\n"
                "    }\n"
                "    ctx.read_reader_property(target, 3)\n"
                "}\n"
                "\n"
                "/// Fixture custom-source registration point; registers the single fixture gap handler.\n"
                "pub fn register_fixture_sources(adapter: &mut Adapter<'_>) {\n"
                "    adapter.register_custom(custom_source_id(\"fixture_gap\"), \"fixture_gap\", fixture_gap_handler);\n"
                "}\n"
            )
            provider.write_text(provider_text.replace(marker, replacement), encoding="utf-8", newline="\n")
            after = snapshot_tree(fixtures)
            changed_inputs = {path for path in set(before) | set(after) if before.get(path) != after.get(path)}
            self.assertEqual(changed_inputs, {"readmodel/src/techno.rs", "provider/fixture_read_provider.rs"})

            out_root = tmp / "out"
            result = run_cli("--model-dir", source, "--out-root", out_root)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            new = gen.generate_outputs(source)
            self.assertEqual(changed_paths(base, new), {
                READ_TECHNO, READ_TECHNO_LIVE, READ_PROVIDER, READ_FILLERS, READ_BATCH, READ_DESCRIPTORS, CONTRACT_STUBS,
                READMODEL_SCHEMA, READMODEL_DOCS, RUST_SOURCE_TABLE, RUST_SNAPSHOTS,
            })
            for rel in changed_paths(base, new):
                self.assertEqual((out_root / rel).read_bytes(), new[rel].encode("utf-8"), rel)

            self.assertIn("    public int FixtureGapValue { get; }", new[READ_TECHNO])
            self.assertIn("    public int FixtureGapValue => ReadState().FixtureGapValue;", new[READ_TECHNO_LIVE])
            self.assertIn(
                "var fixtureGapValue = ReadSlotReader.ReadI32(ReadModelPortRouter.Read(port, target, ReadModelDescriptors.FixtureTechnoSnapshotFieldDescriptors[4]));",
                new[READ_FILLERS],
            )
            self.assertIn("port.ReadCustom(target, field.SourceId, field.SourceArg)", new[READ_FILLERS])

            expected_field = {
                "id": 4, "name": "fixture_gap_value", "field": "FixtureGapValue", "type": "i32", "csharp_type": "int",
                "doc": "Fixture-only adapter-derived gap value.", "optional": False, "source": 'custom("fixture_gap") narrow_i32',
                "source_kind": "custom", "source_arg": "fixture_gap", "source_id": 1602472233, "conversion": "narrow_i32",
            }
            new_schema = json.loads(new[READMODEL_SCHEMA])
            self.assertEqual(new_schema["models"][0]["fields"][4], expected_field)
            self.assertEqual(new_schema["fields"][4], {"model": "FixtureTechnoSnapshot", "domain": "techno", **expected_field})
            self.assertIn(
                'new FieldDescriptor("FixtureTechnoSnapshot", "techno", "FixtureGapValue", 4, "i32", "int", "custom(\\"fixture_gap\\") narrow_i32", "custom", "fixture_gap", "narrow_i32", 1602472233u, false, "Fixture-only adapter-derived gap value."),',
                new[READ_DESCRIPTORS],
            )
            self.assertIn(
                "| 4 | `fixture_gap_value` | `i32` | `int` | `FixtureGapValue` | no | `custom(\"fixture_gap\") narrow_i32` | custom | `narrow_i32` | Fixture-only adapter-derived gap value. |",
                new[READMODEL_DOCS],
            )
            self.assertIn('FieldSource::new("FixtureTechnoSnapshot", "fixture_gap_value", 4, SourceSpec::custom(1602472233, "fixture_gap", Conversion::NarrowI32))', new[RUST_SOURCE_TABLE])
            self.assertIn("let fixture_gap_value = adapter.read_slot(&target, &FIXTURE_TECHNO_FIELD_SOURCES[4].source).to_i32()?;", new[RUST_SNAPSHOTS])

            compile_generated_bindings(self, out_root)
            compile_rust_fixture(self, fixtures / "provider" / "fixture_read_provider.rs", tmp / "fixture_read_provider.rlib")

    def test_optional_field_generates_companion_status_and_local_failure_semantics(self) -> None:
        with tempfile.TemporaryDirectory(prefix="readmodel-fixture-optional-") as td:
            tmp = Path(td)
            fixtures, source, base = self._baseline(tmp)
            before = snapshot_tree(fixtures)

            techno = source / "techno.rs"
            text = techno.read_text(encoding="utf-8")
            added_fields = (
                "    /// @id 4 Fixture-only optional door state; Unsupported is never a successful false.\n"
                "    /// @source reader(36) bool_nonzero\n"
                "    /// @optional\n"
                "    pub door_open: bool,\n"
                "    /// @status_of door_open Per-field outcome of optional fixture door_open.\n"
                "    pub door_open_status: ReadStatus,\n"
                "}\n"
            )
            techno.write_text(text.rstrip()[:-1] + added_fields, encoding="utf-8", newline="\n")
            after = snapshot_tree(fixtures)
            changed_inputs = {path for path in set(before) | set(after) if before.get(path) != after.get(path)}
            self.assertEqual(changed_inputs, {"readmodel/src/techno.rs"})

            out_root = tmp / "out"
            result = run_cli("--model-dir", source, "--out-root", out_root)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            new = gen.generate_outputs(source)
            self.assertEqual(changed_paths(base, new), {
                READ_TECHNO, READ_TECHNO_LIVE, READ_PROVIDER, READ_FILLERS, READ_BATCH, READ_DESCRIPTORS, CONTRACT_STUBS,
                READMODEL_SCHEMA, READMODEL_DOCS, RUST_SOURCE_TABLE, RUST_SNAPSHOTS,
            })
            for rel in changed_paths(base, new):
                self.assertEqual((out_root / rel).read_bytes(), new[rel].encode("utf-8"), rel)

            # Schema/descriptors/docs carry optional: true for the declared field only.
            schema = json.loads(new[READMODEL_SCHEMA])
            field = schema["models"][0]["fields"][4]
            self.assertEqual(field["name"], "door_open")
            self.assertTrue(field["optional"])
            self.assertFalse(schema["models"][0]["fields"][2]["optional"])
            self.assertEqual(len(schema["fields"]), 8, "companion status storage is not an independent model field")
            self.assertIn(
                'new FieldDescriptor("FixtureTechnoSnapshot", "techno", "DoorOpen", 4, "bool", "bool", "reader(36) bool_nonzero", "reader", "36", "bool_nonzero", 0u, true, "Fixture-only optional door state; Unsupported is never a successful false."),',
                new[READ_DESCRIPTORS],
            )
            self.assertIn("| Optional |", new[READMODEL_DOCS])
            self.assertIn(
                "| 4 | `door_open` | `bool` | `bool` | `DoorOpen` | yes | `reader(36) bool_nonzero` | reader | `bool_nonzero` | Fixture-only optional door state; Unsupported is never a successful false. |",
                new[READMODEL_DOCS],
            )

            # C# DTO, live handle, unavailable factory and filler expose explicit companion statuses.
            self.assertIn("        ReadStatus doorOpenStatus)", new[READ_TECHNO])
            self.assertIn("    public ReadStatus DoorOpenStatus { get; }", new[READ_TECHNO])
            self.assertIn("    public bool DoorOpen => ReadState().DoorOpen;", new[READ_TECHNO_LIVE])
            self.assertIn("    public ReadStatus DoorOpenStatus => ReadState().DoorOpenStatus;", new[READ_TECHNO_LIVE])
            self.assertIn(
                "UnavailableFixtureTechno(ObjectId subject) => new FixtureTechnoRecord(subject, default, default, ReadStatus.HostUnavailable, default, ReadStatus.HostUnavailable);",
                new[READ_PROVIDER],
            )
            self.assertIn("            bool doorOpen = default;", new[READ_FILLERS])
            self.assertIn("            ReadStatus doorOpenStatus;", new[READ_FILLERS])
            self.assertIn("                doorOpen = ReadSlotReader.ReadBool(ReadModelPortRouter.Read(port, target, ReadModelDescriptors.FixtureTechnoSnapshotFieldDescriptors[4]));", new[READ_FILLERS])
            self.assertIn("                doorOpenStatus = optionalFailure.Status;", new[READ_FILLERS])
            self.assertIn("return new FixtureTechnoRecord(subject, typeNameHash, health, ReadStatus.Present, doorOpen, doorOpenStatus);", new[READ_FILLERS])
            self.assertIn("return new FixtureTechnoRecord(new ObjectId(target.Subject), default, default, failure.Status, default, failure.Status);", new[READ_FILLERS])
            self.assertIn("    public ReadStatus DoorOpenStatus { get; set; } = ReadStatus.Present;", new[CONTRACT_STUBS])
            self.assertIn("        DoorOpenStatus", new[CONTRACT_STUBS])

            # Rust source descriptor carries optional and the generated filler records local status.
            self.assertIn(
                'FieldSource::new("FixtureTechnoSnapshot", "door_open", 4, SourceSpec::reader(36, Conversion::BoolNonzero)).optional(),',
                new[RUST_SOURCE_TABLE],
            )
            self.assertIn(
                "let (door_open, door_open_status) = match adapter.read_slot(&target, &FIXTURE_TECHNO_FIELD_SOURCES[4].source).to_bool() {",
                new[RUST_SNAPSHOTS],
            )
            self.assertIn("Err(status) => (false, status),", new[RUST_SNAPSHOTS])
            self.assertIn("        door_open_status: status,", new[RUST_SNAPSHOTS])

            # Generated C# compiles with zero warnings and the generated Rust
            # snapshots compile against the handwritten fixture provider.
            compile_generated_bindings(self, out_root)
            compile_rust_fixture(self, fixtures / "provider" / "fixture_read_provider.rs", tmp / "fixture_read_provider.rlib")

class FixtureOperationTests(unittest.TestCase):
    def test_add_one_operation_regenerates_every_layer_mechanically(self) -> None:
        with tempfile.TemporaryDirectory(prefix="readmodel-fixture-op-") as td:
            tmp = Path(td)
            fixtures = copy_fixture_tree(tmp / "fixtures")
            source = fixtures / "readmodel" / "src"
            base = gen.generate_outputs(source)
            gen.write_outputs(base, tmp / "baseline-out")
            before = snapshot_tree(fixtures)

            # (1) Model change: declare one fixture-only operation (id 1030).
            ids_path = source / "operation_model" / "ids.rs"
            ids_path.write_text(
                ids_path.read_text(encoding="utf-8").rstrip()
                + "\n\n/// Fixture LocalDeferredAction id for `FixturePulse`.\npub const OP_FIXTURE_PULSE: u32 = 1030;\n",
                encoding="utf-8", newline="\n",
            )
            actions_path = source / "operation_model" / "actions.rs"
            actions_path.write_text(
                actions_path.read_text(encoding="utf-8").rstrip()
                + "\n\n/// @op OP_FIXTURE_PULSE FixturePulse\n"
                "/// @class LocalDeferredAction\n"
                "/// @target Techno\n"
                "/// @schema 1\n"
                "/// @receipt QueuedOnly\n"
                "/// @authority LocalWorld\n"
                "/// @capability fixture-action.FixturePulse\n"
                "/// Fixture-only queued pulse: applies a bounded fixture amount to the target at the safe-point drain. Queued-only; the call returns no synchronous result.\n"
                "pub struct FixturePulseOp {\n"
                "    /// @param 1..=100 required\n"
                "    /// Positive fixture pulse amount; inclusive range 1..=100.\n"
                "    pub amount: i32,\n"
                "}\n",
                encoding="utf-8", newline="\n",
            )
            # (2) Handwritten effect handler change only (never a generator input/output).
            handler_path = fixtures / "provider" / "fixture_effect_handler.rs"
            handler_text = handler_path.read_text(encoding="utf-8")
            marker = "        _ => None,\n"
            self.assertIn(marker, handler_text)
            arm = (
                "        OP_FIXTURE_PULSE => {\n"
                "            let request = FixturePulseOp { amount };\n"
                "            if target.0 == 0 || request.amount < 1 || request.amount > 100 {\n"
                "                return None;\n"
                "            }\n"
                "            Some(FixtureActionReceipt {\n"
                "                sequence: 2,\n"
                "                accepted: true,\n"
                "            })\n"
                "        }\n"
            )
            handler_path.write_text(handler_text.replace(marker, arm + marker), encoding="utf-8", newline="\n")
            after = snapshot_tree(fixtures)
            changed_inputs = {path for path in set(before) | set(after) if before.get(path) != after.get(path)}
            self.assertEqual(changed_inputs, {
                "readmodel/src/operation_model/ids.rs",
                "readmodel/src/operation_model/actions.rs",
                "provider/fixture_effect_handler.rs",
            })

            out_root = tmp / "out"
            result = run_cli("--model-dir", source, "--out-root", out_root)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            new = gen.generate_outputs(source)
            self.assertEqual(set(new), set(base))
            self.assertEqual(changed_paths(base, new), {OP_ACTIONS, CONTRACT_STUBS, OPERATION_SCHEMA, OPERATION_DOCS, SDK_DOMAIN_OPS})
            for rel in changed_paths(base, new):
                self.assertEqual((out_root / rel).read_bytes(), new[rel].encode("utf-8"), rel)
            for rel in (READMODEL_SCHEMA, READMODEL_DOCS, NAMING_MAP_DOCS, READ_TECHNO, READ_TECHNO_LIVE, READ_DESCRIPTORS, READ_PROVIDER,
                        f"{GENERATED}/Ids.g.cs", f"{GENERATED}/Status.g.cs", READ_TRANSPORT_RECORD, READ_TRANSPORT_LIVE, OP_COMMON, OP_COMMANDS, OP_QUERIES, OP_HOOKS):
                self.assertEqual(base[rel], new[rel], rel)

            # --- Actions.g.cs: pure insertion of the complete typed surface ----
            removed, added = line_diff(base[OP_ACTIONS], new[OP_ACTIONS])
            added_stripped = [line.strip() for line in added]
            self.assertEqual(removed, [], "adding an operation must only insert generated lines into Actions.g.cs")
            for snippet in [
                "    /// <summary>FixturePulse (LocalDeferredAction, op id 1030).</summary>",
                "    public const uint FixturePulse = 1030u;",
                "internal static class FixturePulseOpParams",
                "public sealed record FixturePulseOpRequest(ObjectId Target, int Amount);",
                "public sealed record FixturePulseOpReceipt(ulong Sequence, ReceiptKind Kind, OperationStatus Status, string Detail)",
                "public const bool IsQueuedOnly = true;",
                "public static FixturePulseOpReceipt Accepted(ulong sequence) => new(sequence, ReceiptKind.Accepted, OperationStatus.Ok, \"Queued for the next safe-point drain; not yet executed.\");",
                "public static FixturePulseOpReceipt Refused(OperationStatus status, string detail) => new(0UL, ReceiptKind.Refused, status, detail);",
                "public sealed record FixturePulseOpResult(ulong Sequence, ReceiptKind Kind, OperationStatus Status, string Detail)",
                "public static FixturePulseOpResult Executed(ulong sequence)",
                "FixturePulseOpReceipt EnqueueFixturePulse(FixturePulseOpRequest request);",
                "public static FixturePulseOpReceipt FixturePulse(ILocalActionHost host, ObjectId target, int amount)",
                "OperationGuards.RequireNonZero(target.Value, nameof(target));",
                "OperationGuards.RequireRange((long)amount, 1L, 100L, nameof(amount));",
                "return host.EnqueueFixturePulse(new FixturePulseOpRequest(target, amount));",
                'new ParamDescriptor("amount", "i32", "int", "1..=100", true, null, "Positive fixture pulse amount; inclusive range 1..=100."),',
                'new OperationDescriptor(1030u, "FixturePulse", ExecutionClass.LocalDeferredAction, TargetKind.Techno, AuthorityKind.LocalWorld, 1u, ReceiptSemantics.QueuedOnly, "fixture-action.FixturePulse", false, "FixturePulseOpRequest", "FixturePulseOpReceipt", "FixturePulseOpResult", "ILocalActionHost", "LocalActionProxy.FixturePulse", FixturePulseOpParams.All, "Fixture-only queued pulse: applies a bounded fixture amount to the target at the safe-point drain. Queued-only; the call returns no synchronous result."),',
            ]:
                self.assertTrue(any(snippet.strip() in line for line in added_stripped), f"missing generated operation addition: {snippet!r}")
            # The baseline FixtureHeal surface is still present and unchanged in the diff.
            self.assertIn("public sealed record FixtureHealOpRequest(ObjectId Target, int Amount);", new[OP_ACTIONS])
            self.assertIn("public static FixtureHealOpReceipt FixtureHeal(ILocalActionHost host, ObjectId target, int amount)", new[OP_ACTIONS])

            # --- contract/fake-host stub: counts, hash and fake coverage --------
            old_schema = json.loads(base[OPERATION_SCHEMA])
            new_schema = json.loads(new[OPERATION_SCHEMA])
            removed, added = line_diff(base[CONTRACT_STUBS], new[CONTRACT_STUBS])
            added_stripped = [line.strip() for line in added]
            self.assertEqual(removed, [
                f"    public const string SchemaHash = \"{old_schema['schema_hash']}\";",
                "    public const int OperationCount = 1;",
                "    public const int LocalActionCount = 1;",
            ])
            for snippet in [
                f"    public const string SchemaHash = \"{new_schema['schema_hash']}\";",
                "    public const int OperationCount = 2;",
                "    public const int LocalActionCount = 2;",
                "    /// <summary>Requests received by <see cref=\"EnqueueFixturePulse\"/> in call order.</summary>",
                "    public List<FixturePulseOpRequest> FixturePulseRequests { get; } = new List<FixturePulseOpRequest>();",
                "    public Func<FixturePulseOpRequest, FixturePulseOpReceipt>? OnFixturePulse { get; set; }",
                "    public FixturePulseOpReceipt EnqueueFixturePulse(FixturePulseOpRequest request)",
                "        return OnFixturePulse is null ? FixturePulseOpReceipt.Accepted((ulong)FixturePulseRequests.Count) : OnFixturePulse(request);",
            ]:
                self.assertTrue(any(snippet.strip() in line for line in added_stripped), f"missing generated contract-stub addition: {snippet!r}")
            for line in added:
                if line.strip() and "fixturepulse" not in line.lower() and line not in (
                    f"    public const string SchemaHash = \"{new_schema['schema_hash']}\";",
                    "    public const int OperationCount = 2;",
                    "    public const int LocalActionCount = 2;",
                    "    /// <summary>Records the request and returns the override receipt or an Accepted queued-only receipt.</summary>",
                    "    {",
                    "    }",
                    "        ArgumentNullException.ThrowIfNull(request);",
                ):
                    self.fail(f"unexpected non-FixturePulse addition in contract stubs: {line!r}")

            # --- schema JSON: exact structural change --------------------------
            self.assertEqual(new_schema["schema_hash"], hashlib.sha256(gen.canonical_json({k: v for k, v in new_schema.items() if k != "schema_hash"}).encode("utf-8")).hexdigest())
            self.assertNotEqual(new_schema["schema_hash"], old_schema["schema_hash"])
            self.assertEqual(new_schema["ids"], {**old_schema["ids"], "OP_FIXTURE_PULSE": 1030})
            self.assertEqual(new_schema["operations"][0], old_schema["operations"][0])
            self.assertEqual(len(old_schema["operations"]), 1)
            self.assertEqual(len(new_schema["operations"]), 2)
            expected_op = {
                "id": 1030, "name": "FixturePulse", "class": "LocalDeferredAction", "target": "Techno", "target_type": "ObjectId",
                "schema_version": 1, "receipt": "QueuedOnly", "authority": "LocalWorld", "capability": "fixture-action.FixturePulse",
                "synchronous": False, "returns": None,
                "doc": "Fixture-only queued pulse: applies a bounded fixture amount to the target at the safe-point drain. Queued-only; the call returns no synchronous result.",
                "params": [{"name": "amount", "field": "Amount", "type": "i32", "csharp_type": "int", "range": "1..=100", "required": True, "default": None,
                            "doc": "Positive fixture pulse amount; inclusive range 1..=100."}],
                "request_type": "FixturePulseOpRequest", "receipt_type": "FixturePulseOpReceipt", "result_type": "FixturePulseOpResult",
                "host_interface": "ILocalActionHost", "host_method": "EnqueueFixturePulse",
                "proxy": "LocalActionProxy.FixturePulse", "module": "actions", "mechanism": None,
            }
            self.assertEqual(new_schema["operations"][1], expected_op)
            for key in ("schema", "version", "major", "types", "enums", "hooks"):
                self.assertEqual(new_schema[key], old_schema[key], key)
            for key in ("coverage_table", "binding_project", "source", "generator", "replicated_command_count", "read_query_count", "hook_count"):
                self.assertEqual(new_schema["docs"][key], old_schema["docs"][key], key)
            self.assertEqual(old_schema["docs"]["operation_count"], 1)
            self.assertEqual(new_schema["docs"]["operation_count"], 2)
            self.assertEqual(old_schema["docs"]["local_action_count"], 1)
            self.assertEqual(new_schema["docs"]["local_action_count"], 2)

            # --- coverage docs: new summary/detail rows + counts + hash --------
            removed, added = line_diff(base[OPERATION_DOCS], new[OPERATION_DOCS])
            added_stripped = [line.strip() for line in added]
            self.assertEqual(removed, [
                f"| Schema SHA-256 | `{old_schema['schema_hash']}` |",
                "| Operations | 1 |",
                "| LocalDeferredAction | 1 |",
            ])
            for snippet in [
                f"| Schema SHA-256 | `{new_schema['schema_hash']}` |",
                "| Operations | 2 |",
                "| LocalDeferredAction | 2 |",
                "| 1030 | `FixturePulse` | Techno | 1 | QueuedOnly | LocalWorld | `fixture-action.FixturePulse` | `LocalActionProxy.FixturePulse` | handwritten host bridge | Fixture-only queued pulse: applies a bounded fixture amount to the target at the safe-point drain. Queued-only; the call returns no synchronous result. |",
                "#### `FixturePulse` (op id 1030)",
                "| Request | `FixturePulseOpRequest` |",
                "| Receipt | `FixturePulseOpReceipt` |",
                "| Result | `FixturePulseOpResult` |",
                "| Host boundary | `ILocalActionHost.EnqueueFixturePulse` |",
                "| Typed proxy | `LocalActionProxy.FixturePulse` |",
                "| `amount` | `amount` | `i32` | `int` | `1..=100` | yes |  | Positive fixture pulse amount; inclusive range 1..=100. |",
            ]:
                self.assertTrue(any(snippet.strip() in line for line in added_stripped), f"missing generated docs addition: {snippet!r}")
            # Baseline operation docs remain intact.
            self.assertIn("#### `FixtureHeal` (op id 1031)", new[OPERATION_DOCS])

            # --- temp output compiles (bindings + handwritten effect handler) --
            compile_generated_bindings(self, out_root)
            compile_rust_fixture(self, fixtures / "provider" / "fixture_effect_handler.rs", tmp / "fixture_effect_handler.rlib")
            self.assertIn("OP_FIXTURE_PULSE => {", (fixtures / "provider" / "fixture_effect_handler.rs").read_text(encoding="utf-8"))


class DirectHostActionPilotTests(unittest.TestCase):
    """O-A: declaration-bound direct Host.Action pilots use one generated/generic runtime."""

    def test_model_schema_and_generated_typed_surface_for_pilots(self) -> None:
        outputs = gen.generate_outputs(PROD_MODEL_DIR)
        schema = json.loads(outputs[OPERATION_SCHEMA])
        operations = {op["name"]: op for op in schema["operations"]}
        self.assertEqual((len(operations), schema["docs"]["operation_count"], schema["docs"]["local_action_count"]), (20, 20, 18))
        self.assertEqual(operations["SetMission"], {
            "id": 1009, "name": "SetMission", "class": "LocalDeferredAction", "target": "Techno",
            "target_type": "ObjectId", "schema_version": 1, "receipt": "QueuedOnly", "authority": "LocalWorld",
            "capability": "local-action.SetMission", "synchronous": False, "returns": None,
            "doc": operations["SetMission"]["doc"],
            "params": [
                {"name": "mission", "field": "Mission", "type": "MissionType", "csharp_type": "MissionType", "range": "0..=31",
                 "required": True, "default": None, "doc": "Semantic mission to assign from the `MissionType` table (assignable values 0..=31; `None` = 255 is not an assignable operation value and is rejected mechanically)."},
            ],
            "request_type": "SetMissionOpRequest", "receipt_type": "SetMissionOpReceipt", "result_type": "SetMissionOpResult",
            "host_interface": "IDirectHostActionHost", "host_method": "Enqueue",
            "proxy": "LocalActionProxy.SetMission", "module": "actions",
            "mechanism": {
                "type": "DirectHostAction", "raw_action_id": 1009,
                "target": {"operand": "target", "encoding": "ObjectHandle"},
                "value": {"operand": "mission", "encoding": "Unsigned8"},
            },
        })
        owner = operations["SetOwner"]
        self.assertEqual((owner["id"], owner["class"], owner["target"], owner["capability"]), (1017, "LocalDeferredAction", "Techno", "local-action.SetOwner"))
        self.assertEqual(owner["mechanism"], {
            "type": "DirectHostAction", "raw_action_id": 1017,
            "target": {"operand": "target", "encoding": "ObjectHandle"},
            "value": {"operand": "owner", "encoding": "HouseReference"},
        })
        self.assertEqual([(p["name"], p["type"], p["csharp_type"], p["range"]) for p in owner["params"]],
                         [("owner", "HouseId", "HouseId", "nonzero")])
        self.assertEqual((owner["host_interface"], owner["host_method"], owner["proxy"]),
                         ("IDirectHostActionHost", "Enqueue", "LocalActionProxy.SetOwner"))
        # Existing 16 declarations and handlers keep their handwritten boundary.
        self.assertEqual(sum(1 for op in operations.values() if op["mechanism"] is None), 18)
        for name in ("FireWeapon", "Damage", "Heal", "Modify", "ConvertTo"):
            self.assertIsNone(operations[name]["mechanism"], name)
            self.assertEqual((operations[name]["host_interface"], operations[name]["proxy"]), ("ILocalActionHost", f"LocalActionProxy.{name}"))

        actions = outputs[OP_ACTIONS]
        common = outputs[OP_COMMON]
        semantic = outputs[gen.SEMANTIC_ENUMS_RELPATH]
        for snippet in [
            "public const uint SetMission = 1009u;",
            "public const uint SetOwner = 1017u;",
            "public sealed record SetMissionOpRequest(ObjectId Target, MissionType Mission);",
            "public sealed record SetMissionOpReceipt(ulong Sequence, ReceiptKind Kind, OperationStatus Status, string Detail)",
            "public sealed record SetOwnerOpRequest(ObjectId Target, HouseId Owner);",
            "public sealed record SetOwnerOpReceipt(ulong Sequence, ReceiptKind Kind, OperationStatus Status, string Detail)",
            "public static SetMissionOpReceipt SetMission(IDirectHostActionHost host, ObjectId target, MissionType mission)",
            "OperationGuards.RequireAssignableEnum(mission, 0L, 31L, nameof(mission));",
            "var invocation = new DirectHostActionInvocation(1009u, DirectHostActionCodec.ObjectHandle(target), DirectHostActionCodec.Unsigned8((byte)mission));",
            "DirectHostActionReceipt receipt = host.Enqueue(invocation);",
            "return SetMissionOpReceipt.Accepted(receipt.Sequence);",
            "return SetMissionOpReceipt.Refused(refusal, receipt.Detail);",
            "public static SetOwnerOpReceipt SetOwner(IDirectHostActionHost host, ObjectId target, HouseId owner)",
            "var invocation = new DirectHostActionInvocation(1017u, DirectHostActionCodec.ObjectHandle(target), DirectHostActionCodec.HouseReference(owner));",
            "return SetOwnerOpReceipt.Accepted(receipt.Sequence);",
        ]:
            self.assertIn(snippet, actions)
        legacy_interface = actions[actions.index("public interface ILocalActionHost"):actions.index("/// <summary>Generated typed proxy")]
        legacy_fake_host = outputs[CONTRACT_STUBS][
            outputs[CONTRACT_STUBS].index("internal sealed class FakeLocalActionHost"):
            outputs[CONTRACT_STUBS].index("/// <summary>Internal generated fake host for the one generic DirectHostAction")
        ]
        for absent in ("SetMission", "SetOwner", "EnqueueSetMission", "EnqueueSetOwner", "DirectHostAction"):
            self.assertNotIn(absent, legacy_interface)
            self.assertNotIn(absent, legacy_fake_host)
        legacy_proxy = actions[actions.index("public static class LocalActionProxy"):actions.index("/// <summary>Descriptors for every declared")]
        self.assertEqual(legacy_proxy.count("public static SetMissionOpReceipt SetMission("), 1)
        self.assertEqual(legacy_proxy.count("IDirectHostActionHost host"), 2)
        self.assertEqual(legacy_proxy.count("public static ") - legacy_proxy.count("public static class"), 18)
        for snippet in [
            "public sealed record DirectHostActionInvocation(uint RawActionId, ulong Target, long Value);",
            "public sealed record DirectHostActionReceipt(ulong Sequence, ReceiptKind Kind, OperationStatus Status, string Detail)",
            "public interface IDirectHostActionHost",
            "DirectHostActionReceipt Enqueue(DirectHostActionInvocation invocation);",
            "internal static class DirectHostActionCodec",
            "public static ulong ObjectHandle(ObjectId target) => target.Value;",
            "public static long Unsigned8(byte value) => value;",
            "public static long HouseReference(HouseId owner) => unchecked((long)owner.Value);",
        ]:
            self.assertIn(snippet, common)
        for snippet in [
            "public static bool IsAssignableEnum<TEnum>(TEnum value, long? min, long? max) where TEnum : struct, Enum",
            "public static void RequireAssignableEnum<TEnum>(TEnum value, long? min, long? max, string paramName) where TEnum : struct, Enum",
        ]:
            self.assertIn(snippet, common)
        # R28/G14: shared semantic enums are emitted once in namespace
        # Oreo.Extensions (Bindings assembly), never duplicated in Common.g.cs.
        for snippet in [
            "namespace Oreo.Extensions;",
            "public enum MissionType : byte",
            "    AreaGuard = 11,",
            "    None = 255",
            "public enum VeterancyRank : int",
            "    Veteran = 100,",
            "public enum ModifierStat : int",
            "    FirepowerMultiplier = 39,",
            "public enum ModifierOp : int",
            "    Multiply = 1,",
        ]:
            self.assertIn(snippet, semantic)
        for enum_name in ("MissionType", "VeterancyRank", "ModifierStat", "ModifierOp"):
            self.assertNotIn(f"public enum {enum_name}", common)
        self.assertEqual(common.count("public interface IDirectHostActionHost"), 1)
        interface = common[common.index("public interface IDirectHostActionHost"):common.index("internal static class DirectHostActionCodec")]
        self.assertEqual(interface.count(" Enqueue("), 1)
        stubs = outputs[CONTRACT_STUBS]
        self.assertIn("public const int OperationCount = 20;", stubs)
        self.assertIn("public const int LocalActionCount = 18;", stubs)
        self.assertIn("internal sealed class FakeDirectHostActionHost : IDirectHostActionHost", stubs)
        fake = stubs[stubs.index("internal sealed class FakeDirectHostActionHost"):stubs.index("internal sealed class FakeReplicatedCommandHost")]
        self.assertIn("public List<DirectHostActionInvocation> Invocations { get; }", fake)
        self.assertEqual(fake.count(" DirectHostActionReceipt Enqueue("), 1)
        self.assertEqual(fake.count("Invocations.Add(invocation);"), 1)
        docs = outputs[gen.OP_DOCS_RELPATH]
        self.assertIn("`DirectHostAction` raw action 1009: target→`ObjectHandle`, mission→`Unsigned8`", docs)
        self.assertIn("Mechanism binding: `1017` (`DirectHostAction`); raw target `target` encoded as `ObjectHandle`; raw value `owner` encoded as `HouseReference`.", docs)

    def test_mechanism_metadata_rejects_unknown_mismatched_or_incomplete_bindings(self) -> None:
        full = gen.load_model(PROD_MODEL_DIR)
        external = {nt.name: nt for nt in full.newtypes}
        original = (PROD_MODEL_DIR / "operation_model" / "actions.rs").read_text(encoding="utf-8")
        cases = [
            ("/// @mechanism DirectHostAction", "/// @mechanism MagicHostAction", "unknown @mechanism 'MagicHostAction'"),
            ("/// @rawAction 1009\n", "", "missing required tag '@rawAction'"),
            ("/// @rawValue mission:Unsigned8\n", "", "missing required tag '@rawValue'"),
            ("/// @rawAction 1009", "/// @rawAction 1015", "@rawAction 1015 must equal the frozen operation id 1009"),
            ("/// @rawValue mission:Unsigned8", "/// @rawValue mission:Signed16", "unsupported DirectHostAction value encoding 'Signed16'"),
            ("/// @rawValue mission:Unsigned8", "/// @rawValue mandate:Unsigned8", "DirectHostAction v1 binds exactly one explicit value parameter"),
            ("/// @rawTarget target:ObjectHandle", "/// @rawTarget mission:Unsigned8", "target operand must be the implicit Techno target"),
            ("pub mission: MissionType,", "pub mission: u32,", "value encoding Unsigned8 requires u8/byte, got u32/uint"),
            ("/// @mechanism DirectHostAction\n", "", "missing required tag '@mechanism'"),
        ]
        for old, new, expected in cases:
            with self.subTest(expected=expected):
                self.assertIn(old, original)
                with tempfile.TemporaryDirectory(prefix="ops-oa-model-") as td:
                    temp = Path(td)
                    shutil.copytree(PROD_MODEL_DIR / "operation_model", temp / "operation_model")
                    (temp / "operation_model" / "actions.rs").write_text(original.replace(old, new, 1), encoding="utf-8", newline="\n")
                    with self.assertRaises(gen.GeneratorError) as ctx:
                        gen.load_operation_model(temp, external)
                    self.assertIn(expected, str(ctx.exception))

    def test_pilots_have_no_handwritten_per_op_sdk_methods_or_ids(self) -> None:
        sdk = ROOT / "extensions" / "src" / "Oreo.Extensions.Sdk"
        bridge = (sdk / "HostDirectActionBridge.cs").read_text(encoding="utf-8")
        legacy = (sdk / "HostActionBridge.cs").read_text(encoding="utf-8")
        typed_api = (sdk / "TypedApi.cs").read_text(encoding="utf-8")
        # The only handwritten direct-action code is one generic transport.
        self.assertIn("internal sealed class HostDirectActionBridge : IDirectHostActionHost", bridge)
        self.assertEqual(bridge.count("public DirectHostActionReceipt Enqueue(DirectHostActionInvocation invocation)"), 1)
        self.assertIn("_context.TryAction(", bridge)
        self.assertIn("DirectHostActionReceipt.Accepted(unchecked((ulong)receipt))", bridge)
        self.assertIn('"The host rejected the queued action at the enqueue gate (callback unavailable or host status non-zero)."', bridge)
        self.assertNotIn("TryModify", bridge)
        self.assertNotIn("OreoAction", bridge)
        self.assertNotIn("OreoProperty", bridge)
        for pilot_name in ("SetMission", "SetOwner", "EnqueueSetMission", "EnqueueSetOwner", "1009", "1017"):
            self.assertNotIn(pilot_name, bridge, pilot_name)
        # Public reachability is one generic property, not a verb per operation.
        self.assertIn("public IDirectHostActionHost DirectHostActionHost =>", bridge)
        self.assertEqual(bridge.count("public IDirectHostActionHost"), 1)
        # Original 16-op handwritten bridge and public typed facade are untouched by this slice.
        self.assertIn("internal sealed class HostLocalActionBridge : ILocalActionHost", legacy)
        self.assertEqual(len(re.findall(r"public \w+OpReceipt Enqueue\w+\([^)]*\)", legacy)), 16)
        for pilot_name in ("SetMission", "SetOwner", "1009", "1017", "IDirectHostActionHost"):
            self.assertNotIn(pilot_name, legacy, pilot_name)
            self.assertNotIn(pilot_name, typed_api, pilot_name)
        # No handwritten SDK source other than the generic transport owns a pilot name or raw id.
        for path in sorted(sdk.rglob("*.cs")):
            if (path.name == "HostDirectActionBridge.cs" or "obj" in path.parts or "bin" in path.parts
                    or "Generated" in path.parts):
                continue
            text = path.read_text(encoding="utf-8")
            for pilot_name in ("SetMission", "SetOwner", "EnqueueSetMission", "EnqueueSetOwner"):
                self.assertNotIn(pilot_name, text, f"{path.name} contains handwritten pilot surface {pilot_name}")
        generated = (ROOT / OP_ACTIONS).read_text(encoding="utf-8")
        self.assertEqual(generated.count("new DirectHostActionInvocation(1009u"), 1)
        self.assertEqual(generated.count("new DirectHostActionInvocation(1017u"), 1)
        self.assertIn("new DirectHostActionInvocation(1009u", generated)
        self.assertIn("new DirectHostActionInvocation(1017u", generated)
        # RFC 0002 R27/G13/R28/G14: generated primary-handle extensions are the
        # mod-facing surface; the handwritten bridge and TypedApi stay pilot-free.
        domain_ops = (ROOT / SDK_DOMAIN_OPS).read_text(encoding="utf-8")
        self.assertIn("public readonly partial struct Techno", domain_ops)
        self.assertIn("public readonly partial struct House", domain_ops)
        self.assertIn("public Operations.SetMissionOpReceipt SetMission(MissionType mission)", domain_ops)
        self.assertIn("public Operations.SetOwnerOpReceipt SetOwner(Bindings.HouseId owner)", domain_ops)
        self.assertIn("public Operations.SetOwnerOpReceipt SetOwner(House owner)", domain_ops)
        self.assertIn("public Operations.GrantCreditsOpReceipt GrantCredits(int amount)", domain_ops)
        self.assertIn("public int Health", domain_ops)
        self.assertIn("public int Credits", domain_ops)
        self.assertNotIn("byte mission", domain_ops)
        self.assertIn("EditorBrowsable(EditorBrowsableState.Never)", generated)


class CheckModeTests(unittest.TestCase):
    def _temp_outputs(self, tmp: Path) -> Path:
        out_root = tmp / "repo"
        outputs = gen.generate_outputs(PROD_MODEL_DIR)
        gen.write_outputs(outputs, out_root)
        project_dir = out_root / gen.BINDINGS_RELDIR
        shutil.copy2(BINDINGS_CSPROJ, project_dir / "Oreo.Extensions.Bindings.csproj")
        return out_root

    def _check(self, out_root: Path) -> subprocess.CompletedProcess[str]:
        return run_cli("--check", "--model-dir", PROD_MODEL_DIR, "--out-root", out_root)

    def test_check_detects_diff_missing_and_extra_files(self) -> None:
        with tempfile.TemporaryDirectory(prefix="readmodel-check-") as td:
            tmp = Path(td)
            out_root = self._temp_outputs(tmp)
            self.assertEqual(self._check(out_root).returncode, 0)

            # 1) Drifted schema JSON.
            schema = out_root / READMODEL_SCHEMA
            schema.write_text(schema.read_text(encoding="utf-8") + "\n", encoding="utf-8")
            result = self._check(out_root)
            self.assertEqual(result.returncode, 1)
            self.assertIn(f"out-of-date generated file: {READMODEL_SCHEMA}", result.stderr)
            schema.write_bytes(gen.generate_outputs(PROD_MODEL_DIR)[READMODEL_SCHEMA].encode("utf-8"))

            # 2) Missing docs file.
            docs = out_root / OPERATION_DOCS
            docs.unlink()
            result = self._check(out_root)
            self.assertEqual(result.returncode, 1)
            self.assertIn(f"missing generated file: {OPERATION_DOCS}", result.stderr)
            docs.write_bytes(gen.generate_outputs(PROD_MODEL_DIR)[OPERATION_DOCS].encode("utf-8"))

            # 3) Drifted C# operation file.
            actions = out_root / OP_ACTIONS
            actions.write_text(actions.read_text(encoding="utf-8") + "// hand edit\n", encoding="utf-8")
            result = self._check(out_root)
            self.assertEqual(result.returncode, 1)
            self.assertIn(f"out-of-date generated file: {OP_ACTIONS}", result.stderr)
            actions.write_bytes(gen.generate_outputs(PROD_MODEL_DIR)[OP_ACTIONS].encode("utf-8"))

            # 4) Extra generated file under Generated/.
            extra = out_root / GENERATED / "Operations" / "Stale.g.cs"
            extra.write_text("// stale\n", encoding="utf-8")
            result = self._check(out_root)
            self.assertEqual(result.returncode, 1)
            self.assertIn(f"extra generated file: {GENERATED}/Operations/Stale.g.cs", result.stderr)
            extra.unlink()

            # 5) Extra generator-owned schema dump.
            extra_schema = out_root / "specs/readmodel/readmodel.v9.json"
            extra_schema.write_text("{}\n", encoding="utf-8")
            result = self._check(out_root)
            self.assertEqual(result.returncode, 1)
            self.assertIn("extra generated schema file: specs/readmodel/readmodel.v9.json", result.stderr)
            extra_schema.unlink()

            # 6) Stray handwritten C# in the generated binding project.
            stray = out_root / gen.BINDINGS_RELDIR / "Handwritten.cs"
            stray.write_text("namespace Oreo.Extensions.Bindings; internal static class Handwritten { }\n", encoding="utf-8")
            result = self._check(out_root)
            self.assertEqual(result.returncode, 1)
            self.assertIn("handwritten C# is not allowed in the generated binding project", result.stderr)
            stray.unlink()

            self.assertEqual(self._check(out_root).returncode, 0)

    def test_freeze_baseline_is_ignored_and_never_deleted(self) -> None:
        with tempfile.TemporaryDirectory(prefix="readmodel-freeze-ignore-") as td:
            tmp = Path(td)
            out_root = self._temp_outputs(tmp)
            sentinel = out_root / "specs" / "readmodel" / "freeze-baseline.json"
            sentinel_text = '{"sentinel": "lead-owned freeze baseline; generator must not touch"}\n'
            sentinel.write_text(sentinel_text, encoding="utf-8")
            # --check ignores the non-generator file.
            result = self._check(out_root)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            # Write mode also leaves it untouched.
            result = run_cli("--model-dir", PROD_MODEL_DIR, "--out-root", out_root)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            self.assertTrue(sentinel.is_file(), "generator deleted unrelated specs/readmodel/freeze-baseline.json")
            self.assertEqual(sentinel.read_text(encoding="utf-8"), sentinel_text)
            self.assertEqual(self._check(out_root).returncode, 0)


class GeneratorValidationTests(unittest.TestCase):
    def test_rejects_missing_unknown_or_misconverted_source_metadata(self) -> None:
        cases = [
            (
                "    /// @source reader(3) narrow_i32\n",
                "",
                "field doc line 2 must be `@source",
            ),
            (
                "/// @source reader(3) narrow_i32",
                "/// @source magic(3) narrow_i32",
                "unknown @source kind 'magic'",
            ),
            (
                "/// @source reader(3) narrow_i32",
                "/// @source reader(3) raw_i64",
                "reader(3) for i32 must use conversion narrow_i32",
            ),
            (
                "/// @source reader(3) narrow_i32",
                "/// @source target(type_name_hash) identity",
                "target(type_name_hash) yields u64 but field type is i32",
            ),
            (
                "/// @source reader(3) narrow_i32",
                "/// @source reader(999) narrow_i32",
                "not in the documented generic Reader property family",
            ),
            (
                "/// @source reader(3) narrow_i32",
                "/// @source deferred(no_exported_test_read_api) raw_i64",
                "deferred(no_exported_test_read_api) for i32 must use conversion narrow_i32",
            ),
        ]
        for before, after, expected_error in cases:
            with self.subTest(expected=expected_error):
                with tempfile.TemporaryDirectory(prefix="readmodel-invalid-source-") as td:
                    fixtures = copy_fixture_tree(Path(td) / "fixtures")
                    source = fixtures / "readmodel" / "src"
                    techno = source / "techno.rs"
                    text = techno.read_text(encoding="utf-8")
                    self.assertIn(before, text)
                    techno.write_text(text.replace(before, after, 1), encoding="utf-8", newline="\n")
                    with self.assertRaises(gen.GeneratorError) as ctx:
                        gen.generate_outputs(source)
                    self.assertIn(expected_error, str(ctx.exception))

    def test_rejects_unknown_or_misconverted_weapon_and_warhead_fields(self) -> None:
        cases = [
            (
                "weapon.rs",
                "/// @source weapon_field(damage) narrow_i32",
                "/// @source weapon_field(reload) narrow_i32",
                "weapon_field source must name one of",
            ),
            (
                "weapon.rs",
                "/// @source weapon_field(damage) narrow_i32",
                "/// @source weapon_field(damage) raw_i64",
                "weapon_field(damage) requires i32 with conversion narrow_i32",
            ),
            (
                "weapon.rs",
                "/// @source weapon_field(dont_need_money) bool_nonzero",
                "/// @source weapon_field(dont_need_money) narrow_i32",
                "weapon_field(dont_need_money) requires bool with conversion bool_nonzero",
            ),
            (
                "warhead.rs",
                "/// @source warhead_field(cell_spread_f64) f64_bits",
                "/// @source warhead_field(verses_f64) f64_bits",
                "warhead_field source must name one of",
            ),
            (
                "warhead.rs",
                "/// @source warhead_field(wall) bool_nonzero",
                "/// @source warhead_field(wall) narrow_i32",
                "warhead_field(wall) requires bool with conversion bool_nonzero",
            ),
            (
                "warhead.rs",
                "/// @source warhead_field(inf_death) narrow_i32",
                "/// @source warhead_field(inf_death) raw_i64",
                "warhead_field(inf_death) requires i32 with conversion narrow_i32",
            ),
        ]
        for filename, before, after, expected_error in cases:
            with self.subTest(file=filename, expected=expected_error, replacement=after):
                with tempfile.TemporaryDirectory(prefix="readmodel-invalid-combat-") as td:
                    source = Path(td) / "src"
                    shutil.copytree(PROD_MODEL_DIR, source)
                    module = source / filename
                    text = module.read_text(encoding="utf-8")
                    self.assertIn(before, text)
                    module.write_text(text.replace(before, after, 1), encoding="utf-8", newline="\n")
                    with self.assertRaises(gen.GeneratorError) as ctx:
                        gen.generate_outputs(source)
                    self.assertIn(expected_error, str(ctx.exception))

    def test_rejects_duplicate_or_non_contiguous_field_ids(self) -> None:
        with tempfile.TemporaryDirectory(prefix="readmodel-invalid-field-") as td:
            fixtures = copy_fixture_tree(Path(td) / "fixtures")
            source = fixtures / "readmodel" / "src"
            techno = source / "techno.rs"
            text = techno.read_text(encoding="utf-8")
            techno.write_text(text.replace("/// @id 2 Current hit points", "/// @id 1 Current hit points"), encoding="utf-8")
            with self.assertRaises(gen.GeneratorError) as ctx:
                gen.generate_outputs(source)
            self.assertIn("field ids must be unique and contiguous", str(ctx.exception))

    def test_rejects_malformed_optional_declarations(self) -> None:
        health_decl = "    /// @source reader(3) narrow_i32\n    pub health: i32,\n"
        cases = [
            (
                health_decl,
                "    /// @source reader(3) narrow_i32\n    /// @optional\n    pub health: i32,\n",
                "@optional field(s) health must declare a following '@status_of <field>' ReadStatus companion field",
            ),
            (
                health_decl,
                "    /// @source reader(3) narrow_i32\n    /// @bogus\n    pub health: i32,\n",
                "unknown field doc tag '@bogus'",
            ),
            (
                "    pub health: i32,\n",
                "    pub health: i32,\n    /// @status_of health Companion without optionality.\n    pub health_status: ReadStatus,\n",
                "'@status_of health' requires health to be marked '@optional'",
            ),
        ]
        for before, after, expected_error in cases:
            with self.subTest(expected=expected_error):
                with tempfile.TemporaryDirectory(prefix="readmodel-invalid-optional-") as td:
                    fixtures = copy_fixture_tree(Path(td) / "fixtures")
                    source = fixtures / "readmodel" / "src"
                    techno = source / "techno.rs"
                    text = techno.read_text(encoding="utf-8")
                    self.assertIn(before, text)
                    techno.write_text(text.replace(before, after, 1), encoding="utf-8", newline="\n")
                    with self.assertRaises(gen.GeneratorError) as ctx:
                        gen.generate_outputs(source)
                    self.assertIn(expected_error, str(ctx.exception))

    def test_rejects_invalid_operation_range_and_receipt_mismatch(self) -> None:
        with tempfile.TemporaryDirectory(prefix="readmodel-invalid-op-") as td:
            fixtures = copy_fixture_tree(Path(td) / "fixtures")
            source = fixtures / "readmodel" / "src"
            actions = source / "operation_model" / "actions.rs"
            original = actions.read_text(encoding="utf-8")
            actions.write_text(original.replace("/// @param 1..=1000 required", "/// @param 1..=0 required"), encoding="utf-8")
            with self.assertRaises(gen.GeneratorError) as ctx:
                gen.generate_outputs(source)
            self.assertIn("range 1..=0 is invalid", str(ctx.exception))
            actions.write_text(original.replace("/// @receipt QueuedOnly", "/// @receipt AcceptedTentative"), encoding="utf-8")
            with self.assertRaises(gen.GeneratorError) as ctx:
                gen.generate_outputs(source)
            self.assertIn("receipt semantics 'AcceptedTentative' does not match execution class 'LocalDeferredAction'", str(ctx.exception))

    def test_rejects_duplicate_operation_id(self) -> None:
        with tempfile.TemporaryDirectory(prefix="readmodel-dup-op-") as td:
            fixtures = copy_fixture_tree(Path(td) / "fixtures")
            source = fixtures / "readmodel" / "src"
            actions = source / "operation_model" / "actions.rs"
            actions.write_text(
                actions.read_text(encoding="utf-8").rstrip()
                + "\n\n/// @op OP_FIXTURE_HEAL FixtureHealAgain\n"
                "/// @class LocalDeferredAction\n/// @target Techno\n/// @schema 1\n/// @receipt QueuedOnly\n"
                "/// @authority LocalWorld\n/// @capability fixture-action.FixtureHealAgain\n"
                "/// Duplicate-id fixture operation used only to prove the generator rejects it.\n"
                "pub struct FixtureHealAgainOp {}\n",
                encoding="utf-8",
            )
            with self.assertRaises(gen.GeneratorError) as ctx:
                gen.generate_outputs(source)
            self.assertIn("duplicate operation id(s): [1031]", str(ctx.exception))


def _matching_brace(text: str, open_index: int) -> int:
    """Returns the index of the brace matching text[open_index] (strings/comments skipped)."""
    depth = 0
    i = open_index
    while i < len(text):
        ch = text[i]
        nxt = text[i + 1] if i + 1 < len(text) else ""
        if ch == "/" and nxt == "/":
            newline = text.find("\n", i)
            i = len(text) if newline == -1 else newline
            continue
        if ch == '"':
            i += 1
            while i < len(text):
                if text[i] == "\\":
                    i += 2
                    continue
                if text[i] == '"':
                    break
                i += 1
        elif ch == "'":
            i += 1
            while i < len(text) and text[i] != "'":
                if text[i] == "\\":
                    i += 1
                i += 1
        elif ch == "{":
            depth += 1
        elif ch == "}":
            depth -= 1
            if depth == 0:
                return i
        i += 1
    raise AssertionError("unbalanced braces in TypedApi.cs slice")


def _typed_api_member(source: str, struct_header: str, name: str) -> str:
    """Returns one public property declaration (including its accessors) from a struct."""
    struct_start = source.index(struct_header)
    struct_open = source.index("{", struct_start)
    struct_close = _matching_brace(source, struct_open)
    body = source[struct_open + 1:struct_close]
    match = re.search(rf"^    public [^\n;]*\b{re.escape(name)}\b", body, re.M)
    if not match:
        raise AssertionError(f"TypedApi.cs property {name} not found in {struct_header}")
    start = match.start()
    brace = body.find("{", match.end())
    arrow = body.find("=>", match.end())
    semi = body.find(";", match.end())
    if brace != -1 and (arrow == -1 or brace < arrow) and (semi == -1 or brace < semi):
        # Block property: the declaration's opening brace precedes any '=>' or ';'.
        return body[start:_matching_brace(body, brace) + 1]
    return body[start:semi + 1]


def _getter_of(member: str) -> str:
    """Returns only the get accessor of a property declaration."""
    match = re.search(r"\bget\s*=>", member)
    if match:
        return member[match.start():member.index(";", match.end()) + 1]
    match = re.search(r"\bget\s*\{", member)
    if match:
        open_index = member.index("{", match.start())
        return member[match.start():_matching_brace(member, open_index) + 1]
    return member


class ArchitectureGuardTests(unittest.TestCase):
    """RFC 0002 R1 freeze: generated bindings only; manual read/action/hook ids unchanged."""

    def test_generated_files_are_do_not_edit(self) -> None:
        outputs = gen.generate_outputs(PROD_MODEL_DIR)
        csharp = [rel for rel in outputs if rel.endswith(".cs")]
        docs = [rel for rel in outputs if rel.endswith(".md")]
        self.assertEqual(len(csharp), 42)
        self.assertEqual(len(docs), 3)
        for rel in csharp:
            self.assertTrue(outputs[rel].startswith("// <auto-generated> DO NOT EDIT."), rel)
        for rel in docs:
            self.assertTrue(outputs[rel].startswith("<!-- <auto-generated> DO NOT EDIT."), rel)
        for rel in outputs:
            if rel.endswith((".cs", ".md")):
                self.assertIn("regenerate with tools/readmodel_gen/readmodel_gen.py", outputs[rel].splitlines()[0], rel)

    def test_canonical_naming_and_internal_helpers(self) -> None:
        """RFC 0002 R21/R22/G8: canonical public live handles + secondary *Record DTOs; helpers internal."""
        outputs = gen.generate_outputs(PROD_MODEL_DIR)
        schema = json.loads(outputs[READMODEL_SCHEMA])
        public_types: set[str] = set()
        for model in schema["models"]:
            canonical = model["canonical_name"]
            record = model["record_name"]
            domain = model["domain"]
            live = outputs[f"{GENERATED}/{domain}/{canonical}.g.cs"]
            dto = outputs[f"{GENERATED}/{domain}/{record}.g.cs"]
            public_types.update([canonical, record])
            self.assertNotIn("Snapshot", canonical)
            self.assertEqual(record, canonical + "Record")
            self.assertIn(f"public readonly struct {canonical} : IEquatable<{canonical}>", live)
            self.assertIn(f"public {record} ReadState()", live)
            self.assertIn(f"public {record} ToRecord() => ReadState();", live)
            self.assertIn(f"public readonly struct {record} : IEquatable<{record}>", dto)
            self.assertIn(f"internal static class {record}Fields", dto)
            self.assertNotIn(f"public static class {record}Fields", dto)
            # R22: live handle exposes no public setter; non-handle properties are live reads.
            self.assertNotRegex(live, r"\{\s*get;\s*set;")
            self.assertNotRegex(live, r"\bset\s*=>")
            self.assertNotRegex(live, r"\bpublic\s+[\w<>\[\]?]+\s+\w+\s*\{\s*get;\s*set;")
            self.assertIn("not immutable engine state", live)
            self.assertIn("Live read: the current authoritative value at the access point; not cached and not a point-in-time copy.", live)
            self.assertIn("point-in-time", live)
            self.assertIn("does not auto-update", live)
            self.assertIn("ReadStatus.HostUnavailable", live)
            self.assertIn("do NOT auto-update", dto)
        self.assertEqual(len(public_types), 26)
        # No blanket *Snapshot primary public type, no public *Fields table, no public descriptor/fake-host/contract types.
        for rel, content in outputs.items():
            if not rel.endswith(".cs"):
                continue
            self.assertNotRegex(content, r"\bpublic\s+(?:readonly\s+)?(?:sealed\s+)?(?:static\s+)?(?:struct|class|record|enum)\s+\w*Snapshot\w*", rel)
            self.assertNotRegex(content, r"\bpublic\s+(?:static\s+|sealed\s+)?(?:class|record|struct)\s+\w*Fields\b", rel)
            self.assertNotRegex(content, r"\bpublic\s+(?:static\s+|sealed\s+)?(?:class|record|struct)\s+(?:Fake\w*Host|ReadModelDescriptors|ReadModelContract|OperationContract|OperationGuards|OperationDescriptor|ParamDescriptor|HookDescriptor|HookDescriptors|LocalActionIds|LocalActionDescriptors|ReplicatedCommandIds|ReplicatedCommandDescriptors|ReadQueryIds|ReadQueryDescriptors|IReadModelPort|FakeReadModelPort|ReadModelRuntime|ReadModelFillers|ReadModelPortRouter|ReadSlotReader|ReadSlotException|ReadSlotKind|ValueSlot|ReadTarget|ReadTypeField|ReadWeaponField|ReadWarheadField|ReadArtField|ReadConstantName)\b", rel)
        # Internal scaffolding is present and internal.
        stubs = outputs[CONTRACT_STUBS]
        for snippet in (
            "internal static class ReadModelContract", "internal static class OperationContract",
            "internal sealed class FakeTechnoRecordHost", "internal sealed class FakeLocalActionHost",
            "internal sealed class FakeReplicatedCommandHost", "internal sealed class FakeReadQueryHost",
        ):
            self.assertIn(snippet, stubs)
        self.assertIn("internal sealed class FakeReadModelPort : IReadModelPort", outputs[READ_PROVIDER])
        self.assertIn("internal interface IReadModelPort", outputs[READ_PROVIDER])
        self.assertIn("internal readonly struct ValueSlot", outputs[READ_PROVIDER])
        self.assertIn("internal readonly struct ReadTarget", outputs[READ_PROVIDER])
        for rel, content in outputs.items():
            if rel.endswith(".cs"):
                self.assertNotIn("IReadModelProvider", content, rel)
                self.assertNotIn("FakeReadModelProvider", content, rel)
        self.assertIn("internal static class ReadModelRuntime", outputs[READ_PROVIDER])
        self.assertIn("internal sealed record ModelDescriptor", outputs[READ_DESCRIPTORS])
        self.assertIn("internal sealed record FieldDescriptor", outputs[READ_DESCRIPTORS])
        self.assertIn("internal static class ReadModelDescriptors", outputs[READ_DESCRIPTORS])
        for rel in (OP_ACTIONS, OP_COMMANDS, OP_QUERIES, OP_COMMON, OP_HOOKS):
            content = outputs[rel]
            if rel == OP_HOOKS:
                # HookIds is the one generated public id table: generated pack
                # dispatch uses it as the canonical EventModel id source.
                content = content.replace("public static class HookIds", "internal static class HookIds")
            self.assertNotRegex(content, r"\bpublic\s+(?:static\s+|sealed\s+)?(?:class|record|struct)\s+\w*(?:Ids|Descriptors|Params|Guards|Descriptor)\b", rel)
        for snippet in (
            "internal static class LocalActionIds", "internal static class LocalActionDescriptors",
            "internal static class ReplicatedCommandIds", "internal static class ReadQueryIds",
            "internal static class OperationGuards", "internal sealed record OperationDescriptor",
            "internal sealed record ParamDescriptor",
        ):
            self.assertIn(snippet, outputs[OP_ACTIONS] + outputs[OP_COMMANDS] + outputs[OP_QUERIES] + outputs[OP_COMMON])
        for snippet in ("public static class HookIds", "internal sealed record HookDescriptor", "internal static class HookDescriptors"):
            self.assertIn(snippet, outputs[OP_HOOKS])
        # Public operation surface remains public: typed requests/receipts/results, host boundaries, proxies, hook DTOs/delegates.
        for snippet in (
            "public sealed record DamageOpRequest", "public sealed record DamageOpReceipt", "public sealed record DamageOpResult",
            "public interface ILocalActionHost", "public static class LocalActionProxy",
        ):
            self.assertIn(snippet, outputs[OP_ACTIONS])
        for snippet in (
            "public sealed record GrantCreditsOpRequest", "public sealed record GrantCreditsOpReceipt", "public sealed record GrantCreditsOpResult",
            "public interface IReplicatedCommandHost", "public static class ReplicatedCommandProxy",
        ):
            self.assertIn(snippet, outputs[OP_COMMANDS])
        for snippet in ("public sealed record CanEnterOpRequest", "public sealed record CanEnterOpResult", "public static class ReadQueryProxy"):
            self.assertIn(snippet, outputs[OP_QUERIES])
        for snippet in (
            "public sealed record TechnoReceiveDamageHookPayload", "public sealed record TechnoReceiveDamageHookResult",
            "public delegate void TechnoReceiveDamageHookCallback", "public delegate void FrameEndHookCallback",
        ):
            self.assertIn(snippet, outputs[OP_HOOKS])
        # Naming map documents every model -> canonical -> record mapping and the live-read vs point-in-time rule.
        naming = outputs[NAMING_MAP_DOCS]
        for model in schema["models"]:
            self.assertIn(f"| `{model['name']}` | `{model['domain']}` | `{model['canonical_name']}` | `{model['record_name']}` |", naming)
        self.assertIn("Live reads vs point-in-time copies", naming)
        self.assertIn("does **not** auto-update", naming)
        self.assertIn("Phase 2", naming)

    def test_binding_project_is_handwritten_metadata_only(self) -> None:
        text = BINDINGS_CSPROJ.read_text(encoding="utf-8")
        for snippet in (
            "<TargetFramework>net10.0</TargetFramework>",
            "<Nullable>enable</Nullable>",
            "<IsAotCompatible>true</IsAotCompatible>",
            "<LangVersion>latest</LangVersion>",
            "<AssemblyName>Oreo.Extensions.Bindings</AssemblyName>",
            "<RootNamespace>Oreo.Extensions.Bindings</RootNamespace>",
            "<TreatWarningsAsErrors>true</TreatWarningsAsErrors>",
        ):
            self.assertIn(snippet, text)
        self.assertNotIn("ProjectReference", text)
        self.assertNotIn("PackageReference", text)
        outputs = gen.generate_outputs(PROD_MODEL_DIR, PROD_INVENTORY, PROD_OVERLAY)
        project_dir = ROOT / gen.BINDINGS_RELDIR
        for path in project_dir.rglob("*.cs"):
            parts = path.relative_to(project_dir).parts
            if parts[0] in ("bin", "obj"):
                continue
            rel = path.relative_to(ROOT).as_posix()
            self.assertIn(rel, outputs, f"handwritten C# is not allowed in the generated binding project: {rel}")
        generated_on_disk = {
            path.relative_to(ROOT).as_posix() for path in (project_dir / "Generated").rglob("*") if path.is_file()
        }
        self.assertEqual(generated_on_disk, {rel for rel in outputs if rel.startswith(GENERATED + "/")})

    def test_phase3_weapon_and_warhead_models_use_generic_field_families(self) -> None:
        """RFC 0002 Phase 3 slice: resolved weapon/warhead fields are generic closed families."""
        outputs = gen.generate_outputs(PROD_MODEL_DIR)
        schema = json.loads(outputs[READMODEL_SCHEMA])
        models = {model["name"]: model for model in schema["models"]}

        weapon = models["WeaponSnapshot"]
        self.assertEqual((weapon["canonical_name"], weapon["domain"], weapon["handle_fields"]), ("Weapon", "weapon", ["type_name_hash"]))
        self.assertEqual(
            [(f["id"], f["name"], f["source_kind"], f["source_arg"], f["conversion"]) for f in weapon["fields"]],
            [
                (0, "type_name_hash", "target", "type_name_hash", "identity"),
                (1, "damage", "weapon_field", "damage", "narrow_i32"),
                (2, "range", "weapon_field", "range_leptons", "narrow_i32"),
                (3, "rof", "weapon_field", "rof", "narrow_i32"),
                (4, "status", "computed", "status", "identity"),
                (5, "burst", "weapon_field", "burst", "narrow_i32"),
                (6, "speed", "weapon_field", "speed", "narrow_i32"),
                (7, "minimum_range", "weapon_field", "minimum_range_leptons", "narrow_i32"),
                (8, "ambient_damage", "weapon_field", "ambient_damage", "narrow_i32"),
                (9, "rad_level", "weapon_field", "rad_level", "narrow_i32"),
                (10, "warhead_name_hash", "weapon_field", "warhead_name_hash", "raw_u64"),
                (11, "projectile_name_hash", "weapon_field", "projectile_name_hash", "raw_u64"),
                (12, "no_money_no_talk", "weapon_field", "no_money_no_talk", "narrow_i32"),
                (13, "dont_need_money", "weapon_field", "dont_need_money", "bool_nonzero"),
            ],
            "Weapon ids 0..4 keep their original target/deferred->real/status order; new fields append from 5",
        )

        warhead = models["WarheadSnapshot"]
        self.assertEqual((warhead["canonical_name"], warhead["domain"], warhead["handle_fields"]), ("Warhead", "warhead", ["type_name_hash"]))
        self.assertEqual(
            [(f["id"], f["name"], f["source_kind"], f["source_arg"], f["conversion"]) for f in warhead["fields"]],
            [
                (0, "type_name_hash", "target", "type_name_hash", "identity"),
                (1, "cell_spread", "warhead_field", "cell_spread_f64", "f64_bits"),
                (2, "cell_inset", "warhead_field", "cell_inset_f32", "f64_bits"),
                (3, "percent_at_max", "warhead_field", "percent_at_max_f64", "f64_bits"),
                (4, "inf_death", "warhead_field", "inf_death", "narrow_i32"),
                (5, "wall", "warhead_field", "wall", "bool_nonzero"),
                (6, "wood", "warhead_field", "wood", "bool_nonzero"),
                (7, "fire", "warhead_field", "fire", "bool_nonzero"),
                (8, "rocker", "warhead_field", "rocker", "bool_nonzero"),
                (9, "direct_rocker", "warhead_field", "direct_rocker", "bool_nonzero"),
                (10, "conventional", "warhead_field", "conventional", "bool_nonzero"),
                (11, "penetrates_bunker", "warhead_field", "penetrates_bunker", "bool_nonzero"),
                (12, "prone_damage", "warhead_field", "prone_damage_f64", "f64_bits"),
                (13, "status", "computed", "status", "identity"),
            ],
        )
        self.assertTrue(all(f["optional"] is False for f in weapon["fields"] + warhead["fields"]))
        self.assertFalse(any(f["source_kind"] == "deferred" for f in weapon["fields"] + warhead["fields"]))

        provider = outputs[READ_PROVIDER]
        for snippet in (
            "internal enum ReadWeaponField", "internal enum ReadWarheadField",
            "ValueSlot ReadWeaponField(ReadTarget target, ReadWeaponField field);",
            "ValueSlot ReadWarheadField(ReadTarget target, ReadWarheadField field);",
        ):
            self.assertIn(snippet, provider)
        fillers = outputs[READ_FILLERS]
        for snippet in (
            'case "weapon_field":', 'case "warhead_field":',
            "ParseWeaponField(field.SourceArg)", "ParseWarheadField(field.SourceArg)",
            '"cell_spread_f64" => ReadWarheadField.CellSpreadF64,',
            '"dont_need_money" => ReadWeaponField.DontNeedMoney,',
        ):
            self.assertIn(snippet, fillers)
        source_table = outputs[RUST_SOURCE_TABLE]
        self.assertIn("SourceSpec::weapon_field(WeaponField::RangeLeptons, Conversion::NarrowI32)", source_table)
        self.assertIn("SourceSpec::warhead_field(WarheadField::CellSpreadF64, Conversion::F64Bits)", source_table)
        self.assertNotIn("deferred(\"no_exported_weapon_rules_read_api\"", source_table)
        snapshots = outputs[RUST_SNAPSHOTS]
        self.assertIn("pub fn collect_weapon(adapter: &Adapter<'_>, type_name_hash: u64) -> WeaponSnapshot", snapshots)
        self.assertIn("pub fn collect_warhead(adapter: &Adapter<'_>, type_name_hash: u64) -> WarheadSnapshot", snapshots)
        self.assertIn("public readonly struct Warhead : IEquatable<Warhead>", outputs[f"{GENERATED}/warhead/Warhead.g.cs"])
        self.assertIn("public readonly struct WarheadRecord : IEquatable<WarheadRecord>", outputs[f"{GENERATED}/warhead/WarheadRecord.g.cs"])
        self.assertIn("public readonly struct Weapon : IEquatable<Weapon>", outputs[f"{GENERATED}/weapon/Weapon.g.cs"])

    def test_phase3_entity_models_use_generic_field_families(self) -> None:
        """RFC 0002 Phase 3 slice: projectile/anim/map-cell fields are generic closed families."""
        outputs = gen.generate_outputs(PROD_MODEL_DIR)
        schema = json.loads(outputs[READMODEL_SCHEMA])
        models = {model["name"]: model for model in schema["models"]}
        fields = lambda model: [
            (f["id"], f["name"], f["source_kind"], f["source_arg"], f["conversion"])
            for f in models[model]["fields"]
        ]

        # Existing ids 0..3 keep their order; owner is explicitly optional and
        # deferred, while ids 4..18 are real projectile_field reads.
        projectile = fields("ProjectileSnapshot")
        self.assertEqual(projectile[:4], [
            (0, "subject", "target", "subject", "identity"),
            (1, "type_name_hash", "projectile_field", "type_name_hash", "raw_u64"),
            (2, "owner", "deferred", "no_authoritative_projectile_owner_export", "handle_u64"),
            (3, "status", "computed", "status", "identity"),
        ])
        self.assertEqual([f[0] for f in projectile], list(range(19)))
        self.assertEqual(projectile[4:], [
            (4, "position_x", "projectile_field", "position_x", "narrow_i32"),
            (5, "position_y", "projectile_field", "position_y", "narrow_i32"),
            (6, "position_z", "projectile_field", "position_z", "narrow_i32"),
            (7, "velocity_x", "projectile_field", "velocity_x", "f64_bits"),
            (8, "velocity_y", "projectile_field", "velocity_y", "f64_bits"),
            (9, "velocity_z", "projectile_field", "velocity_z", "f64_bits"),
            (10, "speed_leptons_per_frame", "projectile_field", "speed_leptons_per_frame", "narrow_u16"),
            (11, "base_damage", "projectile_field", "base_damage", "narrow_i32"),
            (12, "area_damage", "projectile_field", "area_damage", "narrow_i32"),
            (13, "warhead_name_hash", "projectile_field", "warhead_name_hash", "raw_u64"),
            (14, "arm_timer_remaining", "projectile_field", "arm_timer_remaining", "narrow_i32"),
            (15, "arm_timer_duration", "projectile_field", "arm_timer_duration", "narrow_i32"),
            (16, "source_id", "projectile_field", "source_id", "raw_u64"),
            (17, "on_bridge", "projectile_field", "on_bridge", "bool_nonzero"),
            (18, "tracks_target", "projectile_field", "tracks_target", "bool_nonzero"),
        ])
        proj_optional = [f["name"] for f in models["ProjectileSnapshot"]["fields"] if f["optional"]]
        self.assertEqual(proj_optional, ["owner"])

        # Existing ids 0..2 keep their order; type_name_hash and ids 3..17 are real.
        anim = fields("AnimSnapshot")
        self.assertEqual(anim[:3], [
            (0, "subject", "target", "subject", "identity"),
            (1, "type_name_hash", "anim_field", "type_name_hash", "raw_u64"),
            (2, "status", "computed", "status", "identity"),
        ])
        self.assertEqual([f[0] for f in anim], list(range(18)))
        self.assertEqual(anim[3:], [
            (3, "world_x", "anim_field", "world_x", "narrow_i32"),
            (4, "world_y", "anim_field", "world_y", "narrow_i32"),
            (5, "world_z", "anim_field", "world_z", "narrow_i32"),
            (6, "current_frame", "anim_field", "current_frame", "narrow_i32"),
            (7, "frame_step", "anim_field", "frame_step", "narrow_i32"),
            (8, "delay_remaining", "anim_field", "delay_remaining", "narrow_i32"),
            (9, "rate_reload", "anim_field", "rate_reload", "narrow_u16"),
            (10, "loop_remaining", "anim_field", "loop_remaining", "narrow_u8"),
            (11, "effective_end", "anim_field", "effective_end", "narrow_i32"),
            (12, "effective_loop_end", "anim_field", "effective_loop_end", "narrow_i32"),
            (13, "z_adjust", "anim_field", "z_adjust", "narrow_i32"),
            (14, "draw_flags", "anim_field", "draw_flags", "narrow_u32"),
            (15, "inactive", "anim_field", "inactive", "bool_nonzero"),
            (16, "paused", "anim_field", "paused", "bool_nonzero"),
            (17, "completed", "anim_field", "completed", "bool_nonzero"),
        ])
        self.assertTrue(all(f["optional"] is False for f in models["AnimSnapshot"]["fields"]))

        # SuperWeapon has public per-instance state but no public stable subject
        # handle: every non-identity field stays explicitly deferred.
        self.assertEqual(fields("SuperWeaponSnapshot"), [
            (0, "subject", "target", "subject", "identity"),
            (1, "type_name_hash", "deferred", "no_public_superweapon_subject_handle", "raw_u64"),
            (2, "owner", "deferred", "no_public_superweapon_subject_handle", "handle_u64"),
            (3, "status", "computed", "status", "identity"),
        ])

        # MapCell coordinates remain target identity; ids 3..23 are resolved
        # terrain-cell fields from the map_cell_field family.
        cell = fields("MapCellSnapshot")
        self.assertEqual(cell[:3], [
            (0, "cell_x", "target", "cell_x", "identity"),
            (1, "cell_y", "target", "cell_y", "identity"),
            (2, "status", "computed", "status", "identity"),
        ])
        self.assertEqual([f[0] for f in cell], list(range(24)))
        self.assertTrue(all(f[2] == "map_cell_field" for f in cell[3:]))
        self.assertEqual([f[1] for f in cell[3:]], [
            "map_width", "map_height", "land_type", "base_land_type", "slope_type",
            "template_height", "height_in_pixels", "level", "zone_type",
            "ground_walk_blocked", "base_ground_walk_blocked", "base_build_blocked",
            "overlay_blocks", "outside_playfield", "has_bridge_deck", "bridge_walkable",
            "bridge_transition", "bridge_deck_level", "bridge_flags",
            "final_tile_index", "final_sub_tile",
        ])
        self.assertTrue(all(f["optional"] is False for f in models["MapCellSnapshot"]["fields"]))

        provider = outputs[READ_PROVIDER]
        for snippet in (
            "internal enum ReadProjectileField", "internal enum ReadAnimField",
            "internal enum ReadMapCellField",
            "ValueSlot ReadProjectileField(ReadTarget target, ReadProjectileField field);",
            "ValueSlot ReadAnimField(ReadTarget target, ReadAnimField field);",
            "ValueSlot ReadMapCellField(ReadTarget target, ReadMapCellField field);",
        ):
            self.assertIn(snippet, provider)
        fillers = outputs[READ_FILLERS]
        for snippet in (
            'case "projectile_field":', 'case "anim_field":', 'case "map_cell_field":',
            "ParseProjectileField(field.SourceArg)", "ParseAnimField(field.SourceArg)",
            "ParseMapCellField(field.SourceArg)",
            '"tracks_target" => ReadProjectileField.TracksTarget,',
            '"current_frame" => ReadAnimField.CurrentFrame,',
            '"height_in_pixels" => ReadMapCellField.HeightInPixels,',
        ):
            self.assertIn(snippet, fillers)
        source_table = outputs[RUST_SOURCE_TABLE]
        for snippet in (
            "SourceSpec::projectile_field(ProjectileField::PositionX, Conversion::NarrowI32)",
            "SourceSpec::projectile_field(ProjectileField::VelocityX, Conversion::F64Bits)",
            "SourceSpec::anim_field(AnimField::WorldX, Conversion::NarrowI32)",
            "SourceSpec::anim_field(AnimField::DrawFlags, Conversion::NarrowU32)",
            "SourceSpec::map_cell_field(MapCellField::MapWidth, Conversion::NarrowU16)",
            "SourceSpec::map_cell_field(MapCellField::HeightInPixels, Conversion::NarrowI32)",
        ):
            self.assertIn(snippet, source_table)
        snapshots = outputs[RUST_SNAPSHOTS]
        for snippet in (
            "pub fn collect_projectile(adapter: &Adapter<'_>, subject: ObjectId) -> ProjectileSnapshot",
            "pub fn collect_anim(adapter: &Adapter<'_>, subject: ObjectId) -> AnimSnapshot",
            "pub fn collect_map_cell(adapter: &Adapter<'_>, cell_x: u16, cell_y: u16) -> MapCellSnapshot",
            "let (owner, owner_status) = match adapter.read_slot(&target, &PROJECTILE_FIELD_SOURCES[2].source)",
        ):
            self.assertIn(snippet, snapshots)
        self.assertIn("public sbyte HeightInPixels => ReadState().HeightInPixels;", outputs[f"{GENERATED}/map/MapCell.g.cs"])
        self.assertIn("public bool OnBridge => ReadState().OnBridge;", outputs[f"{GENERATED}/projectile/Projectile.g.cs"])
        self.assertIn("public int CurrentFrame => ReadState().CurrentFrame;", outputs[f"{GENERATED}/anim/Anim.g.cs"])

    def test_rejects_unknown_or_misconverted_entity_fields(self) -> None:
        cases = [
            (
                "projectile.rs",
                "/// @source projectile_field(position_x) narrow_i32",
                "/// @source projectile_field(owner) narrow_i32",
                "projectile_field source must name one of",
            ),
            (
                "projectile.rs",
                "/// @source projectile_field(velocity_x) f64_bits",
                "/// @source projectile_field(velocity_x) raw_i64",
                "projectile_field(velocity_x) requires f64 with conversion f64_bits",
            ),
            (
                "anim.rs",
                "/// @source anim_field(rate_reload) narrow_u16",
                "/// @source anim_field(rate_reload) narrow_u8",
                "anim_field(rate_reload) requires u16 with conversion narrow_u16",
            ),
            (
                "anim.rs",
                "/// @source anim_field(completed) bool_nonzero",
                "/// @source anim_field(completed) narrow_i32",
                "anim_field(completed) requires bool with conversion bool_nonzero",
            ),
            (
                "map.rs",
                "/// @source map_cell_field(height_in_pixels) narrow_i32",
                "/// @source map_cell_field(height_in_pixels) narrow_u8",
                "map_cell_field(height_in_pixels) requires i8 with conversion narrow_i32",
            ),
            (
                "map.rs",
                "/// @source map_cell_field(map_width) narrow_u16",
                "/// @source map_cell_field(map_width) raw_u64",
                "map_cell_field(map_width) requires u16 with conversion narrow_u16",
            ),
        ]
        for filename, before, after, expected_error in cases:
            with self.subTest(file=filename, expected=expected_error, replacement=after):
                with tempfile.TemporaryDirectory(prefix="readmodel-invalid-entity-") as td:
                    source = Path(td) / "src"
                    shutil.copytree(PROD_MODEL_DIR, source)
                    module = source / filename
                    text = module.read_text(encoding="utf-8")
                    self.assertIn(before, text)
                    module.write_text(text.replace(before, after, 1), encoding="utf-8", newline="\n")
                    with self.assertRaises(gen.GeneratorError) as ctx:
                        gen.generate_outputs(source)
                    self.assertIn(expected_error, str(ctx.exception))

    def test_no_new_manual_read_or_operation_ids_in_frozen_surface(self) -> None:
        # Frozen baseline: public root HEAD 5f2f55d (Round 86), before RFC 0002 Phase 1.
        schema = json.loads((ROOT / "specs/abi/native-abi.v1.json").read_text(encoding="utf-8"))
        lock = json.loads((ROOT / "specs/abi/native-abi.lock.json").read_text(encoding="utf-8"))
        props = {c["name"]: int(c["expr"], 0) for c in schema["constants"]["OreoProperty"]["consts"]}
        actions = {c["name"]: int(c["expr"], 0) for c in schema["constants"]["OreoAction"]["consts"]}
        hooks = {
            c["name"]: int(c["expr"], 0) for c in schema["constants"]["OreoAbi"]["consts"]
            if c["name"].startswith("Hook") and not c["name"].startswith("HookCall")
        }
        self.assertEqual(len(props), 41, "OreoProperty manual ids changed; declare read fields in ReadModel instead")
        self.assertEqual(len(actions), 19, "OreoAction manual ids changed; declare operations in OperationModel instead")
        self.assertEqual(len(hooks), 23, "Hook ids changed; declare events in OperationModel instead")
        self.assertEqual((props["PassengerSlotFirst"], props["PassengerSlotCount"]), (300, 128))
        self.assertEqual(len([k for k in lock["ids"] if k.startswith("const:OreoProperty.")]), 41)
        self.assertEqual(len([k for k in lock["ids"] if k.startswith("const:OreoAction.")]), 19)

        typed_api = (ROOT / "extensions/src/Oreo.Extensions.Sdk/TypedApi.cs").read_text(encoding="utf-8")
        property_refs = re.findall(r"OreoProperty\.(\w+)", typed_api)
        action_refs = re.findall(r"OreoAction\.(\w+)", typed_api)
        # Phase 2 read-only slices: 22 getters (21 Techno + House.Credits) in
        # the first slice, then 11 residual scalar Techno getters (DisguiseType,
        # DisguiseOwner, X/Y/Z, Cell, Target, Type, Mission, Rank, Ammo), then
        # the final read-only roster slice (TryGetPassenger/GetPassengers now
        # forward through the generated PassengerRoster binding, removing the
        # PassengerSlotFirst/PassengerSlotCount manual ids).
        # Phase 2 verb migration also moved Techno.PlayAnimation's enqueue-time
        # Cell read into the handwritten host action bridge, so the frozen
        # residual below is exactly the non-migrated surface: write/set arms
        # and the modifier stat vocabulary. Every typed verb and action now
        # forwards through generated LocalActionProxy instead.
        self.assertEqual(len(property_refs), 6, "TypedApi.cs OreoProperty references changed; manual read/write bindings are frozen except approved Phase 2 migrations")
        self.assertEqual(len(set(property_refs)), 6, "TypedApi.cs gained a hand-written OreoProperty id; use generated ReadModel bindings")
        self.assertEqual(
            set(property_refs),
            {
                "Health", "HealthPercent", "Owner", "Mission", "Rank", "Ammo",
            },
            "TypedApi.cs residual manual OreoProperty surface changed unexpectedly",
        )
        self.assertEqual(action_refs, [], "TypedApi.cs must not reference manual OreoAction ids; typed verbs forward through generated OperationModel proxies")
        self.assertEqual(re.findall(r"QueueAction\(", typed_api), [], "TypedApi.cs must not keep a hand-written QueueAction wrapper; forward through generated OperationModel proxies")
        # Documentation comments may mention the model names as provenance; only
        # executable code must stay free of generated ReadModel/OperationModel ids.
        typed_api_code = "\n".join(line for line in typed_api.splitlines() if not line.lstrip().startswith("//"))
        self.assertNotIn("ReadModel", typed_api_code, "TypedApi.cs must not hand-bind generated ReadModel ids")
        self.assertNotIn("OperationModel", typed_api_code, "TypedApi.cs must not hand-bind generated OperationModel ids")

        # Generated bindings never reference the frozen manual property/action enums.
        outputs = gen.generate_outputs(PROD_MODEL_DIR)
        for rel, content in outputs.items():
            if rel.endswith(".cs"):
                # Documentation comments may mention the frozen bootstrap ids by
                # name as migration provenance; generated executable code must not.
                code = "\n".join(line for line in content.splitlines() if not line.lstrip().startswith("//"))
                code = re.sub(r'"(?:\\.|[^"\\])*"', '""', code)
                self.assertNotIn("OreoProperty", code, rel)
                self.assertNotIn("OreoAction", code, rel)
                self.assertNotIn("OreoAbi.", code, rel)

        # ext_native.rs is local-only (Oreo/ is not part of the public checkout); when present, guard its host_get arms.
        if EXT_NATIVE.is_file():
            text = EXT_NATIVE.read_text(encoding="utf-8")
            start = text.index('unsafe extern "C" fn host_get(')
            end = text.index('unsafe extern "C" fn host_set(', start)
            body = text[start:end]
            ids: set[int] = set()
            symbolic: list[str] = []
            for line in body.splitlines():
                match = re.match(
                    r"^((?:\d+|HOST_PROPERTY_\w+)(?:\s*(?:\||\.\.=)\s*(?:\d+|HOST_PROPERTY_\w+))*)\s*=>", line.strip()
                )
                if not match:
                    continue
                for part in re.split(r"\s*\|\s*", match.group(1)):
                    if "..=" in part:
                        low, high = part.split("..=")
                        if low.strip().isdigit() and high.strip().isdigit():
                            ids.update(range(int(low), int(high) + 1))
                    elif part.strip().isdigit():
                        ids.add(int(part.strip()))
                    else:
                        symbolic.append(part.strip())
            self.assertEqual(len(ids), 160, "ext_native.rs host_get gained/lost manual read property ids; use ReadModel instead")
            self.assertEqual(sorted(x for x in ids if x > 250), [251, 252, 253, 254] + list(range(300, 428)))
            self.assertEqual(symbolic, [], "ext_native.rs host_get gained a symbolic manual property arm; use ReadModel instead")

    def test_phase2_readonly_getters_forward_to_generated_bindings(self) -> None:
        """RFC 0002 R27/G13: generated read-only live properties on primary partial handles forward to canonical Bindings and keep no manual ids."""
        typed_api = (ROOT / "extensions/src/Oreo.Extensions.Sdk/TypedApi.cs").read_text(encoding="utf-8")
        generated = (ROOT / SDK_DOMAIN_OPS).read_text(encoding="utf-8")
        self.assertIn("using Bindings = Oreo.Extensions.Bindings;", typed_api)
        self.assertIn("public readonly partial struct Techno : IEquatable<Techno>", typed_api)
        self.assertIn("public readonly partial struct House : IEquatable<House>", typed_api)
        self.assertIn("public readonly partial struct ObjectType : IEquatable<ObjectType>", typed_api)

        techno_header = "public readonly partial struct Techno : IEquatable<Techno>"
        house_header = "public readonly partial struct House : IEquatable<House>"
        gen_techno_header = "public readonly partial struct Techno"
        gen_house_header = "public readonly partial struct House"
        # Legacy member -> (generated canonical field, so the forwarding check is not just a name grep).
        techno_migrated = {
            "Health": "Health",
            "HealthPercent": "HealthPercent",
            "Strength": "Strength",
            "Category": "Category",
            "Cloaked": "Cloaked",
            "TypeNameHash": "TypeNameHash",
            "Experience": "ExperiencePercent",
            "Storage": "Storage",
            "TransportSubject": "TransportSubject",
            "PassengerCount": "PassengerCount",
            "TransportSpaceLeft": "TransportSpaceLeft",
            "Facing": "Facing",
            "TurretFacing": "TurretFacing",
            "ArmorType": "ArmorType",
            "DoorOpen": "DoorOpen",
            "Animating": "Animating",
            "PassengerCapacity": "PassengerCapacity",
            "SizeLimit": "SizeLimit",
            "TypeInsignificant": "Insignificant",
            "TypeDontScore": "DontScore",
            "Owner": "Owner",
            "X": "X",
            "Y": "Y",
            "Z": "Z",
            "TargetReference": "TargetReference",
            "TypeReference": "TypeReference",
            "DisguiseTypeReference": "DisguiseTypeReference",
            "DisguiseOwner": "DisguiseOwner",
            "Cell": "CellReference",
            "Mission": "Mission",
            "Rank": "Rank",
            "Ammo": "Ammo",
        }
        optional_status = {
            "TurretFacing": "TurretFacingStatus",
            "DoorOpen": "DoorOpenStatus",
            "Animating": "AnimatingStatus",
            "DisguiseTypeReference": "DisguiseTypeReferenceStatus",
        }
        # The handwritten canonical read helpers remain in TypedApi; generated properties call them.
        self.assertIn("new Bindings.Techno(new Bindings.ObjectId(Subject)).ReadState()", typed_api)
        self.assertIn("if (state.Status != Bindings.ReadStatus.Present)", typed_api)
        self.assertIn("throw ReadRejected(operation);", typed_api)
        # Generated properties call the handwritten ReadBindings/RequirePresent helpers; the canonical
        # handle construction lives once in TypedApi (checked above) and every property forwards to it.
        for legacy_name, canonical_field in techno_migrated.items():
            member = _typed_api_member(generated, gen_techno_header, legacy_name)
            getter = _getter_of(member)
            self.assertIn(f'ReadBindings("Techno.{legacy_name}")', getter, legacy_name)
            self.assertNotIn("OreoProperty.", getter, f"{legacy_name} getter must not map a manual OreoProperty id")
            self.assertNotIn("GetRaw", getter, f"{legacy_name} getter must not use legacy GetRaw")
            self.assertNotRegex(getter, r"\bGet\(", f"{legacy_name} getter must not call the legacy Get helper")
            self.assertRegex(getter, rf"\b{canonical_field}\b", f"{legacy_name} must read canonical field {canonical_field}")
            if legacy_name in optional_status:
                status_field = optional_status[legacy_name]
                self.assertIn(f"RequirePresent(state.{status_field}, ", getter, legacy_name)
                self.assertRegex(getter, r"state\.Status\s*!=\s*Bindings\.ReadStatus\.Present|ReadBindings\(", legacy_name)
        self.assertEqual(generated.count("Generated read-only live property"), len(techno_migrated) + 1,
                         "every migrated Techno property plus House.Credits carries generated-property docs")

        # House.Credits: generated House handle from Index, canonical status gate and frozen Int32 range check.
        credits = _getter_of(_typed_api_member(generated, gen_house_header, "Credits"))
        self.assertIn("new Bindings.House(houseId).ReadState()", credits)
        self.assertIn("state.Status != Bindings.ReadStatus.Present", credits)
        self.assertIn("state.Credits", credits)
        self.assertIn('"House.Credits failed: the host rejected the read (subject unavailable or property unsupported)."', credits)
        self.assertIn('$"House.Credits value {value} is outside Int32."', credits)
        self.assertNotIn("OreoProperty.", credits)
        self.assertNotIn("GetRaw", credits)
        self.assertNotRegex(credits, r"\bGet\(")
        self.assertNotIn("OreoProperty.Money", typed_api + generated)

        # Frozen legacy rejection message/type is shared by required and optional forwarding paths.
        self.assertIn(
            'new InvalidOperationException(\n            $"{operation} failed: the host rejected the read (subject unavailable or property unsupported).");',
            typed_api,
        )
        # Optional failures are never silent defaults.
        self.assertRegex(generated, r"RequirePresent\(state\.TurretFacingStatus, \"Techno\.TurretFacing\"\);\s*return state\.TurretFacing;")
        self.assertRegex(generated, r"RequirePresent\(state\.DoorOpenStatus, \"Techno\.DoorOpen\"\);\s*return state\.DoorOpen;")
        self.assertRegex(generated, r"RequirePresent\(state\.AnimatingStatus, \"Techno\.Animating\"\);\s*return state\.Animating;")
        self.assertRegex(
            generated,
            r'ReadBindings\("Techno\.DisguiseTypeReference"\);\s*'
            r'RequirePresent\(state\.DisguiseTypeReferenceStatus, "Techno\.DisguiseTypeReference"\);\s*'
            r"return state\.DisguiseTypeReference;",
        )
        # Mappings that are more than a straight field pass-through keep their frozen conversions.
        self.assertIn("new TypeReference(ReadBindings(\"Techno.TypeReference\").TypeReference)", generated)
        self.assertIn("MapCell.FromReference(ReadBindings(\"Techno.Cell\").CellReference)", generated)
        self.assertIn(
            "House.FromPackedReference(Context, (long)ReadBindings(\"Techno.DisguiseOwner\").DisguiseOwner.Value)",
            generated,
        )
        # R28/G14: generated Mission/Rank properties consume the shared semantic
        # enum and its per-field status; unknown raw values throw, never silently cast.
        mission_getter = _getter_of(_typed_api_member(generated, gen_techno_header, "Mission"))
        self.assertIn('Bindings.TechnoRecord state = ReadBindings("Techno.Mission");', mission_getter)
        self.assertIn("if (state.MissionStatus != Bindings.ReadStatus.Present)", mission_getter)
        self.assertIn("return state.Mission;", mission_getter)
        self.assertNotRegex(mission_getter, r"\(int\)|\(byte\)|Enum\.IsDefined|checked\(")
        rank_getter = _getter_of(_typed_api_member(generated, gen_techno_header, "Rank"))
        self.assertIn('Bindings.TechnoRecord state = ReadBindings("Techno.Rank");', rank_getter)
        self.assertIn("if (state.RankStatus != Bindings.ReadStatus.Present)", rank_getter)
        self.assertIn("return state.Rank;", rank_getter)
        self.assertNotRegex(rank_getter, r"\(int\)|\(byte\)|Enum\.IsDefined|checked\(")
        self.assertIn('Engine returned an unknown mission id (read status {state.MissionStatus}).', generated)
        self.assertIn('Engine returned an unknown rank id (read status {state.RankStatus}).', generated)
        self.assertNotIn('Engine returned unknown mission id {raw}.', generated)
        self.assertNotIn('Engine returned unknown rank id {raw}.', generated)
        # The handwritten SDK declares no duplicate mod-facing semantic enums:
        # they are generated once into the Bindings assembly under Oreo.Extensions.
        for enum_name in ("MissionType", "VeterancyRank", "ModifierStat", "ModifierOp"):
            self.assertNotIn(f"public enum {enum_name}", typed_api)
            self.assertIn(f"public enum {enum_name}", (ROOT / gen.SEMANTIC_ENUMS_RELPATH).read_text(encoding="utf-8"))
        self.assertIn("get => checked((int)ReadBindings(\"Techno.Ammo\").Ammo);", generated)

        # Legacy writable setters survive only as private handwritten shims called by generated setters.
        for residual in ("Health", "HealthPercent", "Owner", "Mission", "Rank", "Ammo"):
            self.assertRegex(typed_api, rf"OreoProperty\.{residual}\b", f"legacy setter shim {residual} unexpectedly disappeared")
            shim = {"Owner": "LegacySetTechnoOwner", "Mission": "LegacySetTechnoMission"}.get(residual, f"LegacySet{residual}")
            self.assertRegex(generated, rf"set => {shim}\(value\);", f"generated {residual} setter must call legacy shim")
        # Final read-only roster residual: primary TypedApi members forward to
        # the generated PassengerRoster binding and contain no manual slot ids.
        self.assertNotIn("OreoProperty.PassengerSlotFirst", typed_api)
        self.assertNotIn("OreoProperty.PassengerSlotCount", typed_api)
        roster_member = _typed_api_member(typed_api, techno_header, "TryGetPassenger")
        self.assertIn("new Bindings.PassengerRoster(new Bindings.ObjectId(Subject))", roster_member)
        self.assertIn("roster.TryGetPassenger(index, out Bindings.ObjectId subject)", roster_member)
        self.assertNotIn("OreoProperty.", roster_member)
        self.assertNotRegex(roster_member, r"\bGet\(")
        roster_list_member = _typed_api_member(typed_api, techno_header, "GetPassengers")
        self.assertIn("roster.GetPassengers()", roster_list_member)
        self.assertNotIn("OreoProperty.", roster_list_member)
        self.assertNotRegex(roster_list_member, r"\bGet\(")
        self.assertIn("public Operations.PlayAnimationOpReceipt PlayAnimation(AnimType animation)", generated)

    def test_phase2_typed_verbs_forward_to_generated_operations(self) -> None:
        """RFC 0002 R27/G13: all primary-handle operations are generated typed-receipt instance members; only ExtContext-level actions remain handwritten wrappers."""
        typed_api = (ROOT / "extensions/src/Oreo.Extensions.Sdk/TypedApi.cs").read_text(encoding="utf-8")
        generated = (ROOT / SDK_DOMAIN_OPS).read_text(encoding="utf-8")
        bridge = (ROOT / "extensions/src/Oreo.Extensions.Sdk/HostActionBridge.cs").read_text(encoding="utf-8")
        house_header = "public readonly partial struct House"
        techno_header = "public readonly partial struct Techno"
        context_header = "public sealed unsafe partial class ExtensionContext"
        migrated_primary = {
            (techno_header, "Heal"): ("LocalActionProxy", "Heal", "HealOpReceipt"),
            (techno_header, "Damage"): ("LocalActionProxy", "Damage", "DamageOpReceipt"),
            (techno_header, "Kill"): ("LocalActionProxy", "Kill", "KillOpReceipt"),
            (techno_header, "Remove"): ("LocalActionProxy", "Remove", "RemoveOpReceipt"),
            (techno_header, "Teleport"): ("LocalActionProxy", "Teleport", "TeleportOpReceipt"),
            (techno_header, "FireWeapon"): ("LocalActionProxy", "FireWeapon", "FireWeaponOpReceipt"),
            (techno_header, "ConvertTo"): ("LocalActionProxy", "ConvertTo", "ConvertToOpReceipt"),
            (techno_header, "PlayAnimation"): ("LocalActionProxy", "PlayAnimation", "PlayAnimationOpReceipt"),
            (techno_header, "AttachAnimation"): ("LocalActionProxy", "AttachAnimation", "AttachAnimationOpReceipt"),
            (techno_header, "Modify"): ("LocalActionProxy", "Modify", "ModifyOpReceipt"),
            (techno_header, "SetMission"): ("LocalActionProxy", "SetMission", "SetMissionOpReceipt"),
            (techno_header, "SetOwner"): ("LocalActionProxy", "SetOwner", "SetOwnerOpReceipt"),
            (house_header, "AddMoney"): ("LocalActionProxy", "AddMoney", "AddMoneyOpReceipt"),
            (house_header, "LaunchSuperWeapon"): ("LocalActionProxy", "LaunchSuperWeapon", "LaunchSuperWeaponOpReceipt"),
            (house_header, "AllowType"): ("LocalActionProxy", "AllowType", "AllowTypeOpReceipt"),
            (house_header, "GrantCredits"): ("ReplicatedCommandProxy", "SubmitGrantCredits", "GrantCreditsOpReceipt"),
        }
        self.assertEqual(len(migrated_primary), 16, "15 primary local actions + House.GrantCredits are generated instance members")
        self.assertIn("using Operations = global::Oreo.Extensions.Bindings.Operations;", generated)
        generated_code = "\n".join(line for line in generated.splitlines() if not line.lstrip().startswith("//"))
        self.assertNotIn("OreoAction", typed_api, "no hand-coded raw action ids in the primary handle layer")
        self.assertNotIn("OreoAction", generated_code, "generated executable code must not hand-code raw action ids; doc comments may name provenance")
        for rel in (typed_api, generated_code):
            self.assertNotIn("QueueAction", rel, "no hand-written action queue wrappers")
        for (header, member_name), (proxy_class, proxy_method, receipt_type) in migrated_primary.items():
            body = _typed_api_member(generated, header, member_name)
            self.assertIn(f"public Operations.{receipt_type} {member_name}(", body)
            self.assertIn(f"Operations.{proxy_class}.{proxy_method}(", body, f"{member_name} must forward through generated {proxy_class}.{proxy_method}")
            self.assertIn("DomainOperationRuntime.ResolveContext()", body, f"{member_name} must resolve its host ambiently")
            self.assertIn("Operations.OperationStatus.InvalidArgument", body, f"{member_name} must fail closed typed")
            self.assertIn("Operations.OperationStatus.Unavailable", body, f"{member_name} must fail closed typed when no runtime")
            self.assertNotIn("OreoProperty.", body)
            self.assertNotIn("TryAction(", body)
            self.assertNotIn("TryModify(", body)
            self.assertNotIn("OreoRawEncoding", body, f"{member_name} leaves raw packing to the handwritten host bridge")
            self.assertNotIn(f"public void {member_name}(", typed_api, f"handwritten void {member_name} must be removed from TypedApi")
        # SetOwner retains a House-handle convenience overload and target House verbs add semantic enum adapters.
        self.assertIn("public Operations.SetOwnerOpReceipt SetOwner(House owner)", generated)
        self.assertIn("LocalActionHandles.Animation(animation.Index)", generated)
        self.assertIn("LocalActionHandles.Type(objectType.Index)", generated)
        self.assertIn("LocalActionHandles.PackedCell(destination.PackedReference)", generated)
        self.assertIn("Operations.OperationGuards.RequireAssignableEnum(stat, 38L, 43L, nameof(stat));", generated)
        self.assertIn("Operations.OperationGuards.RequireAssignableEnum(op, 0L, 2L, nameof(op));", generated)
        self.assertIn("Operations.LocalActionProxy.Modify(context.LocalActionHost, new Bindings.ObjectId(Subject), stat, op, value, frames, group, LocalActionHandles.OptionalObject(source?.Subject ?? 0UL));", generated)
        # Three ExtensionContext-target actions remain handwritten legacy wrappers in this slice.
        legacy_context = {
            "SetVariable": ("SetVar", "SetVarOpReceipt"),
            "CreateObject": ("CreateObject", "CreateObjectOpReceipt"),
            "DetonateWarhead": ("DetonateWarhead", "DetonateWarheadOpReceipt"),
        }
        for member_name, (proxy_method, receipt_type) in legacy_context.items():
            body = _typed_api_member(typed_api, context_header, member_name)
            self.assertIn(f"Operations.LocalActionProxy.{proxy_method}(", body)
            self.assertIn(f"Operations.{receipt_type} receipt", body)
            self.assertIn("Operations.ReceiptKind.Accepted", body)
            self.assertIn("Operations.OperationStatus.Unavailable" if member_name == "PlayAnimation" else "InvalidOperationException", body)
        # The handwritten host bridge is the single raw engine mapping point; it must implement the generated boundary and cover every operation once.
        self.assertIn("internal sealed class HostLocalActionBridge : ILocalActionHost", bridge)
        self.assertIn("internal static class LocalActionHandles", bridge)
        for host_method in (
            "EnqueueFireWeapon", "EnqueueLaunchSuperWeapon", "EnqueuePlayAnimation", "EnqueueAttachAnimation",
            "EnqueueRemove", "EnqueueKill", "EnqueueDamage", "EnqueueHeal", "EnqueueCreateObject",
            "EnqueueTeleport", "EnqueueAddMoney", "EnqueueAllowType", "EnqueueModify", "EnqueueSetVar",
            "EnqueueDetonateWarhead", "EnqueueConvertTo",
        ):
            self.assertEqual(bridge.count(f" {host_method}("), 1, f"host bridge must implement generated {host_method} exactly once")
        # PlayAnimation read-refusal status remains mapped by the bridge; generated method returns the typed receipt.
        # PlayAnimation's enqueue-time cell read refusal is surfaced as the generated receipt's
        # typed operation status/detail from the bridge (no throwing legacy void wrapper remains).
        self.assertIn("EnqueuePlayAnimation", bridge)
        self.assertIn("public Operations.PlayAnimationOpReceipt PlayAnimation(AnimType animation)", generated)
        self.assertIn("OperationStatus.Unavailable", bridge)
        self.assertIn("OreoProperty.Cell", bridge)
        # Modify's optional source/frames/group forwarding is declared in the OperationModel request, not re-packed in generated code.
        self.assertIn("public sealed record ModifyOpRequest(ObjectId Target, ModifierStat Stat, ModifierOp Op, long Value, int Frames, int Group, ObjectId Source);", (ROOT / "extensions/src/Oreo.Extensions.Bindings/Generated/Operations/Actions.g.cs").read_text(encoding="utf-8"))
        self.assertIn("public sealed record CreateObjectOpRequest(CellRef Target, TypeId ObjectType, HouseId House);", (ROOT / "extensions/src/Oreo.Extensions.Bindings/Generated/Operations/Actions.g.cs").read_text(encoding="utf-8"))

    def test_phase2_d21_grantcredits_forwards_to_generated_replicated_command(self) -> None:
        """RFC 0002 Phase 2: the frozen D21 GrantCredits facade forwards through the generated ReplicatedCommandProxy/receipt to a thin handwritten host bridge; no raw command id/schema/packing remains in UiCommands."""
        ui_commands = (ROOT / "extensions/src/Oreo.Extensions.Sdk/UiCommands.cs").read_text(encoding="utf-8")
        bridge = (ROOT / "extensions/src/Oreo.Extensions.Sdk/HostReplicatedCommandBridge.cs").read_text(encoding="utf-8")
        commands = (ROOT / "extensions/src/Oreo.Extensions.Bindings/Generated/Operations/Commands.g.cs").read_text(encoding="utf-8")
        ui_header = "public sealed unsafe class ExtensionUiCommands"

        # Frozen public signatures and throwing wrapper message are unchanged.
        self.assertIn("public bool TryGrantCredits(int amount, out OreoUiCommandReceipt receipt)", ui_commands)
        self.assertIn("public OreoUiCommandReceipt GrantCredits(int amount)", ui_commands)
        grant = _typed_api_member(ui_commands, ui_header, "GrantCredits")
        self.assertIn("if (!TryGrantCredits(amount, out var receipt))", grant)
        self.assertIn("throw new UiHostException(", grant)
        self.assertIn("receipt.Status,", grant)
        self.assertIn('$"GrantCredits({amount}) was refused with status {receipt.Status} ({(int)receipt.Status})."', grant)

        # TryGrantCredits is a thin forwarder through the generated proxy/request/receipt.
        try_grant = _typed_api_member(ui_commands, ui_header, "TryGrantCredits")
        self.assertIn("OreoUiCommandAbi.MinGrantAmount", try_grant)
        self.assertIn("OreoUiCommandAbi.MaxGrantAmount", try_grant)
        self.assertIn("Operations.GrantCreditsOpReceipt generated", try_grant)
        self.assertIn("Operations.ReplicatedCommandProxy.SubmitGrantCredits(", try_grant)
        self.assertIn("_context.ReplicatedCommandHost", try_grant)
        self.assertIn("HostReplicatedCommandBridge.LocalIssuerTarget", try_grant)
        self.assertIn("HostReplicatedCommandBridge.ToLegacyReceipt(generated, out bool accepted)", try_grant)
        self.assertIn("return accepted;", try_grant)
        # No duplicated raw D21 command id/schema/native submit/packing remains in the facade or an old helper.
        for raw in (
            "OreoUiCommandAbi.ActionGrantCredits", "OreoUiCommandAbi.SchemaVersion", "api->Submit(",
            "TrySubmit", "Classify(", "LocalReceipt(", "OreoUiCommandReceipt native", "uint actionId",
        ):
            self.assertNotIn(raw, ui_commands, f"UiCommands.cs must not retain duplicated D21 raw path fragment {raw!r}")
        self.assertNotIn("OreoAction", ui_commands + bridge, "D21 bridge/facade must not hand-code OreoAction ids")

        # The internal handwritten host bridge implements the generated boundary and owns the exact legacy callback mapping.
        self.assertIn("internal sealed unsafe class HostReplicatedCommandBridge : IReplicatedCommandHost", bridge)
        self.assertIn("public GrantCreditsOpReceipt SubmitGrantCredits(GrantCreditsOpRequest request)", bridge)
        self.assertIn("internal static readonly HouseId LocalIssuerTarget", bridge)
        self.assertIn("internal IReplicatedCommandHost ReplicatedCommandHost", bridge)
        self.assertIn("OreoUiCommandApi* api", bridge)
        self.assertIn("api->Submit(", bridge)
        self.assertIn("OreoUiCommandAbi.ActionGrantCredits", bridge)
        self.assertIn("OreoUiCommandAbi.SchemaVersion", bridge)
        self.assertIn("OreoUiCommandReceipt native = default;", bridge)
        self.assertIn("unchecked((uint)request.Amount)", bridge)
        self.assertIn("&native", bridge)
        self.assertIn("GrantCreditsOpReceipt.Accepted(legacy.Sequence)", bridge)
        self.assertIn("new(\n            legacy.Sequence,\n            ReceiptKind.Refused,", bridge)
        self.assertNotIn("GrantCreditsOpReceipt.Executed", bridge, "D21 submit bridge must only report tentative Accepted or Refused, never synchronous Executed")
        self.assertIn("LegacyOutcomes", bridge)
        self.assertIn("internal static OreoUiCommandReceipt ToLegacyReceipt(GrantCreditsOpReceipt receipt, out bool accepted)", bridge)

        # The generated prototype surface stays generated and unchanged: target+amount request, write guard and range guard.
        for snippet in (
            "public sealed record GrantCreditsOpRequest(HouseId Target, int Amount);",
            "public sealed record GrantCreditsOpReceipt(ulong Sequence, ReceiptKind Kind, OperationStatus Status, string Detail)",
            "public interface IReplicatedCommandHost",
            "GrantCreditsOpReceipt SubmitGrantCredits(GrantCreditsOpRequest request);",
            "public static GrantCreditsOpReceipt SubmitGrantCredits(IReplicatedCommandHost host, HouseId target, int amount)",
            "OperationGuards.RequireNonZero(target.Value, nameof(target));",
            "OperationGuards.RequireRange((long)amount, 1L, 500L, nameof(amount));",
            "return host.SubmitGrantCredits(new GrantCreditsOpRequest(target, amount));",
        ):
            self.assertIn(snippet, commands)


class BoundedRosterGeneratorTests(unittest.TestCase):
    """RFC 0002 Phase 2 final residual: bounded fixed-size roster list support."""

    def _mutated_transport(self, before: str, after: str) -> str:
        with tempfile.TemporaryDirectory(prefix="readmodel-roster-invalid-") as td:
            source = Path(td) / "src"
            shutil.copytree(PROD_MODEL_DIR, source)
            module = source / "transport.rs"
            text = module.read_text(encoding="utf-8")
            self.assertIn(before, text)
            module.write_text(text.replace(before, after, 1), encoding="utf-8", newline="\n")
            with self.assertRaises(gen.GeneratorError) as ctx:
                gen.generate_outputs(source)
            return str(ctx.exception)

    def test_roster_schema_is_one_bounded_list_not_128_scalar_fields(self) -> None:
        outputs = gen.generate_outputs(PROD_MODEL_DIR)
        schema = json.loads(outputs[READMODEL_SCHEMA])
        model = next(m for m in schema["models"] if m["name"] == "PassengerRosterSnapshot")
        self.assertEqual(model["domain"], "transport")
        self.assertEqual(model["canonical_name"], "PassengerRoster")
        self.assertEqual(model["record_name"], "PassengerRosterRecord")
        self.assertEqual(model["handle_fields"], ["subject"])
        self.assertEqual(model["field_count"], 6)
        fields = {field["name"]: field for field in model["fields"]}
        self.assertEqual(list(fields), [
            "subject", "slot_first", "slot_count", "passenger_count", "passenger_subjects", "status",
        ])
        self.assertEqual([field["id"] for field in model["fields"]], list(range(6)))
        self.assertEqual(fields["subject"]["source"], "target(subject) identity")
        self.assertEqual(fields["slot_first"]["source"], "constant(roster_slot_first) narrow_u32")
        self.assertEqual(fields["slot_count"]["source"], "constant(roster_slot_count) narrow_u32")
        self.assertEqual(fields["passenger_count"]["source"], "reader(19) narrow_u32")
        subjects = fields["passenger_subjects"]
        self.assertEqual(subjects["type"], "ObjectId")
        self.assertEqual(subjects["csharp_type"], "IReadOnlyList<ObjectId>")
        self.assertEqual(subjects["array_len"], 128)
        self.assertEqual(subjects["source"], "roster_slot(passenger) handle_u64")
        self.assertEqual(subjects["source_kind"], "roster_slot")
        self.assertEqual(subjects["source_arg"], "passenger")
        self.assertEqual(subjects["conversion"], "handle_u64")
        for field in model["fields"]:
            if field["name"] != "passenger_subjects":
                self.assertNotIn("array_len", field)

        live = outputs[f"{GENERATED}/transport/PassengerRoster.g.cs"]
        record = outputs[f"{GENERATED}/transport/PassengerRosterRecord.g.cs"]
        self.assertIn("public readonly struct PassengerRoster : IEquatable<PassengerRoster>", live)
        self.assertIn("public IReadOnlyList<ObjectId> PassengerSubjects => ReadState().PassengerSubjects;", live)
        self.assertIn("public IReadOnlyList<ReadStatus> PassengerSubjectStatuses => ReadState().PassengerSubjectStatuses;", live)
        self.assertIn("public bool TryGetPassenger(int index, out ObjectId passenger)", live)
        self.assertIn("ReadModelRuntime.TryGetPassengerRosterPassenger(_subject.Value, index, out passenger)", live)
        self.assertIn("public IReadOnlyList<ObjectId> GetPassengers()", live)
        self.assertIn("ReadModelRuntime.GetPassengerRosterPassengers(_subject.Value)", live)
        self.assertIn("public readonly struct PassengerRosterRecord : IEquatable<PassengerRosterRecord>", record)
        self.assertIn("IReadOnlyList<ObjectId> passengerSubjects,", record)
        self.assertIn("IReadOnlyList<ReadStatus> passengerSubjectStatuses,", record)
        self.assertIn("Enumerable.SequenceEqual(PassengerSubjects, other.PassengerSubjects)", record)
        self.assertIn("Enumerable.SequenceEqual(PassengerSubjectStatuses, other.PassengerSubjectStatuses)", record)

        provider = outputs[f"{GENERATED}/ReadModelProvider.g.cs"]
        self.assertIn("ValueSlot ReadRosterSlot(ReadTarget target, uint index);", provider)
        self.assertIn("public Func<ReadTarget, uint, ValueSlot>? OnRosterSlot { get; set; }", provider)
        self.assertIn("internal static bool TryGetPassengerRosterPassenger(ulong subject, int index, out ObjectId passenger)", provider)
        self.assertIn("internal static IReadOnlyList<ObjectId> GetPassengerRosterPassengers(ulong subject)", provider)
        self.assertIn("PassengerRosterRecord record = ReadPassengerRoster(new ObjectId(subject));", provider)
        self.assertIn("if (record.PassengerSubjectStatuses[index] != ReadStatus.Present) throw RosterReadRejected(operation);", provider)
        self.assertNotIn("ReadModelPortRouter.ReadRosterSlot(_port, target, ReadModelDescriptors.PassengerRosterSnapshotFieldDescriptors[4], index)", provider)
        self.assertIn('"PassengerRoster.PassengerCount"', provider)
        self.assertIn("PassengerRoster.Passenger[\" + index.ToString", provider)
        fillers = outputs[f"{GENERATED}/ReadModelFillers.g.cs"]
        self.assertIn("ReadModelPortRouter.ReadRosterSlot(port, target, ReadModelDescriptors.PassengerRosterSnapshotFieldDescriptors[4], rosterIndex)", fillers)
        self.assertIn("ReadStatus.Present", fillers)
        self.assertIn("passengerSubjectStatuses[rosterIndex] = ReadStatus.Missing;", fillers)
        self.assertIn("FilledStatuses(int count, ReadStatus status)", fillers)
        rust_model = outputs["extensions/readmodel/src/generated/source_table.rs"]
        self.assertIn('SourceSpec::roster_slot("passenger", Conversion::HandleU64)', rust_model)
        self.assertEqual(rust_model.count("SourceSpec::roster_slot("), 1, "roster slots must be one bounded list source, not 128 scalar fields")
        rust_snapshots = outputs["extensions/readmodel/src/generated/snapshots.rs"]
        self.assertIn("pub fn fill_passenger_roster(adapter: &Adapter<'_>, target: ReadTarget) -> PassengerRosterSnapshot", rust_snapshots)
        self.assertIn("adapter.read_roster_slot(&target, &PASSENGER_ROSTER_FIELD_SOURCES[4].source,", rust_snapshots)
        self.assertIn("[ObjectId(0); 128]", rust_snapshots)
        self.assertIn(": [status; 128]", rust_snapshots)
        self.assertNotIn("PassengerRosterSnapshotRecord", record)

    def test_roster_list_bounds_and_shape_fail_closed(self) -> None:
        cases = [
            (
                "pub passenger_subjects: [ObjectId; 128],",
                "pub passenger_subjects: [ObjectId; 129],",
                "bounded list length 129 is outside 1..=128",
            ),
            (
                "pub passenger_subjects: [ObjectId; 128],",
                "pub passenger_subjects: [ObjectId; 0],",
                "bounded list length 0 is outside 1..=128",
            ),
            (
                "pub passenger_subjects: [ObjectId; 128],",
                "pub passenger_subjects: [u64; 128],",
                "fixed-size bounded list element type must be ObjectId",
            ),
            (
                "/// @source roster_slot(passenger) handle_u64\n    pub passenger_subjects: [ObjectId; 128],",
                "/// @source reader(19) narrow_u32\n    pub passenger_subjects: [ObjectId; 128],",
                "fixed-size bounded list fields `[ObjectId; N]` require `@source roster_slot(<family>) handle_u64`",
            ),
            (
                "/// @source reader(19) narrow_u32\n    pub passenger_count: u32,",
                "/// @source roster_slot(passenger) handle_u64\n    pub passenger_count: u32,",
                "roster_slot source is only valid on a fixed-size bounded list field",
            ),
            (
                "/// @source roster_slot(passenger) handle_u64\n    pub passenger_subjects: [ObjectId; 128],",
                "/// @source roster_slot(unknown) handle_u64\n    pub passenger_subjects: [ObjectId; 128],",
                "roster_slot source must name one of passenger",
            ),
        ]
        for before, after, expected in cases:
            with self.subTest(expected=expected):
                message = self._mutated_transport(before, after)
                self.assertIn(expected, message)

    def test_roster_generated_bridge_and_source_family_are_wired(self) -> None:
        bridge = (ROOT / "extensions/src/Oreo.Extensions.Sdk/HostReadModelBridge.cs").read_text(encoding="utf-8")
        live_port = (ROOT / "extensions/src/Oreo.Extensions.Sdk/HostReadModelBatchPort.cs").read_text(encoding="utf-8")
        router = (ROOT / "extensions/src/Oreo.Extensions.Sdk/HostReadModelRouter.cs").read_text(encoding="utf-8")
        all_sdk = bridge + live_port + router
        self.assertIn("ReadModelBatchRuntime.BatchPort = HostReadModelRouter.Instance;", bridge)
        self.assertNotIn("HostReadModelPort", all_sdk)
        self.assertNotIn("HostGetRawProperty", all_sdk)
        self.assertNotIn("RosterSlotFirstConstant", all_sdk)
        self.assertIn("host->ReadModel(host->Ctx, requestPtr, (uint)count, resultPtr, (uint)count)", live_port)
        self.assertIn("public void ReadBatch(ReadOnlySpan<ReadSlotRequest> requests, Span<ReadBatchResult> results)", router)
        provider = (ROOT / "extensions/readmodel/src/provider.rs").read_text(encoding="utf-8")
        self.assertIn("fn read_roster_slot(&self, target: ReadTarget, index: u32) -> ValueSlot", provider)
        self.assertIn("pub fn read_roster_slot(&self, target: &ReadTarget, source: &SourceSpec, index: u32) -> ValueSlot", provider)
        self.assertIn("SourceKind::RosterSlot", provider)
        oreo = (ROOT / "extensions/readmodel-oreo/src/lib.rs").read_text(encoding="utf-8")
        self.assertIn("fn read_roster_slot(&self, target: ReadTarget, index: u32) -> ValueSlot", oreo)
        self.assertIn("entity.passenger_role()", oreo)
        self.assertIn("role.occupants().ids().get(slot - cargo_len)", oreo)
        self.assertIn("Some(id) if id != 0 => ValueSlot::u64(id)", oreo)
        self.assertIn("Some(_) | None => ValueSlot::gone()", oreo)


def _cs_block(text: str, header: str) -> str:
    """Returns the brace-delimited body starting at the first `header`."""
    start = text.index(header)
    open_brace = text.index("{", start + len(header) - 1)
    depth = 0
    for index in range(open_brace, len(text)):
        if text[index] == "{":
            depth += 1
        elif text[index] == "}":
            depth -= 1
            if depth == 0:
                return text[open_brace + 1:index]
    raise AssertionError(f"unclosed C# block for {header!r}")


class HookCallbackArchitectureTests(unittest.TestCase):
    """Architecture guard for the five EventModel hooks migrated to Bindings.

    The generated Oreo.Extensions.Bindings.Events records/delegates/ids are the
    single source for callback payload and result fields. The generator decodes
    the raw ABI into those generated records and applies their results; legacy
    mod-facing *Call types are thin SDK adapters with no copied field layout.
    """

    HOOKS = (
        ("FrameEnd", 1, "FrameEndHookPayload", None, "FrameEndHookCallback"),
        ("ObjectCreated", 4, "ObjectCreatedHookPayload", None, "ObjectCreatedHookCallback"),
        ("TechnoUpdate", 6, "TechnoUpdateHookPayload", None, "TechnoUpdateHookCallback"),
        (
            "TechnoReceiveDamage", 16, "TechnoReceiveDamageHookPayload", "TechnoReceiveDamageHookResult",
            "TechnoReceiveDamageHookCallback",
        ),
        ("TakeDamage", 17, "TakeDamageHookPayload", "TakeDamageHookResult", "TakeDamageHookCallback"),
    )
    PAYLOAD_FIELDS = {
        "FrameEndHookPayload": [],
        "ObjectCreatedHookPayload": [("ObjectId", "Subject"), ("uint", "Category"), ("HouseId", "Owner")],
        "TechnoUpdateHookPayload": [("ObjectId", "Subject")],
        "TechnoReceiveDamageHookPayload": [
            ("ObjectId", "Subject"), ("ObjectId", "Attacker"), ("WarheadRef", "Warhead"), ("long", "Damage"),
            ("int", "Distance"), ("bool", "IgnoreDefenses"), ("bool", "PreventPassengerEscape"),
            ("HouseId", "AttackingHouse"),
        ],
        "TakeDamageHookPayload": [
            ("ObjectId", "Subject"), ("ObjectId", "Attacker"), ("WarheadRef", "Warhead"), ("long", "Damage"),
        ],
    }
    RESULT_FIELDS = [("long", "Damage"), ("bool", "Handled"), ("bool", "HasResult")]
    LEGACY_CALLS = ("TechnoUpdateCall", "ObjectCreatedCall", "TechnoReceiveDamageCall", "TakeDamageCall")
    LEGACY_CALL_FIELDS = {
        "TechnoReceiveDamageCall": [
            ("ulong", "Subject"), ("ulong", "Attacker"), ("ulong", "Warhead"), ("long", "Damage"),
            ("int", "Distance"), ("bool", "IgnoreDefenses"), ("bool", "PreventPassengerEscape"),
            ("ulong", "AttackingHouse"), ("bool", "Handled"),
        ],
        "TakeDamageCall": [
            ("ulong", "Subject"), ("ulong", "Attacker"), ("ulong", "Warhead"), ("long", "Damage"), ("bool", "Handled"),
        ],
        "TechnoUpdateCall": [("ulong", "Subject")],
        "ObjectCreatedCall": [("ulong", "Subject"), ("uint", "Category"), ("ulong", "Owner")],
    }

    def test_generated_hook_bindings_are_single_source_for_payload_result_ids_and_callbacks(self) -> None:
        outputs = gen.generate_outputs(PROD_MODEL_DIR)
        hooks = outputs[OP_HOOKS]
        self.assertIn("public static class HookIds", hooks)
        for name, hook_id, payload, result, callback in self.HOOKS:
            self.assertIn(f"public const uint {name} = {hook_id}u;", hooks)
            self.assertIn(f"public sealed record {payload}(", hooks)
            if self.PAYLOAD_FIELDS[payload]:
                payload_body = _cs_block(hooks, f"public sealed record {payload}(")
                props = re.findall(r"public\s+([\w<>.?]+)\s+(\w+)\s*\{\s*get;\s*set;\s*\}", payload_body)
                self.assertEqual(props, self.PAYLOAD_FIELDS[payload], payload)
                self.assertIn(f"public {payload}() : this(", payload_body)
            else:
                self.assertIn(f"public sealed record {payload}();", hooks)
            if result is not None:
                self.assertIn(f"public sealed record {result}(", hooks)
                result_body = _cs_block(hooks, f"public sealed record {result}(")
                props = re.findall(r"public\s+([\w<>.?]+)\s+(\w+)\s*\{\s*get;\s*set;\s*\}", result_body)
                self.assertEqual(props, self.RESULT_FIELDS, result)
                self.assertIn(f"public {result}() : this(", result_body)
                self.assertIn(f"public delegate void {callback}({payload} payload, {result} result);", hooks)
            else:
                self.assertIn(f"public delegate void {callback}({payload} payload);", hooks)

    def test_generator_decodes_generated_payloads_and_applies_generated_results(self) -> None:
        source = (ROOT / "extensions/src/Oreo.Extensions.Generators/OreoExtensionGenerator.cs").read_text(encoding="utf-8")
        for name, _, payload, result, _ in self.HOOKS:
            self.assertIn(f"case HookIds.{name}:", source)
            self.assertNotIn(f"case OreoAbi.Hook{name}:", source)
        for legacy in self.LEGACY_CALLS:
            self.assertNotIn(legacy, source, f"generator still hand-binds legacy {legacy}")
        for legacy in self.LEGACY_CALLS:
            self.assertNotIn(legacy, source, f"generator must not construct legacy {legacy}")
        for constructor in (
            "new FrameEndHookPayload()",
            "new ObjectCreatedHookPayload(new ObjectId(p.Subject), p.Category, new HouseId(p.Owner))",
            "new TechnoUpdateHookPayload(new ObjectId(p.Subject))",
            "new TechnoReceiveDamageHookPayload(",
            "new TakeDamageHookPayload(",
        ):
            self.assertIn(constructor, source)
        for callback in (
            "b.OnFrameEnd(payload); b.OnFrame(frame);",
            "b.OnObjectCreated(payload);",
            "b.OnTechnoUpdate(payload);",
            "b.OnTechnoReceiveDamage(payload, result);",
            "b.OnTakeDamage(payload, result);",
        ):
            self.assertIn(callback, source)
        self.assertIn("using Oreo.Extensions.Bindings.Events;", source)
        self.assertIn("using Oreo.Extensions.Bindings;", source)
        # Result application is explicit managed/semantic translation, not a copied wire layout.
        self.assertIn("handledEver |= result.Handled || result.HasResult", source)
        self.assertIn("native->Handled = 1;", source)

    def test_legacy_call_types_are_frozen_raw_abi_with_one_bounded_generated_bridge(self) -> None:
        sdk_dir = ROOT / "extensions/src/Oreo.Extensions.Sdk"
        sdk_sources = {path.name: path.read_text(encoding="utf-8") for path in sdk_dir.glob("*.cs")}
        self.assertIn("LegacyHookBridge.cs", sdk_sources)
        bridge = sdk_sources["LegacyHookBridge.cs"]
        component = sdk_sources["Component.cs"]
        # The frozen managed *Call DTOs stay only in the generated Raw ABI
        # assembly; handwritten SDK/generator code must not redeclare their
        # field layouts or add another copy.
        all_sources = dict(sdk_sources)
        all_sources["Oreo.Extensions.Generators/OreoExtensionGenerator.cs"] = (
            ROOT / "extensions/src/Oreo.Extensions.Generators/OreoExtensionGenerator.cs"
        ).read_text(encoding="utf-8")
        for call_name in self.LEGACY_CALL_FIELDS:
            declarations = [
                name for name, text in all_sources.items()
                if re.search(rf"\b(?:public|internal|private)\s+(?:readonly\s+)?(?:struct|class|record)\s+{call_name}\b", text)
            ]
            self.assertEqual(declarations, [], f"{call_name} must not be redeclared outside frozen Raw ABI")

        # One internal bridge translates generated records to/from the frozen
        # legacy Raw call fields; it exposes no public DTO surface.
        self.assertIn("internal static class LegacyHookBridge", bridge)
        self.assertNotRegex(bridge, r"\bpublic\s+(?:static\s+|sealed\s+)?(?:class|struct|record)\s+")
        self.assertNotRegex(bridge, r"\bpublic\s+[\w<>.?]+\s+\w+\s*;", "bridge must not declare field layouts")
        for payload_name in ("TechnoReceiveDamageHookPayload", "TakeDamageHookPayload", "TechnoUpdateHookPayload", "ObjectCreatedHookPayload"):
            self.assertIn(payload_name, bridge)
        for result_name in ("TechnoReceiveDamageHookResult", "TakeDamageHookResult"):
            self.assertIn(result_name, bridge)
        for call_name in self.LEGACY_CALL_FIELDS:
            self.assertIn(call_name, bridge)
        # Every generated payload field is translated through the bridge (with
        # Damage carried by the generated result for decision hooks).
        for payload_name in ("TechnoReceiveDamageHookPayload", "TakeDamageHookPayload", "TechnoUpdateHookPayload", "ObjectCreatedHookPayload"):
            for _, field in self.PAYLOAD_FIELDS[payload_name]:
                if payload_name in ("TechnoReceiveDamageHookPayload", "TakeDamageHookPayload") and field == "Damage":
                    continue
                self.assertIn(f"payload.{field}", bridge, f"bridge misses {payload_name}.{field}")
        for field in ("Damage", "Handled"):
            self.assertIn(f"result.{field}", bridge, f"bridge misses result.{field}")
        self.assertIn("LegacyHookBridge.ApplyLegacy", component)

        # Existing component override signatures stay usable, and the canonical
        # generated-record callbacks bridge to them.
        self.assertIn("public virtual void OnFrame(long frame) { }", component)
        for signature in (
            "public virtual void OnFrameEnd(FrameEndHookPayload payload) { }",
            "public virtual void OnTechnoReceiveDamage(TechnoReceiveDamageHookPayload payload, TechnoReceiveDamageHookResult result)",
            "public virtual void OnTakeDamage(TakeDamageHookPayload payload, TakeDamageHookResult result)",
            "public virtual void OnTechnoUpdate(TechnoUpdateHookPayload payload)",
            "public virtual void OnObjectCreated(ObjectCreatedHookPayload payload)",
            "public virtual void OnTechnoReceiveDamage(ref TechnoReceiveDamageCall call) { }",
            "public virtual void OnTakeDamage(ref TakeDamageCall call) { }",
            "public virtual void OnTechnoUpdate(ref TechnoUpdateCall call) { }",
            "public virtual void OnObjectCreated(ref ObjectCreatedCall call) { }",
        ):
            self.assertIn(signature, component, signature)

    def test_raw_abi_schema_remains_frozen_with_wire_and_managed_call_structs(self) -> None:
        abi = (ROOT / "extensions/src/Oreo.Extensions.Sdk.Raw/Raw/Abi.g.cs").read_text(encoding="utf-8")
        schema = json.loads((ROOT / "specs/abi/native-abi.v1.json").read_text(encoding="utf-8"))
        for call_name, expected_fields in self.LEGACY_CALL_FIELDS.items():
            self.assertIn(f"public struct {call_name}", abi)
            self.assertIn(call_name, schema["structs"])
            entry = schema["structs"][call_name]
            self.assertEqual(entry["layout"], "managed")
            self.assertEqual([(field["type"], field["name"]) for field in entry["fields"]], expected_fields, call_name)
            body = _cs_block(abi, f"public struct {call_name}")
            raw_fields = re.findall(r"\bpublic\s+([\w<>.?]+)\s+(\w+)\s*;", body)
            self.assertEqual(raw_fields, expected_fields, call_name)
        for wire in (
            "TechnoReceiveDamagePayload", "TechnoReceiveDamageResult", "TakeDamagePayload", "TakeDamageResult",
            "SubjectHookPayload", "ObjectCreatedPayload",
        ):
            self.assertIn(f"public struct {wire}", abi)
            self.assertIn(wire, schema["structs"])


class GenericHookDispatchArchitectureTests(unittest.TestCase):
    """Model-driven generic event runtime: pilots and Wave2 flat events are generated/table-driven.

    Wave1 pilots: HouseUpdate(12), TechnoFireAt(18), LogicUpdate(20), LogicLateUpdate(21).
    Wave2 object-relay batch: ObjectDestroyed(5), TechnoLateUpdate(7), TechnoPut(14),
    TechnoRemove(15), BulletDetonate(19).

    Typed payload/delegates live in the generated Bindings; typed virtual callbacks,
    legacy ref-call bridges, raw-byte decoders, callback invokers and generated
    object-extension relays are emitted by readmodel_gen into the generated SDK
    partial. OreoExtensionGenerator only forwards to OreoGeneratedHookEvents.Find;
    object relays receive a pristine raw re-decode after component callbacks, never
    component-mutated payload copies. The five older modeled hooks keep their
    existing handwritten dispatch; auto-script relay events (8..11, 13) and legacy
    decisions stay handwritten/untouched.
    """

    PILOTS = (
        # name, id, payload, wire, wire size, legacy call
        ("HouseUpdate", 12, "HouseUpdateHookPayload", "HouseHookPayload", 8, "HouseUpdateCall"),
        ("TechnoFireAt", 18, "TechnoFireAtHookPayload", "TechnoFireAtPayload", 24, "TechnoFireAtCall"),
        ("LogicUpdate", 20, "LogicUpdateHookPayload", "LogicFramePayload", 8, "LogicUpdateCall"),
        ("LogicLateUpdate", 21, "LogicLateUpdateHookPayload", "LogicFramePayload", 8, "LogicLateUpdateCall"),
    )
    WAVE2 = (
        # name, id, payload, wire, wire size, legacy call, object relay shape
        ("ObjectDestroyed", 5, "ObjectDestroyedHookPayload", "ObjectDestroyedPayload", 8, "ObjectDestroyedCall", "subject"),
        ("TechnoLateUpdate", 7, "TechnoLateUpdateHookPayload", "SubjectHookPayload", 8, "TechnoLateUpdateCall", "subjectFrame"),
        ("TechnoPut", 14, "TechnoPutHookPayload", "SubjectHookPayload", 8, "TechnoPutCall", "subject"),
        ("TechnoRemove", 15, "TechnoRemoveHookPayload", "SubjectHookPayload", 8, "TechnoRemoveCall", "subject"),
        ("BulletDetonate", 19, "BulletDetonateHookPayload", "BulletDetonatePayload", 24, "BulletDetonateCall", "subject"),
    )
    HANDWRITTEN_MODELED = ("FrameEnd", "ObjectCreated", "TechnoUpdate", "TechnoReceiveDamage", "TakeDamage")
    LEGACY_UNMODELED_ABI = (
        "HookScenarioStart", "HookScenarioEnd", "HookSuperWeaponLaunch", "HookProjectileFrame", "HookLaunch",
    )
    LEGACY_UNMODELED_LOOP_ENTRIES = (
        '("HookAnimUpdate", "AnimUpdateCall", "OnAnimUpdate")',
        '("HookAnimLateUpdate", "AnimLateUpdateCall", "OnAnimLateUpdate")',
        '("HookBulletUpdate", "BulletUpdateCall", "OnBulletUpdate")',
        '("HookBulletLateUpdate", "BulletLateUpdateCall", "OnBulletLateUpdate")',
    )

    def _generator_source(self) -> str:
        return (ROOT / "extensions/src/Oreo.Extensions.Generators/OreoExtensionGenerator.cs").read_text(encoding="utf-8")

    def _sdk_handwritten_sources(self) -> dict[str, str]:
        sdk_dir = ROOT / gen.SDK_RELDIR
        return {path.name: path.read_text(encoding="utf-8") for path in sdk_dir.glob("*.cs")}

    def test_generated_bindings_publish_pilot_ids_records_delegates_and_descriptors(self) -> None:
        outputs = gen.generate_outputs(PROD_MODEL_DIR)
        hooks = outputs[OP_HOOKS]
        expected_fields = {
            "HouseUpdate": [("HouseId", "House")],
            "TechnoFireAt": [("ObjectId", "Subject"), ("ObjectId", "Target"), ("int", "WeaponIndex")],
            "LogicUpdate": [("long", "Frame")],
            "LogicLateUpdate": [("long", "Frame")],
        }
        for name, hook_id, payload, _wire, _size, _legacy in self.PILOTS:
            self.assertIn(f"public const uint {name} = {hook_id}u;", hooks)
            self.assertIn(f"public sealed record {payload}(", hooks)
            payload_body = _cs_block(hooks, f"public sealed record {payload}(")
            props = re.findall(r"public\s+([\w<>.?]+)\s+(\w+)\s*\{\s*get;\s*set;\s*\}", payload_body)
            self.assertEqual(props, expected_fields[name], name)
            self.assertIn(f"public delegate void {name}HookCallback({payload} payload);", hooks)
            self.assertIn(f"new HookDescriptor({hook_id}u, \"{name}\", HookKind.Event, HookCategory.", hooks)
            self.assertNotIn(f"public sealed record {name}HookResult", hooks)

    def test_generated_sdk_table_decodes_raw_bytes_and_invokes_typed_callbacks(self) -> None:
        outputs = gen.generate_outputs(PROD_MODEL_DIR)
        sdk = outputs[SDK_HOOK_DISPATCH]
        self.assertTrue(sdk.startswith("// <auto-generated> DO NOT EDIT."))
        self.assertIn("public static class OreoGeneratedHookEvents", sdk)
        self.assertIn("public static IReadOnlyList<Binding> All => _all;", sdk)
        self.assertIn("public static Binding? Find(uint hookId)", sdk)
        table_entries = re.findall(r"new Binding\((HookIds\.\w+), (\d+), \"(\w+)\", \"(\w+)\", Decode(\w+), Invoke(\w+), (\w+)\),", sdk)
        expected_entries = [
            (f"HookIds.{name}", str(size), wire, payload, name, name, "null")
            for name, _id, payload, wire, size, _legacy in self.PILOTS
        ] + [
            (f"HookIds.{name}", str(size), wire, payload, name, name, f"ObjectRelay{name}")
            for name, _id, payload, wire, size, _legacy, _relay in self.WAVE2
        ]
        self.assertEqual(table_entries, expected_entries)
        self.assertIn("public delegate void ObjectRelayInvoker(object payload, OreoObjectPackHost host, ExtensionContext context);", sdk)
        self.assertIn("public ObjectRelayInvoker? ObjectRelay { get; }", sdk)
        decode_expectations = {
            "HouseUpdate": [
                "ulong rawHouse = BinaryPrimitives.ReadUInt64LittleEndian(raw.Slice(0, 8));",
                "return new HouseUpdateHookPayload(new HouseId(rawHouse));",
            ],
            "TechnoFireAt": [
                "ulong rawSubject = BinaryPrimitives.ReadUInt64LittleEndian(raw.Slice(0, 8));",
                "ulong rawTarget = BinaryPrimitives.ReadUInt64LittleEndian(raw.Slice(8, 8));",
                "int rawWeaponIndex = BinaryPrimitives.ReadInt32LittleEndian(raw.Slice(16, 4));",
                "return new TechnoFireAtHookPayload(new ObjectId(rawSubject), new ObjectId(rawTarget), rawWeaponIndex);",
            ],
            "LogicUpdate": [
                "long rawFrame = BinaryPrimitives.ReadInt64LittleEndian(raw.Slice(0, 8));",
                "return new LogicUpdateHookPayload(rawFrame);",
            ],
            "LogicLateUpdate": [
                "long rawFrame = BinaryPrimitives.ReadInt64LittleEndian(raw.Slice(0, 8));",
                "return new LogicLateUpdateHookPayload(rawFrame);",
            ],
            "ObjectDestroyed": [
                "ulong rawSubject = BinaryPrimitives.ReadUInt64LittleEndian(raw.Slice(0, 8));",
                "return new ObjectDestroyedHookPayload(new ObjectId(rawSubject));",
            ],
            "TechnoLateUpdate": [
                "ulong rawSubject = BinaryPrimitives.ReadUInt64LittleEndian(raw.Slice(0, 8));",
                "return new TechnoLateUpdateHookPayload(new ObjectId(rawSubject));",
            ],
            "TechnoPut": [
                "ulong rawSubject = BinaryPrimitives.ReadUInt64LittleEndian(raw.Slice(0, 8));",
                "return new TechnoPutHookPayload(new ObjectId(rawSubject));",
            ],
            "TechnoRemove": [
                "ulong rawSubject = BinaryPrimitives.ReadUInt64LittleEndian(raw.Slice(0, 8));",
                "return new TechnoRemoveHookPayload(new ObjectId(rawSubject));",
            ],
            "BulletDetonate": [
                "ulong rawSubject = BinaryPrimitives.ReadUInt64LittleEndian(raw.Slice(0, 8));",
                "ulong rawCell = BinaryPrimitives.ReadUInt64LittleEndian(raw.Slice(8, 8));",
                "ulong rawWarhead = BinaryPrimitives.ReadUInt64LittleEndian(raw.Slice(16, 8));",
                "return new BulletDetonateHookPayload(new ObjectId(rawSubject), new CellRef(rawCell), new WarheadRef(rawWarhead));",
            ],
        }
        bridge_expectations = {
            "HouseUpdate": [
                "var legacy = new HouseUpdateCall { House = payload.House.Value };",
                "payload.House = new HouseId(legacy.House);",
            ],
            "TechnoFireAt": [
                "var legacy = new TechnoFireAtCall { Subject = payload.Subject.Value, Target = payload.Target.Value, WeaponIndex = payload.WeaponIndex };",
                "payload.Subject = new ObjectId(legacy.Subject);",
                "payload.Target = new ObjectId(legacy.Target);",
                "payload.WeaponIndex = legacy.WeaponIndex;",
            ],
            "LogicUpdate": [
                "var legacy = new LogicUpdateCall { Frame = payload.Frame };",
                "payload.Frame = legacy.Frame;",
            ],
            "LogicLateUpdate": [
                "var legacy = new LogicLateUpdateCall { Frame = payload.Frame };",
                "payload.Frame = legacy.Frame;",
            ],
            "ObjectDestroyed": [
                "var legacy = new ObjectDestroyedCall { Subject = payload.Subject.Value };",
                "payload.Subject = new ObjectId(legacy.Subject);",
            ],
            "TechnoLateUpdate": [
                "var legacy = new TechnoLateUpdateCall { Subject = payload.Subject.Value };",
                "payload.Subject = new ObjectId(legacy.Subject);",
            ],
            "TechnoPut": [
                "var legacy = new TechnoPutCall { Subject = payload.Subject.Value };",
                "payload.Subject = new ObjectId(legacy.Subject);",
            ],
            "TechnoRemove": [
                "var legacy = new TechnoRemoveCall { Subject = payload.Subject.Value };",
                "payload.Subject = new ObjectId(legacy.Subject);",
            ],
            "BulletDetonate": [
                "var legacy = new BulletDetonateCall { Subject = payload.Subject.Value, Cell = payload.Cell.Value, Warhead = payload.Warhead.Value };",
                "payload.Subject = new ObjectId(legacy.Subject);",
                "payload.Cell = new CellRef(legacy.Cell);",
                "payload.Warhead = new WarheadRef(legacy.Warhead);",
            ],
        }
        for name, _id, payload, _wire, _size, legacy in self.PILOTS:
            self.assertIn(f"public virtual void On{name}({payload} payload)", sdk)
            self.assertIn(f"public virtual void On{name}(ref {legacy} call) {{ }}", sdk)
            self.assertIn(f"On{name}(ref legacy);", sdk)
            self.assertIn(f"component.On{name}(({payload})payload);", sdk)
            self.assertIn(f"private static object Decode{name}(ReadOnlySpan<byte> raw)", sdk)
            self.assertIn(f"private static void Invoke{name}(OreoExtensionBase component, object payload)", sdk)
            for snippet in decode_expectations[name] + bridge_expectations[name]:
                self.assertIn(snippet, sdk, f"{name}: {snippet}")
        for name, _id, payload, _wire, _size, legacy, relay_shape in self.WAVE2:
            self.assertIn(f"public virtual void On{name}({payload} payload)", sdk)
            self.assertIn(f"public virtual void On{name}(ref {legacy} call) {{ }}", sdk)
            self.assertIn(f"On{name}(ref legacy);", sdk)
            self.assertIn(f"component.On{name}(({payload})payload);", sdk)
            self.assertIn(f"private static object Decode{name}(ReadOnlySpan<byte> raw)", sdk)
            self.assertIn(f"private static void Invoke{name}(OreoExtensionBase component, object payload)", sdk)
            self.assertIn(f"private static void ObjectRelay{name}(object payload, OreoObjectPackHost host, ExtensionContext context)", sdk)
            relay_call = f"host.On{name}(p.Subject.Value, context.Frame, context);" if relay_shape == "subjectFrame" else f"host.On{name}(p.Subject.Value, context);"
            self.assertIn(relay_call, sdk, f"{name} relay call")
            for snippet in decode_expectations[name] + bridge_expectations[name]:
                self.assertIn(snippet, sdk, f"{name}: {snippet}")
        # Wave2 relays never receive Cell/Warhead; only the pristine raw subject is forwarded, matching the old handwritten calls.
        self.assertIn("host.OnBulletDetonate(p.Subject.Value, context);", sdk)
        self.assertNotIn("host.OnBulletDetonate(p.Subject.Value, p.Cell.Value", sdk)
        # The generated generic bridge mirrors payload mutations back, exactly like
        # the existing handwritten LegacyHookBridge pattern for the modeled hooks.
        self.assertIn("OnHouseUpdate(ref legacy);\n        payload.House = new HouseId(legacy.House);", sdk)

    def test_generator_uses_one_generic_table_branch_and_no_pilot_handwritten_arms(self) -> None:
        source = self._generator_source()
        for pilot_token in (
            "HookHouseUpdate", "HookTechnoFireAt", "HookLogicUpdate", "HookLogicLateUpdate",
            "HouseUpdateCall", "TechnoFireAtCall", "LogicUpdateCall", "LogicLateUpdateCall",
            "HouseUpdateHookPayload", "TechnoFireAtHookPayload", "LogicUpdateHookPayload", "LogicLateUpdateHookPayload",
            "HouseHookPayload", "TechnoFireAtPayload", "LogicFramePayload",
            "OnHouseUpdate", "OnTechnoFireAt", "OnLogicUpdate", "OnLogicLateUpdate",
            "HouseUpdate", "TechnoFireAt", "LogicUpdate", "LogicLateUpdate",
        ):
            self.assertNotIn(pilot_token, source, f"handwritten pilot token {pilot_token!r} leaked into OreoExtensionGenerator.cs")
        for wave2_token in (
            "HookObjectDestroyed", "HookTechnoLateUpdate", "HookTechnoPut", "HookTechnoRemove", "HookBulletDetonate",
            "ObjectDestroyedCall", "TechnoLateUpdateCall", "TechnoPutCall", "TechnoRemoveCall", "BulletDetonateCall",
            "ObjectDestroyedHookPayload", "TechnoLateUpdateHookPayload", "TechnoPutHookPayload", "TechnoRemoveHookPayload", "BulletDetonateHookPayload",
            "ObjectDestroyedPayload", "BulletDetonatePayload",
            "OnObjectDestroyed", "OnTechnoLateUpdate", "OnTechnoPut", "OnTechnoRemove", "OnBulletDetonate",
            "ObjectDestroyed", "TechnoLateUpdate", "TechnoPut", "TechnoRemove", "BulletDetonate",
        ):
            self.assertNotIn(wave2_token, source, f"handwritten Wave2 token {wave2_token!r} leaked into OreoExtensionGenerator.cs")
        self.assertEqual(source.count("OreoGeneratedHookEvents.Find(call->HookId)"), 1)
        # One payload decode for component callbacks plus one pristine raw re-decode inside the generated object relay.
        self.assertEqual(source.count("__generatedEvent.Decode("), 2)
        self.assertEqual(source.count("__generatedEvent.Invoke(b, __generatedPayload)"), 1)
        self.assertEqual(source.count("__generatedEvent.ObjectRelay != null"), 1)
        self.assertEqual(source.count("__generatedEvent.ObjectRelay(__relayPayload, _objectHost!, _objectCtx!)"), 1)
        self.assertEqual(source.count("var __relayPayload = __generatedEvent.Decode(new ReadOnlySpan<byte>(call->Payload, __generatedEvent.PayloadSize));"), 1)
        self.assertIn("global::Oreo.Extensions.OreoGeneratedHookEvents.Find(call->HookId)", source)
        self.assertIn("call->PayloadSize < (uint)__generatedEvent.PayloadSize", source)
        # Existing five modeled hooks and legacy unmodeled handlers stay exactly as handwritten as before.
        for name in self.HANDWRITTEN_MODELED:
            self.assertIn(f"case HookIds.{name}:", source)
        for abi in self.LEGACY_UNMODELED_ABI:
            self.assertIn(f"case OreoAbi.{abi}:", source)
        for entry in self.LEGACY_UNMODELED_LOOP_ENTRIES:
            self.assertIn(entry, source)

    def test_sdk_has_no_handwritten_pilot_callback_structs_or_maps(self) -> None:
        sdk_sources = self._sdk_handwritten_sources()
        component = sdk_sources["Component.cs"]
        self.assertIn("public abstract partial class OreoExtensionBase", component)
        tokens = (
            "HouseUpdateHookPayload", "TechnoFireAtHookPayload", "LogicUpdateHookPayload", "LogicLateUpdateHookPayload",
            "OnHouseUpdate", "OnTechnoFireAt", "OnLogicUpdate", "OnLogicLateUpdate",
            "HouseUpdateCall", "TechnoFireAtCall", "LogicUpdateCall", "LogicLateUpdateCall",
            "HouseUpdate", "TechnoFireAt", "LogicUpdate", "LogicLateUpdate",
            "OreoGeneratedHookEvents",
        )
        for filename, text in sdk_sources.items():
            for token in tokens:
                self.assertNotIn(token, text, f"handwritten SDK source {filename} contains pilot token {token!r}")
        # Wave2 callbacks/bridges are generated too. ObjectExtension.cs legitimately
        # owns the object-extension relay methods with matching On* names, so only
        # Component.cs is checked for the typed/legacy callback overloads themselves;
        # payload/legacy *Call declarations and bridge invocations must be absent from
        # every handwritten SDK source.
        wave2_global_tokens = (
            "ObjectDestroyedHookPayload", "TechnoLateUpdateHookPayload", "TechnoPutHookPayload", "TechnoRemoveHookPayload", "BulletDetonateHookPayload",
            "ObjectDestroyedCall", "TechnoLateUpdateCall", "TechnoPutCall", "TechnoRemoveCall", "BulletDetonateCall",
            "OreoGeneratedHookEvents",
        )
        wave2_component_tokens = (
            "OnObjectDestroyed(", "OnTechnoLateUpdate(", "OnTechnoPut(", "OnTechnoRemove(", "OnBulletDetonate(",
        )
        for filename, text in sdk_sources.items():
            for token in wave2_global_tokens:
                self.assertNotIn(token, text, f"handwritten SDK source {filename} contains Wave2 token {token!r}")
            for token in ("OnObjectDestroyed(ref ", "OnTechnoLateUpdate(ref ", "OnTechnoPut(ref ", "OnTechnoRemove(ref ", "OnBulletDetonate(ref "):
                self.assertNotIn(token, text, f"handwritten SDK source {filename} declares legacy Wave2 callback {token!r}")
        for token in wave2_component_tokens:
            self.assertNotIn(token, component, f"handwritten Component.cs contains Wave2 callback {token!r}")
        # Only the generated SDK partial owns pilot typed/legacy callbacks and the table.
        outputs = gen.generate_outputs(PROD_MODEL_DIR)
        sdk = outputs[SDK_HOOK_DISPATCH]
        for name, _id, payload, _wire, _size, legacy in self.PILOTS:
            self.assertIn(f"public virtual void On{name}({payload} payload)", sdk)
            self.assertIn(f"public virtual void On{name}(ref {legacy} call)", sdk)
        for name, _id, payload, _wire, _size, legacy, _relay in self.WAVE2:
            self.assertIn(f"public virtual void On{name}({payload} payload)", sdk)
            self.assertIn(f"public virtual void On{name}(ref {legacy} call)", sdk)

    def test_pilot_declarations_require_explicit_generic_wire_binding(self) -> None:
        outputs = gen.generate_outputs(PROD_MODEL_DIR)
        schema = json.loads(outputs[OPERATION_SCHEMA])
        hooks = {hook["name"]: hook for hook in schema["hooks"]}
        for name, hook_id, payload, wire, _size, legacy in self.PILOTS:
            self.assertEqual((hooks[name]["id"], hooks[name]["kind"], hooks[name]["dispatch"]), (hook_id, "Event", "generic"))
            self.assertEqual((hooks[name]["wire_struct"], hooks[name]["legacy_call"]), (wire, legacy))
            self.assertTrue(all(w["conversion"] in ("direct", "newtype") for w in hooks[name]["wire_fields"]))
        self.assertEqual(hooks["HouseUpdate"]["wire_fields"], [
            {"name": "house", "field": "House", "wire_type": "ulong", "offset": 0, "csharp_type": "HouseId", "conversion": "newtype"},
        ])
        self.assertEqual(hooks["LogicLateUpdate"]["wire_fields"], [
            {"name": "frame", "field": "Frame", "wire_type": "long", "offset": 0, "csharp_type": "long", "conversion": "direct"},
        ])

    def test_wave2_declarations_require_explicit_generic_wire_legacy_and_object_relay(self) -> None:
        outputs = gen.generate_outputs(PROD_MODEL_DIR)
        schema = json.loads(outputs[OPERATION_SCHEMA])
        hooks = {hook["name"]: hook for hook in schema["hooks"]}
        for name, hook_id, payload, wire, _size, legacy, relay_shape in self.WAVE2:
            self.assertEqual(
                (hooks[name]["id"], hooks[name]["kind"], hooks[name]["dispatch"], hooks[name]["wire_struct"], hooks[name]["legacy_call"], hooks[name]["object_relay"]),
                (hook_id, "Event", "generic", wire, legacy, relay_shape), name,
            )
            self.assertEqual(hooks[name]["payload"][0]["csharp_type"], "ObjectId", name)
            self.assertEqual(hooks[name]["wire_fields"][0]["wire_type"], "ulong", name)
            self.assertEqual(hooks[name]["wire_fields"][0]["offset"], 0, name)
        # Only the object-relay batch carries relay metadata; older pilots have none.
        for name, *_rest in self.PILOTS:
            self.assertEqual(hooks[name]["object_relay"], "", name)
        self.assertEqual(hooks["BulletDetonate"]["wire_fields"], [
            {"name": "subject", "field": "Subject", "wire_type": "ulong", "offset": 0, "csharp_type": "ObjectId", "conversion": "newtype"},
            {"name": "cell", "field": "Cell", "wire_type": "ulong", "offset": 8, "csharp_type": "CellRef", "conversion": "newtype"},
            {"name": "warhead", "field": "Warhead", "wire_type": "ulong", "offset": 16, "csharp_type": "WarheadRef", "conversion": "newtype"},
        ])
        # Auto-script relay events 8..11/13 and decisions 22/23 stay off the generated generic runtime.
        for handwritten_name in ("AnimUpdate", "AnimLateUpdate", "BulletUpdate", "BulletLateUpdate", "SuperWeaponLaunch", "ProjectileFrame", "Launch"):
            self.assertNotIn(handwritten_name, hooks)

    def _load_modified_hooks(self, old: str, new: str, count: int = 1) -> None:
        with tempfile.TemporaryDirectory(prefix="generic-hook-invalid-") as td:
            src = Path(td) / "src"
            shutil.copytree(PROD_MODEL_DIR / "operation_model", src / "operation_model")
            hooks_rs = src / "operation_model" / "hooks.rs"
            text = hooks_rs.read_text(encoding="utf-8")
            self.assertEqual(text.count(old), count, old)
            hooks_rs.write_text(text.replace(old, new), encoding="utf-8")
            read_newtypes = {nt.name: nt for nt in gen.load_model(PROD_MODEL_DIR).newtypes}
            with self.assertRaises(gen.GeneratorError) as caught:
                gen.load_operation_model(src, read_newtypes)
            self.error = str(caught.exception)

    def test_generic_hook_binding_negatives_fail_closed(self) -> None:
        cases = [
            ("/// @wire HouseHookPayload\n", "", "requires '@wire <raw ABI payload struct>'"),
            ("/// @dispatch generic\n/// @wire HouseHookPayload", "/// @dispatch bogus\n/// @wire HouseHookPayload", "unknown '@dispatch' value 'bogus'"),
            ("/// @wire HouseHookPayload\n/// @legacy HouseUpdateCall", "/// @wire NoSuchRawPayload\n/// @legacy HouseUpdateCall", "struct 'NoSuchRawPayload' is not declared"),
            ("/// @wire HouseHookPayload\n/// @legacy HouseUpdateCall", "/// @wire TechnoFireAtPayload\n/// @legacy HouseUpdateCall", "has no public 'House' field in raw wire struct 'TechnoFireAtPayload'"),
            ("/// @wire HouseHookPayload\n/// @legacy HouseUpdateCall", "/// @wire HouseHookPayload\n/// @legacy LogicUpdateCall", "legacy call struct 'LogicUpdateCall' public fields"),
            ("    pub house: HouseId,", "    pub house: i64,", "payload field 'house' C# type 'long' is not wire-compatible with raw 'ulong'"),
            ("    pub weapon_index: i32,", "    pub weapon_index: i64,", "payload field 'weapon_index' C# type 'long' is not wire-compatible with raw 'int'"),
            ("/// @kind Event\n/// @category House", "/// @kind Decision\n/// @category House", "'@dispatch generic' supports observational Event hooks only"),
            ("/// @kind Event\n/// @category Global\n/// Payload for the FrameEnd", "/// @kind Event\n/// @category Global\n/// @wire HouseHookPayload\n/// Payload for the FrameEnd", "'@wire'/'@legacy'/'@objectRelay' bindings require '@dispatch generic'"),
            ("/// @objectRelay subject\n/// Payload for the ObjectDestroyed", "/// @objectRelay bogus\n/// Payload for the ObjectDestroyed", "unknown '@objectRelay' value 'bogus'"),
            ("/// @hook HOOK_LOGIC_UPDATE LogicUpdate\n/// @kind Event\n/// @category Global\n/// @dispatch generic\n/// @wire LogicFramePayload\n/// @legacy LogicUpdateCall", "/// @hook HOOK_LOGIC_UPDATE LogicUpdate\n/// @kind Event\n/// @category Global\n/// @dispatch generic\n/// @wire LogicFramePayload\n/// @legacy LogicUpdateCall\n/// @objectRelay subject", "'@objectRelay subject' requires a flat 'subject' payload field backed by a raw ulong"),
        ]
        for old, new, expected in cases:
            with self.subTest(expected=expected):
                self._load_modified_hooks(old, new)
                self.assertIn(expected, self.error)

    def test_sdk_generated_stale_files_are_reported_and_pruned(self) -> None:
        outputs = gen.generate_outputs(PROD_MODEL_DIR)
        with tempfile.TemporaryDirectory(prefix="sdk-generated-prune-") as td:
            out = Path(td)
            written, removed = gen.write_outputs(outputs, out)
            self.assertEqual(removed, [])
            self.assertIn(SDK_HOOK_DISPATCH, written)
            stale = out / gen.SDK_GENERATED_RELDIR / "Events" / "Stale.g.cs"
            stale.write_text("// stale\n", encoding="utf-8")
            self.assertEqual(gen.check_outputs(outputs, out), [f"extra generated file: {gen.SDK_GENERATED_RELDIR}/Events/Stale.g.cs"])
            _, removed = gen.write_outputs(outputs, out)
            self.assertEqual(removed, [f"{gen.SDK_GENERATED_RELDIR}/Events/Stale.g.cs"])
            self.assertFalse(stale.exists())
            self.assertEqual(gen.check_outputs(outputs, out), [])


class ReadModelProviderLifecycleGuardTests(unittest.TestCase):
    """Round 86 single read-model provider + lifecycle architecture guard.

    There is one process-wide router installed into the generated
    ReadModelRuntime.Port once. Context construction only registers a lease
    (never replaces the port), generated hook dispatch and user lifecycle
    callbacks run inside an ambient runtime scope, and generated shutdown
    releases each context's lease before nulling context fields / the host.
    """

    SDK_DIR = ROOT / "extensions/src/Oreo.Extensions.Sdk"
    GENERATOR = ROOT / "extensions/src/Oreo.Extensions.Generators/OreoExtensionGenerator.cs"

    def _sdk_texts(self) -> dict[str, str]:
        return {
            path.name: path.read_text(encoding="utf-8")
            for path in self.SDK_DIR.glob("*.cs")
        }

    def test_sdk_installs_one_batch_router_once_and_never_routes_legacy_port(self) -> None:
        texts = self._sdk_texts()
        all_sdk = "\n".join(texts.values())
        bridge = texts["HostReadModelBridge.cs"]
        router = texts["HostReadModelRouter.cs"]
        live_port = texts["HostReadModelBatchPort.cs"]
        # No legacy per-field host provider or raw Get route remains in the SDK.
        self.assertNotIn("HostReadModelPort", all_sdk)
        self.assertNotIn("HostGetRawProperty", all_sdk)
        self.assertNotIn("ReadModelRuntime.Port", all_sdk)
        self.assertNotIn("IReadModelPort", all_sdk)
        # Exactly one assignment to the generated live slot: the batch router install.
        assignments = re.findall(r"ReadModelBatchRuntime\.BatchPort\s*=\s*([^;]+);", all_sdk)
        self.assertEqual(assignments, ["HostReadModelRouter.Instance"])
        self.assertEqual(len(re.findall(r"ReadModelBatchRuntime\.BatchPort\s*=", bridge)), 1)
        self.assertIn("static HostReadModelBridge()", texts["HostReadModelBridge.cs"])
        self.assertIn("ReadModelBatchRuntime.BatchPort = HostReadModelRouter.Instance;", bridge)
        # One shared live batch port per runtime entry, constructed only by the router.
        self.assertEqual(len(re.findall(r"new\s+HostBatchReadModelPort\s*\(", all_sdk)), 1)
        self.assertIn("new HostBatchReadModelPort(context)", router)
        self.assertIn("internal sealed class HostReadModelRouter : IBatchReadModelPort", router)
        self.assertNotIn("new HostBatchReadModelPort", bridge)
        # Binding registers with the installed router rather than writing the port.
        self.assertIn("HostReadModelRouter.Instance.Register(context);", texts["HostReadModelBridge.cs"])
        self.assertIn("HostReadModelRouter.Instance.Release(context);", texts["HostReadModelBridge.cs"])
        # Ambient scope is a thread-static stack and the router resolves scope before the snapshot.
        self.assertIn("[ThreadStatic]", router)
        self.assertIn("private HostBatchReadModelPort? Resolve()", router)
        resolve = _cs_block(router, "private HostBatchReadModelPort? Resolve()")
        self.assertLess(resolve.index("ReadModelBridgeScope.CurrentFrame"), resolve.index("_activeSnapshot"))
        self.assertIn("ReadBatchResult.FromStatus(ReadStatus.HostUnavailable)", router)
        self.assertIn("snapshot.Length == 1", resolve)
        # Router is the only class that calls the live port; the port is pure wire
        # forwarding/guard logic with generic numeric descriptors only.
        self.assertIn("internal sealed class HostBatchReadModelPort : IBatchReadModelPort", live_port)
        self.assertIn("public void ReadBatch(ReadOnlySpan<ReadSlotRequest> requests, Span<ReadBatchResult> results)", live_port)
        self.assertIn("_context.TryReadModelBatch(requests, results);", live_port)
        self.assertIn("OreoHostApi* host = _host;", live_port)
        self.assertIn("host->StructSize < (uint)sizeof(OreoHostApi)", live_port)
        self.assertIn("(host->Capabilities & OreoHostCapabilities.ReadModelV1) == 0", live_port)
        self.assertIn("host->ReadModel == null", live_port)
        self.assertIn("host->ReadModel(host->Ctx, requestPtr, (uint)count, resultPtr, (uint)count)", live_port)
        self.assertIn("ReadBatchResult.FromWire(raw.Status, raw.Kind, raw.Payload)", live_port)
        self.assertIn("Fill(results, ReadStatus.HostUnavailable)", live_port)
        for forbidden in ("ReadRosterSlot", "ReadReaderProperty", "ReadTypeField", "OreoProperty.", "HostGetRawProperty", "TryReadIniValue"):
            self.assertNotIn(forbidden, live_port)

    def test_generated_runtime_scopes_dispatch_lifecycle_and_releases_before_nulling(self) -> None:
        source = self.GENERATOR.read_text(encoding="utf-8")
        self.assertIn('const string ReadModelScopeEnter = "global::Oreo.Extensions.ReadModelBridgeScope.Enter";', source)
        self.assertIn('const string ReadModelRelease = "global::Oreo.Extensions.ReadModelBridge.Release";', source)
        self.assertIn('var readModelScopeContext = "_componentCtx"', source)
        scope_line = 'using var __readModelScope = " + ReadModelScopeEnter + "(" + readModelScopeContext + ");'

        def emit_slice(start_marker: str, end_marker: str) -> str:
            start = source.index(start_marker)
            end = source.index(end_marker, start)
            return source[start:end]

        initialize = emit_slice(
            "public static int OreoExtInitialize(OreoHostApi* host",
            "public static int OreoExtBindUiCommands",
        )
        scenario = emit_slice(
            "public static int OreoExtOnScenarioEpoch",
            "private static void EnsureDescriptor",
        )
        shutdown = emit_slice(
            "public static int OreoExtShutdown()",
            "public static int OreoExtDispatch(OreoHookCall* call)",
        )
        dispatch = emit_slice(
            "public static int OreoExtDispatch(OreoHookCall* call)",
            "public static int OreoExtSaveState",
        )
        save = emit_slice(
            "public static int OreoExtSaveState",
            "public static int OreoExtLoadState",
        )
        load = emit_slice(
            "public static int OreoExtLoadState",
            "public static unsafe class OreoManagedEntry",
        )

        # Every generated hook branch runs in the runtime's ambient read scope.
        self.assertIn(scope_line, dispatch)
        self.assertLess(dispatch.index(scope_line), dispatch.index("FilterComponents"))
        # Lifecycle user callbacks that may read canonical handles are scoped too.
        self.assertIn("ReadModelScopeEnter + \"(ctx))\"", initialize)
        self.assertIn("b.OnRegister(ctx);", initialize)
        self.assertIn(scope_line, scenario)
        self.assertIn("ReadModelScopeEnter + \"(\" + readModelScopeContext + \"))\"", shutdown)
        self.assertIn("b.OnDestroy();", shutdown)
        self.assertIn(scope_line, save)
        self.assertIn(scope_line, load)
        # Repeated initialize releases the previous generation before replacing contexts.
        initialize_cleanup = initialize.index('ReadModelRelease + "(_componentCtx);"')
        self.assertLess(initialize_cleanup, initialize.index("_objectHost == null"))
        self.assertIn('ReadModelRelease + "(_autoCtx);"', initialize[initialize_cleanup:initialize.index("_objectHost == null")])
        self.assertIn('ReadModelRelease + "(_objectCtx);"', initialize[initialize_cleanup:initialize.index("_objectHost == null")])
        # Partial initialize failure releases every lease created by the attempt.
        initialize_catch = initialize[initialize.index('catch (Exception)'):]
        for field in ("_componentCtx", "_autoCtx", "_objectCtx"):
            self.assertIn(f'ReadModelRelease + "({field});"', initialize_catch)
        self.assertIn("_components = null;", initialize_catch)

        # Shutdown releases each context before nulling it and before clearing the host.
        for field in ("_componentCtx", "_autoCtx", "_objectCtx"):
            release_marker = f'ReadModelRelease + "({field});"'
            null_marker = f"{field} = null;"
            self.assertIn(release_marker, shutdown)
            self.assertIn(null_marker, shutdown)
            self.assertLess(shutdown.index(release_marker), shutdown.index(null_marker), field)
        self.assertLess(shutdown.index('ReadModelRelease + "(_componentCtx);"'), shutdown.index("_host = null;"))
        # Even an exception during OnDestroy/teardown leaves no live lease behind.
        self.assertIn("finally", shutdown[shutdown.index("catch (Exception)"):])
        self.assertGreaterEqual(shutdown.count('ReadModelRelease + "(_componentCtx);"'), 2)
        self.assertGreaterEqual(shutdown.count('ReadModelRelease + "(_autoCtx);"'), 2)
        self.assertGreaterEqual(shutdown.count('ReadModelRelease + "(_objectCtx);"'), 2)
        # The generator never installs or replaces the generated process-wide port.
        self.assertNotIn("ReadModelRuntime.Port", source)
        self.assertNotIn("new HostReadModelPort", source)


class ReadModelBatchFoundationTests(unittest.TestCase):
    """S0 additive batch foundation: numeric descriptors + optional batch port, no ABI/SDK wiring."""

    EXPECTED_STRIDES = {
        "TechnoSnapshot": 32,
        "TransportSnapshot": 5,
        "PassengerRosterSnapshot": 131,  # 3 scalar + 128 bounded roster slots
        "ObjectTypeSnapshot": 10,
        "ArtSnapshot": 6,
        "HouseSnapshot": 1,
        "WeaponSnapshot": 12,
        "WarheadSnapshot": 12,
        "ProjectileSnapshot": 16,
        "AnimSnapshot": 16,
        "SuperWeaponSnapshot": 0,
        "MapCellSnapshot": 21,
        "ConfigSectionSnapshot": 0,
    }

    def test_numeric_vocabulary_and_routes_match_schema(self) -> None:
        outputs = gen.generate_outputs(PROD_MODEL_DIR)
        batch = outputs[READ_BATCH]
        full = gen.load_model(PROD_MODEL_DIR)
        by_name = {model.name: model for model in full.models}
        # Closed numeric vocabulary, explicit values (not implicit enum ordinals).
        self.assertIn("internal enum ReadSourceFamily : uint", batch)
        for _, code, name in gen.BATCH_FAMILIES:
            self.assertIn(f"        {name} = {code},", batch)
        self.assertIn("        None = 0,", batch)
        self.assertEqual([code for _, code, _ in gen.BATCH_FAMILIES], list(range(1, 13)))
        self.assertIn("internal enum ReadConversion : uint", batch)
        for _, code, name in gen.BATCH_CONVERSIONS:
            self.assertIn(f"        {name} = {code},", batch)
        self.assertEqual([code for _, code, _ in gen.BATCH_CONVERSIONS], list(range(1, 11)))
        self.assertIn("internal enum ReadValueKind : uint", batch)
        for snake, code, _ in gen.BATCH_VALUE_KINDS:
            self.assertIn(f"        {snake} = {code},", batch)
        self.assertIn("internal enum ReadTargetField : uint", batch)
        for snake, code, name in gen.BATCH_TARGET_FIELDS:
            self.assertIn(f"        {name} = {code},", batch)

        # Provider request strides literally match the schema/field ids.
        strides: dict[str, int] = {}
        for model in full.models:
            provider_entries = [(f, r) for f, r in gen._batch_routes(full, model) if r["category"] == "Provider"]
            strides[model.name] = sum(field.array_len if field.array_len is not None else 1 for field, _ in provider_entries)
            # Routes cover every declared field in stable id order.
            self.assertEqual(len(gen._batch_routes(full, model)), len(model.fields), model.name)
            for field, route in gen._batch_routes(full, model):
                if route["category"] == "Provider":
                    self.assertEqual(route["conversion_code"], {
                        "identity": 1, "raw_i64": 2, "raw_u64": 3, "handle_u64": 4,
                        "f64_bits": 5, "bool_nonzero": 6, "narrow_u8": 7,
                        "narrow_u16": 8, "narrow_u32": 9, "narrow_i32": 10,
                    }[field.source.conversion])
                    self.assertGreater(route["family_code"], 0)
        self.assertEqual(strides, self.EXPECTED_STRIDES)
        # The emitted batch code contains the exact expected request strides.
        for model_name, stride in self.EXPECTED_STRIDES.items():
            canonical = gen.canonical_type_name(model_name)
            self.assertIn(f"internal const int {canonical}RequestCount = {stride};", batch)

        # Family/field-id/conversion tuples for representative routes.
        def provider_routes(model_name: str) -> list[tuple[int, int, int, str]]:
            model = by_name[model_name]
            return [
                (r["family_code"], r["field_id"], r["conversion_code"], f.name)
                for f, r in gen._batch_routes(full, model) if r["category"] == "Provider"
            ]

        self.assertEqual(provider_routes("ObjectTypeSnapshot"), [
            (2, 0, 10, "passenger_capacity"), (2, 1, 5, "size_limit"), (2, 2, 10, "cost"),
            (2, 3, 10, "strength"), (2, 4, 10, "speed"), (2, 5, 10, "sight"),
            (2, 6, 10, "tech_level"), (2, 7, 10, "points"),
            (2, 8, 6, "insignificant"), (2, 9, 6, "dont_score"),
        ])
        self.assertEqual(provider_routes("WeaponSnapshot")[:2], [
            (3, 0, 10, "damage"), (3, 1, 10, "range"),
        ])
        self.assertEqual(provider_routes("WarheadSnapshot")[:2], [
            (4, 0, 5, "cell_spread"), (4, 1, 5, "cell_inset"),
        ])
        self.assertEqual(provider_routes("ProjectileSnapshot")[:2], [
            (5, 0, 3, "type_name_hash"), (5, 1, 10, "position_x"),
        ])
        self.assertEqual(provider_routes("AnimSnapshot")[:2], [
            (6, 0, 3, "type_name_hash"), (6, 1, 10, "world_x"),
        ])
        self.assertEqual(provider_routes("MapCellSnapshot")[:3], [
            (7, 0, 8, "map_width"), (7, 1, 8, "map_height"), (7, 2, 7, "land_type"),
        ])
        self.assertEqual(provider_routes("ArtSnapshot")[:2], [
            (8, 0, 6, "has_cameo"), (8, 1, 6, "has_alt_cameo"),
        ])
        self.assertEqual(provider_routes("HouseSnapshot"), [(9, 0, 2, "credits")])
        self.assertEqual(provider_routes("TransportSnapshot"), [
            (1, 19, 9, "passenger_count"), (1, 251, 10, "capacity"),
            (1, 20, 9, "space_left"), (10, 0, 9, "roster_slot_first"),
            (10, 1, 9, "roster_slot_count"),
        ])
        self.assertEqual(provider_routes("PassengerRosterSnapshot"), [
            (10, 0, 9, "slot_first"), (10, 1, 9, "slot_count"),
            (1, 19, 9, "passenger_count"), (11, 0, 4, "passenger_subjects"),
        ])
        # Techno maps all 32 provider-backed fields to Reader ids with the declared conversions.
        techno = provider_routes("TechnoSnapshot")
        self.assertEqual(len(techno), 32)
        self.assertIn((1, 26, 3, "type_name_hash"), techno)
        self.assertIn((1, 3, 10, "health"), techno)
        self.assertIn((1, 252, 5, "size_limit"), techno)
        self.assertIn((1, 37, 6, "animating"), techno)
        # Roster descriptor is one family route expanded to 128 bounded slots.
        roster = [r for f, r in gen._batch_routes(full, by_name["PassengerRosterSnapshot"])
                  if r["family_name"] == "RosterSlot"]
        self.assertEqual(len(roster), 1)
        self.assertEqual((roster[0]["field_id"], roster[0]["conversion_code"]), (0, 4))
        # SuperWeapon/ConfigSection have zero provider requests (all deferred).
        self.assertEqual(provider_routes("SuperWeaponSnapshot"), [])
        self.assertEqual(provider_routes("ConfigSectionSnapshot"), [])

        # Emitted request lines and route tables carry the same numbers.
        self.assertIn("ReadSourceFamily.Reader, 26u, ReadConversion.RawU64", batch)
        self.assertIn("ReadSourceFamily.TypeField, 0u, ReadConversion.NarrowI32", batch)
        self.assertIn("ReadSourceFamily.WeaponField, 0u, ReadConversion.NarrowI32", batch)
        self.assertIn("ReadSourceFamily.WarheadField, 0u, ReadConversion.F64Bits", batch)
        self.assertIn("ReadSourceFamily.ProjectileField, 0u, ReadConversion.RawU64", batch)
        self.assertIn("ReadSourceFamily.AnimField, 0u, ReadConversion.RawU64", batch)
        self.assertIn("ReadSourceFamily.MapCellField, 0u, ReadConversion.NarrowU16", batch)
        self.assertIn("ReadSourceFamily.ArtPresence, 0u, ReadConversion.BoolNonzero", batch)
        self.assertIn("ReadSourceFamily.HouseCredits, 0u, ReadConversion.RawI64", batch)
        self.assertIn("ReadSourceFamily.RosterSlot, 0u, ReadConversion.HandleU64, slotIndex", batch)
        self.assertEqual(batch.count("ReadSourceFamily.RosterSlot, 0u, ReadConversion.HandleU64, slotIndex"), 1)
        self.assertIn("new ReadFieldRoute(ReadFieldCategory.Provider, ReadTargetField.Subject, ReadSourceFamily.TypeField, 0u, ReadConversion.NarrowI32)", batch)
        self.assertIn("internal const int MaxRequestsPerCall = 4096;", batch)

    def test_numeric_vocabulary_follows_the_rust_provider_enum_order(self) -> None:
        """Wire codes are derived from the closed provider vocabulary, not invented in C#."""
        provider = (PROD_MODEL_DIR / "provider.rs").read_text(encoding="utf-8")

        def variants(enum_name: str) -> list[str]:
            match = re.search(rf"pub enum {enum_name}\s*\{{(.*?)\n\}}", provider, re.S)
            self.assertIsNotNone(match, enum_name)
            names: list[str] = []
            for line in match.group(1).splitlines():
                body = line.split("//", 1)[0].strip()
                parsed = re.match(r"([A-Z][A-Za-z0-9_]*)\s*,", body)
                if parsed:
                    names.append(parsed.group(1))
            return names

        source_variants = variants("SourceKind")
        self.assertEqual(
            source_variants,
            ["Target", "Reader", "TypeField", "WeaponField", "WarheadField", "ProjectileField",
             "AnimField", "MapCellField", "ArtPresence", "HouseCredits", "Constant",
             "RosterSlot", "Custom", "Deferred", "Computed"],
        )
        # Sendable families are exactly the provider kinds Reader..Custom, in declaration order.
        self.assertEqual([name for _, _, name in gen.BATCH_FAMILIES], source_variants[1:13])
        self.assertEqual([name for _, _, name in gen.BATCH_CONVERSIONS], variants("Conversion"))
        self.assertEqual([name for _, _, name in gen.BATCH_CONVERSIONS], [
            "Identity", "RawI64", "RawU64", "HandleU64", "F64Bits", "BoolNonzero",
            "NarrowU8", "NarrowU16", "NarrowU32", "NarrowI32",
        ])
        self.assertEqual([name for _, _, name in gen.BATCH_TARGET_FIELDS], [
            "Subject", "TypeNameHash", "HouseId", "CellX", "CellY", "SectionNameHash",
        ])

    def test_batch_is_single_live_provider_and_legacy_port_is_never_routed(self) -> None:
        outputs = gen.generate_outputs(PROD_MODEL_DIR)
        batch = outputs[READ_BATCH]
        provider = outputs[READ_PROVIDER]
        # One live generic carrier exists with final wire decode and a separate fake.
        self.assertIn("internal interface IBatchReadModelPort", batch)
        self.assertIn("void ReadBatch(ReadOnlySpan<ReadSlotRequest> requests, Span<ReadBatchResult> results);", batch)
        self.assertIn("public static ReadBatchResult FromWire(int status, uint kind, ulong payload)", batch)
        self.assertIn("internal sealed class FakeBatchReadModelPort : IBatchReadModelPort", batch)
        self.assertIn("internal static class ReadModelBatchRuntime", batch)
        self.assertIn("internal static IBatchReadModelPort? BatchPort", batch)
        self.assertIn("internal delegate void ReadBatchHandler(ReadOnlySpan<ReadSlotRequest> requests, Span<ReadBatchResult> results);", batch)
        self.assertIn("ReadBatchResult.FromStatus(ReadStatus.HostUnavailable)", batch)
        # The batch file never touches the legacy per-field route or host Get/IniValue callbacks.
        sanitized = batch.replace("IBatchReadModelPort", "").replace("ReadModelBatchRuntime", "")
        for forbidden in (
            "IReadModelPort", "ReadModelRuntime.Port", "ReadModelPortRouter", "HostGetRawProperty",
            "TryReadIniValue", "ReadReaderProperty", "ReadTypeField",
        ):
            self.assertNotIn(forbidden, sanitized)
        # Canonical live handles route their one-target snapshot through the same batch runtime.
        self.assertIn(
            "internal static TechnoRecord ReadTechno(ObjectId subject) => ReadModelBatchRuntime.ReadTechnos(new[] { new ReadTarget(subject: subject.Value) })[0];",
            provider,
        )
        self.assertIn(
            "internal static ObjectTypeRecord ReadObjectType(ulong typeNameHash) => ReadModelBatchRuntime.ReadObjectTypes(new[] { new ReadTarget(typeNameHash: typeNameHash) })[0];",
            provider,
        )
        self.assertNotRegex(provider, r"ReadModelFillers\.Fill\w+\(_port")
        self.assertNotIn("_port is null ? Unavailable", provider)
        # Legacy per-field port/fillers remain ONLY as unreferenced internal test scaffolding.
        self.assertIn("internal interface IReadModelPort", provider)
        self.assertIn("internal sealed class FakeReadModelPort : IReadModelPort", provider)
        self.assertIn("internal static class ReadModelRuntime", provider)
        self.assertIn("internal static IReadModelPort? Port { get => _port; set => _port = value; }", provider)
        self.assertIn("Legacy test-only per-field port slot", provider)
        self.assertIn("internal static class ReadModelFillers", outputs[READ_FILLERS])
        self.assertIn("internal static class ReadModelPortRouter", outputs[READ_FILLERS])
        # No manual host callback/field map is added by the batch foundation.
        for forbidden in ("HostReadModel", "OreoReadModelRequest", "ReadGetProperty", "GetRawProperty"):
            self.assertNotIn(forbidden, batch)

    def test_public_batch_api_shapes_and_single_logical_batch_emission(self) -> None:
        outputs = gen.generate_outputs(PROD_MODEL_DIR)
        batch = outputs[READ_BATCH]
        self.assertIn("public static class ReadModelBatch", batch)
        expected_signatures = {
            "ReadTechnos": "ReadOnlySpan<ObjectId> subjects",
            "ReadTransports": "ReadOnlySpan<ObjectId> subjects",
            "ReadPassengerRosters": "ReadOnlySpan<ObjectId> subjects",
            "ReadObjectTypes": "ReadOnlySpan<ulong> typeNameHashes",
            "ReadArts": "ReadOnlySpan<ulong> typeNameHashes",
            "ReadHouses": "ReadOnlySpan<HouseId> houses",
            "ReadWeapons": "ReadOnlySpan<ulong> typeNameHashes",
            "ReadWarheads": "ReadOnlySpan<ulong> typeNameHashes",
            "ReadProjectiles": "ReadOnlySpan<ObjectId> subjects",
            "ReadAnims": "ReadOnlySpan<ObjectId> subjects",
            "ReadSuperWeapons": "ReadOnlySpan<ObjectId> subjects",
            "ReadMapCells": "ReadOnlySpan<(ushort X, ushort Y)> cells",
            "ReadConfigSections": "ReadOnlySpan<ulong> sectionNameHashes",
        }
        for method, signature in expected_signatures.items():
            self.assertIn(f" {method}({signature})", batch)
        # No per-field public getters or manual record names in the batch API.
        public_part = batch[batch.index("public static class ReadModelBatch"):]
        # One public static class declaration plus one method per model.
        self.assertEqual(public_part.count("public static "), len(expected_signatures) + 1)
        # Every helper type before the public facade stays internal (no public structs/enums leak).
        before_public = batch[:batch.index("public static class ReadModelBatch")]
        self.assertNotIn("public enum ", before_public)
        self.assertNotIn("public readonly struct ", before_public)
        self.assertNotIn("public sealed class ", before_public)
        # Roster builder expands exactly the bounded 128-slot window after 3 scalars.
        self.assertIn("var requests = new ReadSlotRequest[targets.Length * 131];", batch)
        self.assertIn("for (uint slotIndex = 0u; slotIndex < 128u; slotIndex++)", batch)
        self.assertNotIn("slotIndex < passengerCount", batch)
        # All-deferred models produce no requests and no host/port call.
        self.assertIn("BuildSuperWeaponRequests(ReadOnlySpan<ReadTarget> targets)\n        {\n            return Array.Empty<ReadSlotRequest>();", batch)
        self.assertIn("BuildConfigSectionRequests(ReadOnlySpan<ReadTarget> targets)\n        {\n            return Array.Empty<ReadSlotRequest>();", batch)
        # The carrier chunks only above the fixed 4096-request cap and decodes per-target result slices.
        self.assertEqual(batch.count("port.ReadBatch(requests.AsSpan(offset, chunk), results.AsSpan(offset, chunk));"), 13)
        self.assertIn("Array.Fill(results, ReadBatchResult.FromStatus(ReadStatus.HostUnavailable));", batch)
        self.assertIn("ReadModelRuntime.UnavailableTechno(new ObjectId(targets[index].Subject))", batch)
        self.assertIn("ReadModelRuntime.UnavailableMapCell(targets[index].CellX, targets[index].CellY)", batch)


class InventoryGeneratorTests(unittest.TestCase):
    """R29/G15 inventory-driven generator: provenance, arithmetic, guards and fixture proof."""

    @classmethod
    def setUpClass(cls) -> None:
        cls.inventory, cls.inventory_digest = inventory_gen.load_inventory(PROD_INVENTORY)
        cls.overlay, cls.overlay_digest = inventory_gen.load_overlay(PROD_OVERLAY)
        cls.schema = json.loads((ROOT / INVENTORY_SCHEMA).read_text(encoding="utf-8"))
        cls.coverage = cls.schema["coverage"]

    def test_inventory_model_schema_digests_and_generator_identity(self) -> None:
        self.assertEqual(self.schema["schema"], "oreo.readmodel.inventory-model.v1")
        self.assertEqual(self.schema["version"], "1.5.0")
        self.assertEqual(self.schema["generator"]["name"], "inventory_gen")
        self.assertEqual(self.schema["generator"]["version"], inventory_gen.GENERATOR_VERSION)
        self.assertEqual(inventory_gen.GENERATOR_VERSION, "1.5.0")
        self.assertEqual(inventory_gen.MODEL_VERSION, "1.5.0")
        self.assertEqual(self.schema["generator"]["source"], "tools/readmodel_gen/inventory_gen.py")
        self.assertEqual(self.schema["inventory"]["digest"], self.inventory_digest)
        self.assertEqual(self.schema["overlay"]["digest"], self.overlay_digest)
        self.assertEqual(self.inventory_digest, hashlib.sha256(PROD_INVENTORY.read_bytes()).hexdigest())
        self.assertEqual(self.overlay_digest, hashlib.sha256(PROD_OVERLAY.read_bytes()).hexdigest())
        body = {key: value for key, value in self.schema.items() if key != "schema_hash"}
        self.assertEqual(self.schema["schema_hash"], hashlib.sha256(inventory_gen.canonical_json(body).encode("utf-8")).hexdigest())
        # The generator version is part of the canonical body and therefore the schema hash.
        self.assertIn('"version":"1.5.0"', inventory_gen.canonical_json(self.schema["generator"]))
        version_bumped = copy.deepcopy(body)
        version_bumped["generator"]["version"] = "9.9.9"
        self.assertNotEqual(self.schema["schema_hash"], hashlib.sha256(inventory_gen.canonical_json(version_bumped).encode("utf-8")).hexdigest())
        self.assertRegex(self.schema["schema_hash"], r"^[0-9a-f]{64}$")
        self.assertIs(self.schema["scope"]["complete"], False)
        # Pure function of inventory + overlay + generator version.
        first = inventory_gen.render_inventory(self.inventory, self.overlay, self.inventory_digest, self.overlay_digest)
        second = inventory_gen.render_inventory(self.inventory, self.overlay, self.inventory_digest, self.overlay_digest)
        self.assertEqual(first, second)
        self.assertEqual(len(first), 17)
        self.assertIn(INVENTORY_EXTRACTED, first)
        self.assertEqual(first[INVENTORY_SCHEMA], (ROOT / INVENTORY_SCHEMA).read_text(encoding="utf-8"))
        self.assertEqual(first[INVENTORY_DOCS], (ROOT / INVENTORY_DOCS).read_text(encoding="utf-8"))
        self.assertEqual(first[INVENTORY_RUST], (ROOT / INVENTORY_RUST).read_text(encoding="utf-8"))
        self.assertEqual(first[INVENTORY_EXTRACTED], (ROOT / INVENTORY_EXTRACTED).read_text(encoding="utf-8"))

    def test_wave3_typed_wire_bindings_and_stable_artifacts(self) -> None:
        # The 1.5.0 runtime fill keeps the 40 existing routes and adds 31
        # reviewed typed-wire routes across ProjectileField, AnimField,
        # MapCellField (including the internal Terrain grid companion) and the
        # reviewed WarheadField cell_inset_f32 f32->f64 widening. The
        # generated full-inventory artifacts are pinned so a change in scope,
        # naming, bindings or coverage arithmetic is reviewed explicitly.
        for rel, expected in INVENTORY_BASELINE_UNCHANGED_FILE_HASHES.items():
            self.assertEqual(hashlib.sha256((ROOT / rel).read_bytes()).hexdigest(), expected, rel)
        subset = {key: self.schema[key] for key in ("models", "enums", "raw_id_enums", "registries")}
        digest = hashlib.sha256(inventory_gen.canonical_json(subset).encode("utf-8")).hexdigest()
        self.assertEqual(digest, INVENTORY_WAVE3_SUBSET_DIGEST)
        generated = self.schema["coverage"]["generated"]
        self.assertEqual(
            {key: generated[key] for key in (
                "models", "record_fields", "field_statuses", "record_statuses", "executable_reader_routes",
                "executable_typed_wire_routes", "executable_runtime_routes", "unbound_record_fields",
                "reader_routes_auto", "reader_routes_overlay_only",
                "reader_routes_overlay_refined", "extracted_enums", "extracted_enum_variants",
                "raw_id_enums", "raw_id_enum_members", "raw_registry_rows", "typed_wire_routes_auto",
                "typed_wire_routes_rejected", "typed_wire_fields_unmapped",
            )},
            {
                "models": 9, "record_fields": 640, "field_statuses": 640, "record_statuses": 9,
                "executable_reader_routes": 7, "executable_typed_wire_routes": 64,
                "executable_runtime_routes": 71, "unbound_record_fields": 569, "reader_routes_auto": 5,
                "reader_routes_overlay_only": 2, "reader_routes_overlay_refined": 5,
                "extracted_enums": 16, "extracted_enum_variants": 112, "raw_id_enums": 4,
                "raw_id_enum_members": 236, "raw_registry_rows": 759,
                "typed_wire_routes_auto": 64, "typed_wire_routes_rejected": 0,
                "typed_wire_fields_unmapped": 29,
            },
        )
        rust_text = (ROOT / INVENTORY_RUST).read_text(encoding="utf-8")
        self.assertIn("SourceSpec::type_field(TypeField::Cost, Conversion::NarrowI32)", rust_text)
        self.assertIn("SourceSpec::art_presence(ArtField::Cameo, Conversion::BoolNonzero)", rust_text)
        self.assertIn("SourceSpec::projectile_field(ProjectileField::SourceId, Conversion::RawU64)", rust_text)
        self.assertIn("SourceSpec::anim_field(AnimField::DrawFlags, Conversion::NarrowU32)", rust_text)
        self.assertIn("SourceSpec::map_cell_field(MapCellField::LandType, Conversion::NarrowU8)", rust_text)
        self.assertIn("SourceSpec::map_cell_field(MapCellField::MapWidth, Conversion::NarrowU16)", rust_text)
        self.assertIn("// Internal extracted structural contracts", rust_text)
        # Existing legacy generated outputs stay exactly as before.
        legacy = gen.generate_outputs(PROD_MODEL_DIR)
        full = gen.generate_outputs(PROD_MODEL_DIR, PROD_INVENTORY, PROD_OVERLAY)
        self.assertEqual(len(legacy), 50)
        for rel, content in legacy.items():
            if rel == RUST_MOD:
                self.assertEqual(full[rel], content.replace("pub mod source_table;\n", "pub mod source_table;\npub mod inventory_model;\n"))
            else:
                self.assertEqual(full[rel], content, f"legacy generated output changed: {rel}")

    def test_coverage_arithmetic_and_scope_honesty(self) -> None:
        facets = {facet["facet"]: facet for facet in self.coverage["facets"]}
        for name, facet in facets.items():
            self.assertEqual(facet["raw"], facet["auto"] + facet["overlay"] + facet["deferred"], name)
            self.assertEqual(sum(facet["reasons"].values()), facet["deferred"], name)
            self.assertGreaterEqual(facet["raw"], 0, name)
        totals = self.coverage["totals"]
        self.assertEqual(totals["raw"], sum(f["raw"] for f in facets.values()))
        self.assertEqual(totals["auto"], sum(f["auto"] for f in facets.values()))
        self.assertEqual(totals["overlay"], sum(f["overlay"] for f in facets.values()))
        self.assertEqual(totals["deferred"], sum(f["deferred"] for f in facets.values()))
        self.assertEqual(totals["raw"], totals["auto"] + totals["overlay"] + totals["deferred"])
        # Raw inventory totals come from extracted rows, never hard-coded counts.
        inv = self.inventory
        self.assertEqual(facets["Reader properties (wasm-ext)"]["raw"], len(inv["registries"]["reader_properties"]))
        self.assertEqual(facets["Native properties (native-abi OreoProperty)"]["raw"], len(inv["registries"]["native_properties"]))
        self.assertEqual(facets["Native host_get ids"]["raw"], len(inv["registries"]["native_host_get"]))
        self.assertEqual(facets["Actions (wasm-ext stock)"]["raw"], 146)
        self.assertEqual(facets["Actions (wasm-ext atomic)"]["raw"], 48)
        self.assertEqual(facets["Hooks/events (native-abi OreoAbi)"]["raw"], 23)
        # Reader accounting: auto (including overlay refinements) + overlay-only + deferred == raw.
        reader = facets["Reader properties (wasm-ext)"]
        self.assertEqual((reader["auto"], reader["overlay"], reader["deferred"]), (5, 2, 244))
        self.assertEqual(self.coverage["overlay_only_additions"]["reader_routes_bound_only_by_overlay"], 2)
        self.assertEqual(self.coverage["overlay_only_additions"]["reader_route_conversion_refinements"], 5)
        self.assertEqual(self.coverage["overlay_only_additions"]["record_fields_added_by_overlay"], 0)
        # Generated models/fields/routes/enums are counted from the emitted model, not claims.
        generated = self.coverage["generated"]
        self.assertEqual(generated["models"], 9)
        model_fields = sum(len(m["fields"]) for m in self.schema["models"])
        self.assertEqual(generated["record_fields"], model_fields)
        self.assertEqual(generated["field_statuses"], model_fields)
        self.assertEqual(generated["executable_reader_routes"], 7)
        self.assertEqual(generated["executable_typed_wire_routes"], 64)
        self.assertEqual(generated["executable_runtime_routes"], 71)
        self.assertEqual(generated["executable_runtime_routes"], sum(1 for m in self.schema["models"] for f in m["fields"] if f["executable"]))
        self.assertEqual(generated["executable_runtime_routes"],
                         generated["executable_reader_routes"] + generated["executable_typed_wire_routes"])
        self.assertEqual(generated["unbound_record_fields"], model_fields - 71)
        self.assertEqual(generated["typed_wire_routes_auto"], 64)
        self.assertEqual(generated["typed_wire_routes_rejected"], 0)
        self.assertEqual(generated["typed_wire_fields_unmapped"], 29)
        self.assertEqual(generated["runtime_layer_structural_deferred_overlap"], 8)
        self.assertEqual(generated["extracted_enums"], 16)
        self.assertEqual(generated["raw_id_enums"], 4)
        self.assertEqual([e["cs_name"] for e in self.schema["enums"]],
                         ["InventoryCellGrid", "InventoryEntityCategory", "InventoryFoundation", "InventoryLocomotorKind",
                          "InventoryMissionLeafState", "InventoryMissionType", "InventoryMovementLayer",
                          "InventoryMovementZone", "InventoryObjectCategory", "InventoryPipScale",
                          "InventoryProjectileTarget", "InventoryProjectileTrajectory", "InventoryTargetExpiryPolicy",
                          "InventoryTargetZoneScanType", "InventoryTechnoTypeCategory", "InventoryVhpScan"])
        # Full-scope extracted structural contract layer: every extracted public
        # struct is a contract record (including cfg-conditional and generic
        # declarations, which keep their empty/eligible structural shape);
        # fieldless-scalar-safe enums are emitted and the rest are deferred
        # with explicit reasons. 5,318 optional typed properties are generated
        # but NONE is an executable runtime route.
        extracted = self.schema["extracted"]
        ext_summary = extracted["summary"]
        self.assertEqual((ext_summary["inventory_types"], ext_summary["inventory_structs"], ext_summary["inventory_enums"]), (2424, 1785, 593))
        self.assertEqual((ext_summary["struct_records"], ext_summary["deferred_types"]), (1785, 46))
        self.assertEqual((ext_summary["enums"], ext_summary["enum_variants"], ext_summary["deferred_enums"]), (564, 3219, 29))
        self.assertEqual((ext_summary["fields"], ext_summary["field_statuses"], ext_summary["record_statuses"]), (5318, 5318, 1785))
        self.assertEqual((ext_summary["executable_routes"], ext_summary["unbound_fields"]), (0, 5318))
        self.assertEqual((ext_summary["deferred_members"], ext_summary["name_disambiguations"]), (8296, 39))
        self.assertEqual(ext_summary["struct_records_cfg_conditional"], 11)
        deferred_by_reason = {}
        for enum_row in extracted["deferred_enums"]:
            deferred_by_reason[enum_row["reason"]] = deferred_by_reason.get(enum_row["reason"], 0) + 1
        self.assertEqual(deferred_by_reason, {
            "generic-enum-deferred": 25,
            "enum-non-literal-or-mixed-discriminant": 2,
            "variant-not-auto-eligible": 2,
        })
        sound = next(e for e in extracted["deferred_enums"] if e["name"] == "SoundReferenceSource")
        self.assertEqual((sound["generics"], sound["reason"], sound["variants"]), ("<'a>", "generic-enum-deferred", ["Processed"]))
        self.assertEqual(len({e["type_id"] for e in extracted["enums"]}), ext_summary["enums"])
        self.assertEqual(len({e["type_id"] for e in extracted["deferred_enums"]}), ext_summary["deferred_enums"])
        self.assertEqual(len({s["type_id"] for s in extracted["structs"]}), ext_summary["struct_records"])
        self.assertEqual(len(extracted["enums"]), generated["contract_enums"])
        self.assertEqual(sum(len(e["variants"]) for e in extracted["enums"]), generated["contract_enum_variants"])
        self.assertEqual(sum(len(s["fields"]) for s in extracted["structs"]), generated["contract_fields"])
        self.assertEqual(sum(len(s["fields"]) for s in extracted["structs"]), generated["contract_field_statuses"])
        self.assertEqual(len(extracted["structs"]), generated["contract_record_statuses"])
        self.assertEqual(generated["contract_fields"], generated["contract_unbound_fields"])
        self.assertEqual(generated["contract_executable_routes"], 0)
        self.assertEqual(generated["contract_deferred_enums"], 29)
        self.assertEqual(generated["contract_deferred_types"], 46)
        self.assertEqual(generated["contract_deferred_members"], 8296)
        self.assertEqual(generated["contract_name_disambiguations"], 39)
        # Coverage arithmetic now counts structural auto coverage separately from
        # executable routes; raw totals are unchanged and still guarded.
        expected_facets = {
            "types (struct/union/alias)": (1831, 1785, 0, 46),
            "enums": (593, 564, 0, 29),
            "field": (7836, 4153, 0, 3683),
            "getter": (4289, 1173, 0, 3116),
            "method": (1789, 0, 0, 1789),
            "enum variants": (3341, 3219, 0, 122),
            "Reader properties (wasm-ext)": (251, 5, 2, 244),
        }
        for name, expected in expected_facets.items():
            facet = facets[name]
            self.assertEqual((facet["raw"], facet["auto"], facet["overlay"], facet["deferred"]), expected, name)
        # 5,318 structural properties plus the 8 overlay-runtime fields whose
        # extracted member shapes are structurally deferred = 5,326 unique
        # auto-generated members; only the 71 overlay runtime fields execute.
        self.assertEqual(facets["field"]["auto"] + facets["getter"]["auto"], 5326)
        self.assertEqual(generated["contract_fields"] + generated["runtime_layer_structural_deferred_overlap"], 5326)
        self.assertEqual(facets["field"]["reasons"]["non-scalar-return:named:Option"], 1203)
        self.assertEqual((totals["raw"], totals["auto"], totals["overlay"], totals["deferred"]), (20438, 10899, 2, 9537))
        self.assertEqual(facets["enums"]["reasons"], {"generic-enum-deferred": 25, "enum-non-literal-or-mixed-discriminant": 2, "variant-not-auto-eligible": 2})
        self.assertEqual(facets["enum variants"]["reasons"], {"generic-enum-deferred": 90, "variant-not-auto-eligible": 20, "enum-non-literal-or-mixed-discriminant": 12})
        self.assertEqual(facets["method"]["reasons"], {"mutating-receiver": 1019, "associated-function": 741, "cfg-conditional": 29})
        # Machine-readable execution honesty: structural layer has no runtime routes.
        execution = self.coverage["execution"]
        self.assertEqual(execution["runtime_executable_reader_routes"], 7)
        self.assertEqual(execution["runtime_executable_typed_wire_routes"], 64)
        self.assertEqual(execution["runtime_executable_routes"], 71)
        self.assertEqual(execution["runtime_layer_record_fields"], 640)
        self.assertEqual(execution["runtime_layer_unbound_fields"], 569)
        self.assertEqual(execution["structural_contract_records"], 1785)
        self.assertEqual(execution["structural_contract_fields"], 5318)
        self.assertEqual(execution["structural_executable_routes"], 0)
        self.assertIs(extracted["executable"], False)
        self.assertEqual(extracted["runtime_binding"], "none-structural-only")
        self.assertEqual(extracted["namespace"], "Oreo.Extensions.Bindings.Inventory.Extracted")
        self.assertEqual(extracted["rust_module"], "oreo_ext_readmodel::generated::inventory_model::extracted")
        # Every generated structural property is optional/unbound and has no runtime route.
        for struct in extracted["structs"]:
            for field in struct["fields"]:
                self.assertEqual(
                    (field["binding"], field["route"], field["executable"], field["value_optional"],
                     field["runtime_status"], field["runtime_reason"]),
                    ("structural", "none", False, True, "deferred", "structural-contract-only-no-executable-runtime-route"),
                    f"{struct['name']}.{field['name']}",
                )
        # Typed actions/hooks/native properties are all explicitly deferred (no fake executable coverage).
        for name in ("Actions (wasm-ext stock)", "Actions (wasm-ext atomic)", "Actions (native-abi OreoAction)",
                     "Hooks/events (native-abi OreoAbi)", "Hooks/events (readmodel curated)",
                     "Native properties (native-abi OreoProperty)", "Native host_get ids"):
            self.assertEqual((facets[name]["auto"], facets[name]["overlay"], facets[name]["deferred"]),
                             (0, 0, facets[name]["raw"]), name)
        self.assertEqual(facets["method"]["auto"], 0)
        self.assertEqual(facets["method"]["deferred"], facets["method"]["raw"])
        self.assertEqual(len(self.coverage["executable_routes"]), 71)
        self.assertEqual(sum(1 for route in self.coverage["executable_routes"] if route["family"] == "Reader"), 7)
        self.assertTrue(all(
            route["property_id"] in inventory_gen.EXECUTABLE_READER_IDS and route["resolver"] == "subject"
            for route in self.coverage["executable_routes"] if route["family"] == "Reader"
        ))
        self.assertTrue(all(
            route["property_id"] is None and route["resolver"] in ("type", "subject", "cell") and route["wire_field_id"] is not None
            for route in self.coverage["executable_routes"] if route["family"] != "Reader"
        ))
        doc = (ROOT / INVENTORY_DOCS).read_text(encoding="utf-8")
        self.assertIn("raw = auto + overlay + deferred", doc)
        self.assertIn("not complete G15 coverage", doc)
        self.assertIn("from `specs/readmodel/inventory.full.v1.json`", doc)
        self.assertIn("- Inventory scope `complete`: `true`", doc)
        self.assertIn("Selected inventory models/records: **9**", doc)
        self.assertIn("record fields: **640**", doc)
        self.assertIn("**7**", doc)
        self.assertIn("executable typed-wire routes (existing `TypeField`/`WeaponField`/`WarheadField`/`ProjectileField`/`AnimField`/`MapCellField`/`ArtPresence` batch path): **64**", doc)
        self.assertIn("total executable runtime routes: **71**", doc)
        self.assertIn("unbound record fields (`Unsupported`): **569**", doc)
        self.assertIn("Typed-wire routes auto-matched from the reviewed static vocabulary: **64**", doc)
        self.assertIn("reviewed mappings rejected as type/conversion-incompatible: **0**", doc)
        self.assertIn("unmapped, no field/request emitted): **29**", doc)
        self.assertIn("Extracted public struct records: **1785**", doc)
        self.assertIn("optional typed fields/properties: **5318**", doc)
        self.assertIn("Executable runtime routes generated for this layer: **0**", doc)
        self.assertIn("Extracted fieldless public enums: **564**", doc)
        self.assertIn("Name disambiguations applied to keep generated C#/Rust names unique: **39**", doc)
        self.assertIn("## Recorded inventory conflicts", doc)
        self.assertEqual(len(self.schema["conflicts"]), len(inv.get("conflicts", [])))
        self.assertGreater(len(self.schema["conflicts"]), 0)

    def test_generated_names_are_collision_proof_and_every_field_has_status(self) -> None:
        enum_text = (ROOT / INVENTORY_GENERATED / "InventoryEnums.g.cs").read_text(encoding="utf-8")
        cs_types = re.findall(r"\binternal\s+(?:readonly\s+record\s+struct|enum)\s+(\w+)", enum_text)
        extracted_cs = (ROOT / INVENTORY_EXTRACTED).read_text(encoding="utf-8")
        extracted_cs_types = re.findall(r"\binternal\s+(?:readonly\s+record\s+struct|enum)\s+(\w+)", extracted_cs)
        self.assertEqual(len(extracted_cs_types), 1785 + 564)
        cs_types += extracted_cs_types
        record_files = sorted((ROOT / INVENTORY_GENERATED).glob("*InventoryRecord.g.cs"))
        self.assertEqual(len(record_files), 9)
        for path in record_files:
            text = path.read_text(encoding="utf-8")
            cs_types += re.findall(r"\binternal\s+readonly\s+record\s+struct\s+(\w+)", text)
            record_name = path.name.replace(".g.cs", "")
            self.assertIn(f"internal readonly record struct {record_name}(", text)
            self.assertNotIn(f"public readonly record struct {record_name}(", text)
            self.assertIn("ReadStatus Status);", text)
        self.assertEqual(len(cs_types), len(set(cs_types)), f"duplicate generated C# internal types: {cs_types}")
        rust_text = (ROOT / INVENTORY_RUST).read_text(encoding="utf-8")
        rust_types = re.findall(r"^pub\(crate\)\s+(?:struct|enum)\s+(\w+)", rust_text, re.M)
        extracted_module = rust_text[rust_text.index("pub(crate) mod extracted {"):]
        rust_extracted_types = re.findall(r"^    pub\(crate\)\s+(?:struct|enum)\s+(\w+)", extracted_module, re.M)
        self.assertEqual(len(rust_extracted_types), 1785 + 564)
        rust_types += rust_extracted_types
        self.assertEqual(len(rust_types), len(set(rust_types)), f"duplicate generated Rust internal types: {rust_types}")
        for model in self.schema["models"]:
            text = (ROOT / INVENTORY_GENERATED / f"{model['canonical']}InventoryRecord.g.cs").read_text(encoding="utf-8")
            for field in model["fields"]:
                self.assertIn(f"{field['cs_type']} {field['cs_name']},", text)
                self.assertIn(f"ReadStatus {field['status_cs_name']},", text)
                self.assertIn(f"    pub(crate) {field['name']}: {field['rust_type']},", rust_text)
                self.assertIn(f"    pub(crate) {field['status_name']}: ReadStatus,", rust_text)
        # Extracted structural contracts: every struct field has an optional
        # typed property plus a per-field status; record status is always present.
        extracted_schema = self.schema["extracted"]
        self.assertIn("namespace Oreo.Extensions.Bindings.Inventory.Extracted;", extracted_cs)
        self.assertIn("pub(crate) mod extracted {", rust_text)
        for struct in extracted_schema["structs"]:
            self.assertIn(f"internal readonly record struct {struct['cs_name']}(", extracted_cs)
            self.assertIn(f"    pub(crate) struct {struct['rust_name']} {{", extracted_module)
            self.assertIn("    ReadStatus Status = ReadStatus.Unsupported);", extracted_cs)
            self.assertIn("        pub(crate) status: ReadStatus,", extracted_module)
            for field in struct["fields"]:
                self.assertIn(f"    {field['cs_type_nullable']} {field['cs_name']} = null,", extracted_cs)
                self.assertIn(f"    ReadStatus {field['status_cs_name']} = ReadStatus.Unsupported,", extracted_cs)
                self.assertIn(f"        pub(crate) {field['name']}: {field['rust_type_optional']},", extracted_module)
                self.assertIn(f"        pub(crate) {field['status_name']}: ReadStatus,", extracted_module)
        for enum in extracted_schema["enums"]:
            self.assertIn(f"internal enum {enum['cs_name']} : int", extracted_cs)
            self.assertIn(f"    pub(crate) enum {enum['rust_name']} {{", extracted_module)
        # Extracted layer is structural only: no descriptors, routes, batch requests or providers.
        for forbidden in ("ReadFieldRoute", "ReadSourceFamily.Reader", "ReadSlotRequest", "ReadModelBatchRuntime", "IBatchReadModelPort", "BatchPort"):
            self.assertNotIn(forbidden, extracted_cs)
        self.assertEqual(rust_extracted_types, [*([e["rust_name"] for e in extracted_schema["enums"]]), *([s["rust_name"] for s in extracted_schema["structs"]])])
        descriptors = (ROOT / INVENTORY_GENERATED / "InventoryDescriptors.g.cs").read_text(encoding="utf-8")
        self.assertEqual(descriptors.count("new ReadFieldRoute("), sum(len(m["fields"]) for m in self.schema["models"]))
        self.assertEqual(descriptors.count("ReadSourceFamily.Reader"), 7)
        self.assertEqual(descriptors.count("ReadSourceFamily.TypeField"), 10)
        self.assertEqual(descriptors.count("ReadSourceFamily.WeaponField"), 10)
        self.assertEqual(descriptors.count("ReadSourceFamily.WarheadField"), 12)
        self.assertEqual(descriptors.count("ReadSourceFamily.ArtPresence"), 2)
        self.assertEqual(descriptors.count("ReadSourceFamily.ProjectileField"), 4)
        self.assertEqual(descriptors.count("ReadSourceFamily.AnimField"), 5)
        self.assertEqual(descriptors.count("ReadSourceFamily.MapCellField"), 21)
        self.assertEqual(descriptors.count("new ReadFieldRoute(ReadFieldCategory.Provider"), 71)
        self.assertEqual(descriptors.count("new ReadFieldRoute(ReadFieldCategory.Deferred"), 569)
        for route in self.coverage["executable_routes"]:
            conversion_enum = inventory_gen.CONVERSIONS[route["conversion"]][3]
            target_field = {"type": "TypeNameHash", "subject": "Subject", "cell": "CellX"}[route["resolver"]]
            if route["family"] == "Reader":
                self.assertIn(
                    f"ReadTargetField.Subject, ReadSourceFamily.Reader, {route['property_id']}u, ReadConversion.{conversion_enum}",
                    descriptors,
                )
            else:
                self.assertIn(
                    f"ReadTargetField.{target_field}, ReadSourceFamily.{route['family']}, {route['wire_field_id']}u, ReadConversion.{conversion_enum}",
                    descriptors,
                )
        # Raw ID enums and raw registry data are preserved per surface; collisions never merge ids.
        self.assertIn("internal enum InventoryWasmStockAction", enum_text)
        self.assertIn("internal enum InventoryWasmAtomicAction", enum_text)
        self.assertIn("internal enum InventoryNativeOreoAction", enum_text)
        self.assertIn("internal enum InventoryAbiHook", enum_text)
        self.assertIn("FireWeapon = 1000,", enum_text)
        self.assertIn("Log = 1033,", enum_text)
        self.assertIn("Log = 1034,", enum_text)
        registries = (ROOT / INVENTORY_GENERATED / "InventoryRegistries.g.cs").read_text(encoding="utf-8")
        self.assertIn('internal static readonly InventoryRegistryDescriptor[] ReaderProperties', registries)
        self.assertIn("new InventoryRegistryDescriptor(\"wasm-ext\", \"PROPERTIES\", 3L, \"Health\")", registries)
        self.assertIn("new InventoryRegistryDescriptor(\"native-host-get\", \"host_get\", 82L, \"Money\")", registries)
        self.assertIn("WASM_ATOMIC_ACTIONS", rust_text)
        self.assertIn("ABI_HOOKS", rust_text)

    def test_generated_inventory_layer_is_internal_quarantined_plumbing(self) -> None:
        """M1: no second public Oreo.Extensions.Bindings.Inventory.* user layer."""
        visibility = self.schema["visibility"]
        self.assertEqual(visibility["csharp"], "internal")
        self.assertEqual(visibility["csharp_namespace"], "Oreo.Extensions.Bindings.Inventory")
        self.assertEqual(visibility["rust"], "pub(crate)")
        for key in ("public_sdk_api", "user_facing", "progress_counted"):
            self.assertIs(visibility[key], False, key)
        self.assertIn("never a second public", visibility["note"])
        self.assertEqual(self.schema["extracted"]["visibility"], {
            "csharp": "internal",
            "rust": "pub(crate)",
            "public_sdk_api": False,
            "user_facing": False,
            "progress_counted": False,
        })
        self.assertIs(self.schema["coverage"]["execution"]["progress_counted"], False)
        self.assertIs(self.schema["coverage"]["extracted_layer"]["visibility"]["public_sdk_api"], False)
        self.assertIn("never M1 progress", self.schema["coverage"]["execution"]["note"])
        # No generated C# file may declare an externally visible top-level type.
        public_type = re.compile(
            r"(?m)^\s*public\s+(?:(?:static|sealed|abstract|partial|readonly)\s+)*"
            r"(?:record(?:\s+struct)?|class|struct|enum|interface|delegate)\b"
        )
        generated_dir = ROOT / INVENTORY_GENERATED
        files = sorted(generated_dir.glob("*.cs"))
        self.assertEqual(len(files), 14)
        for path in files:
            text = path.read_text(encoding="utf-8")
            self.assertIsNone(public_type.search(text), f"public generated Inventory type leaked in {path.name}")
            self.assertNotIn("public readonly record struct", text, path.name)
            self.assertNotRegex(text, r"(?m)^\s*public\s+enum\b", path.name)
        # Runtime models: internal records; enum layer: internal generated + raw id enums.
        enum_text = (generated_dir / "InventoryEnums.g.cs").read_text(encoding="utf-8")
        for enum in self.schema["enums"]:
            self.assertIn(f"internal enum {enum['cs_name']} : int", enum_text)
        raw_enums = [enum for enum in self.schema["raw_id_enums"] if enum["members"]]
        self.assertTrue(raw_enums)
        for raw in raw_enums:
            self.assertIn(f"internal enum {raw['name']} : int", enum_text)
        for model in self.schema["models"]:
            record_text = (generated_dir / f"{model['canonical']}InventoryRecord.g.cs").read_text(encoding="utf-8")
            self.assertIn(f"internal readonly record struct {model['record']}(", record_text)
        # Extracted structural layer: internal records/enums, no public user-facing types.
        extracted_cs = (ROOT / INVENTORY_EXTRACTED).read_text(encoding="utf-8")
        self.assertIn("namespace Oreo.Extensions.Bindings.Inventory.Extracted;", extracted_cs)
        for struct in self.schema["extracted"]["structs"]:
            self.assertIn(f"internal readonly record struct {struct['cs_name']}(", extracted_cs)
        for enum in self.schema["extracted"]["enums"]:
            self.assertIn(f"internal enum {enum['cs_name']} : int", extracted_cs)
        # Internal scaffolding stays internal (batch, descriptors, registries).
        self.assertIn("internal static class InventoryBatchRuntime", (generated_dir / "InventoryBatch.g.cs").read_text(encoding="utf-8"))
        self.assertIn("internal static class InventoryDescriptors", (generated_dir / "InventoryDescriptors.g.cs").read_text(encoding="utf-8"))
        registries_text = (generated_dir / "InventoryRegistries.g.cs").read_text(encoding="utf-8")
        self.assertIn("internal readonly struct InventoryRegistryDescriptor", registries_text)
        self.assertIn("internal static class InventoryRegistries", registries_text)
        # Rust: crate-internal pub(crate) only; no public item or re-exported inventory module.
        rust_text = (ROOT / INVENTORY_RUST).read_text(encoding="utf-8")
        self.assertNotRegex(rust_text, r"(?m)^\s*pub\s+(?:enum|struct|static|fn|mod|type|trait|const)\b")
        self.assertIn("pub(crate) mod extracted {", rust_text)
        self.assertIn("#![allow(dead_code)]", rust_text)
        for enum in self.schema["enums"]:
            self.assertIn(f"pub(crate) enum {enum['rust_name']} {{", rust_text)
        for model in self.schema["models"]:
            self.assertIn(f"pub(crate) struct {model['snapshot']} {{", rust_text)
        # Coverage doc states internal/non-user-facing quarantine and non-progress explicitly.
        doc = (ROOT / INVENTORY_DOCS).read_text(encoding="utf-8")
        self.assertIn("Visibility / quarantine", doc)
        self.assertIn("not public SDK API", doc)
        self.assertIn("never count as M1 progress", doc)
        self.assertIn("No second public `Oreo.Extensions.Bindings.Inventory.*` user layer", doc)
        self.assertIn("every generated inventory C# type is `internal`", doc)
        self.assertIn("every generated inventory Rust item is `pub(crate)`", doc)

    def test_typed_wire_auto_mapping_cost_route_and_generated_bindings_compile(self) -> None:
        # Reviewed static vocabulary: existing provider.rs enums, legacy
        # readmodel_gen field tables and emitted ReadModelBatch routes only.
        expected_vocab = {
            "type_field": [
                ("passengers", 0, "Passengers", "narrow_i32", "i32", "i32", False),
                ("size_limit", 1, "SizeLimit", "f64_bits", "f64", "f64", False),
                ("cost", 2, "Cost", "narrow_i32", "i32", "i32", False),
                ("strength", 3, "Strength", "narrow_i32", "i32", "i32", False),
                ("speed", 4, "Speed", "narrow_i32", "i32", "i32", False),
                ("sight", 5, "Sight", "narrow_i32", "i32", "i32", False),
                ("tech_level", 6, "TechLevel", "narrow_i32", "i32", "i32", False),
                ("points", 7, "Points", "narrow_i32", "i32", "i32", False),
                ("insignificant", 8, "Insignificant", "bool_nonzero", "bool", "bool", False),
                ("dont_score", 9, "DontScore", "bool_nonzero", "bool", "bool", False),
            ],
            "weapon_field": [
                ("damage", 0, "Damage", "narrow_i32", "i32", "i32", False),
                ("range_leptons", 1, "RangeLeptons", "narrow_i32", "i32", "i32", False),
                ("rof", 2, "Rof", "narrow_i32", "i32", "i32", False),
                ("burst", 3, "Burst", "narrow_i32", "i32", "i32", False),
                ("speed", 4, "Speed", "narrow_i32", "i32", "i32", False),
                ("minimum_range_leptons", 5, "MinimumRangeLeptons", "narrow_i32", "i32", "i32", False),
                ("ambient_damage", 6, "AmbientDamage", "narrow_i32", "i32", "i32", False),
                ("rad_level", 7, "RadLevel", "narrow_i32", "i32", "i32", False),
                ("warhead_name_hash", 8, "WarheadNameHash", "raw_u64", "u64", "u64", False),
                ("projectile_name_hash", 9, "ProjectileNameHash", "raw_u64", "u64", "u64", False),
                ("no_money_no_talk", 10, "NoMoneyNoTalk", "narrow_i32", "i32", "i32", False),
                ("dont_need_money", 11, "DontNeedMoney", "bool_nonzero", "bool", "bool", False),
            ],
            "warhead_field": [
                ("cell_spread_f64", 0, "CellSpreadF64", "f64_bits", "f64", "f64", False),
                ("cell_inset_f32", 1, "CellInsetF32", "f64_bits", "f64", "f32", False),
                ("percent_at_max_f64", 2, "PercentAtMaxF64", "f64_bits", "f64", "f64", False),
                ("inf_death", 3, "InfDeath", "narrow_i32", "i32", "i32", False),
                ("wall", 4, "Wall", "bool_nonzero", "bool", "bool", False),
                ("wood", 5, "Wood", "bool_nonzero", "bool", "bool", False),
                ("fire", 6, "Fire", "bool_nonzero", "bool", "bool", False),
                ("rocker", 7, "Rocker", "bool_nonzero", "bool", "bool", False),
                ("direct_rocker", 8, "DirectRocker", "bool_nonzero", "bool", "bool", False),
                ("conventional", 9, "Conventional", "bool_nonzero", "bool", "bool", False),
                ("penetrates_bunker", 10, "PenetratesBunker", "bool_nonzero", "bool", "bool", False),
                ("prone_damage_f64", 11, "ProneDamageF64", "f64_bits", "f64", "f64", False),
            ],
            "art_presence": [
                ("cameo", 0, "Cameo", "bool_nonzero", "bool", "Option", True),
                ("alt_cameo", 1, "AltCameo", "bool_nonzero", "bool", "Option", True),
                ("cameo_pcx", 2, "CameoPcx", "bool_nonzero", "bool", "Option", True),
                ("alt_cameo_pcx", 3, "AltCameoPcx", "bool_nonzero", "bool", "Option", True),
                ("cameo_picture", 4, "CameoPicture", "bool_nonzero", "bool", "Option", True),
                ("alt_cameo_picture", 5, "AltCameoPicture", "bool_nonzero", "bool", "Option", True),
            ],
            "projectile_field": [
                ("type_name_hash", 0, "TypeNameHash", "raw_u64", "u64", "u64", False),
                ("position_x", 1, "PositionX", "narrow_i32", "i32", "i32", False),
                ("position_y", 2, "PositionY", "narrow_i32", "i32", "i32", False),
                ("position_z", 3, "PositionZ", "narrow_i32", "i32", "i32", False),
                ("velocity_x", 4, "VelocityX", "f64_bits", "f64", "f64", False),
                ("velocity_y", 5, "VelocityY", "f64_bits", "f64", "f64", False),
                ("velocity_z", 6, "VelocityZ", "f64_bits", "f64", "f64", False),
                ("speed_leptons_per_frame", 7, "SpeedLeptonsPerFrame", "narrow_u16", "u16", "u16", False),
                ("base_damage", 8, "BaseDamage", "narrow_i32", "i32", "i32", False),
                ("area_damage", 9, "AreaDamage", "narrow_i32", "i32", "i32", False),
                ("warhead_name_hash", 10, "WarheadNameHash", "raw_u64", "u64", "u64", False),
                ("arm_timer_remaining", 11, "ArmTimerRemaining", "narrow_i32", "i32", "i32", False),
                ("arm_timer_duration", 12, "ArmTimerDuration", "narrow_i32", "i32", "i32", False),
                ("source_id", 13, "SourceId", "raw_u64", "u64", "u64", False),
                ("on_bridge", 14, "OnBridge", "bool_nonzero", "bool", "bool", False),
                ("tracks_target", 15, "TracksTarget", "bool_nonzero", "bool", "bool", False),
            ],
            "anim_field": [
                ("type_name_hash", 0, "TypeNameHash", "raw_u64", "u64", "u64", False),
                ("world_x", 1, "WorldX", "narrow_i32", "i32", "i32", False),
                ("world_y", 2, "WorldY", "narrow_i32", "i32", "i32", False),
                ("world_z", 3, "WorldZ", "narrow_i32", "i32", "i32", False),
                ("current_frame", 4, "CurrentFrame", "narrow_i32", "i32", "i32", False),
                ("frame_step", 5, "FrameStep", "narrow_i32", "i32", "i32", False),
                ("delay_remaining", 6, "DelayRemaining", "narrow_i32", "i32", "i32", False),
                ("rate_reload", 7, "RateReload", "narrow_u16", "u16", "u16", False),
                ("loop_remaining", 8, "LoopRemaining", "narrow_u8", "u8", "u8", False),
                ("effective_end", 9, "EffectiveEnd", "narrow_i32", "i32", "i32", False),
                ("effective_loop_end", 10, "EffectiveLoopEnd", "narrow_i32", "i32", "i32", False),
                ("z_adjust", 11, "ZAdjust", "narrow_i32", "i32", "i32", False),
                ("draw_flags", 12, "DrawFlags", "narrow_u32", "u32", "u32", False),
                ("inactive", 13, "Inactive", "bool_nonzero", "bool", "bool", False),
                ("paused", 14, "Paused", "bool_nonzero", "bool", "bool", False),
                ("completed", 15, "Completed", "bool_nonzero", "bool", "bool", False),
            ],
            "map_cell_field": [
                ("map_width", 0, "MapWidth", "narrow_u16", "u16", "u16", False),
                ("map_height", 1, "MapHeight", "narrow_u16", "u16", "u16", False),
                ("land_type", 2, "LandType", "narrow_u8", "u8", "u8", False),
                ("base_land_type", 3, "BaseLandType", "narrow_u8", "u8", "u8", False),
                ("slope_type", 4, "SlopeType", "narrow_u8", "u8", "u8", False),
                ("template_height", 5, "TemplateHeight", "narrow_u8", "u8", "u8", False),
                ("height_in_pixels", 6, "HeightInPixels", "narrow_i32", "i32", "i8", False),
                ("level", 7, "Level", "narrow_u8", "u8", "u8", False),
                ("zone_type", 8, "ZoneType", "narrow_u8", "u8", "u8", False),
                ("ground_walk_blocked", 9, "GroundWalkBlocked", "bool_nonzero", "bool", "bool", False),
                ("base_ground_walk_blocked", 10, "BaseGroundWalkBlocked", "bool_nonzero", "bool", "bool", False),
                ("base_build_blocked", 11, "BaseBuildBlocked", "bool_nonzero", "bool", "bool", False),
                ("overlay_blocks", 12, "OverlayBlocks", "bool_nonzero", "bool", "bool", False),
                ("outside_playfield", 13, "OutsidePlayfield", "bool_nonzero", "bool", "bool", False),
                ("has_bridge_deck", 14, "HasBridgeDeck", "bool_nonzero", "bool", "bool", False),
                ("bridge_walkable", 15, "BridgeWalkable", "bool_nonzero", "bool", "bool", False),
                ("bridge_transition", 16, "BridgeTransition", "bool_nonzero", "bool", "bool", False),
                ("bridge_deck_level", 17, "BridgeDeckLevel", "narrow_u8", "u8", "u8", False),
                ("bridge_flags", 18, "BridgeFlags", "narrow_u32", "u32", "u32", False),
                ("final_tile_index", 19, "FinalTileIndex", "narrow_i32", "i32", "i32", False),
                ("final_sub_tile", 20, "FinalSubTile", "narrow_u8", "u8", "u8", False),
            ],
        }
        vocab = self.coverage["typed_wire_runtime"]["families"]
        self.assertEqual([family["binding"] for family in vocab], list(expected_vocab))
        expected_headers = {
            "type_field": ("TypeField", 2, "type", "read_type_field", "TypeField"),
            "weapon_field": ("WeaponField", 3, "type", "read_weapon_field", "WeaponField"),
            "warhead_field": ("WarheadField", 4, "type", "read_warhead_field", "WarheadField"),
            "art_presence": ("ArtPresence", 8, "type", "read_art_presence", "ArtField"),
            "projectile_field": ("ProjectileField", 5, "subject", "read_projectile_field", "ProjectileField"),
            "anim_field": ("AnimField", 6, "subject", "read_anim_field", "AnimField"),
            "map_cell_field": ("MapCellField", 7, "cell", "read_map_cell_field", "MapCellField"),
        }
        for family in vocab:
            expected_family, expected_id, expected_resolver, expected_method, expected_rust_enum = expected_headers[family["binding"]]
            self.assertEqual(
                (family["family"], family["wire_family_id"], family["resolver"], family["provider_method"]),
                (expected_family, expected_id, expected_resolver, expected_method),
            )
            static_def = inventory_gen.TYPED_WIRE_FAMILIES[family["binding"]]
            self.assertEqual(static_def["rust_enum"], expected_rust_enum)
            self.assertEqual(static_def["rust_constructor"], family["binding"])
            actual_fields = [
                (field["name"], field["field_id"], field["variant"], field["conversion"], field["wire_type"], field["extracted_type"], field["presence_only"])
                for field in family["fields"]
            ]
            self.assertEqual(actual_fields, expected_vocab[family["binding"]], family["binding"])
        self.assertEqual(inventory_gen.TYPED_WIRE_ROOT_FAMILIES, {
            "vera20k_core::rules::object_type::ObjectType": "type_field",
            "vera20k_core::rules::weapon_type::WeaponType": "weapon_field",
            "vera20k_core::rules::warhead_type::WarheadType": "warhead_field",
            "vera20k_core::rules::art_data::ArtEntry": "art_presence",
            "vera20k_core::sim::projectile::Projectile": "projectile_field",
            "vera20k_core::sim::anim_class::object::AnimObject": "anim_field",
            "vera20k_core::map::resolved_terrain::ResolvedTerrainCell": "map_cell_field",
            "vera20k_core::map::resolved_terrain::ResolvedTerrainGrid": "map_cell_field",
        })
        # Per-family actual executable routes and model unbound fields.
        self.assertEqual(self.coverage["typed_wire_runtime"]["routes_by_family"], {
            "type_field": {"model": "ObjectType", "models": ["ObjectType"], "auto": 10, "executable": 10, "rejected": 0, "unmapped": 0, "by_model": {"ObjectType": {"auto": 10, "executable": 10, "rejected": 0}}},
            "weapon_field": {"model": "WeaponType", "models": ["WeaponType"], "auto": 10, "executable": 10, "rejected": 0, "unmapped": 2, "by_model": {"WeaponType": {"auto": 10, "executable": 10, "rejected": 0}}},
            "warhead_field": {"model": "WarheadType", "models": ["WarheadType"], "auto": 12, "executable": 12, "rejected": 0, "unmapped": 0, "by_model": {"WarheadType": {"auto": 12, "executable": 12, "rejected": 0}}},
            "art_presence": {"model": "ArtEntry", "models": ["ArtEntry"], "auto": 2, "executable": 2, "rejected": 0, "unmapped": 4, "by_model": {"ArtEntry": {"auto": 2, "executable": 2, "rejected": 0}}},
            "projectile_field": {"model": "Projectile", "models": ["Projectile"], "auto": 4, "executable": 4, "rejected": 0, "unmapped": 12, "by_model": {"Projectile": {"auto": 4, "executable": 4, "rejected": 0}}},
            "anim_field": {"model": "Anim", "models": ["Anim"], "auto": 5, "executable": 5, "rejected": 0, "unmapped": 11, "by_model": {"Anim": {"auto": 5, "executable": 5, "rejected": 0}}},
            "map_cell_field": {"model": "MapCell", "models": ["MapCell", "Terrain"], "auto": 21, "executable": 21, "rejected": 0, "unmapped": 0, "by_model": {"MapCell": {"auto": 19, "executable": 19, "rejected": 0}, "Terrain": {"auto": 2, "executable": 2, "rejected": 0}}},
        })
        expected_bound = {
            "ObjectType": {
                "passengers": ("type_field", "TypeField", 0, "narrow_i32", "int", "i32"),
                "size_limit": ("type_field", "TypeField", 1, "f64_bits", "double", "f64"),
                "cost": ("type_field", "TypeField", 2, "narrow_i32", "int", "i32"),
                "strength": ("type_field", "TypeField", 3, "narrow_i32", "int", "i32"),
                "speed": ("type_field", "TypeField", 4, "narrow_i32", "int", "i32"),
                "sight": ("type_field", "TypeField", 5, "narrow_i32", "int", "i32"),
                "tech_level": ("type_field", "TypeField", 6, "narrow_i32", "int", "i32"),
                "points": ("type_field", "TypeField", 7, "narrow_i32", "int", "i32"),
                "insignificant": ("type_field", "TypeField", 8, "bool_nonzero", "bool", "bool"),
                "dont_score": ("type_field", "TypeField", 9, "bool_nonzero", "bool", "bool"),
            },
            "WeaponType": {
                "damage": ("weapon_field", "WeaponField", 0, "narrow_i32", "int", "i32"),
                "range_leptons": ("weapon_field", "WeaponField", 1, "narrow_i32", "int", "i32"),
                "rof": ("weapon_field", "WeaponField", 2, "narrow_i32", "int", "i32"),
                "burst": ("weapon_field", "WeaponField", 3, "narrow_i32", "int", "i32"),
                "speed": ("weapon_field", "WeaponField", 4, "narrow_i32", "int", "i32"),
                "minimum_range_leptons": ("weapon_field", "WeaponField", 5, "narrow_i32", "int", "i32"),
                "ambient_damage": ("weapon_field", "WeaponField", 6, "narrow_i32", "int", "i32"),
                "rad_level": ("weapon_field", "WeaponField", 7, "narrow_i32", "int", "i32"),
                "no_money_no_talk": ("weapon_field", "WeaponField", 10, "narrow_i32", "int", "i32"),
                "dont_need_money": ("weapon_field", "WeaponField", 11, "bool_nonzero", "bool", "bool"),
            },
            "WarheadType": {
                "cell_spread_f64": ("warhead_field", "WarheadField", 0, "f64_bits", "double", "f64"),
                "cell_inset_f32": ("warhead_field", "WarheadField", 1, "f64_bits", "double", "f64"),
                "percent_at_max_f64": ("warhead_field", "WarheadField", 2, "f64_bits", "double", "f64"),
                "inf_death": ("warhead_field", "WarheadField", 3, "narrow_i32", "int", "i32"),
                "wall": ("warhead_field", "WarheadField", 4, "bool_nonzero", "bool", "bool"),
                "wood": ("warhead_field", "WarheadField", 5, "bool_nonzero", "bool", "bool"),
                "fire": ("warhead_field", "WarheadField", 6, "bool_nonzero", "bool", "bool"),
                "rocker": ("warhead_field", "WarheadField", 7, "bool_nonzero", "bool", "bool"),
                "direct_rocker": ("warhead_field", "WarheadField", 8, "bool_nonzero", "bool", "bool"),
                "conventional": ("warhead_field", "WarheadField", 9, "bool_nonzero", "bool", "bool"),
                "penetrates_bunker": ("warhead_field", "WarheadField", 10, "bool_nonzero", "bool", "bool"),
                "prone_damage_f64": ("warhead_field", "WarheadField", 11, "f64_bits", "double", "f64"),
            },
            "ArtEntry": {
                "cameo": ("art_presence", "ArtPresence", 0, "bool_nonzero", "bool", "bool"),
                "alt_cameo": ("art_presence", "ArtPresence", 1, "bool_nonzero", "bool", "bool"),
            },
            "Projectile": {
                "source_id": ("projectile_field", "ProjectileField", 13, "raw_u64", "ulong", "u64"),
                "speed_leptons_per_frame": ("projectile_field", "ProjectileField", 7, "narrow_u16", "ushort", "u16"),
                "tracks_target": ("projectile_field", "ProjectileField", 15, "bool_nonzero", "bool", "bool"),
                "on_bridge": ("projectile_field", "ProjectileField", 14, "bool_nonzero", "bool", "bool"),
            },
            "Anim": {
                "draw_flags": ("anim_field", "AnimField", 12, "narrow_u32", "uint", "u32"),
                "z_adjust": ("anim_field", "AnimField", 11, "narrow_i32", "int", "i32"),
                "effective_end": ("anim_field", "AnimField", 9, "narrow_i32", "int", "i32"),
                "effective_loop_end": ("anim_field", "AnimField", 10, "narrow_i32", "int", "i32"),
                "completed": ("anim_field", "AnimField", 15, "bool_nonzero", "bool", "bool"),
            },
            "MapCell": {
                "final_tile_index": ("map_cell_field", "MapCellField", 19, "narrow_i32", "int", "i32"),
                "final_sub_tile": ("map_cell_field", "MapCellField", 20, "narrow_u8", "byte", "u8"),
                "level": ("map_cell_field", "MapCellField", 7, "narrow_u8", "byte", "u8"),
                "land_type": ("map_cell_field", "MapCellField", 2, "narrow_u8", "byte", "u8"),
                "slope_type": ("map_cell_field", "MapCellField", 4, "narrow_u8", "byte", "u8"),
                "template_height": ("map_cell_field", "MapCellField", 5, "narrow_u8", "byte", "u8"),
                "height_in_pixels": ("map_cell_field", "MapCellField", 6, "narrow_i32", "int", "i32"),
                "ground_walk_blocked": ("map_cell_field", "MapCellField", 9, "bool_nonzero", "bool", "bool"),
                "overlay_blocks": ("map_cell_field", "MapCellField", 12, "bool_nonzero", "bool", "bool"),
                "outside_playfield": ("map_cell_field", "MapCellField", 13, "bool_nonzero", "bool", "bool"),
                "zone_type": ("map_cell_field", "MapCellField", 8, "narrow_u8", "byte", "u8"),
                "base_ground_walk_blocked": ("map_cell_field", "MapCellField", 10, "bool_nonzero", "bool", "bool"),
                "base_build_blocked": ("map_cell_field", "MapCellField", 11, "bool_nonzero", "bool", "bool"),
                "base_land_type": ("map_cell_field", "MapCellField", 3, "narrow_u8", "byte", "u8"),
                "has_bridge_deck": ("map_cell_field", "MapCellField", 14, "bool_nonzero", "bool", "bool"),
                "bridge_walkable": ("map_cell_field", "MapCellField", 15, "bool_nonzero", "bool", "bool"),
                "bridge_transition": ("map_cell_field", "MapCellField", 16, "bool_nonzero", "bool", "bool"),
                "bridge_deck_level": ("map_cell_field", "MapCellField", 17, "narrow_u8", "byte", "u8"),
                "bridge_flags": ("map_cell_field", "MapCellField", 18, "narrow_u32", "uint", "u32"),
            },
            "Terrain": {
                "width": ("map_cell_field", "MapCellField", 0, "narrow_u16", "ushort", "u16"),
                "height": ("map_cell_field", "MapCellField", 1, "narrow_u16", "ushort", "u16"),
            },
        }
        expected_model_counts = {
            "Techno": (51, 7, 44),
            "ObjectType": (361, 10, 351),
            "WeaponType": (66, 10, 56),
            "WarheadType": (60, 12, 48),
            "ArtEntry": (29, 2, 27),
            "Projectile": (13, 4, 9),
            "Anim": (17, 5, 12),
            "MapCell": (36, 19, 17),
            "Terrain": (7, 2, 5),
        }
        expected_targets = {
            "ObjectType": "type", "WeaponType": "type", "WarheadType": "type", "ArtEntry": "type",
            "Projectile": "subject", "Anim": "subject", "MapCell": "cell", "Terrain": "cell",
        }
        expected_wire_fields = {("Terrain", "width"): "map_width", ("Terrain", "height"): "map_height"}
        models = {model["canonical"]: model for model in self.schema["models"]}
        for canonical, expected_fields in expected_bound.items():
            model = models[canonical]
            expected_target = expected_targets[canonical]
            self.assertEqual(model["target"], expected_target)
            self.assertEqual(
                (len(model["fields"]), sum(1 for f in model["fields"] if f["executable"]),
                 sum(1 for f in model["fields"] if f["binding"] == "deferred")),
                expected_model_counts[canonical], canonical,
            )
            bound_fields = {
                f["name"]: f for f in model["fields"] if f["binding"] in inventory_gen.TYPED_WIRE_FAMILIES
            }
            self.assertEqual(set(bound_fields), set(expected_fields), canonical)
            for name, expected_tuple in expected_fields.items():
                field = bound_fields[name]
                self.assertIs(type(field["executable"]), bool)
                self.assertTrue(field["executable"], f"{canonical}.{name}")
                self.assertEqual(
                    (field["binding"], field["family"], field["wire_field_id"], field["conversion"], field["cs_type"], field["rust_type"]),
                    expected_tuple, f"{canonical}.{name}",
                )
                self.assertEqual(
                    (field["route"], field["resolver"], field["property"], field["property_id"], field["reason"]),
                    ("auto", expected_target, None, None, None), f"{canonical}.{name}",
                )
                self.assertEqual(field["wire_field"], expected_wire_fields.get((canonical, name), name))
                self.assertEqual(field["presence_only"], canonical == "ArtEntry")
        for canonical in ("Techno",):
            model = models[canonical]
            self.assertEqual(
                (len(model["fields"]), sum(1 for f in model["fields"] if f["executable"]),
                 sum(1 for f in model["fields"] if f["binding"] == "deferred")),
                expected_model_counts[canonical], canonical,
            )
        # Entity Reader auto-matching never leaks onto live projectile/anim
        # subject models that share the generic subject target key. Projectile
        # has an extracted `target` getter, but Reader property `Target` (26) is
        # an entity-subject read and stays unbound here.
        projectile_target = next(f for f in models["Projectile"]["fields"] if f["name"] == "target")
        self.assertEqual(
            (projectile_target["binding"], projectile_target["family"], projectile_target["executable"],
             projectile_target["route"], projectile_target["reason"]),
            ("deferred", None, False, "deferred", "unbound:no-executable-public-inventory-read-route")
        )
        self.assertFalse(any(f["binding"] == "reader" for f in models["Projectile"]["fields"] + models["Anim"]["fields"]))
        self.assertEqual(sum(1 for m in self.schema["models"] for f in m["fields"] if f["binding"] == "reader"), 7)
        # Reviewed map-cell widening: extracted i8 getter `height_in_pixels` is
        # losslessly widened by the existing narrow_i32 conversion to i32.
        height_px = next(f for f in models["MapCell"]["fields"] if f["name"] == "height_in_pixels")
        self.assertEqual(
            (height_px["source_member"], height_px["cs_type"], height_px["rust_type"], height_px["conversion"],
             height_px["wire_field"], height_px["wire_field_id"], height_px["resolver"], height_px["executable"]),
            ("height_in_pixels", "int", "i32", "narrow_i32", "height_in_pixels", 6, "cell", True),
        )
        hp_entry = next(e for e in inventory_gen.TYPED_WIRE_FAMILIES["map_cell_field"]["fields"] if e["name"] == "height_in_pixels")
        self.assertEqual((hp_entry["extracted_type"], hp_entry["wire_type"], hp_entry.get("widening")), ("i8", "i32", True))
        self.assertIn(("i8", "i32"), inventory_gen.REVIEWED_WIDENINGS)
        self.assertIn(("f32", "f64"), inventory_gen.REVIEWED_WIDENINGS)
        # Terrain is the internal grid companion: width/height map through the
        # reviewed alias vocabulary to MapCellField MapWidth/MapHeight.
        terrain_width = next(f for f in models["Terrain"]["fields"] if f["name"] == "width")
        terrain_height = next(f for f in models["Terrain"]["fields"] if f["name"] == "height")
        self.assertEqual(
            [(f["source_member"], f["wire_field"], f["wire_field_id"], f["family"], f["conversion"], f["executable"]) for f in (terrain_width, terrain_height)],
            [("width", "map_width", 0, "MapCellField", "narrow_u16", True),
             ("height", "map_height", 1, "MapCellField", "narrow_u16", True)],
        )
        width_entry = next(e for e in inventory_gen.TYPED_WIRE_FAMILIES["map_cell_field"]["fields"] if e["name"] == "map_width")
        self.assertEqual(width_entry.get("extracted_member"), "width")
        # Unmapped/missing wire fields are reported honestly and never generate
        # a field, route or request: 2 weapon composite hashes, 4 derived ART
        # presence fields, 12 composite projectile fields and 11 composite anim
        # runtime/world/hash fields.
        unmapped = self.coverage["typed_wire_runtime"]["unmapped_wire_fields"]
        unmapped_counts: dict[str, int] = {}
        for item in unmapped:
            unmapped_counts[item["family"]] = unmapped_counts.get(item["family"], 0) + 1
            self.assertEqual(item["reason"], "no-auto-eligible-extracted-member-on-selected-root")
            self.assertEqual(item["wire_field_id"], next(e["field_id"] for e in inventory_gen.TYPED_WIRE_FAMILIES[item["family"]]["fields"] if e["name"] == item["wire_field"]))
        self.assertEqual(unmapped_counts, {"weapon_field": 2, "art_presence": 4, "projectile_field": 12, "anim_field": 11})
        unmapped_names = {(item["family"], item["wire_field"]) for item in unmapped}
        self.assertEqual(
            {(item["family"], item["wire_field"]) for item in unmapped if item["family"] == "projectile_field"},
            {("projectile_field", n) for n in (
                "type_name_hash", "position_x", "position_y", "position_z", "velocity_x", "velocity_y", "velocity_z",
                "base_damage", "area_damage", "warhead_name_hash", "arm_timer_remaining", "arm_timer_duration")},
        )
        self.assertEqual(
            {(item["family"], item["wire_field"]) for item in unmapped if item["family"] == "anim_field"},
            {("anim_field", n) for n in (
                "type_name_hash", "world_x", "world_y", "world_z", "current_frame", "frame_step", "delay_remaining",
                "rate_reload", "loop_remaining", "inactive", "paused")},
        )
        self.assertEqual(
            {(item["family"], item["wire_field"]) for item in unmapped if item["family"] == "art_presence"},
            {("art_presence", n) for n in ("cameo_pcx", "alt_cameo_pcx", "cameo_picture", "alt_cameo_picture")},
        )
        self.assertNotIn(("map_cell_field", "map_width"), unmapped_names)
        # Reviewed cell_inset_f32 entry: OreoPort widens the native f32 to f64
        # before carrying its bits, so the existing F64Bits conversion yields a
        # lossless f64 (double) value; it is bound, not rejected.
        warhead_cell_inset = next(f for f in models["WarheadType"]["fields"] if f["name"] == "cell_inset_f32")
        self.assertEqual(
            (warhead_cell_inset["source_member"], warhead_cell_inset["binding"], warhead_cell_inset["family"],
             warhead_cell_inset["resolver"], warhead_cell_inset["wire_field"], warhead_cell_inset["wire_field_id"],
             warhead_cell_inset["conversion"], warhead_cell_inset["cs_type"], warhead_cell_inset["rust_type"],
             warhead_cell_inset["route"], warhead_cell_inset["executable"]),
            ("cell_inset_f32", "warhead_field", "WarheadField", "type", "cell_inset_f32", 1,
             "f64_bits", "double", "f64", "auto", True),
        )
        ci_entry = next(e for e in inventory_gen.TYPED_WIRE_FAMILIES["warhead_field"]["fields"] if e["name"] == "cell_inset_f32")
        self.assertEqual((ci_entry["extracted_type"], ci_entry["wire_type"], ci_entry.get("widening")), ("f32", "f64", True))
        self.assertEqual(self.coverage["typed_wire_runtime"]["rejected_mappings"], [])
        self.assertEqual(self.coverage["typed_wire_runtime"]["routes_by_family"]["warhead_field"]["rejected"], 0)
        warhead_record = (ROOT / INVENTORY_GENERATED / "WarheadTypeInventoryRecord.g.cs").read_text(encoding="utf-8")
        self.assertIn("    double CellInsetF32,\n    ReadStatus CellInsetF32Status,", warhead_record)
        # ArtEntry cameo family binds presence bools only, never the Option payload.
        art_record = (ROOT / INVENTORY_GENERATED / "ArtEntryInventoryRecord.g.cs").read_text(encoding="utf-8")
        self.assertIn("    bool Cameo,\n    ReadStatus CameoStatus,\n    bool AltCameo,\n    ReadStatus AltCameoStatus,", art_record)
        self.assertNotIn("Option", art_record)
        # C# descriptor for ObjectType.cost is a real TypeField provider route
        # (id 2, NarrowI32) and not a Deferred/Unsupported placeholder.
        descriptors = (ROOT / INVENTORY_GENERATED / "InventoryDescriptors.g.cs").read_text(encoding="utf-8")
        cost_line = "new ReadFieldRoute(ReadFieldCategory.Provider, ReadTargetField.TypeNameHash, ReadSourceFamily.TypeField, 2u, ReadConversion.NarrowI32),"
        self.assertIn(cost_line, descriptors)
        self.assertNotIn("// deferred: unbound:no-executable-public-inventory-read-route\n        " + cost_line, descriptors)
        self.assertIn("new ReadFieldRoute(ReadFieldCategory.Provider, ReadTargetField.TypeNameHash, ReadSourceFamily.WarheadField, 1u, ReadConversion.F64Bits),", descriptors)
        self.assertEqual(descriptors.count("ReadTargetField.TypeNameHash, ReadSourceFamily.TypeField"), 10)
        self.assertEqual(descriptors.count("ReadTargetField.TypeNameHash, ReadSourceFamily.WeaponField"), 10)
        self.assertEqual(descriptors.count("ReadTargetField.TypeNameHash, ReadSourceFamily.WarheadField"), 12)
        self.assertEqual(descriptors.count("ReadTargetField.TypeNameHash, ReadSourceFamily.ArtPresence"), 2)
        self.assertEqual(descriptors.count("ReadTargetField.Subject, ReadSourceFamily.ProjectileField"), 4)
        self.assertEqual(descriptors.count("ReadTargetField.Subject, ReadSourceFamily.AnimField"), 5)
        self.assertEqual(descriptors.count("ReadTargetField.CellX, ReadSourceFamily.MapCellField"), 21)
        self.assertNotIn("ReadTargetField.TypeNameHash, ReadSourceFamily.ProjectileField", descriptors)
        self.assertNotIn("ReadTargetField.TypeNameHash, ReadSourceFamily.MapCellField", descriptors)
        # C# batch builder sends the same real requests via the existing batch port.
        batch = (ROOT / INVENTORY_GENERATED / "InventoryBatch.g.cs").read_text(encoding="utf-8")
        self.assertIn("ReadSlotRequest.Provider(target, ReadSourceFamily.TypeField, 2u, ReadConversion.NarrowI32)", batch)
        self.assertIn("ReadSlotRequest.Provider(target, ReadSourceFamily.ArtPresence, 0u, ReadConversion.BoolNonzero)", batch)
        self.assertEqual(batch.count("ReadSlotRequest.Provider(target, "), 71)
        self.assertEqual(batch.count("ReadSourceFamily.Reader, "), 7)
        self.assertEqual(batch.count("ReadSourceFamily.TypeField, "), 10)
        self.assertEqual(batch.count("ReadSourceFamily.WeaponField, "), 10)
        self.assertEqual(batch.count("ReadSourceFamily.WarheadField, "), 12)
        self.assertEqual(batch.count("ReadSourceFamily.ArtPresence, "), 2)
        self.assertEqual(batch.count("ReadSourceFamily.ProjectileField, "), 4)
        self.assertEqual(batch.count("ReadSourceFamily.AnimField, "), 5)
        self.assertEqual(batch.count("ReadSourceFamily.MapCellField, "), 21)
        self.assertIn("ReadSlotRequest.Provider(target, ReadSourceFamily.WarheadField, 1u, ReadConversion.F64Bits)", batch)
        self.assertIn("ReadSlotRequest.Provider(target, ReadSourceFamily.ProjectileField, 13u, ReadConversion.RawU64)", batch)
        self.assertIn("ReadSlotRequest.Provider(target, ReadSourceFamily.AnimField, 12u, ReadConversion.NarrowU32)", batch)
        self.assertIn("ReadSlotRequest.Provider(target, ReadSourceFamily.MapCellField, 19u, ReadConversion.NarrowI32)", batch)
        self.assertIn("ReadSlotRequest.Provider(target, ReadSourceFamily.MapCellField, 0u, ReadConversion.NarrowU16)", batch)
        self.assertIn("internal static ObjectTypeInventoryRecord[] ReadObjectTypeInventory(ReadOnlySpan<ulong> typeNameHashes)", batch)
        self.assertIn("new ReadTarget(typeNameHash: typeNameHashes[index])", batch)
        self.assertIn("internal static ArtEntryInventoryRecord[] ReadArtEntryInventory(ReadOnlySpan<ulong> typeNameHashes)", batch)
        self.assertIn("internal static ProjectileInventoryRecord[] ReadProjectileInventory(ReadOnlySpan<ulong> subjects)", batch)
        self.assertIn("internal static AnimInventoryRecord[] ReadAnimInventory(ReadOnlySpan<ulong> subjects)", batch)
        self.assertIn("internal static MapCellInventoryRecord[] ReadMapCellInventory(ReadOnlySpan<ulong> cells)", batch)
        self.assertIn("internal static TerrainInventoryRecord[] ReadTerrainInventory(ReadOnlySpan<ulong> cells)", batch)
        self.assertIn("new ReadTarget(subject: subjects[index])", batch)
        cell_ctor = "new ReadTarget(cellX: (ushort)((cells[index] >> 32) & 0xFFFFUL), cellY: (ushort)(cells[index] & 0xFFFFUL))"
        self.assertEqual(batch.count(cell_ctor), 2)
        # Rust descriptors/fillers use the existing SourceSpec constructors and
        # Adapter::read_slot accessors; no typed enum variant is fabricated.
        rust_text = (ROOT / INVENTORY_RUST).read_text(encoding="utf-8")

        def runtime_source_index(canonical: str, name: str) -> int:
            return next(index for index, field in enumerate(models[canonical]["fields"]) if field["name"] == name)

        object_cost_source = runtime_source_index("ObjectType", "cost")
        warhead_cell_spread_source = runtime_source_index("WarheadType", "cell_spread_f64")
        warhead_cell_inset_source = runtime_source_index("WarheadType", "cell_inset_f32")
        art_cameo_source = runtime_source_index("ArtEntry", "cameo")
        projectile_source_source = runtime_source_index("Projectile", "source_id")
        anim_draw_source = runtime_source_index("Anim", "draw_flags")
        mapcell_land_source = runtime_source_index("MapCell", "land_type")
        terrain_width_source = runtime_source_index("Terrain", "width")
        for expected in (
            "SourceSpec::type_field(TypeField::Cost, Conversion::NarrowI32)",
            "SourceSpec::type_field(TypeField::SizeLimit, Conversion::F64Bits)",
            "SourceSpec::weapon_field(WeaponField::Damage, Conversion::NarrowI32)",
            "SourceSpec::weapon_field(WeaponField::DontNeedMoney, Conversion::BoolNonzero)",
            "SourceSpec::warhead_field(WarheadField::CellSpreadF64, Conversion::F64Bits)",
            "SourceSpec::warhead_field(WarheadField::CellInsetF32, Conversion::F64Bits)",
            "SourceSpec::warhead_field(WarheadField::InfDeath, Conversion::NarrowI32)",
            "SourceSpec::art_presence(ArtField::Cameo, Conversion::BoolNonzero)",
            "SourceSpec::art_presence(ArtField::AltCameo, Conversion::BoolNonzero)",
            "SourceSpec::projectile_field(ProjectileField::SourceId, Conversion::RawU64)",
            "SourceSpec::projectile_field(ProjectileField::SpeedLeptonsPerFrame, Conversion::NarrowU16)",
            "SourceSpec::projectile_field(ProjectileField::TracksTarget, Conversion::BoolNonzero)",
            "SourceSpec::anim_field(AnimField::DrawFlags, Conversion::NarrowU32)",
            "SourceSpec::anim_field(AnimField::ZAdjust, Conversion::NarrowI32)",
            "SourceSpec::anim_field(AnimField::Completed, Conversion::BoolNonzero)",
            "SourceSpec::map_cell_field(MapCellField::LandType, Conversion::NarrowU8)",
            "SourceSpec::map_cell_field(MapCellField::HeightInPixels, Conversion::NarrowI32)",
            "SourceSpec::map_cell_field(MapCellField::BridgeFlags, Conversion::NarrowU32)",
            "SourceSpec::map_cell_field(MapCellField::MapWidth, Conversion::NarrowU16)",
            "SourceSpec::map_cell_field(MapCellField::MapHeight, Conversion::NarrowU16)",
            f"adapter.read_slot(&target, &OBJECT_TYPE_INVENTORY_SOURCES[{object_cost_source}].source).to_i32()",
            f"adapter.read_slot(&target, &WARHEAD_TYPE_INVENTORY_SOURCES[{warhead_cell_spread_source}].source).to_f64()",
            f"adapter.read_slot(&target, &WARHEAD_TYPE_INVENTORY_SOURCES[{warhead_cell_inset_source}].source).to_f64()",
            f"adapter.read_slot(&target, &ART_ENTRY_INVENTORY_SOURCES[{art_cameo_source}].source).to_bool()",
            f"adapter.read_slot(&target, &PROJECTILE_INVENTORY_SOURCES[{projectile_source_source}].source).to_u64()",
            f"adapter.read_slot(&target, &ANIM_INVENTORY_SOURCES[{anim_draw_source}].source).to_u32()",
            f"adapter.read_slot(&target, &MAP_CELL_INVENTORY_SOURCES[{mapcell_land_source}].source).to_u8()",
            f"adapter.read_slot(&target, &TERRAIN_INVENTORY_SOURCES[{terrain_width_source}].source).to_u16()",
            "    pub(crate) cameo: bool,",
            "    pub(crate) alt_cameo: bool,",
            "    pub(crate) height_in_pixels: i32,",
            "    pub(crate) width: u16,",
            "    pub(crate) height: u16,",
            # Regression guard: a generated field named `target` must not shadow
            # the `target: ReadTarget` filler parameter used by later reads.
            "let (target_value, target_status) = (InventoryProjectileTarget::Entity, ReadStatus::Unsupported);",
            "        target: target_value,",
            "pub(crate) fn collect_map_cell_inventory(adapter: &Adapter<'_>, cells: &[(u16, u16)]) -> Vec<MapCellInventorySnapshot> {",
            "pub(crate) fn collect_terrain_inventory(adapter: &Adapter<'_>, cells: &[(u16, u16)]) -> Vec<TerrainInventorySnapshot> {",
        ):
            self.assertIn(expected, rust_text)
        # Guard: a typed family can never bind a model whose overlay resolver
        # targets the wrong key (these families resolve by type_name_hash).
        wrong_target = copy.deepcopy(self.overlay)
        next(model for model in wrong_target["models"] if model["canonical"] == "ObjectType")["target"] = "subject"
        with self.assertRaisesRegex(inventory_gen.InventoryGeneratorError, "requires overlay target 'type'"):
            inventory_gen.build_inventory_model(self.inventory, wrong_target, self.inventory_digest, self.overlay_digest)
        for canonical, wrong_value, expected_resolver in (
            ("Projectile", "type", "subject"),
            ("Anim", "cell", "subject"),
            ("MapCell", "subject", "cell"),
            ("Terrain", "type", "cell"),
            ("ArtEntry", "subject", "type"),
        ):
            wrong_target = copy.deepcopy(self.overlay)
            next(model for model in wrong_target["models"] if model["canonical"] == canonical)["target"] = wrong_value
            with self.assertRaisesRegex(inventory_gen.InventoryGeneratorError, f"requires overlay target '{expected_resolver}'"):
                inventory_gen.build_inventory_model(self.inventory, wrong_target, self.inventory_digest, self.overlay_digest)
        # A Reader binding may only target an extracted entity-subject root,
        # never the live projectile/anim subject models or cell models.
        wrong_reader = copy.deepcopy(self.overlay)
        wrong_reader["reader_bindings"].append({"property": "Target", "model": "Projectile", "member": "target", "conversion": "raw_i64"})
        with self.assertRaisesRegex(inventory_gen.InventoryGeneratorError, "requires an extracted entity-subject root"):
            inventory_gen.build_inventory_model(self.inventory, wrong_reader, self.inventory_digest, self.overlay_digest)
        # Build-time guard: only reviewed widenings may relax the exact scalar rule.
        self.assertEqual(inventory_gen.REVIEWED_WIDENINGS, frozenset({("i8", "i32"), ("f32", "f64")}))
        # Actual generated C# (legacy + Wave3 inventory outputs) compiles with the real csproj.
        full = gen.load_model(PROD_MODEL_DIR)
        operations = gen.load_operation_model(PROD_MODEL_DIR, {nt.name: nt for nt in full.newtypes})
        outputs = gen.render_outputs(full, operations, self.inventory, self.overlay, self.inventory_digest, self.overlay_digest)
        with tempfile.TemporaryDirectory(prefix="oreo_inv_wave3_") as tmp:
            out_root = Path(tmp)
            for rel, content in outputs.items():
                path = out_root / rel
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(content.encode("utf-8"))
            compile_generated_bindings(self, out_root)

    def test_extracted_layer_contracts_enums_deferrals_and_no_runtime_routes(self) -> None:
        extracted = self.schema["extracted"]
        self.assertEqual(len(extracted["structs"]), 1785)
        self.assertEqual(len({s["type_id"] for s in extracted["structs"]}), 1785)
        self.assertEqual({s["type_id"] for s in extracted["structs"]},
                         {t["id"] for t in self.inventory["types"] if t["kind"] == "struct"})

        def struct_named(name: str) -> dict:
            matches = [s for s in extracted["structs"] if s["name"] == name]
            self.assertEqual(len(matches), 1, f"expected one inspected struct name {name}")
            return matches[0]

        # All 593 extracted public enums are accounted for: 564 structurally
        # safe enums are emitted, 29 are deferred with explicit reasons.
        enum_type_ids = {t["id"] for t in self.inventory["types"] if t["kind"] == "enum"}
        generated_enum_ids = {e["type_id"] for e in extracted["enums"]}
        deferred_enum_ids = {e["type_id"] for e in extracted["deferred_enums"]}
        self.assertEqual(generated_enum_ids | deferred_enum_ids, enum_type_ids)
        self.assertFalse(generated_enum_ids & deferred_enum_ids)
        self.assertEqual(len(generated_enum_ids), 564)
        self.assertEqual(len(deferred_enum_ids), 29)
        self.assertTrue(all(e["reason"] in {
            "generic-enum-deferred", "enum-non-literal-or-mixed-discriminant", "variant-not-auto-eligible",
        } for e in extracted["deferred_enums"]))
        sound = next(e for e in extracted["deferred_enums"] if e["name"] == "SoundReferenceSource")
        self.assertEqual((sound["generics"], sound["reason"], sound["variants"]),
                         ("<'a>", "generic-enum-deferred", ["Processed"]))
        type_names = {t["id"]: t["name"] for t in self.inventory["types"] if t["kind"] == "enum"}
        self.assertEqual([e["type_id"] for e in extracted["enums"]], sorted(generated_enum_ids))
        for enum in extracted["enums"]:
            self.assertEqual(enum["name"], type_names[enum["type_id"]])
        # Every emitted enum is a faithful fieldless structural mirror: exact
        # variant order/names and extracted discriminants (or declaration order).
        members_by_owner: dict[str, list[dict]] = {}
        for member in self.inventory["members"]:
            members_by_owner.setdefault(member["owner"], []).append(member)
        for enum in extracted["enums"]:
            raw_variants = sorted(
                [m for m in members_by_owner.get(enum["type_id"], []) if m["kind"] == "variant"],
                key=lambda m: (m["file"], m["span"][0], m["span"][1], m["name"]),
            )
            self.assertTrue(raw_variants)
            self.assertEqual([v["name"] for v in enum["variants"]], [m["name"] for m in raw_variants], enum["name"])
            explicit_any = any(m.get("discriminant") is not None for m in raw_variants)
            for index, (raw, variant) in enumerate(zip(raw_variants, enum["variants"])):
                expected_value = int(raw["discriminant"]) if explicit_any else index
                self.assertEqual(variant["value"], expected_value, f"{enum['name']}.{variant['name']}")
                self.assertEqual(variant["explicit_discriminant"], explicit_any)
            self.assertEqual(enum["wire_binding"], "deferred")
            self.assertIs(enum["executable"], False)
        ability = next(e for e in extracted["enums"] if e["name"] == "Ability")
        self.assertEqual((ability["cs_name"], ability["rust_name"]), ("ExtractedAbility", "ExtractedAbility"))
        self.assertEqual({v["name"]: v["value"] for v in ability["variants"]}["C4"], 14)
        pip_scale = next(e for e in extracted["enums"] if e["name"] == "PipScale")
        self.assertEqual({v["name"]: v["value"] for v in pip_scale["variants"]},
                         {"Ammo": 1, "MindControl": 5, "None": 0, "Passengers": 3, "Power": 4, "Tiberium": 2})
        anim_layer = next(e for e in extracted["enums"] if e["name"] == "AnimLayer")
        self.assertEqual([(v["name"], v["value"]) for v in anim_layer["variants"]], [("Ground", 0), ("Top", 1), ("Other", 2)])
        # Complex named types are deferred, never fabricated as scalar fields.
        game_entity = struct_named("GameEntity")
        game_entity_deferred = {d["member"]: d["reason"] for d in game_entity["deferred_members"]}
        self.assertEqual(game_entity_deferred["health"], "non-scalar-return:named:Health")
        self.assertEqual(game_entity_deferred["owner"], "non-scalar-return:named:InternedId")
        self.assertEqual(game_entity_deferred["set_archive_target"], "mutating-receiver")
        self.assertEqual(game_entity_deferred["object_uses_voxel"], "associated-function")
        self.assertNotIn("health", {f["name"] for f in game_entity["fields"]})
        self.assertNotIn("owner", {f["name"] for f in game_entity["fields"]})
        # Methods are always deferred with the extractor's concrete reason.
        for struct in extracted["structs"]:
            for deferred in struct["deferred_members"]:
                if deferred["member_kind"] == "method":
                    self.assertIn(deferred["reason"], {"mutating-receiver", "associated-function", "cfg-conditional"})
        # A cfg-conditional struct keeps its declaration as an empty
        # structural record (cfg recorded) and all members stay deferred.
        warhead_ae = struct_named("WarheadAttachEffectRules")
        self.assertEqual(warhead_ae["cfg"], 'feature = "phobos"')
        self.assertEqual(warhead_ae["fields"], [])
        self.assertEqual(warhead_ae["deferred_member_count"], 15)
        self.assertEqual({d["reason"] for d in warhead_ae["deferred_members"]}, {"cfg-conditional"})
        # usize is an unsigned structural widening only; tuple-struct fields use
        # deterministic positional names and keep the extracted source member.
        ruleset_fields = {f["source_member"]: f for f in struct_named("RuleSet")["fields"]}
        voxel_count = ruleset_fields["voxel_anim_type_count"]
        self.assertEqual(
            (voxel_count["name"], voxel_count["cs_name"], voxel_count["source_type"], voxel_count["cs_type"], voxel_count["cs_type_nullable"], voxel_count["rust_type"], voxel_count["rust_type_optional"]),
            ("voxel_anim_type_count", "VoxelAnimTypeCount", "usize", "ulong", "ulong?", "u64", "Option<u64>"),
        )
        art_registry_fields = {f["source_member"]: f for f in struct_named("ArtRegistry")["fields"]}
        self.assertEqual((art_registry_fields["len"]["cs_type"], art_registry_fields["len"]["rust_type"]), ("ulong", "u64"))
        self.assertEqual({f["source_member"]: f["source_type"] for f in struct_named("GeneratedTechnoInit")["fields"]}["entity_index"], "usize")
        country_idx = struct_named("CountryIdx")["fields"]
        self.assertEqual([(f["name"], f["cs_name"], f["source_member"], f["member_kind"], f["cs_type"], f["rust_type"]) for f in country_idx],
                         [("field_0", "Field0", "0", "field", "ushort", "u16")])
        # Fieldless enum references use the extracted enum contract types.
        object_type_enum = {f["source_member"]: f for f in struct_named("ObjectType")["fields"]}
        self.assertEqual((object_type_enum["category"]["cs_type"], object_type_enum["category"]["rust_type"]),
                         ("ExtractedObjectCategory", "ExtractedObjectCategory"))
        self.assertEqual(object_type_enum["category"]["source_type"], "vera20k_core::rules::object_type::ObjectCategory")
        # C# and Rust declarations exist for every emitted type; structural layer
        # has no runtime route/descriptor/batch code.
        cs_text = (ROOT / INVENTORY_EXTRACTED).read_text(encoding="utf-8")
        rust_text = (ROOT / INVENTORY_RUST).read_text(encoding="utf-8")
        extracted_module = rust_text[rust_text.index("pub(crate) mod extracted {"):]
        for struct in extracted["structs"]:
            self.assertIn(f"internal readonly record struct {struct['cs_name']}(", cs_text)
            self.assertIn(f"    pub(crate) struct {struct['rust_name']} {{", extracted_module)
        for enum in extracted["enums"]:
            self.assertIn(f"internal enum {enum['cs_name']} : int", cs_text)
            self.assertIn(f"    pub(crate) enum {enum['rust_name']} {{", extracted_module)
        for forbidden in ("ReadFieldRoute", "ReadSourceFamily.Reader", "ReadSlotRequest", "ReadModelBatchRuntime", "BatchPort"):
            self.assertNotIn(forbidden, cs_text)
        self.assertNotIn("SourceSpec::reader", extracted_module)
        self.assertNotIn("Adapter", extracted_module)

    def test_fixture_added_public_getter_on_non_overlay_root_creates_extracted_field_and_status(self) -> None:
        inv, inv_digest = inventory_gen.load_inventory(INVENTORY_FIXTURES / "base_inventory.json")
        ov, ov_digest = inventory_gen.load_overlay(INVENTORY_FIXTURES / "overlay.json")
        base = inventory_gen.render_inventory(inv, ov, inv_digest, ov_digest)
        base_schema = json.loads(base[INVENTORY_SCHEMA])
        base_summary = base_schema["extracted"]["summary"]
        widget = next(s for s in base_schema["extracted"]["structs"] if s["name"] == "Widget")
        self.assertEqual(widget["fields"], [])
        self.assertEqual(base_summary["fields"], 2)
        self.assertIn("internal readonly record struct WidgetExtractedRecord(\n    ReadStatus Status = ReadStatus.Unsupported);", base[INVENTORY_EXTRACTED])
        # Only the fixture inventory JSON changes: add one public getter to the
        # unscoped (non-overlay-root) fixture type Widget. No generator, C# or
        # handwritten/test code is edited; rerunning the same pure render adds the
        # optional extracted property and its per-field status automatically.
        augmented = copy.deepcopy(inv)
        augmented["members"].append({
            "async": False, "cfg": None, "const": False, "doc": "Fixture widget count getter (primitive i32).",
            "eligibility": "auto", "file": "Oreo/src/ui/widget.rs",
            "id": "vera20k_core::ui::widget::Widget#widget_count", "kind": "getter",
            "mutating": False, "name": "widget_count", "owner": "vera20k_core::ui::widget::Widget",
            "owner_name": "Widget", "params": [], "reason": None, "receiver": "&self",
            "returns": {"display": "i32", "kind": "primitive", "name": "i32"},
            "span": [8, 5], "unsafe": False, "visibility": "public",
        })
        aug_digest = hashlib.sha256(json.dumps(augmented, sort_keys=True).encode("utf-8")).hexdigest()
        aug = inventory_gen.render_inventory(augmented, ov, aug_digest, ov_digest)
        aug_schema = json.loads(aug[INVENTORY_SCHEMA])
        aug_summary = aug_schema["extracted"]["summary"]
        widget_aug = next(s for s in aug_schema["extracted"]["structs"] if s["name"] == "Widget")
        self.assertEqual(len(widget_aug["fields"]), 1)
        new_field = widget_aug["fields"][0]
        self.assertEqual(
            (new_field["name"], new_field["cs_name"], new_field["status_name"], new_field["status_cs_name"],
             new_field["source_member"], new_field["source_member_id"], new_field["member_kind"],
             new_field["cs_type"], new_field["cs_type_nullable"], new_field["rust_type"], new_field["rust_type_optional"],
             new_field["binding"], new_field["route"], new_field["executable"], new_field["value_optional"]),
            ("widget_count", "WidgetCount", "widget_count_status", "WidgetCountStatus",
             "widget_count", "vera20k_core::ui::widget::Widget#widget_count", "getter",
             "int", "int?", "i32", "Option<i32>", "structural", "none", False, True),
        )
        self.assertEqual(new_field["runtime_status"], "deferred")
        self.assertEqual(new_field["runtime_reason"], "structural-contract-only-no-executable-runtime-route")
        self.assertEqual((aug_summary["fields"], aug_summary["field_statuses"], aug_summary["unbound_fields"]), (3, 3, 3))
        self.assertEqual(aug_summary["fields"], base_summary["fields"] + 1)
        self.assertEqual(aug_summary["deferred_members"], base_summary["deferred_members"])
        # C# extracted record gains nullable typed property + status companion.
        self.assertIn(
            "internal readonly record struct WidgetExtractedRecord(\n"
            "    int? WidgetCount = null,\n"
            "    ReadStatus WidgetCountStatus = ReadStatus.Unsupported,\n"
            "    ReadStatus Status = ReadStatus.Unsupported);",
            aug[INVENTORY_EXTRACTED],
        )
        # Rust extracted struct gains Option<i32> + ReadStatus companion.
        rust_module = aug[INVENTORY_RUST][aug[INVENTORY_RUST].index("pub(crate) mod extracted {"):]
        self.assertIn("    pub(crate) struct WidgetExtracted {", rust_module)
        self.assertIn("        pub(crate) widget_count: Option<i32>,", rust_module)
        self.assertIn("        pub(crate) widget_count_status: ReadStatus,", rust_module)
        # The overlay runtime layer and all non-extracted inventory outputs are untouched.
        for key in ("models", "enums", "raw_id_enums", "registries"):
            self.assertEqual(aug_schema[key], base_schema[key], key)
        changed = changed_paths(base, aug)
        self.assertTrue(changed <= set(base))
        # Existing overlay-generated C# files only gain the new inventory digest in
        # their provenance header; their declarations and statuses stay identical.
        for rel in changed - {INVENTORY_SCHEMA, INVENTORY_DOCS, INVENTORY_RUST, INVENTORY_EXTRACTED}:
            self.assertTrue(rel.endswith(".g.cs"), rel)
            self.assertEqual(base[rel].split("\n", 1)[1], aug[rel].split("\n", 1)[1], rel)
        # Higher-level generator run: only the four inventory artifacts change;
        # every legacy generated output including Rust module wiring stays byte-identical.
        full = gen.load_model(PROD_MODEL_DIR)
        operations = gen.load_operation_model(PROD_MODEL_DIR, {nt.name: nt for nt in full.newtypes})
        outputs_base = gen.render_outputs(full, operations, inv, ov, inv_digest, ov_digest)
        outputs_aug = gen.render_outputs(full, operations, augmented, ov, aug_digest, ov_digest)
        legacy = gen.generate_outputs(PROD_MODEL_DIR)
        full_changed = changed_paths(outputs_base, outputs_aug)
        self.assertEqual(full_changed & set(legacy), set())
        self.assertTrue(full_changed <= set(outputs_base) - set(legacy))
        for rel, content in legacy.items():
            if rel == RUST_MOD:
                self.assertEqual(outputs_aug[rel], content.replace("pub mod source_table;\n", "pub mod source_table;\npub mod inventory_model;\n"))
            else:
                self.assertEqual(outputs_aug[rel], content, f"legacy generated output changed: {rel}")
        # Deterministic rerun of the augmented fixture.
        self.assertEqual(aug, inventory_gen.render_inventory(augmented, ov, aug_digest, ov_digest))

    def test_payload_generic_cfg_enum_references_and_type_name_collisions(self) -> None:
        inv, _ = inventory_gen.load_inventory(INVENTORY_FIXTURES / "base_inventory.json")
        ov, ov_digest = inventory_gen.load_overlay(INVENTORY_FIXTURES / "overlay.json")

        def make_type(tid: str, name: str, kind: str, file: str, line: int, *, generics: str = "", cfg: str | None = None) -> dict:
            return {
                "id": tid, "name": name, "kind": kind, "visibility": "public", "file": file,
                "span": [line, 1], "doc": f"Synthetic {name}.", "generics": generics, "cfg": cfg,
            }

        def make_member(owner: str, owner_name: str, name: str, kind: str, returns: dict, span: list, *,
                        receiver: str = "none", eligibility: str = "auto", reason: str | None = None,
                        params: list | None = None, discriminant: str | None = None, cfg: str | None = None,
                        file: str = "Oreo/src/rules/fixture_extracted.rs") -> dict:
            row = {
                "id": f"{owner}#{name}", "owner": owner, "owner_name": owner_name, "name": name,
                "kind": kind, "visibility": "public", "receiver": receiver, "returns": returns,
                "params": params or [], "unsafe": False, "const": False, "async": False,
                "mutating": False, "cfg": cfg, "doc": f"Synthetic {name}.", "file": file,
                "span": span, "eligibility": eligibility, "reason": reason,
            }
            if kind == "variant":
                row["discriminant"] = discriminant
            return row

        def fieldless(owner_name: str) -> dict:
            return {"kind": "other", "name": owner_name, "display": owner_name}

        augmented = copy.deepcopy(inv)
        enum_payload = "vera20k_core::rules::fixture_a::PayloadEnum"
        enum_generic = "vera20k_core::rules::fixture_a::GenericEnum"
        enum_user = "vera20k_core::rules::fixture_a::EnumUser"
        dup_a = "vera20k_core::rules::fixture_a::Duplicate"
        dup_b = "vera20k_core::rules::fixture_b::Duplicate"
        cfg_struct = "vera20k_core::rules::fixture_a::CfgStruct"
        augmented["types"] += [
            make_type(enum_payload, "PayloadEnum", "enum", "Oreo/src/rules/fixture_a.rs", 1),
            make_type(enum_generic, "GenericEnum", "enum", "Oreo/src/rules/fixture_a.rs", 10, generics="<'a>"),
            make_type(enum_user, "EnumUser", "struct", "Oreo/src/rules/fixture_a.rs", 20),
            make_type(dup_a, "Duplicate", "struct", "Oreo/src/rules/fixture_a.rs", 30),
            make_type(dup_b, "Duplicate", "struct", "Oreo/src/rules/fixture_b.rs", 30),
            make_type(cfg_struct, "CfgStruct", "struct", "Oreo/src/rules/fixture_a.rs", 40, cfg='feature = "fixture"'),
        ]
        augmented["members"] += [
            make_member(enum_payload, "PayloadEnum", "Unit", "variant", fieldless("PayloadEnum"), [3, 5]),
            make_member(enum_payload, "PayloadEnum", "Carries", "variant", {"kind": "tuple", "name": "(i32)", "display": "(i32)"}, [4, 5]),
            make_member(enum_generic, "GenericEnum", "Only", "variant", fieldless("GenericEnum"), [12, 5], file="Oreo/src/rules/fixture_a.rs"),
            make_member(enum_user, "EnumUser", "payload", "field", {"kind": "named", "name": "PayloadEnum", "display": "PayloadEnum"}, [22, 5], file="Oreo/src/rules/fixture_a.rs"),
            make_member(enum_user, "EnumUser", "generic", "field", {"kind": "named", "name": "GenericEnum", "display": "GenericEnum"}, [23, 5], file="Oreo/src/rules/fixture_a.rs"),
            make_member(enum_user, "EnumUser", "safe", "field", {"kind": "named", "name": "ObjectCategory", "display": "ObjectCategory"}, [24, 5], file="Oreo/src/rules/fixture_a.rs"),
            make_member(enum_user, "EnumUser", "scalar", "field", {"kind": "primitive", "name": "i32", "display": "i32"}, [25, 5], file="Oreo/src/rules/fixture_a.rs"),
            make_member(dup_a, "Duplicate", "value", "field", {"kind": "primitive", "name": "i32", "display": "i32"}, [32, 5], file="Oreo/src/rules/fixture_a.rs"),
            make_member(dup_b, "Duplicate", "value", "field", {"kind": "primitive", "name": "i32", "display": "i32"}, [32, 5], file="Oreo/src/rules/fixture_b.rs"),
            make_member(dup_b, "Duplicate", "shared", "getter", {"kind": "primitive", "name": "bool", "display": "bool"}, [34, 5], receiver="&self", file="Oreo/src/rules/fixture_b.rs"),
            make_member(cfg_struct, "CfgStruct", "flag", "field", {"kind": "primitive", "name": "bool", "display": "bool"}, [42, 5], file="Oreo/src/rules/fixture_a.rs"),
        ]
        digest = hashlib.sha256(json.dumps(augmented, sort_keys=True).encode("utf-8")).hexdigest()
        outputs = inventory_gen.render_inventory(augmented, ov, digest, ov_digest)
        schema = json.loads(outputs[INVENTORY_SCHEMA])
        extracted = schema["extracted"]
        # Payload and generic enums are deferred with explicit reasons; fieldless
        # safe enums are still generated.
        self.assertEqual(
            [(e["name"], e["reason"]) for e in extracted["deferred_enums"]],
            [("GenericEnum", "generic-enum-deferred"), ("PayloadEnum", "enum-not-fieldless")],
        )
        self.assertEqual(sorted(e["name"] for e in extracted["enums"]), ["ObjectCategory", "PipScale"])
        enum_user_out = next(s for s in extracted["structs"] if s["name"] == "EnumUser")
        enum_user_fields = {f["source_member"]: f for f in enum_user_out["fields"]}
        self.assertEqual(sorted(enum_user_fields), ["safe", "scalar"])
        self.assertEqual((enum_user_fields["safe"]["cs_type"], enum_user_fields["safe"]["rust_type"]),
                         ("ExtractedObjectCategory", "ExtractedObjectCategory"))
        self.assertEqual((enum_user_fields["scalar"]["cs_type"], enum_user_fields["scalar"]["rust_type"]), ("int", "i32"))
        enum_user_deferred = {d["member"]: d["reason"] for d in enum_user_out["deferred_members"]}
        self.assertEqual(enum_user_deferred["payload"], "return-enum-deferred:enum-not-fieldless")
        self.assertEqual(enum_user_deferred["generic"], "return-enum-deferred:generic-enum-deferred")
        # Duplicate simple names across modules are deterministically module-qualified
        # and reported, so both structs still get distinct generated contracts.
        duplicates = sorted((s for s in extracted["structs"] if s["name"] == "Duplicate"), key=lambda s: s["type_id"])
        self.assertEqual([(s["type_id"], s["cs_name"], s["rust_name"]) for s in duplicates], [
            (dup_a, "RulesFixtureADuplicateExtractedRecord", "RulesFixtureADuplicateExtracted"),
            (dup_b, "RulesFixtureBDuplicateExtractedRecord", "RulesFixtureBDuplicateExtracted"),
        ])
        self.assertEqual(duplicates[0]["fields"][0]["name"], "value")
        self.assertEqual(sorted(f["name"] for f in duplicates[1]["fields"]), ["shared", "value"])
        self.assertEqual([d["type_id"] for d in extracted["name_disambiguations"]], [dup_a, dup_b])
        self.assertTrue(all(d["resolution"] == "module-qualified-with-stable-id-hash-fallback" for d in extracted["name_disambiguations"]))
        self.assertEqual(extracted["summary"]["name_disambiguations"], 2)
        self.assertEqual(schema["coverage"]["generated"]["contract_name_disambiguations"], 2)
        # Cfg-conditional struct: record emitted, cfg recorded, member deferred.
        cfg_out = next(s for s in extracted["structs"] if s["name"] == "CfgStruct")
        self.assertEqual(cfg_out["cfg"], 'feature = "fixture"')
        self.assertEqual(cfg_out["fields"], [])
        self.assertEqual([(d["member"], d["reason"]) for d in cfg_out["deferred_members"]], [("flag", "cfg-conditional-type")])
        self.assertIn("internal readonly record struct CfgStructExtractedRecord(\n    ReadStatus Status = ReadStatus.Unsupported);", outputs[INVENTORY_EXTRACTED])
        self.assertIn("RulesFixtureADuplicateExtractedRecord", outputs[INVENTORY_EXTRACTED])
        self.assertIn("RulesFixtureBDuplicateExtractedRecord", outputs[INVENTORY_EXTRACTED])
        rust_module = outputs[INVENTORY_RUST][outputs[INVENTORY_RUST].index("pub(crate) mod extracted {"):]
        for name in ("RulesFixtureADuplicateExtracted", "RulesFixtureBDuplicateExtracted"):
            self.assertIn(f"    pub(crate) struct {name} {{", rust_module)
        # Pure function and order-independent name allocation.
        reversed_inv = copy.deepcopy(augmented)
        reversed_inv["types"].reverse()
        reversed_inv["members"].reverse()
        reversed_outputs = inventory_gen.render_inventory(reversed_inv, ov, digest, ov_digest)
        self.assertEqual(json.loads(reversed_outputs[INVENTORY_SCHEMA])["extracted"], extracted)
        self.assertEqual(reversed_outputs[INVENTORY_RUST], outputs[INVENTORY_RUST])
        self.assertEqual(reversed_outputs[INVENTORY_EXTRACTED], outputs[INVENTORY_EXTRACTED])
        self.assertEqual(outputs, inventory_gen.render_inventory(augmented, ov, digest, ov_digest))

    def test_overlay_guard_rejects_member_enumeration_and_bad_bindings(self) -> None:
        base = copy.deepcopy(self.overlay)
        cases: list[tuple[str, callable, str]] = []
        bad = copy.deepcopy(base)
        bad["members"] = []
        cases.append(("top-level members", lambda b=bad: inventory_gen.build_inventory_model(self.inventory, b, "d", "d"), "member-level"))
        bad = copy.deepcopy(base)
        bad["models"][0]["fields"] = {"health": "int"}
        cases.append(("model fields", lambda b=bad: inventory_gen.build_inventory_model(self.inventory, b, "d", "d"), "member-level"))
        bad = copy.deepcopy(base)
        bad["models"][0]["methods"] = ["fire"]
        cases.append(("model methods", lambda b=bad: inventory_gen.build_inventory_model(self.inventory, b, "d", "d"), "member-level"))
        bad = copy.deepcopy(base)
        bad["extra"] = {}
        cases.append(("unknown top key", lambda b=bad: inventory_gen.build_inventory_model(self.inventory, b, "d", "d"), "unsupported top-level"))
        bad = copy.deepcopy(base)
        bad["reader_bindings"][0]["property"] = "NotAProperty"
        cases.append(("unknown property", lambda b=bad: inventory_gen.build_inventory_model(self.inventory, b, "d", "d"), "not in the wasm-ext Reader registry"))
        bad = copy.deepcopy(base)
        bad["reader_bindings"].append({"property": "Layer", "model": "Techno", "member": "armor", "conversion": "raw_i64"})
        cases.append(("reader id not executable for entity target", lambda b=bad: inventory_gen.build_inventory_model(self.inventory, b, "d", "d"), "no executable public Reader read path"))
        bad = copy.deepcopy(base)
        bad["reader_bindings"][0]["member"] = "not_an_extracted_member"
        cases.append(("unknown member", lambda b=bad: inventory_gen.build_inventory_model(self.inventory, b, "d", "d"), "not an auto-eligible extracted member"))
        bad = copy.deepcopy(base)
        bad["reader_bindings"][0]["conversion"] = "enum"
        cases.append(("unsupported conversion", lambda b=bad: inventory_gen.build_inventory_model(self.inventory, b, "d", "d"), "not a supported typed conversion"))
        bad = copy.deepcopy(base)
        bad["models"].append(copy.deepcopy(bad["models"][0]))
        cases.append(("duplicate canonical", lambda b=bad: inventory_gen.build_inventory_model(self.inventory, b, "d", "d"), "duplicate overlay canonical"))
        bad = copy.deepcopy(base)
        bad["schema"] = "wrong"
        cases.append(("wrong schema", lambda b=bad: inventory_gen.build_inventory_model(self.inventory, b, "d", "d"), "overlay schema"))
        for label, call, pattern in cases:
            with self.subTest(label=label):
                with self.assertRaisesRegex(inventory_gen.InventoryGeneratorError, pattern):
                    call()
        # The committed overlay is thin: only allowed keys and no member lists.
        self.assertEqual(set(self.overlay) - inventory_gen.ALLOWED_OVERLAY_TOP, set())
        for model in self.overlay["models"]:
            self.assertEqual(set(model) - inventory_gen.ALLOWED_OVERLAY_MODEL, set())
        for binding in self.overlay.get("reader_bindings", []):
            self.assertEqual(set(binding) - inventory_gen.ALLOWED_OVERLAY_BINDING, set())

    def test_fixture_added_reader_entry_and_public_getter_creates_field_status_route(self) -> None:
        inv, inv_digest = inventory_gen.load_inventory(INVENTORY_FIXTURES / "base_inventory.json")
        ov, ov_digest = inventory_gen.load_overlay(INVENTORY_FIXTURES / "overlay.json")
        base = inventory_gen.render_inventory(inv, ov, inv_digest, ov_digest)
        base_schema = json.loads(base[INVENTORY_SCHEMA])
        self.assertEqual([f["name"] for f in base_schema["models"][0]["fields"]], ["health", "owner", "category", "armor"])
        record_rel = f"{INVENTORY_GENERATED}/TechnoInventoryRecord.g.cs"
        self.assertNotIn("Ammo", base[record_rel])
        # Only the fixture inventory JSON changes: add one Reader registry row and one
        # public getter whose extracted return type is non-scalar (Option). The Reader
        # route must be derived mechanically with the default raw_i64 conversion.
        augmented = copy.deepcopy(inv)
        augmented["registries"]["reader_properties"].append({
            "id": 16, "modifiable": False, "name": "Ammo", "namespace": "PROPERTIES",
            "origin": "fixture:lib.rs:234", "readable": True, "surface": "wasm-ext",
        })
        augmented["members"].append({
            "async": False, "cfg": None, "const": False, "doc": "Fixture ammo getter.",
            "eligibility": "auto", "file": "Oreo/src/sim/game_entity.rs",
            "id": "vera20k_core::sim::game_entity::GameEntity#ammo", "kind": "getter",
            "mutating": False, "name": "ammo", "owner": "vera20k_core::sim::game_entity::GameEntity",
            "owner_name": "GameEntity", "params": [], "reason": None, "receiver": "&self",
            "returns": {"display": "Option<&TechnoAmmo>", "kind": "named", "name": "Option"},
            "span": [18, 5], "unsafe": False, "visibility": "public",
        })
        aug_digest = hashlib.sha256(json.dumps(augmented, sort_keys=True).encode("utf-8")).hexdigest()
        aug = inventory_gen.render_inventory(augmented, ov, aug_digest, ov_digest)
        aug_schema = json.loads(aug[INVENTORY_SCHEMA])
        self.assertEqual(aug_schema["models"][0]["fields"][:-1], base_schema["models"][0]["fields"])
        new_field = aug_schema["models"][0]["fields"][-1]
        self.assertEqual(
            (new_field["name"], new_field["source_member"], new_field["member_kind"], new_field["binding"],
             new_field["property"], new_field["property_id"], new_field["conversion"], new_field["route"],
             new_field["executable"], new_field["cs_type"], new_field["rust_type"]),
            ("ammo", "ammo", "getter", "reader", "Ammo", 16, "raw_i64", "auto", True, "long", "i64"),
        )
        # C# record property + status.
        self.assertIn("    long Ammo,", aug[record_rel])
        self.assertIn("    ReadStatus AmmoStatus,", aug[record_rel])
        # C# descriptor route through the existing Reader family with default raw_i64.
        descriptors = aug[f"{INVENTORY_GENERATED}/InventoryDescriptors.g.cs"]
        self.assertIn("ReadSourceFamily.Reader, 16u, ReadConversion.RawI64", descriptors)
        self.assertEqual(descriptors.count("ReadSourceFamily.Reader"), 4)
        # C# runtime filler requests and decodes the new Reader field, with status handling.
        batch = aug[f"{INVENTORY_GENERATED}/InventoryBatch.g.cs"]
        self.assertIn("ReadSlotRequest.Provider(target, ReadSourceFamily.Reader, 16u, ReadConversion.RawI64)", batch)
        self.assertIn("long ammo = 0;", batch)
        self.assertIn("ammo = ReadSlotReader.ReadI64(result", batch)
        self.assertIn("ammoStatus", batch)
        # Rust field, companion status, source descriptor and filler accessor.
        rust = aug[INVENTORY_RUST]
        self.assertIn("    pub(crate) ammo: i64,", rust)
        self.assertIn("    pub(crate) ammo_status: ReadStatus,", rust)
        self.assertIn('FieldSource::new("TechnoInventorySnapshot", "ammo", 4, SourceSpec::reader(16, Conversion::RawI64)).optional(),', rust)
        self.assertIn("adapter.read_slot(&target, &TECHNO_INVENTORY_SOURCES[4].source).to_i64()", rust)
        # Coverage arithmetic and counts update mechanically (Reader auto routes 3 -> 4).
        reader = next(f for f in aug_schema["coverage"]["facets"] if f["facet"] == "Reader properties (wasm-ext)")
        self.assertEqual((reader["raw"], reader["auto"], reader["overlay"], reader["deferred"]), (5, 4, 0, 1))
        self.assertEqual(aug_schema["coverage"]["generated"]["executable_reader_routes"], 4)
        # Deterministic rerun.
        self.assertEqual(aug, inventory_gen.render_inventory(augmented, ov, aug_digest, ov_digest))
        # The fixture-generated C# (legacy + fixture inventory) compiles with the real csproj.
        full = gen.load_model(PROD_MODEL_DIR)
        operations = gen.load_operation_model(PROD_MODEL_DIR, {nt.name: nt for nt in full.newtypes})
        outputs = gen.render_outputs(full, operations, augmented, ov, aug_digest, ov_digest)
        with tempfile.TemporaryDirectory(prefix="oreo_inv_fixture_") as tmp:
            out_root = Path(tmp)
            for rel, content in outputs.items():
                path = out_root / rel
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(content.encode("utf-8"))
            compile_generated_bindings(self, out_root)

    def test_cli_inventory_fixture_check_stale_pruning_and_legacy_only(self) -> None:
        with tempfile.TemporaryDirectory(prefix="oreo_inv_cli_") as tmp:
            out_root = Path(tmp)
            specs_dir = out_root / "specs" / "readmodel"
            specs_dir.mkdir(parents=True, exist_ok=True)
            shutil.copy2(INVENTORY_FIXTURES / "base_inventory.json", specs_dir / "inventory.full.v1.json")
            shutil.copy2(INVENTORY_FIXTURES / "overlay.json", specs_dir / "inventory-overlay.v1.json")
            # Default inventory/overlay paths resolve under the output root; one run writes both layers.
            result = run_cli("--model-dir", PROD_MODEL_DIR, "--out-root", out_root)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            self.assertIn("inventory", result.stdout)
            self.assertIn(str(INVENTORY_SCHEMA), result.stdout)
            for rel in (INVENTORY_SCHEMA, INVENTORY_DOCS, INVENTORY_RUST,
                        f"{INVENTORY_GENERATED}/TechnoInventoryRecord.g.cs",
                        f"{INVENTORY_GENERATED}/InventoryBatch.g.cs"):
                self.assertTrue((out_root / rel).is_file(), rel)
            check = run_cli("--check", "--model-dir", PROD_MODEL_DIR, "--out-root", out_root)
            self.assertEqual(check.returncode, 0, check.stdout + check.stderr)
            self.assertIn("--check OK", check.stdout)
            # Stale generated record fails --check.
            record = out_root / INVENTORY_GENERATED / "TechnoInventoryRecord.g.cs"
            record.write_bytes(record.read_bytes() + b"\n")
            stale = run_cli("--check", "--model-dir", PROD_MODEL_DIR, "--out-root", out_root)
            self.assertNotEqual(stale.returncode, 0)
            self.assertIn(f"out-of-date generated file: {INVENTORY_GENERATED}/TechnoInventoryRecord.g.cs", stale.stderr)
            # Stale coverage doc fails --check.
            self.assertEqual(run_cli("--model-dir", PROD_MODEL_DIR, "--out-root", out_root).returncode, 0)
            docs = out_root / INVENTORY_DOCS
            docs.write_bytes(docs.read_bytes() + b"\n")
            stale_docs = run_cli("--check", "--model-dir", PROD_MODEL_DIR, "--out-root", out_root)
            self.assertNotEqual(stale_docs.returncode, 0)
            self.assertIn(f"out-of-date generated file: {INVENTORY_DOCS}", stale_docs.stderr)
            self.assertEqual(run_cli("--model-dir", PROD_MODEL_DIR, "--out-root", out_root).returncode, 0)
            # Extra generator-owned inventory file fails --check and is pruned by regeneration.
            extra = out_root / INVENTORY_GENERATED / "Stale.g.cs"
            extra.write_text("// stale\n", encoding="utf-8")
            extra_check = run_cli("--check", "--model-dir", PROD_MODEL_DIR, "--out-root", out_root)
            self.assertNotEqual(extra_check.returncode, 0)
            self.assertIn(f"extra generated file: {INVENTORY_GENERATED}/Stale.g.cs", extra_check.stderr)
            pruned = run_cli("--model-dir", PROD_MODEL_DIR, "--out-root", out_root)
            self.assertEqual(pruned.returncode, 0, pruned.stdout + pruned.stderr)
            self.assertIn(f"removed {INVENTORY_GENERATED}/Stale.g.cs", pruned.stdout)
            self.assertFalse(extra.exists())
            # The hand-authored overlay/inventory inputs are never pruned.
            self.assertTrue((specs_dir / "inventory.full.v1.json").is_file())
            self.assertTrue((specs_dir / "inventory-overlay.v1.json").is_file())

        # External fixture roots with no inventory stay legacy-only.
        with tempfile.TemporaryDirectory(prefix="oreo_inv_legacy_") as tmp:
            out_root = Path(tmp) / "out"
            fixtures = copy_fixture_tree(Path(tmp) / "fixtures")
            source = fixtures / "readmodel" / "src"
            result = run_cli("--model-dir", source, "--out-root", out_root)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            self.assertNotIn("inventory", result.stdout)
            self.assertFalse((out_root / INVENTORY_GENERATED).exists())
            self.assertFalse((out_root / INVENTORY_RUST).exists())
            self.assertFalse((out_root / INVENTORY_SCHEMA).exists())
            self.assertFalse((out_root / INVENTORY_DOCS).exists())
            self.assertFalse((out_root / "specs" / "readmodel" / "inventory-model.v1.json").exists())
            check = run_cli("--check", "--model-dir", source, "--out-root", out_root)
            self.assertEqual(check.returncode, 0, check.stdout + check.stderr)
            legacy = gen.generate_outputs(source)
            self.assertNotIn(INVENTORY_RUST, legacy)
            self.assertFalse(any("Generated/Inventory/" in rel for rel in legacy))


if __name__ == "__main__":
    unittest.main(verbosity=2)

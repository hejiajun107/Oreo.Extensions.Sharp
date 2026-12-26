#!/usr/bin/env python3
"""Oreo ReadModel single-source generator (RFC 0002 Phase 1).

Source of truth: the annotated Rust declarations under
``extensions/readmodel/src`` (crate ``oreo-ext-readmodel``).

Generated (all checked in, none hand-edited):
  * specs/readmodel/readmodel.v1.json                         machine schema + schema hash
  * extensions/src/Oreo.Extensions.Bindings/Generated/...     C# bindings, generic port/router/fillers, descriptors, stubs
  * extensions/readmodel/src/generated/...                    Rust source tables + snapshot fillers/collectors
  * docs/generated/readmodel-coverage.md                      field coverage table

Usage:
  python tools/readmodel_gen/readmodel_gen.py            # regenerate all outputs
  python tools/readmodel_gen/readmodel_gen.py --check    # fail on any diff/missing/extra output
  python tools/readmodel_gen/readmodel_gen.py --model-dir <dir> --out-root <dir>

The handwritten part of the binding project is only its csproj file. The
lightweight generic adapter (`extensions/readmodel/src/provider.rs`) and any
engine port are handwritten code outside this generator; generated fillers
route declared `@source` descriptors through that adapter.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import re
import sys
from dataclasses import dataclass
from pathlib import Path

import inventory_gen
import primary_handles_gen
import full_surface_gen

ROOT = Path(__file__).resolve().parents[2]
DEFAULT_MODEL_DIR = ROOT / "extensions" / "readmodel" / "src"

SCHEMA_RELPATH = "specs/readmodel/readmodel.v1.json"
DOCS_RELPATH = "docs/generated/readmodel-coverage.md"
OP_SCHEMA_RELPATH = "specs/readmodel/operation-model.v1.json"
OP_DOCS_RELPATH = "docs/generated/operation-model-coverage.md"
NAMING_MAP_RELPATH = "docs/generated/readmodel-naming-map.md"
BINDINGS_RELDIR = "extensions/src/Oreo.Extensions.Bindings"
GENERATED_RELDIR = BINDINGS_RELDIR + "/Generated"
SDK_RELDIR = "extensions/src/Oreo.Extensions.Sdk"
SDK_GENERATED_RELDIR = SDK_RELDIR + "/Generated"
GENERATOR_RELPATH = "tools/readmodel_gen/readmodel_gen.py"
SOURCE_RELDIR = "extensions/readmodel/src"
RUST_GENERATED_RELDIR = SOURCE_RELDIR + "/generated"
OPERATION_MODEL_MODULE = "operation_model"
NON_MODEL_MODULES = {"operation_model", "generated", "provider"}
# Generator-owned schema dump names inside specs/readmodel. Other files there
# (for example the lead-owned freeze-baseline.json) are never touched.
GENERATED_SCHEMA_PATTERNS = ("readmodel.v*.json", "operation-model.v*.json", "inventory-model.v*.json")

SUPPORT_MODULES = ("ids", "status")

# RFC 0002 R28/G14 shared mod-facing semantic enums. They are declared once in
# operation_model/common.rs, participate in the ReadModel schema/type mapping
# (Techno mission/rank), and are emitted once into the generated Bindings
# assembly under namespace `Oreo.Extensions` so generated records, low-level
# operations and the SDK all use the same CLR enum types. They are not emitted
# into Bindings.Operations or Status.g.cs.
SHARED_SEMANTIC_ENUM_NAMES = ("MissionType", "VeterancyRank", "ModifierStat", "ModifierOp")
SEMANTIC_ENUMS_RELPATH = "extensions/src/Oreo.Extensions.Bindings/Generated/Types/SemanticEnums.g.cs"

# Rust primitive -> C# primitive. Platform-sized integers are deliberately not
# supported: the ReadModel is a stable cross-platform semantic contract.
PRIMITIVES: dict[str, str] = {
    "u8": "byte",
    "u16": "ushort",
    "u32": "uint",
    "u64": "ulong",
    "i8": "sbyte",
    "i16": "short",
    "i32": "int",
    "i64": "long",
    "bool": "bool",
    "f32": "float",
    "f64": "double",
}
INTEGER_PRIMITIVES = {"u8", "u16", "u32", "u64", "i8", "i16", "i32", "i64"}

# RFC 0002 R25/G11 closed source vocabulary. The model declaration names a
# source kind plus a closed argument; conversion/bits semantics are explicit.
SOURCE_KINDS = (
    "target", "reader", "type_field", "art_presence", "weapon_field",
    "warhead_field", "projectile_field", "anim_field", "map_cell_field",
    "house_credits", "constant", "roster_slot", "custom", "deferred", "computed",
)
CONVERSIONS = (
    "identity", "raw_i64", "raw_u64", "handle_u64", "f64_bits", "bool_nonzero",
    "narrow_u8", "narrow_u16", "narrow_u32", "narrow_i32",
)
READER_PROPERTY_IDS = {
    0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 12, 13, 14, 15, 16, 17, 18, 19, 20,
    23, 24, 25, 26, 27, 28, 29, 36, 37,
    251, 252, 253, 254,
}
TARGET_FIELD_TYPES = {
    "subject": ("ObjectId", "identity"),
    "type_name_hash": ("u64", "identity"),
    "house_id": ("HouseId", "identity"),
    "cell_x": ("u16", "identity"),
    "cell_y": ("u16", "identity"),
    "section_name_hash": ("u64", "identity"),
}
TYPE_FIELDS = {
    "passengers": "narrow_i32",
    "size_limit": "f64_bits",
    "cost": "narrow_i32",
    "strength": "narrow_i32",
    "speed": "narrow_i32",
    "sight": "narrow_i32",
    "tech_level": "narrow_i32",
    "points": "narrow_i32",
    "insignificant": "bool_nonzero",
    "dont_score": "bool_nonzero",
}
ART_FIELDS = {
    "cameo", "alt_cameo", "cameo_pcx", "alt_cameo_pcx", "cameo_picture", "alt_cameo_picture",
}
# Resolved rule-type fields looked up by the FNV-1a type-name hash of the
# weapon/warhead section id. Values are the public engine fields only.
WEAPON_FIELDS = {
    "damage": ("i32", "narrow_i32"),
    "range_leptons": ("i32", "narrow_i32"),
    "rof": ("i32", "narrow_i32"),
    "burst": ("i32", "narrow_i32"),
    "speed": ("i32", "narrow_i32"),
    "minimum_range_leptons": ("i32", "narrow_i32"),
    "ambient_damage": ("i32", "narrow_i32"),
    "rad_level": ("i32", "narrow_i32"),
    "warhead_name_hash": ("u64", "raw_u64"),
    "projectile_name_hash": ("u64", "raw_u64"),
    "no_money_no_talk": ("i32", "narrow_i32"),
    "dont_need_money": ("bool", "bool_nonzero"),
}
WARHEAD_FIELDS = {
    "cell_spread_f64": ("f64", "f64_bits"),
    "cell_inset_f32": ("f64", "f64_bits"),
    "percent_at_max_f64": ("f64", "f64_bits"),
    "inf_death": ("i32", "narrow_i32"),
    "wall": ("bool", "bool_nonzero"),
    "wood": ("bool", "bool_nonzero"),
    "fire": ("bool", "bool_nonzero"),
    "rocker": ("bool", "bool_nonzero"),
    "direct_rocker": ("bool", "bool_nonzero"),
    "conventional": ("bool", "bool_nonzero"),
    "penetrates_bunker": ("bool", "bool_nonzero"),
    "prone_damage_f64": ("f64", "f64_bits"),
}
# Live projectile fields read through the public Projectile getters of the
# store entry addressed by the snapshot subject handle.
PROJECTILE_FIELDS = {
    "type_name_hash": ("u64", "raw_u64"),
    "position_x": ("i32", "narrow_i32"),
    "position_y": ("i32", "narrow_i32"),
    "position_z": ("i32", "narrow_i32"),
    "velocity_x": ("f64", "f64_bits"),
    "velocity_y": ("f64", "f64_bits"),
    "velocity_z": ("f64", "f64_bits"),
    "speed_leptons_per_frame": ("u16", "narrow_u16"),
    "base_damage": ("i32", "narrow_i32"),
    "area_damage": ("i32", "narrow_i32"),
    "warhead_name_hash": ("u64", "raw_u64"),
    "arm_timer_remaining": ("i32", "narrow_i32"),
    "arm_timer_duration": ("i32", "narrow_i32"),
    "source_id": ("u64", "raw_u64"),
    "on_bridge": ("bool", "bool_nonzero"),
    "tracks_target": ("bool", "bool_nonzero"),
}
# Live anim fields read through public AnimObject getters for the subject.
ANIM_FIELDS = {
    "type_name_hash": ("u64", "raw_u64"),
    "world_x": ("i32", "narrow_i32"),
    "world_y": ("i32", "narrow_i32"),
    "world_z": ("i32", "narrow_i32"),
    "current_frame": ("i32", "narrow_i32"),
    "frame_step": ("i32", "narrow_i32"),
    "delay_remaining": ("i32", "narrow_i32"),
    "rate_reload": ("u16", "narrow_u16"),
    "loop_remaining": ("u8", "narrow_u8"),
    "effective_end": ("i32", "narrow_i32"),
    "effective_loop_end": ("i32", "narrow_i32"),
    "z_adjust": ("i32", "narrow_i32"),
    "draw_flags": ("u32", "narrow_u32"),
    "inactive": ("bool", "bool_nonzero"),
    "paused": ("bool", "bool_nonzero"),
    "completed": ("bool", "bool_nonzero"),
}
# Resolved map-cell fields read from the live ResolvedTerrainGrid cell at the
# target coordinate pair.
MAP_CELL_FIELDS = {
    "map_width": ("u16", "narrow_u16"),
    "map_height": ("u16", "narrow_u16"),
    "land_type": ("u8", "narrow_u8"),
    "base_land_type": ("u8", "narrow_u8"),
    "slope_type": ("u8", "narrow_u8"),
    "template_height": ("u8", "narrow_u8"),
    "height_in_pixels": ("i8", "narrow_i32"),
    "level": ("u8", "narrow_u8"),
    "zone_type": ("u8", "narrow_u8"),
    "ground_walk_blocked": ("bool", "bool_nonzero"),
    "base_ground_walk_blocked": ("bool", "bool_nonzero"),
    "base_build_blocked": ("bool", "bool_nonzero"),
    "overlay_blocks": ("bool", "bool_nonzero"),
    "outside_playfield": ("bool", "bool_nonzero"),
    "has_bridge_deck": ("bool", "bool_nonzero"),
    "bridge_walkable": ("bool", "bool_nonzero"),
    "bridge_transition": ("bool", "bool_nonzero"),
    "bridge_deck_level": ("u8", "narrow_u8"),
    "bridge_flags": ("u32", "narrow_u32"),
    "final_tile_index": ("i32", "narrow_i32"),
    "final_sub_tile": ("u8", "narrow_u8"),
}
FIELD_SOURCE_TABLES = {
    "weapon_field": WEAPON_FIELDS,
    "warhead_field": WARHEAD_FIELDS,
    "projectile_field": PROJECTILE_FIELDS,
    "anim_field": ANIM_FIELDS,
    "map_cell_field": MAP_CELL_FIELDS,
}
CONSTANT_FIELDS = {"roster_slot_first", "roster_slot_count"}
# S0/S3 batch foundation (RFC 0002 R25/G26). These are GENERATOR-owned
# numeric wire codes for the live S1/S2 OreoHostApi.ReadModel callback. They are emitted into
# generated Bindings descriptors/batch code and must match the Rust provider
# enums in extensions/readmodel/src/provider.rs. Source families only grow by
# appending a new reviewed general primitive; fields never add codes.
BATCH_FAMILIES = (
    ("reader", 1, "Reader"),
    ("type_field", 2, "TypeField"),
    ("weapon_field", 3, "WeaponField"),
    ("warhead_field", 4, "WarheadField"),
    ("projectile_field", 5, "ProjectileField"),
    ("anim_field", 6, "AnimField"),
    ("map_cell_field", 7, "MapCellField"),
    ("art_presence", 8, "ArtPresence"),
    ("house_credits", 9, "HouseCredits"),
    ("constant", 10, "Constant"),
    ("roster_slot", 11, "RosterSlot"),
    ("custom", 12, "Custom"),
)
BATCH_CONVERSIONS = (
    ("identity", 1, "Identity"),
    ("raw_i64", 2, "RawI64"),
    ("raw_u64", 3, "RawU64"),
    ("handle_u64", 4, "HandleU64"),
    ("f64_bits", 5, "F64Bits"),
    ("bool_nonzero", 6, "BoolNonzero"),
    ("narrow_u8", 7, "NarrowU8"),
    ("narrow_u16", 8, "NarrowU16"),
    ("narrow_u32", 9, "NarrowU32"),
    ("narrow_i32", 10, "NarrowI32"),
)
BATCH_TARGET_FIELDS = (
    ("subject", 0, "Subject"),
    ("type_name_hash", 1, "TypeNameHash"),
    ("house_id", 2, "HouseId"),
    ("cell_x", 3, "CellX"),
    ("cell_y", 4, "CellY"),
    ("section_name_hash", 5, "SectionNameHash"),
)
BATCH_VALUE_KINDS = (
    ("None", 0, "None"),
    ("I64", 1, "I64"),
    ("U64", 2, "U64"),
    ("F64", 3, "F64"),
    ("Bool", 4, "Bool"),
)
BATCH_MAX_REQUESTS_PER_CALL = 4096
# Bounded fixed-size list support (RFC 0002 Phase 2 final roster residual).
# A list field is declared `[ObjectId; N]` with `@source roster_slot(<family>)
# handle_u64`; N is bounded by the documented 128-slot native roster window.
ROSTER_FAMILIES = {"passenger"}
ROSTER_READER_PROPERTY = 19
MAX_ROSTER_SLOTS = 128
# Field type -> expected conversion for source families whose semantics are
# fixed by the engine value shape (Reader, type fields, constants, custom, deferred).
TYPE_CONVERSIONS = {
    "u8": "narrow_u8", "u16": "narrow_u16", "u32": "narrow_u32", "u64": "raw_u64",
    "i8": "narrow_i32", "i16": "narrow_i32", "i32": "narrow_i32", "i64": "raw_i64",
    "f64": "f64_bits", "bool": "bool_nonzero", "ObjectId": "handle_u64", "HouseId": "handle_u64",
}
# C# and Rust reader-kind property ids documented in the adapter descriptor.
assert SOURCE_KINDS[-3:] == ("custom", "deferred", "computed")

# Generated support type names that a model/newtype/enum name must not shadow.
SUPPORT_TYPE_NAMES = {
    "ReadModelDescriptors", "ReadModelContract", "FieldDescriptor", "ModelDescriptor",
    "ReadModelFillers", "ReadModelPortRouter", "ReadSlotReader", "ReadSlotException",
}

# RFC 0002 R21 central naming configuration: Rust ReadModel model (internal
# contract name) -> canonical mod-facing public live-handle type. The explicit
# point-in-time DTO is always ``<Canonical>Record``. Rust ``*Snapshot`` names
# are never emitted as public C# type names.
CANONICAL_TYPE_NAMES: dict[str, str] = {
    "TechnoSnapshot": "Techno",
    "TransportSnapshot": "Transport",
    "ObjectTypeSnapshot": "ObjectType",
    "ArtSnapshot": "Art",
    "HouseSnapshot": "House",
    "WeaponSnapshot": "Weapon",
    "WarheadSnapshot": "Warhead",
    "ProjectileSnapshot": "Projectile",
    "AnimSnapshot": "Anim",
    "SuperWeaponSnapshot": "SuperWeapon",
    "MapCellSnapshot": "MapCell",
    "ConfigSectionSnapshot": "ConfigSection",
    "PassengerRosterSnapshot": "PassengerRoster",
    # Fixture-only models (tools/readmodel_gen/fixtures); never shipped.
    "FixtureTechnoSnapshot": "FixtureTechno",
    "FixtureTransportSnapshot": "FixtureTransport",
}

# Fields that form the stable live-handle identity of each canonical type.
# Canonical handles store these values; every other generated property reads
# the current authoritative record through the provider boundary.
HANDLE_FIELDS: dict[str, tuple[str, ...]] = {
    "TechnoSnapshot": ("subject",),
    "TransportSnapshot": ("subject",),
    "ObjectTypeSnapshot": ("type_name_hash",),
    "ArtSnapshot": ("type_name_hash",),
    "HouseSnapshot": ("house_id",),
    "WeaponSnapshot": ("type_name_hash",),
    "WarheadSnapshot": ("type_name_hash",),
    "ProjectileSnapshot": ("subject",),
    "AnimSnapshot": ("subject",),
    "SuperWeaponSnapshot": ("subject",),
    "MapCellSnapshot": ("cell_x", "cell_y"),
    "ConfigSectionSnapshot": ("section_name_hash",),
    "PassengerRosterSnapshot": ("subject",),
    "FixtureTechnoSnapshot": ("subject",),
    "FixtureTransportSnapshot": ("subject",),
}

# Coordinate handles accept zero; every other handle is a nonzero identity.
HANDLE_NONZERO: dict[str, bool] = {"MapCellSnapshot": False}

# Internal generator/test scaffolding that must never be emitted as public SDK
# surface (R21). Kept as a single list so tests can assert visibility.
INTERNAL_HELPER_TYPES = (
    "ModelDescriptor", "FieldDescriptor", "ReadModelDescriptors", "ReadModelContract",
    "IReadModelPort", "ReadModelRuntime", "FakeReadModelPort", "ReadModelFillers",
    "ReadModelPortRouter", "ReadSlotReader", "ReadSlotException",
    "ParamDescriptor", "OperationDescriptor", "OperationGuards", "OperationContract",
    "HookDescriptor", "HookIds", "HookDescriptors",
)

# Members already emitted by the generated snapshot struct, its Fields class
# and its fake host. A field's PascalCase name may not collide with these.
RESERVED_FIELD_NAMES = {
    "Equals", "GetHashCode", "ToString",
    "ModelName", "FieldCount", "IsSet", "Reset", "Build", "Get", "Set",
}

CSHARP_KEYWORDS = {
    "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char",
    "checked", "class", "const", "continue", "decimal", "default", "delegate",
    "do", "double", "else", "enum", "event", "explicit", "extern", "false",
    "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit",
    "in", "int", "interface", "internal", "is", "lock", "long", "namespace",
    "new", "null", "object", "operator", "out", "override", "params", "private",
    "protected", "public", "readonly", "ref", "return", "sbyte", "sealed",
    "short", "sizeof", "stackalloc", "static", "string", "struct", "switch",
    "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked",
    "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
}


class GeneratorError(Exception):
    """Raised when the annotated ReadModel source violates the contract rules."""


def canonical_type_name(model_name: str) -> str:
    """Central R21 naming map lookup: Rust model name -> canonical public live-handle type."""
    if model_name not in CANONICAL_TYPE_NAMES:
        raise GeneratorError(
            f"model '{model_name}' has no canonical public name in CANONICAL_TYPE_NAMES; "
            "add it to the central naming configuration (RFC 0002 R21)"
        )
    canonical = CANONICAL_TYPE_NAMES[model_name]
    if not re.match(r"^[A-Z][A-Za-z0-9]*$", canonical) or canonical.endswith(("Snapshot", "Record", "Data")):
        raise GeneratorError(f"canonical public name '{canonical}' for model '{model_name}' is invalid (R21: no blanket suffix)")
    return canonical


def record_type_name(model_name: str) -> str:
    """Secondary explicit point-in-time DTO name for a Rust ReadModel model."""
    return canonical_type_name(model_name) + "Record"


def handle_field_names(model: Model) -> tuple[str, ...]:
    names = HANDLE_FIELDS.get(model.name)
    if not names:
        raise GeneratorError(f"model '{model.name}' has no live-handle fields in central HANDLE_FIELDS configuration")
    available = {field.name for field in model.fields}
    for name in names:
        if name not in available:
            raise GeneratorError(f"model '{model.name}': configured handle field '{name}' is not a declared field")
    return names


# ---------------------------------------------------------------------------
# Parsed model
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class Newtype:
    name: str
    rust_type: str
    csharp_type: str
    doc: str
    module: str


@dataclass(frozen=True)
class EnumValue:
    name: str
    value: int
    doc: str


@dataclass(frozen=True)
class EnumDef:
    name: str
    rust_repr: str
    csharp_underlying: str
    doc: str
    values: tuple[EnumValue, ...]
    module: str


@dataclass(frozen=True)
class FieldSource:
    kind: str
    arg: str
    conversion: str

    @property
    def custom_id(self) -> int:
        return _fnv1a32(self.arg) if self.kind == "custom" else 0

    @property
    def canonical(self) -> str:
        if self.kind == "custom":
            return f'custom("{self.arg}") {self.conversion}'
        if self.kind == "reader":
            return f"reader({self.arg}) {self.conversion}"
        if self.kind in (
            "target", "type_field", "art_presence", "weapon_field", "warhead_field",
            "projectile_field", "anim_field", "map_cell_field", "constant", "roster_slot", "deferred",
        ):
            return f"{self.kind}({self.arg}) {self.conversion}"
        if self.kind == "computed":
            return f"computed({self.arg}) {self.conversion}"
        return f"{self.kind} {self.conversion}"


def _fnv1a32(text: str) -> int:
    value = 2166136261
    for byte in text.encode("utf-8"):
        value ^= byte
        value = (value * 16777619) & 0xFFFFFFFF
    return value


@dataclass(frozen=True)
class Field:
    id: int
    name: str
    cs_name: str
    param_name: str
    type: str
    csharp_type: str
    doc: str
    source: FieldSource
    optional: bool = False
    array_len: int | None = None
    array_status_companion: str | None = None


@dataclass(frozen=True)
class Model:
    name: str
    domain: str
    module: str
    doc: str
    fields: tuple[Field, ...]


@dataclass(frozen=True)
class Domain:
    name: str
    module: str
    doc: str
    models: tuple[str, ...]


@dataclass(frozen=True)
class ReadModel:
    version: str
    major: int
    newtypes: tuple[Newtype, ...]
    enums: tuple[EnumDef, ...]
    domains: tuple[Domain, ...]
    models: tuple[Model, ...]


# ---------------------------------------------------------------------------
# Operation/EventModel parsed model
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class OpParam:
    name: str
    cs_name: str
    param_name: str
    type: str
    csharp_type: str
    range: str
    required: bool
    default: str | None
    doc: str


@dataclass(frozen=True)
class DirectHostActionBinding:
    """Explicit mechanical binding for a LocalDeferredAction executed by the
    existing generic Host.Action callback (no per-operation handwritten host
    adapter method). Encodings are closed, reusable codecs, never callbacks."""

    raw_action: int
    target_operand: str
    target_encoding: str
    value_operand: str
    value_encoding: str


@dataclass(frozen=True)
class Operation:
    id: int
    name: str
    cls: str
    target: str
    schema_version: int
    receipt: str
    authority: str
    capability: str
    returns_type: str | None
    returns_csharp_type: str | None
    returns_doc: str | None
    doc: str
    params: tuple[OpParam, ...]
    module: str
    mechanism: DirectHostActionBinding | None = None

    @property
    def target_type(self) -> str | None:
        return TARGET_PARAM_TYPES.get(self.target)

    @property
    def is_direct_host_action(self) -> bool:
        return self.mechanism is not None

    @property
    def request_type(self) -> str:
        return f"{self.name}OpRequest"

    @property
    def receipt_type(self) -> str:
        return f"{self.name}OpReceipt"

    @property
    def result_type(self) -> str:
        return f"{self.name}OpResult"

    @property
    def params_type(self) -> str:
        return f"{self.name}OpParams"

    @property
    def host_interface(self) -> str:
        if self.is_direct_host_action:
            return "IDirectHostActionHost"
        return {
            "LocalDeferredAction": "ILocalActionHost",
            "ReplicatedPlayerCommand": "IReplicatedCommandHost",
            "ReadQuery": "IReadQueryHost",
        }[self.cls]

    @property
    def proxy_class(self) -> str:
        return {
            "LocalDeferredAction": "LocalActionProxy",
            "ReplicatedPlayerCommand": "ReplicatedCommandProxy",
            "ReadQuery": "ReadQueryProxy",
        }[self.cls]

    @property
    def host_method(self) -> str:
        if self.is_direct_host_action:
            # The one generic transport entry, shared by every such operation.
            return "Enqueue"
        if self.cls == "LocalDeferredAction":
            return f"Enqueue{self.name}"
        if self.cls == "ReplicatedPlayerCommand":
            return f"Submit{self.name}"
        return f"Execute{self.name}"

    @property
    def proxy_method(self) -> str:
        if self.cls == "ReplicatedPlayerCommand":
            return f"Submit{self.name}"
        return self.name

    @property
    def synchronous(self) -> bool:
        return self.cls == "ReadQuery"


@dataclass(frozen=True)
class HookField:
    name: str
    cs_name: str
    param_name: str
    type: str
    csharp_type: str
    doc: str


@dataclass(frozen=True)
class Hook:
    id: int
    name: str
    kind: str
    category: str
    doc: str
    payload_fields: tuple[HookField, ...]
    result_fields: tuple[HookField, ...] | None
    module: str
    dispatch: str = "handwritten"
    wire: str = ""
    legacy_call: str = ""
    wire_fields: tuple["HookWireField", ...] = ()
    legacy_fields: tuple[tuple[str, str], ...] = ()
    object_relay: str = ""

    @property
    def payload_type(self) -> str:
        return f"{self.name}HookPayload"

    @property
    def result_type(self) -> str | None:
        return f"{self.name}HookResult" if self.result_fields is not None else None

    @property
    def callback_type(self) -> str:
        return f"{self.name}HookCallback"

    @property
    def is_generic_event(self) -> bool:
        return self.dispatch == "generic"


@dataclass(frozen=True)
class HookWireField:
    """One generated raw-byte -> typed-record field binding for a generic hook event."""
    name: str
    cs_name: str
    raw_type: str
    raw_offset: int
    csharp_type: str
    conversion: str


@dataclass(frozen=True)
class OperationModel:
    version: str
    major: int
    ids: dict[str, int]
    newtypes: tuple[Newtype, ...]
    enums: tuple[EnumDef, ...]
    operations: tuple[Operation, ...]
    hooks: tuple[Hook, ...]


TARGET_PARAM_TYPES = {"Techno": "ObjectId", "House": "HouseId", "Cell": "CellRef"}
TARGET_PARAM_DOCS = {
    "Techno": "Implicit target: stable handle of the target Techno; zero is not a valid subject.",
    "House": "Implicit target: stable handle of the target house; zero is not a valid house.",
    "Cell": "Implicit target: map cell reference; zero is not a valid cell.",
}
# Closed mechanical codecs for @mechanism DirectHostAction. Names are part of
# the OperationModel schema; adding a codec is a reusable platform primitive,
# not license to hand-write an operation adapter. Inputs name the operand's
# declared Rust/C# type so a model/type mismatch fails generation.
DIRECT_TARGET_ENCODINGS: dict[str, tuple[str, str]] = {
    "ObjectHandle": ("ObjectId", "ObjectId"),
}
DIRECT_VALUE_ENCODINGS: dict[str, tuple[str, str]] = {
    "Unsigned8": ("u8", "byte"),
    "HouseReference": ("HouseId", "HouseId"),
}
EXECUTION_CLASSES = (
    "ReadQuery",
    "LocalDeferredAction",
    "ReplicatedPlayerCommand",
    "ReplicatedDeterministicAction",
    "PresentationOnly",
)
SUPPORTED_CLASSES = ("ReadQuery", "LocalDeferredAction", "ReplicatedPlayerCommand")
RECEIPT_BY_CLASS = {
    "LocalDeferredAction": "QueuedOnly",
    "ReplicatedPlayerCommand": "AcceptedTentative",
    "ReadQuery": "Synchronous",
}
TARGETS_BY_CLASS = {
    "LocalDeferredAction": {"Techno", "House", "Cell", "World"},
    "ReplicatedPlayerCommand": {"House", "World"},
    "ReadQuery": {"None"},
}
INT_BOUNDS: dict[str, tuple[int, int]] = {
    "u8": (0, 255),
    "u16": (0, 65535),
    "u32": (0, 4294967295),
    "u64": (0, 18446744073709551615),
    "i8": (-128, 127),
    "i16": (-32768, 32767),
    "i32": (-2147483648, 2147483647),
    "i64": (-9223372036854775808, 9223372036854775807),
}
RESERVED_RECORD_NAMES = {"Equals", "GetHashCode", "ToString", "Deconstruct", "EqualityContract"}


def _pascal(name: str) -> str:
    return "".join(part[:1].upper() + part[1:] for part in name.split("_") if part)


def _lower_camel(name: str) -> str:
    cs_name = _pascal(name)
    param = cs_name[:1].lower() + cs_name[1:]
    return "@" + param if param in CSHARP_KEYWORDS else param


def _strip_doc_line(stripped: str) -> str:
    return stripped[3:].strip()


# ---------------------------------------------------------------------------
# Operation/EventModel Rust source parsing
# ---------------------------------------------------------------------------


def _parse_op_mod(mod_path: Path) -> tuple[str, int, list[str]]:
    if not mod_path.is_file():
        raise GeneratorError(f"missing Operation/EventModel module root: {mod_path}")
    text = mod_path.read_text(encoding="utf-8")
    version_match = re.search(r'pub\s+const\s+OP_MODEL_VERSION\s*:\s*&str\s*=\s*"([^"]+)"\s*;', text)
    major_match = re.search(r"pub\s+const\s+OP_MODEL_MAJOR\s*:\s*u32\s*=\s*(\d+)\s*;", text)
    if not version_match:
        raise GeneratorError('operation_model/mod.rs: missing `pub const OP_MODEL_VERSION: &str = "...";`')
    if not major_match:
        raise GeneratorError("operation_model/mod.rs: missing `pub const OP_MODEL_MAJOR: u32 = N;`")
    version = version_match.group(1)
    if not re.match(r"^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$", version):
        raise GeneratorError(f"operation_model/mod.rs: OP_MODEL_VERSION {version!r} is not major.minor.patch semver")
    major = int(major_match.group(1))
    if int(version.split(".", 1)[0]) != major:
        raise GeneratorError(f"operation_model/mod.rs: OP_MODEL_MAJOR {major} does not match OP_MODEL_VERSION {version!r}")
    modules = re.findall(r"^\s*pub\s+mod\s+(\w+)\s*;\s*$", text, re.M)
    required = ["ids", "common", "actions", "commands", "queries", "hooks"]
    for module in required:
        if module not in modules:
            raise GeneratorError(f"operation_model/mod.rs: missing `pub mod {module};`")
    if len(set(modules)) != len(modules):
        raise GeneratorError(f"operation_model/mod.rs: duplicate module declarations: {modules}")
    uses = set(re.findall(r"^\s*pub\s+use\s+(\w+)::\*;\s*$", text, re.M))
    for module in modules:
        if module not in uses:
            raise GeneratorError(f"operation_model/mod.rs: module '{module}' is not re-exported with `pub use {module}::*;`")
    for module in uses:
        if module not in modules:
            raise GeneratorError(f"operation_model/mod.rs: `pub use {module}::*;` refers to an undeclared module")
    return version, major, modules


def _parse_op_ids(text: str) -> dict[str, int]:
    ids: dict[str, int] = {}
    for match in re.finditer(r"^\s*pub\s+const\s+(\w+)\s*:\s*u32\s*=\s*(\d+)\s*;\s*$", text, re.M):
        name, value = match.group(1), int(match.group(2))
        if name in ids:
            raise GeneratorError(f"operation_model/ids.rs: duplicate id constant '{name}'")
        ids[name] = value
    if not ids:
        raise GeneratorError("operation_model/ids.rs: no `pub const NAME: u32 = N;` ids found")
    for required in ("LOCAL_ACTION_ID_MIN", "LOCAL_ACTION_ID_MAX", "REPLICATED_COMMAND_ID_MIN",
                     "REPLICATED_COMMAND_ID_MAX", "READ_QUERY_ID_MIN", "READ_QUERY_ID_MAX",
                     "HOOK_ID_MIN", "HOOK_ID_MAX"):
        if required not in ids:
            raise GeneratorError(f"operation_model/ids.rs: missing range constant '{required}'")
    return ids


def _parse_common_types(text: str, where: str) -> tuple[list[Newtype], list[EnumDef]]:
    lines = text.splitlines()
    newtypes: list[Newtype] = []
    enums: list[EnumDef] = []
    pending_docs: list[str] = []
    pending_attrs: list[str] = []
    i = 0
    n = len(lines)
    while i < n:
        stripped = lines[i].strip()
        i += 1
        if not stripped or stripped.startswith("//!"):
            continue
        if stripped.startswith("///"):
            pending_docs.append(_strip_doc_line(stripped))
            continue
        if stripped.startswith("//"):
            continue
        if stripped.startswith("#["):
            pending_attrs.append(stripped)
            continue
        newtype_match = re.match(r"^pub\s+struct\s+(\w+)\s*\(\s*pub\s+([\w:]+)\s*\)\s*;\s*$", stripped)
        enum_match = re.match(r"^pub\s+enum\s+(\w+)\s*\{\s*$", stripped)
        if newtype_match:
            name, rust_type = newtype_match.group(1), newtype_match.group(2)
            w = f"{where}:{name}"
            if not re.match(r"^[A-Z][A-Za-z0-9]*$", name):
                raise GeneratorError(f"{w}: newtype name must be PascalCase")
            if "#[repr(transparent)]" not in pending_attrs:
                raise GeneratorError(f"{w}: newtype must carry #[repr(transparent)]")
            if rust_type not in INTEGER_PRIMITIVES:
                raise GeneratorError(f"{w}: newtype underlying type '{rust_type}' must be an integer primitive")
            doc = _split_tag(pending_docs, "value", w)
            newtypes.append(Newtype(name, rust_type, PRIMITIVES[rust_type], doc, "common"))
            pending_docs, pending_attrs = [], []
            continue
        if enum_match:
            name = enum_match.group(1)
            w = f"{where}:{name}"
            if not re.match(r"^[A-Z][A-Za-z0-9]*$", name):
                raise GeneratorError(f"{w}: enum name must be PascalCase")
            doc = _split_tag(pending_docs, "enum", w)
            rust_repr = "i32"
            for attr in pending_attrs:
                repr_match = re.match(r"^#\[repr\((\w+)\)\]$", attr)
                if repr_match:
                    rust_repr = repr_match.group(1)
            if rust_repr not in INTEGER_PRIMITIVES:
                raise GeneratorError(f"{w}: enum repr '{rust_repr}' must be an integer primitive")
            values: list[EnumValue] = []
            next_value = 0
            variant_docs: list[str] = []
            while True:
                if i >= n:
                    raise GeneratorError(f"{w}: unterminated enum body")
                vst = lines[i].strip()
                i += 1
                if vst == "}":
                    break
                if not vst or (vst.startswith("//") and not vst.startswith("///")):
                    continue
                if vst.startswith("///"):
                    variant_docs.append(_strip_doc_line(vst))
                    continue
                if vst.startswith("#["):
                    continue
                variant = re.match(r"^([A-Z][A-Za-z0-9]*)\s*(?:=\s*(-?\d+))?\s*,?\s*$", vst)
                if not variant:
                    raise GeneratorError(f"{w}: unsupported enum variant line {vst!r}")
                vname = variant.group(1)
                vvalue = int(variant.group(2)) if variant.group(2) is not None else next_value
                next_value = vvalue + 1
                if not variant_docs:
                    raise GeneratorError(f"{w}.{vname}: enum variant is missing its documentation")
                values.append(EnumValue(vname, vvalue, _doc_text(variant_docs)))
                variant_docs = []
            if len(values) < 2:
                raise GeneratorError(f"{w}: enum must declare at least two variants")
            if len({v.name for v in values}) != len(values):
                raise GeneratorError(f"{w}: duplicate enum variant names")
            if len({v.value for v in values}) != len(values):
                raise GeneratorError(f"{w}: duplicate enum variant values")
            enums.append(EnumDef(name, rust_repr, PRIMITIVES[rust_repr], doc, tuple(values), "common"))
            pending_docs, pending_attrs = [], []
            continue
        if stripped.startswith("use ") or stripped.startswith("impl "):
            pending_docs, pending_attrs = [], []
            continue
        raise GeneratorError(f"{where}: unsupported item in common.rs: {stripped!r}")
    return newtypes, enums


def _parse_structs(path: Path, module: str) -> list[tuple[str, list[str], list[tuple[str, str, list[str]]]]]:
    """Parses top-level braced structs from an operation module; returns (name, docs, [(field, type, docs)])."""
    if not path.is_file():
        raise GeneratorError(f"operation_model: missing module file {path}")
    lines = path.read_text(encoding="utf-8").splitlines()
    result: list[tuple[str, list[str], list[tuple[str, str, list[str]]]]] = []
    pending_docs: list[str] = []
    i = 0
    n = len(lines)
    while i < n:
        stripped = lines[i].strip()
        i += 1
        if not stripped or stripped.startswith("//!") or stripped.startswith("#!["):
            continue
        if stripped.startswith("///"):
            pending_docs.append(_strip_doc_line(stripped))
            continue
        if stripped.startswith("//") or stripped.startswith("#["):
            continue
        match = re.match(r"^pub\s+struct\s+(\w+)\s*\{\s*(\})?\s*$", stripped)
        if not match:
            if stripped.startswith("use ") or stripped.startswith("impl "):
                pending_docs = []
                continue
            raise GeneratorError(f"operation_model/{module}.rs: unsupported top-level item {stripped!r}")
        name = match.group(1)
        if not re.match(r"^[A-Z][A-Za-z0-9]*$", name):
            raise GeneratorError(f"operation_model/{module}.rs:{name}: struct name must be PascalCase")
        if not pending_docs:
            raise GeneratorError(f"operation_model/{module}.rs:{name}: missing documentation block")
        fields: list[tuple[str, str, list[str]]] = []
        if match.group(2) == "}":
            result.append((name, pending_docs, fields))
            pending_docs = []
            continue
        field_docs: list[str] = []
        while True:
            if i >= n:
                raise GeneratorError(f"operation_model/{module}.rs:{name}: unterminated struct body")
            fst = lines[i].strip()
            i += 1
            if fst == "}":
                break
            if not fst or (fst.startswith("//") and not fst.startswith("///")):
                continue
            if fst.startswith("///"):
                field_docs.append(_strip_doc_line(fst))
                continue
            if fst.startswith("#["):
                continue
            fm = re.match(r"^pub\s+(\w+)\s*:\s*([\w:]+)\s*,?\s*$", fst)
            if not fm:
                raise GeneratorError(f"operation_model/{module}.rs:{name}: unsupported field line {fst!r}")
            fields.append((fm.group(1), fm.group(2), field_docs))
            field_docs = []
        result.append((name, pending_docs, fields))
        pending_docs = []
    return result


def _resolve_op_symbol(token: str, ids: dict[str, int], where: str) -> int:
    if token.isdigit():
        return int(token)
    if token in ids:
        return ids[token]
    raise GeneratorError(f"{where}: unknown id constant '{token}' (declare it in operation_model/ids.rs)")


def _split_tags(docs: list[str], where: str, allowed: set[str]) -> tuple[dict[str, str], str]:
    tags: dict[str, str] = {}
    doc_lines: list[str] = []
    in_doc = False
    for line in docs:
        stripped = line.strip()
        if not in_doc and stripped.startswith("@"):
            match = re.match(r"^@(\w+)(?:\s+(.*))?$", stripped)
            if not match:
                raise GeneratorError(f"{where}: malformed tag line {stripped!r}")
            tag, value = match.group(1), (match.group(2) or "").strip()
            if tag not in allowed:
                raise GeneratorError(f"{where}: unknown tag '@{tag}' (allowed: {', '.join('@' + t for t in sorted(allowed))})")
            if tag in tags:
                raise GeneratorError(f"{where}: duplicate tag '@{tag}'")
            tags[tag] = value
        else:
            in_doc = True
            if stripped:
                doc_lines.append(stripped)
    return tags, _doc_text(doc_lines)


def _check_csharp_type(rust_type: str, newtypes: dict[str, Newtype], enums: dict[str, EnumDef], where: str,
                       external_newtypes: dict[str, Newtype] | None = None) -> str:
    if rust_type in PRIMITIVES:
        return PRIMITIVES[rust_type]
    if rust_type in newtypes or rust_type in enums or (external_newtypes and rust_type in external_newtypes):
        return rust_type
    raise GeneratorError(
        f"{where}: unknown or unsupported type '{rust_type}' (allowed: Rust primitives {', '.join(sorted(PRIMITIVES))}, "
        "OperationModel newtypes/enums declared in common.rs)"
    )


def _validate_default(rust_type: str, default: str, range_text: str, csharp_type: str,
                      newtypes: dict[str, Newtype], enums: dict[str, EnumDef], where: str,
                      external_newtypes: dict[str, Newtype] | None = None) -> None:
    if rust_type in INT_BOUNDS:
        if not re.match(r"^-?\d+$", default):
            raise GeneratorError(f"{where}: optional default {default!r} must be an integer literal")
        value = int(default)
        low, high = INT_BOUNDS[rust_type]
        if value < low or value > high:
            raise GeneratorError(f"{where}: optional default {default} is outside {rust_type} range {low}..={high}")
        rng = re.match(r"^(-?\d+)\.\.=(-?\d+)$", range_text)
        if rng and not (int(rng.group(1)) <= value <= int(rng.group(2))):
            raise GeneratorError(f"{where}: optional default {default} is outside declared range {range_text}")
    elif rust_type in newtypes or (external_newtypes and rust_type in external_newtypes):
        if default != "default":
            raise GeneratorError(f"{where}: optional newtype parameter default must be `default`")
    elif rust_type == "bool":
        if default not in ("true", "false"):
            raise GeneratorError(f"{where}: optional bool default must be `true` or `false`")
    elif rust_type in enums:
        if default != "default" and default not in {v.name for v in enums[rust_type].values}:
            raise GeneratorError(f"{where}: optional enum default must be `default` or a declared variant of {rust_type}")
    else:
        raise GeneratorError(f"{where}: optional default is not supported for type '{rust_type}'")


def _parse_operation_struct(name: str, docs: list[str], fields: list[tuple[str, str, list[str]]],
                            module: str, ids: dict[str, int], newtypes: dict[str, Newtype],
                            enums: dict[str, EnumDef],
                            external_newtypes: dict[str, Newtype] | None = None) -> Operation:
    where = f"operation_model/{module}.rs:{name}"
    allowed = {
        "op", "class", "target", "schema", "receipt", "authority", "capability", "returns",
        "mechanism", "rawAction", "rawTarget", "rawValue",
    }
    tags, doc = _split_tags(docs, where, allowed)
    for required in ("op", "class", "target", "schema", "receipt", "authority", "capability"):
        if required not in tags or not tags[required]:
            raise GeneratorError(f"{where}: missing required tag '@{required}'")
    op_match = re.match(r"^(\w+)\s+([A-Z][A-Za-z0-9]*)$", tags["op"])
    if not op_match:
        raise GeneratorError(f"{where}: '@op' must be `@op <ID_CONST> <Name>` (found {tags['op']!r})")
    op_id = _resolve_op_symbol(op_match.group(1), ids, where)
    op_name = op_match.group(2)
    if name != op_name + "Op":
        raise GeneratorError(f"{where}: struct name must be '{op_name}Op' to match '@op ... {op_name}'")
    cls = tags["class"]
    if cls not in EXECUTION_CLASSES:
        raise GeneratorError(f"{where}: unknown execution class '{cls}'")
    if cls not in SUPPORTED_CLASSES:
        raise GeneratorError(f"{where}: execution class '{cls}' is declared in the vocabulary but not yet supported by the Phase 1 generator")
    target = tags["target"]
    if target not in TARGET_PARAM_TYPES and target not in ("None", "World"):
        raise GeneratorError(f"{where}: unknown target kind '{target}'")
    if target not in TARGETS_BY_CLASS[cls]:
        raise GeneratorError(f"{where}: target kind '{target}' is not valid for execution class '{cls}' (allowed: {', '.join(sorted(TARGETS_BY_CLASS[cls]))})")
    target_type = TARGET_PARAM_TYPES.get(target)
    receipt = tags["receipt"]
    if receipt != RECEIPT_BY_CLASS[cls]:
        raise GeneratorError(f"{where}: receipt semantics '{receipt}' does not match execution class '{cls}' (required: {RECEIPT_BY_CLASS[cls]})")
    authority = tags["authority"]
    authority_values = {v.name for v in enums["AuthorityKind"].values} if "AuthorityKind" in enums else set()
    if authority not in authority_values:
        raise GeneratorError(f"{where}: unknown authority '{authority}'")
    capability = tags["capability"]
    if not re.match(r"^[A-Za-z0-9_.-]+$", capability):
        raise GeneratorError(f"{where}: capability must be a non-empty token of letters/digits/._-")
    if not re.match(r"^\d+$", tags["schema"]) or int(tags["schema"]) < 1:
        raise GeneratorError(f"{where}: '@schema' must be a positive integer")
    schema_version = int(tags["schema"])
    if not doc:
        raise GeneratorError(f"{where}: operation documentation is missing after its tags")

    returns_type: str | None = None
    returns_csharp: str | None = None
    returns_doc: str | None = None
    if cls == "ReadQuery":
        if "returns" not in tags or not tags["returns"]:
            raise GeneratorError(f"{where}: ReadQuery operations must declare '@returns <type> <doc>'")
        rm = re.match(r"^([\w:]+)\s+(.+)$", tags["returns"])
        if not rm:
            raise GeneratorError(f"{where}: '@returns' must be `@returns <type> <doc>`")
        returns_type = rm.group(1)
        returns_csharp = _check_csharp_type(returns_type, newtypes, enums, where + " @returns", external_newtypes)
        returns_doc = rm.group(2).strip()
    elif "returns" in tags:
        raise GeneratorError(f"{where}: '@returns' is only valid for ReadQuery operations")

    # Range check against the class-specific reserved id range.
    range_names = {
        "LocalDeferredAction": ("LOCAL_ACTION_ID_MIN", "LOCAL_ACTION_ID_MAX"),
        "ReplicatedPlayerCommand": ("REPLICATED_COMMAND_ID_MIN", "REPLICATED_COMMAND_ID_MAX"),
        "ReadQuery": ("READ_QUERY_ID_MIN", "READ_QUERY_ID_MAX"),
    }[cls]
    low_id, high_id = ids[range_names[0]], ids[range_names[1]]
    if not (low_id <= op_id <= high_id):
        raise GeneratorError(f"{where}: operation id {op_id} is outside the {cls} range {low_id}..={high_id}")

    params: list[OpParam] = []
    seen_cs: set[str] = {"Target"}
    seen_optional = False
    for fname, rust_type, fdocs in fields:
        fwhere = f"{where}.{fname}"
        if not re.match(r"^[a-z][a-z0-9]*(?:_[a-z0-9]+)*$", fname):
            raise GeneratorError(f"{fwhere}: parameter field name must be snake_case")
        if not fdocs:
            raise GeneratorError(f"{fwhere}: parameter is missing its `/// @param <range> <required|optional=default>` tag")
        pm = re.match(r"^@param\s+(\S+)\s+(required|optional=(\S+))$", fdocs[0].strip())
        if not pm:
            raise GeneratorError(f"{fwhere}: parameter doc must start with `@param <range> <required|optional=<default>>` (found {fdocs[0]!r})")
        range_text = pm.group(1)
        required = pm.group(2) == "required"
        default = None if required else pm.group(3)
        pdoc = _doc_text(fdocs[1:])
        if not pdoc:
            raise GeneratorError(f"{fwhere}: parameter documentation is missing after its @param tag")
        csharp_type = _check_csharp_type(rust_type, newtypes, enums, fwhere, external_newtypes)
        if range_text == "any":
            pass
        elif range_text == "nonzero":
            if (rust_type not in INT_BOUNDS and rust_type not in newtypes and rust_type not in enums
                    and not (external_newtypes and rust_type in external_newtypes)):
                raise GeneratorError(f"{fwhere}: range 'nonzero' is only valid for integer primitives, newtypes and enums")
        else:
            rm = re.match(r"^(-?\d+)\.\.=(-?\d+)$", range_text)
            if not rm:
                raise GeneratorError(f"{fwhere}: range must be `any`, `nonzero` or `<min>..=<max>` (found {range_text!r})")
            if rust_type in INT_BOUNDS:
                bound_type = rust_type
            elif rust_type in enums:
                # Enum-backed parameters may declare the assignable numeric
                # subset (for example MissionType 0..=31 excludes None=255).
                bound_type = enums[rust_type].rust_repr
            else:
                raise GeneratorError(f"{fwhere}: numeric range is only valid for integer primitive or enum parameters, not '{rust_type}'")
            low, high = int(rm.group(1)), int(rm.group(2))
            type_low, type_high = INT_BOUNDS[bound_type]
            if low > high or low < type_low or high > type_high:
                raise GeneratorError(f"{fwhere}: range {range_text} is invalid or outside {bound_type} bounds {type_low}..={type_high}")
        if not required:
            assert default is not None
            _validate_default(rust_type, default, range_text, csharp_type, newtypes, enums, fwhere, external_newtypes)
        elif seen_optional:
            raise GeneratorError(f"{fwhere}: required parameter cannot follow an optional parameter")
        if not required:
            seen_optional = True
        cs_name = _pascal(fname)
        if cs_name in seen_cs or cs_name in RESERVED_RECORD_NAMES:
            raise GeneratorError(f"{fwhere}: C# property '{cs_name}' collides with another request member")
        seen_cs.add(cs_name)
        params.append(OpParam(fname, cs_name, _lower_camel(fname), rust_type, csharp_type, range_text, required, default, pdoc))
    mechanism: DirectHostActionBinding | None = None
    mechanism_tags = ("mechanism", "rawAction", "rawTarget", "rawValue")
    if any(tag in tags for tag in mechanism_tags):
        for required in mechanism_tags:
            if required not in tags or not tags[required]:
                raise GeneratorError(f"{where}: missing required tag '@{required}' for an explicit mechanism binding")
        if cls != "LocalDeferredAction":
            raise GeneratorError(f"{where}: @mechanism DirectHostAction is only valid for LocalDeferredAction operations")
        if tags["mechanism"] != "DirectHostAction":
            raise GeneratorError(f"{where}: unknown @mechanism '{tags['mechanism']}' (supported: DirectHostAction)")
        if not re.match(r"^\d+$", tags["rawAction"]):
            raise GeneratorError(f"{where}: @rawAction must be a positive decimal integer")
        raw_action = int(tags["rawAction"])
        if raw_action < 1 or raw_action > 2147483647:
            raise GeneratorError(f"{where}: @rawAction {raw_action} is outside the positive signed 32-bit Host.Action range")
        if raw_action != op_id:
            raise GeneratorError(
                f"{where}: @rawAction {raw_action} must equal the frozen operation id {op_id} for DirectHostAction migration"
            )
        tm = re.match(r"^([a-z][a-z0-9_]*):([A-Za-z0-9]+)$", tags["rawTarget"])
        if not tm:
            raise GeneratorError(f"{where}: '@rawTarget' must be `<operand>:<encoding>`")
        target_operand, target_encoding = tm.groups()
        if target_operand != "target" or target_type != "ObjectId":
            raise GeneratorError(
                f"{where}: DirectHostAction target operand must be the implicit Techno target encoded as ObjectHandle"
            )
        if target_encoding not in DIRECT_TARGET_ENCODINGS:
            raise GeneratorError(
                f"{where}: unsupported DirectHostAction target encoding '{target_encoding}' "
                f"(supported: {', '.join(sorted(DIRECT_TARGET_ENCODINGS))})"
            )
        expected_rust, expected_cs = DIRECT_TARGET_ENCODINGS[target_encoding]
        if target_type != expected_rust or target_type != expected_cs:
            raise GeneratorError(f"{where}: target encoding {target_encoding} requires {expected_rust}/{expected_cs}, got {target_type}")
        vm = re.match(r"^([a-z][a-z0-9_]*):([A-Za-z0-9]+)$", tags["rawValue"])
        if not vm:
            raise GeneratorError(f"{where}: '@rawValue' must be `<operand>:<encoding>`")
        value_operand, value_encoding = vm.groups()
        bound = [p for p in params if p.name == value_operand]
        if len(bound) != 1 or len(params) != 1:
            raise GeneratorError(
                f"{where}: DirectHostAction v1 binds exactly one explicit value parameter; '{value_operand}' must be that sole parameter"
            )
        value_param = bound[0]
        if value_encoding not in DIRECT_VALUE_ENCODINGS:
            raise GeneratorError(
                f"{where}: unsupported DirectHostAction value encoding '{value_encoding}' "
                f"(supported: {', '.join(sorted(DIRECT_VALUE_ENCODINGS))})"
            )
        expected_rust, expected_cs = DIRECT_VALUE_ENCODINGS[value_encoding]
        # RFC 0002 R28/G14: an enum whose underlying repr matches the closed
        # wire codec is a valid semantic parameter (for example MissionType : u8
        # for Unsigned8). The generated proxy validates assignability and casts
        # to the wire type only at the internal codec boundary.
        enum_compatible = (
            value_encoding == "Unsigned8"
            and value_param.type in enums
            and enums[value_param.type].rust_repr == expected_rust
            and enums[value_param.type].csharp_underlying == expected_cs
        )
        if not enum_compatible and (value_param.type != expected_rust or value_param.csharp_type != expected_cs):
            raise GeneratorError(
                f"{where}: value encoding {value_encoding} requires {expected_rust}/{expected_cs}, "
                f"got {value_param.type}/{value_param.csharp_type}"
            )
        mechanism = DirectHostActionBinding(
            raw_action=raw_action,
            target_operand=target_operand,
            target_encoding=target_encoding,
            value_operand=value_operand,
            value_encoding=value_encoding,
        )
    return Operation(op_id, op_name, cls, target, schema_version, receipt, authority, capability,
                     returns_type, returns_csharp, returns_doc, doc, tuple(params), module,
                     mechanism=mechanism)


def _parse_hook_fields(fields: list[tuple[str, str, list[str]]], newtypes: dict[str, Newtype],
                       enums: dict[str, EnumDef], where: str,
                       external_newtypes: dict[str, Newtype] | None = None) -> tuple[HookField, ...]:
    result: list[HookField] = []
    seen: set[str] = set()
    for fname, rust_type, fdocs in fields:
        fwhere = f"{where}.{fname}"
        if not re.match(r"^[a-z][a-z0-9]*(?:_[a-z0-9]+)*$", fname):
            raise GeneratorError(f"{fwhere}: hook field name must be snake_case")
        doc = _doc_text(fdocs)
        if not doc:
            raise GeneratorError(f"{fwhere}: hook field is missing its documentation")
        if fdocs[0].strip().startswith("@"):
            raise GeneratorError(f"{fwhere}: hook field documentation must not start with a tag")
        csharp_type = _check_csharp_type(rust_type, newtypes, enums, fwhere, external_newtypes)
        cs_name = _pascal(fname)
        if cs_name in seen or cs_name in RESERVED_RECORD_NAMES:
            raise GeneratorError(f"{fwhere}: C# property '{cs_name}' collides with another hook record member")
        seen.add(cs_name)
        result.append(HookField(fname, cs_name, _lower_camel(fname), rust_type, csharp_type, doc))
    return tuple(result)


# ---------------------------------------------------------------------------
# Generic event hook wire binding (EventModel -> generated typed event runtime)
# ---------------------------------------------------------------------------
# A hook opts into the model-driven generic event runtime with
#   @dispatch generic
#   @wire <raw ABI payload struct>       (e.g. HouseHookPayload)
#   @legacy <frozen managed *Call struct> (optional; default typed callback bridges here)
# The raw struct name is resolved against the frozen raw ABI schema
# (specs/abi/native-abi.v1.json), which is also the source of the raw C# ABI
# structs. Field binding is deliberately mechanical and flat: every declared
# typed payload field must have the same PascalCase name in the raw wire struct
# (and in the legacy call when one is declared). No per-event decode code is
# written by hand in OreoExtensionGenerator.cs or the SDK.
GENERIC_HOOK_DISPATCHES = ("handwritten", "generic")
OBJECT_RELAY_SHAPES = ("subject", "subjectFrame")
_HOOK_WIRE_READERS: dict[str, tuple[str, int]] = {
    "ulong": ("ReadUInt64LittleEndian", 8),
    "long": ("ReadInt64LittleEndian", 8),
    "int": ("ReadInt32LittleEndian", 4),
    "uint": ("ReadUInt32LittleEndian", 4),
}
_HOOK_CS_PRIMITIVES = set(PRIMITIVES.values())
_ABI_SCHEMA_CACHE: dict | None = None


def _abi_schema_structs() -> dict:
    """Loads the frozen raw ABI struct declarations used for generic event wire binding."""
    global _ABI_SCHEMA_CACHE
    if _ABI_SCHEMA_CACHE is None:
        path = ROOT / "specs" / "abi" / "native-abi.v1.json"
        try:
            _ABI_SCHEMA_CACHE = json.loads(path.read_text(encoding="utf-8"))
        except OSError as exc:
            raise GeneratorError(f"generic hook dispatch requires the frozen raw ABI schema at {path.relative_to(ROOT).as_posix()}: {exc}") from exc
    return _ABI_SCHEMA_CACHE


def _abi_struct_layout(struct_name: str, where: str, expected_layout: str) -> tuple[dict[str, tuple[str, int, str]], int]:
    """Returns ({field_name: (type, offset, access)}, byte_size) using C# sequential layout rules."""
    structs = _abi_schema_structs().get("structs", {})
    entry = structs.get(struct_name)
    if entry is None:
        raise GeneratorError(f"{where}: struct '{struct_name}' is not declared in specs/abi/native-abi.v1.json")
    if entry.get("layout") != expected_layout:
        raise GeneratorError(f"{where}: struct '{struct_name}' has raw ABI layout '{entry.get('layout')}', expected '{expected_layout}'")
    fields = entry.get("fields", [])
    offset = 0
    max_align = 1
    layout: dict[str, tuple[str, int, str]] = {}
    for field in fields:
        ftype = field.get("type", "")
        size_align = {
            "bool": (1, 1), "byte": (1, 1), "sbyte": (1, 1),
            "short": (2, 2), "ushort": (2, 2),
            "int": (4, 4), "uint": (4, 4),
            "long": (8, 8), "ulong": (8, 8),
            "float": (4, 4), "double": (8, 8),
        }.get(ftype)
        if size_align is None:
            raise GeneratorError(f"{where}: raw ABI struct '{struct_name}' field '{field.get('name')}' has unsupported type '{ftype}' for generic hook wire binding")
        size, align = size_align
        offset = (offset + align - 1) // align * align
        layout[field["name"]] = (ftype, offset, field.get("access", "public"))
        offset += size
        max_align = max(max_align, align)
    size = (offset + max_align - 1) // max_align * max_align
    return layout, size


def _bind_generic_hook(hook: Hook, payload_fields: tuple[HookField, ...], wire: str, legacy_call: str, object_relay: str, where: str) -> Hook:
    """Validates and resolves the mechanical raw/legacy binding for one @dispatch generic event hook."""
    if hook.kind != "Event":
        raise GeneratorError(f"{where}: '@dispatch generic' supports observational Event hooks only (got {hook.kind}); decisions keep their handwritten chain/writeback semantics")
    if hook.result_fields is not None:
        raise GeneratorError(f"{where}: '@dispatch generic' events must not declare a result struct")
    if not wire:
        raise GeneratorError(f"{where}: '@dispatch generic' requires '@wire <raw ABI payload struct>'")
    raw_layout, raw_size = _abi_struct_layout(wire, where, "wire")
    wire_fields: list[HookWireField] = []
    for field in payload_fields:
        raw = raw_layout.get(field.cs_name)
        if raw is None or raw[2] != "public":
            raise GeneratorError(
                f"{where}: payload field '{field.name}' (C# '{field.cs_name}') has no public '{field.cs_name}' field in raw wire struct '{wire}'"
            )
        raw_type, raw_offset, _access = raw
        if raw_type not in _HOOK_WIRE_READERS:
            raise GeneratorError(
                f"{where}: raw wire struct '{wire}' field '{field.cs_name}' has type '{raw_type}'; generic event decode currently supports flat {', '.join(sorted(_HOOK_WIRE_READERS))} fields"
            )
        if field.csharp_type == raw_type:
            conversion = "direct"
        elif field.csharp_type not in _HOOK_CS_PRIMITIVES and re.match(r"^[A-Z][A-Za-z0-9]*$", field.csharp_type):
            conversion = "newtype"  # generated value newtype wrapping the raw primitive (.Value / ctor)
        else:
            raise GeneratorError(
                f"{where}: payload field '{field.name}' C# type '{field.csharp_type}' is not wire-compatible with raw '{raw_type}' in '{wire}'"
            )
        wire_fields.append(HookWireField(field.name, field.cs_name, raw_type, raw_offset, field.csharp_type, conversion))
    public_wire = [name for name, (_t, _o, access) in raw_layout.items() if access == "public"]
    if len(public_wire) != len(payload_fields):
        raise GeneratorError(
            f"{where}: raw wire struct '{wire}' has public fields {public_wire} but payload declares {[f.cs_name for f in payload_fields]}; generic binding is flat and 1:1"
        )
    legacy_fields: list[tuple[str, str]] = []
    if legacy_call:
        managed_layout, _managed_size = _abi_struct_layout(legacy_call, where, "managed")
        legacy_public = {name: ftype for name, (ftype, _offset, access) in managed_layout.items() if access == "public"}
        if set(legacy_public) != {f.cs_name for f in payload_fields}:
            raise GeneratorError(
                f"{where}: legacy call struct '{legacy_call}' public fields {sorted(legacy_public)} do not match payload fields {[f.cs_name for f in payload_fields]}"
            )
        for field, wire_field in zip(payload_fields, wire_fields):
            legacy_type = legacy_public[field.cs_name]
            if legacy_type != wire_field.raw_type:
                raise GeneratorError(
                    f"{where}: legacy call '{legacy_call}.{field.cs_name}' has type '{legacy_type}' but wire field type is '{wire_field.raw_type}'; generic legacy mirror currently requires identical primitive types"
                )
            legacy_fields.append((field.cs_name, legacy_type))
    if object_relay and object_relay not in OBJECT_RELAY_SHAPES:
        raise GeneratorError(f"{where}: unknown '@objectRelay' value '{object_relay}' (allowed: {', '.join(OBJECT_RELAY_SHAPES)})")
    if object_relay:
        subject = next((wf for wf in wire_fields if wf.name == "subject"), None)
        if subject is None or subject.raw_type != "ulong":
            raise GeneratorError(f"{where}: '@objectRelay {object_relay}' requires a flat 'subject' payload field backed by a raw ulong")
    return Hook(
        hook.id, hook.name, hook.kind, hook.category, hook.doc,
        payload_fields, hook.result_fields, hook.module,
        dispatch=hook.dispatch, wire=wire, legacy_call=legacy_call,
        wire_fields=tuple(wire_fields), legacy_fields=tuple(legacy_fields), object_relay=object_relay,
    )


def _parse_hooks_module(path: Path, ids: dict[str, int], newtypes: dict[str, Newtype],
                        enums: dict[str, EnumDef],
                        external_newtypes: dict[str, Newtype] | None = None) -> tuple[Hook, ...]:
    structs = _parse_structs(path, "hooks")
    payloads: dict[str, Hook] = {}
    results: dict[str, tuple[HookField, ...]] = {}
    for name, docs, fields in structs:
        where = f"operation_model/hooks.rs:{name}"
        if docs and docs[0].strip().startswith("@"):
            tags, doc = _split_tags(docs, where, {"hook", "kind", "category", "dispatch", "wire", "legacy", "objectRelay"})
            for required in ("hook", "kind", "category"):
                if required not in tags or not tags[required]:
                    raise GeneratorError(f"{where}: missing required tag '@{required}'")
            hm = re.match(r"^(\w+)\s+([A-Z][A-Za-z0-9]*)$", tags["hook"])
            if not hm:
                raise GeneratorError(f"{where}: '@hook' must be `@hook <ID_CONST> <Name>`")
            hook_id = _resolve_op_symbol(hm.group(1), ids, where)
            hook_name = hm.group(2)
            if name != hook_name + "HookPayload":
                raise GeneratorError(f"{where}: payload struct name must be '{hook_name}HookPayload'")
            if hook_name in payloads:
                raise GeneratorError(f"{where}: duplicate hook '{hook_name}'")
            kind = tags["kind"]
            if "HookKind" not in enums or kind not in {v.name for v in enums["HookKind"].values}:
                raise GeneratorError(f"{where}: unknown hook kind '{kind}'")
            category = tags["category"]
            if "HookCategory" not in enums or category not in {v.name for v in enums["HookCategory"].values}:
                raise GeneratorError(f"{where}: unknown hook category '{category}'")
            if not (ids["HOOK_ID_MIN"] <= hook_id <= ids["HOOK_ID_MAX"]):
                raise GeneratorError(f"{where}: hook id {hook_id} is outside range {ids['HOOK_ID_MIN']}..={ids['HOOK_ID_MAX']}")
            if not doc:
                raise GeneratorError(f"{where}: hook documentation is missing after its tags")
            payload_fields = _parse_hook_fields(fields, newtypes, enums, where, external_newtypes)
            dispatch = tags.get("dispatch", "handwritten")
            if dispatch not in GENERIC_HOOK_DISPATCHES:
                raise GeneratorError(f"{where}: unknown '@dispatch' value '{dispatch}' (allowed: {', '.join(GENERIC_HOOK_DISPATCHES)})")
            hook = Hook(hook_id, hook_name, kind, category, doc, payload_fields, None, "hooks", dispatch=dispatch)
            if dispatch == "generic":
                if "legacy" in tags and not tags["legacy"]:
                    raise GeneratorError(f"{where}: '@legacy' requires a frozen managed *Call struct name")
                hook = _bind_generic_hook(hook, payload_fields, tags.get("wire", ""), tags.get("legacy", ""), tags.get("objectRelay", ""), where)
            else:
                if "wire" in tags or "legacy" in tags or "objectRelay" in tags:
                    raise GeneratorError(f"{where}: '@wire'/'@legacy'/'@objectRelay' bindings require '@dispatch generic'")
            payloads[hook_name] = hook
        elif name.endswith("HookResult"):
            hook_name = name[: -len("HookResult")]
            if hook_name in results:
                raise GeneratorError(f"{where}: duplicate hook result struct")
            if docs and docs[0].strip().startswith("@"):
                raise GeneratorError(f"{where}: hook result struct must use plain documentation, not tags")
            if not _doc_text(docs):
                raise GeneratorError(f"{where}: hook result struct is missing its documentation")
            if any(line.strip().startswith("@") for line in docs):
                raise GeneratorError(f"{where}: hook result documentation must not start with a tag")
            results[hook_name] = _parse_hook_fields(fields, newtypes, enums, where, external_newtypes)
        else:
            raise GeneratorError(f"{where}: hook module struct must be a `@hook` payload or `<Name>HookResult` result")
    for hook_name in results:
        if hook_name not in payloads:
            raise GeneratorError(f"operation_model/hooks.rs: result struct '{hook_name}HookResult' has no matching '{hook_name}HookPayload'")
    hooks: list[Hook] = []
    for hook_name, payload in payloads.items():
        hooks.append(Hook(payload.id, payload.name, payload.kind, payload.category, payload.doc,
                          payload.payload_fields, results.get(hook_name), "hooks",
                          dispatch=payload.dispatch, wire=payload.wire, legacy_call=payload.legacy_call,
                          wire_fields=payload.wire_fields, legacy_fields=payload.legacy_fields,
                          object_relay=payload.object_relay))
    return tuple(hooks)


def load_operation_model(model_dir: Path | str, read_newtypes: dict[str, Newtype] | None = None) -> OperationModel:
    """Parses and validates the Operation/EventModel subtree of a ReadModel source directory."""
    op_dir = Path(model_dir) / OPERATION_MODEL_MODULE
    external_newtypes = dict(read_newtypes or {})
    version, major, _modules = _parse_op_mod(op_dir / "mod.rs")
    ids = _parse_op_ids((op_dir / "ids.rs").read_text(encoding="utf-8"))
    newtypes_list, enums_list = _parse_common_types((op_dir / "common.rs").read_text(encoding="utf-8"), "operation_model/common.rs")
    newtypes = {nt.name: nt for nt in newtypes_list}
    enums = {en.name: en for en in enums_list}
    if len(newtypes) != len(newtypes_list) or len(enums) != len(enums_list):
        raise GeneratorError("operation_model/common.rs: duplicate type names")
    for required_enum in ("ExecutionClass", "ReceiptSemantics", "AuthorityKind", "TargetKind",
                          "ReceiptKind", "OperationStatus", "HookKind", "HookCategory"):
        if required_enum not in enums:
            raise GeneratorError(f"operation_model/common.rs: missing required enum '{required_enum}'")
    for value in EXECUTION_CLASSES:
        if value not in {v.name for v in enums["ExecutionClass"].values}:
            raise GeneratorError(f"operation_model/common.rs: ExecutionClass is missing variant '{value}'")
    for value in ("QueuedOnly", "AcceptedTentative", "Synchronous"):
        if value not in {v.name for v in enums["ReceiptSemantics"].values}:
            raise GeneratorError(f"operation_model/common.rs: ReceiptSemantics is missing variant '{value}'")
    for value in ("Accepted", "Executed", "Refused"):
        if value not in {v.name for v in enums["ReceiptKind"].values}:
            raise GeneratorError(f"operation_model/common.rs: ReceiptKind is missing variant '{value}'")
    for value in ("Ok", "InvalidArgument", "Unavailable", "Refused", "Limit", "VersionMismatch", "Unsupported"):
        if value not in {v.name for v in enums["OperationStatus"].values}:
            raise GeneratorError(f"operation_model/common.rs: OperationStatus is missing variant '{value}'")

    operations: list[Operation] = []
    for module in ("actions", "commands", "queries"):
        for name, docs, fields in _parse_structs(op_dir / f"{module}.rs", module):
            if not docs or not docs[0].strip().startswith("@op"):
                raise GeneratorError(f"operation_model/{module}.rs:{name}: struct is missing a leading '@op' tag")
            operations.append(_parse_operation_struct(name, docs, fields, module, ids, newtypes, enums, external_newtypes))
    hooks = _parse_hooks_module(op_dir / "hooks.rs", ids, newtypes, enums, external_newtypes)

    op_names = [o.name for o in operations]
    op_ids = [o.id for o in operations]
    if len(set(op_names)) != len(op_names):
        raise GeneratorError(f"duplicate operation name(s): {sorted({n for n in op_names if op_names.count(n) > 1})}")
    if len(set(op_ids)) != len(op_ids):
        raise GeneratorError(f"duplicate operation id(s): {sorted({i for i in op_ids if op_ids.count(i) > 1})}")
    hook_names = [h.name for h in hooks]
    hook_ids = [h.id for h in hooks]
    if len(set(hook_names)) != len(hook_names):
        raise GeneratorError(f"duplicate hook name(s): {sorted({n for n in hook_names if hook_names.count(n) > 1})}")
    if len(set(hook_ids)) != len(hook_ids):
        raise GeneratorError(f"duplicate hook id(s): {sorted({i for i in hook_ids if hook_ids.count(i) > 1})}")
    if not operations and not hooks:
        raise GeneratorError("Operation/EventModel declares no operations or hooks")

    # All generated type names must be unique across the binding assembly.
    generated_names: list[str] = []
    generated_names += [nt.name for nt in newtypes_list] + [en.name for en in enums_list]
    for o in operations:
        generated_names += [o.request_type, o.receipt_type, o.result_type, o.params_type]
    for h in hooks:
        generated_names += [h.payload_type, h.callback_type]
        if h.result_type:
            generated_names.append(h.result_type)
    generated_names += [
        "OperationDescriptor", "ParamDescriptor", "OperationGuards", "HookDescriptor",
        "ILocalActionHost", "IReplicatedCommandHost", "IReadQueryHost",
        "LocalActionProxy", "ReplicatedCommandProxy", "ReadQueryProxy",
        "LocalActionIds", "LocalActionDescriptors", "ReplicatedCommandIds", "ReplicatedCommandDescriptors",
        "ReadQueryIds", "ReadQueryDescriptors", "HookIds", "HookDescriptors",
        "OperationContract", "FakeLocalActionHost", "FakeReplicatedCommandHost", "FakeReadQueryHost",
    ]
    duplicates = sorted({n for n in generated_names if generated_names.count(n) > 1})
    if duplicates:
        raise GeneratorError(f"generated C# operation type name collision(s): {', '.join(duplicates)}")
    return OperationModel(version, major, ids, tuple(newtypes_list), tuple(enums_list), tuple(operations), tuple(hooks))


# ---------------------------------------------------------------------------
# Rust source parsing
# ---------------------------------------------------------------------------


def _doc_text(lines: list[str]) -> str:
    return " ".join(line.strip() for line in lines if line.strip()).strip()


def _split_tag(lines: list[str], expected_tag: str, where: str) -> str:
    """Strips a leading ``@tag`` from the first doc line and returns the doc text."""
    if not lines:
        raise GeneratorError(f"{where}: missing documentation tag '@{expected_tag}'")
    first = lines[0].strip()
    match = re.match(r"^@" + re.escape(expected_tag) + r"(?:\s+(.*))?$", first)
    if not match:
        raise GeneratorError(f"{where}: documentation must start with '@{expected_tag} <doc>' (found {first!r})")
    rest = ([match.group(1) or ""] + lines[1:])
    doc = _doc_text(rest)
    if not doc:
        raise GeneratorError(f"{where}: '@{expected_tag}' must be followed by documentation text")
    return doc


def _parse_lib(lib_path: Path) -> tuple[str, int, list[str]]:
    if not lib_path.is_file():
        raise GeneratorError(f"missing ReadModel crate root: {lib_path}")
    text = lib_path.read_text(encoding="utf-8")
    version_match = re.search(r'pub\s+const\s+MODEL_VERSION\s*:\s*&str\s*=\s*"([^"]+)"\s*;', text)
    major_match = re.search(r"pub\s+const\s+MODEL_MAJOR\s*:\s*u32\s*=\s*(\d+)\s*;", text)
    if not version_match:
        raise GeneratorError("lib.rs: missing `pub const MODEL_VERSION: &str = \"...\";`")
    if not major_match:
        raise GeneratorError("lib.rs: missing `pub const MODEL_MAJOR: u32 = N;`")
    version = version_match.group(1)
    if not re.match(r"^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$", version):
        raise GeneratorError(f"lib.rs: MODEL_VERSION {version!r} is not major.minor.patch semver")
    major = int(major_match.group(1))
    if int(version.split(".", 1)[0]) != major:
        raise GeneratorError(f"lib.rs: MODEL_MAJOR {major} does not match MODEL_VERSION {version!r}")
    declared_modules = re.findall(r"^\s*pub\s+mod\s+(\w+)\s*;\s*$", text, re.M)
    # Operation/EventModel, the handwritten generic adapter (`provider`) and
    # generator-owned Rust outputs (`generated`) are crate modules, not model
    # domain modules; only domain modules carry `//! @domain`.
    if OPERATION_MODEL_MODULE not in declared_modules:
        raise GeneratorError(f"lib.rs: missing `pub mod {OPERATION_MODEL_MODULE};` for the Operation/EventModel subtree")
    modules = [module for module in declared_modules if module not in NON_MODEL_MODULES]
    if not modules:
        raise GeneratorError("lib.rs: no `pub mod <module>;` declarations found")
    if len(set(modules)) != len(modules):
        raise GeneratorError(f"lib.rs: duplicate module declarations: {modules}")
    all_uses = re.findall(r"^\s*pub\s+use\s+(\w+)::\*;\s*$", text, re.M)
    if OPERATION_MODEL_MODULE not in all_uses:
        raise GeneratorError(f"lib.rs: `{OPERATION_MODEL_MODULE}` is not re-exported with `pub use {OPERATION_MODEL_MODULE}::*;`")
    uses = [name for name in all_uses if name not in NON_MODEL_MODULES]
    uses_set = set(uses)
    for module in modules:
        if module not in uses_set:
            raise GeneratorError(f"lib.rs: module '{module}' is not re-exported with `pub use {module}::*;`")
    model_declared = set(modules)
    for module in uses_set:
        if module not in model_declared:
            raise GeneratorError(f"lib.rs: `pub use {module}::*;` refers to an undeclared module")
    return version, major, modules


def _parse_source(line: str, rust_type: str, where: str, array_len: int | None = None) -> FieldSource:
    match = re.match(r"^@source\s+([a-z_]+)(?:\(([^)]*)\))?(?:\s+([a-z0-9_]+))?$", line.strip())
    if not match:
        raise GeneratorError(
            f"{where}: field doc must contain `@source <kind>(<args>) <conversion>` (found {line!r})"
        )
    kind, raw_arg, conversion = match.group(1), match.group(2), match.group(3)
    if kind not in SOURCE_KINDS:
        raise GeneratorError(
            f"{where}: unknown @source kind '{kind}'; allowed closed set: {', '.join(SOURCE_KINDS)}"
        )
    if conversion not in CONVERSIONS:
        raise GeneratorError(
            f"{where}: @source {kind} must declare conversion from {', '.join(CONVERSIONS)} (found {conversion!r})"
        )
    arg = (raw_arg or "").strip()
    if kind == "roster_slot":
        if array_len is None:
            raise GeneratorError(
                f"{where}: roster_slot source is only valid on a fixed-size bounded list field `[ObjectId; N]`"
            )
        if arg not in ROSTER_FAMILIES:
            raise GeneratorError(
                f"{where}: roster_slot source must name one of {', '.join(sorted(ROSTER_FAMILIES))} (found {arg!r})"
            )
        if rust_type != "ObjectId" or conversion != "handle_u64":
            raise GeneratorError(
                f"{where}: roster_slot({arg}) requires [ObjectId; N] with conversion handle_u64 "
                f"(found [{rust_type}; {array_len}] {conversion})"
            )
        return FieldSource(kind, arg, conversion)
    if array_len is not None:
        raise GeneratorError(
            f"{where}: fixed-size bounded list fields `[ObjectId; N]` require `@source roster_slot(<family>) handle_u64` "
            f"(found {kind})"
        )
    expected = TYPE_CONVERSIONS.get(rust_type)
    if expected is None and rust_type in SHARED_SEMANTIC_ENUM_NAMES:
        # Shared semantic enums are read from the raw signed integer reader
        # family and validated by the generated checked enum decoder.
        expected = "raw_i64"
    if kind == "target":
        if arg not in TARGET_FIELD_TYPES:
            raise GeneratorError(f"{where}: target source must name one of {', '.join(TARGET_FIELD_TYPES)} (found {arg!r})")
        expected_type, expected_conversion = TARGET_FIELD_TYPES[arg]
        if rust_type != expected_type:
            raise GeneratorError(f"{where}: target({arg}) yields {expected_type} but field type is {rust_type}")
        if conversion != expected_conversion:
            raise GeneratorError(f"{where}: target({arg}) must use conversion {expected_conversion} (found {conversion})")
        return FieldSource(kind, arg, conversion)
    if kind == "reader":
        if not re.fullmatch(r"\d+", arg):
            raise GeneratorError(f"{where}: reader source needs a numeric Reader property id (found {arg!r})")
        property_id = int(arg)
        if property_id not in READER_PROPERTY_IDS:
            raise GeneratorError(f"{where}: reader({property_id}) is not in the documented generic Reader property family")
        if expected is None:
            raise GeneratorError(f"{where}: reader source does not support field type {rust_type}")
        if conversion != expected:
            raise GeneratorError(f"{where}: reader({arg}) for {rust_type} must use conversion {expected} (found {conversion})")
        return FieldSource(kind, str(property_id), conversion)
    if kind == "type_field":
        if arg not in TYPE_FIELDS:
            raise GeneratorError(f"{where}: type_field source must name one of {', '.join(TYPE_FIELDS)} (found {arg!r})")
        expected_type = "f64" if arg == "size_limit" else ("bool" if arg in ("insignificant", "dont_score") else "i32")
        expected_conversion = TYPE_FIELDS[arg]
        if rust_type != expected_type or conversion != expected_conversion:
            raise GeneratorError(
                f"{where}: type_field({arg}) requires {expected_type} with conversion {expected_conversion} "
                f"(found {rust_type} {conversion})"
            )
        return FieldSource(kind, arg, conversion)
    if kind == "art_presence":
        if arg not in ART_FIELDS:
            raise GeneratorError(f"{where}: art_presence source must name one of {', '.join(sorted(ART_FIELDS))} (found {arg!r})")
        if rust_type != "bool" or conversion != "bool_nonzero":
            raise GeneratorError(f"{where}: art_presence({arg}) requires bool with conversion bool_nonzero (found {rust_type} {conversion})")
        return FieldSource(kind, arg, conversion)
    if kind in FIELD_SOURCE_TABLES:
        table = FIELD_SOURCE_TABLES[kind]
        if arg not in table:
            raise GeneratorError(f"{where}: {kind} source must name one of {', '.join(table)} (found {arg!r})")
        expected_type, expected_conversion = table[arg]
        if rust_type != expected_type or conversion != expected_conversion:
            raise GeneratorError(
                f"{where}: {kind}({arg}) requires {expected_type} with conversion {expected_conversion} "
                f"(found {rust_type} {conversion})"
            )
        return FieldSource(kind, arg, conversion)
    if kind == "house_credits":
        if arg not in ("", "house_credits"):
            raise GeneratorError(f"{where}: house_credits takes no argument (found {arg!r})")
        if rust_type != "i64" or conversion != "raw_i64":
            raise GeneratorError(f"{where}: house_credits requires i64 with conversion raw_i64 (found {rust_type} {conversion})")
        return FieldSource(kind, "", conversion)
    if kind == "constant":
        if arg not in CONSTANT_FIELDS:
            raise GeneratorError(f"{where}: constant source must name one of {', '.join(sorted(CONSTANT_FIELDS))} (found {arg!r})")
        if rust_type != "u32" or conversion != "narrow_u32":
            raise GeneratorError(f"{where}: constant({arg}) requires u32 with conversion narrow_u32 (found {rust_type} {conversion})")
        return FieldSource(kind, arg, conversion)
    if kind == "custom":
        name_match = re.fullmatch(r'(?:"([A-Za-z_][A-Za-z0-9_.-]*)"|([A-Za-z_][A-Za-z0-9_.-]*))', arg)
        if not name_match:
            raise GeneratorError(f"{where}: custom source requires a quoted or bare source name (found {arg!r})")
        name = name_match.group(1) or name_match.group(2)
        if expected is None:
            raise GeneratorError(f"{where}: custom source does not support field type {rust_type}")
        if conversion != expected:
            raise GeneratorError(f"{where}: custom(\"{name}\") for {rust_type} must use conversion {expected} (found {conversion})")
        return FieldSource(kind, name, conversion)
    if kind == "deferred":
        if not re.fullmatch(r"[A-Za-z_][A-Za-z0-9_.-]*", arg):
            raise GeneratorError(f"{where}: deferred source requires a reason token (found {arg!r})")
        if expected is None:
            raise GeneratorError(f"{where}: deferred source does not support field type {rust_type}")
        if conversion != expected:
            raise GeneratorError(f"{where}: deferred({arg}) for {rust_type} must use conversion {expected} (found {conversion})")
        return FieldSource(kind, arg, conversion)
    # computed
    if arg != "status" or rust_type != "ReadStatus" or conversion != "identity":
        raise GeneratorError(f"{where}: computed source is only valid for the ReadStatus `status` field (found computed({arg}) {conversion} on {rust_type})")
    return FieldSource(kind, arg, conversion)


def _parse_field(declaration: str, docs: list[str], where: str) -> tuple[int, str, str, FieldSource, str, bool, int | None]:
    match = re.match(r"^pub\s+(\w+)\s*:\s*(?:\[\s*([\w:]+)\s*;\s*(\d+)\s*\]|([\w:]+))\s*,?\s*$", declaration)
    if not match:
        raise GeneratorError(f"{where}: unsupported struct field line {declaration!r}")
    name = match.group(1)
    array_len: int | None = None
    if match.group(2) is not None:
        rust_type = match.group(2)
        array_len = int(match.group(3))
        if len(match.group(3)) > 1 and match.group(3).startswith("0"):
            raise GeneratorError(f"{where}.{name}: bounded list length must be written without leading zeros")
        if rust_type != "ObjectId":
            raise GeneratorError(
                f"{where}.{name}: fixed-size bounded list element type must be ObjectId (found {rust_type})"
            )
        if array_len < 1 or array_len > MAX_ROSTER_SLOTS:
            raise GeneratorError(
                f"{where}.{name}: bounded list length {array_len} is outside 1..={MAX_ROSTER_SLOTS} "
                "(the declared roster window capacity)"
            )
    else:
        rust_type = match.group(4)
    if not docs:
        raise GeneratorError(f"{where}.{name}: field is missing its `/// @id N <doc>` / `@source` documentation")
    tag = re.match(r"^@id\s+(\d+)(?:\s+(.*))?$", docs[0].strip())
    if not tag:
        raise GeneratorError(f"{where}.{name}: field doc must start with '@id N <doc>' (found {docs[0]!r})")
    field_id = int(tag.group(1))
    if len(docs) < 2 or not docs[1].strip().startswith("@source"):
        raise GeneratorError(f"{where}.{name}: field doc line 2 must be `@source <kind>(<args>) <conversion>`")
    source = _parse_source(docs[1], rust_type, f"{where}.{name}", array_len=array_len)
    optional = False
    doc_lines = [tag.group(2) or ""]
    for line in docs[2:]:
        stripped = line.strip()
        if stripped == "@optional":
            if optional:
                raise GeneratorError(f"{where}.{name}: duplicate '@optional' tag")
            optional = True
            continue
        if stripped.startswith("@"):
            raise GeneratorError(
                f"{where}.{name}: unknown field doc tag {stripped!r}; allowed field tags are "
                "'@id', '@source' and '@optional'"
            )
        doc_lines.append(line)
    doc = _doc_text(doc_lines)
    if not doc:
        raise GeneratorError(f"{where}.{name}: field id {field_id} has no documentation text")
    if optional and array_len is not None:
        raise GeneratorError(f"{where}.{name}: bounded list fields declare explicit per-slot statuses and cannot be '@optional'")
    return field_id, name, rust_type, source, doc, optional, array_len


def _parse_statuses_companion(declaration: str, docs: list[str], where: str) -> tuple[str, str, str, str]:
    """Parses the generated-filler companion status array of a bounded list field.

    Syntax::

        /// @statuses_of <list_field> <doc>
        pub <list_field>_statuses: [ReadStatus; N],

    Like the scalar `@status_of` companion, a `@statuses_of` array is storage
    for per-element outcomes, not an independent model field.
    """
    match = re.match(r"^pub\s+(\w+)\s*:\s*\[\s*([\w:]+)\s*;\s*(\d+)\s*\]\s*,?\s*$", declaration)
    if not match:
        raise GeneratorError(f"{where}: unsupported companion status array line {declaration!r}")
    name, rust_type, length_text = match.group(1), match.group(2), match.group(3)
    tag = re.match(r"^@statuses_of\s+(\w+)(?:\s+(.*))?$", docs[0].strip())
    if not tag:
        raise GeneratorError(f"{where}.{name}: companion doc must start with '@statuses_of <list_field>'")
    target = tag.group(1)
    doc = _doc_text([tag.group(2) or ""] + docs[1:])
    if not doc:
        raise GeneratorError(f"{where}.{name}: companion status array has no documentation text")
    if rust_type != "ReadStatus":
        raise GeneratorError(f"{where}.{name}: companion status array element type must be ReadStatus (found {rust_type})")
    return name, f"[{rust_type}; {int(length_text)}]", doc, target


def _parse_status_companion(declaration: str, docs: list[str], where: str) -> tuple[str, str, str, str]:
    """Parses the generated-filler companion status declaration of an @optional field.

    Syntax::

        /// @status_of <optional_field> <doc>
        pub <optional_field>_status: ReadStatus,

    Companion status fields are storage for per-field optional outcomes; they are
    not independent model fields and carry no field id or @source descriptor.
    """
    match = re.match(r"^pub\s+(\w+)\s*:\s*([\w:]+)\s*,?\s*$", declaration)
    if not match:
        raise GeneratorError(f"{where}: unsupported companion status field line {declaration!r}")
    name, rust_type = match.group(1), match.group(2)
    tag = re.match(r"^@status_of\s+(\w+)(?:\s+(.*))?$", docs[0].strip())
    if not tag:
        raise GeneratorError(f"{where}.{name}: companion doc must start with '@status_of <optional_field>'")
    target = tag.group(1)
    doc = _doc_text([tag.group(2) or ""] + docs[1:])
    if not doc:
        raise GeneratorError(f"{where}.{name}: companion status field has no documentation text")
    return name, rust_type, doc, target


def _parse_module(module: str, path: Path) -> tuple[str | None, str, list[Newtype], list[EnumDef], list[Model]]:
    if not path.is_file():
        raise GeneratorError(f"lib.rs declares module '{module}' but {path} does not exist")
    lines = path.read_text(encoding="utf-8").splitlines()
    inner_docs: list[str] = []
    index = 0
    while index < len(lines):
        stripped = lines[index].strip()
        if not stripped:
            index += 1
            continue
        if stripped.startswith("//!"):
            inner_docs.append(stripped[3:].strip())
            index += 1
            continue
        if stripped.startswith("#!["):
            index += 1
            continue
        break

    domain_name: str | None = None
    domain_doc = ""
    if inner_docs and inner_docs[0].startswith("@domain"):
        tag = re.match(r"^@domain\s+([a-z][a-z0-9_]*)$", inner_docs[0])
        if not tag:
            raise GeneratorError(f"{module}.rs: malformed domain tag {inner_docs[0]!r}; expected `//! @domain <snake_name>`")
        domain_name = tag.group(1)
        if domain_name != module:
            raise GeneratorError(f"{module}.rs: @domain '{domain_name}' must match the module name '{module}'")
        domain_doc = _doc_text(inner_docs[1:])
        if not domain_doc:
            raise GeneratorError(f"{module}.rs: domain '{domain_name}' has no documentation after its @domain tag")
    if module in SUPPORT_MODULES:
        if domain_name is not None:
            raise GeneratorError(f"{module}.rs: support module must not declare @domain")
    elif domain_name is None:
        raise GeneratorError(f"{module}.rs: domain module must start with `//! @domain {module}`")

    newtypes: list[Newtype] = []
    enums: list[EnumDef] = []
    models: list[Model] = []
    pending_docs: list[str] = []
    pending_attrs: list[str] = []
    i = index
    n = len(lines)
    while i < n:
        raw = lines[i]
        stripped = raw.strip()
        i += 1
        if not stripped:
            continue
        if stripped.startswith("///"):
            pending_docs.append(stripped[3:].strip())
            continue
        if stripped.startswith("//"):
            continue
        if stripped.startswith("#["):
            pending_attrs.append(stripped)
            continue

        newtype_match = re.match(r"^pub\s+struct\s+(\w+)\s*\(\s*pub\s+([\w:]+)\s*\)\s*;\s*$", stripped)
        snapshot_match = re.match(r"^pub\s+struct\s+(\w+)\s*\{\s*$", stripped)
        enum_match = re.match(r"^pub\s+enum\s+(\w+)\s*\{\s*$", stripped)
        if newtype_match:
            name, rust_type = newtype_match.group(1), newtype_match.group(2)
            where = f"{module}.rs:{name}"
            if not re.match(r"^[A-Z][A-Za-z0-9]*$", name):
                raise GeneratorError(f"{where}: newtype name must be PascalCase")
            if "#[repr(transparent)]" not in pending_attrs:
                raise GeneratorError(f"{where}: newtype must carry #[repr(transparent)]")
            if rust_type not in INTEGER_PRIMITIVES:
                raise GeneratorError(f"{where}: newtype underlying type '{rust_type}' must be an integer primitive ({', '.join(sorted(INTEGER_PRIMITIVES))})")
            doc = _split_tag(pending_docs, "value", where)
            newtypes.append(Newtype(name, rust_type, PRIMITIVES[rust_type], doc, module))
            pending_docs, pending_attrs = [], []
            continue
        if enum_match:
            name = enum_match.group(1)
            where = f"{module}.rs:{name}"
            if not re.match(r"^[A-Z][A-Za-z0-9]*$", name):
                raise GeneratorError(f"{where}: enum name must be PascalCase")
            doc = _split_tag(pending_docs, "enum", where)
            repr_match = None
            for attr in pending_attrs:
                repr_match = re.match(r"^#\[repr\((\w+)\)\]$", attr) or repr_match
            rust_repr = repr_match.group(1) if repr_match else "i32"
            if rust_repr not in INTEGER_PRIMITIVES:
                raise GeneratorError(f"{where}: enum repr '{rust_repr}' must be an integer primitive")
            values: list[EnumValue] = []
            next_value = 0
            variant_docs: list[str] = []
            while True:
                if i >= n:
                    raise GeneratorError(f"{where}: unterminated enum body")
                vraw = lines[i]
                vst = vraw.strip()
                i += 1
                if vst == "}":
                    break
                if not vst or vst.startswith("//") and not vst.startswith("///"):
                    continue
                if vst.startswith("///"):
                    variant_docs.append(vst[3:].strip())
                    continue
                if vst.startswith("#["):
                    continue
                variant = re.match(r"^([A-Z][A-Za-z0-9]*)\s*(?:=\s*(-?\d+))?\s*,?\s*$", vst)
                if not variant:
                    raise GeneratorError(f"{where}: unsupported enum variant line {vst!r}")
                vname = variant.group(1)
                vvalue = int(variant.group(2)) if variant.group(2) is not None else next_value
                next_value = vvalue + 1
                if not variant_docs:
                    raise GeneratorError(f"{where}.{vname}: enum variant is missing its documentation")
                if variant_docs[0].startswith("@"):
                    raise GeneratorError(f"{where}.{vname}: enum variant must not carry a tag: {variant_docs[0]!r}")
                values.append(EnumValue(vname, vvalue, _doc_text(variant_docs)))
                variant_docs = []
            if len(values) < 2:
                raise GeneratorError(f"{where}: enum must declare at least two variants")
            if len({v.name for v in values}) != len(values):
                raise GeneratorError(f"{where}: duplicate enum variant names")
            if len({v.value for v in values}) != len(values):
                raise GeneratorError(f"{where}: duplicate enum variant values")
            enums.append(EnumDef(name, rust_repr, PRIMITIVES[rust_repr], doc, tuple(values), module))
            pending_docs, pending_attrs = [], []
            continue
        if snapshot_match:
            name = snapshot_match.group(1)
            where = f"{module}.rs:{name}"
            if not re.match(r"^[A-Z][A-Za-z0-9]*$", name):
                raise GeneratorError(f"{where}: model name must be PascalCase")
            if not pending_docs:
                raise GeneratorError(f"{where}: model is missing its documentation")
            if pending_docs[0].startswith("@"):
                raise GeneratorError(f"{where}: model documentation must not start with a tag (found {pending_docs[0]!r})")
            mdoc = _doc_text(pending_docs)
            raw_fields: list[tuple[int, str, str, FieldSource, str, bool, int | None]] = []
            raw_companions: list[tuple[str, str, str, str, str]] = []
            raw_status_arrays: list[tuple[str, str, str, str]] = []
            field_docs: list[str] = []
            field_attrs: list[str] = []
            while True:
                if i >= n:
                    raise GeneratorError(f"{where}: unterminated struct body")
                fraw = lines[i]
                fst = fraw.strip()
                i += 1
                if fst == "}":
                    break
                if not fst or fst.startswith("//") and not fst.startswith("///"):
                    continue
                if fst.startswith("///"):
                    field_docs.append(fst[3:].strip())
                    continue
                if fst.startswith("#["):
                    field_attrs.append(fst)
                    continue
                if not re.match(r"^pub\s+\w+\s*:\s*(?:\[[\w:\s;]+\]|[\w:]+)\s*,?\s*$", fst):
                    raise GeneratorError(f"{where}: unsupported struct field line {fst!r} (fields must be `pub name: Type,` or `pub name: [Type; N],`)")
                field_attrs = []
                if field_docs and field_docs[0].strip().startswith("@status_of"):
                    if not raw_fields:
                        raise GeneratorError(f"{where}: companion status field must follow its @optional field")
                    cname, ctype, cdoc, ctarget = _parse_status_companion(fst, field_docs, where)
                    raw_companions.append((raw_fields[-1][1], cname, ctype, cdoc, ctarget))
                    field_docs = []
                    continue
                if field_docs and field_docs[0].strip().startswith("@statuses_of"):
                    if not raw_fields or raw_fields[-1][6] is None:
                        raise GeneratorError(f"{where}: companion status array must follow a bounded list field")
                    preceding = raw_fields[-1][1]
                    cname, ctype, cdoc, ctarget = _parse_statuses_companion(fst, field_docs, where)
                    if ctarget != preceding:
                        raise GeneratorError(
                            f"{where}.{cname}: companion status array must immediately follow its bounded list field "
                            f"(found @statuses_of {ctarget} after {preceding})"
                        )
                    singular = preceding[:-1] if preceding.endswith("s") else preceding
                    if cname not in (preceding + "_statuses", singular + "_statuses"):
                        raise GeneratorError(
                            f"{where}.{cname}: companion status array must be named "
                            f"'{preceding}_statuses' or '{singular}_statuses'"
                        )
                    raw_status_arrays.append((preceding, cname, ctype, cdoc))
                    field_docs = []
                    continue
                field_id, fname, frust_type, fsource, fdoc, foptional, farray = _parse_field(fst, field_docs, where)
                if not re.match(r"^[a-z][a-z0-9]*(?:_[a-z0-9]+)*$", fname):
                    raise GeneratorError(f"{where}.{fname}: field name must be snake_case")
                raw_fields.append((field_id, fname, frust_type, fsource, fdoc, foptional, farray))
                field_docs = []
            if not raw_fields:
                raise GeneratorError(f"{where}: model declares no fields")
            optional_names = {item[1] for item in raw_fields if item[5]}
            companions: dict[str, str] = {}
            for preceding, cname, ctype, _cdoc, ctarget in raw_companions:
                if ctype != "ReadStatus":
                    raise GeneratorError(f"{where}.{cname}: companion status field must have type ReadStatus (found {ctype})")
                if ctarget != preceding:
                    raise GeneratorError(
                        f"{where}.{cname}: companion status must immediately follow its optional field "
                        f"(found @status_of {ctarget} after {preceding})"
                    )
                if ctarget not in optional_names:
                    raise GeneratorError(f"{where}.{cname}: '@status_of {ctarget}' requires {ctarget} to be marked '@optional'")
                if cname != ctarget + "_status":
                    raise GeneratorError(f"{where}.{cname}: companion status field must be named '{ctarget}_status'")
                if ctarget in companions:
                    raise GeneratorError(f"{where}.{cname}: duplicate companion status for optional field '{ctarget}'")
                companions[ctarget] = cname
            missing_companions = sorted(optional_names - set(companions))
            if missing_companions:
                raise GeneratorError(
                    f"{where}: @optional field(s) {', '.join(missing_companions)} must declare a following "
                    "'@status_of <field>' ReadStatus companion field"
                )
            array_names = {item[1]: item[6] for item in raw_fields if item[6] is not None}
            array_companions: dict[str, str] = {}
            for preceding, cname, ctype, _cdoc in raw_status_arrays:
                expected_len = array_names.get(preceding)
                if expected_len is None:
                    raise GeneratorError(f"{where}.{cname}: companion status array requires a bounded list field '{preceding}'")
                if ctype != f"[ReadStatus; {expected_len}]":
                    raise GeneratorError(
                        f"{where}.{cname}: companion status array must have type [ReadStatus; {expected_len}] (found {ctype})"
                    )
                if preceding in array_companions:
                    raise GeneratorError(f"{where}.{cname}: duplicate companion status array for '{preceding}'")
                array_companions[preceding] = cname
            missing_array_companions = sorted(set(array_names) - set(array_companions))
            if missing_array_companions:
                raise GeneratorError(
                    f"{where}: bounded list field(s) {', '.join(missing_array_companions)} must declare a following "
                    "'@statuses_of <field>' [ReadStatus; N] companion array"
                )
            ids = [item[0] for item in raw_fields]
            if ids != list(range(len(raw_fields))):
                raise GeneratorError(
                    f"{where}: field ids must be unique and contiguous from 0 in declaration order; found {ids}"
                )
            if len({item[1] for item in raw_fields}) != len(raw_fields):
                raise GeneratorError(f"{where}: duplicate field names")
            fields: list[Field] = []
            for field_id, fname, frust_type, fsource, fdoc, foptional, farray in raw_fields:
                parts = [part for part in fname.split("_") if part]
                cs_name = "".join(part[:1].upper() + part[1:] for part in parts)
                param = cs_name[:1].lower() + cs_name[1:]
                if param in CSHARP_KEYWORDS:
                    param = "@" + param
                fields.append(Field(field_id, fname, cs_name, param, frust_type, "", fdoc, fsource, foptional,
                                    farray, array_companions.get(fname)))
            models.append(Model(name, module, module, mdoc, tuple(fields)))
            pending_docs, pending_attrs = [], []
            continue

        if stripped.startswith("pub ") or stripped.startswith("impl "):
            raise GeneratorError(f"{module}.rs: unsupported top-level item {stripped!r}")
        # `use ...;` and other private glue lines are not part of the contract.
        pending_docs, pending_attrs = [], []

    return domain_name, domain_doc, newtypes, enums, models


def load_model(model_dir: Path | str) -> ReadModel:
    """Parses and validates every module of a ReadModel source directory."""
    model_dir = Path(model_dir)
    version, major, modules = _parse_lib(model_dir / "lib.rs")
    newtypes: list[Newtype] = []
    enums: list[EnumDef] = []
    domains: list[Domain] = []
    models: list[Model] = []
    for module in modules:
        domain_name, domain_doc, module_newtypes, module_enums, module_models = _parse_module(
            module, model_dir / f"{module}.rs"
        )
        newtypes.extend(module_newtypes)
        enums.extend(module_enums)
        if domain_name is not None:
            domains.append(Domain(domain_name, module, domain_doc, tuple(m.name for m in module_models)))
        models.extend(module_models)

    # Shared semantic enums are declared once in operation_model/common.rs and
    # are part of the ReadModel vocabulary too (for example Techno mission and
    # rank fields). Fixture models that declare no shared semantic enums remain
    # unchanged.
    common_path = model_dir / OPERATION_MODEL_MODULE / "common.rs"
    if common_path.is_file():
        _op_newtypes, op_common_enums = _parse_common_types(
            common_path.read_text(encoding="utf-8"), "operation_model/common.rs"
        )
        shared = [en for en in op_common_enums if en.name in SHARED_SEMANTIC_ENUM_NAMES]
        if shared:
            missing = [name for name in SHARED_SEMANTIC_ENUM_NAMES if name not in {en.name for en in shared}]
            if missing:
                raise GeneratorError(
                    "operation_model/common.rs: shared semantic enum set is incomplete; missing "
                    + ", ".join(missing)
                )
            enums.extend(shared)

    if not models:
        raise GeneratorError("ReadModel declares no models")
    if not domains:
        raise GeneratorError("ReadModel declares no domain modules")

    newtype_names = [t.name for t in newtypes]
    enum_names = [e.name for e in enums]
    enum_values = {e.name: {v.name for v in e.values} for e in enums}
    model_names = [m.name for m in models]
    for label, names in (("newtype", newtype_names), ("enum", enum_names), ("model", model_names)):
        if len(set(names)) != len(names):
            duplicates = sorted({name for name in names if names.count(name) > 1})
            raise GeneratorError(f"duplicate {label} name(s): {', '.join(duplicates)}")

    # Resolve field types and validate generated C# identifiers.
    primitives = PRIMITIVES
    resolved_models: list[Model] = []
    for model in models:
        record_name = record_type_name(model.name)
        resolved_fields: list[Field] = []
        seen_cs: set[str] = set()
        for f in model.fields:
            if f.type not in primitives and f.type not in newtype_names and f.type not in enum_names:
                raise GeneratorError(
                    f"{model.module}.rs:{model.name}.{f.name}: unknown or unsupported type '{f.type}' "
                    f"(allowed: Rust primitives {', '.join(sorted(primitives))}, declared newtypes, declared enums)"
                )
            base_csharp_type = primitives.get(f.type, f.type)
            csharp_type = f"IReadOnlyList<{base_csharp_type}>" if f.array_len is not None else base_csharp_type
            if f.cs_name == record_name:
                raise GeneratorError(f"{model.name}.{f.name}: C# property '{f.cs_name}' would collide with the enclosing record name '{record_name}'")
            if f.cs_name in RESERVED_FIELD_NAMES:
                raise GeneratorError(f"{model.name}.{f.name}: C# property '{f.cs_name}' collides with a generated member")
            if f.cs_name in seen_cs:
                raise GeneratorError(f"{model.name}.{f.name}: C# property '{f.cs_name}' is not unique within the model")
            seen_cs.add(f.cs_name)
            if f.cs_name == record_name + "Fields":
                raise GeneratorError(f"{model.name}.{f.name}: C# constant '{f.cs_name}' collides with its generated fields class")
            resolved_fields.append(Field(
                f.id, f.name, f.cs_name, f.param_name, f.type, csharp_type, f.doc, f.source, f.optional,
                f.array_len, f.array_status_companion,
            ))
        resolved_models.append(Model(model.name, model.domain, model.module, model.doc, tuple(resolved_fields)))

    # RFC 0002 R25/G11 source metadata validation. Every field carries one
    # closed @source declaration; target sources are the live-handle fields;
    # status is synthesized, never read from an engine raw zero.
    for model in resolved_models:
        by_name = {f.name: f for f in model.fields}
        handle_names = set(handle_field_names(model))
        for field in model.fields:
            if field.source.kind == "target":
                if field.name not in handle_names:
                    raise GeneratorError(
                        f"{model.name}.{field.name}: target source is only valid on live-handle fields "
                        f"({', '.join(sorted(handle_names))})"
                    )
                target_field = by_name.get(field.source.arg)
                if target_field is None or target_field.name != field.name:
                    raise GeneratorError(
                        f"{model.name}.{field.name}: target({field.source.arg}) must name this field's own target identity"
                    )
            elif field.name in handle_names:
                raise GeneratorError(
                    f"{model.name}.{field.name}: live-handle field must declare `@source target({field.name}) identity`"
                )
            if field.optional:
                if field.name in handle_names:
                    raise GeneratorError(f"{model.name}.{field.name}: live-handle field cannot be '@optional'")
                if field.type == "ReadStatus" or field.name == "status" or field.source.kind in ("target", "computed"):
                    raise GeneratorError(
                        f"{model.name}.{field.name}: only non-status data fields can be '@optional' "
                        "(status fields are synthesized, never optional reads)"
                    )
        status_fields = [f for f in model.fields if f.type == "ReadStatus"]
        if len(status_fields) != 1 or status_fields[0].name != "status" or status_fields[0].source.kind != "computed":
            raise GeneratorError(
                f"{model.name}: each model must declare exactly one `status: ReadStatus` field "
                "with `@source computed(status) identity`"
            )
        list_fields = [f for f in model.fields if f.array_len is not None]
        if len(list_fields) > 1:
            raise GeneratorError(f"{model.name}: at most one bounded fixed-size list field is supported per model")
        for field in list_fields:
            if field.array_len is None or field.array_len < 1 or field.array_len > MAX_ROSTER_SLOTS:
                raise GeneratorError(f"{model.name}.{field.name}: bounded list length outside 1..={MAX_ROSTER_SLOTS}")
            if field.source.kind != "roster_slot" or field.type != "ObjectId" or field.source.conversion != "handle_u64":
                raise GeneratorError(
                    f"{model.name}.{field.name}: bounded list field must use @source roster_slot(<family>) handle_u64 on ObjectId"
                )
            if not field.array_status_companion:
                raise GeneratorError(f"{model.name}.{field.name}: missing per-slot status companion array")
            # The per-slot status companion is declared in Rust but is not an
            # independent model field; generated C# exposes it as an explicit
            # IReadOnlyList<ReadStatus> on the canonical handle and record.
        if list_fields:
            # A bounded roster model is a closed, self-describing shape: the
            # generated canonical convenience methods need stable scalar
            # metadata (window constants and authoritative count) alongside the
            # list. Unknown shapes are rejected instead of guessed.
            slot_first = by_name.get("slot_first")
            slot_count = by_name.get("slot_count")
            passenger_count = by_name.get("passenger_count")
            if (
                slot_first is None or slot_first.source.kind != "constant" or slot_first.source.arg != "roster_slot_first"
                or slot_first.type != "u32" or slot_first.array_len is not None
            ):
                raise GeneratorError(
                    f"{model.name}: bounded roster model must declare u32 `slot_first` with `@source constant(roster_slot_first) narrow_u32`"
                )
            if (
                slot_count is None or slot_count.source.kind != "constant" or slot_count.source.arg != "roster_slot_count"
                or slot_count.type != "u32" or slot_count.array_len is not None
            ):
                raise GeneratorError(
                    f"{model.name}: bounded roster model must declare u32 `slot_count` with `@source constant(roster_slot_count) narrow_u32`"
                )
            if (
                passenger_count is None or passenger_count.source.kind != "reader"
                or passenger_count.source.arg != str(ROSTER_READER_PROPERTY)
                or passenger_count.type != "u32" or passenger_count.array_len is not None
            ):
                raise GeneratorError(
                    f"{model.name}: bounded roster model must declare u32 `passenger_count` with "
                    f"`@source reader({ROSTER_READER_PROPERTY}) narrow_u32`"
                )

    # RFC 0002 R21 central naming map + collision check. Every model must map
    # to exactly one canonical live-handle type and one explicit secondary
    # <Canonical>Record DTO; generated public read types and internal helper
    # types must be unique within the binding assembly.
    public_read_names: list[str] = []
    generated_type_names: list[str] = []
    canonical_seen: dict[str, str] = {}
    for m in resolved_models:
        canonical = canonical_type_name(m.name)
        record = record_type_name(m.name)
        if canonical in canonical_seen:
            raise GeneratorError(
                f"canonical public type collision: '{canonical}' maps from both '{canonical_seen[canonical]}' and '{m.name}'"
            )
        canonical_seen[canonical] = m.name
        handle_field_names(m)
        public_read_names += [canonical, record]
        generated_type_names += [canonical, record, record + "Fields", "Fake" + record + "Host"]
    generated_type_names += newtype_names + enum_names
    generated_type_names += sorted(SUPPORT_TYPE_NAMES | {
        "IReadModelPort", "ReadModelRuntime", "FakeReadModelPort",
    })
    duplicates = sorted({name for name in generated_type_names if generated_type_names.count(name) > 1})
    if duplicates:
        raise GeneratorError(f"generated C# read type name collision(s): {', '.join(duplicates)}")
    for name in public_read_names:
        if name.endswith("Snapshot"):
            raise GeneratorError(f"public read type '{name}' must not use the blanket *Snapshot suffix (R21)")
        if name in INTERNAL_HELPER_TYPES:
            raise GeneratorError(f"public read type '{name}' collides with internal generator scaffolding")

    return ReadModel(version, major, tuple(newtypes), tuple(enums), tuple(domains), tuple(resolved_models))


# ---------------------------------------------------------------------------
# Schema
# ---------------------------------------------------------------------------


def canonical_json(value: object) -> str:
    """Canonical normalized JSON used for the stable schema hash."""
    return json.dumps(value, sort_keys=True, separators=(",", ":"), ensure_ascii=True)


def build_schema(full: ReadModel) -> dict:
    """Builds the machine schema dump; ``schema_hash`` is SHA-256 of the canonical body."""
    domains = [
        {"name": d.name, "module": d.module, "doc": d.doc, "models": list(d.models)}
        for d in full.domains
    ]
    models: list[dict] = []
    fields_flat: list[dict] = []
    for m in full.models:
        model_fields = []
        for f in m.fields:
            item = {
                "id": f.id,
                "name": f.name,
                "field": f.cs_name,
                "type": f.type,
                "csharp_type": f.csharp_type,
                "optional": f.optional,
                "doc": f.doc,
                "source": f.source.canonical,
                "source_kind": f.source.kind,
                "source_arg": f.source.arg,
                "source_id": f.source.custom_id,
                "conversion": f.source.conversion,
            }
            if f.array_len is not None:
                item["array_len"] = f.array_len
            model_fields.append(item)
            fields_flat.append({"model": m.name, "domain": m.domain, **item})
        models.append({
            "name": m.name,
            "domain": m.domain,
            "doc": m.doc,
            "canonical_name": canonical_type_name(m.name),
            "record_name": record_type_name(m.name),
            "handle_fields": list(handle_field_names(m)),
            "field_count": len(model_fields),
            "fields": model_fields,
        })
    types: list[dict] = []
    for nt in full.newtypes:
        types.append({
            "name": nt.name,
            "kind": "value",
            "rust_type": nt.rust_type,
            "csharp_type": nt.csharp_type,
            "module": nt.module,
            "doc": nt.doc,
        })
    for en in full.enums:
        types.append({
            "name": en.name,
            "kind": "enum",
            "rust_type": en.rust_repr,
            "csharp_type": en.csharp_underlying,
            "module": en.module,
            "doc": en.doc,
        })
    enums = [
        {
            "name": en.name,
            "rust_repr": en.rust_repr,
            "csharp_underlying": en.csharp_underlying,
            "doc": en.doc,
            "values": [{"name": v.name, "value": v.value, "doc": v.doc} for v in en.values],
        }
        for en in full.enums
    ]
    body = {
        "schema": "oreo.readmodel.v1",
        "version": full.version,
        "major": full.major,
        "domains": domains,
        "models": models,
        "fields": fields_flat,
        "types": types,
        "enums": enums,
        "docs": {
            "coverage_table": DOCS_RELPATH,
            "naming_map": NAMING_MAP_RELPATH,
            "binding_project": BINDINGS_RELDIR,
            "source": SOURCE_RELDIR,
            "generator": GENERATOR_RELPATH,
            "helper_visibility": "internal",
            "primary_public_type": "canonical domain live handle (RFC 0002 R21/R22)",
            "point_in_time_dto": "<canonical>Record",
            "support_modules": list(SUPPORT_MODULES),
            "domain_modules": [d.module for d in full.domains],
            "model_count": len(models),
            "field_count": len(fields_flat),
            "value_type_count": len(full.newtypes),
            "enum_count": len(full.enums),
        },
    }
    schema_hash = hashlib.sha256(canonical_json(body).encode("utf-8")).hexdigest()
    schema: dict = {
        "schema": body["schema"],
        "version": body["version"],
        "major": body["major"],
        "schema_hash": schema_hash,
    }
    for key in ("domains", "models", "fields", "types", "enums", "docs"):
        schema[key] = body[key]
    return schema


# ---------------------------------------------------------------------------
# C# emission
# ---------------------------------------------------------------------------


def _xml(text: str) -> str:
    return text.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")


def _cs_string(text: str) -> str:
    return '"' + text.replace("\\", "\\\\").replace('"', '\\"').replace("\r", "\\r").replace("\n", "\\n") + '"'


def _header(module: str) -> str:
    return (
        "// <auto-generated> DO NOT EDIT. "
        f"Source: {SOURCE_RELDIR}/{module}.rs; regenerate with {GENERATOR_RELPATH}. "
        "</auto-generated>"
    )


def _finish(lines: list[str]) -> str:
    return "\n".join(lines).rstrip() + "\n"


def emit_ids(full: ReadModel, schema: dict) -> str:
    lines = [_header("ids"), "#nullable enable", "", "using System;", "", "namespace Oreo.Extensions.Bindings;", ""]
    for nt in full.newtypes:
        lines += [
            f"/// <summary>{_xml(nt.doc)}</summary>",
            f"public readonly struct {nt.name} : IEquatable<{nt.name}>",
            "{",
            "    /// <summary>Raw underlying value; interpret it only through the model semantics.</summary>",
            f"    public {nt.csharp_type} Value {{ get; }}",
            "",
            f"    /// <summary>Wraps a raw underlying value as a {nt.name}.</summary>",
            f"    public {nt.name}({nt.csharp_type} value)",
            "    {",
            "        Value = value;",
            "    }",
            "",
            "    /// <summary>Returns true when both handles carry the same raw value.</summary>",
            f"    public bool Equals({nt.name} other) => Value == other.Value;",
            "",
            "    /// <inheritdoc />",
            f"    public override bool Equals(object? obj) => obj is {nt.name} other && Equals(other);",
            "",
            "    /// <inheritdoc />",
            "    public override int GetHashCode() => Value.GetHashCode();",
            "",
            "    /// <inheritdoc />",
            "    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);",
            "",
            "    /// <summary>Returns true when both handles carry the same raw value.</summary>",
            f"    public static bool operator ==({nt.name} left, {nt.name} right) => left.Equals(right);",
            "",
            "    /// <summary>Returns true when both handles carry different raw values.</summary>",
            f"    public static bool operator !=({nt.name} left, {nt.name} right) => !left.Equals(right);",
            "}",
            "",
        ]
    return _finish(lines)


def emit_status(full: ReadModel, schema: dict) -> str:
    lines = [_header("status"), "#nullable enable", "", "namespace Oreo.Extensions.Bindings;", ""]
    for en in full.enums:
        if en.name in SHARED_SEMANTIC_ENUM_NAMES:
            continue
        lines += [f"/// <summary>{_xml(en.doc)}</summary>", f"public enum {en.name} : {en.csharp_underlying}", "{"]
        for index, value in enumerate(en.values):
            comma = "," if index + 1 < len(en.values) else ""
            lines.append(f"    /// <summary>{_xml(value.doc)}</summary>")
            lines.append(f"    {value.name} = {value.value}{comma}")
        lines += ["}", ""]
    return _finish(lines)


def emit_semantic_enums(full: ReadModel, schema: dict) -> str:
    """Emits the shared mod-facing semantic enums once, in namespace `Oreo.Extensions`.

    Both the generated Bindings assembly and the SDK consume these CLR types;
    there is no duplicate enum in Bindings.Operations or handwritten TypedApi.
    """
    lines = [
        _header("operation_model/common"), "#nullable enable", "",
        "namespace Oreo.Extensions;", "",
        "// Shared mod-facing semantic enums (RFC 0002 R28/G14). Declared once in",
        "// extensions/readmodel/src/operation_model/common.rs and emitted into the",
        "// generated Bindings assembly so records, operations and the SDK share one CLR type.",
        "",
    ]
    for en in full.enums:
        if en.name not in SHARED_SEMANTIC_ENUM_NAMES:
            continue
        lines += _emit_enum_lines(en)
    return _finish(lines)


def _handle_fields(model: Model) -> list[Field]:
    by_name = {field.name: field for field in model.fields}
    return [by_name[name] for name in handle_field_names(model)]


def _handle_params(model: Model) -> str:
    return ", ".join(f"{field.csharp_type} {field.param_name}" for field in _handle_fields(model))


def _handle_args(model: Model) -> str:
    return ", ".join(field.param_name for field in _handle_fields(model))


def _handle_value_expr(field: Field) -> str:
    """Raw value expression for ToString/validation of a stored handle field."""
    return f"_{field.param_name}.Value" if field.type not in PRIMITIVES else f"_{field.param_name}"


def _optional_status_cs_name(field: Field) -> str:
    return field.cs_name + "Status"


def _optional_status_param(field: Field) -> str:
    return field.param_name + "Status"


def _optional_status_doc(field: Field) -> str:
    return (
        f"Per-field read outcome of optional field '{field.name}'. The value is authoritative only when this status "
        f"is Present; when it is not Present, {field.cs_name} holds the default value and is never a successful read."
    )


def _is_array(field: Field) -> bool:
    return field.array_len is not None


def _array_status_cs_name(field: Field) -> str:
    assert field.array_status_companion is not None
    return _pascal(field.array_status_companion)


def _array_status_param(field: Field) -> str:
    assert field.array_status_companion is not None
    return _lower_camel(field.array_status_companion)


def _array_status_doc(field: Field) -> str:
    return (
        f"Per-slot read outcomes for bounded list field '{field.name}', in the same fixed window order. "
        "A slot value is authoritative only when its status is Present; non-Present slots carry the default "
        "element value and are never treated as a successful read."
    )


def _csharp_record_members(model: Model) -> list[dict]:
    """Returns the DTO constructor/property members in stable order.

    Each declared field appears in field-id order; an optional field is
    immediately followed by its synthesized ``ReadStatus <Field>Status``
    companion property. The aggregate ``status`` field remains last.
    """
    members: list[dict] = []
    for field in model.fields:
        members.append({
            "field": field, "cs_name": field.cs_name, "cs_type": field.csharp_type,
            "param_name": field.param_name, "doc": field.doc, "optional_status": False,
        })
        if field.optional:
            members.append({
                "field": field, "cs_name": _optional_status_cs_name(field), "cs_type": "ReadStatus",
                "param_name": _optional_status_param(field), "doc": _optional_status_doc(field),
                "optional_status": True,
            })
        elif _is_array(field):
            members.append({
                "field": field, "cs_name": _array_status_cs_name(field),
                "cs_type": "IReadOnlyList<ReadStatus>",
                "param_name": _array_status_param(field), "doc": _array_status_doc(field),
                "optional_status": False, "array_status": True,
            })
    return members


def emit_record(model: Model, full: ReadModel, schema: dict) -> str:
    """Emits the explicit secondary point-in-time DTO `<Canonical>Record` + internal field-id table."""
    canonical = canonical_type_name(model.name)
    record = record_type_name(model.name)
    members = _csharp_record_members(model)
    has_array = any(_is_array(f) for f in model.fields)
    record_usings = ["using System;"]
    if has_array:
        record_usings += ["using System.Collections.Generic;", "using System.Linq;"]
    lines = [
        _header(model.module), "#nullable enable", "", *record_usings, "",
        "namespace Oreo.Extensions.Bindings;", "",
    ]
    lines.append(
        f"/// <summary>Explicit point-in-time DTO for one {_xml(canonical)}: {_xml(model.doc)} "
        f"Values are copied at the read time and do NOT auto-update; use <see cref=\"{canonical}\"/> for live current reads. "
        "The engine mutates state continuously, so this record is not a frozen view of engine state.</summary>"
    )
    lines.append(f"public readonly struct {record} : IEquatable<{record}>")
    lines.append("{")
    lines.append("    /// <summary>Initializes every declared field in stable field-id order.</summary>")
    lines.append(f"    public {record}(")
    for index, member in enumerate(members):
        suffix = "," if index + 1 < len(members) else ")"
        lines.append(f"        {member['cs_type']} {member['param_name']}{suffix}")
    lines.append("    {")
    for member in members:
        lines.append(f"        {member['cs_name']} = {member['param_name']};")
    lines.append("    }")
    lines.append("")
    for member in members:
        lines.append(f"    /// <summary>{_xml(member['doc'])}</summary>")
        lines.append(f"    public {member['cs_type']} {member['cs_name']} {{ get; }}")
        lines.append("")
    lines.append("    /// <inheritdoc />")
    lines.append(f"    public bool Equals({record} other) =>")
    for index, member in enumerate(members):
        prefix = "        " if index == 0 else "        && "
        is_sequence = _is_array(member["field"]) or member.get("array_status", False)
        if is_sequence:
            lines.append(
                f"{prefix}Enumerable.SequenceEqual({member['cs_name']}, other.{member['cs_name']})"
            )
        else:
            lines.append(f"{prefix}{member['cs_name']} == other.{member['cs_name']}")
    lines[-1] += ";"
    lines.append("")
    lines.append("    /// <inheritdoc />")
    lines.append(f"    public override bool Equals(object? obj) => obj is {record} other && Equals(other);")
    lines.append("")
    lines.append("    /// <inheritdoc />")
    lines.append("    public override int GetHashCode()")
    lines.append("    {")
    lines.append("        var hash = new HashCode();")
    for member in members:
        is_sequence = _is_array(member["field"]) or member.get("array_status", False)
        if is_sequence:
            lines.append(f"        foreach (var item in {member['cs_name']}) hash.Add(item);")
        else:
            lines.append(f"        hash.Add({member['cs_name']});")
    lines.append("        return hash.ToHashCode();")
    lines.append("    }")
    lines.append("")
    lines.append("    /// <summary>Returns true when every declared field is equal.</summary>")
    lines.append(f"    public static bool operator ==({record} left, {record} right) => left.Equals(right);")
    lines.append("")
    lines.append("    /// <summary>Returns true when any declared field differs.</summary>")
    lines.append(f"    public static bool operator !=({record} left, {record} right) => !left.Equals(right);")
    lines.append("}")
    lines.append("")
    lines.append(
        f"/// <summary>Internal stable field ids for <see cref=\"{record}\"/> (generator/test scaffolding, not public SDK surface); "
        f"append-only within ReadModel major {full.major}.</summary>"
    )
    lines.append(f"internal static class {record}Fields")
    lines.append("{")
    lines.append("    /// <summary>Number of declared fields in this model.</summary>")
    lines.append(f"    public const int FieldCount = {len(model.fields)};")
    lines.append("")
    for field in model.fields:
        lines.append(f"    /// <summary>Field id {field.id}: {_xml(field.doc)}</summary>")
        lines.append(f"    public const int {field.cs_name} = {field.id};")
    lines.append("}")
    lines.append("")
    return _finish(lines)


def emit_canonical(model: Model, full: ReadModel, schema: dict) -> str:
    """Emits the canonical public live-handle domain type (RFC 0002 R21/R22)."""
    canonical = canonical_type_name(model.name)
    record = record_type_name(model.name)
    handles = _handle_fields(model)
    handle_names = {field.name for field in handles}
    list_fields = [f for f in model.fields if _is_array(f)]
    canonical_usings = ["using System;", "using System.ComponentModel;"]
    if list_fields:
        canonical_usings.append("using System.Collections.Generic;")
    canonical_usings.append("using Oreo.Extensions.Bindings.Generated;")
    lines = [
        _header(model.module), "#nullable enable", "", *canonical_usings, "",
        "namespace Oreo.Extensions.Bindings;", "",
        f"/// <summary>Live read-only handle for one {_xml(canonical)}: {_xml(model.doc)}</summary>",
        "/// <remarks>",
        f"/// <para><b>Low-level generated read plumbing (RFC 0002 R27/G13).</b> This type is hidden from normal IntelliSense and is not the mod-facing domain handle. Normal mod code uses the single approved primary handle <c>Oreo.Extensions.{_xml(canonical)}</c> (or an approved sibling returned by <c>ExtensionContext</c>), which exposes live reads and generated operations together. This generated handle is kept for host/runtime wiring and contract tests.</para>",
        "/// <para>Read-only describes this C# handle's authority to observe, not immutable engine state: the engine mutates health, ammo, mission, transport, timers and cached metadata continuously. Every non-handle property performs a live read of the current authoritative value at the access point and is never cached.</para>",
        f"/// <para>Use <see cref=\"ReadState\"/> or <see cref=\"ToRecord\"/> for an explicit point-in-time <see cref=\"{record}\"/> copy; a record does not auto-update. C# writes must go through generated operations/commands or hook decision results; this handle exposes no setters and no raw pointers into engine state.</para>",
        "/// <para>Reads go through the single internal generic <c>IBatchReadModelPort</c> / generated batch fillers (RFC 0002 R25/R26): a single-record batch over the native <c>ReadModel</c> callback. There are no per-field provider methods and no legacy per-field host routing on this handle. When no provider is bound or the host lacks the appended callback (old host), live reads return a record whose status is <see cref=\"ReadStatus.HostUnavailable\"/>.</para>",
        "/// </remarks>",
        "[EditorBrowsable(EditorBrowsableState.Never)]",
        f"public readonly struct {canonical} : IEquatable<{canonical}>",
        "{",
    ]
    for field in handles:
        lines.append(f"    private readonly {field.csharp_type} _{field.param_name};")
    lines.append("")
    lines.append(f"    /// <summary>Creates a live handle for the given stable handle value(s). The handle only identifies the subject; each non-handle property read goes through the bound ReadModel provider.</summary>")
    lines.append(f"    public {canonical}({_handle_params(model)})")
    lines.append("    {")
    if HANDLE_NONZERO.get(model.name, True):
        for field in handles:
            zero_expr = f"{field.param_name}.Value == 0UL" if field.type not in PRIMITIVES else f"(ulong){field.param_name} == 0UL"
            lines += [
                f"        if ({zero_expr})",
                "        {",
                f"            throw new ArgumentOutOfRangeException(nameof({field.param_name}), \"A zero handle is not valid for a live {canonical}.\");",
                "        }",
            ]
    for field in handles:
        lines.append(f"        _{field.param_name} = {field.param_name};")
    lines += ["    }", ""]
    for field in model.fields:
        if field.name in handle_names:
            lines.append(f"    /// <summary>{_xml(field.doc)} Stable handle stored on this live handle; it does not change.</summary>")
            lines.append(f"    public {field.csharp_type} {field.cs_name} => _{field.param_name};")
        else:
            lines.append(f"    /// <summary>{_xml(field.doc)} Live read: the current authoritative value at the access point; not cached and not a point-in-time copy.</summary>")
            lines.append(f"    public {field.csharp_type} {field.cs_name} => ReadState().{field.cs_name};")
        lines.append("")
        if field.optional:
            status_name = _optional_status_cs_name(field)
            lines.append(
                f"    /// <summary>{_xml(_optional_status_doc(field))} Live read of the per-field status at the access point; "
                "check it before treating the optional value as authoritative.</summary>"
            )
            lines.append(f"    public ReadStatus {status_name} => ReadState().{status_name};")
            lines.append("")
        elif _is_array(field):
            status_name = _array_status_cs_name(field)
            lines.append(
                f"    /// <summary>{_xml(_array_status_doc(field))} Live read of the per-slot statuses at the access point; "
                "check each slot status before treating that element as authoritative.</summary>"
            )
            lines.append(f"    public IReadOnlyList<ReadStatus> {status_name} => ReadState().{status_name};")
            lines.append("")
    lines += [
        f"    /// <summary>Reads a point-in-time <see cref=\"{record}\"/> copy of every declared field at this access point. The copy does not auto-update; call ReadState() again or use the live properties for current values.</summary>",
        f"    public {record} ReadState() => ReadModelRuntime.Read{canonical}({', '.join('_' + field.param_name for field in handles)});",
        "",
        f"    /// <summary>Alias for <see cref=\"ReadState\"/>: returns a point-in-time <see cref=\"{record}\"/> copy frozen at the read time; it does not auto-update.</summary>",
        f"    public {record} ToRecord() => ReadState();",
        "",
    ]
    for list_field in list_fields:
        # Generated canonical convenience methods for a bounded roster list.
        # They use the same generic port/router descriptors as the snapshot
        # filler but keep the legacy lazy per-slot read pattern so callers do
        # not pay for unrelated slots and host failures propagate.
        if list_field.type != "ObjectId":
            raise GeneratorError(f"generated canonical roster methods require an ObjectId bounded list on {model.name}")
        lines += [
            f"    /// <summary>Reads one bounded roster element by zero-based index from the generated {_xml(canonical)} roster binding. "
            "Negative indices and indices at or beyond the current authoritative passenger count return false without reading a slot; "
            "indices inside the count but outside the fixed roster window throw InvalidOperationException. Host read failures propagate as InvalidOperationException and are never reported as an empty roster.</summary>",
            "    public bool TryGetPassenger(int index, out ObjectId passenger) =>",
            f"        ReadModelRuntime.TryGet{canonical}Passenger(_subject.Value, index, out passenger);",
            "",
            f"    /// <summary>Returns the occupied subject handles of this generated {_xml(canonical)} roster in window order. "
            "The list is a point-in-time snapshot; slots with a zero subject or a non-Present per-slot status are skipped and host read failures propagate as InvalidOperationException.</summary>",
            "    public IReadOnlyList<ObjectId> GetPassengers() =>",
            f"        ReadModelRuntime.Get{canonical}Passengers(_subject.Value);",
            "",
        ]
    lines += [
        "    /// <inheritdoc />",
        f"    public bool Equals({canonical} other) =>",
    ]
    for index, field in enumerate(handles):
        prefix = "        " if index == 0 else "        && "
        lines.append(f"{prefix}_{field.param_name} == other._{field.param_name}")
    lines[-1] += ";"
    lines += [
        "",
        "    /// <inheritdoc />",
        f"    public override bool Equals(object? obj) => obj is {canonical} other && Equals(other);",
        "",
        "    /// <inheritdoc />",
        "    public override int GetHashCode()",
        "    {",
        "        var hash = new HashCode();",
    ]
    for field in handles:
        lines.append(f"        hash.Add(_{field.param_name});")
    lines += [
        "        return hash.ToHashCode();",
        "    }",
        "",
        "    /// <summary>Returns true when both live handles identify the same subject.</summary>",
        f"    public static bool operator ==({canonical} left, {canonical} right) => left.Equals(right);",
        "",
        "    /// <summary>Returns true when the live handles identify different subjects.</summary>",
        f"    public static bool operator !=({canonical} left, {canonical} right) => !left.Equals(right);",
        "",
        "    /// <inheritdoc />",
        f"    public override string ToString() => $\"{canonical}({', '.join('{' + _handle_value_expr(field) + '}' for field in handles)})\";",
        "}",
        "",
    ]
    return _finish(lines)


def emit_readmodel_provider(full: ReadModel, schema: dict) -> str:
    """Emits the internal generic read port, runtime registry, fake port and unavailable factories.

    RFC 0002 R25/G11: there is no per-model/per-field provider interface. The
    port exposes only closed generic source families; generated fillers (in
    ReadModelFillers.g.cs) route each field descriptor through the generic
    ReadModelPortRouter and decode the typed ValueSlot.
    """
    type_fields = [("passengers", "Passengers"), ("size_limit", "SizeLimit"), ("cost", "Cost"),
                   ("strength", "Strength"), ("speed", "Speed"), ("sight", "Sight"),
                   ("tech_level", "TechLevel"), ("points", "Points"),
                   ("insignificant", "Insignificant"), ("dont_score", "DontScore")]
    art_fields = [("cameo", "Cameo"), ("alt_cameo", "AltCameo"), ("cameo_pcx", "CameoPcx"),
                  ("alt_cameo_pcx", "AltCameoPcx"), ("cameo_picture", "CameoPicture"),
                  ("alt_cameo_picture", "AltCameoPicture")]
    weapon_fields = [(name, "".join(part[:1].upper() + part[1:] for part in name.split("_"))) for name in WEAPON_FIELDS]
    warhead_fields = [(name, "".join(part[:1].upper() + part[1:] for part in name.split("_"))) for name in WARHEAD_FIELDS]
    projectile_fields = [(name, _pascal(name)) for name in PROJECTILE_FIELDS]
    anim_fields = [(name, _pascal(name)) for name in ANIM_FIELDS]
    map_cell_fields = [(name, _pascal(name)) for name in MAP_CELL_FIELDS]
    constants = [("roster_slot_first", "RosterSlotFirst"), ("roster_slot_count", "RosterSlotCount")]
    lines = [
        _header("ReadModelProvider"), "#nullable enable", "", "using System;", "using System.Collections.Generic;",
        "using Oreo.Extensions.Bindings;", "",
        "namespace Oreo.Extensions.Bindings.Generated;", "",
        "/// <summary>Internal typed payload kind carried by a <see cref=\"ValueSlot\"/> (generator/test scaffolding; not public SDK surface).</summary>",
        "internal enum ReadSlotKind : byte",
        "{",
        "    /// <summary>No value is carried; inspect <see cref=\"ValueSlot.Status\"/>.</summary>",
        "    Empty = 0,",
        "    /// <summary>Signed 64-bit integer payload.</summary>",
        "    I64 = 1,",
        "    /// <summary>Unsigned 64-bit integer or handle payload.</summary>",
        "    U64 = 2,",
        "    /// <summary>IEEE-754 binary64 payload.</summary>",
        "    F64 = 3,",
        "    /// <summary>Boolean payload.</summary>",
        "    Bool = 4,",
        "}",
        "",
        "/// <summary>Internal status plus typed value carrier returned by generic read-port operations (not public SDK surface). A value is meaningful only when Status is Present.</summary>",
        "internal readonly struct ValueSlot",
        "{",
        "    private ValueSlot(ReadStatus status, ReadSlotKind kind, long i64, ulong u64, double f64, bool boolean)",
        "    {",
        "        Status = status;",
        "        Kind = kind;",
        "        I64 = i64;",
        "        U64 = u64;",
        "        F64 = f64;",
        "        Bool = boolean;",
        "    }",
        "",
        "    /// <summary>Outcome of the read/conversion.</summary>",
        "    public ReadStatus Status { get; }",
        "    /// <summary>Typed payload kind; Empty for failed slots.</summary>",
        "    public ReadSlotKind Kind { get; }",
        "    /// <summary>Signed 64-bit payload when Kind is I64.</summary>",
        "    public long I64 { get; }",
        "    /// <summary>Unsigned 64-bit/handle payload when Kind is U64.</summary>",
        "    public ulong U64 { get; }",
        "    /// <summary>Binary64 payload when Kind is F64.</summary>",
        "    public double F64 { get; }",
        "    /// <summary>Boolean payload when Kind is Bool.</summary>",
        "    public bool Bool { get; }",
        "",
        "    /// <summary>Creates a present signed 64-bit slot.</summary>",
        "    public static ValueSlot PresentI64(long value) => new ValueSlot(ReadStatus.Present, ReadSlotKind.I64, value, 0UL, 0.0, false);",
        "    /// <summary>Creates a present unsigned 64-bit slot.</summary>",
        "    public static ValueSlot PresentU64(ulong value) => new ValueSlot(ReadStatus.Present, ReadSlotKind.U64, 0L, value, 0.0, false);",
        "    /// <summary>Creates a present binary64 slot.</summary>",
        "    public static ValueSlot PresentF64(double value) => new ValueSlot(ReadStatus.Present, ReadSlotKind.F64, 0L, 0UL, value, false);",
        "    /// <summary>Creates a present boolean slot.</summary>",
        "    public static ValueSlot PresentBool(bool value) => new ValueSlot(ReadStatus.Present, ReadSlotKind.Bool, 0L, 0UL, 0.0, value);",
        "    /// <summary>Creates a failed slot carrying the given status and no value.</summary>",
        "    public static ValueSlot FromStatus(ReadStatus status) => new ValueSlot(status, ReadSlotKind.Empty, 0L, 0UL, 0.0, false);",
        "}",
        "",
        "/// <summary>Internal stable identity/coordinates of one read target (not public SDK surface).</summary>",
        "internal readonly struct ReadTarget",
        "{",
        "    /// <summary>Creates a target; unused identity components stay zero.</summary>",
        "    public ReadTarget(ulong subject = 0, ulong typeNameHash = 0, ulong houseId = 0, ushort cellX = 0, ushort cellY = 0, ulong sectionNameHash = 0)",
        "    {",
        "        Subject = subject;",
        "        TypeNameHash = typeNameHash;",
        "        HouseId = houseId;",
        "        CellX = cellX;",
        "        CellY = cellY;",
        "        SectionNameHash = sectionNameHash;",
        "    }",
        "",
        "    /// <summary>Object/Techno/projectile/anim/superweapon subject handle.</summary>",
        "    public ulong Subject { get; }",
        "    /// <summary>Resolved type name hash.</summary>",
        "    public ulong TypeNameHash { get; }",
        "    /// <summary>House handle.</summary>",
        "    public ulong HouseId { get; }",
        "    /// <summary>Map cell X coordinate.</summary>",
        "    public ushort CellX { get; }",
        "    /// <summary>Map cell Y coordinate.</summary>",
        "    public ushort CellY { get; }",
        "    /// <summary>Merged config section name hash.</summary>",
        "    public ulong SectionNameHash { get; }",
        "}",
        "",
        "/// <summary>Closed generic resolved-object-type fields readable by the generic port (not per-model methods).</summary>",
        "internal enum ReadTypeField",
        "{",
    ]
    for index, (_, cs_name) in enumerate(type_fields):
        lines.append(f"    /// <summary>Generic type field '{type_fields[index][0]}'.</summary>")
        lines.append(f"    {cs_name} = {index},")
    lines += [
        "}",
        "",
        "/// <summary>Closed generic resolved weapon fields readable by the generic port (not per-model methods).</summary>",
        "internal enum ReadWeaponField",
        "{",
    ]
    for index, (snake, cs_name) in enumerate(weapon_fields):
        lines.append(f"    /// <summary>Generic weapon field '{snake}'.</summary>")
        lines.append(f"    {cs_name} = {index},")
    lines += [
        "}",
        "",
        "/// <summary>Closed generic resolved warhead fields readable by the generic port (not per-model methods).</summary>",
        "internal enum ReadWarheadField",
        "{",
    ]
    for index, (snake, cs_name) in enumerate(warhead_fields):
        lines.append(f"    /// <summary>Generic warhead field '{snake}'.</summary>")
        lines.append(f"    {cs_name} = {index},")
    lines += [
        "}",
        "",
        "/// <summary>Closed generic live projectile fields readable by the generic port (not per-model methods).</summary>",
        "internal enum ReadProjectileField",
        "{",
    ]
    for index, (snake, cs_name) in enumerate(projectile_fields):
        lines.append(f"    /// <summary>Generic projectile field '{snake}'.</summary>")
        lines.append(f"    {cs_name} = {index},")
    lines += [
        "}",
        "",
        "/// <summary>Closed generic live anim fields readable by the generic port (not per-model methods).</summary>",
        "internal enum ReadAnimField",
        "{",
    ]
    for index, (snake, cs_name) in enumerate(anim_fields):
        lines.append(f"    /// <summary>Generic anim field '{snake}'.</summary>")
        lines.append(f"    {cs_name} = {index},")
    lines += [
        "}",
        "",
        "/// <summary>Closed generic resolved map-cell fields readable by the generic port (not per-model methods).</summary>",
        "internal enum ReadMapCellField",
        "{",
    ]
    for index, (snake, cs_name) in enumerate(map_cell_fields):
        lines.append(f"    /// <summary>Generic map-cell field '{snake}'.</summary>")
        lines.append(f"    {cs_name} = {index},")
    lines += [
        "}",
        "",
        "/// <summary>Closed generic ART cameo-family presence fields readable by the generic port.</summary>",
        "internal enum ReadArtField",
        "{",
    ]
    for index, (snake, cs_name) in enumerate(art_fields):
        lines.append(f"    /// <summary>Generic ART field '{snake}'.</summary>")
        lines.append(f"    {cs_name} = {index},")
    lines += [
        "}",
        "",
        "/// <summary>Closed generic adapter/engine constants readable by the generic port.</summary>",
        "internal enum ReadConstantName",
        "{",
    ]
    for index, (snake, cs_name) in enumerate(constants):
        lines.append(f"    /// <summary>Generic constant '{snake}'.</summary>")
        lines.append(f"    {cs_name} = {index},")
    lines += [
        "}",
        "",
        "/// <summary>Legacy per-field port contract retained ONLY as internal test scaffolding for old fake-port/filler tests. No SDK host bridge installs or implements it and generated canonical handles never read through it; the one live provider is <c>IBatchReadModelPort</c> over the native ReadModel callback.</summary>",
        "internal interface IReadModelPort",
        "{",
        "    /// <summary>Reads a generic Reader Host numeric property.</summary>",
        "    ValueSlot ReadReaderProperty(ReadTarget target, int propertyId);",
        "    /// <summary>Reads a generic resolved object-type field.</summary>",
        "    ValueSlot ReadTypeField(ReadTarget target, ReadTypeField field);",
        "    /// <summary>Reads a generic resolved weapon field.</summary>",
        "    ValueSlot ReadWeaponField(ReadTarget target, ReadWeaponField field);",
        "    /// <summary>Reads a generic resolved warhead field.</summary>",
        "    ValueSlot ReadWarheadField(ReadTarget target, ReadWarheadField field);",
        "    /// <summary>Reads a generic live projectile field for the target subject handle.</summary>",
        "    ValueSlot ReadProjectileField(ReadTarget target, ReadProjectileField field);",
        "    /// <summary>Reads a generic live anim field for the target subject handle.</summary>",
        "    ValueSlot ReadAnimField(ReadTarget target, ReadAnimField field);",
        "    /// <summary>Reads a generic resolved map-cell field for the target coordinate pair.</summary>",
        "    ValueSlot ReadMapCellField(ReadTarget target, ReadMapCellField field);",
        "    /// <summary>Reads a generic resolved ART cameo-family presence flag.</summary>",
        "    ValueSlot ReadArtPresence(ReadTarget target, ReadArtField field);",
        "    /// <summary>Reads a house's authoritative credits balance.</summary>",
        "    ValueSlot ReadHouseCredits(ReadTarget target);",
        "    /// <summary>Reads a well-known adapter/engine constant.</summary>",
        "    ValueSlot ReadConstant(ReadTarget target, ReadConstantName name);",
        "    /// <summary>Reads one zero-based element of the bounded subject roster window through the generic roster family.</summary>",
        "    ValueSlot ReadRosterSlot(ReadTarget target, uint index);",
        "    /// <summary>Reads a registered custom source family value.</summary>",
        "    ValueSlot ReadCustom(ReadTarget target, uint customId, string arg);",
        "}",
        "",
        "/// <summary>Internal in-memory generic port for contract tests only (not public SDK surface). Each delegate is optional; unset families report HostUnavailable.</summary>",
        "internal sealed class FakeReadModelPort : IReadModelPort",
        "{",
        "    /// <summary>Optional handler for generic Reader property reads.</summary>",
        "    public Func<ReadTarget, int, ValueSlot>? OnReaderProperty { get; set; }",
        "    /// <summary>Optional handler for generic object-type field reads.</summary>",
        "    public Func<ReadTarget, ReadTypeField, ValueSlot>? OnTypeField { get; set; }",
        "    /// <summary>Optional handler for generic resolved weapon field reads.</summary>",
        "    public Func<ReadTarget, ReadWeaponField, ValueSlot>? OnWeaponField { get; set; }",
        "    /// <summary>Optional handler for generic resolved warhead field reads.</summary>",
        "    public Func<ReadTarget, ReadWarheadField, ValueSlot>? OnWarheadField { get; set; }",
        "    /// <summary>Optional handler for generic live projectile field reads.</summary>",
        "    public Func<ReadTarget, ReadProjectileField, ValueSlot>? OnProjectileField { get; set; }",
        "    /// <summary>Optional handler for generic live anim field reads.</summary>",
        "    public Func<ReadTarget, ReadAnimField, ValueSlot>? OnAnimField { get; set; }",
        "    /// <summary>Optional handler for generic resolved map-cell field reads.</summary>",
        "    public Func<ReadTarget, ReadMapCellField, ValueSlot>? OnMapCellField { get; set; }",
        "    /// <summary>Optional handler for generic ART presence reads.</summary>",
        "    public Func<ReadTarget, ReadArtField, ValueSlot>? OnArtPresence { get; set; }",
        "    /// <summary>Optional handler for house credits reads.</summary>",
        "    public Func<ReadTarget, ValueSlot>? OnHouseCredits { get; set; }",
        "    /// <summary>Optional handler for constant reads.</summary>",
        "    public Func<ReadTarget, ReadConstantName, ValueSlot>? OnConstant { get; set; }",
        "    /// <summary>Optional handler for generic bounded roster slot reads.</summary>",
        "    public Func<ReadTarget, uint, ValueSlot>? OnRosterSlot { get; set; }",
        "    /// <summary>Optional handler for registered custom source reads.</summary>",
        "    public Func<ReadTarget, uint, string, ValueSlot>? OnCustom { get; set; }",
        "",
        "    /// <inheritdoc />",
        "    public ValueSlot ReadReaderProperty(ReadTarget target, int propertyId) => OnReaderProperty is null ? ValueSlot.FromStatus(ReadStatus.HostUnavailable) : OnReaderProperty(target, propertyId);",
        "    /// <inheritdoc />",
        "    public ValueSlot ReadTypeField(ReadTarget target, ReadTypeField field) => OnTypeField is null ? ValueSlot.FromStatus(ReadStatus.HostUnavailable) : OnTypeField(target, field);",
        "    /// <inheritdoc />",
        "    public ValueSlot ReadWeaponField(ReadTarget target, ReadWeaponField field) => OnWeaponField is null ? ValueSlot.FromStatus(ReadStatus.HostUnavailable) : OnWeaponField(target, field);",
        "    /// <inheritdoc />",
        "    public ValueSlot ReadWarheadField(ReadTarget target, ReadWarheadField field) => OnWarheadField is null ? ValueSlot.FromStatus(ReadStatus.HostUnavailable) : OnWarheadField(target, field);",
        "    /// <inheritdoc />",
        "    public ValueSlot ReadProjectileField(ReadTarget target, ReadProjectileField field) => OnProjectileField is null ? ValueSlot.FromStatus(ReadStatus.HostUnavailable) : OnProjectileField(target, field);",
        "    /// <inheritdoc />",
        "    public ValueSlot ReadAnimField(ReadTarget target, ReadAnimField field) => OnAnimField is null ? ValueSlot.FromStatus(ReadStatus.HostUnavailable) : OnAnimField(target, field);",
        "    /// <inheritdoc />",
        "    public ValueSlot ReadMapCellField(ReadTarget target, ReadMapCellField field) => OnMapCellField is null ? ValueSlot.FromStatus(ReadStatus.HostUnavailable) : OnMapCellField(target, field);",
        "    /// <inheritdoc />",
        "    public ValueSlot ReadArtPresence(ReadTarget target, ReadArtField field) => OnArtPresence is null ? ValueSlot.FromStatus(ReadStatus.HostUnavailable) : OnArtPresence(target, field);",
        "    /// <inheritdoc />",
        "    public ValueSlot ReadHouseCredits(ReadTarget target) => OnHouseCredits is null ? ValueSlot.FromStatus(ReadStatus.HostUnavailable) : OnHouseCredits(target);",
        "    /// <inheritdoc />",
        "    public ValueSlot ReadConstant(ReadTarget target, ReadConstantName name) => OnConstant is null ? ValueSlot.FromStatus(ReadStatus.HostUnavailable) : OnConstant(target, name);",
        "    /// <inheritdoc />",
        "    public ValueSlot ReadRosterSlot(ReadTarget target, uint index) => OnRosterSlot is null ? ValueSlot.FromStatus(ReadStatus.HostUnavailable) : OnRosterSlot(target, index);",
        "    /// <inheritdoc />",
        "    public ValueSlot ReadCustom(ReadTarget target, uint customId, string arg) => OnCustom is null ? ValueSlot.FromStatus(ReadStatus.HostUnavailable) : OnCustom(target, customId, arg);",
        "}",
        "",
        "/// <summary>Unavailable-record factories plus the legacy test-only per-field port slot. Canonical live handles route through the single batch provider (<c>ReadModelBatchRuntime.BatchPort</c>); <c>Port</c> below is never installed by the SDK and exists only for legacy fake-port tests.</summary>",
        "internal static class ReadModelRuntime",
        "{",
        "    private static IReadModelPort? _port;",
        "",
        "    /// <summary>Legacy test-only per-field port slot (never installed by the live SDK; canonical handles do not read it).</summary>",
        "    internal static IReadModelPort? Port { get => _port; set => _port = value; }",
        "",
    ]
    for model in full.models:
        canonical = canonical_type_name(model.name)
        record = record_type_name(model.name)
        lines += [
            f"    /// <summary>Reads the current {_xml(canonical)} record through the single generic batch provider (one-target generated batch) or returns a HostUnavailable record when no provider is available.</summary>",
            f"    internal static {record} Read{canonical}({_handle_params(model)}) => ReadModelBatchRuntime.Read{canonical}s(new[] {{ {_read_target_expr(model)} }})[0];",
            "",
        ]
    for model in full.models:
        list_fields = [f for f in model.fields if _is_array(f)]
        if not list_fields:
            continue
        list_field = list_fields[0]
        canonical = canonical_type_name(model.name)
        record = record_type_name(model.name)
        capacity = list_field.array_len
        # Generated canonical roster helpers derive from the SAME one-target
        # batch record as ReadState(): no per-field legacy port calls and no
        # handwritten field ids or slot arithmetic.
        lines += [
            f"    // Generated bounded-roster helpers for {canonical}: one batch record and its",
            "    // per-slot statuses; never a handwritten field map or legacy per-field port call.",
            f"    internal static bool TryGet{canonical}Passenger(ulong subject, int index, out ObjectId passenger)",
            "    {",
            "        passenger = default;",
            "        if (index < 0) return false;",
            f"        {record} record = Read{canonical}(new ObjectId(subject));",
            f'        if (record.Status != ReadStatus.Present) throw RosterReadRejected("{canonical}.PassengerCount");',
            "        if ((long)index >= (long)record.PassengerCount) return false;",
            f'        if (index >= {capacity}) throw new InvalidOperationException($"{canonical}.Passenger[{{index}}] exceeds the {capacity}-slot host roster window.");',
            f'        string operation = "{canonical}.Passenger[" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]";',
            "        if (record.PassengerSubjectStatuses[index] != ReadStatus.Present) throw RosterReadRejected(operation);",
            "        ObjectId value = record.PassengerSubjects[index];",
            "        if (value.Value == 0UL) return false;",
            "        passenger = value;",
            "        return true;",
            "    }",
            "",
            f"    internal static IReadOnlyList<ObjectId> Get{canonical}Passengers(ulong subject)",
            "    {",
            f"        {record} record = Read{canonical}(new ObjectId(subject));",
            f'        if (record.Status != ReadStatus.Present) throw RosterReadRejected("{canonical}.PassengerCount");',
            "        if (record.PassengerCount == 0U) return Array.Empty<ObjectId>();",
            f"        int slots = record.PassengerCount < {capacity}U ? (int)record.PassengerCount : {capacity};",
            "        var passengers = new List<ObjectId>(slots);",
            "        for (int index = 0; index < slots; index++)",
            "        {",
            f'            string operation = "{canonical}.Passenger[" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]";',
            "            if (record.PassengerSubjectStatuses[index] != ReadStatus.Present) throw RosterReadRejected(operation);",
            "            ObjectId value = record.PassengerSubjects[index];",
            "            if (value.Value != 0UL) passengers.Add(value);",
            "        }",
            "        return passengers.AsReadOnly();",
            "    }",
            "",
            "    private static InvalidOperationException RosterReadRejected(string operation) =>",
            '        new InvalidOperationException(operation + " failed: the host rejected the read (subject unavailable or property unsupported).");',
            "",
        ]
    for model in full.models:
        canonical = canonical_type_name(model.name)
        record = record_type_name(model.name)
        handles = {field.name for field in _handle_fields(model)}
        ctor_args: list[str] = []
        for member in _csharp_record_members(model):
            field = member["field"]
            if member["optional_status"]:
                ctor_args.append("ReadStatus.HostUnavailable")
            elif member.get("array_status"):
                ctor_args.append(
                    f"ReadModelFillers.FilledStatuses({field.array_len}, ReadStatus.HostUnavailable)"
                )
            elif field.name in handles:
                ctor_args.append(field.param_name)
            elif field.type == "ReadStatus" or field.name == "status":
                ctor_args.append("ReadStatus.HostUnavailable")
            elif _is_array(field):
                ctor_args.append(f"new {field.type}[{field.array_len}]")
            else:
                ctor_args.append("default")
        lines += [
            f"    /// <summary>Builds a {_xml(record)} whose non-handle fields are default and whose status is HostUnavailable.</summary>",
            f"    internal static {record} Unavailable{canonical}({_handle_params(model)}) => new {record}({', '.join(ctor_args)});",
            "",
        ]
    lines += ["}", ""]
    return _finish(lines)


def _read_target_expr(model: Model) -> str:
    """C# ReadTarget constructor call built from the model's live-handle arguments."""
    args: list[str] = []
    mapping = {
        "subject": "subject: {name}.Value",
        "type_name_hash": "typeNameHash: {name}",
        "house_id": "houseId: {name}.Value",
        "cell_x": "cellX: {name}",
        "cell_y": "cellY: {name}",
        "section_name_hash": "sectionNameHash: {name}",
    }
    for field in _handle_fields(model):
        args.append("new ReadTarget(" + mapping[field.name].format(name=field.param_name) + ")")
    if len(args) == 1:
        return args[0]
    # Multi-handle models (MapCell) build one target with all coordinates.
    parts = []
    for field in _handle_fields(model):
        parts.append(mapping[field.name].format(name=field.param_name))
    return "new ReadTarget(" + ", ".join(parts) + ")"


def _descriptor_line(model: Model, field: Field) -> str:
    return (
        f"        new FieldDescriptor({_cs_string(model.name)}, {_cs_string(model.domain)}, "
        f"{_cs_string(field.cs_name)}, {field.id}, {_cs_string(field.type)}, "
        f"{_cs_string(field.csharp_type)}, {_cs_string(field.source.canonical)}, "
        f"{_cs_string(field.source.kind)}, {_cs_string(field.source.arg)}, "
        f"{_cs_string(field.source.conversion)}, {field.source.custom_id}u, "
        f"{'true' if field.optional else 'false'}, {_cs_string(field.doc)}),"
    )


def _cs_read_call(field: Field, full: ReadModel, model: Model) -> str:
    """C# expression decoding one typed field through the generic router."""
    router = f"ReadModelPortRouter.Read(port, target, ReadModelDescriptors.{model.name}FieldDescriptors[{field.id}])"
    primitive_readers = {
        "u8": "ReadU8", "u16": "ReadU16", "u32": "ReadU32", "u64": "ReadU64",
        "i8": "ReadI8", "i16": "ReadI16", "i32": "ReadI32", "i64": "ReadI64",
        "f32": "ReadF32", "f64": "ReadF64", "bool": "ReadBool",
    }
    if field.type in primitive_readers:
        return f"ReadSlotReader.{primitive_readers[field.type]}({router})"
    newtypes = {nt.name: nt for nt in full.newtypes}
    if field.type in newtypes:
        underlying = primitive_readers[newtypes[field.type].rust_type]
        return f"new {field.type}(ReadSlotReader.{underlying}({router}))"
    if field.type in {en.name for en in full.enums}:
        return f"ReadSlotReader.ReadEnum<{field.type}>({router})"
    raise GeneratorError(f"generated C# filler cannot decode field type '{field.type}' on {model.name}.{field.name}")


def _cs_fallback_expr(field: Field, handle_names: set[str]) -> str:
    """C# expression for a field in a failed-slot fallback record."""
    if field.type == "ReadStatus":
        return "failure.Status"
    if field.name not in handle_names:
        return "default"
    target_prop = {
        "subject": "Subject", "type_name_hash": "TypeNameHash", "house_id": "HouseId",
        "cell_x": "CellX", "cell_y": "CellY", "section_name_hash": "SectionNameHash",
    }[field.source.arg]
    if field.type in PRIMITIVES:
        return f"target.{target_prop}"
    return f"new {field.type}(target.{target_prop})"


def emit_csharp_fillers(full: ReadModel, schema: dict) -> str:
    """Emits the generic C# port router, typed decoding helpers and per-model fillers."""
    weapon_fields = [(name, "".join(part[:1].upper() + part[1:] for part in name.split("_"))) for name in WEAPON_FIELDS]
    warhead_fields = [(name, "".join(part[:1].upper() + part[1:] for part in name.split("_"))) for name in WARHEAD_FIELDS]
    projectile_fields = [(name, _pascal(name)) for name in PROJECTILE_FIELDS]
    anim_fields = [(name, _pascal(name)) for name in ANIM_FIELDS]
    map_cell_fields = [(name, _pascal(name)) for name in MAP_CELL_FIELDS]
    lines = [
        _header("ReadModelFillers"), "#nullable enable", "", "using System;", "using System.Globalization;",
        "using Oreo.Extensions.Bindings;", "", "namespace Oreo.Extensions.Bindings.Generated;", "",
        "/// <summary>Internal exception carrying the failed read status to a generated filler's fallback path.</summary>",
        "internal sealed class ReadSlotException : Exception",
        "{",
        "    /// <summary>Failed status reported by the generic read port or conversion.</summary>",
        "    public ReadStatus Status { get; }",
        "",
        "    /// <summary>Creates the exception for one failed status.</summary>",
        "    public ReadSlotException(ReadStatus status) : base(\"Read slot failed: \" + status.ToString() + \".\")",
        "    {",
        "        Status = status;",
        "    }",
        "}",
        "",
        "/// <summary>Internal typed decoding helpers for router-produced semantic slots (not public SDK surface).</summary>",
        "internal static class ReadSlotReader",
        "{",
        "    /// <summary>Throws when the slot is not Present.</summary>",
        "    public static void RequirePresent(ValueSlot slot)",
        "    {",
        "        if (slot.Status != ReadStatus.Present)",
        "        {",
        "            throw new ReadSlotException(slot.Status);",
        "        }",
        "    }",
        "",
        "    /// <summary>Reads a non-negative integer/handle payload.</summary>",
        "    public static ulong ReadU64(ValueSlot slot)",
        "    {",
        "        RequirePresent(slot);",
        "        if (slot.Kind == ReadSlotKind.U64)",
        "        {",
        "            return slot.U64;",
        "        }",
        "        if (slot.Kind == ReadSlotKind.I64 && slot.I64 >= 0)",
        "        {",
        "            return (ulong)slot.I64;",
        "        }",
        "        throw new ReadSlotException(ReadStatus.InvalidArgument);",
        "    }",
        "",
        "    /// <summary>Reads a signed 64-bit integer payload.</summary>",
        "    public static long ReadI64(ValueSlot slot)",
        "    {",
        "        RequirePresent(slot);",
        "        if (slot.Kind == ReadSlotKind.I64)",
        "        {",
        "            return slot.I64;",
        "        }",
        "        if (slot.Kind == ReadSlotKind.U64 && slot.U64 <= (ulong)long.MaxValue)",
        "        {",
        "            return (long)slot.U64;",
        "        }",
        "        throw new ReadSlotException(ReadStatus.InvalidArgument);",
        "    }",
        "",
        "    /// <summary>Reads a byte payload, reporting Overflow when out of range.</summary>",
        "    public static byte ReadU8(ValueSlot slot)",
        "    {",
        "        var value = ReadU64(slot);",
        "        if (value > byte.MaxValue) { throw new ReadSlotException(ReadStatus.Overflow); }",
        "        return (byte)value;",
        "    }",
        "",
        "    /// <summary>Reads a ushort payload, reporting Overflow when out of range.</summary>",
        "    public static ushort ReadU16(ValueSlot slot)",
        "    {",
        "        var value = ReadU64(slot);",
        "        if (value > ushort.MaxValue) { throw new ReadSlotException(ReadStatus.Overflow); }",
        "        return (ushort)value;",
        "    }",
        "",
        "    /// <summary>Reads a uint payload, reporting Overflow when out of range.</summary>",
        "    public static uint ReadU32(ValueSlot slot)",
        "    {",
        "        var value = ReadU64(slot);",
        "        if (value > uint.MaxValue) { throw new ReadSlotException(ReadStatus.Overflow); }",
        "        return (uint)value;",
        "    }",
        "",
        "    /// <summary>Reads an sbyte payload, reporting Overflow when out of range.</summary>",
        "    public static sbyte ReadI8(ValueSlot slot)",
        "    {",
        "        var value = ReadI64(slot);",
        "        if (value < sbyte.MinValue || value > sbyte.MaxValue) { throw new ReadSlotException(ReadStatus.Overflow); }",
        "        return (sbyte)value;",
        "    }",
        "",
        "    /// <summary>Reads a short payload, reporting Overflow when out of range.</summary>",
        "    public static short ReadI16(ValueSlot slot)",
        "    {",
        "        var value = ReadI64(slot);",
        "        if (value < short.MinValue || value > short.MaxValue) { throw new ReadSlotException(ReadStatus.Overflow); }",
        "        return (short)value;",
        "    }",
        "",
        "    /// <summary>Reads an int payload, reporting Overflow when out of range.</summary>",
        "    public static int ReadI32(ValueSlot slot)",
        "    {",
        "        var value = ReadI64(slot);",
        "        if (value < int.MinValue || value > int.MaxValue) { throw new ReadSlotException(ReadStatus.Overflow); }",
        "        return (int)value;",
        "    }",
        "",
        "    /// <summary>Reads a binary64 payload.</summary>",
        "    public static double ReadF64(ValueSlot slot)",
        "    {",
        "        RequirePresent(slot);",
        "        if (slot.Kind == ReadSlotKind.F64) { return slot.F64; }",
        "        throw new ReadSlotException(ReadStatus.InvalidArgument);",
        "    }",
        "",
        "    /// <summary>Reads a binary32 payload.</summary>",
        "    public static float ReadF32(ValueSlot slot) => (float)ReadF64(slot);",
        "",
        "    /// <summary>Reads a boolean payload.</summary>",
        "    public static bool ReadBool(ValueSlot slot)",
        "    {",
        "        RequirePresent(slot);",
        "        if (slot.Kind == ReadSlotKind.Bool) { return slot.Bool; }",
        "        throw new ReadSlotException(ReadStatus.InvalidArgument);",
        "    }",
        "",
        "    /// <summary>Reads a raw signed integer as a defined member of the semantic enum; an unknown raw value or out-of-range integer reports InvalidArgument and is never silently cast.</summary>",
        "    public static TEnum ReadEnum<TEnum>(ValueSlot slot) where TEnum : struct, Enum",
        "    {",
        "        long raw = ReadI64(slot);",
        "        TypeCode code = Type.GetTypeCode(Enum.GetUnderlyingType(typeof(TEnum)));",
        "        object boxed;",
        "        try",
        "        {",
        "            boxed = code switch",
        "            {",
        "                TypeCode.Byte => (object)checked((byte)raw),",
        "                TypeCode.SByte => checked((sbyte)raw),",
        "                TypeCode.Int16 => checked((short)raw),",
        "                TypeCode.UInt16 => checked((ushort)raw),",
        "                TypeCode.Int32 => checked((int)raw),",
        "                TypeCode.UInt32 => checked((uint)raw),",
        "                TypeCode.Int64 => raw,",
        "                _ => throw new ReadSlotException(ReadStatus.InvalidArgument),",
        "            };",
        "        }",
        "        catch (OverflowException)",
        "        {",
        "            throw new ReadSlotException(ReadStatus.InvalidArgument);",
        "        }",
        "        TEnum value = (TEnum)Enum.ToObject(typeof(TEnum), boxed);",
        "        if (!Enum.IsDefined(value)) { throw new ReadSlotException(ReadStatus.InvalidArgument); }",
        "        return value;",
        "    }",
        "}",
        "",
        "/// <summary>Internal generic source router shared by generated fillers. It maps a closed FieldDescriptor source family to the generic port and applies its conversion/narrowing rules; it contains no per-model provider logic.</summary>",
        "internal static class ReadModelPortRouter",
        "{",
        "    /// <summary>Routes one field descriptor through the bound generic port and applies its conversion.</summary>",
        "    public static ValueSlot Read(IReadModelPort port, ReadTarget target, FieldDescriptor field)",
        "    {",
        "        ValueSlot raw;",
        "        switch (field.SourceKind)",
        "        {",
        "            case \"target\":",
        "                raw = ReadTargetField(target, field.SourceArg);",
        "                break;",
        "            case \"reader\":",
        "                raw = port.ReadReaderProperty(target, int.Parse(field.SourceArg, NumberStyles.Integer, CultureInfo.InvariantCulture));",
        "                break;",
        "            case \"type_field\":",
        "                raw = port.ReadTypeField(target, ParseTypeField(field.SourceArg));",
        "                break;",
        "            case \"weapon_field\":",
        "                raw = port.ReadWeaponField(target, ParseWeaponField(field.SourceArg));",
        "                break;",
        "            case \"warhead_field\":",
        "                raw = port.ReadWarheadField(target, ParseWarheadField(field.SourceArg));",
        "                break;",
        "            case \"projectile_field\":",
        "                raw = port.ReadProjectileField(target, ParseProjectileField(field.SourceArg));",
        "                break;",
        "            case \"anim_field\":",
        "                raw = port.ReadAnimField(target, ParseAnimField(field.SourceArg));",
        "                break;",
        "            case \"map_cell_field\":",
        "                raw = port.ReadMapCellField(target, ParseMapCellField(field.SourceArg));",
        "                break;",
        "            case \"art_presence\":",
        "                raw = port.ReadArtPresence(target, ParseArtField(field.SourceArg));",
        "                break;",
        "            case \"house_credits\":",
        "                raw = port.ReadHouseCredits(target);",
        "                break;",
        "            case \"constant\":",
        "                raw = port.ReadConstant(target, ParseConstantName(field.SourceArg));",
        "                break;",
        "            case \"custom\":",
        "                raw = port.ReadCustom(target, field.SourceId, field.SourceArg);",
        "                break;",
        "            case \"deferred\":",
        "                return ValueSlot.FromStatus(ReadStatus.Unsupported);",
        "            case \"computed\":",
        "                return ValueSlot.FromStatus(ReadStatus.Unsupported);",
        "            default:",
        "                return ValueSlot.FromStatus(ReadStatus.Unsupported);",
        "        }",
        "        return ApplyConversion(raw, field.Conversion);",
        "    }",
        "",
        "    private static ValueSlot ReadTargetField(ReadTarget target, string field)",
        "    {",
        "        switch (field)",
        "        {",
        "            case \"subject\": return ValueSlot.PresentU64(target.Subject);",
        "            case \"type_name_hash\": return ValueSlot.PresentU64(target.TypeNameHash);",
        "            case \"house_id\": return ValueSlot.PresentU64(target.HouseId);",
        "            case \"cell_x\": return ValueSlot.PresentU64(target.CellX);",
        "            case \"cell_y\": return ValueSlot.PresentU64(target.CellY);",
        "            case \"section_name_hash\": return ValueSlot.PresentU64(target.SectionNameHash);",
        "            default: return ValueSlot.FromStatus(ReadStatus.InvalidArgument);",
        "        }",
        "    }",
        "",
        "    private static ReadTypeField ParseTypeField(string arg) => arg switch",
        "    {",
        "        \"passengers\" => ReadTypeField.Passengers,",
        "        \"size_limit\" => ReadTypeField.SizeLimit,",
        "        \"cost\" => ReadTypeField.Cost,",
        "        \"strength\" => ReadTypeField.Strength,",
        "        \"speed\" => ReadTypeField.Speed,",
        "        \"sight\" => ReadTypeField.Sight,",
        "        \"tech_level\" => ReadTypeField.TechLevel,",
        "        \"points\" => ReadTypeField.Points,",
        "        \"insignificant\" => ReadTypeField.Insignificant,",
        "        \"dont_score\" => ReadTypeField.DontScore,",
        "        _ => throw new InvalidOperationException(\"Unknown generic type field: \" + arg + \".\"),",
        "    };",
        "",
        "    private static ReadWeaponField ParseWeaponField(string arg) => arg switch",
        "    {",
    ]
    for snake, cs_name in weapon_fields:
        lines.append(f'        "{snake}" => ReadWeaponField.{cs_name},')
    lines += [
        "        _ => throw new InvalidOperationException(\"Unknown generic weapon field: \" + arg + \".\"),",
        "    };",
        "",
        "    private static ReadWarheadField ParseWarheadField(string arg) => arg switch",
        "    {",
    ]
    for snake, cs_name in warhead_fields:
        lines.append(f'        "{snake}" => ReadWarheadField.{cs_name},')
    lines += [
        "        _ => throw new InvalidOperationException(\"Unknown generic warhead field: \" + arg + \".\"),",
        "    };",
        "",
        "    private static ReadProjectileField ParseProjectileField(string arg) => arg switch",
        "    {",
    ]
    for snake, cs_name in projectile_fields:
        lines.append(f'        "{snake}" => ReadProjectileField.{cs_name},')
    lines += [
        "        _ => throw new InvalidOperationException(\"Unknown generic projectile field: \" + arg + \".\"),",
        "    };",
        "",
        "    private static ReadAnimField ParseAnimField(string arg) => arg switch",
        "    {",
    ]
    for snake, cs_name in anim_fields:
        lines.append(f'        "{snake}" => ReadAnimField.{cs_name},')
    lines += [
        "        _ => throw new InvalidOperationException(\"Unknown generic anim field: \" + arg + \".\"),",
        "    };",
        "",
        "    private static ReadMapCellField ParseMapCellField(string arg) => arg switch",
        "    {",
    ]
    for snake, cs_name in map_cell_fields:
        lines.append(f'        "{snake}" => ReadMapCellField.{cs_name},')
    lines += [
        "        _ => throw new InvalidOperationException(\"Unknown generic map-cell field: \" + arg + \".\"),",
        "    };",
        "",
        "    private static ReadArtField ParseArtField(string arg) => arg switch",
        "    {",
        "        \"cameo\" => ReadArtField.Cameo,",
        "        \"alt_cameo\" => ReadArtField.AltCameo,",
        "        \"cameo_pcx\" => ReadArtField.CameoPcx,",
        "        \"alt_cameo_pcx\" => ReadArtField.AltCameoPcx,",
        "        \"cameo_picture\" => ReadArtField.CameoPicture,",
        "        \"alt_cameo_picture\" => ReadArtField.AltCameoPicture,",
        "        _ => throw new InvalidOperationException(\"Unknown generic ART field: \" + arg + \".\"),",
        "    };",
        "",
        "    private static ReadConstantName ParseConstantName(string arg) => arg switch",
        "    {",
        "        \"roster_slot_first\" => ReadConstantName.RosterSlotFirst,",
        "        \"roster_slot_count\" => ReadConstantName.RosterSlotCount,",
        "        _ => throw new InvalidOperationException(\"Unknown generic constant: \" + arg + \".\"),",
        "    };",
        "",
        "    /// <summary>Routes one bounded roster list element through the generic roster-slot port and applies its declared conversion. The descriptor must be a declared roster_slot list field; unknown families are rejected, never guessed.</summary>",
        "    public static ValueSlot ReadRosterSlot(IReadModelPort port, ReadTarget target, FieldDescriptor field, uint index)",
        "    {",
        "        if (field.SourceKind != \"roster_slot\" || field.SourceArg != \"passenger\") return ValueSlot.FromStatus(ReadStatus.InvalidArgument);",
        "        var raw = port.ReadRosterSlot(target, index);",
        "        return ApplyConversion(raw, field.Conversion);",
        "    }",
        "",
        "    private static ValueSlot ApplyConversion(ValueSlot raw, string conversion)",
        "    {",
        "        if (raw.Status != ReadStatus.Present)",
        "        {",
        "            return ValueSlot.FromStatus(raw.Status);",
        "        }",
        "        switch (conversion)",
        "        {",
        "            case \"identity\": return raw;",
        "            case \"raw_i64\": return ToRawI64(raw);",
        "            case \"raw_u64\": return ToRawU64(raw);",
        "            case \"handle_u64\": return ToHandleU64(raw);",
        "            case \"f64_bits\": return ToF64Bits(raw);",
        "            case \"bool_nonzero\": return ToBoolNonzero(raw);",
        "            case \"narrow_u8\": return NarrowUnsigned(raw, byte.MaxValue);",
        "            case \"narrow_u16\": return NarrowUnsigned(raw, ushort.MaxValue);",
        "            case \"narrow_u32\": return NarrowUnsigned(raw, uint.MaxValue);",
        "            case \"narrow_i32\": return NarrowI32(raw);",
        "            default: return ValueSlot.FromStatus(ReadStatus.Unsupported);",
        "        }",
        "    }",
        "",
        "    private static bool TryInteger(ValueSlot raw, out long signed, out ulong unsigned, out bool isSigned)",
        "    {",
        "        signed = raw.I64;",
        "        unsigned = raw.U64;",
        "        isSigned = raw.Kind == ReadSlotKind.I64;",
        "        return raw.Kind == ReadSlotKind.I64 || raw.Kind == ReadSlotKind.U64;",
        "    }",
        "",
        "    private static ValueSlot ToRawI64(ValueSlot raw)",
        "    {",
        "        if (!TryInteger(raw, out var signed, out var unsigned, out var isSigned)) { return ValueSlot.FromStatus(ReadStatus.InvalidArgument); }",
        "        if (isSigned) { return ValueSlot.PresentI64(signed); }",
        "        if (unsigned > (ulong)long.MaxValue) { return ValueSlot.FromStatus(ReadStatus.Overflow); }",
        "        return ValueSlot.PresentI64((long)unsigned);",
        "    }",
        "",
        "    private static ValueSlot ToRawU64(ValueSlot raw)",
        "    {",
        "        if (!TryInteger(raw, out var signed, out var unsigned, out var isSigned)) { return ValueSlot.FromStatus(ReadStatus.InvalidArgument); }",
        "        return ValueSlot.PresentU64(isSigned ? unchecked((ulong)signed) : unsigned);",
        "    }",
        "",
        "    private static ValueSlot ToHandleU64(ValueSlot raw)",
        "    {",
        "        if (!TryInteger(raw, out var signed, out var unsigned, out var isSigned)) { return ValueSlot.FromStatus(ReadStatus.InvalidArgument); }",
        "        if (isSigned && signed < 0) { return ValueSlot.FromStatus(ReadStatus.InvalidArgument); }",
        "        return ValueSlot.PresentU64(isSigned ? (ulong)signed : unsigned);",
        "    }",
        "",
        "    private static ValueSlot ToF64Bits(ValueSlot raw)",
        "    {",
        "        if (!TryInteger(raw, out var signed, out var unsigned, out var isSigned)) { return ValueSlot.FromStatus(ReadStatus.InvalidArgument); }",
        "        return ValueSlot.PresentF64(BitConverter.Int64BitsToDouble(isSigned ? signed : unchecked((long)unsigned)));",
        "    }",
        "",
        "    private static ValueSlot ToBoolNonzero(ValueSlot raw)",
        "    {",
        "        if (raw.Kind == ReadSlotKind.Bool) { return ValueSlot.PresentBool(raw.Bool); }",
        "        if (raw.Kind == ReadSlotKind.I64) { return ValueSlot.PresentBool(raw.I64 != 0); }",
        "        if (raw.Kind == ReadSlotKind.U64) { return ValueSlot.PresentBool(raw.U64 != 0UL); }",
        "        return ValueSlot.FromStatus(ReadStatus.InvalidArgument);",
        "    }",
        "",
        "    private static ValueSlot NarrowUnsigned(ValueSlot raw, ulong max)",
        "    {",
        "        if (!TryInteger(raw, out var signed, out var unsigned, out var isSigned)) { return ValueSlot.FromStatus(ReadStatus.InvalidArgument); }",
        "        if (isSigned)",
        "        {",
        "            if (signed < 0 || (ulong)signed > max) { return ValueSlot.FromStatus(ReadStatus.Overflow); }",
        "            return ValueSlot.PresentU64((ulong)signed);",
        "        }",
        "        if (unsigned > max) { return ValueSlot.FromStatus(ReadStatus.Overflow); }",
        "        return ValueSlot.PresentU64(unsigned);",
        "    }",
        "",
        "    private static ValueSlot NarrowI32(ValueSlot raw)",
        "    {",
        "        if (!TryInteger(raw, out var signed, out var unsigned, out var isSigned)) { return ValueSlot.FromStatus(ReadStatus.InvalidArgument); }",
        "        if (isSigned)",
        "        {",
        "            if (signed < int.MinValue || signed > int.MaxValue) { return ValueSlot.FromStatus(ReadStatus.Overflow); }",
        "            return ValueSlot.PresentI64(signed);",
        "        }",
        "        if (unsigned > (ulong)int.MaxValue) { return ValueSlot.FromStatus(ReadStatus.Overflow); }",
        "        return ValueSlot.PresentI64((long)unsigned);",
        "    }",
        "}",
        "",
        "/// <summary>Legacy per-field generated fillers kept only as internal test scaffolding for old fake-port tests. Live canonical handles use <c>ReadModelBatchFillers</c> over the single batch port; the SDK never installs or routes through the legacy <c>IReadModelPort</c>. Required/optional fallback semantics are mirrored by the batch decoders.</summary>",
        "internal static class ReadModelFillers",
        "{",
        "    /// <summary>Builds a fixed-size per-slot status array filled with one outcome; used by unavailable records and failed required-field fallbacks.</summary>",
        "    internal static ReadStatus[] FilledStatuses(int count, ReadStatus status)",
        "    {",
        "        var statuses = new ReadStatus[count];",
        "        Array.Fill(statuses, status);",
        "        return statuses;",
        "    }",
        "",
    ]
    for index, model in enumerate(full.models):
        canonical = canonical_type_name(model.name)
        record = record_type_name(model.name)
        handles = handle_field_names(model)
        handle_names = set(handles)
        lines.append(f"    /// <summary>Fills a <see cref=\"{record}\"/> from the generic port/routed source descriptors. Required failures yield defaults with the failing aggregate status and preserved handle identities; optional failures keep the aggregate Present when required fields succeed and record their own non-Present companion status with a default value.</summary>")
        lines.append(f"    internal static {record} Fill{canonical}(IReadModelPort port, ReadTarget target)")
        lines.append("    {")
        lines.append("        try")
        lines.append("        {")
        for field in model.fields:
            if field.type == "ReadStatus":
                continue
            if _is_array(field):
                length = field.array_len
                status_param = _array_status_param(field)
                descriptor = f"ReadModelDescriptors.{model.name}FieldDescriptors[{field.id}]"
                lines += [
                    f"            var {field.param_name} = new {field.type}[{length}];",
                    f"            var {status_param} = new ReadStatus[{length}];",
                    "            uint rosterReadLimit = passengerCount;",
                    "            if (slotCount < rosterReadLimit) rosterReadLimit = slotCount;",
                    f"            if (rosterReadLimit > {length}U) rosterReadLimit = {length}U;",
                    f"            for (uint rosterIndex = 0U; rosterIndex < {length}U; rosterIndex++)",
                    "            {",
                    "                if (rosterIndex >= rosterReadLimit)",
                    "                {",
                    f"                    {field.param_name}[rosterIndex] = default;",
                    f"                    {status_param}[rosterIndex] = ReadStatus.Missing;",
                    "                    continue;",
                    "                }",
                    f"                var rosterSlot = ReadModelPortRouter.ReadRosterSlot(port, target, {descriptor}, rosterIndex);",
                    f"                {field.param_name}[rosterIndex] = default;",
                    f"                {status_param}[rosterIndex] = rosterSlot.Status;",
                    "                if (rosterSlot.Status != ReadStatus.Present) continue;",
                    "                try",
                    "                {",
                    f"                    {field.param_name}[rosterIndex] = new ObjectId(ReadSlotReader.ReadU64(rosterSlot));",
                    f"                    {status_param}[rosterIndex] = ReadStatus.Present;",
                    "                }",
                    "                catch (ReadSlotException rosterFailure)",
                    "                {",
                    f"                    {status_param}[rosterIndex] = rosterFailure.Status;",
                    "                }",
                    "            }",
                ]
                continue
            read_call = _cs_read_call(field, full, model)
            if field.optional:
                status_param = _optional_status_param(field)
                lines += [
                    f"            {field.csharp_type} {field.param_name} = default;",
                    f"            ReadStatus {status_param};",
                    "            try",
                    "            {",
                    f"                {field.param_name} = {read_call};",
                    f"                {status_param} = ReadStatus.Present;",
                    "            }",
                    "            catch (ReadSlotException optionalFailure)",
                    "            {",
                    f"                {field.param_name} = default;",
                    f"                {status_param} = optionalFailure.Status;",
                    "            }",
                ]
            else:
                lines.append(f"            var {field.param_name} = {read_call};")
        ctor_try = []
        for member in _csharp_record_members(model):
            if member["optional_status"]:
                ctor_try.append(member["param_name"])
            elif member["field"].type == "ReadStatus":
                ctor_try.append("ReadStatus.Present")
            else:
                ctor_try.append(member["param_name"])
        lines.append(f"            return new {record}({', '.join(ctor_try)});")
        lines.append("        }")
        lines.append("        catch (ReadSlotException failure)")
        lines.append("        {")
        ctor_fail = []
        for member in _csharp_record_members(model):
            if member["optional_status"]:
                ctor_fail.append("failure.Status")
            elif member.get("array_status"):
                ctor_fail.append(
                    f"ReadModelFillers.FilledStatuses({member['field'].array_len}, failure.Status)"
                )
            elif _is_array(member["field"]):
                ctor_fail.append(f"new {member['field'].type}[{member['field'].array_len}]")
            else:
                ctor_fail.append(_cs_fallback_expr(member["field"], handle_names))
        lines.append(f"            return new {record}({', '.join(ctor_fail)});")
        lines.append("        }")
        lines.append("    }")
        if index + 1 < len(full.models):
            lines.append("")
    lines += ["}", ""]
    return _finish(lines)


# Keep this order in lock-step with emit_readmodel_provider's art_fields tuple.
_BATCH_ART_ORDER = (
    "cameo", "alt_cameo", "cameo_pcx", "alt_cameo_pcx", "cameo_picture",
    "alt_cameo_picture",
)
_BATCH_CONSTANT_ORDER = ("roster_slot_first", "roster_slot_count")
_BATCH_ROSTER_ORDER = ("passenger",)


def _batch_family_info(kind: str) -> tuple[int, str]:
    for snake, code, cs_name in BATCH_FAMILIES:
        if snake == kind:
            return code, cs_name
    raise GeneratorError(f"batch foundation has no wire family for source kind '{kind}'")


def _batch_conversion_info(kind: str) -> tuple[int, str]:
    for snake, code, cs_name in BATCH_CONVERSIONS:
        if snake == kind:
            return code, cs_name
    raise GeneratorError(f"batch foundation has no wire conversion for '{kind}'")


def _batch_target_field_info(name: str) -> tuple[int, str]:
    for snake, code, cs_name in BATCH_TARGET_FIELDS:
        if snake == name:
            return code, cs_name
    raise GeneratorError(f"batch foundation has no target field for '{name}'")


def _batch_family_field_id(field: Field) -> int:
    """Stable family-local numeric field id for one provider-backed source."""
    source = field.source
    kind = source.kind
    arg = source.arg
    if kind == "reader":
        return int(arg)
    if kind == "type_field":
        return list(TYPE_FIELDS).index(arg)
    if kind in FIELD_SOURCE_TABLES:
        return list(FIELD_SOURCE_TABLES[kind]).index(arg)
    if kind == "art_presence":
        return _BATCH_ART_ORDER.index(arg)
    if kind == "house_credits":
        return 0
    if kind == "constant":
        return _BATCH_CONSTANT_ORDER.index(arg)
    if kind == "roster_slot":
        return _BATCH_ROSTER_ORDER.index(arg)
    if kind == "custom":
        return source.custom_id
    raise GeneratorError(f"batch foundation cannot map {field.name} @source {source.canonical}")


def _batch_route(field: Field) -> dict:
    """Numeric route for one declared field; target/deferred/computed have no family."""
    source = field.source
    kind = source.kind
    if kind == "target":
        code, name = _batch_target_field_info(source.arg)
        return {
            "category": "Target", "target_code": code, "target_name": name,
            "family_code": 0, "family_name": "None",
            "field_id": 0, "conversion_code": 0, "conversion_name": "None",
        }
    if kind in ("deferred", "computed"):
        return {
            "category": "Deferred" if kind == "deferred" else "Computed",
            "target_code": 0, "target_name": "Subject",
            "family_code": 0, "family_name": "None",
            "field_id": 0, "conversion_code": 0, "conversion_name": "None",
        }
    family_code, family_name = _batch_family_info(kind)
    conversion_code, conversion_name = _batch_conversion_info(source.conversion)
    return {
        "category": "Provider",
        "target_code": 0, "target_name": "Subject",
        "family_code": family_code, "family_name": family_name,
        "field_id": _batch_family_field_id(field),
        "conversion_code": conversion_code, "conversion_name": conversion_name,
    }


def _batch_routes(full: ReadModel, model: Model) -> list[tuple[Field, dict]]:
    return [(field, _batch_route(field)) for field in model.fields]


def _batch_decode_expr(field: Field, full: ReadModel, slot_expr: str) -> str:
    """Decode one already-converted final ValueSlot; C# never reapplies conversion."""
    primitive_readers = {
        "u8": "ReadU8", "u16": "ReadU16", "u32": "ReadU32", "u64": "ReadU64",
        "i8": "ReadI8", "i16": "ReadI16", "i32": "ReadI32", "i64": "ReadI64",
        "f32": "ReadF32", "f64": "ReadF64", "bool": "ReadBool",
    }
    if field.type in primitive_readers:
        return f"ReadSlotReader.{primitive_readers[field.type]}({slot_expr})"
    newtypes = {nt.name: nt for nt in full.newtypes}
    if field.type in newtypes:
        underlying = primitive_readers[newtypes[field.type].rust_type]
        return f"new {field.type}(ReadSlotReader.{underlying}({slot_expr}))"
    if field.type in {en.name for en in full.enums}:
        return f"ReadSlotReader.ReadEnum<{field.type}>({slot_expr})"
    raise GeneratorError(f"batch foundation cannot decode field type '{field.type}' on {field.name}")


def _batch_unavailable_args(model: Model) -> str:
    """Arguments for ReadModelRuntime.Unavailable<Canonical> derived from a ReadTarget."""
    prop = {
        "subject": "Subject", "type_name_hash": "TypeNameHash", "house_id": "HouseId",
        "cell_x": "CellX", "cell_y": "CellY", "section_name_hash": "SectionNameHash",
    }
    args: list[str] = []
    for field in _handle_fields(model):
        target_prop = prop[field.source.arg]
        if field.type in PRIMITIVES:
            args.append(f"targets[index].{target_prop}")
        else:
            args.append(f"new {field.type}(targets[index].{target_prop})")
    return ", ".join(args)


def _batch_public_signature(model: Model) -> tuple[str, str]:
    """Public ReadModelBatch parameter list and per-index target construction."""
    handles = _handle_fields(model)
    names = [field.name for field in handles]
    if names == ["subject"]:
        return "ReadOnlySpan<ObjectId> subjects", "new ReadTarget(subject: subjects[index].Value)"
    if names == ["type_name_hash"]:
        return "ReadOnlySpan<ulong> typeNameHashes", "new ReadTarget(typeNameHash: typeNameHashes[index])"
    if names == ["house_id"]:
        return "ReadOnlySpan<HouseId> houses", "new ReadTarget(houseId: houses[index].Value)"
    if names == ["cell_x", "cell_y"]:
        return "ReadOnlySpan<(ushort X, ushort Y)> cells", "new ReadTarget(cellX: cells[index].X, cellY: cells[index].Y)"
    if names == ["section_name_hash"]:
        return "ReadOnlySpan<ulong> sectionNameHashes", "new ReadTarget(sectionNameHash: sectionNameHashes[index])"
    raise GeneratorError(f"batch foundation has no public batch shape for {model.name} handles {names}")


def emit_csharp_batch(full: ReadModel, schema: dict) -> str:
    """Single live batch provider carrier over generated Bindings (S0/S3).

    Emits closed numeric wire enums, numeric field routes, IBatchReadModelPort /
    ReadBatchResult (with final wire decode), a fake batch port, generated
    request builders and per-target decoders, the ReadModelBatchRuntime slot
    bound by the SDK router, and the public point-in-time ReadModelBatch API.
    Canonical live handles route their single-record reads through this same
    batch provider. The legacy per-field IReadModelPort/fillers remain only as
    internal test scaffolding and are never installed by the SDK.
    """
    lines = [
        _header("ReadModelBatch"), "#nullable enable", "",
        "using System;", "using Oreo.Extensions.Bindings;", "",
        "namespace Oreo.Extensions.Bindings.Generated", "{",
        "    /// <summary>Closed numeric wire family for provider-backed read sources (matches OreoHostApi.ReadModel wire codes). Target/deferred/computed are never sent.</summary>",
        "    internal enum ReadSourceFamily : uint",
        "    {",
        "        /// <summary>Not a provider request (target/computed/deferred descriptor).</summary>",
        "        None = 0,",
    ]
    for snake, code, cs_name in BATCH_FAMILIES:
        lines.append(f"        /// <summary>Wire family '{snake}'.</summary>")
        lines.append(f"        {cs_name} = {code},")
    lines += [
        "    }",
        "",
        "    /// <summary>Closed numeric conversion applied once by the provider before a result reaches C#.</summary>",
        "    internal enum ReadConversion : uint",
        "    {",
        "        /// <summary>No conversion (target/deferred/computed descriptor).</summary>",
        "        None = 0,",
    ]
    for snake, code, cs_name in BATCH_CONVERSIONS:
        lines.append(f"        /// <summary>Conversion '{snake}'.</summary>")
        lines.append(f"        {cs_name} = {code},")
    lines += [
        "    }",
        "",
        "    /// <summary>Typed payload kind carried by a final batch result.</summary>",
        "    internal enum ReadValueKind : uint",
        "    {",
    ]
    for snake, code, _ in BATCH_VALUE_KINDS:
        lines.append(f"        /// <summary>Payload kind '{snake}'.</summary>")
        lines.append(f"        {snake} = {code},")
    lines += [
        "    }",
        "",
        "    /// <summary>Numeric target member used by target-sourced descriptors.</summary>",
        "    internal enum ReadTargetField : uint",
        "    {",
    ]
    for snake, code, cs_name in BATCH_TARGET_FIELDS:
        lines.append(f"        /// <summary>Target member '{snake}'.</summary>")
        lines.append(f"        {cs_name} = {code},")
    lines += [
        "    }",
        "",
        "    /// <summary>Descriptor category; only Provider routes produce a batch request.</summary>",
        "    internal enum ReadFieldCategory : byte",
        "    {",
        "        /// <summary>Value comes from the read target itself.</summary>",
        "        Target = 0,",
        "        /// <summary>Value is read from one provider source family.</summary>",
        "        Provider = 1,",
        "        /// <summary>Field is declared deferred and reports Unsupported locally.</summary>",
        "        Deferred = 2,",
        "        /// <summary>Field is computed/synthesized locally (for example aggregate status).</summary>",
        "        Computed = 3,",
        "    }",
        "",
        "    /// <summary>Numeric route for one declared field (generator-owned descriptor; not public SDK surface).</summary>",
        "    internal readonly struct ReadFieldRoute",
        "    {",
        "        /// <summary>Creates one numeric field route.</summary>",
        "        public ReadFieldRoute(ReadFieldCategory category, ReadTargetField targetField, ReadSourceFamily family, uint familyFieldId, ReadConversion conversion)",
        "        {",
        "            Category = category;",
        "            TargetField = targetField;",
        "            Family = family;",
        "            FamilyFieldId = familyFieldId;",
        "            Conversion = conversion;",
        "        }",
        "",
        "        /// <summary>Descriptor category.</summary>",
        "        public ReadFieldCategory Category { get; }",
        "        /// <summary>Numeric target member for Target routes; zero otherwise.</summary>",
        "        public ReadTargetField TargetField { get; }",
        "        /// <summary>Closed provider wire family for Provider routes; None otherwise.</summary>",
        "        public ReadSourceFamily Family { get; }",
        "        /// <summary>Family-local field id, Reader property id, constant id or custom id.</summary>",
        "        public uint FamilyFieldId { get; }",
        "        /// <summary>Conversion applied once by the provider before the result is returned.</summary>",
        "        public ReadConversion Conversion { get; }",
        "        /// <summary>True when this route produces a ReadSlotRequest.</summary>",
        "        public bool IsProvider => Category == ReadFieldCategory.Provider;",
        "    }",
        "",
        "    /// <summary>One generic provider request in a batch. All members are generated numeric descriptors; no model/field code names.</summary>",
        "    internal readonly struct ReadSlotRequest",
        "    {",
        "        private ReadSlotRequest(ReadTarget target, ReadSourceFamily family, uint fieldId, ReadConversion conversion, uint auxIndex, string? customArg)",
        "        {",
        "            Target = target;",
        "            Family = family;",
        "            FieldId = fieldId;",
        "            Conversion = conversion;",
        "            AuxIndex = auxIndex;",
        "            CustomArg = customArg;",
        "        }",
        "",
        "        /// <summary>Creates a provider request for one source field.</summary>",
        "        public static ReadSlotRequest Provider(ReadTarget target, ReadSourceFamily family, uint fieldId, ReadConversion conversion, uint auxIndex = 0u, string? customArg = null) =>",
        "            new ReadSlotRequest(target, family, fieldId, conversion, auxIndex, customArg);",
        "",
        "        /// <summary>Read target (identity/coordinates).</summary>",
        "        public ReadTarget Target { get; }",
        "        /// <summary>Closed provider family.</summary>",
        "        public ReadSourceFamily Family { get; }",
        "        /// <summary>Family-local numeric field id.</summary>",
        "        public uint FieldId { get; }",
        "        /// <summary>Conversion the provider applies exactly once.</summary>",
        "        public ReadConversion Conversion { get; }",
        "        /// <summary>Roster element index for RosterSlot; zero otherwise.</summary>",
        "        public uint AuxIndex { get; }",
        "        /// <summary>Optional custom-source argument; null for built-in families.</summary>",
        "        public string? CustomArg { get; }",
        "    }",
        "",
        "    /// <summary>Final typed batch result. A native adapter returns this same status/kind/payload shape; C# performs no second conversion.</summary>",
        "    internal readonly struct ReadBatchResult",
        "    {",
        "        private ReadBatchResult(ReadStatus status, ReadValueKind kind, ulong payload)",
        "        {",
        "            Status = status;",
        "            Kind = kind;",
        "            Payload = payload;",
        "        }",
        "",
        "        /// <summary>Per-request semantic outcome; failed results carry kind None and payload zero.</summary>",
        "        public ReadStatus Status { get; }",
        "        /// <summary>Final typed payload kind.</summary>",
        "        public ReadValueKind Kind { get; }",
        "        /// <summary>Raw payload bits: two's-complement I64, U64 bits, IEEE-754 F64 bits or Bool 0/1.</summary>",
        "        public ulong Payload { get; }",
        "        /// <summary>Creates a present signed 64-bit result.</summary>",
        "        public static ReadBatchResult PresentI64(long value) => new ReadBatchResult(ReadStatus.Present, ReadValueKind.I64, unchecked((ulong)value));",
        "        /// <summary>Creates a present unsigned 64-bit/handle result.</summary>",
        "        public static ReadBatchResult PresentU64(ulong value) => new ReadBatchResult(ReadStatus.Present, ReadValueKind.U64, value);",
        "        /// <summary>Creates a present binary64 result.</summary>",
        "        public static ReadBatchResult PresentF64(double value) => new ReadBatchResult(ReadStatus.Present, ReadValueKind.F64, unchecked((ulong)BitConverter.DoubleToInt64Bits(value)));",
        "        /// <summary>Creates a present boolean result.</summary>",
        "        public static ReadBatchResult PresentBool(bool value) => new ReadBatchResult(ReadStatus.Present, ReadValueKind.Bool, value ? 1UL : 0UL);",
        "        /// <summary>Creates a failed result with no payload.</summary>",
        "        public static ReadBatchResult FromStatus(ReadStatus status) => new ReadBatchResult(status, ReadValueKind.None, 0UL);",
        "        /// <summary>Decodes one final native wire result (ReadStatus, ReadValueKind, raw payload bits) fail-closed: unknown status becomes HostUnavailable and malformed Present payloads become InvalidArgument.</summary>",
        "        public static ReadBatchResult FromWire(int status, uint kind, ulong payload)",
        "        {",
        "            if (status < (int)ReadStatus.Present || status > (int)ReadStatus.HostUnavailable)",
        "                return FromStatus(ReadStatus.HostUnavailable);",
        "            ReadStatus readStatus = (ReadStatus)status;",
        "            if (readStatus != ReadStatus.Present) return FromStatus(readStatus);",
        "            switch ((ReadValueKind)kind)",
        "            {",
        "                case ReadValueKind.I64: return PresentI64(unchecked((long)payload));",
        "                case ReadValueKind.U64: return PresentU64(payload);",
        "                case ReadValueKind.F64: return new ReadBatchResult(ReadStatus.Present, ReadValueKind.F64, payload);",
        "                case ReadValueKind.Bool when payload <= 1UL: return new ReadBatchResult(ReadStatus.Present, ReadValueKind.Bool, payload);",
        "                default: return FromStatus(ReadStatus.InvalidArgument);",
        "            }",
        "        }",
        "",
        "        /// <summary>Adapts a final result to the internal typed slot decoder; malformed Present payloads become InvalidArgument.</summary>",
        "        internal ValueSlot AsValueSlot()",
        "        {",
        "            if (Status != ReadStatus.Present) return ValueSlot.FromStatus(Status);",
        "            switch (Kind)",
        "            {",
        "                case ReadValueKind.I64: return ValueSlot.PresentI64(unchecked((long)Payload));",
        "                case ReadValueKind.U64: return ValueSlot.PresentU64(Payload);",
        "                case ReadValueKind.F64: return ValueSlot.PresentF64(BitConverter.Int64BitsToDouble(unchecked((long)Payload)));",
        "                case ReadValueKind.Bool when Payload <= 1UL: return ValueSlot.PresentBool(Payload != 0UL);",
        "                default: return ValueSlot.FromStatus(ReadStatus.InvalidArgument);",
        "            }",
        "        }",
        "    }",
        "",
        "    /// <summary>Internal helpers shared by generated batch decoders.</summary>",
        "    internal static class ReadBatchReader",
        "    {",
        "        /// <summary>Fails a locally deferred/computed field inside the generated fallback path.</summary>",
        "        internal static T Fail<T>(ReadStatus status) => throw new ReadSlotException(status);",
        "    }",
        "",
        "    /// <summary>Handler shape for <see cref=\"FakeBatchReadModelPort\"/>; takes final results, not raw wire values.</summary>",
        "    internal delegate void ReadBatchHandler(ReadOnlySpan<ReadSlotRequest> requests, Span<ReadBatchResult> results);",
        "",
        "    /// <summary>Single live generic batch port: the SDK router implements this over the native ReadModel callback and installs it once; both canonical live handles and ReadModelBatch route through it. One call receives a contiguous request vector and writes final typed results in order; the Rust provider applies conversion exactly once.</summary>",
        "    internal interface IBatchReadModelPort",
        "    {",
        "        /// <summary>Reads every request synchronously into the same-index result; lengths must match. A resolved port writes every entry (failed entries use FromStatus).</summary>",
        "        void ReadBatch(ReadOnlySpan<ReadSlotRequest> requests, Span<ReadBatchResult> results);",
        "    }",
        "",
        "    /// <summary>Generated fake batch port for contract tests. With no handler (or after a partial handler) unset results are HostUnavailable, never fake Present values.</summary>",
        "    internal sealed class FakeBatchReadModelPort : IBatchReadModelPort",
        "    {",
        "        /// <summary>Optional scripted handler; receives the request slice and writes final results.</summary>",
        "        public ReadBatchHandler? OnReadBatch { get; set; }",
        "        /// <summary>Number of physical ReadBatch calls.</summary>",
        "        public int BatchCalls { get; private set; }",
        "        /// <summary>Request count of the most recent physical call.</summary>",
        "        public int LastRequestCount { get; private set; }",
        "        /// <summary>Total request count across physical calls.</summary>",
        "        public int TotalRequests { get; private set; }",
        "        /// <summary>Resets call counters without clearing the handler.</summary>",
        "        public void ResetCounters() { BatchCalls = 0; LastRequestCount = 0; TotalRequests = 0; }",
        "        /// <inheritdoc />",
        "        public void ReadBatch(ReadOnlySpan<ReadSlotRequest> requests, Span<ReadBatchResult> results)",
        "        {",
        "            if (results.Length != requests.Length) throw new ArgumentException(\"Batch result length must equal request length.\", nameof(results));",
        "            BatchCalls++;",
        "            LastRequestCount = requests.Length;",
        "            TotalRequests += requests.Length;",
        "            results.Fill(ReadBatchResult.FromStatus(ReadStatus.HostUnavailable));",
        "            OnReadBatch?.Invoke(requests, results);",
        "        }",
        "    }",
        "",
        "    /// <summary>Generator-owned numeric routes for every declared field, in declaration order. These are the S0 descriptor source for S1/S2 wire packing.</summary>",
        "    internal static class ReadModelBatchDescriptors",
        "    {",
        "        /// <summary>Maximum requests per physical batch call; the generated carrier chunks larger requests on the same synchronous path.</summary>",
        f"        internal const int MaxRequestsPerCall = {BATCH_MAX_REQUESTS_PER_CALL};",
        "",
    ]
    for model in full.models:
        lines.append(f"        /// <summary>Numeric routes for every field of {model.name} in stable field-id order.</summary>")
        lines.append(f"        internal static readonly ReadFieldRoute[] {model.name}Fields = new ReadFieldRoute[]")
        lines.append("        {")
        for field, route in _batch_routes(full, model):
            lines.append(
                f"            new ReadFieldRoute(ReadFieldCategory.{route['category']}, "
                f"ReadTargetField.{route['target_name']}, ReadSourceFamily.{route['family_name']}, "
                f"{route['field_id']}u, ReadConversion.{route['conversion_name']}),"
            )
        lines.append("        };")
        lines.append("")
    lines += [
        "    }",
        "",
        "    /// <summary>Generated batch request builders and final-result decoders shared by canonical live handles and ReadModelBatch. Legacy per-field filler paths are test-only and never used here.</summary>",
        "    internal static class ReadModelBatchFillers",
        "    {",
    ]
    for model_index, model in enumerate(full.models):
        canonical = canonical_type_name(model.name)
        record = record_type_name(model.name)
        handle_names = set(handle_field_names(model))
        routes = _batch_routes(full, model)
        provider_entries = [(field, route) for field, route in routes if route["category"] == "Provider"]
        stride = sum(field.array_len if _is_array(field) else 1 for field, _ in provider_entries)
        unavailable_args = _batch_unavailable_args(model)
        lines.append(f"        /// <summary>Provider-backed request count for one {canonical} target.</summary>")
        lines.append(f"        internal const int {canonical}RequestCount = {stride};")
        lines.append("")
        # Build requests for one or more targets.
        lines.append(f"        /// <summary>Builds the contiguous generic provider requests for {canonical} targets in input order.</summary>")
        lines.append(f"        internal static ReadSlotRequest[] Build{canonical}Requests(ReadOnlySpan<ReadTarget> targets)")
        lines.append("        {")
        if stride == 0:
            lines.append("            return Array.Empty<ReadSlotRequest>();")
            lines.append("        }")
        else:
            lines.append(f"            var requests = new ReadSlotRequest[targets.Length * {stride}];")
            lines.append("            var write = 0;")
            lines.append("            for (var targetIndex = 0; targetIndex < targets.Length; targetIndex++)")
            lines.append("            {")
            lines.append("                var target = targets[targetIndex];")
            for field, route in provider_entries:
                if _is_array(field):
                    lines += [
                        f"                for (uint slotIndex = 0u; slotIndex < {field.array_len}u; slotIndex++)",
                        "                {",
                        f"                    requests[write++] = ReadSlotRequest.Provider(target, ReadSourceFamily.{route['family_name']}, {route['field_id']}u, ReadConversion.{route['conversion_name']}, slotIndex);",
                        "                }",
                    ]
                elif field.source.kind == "custom":
                    lines.append(
                        f"                requests[write++] = ReadSlotRequest.Provider(target, ReadSourceFamily.{route['family_name']}, {route['field_id']}u, ReadConversion.{route['conversion_name']}, 0u, {_cs_string(field.source.arg)});"
                    )
                else:
                    lines.append(
                        f"                requests[write++] = ReadSlotRequest.Provider(target, ReadSourceFamily.{route['family_name']}, {route['field_id']}u, ReadConversion.{route['conversion_name']});"
                    )
            lines += [
                "            }",
                "            return requests;",
                "        }",
            ]
        lines.append("")
        # Public-ish carrier Read<Canonical>s.
        lines.append(f"        /// <summary>Reads point-in-time {record} values in input order using one logical batch (chunked only above MaxRequestsPerCall).</summary>")
        lines.append(f"        internal static {record}[] Read{canonical}s(IBatchReadModelPort? port, ReadOnlySpan<ReadTarget> targets)")
        lines.append("        {")
        lines.append("            var count = targets.Length;")
        lines.append(f"            if (count == 0) return Array.Empty<{record}>();")
        lines.append("            if (port is null)")
        lines.append("            {")
        lines.append(f"                var unavailable = new {record}[count];")
        lines.append("                for (var index = 0; index < count; index++)")
        lines.append("                {")
        lines.append(f"                    unavailable[index] = ReadModelRuntime.Unavailable{canonical}({unavailable_args});")
        lines.append("                }")
        lines.append("                return unavailable;")
        lines.append("            }")
        lines.append(f"            var requests = Build{canonical}Requests(targets);")
        lines.append("            var results = new ReadBatchResult[requests.Length];")
        lines.append("            Array.Fill(results, ReadBatchResult.FromStatus(ReadStatus.HostUnavailable));")
        lines.append("            for (var offset = 0; offset < requests.Length; offset += ReadModelBatchDescriptors.MaxRequestsPerCall)")
        lines.append("            {")
        lines.append("                var chunk = Math.Min(ReadModelBatchDescriptors.MaxRequestsPerCall, requests.Length - offset);")
        lines.append("                port.ReadBatch(requests.AsSpan(offset, chunk), results.AsSpan(offset, chunk));")
        lines.append("            }")
        lines.append(f"            var records = new {record}[count];")
        lines.append("            for (var index = 0; index < count; index++)")
        lines.append("            {")
        lines.append(f"                records[index] = Decode{canonical}(targets[index], results.AsSpan(index * {canonical}RequestCount, {canonical}RequestCount));")
        lines.append("            }")
        lines.append("            return records;")
        lines.append("        }")
        lines.append("")
        # Decoder.
        lines.append(f"        /// <summary>Decodes one {record} from its pre-sliced final typed results; required failures fall back and @optional failures keep their companion status.</summary>")
        lines.append(f"        internal static {record} Decode{canonical}(ReadTarget target, ReadOnlySpan<ReadBatchResult> results)")
        lines.append("        {")
        if stride > 0:
            lines.append("            var resultIndex = 0;")
        lines.append("            try")
        lines.append("            {")
        for field in model.fields:
            if field.type == "ReadStatus":
                continue
            if _is_array(field):
                length = field.array_len
                status_param = _array_status_param(field)
                p = field.param_name
                lines += [
                    f"                var {p} = new {field.type}[{length}];",
                    f"                var {status_param} = new ReadStatus[{length}];",
                    "                uint rosterReadLimit = passengerCount;",
                    "                if (slotCount < rosterReadLimit) rosterReadLimit = slotCount;",
                    f"                if (rosterReadLimit > {length}U) rosterReadLimit = {length}U;",
                    f"                for (uint rosterIndex = 0U; rosterIndex < {length}U; rosterIndex++)",
                    "                {",
                    "                    var rosterResult = results[resultIndex + (int)rosterIndex];",
                    f"                    {p}[rosterIndex] = default;",
                    "                    if (rosterIndex >= rosterReadLimit)",
                    "                    {",
                    f"                        {status_param}[rosterIndex] = ReadStatus.Missing;",
                    "                        continue;",
                    "                    }",
                    f"                    {status_param}[rosterIndex] = rosterResult.Status;",
                    "                    if (rosterResult.Status != ReadStatus.Present) continue;",
                    "                    try",
                    "                    {",
                    f"                        {p}[rosterIndex] = new {field.type}(ReadSlotReader.ReadU64(rosterResult.AsValueSlot()));",
                    f"                        {status_param}[rosterIndex] = ReadStatus.Present;",
                    "                    }",
                    "                    catch (ReadSlotException rosterFailure)",
                    "                    {",
                    f"                        {status_param}[rosterIndex] = rosterFailure.Status;",
                    "                    }",
                    "                }",
                    f"                resultIndex += {length};",
                ]
                continue
            route = _batch_route(field)
            if route["category"] == "Target":
                lines.append(f"                var {field.param_name} = {_cs_fallback_expr(field, handle_names)};")
                continue
            if route["category"] == "Provider":
                read_expr = _batch_decode_expr(field, full, f"results[resultIndex++].AsValueSlot()")
            else:
                read_expr = f"ReadBatchReader.Fail<{field.csharp_type}>(ReadStatus.Unsupported)"
            if field.optional:
                status_param = _optional_status_param(field)
                lines += [
                    f"                {field.csharp_type} {field.param_name} = default;",
                    f"                ReadStatus {status_param};",
                    "                try",
                    "                {",
                    f"                    {field.param_name} = {read_expr};",
                    f"                    {status_param} = ReadStatus.Present;",
                    "                }",
                    "                catch (ReadSlotException optionalFailure)",
                    "                {",
                    f"                    {field.param_name} = default;",
                    f"                    {status_param} = optionalFailure.Status;",
                    "                }",
                ]
            else:
                lines.append(f"                var {field.param_name} = {read_expr};")
        ctor_try: list[str] = []
        for member in _csharp_record_members(model):
            if member["optional_status"]:
                ctor_try.append(member["param_name"])
            elif member["field"].type == "ReadStatus":
                ctor_try.append("ReadStatus.Present")
            else:
                ctor_try.append(member["param_name"])
        lines.append(f"                return new {record}({', '.join(ctor_try)});")
        lines.append("            }")
        lines.append("            catch (ReadSlotException failure)")
        lines.append("            {")
        ctor_fail: list[str] = []
        for member in _csharp_record_members(model):
            if member["optional_status"]:
                ctor_fail.append("failure.Status")
            elif member.get("array_status"):
                ctor_fail.append(
                    f"ReadModelFillers.FilledStatuses({member['field'].array_len}, failure.Status)"
                )
            elif _is_array(member["field"]):
                ctor_fail.append(f"new {member['field'].type}[{member['field'].array_len}]")
            else:
                ctor_fail.append(_cs_fallback_expr(member["field"], handle_names))
        lines.append(f"                return new {record}({', '.join(ctor_fail)});")
        lines.append("            }")
        lines.append("        }")
        lines.append("")
    lines += [
        "    }",
        "",
        "    /// <summary>Single live batch-provider slot bound once by the SDK router; canonical live handles and ReadModelBatch both route here.</summary>",
        "    internal static class ReadModelBatchRuntime",
        "    {",
        "        private static IBatchReadModelPort? _batchPort;",
        "",
        "        /// <summary>Bound live batch port; null means generated canonical handle and ReadModelBatch calls return HostUnavailable records without calling anything.</summary>",
        "        internal static IBatchReadModelPort? BatchPort { get => _batchPort; set => _batchPort = value; }",
        "",
    ]
    for model in full.models:
        canonical = canonical_type_name(model.name)
        record = record_type_name(model.name)
        lines.append(f"        internal static {record}[] Read{canonical}s(ReadOnlySpan<ReadTarget> targets) => ReadModelBatchFillers.Read{canonical}s(_batchPort, targets);")
    lines += [
        "    }",
        "}",
        "",
        "namespace Oreo.Extensions.Bindings",
        "{",
        "    using Oreo.Extensions.Bindings.Generated;",
        "",
        "    /// <summary>Generated point-in-time batch snapshot API over the single live batch port (RFC 0002 R25/R26). Each method performs one logical generic batch call over the native ReadModel callback; records are frozen copies and preserve input order. When no provider is bound or an old host lacks the appended callback, records report HostUnavailable with handle identity preserved and no legacy callback is called.</summary>",
        "    public static class ReadModelBatch",
        "    {",
    ]
    for model in full.models:
        canonical = canonical_type_name(model.name)
        record = record_type_name(model.name)
        signature, target_expr = _batch_public_signature(model)
        lines += [
            f"        /// <summary>Reads point-in-time <see cref=\"{record}\"/> values in input order through one logical generic batch call. Empty input returns an empty array without a provider call; absent batch port yields HostUnavailable records.</summary>",
            f"        public static {record}[] Read{canonical}s({signature})",
            "        {",
            f"            if (" + signature.split()[-1] + ".Length == 0) return Array.Empty<" + record + ">();",
            f"            var targets = new ReadTarget[" + signature.split()[-1] + ".Length];",
            f"            for (var index = 0; index < targets.Length; index++)",
            "            {",
            f"                targets[index] = {target_expr};",
            "            }",
            f"            return ReadModelBatchRuntime.Read{canonical}s(targets);",
            "        }",
            "",
        ]
    lines += [
        "    }",
        "}",
        "",
    ]
    return _finish(lines)


def emit_descriptors(full: ReadModel, schema: dict) -> str:
    lines = [
        _header("ModelDescriptors"), "#nullable enable", "",
        "using System.Collections.Generic;", "using Oreo.Extensions.Bindings;", "",
        "namespace Oreo.Extensions.Bindings.Generated;", "",
        "/// <summary>Internal descriptor for one declared ReadModel model (generator/test scaffolding; not public SDK surface).</summary>",
        '/// <param name="Model">Stable model name.</param>',
        '/// <param name="Domain">ReadModel domain module that declares the model.</param>',
        '/// <param name="FieldCount">Number of declared fields.</param>',
        '/// <param name="Fields">Field descriptors in stable field-id order.</param>',
        "internal sealed record ModelDescriptor(string Model, string Domain, int FieldCount, IReadOnlyList<FieldDescriptor> Fields);",
        "",
        "/// <summary>Internal descriptor for one declared semantic field (generator/test scaffolding; not public SDK surface).</summary>",
        '/// <param name="Model">Stable model name.</param>',
        '/// <param name="Domain">ReadModel domain module that declares the field.</param>',
        '/// <param name="Field">C# property name of the field.</param>',
        '/// <param name="Id">Stable field id within the model.</param>',
        '/// <param name="Type">ReadModel type name (Rust primitive, value newtype or enum name).</param>',
        '/// <param name="CSharpType">Generated C# property type.</param>',
        '/// <param name="Source">Canonical @source descriptor including conversion semantics.</param>',
        '/// <param name="SourceKind">Closed source family (target/reader/type_field/weapon_field/warhead_field/projectile_field/anim_field/map_cell_field/art_presence/house_credits/constant/custom/deferred/computed).</param>',
        '/// <param name="SourceArg">Closed source argument (property id, field name, constant or custom source name).</param>',
        '/// <param name="Conversion">Conversion/narrowing semantics applied to the raw read slot.</param>',
        '/// <param name="SourceId">Stable custom source id when SourceKind is custom; otherwise 0.</param>',
        '/// <param name="Optional">True when the field declares @optional and carries a companion per-field ReadStatus; optional failures never fail the aggregate snapshot.</param>',
        '/// <param name="Doc">Semantic documentation of the field.</param>',
        "internal sealed record FieldDescriptor(string Model, string Domain, string Field, int Id, string Type, string CSharpType, string Source, string SourceKind, string SourceArg, string Conversion, uint SourceId, bool Optional, string Doc);",
        "",
        f"/// <summary>Internal generated descriptor tables for ReadModel {_xml(full.version)} (not public SDK surface).</summary>",
        "internal static class ReadModelDescriptors",
        "{",
        "    /// <summary>ReadModel contract version string.</summary>",
        f"    public const string ModelVersion = {_cs_string(full.version)};",
        "    /// <summary>Breaking-change major of the ReadModel contract.</summary>",
        f"    public const int ModelMajor = {full.major};",
        "    /// <summary>SHA-256 of the canonical normalized ReadModel schema.</summary>",
        f"    public const string SchemaHash = {_cs_string(schema['schema_hash'])};",
        "",
    ]
    for model in full.models:
        lines.append(f"    /// <summary>Descriptors for every field of <see cref=\"{model.name}\"/> in stable field-id order.</summary>")
        lines.append(f"    public static IReadOnlyList<FieldDescriptor> {model.name}FieldDescriptors {{ get; }} = new FieldDescriptor[]")
        lines.append("    {")
        for field in model.fields:
            lines.append(_descriptor_line(model, field))
        lines.append("    };")
        lines.append("")
    lines.append("    /// <summary>Every declared field across every model, in model declaration order then field-id order.</summary>")
    lines.append("    public static IReadOnlyList<FieldDescriptor> AllFields { get; } = new FieldDescriptor[]")
    lines.append("    {")
    for model in full.models:
        for field in model.fields:
            lines.append(_descriptor_line(model, field))
    lines.append("    };")
    lines.append("")
    lines.append("    /// <summary>Every declared model in ReadModel declaration order.</summary>")
    lines.append("    public static IReadOnlyList<ModelDescriptor> Models { get; } = new ModelDescriptor[]")
    lines.append("    {")
    for model in full.models:
        lines.append(
            f"        new ModelDescriptor({_cs_string(model.name)}, {_cs_string(model.domain)}, "
            f"{len(model.fields)}, {model.name}FieldDescriptors),"
        )
    lines.append("    };")
    lines.append("}")
    lines.append("")
    return _finish(lines)


def emit_contract_stubs(full: ReadModel, schema: dict, operations: OperationModel | None = None,
                        operation_schema: dict | None = None) -> str:
    total_fields = sum(len(m.fields) for m in full.models)
    lines = [
        _header("ReadModelContractStubs"), "#nullable enable", "",
        "using System;", "using System.Collections.Generic;", "using Oreo.Extensions.Bindings;",
        "using Oreo.Extensions.Bindings.Events;", "using Oreo.Extensions.Bindings.Operations;", "",
        "namespace Oreo.Extensions.Bindings.Generated;", "",
        "/// <summary>Internal generated ReadModel contract constants and self-check (generator/test scaffolding; not public SDK surface).</summary>",
        "internal static class ReadModelContract",
        "{",
        "    /// <summary>ReadModel contract version string.</summary>",
        "    public const string ModelVersion = ReadModelDescriptors.ModelVersion;",
        "    /// <summary>Breaking-change major of the ReadModel contract.</summary>",
        "    public const int ModelMajor = ReadModelDescriptors.ModelMajor;",
        "    /// <summary>SHA-256 of the canonical normalized ReadModel schema.</summary>",
        "    public const string SchemaHash = ReadModelDescriptors.SchemaHash;",
        "    /// <summary>Number of declared models.</summary>",
        f"    public const int ModelCount = {len(full.models)};",
        "    /// <summary>Total number of declared fields across all models.</summary>",
        f"    public const int FieldCount = {total_fields};",
        "",
        "    /// <summary>Returns the descriptor for a model name, or null when the model is unknown.</summary>",
        "    public static ModelDescriptor? FindModel(string model)",
        "    {",
        "        for (var index = 0; index < ReadModelDescriptors.Models.Count; index++)",
        "        {",
        "            var descriptor = ReadModelDescriptors.Models[index];",
        "            if (string.Equals(descriptor.Model, model, StringComparison.Ordinal))",
        "            {",
        "                return descriptor;",
        "            }",
        "        }",
        "        return null;",
        "    }",
        "",
        "    /// <summary>Verifies that generated descriptor tables and fake-host field coverage match the schema counts and field ids.</summary>",
        "    public static void Verify()",
        "    {",
        "        if (ReadModelDescriptors.Models.Count != ModelCount)",
        "        {",
        "            throw new InvalidOperationException($\"ReadModel model count mismatch: descriptors={ReadModelDescriptors.Models.Count}, schema={ModelCount}.\");",
        "        }",
        "        if (ReadModelDescriptors.AllFields.Count != FieldCount)",
        "        {",
        "            throw new InvalidOperationException($\"ReadModel field count mismatch: descriptors={ReadModelDescriptors.AllFields.Count}, schema={FieldCount}.\");",
        "        }",
    ]
    for model in full.models:
        record = record_type_name(model.name)
        lines += [
            f"        if (ReadModelDescriptors.{model.name}FieldDescriptors.Count != {record}Fields.FieldCount)",
            "        {",
            f"            throw new InvalidOperationException(\"ReadModel field count mismatch for {model.name}.\");",
            "        }",
            f"        if (Fake{record}Host.FieldCount != {record}Fields.FieldCount)",
            "        {",
            f"            throw new InvalidOperationException(\"ReadModel fake-host field count mismatch for {model.name}.\");",
            "        }",
            f"        VerifyModel({_cs_string(model.name)}, ReadModelDescriptors.{model.name}FieldDescriptors, {record}Fields.FieldCount);",
        ]
    lines += [
        "    }",
        "",
        "    private static void VerifyModel(string model, IReadOnlyList<FieldDescriptor> fields, int expectedFieldCount)",
        "    {",
        "        if (fields.Count != expectedFieldCount)",
        "        {",
        "            throw new InvalidOperationException($\"{model}: descriptor count {fields.Count} does not match generated field count {expectedFieldCount}.\");",
        "        }",
        "        for (var index = 0; index < fields.Count; index++)",
        "        {",
        "            var field = fields[index];",
        "            if (!string.Equals(field.Model, model, StringComparison.Ordinal))",
        "            {",
        "                throw new InvalidOperationException($\"{model}: descriptor {index} names model {field.Model}.\");",
        "            }",
        "            if (field.Id != index)",
        "            {",
        "                throw new InvalidOperationException($\"{model}: field {field.Field} has id {field.Id}; expected contiguous id {index}.\");",
        "            }",
        "        }",
        "    }",
        "}",
        "",
    ]
    for model in full.models:
        record = record_type_name(model.name)
        canonical = canonical_type_name(model.name)
        lines += [
            f"/// <summary>Internal generated in-memory fake host for <see cref=\"{record}\"/> (the point-in-time DTO for <see cref=\"{canonical}\"/>). One typed slot per declared field; for contract tests only, never for production reads and not public SDK surface.</summary>",
            f"internal sealed class Fake{record}Host",
            "{",
            "    /// <summary>Stable model name.</summary>",
            f"    public const string ModelName = {_cs_string(model.name)};",
            "",
            "    /// <summary>Number of generated field slots.</summary>",
            f"    public const int FieldCount = {record}Fields.FieldCount;",
            "",
            f"    private readonly object?[] _values = new object?[{record}Fields.FieldCount];",
            "",
        ]
        for field in model.fields:
            lines += [
                f"    /// <summary>{_xml(field.doc)}</summary>",
                f"    public {field.csharp_type} {field.cs_name}",
                "    {",
                f"        get => Get<{field.csharp_type}>({record}Fields.{field.cs_name});",
                f"        set => Set({record}Fields.{field.cs_name}, value);",
                "    }",
                "",
            ]
        optional_fields = [field for field in model.fields if field.optional]
        for field in optional_fields:
            lines += [
                f"    /// <summary>{_xml(_optional_status_doc(field))}</summary>",
                f"    public ReadStatus {_optional_status_cs_name(field)} {{ get; set; }} = ReadStatus.Present;",
                "",
            ]
        array_fields = [field for field in model.fields if _is_array(field)]
        for field in array_fields:
            lines += [
                f"    /// <summary>{_xml(_array_status_doc(field))}</summary>",
                f"    public IReadOnlyList<ReadStatus> {_array_status_cs_name(field)} {{ get; set; }} = Array.Empty<ReadStatus>();",
                "",
            ]
        if optional_fields or array_fields:
            lines += [
                "    /// <summary>Clears every declared field slot and restores every companion status (optional scalar or bounded-list per-slot) to its empty default.</summary>",
                "    public void Reset()",
                "    {",
                "        Array.Clear(_values, 0, _values.Length);",
            ]
            for field in optional_fields:
                lines.append(f"        {_optional_status_cs_name(field)} = ReadStatus.Present;")
            for field in array_fields:
                lines.append(f"        {_array_status_cs_name(field)} = Array.Empty<ReadStatus>();")
            lines += ["    }", ""]
        else:
            lines += [
                "    /// <summary>Clears every field slot, restoring default values (including ReadStatus.Present for the status field).</summary>",
                "    public void Reset() => Array.Clear(_values, 0, _values.Length);",
                "",
            ]
        lines += [
            "    /// <summary>True when the field slot with this id has been explicitly assigned since the last Reset.</summary>",
            "    public bool IsSet(int fieldId) => fieldId >= 0 && fieldId < _values.Length && _values[fieldId] is not null;",
            "",
            "    /// <summary>Builds the point-in-time record from every field slot in stable field-id order, followed by optional companion statuses and the aggregate status.</summary>",
            f"    public {record} Build() => new {record}(",
        ]
        members = _csharp_record_members(model)
        for index, member in enumerate(members):
            suffix = "," if index + 1 < len(members) else ");"
            lines.append(f"        {member['cs_name']}{suffix}")
        lines += [
            "",
            "    private T Get<T>(int fieldId) => _values[fieldId] is T value ? value : default!;",
            "",
            "    private void Set<T>(int fieldId, T value) => _values[fieldId] = value;",
            "}",
            "",
        ]
    if operations is not None and operation_schema is not None:
        lines += emit_operation_contract_sections(operations, operation_schema)
    return _finish(lines)


# ---------------------------------------------------------------------------
# Operation/EventModel schema and C# emission
# ---------------------------------------------------------------------------


def _op_enum_dict(en: EnumDef) -> dict:
    return {
        "name": en.name,
        "rust_repr": en.rust_repr,
        "csharp_underlying": en.csharp_underlying,
        "doc": en.doc,
        "values": [{"name": v.name, "value": v.value, "doc": v.doc} for v in en.values],
    }


def build_operation_schema(full: OperationModel) -> dict:
    """Builds the Operation/EventModel machine schema; hash covers the canonical body."""
    operations: list[dict] = []
    for o in full.operations:
        operations.append({
            "id": o.id,
            "name": o.name,
            "class": o.cls,
            "target": o.target,
            "target_type": o.target_type,
            "schema_version": o.schema_version,
            "receipt": o.receipt,
            "authority": o.authority,
            "capability": o.capability,
            "synchronous": o.synchronous,
            "returns": None if o.returns_type is None else {"type": o.returns_type, "csharp_type": o.returns_csharp_type, "doc": o.returns_doc},
            "doc": o.doc,
            "params": [
                {
                    "name": p.name, "field": p.cs_name, "type": p.type, "csharp_type": p.csharp_type,
                    "range": p.range, "required": p.required, "default": p.default, "doc": p.doc,
                }
                for p in o.params
            ],
            "request_type": o.request_type,
            "receipt_type": "" if o.synchronous else o.receipt_type,
            "result_type": o.result_type,
            "host_interface": o.host_interface,
            "host_method": o.host_method,
            "proxy": f"{o.proxy_class}.{o.proxy_method}",
            "module": o.module,
            "mechanism": None if o.mechanism is None else {
                "type": "DirectHostAction",
                "raw_action_id": o.mechanism.raw_action,
                "target": {"operand": o.mechanism.target_operand, "encoding": o.mechanism.target_encoding},
                "value": {"operand": o.mechanism.value_operand, "encoding": o.mechanism.value_encoding},
            },
        })
    hooks: list[dict] = []
    for h in full.hooks:
        hooks.append({
            "id": h.id,
            "name": h.name,
            "kind": h.kind,
            "category": h.category,
            "doc": h.doc,
            "payload_type": h.payload_type,
            "result_type": h.result_type or "",
            "callback_type": h.callback_type,
            "dispatch": h.dispatch,
            "wire_struct": h.wire,
            "legacy_call": h.legacy_call,
            "object_relay": h.object_relay,
            "payload": [
                {"name": f.name, "field": f.cs_name, "type": f.type, "csharp_type": f.csharp_type, "doc": f.doc}
                for f in h.payload_fields
            ],
            "wire_fields": [
                {
                    "name": f.name, "field": f.cs_name, "wire_type": f.raw_type,
                    "offset": f.raw_offset, "csharp_type": f.csharp_type, "conversion": f.conversion,
                }
                for f in h.wire_fields
            ],
            "result": None if h.result_fields is None else [
                {"name": f.name, "field": f.cs_name, "type": f.type, "csharp_type": f.csharp_type, "doc": f.doc}
                for f in h.result_fields
            ],
        })
    types: list[dict] = []
    for nt in full.newtypes:
        types.append({"name": nt.name, "kind": "value", "rust_type": nt.rust_type, "csharp_type": nt.csharp_type, "doc": nt.doc})
    for en in full.enums:
        types.append({"name": en.name, "kind": "enum", "rust_type": en.rust_repr, "csharp_type": en.csharp_underlying, "doc": en.doc})
    body = {
        "schema": "oreo.operation-model.v1",
        "version": full.version,
        "major": full.major,
        "ids": {name: full.ids[name] for name in sorted(full.ids)},
        "types": types,
        "enums": [_op_enum_dict(en) for en in full.enums],
        "operations": operations,
        "hooks": hooks,
        "docs": {
            "coverage_table": OP_DOCS_RELPATH,
            "binding_project": BINDINGS_RELDIR,
            "source": SOURCE_RELDIR + "/" + OPERATION_MODEL_MODULE,
            "generator": GENERATOR_RELPATH,
            "operation_count": len(operations),
            "hook_count": len(hooks),
            "local_action_count": sum(1 for o in full.operations if o.cls == "LocalDeferredAction"),
            "replicated_command_count": sum(1 for o in full.operations if o.cls == "ReplicatedPlayerCommand"),
            "read_query_count": sum(1 for o in full.operations if o.cls == "ReadQuery"),
        },
    }
    schema_hash = hashlib.sha256(canonical_json(body).encode("utf-8")).hexdigest()
    schema: dict = {
        "schema": body["schema"],
        "version": body["version"],
        "major": body["major"],
        "schema_hash": schema_hash,
    }
    for key in ("ids", "types", "enums", "operations", "hooks", "docs"):
        schema[key] = body[key]
    return schema


def _emit_enum_lines(en: EnumDef, indent: str = "") -> list[str]:
    lines = [
        f"{indent}/// <summary>{_xml(en.doc)}</summary>",
        f"{indent}public enum {en.name} : {en.csharp_underlying}",
        f"{indent}{{",
    ]
    for index, value in enumerate(en.values):
        comma = "," if index + 1 < len(en.values) else ""
        lines.append(f"{indent}    /// <summary>{_xml(value.doc)}</summary>")
        lines.append(f"{indent}    {value.name} = {value.value}{comma}")
    lines += [f"{indent}}}", ""]
    return lines


def _emit_newtype_lines(nt: Newtype, indent: str = "") -> list[str]:
    return [
        f"{indent}/// <summary>{_xml(nt.doc)}</summary>",
        f"{indent}public readonly struct {nt.name} : IEquatable<{nt.name}>",
        f"{indent}{{",
        f"{indent}    /// <summary>Raw underlying value; interpret it only through the model semantics.</summary>",
        f"{indent}    public {nt.csharp_type} Value {{ get; }}",
        "",
        f"{indent}    /// <summary>Wraps a raw underlying value as a {nt.name}.</summary>",
        f"{indent}    public {nt.name}({nt.csharp_type} value)",
        f"{indent}    {{",
        f"{indent}        Value = value;",
        f"{indent}    }}",
        "",
        f"{indent}    /// <summary>Returns true when both values are equal.</summary>",
        f"{indent}    public bool Equals({nt.name} other) => Value == other.Value;",
        "",
        f"{indent}    /// <inheritdoc />",
        f"{indent}    public override bool Equals(object? obj) => obj is {nt.name} other && Equals(other);",
        "",
        f"{indent}    /// <inheritdoc />",
        f"{indent}    public override int GetHashCode() => Value.GetHashCode();",
        "",
        f"{indent}    /// <inheritdoc />",
        f"{indent}    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);",
        "",
        f"{indent}    /// <summary>Returns true when both values are equal.</summary>",
        f"{indent}    public static bool operator ==({nt.name} left, {nt.name} right) => left.Equals(right);",
        "",
        f"{indent}    /// <summary>Returns true when both values differ.</summary>",
        f"{indent}    public static bool operator !=({nt.name} left, {nt.name} right) => !left.Equals(right);",
        f"{indent}}}",
        "",
    ]


def emit_operation_common(full: OperationModel, schema: dict) -> str:
    lines = [
        _header("operation_model/common"), "#nullable enable", "",
        "using System;", "using System.Collections.Generic;", "using System.ComponentModel;", "",
        "namespace Oreo.Extensions.Bindings.Operations;", "",
        "// Shared Operation/EventModel vocabulary and value types. Generated; do not edit.",
        "",
    ]
    for nt in full.newtypes:
        lines += _emit_newtype_lines(nt)
    for en in full.enums:
        if en.name in SHARED_SEMANTIC_ENUM_NAMES:
            continue
        lines += _emit_enum_lines(en)
    lines += [
        "/// <summary>Descriptor for one operation parameter, including the implicit target parameter when the operation has one.</summary>",
        '/// <param name="Name">Parameter name as declared in the OperationModel.</param>',
        '/// <param name="Type">ReadModel type name (Rust primitive, value newtype or enum name).</param>',
        '/// <param name="CSharpType">Generated C# parameter type.</param>',
        '/// <param name="Range">Declared guard: `any`, `nonzero`, or inclusive `min..=max`.</param>',
        '/// <param name="Required">True when the parameter must be supplied by the caller.</param>',
        '/// <param name="Default">C# default literal text for optional parameters; null when required.</param>',
        '/// <param name="Doc">Semantic documentation of the parameter.</param>',
        "internal sealed record ParamDescriptor(string Name, string Type, string CSharpType, string Range, bool Required, string? Default, string Doc);",
        "",
        "/// <summary>Descriptor for one declared operation. Execution class and receipt semantics are part of the schema (RFC 0002 R14/R17).</summary>",
        '/// <param name="Id">Stable operation id within its class range.</param>',
        '/// <param name="Name">Stable operation name.</param>',
        '/// <param name="Class">Execution/network class; LocalDeferredAction is never synchronized across peers by this declaration.</param>',
        '/// <param name="Target">Semantic target kind.</param>',
        '/// <param name="Authority">Authority/ownership boundary.</param>',
        '/// <param name="SchemaVersion">Operation request schema version.</param>',
        '/// <param name="Receipt">Receipt semantics: QueuedOnly, AcceptedTentative or Synchronous.</param>',
        '/// <param name="Capability">Capability/admission token checked by the handwritten host.</param>',
        '/// <param name="Synchronous">True only for ReadQuery; the call returns a typed result and no receipt.</param>',
        '/// <param name="RequestType">Generated C# request record name.</param>',
        '/// <param name="ReceiptType">Generated C# receipt record name; empty for synchronous ReadQuery operations.</param>',
        '/// <param name="ResultType">Generated C# result record name (synchronous query value, or later execution outcome for queued operations).</param>',
        '/// <param name="HostInterface">Handwritten host boundary interface.</param>',
        '/// <param name="Method">Generated typed proxy method.</param>',
        '/// <param name="Params">Typed parameter descriptors in request-constructor order.</param>',
        '/// <param name="Doc">Operation documentation.</param>',
        "internal sealed record OperationDescriptor(uint Id, string Name, ExecutionClass Class, TargetKind Target, AuthorityKind Authority, uint SchemaVersion, ReceiptSemantics Receipt, string Capability, bool Synchronous, string RequestType, string ReceiptType, string ResultType, string HostInterface, string Method, IReadOnlyList<ParamDescriptor> Params, string Doc);",
        "",
        "/// <summary>Generated mechanical argument guards. Handwritten hosts still own authorization, capacity and deep validation.</summary>",
        "internal static class OperationGuards",
        "{",
        "    /// <summary>Throws ArgumentOutOfRangeException when a required handle value is zero.</summary>",
        "    public static void RequireNonZero(ulong value, string paramName)",
        "    {",
        "        if (value == 0UL)",
        "        {",
        "            throw new ArgumentOutOfRangeException(paramName, value, \"A zero handle or reference is not valid for this parameter.\");",
        "        }",
        "    }",
        "",
        "    /// <summary>Throws ArgumentOutOfRangeException when a signed integer value is outside the inclusive range.</summary>",
        "    public static void RequireRange(long value, long min, long max, string paramName)",
        "    {",
        "        if (value < min || value > max)",
        "        {",
        "            throw new ArgumentOutOfRangeException(paramName, value, $\"Value must be in the inclusive range {min}..={max}.\");",
        "        }",
        "    }",
        "",
        "    /// <summary>Throws ArgumentOutOfRangeException when an unsigned 64-bit value is outside the inclusive range.</summary>",
        "    public static void RequireRange(ulong value, ulong min, ulong max, string paramName)",
        "    {",
        "        if (value < min || value > max)",
        "        {",
        "            throw new ArgumentOutOfRangeException(paramName, value, $\"Value must be in the inclusive range {min}..={max}.\");",
        "        }",
        "    }",
        "",
        "    /// <summary>Returns true when an enum value is a defined member inside the optional assignable numeric range.</summary>",
        "    public static bool IsAssignableEnum<TEnum>(TEnum value, long? min, long? max) where TEnum : struct, Enum",
        "    {",
        "        if (!Enum.IsDefined(value)) return false;",
        "        long numeric = Convert.ToInt64(value);",
        "        return (!min.HasValue || numeric >= min.Value) && (!max.HasValue || numeric <= max.Value);",
        "    }",
        "",
        "    /// <summary>Throws ArgumentOutOfRangeException when an enum-backed parameter is undefined, None or outside its declared assignable numeric range.</summary>",
        "    public static void RequireAssignableEnum<TEnum>(TEnum value, long? min, long? max, string paramName) where TEnum : struct, Enum",
        "    {",
        "        if (!IsAssignableEnum(value, min, max))",
        "        {",
        "            throw new ArgumentOutOfRangeException(paramName, value, \"Value must be a defined, assignable member of the semantic enum.\");",
        "        }",
        "    }",
        "}",
        "",
    ]
    direct_ops = [o for o in full.operations if o.is_direct_host_action]
    if direct_ops:
        # One generic transport vocabulary shared by every DirectHostAction
        # operation. Generated typed proxies encode their declared operands and
        # map this generic receipt to their own queued-only op receipt. The SDK
        # supplies exactly one implementation over the existing Host.Action
        # callback; it contains no operation names or raw action ids.
        lines += [
            "/// <summary>Engine-neutral invocation envelope for the generic direct Host.Action transport. The raw action id and encoded operands were produced by a generated typed proxy from OperationModel mechanism metadata; callers normally use that proxy rather than construct this directly.</summary>",
            "/// <param name=\"RawActionId\">Frozen raw engine action id bound by the operation declaration.</param>",
            "/// <param name=\"Target\">Encoded raw target operand (the implicit typed target).</param>",
            "/// <param name=\"Value\">Encoded raw value operand (the typed operation parameter).</param>",
            "public sealed record DirectHostActionInvocation(uint RawActionId, ulong Target, long Value);",
            "",
            "/// <summary>Generic queued-only receipt returned by the one direct-action transport. Accepted means the enqueue gate accepted the request for the next safe-point drain; it never proves execution.</summary>",
            "/// <param name=\"Sequence\">Accepted enqueue receipt value reported by the host; 0 on refusal.</param>",
            "/// <param name=\"Kind\">Accepted or Refused; the generic transport never returns Executed.</param>",
            "/// <param name=\"Status\">Typed enqueue outcome.</param>",
            "/// <param name=\"Detail\">Human-readable outcome.</param>",
            "public sealed record DirectHostActionReceipt(ulong Sequence, ReceiptKind Kind, OperationStatus Status, string Detail)",
            "{",
            "    /// <summary>True: this transport receipt is queued-only and never proof of execution.</summary>",
            "    public const bool IsQueuedOnly = true;",
            "",
            "    /// <summary>Creates an Accepted queued-only transport receipt for the raw host receipt value.</summary>",
            "    public static DirectHostActionReceipt Accepted(ulong sequence) => new(sequence, ReceiptKind.Accepted, OperationStatus.Ok, \"Queued for the next safe-point drain; not yet executed.\");",
            "",
            "    /// <summary>Creates a typed refusal receipt; nothing was queued.</summary>",
            "    public static DirectHostActionReceipt Refused(OperationStatus status, string detail) => new(0UL, ReceiptKind.Refused, status, detail);",
            "}",
            "",
            "/// <summary>The single generic direct-action host boundary. A generated typed proxy validates its public arguments, encodes them using generated codecs and calls this one method; the SDK implements it once over the existing Host.Action callback.</summary>",
            "/// <remarks>Low-level generated runtime/host plumbing (RFC 0002 R27/G13), hidden from normal IntelliSense; mod code uses the generated operations on the primary <c>Oreo.Extensions</c> handles.</remarks>",
            "[EditorBrowsable(EditorBrowsableState.Never)]",
            "public interface IDirectHostActionHost",
            "{",
            "    /// <summary>Enqueues one already-encoded direct action invocation and returns its generic queued-only receipt.</summary>",
            "    DirectHostActionReceipt Enqueue(DirectHostActionInvocation invocation);",
            "}",
            "",
            "/// <summary>Reusable mechanical codecs for Declared DirectHostAction operand encodings. They only encode typed model values; target existence, capacity and gameplay validation remain in the engine host.</summary>",
            "internal static class DirectHostActionCodec",
            "{",
            "    /// <summary>Encodes an ObjectId target as the raw object-handle target operand without rewriting it.</summary>",
            "    public static ulong ObjectHandle(ObjectId target) => target.Value;",
            "",
            "    /// <summary>Widens a declared u8 value to the signed raw value word; values are already range-guarded by the generated proxy.</summary>",
            "    public static long Unsigned8(byte value) => value;",
            "",
            "    /// <summary>Preserves the unsigned 64-bit packed house-reference bits in the raw signed value word; the engine validates the reference tag and live house.</summary>",
            "    public static long HouseReference(HouseId owner) => unchecked((long)owner.Value);",
            "}",
            "",
        ]
    return _finish(lines)


_OP_GROUP_META = {
    "LocalDeferredAction": {
        "file": "actions", "ids_class": "LocalActionIds", "desc_class": "LocalActionDescriptors",
        "host_interface": "ILocalActionHost", "proxy_class": "LocalActionProxy",
        "count_const": "LocalActionCount", "title": "local deferred 1C action",
    },
    "ReplicatedPlayerCommand": {
        "file": "commands", "ids_class": "ReplicatedCommandIds", "desc_class": "ReplicatedCommandDescriptors",
        "host_interface": "IReplicatedCommandHost", "proxy_class": "ReplicatedCommandProxy",
        "count_const": "ReplicatedCommandCount", "title": "replicated player command",
    },
    "ReadQuery": {
        "file": "queries", "ids_class": "ReadQueryIds", "desc_class": "ReadQueryDescriptors",
        "host_interface": "IReadQueryHost", "proxy_class": "ReadQueryProxy",
        "count_const": "ReadQueryCount", "title": "semantic read query",
    },
}


def _op_param_rows(o: Operation) -> list[tuple[str, str, str, str, bool, str | None, str]]:
    rows: list[tuple[str, str, str, str, bool, str | None, str]] = []
    if o.target_type is not None:
        rows.append(("target", o.target_type, o.target_type, "nonzero", True, None, TARGET_PARAM_DOCS[o.target]))
    for p in o.params:
        rows.append((p.name, p.type, p.csharp_type, p.range, p.required, p.default, p.doc))
    return rows


def _op_guard_lines(o: Operation, full: OperationModel, indent: str) -> list[str]:
    lines: list[str] = []
    enum_names = {en.name for en in full.enums}
    if o.target_type is not None:
        lines.append(f"{indent}OperationGuards.RequireNonZero(target.Value, nameof(target));")
    for p in o.params:
        arg = p.param_name
        if p.type in enum_names:
            # RFC 0002 R28/G14: enum-backed parameters are validated as
            # defined/assignable semantic values; a cast can never smuggle a
            # raw/None/out-of-range integer into the wire codec.
            if "..=" in p.range:
                low, high = p.range.split("..=")
                lines.append(f"{indent}OperationGuards.RequireAssignableEnum({arg}, {low}L, {high}L, nameof({arg}));")
            elif p.range == "nonzero":
                lines.append(f"{indent}OperationGuards.RequireAssignableEnum({arg}, null, null, nameof({arg}));")
                lines.append(f"{indent}OperationGuards.RequireNonZero((long){arg}, nameof({arg}));")
            else:
                lines.append(f"{indent}OperationGuards.RequireAssignableEnum({arg}, null, null, nameof({arg}));")
            continue
        if p.range == "nonzero":
            if p.type in INT_BOUNDS:
                lines.append(f"{indent}OperationGuards.RequireNonZero((ulong){arg}, nameof({arg}));")
            else:
                lines.append(f"{indent}OperationGuards.RequireNonZero({arg}.Value, nameof({arg}));")
        elif "..=" in p.range:
            low, high = p.range.split("..=")
            if p.type == "u64":
                lines.append(f"{indent}OperationGuards.RequireRange((ulong){arg}, {low}UL, {high}UL, nameof({arg}));")
            else:
                lines.append(f"{indent}OperationGuards.RequireRange((long){arg}, {low}L, {high}L, nameof({arg}));")
    return lines


def _op_proxy_params(o: Operation) -> list[str]:
    parts = [f"{o.host_interface} host"]
    if o.target_type is not None:
        parts.append(f"{o.target_type} target")
    for p in o.params:
        piece = f"{p.csharp_type} {p.param_name}"
        if p.default is not None:
            piece += f" = {p.default}"
        parts.append(piece)
    return parts


def _op_descriptor_line(o: Operation) -> str:
    receipt_type = "" if o.synchronous else o.receipt_type
    return (
        "        new OperationDescriptor("
        f"{o.id}u, {_cs_string(o.name)}, ExecutionClass.{o.cls}, TargetKind.{o.target}, AuthorityKind.{o.authority}, "
        f"{o.schema_version}u, ReceiptSemantics.{o.receipt}, {_cs_string(o.capability)}, "
        f"{'true' if o.synchronous else 'false'}, {_cs_string(o.request_type)}, {_cs_string(receipt_type)}, "
        f"{_cs_string(o.result_type)}, {_cs_string(o.host_interface)}, {_cs_string(o.proxy_class + '.' + o.proxy_method)}, "
        f"{o.params_type}.All, {_cs_string(o.doc)}),"
    )


def _op_receipt_semantics_text(o: Operation) -> str:
    if o.cls == "LocalDeferredAction":
        return (
            "Queued-only: Accepted means the request was accepted at the enqueue gate for the next safe-point drain and is NOT executed. "
            "The call never returns Executed; Refused is a typed rejection. Observe authoritative state through ReadModel snapshots in a later callback."
        )
    if o.cls == "ReplicatedPlayerCommand":
        return (
            "Accepted is tentative and NOT proof of execution: the intent is queued for the engine-owned command path. "
            "Executed or Refused are reported later by the authoritative path; never infer success from an Accepted receipt."
        )
    return "Synchronous and side-effect free: the call returns a typed result with OperationStatus; no receipt and no deferred execution."


def emit_operation_group(cls: str, ops: list[Operation], full: OperationModel, schema: dict) -> str:
    meta = _OP_GROUP_META[cls]
    lines = [
        _header(f"operation_model/{meta['file']}"), "#nullable enable", "",
        "using System;", "using System.Collections.Generic;", "using System.ComponentModel;", "using Oreo.Extensions.Bindings;", "",
        "namespace Oreo.Extensions.Bindings.Operations;", "",
    ]
    # Stable ids.
    lines += [
        f"/// <summary>Stable ids for {cls} operations (append-only within OperationModel major {full.major}). Numeric values reuse the frozen bootstrap ABI ids where the seed is a migration of an existing verb.</summary>",
        f"internal static class {meta['ids_class']}",
        "{",
    ]
    for o in ops:
        lines.append(f"    /// <summary>{_xml(o.name)} ({cls}, op id {o.id}).</summary>")
        lines.append(f"    public const uint {o.name} = {o.id}u;")
    lines += ["}", ""]
    # Per-operation params descriptors, request/receipt/result records.
    for o in ops:
        rows = _op_param_rows(o)
        lines += [
            f"/// <summary>Typed parameter descriptors for <see cref=\"{o.proxy_class}.{o.proxy_method}\"/> (op id {o.id}); the implicit target comes first when the operation has one.</summary>",
            f"internal static class {o.params_type}",
            "{",
            "    /// <summary>Every parameter in request-constructor order.</summary>",
            "    public static IReadOnlyList<ParamDescriptor> All { get; } = new ParamDescriptor[]",
            "    {",
        ]
        for name, rtype, ctype, rng, required, default, doc in rows:
            default_expr = "null" if default is None else _cs_string(default)
            lines.append(
                f"        new ParamDescriptor({_cs_string(name)}, {_cs_string(rtype)}, {_cs_string(ctype)}, {_cs_string(rng)}, "
                f"{'true' if required else 'false'}, {default_expr}, {_cs_string(doc)}),"
            )
        lines += ["    };", "}", ""]
        ctor_parts: list[str] = []
        if o.target_type is not None:
            ctor_parts.append(f"{o.target_type} Target")
        ctor_parts += [f"{p.csharp_type} {p.cs_name}" for p in o.params]
        ctor_decl = ", ".join(ctor_parts)
        lines += [
            f"/// <summary>Typed request for <see cref=\"{o.proxy_class}.{o.proxy_method}\"/> (op id {o.id}, {cls}, target {o.target}, schema {o.schema_version}). {_xml(_op_receipt_semantics_text(o))}</summary>",
            f"public sealed record {o.request_type}({ctor_decl});",
            "",
        ]
        if cls == "LocalDeferredAction":
            lines += [
                f"/// <summary>Queued-only receipt for <see cref=\"{o.proxy_class}.{o.proxy_method}\"/> (op id {o.id}). Accepted means enqueued at the enqueue gate for the next safe-point drain, never executed synchronously; Refused carries a typed failure. The call never returns Executed.</summary>",
                f"public sealed record {o.receipt_type}(ulong Sequence, ReceiptKind Kind, OperationStatus Status, string Detail)",
                "{",
                "    /// <summary>True: this receipt type is queued-only and is never proof of execution.</summary>",
                "    public const bool IsQueuedOnly = true;",
                "",
                "    /// <summary>Creates an Accepted queued-only receipt for the given enqueue sequence.</summary>",
                f"    public static {o.receipt_type} Accepted(ulong sequence) => new(sequence, ReceiptKind.Accepted, OperationStatus.Ok, \"Queued for the next safe-point drain; not yet executed.\");",
                "",
                "    /// <summary>Creates a typed refusal receipt; nothing was queued.</summary>",
                f"    public static {o.receipt_type} Refused(OperationStatus status, string detail) => new(0UL, ReceiptKind.Refused, status, detail);",
                "}",
                "",
                f"/// <summary>Execution outcome for <see cref=\"{o.proxy_class}.{o.proxy_method}\"/> as reported later by the authoritative safe-point path (op id {o.id}). It is NOT returned synchronously by the proxy; a queued request may later produce Executed or Refused.</summary>",
                f"public sealed record {o.result_type}(ulong Sequence, ReceiptKind Kind, OperationStatus Status, string Detail)",
                "{",
                "    /// <summary>Creates an Executed outcome for a request applied at the safe-point drain.</summary>",
                f"    public static {o.result_type} Executed(ulong sequence) => new(sequence, ReceiptKind.Executed, OperationStatus.Ok, \"Applied at the safe-point drain.\");",
                "",
                "    /// <summary>Creates a Refused outcome for a queued request that failed at the safe-point drain.</summary>",
                f"    public static {o.result_type} Refused(ulong sequence, OperationStatus status, string detail) => new(sequence, ReceiptKind.Refused, status, detail);",
                "}",
                "",
            ]
        elif cls == "ReplicatedPlayerCommand":
            lines += [
                f"/// <summary>Receipt for <see cref=\"{o.proxy_class}.{o.proxy_method}\"/> (op id {o.id}, schema {o.schema_version}). Accepted is tentative and NOT proof of execution; Executed/Refused are reported later by the authoritative engine command path.</summary>",
                f"public sealed record {o.receipt_type}(ulong Sequence, ReceiptKind Kind, OperationStatus Status, string Detail)",
                "{",
                "    /// <summary>True: Accepted is tentative; this receipt alone never proves execution.</summary>",
                "    public const bool IsTentative = true;",
                "",
                "    /// <summary>Creates a tentative Accepted receipt; the command is queued, not yet executed.</summary>",
                f"    public static {o.receipt_type} Accepted(ulong sequence) => new(sequence, ReceiptKind.Accepted, OperationStatus.Ok, \"Accepted tentatively; not yet executed. Observe authoritative state in a later callback.\");",
                "",
                "    /// <summary>Creates an Executed receipt for a command committed by the authoritative command path.</summary>",
                f"    public static {o.receipt_type} Executed(ulong sequence) => new(sequence, ReceiptKind.Executed, OperationStatus.Ok, \"Committed by the authoritative command path.\");",
                "",
                "    /// <summary>Creates a typed refusal receipt; the command was not accepted.</summary>",
                f"    public static {o.receipt_type} Refused(OperationStatus status, string detail) => new(0UL, ReceiptKind.Refused, status, detail);",
                "}",
                "",
                f"/// <summary>Authoritative execution outcome for <see cref=\"{o.proxy_class}.{o.proxy_method}\"/> as reported later by the engine command path (op id {o.id}). It is NOT returned synchronously by the submit proxy.</summary>",
                f"public sealed record {o.result_type}(ulong Sequence, ReceiptKind Kind, OperationStatus Status, string Detail)",
                "{",
                "    /// <summary>Creates an Executed outcome for a command committed by the authoritative path.</summary>",
                f"    public static {o.result_type} Executed(ulong sequence) => new(sequence, ReceiptKind.Executed, OperationStatus.Ok, \"Committed by the authoritative command path.\");",
                "",
                "    /// <summary>Creates a Refused outcome for a command that failed on the authoritative path.</summary>",
                f"    public static {o.result_type} Refused(ulong sequence, OperationStatus status, string detail) => new(sequence, ReceiptKind.Refused, status, detail);",
                "}",
                "",
            ]
        else:
            lines += [
                f"/// <summary>Synchronous result for <see cref=\"{o.proxy_class}.{o.proxy_method}\"/> (op id {o.id}, ReadQuery, schema {o.schema_version}). Status is Ok only when Value is meaningful; a non-Ok status means the relation could not be evaluated and Value is default.</summary>",
                f"public sealed record {o.result_type}({o.returns_csharp_type} Value, OperationStatus Status, string Detail)",
                "{",
                "    /// <summary>Creates a successful result carrying the query value.</summary>",
                f"    public static {o.result_type} Present({o.returns_csharp_type} value) => new(value, OperationStatus.Ok, string.Empty);",
                "",
                "    /// <summary>Creates a failed result with a typed non-Ok status; Value is default and must not be used.</summary>",
                f"    public static {o.result_type} Failed(OperationStatus status, string detail) => new(default, status, detail);",
                "}",
                "",
            ]
    # Handwritten host boundary interface for legacy operations only. Direct
    # host actions use the one generated generic IDirectHostActionHost instead.
    legacy_ops = [o for o in ops if not o.is_direct_host_action]
    if cls == "LocalDeferredAction":
        host_boundary_doc = (
            f"Handwritten host boundary for legacy {meta['title']} operations. The engine provider/effect implementation "
            "lives outside this generated assembly; generated proxies only validate, build typed requests and call these methods. "
            "Operations bound to DirectHostAction use the generic IDirectHostActionHost boundary instead and are not members of this interface."
        )
        proxy_doc = (
            f"Generated typed proxy for {meta['title']} operations. Each method validates mechanical argument ranges, builds the "
            "typed request and calls its generated host boundary (the legacy handwritten boundary, or for DirectHostAction the one generic transport). "
            f"{_xml(_op_receipt_semantics_text(ops[0]) if ops else '')}"
        )
    else:
        host_boundary_doc = (
            f"Handwritten host boundary for {meta['title']} operations. The engine provider/effect implementation lives outside "
            "this generated assembly; generated proxies only validate, build typed requests and call these methods."
        )
        proxy_doc = (
            f"Generated typed proxy for {meta['title']} operations. Each method validates mechanical argument ranges, builds the "
            f"typed request and calls the handwritten host boundary. {_xml(_op_receipt_semantics_text(ops[0]) if ops else '')}"
        )
    lines += [
        f"/// <summary>{_xml(host_boundary_doc)}</summary>",
        "/// <remarks>Low-level generated runtime/host plumbing (RFC 0002 R27/G13). Normal mod code uses the primary handles in <c>Oreo.Extensions</c>, never this interface directly.</remarks>",
        "[EditorBrowsable(EditorBrowsableState.Never)]",
        f"public interface {meta['host_interface']}",
        "{",
    ]
    for o in legacy_ops:
        ret = o.result_type if cls == "ReadQuery" else o.receipt_type
        lines += [
            f"    /// <summary>Handwritten {meta['title']} entry for <see cref=\"{o.proxy_class}.{o.proxy_method}\"/> (op id {o.id}, schema {o.schema_version}, capability {_xml(o.capability)}). {_xml(_op_receipt_semantics_text(o))}</summary>",
            f"    {ret} {o.host_method}({o.request_type} request);",
        ]
    lines += ["}", ""]
    # Generated typed proxy.
    lines += [
        f"/// <summary>{proxy_doc}</summary>",
        "/// <remarks>Low-level generated plumbing for runtime/host wiring and contract tests (RFC 0002 R27/G13); hidden from normal IntelliSense. Mod code uses the generated extension operations on the primary <c>Oreo.Extensions</c> domain handles instead of passing a host or calling this proxy directly.</remarks>",
        "[EditorBrowsable(EditorBrowsableState.Never)]",
        f"public static class {meta['proxy_class']}",
        "{",
    ]
    for o in ops:
        ret = o.result_type if cls == "ReadQuery" else o.receipt_type
        proxy_ctor_args = (["target"] if o.target_type is not None else []) + [p.param_name for p in o.params]
        lines += [
            f"    /// <summary>{_xml(o.doc)}</summary>",
            f"    /// <remarks>Op id {o.id}, class {o.cls}, target {o.target}, schema {o.schema_version}, authority {o.authority}, capability {_xml(o.capability)}. {_xml(_op_receipt_semantics_text(o))}</remarks>",
        ]
        if o.returns_doc:
            lines.append(f"    /// <returns>{_xml(o.returns_doc)}</returns>")
        lines += [
            f"    public static {ret} {o.proxy_method}({', '.join(_op_proxy_params(o))})",
            "    {",
            "        ArgumentNullException.ThrowIfNull(host);",
        ]
        lines += _op_guard_lines(o, full, "        ")
        if o.is_direct_host_action:
            assert o.mechanism is not None and o.target_type == "ObjectId"
            value_param = o.params[0]
            target_main, target_method = DIRECT_TARGET_ENCODINGS[o.mechanism.target_encoding]
            value_main, value_method = DIRECT_VALUE_ENCODINGS[o.mechanism.value_encoding]
            enum_names = {en.name for en in full.enums}
            value_is_semantic_enum = value_param.type in enum_names and value_param.csharp_type == value_param.type
            assert o.target_type == target_main and (value_param.csharp_type == value_method or value_is_semantic_enum)
            target_expr = f"DirectHostActionCodec.{o.mechanism.target_encoding}(target)"
            if value_is_semantic_enum:
                # Semantic enum parameter: the internal codec accepts the wire
                # type only; the cast happens after the generated assignability guard.
                value_expr = f"DirectHostActionCodec.{o.mechanism.value_encoding}(({DIRECT_VALUE_ENCODINGS[o.mechanism.value_encoding][1]}){value_param.param_name})"
            else:
                value_expr = f"DirectHostActionCodec.{o.mechanism.value_encoding}({value_param.param_name})"
            lines += [
                f"        var invocation = new DirectHostActionInvocation({o.mechanism.raw_action}u, {target_expr}, {value_expr});",
                "        DirectHostActionReceipt receipt = host.Enqueue(invocation);",
                "        if (receipt is null)",
                "        {",
                f"            return {o.receipt_type}.Refused(OperationStatus.Refused, \"The direct action transport returned no receipt.\");",
                "        }",
                "        if (receipt.Kind == ReceiptKind.Accepted && receipt.Status == OperationStatus.Ok)",
                "        {",
                f"            return {o.receipt_type}.Accepted(receipt.Sequence);",
                "        }",
                "        OperationStatus refusal = receipt.Status != OperationStatus.Ok",
                "            ? receipt.Status",
                "            : OperationStatus.Refused;",
                f"        return {o.receipt_type}.Refused(refusal, receipt.Detail);",
            ]
        else:
            lines.append(f"        return host.{o.host_method}(new {o.request_type}({', '.join(proxy_ctor_args)}));")
        lines += ["    }", ""]
    lines += ["}", ""]
    # Descriptors.
    lines += [
        f"/// <summary>Descriptors for every declared {cls} operation in declaration order.</summary>",
        f"internal static class {meta['desc_class']}",
        "{",
        "    /// <summary>All declared operations of this class with ids, classes, guards and documentation.</summary>",
        "    public static IReadOnlyList<OperationDescriptor> All { get; } = new OperationDescriptor[]",
        "    {",
    ]
    for o in ops:
        lines.append(_op_descriptor_line(o))
    lines += ["    };", "}", ""]
    return _finish(lines)


def emit_hooks(full: OperationModel, schema: dict) -> str:
    lines = [
        _header("operation_model/hooks"), "#nullable enable", "",
        "using System;", "using System.Collections.Generic;", "using Oreo.Extensions.Bindings;",
        "using Oreo.Extensions.Bindings.Operations;", "",
        "namespace Oreo.Extensions.Bindings.Events;", "",
        "// Generated typed hook/event/decision signatures. Generated; do not edit.",
        "",
        f"/// <summary>Stable ids for EventModel hooks (append-only within OperationModel major {full.major}); numeric values reuse the frozen bootstrap hook ids.</summary>",
        "public static class HookIds",
        "{",
    ]
    for h in full.hooks:
        lines.append(f"    /// <summary>{_xml(h.name)} ({h.kind}, hook id {h.id}).</summary>")
        lines.append(f"    public const uint {h.name} = {h.id}u;")
    lines += [
        "}",
        "",
        "/// <summary>Descriptor for one declared hook/event/decision signature.</summary>",
        '/// <param name="Id">Stable hook id.</param>',
        '/// <param name="Name">Stable hook name.</param>',
        '/// <param name="Kind">Event (observational) or Decision (may edit payload/result).</param>',
        '/// <param name="Category">Subject category supported by the handwritten dispatch.</param>',
        '/// <param name="PayloadType">Generated typed payload record.</param>',
        '/// <param name="ResultType">Generated typed result record; empty for observational events.</param>',
        '/// <param name="CallbackType">Generated typed callback delegate.</param>',
        '/// <param name="Doc">Hook documentation.</param>',
        "internal sealed record HookDescriptor(uint Id, string Name, HookKind Kind, HookCategory Category, string PayloadType, string ResultType, string CallbackType, string Doc);",
        "",
        "/// <summary>Descriptors for every declared EventModel hook in declaration order.</summary>",
        "internal static class HookDescriptors",
        "{",
        "    /// <summary>All declared hooks with ids, kinds, categories and typed callback signatures.</summary>",
        "    public static IReadOnlyList<HookDescriptor> All { get; } = new HookDescriptor[]",
        "    {",
    ]
    for h in full.hooks:
        lines.append(
            f"        new HookDescriptor({h.id}u, {_cs_string(h.name)}, HookKind.{h.kind}, HookCategory.{h.category}, "
            f"{_cs_string(h.payload_type)}, {_cs_string(h.result_type or '')}, {_cs_string(h.callback_type)}, {_cs_string(h.doc)}),"
        )
    lines += ["    };", "}", ""]
    for h in full.hooks:
        lines += _emit_hook_record(
            h.payload_type,
            h.payload_fields,
            f"Typed payload for the {_xml(h.name)} {h.kind.lower()} hook (hook id {h.id}, category {h.category}). {_xml(h.doc)}",
        )
        if h.result_fields is not None:
            lines += _emit_hook_record(
                h.result_type or "",
                h.result_fields,
                f"Typed result for the {_xml(h.name)} decision hook (hook id {h.id}). Properties are mutable so a handwritten callback can edit the decision result in place; the handwritten engine applies the decision-chain outcome.",
            )
            lines += [
                f"/// <summary>Generated callback signature for the {_xml(h.name)} decision hook. The handwritten engine owns callsite placement, timing, ordering and decision-chain semantics.</summary>",
                f"public delegate void {h.callback_type}({h.payload_type} payload, {h.result_type} result);",
                "",
            ]
        else:
            lines += [
                f"/// <summary>Generated callback signature for the {_xml(h.name)} event hook. The handwritten engine owns callsite placement, timing and ordering.</summary>",
                f"public delegate void {h.callback_type}({h.payload_type} payload);",
                "",
            ]
    return _finish(lines)


def emit_generated_sdk_hooks(full: OperationModel) -> str:
    """Emits generated SDK typed event callbacks + the model-driven generic event dispatch table.

    Only hooks declared with ``@dispatch generic`` are emitted here. Existing
    handwritten hooks and legacy unmodeled handlers are untouched. The C# source
    generator forwards any unknown hook id to ``OreoGeneratedHookEvents.Find``;
    raw byte decode, typed record construction, legacy ref-call mirroring and
    typed virtual invocation all come from this generated table.
    """
    generic = [h for h in full.hooks if h.is_generic_event]
    lines = [
        _header("operation_model/hooks"), "#nullable enable", "",
        "using System;", "using System.Buffers.Binary;", "using System.Collections.Generic;",
        "using Oreo.Extensions.Bindings;", "using Oreo.Extensions.Bindings.Events;",
        "using Oreo.Extensions.Bindings.Operations;", "",
        "namespace Oreo.Extensions;", "",
        "// Generated model-driven generic event callbacks and dispatch table. Generated; do not edit.",
        "// OreoExtensionGenerator only forwards through OreoGeneratedHookEvents; no per-event switch arm,",
        "// decoder, callback struct or map is handwritten in OreoExtensionGenerator.cs or the SDK.",
        "",
        "public abstract partial class OreoExtensionBase",
        "{",
    ]
    for h in generic:
        lines.append(f"    /// <summary>Canonical generated {_xml(h.name)} event callback. The default bridges to the legacy <see cref=\"On{h.name}(ref {h.legacy_call})\"/> override.</summary>" if h.legacy_call
                     else f"    /// <summary>Canonical generated {_xml(h.name)} event callback. Generated generic event runtime invokes this typed overload.</summary>")
        lines.append(f"    public virtual void On{h.name}({h.payload_type} payload)")
        if not h.legacy_call:
            lines += ["    {", "    }", ""]
            continue
        lines.append("    {")
        initializers: list[str] = []
        for field, (legacy_name, _legacy_type) in zip(h.payload_fields, h.legacy_fields):
            if field.csharp_type == _legacy_type:
                expr = f"payload.{field.cs_name}"
            else:
                expr = f"payload.{field.cs_name}.Value"
            initializers.append(f"{legacy_name} = {expr}")
        if initializers:
            lines.append(f"        var legacy = new {h.legacy_call} {{ {', '.join(initializers)} }};")
        else:
            lines.append(f"        var legacy = new {h.legacy_call}();")
        lines.append(f"        On{h.name}(ref legacy);")
        for field, (legacy_name, legacy_type) in zip(h.payload_fields, h.legacy_fields):
            if field.csharp_type == legacy_type:
                mirrored = f"legacy.{legacy_name}"
            else:
                mirrored = f"new {field.csharp_type}(legacy.{legacy_name})"
            lines.append(f"        payload.{field.cs_name} = {mirrored};")
        lines += ["    }", ""]
    for h in generic:
        if not h.legacy_call:
            continue
        lines += [
            f"    /// <summary>Frozen legacy ABI callback for the {_xml(h.name)} event (hook id {h.id}). The generated typed overload defaults to bridging here; overriding the typed overload replaces this legacy callback.</summary>",
            f"    public virtual void On{h.name}(ref {h.legacy_call} call) {{ }}",
            "",
        ]
    lines += ["}", ""]

    lines += [
        "/// <summary>Generated decode/callback table for model-declared generic event hooks (<c>@dispatch generic</c>).</summary>",
        "[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]",
        "public static class OreoGeneratedHookEvents",
        "{",
        "    /// <summary>Decodes one raw ABI payload byte span (little-endian, frozen wire layout) into a generated typed payload record.</summary>",
        "    public delegate object PayloadDecoder(ReadOnlySpan<byte> raw);",
        "",
        "    /// <summary>Invokes one component's generated typed event callback with a decoded payload.</summary>",
        "    public delegate void CallbackInvoker(OreoExtensionBase component, object payload);",
        "",
        "    /// <summary>Forwards the pristine raw-decoded payload to the generated object-extension relay for a migrated event.</summary>",
        "    public delegate void ObjectRelayInvoker(object payload, OreoObjectPackHost host, ExtensionContext context);",
        "",
        "    /// <summary>One model-declared generic event binding: hook id, required raw payload bytes, decoder, typed callback invoker and optional object-extension relay.</summary>",
        "    public sealed class Binding",
        "    {",
        "        internal Binding(uint hookId, int payloadSize, string wireStruct, string payloadType, PayloadDecoder decode, CallbackInvoker invoke, ObjectRelayInvoker? objectRelay)",
        "        {",
        "            HookId = hookId;",
        "            PayloadSize = payloadSize;",
        "            WireStruct = wireStruct;",
        "            PayloadType = payloadType;",
        "            Decode = decode;",
        "            Invoke = invoke;",
        "            ObjectRelay = objectRelay;",
        "        }",
        "",
        "        /// <summary>Stable EventModel hook id.</summary>",
        "        public uint HookId { get; }",
        "        /// <summary>Required raw ABI payload size in bytes; shorter payloads fail as InvalidArgument.</summary>",
        "        public int PayloadSize { get; }",
        "        /// <summary>Frozen raw ABI payload struct name from specs/abi/native-abi.v1.json.</summary>",
        "        public string WireStruct { get; }",
        "        /// <summary>Generated typed payload record type name.</summary>",
        "        public string PayloadType { get; }",
        "        /// <summary>Generated raw-byte payload decoder.</summary>",
        "        public PayloadDecoder Decode { get; }",
        "        /// <summary>Generated typed component callback invoker.</summary>",
        "        public CallbackInvoker Invoke { get; }",
        "        /// <summary>Generated object-extension relay for this hook; null when the event has no object relay.</summary>",
        "        public ObjectRelayInvoker? ObjectRelay { get; }",
        "    }",
        "",
        "    private static readonly Binding[] _all = new Binding[]",
        "    {",
    ]
    for h in generic:
        _, wire_size = _abi_struct_layout(h.wire, f"operation_model/hooks.rs:{h.payload_type}", "wire")
        relay = f"ObjectRelay{h.name}" if h.object_relay else "null"
        lines.append(
            f"        new Binding(HookIds.{h.name}, {wire_size}, {_cs_string(h.wire)}, {_cs_string(h.payload_type)}, Decode{h.name}, Invoke{h.name}, {relay}),"
        )
    lines += [
        "    };",
        "",
        "    /// <summary>Every model-declared generic event binding in EventModel declaration order.</summary>",
        "    public static IReadOnlyList<Binding> All => _all;",
        "",
        "    /// <summary>Finds the generated generic event binding for <paramref name=\"hookId\"/>; null when the hook keeps its handwritten/legacy dispatch.</summary>",
        "    public static Binding? Find(uint hookId)",
        "    {",
        "        for (int index = 0; index < _all.Length; index++)",
        "        {",
        "            if (_all[index].HookId == hookId) return _all[index];",
        "        }",
        "        return null;",
        "    }",
        "",
    ]
    for h in generic:
        lines += [
            f"    private static object Decode{h.name}(ReadOnlySpan<byte> raw)",
            "    {",
        ]
        args: list[str] = []
        for field, wf in zip(h.payload_fields, h.wire_fields):
            reader, size = _HOOK_WIRE_READERS[wf.raw_type]
            lines.append(f"        {wf.raw_type} raw{wf.cs_name} = BinaryPrimitives.{reader}(raw.Slice({wf.raw_offset}, {size}));")
            args.append(f"new {wf.csharp_type}(raw{wf.cs_name})" if wf.conversion == "newtype" else f"raw{wf.cs_name}")
        lines.append(f"        return new {h.payload_type}({', '.join(args)});")
        lines += ["    }", ""]
    for h in generic:
        lines += [
            f"    private static void Invoke{h.name}(OreoExtensionBase component, object payload)",
            "    {",
            f"        component.On{h.name}(({h.payload_type})payload);",
            "    }",
            "",
        ]
    for h in generic:
        if not h.object_relay:
            continue
        subject_wf = next(wf for wf in h.wire_fields if wf.name == "subject")
        subject_expr = "p.Subject.Value" if subject_wf.conversion == "newtype" else "p.Subject"
        relay_args = f"{subject_expr}, context.Frame, context" if h.object_relay == "subjectFrame" else f"{subject_expr}, context"
        lines += [
            f"    private static void ObjectRelay{h.name}(object payload, OreoObjectPackHost host, ExtensionContext context)",
            "    {",
            f"        var p = ({h.payload_type})payload;",
            f"        host.On{h.name}({relay_args});",
            "    }",
            "",
        ]
    lines += ["}", ""]
    return _finish(lines)


# ---------------------------------------------------------------------------
# RFC 0002 R27/G13/R28/G14: generated primary-handle members (Wave 4)
# ---------------------------------------------------------------------------
#
# The handwritten SDK value structs `Oreo.Extensions.Techno`, `.House` and
# `.ObjectType` are declared `partial`; this generator emits the mod-facing
# generated read-only live properties (projected from the canonical ReadModel
# fields) and generated instance operations (from the OperationModel) directly
# into the SDK assembly. Mod code imports `Oreo.Extensions` only and calls
# `tank.Health`, `tank.Heal(50)`, `tank.SetMission(MissionType.AreaGuard)`,
# `house.AddMoney(100)` etc directly on the primary handles. No host, port or
# static proxy argument is accepted or needed.
#
# Host/context/port resolution is ambient: generated methods call the SDK
# `DomainOperationRuntime.ResolveContext()` accessor (same innermost scope /
# unique-active-runtime and closed/ambiguous/foreign fail-closed rules as
# canonical read handles). Invalid semantic arguments and unavailable/closed
# scopes return typed Refused receipts without invoking a host callback.
#
# The generated `Oreo.Extensions.Bindings.*` handles and the static
# `LocalActionProxy` / `ReplicatedCommandProxy` / `ReadQueryProxy` classes are
# low-level [EditorBrowsable(Never)] runtime/host/test plumbing, not the normal
# mod-facing API.
PRIMARY_HANDLE_TARGETS: dict[str, tuple[str, str]] = {
    "Techno": ("Techno", "techno"),
    "House": ("House", "house"),
}
SDK_SEMANTIC_ENUMS: dict[str, str] = {
    "MissionType": "global::Oreo.Extensions.MissionType",
    "ModifierStat": "global::Oreo.Extensions.ModifierStat",
    "ModifierOp": "global::Oreo.Extensions.ModifierOp",
    "VeterancyRank": "global::Oreo.Extensions.VeterancyRank",
}
# The three World/Cell-target operations (`SetVar`, `CreateObject`,
# `DetonateWarhead`) stay on their existing handwritten ExtensionContext
# wrappers in this slice; they have no primary domain handle target.
CONTEXT_LEVEL_LEGACY_OPERATIONS = {"SetVar", "CreateObject", "DetonateWarhead"}

# Generated primary-handle read-only live properties (projected from the
# canonical ReadModel). Each entry: (member, C# type, canonical field,
# getter expr or None, optional-field name or None, getter block or None,
# legacy setter helper or None, legacy-write note or None).
SDK_PRIMARY_PROPERTY_SPECS: dict[str, list[tuple]] = {
    "Techno": [
        ("Health", "int", "health", 'ReadBindings("Techno.Health").Health', None, None, "LegacySetHealth", "legacy queued write compat"),
        ("HealthPercent", "long", "health_percent", 'ReadBindings("Techno.HealthPercent").HealthPercent', None, None, "LegacySetHealthPercent", "legacy queued write compat"),
        ("Strength", "int", "strength", 'ReadBindings("Techno.Strength").Strength', None, None, None, None),
        ("Category", "int", "category", 'ReadBindings("Techno.Category").Category ^ 1', None, None, None, None),
        ("X", "long", "x", 'ReadBindings("Techno.X").X', None, None, None, None),
        ("Y", "long", "y", 'ReadBindings("Techno.Y").Y', None, None, None, None),
        ("Z", "long", "z", 'ReadBindings("Techno.Z").Z', None, None, None, None),
        ("Cloaked", "bool", "cloaked", 'ReadBindings("Techno.Cloaked").Cloaked', None, None, None, None),
        ("TargetReference", "long", "target_reference", 'ReadBindings("Techno.TargetReference").TargetReference', None, None, None, None),
        ("TypeReference", "TypeReference", "type_reference", 'new TypeReference(ReadBindings("Techno.TypeReference").TypeReference)', None, None, None, None),
        ("TypeNameHash", "ulong", "type_name_hash", 'ReadBindings("Techno.TypeNameHash").TypeNameHash', None, None, None, None),
        ("Experience", "long", "experience_percent", 'ReadBindings("Techno.Experience").ExperiencePercent', None, None, None, None),
        ("Storage", "long", "storage", 'ReadBindings("Techno.Storage").Storage', None, None, None, None),
        ("TransportSubject", "long", "transport_subject", '(long)ReadBindings("Techno.TransportSubject").TransportSubject.Value', None, None, None, None),
        ("PassengerCount", "long", "passenger_count", 'ReadBindings("Techno.PassengerCount").PassengerCount', None, None, None, None),
        ("TransportSpaceLeft", "long", "transport_space_left", 'ReadBindings("Techno.TransportSpaceLeft").TransportSpaceLeft', None, None, None, None),
        ("DisguiseTypeReference", "ulong", "disguise_type_reference", None, "DisguiseTypeReference", None, None, None),
        ("DisguiseOwner", "House", "disguise_owner", 'House.FromPackedReference(Context, (long)ReadBindings("Techno.DisguiseOwner").DisguiseOwner.Value)', None, None, None, None),
        ("Facing", "long", "facing", 'ReadBindings("Techno.Facing").Facing', None, None, None, None),
        ("TurretFacing", "long", "turret_facing", None, "TurretFacing", None, None, None),
        ("ArmorType", "int", "armor_type", 'ReadBindings("Techno.ArmorType").ArmorType', None, None, None, None),
        ("DoorOpen", "bool", "door_open", None, "DoorOpen", None, None, None),
        ("Animating", "bool", "animating", None, "Animating", None, None, None),
        ("PassengerCapacity", "int", "passenger_capacity", 'ReadBindings("Techno.PassengerCapacity").PassengerCapacity', None, None, None, None),
        ("SizeLimit", "double", "size_limit", 'ReadBindings("Techno.SizeLimit").SizeLimit', None, None, None, None),
        ("TypeInsignificant", "bool", "insignificant", 'ReadBindings("Techno.TypeInsignificant").Insignificant', None, None, None, None),
        ("TypeDontScore", "bool", "dont_score", 'ReadBindings("Techno.TypeDontScore").DontScore', None, None, None, None),
        ("Cell", "MapCell", "cell", 'MapCell.FromReference(ReadBindings("Techno.Cell").CellReference)', None, None, None, None),
        ("Owner", "House", "owner", 'House.FromPackedReference(Context, (long)ReadBindings("Techno.Owner").Owner.Value)', None, None, "LegacySetTechnoOwner", "legacy queued write compat"),
        ("Mission", "MissionType", "mission", None, None, [
            'Bindings.TechnoRecord state = ReadBindings("Techno.Mission");',
            "if (state.MissionStatus != Bindings.ReadStatus.Present)",
            '    throw new InvalidOperationException($"Engine returned an unknown mission id (read status {state.MissionStatus}).");',
            "return state.Mission;",
        ], "LegacySetTechnoMission", "legacy queued write compat"),
        ("Rank", "VeterancyRank", "rank", None, None, [
            'Bindings.TechnoRecord state = ReadBindings("Techno.Rank");',
            "if (state.RankStatus != Bindings.ReadStatus.Present)",
            '    throw new InvalidOperationException($"Engine returned an unknown rank id (read status {state.RankStatus}).");',
            "return state.Rank;",
        ], "LegacySetRank", "legacy queued write compat"),
        ("Ammo", "int", "ammo", 'checked((int)ReadBindings("Techno.Ammo").Ammo)', None, None, "LegacySetAmmo", "legacy queued write compat"),
    ],
    "House": [
        ("Credits", "int", "credits", None, None, [
            "_ = Context;",
            "Bindings.HouseId houseId = Index == 0",
            "    ? new Bindings.HouseId(unchecked((ulong)PackedReference))",
            "    : new Bindings.HouseId((ulong)Index);",
            "Bindings.HouseRecord state = new Bindings.House(houseId).ReadState();",
            "if (state.Status != Bindings.ReadStatus.Present)",
            '    throw new InvalidOperationException("House.Credits failed: the host rejected the read (subject unavailable or property unsupported).");',
            "long value = state.Credits;",
            "if (value < int.MinValue || value > int.MaxValue)",
            '    throw new InvalidOperationException($"House.Credits value {value} is outside Int32.");',
            "return (int)value;",
        ], None, None),
    ],
}


def _primary_operations(full: OperationModel) -> dict[str, list[Operation]]:
    """All supported operations targeting the primary Techno/House handles."""
    result: dict[str, list[Operation]] = {target: [] for target in PRIMARY_HANDLE_TARGETS}
    for o in full.operations:
        if o.target not in PRIMARY_HANDLE_TARGETS:
            continue
        if o.cls not in ("LocalDeferredAction", "ReplicatedPlayerCommand"):
            continue
        result[o.target].append(o)
    return result


def _primary_method_name(o: Operation) -> str:
    return o.name


def _primary_param_type(p: OpParam) -> str:
    if p.type in SDK_SEMANTIC_ENUMS:
        return p.type
    if p.type == "AnimTypeId":
        return "AnimType"
    if p.type == "TypeId":
        return "ObjectType"
    if p.type == "CellRef":
        return "MapCell"
    if p.name == "stat":
        return "ModifierStat"
    if p.name == "op":
        return "ModifierOp"
    if p.name == "source":
        return "Techno?"
    if p.type == "HouseId":
        return "Bindings.HouseId"
    return p.csharp_type


def _primary_param_default(p: OpParam) -> str:
    if p.default is None:
        return ""
    if p.name == "source":
        return " = null"
    return f" = {p.default}"


def _primary_arg_expr(o: Operation, p: OpParam) -> str:
    if p.type in SDK_SEMANTIC_ENUMS:
        # RFC 0002 R28/G14: shared semantic enums are the same CLR types at the
        # primary-handle boundary and at the generated low-level proxy, so the
        # semantic parameter (MissionType/ModifierStat/ModifierOp) passes through
        # unchanged. Raw integers never appear here.
        return p.param_name
    if p.type == "AnimTypeId":
        return f"LocalActionHandles.Animation({p.param_name}.Index)"
    if p.type == "TypeId":
        return f"LocalActionHandles.Type({p.param_name}.Index)"
    if p.type == "CellRef":
        return f"LocalActionHandles.PackedCell({p.param_name}.PackedReference)"
    if p.name == "source":
        return f"LocalActionHandles.OptionalObject({p.param_name}?.Subject ?? 0UL)"
    return p.param_name


def _refused_expr(o: Operation, status: str, detail: str) -> str:
    return f"Operations.{o.receipt_type}.Refused(Operations.OperationStatus.{status}, {_cs_string(detail)});"


def _emit_primary_prechecks(o: Operation, target_param: str, in_context: bool = False) -> list[str]:
    """Typed fail-closed validation before any host callback is invoked."""
    ind = "            " if in_context else "        "
    ret = "                " if in_context else "            "
    lines: list[str] = []
    if o.target == "Techno":
        lines += [
            f"{ind}if (Subject == 0UL)",
            f"{ret}return {_refused_expr(o, 'InvalidArgument', 'Techno handle is unbound (the default value has no subject); no host callback was invoked.')}",
        ]
    elif o.target == "House":
        lines += [
            f"{ind}if (!IsBound)",
            f"{ret}return {_refused_expr(o, 'InvalidArgument', 'House handle is unbound (the default value belongs to no ExtensionContext); no host callback was invoked.')}",
        ]
    for p in o.params:
        arg = p.param_name
        if p.type in ("ModifierStat", "ModifierOp"):
            # G14 shared semantic enums on Modify: keep the frozen mechanical
            # ArgumentOutOfRangeException contract for undefined/out-of-range
            # casts (the low-level proxy enforces the same guards).
            if "..=" in p.range:
                low, high = p.range.split("..=")
                lo_expr, hi_expr = f"{low}L", f"{high}L"
            else:
                lo_expr, hi_expr = "null", "null"
            lines += [
                f"{ind}Operations.OperationGuards.RequireAssignableEnum({arg}, {lo_expr}, {hi_expr}, nameof({arg}));",
            ]
        elif p.type in SDK_SEMANTIC_ENUMS:
            if "..=" in p.range:
                low, high = p.range.split("..=")
                lo_expr, hi_expr = f"{low}L", f"{high}L"
            elif p.range == "nonzero":
                lo_expr, hi_expr = "0L", "null"
            else:
                lo_expr, hi_expr = "null", "null"
            detail = (
                f"Parameter '{p.name}' is not an assignable {p.type} value "
                "(None/undefined/out-of-range casts are rejected); no host callback was invoked."
            )
            lines += [
                f"{ind}if (!Operations.OperationGuards.IsAssignableEnum({arg}, {lo_expr}, {hi_expr}))",
                f"{ret}return {_refused_expr(o, 'InvalidArgument', detail)}",
            ]
        elif p.name == "source":
            # Optional source binding is validated after ambient context resolution.
            pass
        elif p.type in ("ObjectId", "HouseId") and p.range == "nonzero":
            lines += [
                f"{ind}if ({arg}.Value == 0UL)",
                f"{ret}return {_refused_expr(o, 'InvalidArgument', f'A zero value is not valid for parameter {p.name}; no host callback was invoked.')}",
            ]
        elif p.type == "CellRef" and p.range == "nonzero":
            lines += [
                f"{ind}if ({arg}.PackedReference == 0L)",
                f"{ret}return {_refused_expr(o, 'InvalidArgument', f'Parameter {p.name} is not a valid map cell; no host callback was invoked.')}",
            ]
        elif p.type in ("TypeId", "AnimTypeId") and p.range == "nonzero":
            # Primary-handle semantic wrappers (ObjectType/AnimType) already
            # enforce non-negative rule-table indices; the internal handle is
            # index+1 so it is nonzero for every constructible value.
            pass
        elif p.type in INT_BOUNDS and "..=" in p.range:
            low, high = p.range.split("..=")
            detail = f"Parameter '{p.name}' must be in the inclusive range {low}..={high}; no host callback was invoked."
            lines += [
                f"{ind}if ({arg} < {low} || {arg} > {high})",
                f"{ret}return {_refused_expr(o, 'InvalidArgument', detail)}",
            ]
        elif p.type in INT_BOUNDS and p.range == "nonzero":
            lines += [
                f"{ind}if ({arg} == 0)",
                f"{ret}return {_refused_expr(o, 'InvalidArgument', f'A zero value is not valid for parameter {p.name}; no host callback was invoked.')}",
            ]
    return lines


def _emit_primary_target_expr(o: Operation) -> str:
    if o.target == "Techno":
        return "new Bindings.ObjectId(Subject)"
    if o.target == "House":
        return "new Bindings.HouseId(unchecked((ulong)PackedReference))"
    raise GeneratorError(f"operation {o.name}: unsupported primary-handle target {o.target}")


def _emit_primary_host_expr(o: Operation) -> str:
    if o.cls == "LocalDeferredAction":
        return "context.DirectHostActionHost" if o.is_direct_host_action else "context.LocalActionHost"
    if o.cls == "ReplicatedPlayerCommand":
        return "context.ReplicatedCommandHost"
    raise GeneratorError(f"operation {o.name}: unsupported primary-handle execution class {o.cls}")


def _emit_primary_proxy_call(o: Operation) -> str:
    args = [_emit_primary_host_expr(o), _emit_primary_target_expr(o)]
    args += [_primary_arg_expr(o, p) for p in o.params]
    proxy = "ReplicatedCommandProxy" if o.cls == "ReplicatedPlayerCommand" else "LocalActionProxy"
    return f"return Operations.{proxy}.{o.proxy_method}({', '.join(args)});"


def _emit_primary_method(o: Operation, target_param: str) -> list[str]:
    method_name = _primary_method_name(o)
    params: list[str] = []
    for p in o.params:
        params.append(f"{_primary_param_type(p)} {p.param_name}{_primary_param_default(p)}")
    lines = [
        f"    /// <summary>{_xml(o.doc)}</summary>",
        f"    /// <remarks>Generated primary-handle instance operation (RFC 0002 R27/G13), op id {o.id}, capability {_xml(o.capability)}. "
        "Call it directly on the domain handle with no host/proxy argument: the host is resolved from the ambient operation/read scope "
        "(innermost live scope, else a unique active runtime; closed, host-less or ambiguous scopes fail closed). "
        f"{_xml(_op_receipt_semantics_text(o))}</remarks>",
        f"    public Operations.{o.receipt_type} {method_name}({', '.join(params)})",
        "    {",
    ]
    lines += _emit_primary_prechecks(o, target_param)
    lines += [
        "        ExtensionContext? context = DomainOperationRuntime.ResolveContext();",
        "        if (context is null)",
        f"            return {_refused_expr(o, 'Unavailable', 'No live ambient operation scope or unique active runtime is available; the operation was not queued and no host callback was invoked.')}",
        "        if (!IsBoundTo(context))",
        f"            return {_refused_expr(o, 'InvalidArgument', f'{o.target} handle is not bound to the resolved runtime context; the operation was not queued.')}",
    ]
    for p in o.params:
        if p.name == "source":
            lines += [
                f"        if ({p.param_name} is {{ }} src && (!src.IsBound || !src.IsBoundTo(context)))",
                f"            return {_refused_expr(o, 'InvalidArgument', 'Modifier source Techno must be bound to the resolved runtime context; the operation was not queued.')}",
            ]
    lines += [
        f"        {_emit_primary_proxy_call(o)}",
        "    }",
        "",
    ]
    return lines


def _emit_primary_house_handle_overload(o: Operation) -> list[str]:
    receipt = f"Operations.{o.receipt_type}"
    lines = [
        "    /// <summary>Queues SetOwner for this Techno using a bound primary <c>House</c> handle as the new owner (RFC 0002 R27/G13/R28).</summary>",
        "    /// <remarks>Generated primary-handle instance overload; resolves the host ambiently like the <c>HouseId</c> overload and maps the semantic House handle to the canonical packed house reference. "
        f"{_xml(_op_receipt_semantics_text(o))}</remarks>",
        f"    public {receipt} SetOwner(House owner)",
        "    {",
        "        if (Subject == 0UL)",
        f"            return {_refused_expr(o, 'InvalidArgument', 'Techno handle is unbound (the default value has no subject); no host callback was invoked.')}",
        "        if (!owner.IsBound)",
        f"            return {_refused_expr(o, 'InvalidArgument', 'House handle is unbound (the default value belongs to no ExtensionContext); no host callback was invoked.')}",
        "        ExtensionContext? context = DomainOperationRuntime.ResolveContext();",
        "        if (context is null)",
        f"            return {_refused_expr(o, 'Unavailable', 'No live ambient operation scope or unique active runtime is available; the operation was not queued and no host callback was invoked.')}",
        "        if (!IsBoundTo(context) || !owner.IsBoundTo(context))",
        f"            return {_refused_expr(o, 'InvalidArgument', 'Techno and House handles must both be bound to the resolved runtime context; the operation was not queued.')}",
        "        return Operations.LocalActionProxy.SetOwner(context.DirectHostActionHost, new Bindings.ObjectId(Subject), new Bindings.HouseId(unchecked((ulong)owner.PackedReference)));",
        "    }",
        "",
    ]
    return lines


def _emit_primary_properties(target: str) -> list[str]:
    lines: list[str] = []
    for name, ctype, field, expr, optional, block, setter, write_note in SDK_PRIMARY_PROPERTY_SPECS.get(target, []):
        lines += [
            f"    /// <summary>Generated read-only live property from canonical ReadModel field <c>{field}</c> (RFC 0002 R27/G13). "
            "The value is read live at the access point and is never cached.</summary>",
        ]
        if write_note:
            lines.append(f"    /// <remarks>The setter is a {_xml(write_note)} shim forwarding to the existing legacy queued write; new code should use the generated operations/commands.</remarks>")
        if setter is None:
            lines.append(f"    public {ctype} {name}")
            lines.append("    {")
            if optional is not None:
                lines += [
                    "        get",
                    "        {",
                    f'            Bindings.{target}Record state = ReadBindings("{target}.{optional}");',
                    f'            RequirePresent(state.{optional}Status, "{target}.{optional}");',
                    f"            return state.{optional};",
                    "        }",
                ]
            elif block is not None:
                lines += ["        get", "        {"]
                lines += [f"            {b}" for b in block]
                lines.append("        }")
            else:
                lines.append(f"        get => {expr};")
            lines.append("    }")
        else:
            lines += [
                f"    public {ctype} {name}",
                "    {",
            ]
            if block is not None:
                lines += ["        get", "        {"]
                lines += [f"            {b}" for b in block]
                lines.append("        }")
            else:
                lines.append(f"        get => {expr};")
            lines += [
                f"        set => {setter}(value);",
                "    }",
            ]
        lines.append("")
    return lines


def emit_sdk_domain_operations(full: OperationModel) -> str:
    """Emits generated primary-handle properties + instance operations into the SDK partial structs."""
    by_target = _primary_operations(full)
    lines = [
        _header("operation_model/primary_handles"), "#nullable enable", "",
        "using System;",
        "using Bindings = global::Oreo.Extensions.Bindings;",
        "using Operations = global::Oreo.Extensions.Bindings.Operations;",
        "",
        "namespace Oreo.Extensions;",
        "",
        "// Generated mod-facing primary-handle members (RFC 0002 R27/G13/R28/G14).",
        "// Read-only live properties are projected from canonical ReadModel fields; operations are",
        "// generated instance methods on Oreo.Extensions.Techno/House returning typed receipts/results.",
        "// Hosts are resolved ambiently by DomainOperationRuntime.ResolveContext(); no host/port/proxy",
        "// argument is accepted. Low-level Oreo.Extensions.Bindings.* handles and the static",
        "// LocalActionProxy/ReplicatedCommandProxy/ReadQueryProxy are [EditorBrowsable(Never)] plumbing.",
        "",
    ]
    for target in ("Techno", "House"):
        struct_name = PRIMARY_HANDLE_TARGETS[target][0]
        target_param = PRIMARY_HANDLE_TARGETS[target][1]
        lines += [
            f"/// <summary>Generated primary-handle members for <see cref=\"global::Oreo.Extensions.{struct_name}\"/> (RFC 0002 R27/G13/R28/G14).</summary>",
            f"public readonly partial struct {struct_name}",
            "{",
        ]
        lines += _emit_primary_properties(target)
        for o in by_target.get(target, []):
            lines += _emit_primary_method(o, target_param)
            if o.name == "SetOwner" and target == "Techno":
                lines += _emit_primary_house_handle_overload(o)
        lines += ["}", ""]
    return _finish(lines)


def _read_query_supports_ambient_handles(o: Operation) -> bool:
    """True when a ReadQuery can be projected as an ambient mod-facing method.

    The projection binds the first parameter (an ObjectId) to the receiver
    Techno primary handle; every remaining parameter must also be an ObjectId so
    it can be accepted as a bound Techno handle. Queries with other parameter
    shapes remain available through the low-level generated
    ``ReadQueryProxy`` with an explicit host and are not silently mistranslated.
    """
    return (
        o.cls == "ReadQuery"
        and o.target == "None"
        and bool(o.params)
        and all(p.type == "ObjectId" for p in o.params)
    )


def emit_sdk_read_query_operations(full: OperationModel) -> str:
    """Emits generated ambient primary-handle ReadQuery methods into the SDK.

    Read queries are synchronous, side-effect free typed results. The generated
    method resolves the live host ambiently (same fail-closed rules as generated
    primary-handle actions/commands), validates bound primary handles and calls
    the generated ``ReadQueryProxy`` with the SDK's production read-query host.
    No generated mod-facing method accepts a host, port or proxy argument.
    """
    queries = [o for o in full.operations if o.cls == "ReadQuery"]
    lines = [
        _header("operation_model/queries"), "#nullable enable", "",
        "using System;",
        "using Bindings = global::Oreo.Extensions.Bindings;",
        "using Operations = global::Oreo.Extensions.Bindings.Operations;",
        "",
        "namespace Oreo.Extensions;",
        "",
        "// Generated mod-facing ambient ReadQuery members (RFC 0002 R27/G13).",
        "// Queries are synchronous, side-effect free typed results. Hosts are resolved",
        "// ambiently by DomainOperationRuntime.ResolveContext(); no host/port/proxy",
        "// argument is accepted. Low-level Oreo.Extensions.Bindings.Operations.ReadQueryProxy",
        "// remains the explicit-host plumbing for runtime wiring and advanced callers.",
        "",
    ]
    supported = [o for o in queries if _read_query_supports_ambient_handles(o)]
    for o in queries:
        if not _read_query_supports_ambient_handles(o):
            lines += [
                f"// ReadQuery {o.name} (op id {o.id}) uses a parameter shape that is not projected onto a primary handle; call Operations.ReadQueryProxy.{o.proxy_method} with an explicit host.",
                "",
            ]
    if supported:
        lines += [
            "/// <summary>Generated primary-handle ReadQuery members for <see cref=\"global::Oreo.Extensions.Techno\"/> (RFC 0002 R27/G13).</summary>",
            "public readonly partial struct Techno",
            "{",
        ]
        for o in supported:
            receiver = o.params[0]
            rest = list(o.params[1:])
            result_type = f"Operations.{o.result_type}"
            params = ", ".join(f"Techno {p.param_name}" for p in rest)
            lines += [
                f"    /// <summary>{_xml(o.doc)}</summary>",
                f"    /// <remarks>Generated ambient primary-handle ReadQuery (RFC 0002 R27/G13), op id {o.id}, capability {_xml(o.capability)}. "
                f"Call it directly on the primary handle with no host/proxy argument: the receiver Techno binds the first declared parameter ({_xml(receiver.name)}) and every remaining parameter follows declaration order; the host is resolved from the ambient operation/read scope "
                "(innermost live scope, else a unique active runtime; closed, host-less or ambiguous scopes fail closed). "
                "Synchronous and side-effect free: the typed result carries Value plus OperationStatus; a non-Ok status means the relation could not be evaluated and Value is default.</remarks>",
                f"    public {result_type} {o.proxy_method}({params})",
                "    {",
                "        if (Subject == 0UL)",
                f"            return {result_type}.Failed(Operations.OperationStatus.InvalidArgument, {_cs_string('Techno handle is unbound (the default value has no subject); no host callback was invoked.')});",
                "        ExtensionContext? context = DomainOperationRuntime.ResolveContext();",
                "        if (context is null)",
                f"            return {result_type}.Failed(Operations.OperationStatus.Unavailable, {_cs_string('No live ambient operation scope or unique active runtime is available; the query was not evaluated and no host callback was invoked.')});",
                "        if (!IsBoundTo(context))",
                f"            return {result_type}.Failed(Operations.OperationStatus.InvalidArgument, {_cs_string(f'{receiver.name} Techno handle is not bound to the resolved runtime context; the query was not evaluated.')});",
            ]
            for p in rest:
                lines += [
                    f"        if (!{p.param_name}.IsBoundTo(context))",
                    f"            return {result_type}.Failed(Operations.OperationStatus.InvalidArgument, {_cs_string(f'{p.name} Techno handle is not bound to the resolved runtime context; the query was not evaluated.')});",
                ]
            proxy_args = ["context.ReadQueryHost"] + ["new Bindings.ObjectId(Subject)"] + [f"new Bindings.ObjectId({p.param_name}.Subject)" for p in rest]
            lines += [
                f"        return Operations.ReadQueryProxy.{o.proxy_method}({', '.join(proxy_args)});",
                "    }",
                "",
            ]
        lines += ["}", ""]
    return _finish(lines)


def _emit_hook_record(type_name: str, fields: tuple[HookField, ...], summary: str) -> list[str]:
    """Hook DTO record: positional camelCase constructor parameters with mutable PascalCase properties.

    Decision callbacks receive the result by reference semantics (class record)
    and may edit its properties in place; event payloads are likewise mutable
    DTOs for forward compatibility without implying engine-side mutation.
    """
    if not fields:
        return [f"/// <summary>{summary}</summary>", f"public sealed record {type_name}();", ""]
    params = ", ".join(f"{f.csharp_type} {f.param_name}" for f in fields)
    lines = [f"/// <summary>{summary}</summary>", f"public sealed record {type_name}({params})", "{"]
    # Parameterless construction keeps the generated DTO a complete defaultable
    # value type surface: the legacy mod-facing *Call adapters in the SDK can
    # lazily create all-zero generated records for default(struct) without
    # duplicating the generated field list.
    defaults = ", ".join(f"default({f.csharp_type})" for f in fields)
    lines.append(f"    /// <summary>Creates a default-initialized record (all fields zero/false).</summary>")
    lines.append(f"    public {type_name}() : this({defaults}) {{ }}")
    for f in fields:
        lines.append(f"    /// <summary>{_xml(f.doc)}</summary>")
        lines.append(f"    public {f.csharp_type} {f.cs_name} {{ get; set; }} = {f.param_name};")
    lines += ["}", ""]
    return lines


def emit_operation_contract_sections(full: OperationModel, schema: dict) -> list[str]:
    """Returns the Operation/EventModel contract + fake-host section appended to ReadModelContractStubs.g.cs."""
    by_class = {cls: [o for o in full.operations if o.cls == cls] for cls in SUPPORTED_CLASSES}
    lines: list[str] = [
        "",
        "// ---------------------------------------------------------------------------",
        "// Operation/EventModel contract stubs (generated from operation_model/)",
        "// ---------------------------------------------------------------------------",
        "",
        "/// <summary>Internal generated contract constants and self-check for the Operation/EventModel (generator/test scaffolding; not public SDK surface).</summary>",
        "internal static class OperationContract",
        "{",
        "    /// <summary>Operation/EventModel contract version string.</summary>",
        f"    public const string ModelVersion = {_cs_string(full.version)};",
        "    /// <summary>Breaking-change major of the Operation/EventModel contract.</summary>",
        f"    public const int ModelMajor = {full.major};",
        "    /// <summary>SHA-256 of the canonical normalized Operation/EventModel schema.</summary>",
        f"    public const string SchemaHash = {_cs_string(schema['schema_hash'])};",
        "    /// <summary>Total number of declared operations.</summary>",
        f"    public const int OperationCount = {len(full.operations)};",
        "    /// <summary>Number of declared LocalDeferredAction operations.</summary>",
        f"    public const int LocalActionCount = {len(by_class['LocalDeferredAction'])};",
        "    /// <summary>Number of declared ReplicatedPlayerCommand operations.</summary>",
        f"    public const int ReplicatedCommandCount = {len(by_class['ReplicatedPlayerCommand'])};",
        "    /// <summary>Number of declared ReadQuery operations.</summary>",
        f"    public const int ReadQueryCount = {len(by_class['ReadQuery'])};",
        "    /// <summary>Number of declared hooks/events/decisions.</summary>",
        f"    public const int HookCount = {len(full.hooks)};",
        "",
        "    /// <summary>Verifies descriptor counts, id uniqueness and fake-host coverage against the generated schema counts.</summary>",
        "    public static void Verify()",
        "    {",
        "        var ids = new HashSet<uint>();",
        "        if (LocalActionDescriptors.All.Count != LocalActionCount)",
        "        {",
        "            throw new InvalidOperationException($\"OperationModel local action count mismatch: descriptors={LocalActionDescriptors.All.Count}, schema={LocalActionCount}.\");",
        "        }",
        "        if (ReplicatedCommandDescriptors.All.Count != ReplicatedCommandCount)",
        "        {",
        "            throw new InvalidOperationException($\"OperationModel replicated command count mismatch: descriptors={ReplicatedCommandDescriptors.All.Count}, schema={ReplicatedCommandCount}.\");",
        "        }",
        "        if (ReadQueryDescriptors.All.Count != ReadQueryCount)",
        "        {",
        "            throw new InvalidOperationException($\"OperationModel read query count mismatch: descriptors={ReadQueryDescriptors.All.Count}, schema={ReadQueryCount}.\");",
        "        }",
        "        if (LocalActionDescriptors.All.Count + ReplicatedCommandDescriptors.All.Count + ReadQueryDescriptors.All.Count != OperationCount)",
        "        {",
        "            throw new InvalidOperationException(\"OperationModel operation count mismatch across execution classes.\");",
        "        }",
        "        VerifyOperations(LocalActionDescriptors.All, ids);",
        "        VerifyOperations(ReplicatedCommandDescriptors.All, ids);",
        "        VerifyOperations(ReadQueryDescriptors.All, ids);",
        "        if (HookDescriptors.All.Count != HookCount)",
        "        {",
        "            throw new InvalidOperationException($\"OperationModel hook count mismatch: descriptors={HookDescriptors.All.Count}, schema={HookCount}.\");",
        "        }",
        "        var hookIds = new HashSet<uint>();",
        "        for (var index = 0; index < HookDescriptors.All.Count; index++)",
        "        {",
        "            var hook = HookDescriptors.All[index];",
        "            if (!hookIds.Add(hook.Id))",
        "            {",
        "                throw new InvalidOperationException($\"OperationModel duplicate hook id {hook.Id}.\");",
        "            }",
        "        }",
        "    }",
        "",
        "    private static void VerifyOperations(IReadOnlyList<OperationDescriptor> operations, HashSet<uint> ids)",
        "    {",
        "        for (var index = 0; index < operations.Count; index++)",
        "        {",
        "            var operation = operations[index];",
        "            if (!ids.Add(operation.Id))",
        "            {",
        "                throw new InvalidOperationException($\"OperationModel duplicate operation id {operation.Id} ({operation.Name}).\");",
        "            }",
        "        }",
        "    }",
        "}",
        "",
    ]
    # Fake hosts per execution class.
    lines += [
        "/// <summary>Internal generated fake host for LocalDeferredAction handlers. Records every request and returns an Accepted queued-only receipt by default; override On&lt;Name&gt; to simulate refusal or custom sequences. For contract tests only and not public SDK surface.</summary>",
        "internal sealed class FakeLocalActionHost : ILocalActionHost",
        "{",
    ]
    legacy_local_ops = [o for o in by_class["LocalDeferredAction"] if not o.is_direct_host_action]
    for o in legacy_local_ops:
        lines += [
            f"    /// <summary>Requests received by <see cref=\"Enqueue{o.name}\"/> in call order.</summary>",
            f"    public List<{o.request_type}> {o.name}Requests {{ get; }} = new List<{o.request_type}>();",
            "",
            f"    /// <summary>Optional override for <see cref=\"Enqueue{o.name}\"/>; when null an Accepted queued-only receipt is returned.</summary>",
            f"    public Func<{o.request_type}, {o.receipt_type}>? On{o.name} {{ get; set; }}",
            "",
            f"    /// <summary>Records the request and returns the override receipt or an Accepted queued-only receipt.</summary>",
            f"    public {o.receipt_type} Enqueue{o.name}({o.request_type} request)",
            "    {",
            "        ArgumentNullException.ThrowIfNull(request);",
            f"        {o.name}Requests.Add(request);",
            f"        return On{o.name} is null ? {o.receipt_type}.Accepted((ulong){o.name}Requests.Count) : On{o.name}(request);",
            "    }",
            "",
        ]
    lines += ["}", ""]
    direct_ops = [o for o in full.operations if o.is_direct_host_action]
    if direct_ops:
        lines += [
            "/// <summary>Internal generated fake host for the one generic DirectHostAction transport. Records every raw action invocation in call order and returns an Accepted queued-only generic receipt by default; set OnEnqueue to simulate refusals or custom receipts. For contract tests only and not public SDK surface.</summary>",
            "internal sealed class FakeDirectHostActionHost : IDirectHostActionHost",
            "{",
            "    /// <summary>Raw invocations received by <see cref=\"Enqueue\"/> in call order.</summary>",
            "    public List<DirectHostActionInvocation> Invocations { get; } = new List<DirectHostActionInvocation>();",
            "",
            "    /// <summary>Optional override for <see cref=\"Enqueue\"/>; when null an Accepted queued-only generic receipt is returned.</summary>",
            "    public Func<DirectHostActionInvocation, DirectHostActionReceipt>? OnEnqueue { get; set; }",
            "",
            "    /// <summary>Records the raw invocation and returns the override receipt or a generic Accepted queued-only receipt.</summary>",
            "    public DirectHostActionReceipt Enqueue(DirectHostActionInvocation invocation)",
            "    {",
            "        ArgumentNullException.ThrowIfNull(invocation);",
            "        Invocations.Add(invocation);",
            "        return OnEnqueue is null ? DirectHostActionReceipt.Accepted((ulong)Invocations.Count) : OnEnqueue(invocation);",
            "    }",
            "}",
            "",
        ]
    lines += [
        "/// <summary>Internal generated fake host for ReplicatedPlayerCommand handlers. Records every request and returns a tentative Accepted receipt by default; override On&lt;Name&gt; to simulate refusal or later outcomes. For contract tests only and not public SDK surface; it performs no replication.</summary>",
        "internal sealed class FakeReplicatedCommandHost : IReplicatedCommandHost",
        "{",
    ]
    for o in by_class["ReplicatedPlayerCommand"]:
        lines += [
            f"    /// <summary>Requests received by <see cref=\"Submit{o.name}\"/> in call order.</summary>",
            f"    public List<{o.request_type}> {o.name}Requests {{ get; }} = new List<{o.request_type}>();",
            "",
            f"    /// <summary>Optional override for <see cref=\"Submit{o.name}\"/>; when null a tentative Accepted receipt is returned.</summary>",
            f"    public Func<{o.request_type}, {o.receipt_type}>? On{o.name} {{ get; set; }}",
            "",
            f"    /// <summary>Records the request and returns the override receipt or a tentative Accepted receipt.</summary>",
            f"    public {o.receipt_type} Submit{o.name}({o.request_type} request)",
            "    {",
            "        ArgumentNullException.ThrowIfNull(request);",
            f"        {o.name}Requests.Add(request);",
            f"        return On{o.name} is null ? {o.receipt_type}.Accepted((ulong){o.name}Requests.Count) : On{o.name}(request);",
            "    }",
            "",
        ]
    lines += ["}", ""]
    lines += [
        "/// <summary>Internal generated fake host for ReadQuery providers. Records every request; returns the configured On&lt;Name&gt; result or a typed Unavailable result when no fake response is configured. For contract tests only and not public SDK surface.</summary>",
        "internal sealed class FakeReadQueryHost : IReadQueryHost",
        "{",
    ]
    for o in by_class["ReadQuery"]:
        lines += [
            f"    /// <summary>Requests received by <see cref=\"Execute{o.name}\"/> in call order.</summary>",
            f"    public List<{o.request_type}> {o.name}Requests {{ get; }} = new List<{o.request_type}>();",
            "",
            f"    /// <summary>Optional response for <see cref=\"Execute{o.name}\"/>; when null a typed Unavailable result is returned.</summary>",
            f"    public Func<{o.request_type}, {o.result_type}>? On{o.name} {{ get; set; }}",
            "",
            f"    /// <summary>Records the request and returns the configured result or a typed Unavailable result.</summary>",
            f"    public {o.result_type} Execute{o.name}({o.request_type} request)",
            "    {",
            "        ArgumentNullException.ThrowIfNull(request);",
            f"        {o.name}Requests.Add(request);",
            f"        return On{o.name} is null ? {o.result_type}.Failed(OperationStatus.Unavailable, \"No fake {o.name} response configured.\") : On{o.name}(request);",
            "    }",
            "",
        ]
    lines += ["}", ""]
    return lines


# ---------------------------------------------------------------------------
# Markdown coverage emission
# ---------------------------------------------------------------------------


def _md(text: str) -> str:
    return text.replace("\\", "\\\\").replace("|", "\\|").replace("\r", " ").replace("\n", " ").strip()


def emit_coverage(full: ReadModel, schema: dict) -> str:
    lines = [
        f"<!-- <auto-generated> DO NOT EDIT. Source: {SOURCE_RELDIR}; regenerate with {GENERATOR_RELPATH}. </auto-generated> -->",
        "",
        "# ReadModel coverage",
        "",
        "Canonical semantic read-model declarations from `extensions/readmodel/src` and the",
        "C# bindings generated from them. This table is generated; do not edit it by hand.",
        "",
        "## Summary",
        "",
        "| Property | Value |",
        "| --- | --- |",
        f"| ReadModel version | `{full.version}` (major `{full.major}`) |",
        f"| Schema SHA-256 | `{schema['schema_hash']}` |",
        f"| Domains | {len(full.domains)} |",
        f"| Models | {len(full.models)} |",
        f"| Fields | {len(schema['fields'])} |",
        f"| Optional fields | {sum(1 for f in schema['fields'] if f['optional'])} (per-field companion status; aggregate `status` stays `Present` when required fields succeed) |",
        f"| Value newtypes | {len(full.newtypes)} |",
        f"| Enums | {len(full.enums)} ({sum(len(e.values) for e in full.enums)} values) |",
        f"| Rust generated outputs | `{RUST_GENERATED_RELDIR}/` (`mod.rs`, `source_table.rs`, `snapshots.rs`) |",
        "| Source mapping | one `@source` per field; closed families + explicit conversion semantics; route via generic `EngineReadPort`/`IReadModelPort` (R25/G11) |",
        f"| Generated C# project | `{BINDINGS_RELDIR}/Oreo.Extensions.Bindings.csproj` |",
        f"| Machine schema | `{SCHEMA_RELPATH}` |",
        "| Primary public read API | canonical live handles in `Oreo.Extensions.Bindings` (RFC 0002 R21/R22) |",
        "| Point-in-time DTOs | explicit secondary `<Canonical>Record` structs (do not auto-update) |",
        f"| Naming map | `{NAMING_MAP_RELPATH}` |",
        "| Generator helpers/descriptors/fake hosts | `internal` only, never public SDK surface |",
        "",
        "## Domains and fields",
        "",
    ]
    for domain in full.domains:
        lines.append(f"### `{domain.name}`")
        lines.append("")
        lines.append(_md(domain.doc))
        lines.append("")
        domain_models = [m for m in full.models if m.domain == domain.name]
        if not domain_models:
            lines.append("_No models declared in this domain yet._")
            lines.append("")
            continue
        for model in domain_models:
            lines.append(f"#### `{model.name}`")
            lines.append("")
            lines.append(f"Public API: live handle `{canonical_type_name(model.name)}`; point-in-time DTO: `{record_type_name(model.name)}`.")
            lines.append("")
            lines.append(_md(model.doc))
            lines.append("")
            lines.append("| Field id | Field | Type | C# type | C# property | Optional | Source (canonical) | Source family | Conversion | Documentation |")
            lines.append("| ---: | --- | --- | --- | --- | --- | --- | --- | --- | --- |")
            for field in model.fields:
                lines.append(
                    f"| {field.id} | `{field.name}` | `{field.type}` | `{field.csharp_type}` | "
                    f"`{field.cs_name}` | {'yes' if field.optional else 'no'} | `{_md(field.source.canonical)}` | {field.source.kind} | "
                    f"`{field.source.conversion}` | {_md(field.doc)} |"
                )
            lines.append("")
    lines += [
        "## Value newtypes",
        "",
        "| Type | Rust underlying | C# underlying | Documentation |",
        "| --- | --- | --- | --- |",
    ]
    for nt in full.newtypes:
        lines.append(f"| `{nt.name}` | `{nt.rust_type}` | `{nt.csharp_type}` | {_md(nt.doc)} |")
    lines += ["", "## Enums", ""]
    for en in full.enums:
        lines.append(f"### `{en.name}`")
        lines.append("")
        lines.append(_md(en.doc))
        lines.append("")
        lines.append("| Value | Numeric | Documentation |")
        lines.append("| --- | ---: | --- |")
        for value in en.values:
            lines.append(f"| `{value.name}` | {value.value} | {_md(value.doc)} |")
        lines.append("")
    return _finish(lines)


def emit_operation_coverage(full: OperationModel, schema: dict) -> str:
    by_class = {cls: [o for o in full.operations if o.cls == cls] for cls in SUPPORTED_CLASSES}
    primary_by_target = _primary_operations(full)
    primary_names = {o.name for ops in primary_by_target.values() for o in ops}
    primary_handles = {"Techno": "Oreo.Extensions.Techno", "House": "Oreo.Extensions.House"}

    def primary_param_type(p: OpParam) -> str:
        if p.type in SDK_SEMANTIC_ENUMS:
            return "MissionType"
        if p.type in ("ObjectId", "HouseId", "TypeId", "AnimTypeId", "CellRef", "WarheadRef"):
            return p.csharp_type
        return p.csharp_type

    lines = [
        f"<!-- <auto-generated> DO NOT EDIT. Source: {SOURCE_RELDIR}/{OPERATION_MODEL_MODULE}; regenerate with {GENERATOR_RELPATH}. </auto-generated> -->",
        "",
        "# Operation/EventModel coverage",
        "",
        "Canonical operation, command, query and hook/event/decision declarations from",
        f"`{SOURCE_RELDIR}/{OPERATION_MODEL_MODULE}` and the typed C# proxies/records generated",
        "from them. This table is generated; do not edit it by hand. Generation describes",
        "mechanical surface only: handwritten engine code owns every actual effect, queue/",
        "safe-point placement, authorization, replication/transport and hook callsite/timing.",
        "",
        "## Summary",
        "",
        "| Property | Value |",
        "| --- | --- |",
        f"| OperationModel version | `{full.version}` (major `{full.major}`) |",
        f"| Schema SHA-256 | `{schema['schema_hash']}` |",
        f"| Operations | {len(full.operations)} |",
        f"| LocalDeferredAction | {len(by_class['LocalDeferredAction'])} |",
        f"| ReplicatedPlayerCommand | {len(by_class['ReplicatedPlayerCommand'])} |",
        f"| ReadQuery | {len(by_class['ReadQuery'])} |",
        f"| Hooks/events/decisions | {len(full.hooks)} |",
        f"| Machine schema | `{OP_SCHEMA_RELPATH}` |",
        "",
        "## Mod-facing primary-handle API (RFC 0002 R27/G13/R28/G14)",
        "",
        "Normal mod code imports `Oreo.Extensions` only and uses the single approved primary",
        "domain handles `Oreo.Extensions.Techno` and `Oreo.Extensions.House` (declared `partial`",
        "in the SDK). The generator emits their read-only live properties (from the canonical",
        "ReadModel fields) and generated instance operations (from the OperationModel) directly",
        "into the SDK assembly (`Generated/Operations/DomainOperations.g.cs`). No host, port",
        "or static proxy argument is accepted or needed: generated operations resolve the live",
        "runtime ambiently (innermost live `ReadModelBridgeScope`, else the unique active",
        "runtime; unbound/closed/foreign/ambiguous scopes fail closed with typed `Refused`",
        "receipts and no host callback) and return generated typed receipts/results.",
        "",
        "| Primary handle | Generated instance operation | Returns |",
        "| --- | --- | --- |",
    ]
    for target in ("Techno", "House"):
        handle = primary_handles[target]
        for o in primary_by_target.get(target, []):
            args = [f"{_primary_param_type(p)} {p.param_name}{_primary_param_default(p)}" for p in o.params]
            ret = o.result_type if o.synchronous else o.receipt_type
            lines.append(f"| `{handle}` | `{o.name}({', '.join(args)})` | `{ret}` |")
            if target == "Techno" and o.name == "SetOwner":
                lines.append(f"| `{handle}` | `SetOwner(House owner)` (primary-handle convenience overload) | `{ret}` |")
    lines += [
        "",
        "### Generated read-only live properties (ReadModel projection)",
        "",
        "| Primary handle | Generated property | C# type | Canonical field | Legacy write compatibility |",
        "| --- | --- | --- | --- | --- |",
    ]
    for target in ("Techno", "House"):
        handle = primary_handles[target]
        for name, ctype, field, _expr, _optional, _block, setter, _note in SDK_PRIMARY_PROPERTY_SPECS.get(target, []):
            compat = "queued-setter shim (existing samples only)" if setter else "none (read-only)"
            lines.append(f"| `{handle}` | `{name}` | `{ctype}` | `{field}` | {compat} |")
    lines += [
        "",
        "### Low-level plumbing and remaining legacy surface",
        "",
        "Low-level generated plumbing — the `Oreo.Extensions.Bindings.*` handles and the",
        "static `LocalActionProxy` / `ReplicatedCommandProxy` / `ReadQueryProxy` classes",
        "with explicit `host` parameters — is marked `[EditorBrowsable(EditorBrowsableState.Never)]`",
        "and documented as `[EditorBrowsable(Never)]` advanced runtime/host/test plumbing; it is",
        "not the normal mod-author API.",
        "",
        "* All 15 LocalDeferredAction operations whose target is Techno or House, plus the",
        "  `GrantCredits` ReplicatedPlayerCommand on House, are generated typed-receipt",
        "  instance methods on the primary handles above; the old handwritten `void` verb",
        "  methods were removed from `TypedApi.cs` (callers ignoring the receipt still compile).",
        "* The three theme/context-level operations `SetVar`, `CreateObject` and",
        "  `DetonateWarhead` remain handwritten legacy wrappers on `ExtensionContext`",
        "  (`SetVariable`/`CreateObject`/`DetonateWarhead`, plus the variables indexer).",
        "* `ObjectType` (rule-table index handle) and `AnimType` remain legacy semantic",
        "  value wrappers; `ObjectType` has no live ReadModel-backed primary handle in this",
        "  slice. The generated canonical `Bindings.ObjectType` read handle is hidden plumbing.",
        "* `Techno` retains handwritten roster helpers (`TryGetPassenger`, `GetPassengers`),",
        "  `Ext<T>`, `TypeExt<T>`, `TryReadTypeText`; `House` retains index/equality only.",
        "",
        "### Remaining semantic-type audit (RFC 0002 R28/G14)",
        "",
        "The shared mod-facing semantic enums (`MissionType`, `VeterancyRank`,",
        "`ModifierStat`, `ModifierOp`) are declared once in the ReadModel contract and",
        "emitted once into the generated Bindings assembly under `Oreo.Extensions`",
        "(`Generated/Types/SemanticEnums.g.cs`). Generated Bindings records/operations",
        "and the SDK generated primary-handle members therefore use the same CLR enum",
        "types; there is no duplicate `Bindings.Operations.MissionType` or handwritten",
        "`TypedApi` enum.",
        "",
        "Migrated semantic surfaces:",
        "",
        "| Surface | Semantic type | Rejection / unknown-value behavior |",
        "| --- | --- | --- |",
        "| `Techno.SetMission(...)` generated primary-handle instance method | `Oreo.Extensions.MissionType` | `None`=255, undefined casts (32/100/254) and out-of-range values return typed `Refused/InvalidArgument` before any host callback |",
        "| `LocalActionProxy.SetMission`, `SetMissionOpRequest.Mission` | `Oreo.Extensions.MissionType` | generated `RequireAssignableEnum(mission, 0..=31)` throws `ArgumentOutOfRangeException`; only the internal `Unsigned8` codec casts to byte |",
        "| `Techno.Modify(...)` generated primary-handle instance method | `Oreo.Extensions.ModifierStat`, `Oreo.Extensions.ModifierOp` | undefined/out-of-range enum casts return typed `Refused/InvalidArgument` before the low-level proxy/host bridge |",
        "| `LocalActionProxy.Modify`, `ModifyOpRequest.Stat/Op` | `Oreo.Extensions.ModifierStat`, `Oreo.Extensions.ModifierOp` | generated guards require defined members in `38..=43` / `0..=2`; the handwritten bridge maps to raw stat/op ids only at the host boundary |",
        "| `Techno.Mission` / `TechnoRecord.Mission` / generated `Bindings.Techno.Mission` | `Oreo.Extensions.MissionType` | raw Host selector is validated against defined members; unknown raw (e.g. -1/32/254) yields `MissionStatus = InvalidArgument` with default `Sleep`, never a cast; SDK generated getter throws `InvalidOperationException` |",
        "| `Techno.Rank` / `TechnoRecord.Rank` / generated `Bindings.Techno.Rank` | `Oreo.Extensions.VeterancyRank` | raw Host rank is validated against 0/100/200; unknown raw yields `RankStatus = InvalidArgument` with default `Rookie`, never a cast; SDK generated getter throws `InvalidOperationException` |",
        "",
        "The following already-modeled surfaces are not yet migrated and remain",
        "documented debt for a later semantic-type slice:",
        "",
        "| Surface | Current type | Note |",
        "| --- | --- | --- |",
        "| `ObjectType` live read properties (`PassengerCapacity`, `Cost`, `Strength`, ...) | no primary live handle | canonical `Bindings.ObjectType` is hidden `[EditorBrowsable(Never)]` plumbing; future primary-handle slice |",
        "| `ExtensionContext.SetVariable`/`CreateObject`/`DetonateWarhead` | handwritten legacy wrappers | accept semantic `MapCell`/`ObjectType`/`House`; no generated receipt surface yet |",
        "| `FireWeapon.weapon_slot` | `int` selector 0 primary / 1 secondary | no enum (documented slot selector) |",
        "| `FireWeapon`/`Heal`/`Damage`/`Teleport`/`ConvertTo`/`PlayAnimation`/`AttachAnimation`/`Remove`/`Kill` | generated primary-handle instance methods | typed queued-only receipts; numeric amounts/coordinates remain numeric by contract |",
        "| `House.AddMoney`/`LaunchSuperWeapon`/`AllowType`/`GrantCredits` | generated primary-handle instance methods | typed receipts (`QueuedOnly` / `AcceptedTentative`) |",
        "| `CreateObject`/`DetonateWarhead`/`SetVar` primary calls | handwritten legacy wrappers on `ExtensionContext` | SDK `MapCell`/`ObjectType`/`House` handles; no generated receipt surface yet |",
        "| Remaining ReadModel enum-like fields (`Techno.Category`, `ArmorType`, `Facing`, `TurretFacing`, `MapCell.LandType`, `ZoneType`, ...) | raw `byte`/`int` in generated `Bindings.*` handles/records and generated primary properties | not yet modeled as shared semantic enums; listed here honestly as remaining debt |",
        "| Remaining numeric read fields (`Techno.Health`, `Ammo`, coordinates, percentages, ...) | numeric primitives (`int`/`long`/`uint`) | numeric by contract; not enum-backed |",
        "| Remaining operation numeric parameters (`Damage.amount`, `Heal.amount`, `SetVar.variable_id`, ...) | numeric primitives (`int`/`long`) | numeric by contract; not enum-backed |",
        "",
        "## Operations",
        "",
    ]
    for cls in SUPPORTED_CLASSES:
        ops = by_class[cls]
        lines += [f"### {cls}", ""]
        if not ops:
            lines += ["_No operations declared in this execution class yet._", ""]
            continue
        lines += [
            "| Op id | Name | Target | Schema | Receipt semantics | Authority | Capability | Proxy method | Mechanism | Documentation |",
            "| ---: | --- | --- | ---: | --- | --- | --- | --- | --- | --- |",
        ]
        for o in ops:
            mechanism = (
                f"`DirectHostAction` raw action {o.mechanism.raw_action}: target→`{o.mechanism.target_encoding}`, "
                f"{o.mechanism.value_operand}→`{o.mechanism.value_encoding}`"
                if o.mechanism is not None else "handwritten host bridge"
            )
            lines.append(
                f"| {o.id} | `{o.name}` | {o.target} | {o.schema_version} | {o.receipt} | {o.authority} | `{o.capability}` | "
                f"`{o.proxy_class}.{o.proxy_method}` | {mechanism} | {_md(o.doc)} |"
            )
        lines.append("")
        for o in ops:
            lines += [
                f"#### `{o.name}` (op id {o.id})",
                "",
                _md(o.doc),
                "",
                "| Binding | Generated member |",
                "| --- | --- |",
                f"| Request | `{o.request_type}` |",
                f"| Receipt | {('`' + o.receipt_type + '`') if not o.synchronous else '_none (synchronous query)_'} |",
                f"| Result | `{o.result_type}` |",
                f"| Host boundary | `{o.host_interface}.{o.host_method}` |",
                f"| Typed proxy | `{o.proxy_class}.{o.proxy_method}` |",
                *(
                    [f"| Mod-facing primary-handle method | `{primary_handles[o.target]}.{o.name}(...)` (generated) |"]
                    if o.name in primary_names else []
                ),
                f"| Parameter descriptors | `{o.params_type}.All` |",
                "",
            ]
            if o.mechanism is not None:
                lines += [
                    f"Mechanism binding: `{o.mechanism.raw_action}` (`DirectHostAction`); "
                    f"raw target `{o.mechanism.target_operand}` encoded as `{o.mechanism.target_encoding}`; "
                    f"raw value `{o.mechanism.value_operand}` encoded as `{o.mechanism.value_encoding}`.",
                    "",
                ]
            if o.returns_type is not None:
                lines += [
                    f"Return value: `{o.returns_type}` (`{o.returns_csharp_type}`) — {_md(o.returns_doc or '')}",
                    "",
                ]
            lines += [
                "| Param | Rust field | Type | C# type | Range | Required | Default | Documentation |",
                "| --- | --- | --- | --- | --- | --- | --- | --- |",
            ]
            for name, rtype, ctype, rng, required, default, doc in _op_param_rows(o):
                default_text = "" if default is None else f"`{default}`"
                lines.append(
                    f"| `{name}` | `{name}` | `{rtype}` | `{ctype}` | `{rng}` | {'yes' if required else 'no'} | {default_text} | {_md(doc)} |"
                )
            lines += [
                "",
                f"Receipt semantics: {_md(_op_receipt_semantics_text(o))}",
                "",
            ]
    lines += [
        "## Hooks, events and decisions",
        "",
        "| Hook id | Name | Kind | Category | Payload | Result | Callback | Documentation |",
        "| ---: | --- | --- | --- | --- | --- | --- | --- |",
    ]
    for h in full.hooks:
        result_type = f"`{h.result_type}`" if h.result_type else "_none (event)_"
        lines.append(
            f"| {h.id} | `{h.name}` | {h.kind} | {h.category} | `{h.payload_type}` | {result_type} | `{h.callback_type}` | {_md(h.doc)} |"
        )
    lines.append("")
    for h in full.hooks:
        lines += [f"### `{h.name}` (hook id {h.id}, {h.kind}, {h.category})", "", _md(h.doc), ""]
        lines += [
            f"Payload `{h.payload_type}`:",
            "",
            "| Field | Rust field | Type | C# type | Documentation |",
            "| --- | --- | --- | --- | --- |",
        ]
        if h.payload_fields:
            for f in h.payload_fields:
                lines.append(f"| `{f.cs_name}` | `{f.name}` | `{f.type}` | `{f.csharp_type}` | {_md(f.doc)} |")
        else:
            lines.append("| _none_ | | | | |")
        lines.append("")
        if h.result_fields is not None:
            lines += [
                f"Result `{h.result_type}` (decision hooks may edit these fields; the handwritten engine applies the chain outcome):",
                "",
                "| Field | Rust field | Type | C# type | Documentation |",
                "| --- | --- | --- | --- | --- |",
            ]
            for f in h.result_fields:
                lines.append(f"| `{f.cs_name}` | `{f.name}` | `{f.type}` | `{f.csharp_type}` | {_md(f.doc)} |")
            lines.append("")
        lines += [
            f"Callback: `{h.callback_type}` — "
            + ("`(payload, result)`; handwritten dispatch decides callsite, timing, ordering and chain semantics." if h.result_fields is not None else "`(payload)`; observational event, no result returned to the engine.")
            ,
            "",
        ]
        if h.is_generic_event:
            relay_text = (
                f" Generated object-extension relay `On{h.name}` receives the pristine raw payload after component callbacks (`{h.object_relay}`)."
                if h.object_relay else ""
            )
            lines += [
                f"Dispatch: generated `@dispatch {h.dispatch}` event runtime (raw wire struct `{h.wire}`, "
                + (f"legacy ref-call mirror `{h.legacy_call}`)." if h.legacy_call else "no legacy ref-call mirror.")
                + relay_text,
                "",
            ]
    lines += [
        "## Shared value types and enums",
        "",
        "| Type | Kind | Rust underlying | C# type | Documentation |",
        "| --- | --- | --- | --- | --- |",
    ]
    for nt in full.newtypes:
        lines.append(f"| `{nt.name}` | value newtype | `{nt.rust_type}` | `{nt.csharp_type}` | {_md(nt.doc)} |")
    for en in full.enums:
        lines.append(f"| `{en.name}` | enum | `{en.rust_repr}` | `{en.csharp_underlying}` | {_md(en.doc)} |")
    lines += ["", "### Enum values", ""]
    for en in full.enums:
        lines += [
            f"#### `{en.name}`",
            "",
            "| Value | Numeric | Documentation |",
            "| --- | ---: | --- |",
        ]
        for value in en.values:
            lines.append(f"| `{value.name}` | {value.value} | {_md(value.doc)} |")
        lines.append("")
    return _finish(lines)


def emit_naming_map(full: ReadModel, schema: dict) -> str:
    """Central R21/R22 naming and live-read semantics map."""
    lines = [
        f"<!-- <auto-generated> DO NOT EDIT. Source: {GENERATOR_RELPATH} central naming configuration; regenerate with {GENERATOR_RELPATH}. </auto-generated> -->",
        "",
        "# ReadModel canonical naming map (RFC 0002 R21/R22)",
        "",
        "This is the single approved mapping from internal Rust ReadModel model names to the",
        "generated public C# surface. The Rust names (`*Snapshot`) are internal contract names;",
        "they are **never** emitted as public C# type names. The generator's central",
        "`CANONICAL_TYPE_NAMES` / `HANDLE_FIELDS` configuration is the only place the mapping is",
        "declared, and generation fails on any missing entry or generated-name collision.",
        "",
        "## Model -> canonical public type -> secondary DTO",
        "",
        "| Rust ReadModel model (internal contract) | Domain | Canonical public live-handle type (`Oreo.Extensions.Bindings`) | Secondary point-in-time DTO | Live-handle fields |",
        "| --- | --- | --- | --- | --- |",
    ]
    for model in full.models:
        canonical = canonical_type_name(model.name)
        record = record_type_name(model.name)
        handles = ", ".join(f"`{name}`" for name in handle_field_names(model))
        lines.append(f"| `{model.name}` | `{model.domain}` | `{canonical}` | `{record}` | {handles} |")
    lines += [
        "",
        f"ReadModel version `{full.version}` (major `{full.major}`). The schema SHA-256 is recorded in `{SCHEMA_RELPATH}`.",
        "",
        "## Live reads vs point-in-time copies (R22)",
        "",
        "* **Read-only is about C# authority, not frozen engine state.** The engine mutates health, ammo, mission, transport, timers and cached metadata continuously.",
        "* **Canonical live handle** (`Techno`, `House`, `ObjectType`, `MapCell`, `Weapon`, `Projectile`, `Anim`, `SuperWeapon`, `ConfigSection`, `Transport`, `Art`): stores only the stable semantic handle. Every non-handle property performs a live read of the current authoritative value at the access point through the internal provider boundary; it is never cached and is not documented as constant.",
        "* **`ReadState()` / `ToRecord()`** on a live handle returns the explicit `<Canonical>Record` DTO: a point-in-time copy frozen at the read time that does **not** auto-update. Reading the same property later requires another live read or another `ReadState()` call.",
        "* **No public setters or raw pointers.** Generated canonical handles expose read-only properties only. C# writes go through generated operations/commands (`LocalDeferredAction`, `ReplicatedPlayerCommand`) or hook decision results; handwritten engine code owns the actual effect, queue/safe-point, replication and timing rules.",
        "* **Generic port, not per-field provider.** Generated live handles call generated fillers through the internal generic `IReadModelPort` (`ReadModelRuntime.Port`) and closed source descriptors; there is no `IReadModelProvider` with per-model methods. Until an engine adapter port is bound, live reads return a record with `ReadStatus.HostUnavailable` and default values. Nothing here claims real engine integration is complete.",
        "",
        "## Optional fields (R7)",
        "",
        "A non-status data field may declare `/// @optional` in its Rust ReadModel doc tag block. Optional fields must also declare a following `/// @status_of <field>` `ReadStatus` companion storage field (for example `pub turret_facing_status: ReadStatus`); companion storage is not an independent model field and carries no field id or `@source`. Each `@optional` field is reported as `optional: true` in the machine schema, Rust `FieldSource.optional`, C# `FieldDescriptor.Optional` and the coverage table.",
        "",
        "* Optional read failures (including `Unsupported`, `Missing`, `Overflow` or conversion failure) do **not** abort the snapshot: the field value is the default/zero value and its companion `*_status` / `<Field>Status` carries the actual non-Present status. Optional success records `Present`.",
        "* The aggregate snapshot `status` is `Present` when every required field succeeded, even if some optional field statuses are non-Present. A consumer must inspect the companion status before treating an optional value as authoritative; the default stored value is never a successful read.",
        "* If a required field fails, the existing all-or-nothing fallback is retained: aggregate `status` is that failure, handle identity is preserved, data values are defaults and optional companion statuses also carry that failure status.",
        "* Required fields remain required; optionality is never inferred from a `deferred` source or a default value. `target`, `computed`, status fields and live-handle fields cannot be optional.",
        "",
        "## Public vs internal generated surface",
        "",
        "| Surface | Visibility | Members |",
        "| --- | --- | --- |",
        "| Canonical domain live handles | `public` | " + ", ".join(f"`{canonical_type_name(m.name)}`" for m in full.models) + " |",
        "| Point-in-time DTOs | `public` (explicit secondary names) | " + ", ".join(f"`{record_type_name(m.name)}`" for m in full.models) + " |",
        "| Semantic handles and status | `public` | " + ", ".join(f"`{nt.name}`" for nt in full.newtypes) + ", `ReadStatus` |",
        "| Operation requests/receipts/results, host interfaces, typed proxies, hook payload/result records, callback delegates, hook ids and operation enums | `public` | `Generated/Operations/*.g.cs`, `Generated/Events/Hooks.g.cs` (`HookIds`) |",
        "| Field id tables | `internal` | `<Record>Fields` |",
        "| Descriptors and contract self-checks | `internal` | `ModelDescriptor`, `FieldDescriptor`, `ReadModelDescriptors`, `ReadModelContract`, `OperationContract`, `OperationDescriptor`, `ParamDescriptor`, `HookDescriptor` |",
        "| Generic read port, router, fillers and fake hosts | `internal` (test-only scaffolding) | `IReadModelPort`, `ReadModelRuntime`, `ReadModelFillers`, `ReadModelPortRouter`, `ReadSlotReader`, `ValueSlot`, `ReadTarget`, `FakeReadModelPort`, `Fake<Record>Host`, `FakeLocalActionHost`, `FakeReplicatedCommandHost`, `FakeReadQueryHost` |",
        "| Operation ids, param tables, descriptors, guards and hook descriptors | `internal` | `LocalActionIds`, `LocalActionDescriptors`, `ReplicatedCommandIds`, `ReplicatedCommandDescriptors`, `ReadQueryIds`, `ReadQueryDescriptors`, `HookDescriptors`, `*OpParams`, `OperationGuards` |",
        "",
        "## Collision and naming rules",
        "",
        "* Every Rust model must have exactly one entry in `CANONICAL_TYPE_NAMES`; the canonical name must be PascalCase, must not end in `Snapshot`, `Record` or `Data`, and must be unique across all generated public read types.",
        "* The secondary DTO is always `<Canonical>Record`; it must not collide with a canonical type, newtype, enum or internal helper name.",
        "* No generated public read type may be named `*Snapshot` or reuse an internal helper name; `--check` and the architecture tests enforce this.",
        "* Rust model names (`TechnoSnapshot`, ...) remain in the machine schema and internal descriptor tables for traceability, never as mod-facing C# types.",
        "* **Bootstrap overlap (temporary):** Phase 2 generated primary-handle inventory projections and full-surface members extend the handwritten mod-facing `Oreo.Extensions.Techno`, `Oreo.Extensions.House`, etc. handles (or add ambient handles) as `partial` types under `extensions/src/Oreo.Extensions.Sdk/Generated/`; the handwritten bootstrap surface has not been removed. Generated canonical `Oreo.Extensions.Bindings.Techno`, `Oreo.Extensions.Bindings.House`, etc. remain the low-level runtime plumbing under `Oreo.Extensions.Bindings`. Mod code should import only the namespace it intends to use. This overlap is tracked in the migration matrix and is not a second generated type.",
        "",
        "## Generic source-routed adapter (R25/G11)",
        "",
        "Every field declares one closed `@source` mapping (`target`, `reader`, `type_field`, `weapon_field`, `warhead_field`, `projectile_field`, `anim_field`, `map_cell_field`, `art_presence`, `house_credits`, `constant`, `custom`, `deferred`, `computed`) with explicit conversion semantics. Generated Rust fillers (`extensions/readmodel/src/generated/`) route fields through the handwritten lightweight `Adapter` and generic `EngineReadPort`; generated C# fillers route through the internal generic `IReadModelPort`. There are no per-field or per-model handwritten provider methods. Fields with no exported generic read path are explicitly `deferred` and yield `Unsupported`, never a silent zero. Only genuine adapter-derivable gaps register a small custom source function in the adapter registry. Engine host/port binding and SDK forwarding remain separate integration work; no engine binary or real client is touched by this generator.",
        "",
    ]
    return _finish(lines)


def _snake_from_pascal(name: str) -> str:
    step1 = re.sub(r"(.)([A-Z][a-z]+)", r"\1_\2", name)
    return re.sub(r"([a-z0-9])([A-Z])", r"\1_\2", step1).lower()


def _rust_model_stem(model: Model) -> str:
    return _snake_from_pascal(canonical_type_name(model.name))


def _rust_source_table_name(model: Model) -> str:
    return _rust_model_stem(model).upper() + "_FIELD_SOURCES"


def _rust_conv(conversion: str) -> str:
    return "".join(part[:1].upper() + part[1:] for part in conversion.split("_"))


def _rust_source_expr(source: FieldSource) -> str:
    conv = _rust_conv(source.conversion)
    if source.kind == "target":
        return f'SourceSpec::target("{source.arg}")'
    if source.kind == "reader":
        return f"SourceSpec::reader({source.arg}, Conversion::{conv})"
    if source.kind == "type_field":
        variant = "".join(part[:1].upper() + part[1:] for part in source.arg.split("_"))
        return f"SourceSpec::type_field(TypeField::{variant}, Conversion::{conv})"
    if source.kind == "art_presence":
        variant = "".join(part[:1].upper() + part[1:] for part in source.arg.split("_"))
        return f"SourceSpec::art_presence(ArtField::{variant}, Conversion::{conv})"
    if source.kind == "weapon_field":
        variant = "".join(part[:1].upper() + part[1:] for part in source.arg.split("_"))
        return f"SourceSpec::weapon_field(WeaponField::{variant}, Conversion::{conv})"
    if source.kind == "warhead_field":
        variant = "".join(part[:1].upper() + part[1:] for part in source.arg.split("_"))
        return f"SourceSpec::warhead_field(WarheadField::{variant}, Conversion::{conv})"
    if source.kind == "projectile_field":
        variant = "".join(part[:1].upper() + part[1:] for part in source.arg.split("_"))
        return f"SourceSpec::projectile_field(ProjectileField::{variant}, Conversion::{conv})"
    if source.kind == "anim_field":
        variant = "".join(part[:1].upper() + part[1:] for part in source.arg.split("_"))
        return f"SourceSpec::anim_field(AnimField::{variant}, Conversion::{conv})"
    if source.kind == "map_cell_field":
        variant = "".join(part[:1].upper() + part[1:] for part in source.arg.split("_"))
        return f"SourceSpec::map_cell_field(MapCellField::{variant}, Conversion::{conv})"
    if source.kind == "house_credits":
        return "SourceSpec::house_credits()"
    if source.kind == "constant":
        variant = "".join(part[:1].upper() + part[1:] for part in source.arg.split("_"))
        return f"SourceSpec::constant(ConstantName::{variant}, Conversion::{conv})"
    if source.kind == "roster_slot":
        return f'SourceSpec::roster_slot("{source.arg}", Conversion::{conv})'
    if source.kind == "custom":
        return f'SourceSpec::custom({source.custom_id}, "{source.arg}", Conversion::{conv})'
    if source.kind == "deferred":
        return f'SourceSpec::deferred("{source.arg}", Conversion::{conv})'
    if source.kind == "computed":
        return f'SourceSpec::computed("{source.arg}")'
    raise GeneratorError(f"cannot emit Rust source descriptor for kind '{source.kind}'")


def emit_rust_source_table(full: ReadModel, schema: dict) -> str:
    """Emits generated Rust field source descriptors for every model."""
    lines = [
        _header("generated/source_table"),
        "//! Generated source metadata tables for the ReadModel snapshot fillers (RFC 0002 R25/G11).",
        "//! Every declared model field appears in stable field-id order with its closed",
        "//! source family, argument and conversion semantics.",
        "",
        "use crate::provider::{",
        "    AnimField, ArtField, ConstantName, Conversion, FieldSource, MapCellField, ModelSource,",
        "    ProjectileField, SourceSpec, TypeField, WarheadField, WeaponField,",
        "};",
        "",
    ]
    for model in full.models:
        table = _rust_source_table_name(model)
        lines += [
            f"/// Source descriptors for every field of `{model.name}` in stable field-id order.",
            f"pub static {table}: &[FieldSource] = &[",
        ]
        for field in model.fields:
            field_expr = (
                f'FieldSource::new("{model.name}", "{field.name}", {field.id}, '
                f"{_rust_source_expr(field.source)})"
            )
            if field.optional:
                field_expr += ".optional()"
            lines.append(f"    {field_expr},")
        lines += ["];", ""]
    lines += [
        "/// Every declared ReadModel model and its field source descriptors, in declaration order.",
        "pub static MODEL_SOURCES: &[ModelSource] = &[",
    ]
    for model in full.models:
        lines.append(f'    ModelSource {{ model: "{model.name}", fields: {_rust_source_table_name(model)} }},')
    lines += ["];", ""]
    return _finish(lines)


def _rust_read_expr(field: Field, full: ReadModel, model: Model) -> str:
    router = f"adapter.read_slot(&target, &{_rust_source_table_name(model)}[{field.id}].source)"
    readers = {
        "u8": "to_u8", "u16": "to_u16", "u32": "to_u32", "u64": "to_u64",
        "i8": "to_i8", "i16": "to_i16", "i32": "to_i32", "i64": "to_i64",
        "f64": "to_f64", "bool": "to_bool",
    }
    if field.type in readers:
        return f"{router}.{readers[field.type]}()?"
    enums = {en.name: en for en in full.enums}
    if field.type in enums:
        # Semantic enum fields validate the raw integer against the declared
        # members; unknown raw values become InvalidArgument, never a cast.
        helper = "decode_semantic_" + _snake_from_pascal(field.type)
        return f"{helper}({router}.to_i64()?)?"
    newtypes = {nt.name: nt for nt in full.newtypes}
    if field.type in newtypes:
        underlying = newtypes[field.type].rust_type
        if underlying not in readers:
            raise GeneratorError(f"generated Rust filler cannot decode newtype underlying '{underlying}' ({field.type})")
        return f"{field.type}({router}.{readers[underlying]}()?)"
    raise GeneratorError(f"generated Rust filler cannot decode field type '{field.type}' on {model.name}.{field.name}")


def _rust_default_expr(field: Field, full: ReadModel) -> str:
    if field.type == "bool":
        return "false"
    if field.type in ("f32", "f64"):
        return "0.0"
    enums = {en.name: en for en in full.enums}
    if field.type in enums:
        en = enums[field.type]
        zero = next((value for value in en.values if value.value == 0), en.values[0])
        return f"{field.type}::{zero.name}"
    newtypes = {nt.name: nt for nt in full.newtypes}
    if field.type in newtypes:
        return f"{field.type}(0)"
    return "0"


def _rust_target_ctor(model: Model) -> str:
    handles = _handle_fields(model)
    names = [field.name for field in handles]
    if set(names) == {"cell_x", "cell_y"}:
        return "ReadTarget::cell(cell_x, cell_y)"
    if len(handles) != 1:
        raise GeneratorError(f"generated Rust collect cannot build target for {model.name} handles {names}")
    handle = handles[0]
    if handle.name == "subject":
        return "ReadTarget::subject(subject.0)"
    if handle.name == "type_name_hash":
        return f"ReadTarget::type_hash({handle.name})"
    if handle.name == "house_id":
        return "ReadTarget::house(house_id.0)"
    if handle.name == "section_name_hash":
        return f"ReadTarget::section({handle.name})"
    raise GeneratorError(f"generated Rust collect cannot build target for {model.name}.{handle.name}")


def _rust_fallback_expr(field: Field, full: ReadModel, handle_names: set[str]) -> str:
    if field.type == "ReadStatus":
        return "status"
    if field.name not in handle_names:
        return _rust_default_expr(field, full)
    newtypes = {nt.name: nt for nt in full.newtypes}
    if field.name == "type_name_hash":
        return "target.type_name_hash" if field.type not in newtypes else f"{field.type}(target.type_name_hash)"
    if field.name == "section_name_hash":
        return "target.section_name_hash" if field.type not in newtypes else f"{field.type}(target.section_name_hash)"
    if field.name == "cell_x":
        return "target.cell_x"
    if field.name == "cell_y":
        return "target.cell_y"
    if field.name == "subject":
        return f"{field.type}(target.subject)"
    if field.name == "house_id":
        return f"{field.type}(target.house_id)"
    raise GeneratorError(f"generated Rust fallback cannot map target arg '{field.source.arg}' for {field.name}")


def emit_rust_snapshots(full: ReadModel, schema: dict) -> str:
    """Emits generated Rust snapshot fillers and batch collectors using the generic adapter."""
    used_newtypes = sorted({
        field.type for model in full.models for field in model.fields
        if field.type not in PRIMITIVES and field.type != "ReadStatus"
    })
    imports = used_newtypes + [model.name for model in full.models] + ["ReadStatus"]
    lines = [
        _header("generated/snapshots"),
        "//! Generated snapshot fillers and batch collectors over the generic source-routed adapter (RFC 0002 R25/G11).",
        "//! Fillers contain no engine access and no handwritten provider logic: each field is",
        "//! routed through `Adapter::read_slot` using its generated `FieldSource` descriptor.",
        "",
        "use crate::generated::source_table::{",
    ]
    for model in full.models:
        lines.append(f"    {_rust_source_table_name(model)},")
    lines += [
        "};",
        "use crate::provider::{Adapter, ReadTarget};",
        f"use crate::{{{', '.join(imports)}}};",
        "",
    ]
    enum_names = {en.name for en in full.enums}
    used_enums = sorted({
        field.type for model in full.models for field in model.fields
        if field.type in enum_names and field.type != "ReadStatus"
    })
    for enum_name in used_enums:
        en = next(en for en in full.enums if en.name == enum_name)
        helper = "decode_semantic_" + _snake_from_pascal(enum_name)
        lines += [
            f"/// Validates a raw engine integer as a defined `{enum_name}` member; unknown raw values report `InvalidArgument` and are never cast.",
            f"fn {helper}(raw: i64) -> Result<{enum_name}, ReadStatus> {{",
            "    match raw {",
        ]
        for value in en.values:
            lines.append(f"        {value.value} => Ok({enum_name}::{value.name}),")
        lines += [
            "        _ => Err(ReadStatus::InvalidArgument),",
            "    }",
            "}",
            "",
        ]
    for model_index, model in enumerate(full.models):
        record = model.name
        stem = _rust_model_stem(model)
        handles = _handle_fields(model)
        handle_names = {field.name for field in handles}
        lines += [
            f"/// Fills one `{record}` from the generic source router. A failed required field keeps handle",
            f"/// identity, defaults the remaining values and reports that failure as the aggregate status.",
            f"/// A failed `@optional` field instead stores its own non-Present `*_status` with a default",
            f"/// value and does not abort the snapshot; aggregate `status` stays `Present` when all",
            f"/// required fields succeeded.",
            f"pub fn fill_{stem}(adapter: &Adapter<'_>, target: ReadTarget) -> {record} {{",
            f"    match decode_{stem}(adapter, target) {{",
            "        Ok(snapshot) => snapshot,",
            f"        Err(status) => fallback_{stem}(target, status),",
            "    }",
            "}",
            "",
            f"fn decode_{stem}(adapter: &Adapter<'_>, target: ReadTarget) -> Result<{record}, ReadStatus> {{",
        ]
        for field in model.fields:
            if field.type == "ReadStatus":
                continue
            if _is_array(field):
                length = field.array_len
                companion = field.array_status_companion
                descriptor = f"{_rust_source_table_name(model)}[{field.id}].source"
                lines += [
                    f"    let mut {field.name} = [{field.type}(0); {length}];",
                    f"    let mut {companion} = [ReadStatus::Missing; {length}];",
                    f"    let roster_limit = passenger_count.min(slot_count).min({length}u32);",
                    "    for roster_index in 0..roster_limit as usize {",
                    f"        let roster_slot = adapter.read_roster_slot(&target, &{descriptor}, roster_index as u32);",
                    "        if roster_slot.status != ReadStatus::Present {",
                    f"            {companion}[roster_index] = roster_slot.status;",
                    "            continue;",
                    "        }",
                    "        match roster_slot.to_u64() {",
                    f"            Ok(value) => {{ {field.name}[roster_index] = {field.type}(value); {companion}[roster_index] = ReadStatus::Present; }}",
                    f"            Err(status) => {companion}[roster_index] = status,",
                    "        }",
                    "    }",
                ]
                continue
            read_expr = _rust_read_expr(field, full, model)
            if field.optional:
                newtype_names = {nt.name for nt in full.newtypes}
                if field.type in newtype_names:
                    # A newtype read is `Wrapper(adapter.read_slot(..).to_u64()?)`;
                    # for an optional field keep the wrapper in the Result mapping
                    # so the failed status/default pair is produced by the match.
                    prefix = f"{field.type}("
                    if not (read_expr.startswith(prefix) and read_expr.endswith("?)")):
                        raise GeneratorError(
                            f"generated Rust optional newtype read for {model.name}.{field.name} has an unexpected shape"
                        )
                    read_expr = read_expr[len(prefix):-2] + f".map({field.type})"
                else:
                    if not read_expr.endswith("?"):
                        raise GeneratorError(f"generated Rust optional read for {model.name}.{field.name} must end with '?'")
                    read_expr = read_expr[:-1]
                default = _rust_default_expr(field, full)
                lines += [
                    f"    let ({field.name}, {field.name}_status) = match {read_expr} {{",
                    f"        Ok(value) => (value, ReadStatus::Present),",
                    f"        Err(status) => ({default}, status),",
                    "    };",
                ]
            else:
                lines.append(f"    let {field.name} = {read_expr};")
        lines.append(f"    Ok({record} {{")
        for field in model.fields:
            if field.type == "ReadStatus":
                lines.append("        status: ReadStatus::Present,")
            else:
                lines.append(f"        {field.name},")
                if field.optional:
                    lines.append(f"        {field.name}_status,")
                if field.array_status_companion:
                    lines.append(f"        {field.array_status_companion},")
        lines += ["    })", "}", ""]
        lines += [
            f"fn fallback_{stem}(target: ReadTarget, status: ReadStatus) -> {record} {{",
            f"    {record} {{",
        ]
        for field in model.fields:
            if _is_array(field):
                lines.append(f"        {field.name}: [{field.type}(0); {field.array_len}],")
                lines.append(f"        {field.array_status_companion}: [status; {field.array_len}],")
            else:
                lines.append(f"        {field.name}: {_rust_fallback_expr(field, full, handle_names)},")
                if field.optional:
                    lines.append(f"        {field.name}_status: status,")
        lines += ["    }", "}", ""]
        handle_params = ", ".join(f"{field.name}: {field.type}" for field in handles)
        lines += [
            f"/// Collects one `{record}` for the given stable handle(s) in a single adapter call.",
            f"pub fn collect_{stem}(adapter: &Adapter<'_>, {handle_params}) -> {record} {{",
            f"    fill_{stem}(adapter, {_rust_target_ctor(model)})",
            "}",
            "",
        ]
        if len(handles) == 1:
            handle = handles[0]
            lines += [
                f"/// Batch-collects `{record}` values for many handles through one generated batch call.",
                f"pub fn collect_{stem}_batch(adapter: &Adapter<'_>, handles: &[{handle.type}]) -> Vec<{record}> {{",
                f"    handles.iter().map(|{handle.name}| collect_{stem}(adapter, *{handle.name})).collect()",
                "}",
                "",
            ]
        else:
            tuple_type = "(" + ", ".join(field.type for field in handles) + ")"
            params = ", ".join(field.name for field in handles)
            lines += [
                f"/// Batch-collects `{record}` values for many handle tuples through one generated batch call.",
                f"pub fn collect_{stem}_batch(adapter: &Adapter<'_>, handles: &[{tuple_type}]) -> Vec<{record}> {{",
                f"    handles.iter().map(|&({params})| collect_{stem}(adapter, {params})).collect()",
                "}",
                "",
            ]
        if model_index + 1 < len(full.models):
            lines.append("")
    return _finish(lines)


def emit_rust_generated_mod(full: ReadModel, schema: dict, include_inventory: bool = False) -> str:
    """Emits the generated Rust module wiring."""
    lines = [
        _header("generated/mod"),
        "//! Generator-owned Rust source descriptors and snapshot fillers (RFC 0002 R25/G11).",
        "//! Do not add handwritten code here; put adapter logic in `crate::provider`.",
        "",
        "pub mod snapshots;",
        "pub mod source_table;",
    ]
    if include_inventory:
        lines.append("pub mod inventory_model;")
    lines.append("")
    return _finish(lines)


# ---------------------------------------------------------------------------
# Rendering, writing and checking
# ---------------------------------------------------------------------------


def render_outputs(
    full: ReadModel,
    operations: OperationModel,
    inventory: dict | None = None,
    overlay: dict | None = None,
    inventory_digest: str = "",
    overlay_digest: str = "",
    *,
    include_full_surface: bool = False,
    full_surface_spec_path: Path | str | None = None,
    repo_root: Path | str | None = None,
) -> dict[str, str]:
    """Renders every generated artifact (ReadModel + Operation/EventModel) in memory."""
    schema = build_schema(full)
    operation_schema = build_operation_schema(operations)
    outputs: dict[str, str] = {}
    outputs[SCHEMA_RELPATH] = json.dumps(schema, indent=2, ensure_ascii=True) + "\n"
    outputs[DOCS_RELPATH] = emit_coverage(full, schema)
    outputs[NAMING_MAP_RELPATH] = emit_naming_map(full, schema)
    outputs[OP_SCHEMA_RELPATH] = json.dumps(operation_schema, indent=2, ensure_ascii=True) + "\n"
    outputs[OP_DOCS_RELPATH] = emit_operation_coverage(operations, operation_schema)
    outputs[f"{GENERATED_RELDIR}/Ids.g.cs"] = emit_ids(full, schema)
    outputs[f"{GENERATED_RELDIR}/Status.g.cs"] = emit_status(full, schema)
    if any(en.name in SHARED_SEMANTIC_ENUM_NAMES for en in full.enums):
        outputs[SEMANTIC_ENUMS_RELPATH] = emit_semantic_enums(full, schema)
    outputs[f"{GENERATED_RELDIR}/ReadModelProvider.g.cs"] = emit_readmodel_provider(full, schema)
    outputs[f"{GENERATED_RELDIR}/ReadModelFillers.g.cs"] = emit_csharp_fillers(full, schema)
    outputs[f"{GENERATED_RELDIR}/ReadModelBatch.g.cs"] = emit_csharp_batch(full, schema)
    outputs[f"{GENERATED_RELDIR}/ModelDescriptors.g.cs"] = emit_descriptors(full, schema)
    outputs[f"{GENERATED_RELDIR}/ReadModelContractStubs.g.cs"] = emit_contract_stubs(full, schema, operations, operation_schema)
    for model in full.models:
        outputs[f"{GENERATED_RELDIR}/{model.domain}/{canonical_type_name(model.name)}.g.cs"] = emit_canonical(model, full, schema)
        outputs[f"{GENERATED_RELDIR}/{model.domain}/{record_type_name(model.name)}.g.cs"] = emit_record(model, full, schema)
    outputs[f"{GENERATED_RELDIR}/Operations/Common.g.cs"] = emit_operation_common(operations, operation_schema)
    for cls, meta in _OP_GROUP_META.items():
        group_ops = [o for o in operations.operations if o.cls == cls]
        file_name = meta["file"][0].upper() + meta["file"][1:] + ".g.cs"
        outputs[f"{GENERATED_RELDIR}/Operations/{file_name}"] = emit_operation_group(cls, group_ops, operations, operation_schema)
    outputs[f"{GENERATED_RELDIR}/Events/Hooks.g.cs"] = emit_hooks(operations, operation_schema)
    outputs[f"{SDK_GENERATED_RELDIR}/Events/HookDispatch.g.cs"] = emit_generated_sdk_hooks(operations)
    outputs[f"{SDK_GENERATED_RELDIR}/Operations/DomainOperations.g.cs"] = emit_sdk_domain_operations(operations)
    if any(o.cls == "ReadQuery" for o in operations.operations):
        outputs[f"{SDK_GENERATED_RELDIR}/Operations/ReadQueryOperations.g.cs"] = emit_sdk_read_query_operations(operations)
    outputs[f"{RUST_GENERATED_RELDIR}/mod.rs"] = emit_rust_generated_mod(full, schema, include_inventory=inventory is not None)
    outputs[f"{RUST_GENERATED_RELDIR}/source_table.rs"] = emit_rust_source_table(full, schema)
    outputs[f"{RUST_GENERATED_RELDIR}/snapshots.rs"] = emit_rust_snapshots(full, schema)
    if inventory is not None:
        if overlay is None:
            raise GeneratorError("inventory rendering requires an overlay")
        inventory_outputs = inventory_gen.render_inventory(
            inventory,
            overlay,
            inventory_digest,
            overlay_digest,
            generated_reldir=GENERATED_RELDIR,
            rust_generated_reldir=RUST_GENERATED_RELDIR,
        )
        outputs.update(inventory_outputs)
        # RFC 0002 R29/G15 primary-handle projection: project ONLY executable
        # inventory-model fields through the executable internal runtime readers
        # into the SDK's mod-facing primary handles. The inventory layer remains
        # internal Bindings plumbing; public signatures stay free of Bindings types.
        outputs.update(
            primary_handles_gen.render_primary_handles(
                outputs[inventory_gen.INVENTORY_SCHEMA_RELPATH],
                inventory_outputs[f"{GENERATED_RELDIR}/Inventory/InventoryBatch.g.cs"],
                existing_outputs=outputs,
                sdk_generated_reldir=f"{SDK_GENERATED_RELDIR}/PrimaryHandles",
                batch_rel=f"{GENERATED_RELDIR}/Inventory/InventoryBatch.g.cs",
            )
        )
        if include_full_surface:
            # Full-surface generic accessor projection (specs/readmodel/full-surface.v1.json).
            # Legacy/inventory/primary outputs above are passed as existing outputs so
            # generated members never redeclare an existing primary-handle member.
            root_path = Path(repo_root) if repo_root is not None else ROOT
            spec_path = (
                Path(full_surface_spec_path)
                if full_surface_spec_path is not None
                else root_path / "specs" / "readmodel" / "full-surface.v1.json"
            )
            if not spec_path.is_file():
                raise GeneratorError(f"full-surface spec not found: {spec_path}")
            outputs.update(
                full_surface_gen.render_full_surface(
                    spec_path.read_text(encoding="utf-8"),
                    inventory,
                    existing_outputs=outputs,
                    repo_root=root_path,
                )
            )
    return outputs


def _full_surface_spec_for(inventory_path: Path | str | None, root: Path | str | None = None) -> Path | None:
    """Returns the full-surface accessor spec that applies to an inventory input.

    A spec applies only when it sits next to the inventory file (production
    ``specs/readmodel`` layout or an explicit fixture pair), or when the
    inventory is the repository's production ``inventory.full.v1.json``.
    Small fixture inventories therefore keep their historical output set.
    """
    if inventory_path is None:
        return None
    root_path = Path(root) if root is not None else ROOT
    inv = Path(inventory_path).resolve()
    sibling = inv.parent / "full-surface.v1.json"
    if sibling.is_file():
        return sibling
    production = (root_path / "specs" / "readmodel" / "inventory.full.v1.json").resolve()
    if inv == production:
        candidate = root_path / "specs" / "readmodel" / "full-surface.v1.json"
        if candidate.is_file():
            return candidate
    return None


def generate_outputs(
    model_dir: Path | str,
    inventory_path: Path | str | None = None,
    overlay_path: Path | str | None = None,
    *,
    include_full_surface: bool | None = None,
    full_surface_spec_path: Path | str | None = None,
    repo_root: Path | str | None = None,
) -> dict[str, str]:
    """Parses a model directory (ReadModel + Operation/EventModel) and renders every artifact in memory.

    When an inventory is supplied, the full-surface projection is included
    automatically if an applicable accessor spec is available (see
    ``_full_surface_spec_for``). Pass ``include_full_surface=False`` to render
    only the legacy + inventory + primary-handle layers.
    """
    full = load_model(model_dir)
    operations = load_operation_model(model_dir, {nt.name: nt for nt in full.newtypes})
    if inventory_path is None:
        return render_outputs(full, operations)
    inventory, inventory_digest = inventory_gen.load_inventory(inventory_path)
    if overlay_path is None:
        sibling = Path(inventory_path).resolve().parent / "inventory-overlay.v1.json"
        overlay_path = sibling if sibling.is_file() else ROOT / "specs" / "readmodel" / "inventory-overlay.v1.json"
    overlay, overlay_digest = inventory_gen.load_overlay(overlay_path)
    root_path = Path(repo_root) if repo_root is not None else ROOT
    spec_path = Path(full_surface_spec_path) if full_surface_spec_path is not None else _full_surface_spec_for(inventory_path, root_path)
    if include_full_surface is None:
        include_full_surface = spec_path is not None
    return render_outputs(
        full, operations, inventory, overlay, inventory_digest, overlay_digest,
        include_full_surface=include_full_surface,
        full_surface_spec_path=spec_path,
        repo_root=root_path,
    )


def _extra_outputs(out_root: Path, expected: set[str]) -> list[str]:
    problems: list[str] = []
    generated_dir = out_root / GENERATED_RELDIR
    if generated_dir.is_dir():
        for path in sorted(generated_dir.rglob("*")):
            if path.is_file():
                rel = path.relative_to(out_root).as_posix()
                if rel not in expected:
                    problems.append(f"extra generated file: {rel}")
    project_dir = out_root / BINDINGS_RELDIR
    if project_dir.is_dir():
        for path in sorted(project_dir.rglob("*.cs")):
            rel = path.relative_to(out_root).as_posix()
            parts = path.relative_to(project_dir).parts
            if parts and parts[0] in ("obj", "bin"):
                continue
            if rel.startswith(GENERATED_RELDIR + "/"):
                continue  # already reported above as an extra generated file
            if rel not in expected:
                problems.append(f"handwritten C# is not allowed in the generated binding project: {rel}")
    sdk_generated_dir = out_root / SDK_GENERATED_RELDIR
    if sdk_generated_dir.is_dir():
        for path in sorted(sdk_generated_dir.rglob("*")):
            if path.is_file():
                rel = path.relative_to(out_root).as_posix()
                if rel not in expected:
                    problems.append(f"extra generated file: {rel}")
    schema_dir = out_root / "specs" / "readmodel"
    if schema_dir.is_dir():
        # Only generator-owned schema dumps are considered. Other files in this
        # directory (for example the hand-maintained freeze-baseline.json) are
        # never inspected, overwritten or removed by this generator.
        for pattern in GENERATED_SCHEMA_PATTERNS:
            for path in sorted(schema_dir.glob(pattern)):
                rel = path.relative_to(out_root).as_posix()
                if rel not in expected:
                    problems.append(f"extra generated schema file: {rel}")
    rust_generated_dir = out_root / RUST_GENERATED_RELDIR
    if rust_generated_dir.is_dir():
        for path in sorted(rust_generated_dir.rglob("*")):
            if path.is_file():
                rel = path.relative_to(out_root).as_posix()
                if rel not in expected:
                    problems.append(f"extra generated Rust file: {rel}")
    return problems


def check_outputs(outputs: dict[str, str], out_root: Path | str) -> list[str]:
    """Returns a list of missing/drifted/extra generated outputs; empty means in sync."""
    out_root = Path(out_root)
    problems: list[str] = []
    for rel, content in outputs.items():
        path = out_root / rel
        if not path.is_file():
            problems.append(f"missing generated file: {rel}")
        elif path.read_bytes() != content.encode("utf-8"):
            problems.append(f"out-of-date generated file: {rel}")
    problems += _extra_outputs(out_root, set(outputs))
    return problems


def write_outputs(outputs: dict[str, str], out_root: Path | str) -> tuple[list[str], list[str]]:
    """Writes all outputs under ``out_root`` and prunes stale generator-owned files.

    Returns ``(written, removed)`` where ``written`` lists files whose bytes
    changed and ``removed`` lists stale generated files that were deleted.
    """
    out_root = Path(out_root)
    expected = set(outputs)
    written: list[str] = []
    removed: list[str] = []
    for rel, content in outputs.items():
        path = out_root / rel
        path.parent.mkdir(parents=True, exist_ok=True)
        data = content.encode("utf-8")
        if not path.is_file() or path.read_bytes() != data:
            path.write_bytes(data)
            written.append(rel)
    generated_dir = out_root / GENERATED_RELDIR
    if generated_dir.is_dir():
        for path in sorted(generated_dir.rglob("*"), reverse=True):
            if path.is_file():
                rel = path.relative_to(out_root).as_posix()
                if rel not in expected:
                    path.unlink()
                    removed.append(rel)
            elif path.is_dir():
                try:
                    path.rmdir()
                except OSError:
                    pass
    sdk_generated_dir = out_root / SDK_GENERATED_RELDIR
    if sdk_generated_dir.is_dir():
        for path in sorted(sdk_generated_dir.rglob("*"), reverse=True):
            if path.is_file():
                rel = path.relative_to(out_root).as_posix()
                if rel not in expected:
                    path.unlink()
                    removed.append(rel)
            elif path.is_dir():
                try:
                    path.rmdir()
                except OSError:
                    pass
    schema_dir = out_root / "specs" / "readmodel"
    if schema_dir.is_dir():
        # Prune only stale generator-owned schema dumps; never touch other
        # files in this directory (e.g. freeze-baseline.json).
        for pattern in GENERATED_SCHEMA_PATTERNS:
            for path in sorted(schema_dir.glob(pattern)):
                rel = path.relative_to(out_root).as_posix()
                if rel not in expected:
                    path.unlink()
                    removed.append(rel)
    rust_generated_dir = out_root / RUST_GENERATED_RELDIR
    if rust_generated_dir.is_dir():
        for path in sorted(rust_generated_dir.rglob("*"), reverse=True):
            if path.is_file():
                rel = path.relative_to(out_root).as_posix()
                if rel not in expected:
                    path.unlink()
                    removed.append(rel)
            elif path.is_dir():
                try:
                    path.rmdir()
                except OSError:
                    pass
    return written, removed


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        description="Generate Oreo ReadModel C# bindings, schema dump and coverage table from extensions/readmodel/src."
    )
    parser.add_argument("--check", action="store_true", help="regenerate in memory and fail on any diff, missing or extra generated file")
    parser.add_argument("--root", type=Path, default=None, help="repository root (default: this script's repository)")
    parser.add_argument("--model-dir", type=Path, default=None, help="ReadModel Rust src directory (default: <root>/extensions/readmodel/src)")
    parser.add_argument("--out-root", type=Path, default=None, help="output root for generated files (default: <root>)")
    parser.add_argument("--inventory", type=Path, default=None, help="extracted inventory JSON (default: <out-root>/specs/readmodel/inventory.full.v1.json when present; absent keeps legacy-only output)")
    parser.add_argument("--overlay", type=Path, default=None, help="thin inventory overlay JSON (default: sibling inventory-overlay.v1.json, else <repo>/specs/readmodel/inventory-overlay.v1.json)")
    args = parser.parse_args(argv)
    root = (args.root or ROOT).resolve()
    model_dir = (args.model_dir or (root / "extensions" / "readmodel" / "src")).resolve()
    out_root = (args.out_root or root).resolve()

    inventory_path = args.inventory
    overlay_path = args.overlay
    if inventory_path is None and overlay_path is None:
        candidate = out_root / "specs" / "readmodel" / "inventory.full.v1.json"
        if candidate.is_file():
            inventory_path = candidate
    elif inventory_path is None:
        print("readmodel_gen: error: --overlay requires --inventory (or a default inventory under the output root)", file=sys.stderr)
        return 2

    try:
        full = load_model(model_dir)
        operations = load_operation_model(model_dir, {nt.name: nt for nt in full.newtypes})
        inventory = overlay = None
        inventory_digest = overlay_digest = ""
        if inventory_path is not None:
            inventory, inventory_digest = inventory_gen.load_inventory(inventory_path)
            if overlay_path is None:
                sibling = Path(inventory_path).resolve().parent / "inventory-overlay.v1.json"
                overlay_path = sibling if sibling.is_file() else ROOT / "specs" / "readmodel" / "inventory-overlay.v1.json"
            if not Path(overlay_path).is_file():
                raise inventory_gen.InventoryGeneratorError(
                    f"inventory overlay not found: {overlay_path}; pass --overlay <path>"
                )
            overlay, overlay_digest = inventory_gen.load_overlay(overlay_path)
        full_surface_spec_path = _full_surface_spec_for(inventory_path, root)
        if (
            inventory_path is not None
            and full_surface_spec_path is None
            and Path(inventory_path).resolve()
            == (root / "specs" / "readmodel" / "inventory.full.v1.json").resolve()
        ):
            raise GeneratorError(
                f"full-surface spec not found: {root / 'specs' / 'readmodel' / 'full-surface.v1.json'}"
            )
        outputs = render_outputs(
            full,
            operations,
            inventory,
            overlay,
            inventory_digest,
            overlay_digest,
            include_full_surface=full_surface_spec_path is not None,
            full_surface_spec_path=full_surface_spec_path,
            repo_root=root,
        )
    except (
        GeneratorError,
        inventory_gen.InventoryGeneratorError,
        primary_handles_gen.PrimaryHandlesGeneratorError,
        full_surface_gen.FullSurfaceGeneratorError,
    ) as exc:
        print(f"readmodel_gen: error: {exc}", file=sys.stderr)
        return 2

    schema = build_schema(full)
    operation_schema = build_operation_schema(operations)
    total_fields = len(schema["fields"])
    summary = (
        f"{len(full.domains)} domains, {len(full.models)} models, {total_fields} fields, "
        f"{len(full.newtypes)} value newtypes, {len(full.enums)} enums; "
        f"ReadModel {full.version} (major {full.major}) schema {schema['schema_hash']}; "
        f"{len(operations.operations)} operations ({sum(1 for o in operations.operations if o.cls == 'LocalDeferredAction')} actions, "
        f"{sum(1 for o in operations.operations if o.cls == 'ReplicatedPlayerCommand')} commands, "
        f"{sum(1 for o in operations.operations if o.cls == 'ReadQuery')} queries), {len(operations.hooks)} hooks; "
        f"OperationModel {operations.version} (major {operations.major}) schema {operation_schema['schema_hash']}"
    )
    if inventory is not None and overlay is not None:
        built_schema = json.loads(outputs[inventory_gen.INVENTORY_SCHEMA_RELPATH])
        cov = built_schema["coverage"]
        summary += (
            f"; inventory {built_schema['inventory']['digest'][:16]} + overlay {built_schema['overlay']['digest'][:16]}"
            f" -> {cov['generated']['models']} inventory models, {cov['generated']['record_fields']} fields,"
            f" {cov['generated']['executable_reader_routes']} executable Reader routes,"
            f" {cov['generated']['extracted_enums']} enums, {cov['generated']['raw_id_enums']} raw ID enums"
            f"; extracted structural contracts: {cov['generated']['contract_records']} records,"
            f" {cov['generated']['contract_enums']} enums, {cov['generated']['contract_fields']} optional fields,"
            f" {cov['generated']['contract_executable_routes']} executable routes"
            f" (deferred {cov['totals']['deferred']} raw/typed items; not complete G15)"
        )
        primary_summary = primary_handles_gen.summarize_outputs(outputs)
        summary += (
            f"; primary-handle projection: {primary_summary['public_handles']} public handles/"
            f"{primary_summary['files']} generated SDK files"
        )
        if full_surface_spec_path is not None:
            full_summary = full_surface_gen.summarize_outputs(outputs)
            summary += (
                f"; full-surface: {full_summary['implemented']} implemented accessors -> "
                f"{full_summary['emitted_property']} properties + {full_summary['emitted_method']} methods + "
                f"{full_summary['satisfied_existing']} existing primary-handle members, "
                f"{full_summary.get('helper_only', 0)} helper-only view rows, "
                f"{full_summary.get('view_types', 0)} public view types, "
                f"{full_summary.get('promoted_alias', 0)} promoted aliases, "
                f"{full_summary['skipped']} skipped; {full_summary['enums_emitted']} fieldless enums; "
                f"{full_summary['files']} generated files"
            )

    if args.check:
        problems = check_outputs(outputs, out_root)
        if problems:
            for problem in problems:
                print(f"readmodel_gen: {problem}", file=sys.stderr)
            print(f"readmodel_gen: --check FAILED ({len(problems)} problem(s)); regenerate with {GENERATOR_RELPATH}", file=sys.stderr)
            return 1
        print(f"readmodel_gen: --check OK ({len(outputs)} generated files in sync; {summary})")
        return 0

    written, removed = write_outputs(outputs, out_root)
    print(f"readmodel_gen: wrote {len(written)} file(s), removed {len(removed)} stale file(s); {summary}")
    for rel in written:
        print(f"  wrote   {rel}")
    for rel in removed:
        print(f"  removed {rel}")
    return 0


if __name__ == "__main__":
    sys.exit(main())

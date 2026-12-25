#!/usr/bin/env python3
"""Inventory-driven bulk generator for Oreo ReadModel extensions (RFC 0002 R29/G15).

Source of truth: the checked-in, source-extracted full-scope
``specs/readmodel/inventory.full.v1.json`` (produced by ``tools/readmodel_extract``)
plus the thin reviewed overlay
``specs/readmodel/inventory-overlay.v1.json`` which resolves model names/root
types and reviewed Reader property conversions only. It never enumerates source
members and may not override extracted facts.

Generated outputs (all checked in, none hand-edited):
  * specs/readmodel/inventory-model.v1.json
  * extensions/readmodel/src/generated/inventory_model.rs
  * extensions/src/Oreo.Extensions.Bindings/Generated/Inventory/**/*.cs
  * docs/generated/readmodel-inventory-coverage.md

The inventory layer is deliberately conservative: only selected overlay roots
and their scalar/Reader-bound eligible members become typed fields; every other
extracted facet is reported as deferred with an explicit reason. Reader routes
are executable only for Reader ids served by the existing generic batch port
(``extensions/readmodel-oreo``); every other generated field is unbound and
reports ``Unsupported``. Legacy ReadModel/OperationModel outputs are not touched
by this module.

Quarantine (M1): the generated inventory layer is internal plumbing only, never
a second public user API. Every generated C# record/enum is ``internal`` in
the Bindings assembly and every generated Rust item is ``pub(crate)``; neither
is re-exported as SDK surface. Unbound structural contracts and the ``auto``
coverage arithmetic are diagnostics, never M1 progress. Only executable
primary-handle routes count as progress.
"""
from __future__ import annotations

import hashlib
import json
import re
from pathlib import Path
from typing import Any

GENERATOR_NAME = "inventory_gen"
GENERATOR_VERSION = "1.5.0"
GENERATOR_RELPATH = "tools/readmodel_gen/inventory_gen.py"

INVENTORY_SCHEMA = "oreo.readmodel.inventory.v1"
INVENTORY_VERSION = "1.0.0"
OVERLAY_SCHEMA = "oreo.readmodel.inventory-overlay.v1"
OVERLAY_VERSION = "1.0.0"
MODEL_SCHEMA = "oreo.readmodel.inventory-model.v1"
MODEL_VERSION = "1.5.0"

INVENTORY_CS_VISIBILITY = "internal"
INVENTORY_RUST_VISIBILITY = "pub(crate)"

INVENTORY_SCHEMA_RELPATH = "specs/readmodel/inventory-model.v1.json"
INVENTORY_DOCS_RELPATH = "docs/generated/readmodel-inventory-coverage.md"
RUST_INVENTORY_RELPATH = "extensions/readmodel/src/generated/inventory_model.rs"
BINDINGS_INVENTORY_RELDIR = "extensions/src/Oreo.Extensions.Bindings/Generated/Inventory"
EXTRACTED_CS_RELPATH = f"{BINDINGS_INVENTORY_RELDIR}/InventoryExtracted.g.cs"
EXTRACTED_CS_NAMESPACE = "Oreo.Extensions.Bindings.Inventory.Extracted"
EXTRACTED_RUST_MODULE = "oreo_ext_readmodel::generated::inventory_model::extracted"

# Reader ids served by the real public generic read path in
# `extensions/readmodel-oreo/src/lib.rs` (`OreoPort::read_reader_property`).
# This is a generator-version fact (not read from source at generation time) so
# generated outputs remain a pure function of inventory + overlay + generator.
EXECUTABLE_READER_IDS = frozenset({
    0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 12, 13, 14, 15, 16, 17, 18, 19, 20,
    23, 24, 25, 26, 27, 28, 29, 36, 37, 82, 251, 252, 253, 254,
    *range(300, 428),
})
# 82 (Money) is a house-subject read in native host_get; inventory models
# currently target an entity subject/type, so it is executable in OreoPort but
# not bindable as an entity-subject inventory field.
ENTITY_EXECUTABLE_READER_IDS = EXECUTABLE_READER_IDS - frozenset({82})
# Only extracted entity-subject roots resolve the wasm-ext Reader register on
# `ReadTarget::subject`; live projectiles/anims share the subject target key but
# are not entities and must never auto-match an entity Reader property name.
READER_ENTITY_SUBJECT_ROOTS = frozenset({"vera20k_core::sim::game_entity::GameEntity"})
# Reader rows in the wasm-ext registry are ids 0..=250; 251..=254 and 300..=427
# are native-only ids and the wasm-ext registry has no row for them.
UNSUPPORTED_READER_IDS = frozenset()

PRIMITIVES = {
    "u8": ("byte", "u8", "0"),
    "u16": ("ushort", "u16", "0"),
    "u32": ("uint", "u32", "0"),
    "u64": ("ulong", "u64", "0UL"),
    "i8": ("sbyte", "i8", "0"),
    "i16": ("short", "i16", "0"),
    "i32": ("int", "i32", "0"),
    "i64": ("long", "i64", "0"),
    "bool": ("bool", "bool", "false"),
    "f32": ("float", "f32", "0.0f"),
    "f64": ("double", "f64", "0.0"),
}
RUST_DEFAULTS = {name: ("false" if name == "bool" else ("0.0" if name in ("f32", "f64") else "0")) for name in PRIMITIVES}
# Scalar primitives accepted by the structural extracted-contract layer. `usize`
# is represented structurally as `ulong` (C#) / `u64` (Rust): an unsigned width
# widening that never fabricates a runtime conversion (the layer has no runtime
# routes at all). The overlay layer's PRIMITIVES table stays untouched.
EXTRACTED_PRIMITIVES = {name: (cs_type, rust_type) for name, (cs_type, rust_type, _default) in PRIMITIVES.items()}
EXTRACTED_PRIMITIVES["usize"] = ("ulong", "u64")
# Supported Reader conversions. Each maps to (C# type, Rust type, Rust default,
# C# enum name, C# decoder call, Rust ValueSlot accessor).
CONVERSIONS = {
    "raw_i64": ("long", "i64", "0", "RawI64", "ReadI64", "to_i64"),
    "raw_u64": ("ulong", "u64", "0", "RawU64", "ReadU64", "to_u64"),
    "handle_u64": ("ulong", "u64", "0", "HandleU64", "ReadU64", "to_u64"),
    "f64_bits": ("double", "f64", "0.0", "F64Bits", "ReadF64", "to_f64"),
    "bool_nonzero": ("bool", "bool", "false", "BoolNonzero", "ReadBool", "to_bool"),
    "narrow_u8": ("byte", "u8", "0", "NarrowU8", "ReadU8", "to_u8"),
    "narrow_u16": ("ushort", "u16", "0", "NarrowU16", "ReadU16", "to_u16"),
    "narrow_u32": ("uint", "u32", "0", "NarrowU32", "ReadU32", "to_u32"),
    "narrow_i32": ("int", "i32", "0", "NarrowI32", "ReadI32", "to_i32"),
}
# Rust primitive produced by each conversion. Used only to verify that a
# reviewed typed-wire mapping is type-compatible with the extracted member
# before the generator grants a route.
CONVERSION_WIRE_TYPES = {
    "raw_i64": "i64",
    "raw_u64": "u64",
    "handle_u64": "u64",
    "f64_bits": "f64",
    "bool_nonzero": "bool",
    "narrow_u8": "u8",
    "narrow_u16": "u16",
    "narrow_u32": "u32",
    "narrow_i32": "i32",
}
# Reviewed value-preserving widening relations between the extracted getter return
# primitive and the typed-wire conversion result. Only entries explicitly marked
# `widening=True` may use one of these relations; every other scalar mapping must
# match both the extracted primitive and the conversion wire type exactly.
REVIEWED_WIDENINGS = frozenset({("i8", "i32"), ("f32", "f64")})


def _wire_entry(
    name: str,
    field_id: int,
    variant: str,
    conversion: str,
    extracted_type: str,
    *,
    presence_only: bool = False,
    extracted_member: str | None = None,
    widening: bool = False,
) -> dict[str, Any]:
    entry: dict[str, Any] = {
        "name": name,
        "field_id": field_id,
        "variant": variant,
        "conversion": conversion,
        "wire_type": CONVERSION_WIRE_TYPES[conversion],
        "extracted_type": extracted_type,
        "presence_only": presence_only,
    }
    if extracted_member is not None and extracted_member != name:
        entry["extracted_member"] = extracted_member
    if widening:
        if (extracted_type, entry["wire_type"]) not in REVIEWED_WIDENINGS:
            raise ValueError(
                f"typed-wire entry {name!r} declares an unreviewed widening {extracted_type} -> {entry['wire_type']}"
            )
        entry["widening"] = True
    return entry


# ---------------------------------------------------------------------------
# R29/G15 Wave3 reviewed static typed-wire vocabulary.
#
# Only existing generic engine read families are listed. Every numeric id is
# the enum declaration index in `extensions/readmodel/src/provider.rs` (also
# mirrored by legacy `readmodel_gen.py` TYPE_FIELDS/WEAPON_FIELDS/
# WARHEAD_FIELDS/ART_FIELDS and its emitted `ReadModelBatch.g.cs` routes).
# Every conversion is an existing `ReadConversion` / provider `Conversion`.
# No family, wire id, conversion or target resolver is invented here.
#
# `resolver` is the target key the engine port uses: "type" means the family
# looks up the resolved rules type by `ReadTarget::type_name_hash` (all four
# typed families below); Reader routes are "subject" and are resolved by the
# existing name-matched / overlay-reviewed logic.
#
# `extracted_type` records the extracted member's wire scalar shape reviewed
# against the provider slot:
#   * scalar entries require the extracted return primitive to equal BOTH this
#     reviewed extracted type and the conversion's wire type; otherwise the
#     mapping is rejected (kept unbound) and reported in coverage;
#   * ArtEntry cameo-family members return `Option<String>`; only the provider's
#     boolean presence flag is mapped (never the Option payload), so these
#     entries accept named `Option` returns and bind a bool presence field.
# ---------------------------------------------------------------------------
TYPED_WIRE_FAMILIES: dict[str, dict[str, Any]] = {
    "type_field": {
        "binding": "type_field",
        "family": "TypeField",
        "rust_enum": "TypeField",
        "rust_constructor": "type_field",
        "wire_family_id": 2,
        "resolver": "type",
        "provider_method": "read_type_field",
        "fields": (
            _wire_entry("passengers", 0, "Passengers", "narrow_i32", "i32"),
            _wire_entry("size_limit", 1, "SizeLimit", "f64_bits", "f64"),
            _wire_entry("cost", 2, "Cost", "narrow_i32", "i32"),
            _wire_entry("strength", 3, "Strength", "narrow_i32", "i32"),
            _wire_entry("speed", 4, "Speed", "narrow_i32", "i32"),
            _wire_entry("sight", 5, "Sight", "narrow_i32", "i32"),
            _wire_entry("tech_level", 6, "TechLevel", "narrow_i32", "i32"),
            _wire_entry("points", 7, "Points", "narrow_i32", "i32"),
            _wire_entry("insignificant", 8, "Insignificant", "bool_nonzero", "bool"),
            _wire_entry("dont_score", 9, "DontScore", "bool_nonzero", "bool"),
        ),
    },
    "weapon_field": {
        "binding": "weapon_field",
        "family": "WeaponField",
        "rust_enum": "WeaponField",
        "rust_constructor": "weapon_field",
        "wire_family_id": 3,
        "resolver": "type",
        "provider_method": "read_weapon_field",
        "fields": (
            _wire_entry("damage", 0, "Damage", "narrow_i32", "i32"),
            _wire_entry("range_leptons", 1, "RangeLeptons", "narrow_i32", "i32"),
            _wire_entry("rof", 2, "Rof", "narrow_i32", "i32"),
            _wire_entry("burst", 3, "Burst", "narrow_i32", "i32"),
            _wire_entry("speed", 4, "Speed", "narrow_i32", "i32"),
            _wire_entry("minimum_range_leptons", 5, "MinimumRangeLeptons", "narrow_i32", "i32"),
            _wire_entry("ambient_damage", 6, "AmbientDamage", "narrow_i32", "i32"),
            _wire_entry("rad_level", 7, "RadLevel", "narrow_i32", "i32"),
            _wire_entry("warhead_name_hash", 8, "WarheadNameHash", "raw_u64", "u64"),
            _wire_entry("projectile_name_hash", 9, "ProjectileNameHash", "raw_u64", "u64"),
            _wire_entry("no_money_no_talk", 10, "NoMoneyNoTalk", "narrow_i32", "i32"),
            _wire_entry("dont_need_money", 11, "DontNeedMoney", "bool_nonzero", "bool"),
        ),
    },
    "warhead_field": {
        "binding": "warhead_field",
        "family": "WarheadField",
        "rust_enum": "WarheadField",
        "rust_constructor": "warhead_field",
        "wire_family_id": 4,
        "resolver": "type",
        "provider_method": "read_warhead_field",
        "fields": (
            _wire_entry("cell_spread_f64", 0, "CellSpreadF64", "f64_bits", "f64"),
            # OreoPort widens the native f32 to binary64 (`f64::from(f32)`)
            # before carrying its raw bits; F64Bits reinterprets those bits as
            # f64. This lossless reviewed widening mirrors the legacy
            # WarheadSnapshot field type (double / f64).
            _wire_entry("cell_inset_f32", 1, "CellInsetF32", "f64_bits", "f32", widening=True),
            _wire_entry("percent_at_max_f64", 2, "PercentAtMaxF64", "f64_bits", "f64"),
            _wire_entry("inf_death", 3, "InfDeath", "narrow_i32", "i32"),
            _wire_entry("wall", 4, "Wall", "bool_nonzero", "bool"),
            _wire_entry("wood", 5, "Wood", "bool_nonzero", "bool"),
            _wire_entry("fire", 6, "Fire", "bool_nonzero", "bool"),
            _wire_entry("rocker", 7, "Rocker", "bool_nonzero", "bool"),
            _wire_entry("direct_rocker", 8, "DirectRocker", "bool_nonzero", "bool"),
            _wire_entry("conventional", 9, "Conventional", "bool_nonzero", "bool"),
            _wire_entry("penetrates_bunker", 10, "PenetratesBunker", "bool_nonzero", "bool"),
            _wire_entry("prone_damage_f64", 11, "ProneDamageF64", "f64_bits", "f64"),
        ),
    },
    "art_presence": {
        "binding": "art_presence",
        "family": "ArtPresence",
        "rust_enum": "ArtField",
        "rust_constructor": "art_presence",
        "wire_family_id": 8,
        "resolver": "type",
        "provider_method": "read_art_presence",
        "fields": (
            _wire_entry("cameo", 0, "Cameo", "bool_nonzero", "Option", presence_only=True),
            _wire_entry("alt_cameo", 1, "AltCameo", "bool_nonzero", "Option", presence_only=True),
            _wire_entry("cameo_pcx", 2, "CameoPcx", "bool_nonzero", "Option", presence_only=True),
            _wire_entry("alt_cameo_pcx", 3, "AltCameoPcx", "bool_nonzero", "Option", presence_only=True),
            _wire_entry("cameo_picture", 4, "CameoPicture", "bool_nonzero", "Option", presence_only=True),
            _wire_entry("alt_cameo_picture", 5, "AltCameoPicture", "bool_nonzero", "Option", presence_only=True),
        ),
    },
    "projectile_field": {
        "binding": "projectile_field",
        "family": "ProjectileField",
        "rust_enum": "ProjectileField",
        "rust_constructor": "projectile_field",
        "wire_family_id": 5,
        "resolver": "subject",
        "provider_method": "read_projectile_field",
        "fields": (
            _wire_entry("type_name_hash", 0, "TypeNameHash", "raw_u64", "u64"),
            _wire_entry("position_x", 1, "PositionX", "narrow_i32", "i32"),
            _wire_entry("position_y", 2, "PositionY", "narrow_i32", "i32"),
            _wire_entry("position_z", 3, "PositionZ", "narrow_i32", "i32"),
            _wire_entry("velocity_x", 4, "VelocityX", "f64_bits", "f64"),
            _wire_entry("velocity_y", 5, "VelocityY", "f64_bits", "f64"),
            _wire_entry("velocity_z", 6, "VelocityZ", "f64_bits", "f64"),
            _wire_entry("speed_leptons_per_frame", 7, "SpeedLeptonsPerFrame", "narrow_u16", "u16"),
            _wire_entry("base_damage", 8, "BaseDamage", "narrow_i32", "i32"),
            _wire_entry("area_damage", 9, "AreaDamage", "narrow_i32", "i32"),
            _wire_entry("warhead_name_hash", 10, "WarheadNameHash", "raw_u64", "u64"),
            _wire_entry("arm_timer_remaining", 11, "ArmTimerRemaining", "narrow_i32", "i32"),
            _wire_entry("arm_timer_duration", 12, "ArmTimerDuration", "narrow_i32", "i32"),
            _wire_entry("source_id", 13, "SourceId", "raw_u64", "u64"),
            _wire_entry("on_bridge", 14, "OnBridge", "bool_nonzero", "bool"),
            _wire_entry("tracks_target", 15, "TracksTarget", "bool_nonzero", "bool"),
        ),
    },
    "anim_field": {
        "binding": "anim_field",
        "family": "AnimField",
        "rust_enum": "AnimField",
        "rust_constructor": "anim_field",
        "wire_family_id": 6,
        "resolver": "subject",
        "provider_method": "read_anim_field",
        "fields": (
            _wire_entry("type_name_hash", 0, "TypeNameHash", "raw_u64", "u64"),
            _wire_entry("world_x", 1, "WorldX", "narrow_i32", "i32"),
            _wire_entry("world_y", 2, "WorldY", "narrow_i32", "i32"),
            _wire_entry("world_z", 3, "WorldZ", "narrow_i32", "i32"),
            _wire_entry("current_frame", 4, "CurrentFrame", "narrow_i32", "i32"),
            _wire_entry("frame_step", 5, "FrameStep", "narrow_i32", "i32"),
            _wire_entry("delay_remaining", 6, "DelayRemaining", "narrow_i32", "i32"),
            _wire_entry("rate_reload", 7, "RateReload", "narrow_u16", "u16"),
            _wire_entry("loop_remaining", 8, "LoopRemaining", "narrow_u8", "u8"),
            _wire_entry("effective_end", 9, "EffectiveEnd", "narrow_i32", "i32"),
            _wire_entry("effective_loop_end", 10, "EffectiveLoopEnd", "narrow_i32", "i32"),
            _wire_entry("z_adjust", 11, "ZAdjust", "narrow_i32", "i32"),
            _wire_entry("draw_flags", 12, "DrawFlags", "narrow_u32", "u32"),
            _wire_entry("inactive", 13, "Inactive", "bool_nonzero", "bool"),
            _wire_entry("paused", 14, "Paused", "bool_nonzero", "bool"),
            _wire_entry("completed", 15, "Completed", "bool_nonzero", "bool"),
        ),
    },
    "map_cell_field": {
        "binding": "map_cell_field",
        "family": "MapCellField",
        "rust_enum": "MapCellField",
        "rust_constructor": "map_cell_field",
        "wire_family_id": 7,
        "resolver": "cell",
        "provider_method": "read_map_cell_field",
        "fields": (
            # MapWidth/MapHeight are read from the resolved terrain grid while
            # every other MapCellField is read from the resolved cell; the
            # reviewed extracted member names are grid.width()/grid.height().
            _wire_entry("map_width", 0, "MapWidth", "narrow_u16", "u16", extracted_member="width"),
            _wire_entry("map_height", 1, "MapHeight", "narrow_u16", "u16", extracted_member="height"),
            _wire_entry("land_type", 2, "LandType", "narrow_u8", "u8"),
            _wire_entry("base_land_type", 3, "BaseLandType", "narrow_u8", "u8"),
            _wire_entry("slope_type", 4, "SlopeType", "narrow_u8", "u8"),
            _wire_entry("template_height", 5, "TemplateHeight", "narrow_u8", "u8"),
            # OreoPort stores i64::from(cell.height_in_pixels: i8) and the
            # existing NarrowI32 conversion yields a lossless i8 -> i32
            # widening (reviewed legacy MapCellSnapshot conversion).
            _wire_entry("height_in_pixels", 6, "HeightInPixels", "narrow_i32", "i8", widening=True),
            _wire_entry("level", 7, "Level", "narrow_u8", "u8"),
            _wire_entry("zone_type", 8, "ZoneType", "narrow_u8", "u8"),
            _wire_entry("ground_walk_blocked", 9, "GroundWalkBlocked", "bool_nonzero", "bool"),
            _wire_entry("base_ground_walk_blocked", 10, "BaseGroundWalkBlocked", "bool_nonzero", "bool"),
            _wire_entry("base_build_blocked", 11, "BaseBuildBlocked", "bool_nonzero", "bool"),
            _wire_entry("overlay_blocks", 12, "OverlayBlocks", "bool_nonzero", "bool"),
            _wire_entry("outside_playfield", 13, "OutsidePlayfield", "bool_nonzero", "bool"),
            _wire_entry("has_bridge_deck", 14, "HasBridgeDeck", "bool_nonzero", "bool"),
            _wire_entry("bridge_walkable", 15, "BridgeWalkable", "bool_nonzero", "bool"),
            _wire_entry("bridge_transition", 16, "BridgeTransition", "bool_nonzero", "bool"),
            _wire_entry("bridge_deck_level", 17, "BridgeDeckLevel", "narrow_u8", "u8"),
            _wire_entry("bridge_flags", 18, "BridgeFlags", "narrow_u32", "u32"),
            _wire_entry("final_tile_index", 19, "FinalTileIndex", "narrow_i32", "i32"),
            _wire_entry("final_sub_tile", 20, "FinalSubTile", "narrow_u8", "u8"),
        ),
    },
}
# Reviewed root -> typed-family association. Only the actual extracted Oreo
# rules types receive automatic typed-wire binding; the overlay still selects
# which models exist and never enumerates members.
TYPED_WIRE_ROOT_FAMILIES = {
    "vera20k_core::rules::object_type::ObjectType": "type_field",
    "vera20k_core::rules::weapon_type::WeaponType": "weapon_field",
    "vera20k_core::rules::warhead_type::WarheadType": "warhead_field",
    "vera20k_core::rules::art_data::ArtEntry": "art_presence",
    "vera20k_core::sim::projectile::Projectile": "projectile_field",
    "vera20k_core::sim::anim_class::object::AnimObject": "anim_field",
    "vera20k_core::map::resolved_terrain::ResolvedTerrainCell": "map_cell_field",
    "vera20k_core::map::resolved_terrain::ResolvedTerrainGrid": "map_cell_field",
}
RUST_KEYWORDS = {
    "as", "break", "const", "continue", "crate", "else", "enum", "extern",
    "false", "fn", "for", "if", "impl", "in", "let", "loop", "match", "mod",
    "move", "mut", "pub", "ref", "return", "self", "Self", "static", "struct",
    "super", "trait", "true", "type", "unsafe", "use", "where", "while",
    "async", "await", "dyn", "abstract", "become", "box", "do", "final",
    "macro", "override", "priv", "typeof", "unsized", "virtual", "yield", "try",
}
CS_KEYWORDS = {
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
FORBIDDEN_OVERLAY_KEYS = frozenset({
    "members", "member_list", "fields", "field_list", "methods", "getters",
    "variants", "enumerated_members", "properties", "source_members",
})
ALLOWED_OVERLAY_TOP = frozenset({"schema", "version", "description", "models", "reader_bindings"})
ALLOWED_OVERLAY_MODEL = frozenset({"canonical", "root", "target", "description"})
ALLOWED_OVERLAY_BINDING = frozenset({
    "property", "model", "member", "conversion", "cs_type", "rust_type", "description",
})
RAW_ID_ENUMS = (
    ("wasm_stock", "InventoryWasmStockAction", "wasm-ext STOCK_ACTIONS raw action ids (surface-preserving; never merged with other action namespaces)"),
    ("wasm_atomic", "InventoryWasmAtomicAction", "wasm-ext ATOMIC_ACTIONS raw action ids (surface-preserving)"),
    ("native_actions", "InventoryNativeOreoAction", "native-abi OreoAction raw action ids (surface-preserving)"),
    ("events", "InventoryAbiHook", "native-abi OreoAbi hook/event raw ids (surface-preserving)"),
)


class InventoryGeneratorError(Exception):
    """Raised when inventory/overlay facts are malformed or a guard fails."""


def canonical_json(value: Any) -> str:
    return json.dumps(value, sort_keys=True, separators=(",", ":"), ensure_ascii=True)


def sha256_text(text: str) -> str:
    return hashlib.sha256(text.encode("utf-8")).hexdigest()


def _require(condition: bool, message: str) -> None:
    if not condition:
        raise InventoryGeneratorError(message)


def _rust_str(value: str) -> str:
    out = ['"']
    for ch in value:
        if ch == "\\":
            out.append("\\\\")
        elif ch == '"':
            out.append('\\"')
        elif ch == "\n":
            out.append("\\n")
        elif ch == "\r":
            out.append("\\r")
        elif ch == "\t":
            out.append("\\t")
        elif ord(ch) < 0x20:
            out.append(f"\\u{{{ord(ch):x}}}")
        else:
            out.append(ch)
    out.append('"')
    return "".join(out)


def _cs_str(value: str) -> str:
    return '"' + value.replace("\\", "\\\\").replace('"', '\\"').replace("\r", "\\r").replace("\n", "\\n").replace("\t", "\\t") + '"'


def _doc(text: Any) -> str:
    return str(text).replace("\r", " ").replace("\n", " ").strip()


def _pascal(name: str) -> str:
    parts = [p for p in re.split(r"[^A-Za-z0-9]+", name.strip()) if p]
    return "".join(p[:1].upper() + p[1:] for p in parts)


def _camel(name: str) -> str:
    pascal = _pascal(name)
    if not pascal:
        return pascal
    return pascal[:1].lower() + pascal[1:]


def _snake(name: str) -> str:
    s = name.strip().removeprefix("r#")
    s = re.sub(r"[^A-Za-z0-9_]", "_", s)
    # A raw trailing underscore is legal Rust but would produce a doubled
    # underscore in generated companion names (for example `move__status`).
    s = s.rstrip("_")
    if s and s[0].isdigit():
        s = "_" + s
    if s in RUST_KEYWORDS:
        s += "_"
    return s


def _normal(name: str) -> str:
    return re.sub(r"[^a-z0-9]", "", name.lower())


def _member_sort_key(member: dict[str, Any]) -> tuple[Any, ...]:
    span = member.get("span") or [0, 0]
    line = span[0] if isinstance(span, list) and len(span) > 0 else 0
    col = span[1] if isinstance(span, list) and len(span) > 1 else 0
    return (str(member.get("file") or ""), int(line), int(col), str(member.get("name") or ""))


def _validate_overlay(overlay: Any) -> None:
    _require(isinstance(overlay, dict), "overlay must be a JSON object")
    _require(overlay.get("schema") == OVERLAY_SCHEMA, f"overlay schema must be {OVERLAY_SCHEMA!r}")
    _require(overlay.get("version") == OVERLAY_VERSION, f"overlay version must be {OVERLAY_VERSION!r}")

    def walk(value: Any, path: str) -> None:
        if isinstance(value, dict):
            for key, child in value.items():
                if key in FORBIDDEN_OVERLAY_KEYS:
                    raise InventoryGeneratorError(
                        f"overlay must not enumerate member-level inventory facts (forbidden key {key!r} at {path})"
                    )
                walk(child, f"{path}.{key}")
        elif isinstance(value, list):
            for index, child in enumerate(value):
                walk(child, f"{path}[{index}]")

    walk(overlay, "overlay")
    unknown = set(overlay) - ALLOWED_OVERLAY_TOP
    _require(not unknown, f"overlay contains unsupported top-level keys: {sorted(unknown)}")
    models = overlay.get("models")
    _require(isinstance(models, list) and len(models) > 0, "overlay.models must be a non-empty list")
    seen_canonical: set[str] = set()
    seen_root: set[str] = set()
    for index, model in enumerate(models):
        _require(isinstance(model, dict), f"overlay.models[{index}] must be an object")
        unknown = set(model) - ALLOWED_OVERLAY_MODEL
        _require(not unknown, f"overlay.models[{index}] contains unsupported keys: {sorted(unknown)}")
        canonical = model.get("canonical")
        root = model.get("root")
        target = model.get("target", "none")
        _require(isinstance(canonical, str) and re.fullmatch(r"[A-Z][A-Za-z0-9]*", canonical) is not None,
                 f"overlay.models[{index}].canonical must be a PascalCase identifier")
        _require(isinstance(root, str) and bool(root), f"overlay.models[{index}].root must be a non-empty string")
        _require(target in ("subject", "type", "cell", "none"), f"overlay.models[{index}].target must be subject|type|cell|none")
        _require(canonical not in seen_canonical, f"duplicate overlay canonical model {canonical!r}")
        _require(root not in seen_root, f"duplicate overlay root {root!r}")
        seen_canonical.add(canonical)
        seen_root.add(root)
    bindings = overlay.get("reader_bindings", [])
    _require(isinstance(bindings, list), "overlay.reader_bindings must be a list")
    seen_binding: set[tuple[str, str]] = set()
    seen_member: set[tuple[str, str]] = set()
    for index, binding in enumerate(bindings):
        _require(isinstance(binding, dict), f"overlay.reader_bindings[{index}] must be an object")
        unknown = set(binding) - ALLOWED_OVERLAY_BINDING
        _require(not unknown, f"overlay.reader_bindings[{index}] contains unsupported keys: {sorted(unknown)}")
        prop = binding.get("property")
        model = binding.get("model")
        member = binding.get("member")
        conversion = binding.get("conversion", "raw_i64")
        _require(isinstance(prop, str) and bool(prop), f"overlay.reader_bindings[{index}].property must be a non-empty string")
        _require(isinstance(model, str) and model in seen_canonical, f"overlay.reader_bindings[{index}].model must name an overlay model")
        _require(isinstance(member, str) and bool(member), f"overlay.reader_bindings[{index}].member must be a non-empty string")
        _require(conversion in CONVERSIONS, f"overlay.reader_bindings[{index}].conversion {conversion!r} is not a supported typed conversion {sorted(CONVERSIONS)}")
        cs_type, rust_type = CONVERSIONS[conversion][0], CONVERSIONS[conversion][1]
        _require(binding.get("cs_type", cs_type) == cs_type, f"overlay.reader_bindings[{index}].cs_type must be {cs_type!r} for conversion {conversion!r}")
        _require(binding.get("rust_type", rust_type) == rust_type, f"overlay.reader_bindings[{index}].rust_type must be {rust_type!r} for conversion {conversion!r}")
        key = (model, _normal(prop))
        _require(key not in seen_binding, f"duplicate overlay Reader binding for {model}.{prop}")
        seen_binding.add(key)
        mkey = (model, _normal(member))
        _require(mkey not in seen_member, f"duplicate overlay Reader binding to member {model}.{member}")
        seen_member.add(mkey)


def _validate_inventory(inventory: Any) -> None:
    _require(isinstance(inventory, dict), "inventory must be a JSON object")
    _require(inventory.get("schema") == INVENTORY_SCHEMA, f"inventory schema must be {INVENTORY_SCHEMA!r}")
    _require(inventory.get("version") == INVENTORY_VERSION, f"inventory version must be {INVENTORY_VERSION!r}")
    for key in ("types", "members", "registries"):
        _require(key in inventory, f"inventory is missing required key {key!r}")
    _require(isinstance(inventory["types"], list), "inventory.types must be a list")
    _require(isinstance(inventory["members"], list), "inventory.members must be a list")
    _require(isinstance(inventory["registries"], dict), "inventory.registries must be an object")
    for key, rows in inventory["registries"].items():
        _require(isinstance(rows, list), f"inventory.registries.{key} must be a list")
        for index, row in enumerate(rows):
            _require(isinstance(row, dict), f"inventory.registries.{key}[{index}] must be an object")
            _require(row.get("name") is None or isinstance(row.get("name"), str),
                     f"inventory.registries.{key}[{index}].name must be a string or null")
            _require(isinstance(row.get("id"), int) and not isinstance(row.get("id"), bool),
                     f"inventory.registries.{key}[{index}].id must be an integer")


def load_inventory(path: Path | str) -> tuple[dict[str, Any], str]:
    data = Path(path).read_bytes()
    try:
        parsed = json.loads(data.decode("utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError) as exc:
        raise InventoryGeneratorError(f"cannot parse inventory {path}: {exc}") from exc
    _validate_inventory(parsed)
    return parsed, hashlib.sha256(data).hexdigest()


def load_overlay(path: Path | str) -> tuple[dict[str, Any], str]:
    data = Path(path).read_bytes()
    try:
        parsed = json.loads(data.decode("utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError) as exc:
        raise InventoryGeneratorError(f"cannot parse overlay {path}: {exc}") from exc
    _validate_overlay(parsed)
    return parsed, hashlib.sha256(data).hexdigest()


def _registry_rows(inventory: dict[str, Any], key: str) -> list[dict[str, Any]]:
    rows = inventory["registries"].get(key, [])
    return sorted(rows, key=lambda row: (int(row["id"]), str(row.get("name") or ""), str(row.get("surface", ""))))


def _registry_row(row: dict[str, Any]) -> dict[str, Any]:
    return {
        "surface": str(row.get("surface", "")),
        "namespace": str(row.get("namespace", "")),
        "id": int(row["id"]),
        "name": str(row.get("name") or ""),
    }


def _dedupe_member_reason(reasons: dict[str, int], reason: str) -> None:
    reasons[reason] = reasons.get(reason, 0) + 1


def _enum_variant_fieldless(variant: dict[str, Any], owner_name: str) -> bool:
    returns = variant.get("returns")
    params = variant.get("params") or []
    if params:
        return False
    if not isinstance(returns, dict):
        return True
    kind = returns.get("kind")
    name = returns.get("name")
    display = returns.get("display")
    if kind == "unit":
        return True
    # The extractor represents a fieldless enum variant's return as kind
    # "other" naming the owning enum itself (params empty, no payload fields).
    if kind == "other" and name == owner_name and display in (None, "", name):
        return True
    if kind is None:
        return name in (None, "", "()") and display in (None, "", "()")
    if kind in ("tuple", "other") and name in (None, "", "()") and display in (None, "", "()"):
        return True
    return False


def _member_id(member: dict[str, Any]) -> str:
    return str(member.get("id") or f"{member.get('owner')}#{member.get('name')}")


def _type_module(type_id: str) -> str:
    return type_id.rsplit("::", 1)[0] if "::" in type_id else ""


def _module_qualifier(type_id: str) -> str:
    """Deterministic PascalCase qualifier from the extracted module path."""
    parts = [p for p in _type_module(type_id).split("::") if p]
    if parts and parts[0] == "vera20k_core":
        parts = parts[1:]
    return _pascal("_".join(parts)) or "Root"


def _extracted_member_reason(member: dict[str, Any], owner_type: dict[str, Any]) -> str | None:
    """Structural-contract eligibility for one extracted member.

    Returns a deferred reason or ``None`` when the member is structurally
    eligible. Runtime/Reader binding is never granted by this layer.
    """
    if member.get("visibility", "public") != "public":
        return "not-public"
    if member.get("unsafe") is True:
        return "unsafe"
    if member.get("cfg") not in (None, ""):
        return "cfg-conditional"
    if owner_type.get("cfg") not in (None, ""):
        return "cfg-conditional-type"
    if member.get("eligibility", "auto") != "auto":
        return str(member.get("reason") or "extractor-deferred")
    kind = member.get("kind")
    if kind == "field":
        if member.get("mutating") is True:
            return "mutating-field"
        return None
    if kind == "getter":
        if member.get("mutating") is True:
            return "mutating-receiver"
        if member.get("receiver") not in ("&self", "self"):
            return "non-readonly-receiver"
        if member.get("params") or []:
            return "getter-with-parameters"
        return None
    if kind == "method":
        # No extracted method has a self-describing typed contract in this wave:
        # keep the extractor's concrete reason when present, otherwise fail closed.
        if member.get("mutating") is True:
            return "mutating-receiver"
        if member.get("receiver") in (None, "", "none"):
            return "associated-function"
        return "typed-method-deferred-not-self-describing"
    return "not-a-field-or-getter"


def _plan_extracted_type_names(
    types: list[dict[str, Any]],
    reserved_cs: set[str],
    reserved_rust: set[str],
) -> tuple[dict[str, dict[str, str]], list[dict[str, Any]]]:
    """Allocates deterministic, collision-proof C#/Rust names for extracted types.

    Simple extracted type names are unique in the current inventory. If two
    types would produce the same generated name (including cross-kind or
    reserved-name collisions), every colliding type is deterministically
    module-qualified; a stable id hash disambiguates a remaining collision.
    Disambiguations are reported as data in the schema and coverage report.
    """
    ordered = sorted(types, key=lambda t: str(t.get("id", "")))

    def raw_candidate(t: dict[str, Any], lang: str) -> str:
        base = _pascal(str(t.get("name", "")))
        if not base:
            return ""
        if lang == "cs":
            return f"{base}ExtractedRecord" if t.get("kind") == "struct" else f"Extracted{base}"
        return f"{base}Extracted" if t.get("kind") == "struct" else f"Extracted{base}"

    def qualified_candidate(t: dict[str, Any], lang: str, qual: str) -> str:
        base = _pascal(str(t.get("name", "")))
        if lang == "cs":
            return f"{qual}{base}ExtractedRecord" if t.get("kind") == "struct" else f"Extracted{qual}{base}"
        return f"{qual}{base}Extracted" if t.get("kind") == "struct" else f"Extracted{qual}{base}"

    def allocate(lang: str, reserved: set[str]) -> tuple[dict[str, str], set[str]]:
        groups: dict[str, list[str]] = {}
        for t in ordered:
            candidate = raw_candidate(t, lang)
            if candidate:
                groups.setdefault(candidate, []).append(str(t["id"]))
        names: dict[str, str] = {}
        used: set[str] = set(reserved)
        touched: set[str] = set()
        for t in ordered:
            tid = str(t["id"])
            candidate = raw_candidate(t, lang)
            if not candidate:
                continue
            if len(groups[candidate]) == 1 and candidate not in used:
                names[tid] = candidate
                used.add(candidate)
        for t in ordered:
            tid = str(t["id"])
            if tid in names:
                continue
            candidate = raw_candidate(t, lang)
            if not candidate:
                continue
            touched.add(tid)
            qual = _module_qualifier(tid)
            cand = qualified_candidate(t, lang, qual)
            if cand in used:
                digest = sha256_text(tid)[:8]
                cand = f"{cand}_{digest}"
                suffix = 1
                while cand in used:
                    cand = f"{cand}_{suffix}"
                    suffix += 1
            names[tid] = cand
            used.add(cand)
        return names, touched

    cs_names, cs_touched = allocate("cs", reserved_cs)
    rust_names, rust_touched = allocate("rust", reserved_rust)
    plan: dict[str, dict[str, str]] = {}
    disambiguations: list[dict[str, Any]] = []
    for t in ordered:
        tid = str(t["id"])
        if not raw_candidate(t, "cs"):
            continue
        plan[tid] = {"cs": cs_names[tid], "rust": rust_names[tid]}
        if tid in cs_touched or tid in rust_touched:
            disambiguations.append({
                "type": str(t.get("name", "")),
                "type_id": tid,
                "kind": str(t.get("kind", "")),
                "cs_name": cs_names[tid],
                "rust_name": rust_names[tid],
                "raw_cs_candidate": raw_candidate(t, "cs"),
                "raw_rust_candidate": raw_candidate(t, "rust"),
                "resolution": "module-qualified-with-stable-id-hash-fallback",
            })
    disambiguations.sort(key=lambda row: row["type_id"])
    return plan, disambiguations


def _build_extracted_layer(
    inventory: dict[str, Any],
    types: list[dict[str, Any]],
    types_by_id: dict[str, dict[str, Any]],
    members_by_owner: dict[str, list[dict[str, Any]]],
    reserved_cs: set[str],
    reserved_rust: set[str],
) -> tuple[dict[str, Any], dict[str, Any]]:
    """Builds the structural contract layer for every extracted public type.

    Structural contracts carry optional typed properties and per-field statuses
    but have NO executable runtime routes. This function is a pure function of
    the extracted inventory facts + the reserved generated names + generator
    rules; the overlay is not consulted at all.
    """
    members = inventory["members"]
    ordered_types = sorted(types, key=lambda t: str(t.get("id", "")))
    enum_types = [t for t in ordered_types if t.get("kind") == "enum"]
    struct_types = [t for t in ordered_types if t.get("kind") == "struct"]
    other_types = [t for t in ordered_types if t.get("kind") not in ("enum", "struct")]
    name_plan, disambiguations = _plan_extracted_type_names(ordered_types, reserved_cs, reserved_rust)

    enum_types_by_simple: dict[str, list[dict[str, Any]]] = {}
    for t in enum_types:
        enum_types_by_simple.setdefault(str(t.get("name", "")), []).append(t)

    generated_enums: list[dict[str, Any]] = []
    deferred_enums: list[dict[str, Any]] = []
    deferred_types: list[dict[str, Any]] = []
    enum_defer_reason: dict[str, str] = {}
    enum_by_type_id: dict[str, dict[str, Any]] = {}
    deferred_type_reason: dict[str, str] = {}

    def defer_enum(t: dict[str, Any], reason: str) -> None:
        tid = str(t["id"])
        enum_defer_reason[tid] = reason
        variants = [str(v.get("name", "")) for v in members_by_owner.get(tid, []) if v.get("kind") == "variant"]
        deferred_enums.append({
            "name": str(t.get("name", "")),
            "type_id": tid,
            "module": _type_module(tid),
            "file": str(t.get("file", "")),
            "generics": str(t.get("generics") or ""),
            "cfg": t.get("cfg"),
            "reason": reason,
            "variants": variants,
            "doc": _doc(t.get("doc", "")),
        })

    for t in enum_types:
        tid = str(t["id"])
        raw_name = str(t.get("name", ""))
        base = _pascal(raw_name)
        if t.get("visibility", "public") != "public":
            defer_enum(t, "type-not-public")
            continue
        if not base or re.fullmatch(r"[A-Za-z][A-Za-z0-9_]*", raw_name) is None:
            defer_enum(t, "invalid-enum-name")
            continue
        if t.get("cfg") not in (None, ""):
            defer_enum(t, "cfg-conditional-type")
            continue
        if str(t.get("generics") or "").strip():
            defer_enum(t, "generic-enum-deferred")
            continue
        variants = [v for v in members_by_owner.get(tid, []) if v.get("kind") == "variant"]
        if not variants:
            defer_enum(t, "enum-has-no-variants")
            continue
        suspicious = [
            v for v in variants
            if v.get("cfg") not in (None, "") or v.get("unsafe") is True or v.get("eligibility", "auto") != "auto"
        ]
        if suspicious:
            defer_enum(t, "variant-not-auto-eligible")
            continue
        non_fieldless = [
            v for v in variants
            if v.get("params") or not _enum_variant_fieldless(v, raw_name)
        ]
        if non_fieldless:
            defer_enum(t, "enum-not-fieldless")
            continue
        explicit = [v.get("discriminant") for v in variants]
        if any(d is not None for d in explicit):
            values: list[int] = []
            bad_discriminant = False
            for d in explicit:
                if not isinstance(d, str) or re.fullmatch(r"-?[0-9]+", d.strip()) is None:
                    bad_discriminant = True
                    break
                value = int(d.strip())
                if value < -0x80000000 or value > 0x7FFFFFFF:
                    bad_discriminant = True
                    break
                values.append(value)
            if bad_discriminant:
                defer_enum(t, "enum-non-literal-or-mixed-discriminant")
                continue
        else:
            values = list(range(len(variants)))
        cs_variants: list[dict[str, Any]] = []
        seen_cs: set[str] = set()
        seen_rust: set[str] = set()
        bad_reason: str | None = None
        for index, v in enumerate(variants):
            raw_variant = str(v.get("name", "")).removeprefix("r#")
            if re.fullmatch(r"[A-Za-z][A-Za-z0-9_]*", raw_variant) is None:
                bad_reason = "unsupported-variant-name"
                break
            cs_variant = _pascal(raw_variant) if ("_" in raw_variant or raw_variant.isupper()) else raw_variant[:1].upper() + raw_variant[1:]
            rust_variant = cs_variant
            if rust_variant in RUST_KEYWORDS or rust_variant == "Self":
                rust_variant += "_"
            if cs_variant in CS_KEYWORDS:
                cs_variant = "@" + cs_variant
            if not cs_variant or not rust_variant or cs_variant in seen_cs or rust_variant in seen_rust:
                bad_reason = "variant-name-collision"
                break
            seen_cs.add(cs_variant)
            seen_rust.add(rust_variant)
            cs_variants.append({
                "name": raw_variant,
                "cs_name": cs_variant,
                "rust_name": rust_variant,
                "index": index,
                "value": values[index],
                "explicit_discriminant": explicit[index] is not None,
                "doc": _doc(v.get("doc", "")),
            })
        if bad_reason is not None:
            defer_enum(t, bad_reason)
            continue
        if tid not in name_plan:
            defer_enum(t, "invalid-enum-name")
            continue
        entry = {
            "name": raw_name,
            "type_id": tid,
            "module": _type_module(tid),
            "file": str(t.get("file", "")),
            "generics": str(t.get("generics") or ""),
            "cfg": t.get("cfg"),
            "cs_name": name_plan[tid]["cs"],
            "rust_name": name_plan[tid]["rust"],
            "variants": cs_variants,
            "doc": _doc(t.get("doc", "")),
            "value_semantics": "explicit extracted discriminants when present, otherwise Rust declaration order",
            "wire_binding": "deferred",
            "executable": False,
        }
        generated_enums.append(entry)
        enum_by_type_id[tid] = entry
    generated_enums.sort(key=lambda e: e["type_id"])
    deferred_enums.sort(key=lambda e: e["type_id"])

    def scalar_type_for(member: dict[str, Any]) -> tuple[dict[str, str] | None, str | None]:
        returns = member.get("returns")
        if not isinstance(returns, dict):
            return None, "missing-return-type"
        kind = returns.get("kind")
        rname = returns.get("name")
        if kind == "primitive" and isinstance(rname, str) and rname in EXTRACTED_PRIMITIVES:
            cs_type, rust_type = EXTRACTED_PRIMITIVES[rname]
            return {"cs_type": cs_type, "rust_type": rust_type, "source_type": rname}, None
        if kind == "named" and isinstance(rname, str):
            matches = enum_types_by_simple.get(rname, [])
            if len(matches) == 1:
                et = matches[0]
                etid = str(et["id"])
                if etid in enum_by_type_id:
                    e = enum_by_type_id[etid]
                    return {
                        "cs_type": e["cs_name"],
                        "rust_type": e["rust_name"],
                        "source_type": e["type_id"],
                        "source_enum": e["name"],
                    }, None
                return None, f"return-enum-deferred:{enum_defer_reason.get(etid, 'enum-deferred')}"
            if len(matches) > 1:
                return None, f"ambiguous-enum-simple-name:{rname}"
            return None, f"non-scalar-return:named:{rname}"
        return None, f"non-scalar-return:{kind}:{rname}"

    generated_flag = {"field": 0, "getter": 0}
    generated_member_ids: set[str] = set()
    member_reasons: dict[str, str] = {}
    generated_structs: list[dict[str, Any]] = []

    for t in struct_types:
        tid = str(t["id"])
        raw_name = str(t.get("name", ""))
        base = _pascal(raw_name)
        if t.get("visibility", "public") != "public":
            deferred_type_reason[tid] = "type-not-public"
            continue
        if not base or tid not in name_plan:
            deferred_type_reason[tid] = "invalid-type-name"
            continue
        fields: list[dict[str, Any]] = []
        deferred_members: list[dict[str, Any]] = []
        used_rust: set[str] = {"status"}
        used_cs: set[str] = {"Status"}

        for member in members_by_owner.get(tid, []):
            kind = str(member.get("kind", ""))
            if kind not in ("field", "getter", "method"):
                continue
            mid = _member_id(member)
            member_name = str(member.get("name", ""))
            reason = _extracted_member_reason(member, t)
            scalar: dict[str, str] | None = None
            if reason is None:
                if kind == "method":
                    reason = "typed-method-deferred-not-self-describing"
                else:
                    scalar, reason = scalar_type_for(member)
            if reason is not None or scalar is None:
                reason = reason or "missing-structural-return-type"
                deferred_members.append({
                    "member": member_name,
                    "member_id": mid,
                    "member_kind": kind,
                    "reason": reason,
                })
                member_reasons[mid] = reason
                continue
            if kind == "field" and re.fullmatch(r"[0-9]+", member_name):
                # Positional tuple-struct fields have no identifier in Rust;
                # name them deterministically from the extracted tuple index.
                rust_field = f"field_{member_name}"
                cs_field = f"Field{member_name}"
            else:
                rust_field = _snake(member_name)
                cs_field = _pascal(member_name)
            if (
                not rust_field
                or not cs_field
                or re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", rust_field) is None
                or re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", cs_field) is None
                or cs_field in CS_KEYWORDS
            ):
                reason = "unsupported-member-name"
                deferred_members.append({"member": member_name, "member_id": mid, "member_kind": kind, "reason": reason})
                member_reasons[mid] = reason
                continue
            status_rust = f"{rust_field.rstrip('_')}_status"
            status_cs = f"{cs_field}Status"
            if rust_field in used_rust or cs_field in used_cs:
                reason = "generated-field-name-collision"
                deferred_members.append({"member": member_name, "member_id": mid, "member_kind": kind, "reason": reason})
                member_reasons[mid] = reason
                continue
            if status_rust in used_rust or status_cs in used_cs or status_rust == "status" or status_cs == "Status":
                reason = "status-companion-name-collision"
                deferred_members.append({"member": member_name, "member_id": mid, "member_kind": kind, "reason": reason})
                member_reasons[mid] = reason
                continue
            used_rust.add(rust_field)
            used_rust.add(status_rust)
            used_cs.add(cs_field)
            used_cs.add(status_cs)
            generated_flag[kind] = generated_flag.get(kind, 0) + 1
            generated_member_ids.add(mid)
            returns = member.get("returns") or {}
            fields.append({
                "name": rust_field,
                "source_member": member_name,
                "source_member_id": mid,
                "member_kind": kind,
                "cs_name": cs_field,
                "cs_type": scalar["cs_type"],
                "cs_type_nullable": f"{scalar['cs_type']}?",
                "status_name": status_rust,
                "status_cs_name": status_cs,
                "rust_type": scalar["rust_type"],
                "rust_type_optional": f"Option<{scalar['rust_type']}>",
                "source_type": scalar["source_type"],
                "source_return_kind": returns.get("kind"),
                "source_return_name": returns.get("name"),
                "source_return_display": str(returns.get("display", "")),
                "binding": "structural",
                "route": "none",
                "executable": False,
                "value_optional": True,
                "runtime_status": "deferred",
                "runtime_reason": "structural-contract-only-no-executable-runtime-route",
                "doc": _doc(member.get("doc", "")),
            })
        entry = {
            "name": raw_name,
            "type_id": tid,
            "module": _type_module(tid),
            "file": str(t.get("file", "")),
            "generics": str(t.get("generics") or ""),
            "cfg": t.get("cfg"),
            "cs_name": name_plan[tid]["cs"],
            "rust_name": name_plan[tid]["rust"],
            "doc": _doc(t.get("doc", "")),
            "fields": fields,
            "deferred_members": deferred_members,
            "typed_member_count": len(fields),
            "deferred_member_count": len(deferred_members),
            "executable": False,
        }
        generated_structs.append(entry)
    generated_structs.sort(key=lambda e: e["type_id"])

    for t in other_types:
        tid = str(t["id"])
        reason = "type-not-public" if t.get("visibility", "public") != "public" else f"type-kind-not-struct:{t.get('kind')}"
        deferred_type_reason[tid] = reason
        deferred_types.append({
            "name": str(t.get("name", "")),
            "type_id": tid,
            "kind": str(t.get("kind", "")),
            "module": _type_module(tid),
            "file": str(t.get("file", "")),
            "reason": reason,
        })
    deferred_types.sort(key=lambda e: e["type_id"])

    generated_struct_ids = {e["type_id"] for e in generated_structs}
    generated_enum_ids = {e["type_id"] for e in generated_enums}
    # Any field/getter/method not represented by an extracted structural property
    # must carry an explicit reason (including methods of enum owners).
    for member in members:
        kind = member.get("kind")
        if kind not in ("field", "getter", "method"):
            continue
        mid = _member_id(member)
        if mid in generated_member_ids or mid in member_reasons:
            continue
        owner = str(member.get("owner", ""))
        owner_type = types_by_id.get(owner, {"id": owner, "kind": "unknown"})
        reason = _extracted_member_reason(member, owner_type)
        if reason is None:
            if owner not in generated_struct_ids:
                reason = f"owner-not-a-struct:{owner_type.get('kind', 'unknown')}"
            elif kind == "method":
                reason = "typed-method-deferred-not-self-describing"
            else:
                reason = "deferred-no-structural-contract"
        member_reasons[mid] = reason
    for member in members:
        kind = member.get("kind")
        if kind not in ("field", "getter", "method"):
            continue
        mid = _member_id(member)
        if mid not in generated_member_ids and mid not in member_reasons:
            raise InventoryGeneratorError(f"internal error: extracted member {mid} has neither a generated property nor a deferral reason")

    total_fields = sum(len(e["fields"]) for e in generated_structs)
    total_variants = sum(len(e["variants"]) for e in generated_enums)
    total_deferred_members = sum(len(e["deferred_members"]) for e in generated_structs)
    summary = {
        "inventory_types": len(ordered_types),
        "inventory_structs": len(struct_types),
        "inventory_enums": len(enum_types),
        "struct_records": len(generated_structs),
        "struct_records_cfg_conditional": sum(1 for e in generated_structs if e.get("cfg") not in (None, "")),
        "deferred_types": len(deferred_types),
        "enums": len(generated_enums),
        "enum_variants": total_variants,
        "deferred_enums": len(deferred_enums),
        "fields": total_fields,
        "field_statuses": total_fields,
        "record_statuses": len(generated_structs),
        "deferred_members": total_deferred_members,
        "name_disambiguations": len(disambiguations),
        "executable_routes": 0,
        "unbound_fields": total_fields,
    }
    deferred_structs = sum(1 for d in deferred_types if d.get("kind") == "struct")
    _require(summary["struct_records"] + deferred_structs == summary["inventory_structs"],
             "extracted struct coverage arithmetic failed")
    _require(summary["enums"] + summary["deferred_enums"] == summary["inventory_enums"],
             "extracted enum coverage arithmetic failed")
    _require(total_fields == summary["fields"] == summary["field_statuses"] == summary["unbound_fields"],
             "extracted field count mismatch")
    external = {
        "layer": "structural-contracts",
        "executable": False,
        "runtime_binding": "none-structural-only",
        "namespace": EXTRACTED_CS_NAMESPACE,
        "rust_module": EXTRACTED_RUST_MODULE,
        "visibility": {
            "csharp": INVENTORY_CS_VISIBILITY,
            "rust": INVENTORY_RUST_VISIBILITY,
            "public_sdk_api": False,
            "user_facing": False,
            "progress_counted": False,
        },
        "note": (
            "Internal structural contracts auto-generated from extracted public inventory facts only; "
            "C# declarations are internal and Rust items are pub(crate), so this layer is not public SDK API, "
            "not user-facing and never progress. "
            "Properties are optional/nullable and carry per-field ReadStatus companions; no runtime route, "
            "provider request or conversion is generated here. Executable routes exist only in the "
            "overlay-selected model layer (existing Reader and reviewed typed wire families)."
        ),
        "summary": summary,
        "structs": generated_structs,
        "enums": generated_enums,
        "deferred_enums": deferred_enums,
        "deferred_types": deferred_types,
        "name_disambiguations": disambiguations,
    }
    internal = {
        "generated_member_ids": generated_member_ids,
        "member_reasons": member_reasons,
        "enum_reasons": enum_defer_reason,
        "deferred_type_reasons": deferred_type_reason,
        "generated_struct_ids": generated_struct_ids,
        "generated_enum_ids": generated_enum_ids,
        "fields_by_kind": generated_flag,
    }
    return external, internal


def build_inventory_model(
    inventory: dict[str, Any],
    overlay: dict[str, Any],
    inventory_digest: str,
    overlay_digest: str,
) -> dict[str, Any]:
    """Builds the complete deterministic inventory model + coverage from validated inputs."""
    _validate_overlay(overlay)
    _validate_inventory(inventory)
    types: list[dict[str, Any]] = inventory["types"]
    members: list[dict[str, Any]] = inventory["members"]
    types_by_id: dict[str, dict[str, Any]] = {}
    for t in types:
        tid = t.get("id")
        _require(isinstance(tid, str) and bool(tid), "inventory type row is missing string id")
        _require(tid not in types_by_id, f"duplicate inventory type id {tid!r}")
        types_by_id[tid] = t
    members_by_owner: dict[str, list[dict[str, Any]]] = {}
    member_ids: set[str] = set()
    for m in members:
        _require(isinstance(m, dict), "inventory member row must be an object")
        owner = m.get("owner")
        _require(isinstance(owner, str), "inventory member row is missing owner")
        mid = m.get("id")
        if isinstance(mid, str):
            _require(mid not in member_ids, f"duplicate inventory member id {mid!r}")
            member_ids.add(mid)
        members_by_owner.setdefault(owner, []).append(m)
    members_by_owner = {k: sorted(v, key=_member_sort_key) for k, v in members_by_owner.items()}

    # --- resolve overlay model roots -------------------------------------------------
    models: list[dict[str, Any]] = []
    for entry in overlay["models"]:
        root = entry["root"]
        root_type = types_by_id.get(root)
        if root_type is None:
            matches = [t for t in types if t.get("name") == root]
            _require(len(matches) == 1, f"overlay root {root!r} does not resolve to exactly one extracted type")
            root_type = matches[0]
        _require(root_type.get("kind") == "struct", f"overlay root {root!r} must resolve to an extracted struct type")
        models.append({
            "canonical": entry["canonical"],
            "root": root_type["id"],
            "root_requested": root,
            "target": entry.get("target", "none"),
            "root_type": root_type,
        })
    selected_root_ids = {m["root"] for m in models}
    model_by_canonical = {m["canonical"]: m for m in models}
    root_to_model = {m["root"]: m for m in models}

    # --- registries (never merged across surfaces) -----------------------------------
    registries: dict[str, list[dict[str, Any]]] = {
        "reader_properties": _registry_rows(inventory, "reader_properties"),
        "native_properties": _registry_rows(inventory, "native_properties"),
        "native_host_get": _registry_rows(inventory, "native_host_get"),
        "native_actions": _registry_rows(inventory, "native_actions"),
        "exec_allowlist": _registry_rows(inventory, "exec_allowlist"),
        "readmodel_operations": _registry_rows(inventory, "readmodel_operations"),
        "events": _registry_rows(inventory, "events"),
        "readmodel_hooks": _registry_rows(inventory, "readmodel_hooks"),
    }
    raw_actions_all = _registry_rows(inventory, "actions")
    stock_rows: list[dict[str, Any]] = []
    atomic_rows: list[dict[str, Any]] = []
    for row in raw_actions_all:
        action_set = row.get("set")
        if action_set is None:
            namespace = str(row.get("namespace", ""))
            action_set = "stock" if "STOCK" in namespace else ("atomic" if "ATOMIC" in namespace else None)
        _require(action_set in ("stock", "atomic"),
                 f"inventory action row {row.get('name')!r} id {row.get('id')} must declare set atomic|stock")
        (stock_rows if action_set == "stock" else atomic_rows).append(row)
    registries["wasm_stock_actions"] = stock_rows
    registries["wasm_atomic_actions"] = atomic_rows
    reader_rows = registries["reader_properties"]
    reader_by_normal: dict[str, dict[str, Any]] = {}
    for row in reader_rows:
        key = _normal(row["name"])
        _require(key not in reader_by_normal, f"duplicate Reader property name after normalization: {row['name']!r}")
        reader_by_normal[key] = row

    # --- eligible members per selected root ------------------------------------------
    def member_eligibility(m: dict[str, Any]) -> str | None:
        if m.get("visibility", "public") != "public":
            return "not-public"
        if m.get("unsafe") is True:
            return "unsafe"
        if m.get("cfg") not in (None, ""):
            return "cfg-conditional"
        if m.get("eligibility", "auto") != "auto":
            reason = m.get("reason") or "extractor-deferred"
            return str(reason)
        kind = m.get("kind")
        if kind == "field":
            if m.get("mutating") is True:
                return "mutating-field"
            return None
        if kind == "getter":
            if m.get("mutating") is True:
                return "mutating-receiver"
            if m.get("receiver") not in ("&self", "self"):
                return "non-readonly-receiver"
            params = m.get("params") or []
            if params:
                return "getter-with-parameters"
            return None
        if kind == "method":
            return "typed-method-deferred-not-self-describing"
        return "not-a-field-or-getter"

    candidates: dict[str, list[dict[str, Any]]] = {}
    candidate_reason: dict[str, str] = {}
    candidate_by_norm: dict[str, dict[str, dict[str, Any]]] = {}
    for m in models:
        canonical = m["canonical"]
        candidates[canonical] = []
        candidate_by_norm[canonical] = {}
        for member in members_by_owner.get(m["root"], []):
            kind = member.get("kind")
            if kind not in ("field", "getter", "method"):
                continue
            reason = member_eligibility(member)
            mid = str(member.get("id") or f"{member.get('owner')}#{member.get('name')}")
            if reason is not None:
                candidate_reason[mid] = reason
                continue
            candidates[canonical].append(member)
            candidate_by_norm[canonical].setdefault(_normal(str(member.get("name", ""))), member)

    # --- referenced enums & generated enums ------------------------------------------
    referenced_enum_names: set[str] = set()
    for m in models:
        for member in candidates[m["canonical"]]:
            returns = member.get("returns")
            if isinstance(returns, dict) and returns.get("kind") == "named":
                name = returns.get("name")
                if isinstance(name, str) and name and name not in PRIMITIVES:
                    referenced_enum_names.add(name)
    enums_by_name: dict[str, list[dict[str, Any]]] = {}
    for t in types:
        if t.get("kind") == "enum":
            enums_by_name.setdefault(str(t.get("name", "")), []).append(t)
    generated_enums: list[dict[str, Any]] = []
    enum_defer_reason: dict[str, str] = {}
    enum_by_type_id: dict[str, dict[str, Any]] = {}
    used_cs_type_names: set[str] = {name for _, name, _ in RAW_ID_ENUMS}
    used_cs_type_names.update(f"{m['canonical']}InventoryRecord" for m in models)
    for enum_name in sorted(referenced_enum_names):
        matches = enums_by_name.get(enum_name, [])
        if len(matches) == 0:
            continue
        if len(matches) > 1:
            for t in matches:
                enum_defer_reason[t["id"]] = "ambiguous-enum-simple-name"
            continue
        t = matches[0]
        tid = t["id"]
        cs_name = f"Inventory{_pascal(enum_name)}"
        if _pascal(enum_name) == "":
            enum_defer_reason[tid] = "invalid-enum-name"
            continue
        if cs_name in used_cs_type_names:
            enum_defer_reason[tid] = f"generated-name-collision:{cs_name}"
            continue
        variants = [v for v in members_by_owner.get(tid, []) if v.get("kind") == "variant"]
        if not variants:
            enum_defer_reason[tid] = "enum-has-no-variants"
            continue
        suspicious = [v for v in variants if v.get("cfg") not in (None, "") or v.get("unsafe") is True]
        if suspicious:
            enum_defer_reason[tid] = "variant-not-auto-eligible"
            continue
        non_fieldless = [v for v in variants if not _enum_variant_fieldless(v, str(t.get("name", "")))]
        if non_fieldless:
            enum_defer_reason[tid] = "enum-not-fieldless"
            continue
        explicit = [v.get("discriminant") for v in variants]
        if any(d is not None for d in explicit):
            values: list[int] = []
            bad_discriminant = False
            for d in explicit:
                if not isinstance(d, str) or re.fullmatch(r"-?[0-9]+", d.strip()) is None:
                    bad_discriminant = True
                    break
                value = int(d.strip())
                if value < -0x80000000 or value > 0x7FFFFFFF:
                    bad_discriminant = True
                    break
                values.append(value)
            if bad_discriminant:
                enum_defer_reason[tid] = "enum-non-literal-or-mixed-discriminant"
                continue
        else:
            values = list(range(len(variants)))
        rust_name = f"Inventory{_pascal(enum_name)}"
        cs_variants: list[dict[str, Any]] = []
        seen_cs: set[str] = set()
        seen_rust: set[str] = set()
        bad = False
        for index, v in enumerate(variants):
            raw_name = str(v.get("name", "")).removeprefix("r#")
            if not re.fullmatch(r"[A-Za-z][A-Za-z0-9_]*", raw_name):
                bad = True
                enum_defer_reason[tid] = "unsupported-variant-name"
                break
            cs_variant = _pascal(raw_name) if ("_" in raw_name or raw_name.isupper()) else raw_name[:1].upper() + raw_name[1:]
            rust_variant = cs_variant
            if rust_variant in RUST_KEYWORDS or rust_variant == "Self":
                rust_variant += "_"
            if cs_variant in CS_KEYWORDS:
                cs_variant = "@" + cs_variant
            if cs_variant in seen_cs or rust_variant in seen_rust or not cs_variant or not rust_variant:
                bad = True
                enum_defer_reason[tid] = "variant-name-collision"
                break
            seen_cs.add(cs_variant)
            seen_rust.add(rust_variant)
            cs_variants.append({
                "name": raw_name,
                "cs_name": cs_variant,
                "rust_name": rust_variant,
                "index": index,
                "value": values[index],
                "explicit_discriminants": any(d is not None for d in explicit),
                "doc": _doc(v.get("doc", "")),
            })
        if bad:
            continue
        used_cs_type_names.add(cs_name)
        entry = {
            "name": enum_name,
            "type_id": tid,
            "cs_name": cs_name,
            "rust_name": rust_name,
            "variants": cs_variants,
            "doc": _doc(t.get("doc", "")),
        }
        generated_enums.append(entry)
        enum_by_type_id[tid] = entry
    generated_enum_by_name = {e["name"]: e for e in generated_enums}

    # --- resolve Reader routes (auto name-match + overlay explicit bindings) ---------
    # overlay binding lookup by (canonical, normalized property)
    binding_by_key: dict[tuple[str, str], dict[str, Any]] = {}
    overlay_binding_props: set[tuple[str, str]] = set()
    for binding in overlay.get("reader_bindings", []):
        prop_norm = _normal(binding["property"])
        row = reader_by_normal.get(prop_norm)
        _require(row is not None, f"overlay Reader binding property {binding['property']!r} is not in the wasm-ext Reader registry")
        rid = int(row["id"])
        _require(rid in ENTITY_EXECUTABLE_READER_IDS,
                 f"overlay Reader binding {binding['property']!r} (id {rid}) has no executable public Reader read path for an entity-subject inventory model; it must stay deferred")
        canonical = binding["model"]
        _require(canonical in model_by_canonical, f"overlay Reader binding names unknown model {canonical!r}")
        model = model_by_canonical[canonical]
        if model["target"] != "subject":
            raise InventoryGeneratorError(
                f"overlay Reader binding for {canonical}.{binding['property']} requires target 'subject'; Reader family reads entity subjects only"
            )
        _require(
            model["root"] in READER_ENTITY_SUBJECT_ROOTS,
            f"overlay Reader binding for {canonical}.{binding['property']} requires an extracted entity-subject root; "
            f"{model['root']!r} is not an entity subject",
        )
        member = None
        for cand in candidates[canonical]:
            if _normal(str(cand.get("name", ""))) == _normal(binding["member"]):
                member = cand
                break
        _require(member is not None,
                 f"overlay Reader binding member {canonical}.{binding['member']} is not an auto-eligible extracted member of root {model['root']}")
        key = (canonical, prop_norm)
        binding_by_key[key] = {"binding": binding, "row": row, "member": member, "conversion": binding.get("conversion", "raw_i64")}
        overlay_binding_props.add(key)

    auto_props: set[int] = set()
    overlay_only_props: set[int] = set()
    refined_props: set[int] = set()
    deferred_member_reason: dict[str, str] = dict(candidate_reason)

    # Determine field plan per model first (bindings), then render types in source order.
    field_plans: dict[str, dict[str, dict[str, Any]]] = {m["canonical"]: {} for m in models}
    member_auto_route: dict[str, dict[str, Any]] = {}
    # explicit overlay bindings first (they resolve/refine routes)
    for canonical in [m["canonical"] for m in models]:
        model = model_by_canonical[canonical]
        for (bcanon, prop_norm), info in binding_by_key.items():
            if bcanon != canonical:
                continue
            member = info["member"]
            mid = str(member.get("id") or f"{member.get('owner')}#{member.get('name')}")
            row = info["row"]
            # Is this the same member an auto name match would choose?
            auto_match = candidate_by_norm[canonical].get(prop_norm)
            auto_mid = str(auto_match.get("id")) if auto_match is not None else None
            is_refinement = auto_mid == mid
            if auto_match is not None and not is_refinement:
                # Overlay redirects an auto-matched property name to another member.
                raise InventoryGeneratorError(
                    f"overlay Reader binding {canonical}.{info['binding']['property']} targets {member.get('name')!r} "
                    f"but auto-match would target {auto_match.get('name')!r}; ambiguous Reader route"
                )
            if member.get("kind") == "field":
                field_plans[canonical][mid] = {
                    "source": "reader",
                    "member": member,
                    "property": str(row["name"]),
                    "property_id": int(row["id"]),
                    "conversion": info["conversion"],
                    "route": "refined" if is_refinement else "overlay",
                }
            else:
                field_plans[canonical][mid] = {
                    "source": "reader",
                    "member": member,
                    "property": str(row["name"]),
                    "property_id": int(row["id"]),
                    "conversion": info["conversion"],
                    "route": "refined" if is_refinement else "overlay",
                }
            if is_refinement:
                refined_props.add(int(row["id"]))
            else:
                overlay_only_props.add(int(row["id"]))
    # auto name-matched Reader routes (only entity-subject models / supported ids)
    for model in models:
        canonical = model["canonical"]
        if model["target"] != "subject" or model["root"] not in READER_ENTITY_SUBJECT_ROOTS:
            continue
        for member in candidates[canonical]:
            mid = str(member.get("id") or f"{member.get('owner')}#{member.get('name')}")
            norm = _normal(str(member.get("name", "")))
            row = reader_by_normal.get(norm)
            if row is None:
                continue
            rid = int(row["id"])
            if rid not in ENTITY_EXECUTABLE_READER_IDS:
                deferred_member_reason[mid] = "reader-id-has-no-executable-public-read-path"
                continue
            if mid in field_plans[canonical]:
                # Explicit overlay binding owns this member. If it is a
                # refinement of the auto name match, the base route is still
                # auto-matched coverage; an overlay-only redirect is counted
                # under overlay_only_props instead.
                if (canonical, norm) in binding_by_key:
                    auto_props.add(rid)
                continue
            field_plans[canonical][mid] = {
                "source": "reader",
                "member": member,
                "property": str(row["name"]),
                "property_id": rid,
                "conversion": "raw_i64",
                "route": "auto",
            }
            auto_props.add(rid)
    _require(auto_props.isdisjoint(overlay_only_props), "internal error: Reader auto/overlay route sets overlap")

    # Auto-bind reviewed existing typed wire families. The static vocabulary
    # above is keyed by exact extracted root type id and every candidate is
    # type-checked against the extracted return shape before a route is granted.
    typed_bindings: list[dict[str, Any]] = []
    typed_rejections: list[dict[str, Any]] = []
    typed_bound_wire_fields: dict[str, set[str]] = {key: set() for key in TYPED_WIRE_FAMILIES}
    typed_rejected_wire_fields: dict[str, set[str]] = {key: set() for key in TYPED_WIRE_FAMILIES}
    for model in models:
        canonical = model["canonical"]
        family_key = TYPED_WIRE_ROOT_FAMILIES.get(model["root"])
        if family_key is None:
            continue
        family_def = TYPED_WIRE_FAMILIES[family_key]
        _require(
            model["target"] == family_def["resolver"],
            f"typed wire family {family_def['family']} for {canonical} resolves by target "
            f"{family_def['resolver']!r} and requires overlay target {family_def['resolver']!r}",
        )
        # A reviewed entry may name a differently-spelled extracted member of
        # the selected root (for example MapCellField MapWidth is the
        # ResolvedTerrainGrid `width` getter). The mapping is static vocabulary,
        # never overlay-supplied member enumeration.
        entries_by_member: dict[str, dict[str, Any]] = {}
        for entry in family_def["fields"]:
            extracted_member = entry.get("extracted_member", entry["name"])
            _require(
                extracted_member not in entries_by_member,
                f"typed wire family {family_key} maps two wire fields to extracted member {extracted_member!r}",
            )
            entries_by_member[extracted_member] = entry
        for member in candidates[canonical]:
            member_name = str(member.get("name", ""))
            entry = entries_by_member.get(member_name)
            if entry is None:
                continue
            mid = str(member.get("id") or f"{member.get('owner')}#{member.get('name')}")
            _require(
                mid not in field_plans[canonical],
                f"member {canonical}.{member_name} already has a route; typed wire auto-binding is ambiguous",
            )
            returns = member.get("returns")
            rkind = returns.get("kind") if isinstance(returns, dict) else None
            rname = returns.get("name") if isinstance(returns, dict) else None
            if entry["presence_only"]:
                extracted_ok = rkind == "named" and rname == entry["extracted_type"]
                wire_ok = True
            else:
                extracted_ok = rkind == "primitive" and rname == entry["extracted_type"]
                wire_ok = entry["wire_type"] == entry["extracted_type"] or (
                    entry.get("widening") is True
                    and (entry["extracted_type"], entry["wire_type"]) in REVIEWED_WIDENINGS
                )
            if not (extracted_ok and wire_ok):
                if not extracted_ok:
                    reason = (
                        f"extracted-return-{rkind}:{rname} does not match reviewed extracted type "
                        f"{entry['extracted_type']}"
                    )
                else:
                    reason = (
                        f"existing conversion {entry['conversion']} yields {entry['wire_type']} "
                        f"but extracted return is {entry['extracted_type']}"
                    )
                typed_rejections.append({
                    "model": canonical,
                    "member": member_name,
                    "member_id": mid,
                    "family": family_key,
                    "family_name": family_def["family"],
                    "wire_family_id": family_def["wire_family_id"],
                    "wire_field": entry["name"],
                    "wire_field_id": entry["field_id"],
                    "conversion": entry["conversion"],
                    "converted_type": entry["wire_type"],
                    "extracted_type": entry["extracted_type"],
                    "reason": reason,
                })
                typed_rejected_wire_fields[family_key].add(entry["name"])
                deferred_member_reason[mid] = f"typed-wire-mapping-rejected:{reason}"
                continue
            field_plans[canonical][mid] = {
                "source": "wire",
                "member": member,
                "family": family_key,
                "field_id": entry["field_id"],
                "wire_field": entry["name"],
                "wire_variant": entry["variant"],
                "presence_only": entry["presence_only"],
                "conversion": entry["conversion"],
                "route": "auto",
            }
            typed_bound_wire_fields[family_key].add(entry["name"])
            typed_bindings.append({
                "model": canonical,
                "member": member_name,
                "member_id": mid,
                "family": family_key,
                "family_name": family_def["family"],
                "wire_family_id": family_def["wire_family_id"],
                "resolver": family_def["resolver"],
                "wire_field": entry["name"],
                "wire_field_id": entry["field_id"],
                "wire_variant": entry["variant"],
                "conversion": entry["conversion"],
                "presence_only": entry["presence_only"],
                "route": "auto",
            })
            if entry.get("extracted_member") is not None:
                typed_bindings[-1]["extracted_member"] = entry["extracted_member"]

    # --- build model records ----------------------------------------------------------
    for model in models:
        canonical = model["canonical"]
        plan = field_plans[canonical]
        used_rust_fields: set[str] = {"status"}
        used_cs_fields: set[str] = {"Status"}
        fields: list[dict[str, Any]] = []
        for member in candidates[canonical]:
            mid = str(member.get("id") or f"{member.get('owner')}#{member.get('name')}")
            member_name = str(member.get("name", ""))
            rust_field = _snake(member_name)
            cs_field = _pascal(member_name)
            if not rust_field or not cs_field or re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", rust_field) is None:
                deferred_member_reason[mid] = "unsupported-member-name"
                continue
            if rust_field in used_rust_fields or cs_field in used_cs_fields:
                deferred_member_reason[mid] = "generated-field-name-collision"
                continue
            status_rust = f"{rust_field.rstrip('_')}_status"
            status_cs = f"{cs_field}Status"
            if status_rust in used_rust_fields or status_cs in used_cs_fields or status_rust == "status" or status_cs == "Status":
                deferred_member_reason[mid] = "status-companion-name-collision"
                continue
            binding = plan.get(mid)
            if binding is not None:
                cs_type, rust_type, rust_default, cs_conv, cs_read, rust_accessor = CONVERSIONS[binding["conversion"]]
                cs_default = "0UL" if cs_type == "ulong" else ("0.0f" if cs_type == "float" else ("0.0" if cs_type == "double" else ("false" if cs_type == "bool" else "0")))
                bound = {
                    "name": rust_field,
                    "source_member": member_name,
                    "member_kind": member.get("kind"),
                    "cs_name": cs_field,
                    "status_name": status_rust,
                    "status_cs_name": status_cs,
                    "cs_type": cs_type,
                    "rust_type": rust_type,
                    "rust_default": rust_default,
                    "cs_default": cs_default,
                    "cs_cast": "",
                    "conversion": binding["conversion"],
                    "cs_conversion": cs_conv,
                    "cs_read": cs_read,
                    "rust_accessor": rust_accessor,
                    "route": binding["route"],
                    "reason": None,
                    "doc": _doc(member.get("doc", "")),
                }
                if binding["source"] == "reader":
                    bound.update({
                        "binding": "reader",
                        "family": "Reader",
                        "resolver": "subject",
                        "property": binding["property"],
                        "property_id": binding["property_id"],
                        "wire_field": None,
                        "wire_field_id": None,
                        "wire_variant": None,
                        "presence_only": False,
                        "executable": model["target"] == "subject" and binding["property_id"] in ENTITY_EXECUTABLE_READER_IDS,
                    })
                else:
                    family_def = TYPED_WIRE_FAMILIES[binding["family"]]
                    bound.update({
                        "binding": binding["family"],
                        "family": family_def["family"],
                        "resolver": family_def["resolver"],
                        "property": None,
                        "property_id": None,
                        "wire_field": binding["wire_field"],
                        "wire_field_id": binding["field_id"],
                        "wire_variant": binding["wire_variant"],
                        "presence_only": binding["presence_only"],
                        "executable": model["target"] == family_def["resolver"],
                    })
                    _require(bound["executable"], f"internal error: typed wire route for {canonical}.{rust_field} is not executable")
                field = bound
            else:
                returns = member.get("returns")
                if not isinstance(returns, dict):
                    deferred_member_reason[mid] = "missing-return-type"
                    continue
                kind = returns.get("kind")
                rname = returns.get("name")
                cs_type = rust_type = None
                if kind == "primitive" and isinstance(rname, str) and rname in PRIMITIVES:
                    cs_type, rust_type, cs_default = PRIMITIVES[rname]
                    rust_default = RUST_DEFAULTS[rname]
                elif kind == "named" and isinstance(rname, str) and rname in generated_enum_by_name:
                    cs_type = rust_type = generated_enum_by_name[rname]["cs_name"]
                    rust_default = f"{generated_enum_by_name[rname]['rust_name']}::{generated_enum_by_name[rname]['variants'][0]['rust_name']}"
                    cs_type = generated_enum_by_name[rname]["cs_name"]
                    rust_type = generated_enum_by_name[rname]["rust_name"]
                    cs_default = "default"
                elif kind == "named" and isinstance(rname, str) and rname in enums_by_name:
                    enum_match = enums_by_name.get(rname, [])
                    reason = enum_defer_reason.get(enum_match[0]["id"], "referenced-enum-deferred") if enum_match else "referenced-enum-deferred"
                    deferred_member_reason[mid] = f"return-enum-deferred:{reason}"
                    continue
                else:
                    deferred_member_reason[mid] = f"non-scalar-return:{kind}:{rname}"
                    continue
                field = {
                    "name": rust_field,
                    "source_member": member_name,
                    "member_kind": member.get("kind"),
                    "cs_name": cs_field,
                    "status_name": status_rust,
                    "status_cs_name": status_cs,
                    "cs_type": cs_type,
                    "rust_type": rust_type,
                    "rust_default": rust_default,
                    "cs_default": cs_default,
                    "cs_cast": "",
                    "binding": "deferred",
                    "family": None,
                    "resolver": None,
                    "property": None,
                    "property_id": None,
                    "wire_field": None,
                    "wire_field_id": None,
                    "wire_variant": None,
                    "presence_only": False,
                    "conversion": None,
                    "cs_conversion": None,
                    "cs_read": None,
                    "rust_accessor": None,
                    "route": "deferred",
                    "executable": False,
                    "reason": "unbound:no-executable-public-inventory-read-route",
                    "doc": _doc(member.get("doc", "")),
                }
            used_rust_fields.add(rust_field)
            used_rust_fields.add(status_rust)
            used_cs_fields.add(cs_field)
            used_cs_fields.add(status_cs)
            fields.append(field)
        model["fields"] = fields
        model["record_cs"] = f"{canonical}InventoryRecord"
        model["snapshot_rust"] = f"{canonical}InventorySnapshot"
        model["sources_rust"] = "".join(ch if ch.islower() or ch.isdigit() else ("_" + ch if i else ch) for i, ch in enumerate(canonical)).upper() + "_INVENTORY_SOURCES"
        model["fill_fn"] = "fill_" + "".join(ch if ch.islower() or ch.isdigit() else ("_" + ch if i else ch) for i, ch in enumerate(canonical)).lower() + "_inventory"
        model["collect_fn"] = "collect_" + "".join(ch if ch.islower() or ch.isdigit() else ("_" + ch if i else ch) for i, ch in enumerate(canonical)).lower() + "_inventory"
        model["executable_fields"] = [f for f in fields if f["executable"]]
        unique_rust = {f["name"] for f in fields} | {f["status_name"] for f in fields}
        _require(len(unique_rust) == len(fields) * 2, f"internal error: duplicate Rust field names for {canonical}")
        unique_cs = {f["cs_name"] for f in fields} | {f["status_cs_name"] for f in fields}
        _require(len(unique_cs) == len(fields) * 2, f"internal error: duplicate C# property names for {canonical}")

    # --- collision-proof global name checks -------------------------------------------
    cs_public_names = {m["record_cs"] for m in models} | {e["cs_name"] for e in generated_enums} | {n for _, n, _ in RAW_ID_ENUMS}
    _require(len(cs_public_names) == len(models) + len(generated_enums) + len(RAW_ID_ENUMS), "generated C# public type name collision")
    rust_public_names = {m["snapshot_rust"] for m in models} | {e["rust_name"] for e in generated_enums}
    _require(len(rust_public_names) == len(models) + len(generated_enums), "generated Rust public type name collision")

    # --- raw registry descriptors + raw ID enums --------------------------------------
    def raw_id_enum_rows(kind: str) -> list[dict[str, Any]]:
        if kind == "wasm_stock":
            return stock_rows
        if kind == "wasm_atomic":
            return atomic_rows
        if kind == "native_actions":
            return registries["native_actions"]
        return registries["events"]

    raw_id_enums: list[dict[str, Any]] = []
    for kind, enum_name, doc in RAW_ID_ENUMS:
        rows = raw_id_enum_rows(kind)
        members_out: list[dict[str, Any]] = []
        used_cs: set[str] = set()
        for row in rows:
            rid = int(row["id"])
            if rid < 0 or rid > 0x7FFFFFFF:
                continue
            raw_name = str(row.get("name", ""))
            base = _pascal(raw_name) or f"Id{rid}"
            if base in CS_KEYWORDS:
                base = "@" + base
            cand = base
            if cand in used_cs:
                cand = f"{base}_{rid}"
            suffix = 1
            while cand in used_cs:
                cand = f"{base}_{rid}_{suffix}"
                suffix += 1
            used_cs.add(cand)
            members_out.append({"name": cand, "row_name": raw_name, "id": rid, "surface": str(row.get("surface", ""))})
        raw_id_enums.append({
            "kind": kind,
            "name": enum_name,
            "doc": doc,
            "members": members_out,
            "raw_count": len(rows),
            "skipped": len(rows) - len(members_out),
        })

    # --- extracted structural contract layer (all public extracted types) ------------
    # Built purely from extracted inventory facts; the overlay is never consulted.
    extracted_layer, extracted_internal = _build_extracted_layer(
        inventory,
        types,
        types_by_id,
        members_by_owner,
        cs_public_names,
        rust_public_names,
    )
    extracted_generated_member_ids: set[str] = extracted_internal["generated_member_ids"]
    extracted_member_reasons: dict[str, str] = extracted_internal["member_reasons"]

    # --- coverage facets (raw = auto + overlay + deferred, guarded) ------------------
    generated_field_count = {"field": 0, "getter": 0}
    for model in models:
        for f in model["fields"]:
            generated_field_count[f["member_kind"]] = generated_field_count.get(f["member_kind"], 0) + 1
    generated_variant_count = sum(len(e["variants"]) for e in generated_enums)

    kind_counts: dict[str, int] = {}
    for t in types:
        k = str(t.get("kind", "other"))
        kind_counts[k] = kind_counts.get(k, 0) + 1
    member_kind_counts: dict[str, int] = {}
    for m in members:
        k = str(m.get("kind", "other"))
        member_kind_counts[k] = member_kind_counts.get(k, 0) + 1

    # For every overlay-layer generated field, record the exact member id from the candidate that produced it.
    # A generated field name+member_kind maps 1:1 to a candidate in that root.
    overlay_generated_member_ids: set[str] = set()
    for model in models:
        by_key: dict[tuple[str, str], str] = {}
        for member in candidates[model["canonical"]]:
            mid = str(member.get("id") or f"{member.get('owner')}#{member.get('name')}")
            by_key[(_snake(str(member.get("name", ""))), str(member.get("kind")))] = mid
        for f in model["fields"]:
            mid = by_key.get((f["name"], f["member_kind"]))
            _require(mid is not None, f"internal error: generated field {model['canonical']}.{f['name']} has no source member")
            overlay_generated_member_ids.add(mid)
    auto_generated_member_ids = overlay_generated_member_ids | extracted_generated_member_ids
    # Members the structural layer defers as complex but the overlay runtime
    # layer types through a real route (Reader or reviewed typed wire family).
    structural_deferred_overlay_overlap = len(overlay_generated_member_ids & set(extracted_member_reasons))
    _require(overlay_generated_member_ids <= {_member_id(m) for m in members},
             "internal error: overlay-generated member id not present in inventory")
    _require(extracted_generated_member_ids <= {_member_id(m) for m in members},
             "internal error: extracted-generated member id not present in inventory")
    members_by_mid = {_member_id(m): m for m in members if m.get("kind") in ("field", "getter", "method", "variant")}
    _require(len(members_by_mid) == sum(1 for m in members if m.get("kind") in ("field", "getter", "method", "variant")),
             "internal error: duplicate inventory member id in coverage accounting")

    def member_facet(kind: str, auto_count: int) -> dict[str, Any]:
        raw = member_kind_counts.get(kind, 0)
        deferred = raw - auto_count
        _require(deferred >= 0, f"negative deferred count for {kind}")
        reasons: dict[str, int] = {}
        for member in members:
            if member.get("kind") != kind:
                continue
            mid = _member_id(member)
            if mid in auto_generated_member_ids:
                continue
            reason = extracted_member_reasons.get(mid)
            if reason is None:
                owner = str(member.get("owner", ""))
                owner_type = types_by_id.get(owner)
                if owner_type is not None and owner_type.get("kind") != "struct":
                    reason = f"owner-not-a-struct:{owner_type.get('kind', 'unknown')}"
                else:
                    reason = "deferred-no-structural-contract-reason"
            _dedupe_member_reason(reasons, reason)
        _require(sum(reasons.values()) == deferred,
                 f"coverage reason arithmetic mismatch for {kind}: {sum(reasons.values())} != {deferred}")
        return {"facet": kind, "raw": raw, "auto": auto_count, "overlay": 0, "deferred": deferred, "reasons": reasons}

    def auto_member_count(kind: str) -> int:
        return sum(
            1 for m in members
            if m.get("kind") == kind and _member_id(m) in auto_generated_member_ids
        )

    facets: list[dict[str, Any]] = []
    # Types facet (non-enum types): structural extracted records cover every
    # public extracted struct, including cfg-conditional declarations whose
    # members stay deferred.
    raw_types = sum(1 for t in types if t.get("kind") != "enum")
    auto_types = len(extracted_layer["structs"])
    deferred_types = raw_types - auto_types
    _require(deferred_types >= 0, "negative deferred type count")
    type_reasons: dict[str, int] = {}
    for t in types:
        if t.get("kind") == "enum" or t["id"] in extracted_internal["generated_struct_ids"]:
            continue
        _dedupe_member_reason(type_reasons, extracted_internal["deferred_type_reasons"].get(t["id"], "type-not-struct"))
    _require(sum(type_reasons.values()) == deferred_types, "coverage reason arithmetic mismatch for types")
    facets.append({"facet": "types (struct/union/alias)", "raw": raw_types, "auto": auto_types, "overlay": 0, "deferred": deferred_types, "reasons": type_reasons})
    # Enums facet: safe fieldless extracted enums are structurally generated;
    # payload/generic/cfg enums stay deferred with an explicit reason.
    raw_enums = sum(1 for t in types if t.get("kind") == "enum")
    auto_enum_ids = {str(e["type_id"]) for e in generated_enums} | set(extracted_internal["generated_enum_ids"])
    auto_enums = len(auto_enum_ids)
    deferred_enums = raw_enums - auto_enums
    _require(deferred_enums >= 0, "negative deferred enum count")
    enum_reasons: dict[str, int] = {}
    for t in types:
        if t.get("kind") != "enum" or t["id"] in auto_enum_ids:
            continue
        _dedupe_member_reason(enum_reasons, extracted_internal["enum_reasons"].get(t["id"], "enum-deferred"))
    _require(sum(enum_reasons.values()) == deferred_enums, "coverage reason arithmetic mismatch for enums")
    facets.append({"facet": "enums", "raw": raw_enums, "auto": auto_enums, "overlay": 0, "deferred": deferred_enums, "reasons": enum_reasons})
    # Members facets: auto counts the union of members that received a typed
    # record property in the overlay runtime layer or the extracted structural
    # contract layer (each member counted once). Only the overlay layer's
    # Reader-bound subset is executable; see coverage.execution.
    facets.append(member_facet("field", auto_member_count("field")))
    facets.append(member_facet("getter", auto_member_count("getter")))
    facets.append(member_facet("method", auto_member_count("method")))
    # Variants facet: every variant of a structurally generated enum is emitted.
    raw_variants = member_kind_counts.get("variant", 0)
    auto_variants = sum(
        1 for m in members
        if m.get("kind") == "variant" and str(m.get("owner", "")) in auto_enum_ids
    )
    deferred_variants = raw_variants - auto_variants
    _require(deferred_variants >= 0, "negative deferred enum variant count")
    variant_reasons: dict[str, int] = {}
    for member in members:
        if member.get("kind") != "variant":
            continue
        owner = str(member.get("owner", ""))
        if owner in auto_enum_ids:
            continue
        owner_type = types_by_id.get(owner)
        if owner_type is not None and owner_type.get("kind") == "enum":
            _dedupe_member_reason(variant_reasons, extracted_internal["enum_reasons"].get(owner, "enum-deferred"))
        else:
            _dedupe_member_reason(variant_reasons, "variant-of-non-enum-or-unscoped-owner")
    _require(sum(variant_reasons.values()) == deferred_variants, "coverage reason arithmetic mismatch for enum variants")
    facets.append({"facet": "enum variants", "raw": raw_variants, "auto": auto_variants, "overlay": 0, "deferred": deferred_variants, "reasons": variant_reasons})
    # Reader properties facet
    raw_reader = len(reader_rows)
    auto_reader = len(auto_props)
    overlay_reader = len(overlay_only_props)
    _require(auto_props.isdisjoint(overlay_only_props), "internal error: Reader auto/overlay property sets overlap")
    deferred_reader = raw_reader - auto_reader - overlay_reader
    _require(deferred_reader >= 0, "negative deferred Reader property count")
    reader_reasons: dict[str, int] = {}
    for row in reader_rows:
        rid = int(row["id"])
        if rid in auto_props or rid in overlay_only_props:
            continue
        _dedupe_member_reason(reader_reasons, "no-executable-auto-or-overlay-route-on-selected-root")
    _require(sum(reader_reasons.values()) == deferred_reader, "coverage reason arithmetic mismatch for Reader properties")
    facets.append({"facet": "Reader properties (wasm-ext)", "raw": raw_reader, "auto": auto_reader, "overlay": overlay_reader, "deferred": deferred_reader, "reasons": reader_reasons})
    # Native properties facets
    for key, label, reason in (
        ("native_properties", "Native properties (native-abi OreoProperty)", "native-abi-property-not-bound-to-inventory-reader-family"),
        ("native_host_get", "Native host_get ids", "native-host-get-not-bound-no-typed-inventory-route"),
    ):
        raw_native = len(registries[key])
        facets.append({"facet": label, "raw": raw_native, "auto": 0, "overlay": 0, "deferred": raw_native, "reasons": {reason: raw_native} if raw_native else {}})
    # Actions facets (per surface; never merged)
    for rows, label, reason in (
        (stock_rows, "Actions (wasm-ext stock)", "typed-action-execution-deferred-raw-id-entry-only"),
        (atomic_rows, "Actions (wasm-ext atomic)", "typed-action-execution-deferred-raw-id-entry-only"),
        (registries["native_actions"], "Actions (native-abi OreoAction)", "typed-action-execution-deferred-raw-id-entry-only"),
        (registries["exec_allowlist"], "Actions (ext-modules-exec allowlist)", "executable-allowlist-not-self-describing-typed-contract"),
        (registries["readmodel_operations"], "Operations (readmodel curated)", "covered-by-legacy-operation-model-not-duplicated"),
    ):
        raw_n = len(rows)
        facets.append({"facet": label, "raw": raw_n, "auto": 0, "overlay": 0, "deferred": raw_n, "reasons": {reason: raw_n} if raw_n else {}})
    # Hooks/events facets
    for key, label, reason in (
        ("events", "Hooks/events (native-abi OreoAbi)", "typed-hook-dispatch-deferred-raw-id-entry-only"),
        ("readmodel_hooks", "Hooks/events (readmodel curated)", "covered-by-legacy-operation-model-not-duplicated"),
    ):
        raw_n = len(registries[key])
        facets.append({"facet": label, "raw": raw_n, "auto": 0, "overlay": 0, "deferred": raw_n, "reasons": {reason: raw_n} if raw_n else {}})
    for facet in facets:
        _require(facet["raw"] == facet["auto"] + facet["overlay"] + facet["deferred"],
                 f"coverage arithmetic failed for {facet['facet']}: {facet['raw']} != {facet['auto']}+{facet['overlay']}+{facet['deferred']}")
        _require(sum((facet.get("reasons") or {}).values()) == facet["deferred"],
                 f"coverage deferred reasons failed for {facet['facet']}")

    totals = {
        "facets": len(facets),
        "raw": sum(f["raw"] for f in facets),
        "auto": sum(f["auto"] for f in facets),
        "overlay": sum(f["overlay"] for f in facets),
        "deferred": sum(f["deferred"] for f in facets),
    }
    _require(totals["raw"] == totals["auto"] + totals["overlay"] + totals["deferred"], "coverage total arithmetic failed")

    executable_routes = []
    for model in models:
        for f in model["fields"]:
            if f["executable"]:
                executable_routes.append({
                    "model": model["canonical"],
                    "field": f["name"],
                    "binding": f["binding"],
                    "family": f["family"],
                    "resolver": f["resolver"],
                    "property": f["property"],
                    "property_id": f["property_id"],
                    "wire_field": f["wire_field"],
                    "wire_field_id": f["wire_field_id"],
                    "conversion": f["conversion"],
                    "route": f["route"],
                })
    executable_reader_routes = [route for route in executable_routes if route["binding"] == "reader"]
    executable_typed_wire_routes = [route for route in executable_routes if route["binding"] in TYPED_WIRE_FAMILIES]
    _require(
        len(executable_reader_routes) + len(executable_typed_wire_routes) == len(executable_routes),
        "internal error: executable route is neither existing Reader nor reviewed typed-wire family",
    )
    typed_wire_vocabulary = []
    typed_wire_routes_by_family: dict[str, dict[str, Any]] = {}
    typed_unmapped: list[dict[str, Any]] = []
    for family_key, family_def in TYPED_WIRE_FAMILIES.items():
        typed_wire_vocabulary.append({
            "binding": family_key,
            "family": family_def["family"],
            "wire_family_id": family_def["wire_family_id"],
            "resolver": family_def["resolver"],
            "provider_method": family_def["provider_method"],
            "fields": [dict(entry) for entry in family_def["fields"]],
        })
        family_models = [m["canonical"] for m in models if TYPED_WIRE_ROOT_FAMILIES.get(m["root"]) == family_key]
        for entry in family_def["fields"]:
            if entry["name"] in typed_bound_wire_fields[family_key] or entry["name"] in typed_rejected_wire_fields[family_key]:
                continue
            typed_unmapped.append({
                "family": family_key,
                "family_name": family_def["family"],
                "wire_family_id": family_def["wire_family_id"],
                "wire_field": entry["name"],
                "wire_field_id": entry["field_id"],
                "wire_variant": entry["variant"],
                "extracted_member": entry.get("extracted_member", entry["name"]),
                "conversion": entry["conversion"],
                "reason": "no-auto-eligible-extracted-member-on-selected-root",
            })
        typed_wire_routes_by_family[family_key] = {
            "model": family_models[0] if family_models else None,
            "models": family_models,
            "auto": sum(1 for item in typed_bindings if item["family"] == family_key),
            "executable": sum(1 for route in executable_typed_wire_routes if route["binding"] == family_key),
            "rejected": sum(1 for item in typed_rejections if item["family"] == family_key),
            "unmapped": sum(1 for item in typed_unmapped if item["family"] == family_key),
            "by_model": {
                canonical: {
                    "auto": sum(1 for item in typed_bindings if item["family"] == family_key and item["model"] == canonical),
                    "executable": sum(1 for route in executable_typed_wire_routes if route["binding"] == family_key and route["model"] == canonical),
                    "rejected": sum(1 for item in typed_rejections if item["family"] == family_key and item["model"] == canonical),
                }
                for canonical in family_models
            },
        }
    raw_registry_summary = {
        "reader_properties": len(registries["reader_properties"]),
        "native_properties": len(registries["native_properties"]),
        "native_host_get": len(registries["native_host_get"]),
        "wasm_stock_actions": len(stock_rows),
        "wasm_atomic_actions": len(atomic_rows),
        "native_actions": len(registries["native_actions"]),
        "exec_allowlist": len(registries["exec_allowlist"]),
        "readmodel_operations": len(registries["readmodel_operations"]),
        "events": len(registries["events"]),
        "readmodel_hooks": len(registries["readmodel_hooks"]),
    }

    total_generated_fields = sum(len(m["fields"]) for m in models)
    extracted_summary = extracted_layer["summary"]
    total_contract_fields = extracted_summary["fields"]
    execution = {
        "runtime_executable_reader_routes": len(executable_reader_routes),
        "runtime_executable_typed_wire_routes": len(executable_typed_wire_routes),
        "runtime_executable_routes": len(executable_routes),
        "runtime_layer_record_fields": total_generated_fields,
        "runtime_layer_unbound_fields": sum(1 for m in models for f in m["fields"] if f["binding"] == "deferred"),
        "structural_contract_records": extracted_summary["struct_records"],
        "structural_contract_fields": extracted_summary["fields"],
        "structural_executable_routes": 0,
        "progress_counted": False,
        "note": (
            "Only overlay-selected routes backed by existing public engine ports are executable runtime routes: "
            "Reader routes use ReadSourceFamily.Reader and reviewed typed-wire fields use only the existing "
            "TypeField/WeaponField/WarheadField/ProjectileField/AnimField/MapCellField/ArtPresence families through "
            "the same batch port (type-resolved rules fields, live subject fields and resolved cell fields). Extracted structural "
            "contract properties are internal compile-time declarations only (C# internal, Rust pub(crate)): no provider "
            "request, conversion or route is generated for them (0 executable routes). This inventory layer is internal "
            "plumbing, not a public user API; unbound structural records and auto coverage counts are diagnostics only, "
            "never M1 progress."
        ),
    }
    coverage = {
        "facets": facets,
        "totals": totals,
        "generated": {
            # Overlay-selected runtime model layer (kept stable for existing consumers).
            "models": len(models),
            "record_fields": total_generated_fields,
            "field_statuses": total_generated_fields,
            "record_statuses": len(models),
            "executable_reader_routes": len(executable_reader_routes),
            "executable_typed_wire_routes": len(executable_typed_wire_routes),
            "executable_runtime_routes": len(executable_routes),
            "unbound_record_fields": sum(1 for m in models for f in m["fields"] if f["binding"] == "deferred"),
            "reader_routes_auto": len(auto_props),
            "reader_routes_overlay_only": len(overlay_only_props),
            "reader_routes_overlay_refined": len(refined_props),
            "typed_wire_routes_auto": len(typed_bindings),
            "typed_wire_routes_rejected": len(typed_rejections),
            "typed_wire_fields_unmapped": len(typed_unmapped),
            "runtime_layer_structural_deferred_overlap": structural_deferred_overlay_overlap,
            "extracted_enums": len(generated_enums),
            "extracted_enum_variants": generated_variant_count,
            "raw_id_enums": len(raw_id_enums),
            "raw_id_enum_members": sum(len(e["members"]) for e in raw_id_enums),
            "raw_registry_rows": sum(raw_registry_summary.values()),
            # Extracted structural contract layer (runs on every inventory; no runtime routes).
            "contract_records": extracted_summary["struct_records"],
            "contract_enums": extracted_summary["enums"],
            "contract_enum_variants": extracted_summary["enum_variants"],
            "contract_fields": total_contract_fields,
            "contract_field_statuses": extracted_summary["field_statuses"],
            "contract_record_statuses": extracted_summary["record_statuses"],
            "contract_executable_routes": 0,
            "contract_unbound_fields": extracted_summary["unbound_fields"],
            "contract_deferred_enums": extracted_summary["deferred_enums"],
            "contract_deferred_types": extracted_summary["deferred_types"],
            "contract_deferred_members": extracted_summary["deferred_members"],
            "contract_name_disambiguations": extracted_summary["name_disambiguations"],
        },
        "executable_routes": executable_routes,
        "execution": execution,
        "extracted_layer": {
            "layer": extracted_layer["layer"],
            "namespace": extracted_layer["namespace"],
            "rust_module": extracted_layer["rust_module"],
            "visibility": extracted_layer["visibility"],
            "executable": False,
            "summary": extracted_summary,
            "note": extracted_layer["note"],
        },
        "overlay_only_additions": {
            "models_declared_by_overlay": len(models),
            "record_fields_added_by_overlay": 0,
            "reader_routes_bound_only_by_overlay": len(overlay_only_props),
            "reader_route_conversion_refinements": len(refined_props),
            "enums_added_by_overlay": 0,
            "typed_actions_added_by_overlay": 0,
            "typed_hooks_added_by_overlay": 0,
        },
        "reader_runtime": {
            "executable_reader_ids": sorted(EXECUTABLE_READER_IDS),
            "entity_executable_reader_ids": sorted(ENTITY_EXECUTABLE_READER_IDS),
            "unsupported_reader_ids": sorted(UNSUPPORTED_READER_IDS),
            "note": "Reader routes use the existing ReadSourceFamily.Reader family and batch port for entity-subject inventory targets (Techno). executable_reader_ids are the full 161 OreoPort ids: explicit fast paths plus the generic registered host_get export (36/82/300..427). house-only Money82 is executable in OreoPort but excluded from entity_executable_reader_ids. Type-resolved rules fields do not use Reader; they use only the reviewed existing typed wire families in typed_wire_runtime.",
        },
        "typed_wire_runtime": {
            "note": (
                "Reviewed static vocabulary of existing typed generic engine read families only "
                "(TypeField, WeaponField, WarheadField, ProjectileField, AnimField, MapCellField, ArtPresence). "
                "Auto-bindings are granted only to the exact extracted overlay roots and only when the extracted "
                "return shape is type-compatible with an existing conversion (exact primitive match, reviewed "
                "value-preserving widening i8 -> i32, or ArtEntry named-Option presence). A reviewed static entry may "
                "alias a differently-spelled extracted member of the same semantic root (MapCellField MapWidth/MapHeight "
                "read ResolvedTerrainGrid width/height). Every executable typed route is requested through the existing single batch port as "
                "ReadSourceFamily.<Family> with its numeric family field id and ReadConversion, and through Rust "
                "Adapter::read_slot with the existing SourceSpec constructor. No new wire family, enum variant, "
                "numeric family id, conversion or engine code is introduced; mismatches stay unbound and are listed "
                "in rejected_mappings, while vocabulary fields with no compatible extracted member on the selected "
                "roots are listed in unmapped_wire_fields and generate no field or request."
            ),
            "families": typed_wire_vocabulary,
            "routes_by_family": typed_wire_routes_by_family,
            "bindings": typed_bindings,
            "rejected_mappings": typed_rejections,
            "unmapped_wire_fields": typed_unmapped,
        },
        "raw_registry_summary": raw_registry_summary,
        "scope": {
            "selected_models": [{"canonical": m["canonical"], "root": m["root"], "target": m["target"]} for m in models],
            "complete": False,
            "inventory_scope": inventory.get("scope", {}),
            "notes": (
                "The generated inventory layer is internal plumbing only, never a second public user API: generated C# "
                "records/enums are internal and generated Rust items are pub(crate). Unbound structural records and "
                "auto coverage counts are not progress. "
                "Two generated layers: (1) overlay-selected runtime models with executable routes only through existing "
                "ReadSourceFamily.Reader ids (entity subjects) and the reviewed existing typed wire families "
                "(TypeField/WeaponField/WarheadField/ProjectileField/AnimField/MapCellField/ArtPresence) resolved by "
                "type-name hash, live subject handle or cell coordinate pair; (2) extracted structural contracts for every extracted "
                "public type with zero executable routes. AST-derived raw counts are syntactic public upper bounds. "
                "This is not complete G15 coverage."
            ),
        },
    }

    body = {
        "schema": MODEL_SCHEMA,
        "version": MODEL_VERSION,
        "generator": {"name": GENERATOR_NAME, "version": GENERATOR_VERSION, "source": GENERATOR_RELPATH},
        "visibility": {
            "csharp": INVENTORY_CS_VISIBILITY,
            "csharp_namespace": "Oreo.Extensions.Bindings.Inventory",
            "rust": INVENTORY_RUST_VISIBILITY,
            "public_sdk_api": False,
            "user_facing": False,
            "progress_counted": False,
            "note": (
                "Generated inventory types are internal plumbing only, never a second public Oreo.Extensions user layer "
                "or a public Oreo.Extensions.Bindings.Inventory.* API. C# records/enums are internal in the Bindings "
                "assembly and Rust items are pub(crate) inside the readmodel crate; no inventory item is re-exported as "
                "SDK surface. Unbound structural records and auto coverage numbers are diagnostics only and never count "
                "as M1 progress; only executable primary-handle routes count."
            ),
        },
        "inventory": {
            "schema": inventory.get("schema"),
            "version": inventory.get("version"),
            "digest": inventory_digest,
            "oreo_commit": (inventory.get("source") or {}).get("oreo_commit") if isinstance(inventory.get("source"), dict) else None,
        },
        "overlay": {"schema": overlay.get("schema"), "version": overlay.get("version"), "digest": overlay_digest},
        "scope": coverage["scope"],
        "models": [{
            "canonical": m["canonical"],
            "root": m["root"],
            "target": m["target"],
            "record": m["record_cs"],
            "snapshot": m["snapshot_rust"],
            "fields": [{
                "name": f["name"],
                "source_member": f["source_member"],
                "member_kind": f["member_kind"],
                "cs_name": f["cs_name"],
                "status_name": f["status_name"],
                "status_cs_name": f["status_cs_name"],
                "cs_type": f["cs_type"],
                "rust_type": f["rust_type"],
                "binding": f["binding"],
                "family": f["family"],
                "resolver": f["resolver"],
                "property": f["property"],
                "property_id": f["property_id"],
                "wire_field": f["wire_field"],
                "wire_field_id": f["wire_field_id"],
                "wire_variant": f["wire_variant"],
                "presence_only": f["presence_only"],
                "conversion": f["conversion"],
                "route": f["route"],
                "executable": f["executable"],
                "reason": f["reason"],
            } for f in m["fields"]],
        } for m in models],
        "enums": [{
            "name": e["name"],
            "type_id": e["type_id"],
            "cs_name": e["cs_name"],
            "rust_name": e["rust_name"],
            "variants": [v["name"] for v in e["variants"]],
        } for e in generated_enums],
        "raw_id_enums": [{
            "kind": e["kind"],
            "name": e["name"],
            "members": [{"name": m["name"], "row_name": m["row_name"], "id": m["id"]} for m in e["members"]],
            "raw_count": e["raw_count"],
            "skipped": e["skipped"],
        } for e in raw_id_enums],
        "registries": raw_registry_summary,
        "extracted": extracted_layer,
        "coverage": {
            "totals": totals,
            "facets": [{
                "facet": f["facet"],
                "raw": f["raw"],
                "auto": f["auto"],
                "overlay": f["overlay"],
                "deferred": f["deferred"],
                "reasons": f["reasons"],
            } for f in facets],
            "generated": coverage["generated"],
            "execution": coverage["execution"],
            "extracted_layer": coverage["extracted_layer"],
            "overlay_only_additions": coverage["overlay_only_additions"],
            "reader_runtime": coverage["reader_runtime"],
            "typed_wire_runtime": coverage["typed_wire_runtime"],
            "executable_routes": coverage["executable_routes"],
        },
        "conflicts": inventory.get("conflicts", []),
    }
    body["schema_hash"] = sha256_text(canonical_json(body))
    return {
        "schema": body,
        "coverage": coverage,
        "models": models,
        "enums": generated_enums,
        "raw_id_enums": raw_id_enums,
        "extracted": extracted_layer,
        "registries": registries,
        "inventory": inventory,
        "overlay": overlay,
    }


# ---------------------------------------------------------------------------
# Rendering: Rust
# ---------------------------------------------------------------------------

def _header(source: str) -> str:
    return f"// <auto-generated> DO NOT EDIT. Source: {source}; regenerate with tools/readmodel_gen/readmodel_gen.py. </auto-generated>"


def emit_rust_inventory(built: dict[str, Any]) -> str:
    models = built["models"]
    enums = built["enums"]
    coverage = built["coverage"]
    schema = built["schema"]
    inv_digest = schema["inventory"]["digest"]
    ov_digest = schema["overlay"]["digest"]
    used_typed_enums = sorted({
        TYPED_WIRE_FAMILIES[f["binding"]]["rust_enum"]
        for model in models for f in model["fields"] if f["binding"] in TYPED_WIRE_FAMILIES
    })
    rust_imports = ["Adapter", *used_typed_enums, "Conversion", "FieldSource", "ReadTarget", "SourceSpec"]
    lines: list[str] = [
        _header(f"specs/readmodel/inventory.full.v1.json@{inv_digest[:16]} + specs/readmodel/inventory-overlay.v1.json@{ov_digest[:16]}"),
        "//! Generated inventory snapshots, source descriptors and fillers (RFC 0002 R29/G15).",
        "//! Pure function of the checked-in extracted inventory + thin overlay + generator version.",
        "//! Crate-internal generated plumbing only (`pub(crate)`): never a public SDK API, user layer or M1 progress.",
        "//! Unbound structural records and auto coverage counts are diagnostics only; only executable routes count.",
        "//! Every generated field is optional with a companion status; unbound fields report `Unsupported`.",
        "//! Executable routes call the existing generic adapter through existing Reader ids or the",
        "//! reviewed static typed-wire vocabulary (TypeField/WeaponField/WarheadField/ProjectileField/AnimField/MapCellField/ArtPresence),",
        "//! only where a real public engine read path exists. This is not complete G15 coverage of unscoped types.",
        "",
        "// Generated inventory items are crate-internal plumbing (`pub(crate)`); allow unused internal shapes.",
        "#![allow(dead_code)]",
        "",
        "use crate::provider::{",
        *[f"    {name}," for name in rust_imports],
        "};",
        "use crate::ReadStatus;",
        "",
    ]
    if enums:
        lines += [
            "// ---------------------------------------------------------------------------",
            "// Extracted fieldless public inventory enums (structural declaration order).",
            "// Discriminant/wire semantics are not assumed; bindings are deferred/unbound.",
            "// ---------------------------------------------------------------------------",
            "",
        ]
        for enum in enums:
            lines.append(f"/// Generated inventory enum mirrored from extracted public enum `{enum['type_id']}`.")
            lines.append("/// Values follow extracted explicit discriminants when present, otherwise source declaration order; wire binding is deferred.")
            lines.append("#[derive(Debug, Clone, Copy, PartialEq, Eq)]")
            lines.append("#[repr(i32)]")
            lines.append(f"pub(crate) enum {enum['rust_name']} {{")
            for v in enum["variants"]:
                if v["doc"]:
                    lines.append(f"    /// Extracted variant `{v['name']}`: {v['doc']}")
                else:
                    lines.append(f"    /// Extracted variant `{v['name']}`.")
                lines.append(f"    {v['rust_name']} = {v['value']},")
            lines.append("}")
            lines.append("")
    for model in models:
        canonical = model["canonical"]
        snapshot = model["snapshot_rust"]
        lines.append(f"// ---------------------------------------------------------------------------")
        lines.append(f"// {canonical}: selected root `{model['root']}` (target {model['target']})")
        lines.append(f"// ---------------------------------------------------------------------------")
        lines.append("")
        lines.append(f"/// Generated inventory snapshot for `{canonical}` root `{model['root']}`.")
        lines.append("/// Crate-internal generated plumbing only: not a public SDK type and never exported as user API.")
        lines.append("/// Every field is optional: the companion `<field>_status` reports its individual outcome.")
        lines.append("/// Fields without an executable public read route report `Unsupported` and default values.")
        lines.append("#[derive(Debug, Clone, PartialEq)]")
        lines.append(f"pub(crate) struct {snapshot} {{")
        for f in model["fields"]:
            if f["binding"] == "reader":
                origin = (
                    f"Reader property `{f['property']}` id {f['property_id']} via {f['conversion']} "
                    f"({'executable' if f['executable'] else 'unbound'}); extracted member `{f['source_member']}` ({f['member_kind']})."
                )
            elif f["binding"] in TYPED_WIRE_FAMILIES:
                origin = (
                    f"typed wire family `{f['family']}` field `{f['wire_field']}` id {f['wire_field_id']} via "
                    f"{f['conversion']} ({'executable' if f['executable'] else 'unbound'}, resolver {f['resolver']}, route {f['route']}); "
                    f"extracted member `{f['source_member']}` ({f['member_kind']})."
                )
            else:
                origin = (
                    f"unbound inventory field from extracted member `{f['source_member']}` ({f['member_kind']}); "
                    "no executable public read route in this wave."
                )
            lines.append(f"    /// Auto-generated inventory field `{f['name']}`: {origin}")
            lines.append(f"    pub(crate) {f['name']}: {f['rust_type']},")
            lines.append(f"    /// Per-field read status companion for `{f['name']}`.")
            lines.append(f"    pub(crate) {f['status_name']}: ReadStatus,")
        lines.append("    /// Aggregate status: `Present` when every field status is `Present`, otherwise the first non-`Present` status.")
        lines.append("    pub(crate) status: ReadStatus,")
        lines.append("}")
        lines.append("")
        lines.append(f"/// Source descriptors for every field of `{snapshot}` in stable generated field order.")
        lines.append(f"pub(crate) static {model['sources_rust']}: &[FieldSource] = &[")
        for index, f in enumerate(model["fields"]):
            if f["binding"] == "reader":
                source = f"SourceSpec::reader({f['property_id']}, Conversion::{f['cs_conversion']})"
            elif f["binding"] in TYPED_WIRE_FAMILIES:
                family_def = TYPED_WIRE_FAMILIES[f["binding"]]
                source = (
                    f"SourceSpec::{family_def['rust_constructor']}({family_def['rust_enum']}::{f['wire_variant']}, "
                    f"Conversion::{f['cs_conversion']})"
                )
            else:
                source = 'SourceSpec::deferred("unbound: no executable public inventory read route in this wave", Conversion::Identity)'
            lines.append(f"    FieldSource::new({_rust_str(snapshot)}, {_rust_str(f['name'])}, {index}, {source}).optional(),")
        lines.append("];")
        lines.append("")
        lines.append(f"/// Fills one `{snapshot}` through the generic adapter; failed fields keep defaults and their status.")
        lines.append(f"pub(crate) fn {model['fill_fn']}(adapter: &Adapter<'_>, target: ReadTarget) -> {snapshot} {{")
        lines.append("    let _ = (adapter, &target);")
        lines.append("    let mut aggregate_status = ReadStatus::Present;")

        def local_name(field: dict[str, Any]) -> str:
            # Generated field locals must never shadow the `target` parameter
            # or the `adapter` binding used by later executable reads.
            return f"{field['name']}_value" if field["name"] in ("target", "adapter") else field["name"]

        for index, f in enumerate(model["fields"]):
            status = f["status_name"]
            local = local_name(f)
            if f["binding"] == "reader" or f["binding"] in TYPED_WIRE_FAMILIES:
                lines.append(
                    f"    let ({local}, {status}) = match adapter.read_slot(&target, &{model['sources_rust']}[{index}].source).{f['rust_accessor']}() {{"
                )
                lines.append(f"        Ok(value) => (value, ReadStatus::Present),")
                lines.append(f"        Err(status) => {{")
                lines.append("            if aggregate_status == ReadStatus::Present { aggregate_status = status; }")
                lines.append(f"            ({f['rust_default']}, status)")
                lines.append("        }")
                lines.append("    };")
            else:
                lines.append(f"    let ({local}, {status}) = ({f['rust_default']}, ReadStatus::Unsupported);")
                lines.append("    if aggregate_status == ReadStatus::Present { aggregate_status = ReadStatus::Unsupported; }")
        lines.append(f"    {snapshot} {{")
        for f in model["fields"]:
            local = local_name(f)
            lines.append(f"        {f['name']}," if local == f["name"] else f"        {f['name']}: {local},")
            lines.append(f"        {f['status_name']},")
        lines.append("        status: aggregate_status,")
        lines.append("    }")
        lines.append("}")
        lines.append("")
        if model["target"] == "subject":
            lines.append(f"/// Collects `{snapshot}` values for entity subject handles in input order.")
            lines.append(f"pub(crate) fn {model['collect_fn']}(adapter: &Adapter<'_>, subjects: &[u64]) -> Vec<{snapshot}> {{")
            lines.append(f"    subjects.iter().map(|&subject| {model['fill_fn']}(adapter, ReadTarget::subject(subject))).collect()")
            lines.append("}")
            lines.append("")
        elif model["target"] == "cell":
            lines.append(f"/// Collects `{snapshot}` values for `(cell_x, cell_y)` coordinate pairs in input order.")
            lines.append(f"pub(crate) fn {model['collect_fn']}(adapter: &Adapter<'_>, cells: &[(u16, u16)]) -> Vec<{snapshot}> {{")
            lines.append(f"    cells.iter().map(|&(cell_x, cell_y)| {model['fill_fn']}(adapter, ReadTarget::cell(cell_x, cell_y))).collect()")
            lines.append("}")
            lines.append("")
    # Raw registry entries preserving surface/namespace (never merged by numeric id).
    lines += [
        "// ---------------------------------------------------------------------------",
        "// Raw inventory registry entries: surface/namespace preserved, never merged by id.",
        "// These are data entries only; typed actions/hooks/native properties stay deferred.",
        "// ---------------------------------------------------------------------------",
        "",
        "/// One source-extracted registry row; numeric ids are only meaningful within `surface` + `namespace`.",
        "#[derive(Debug, Clone, Copy, PartialEq, Eq)]",
        "pub(crate) struct InventoryRegistryEntry {",
        "    /// Registry surface (for example `wasm-ext`, `native-abi`, `native-host-get`, `ext-modules-exec`, `readmodel`).",
        "    pub(crate) surface: &'static str,",
        "    /// Registry namespace/table name within the surface.",
        "    pub(crate) namespace: &'static str,",
        "    /// Numeric id in that surface/namespace; never compared across namespaces.",
        "    pub(crate) id: i64,",
        "    /// Extracted row name.",
        "    pub(crate) name: &'static str,",
        "}",
        "",
    ]
    rust_statics = (
        ("WASM_READER_PROPERTIES", "reader_properties"),
        ("NATIVE_ABI_PROPERTIES", "native_properties"),
        ("NATIVE_HOST_GET_PROPERTIES", "native_host_get"),
        ("WASM_STOCK_ACTIONS", "wasm_stock_actions"),
        ("WASM_ATOMIC_ACTIONS", "wasm_atomic_actions"),
        ("NATIVE_ABI_ACTIONS", "native_actions"),
        ("EXEC_ALLOWLIST_ACTIONS", "exec_allowlist"),
        ("READMODEL_OPERATIONS", "readmodel_operations"),
        ("ABI_HOOKS", "events"),
        ("READMODEL_HOOKS", "readmodel_hooks"),
    )
    for static_name, key in rust_statics:
        lines.append(f"/// Raw extracted inventory rows for registry `{key}` (surface/namespace preserved).")
        lines.append(f"pub(crate) static {static_name}: &[InventoryRegistryEntry] = &[")
        for row in built["registries"].get(key, []):
            r = _registry_row(row)
            lines.append(
                f"    InventoryRegistryEntry {{ surface: {_rust_str(r['surface'])}, namespace: {_rust_str(r['namespace'])}, "
                f"id: {r['id']}, name: {_rust_str(r['name'])} }},"
            )
        lines.append("];")
        lines.append("")
    lines.extend(emit_rust_extracted_module(built))
    return "\n".join(lines).rstrip("\n") + "\n"


def emit_rust_extracted_module(built: dict[str, Any]) -> list[str]:
    """Rust `inventory_model::extracted` structural contract module lines."""
    ext = built.get("extracted") or {"structs": [], "enums": [], "summary": {}}
    summary = ext.get("summary", {})
    lines: list[str] = [
        "// ---------------------------------------------------------------------------",
        "// Internal extracted structural contracts: every extracted public type, scalar-safe members only.",
        "// Crate-internal (`pub(crate)`) compile-time structural declarations only: not public SDK API,",
        "// not user-facing and never progress. NO executable runtime routes: bindings, provider",
        "// requests and conversions are deferred (status `Unsupported`).",
        "// ---------------------------------------------------------------------------",
        "",
        "/// Internal structural contract layer auto-generated from extracted public inventory facts; crate-internal only.",
        "/// Every property is optional (`Option<T>`) with a per-field `ReadStatus`; nothing here is runtime-bound or public API.",
        "pub(crate) mod extracted {",
        "    //! Internal structural contract layer auto-generated from extracted inventory facts only.",
        "    //! Crate-internal (`pub(crate)`) declarations: not public SDK API, not user-facing, never progress.",
        "    //! Properties are optional (`Option<T>`) and have no executable runtime route in this wave;",
        "    //! complex named types, references, tuples, arrays, methods and mutating/unsafe/cfg items are deferred.",
        "",
        "    use crate::ReadStatus;",
        "",
    ]
    if not ext["enums"] and not ext["structs"]:
        lines += ["    // No extracted public types are available for structural contracts in this input.", ""]
    for enum in ext["enums"]:
        lines.append(f"    /// Generated structural enum mirrored from extracted public enum `{enum['type_id']}`.")
        lines.append("    /// Values follow extracted explicit discriminants when present, otherwise source declaration order;")
        lines.append("    /// wire/runtime binding is deferred and this enum has no executable route.")
        lines.append("    #[derive(Debug, Clone, Copy, PartialEq, Eq)]")
        lines.append("    #[repr(i32)]")
        lines.append(f"    pub(crate) enum {enum['rust_name']} {{")
        for v in enum["variants"]:
            if v["doc"]:
                lines.append(f"        /// Extracted variant `{v['name']}`: {v['doc']}")
            else:
                lines.append(f"        /// Extracted variant `{v['name']}`.")
            lines.append(f"        {v['rust_name']} = {v['value']},")
        lines.append("    }")
        lines.append("")
    for struct in ext["structs"]:
        lines.append(f"    /// Generated structural contract for extracted public struct `{struct['type_id']}`.")
        lines.append("    /// Properties are optional and unbound: this layer generates no runtime route, request or conversion.")
        if struct.get("cfg"):
            lines.append(f"    /// Extracted declaration is cfg-conditional (`{_doc(struct['cfg'])}`); its members stay deferred while the structural record is emitted.")
            lines.append("    /// The record carries no populated contract fields for that conditional declaration.")
        lines.append("    #[derive(Debug, Clone, PartialEq)]")
        lines.append(f"    pub(crate) struct {struct['rust_name']} {{")
        for f in struct["fields"]:
            lines.append(
                f"        /// Auto-generated structural field `{f['name']}` from extracted member `{f['source_member']}` "
                f"({f['member_kind']}) returning `{f['source_return_display']}`: optional and unbound (structural contract only)."
            )
            lines.append(f"        pub(crate) {f['name']}: {f['rust_type_optional']},")
            lines.append(f"        /// Per-field status companion for `{f['name']}`; no runtime binding is generated.")
            lines.append(f"        pub(crate) {f['status_name']}: ReadStatus,")
        lines.append("        /// Aggregate status: `Unsupported` because this structural contract has no executable runtime route.")
        lines.append("        pub(crate) status: ReadStatus,")
        lines.append("    }")
        lines.append("")
    lines.append("}")
    lines.append("")
    return lines


# ---------------------------------------------------------------------------
# Rendering: C#
# ---------------------------------------------------------------------------

def _cs_public_docs(lines: list[str], doc: str) -> None:
    lines.append("/// <summary>")
    for part in (doc or "").splitlines() or [""]:
        lines.append("/// " + part.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;"))
    lines.append("/// </summary>")


def emit_cs_enums(built: dict[str, Any]) -> str:
    enums = built["enums"]
    raw_enums = built["raw_id_enums"]
    lines = [
        _header("specs/readmodel/inventory.full.v1.json"),
        "#nullable enable",
        "",
        "// Internal generated inventory plumbing only: never a public SDK API or user-facing layer.",
        "",
        "namespace Oreo.Extensions.Bindings.Inventory;",
        "",
    ]
    first = True
    for enum in enums:
        if not first:
            lines.append("")
        first = False
        lines.append(f"/// <summary>Internal generated inventory enum mirrored from extracted fieldless public enum <c>{enum['type_id']}</c>. Internal Bindings plumbing only, not public SDK API and not user-facing. Values follow extracted explicit discriminants when present, otherwise declaration order; runtime/wire binding is deferred and this enum never counts as progress.</summary>")
        lines.append(f"internal enum {enum['cs_name']} : int")
        lines.append("{")
        for v in enum["variants"]:
            lines.append(f"    /// <summary>Extracted variant <c>{v['name']}</c>.</summary>")
            lines.append(f"    {v['cs_name']} = {v['value']},")
        lines.append("}")
    for raw in raw_enums:
        if not raw["members"]:
            continue
        if not first:
            lines.append("")
        first = False
        lines.append(f"/// <summary>Internal generated inventory enum. {raw['doc']}. Raw inventory id enum only; not public SDK API and not user-facing. Typed execution/dispatch is deferred, ids are never merged across surfaces and this enum never counts as progress.</summary>")
        lines.append(f"internal enum {raw['name']} : int")
        lines.append("{")
        for member in raw["members"]:
            lines.append(f"    /// <summary>Raw row <c>{_doc(member['row_name'])}</c> ({member['surface']}) with id {member['id']}.</summary>")
            lines.append(f"    {member['name']} = {member['id']},")
        lines.append("}")
    if first:
        lines.append("// No safe inventory enums were generated for this input.")
    return "\n".join(lines).rstrip("\n") + "\n"


def emit_cs_extracted(built: dict[str, Any]) -> str:
    """C# structural extracted contracts: records/enums with no runtime binding."""
    ext = built.get("extracted") or {"structs": [], "enums": []}
    schema = built["schema"]
    lines = [
        _header(f"specs/readmodel/inventory.full.v1.json@{schema['inventory']['digest'][:16]} + specs/readmodel/inventory-overlay.v1.json@{schema['overlay']['digest'][:16]}"),
        "#nullable enable",
        "",
        "// Internal generated structural contracts only: never a public SDK API or user-facing layer.",
        "",
        "using Oreo.Extensions.Bindings;",
        "",
        f"namespace {EXTRACTED_CS_NAMESPACE};",
        "",
    ]
    first = True
    for enum in ext["enums"]:
        if not first:
            lines.append("")
        first = False
        lines.append(f"/// <summary>Internal generated structural enum mirrored from extracted fieldless public enum <c>{enum['type_id']}</c>. Internal Bindings plumbing only, not public SDK API and not user-facing. Values follow extracted explicit discriminants when present, otherwise declaration order. Wire/runtime binding is deferred, this enum has no executable route and never counts as progress.</summary>")
        lines.append(f"internal enum {enum['cs_name']} : int")
        lines.append("{")
        for v in enum["variants"]:
            if v["doc"]:
                lines.append(f"    /// <summary>Extracted variant <c>{v['name']}</c>: {_doc(v['doc']).replace('&', '&amp;').replace('<', '&lt;').replace('>', '&gt;')}</summary>")
            else:
                lines.append(f"    /// <summary>Extracted variant <c>{v['name']}</c>.</summary>")
            lines.append(f"    {v['cs_name']} = {v['value']},")
        lines.append("}")
    for struct in ext["structs"]:
        if not first:
            lines.append("")
        first = False
        lines.append(f"/// <summary>Internal generated structural contract for extracted public struct <c>{struct['type_id']}</c>. Internal Bindings plumbing only, not public SDK API and not user-facing. Typed properties are optional/nullable and carry a companion <see cref=\"ReadStatus\"/> defaulting to Unsupported; complex named types, methods and mutating/unsafe/cfg members are deferred. This contract has no executable runtime route, provider request or conversion and never counts as progress.</summary>")
        lines.append(f"internal readonly record struct {struct['cs_name']}(")
        for f in struct["fields"]:
            lines.append(f"    {f['cs_type_nullable']} {f['cs_name']} = null,")
            lines.append(f"    ReadStatus {f['status_cs_name']} = ReadStatus.Unsupported,")
        lines.append("    ReadStatus Status = ReadStatus.Unsupported);")
    if first:
        lines.append("// No extracted public types are available for structural contracts in this input.")
    return "\n".join(lines).rstrip("\n") + "\n"


def emit_cs_raw_registries(built: dict[str, Any]) -> str:
    registries = built["registries"]
    lines = [
        _header("specs/readmodel/inventory.full.v1.json"),
        "#nullable enable",
        "",
        "namespace Oreo.Extensions.Bindings.Generated.Inventory;",
        "",
        "/// <summary>Internal raw inventory registry row; surface/namespace preserved and never merged by numeric id (not public SDK surface).</summary>",
        "internal readonly struct InventoryRegistryDescriptor",
        "{",
        "    /// <summary>Creates one raw registry row descriptor.</summary>",
        "    public InventoryRegistryDescriptor(string surface, string @namespace, long id, string name)",
        "    {",
        "        Surface = surface;",
        "        Namespace = @namespace;",
        "        Id = id;",
        "        Name = name;",
        "    }",
        "",
        "    /// <summary>Registry surface name.</summary>",
        "    public string Surface { get; }",
        "    /// <summary>Registry namespace/table within the surface.</summary>",
        "    public string Namespace { get; }",
        "    /// <summary>Numeric id within the surface/namespace.</summary>",
        "    public long Id { get; }",
        "    /// <summary>Extracted row name.</summary>",
        "    public string Name { get; }",
        "}",
        "",
        "/// <summary>Raw extracted inventory rows; data only, typed execution remains deferred.</summary>",
        "internal static class InventoryRegistries",
        "{",
    ]
    csharp_arrays = (
        ("ReaderProperties", "reader_properties"),
        ("NativeAbiProperties", "native_properties"),
        ("NativeHostGetProperties", "native_host_get"),
        ("WasmStockActions", "wasm_stock_actions"),
        ("WasmAtomicActions", "wasm_atomic_actions"),
        ("NativeAbiActions", "native_actions"),
        ("ExecAllowlistActions", "exec_allowlist"),
        ("ReadmodelOperations", "readmodel_operations"),
        ("AbiHooks", "events"),
        ("ReadmodelHooks", "readmodel_hooks"),
    )
    for array_name, key in csharp_arrays:
        rows = [_registry_row(r) for r in registries.get(key, [])]
        lines.append(f"    /// <summary>Raw rows for registry <c>{key}</c> (surface/namespace preserved).</summary>")
        if not rows:
            lines.append(f"    internal static readonly InventoryRegistryDescriptor[] {array_name} = System.Array.Empty<InventoryRegistryDescriptor>();")
            continue
        lines.append(f"    internal static readonly InventoryRegistryDescriptor[] {array_name} = new InventoryRegistryDescriptor[]")
        lines.append("    {")
        for r in rows:
            lines.append(f"        new InventoryRegistryDescriptor({_cs_str(r['surface'])}, {_cs_str(r['namespace'])}, {r['id']}L, {_cs_str(r['name'])}),")
        lines.append("    };")
    lines += ["}", ""]
    return "\n".join(lines).rstrip("\n") + "\n"


def emit_cs_record(model: dict[str, Any], built: dict[str, Any]) -> str:
    schema = built["schema"]
    lines = [
        _header(f"specs/readmodel/inventory.full.v1.json@{schema['inventory']['digest'][:16]} + specs/readmodel/inventory-overlay.v1.json@{schema['overlay']['digest'][:16]}"),
        "#nullable enable",
        "",
        "// Internal generated inventory record only: never a public SDK API or user-facing layer.",
        "",
        "using Oreo.Extensions.Bindings;",
        "",
        "namespace Oreo.Extensions.Bindings.Inventory;",
        "",
        f"/// <summary>Internal generated inventory record for selected root <c>{model['root']}</c> ({model['target']} target). Internal Bindings plumbing only, not public SDK API and not user-facing. Every field is optional and carries a companion <see cref=\"ReadStatus\"/>; unbound fields report Unsupported with default values.</summary>",
        f"internal readonly record struct {model['record_cs']}(",
    ]
    for f in model["fields"]:
        lines.append(f"    {f['cs_type']} {f['cs_name']},")
        lines.append(f"    ReadStatus {f['status_cs_name']},")
    lines.append("    ReadStatus Status);")
    lines.append("")
    return "\n".join(lines).rstrip("\n") + "\n"


def emit_cs_descriptors(built: dict[str, Any]) -> str:
    models = built["models"]
    lines = [
        _header("specs/readmodel/inventory.full.v1.json + specs/readmodel/inventory-overlay.v1.json"),
        "#nullable enable",
        "",
        "using Oreo.Extensions.Bindings.Generated;",
        "",
        "namespace Oreo.Extensions.Bindings.Generated.Inventory;",
        "",
        "/// <summary>Generated numeric field routes for inventory records (internal; not public SDK surface). Deferred fields produce no provider request.</summary>",
        "internal static class InventoryDescriptors",
        "{",
    ]
    for model in models:
        lines.append(f"    /// <summary>Routes for every field of <see cref=\"{model['record_cs']}\"/> in stable generated field order.</summary>")
        lines.append(f"    internal static readonly ReadFieldRoute[] {model['canonical']}InventoryRecordFields = new ReadFieldRoute[]")
        lines.append("    {")
        for f in model["fields"]:
            if f["executable"]:
                if f["binding"] == "reader":
                    target_field = "Subject"
                    family_name = "Reader"
                    field_id = f["property_id"]
                else:
                    _require(f["binding"] in TYPED_WIRE_FAMILIES, f"internal error: unknown executable binding {f['binding']!r}")
                    target_field = {
                        "type": "TypeNameHash",
                        "subject": "Subject",
                        # A cell route carries both cell_x and cell_y in the
                        # request target; CellX is the descriptor's anchor.
                        "cell": "CellX",
                    }[f["resolver"]]
                    family_name = f["family"]
                    field_id = f["wire_field_id"]
                lines.append(
                    f"        new ReadFieldRoute(ReadFieldCategory.Provider, ReadTargetField.{target_field}, ReadSourceFamily.{family_name}, {field_id}u, ReadConversion.{f['cs_conversion']}),"
                )
            else:
                reason = _doc(f["reason"]).replace("*/", "* /").replace("//", "/ /")
                lines.append(f"        // deferred: {reason}")
                lines.append("        new ReadFieldRoute(ReadFieldCategory.Deferred, ReadTargetField.Subject, ReadSourceFamily.None, 0u, ReadConversion.None),")
        lines.append("    };")
        lines.append("")
        lines.append(f"    /// <summary>Request count per target for <see cref=\"{model['record_cs']}\"/>; only executable existing-family routes are requested.</summary>")
        lines.append(f"    internal const int {model['canonical']}InventoryRequestCount = {len(model['executable_fields'])};")
        lines.append("")
    lines += ["}", ""]
    return "\n".join(lines).rstrip("\n") + "\n"


def emit_cs_batch(built: dict[str, Any]) -> str:
    models = built["models"]
    executable_models = [m for m in models if m["executable_fields"]]
    lines = [
        _header("specs/readmodel/inventory.full.v1.json + specs/readmodel/inventory-overlay.v1.json"),
        "#nullable enable",
        "",
        "using System;",
        "using Oreo.Extensions.Bindings;",
        "using Oreo.Extensions.Bindings.Generated;",
        "using Oreo.Extensions.Bindings.Inventory;",
        "",
        "namespace Oreo.Extensions.Bindings.Generated.Inventory;",
        "",
        "/// <summary>Generated inventory batch fillers. Executable routes reuse the single existing generic batch port through existing Reader and reviewed typed wire families; no new wire family is introduced. Deferred fields report Unsupported without a request.</summary>",
        "internal static class InventoryBatchRuntime",
        "{",
        "    /// <summary>The single existing generic batch port installed by the SDK router; null fails closed to statuses, never fake values.</summary>",
        "    internal static IBatchReadModelPort? BatchPort => ReadModelBatchRuntime.BatchPort;",
        "",
    ]
    for model in executable_models:
        if model["target"] == "subject":
            param_name = "subjects"
            target_ctor = "new ReadTarget(subject: subjects[index])"
            target_kind = "entity subjects"
        elif model["target"] == "type":
            param_name = "typeNameHashes"
            target_ctor = "new ReadTarget(typeNameHash: typeNameHashes[index])"
            target_kind = "resolved type-name hashes"
        elif model["target"] == "cell":
            param_name = "cells"
            target_ctor = (
                "new ReadTarget(cellX: (ushort)((cells[index] >> 32) & 0xFFFFUL), "
                "cellY: (ushort)(cells[index] & 0xFFFFUL))"
            )
            target_kind = (
                "packed cell coordinates (high 32 bits = cell X in bits 32..47, "
                "low 32 bits = cell Y in bits 0..15; pack as ((ulong)x shifted left 32) | y)"
            )
        else:
            raise InventoryGeneratorError(f"internal error: executable inventory model {model['canonical']} has unsupported target {model['target']!r}")
        lines.append(f"    /// <summary>Reads <see cref=\"{model['record_cs']}\"/> values for {target_kind} in input order through the existing batch port.</summary>")
        lines.append(f"    internal static {model['record_cs']}[] Read{model['canonical']}Inventory(ReadOnlySpan<ulong> {param_name})")
        lines.append("    {")
        lines.append(f"        if ({param_name}.Length == 0) return Array.Empty<{model['record_cs']}>();")
        lines.append(f"        var targets = new ReadTarget[{param_name}.Length];")
        lines.append(f"        for (var index = 0; index < targets.Length; index++) targets[index] = {target_ctor};")
        lines.append(f"        return InventoryBatchFillers.Read{model['canonical']}Inventory(BatchPort, targets);")
        lines.append("    }")
        lines.append("")
    if not executable_models:
        lines.append("    // No executable inventory routes exist for this input; only deferred descriptors are generated.")
        lines.append("")
    lines += [
        "}",
        "",
        "/// <summary>Generated inventory batch request builders, decoders and fail-closed fallbacks.</summary>",
        "internal static class InventoryBatchFillers",
        "{",
    ]
    for model in executable_models:
        canonical = model["canonical"]
        record = model["record_cs"]
        bound = model["executable_fields"]
        resolver_kind = {
            "subject": "entity subject",
            "type": "resolved type-name hash",
            "cell": "resolved map-cell coordinate pair",
        }[model["target"]]
        lines.append(f"    /// <summary>Builds the contiguous existing-family requests for {model['root']} {resolver_kind} targets in input order.</summary>")
        lines.append(f"    internal static ReadSlotRequest[] Build{canonical}InventoryRequests(ReadOnlySpan<ReadTarget> targets)")
        lines.append("    {")
        lines.append(f"        var requests = new ReadSlotRequest[targets.Length * {len(bound)}];")
        lines.append("        var write = 0;")
        lines.append("        for (var targetIndex = 0; targetIndex < targets.Length; targetIndex++)")
        lines.append("        {")
        lines.append("            var target = targets[targetIndex];")
        for f in bound:
            if f["binding"] == "reader":
                family_name = "Reader"
                field_id = f["property_id"]
            else:
                family_name = f["family"]
                field_id = f["wire_field_id"]
            lines.append(
                f"            requests[write++] = ReadSlotRequest.Provider(target, ReadSourceFamily.{family_name}, {field_id}u, ReadConversion.{f['cs_conversion']});"
            )
        lines.append("        }")
        lines.append("        return requests;")
        lines.append("    }")
        lines.append("")
        lines.append(f"    /// <summary>Reads {record} values in input order; absent port and failed slots keep default values with non-Present statuses.</summary>")
        lines.append(f"    internal static {record}[] Read{canonical}Inventory(IBatchReadModelPort? port, ReadOnlySpan<ReadTarget> targets)")
        lines.append("    {")
        lines.append("        var count = targets.Length;")
        lines.append(f"        if (count == 0) return Array.Empty<{record}>();")
        lines.append(f"        var records = new {record}[count];")
        lines.append("        if (port is null)")
        lines.append("        {")
        lines.append(f"            var unavailable = new ReadBatchResult[{len(bound)}];")
        lines.append("            Array.Fill(unavailable, ReadBatchResult.FromStatus(ReadStatus.HostUnavailable));")
        lines.append("            for (var index = 0; index < count; index++)")
        lines.append("            {")
        lines.append(f"                records[index] = Decode{canonical}Inventory(unavailable);")
        lines.append("            }")
        lines.append("            return records;")
        lines.append("        }")
        lines.append("        var requests = Build" + canonical + "InventoryRequests(targets);")
        lines.append("        var results = new ReadBatchResult[requests.Length];")
        lines.append("        Array.Fill(results, ReadBatchResult.FromStatus(ReadStatus.HostUnavailable));")
        lines.append("        for (var offset = 0; offset < requests.Length; offset += ReadModelBatchDescriptors.MaxRequestsPerCall)")
        lines.append("        {")
        lines.append("            var chunk = Math.Min(ReadModelBatchDescriptors.MaxRequestsPerCall, requests.Length - offset);")
        lines.append("            port.ReadBatch(requests.AsSpan(offset, chunk), results.AsSpan(offset, chunk));")
        lines.append("        }")
        lines.append("        for (var index = 0; index < count; index++)")
        lines.append("        {")
        lines.append(f"            records[index] = Decode{canonical}Inventory(results.AsSpan(index * {len(bound)}, {len(bound)}));")
        lines.append("        }")
        lines.append("        return records;")
        lines.append("    }")
        lines.append("")
        lines.append(f"    /// <summary>Decodes one {record} from its bound results; deferred fields report Unsupported and payload failures keep their status.</summary>")
        lines.append(f"    internal static {record} Decode{canonical}Inventory(ReadOnlySpan<ReadBatchResult> results)")
        lines.append("    {")
        lines.append("        var resultIndex = 0;")
        lines.append("        var status = ReadStatus.Present;")
        for f in model["fields"]:
            local = _camel(f["cs_name"])
            local_status = local + "Status"
            if f["executable"]:
                lines.append(f"        {f['cs_type']} {local} = {f['cs_default']};")
                lines.append(f"        ReadStatus {local_status};")
                lines.append("        try")
                lines.append("        {")
                lines.append(f"            {local} = ReadSlotReader.{f['cs_read']}(results[resultIndex++].AsValueSlot());")
                lines.append(f"            {local_status} = ReadStatus.Present;")
                lines.append("        }")
                lines.append("        catch (ReadSlotException failure)")
                lines.append("        {")
                lines.append(f"            {local} = {f['cs_default']};")
                lines.append(f"            {local_status} = failure.Status;")
                lines.append("        }")
                lines.append(f"        if (status == ReadStatus.Present && {local_status} != ReadStatus.Present) status = {local_status};")
            else:
                lines.append(f"        {f['cs_type']} {local} = {f['cs_default']};")
                lines.append(f"        var {local_status} = ReadStatus.Unsupported;")
                lines.append(f"        if (status == ReadStatus.Present) status = ReadStatus.Unsupported;")
        args: list[str] = []
        for f in model["fields"]:
            local = _camel(f["cs_name"])
            args.append(local)
            args.append(local + "Status")
        args.append("status")
        lines.append(f"        return new {record}({', '.join(args)});")
        lines.append("    }")
        lines.append("")
    if not executable_models:
        lines.append("    // No executable inventory routes exist for this input.")
        lines.append("")
    lines += ["}", ""]
    return "\n".join(lines).rstrip("\n") + "\n"


# ---------------------------------------------------------------------------
# Rendering: schema, coverage markdown, outputs bundle
# ---------------------------------------------------------------------------

def emit_coverage_md(built: dict[str, Any]) -> str:
    schema = built["schema"]
    cov = built["coverage"]
    models = built["models"]
    lines: list[str] = [
        "# Generated inventory-model coverage (RFC 0002 R29/G15)",
        "",
        "> Generated by `tools/readmodel_gen/inventory_gen.py` (generator version "
        f"`{GENERATOR_VERSION}`) from `specs/readmodel/inventory.full.v1.json` + "
        "`specs/readmodel/inventory-overlay.v1.json`. Do not edit by hand.",
        "",
        "## Provenance",
        "",
        f"- Inventory schema: `{schema['inventory']['schema']}` version `{schema['inventory']['version']}`, digest `{schema['inventory']['digest']}`",
        f"- Overlay schema: `{schema['overlay']['schema']}` version `{schema['overlay']['version']}`, digest `{schema['overlay']['digest']}`",
        f"- Generator: `{GENERATOR_NAME}` `{GENERATOR_VERSION}`; model schema `{MODEL_SCHEMA}` hash `{schema['schema_hash']}`",
        f"- Oreo commit (inventory source): `{schema['inventory'].get('oreo_commit')}`",
        f"- Inventory scope `complete`: `{str((cov['scope'].get('inventory_scope') or {}).get('complete', False)).lower()}`",
        f"- **Visibility / quarantine:** generated C# inventory records and enums are `{INVENTORY_CS_VISIBILITY}` plumbing in the Bindings assembly and generated Rust inventory items are `{INVENTORY_RUST_VISIBILITY}` inside the readmodel crate. They are **not public SDK API, not a user-facing `Oreo.Extensions.*` layer and not re-exported SDK surface**. Unbound structural records and the `auto` coverage numbers below are internal diagnostics only and **never count as M1 progress**; only executable primary-handle routes count.",
        "- **This is not complete G15 coverage.** Raw counts are syntactic public AST upper bounds. Two generated layers exist: (1) the internal overlay-selected runtime model layer, whose executable routes use only existing Reader ids or the reviewed static vocabulary of existing typed wire families (TypeField/WeaponField/WarheadField/ProjectileField/AnimField/MapCellField/ArtPresence); and (2) the internal extracted structural contract layer for every extracted public type, which has zero executable routes. Every other facet is explicitly deferred below.",
        "",
        "## Selected scope",
        "",
        "| Model | Overlay root | Target | Generated internal C# record | Generated crate-internal Rust snapshot | Auto fields | Bound runtime fields | Unbound fields |",
        "|---|---|---|---|---|---:|---:|---:|",
    ]
    for m in models:
        bound = len(m["executable_fields"])
        unbound = sum(1 for f in m["fields"] if f["binding"] == "deferred")
        lines.append(
            f"| {m['canonical']} | `{m['root']}` | {m['target']} | `{m['record_cs']}` | `{m['snapshot_rust']}` | {len(m['fields'])} | {bound} | {unbound} |"
        )
    g = cov["generated"]
    lines += [
        "",
        "## Generated model counts",
        "",
        "### Layer 1 — internal overlay-selected runtime inventory models (existing Reader + reviewed typed-wire families)",
        "",
        f"- Selected inventory models/records: **{g['models']}**; record fields: **{g['record_fields']}**; per-field statuses: **{g['field_statuses']}**; aggregate statuses: **{g['record_statuses']}**",
        f"- Executable Reader routes (existing `ReadSourceFamily.Reader` batch path): **{g['executable_reader_routes']}**; executable typed-wire routes (existing `TypeField`/`WeaponField`/`WarheadField`/`ProjectileField`/`AnimField`/`MapCellField`/`ArtPresence` batch path): **{g['executable_typed_wire_routes']}**; total executable runtime routes: **{g['executable_runtime_routes']}**; unbound record fields (`Unsupported`): **{g['unbound_record_fields']}**",
        f"- Reader routes auto-matched: **{g['reader_routes_auto']}**; overlay-only routes: **{g['reader_routes_overlay_only']}**; overlay conversion refinements of auto routes: **{g['reader_routes_overlay_refined']}**",
        f"- Typed-wire routes auto-matched from the reviewed static vocabulary: **{g['typed_wire_routes_auto']}**; reviewed mappings rejected as type/conversion-incompatible: **{g['typed_wire_routes_rejected']}**; vocabulary wire fields with no auto-eligible extracted member on the selected roots (unmapped, no field/request emitted): **{g['typed_wire_fields_unmapped']}**",
        f"- Generated fieldless extracted enums: **{g['extracted_enums']}** ({g['extracted_enum_variants']} variants; structural declaration order, runtime binding deferred)",
        f"- Raw inventory ID enums: **{g['raw_id_enums']}** ({g['raw_id_enum_members']} members); raw registry rows emitted as C# + Rust data entries: **{g['raw_registry_rows']}**",
        "",
        "### Layer 2 — internal extracted structural contracts (auto-generated from every extracted public type; not public API, not executable, never progress)",
        "",
        f"- Extracted public struct records: **{g['contract_records']}**; optional typed fields/properties: **{g['contract_fields']}**; per-field statuses: **{g['contract_field_statuses']}**; aggregate record statuses: **{g['contract_record_statuses']}**",
        f"- Extracted fieldless public enums: **{g['contract_enums']}** ({g['contract_enum_variants']} variants); deferred enums: **{g['contract_deferred_enums']}**; deferred non-struct types: **{g['contract_deferred_types']}**",
        f"- Deferred members of extracted structs (complex named/reference/tuple/array returns, methods, mutating/unsafe/cfg items, collisions): **{g['contract_deferred_members']}**. These are structural-layer deferrals: {g['runtime_layer_structural_deferred_overlap']} of them are complex fields that the overlay runtime layer types through executable routes (so they count as `auto` in the union facets below), and 2 deferred methods belong to enum owners and are counted only in the `method` facet.",
        f"- Executable runtime routes generated for this layer: **{g['contract_executable_routes']}**; structurally generated but runtime-unbound properties: **{g['contract_unbound_fields']}**",
        f"- Name disambiguations applied to keep generated C#/Rust names unique: **{g['contract_name_disambiguations']}**",
        f"- C# namespace: `{EXTRACTED_CS_NAMESPACE}` (every generated type is `internal`, not public SDK API); Rust module: `{EXTRACTED_RUST_MODULE}` (every generated item is `pub(crate)`, not re-exported)",
        "",
        "| Extracted type | Kind | Module | C# contract | Rust contract | Typed fields | Deferred members |",
        "|---|---|---|---|---|---:|---:|",
    ]
    for struct in built["extracted"]["structs"]:
        lines.append(
            f"| `{struct['name']}` | {struct['kind'] if 'kind' in struct else 'struct'} | `{struct['module']}` | `{struct['cs_name']}` | `{struct['rust_name']}` | {len(struct['fields'])} | {len(struct['deferred_members'])} |"
        )
    for enum in built["extracted"]["enums"]:
        lines.append(
            f"| `{enum['name']}` | enum | `{enum['module']}` | `{enum['cs_name']}` | `{enum['rust_name']}` | {len(enum['variants'])} variants | 0 |"
        )
    for enum in built["extracted"]["deferred_enums"]:
        lines.append(
            f"| `{enum['name']}` | enum (deferred) | `{enum['module']}` | — | — | 0 | {len(enum['variants'])} variants (`{enum['reason']}`) |"
        )
    for dtype in built["extracted"]["deferred_types"]:
        lines.append(
            f"| `{dtype['name']}` | {dtype['kind']} (deferred) | `{dtype['module']}` | — | — | 0 | `{dtype['reason']}` |"
        )
    if built["extracted"]["name_disambiguations"]:
        lines += ["", "Name disambiguations:", ""]
        for row in built["extracted"]["name_disambiguations"]:
            lines.append(f"- `{row['type_id']}` → C# `{row['cs_name']}`, Rust `{row['rust_name']}` (raw candidates `{row['raw_cs_candidate']}` / `{row['raw_rust_candidate']}`; {row['resolution']})")
    lines += [
        "",
        "Every extracted structural property is optional/nullable (`T?` in C#, `Option<T>` in Rust) with a per-field `ReadStatus` companion. All generated C# records/enums in this layer are `internal`; all generated Rust items are `pub(crate)`. No runtime binding, provider request, conversion, descriptor or filler is generated for this layer; statuses are unbound/`Unsupported` and the schema records `executable: false`. C# records default nullable properties to `null` and statuses to `ReadStatus.Unsupported`. This layer is internal diagnostic plumbing only: it is not a second public user layer and never counts as progress.",
        "",
        "## Coverage arithmetic (raw = auto + overlay + deferred)",
        "",
        "`auto` = internal diagnostic count of generated typed shapes from extracted facts, counting each inventory member once when it received a typed property in either the internal overlay runtime layer or the internal extracted structural contract layer. It is **not an M1 progress metric**, and structural auto is **not** executable: only `coverage.executable_routes` (and its `generated.executable_runtime_routes` count) are executable runtime routes, and only executable primary-handle routes count as progress. `overlay` = overlay-only additions (not refinements); `deferred` = explicit non-coverage with reasons. Each row is guarded in the generator and must satisfy the identity.",
        "",
        "| Facet | Raw | Auto | Overlay | Deferred | Identity |",
        "|---|---:|---:|---:|---:|---|",
    ]
    for f in cov["facets"]:
        identity = "OK" if f["raw"] == f["auto"] + f["overlay"] + f["deferred"] else "MISMATCH"
        lines.append(f"| {f['facet']} | {f['raw']} | {f['auto']} | {f['overlay']} | {f['deferred']} | {identity} |")
    t = cov["totals"]
    lines.append(f"| **Total** | **{t['raw']}** | **{t['auto']}** | **{t['overlay']}** | **{t['deferred']}** | **OK** |")
    lines += [
        "",
        "### Deferred reasons per facet",
        "",
    ]
    for f in cov["facets"]:
        if f["deferred"] == 0:
            continue
        lines.append(f"- **{f['facet']}** (deferred {f['deferred']}):")
        for reason, count in sorted(f["reasons"].items(), key=lambda kv: (-kv[1], kv[0])):
            lines.append(f"  - `{reason}`: {count}")
    lines += [
        "",
        "## Overlay-only additions counted separately",
        "",
        f"- Overlay model root declarations (thin resolver metadata, not extracted facts): {cov['overlay_only_additions']['models_declared_by_overlay']}",
        f"- Record fields added by overlay: {cov['overlay_only_additions']['record_fields_added_by_overlay']}",
        f"- Reader routes bound only by overlay: {cov['overlay_only_additions']['reader_routes_bound_only_by_overlay']}",
        f"- Overlay conversion refinements of auto-matched Reader routes: {cov['overlay_only_additions']['reader_route_conversion_refinements']} (not counted as overlay-only additions in the facet identity)",
        f"- Enums/actions/hooks added by overlay: {cov['overlay_only_additions']['enums_added_by_overlay']}/{cov['overlay_only_additions']['typed_actions_added_by_overlay']}/{cov['overlay_only_additions']['typed_hooks_added_by_overlay']}",
        "",
        "## Runtime binding and honesty",
        "",
        f"- {cov['reader_runtime']['note']}",
        f"- Executable Reader ids: `{cov['reader_runtime']['executable_reader_ids']}`",
        f"- Unsupported Reader ids present in the wasm-ext registry: `{cov['reader_runtime']['unsupported_reader_ids']}`",
        f"- {cov['typed_wire_runtime']['note']}",
        "",
        "### Typed-wire auto-mapping per existing family",
        "",
        "| Model(s) | Existing family | Resolver | Vocabulary fields | Auto-bound | Executable | Rejected (type/conversion) | Unmapped | Unbound fields in model(s) |",
        "|---|---|---|---:|---:|---:|---:|---:|---:|",
    ]
    for family_key, family_summary in cov["typed_wire_runtime"]["routes_by_family"].items():
        family_def = TYPED_WIRE_FAMILIES[family_key]
        family_models = [m for m in models if m["canonical"] in family_summary["models"]]
        model_unbound = sum(1 for m in family_models for f in m["fields"] if f["binding"] == "deferred")
        lines.append(
            f"| {', '.join(family_summary['models']) or '—'} | `{family_def['family']}` (wire id {family_def['wire_family_id']}) | {family_def['resolver']} | {len(family_def['fields'])} | {family_summary['auto']} | {family_summary['executable']} | {family_summary['rejected']} | {family_summary['unmapped']} | {model_unbound} |"
        )
    lines += ["", "Executable routes by family:", ""]
    for route in cov["executable_routes"]:
        if route["binding"] == "reader":
            lines.append(
                f"  - `{route['model']}.{route['field']}` ← Reader `{route['property']}` id {route['property_id']} via `{route['conversion']}` (resolver: {route['resolver']}; route: {route['route']})"
            )
        else:
            lines.append(
                f"  - `{route['model']}.{route['field']}` ← `{route['family']}` field `{route['wire_field']}` id {route['wire_field_id']} via `{route['conversion']}` (resolver: {route['resolver']}; route: {route['route']})"
            )
    rejected = cov["typed_wire_runtime"]["rejected_mappings"]
    lines += ["", "Rejected reviewed mappings (kept unbound; no route/request emitted):", ""]
    if rejected:
        for item in rejected:
            lines.append(
                f"- `{item['model']}.{item['member']}` — `{item['family_name']}` field id {item['wire_field_id']} via `{item['conversion']}` would yield `{item['converted_type']}` but extracted return is `{item['extracted_type']}`: {item['reason']}"
            )
    else:
        lines.append("- none")
    unmapped = cov["typed_wire_runtime"]["unmapped_wire_fields"]
    lines += ["", "Unmapped reviewed wire fields (no auto-eligible extracted member on the selected roots; no field, route or request emitted):", ""]
    if unmapped:
        for item in unmapped:
            alias = item["extracted_member"]
            alias_note = f" (reviewed extracted member `{alias}`)" if alias != item["wire_field"] else ""
            lines.append(
                f"- `{item['family_name']}` wire field `{item['wire_field']}` id {item['wire_field_id']} via `{item['conversion']}`{alias_note}: {item['reason']}"
            )
    else:
        lines.append("- none")
    lines += [
        "",
        "- Reader routes are emitted as `ReadFieldRoute` descriptors and internal C# batch fillers that send `ReadSourceFamily.Reader` requests through the existing `ReadModelBatchRuntime.BatchPort`, plus Rust `SourceSpec::reader` descriptors/fillers calling `Adapter::read_slot`.",
        "- Typed-wire routes are emitted as `ReadFieldRoute` descriptors and internal C# batch fillers that send `ReadSlotRequest.Provider(target, ReadSourceFamily.<ExistingFamily>, <numeric field id>, ReadConversion.<ExistingConversion>)` through the same existing batch port, plus Rust `SourceSpec::type_field`/`weapon_field`/`warhead_field`/`projectile_field`/`anim_field`/`map_cell_field`/`art_presence` descriptors/fillers calling `Adapter::read_slot`. Numeric ids, conversions and resolvers mirror `provider.rs`/OreoPort and the legacy descriptors; no new wire family, enum variant, numeric id, conversion or handwritten provider code is introduced.",
        "- Typed-wire target semantics mirror OreoPort: rules families (`TypeField`, `WeaponField`, `WarheadField`, `ArtPresence`) resolve by FNV-1a type-name hash; live `ProjectileField`/`AnimField` resolve by subject handle; `MapCellField` resolves by the `(cell_x, cell_y)` coordinate pair (`MapWidth`/`MapHeight` come from the resolved grid, all other fields from the resolved cell).",
        "- Cell-target models (`MapCell`, `Terrain`) expose internal C# `ReadMapCellInventory(ReadOnlySpan<ulong> cells)` / `ReadTerrainInventory(ReadOnlySpan<ulong> cells)` where each `ulong` packs cell X in bits 32..47 and cell Y in bits 0..15 (`((ulong)x << 32) | y`); Rust fillers take `ReadTarget::cell(x, y)` and the generated `collect_*_inventory(&[(u16, u16)])` helper.",
        "- Unbound fields are generated into records/descriptors/source tables with `Deferred` routes and `Unsupported` status; they are **not** counted as executable coverage.",
        f"- Extracted structural contracts are internal compile-time declarations only: they emit `{INVENTORY_CS_VISIBILITY}` C# records/enums in `{EXTRACTED_CS_NAMESPACE}` and `{INVENTORY_RUST_VISIBILITY}` Rust items in `{EXTRACTED_RUST_MODULE}`. They are not public SDK API or user-facing, emit **zero** `ReadFieldRoute` descriptors, zero batch requests, zero provider calls and zero conversions, and are never counted as executable runtime coverage or M1 progress.",
        "- The inventory C# runtime path and inventory-specific end-to-end host reads are compile-tested only in this pass; no fake executable coverage for typed actions, hooks, native properties or arbitrary methods is claimed.",
        "- Every overlay-layer field is optional with a per-field `ReadStatus` companion; Reader fields default to `raw_i64` unless the overlay assigns a reviewed typed conversion, and typed-wire fields use only the reviewed conversion from the static vocabulary that is type-compatible with the extracted return. Every extracted structural property is optional/nullable with a per-field `ReadStatus` companion but has no runtime binding at all.",
        "",
        "## Raw registry entries (data only; surfaces never merged)",
        "",
        "| Registry | Rows emitted | ID enum | Typed execution |",
        "|---|---:|---|---|",
    ]
    id_enum_by_kind = {e["kind"]: e["name"] for e in built["raw_id_enums"]}
    summary = cov["raw_registry_summary"]
    for key, label, id_enum in (
        ("reader_properties", "wasm-ext Reader properties (`PROPERTIES`)", "—"),
        ("native_properties", "native-abi `OreoProperty` constants", "—"),
        ("native_host_get", "native host_get accepted ids", "—"),
        ("wasm_stock_actions", "wasm-ext stock actions", id_enum_by_kind.get("wasm_stock", "—")),
        ("wasm_atomic_actions", "wasm-ext atomic actions", id_enum_by_kind.get("wasm_atomic", "—")),
        ("native_actions", "native-abi `OreoAction`", id_enum_by_kind.get("native_actions", "—")),
        ("exec_allowlist", "ext-modules-exec allowlist", "—"),
        ("readmodel_operations", "readmodel curated operations", "—"),
        ("events", "native-abi `OreoAbi` hooks", id_enum_by_kind.get("events", "—")),
        ("readmodel_hooks", "readmodel curated hooks", "—"),
    ):
        typed = "deferred (raw entry only)" if summary.get(key, 0) else "—"
        lines.append(f"| {label} | {summary.get(key, 0)} | `{id_enum}` | {typed} |")
    conflicts = schema.get("conflicts") or []
    lines += [
        "",
        "## Recorded inventory conflicts (surfaces/namespaces preserved, never merged)",
        "",
        f"Conflicts recorded by the extractor: **{len(conflicts)}**. Numeric ids are only meaningful within `surface` + `namespace`; the generator never merges conflicting ids.",
        "",
        "| Kind | Id | Name | Surfaces |",
        "|---|---|---|---|",
    ]
    for c in conflicts:
        if not isinstance(c, dict):
            continue
        lines.append(
            f"| {c.get('kind', '')} | {c.get('id', '')} | {c.get('name', '')} | {', '.join(str(s) for s in (c.get('surfaces') or []))} |"
        )
    lines += [
        "",
        "## Deferred / not claimed",
        "",
        "- No second public `Oreo.Extensions.Bindings.Inventory.*` user layer: every generated inventory C# type is `internal` (not public) and every generated inventory Rust item is `pub(crate)` (not re-exported). Unbound structural records and `auto` coverage counts are internal diagnostics only and never count as progress.",
        "- Runtime routes for unscoped extracted types/members: the thin overlay selects nine runtime models (Techno, ObjectType, WeaponType, WarheadType, ArtEntry, Projectile, Anim, MapCell, Terrain); all other extracted types are structurally represented only, with no executable read route.",
        "- Extracted structural layer: complex named types (structs, `Option`, `Vec`, `String`, maps/sets, handles, wrappers), references, tuples, arrays, slices, pointers and other non-scalar returns are deferred with explicit `non-scalar-return:*` reasons; no conversion or layout is fabricated.",
        "- Extracted structural enums: only fieldless, non-generic, public, non-cfg-conditional enums with valid literal/declaration-order discriminants and collision-free variant names are emitted. Payload (`enum-not-fieldless`), generic (`generic-enum-deferred`), cfg-conditional, unsafe/cfg variant and invalid-discriminant cases are deferred with explicit reasons; each deferred enum is listed with its reason above.",
        "- Extracted structural layer: typed methods, getters with parameters, mutating/unsafe/cfg-conditional items and generated-name collisions are deferred with explicit reasons and listed per struct in `schema.extracted.structs[].deferred_members`.",
        "- `usize` is represented structurally as `ulong` (C#) / `u64` (Rust) as an unsigned width widening only; no runtime conversion is implied.",
        "- Non-Reader/native properties: no typed inventory route; native `host_get` ids are not Reader-family and remain deferred.",
        "- Actions: raw ID enums/entries emitted only; typed execution/dispatch stays deferred (handwritten engine handlers; per-surface collisions preserved).",
        "- Hooks/events: raw ID entries only; typed dispatch remains deferred (curated hooks are covered by the legacy OperationModel generator).",
        "- Extracted structural enums carry only extracted literal discriminants or declaration order; wire/runtime binding is deferred.",
        "- Complete G15 closure is **not** claimed for this slice.",
        "",
    ]
    return "\n".join(lines)


def render_inventory(
    inventory: dict[str, Any],
    overlay: dict[str, Any],
    inventory_digest: str,
    overlay_digest: str,
    generated_reldir: str = "extensions/src/Oreo.Extensions.Bindings/Generated",
    rust_generated_reldir: str = "extensions/readmodel/src/generated",
) -> dict[str, str]:
    built = build_inventory_model(inventory, overlay, inventory_digest, overlay_digest)
    outputs: dict[str, str] = {}
    outputs[INVENTORY_SCHEMA_RELPATH] = json.dumps(built["schema"], indent=2, ensure_ascii=True) + "\n"
    outputs[INVENTORY_DOCS_RELPATH] = emit_coverage_md(built)
    outputs[f"{rust_generated_reldir}/inventory_model.rs"] = emit_rust_inventory(built)
    inventory_cs_dir = f"{generated_reldir}/Inventory"
    outputs[f"{inventory_cs_dir}/InventoryEnums.g.cs"] = emit_cs_enums(built)
    outputs[f"{inventory_cs_dir}/InventoryRegistries.g.cs"] = emit_cs_raw_registries(built)
    outputs[f"{inventory_cs_dir}/InventoryDescriptors.g.cs"] = emit_cs_descriptors(built)
    outputs[f"{inventory_cs_dir}/InventoryBatch.g.cs"] = emit_cs_batch(built)
    outputs[f"{inventory_cs_dir}/InventoryExtracted.g.cs"] = emit_cs_extracted(built)
    for model in built["models"]:
        outputs[f"{inventory_cs_dir}/{model['canonical']}InventoryRecord.g.cs"] = emit_cs_record(model, built)
    return outputs

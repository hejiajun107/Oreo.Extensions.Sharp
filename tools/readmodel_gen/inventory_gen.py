#!/usr/bin/env python3
"""Inventory-driven bulk generator for Oreo ReadModel extensions (RFC 0002 R29/G15).

Source of truth: the checked-in, source-extracted ``specs/readmodel/inventory.v1.json``
(produced by ``tools/readmodel_extract``) plus the thin reviewed overlay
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
"""
from __future__ import annotations

import hashlib
import json
import re
from pathlib import Path
from typing import Any

GENERATOR_NAME = "inventory_gen"
GENERATOR_VERSION = "1.0.0"
GENERATOR_RELPATH = "tools/readmodel_gen/inventory_gen.py"

INVENTORY_SCHEMA = "oreo.readmodel.inventory.v1"
INVENTORY_VERSION = "1.0.0"
OVERLAY_SCHEMA = "oreo.readmodel.inventory-overlay.v1"
OVERLAY_VERSION = "1.0.0"
MODEL_SCHEMA = "oreo.readmodel.inventory-model.v1"

INVENTORY_SCHEMA_RELPATH = "specs/readmodel/inventory-model.v1.json"
INVENTORY_DOCS_RELPATH = "docs/generated/readmodel-inventory-coverage.md"
RUST_INVENTORY_RELPATH = "extensions/readmodel/src/generated/inventory_model.rs"
BINDINGS_INVENTORY_RELDIR = "extensions/src/Oreo.Extensions.Bindings/Generated/Inventory"

# Reader ids served by the real public generic read path in
# `extensions/readmodel-oreo/src/lib.rs` (`OreoPort::read_reader_property`).
# This is a generator-version fact (not read from source at generation time) so
# generated outputs remain a pure function of inventory + overlay + generator.
EXECUTABLE_READER_IDS = frozenset({
    0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 12, 13, 14, 15, 16, 17, 18, 19, 20,
    23, 24, 25, 26, 27, 28, 29, 37, 251, 252, 253, 254,
})
# Reader rows in the wasm-ext registry are ids 0..=250; 251..=254 are native
# typed aliases and the wasm-ext registry has no row for them.
UNSUPPORTED_READER_IDS = frozenset({36})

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
        _require(target in ("subject", "type", "none"), f"overlay.models[{index}].target must be subject|type|none")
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
        _require(rid in EXECUTABLE_READER_IDS,
                 f"overlay Reader binding {binding['property']!r} (id {rid}) has no executable public Reader read path; it must stay deferred")
        canonical = binding["model"]
        _require(canonical in model_by_canonical, f"overlay Reader binding names unknown model {canonical!r}")
        model = model_by_canonical[canonical]
        if model["target"] != "subject":
            raise InventoryGeneratorError(
                f"overlay Reader binding for {canonical}.{binding['property']} requires target 'subject'; Reader family reads entity subjects only"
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
        if model["target"] != "subject":
            continue
        for member in candidates[canonical]:
            mid = str(member.get("id") or f"{member.get('owner')}#{member.get('name')}")
            norm = _normal(str(member.get("name", "")))
            row = reader_by_normal.get(norm)
            if row is None:
                continue
            rid = int(row["id"])
            if rid not in EXECUTABLE_READER_IDS:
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
            status_rust = f"{rust_field}_status"
            status_cs = f"{cs_field}Status"
            if status_rust in used_rust_fields or status_cs in used_cs_fields or status_rust == "status" or status_cs == "Status":
                deferred_member_reason[mid] = "status-companion-name-collision"
                continue
            binding = plan.get(mid)
            if binding is not None:
                cs_type, rust_type, rust_default, cs_conv, cs_read, rust_accessor = CONVERSIONS[binding["conversion"]]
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
                    "cs_default": "0UL" if cs_type == "ulong" else ("0.0f" if cs_type == "float" else ("0.0" if cs_type == "double" else ("false" if cs_type == "bool" else "0"))),
                    "cs_cast": "",
                    "binding": "reader",
                    "property": binding["property"],
                    "property_id": binding["property_id"],
                    "conversion": binding["conversion"],
                    "cs_conversion": cs_conv,
                    "cs_read": cs_read,
                    "rust_accessor": rust_accessor,
                    "route": binding["route"],
                    "executable": model["target"] == "subject" and binding["property_id"] in EXECUTABLE_READER_IDS,
                    "reason": None,
                    "doc": _doc(member.get("doc", "")),
                }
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
                    "property": None,
                    "property_id": None,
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

    deferred_member_ids = set(deferred_member_reason)
    selected_scoped_member_ids = set()
    for m in models:
        for member in members_by_owner.get(m["root"], []):
            if member.get("kind") in ("field", "getter", "method"):
                selected_scoped_member_ids.add(str(member.get("id") or f"{member.get('owner')}#{member.get('name')}"))
    generated_member_ids: set[str] = set()
    for model in models:
        for f in model["fields"]:
            for member in members_by_owner.get(model["root"], []):
                if _snake(str(member.get("name", ""))) == f["name"] and member.get("kind") == f["member_kind"]:
                    # exact owner+name+kind identifies the source member in a struct
                    generated_member_ids.add(str(member.get("id") or f"{member.get('owner')}#{member.get('name')}"))
    # For every generated field, record the exact member id from the candidate that produced it.
    # Recompute deterministically: a generated field name+member_kind maps 1:1 to a candidate in that root.
    generated_member_ids = set()
    for model in models:
        by_key: dict[tuple[str, str], str] = {}
        for member in candidates[model["canonical"]]:
            mid = str(member.get("id") or f"{member.get('owner')}#{member.get('name')}")
            by_key[(_snake(str(member.get("name", ""))), str(member.get("kind")))] = mid
        for f in model["fields"]:
            mid = by_key.get((f["name"], f["member_kind"]))
            _require(mid is not None, f"internal error: generated field {model['canonical']}.{f['name']} has no source member")
            generated_member_ids.add(mid)

    def member_facet(kind: str, auto_count: int, reason_fn) -> dict[str, Any]:
        raw = member_kind_counts.get(kind, 0)
        deferred = raw - auto_count
        _require(deferred >= 0, f"negative deferred count for {kind}")
        reasons: dict[str, int] = {}
        for member in members:
            if member.get("kind") != kind:
                continue
            mid = str(member.get("id") or f"{member.get('owner')}#{member.get('name')}")
            if mid in generated_member_ids:
                continue
            _dedupe_member_reason(reasons, reason_fn(member, mid))
        _require(sum(reasons.values()) == deferred,
                 f"coverage reason arithmetic mismatch for {kind}: {sum(reasons.values())} != {deferred}")
        return {"facet": kind, "raw": raw, "auto": auto_count, "overlay": 0, "deferred": deferred, "reasons": reasons}

    def field_reason(member: dict[str, Any], mid: str) -> str:
        if mid in deferred_member_reason:
            return deferred_member_reason[mid]
        if member.get("owner") in selected_root_ids:
            return "deferred-selected-member"
        return "member-of-unscoped-type"

    def method_reason(member: dict[str, Any], mid: str) -> str:
        if member.get("owner") in selected_root_ids:
            return "typed-method-deferred-not-self-describing"
        r = member.get("reason")
        if r:
            return str(r)
        if member.get("cg") not in (None, ""):
            return "cfg-conditional"
        return "member-of-unscoped-type"

    facets: list[dict[str, Any]] = []
    # Types facet (non-enum types)
    raw_types = sum(1 for t in types if t.get("kind") != "enum")
    auto_types = len(models)
    deferred_types = raw_types - auto_types
    _require(deferred_types >= 0, "negative deferred type count")
    type_reasons: dict[str, int] = {}
    for t in types:
        if t.get("kind") == "enum" or t["id"] in selected_root_ids:
            continue
        _dedupe_member_reason(type_reasons, "type-not-overlay-selected-root")
    _require(sum(type_reasons.values()) == deferred_types, "coverage reason arithmetic mismatch for types")
    facets.append({"facet": "types (struct/union/alias)", "raw": raw_types, "auto": auto_types, "overlay": 0, "deferred": deferred_types, "reasons": type_reasons})
    # Enums facet
    raw_enums = sum(1 for t in types if t.get("kind") == "enum")
    auto_enums = len(generated_enums)
    deferred_enums = raw_enums - auto_enums
    _require(deferred_enums >= 0, "negative deferred enum count")
    enum_reasons: dict[str, int] = {}
    for t in types:
        if t.get("kind") != "enum" or t["id"] in enum_by_type_id:
            continue
        _dedupe_member_reason(enum_reasons, enum_defer_reason.get(t["id"], "enum-not-referenced-by-overlay-selected-roots"))
    _require(sum(enum_reasons.values()) == deferred_enums, "coverage reason arithmetic mismatch for enums")
    facets.append({"facet": "enums", "raw": raw_enums, "auto": auto_enums, "overlay": 0, "deferred": deferred_enums, "reasons": enum_reasons})
    # Members facets
    facets.append(member_facet("field", generated_field_count.get("field", 0), field_reason))
    facets.append(member_facet("getter", generated_field_count.get("getter", 0), field_reason))
    facets.append(member_facet("method", 0, method_reason))
    # Variants facet
    raw_variants = member_kind_counts.get("variant", 0)
    auto_variants = generated_variant_count
    deferred_variants = raw_variants - auto_variants
    _require(deferred_variants >= 0, "negative deferred enum variant count")
    variant_reasons: dict[str, int] = {}
    for member in members:
        if member.get("kind") != "variant":
            continue
        owner = str(member.get("owner", ""))
        if owner in enum_by_type_id:
            continue
        owner_type = types_by_id.get(owner)
        if owner_type is not None and owner_type.get("kind") == "enum":
            _dedupe_member_reason(variant_reasons, enum_defer_reason.get(owner, "enum-not-referenced-by-overlay-selected-roots"))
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
                    "property": f["property"],
                    "property_id": f["property_id"],
                    "conversion": f["conversion"],
                    "route": f["route"],
                })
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
    coverage = {
        "facets": facets,
        "totals": totals,
        "generated": {
            "models": len(models),
            "record_fields": total_generated_fields,
            "field_statuses": total_generated_fields,
            "record_statuses": len(models),
            "executable_reader_routes": len(executable_routes),
            "unbound_record_fields": sum(1 for m in models for f in m["fields"] if f["binding"] == "deferred"),
            "reader_routes_auto": len(auto_props),
            "reader_routes_overlay_only": len(overlay_only_props),
            "reader_routes_overlay_refined": len(refined_props),
            "extracted_enums": len(generated_enums),
            "extracted_enum_variants": generated_variant_count,
            "raw_id_enums": len(raw_id_enums),
            "raw_id_enum_members": sum(len(e["members"]) for e in raw_id_enums),
            "raw_registry_rows": sum(raw_registry_summary.values()),
        },
        "executable_routes": executable_routes,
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
            "unsupported_reader_ids": sorted(UNSUPPORTED_READER_IDS),
            "note": "Reader routes use the existing ReadSourceFamily.Reader family and batch port; only ids in executable_reader_ids have a real public read path in OreoPort. Non-entity roots and Reader ids outside that set stay deferred/unbound.",
        },
        "raw_registry_summary": raw_registry_summary,
        "scope": {
            "selected_models": [{"canonical": m["canonical"], "root": m["root"], "target": m["target"]} for m in models],
            "complete": False,
            "inventory_scope": inventory.get("scope", {}),
            "notes": "Selected overlay roots only; AST-derived raw counts are syntactic public upper bounds. This is not complete G15 coverage.",
        },
    }

    body = {
        "schema": MODEL_SCHEMA,
        "version": "1.0.0",
        "generator": {"name": GENERATOR_NAME, "version": GENERATOR_VERSION, "source": GENERATOR_RELPATH},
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
                "property": f["property"],
                "property_id": f["property_id"],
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
            "overlay_only_additions": coverage["overlay_only_additions"],
            "reader_runtime": coverage["reader_runtime"],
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
    lines: list[str] = [
        _header(f"specs/readmodel/inventory.v1.json@{inv_digest[:16]} + specs/readmodel/inventory-overlay.v1.json@{ov_digest[:16]}"),
        "//! Generated inventory snapshots, source descriptors and fillers (RFC 0002 R29/G15).",
        "//! Pure function of the checked-in extracted inventory + thin overlay + generator version.",
        "//! Every generated field is optional with a companion status; unbound fields report `Unsupported`.",
        "//! Reader routes call the existing generic adapter and are executable only for Reader ids with",
        "//! a real public read path. This is not complete G15 coverage of unscoped types.",
        "",
        "use crate::provider::{",
        "    Adapter, Conversion, FieldSource, ReadTarget, SourceSpec,",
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
            lines.append(f"pub enum {enum['rust_name']} {{")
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
        lines.append("/// Every field is optional: the companion `<field>_status` reports its individual outcome.")
        lines.append("/// Fields without an executable public read route report `Unsupported` and default values.")
        lines.append("#[derive(Debug, Clone, PartialEq)]")
        lines.append(f"pub struct {snapshot} {{")
        for f in model["fields"]:
            if f["binding"] == "reader":
                origin = (
                    f"Reader property `{f['property']}` id {f['property_id']} via {f['conversion']} "
                    f"({'executable' if f['executable'] else 'unbound'}); extracted member `{f['source_member']}` ({f['member_kind']})."
                )
            else:
                origin = (
                    f"unbound inventory field from extracted member `{f['source_member']}` ({f['member_kind']}); "
                    "no executable public read route in this wave."
                )
            lines.append(f"    /// Auto-generated inventory field `{f['name']}`: {origin}")
            lines.append(f"    pub {f['name']}: {f['rust_type']},")
            lines.append(f"    /// Per-field read status companion for `{f['name']}`.")
            lines.append(f"    pub {f['status_name']}: ReadStatus,")
        lines.append("    /// Aggregate status: `Present` when every field status is `Present`, otherwise the first non-`Present` status.")
        lines.append("    pub status: ReadStatus,")
        lines.append("}")
        lines.append("")
        lines.append(f"/// Source descriptors for every field of `{snapshot}` in stable generated field order.")
        lines.append(f"pub static {model['sources_rust']}: &[FieldSource] = &[")
        for index, f in enumerate(model["fields"]):
            if f["binding"] == "reader":
                source = f"SourceSpec::reader({f['property_id']}, Conversion::{f['cs_conversion']})"
            else:
                source = 'SourceSpec::deferred("unbound: no executable public inventory read route in this wave", Conversion::Identity)'
            lines.append(f"    FieldSource::new({_rust_str(snapshot)}, {_rust_str(f['name'])}, {index}, {source}).optional(),")
        lines.append("];")
        lines.append("")
        lines.append(f"/// Fills one `{snapshot}` through the generic adapter; failed fields keep defaults and their status.")
        lines.append(f"pub fn {model['fill_fn']}(adapter: &Adapter<'_>, target: ReadTarget) -> {snapshot} {{")
        lines.append("    let _ = (adapter, &target);")
        lines.append("    let mut aggregate_status = ReadStatus::Present;")
        for index, f in enumerate(model["fields"]):
            status = f["status_name"]
            if f["binding"] == "reader":
                lines.append(
                    f"    let ({f['name']}, {status}) = match adapter.read_slot(&target, &{model['sources_rust']}[{index}].source).{f['rust_accessor']}() {{"
                )
                lines.append(f"        Ok(value) => (value, ReadStatus::Present),")
                lines.append(f"        Err(status) => {{")
                lines.append("            if aggregate_status == ReadStatus::Present { aggregate_status = status; }")
                lines.append(f"            ({f['rust_default']}, status)")
                lines.append("        }")
                lines.append("    };")
            else:
                lines.append(f"    let ({f['name']}, {status}) = ({f['rust_default']}, ReadStatus::Unsupported);")
                lines.append("    if aggregate_status == ReadStatus::Present { aggregate_status = ReadStatus::Unsupported; }")
        lines.append(f"    {snapshot} {{")
        for f in model["fields"]:
            lines.append(f"        {f['name']},")
            lines.append(f"        {f['status_name']},")
        lines.append("        status: aggregate_status,")
        lines.append("    }")
        lines.append("}")
        lines.append("")
        if model["target"] == "subject":
            lines.append(f"/// Collects `{snapshot}` values for entity subject handles in input order.")
            lines.append(f"pub fn {model['collect_fn']}(adapter: &Adapter<'_>, subjects: &[u64]) -> Vec<{snapshot}> {{")
            lines.append(f"    subjects.iter().map(|&subject| {model['fill_fn']}(adapter, ReadTarget::subject(subject))).collect()")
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
        "pub struct InventoryRegistryEntry {",
        "    /// Registry surface (for example `wasm-ext`, `native-abi`, `native-host-get`, `ext-modules-exec`, `readmodel`).",
        "    pub surface: &'static str,",
        "    /// Registry namespace/table name within the surface.",
        "    pub namespace: &'static str,",
        "    /// Numeric id in that surface/namespace; never compared across namespaces.",
        "    pub id: i64,",
        "    /// Extracted row name.",
        "    pub name: &'static str,",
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
        lines.append(f"pub static {static_name}: &[InventoryRegistryEntry] = &[")
        for row in built["registries"].get(key, []):
            r = _registry_row(row)
            lines.append(
                f"    InventoryRegistryEntry {{ surface: {_rust_str(r['surface'])}, namespace: {_rust_str(r['namespace'])}, "
                f"id: {r['id']}, name: {_rust_str(r['name'])} }},"
            )
        lines.append("];")
        lines.append("")
    return "\n".join(lines).rstrip("\n") + "\n"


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
        _header("specs/readmodel/inventory.v1.json"),
        "#nullable enable",
        "",
        "namespace Oreo.Extensions.Bindings.Inventory;",
        "",
    ]
    first = True
    for enum in enums:
        if not first:
            lines.append("")
        first = False
        lines.append(f"/// <summary>Generated inventory enum mirrored from extracted fieldless public enum <c>{enum['type_id']}</c>. Values follow extracted explicit discriminants when present, otherwise declaration order; runtime/wire binding is deferred.</summary>")
        lines.append(f"public enum {enum['cs_name']} : int")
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
        lines.append(f"/// <summary>{raw['doc']}. Raw inventory id enum only; typed execution/dispatch is deferred and ids are never merged across surfaces.</summary>")
        lines.append(f"public enum {raw['name']} : int")
        lines.append("{")
        for member in raw["members"]:
            lines.append(f"    /// <summary>Raw row <c>{_doc(member['row_name'])}</c> ({member['surface']}) with id {member['id']}.</summary>")
            lines.append(f"    {member['name']} = {member['id']},")
        lines.append("}")
    if first:
        lines.append("// No safe inventory enums were generated for this input.")
    return "\n".join(lines).rstrip("\n") + "\n"


def emit_cs_raw_registries(built: dict[str, Any]) -> str:
    registries = built["registries"]
    lines = [
        _header("specs/readmodel/inventory.v1.json"),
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
        _header(f"specs/readmodel/inventory.v1.json@{schema['inventory']['digest'][:16]} + specs/readmodel/inventory-overlay.v1.json@{schema['overlay']['digest'][:16]}"),
        "#nullable enable",
        "",
        "using Oreo.Extensions.Bindings;",
        "",
        "namespace Oreo.Extensions.Bindings.Inventory;",
        "",
        f"/// <summary>Generated inventory record for selected root <c>{model['root']}</c> ({model['target']} target). Every field is optional and carries a companion <see cref=\"ReadStatus\"/>; unbound fields report Unsupported with default values.</summary>",
        f"public readonly record struct {model['record_cs']}(",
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
        _header("specs/readmodel/inventory.v1.json + specs/readmodel/inventory-overlay.v1.json"),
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
                lines.append(
                    f"        new ReadFieldRoute(ReadFieldCategory.Provider, ReadTargetField.Subject, ReadSourceFamily.Reader, {f['property_id']}u, ReadConversion.{f['cs_conversion']}),"
                )
            else:
                reason = _doc(f["reason"]).replace("*/", "* /").replace("//", "/ /")
                lines.append(f"        // deferred: {reason}")
                lines.append("        new ReadFieldRoute(ReadFieldCategory.Deferred, ReadTargetField.Subject, ReadSourceFamily.None, 0u, ReadConversion.None),")
        lines.append("    };")
        lines.append("")
        lines.append(f"    /// <summary>Request count per target for <see cref=\"{model['record_cs']}\"/>; only executable Reader routes are requested.</summary>")
        lines.append(f"    internal const int {model['canonical']}InventoryRequestCount = {len(model['executable_fields'])};")
        lines.append("")
    lines += ["}", ""]
    return "\n".join(lines).rstrip("\n") + "\n"


def emit_cs_batch(built: dict[str, Any]) -> str:
    models = built["models"]
    executable_models = [m for m in models if m["executable_fields"]]
    lines = [
        _header("specs/readmodel/inventory.v1.json + specs/readmodel/inventory-overlay.v1.json"),
        "#nullable enable",
        "",
        "using System;",
        "using Oreo.Extensions.Bindings;",
        "using Oreo.Extensions.Bindings.Generated;",
        "using Oreo.Extensions.Bindings.Inventory;",
        "",
        "namespace Oreo.Extensions.Bindings.Generated.Inventory;",
        "",
        "/// <summary>Generated inventory batch fillers. Executable Reader routes reuse the single existing generic batch port; no new wire family is introduced. Deferred fields report Unsupported without a request.</summary>",
        "internal static class InventoryBatchRuntime",
        "{",
        "    /// <summary>The single existing generic batch port installed by the SDK router; null fails closed to statuses, never fake values.</summary>",
        "    internal static IBatchReadModelPort? BatchPort => ReadModelBatchRuntime.BatchPort;",
        "",
    ]
    for model in executable_models:
        lines.append(f"    /// <summary>Reads <see cref=\"{model['record_cs']}\"/> values for entity subjects in input order through the existing batch port.</summary>")
        lines.append(f"    internal static {model['record_cs']}[] Read{model['canonical']}Inventory(ReadOnlySpan<ulong> subjects)")
        lines.append("    {")
        lines.append(f"        if (subjects.Length == 0) return Array.Empty<{model['record_cs']}>();")
        lines.append("        var targets = new ReadTarget[subjects.Length];")
        lines.append("        for (var index = 0; index < targets.Length; index++) targets[index] = new ReadTarget(subject: subjects[index]);")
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
        lines.append(f"    /// <summary>Builds the contiguous Reader-family requests for {model['root']} entity subjects in input order.</summary>")
        lines.append(f"    internal static ReadSlotRequest[] Build{canonical}InventoryRequests(ReadOnlySpan<ReadTarget> targets)")
        lines.append("    {")
        lines.append(f"        var requests = new ReadSlotRequest[targets.Length * {len(bound)}];")
        lines.append("        var write = 0;")
        lines.append("        for (var targetIndex = 0; targetIndex < targets.Length; targetIndex++)")
        lines.append("        {")
        lines.append("            var target = targets[targetIndex];")
        for f in bound:
            lines.append(
                f"            requests[write++] = ReadSlotRequest.Provider(target, ReadSourceFamily.Reader, {f['property_id']}u, ReadConversion.{f['cs_conversion']});"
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
        lines.append(f"    /// <summary>Decodes one {record} from its bound Reader results; deferred fields report Unsupported and payload failures keep their status.</summary>")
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
        f"`{GENERATOR_VERSION}`) from `specs/readmodel/inventory.v1.json` + "
        "`specs/readmodel/inventory-overlay.v1.json`. Do not edit by hand.",
        "",
        "## Provenance",
        "",
        f"- Inventory schema: `{schema['inventory']['schema']}` version `{schema['inventory']['version']}`, digest `{schema['inventory']['digest']}`",
        f"- Overlay schema: `{schema['overlay']['schema']}` version `{schema['overlay']['version']}`, digest `{schema['overlay']['digest']}`",
        f"- Generator: `{GENERATOR_NAME}` `{GENERATOR_VERSION}`; model schema `{MODEL_SCHEMA}` hash `{schema['schema_hash']}`",
        f"- Oreo commit (inventory source): `{schema['inventory'].get('oreo_commit')}`",
        f"- Inventory scope `complete`: `{str((cov['scope'].get('inventory_scope') or {}).get('complete', False)).lower()}`",
        "- **This is not complete G15 coverage.** Raw counts are syntactic public AST upper bounds; only overlay-selected roots/eligible scalar or Reader-bound members are typed; every other facet is explicitly deferred below.",
        "",
        "## Selected scope",
        "",
        "| Model | Overlay root | Target | Generated C# record | Generated Rust snapshot | Auto fields | Bound Reader fields | Unbound fields |",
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
        f"- Selected inventory models/records: **{g['models']}**; record fields: **{g['record_fields']}**; per-field statuses: **{g['field_statuses']}**; aggregate statuses: **{g['record_statuses']}**",
        f"- Executable Reader routes (existing `ReadSourceFamily.Reader` batch path): **{g['executable_reader_routes']}**; unbound record fields (`Unsupported`): **{g['unbound_record_fields']}**",
        f"- Reader routes auto-matched: **{g['reader_routes_auto']}**; overlay-only routes: **{g['reader_routes_overlay_only']}**; overlay conversion refinements of auto routes: **{g['reader_routes_overlay_refined']}**",
        f"- Generated fieldless extracted enums: **{g['extracted_enums']}** ({g['extracted_enum_variants']} variants; structural declaration order, runtime binding deferred)",
        f"- Raw inventory ID enums: **{g['raw_id_enums']}** ({g['raw_id_enum_members']} members); raw registry rows emitted as C# + Rust data entries: **{g['raw_registry_rows']}**",
        "",
        "## Coverage arithmetic (raw = auto + overlay + deferred)",
        "",
        "`auto` = generated typed inventory coverage from extracted facts; `overlay` = overlay-only additions (not refinements); `deferred` = explicit non-coverage with reasons. Each row is guarded in the generator and must satisfy the identity.",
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
    ]
    for route in cov["executable_routes"]:
        lines.append(
            f"  - `{route['model']}.{route['field']}` ← Reader `{route['property']}` id {route['property_id']} via `{route['conversion']}` (route: {route['route']})"
        )
    lines += [
        "- Reader routes are emitted as `ReadFieldRoute` descriptors and internal C# batch fillers that send `ReadSourceFamily.Reader` requests through the existing `ReadModelBatchRuntime.BatchPort`, plus Rust `SourceSpec::reader` descriptors/fillers calling `Adapter::read_slot`. No new wire family or handwritten provider code is introduced.",
        "- Unbound fields are generated into records/descriptors/source tables with `Deferred` routes and `Unsupported` status; they are **not** counted as executable coverage.",
        "- The inventory C# runtime path and inventory-specific end-to-end host reads are compile-tested only in this pass; no fake executable coverage for typed actions, hooks, native properties or arbitrary methods is claimed.",
        "- Every auto field is optional with a per-field `ReadStatus` companion; Reader fields default to `raw_i64` unless the overlay assigns a reviewed typed conversion.",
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
        "- Unscoped extracted types/members: not selected by the thin overlay (AST raw upper bounds include unreachable/test/private-module `pub` items).",
        "- Typed methods, getters with parameters, mutating/unsafe/cfg-conditional items: deferred until self-describing signatures exist.",
        "- Non-Reader/native properties: no typed inventory route; native `host_get` ids are not Reader-family and remain deferred.",
        "- Actions: raw ID enums/entries emitted only; typed execution/dispatch stays deferred (handwritten engine handlers; per-surface collisions preserved).",
        "- Hooks/events: raw ID entries only; typed dispatch remains deferred (curated hooks are covered by the legacy OperationModel generator).",
        "- Extracted enums are emitted as structural declaration-order enums only; numeric discriminants/wire binding are not extracted and remain deferred.",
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
    for model in built["models"]:
        outputs[f"{inventory_cs_dir}/{model['canonical']}InventoryRecord.g.cs"] = emit_cs_record(model, built)
    return outputs

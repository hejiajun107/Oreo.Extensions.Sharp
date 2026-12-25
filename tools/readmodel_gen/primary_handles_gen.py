#!/usr/bin/env python3
"""Generate mod-facing primary-handle projections from the internal inventory layer.

This module is intentionally a pure function of generated artifacts:

  * ``specs/readmodel/inventory-model.v1.json`` (the model facts emitted by
    ``inventory_gen.py`` in the same generator run), and
  * the generated internal ``InventoryBatch.g.cs`` text (to discover which
    executable inventory records actually have an internal batch-runtime
    reader), and
  * the already-generated SDK outputs (to avoid duplicate public members on
    existing primary handles such as ``Techno``/``ObjectType``).

It never enumerates source/Rust members by hand. Every projected property is
derived from an inventory-model field whose ``executable`` flag is true; a field
that the inventory layer marks unbound/deferred is never emitted as a public
property. Public handle names and key kinds are the reviewed mod-facing naming
policy below (the inventory layer itself is internal Bindings plumbing).

Generated outputs live under
``extensions/src/Oreo.Extensions.Sdk/Generated/PrimaryHandles/`` plus one
coverage markdown under ``docs/generated/``. The generated public types use only
``using Oreo.Extensions;`` from a consumer's point of view: their signatures
never mention internal Bindings/Inventory types and accept no host/port/proxy.
Reads route live through the single internal batch runtime and throw the frozen
legacy read-rejection ``InvalidOperationException`` when the host rejects a read
or a handle is unbound.
"""
from __future__ import annotations

import json
import re
from collections import defaultdict
from typing import Any

PRIMARY_HANDLES_GENERATED_RELDIR = (
    "extensions/src/Oreo.Extensions.Sdk/Generated/PrimaryHandles"
)
PRIMARY_HANDLES_COVERAGE_RELPATH = "docs/generated/primary-handles-coverage.md"

GENERATOR_RELPATH = "tools/readmodel_gen/readmodel_gen.py"

# Reviewed mod-facing naming/key policy only. Field lists are never enumerated:
# every executable field of the corresponding inventory model is projected.
#   canonical model name -> (public primary handle, flavor, key kind)
# flavor: "existing" = members are emitted into the handwritten partial struct;
#         "new"      = this module emits the complete readonly primary struct.
# key kind: "type" (type-name hash), "subject" (stable subject handle), or
#           "cell" (packed MapCell cell target).
_PRIMARY_HANDLE_POLICY: dict[str, tuple[str, str, str]] = {
    "Techno": ("Techno", "existing", "subject"),
    "ObjectType": ("ObjectType", "existing", "type"),
    "WeaponType": ("Weapon", "new", "type"),
    "WarheadType": ("Warhead", "new", "type"),
    "ArtEntry": ("Art", "new", "type"),
    "Projectile": ("Projectile", "new", "subject"),
    "Anim": ("Anim", "new", "subject"),
    # Tolerate the extracted Rust struct name if the inventory overlay selects it.
    "AnimObject": ("Anim", "new", "subject"),
    "MapCell": ("MapCell", "existing", "cell"),
}
_EXPECTED_PUBLIC_HANDLES = ("Techno", "House", "ObjectType", "Weapon", "Warhead", "Art", "Projectile", "Anim", "MapCell")

# Handwritten members of existing primary handles (docs/TypedApi.cs). Generated
# members found in the emitted DomainOperations.g.cs are added by parsing.
_HANDWRITTEN_PRIMARY_MEMBERS: dict[str, frozenset[str]] = {
    "Techno": frozenset({
        "Subject", "Context", "IsBound", "IsBoundTo", "PackedReference",
        "TryGetPassenger", "GetPassengers", "Ext", "TypeExt", "TryReadTypeText",
        "Equals", "GetHashCode", "ToString", "GetType",
        "LegacySetHealth", "LegacySetHealthPercent", "LegacySetTechnoOwner",
        "LegacySetTechnoMission", "LegacySetRank", "LegacySetAmmo",
        "ReadBindings", "RequirePresent", "ReadRejected", "Get", "Set",
    }),
    "House": frozenset({
        "Index", "Context", "IsBound", "IsBoundTo", "PackedReference",
        "Equals", "GetHashCode", "ToString", "GetType",
        "FromPackedReference", "LegacySetOwner",
    }),
    "ObjectType": frozenset({
        "Index", "Equals", "GetHashCode", "ToString", "GetType", "FromIndex",
    }),
    "MapCell": frozenset({
        "X", "Y", "At", "PackedReference", "FromReference",
        "Equals", "GetHashCode", "ToString", "GetType",
    }),
}

# Members emitted on every new primary handle by this module itself. A model
# field colliding with one of these is skipped (reported), never allowed to
# clobber identity/factory/object members.
_NEW_HANDLE_RESERVED_MEMBERS: dict[str, frozenset[str]] = {
    "type": frozenset({
        "TypeNameHash", "FromTypeNameHash", "ReadPrimaryState",
        "Equals", "GetHashCode", "ToString", "GetType", "MemberwiseClone", "Finalize",
    }),
    "subject": frozenset({
        "Subject", "FromSubject", "ReadPrimaryState",
        "Equals", "GetHashCode", "ToString", "GetType", "MemberwiseClone", "Finalize",
    }),
}

# Public property scalar types supported without inventing a new public enum,
# record or conversion. Unknown/extracted enum types are skipped and reported.
_PUBLIC_SCALAR_TYPES = frozenset({
    "bool", "byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong",
    "float", "double",
})
_IDENTIFIER_RE = re.compile(r"^[A-Za-z_][A-Za-z0-9_]*$")
_CS_KEYWORDS = frozenset({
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
})

_RUNTIME_READER_RE = re.compile(
    r"internal\s+static\s+([A-Za-z_][A-Za-z0-9_]*)\[\]\s+"
    r"(Read[A-Za-z0-9_]*Inventory)\s*\(\s*ReadOnlySpan<ulong>\s+"
    r"[A-Za-z_][A-Za-z0-9_]*\s*\)"
)
_STRUCT_BLOCK_RE = re.compile(
    r"public\s+readonly\s+partial\s+struct\s+([A-Za-z_][A-Za-z0-9_]*)[^{]*\{(.*?)\n\}",
    re.DOTALL,
)
_PUBLIC_MEMBER_RE = re.compile(
    r"^\s*public\s+(?:(?:static|override|virtual|readonly|sealed|async|unsafe|new)\s+)*"
    r"(?:[A-Za-z_][A-Za-z0-9_\.<>\[\],\?]*\s+)+"
    r"([A-Za-z_][A-Za-z0-9_]*)\s*(?:\(|\{|=>|$)"
)


class PrimaryHandlesGeneratorError(Exception):
    """Raised when the generated inventory model/runtime inputs are malformed."""


def _require(condition: bool, message: str) -> None:
    if not condition:
        raise PrimaryHandlesGeneratorError(message)


def _xml(text: Any) -> str:
    return (
        str(text)
        .replace("&", "&amp;")
        .replace("<", "&lt;")
        .replace(">", "&gt;")
    )


def _cs_string(text: str) -> str:
    return '"' + text.replace("\\", "\\\\").replace('"', '\\"') + '"'


def _header(source: str) -> str:
    return (
        "// <auto-generated> DO NOT EDIT. Source: " + source
        + f"; regenerate with {GENERATOR_RELPATH}. </auto-generated>"
    )


def _md_header(source: str) -> str:
    return (
        "<!-- <auto-generated> DO NOT EDIT. Source: " + source
        + f"; regenerate with {GENERATOR_RELPATH}. </auto-generated> -->"
    )


def _source_description(model: dict[str, Any], batch_rel: str) -> str:
    inv = model.get("inventory") if isinstance(model.get("inventory"), dict) else {}
    ov = model.get("overlay") if isinstance(model.get("overlay"), dict) else {}
    inventory_digest = str(inv.get("digest", ""))
    overlay_digest = str(ov.get("digest", ""))
    provenance = "specs/readmodel/inventory-model.v1.json"
    if inventory_digest or overlay_digest:
        provenance += f"@{(inventory_digest or '?')[:16]}+{(overlay_digest or '?')[:16]}"
    return f"{provenance} + {batch_rel}"


def _parse_runtime_methods(batch_text: str) -> dict[str, str]:
    """Maps generated inventory record type -> internal Read*Inventory method."""
    methods: dict[str, str] = {}
    for record_type, method_name in _RUNTIME_READER_RE.findall(batch_text):
        methods.setdefault(record_type, method_name)
    return methods


def _domain_operation_members(existing_outputs: dict[str, str] | None) -> dict[str, set[str]]:
    """Collects public member names already emitted on partial handles."""
    members: dict[str, set[str]] = defaultdict(set)
    if not existing_outputs:
        return members
    text = existing_outputs.get(
        "extensions/src/Oreo.Extensions.Sdk/Generated/Operations/DomainOperations.g.cs"
    )
    if text is None:
        for rel, content in existing_outputs.items():
            if rel.endswith("/Operations/DomainOperations.g.cs"):
                text = content
                break
    if not text:
        return members
    for match in _STRUCT_BLOCK_RE.finditer(text):
        handle = match.group(1)
        for line in match.group(2).splitlines():
            if not line.lstrip().startswith("public "):
                continue
            if " operator " in line:
                continue
            member = _PUBLIC_MEMBER_RE.match(line)
            if member:
                members[handle].add(member.group(1))
    return members


def _existing_members(existing_outputs: dict[str, str] | None) -> dict[str, set[str]]:
    members: dict[str, set[str]] = defaultdict(set)
    for handle, names in _HANDWRITTEN_PRIMARY_MEMBERS.items():
        members[handle].update(names)
    for handle, names in _domain_operation_members(existing_outputs).items():
        members[handle].update(names)
    return members


def _select_fields(
    model: dict[str, Any],
    handle: str,
    flavor: str,
    key_kind: str,
    existing: set[str],
) -> tuple[list[dict[str, Any]], list[dict[str, Any]]]:
    selected: list[dict[str, Any]] = []
    skipped: list[dict[str, Any]] = []
    seen_names: set[str] = set()
    reserved = set(existing)
    if flavor == "new":
        reserved.update(_NEW_HANDLE_RESERVED_MEMBERS.get(key_kind, frozenset()))
    for field in model.get("fields", []):
        source_member = str(field.get("name") or field.get("source_member") or "")
        if not field.get("executable"):
            # Structural/unbound inventory-model fields are plumbing diagnostics
            # only: never emitted as public fake APIs.
            continue
        name = str(field.get("cs_name") or "")
        status = str(field.get("status_cs_name") or "")
        cs_type = str(field.get("cs_type") or "")

        def skip(reason: str) -> None:
            skipped.append({
                "model": model.get("canonical"),
                "handle": handle,
                "member": source_member or name or "?",
                "cs_name": name,
                "reason": reason,
            })

        if not _IDENTIFIER_RE.match(name) or name in _CS_KEYWORDS:
            skip("invalid-public-property-name")
            continue
        if name in seen_names:
            skip("duplicate-public-property-name")
            continue
        if name in reserved:
            skip("existing-or-reserved-public-member")
            continue
        if cs_type not in _PUBLIC_SCALAR_TYPES:
            skip(f"unsupported-public-field-type:{cs_type or 'missing'}")
            continue
        if not status or not _IDENTIFIER_RE.match(status) or status in _CS_KEYWORDS:
            skip("missing-or-invalid-companion-status")
            continue
        seen_names.add(name)
        selected.append({
            "member": source_member or name,
            "cs_name": name,
            "cs_type": cs_type,
            "status_cs_name": status,
            "presence_only": bool(field.get("presence_only")),
            "binding": field.get("binding"),
            "family": field.get("family"),
            "conversion": field.get("conversion"),
            "route": field.get("route"),
        })
    return selected, skipped


def analyze_primary_handles(
    inventory_model_json: str,
    inventory_batch_cs: str,
    existing_outputs: dict[str, str] | None = None,
) -> dict[str, Any]:
    """Analyzes generated inventory facts and returns the projection plan."""
    try:
        model = json.loads(inventory_model_json)
    except json.JSONDecodeError as exc:
        raise PrimaryHandlesGeneratorError(f"invalid inventory-model JSON: {exc}") from exc
    _require(isinstance(model, dict) and isinstance(model.get("models"), list),
             "inventory-model JSON has no models array")
    runtime_methods = _parse_runtime_methods(inventory_batch_cs or "")
    existing = _existing_members(existing_outputs)
    handles: list[dict[str, Any]] = []
    deferred: list[dict[str, Any]] = []
    handled_public: set[str] = set()
    model_reports: list[dict[str, Any]] = []

    for entry in model["models"]:
        _require(isinstance(entry, dict) and isinstance(entry.get("canonical"), str),
                 "inventory-model model entry without canonical name")
        canonical = entry["canonical"]
        target = str(entry.get("target") or "")
        fields = entry.get("fields") if isinstance(entry.get("fields"), list) else []
        executable_count = sum(1 for f in fields if f.get("executable"))
        deferred_count = len(fields) - executable_count
        policy = _PRIMARY_HANDLE_POLICY.get(canonical)
        base_report: dict[str, Any] = {
            "model": canonical,
            "handle": None,
            "fields_total": len(fields),
            "fields_executable": executable_count,
            "fields_deferred_structural": deferred_count,
            "fields_selected": 0,
        }
        if policy is None:
            deferred.append({
                "model": canonical, "handle": None,
                "reason": "no-reviewed-primary-handle-policy",
            })
            model_reports.append({**base_report, "status": "deferred",
                                  "reason": "no-reviewed-primary-handle-policy"})
            continue
        public, flavor, key_kind = policy
        base_report["handle"] = public
        if public in handled_public:
            deferred.append({
                "model": canonical, "handle": public,
                "reason": "duplicate-primary-handle-model",
            })
            model_reports.append({**base_report, "status": "deferred",
                                  "reason": "duplicate-primary-handle-model"})
            continue
        if target != key_kind:
            reason = f"model-target-{target or 'missing'}-does-not-match-{key_kind}"
            deferred.append({"model": canonical, "handle": public, "reason": reason})
            model_reports.append({**base_report, "status": "deferred", "reason": reason})
            continue
        if executable_count == 0:
            reason = "no-executable-inventory-fields"
            deferred.append({"model": canonical, "handle": public, "reason": reason})
            model_reports.append({**base_report, "status": "deferred", "reason": reason})
            continue
        record = str(entry.get("record") or f"{canonical}InventoryRecord")
        method = runtime_methods.get(record)
        if method is None:
            reason = f"no-internal-runtime-reader-for-{record}"
            deferred.append({"model": canonical, "handle": public, "reason": reason})
            model_reports.append({**base_report, "status": "deferred", "reason": reason})
            continue
        selected, skipped = _select_fields(entry, public, flavor, key_kind, existing.get(public, set()))
        if not selected:
            reason = "no-projectable-executable-fields"
            deferred.append({"model": canonical, "handle": public, "reason": reason,
                             "skipped_fields": skipped})
            model_reports.append({**base_report, "status": "deferred", "reason": reason,
                                  "skipped_fields": skipped})
            continue
        handled_public.add(public)
        handles.append({
            "model": canonical,
            "handle": public,
            "flavor": flavor,
            "key_kind": key_kind,
            "root": str(entry.get("root") or ""),
            "target": target,
            "record": record,
            "runtime_method": method,
            "fields": selected,
            "skipped_fields": skipped,
            "fields_total": len(fields),
            "fields_executable": executable_count,
            "fields_deferred_structural": deferred_count,
        })
        model_reports.append({**base_report, "status": "projected",
                              "record": record, "runtime_method": method,
                              "fields_selected": len(selected),
                              "skipped_fields": skipped})

    projected = {h["handle"] for h in handles}
    deferred_handles = [
        {"handle": name, "reason": "no-executable-inventory-model-route-projected"}
        for name in _EXPECTED_PUBLIC_HANDLES
        if name not in projected and name != "House"
    ]
    return {
        "handles": handles,
        "deferred": deferred,
        "deferred_handles": deferred_handles,
        "models": model_reports,
        "runtime_readers": runtime_methods,
        "inventory": model.get("inventory", {}),
        "overlay": model.get("overlay", {}),
    }


def _property_doc(field: dict[str, Any], handle: str, model_root: str) -> list[str]:
    presence = " (presence-only boolean field)" if field.get("presence_only") else ""
    lines = [
        f"    /// <summary>Generated live read-only property projected from inventory-model field <c>{_xml(field['member'])}</c> "
        f"of <c>{_xml(model_root)}</c>{presence} (RFC 0002 R29/G15 primary-handle projection). "
        "The value is read live through the internal inventory batch runtime at the access point and is never cached.</summary>",
    ]
    return lines


def _emit_property(field: dict[str, Any], handle: str, state_expr: str, model_root: str) -> list[str]:
    name = field["cs_name"]
    ctype = field["cs_type"]
    status = field["status_cs_name"]
    operation = f"{handle}.{name}"
    lines = _property_doc(field, handle, model_root)
    lines += [
        f"    public {ctype} {name}",
        "    {",
        "        get",
        "        {",
        f"            {state_expr}",
        f"            PrimaryHandleReads.RequirePresent(state.Status, {_cs_string(operation)});",
        f"            PrimaryHandleReads.RequirePresent(state.{status}, {_cs_string(operation)});",
        f"            return state.{name};",
        "        }",
        "    }",
        "",
    ]
    return lines


def _emit_new_handle(handle: dict[str, Any], source: str) -> str:
    name = handle["handle"]
    model = handle["model"]
    record = handle["record"]
    runtime_method = handle["runtime_method"]
    key_kind = handle["key_kind"]
    root = handle["root"]
    state_expr = f"InventoryRecords.{record} state = ReadPrimaryState();"
    is_type = key_kind == "type"
    key_field = "_typeNameHash" if is_type else "_subject"
    key_prop = "TypeNameHash" if is_type else "Subject"
    factory = "FromTypeNameHash" if is_type else "FromSubject"
    key_doc = "type-name hash" if is_type else "subject handle"
    key_param = "typeNameHash" if is_type else "subject"
    iface = f"IEquatable<{name}>"
    lines = [
        _header(source),
        "#nullable enable",
        "",
        "using System;",
        "using InventoryRuntime = global::Oreo.Extensions.Bindings.Generated.Inventory.InventoryBatchRuntime;",
        "using InventoryRecords = global::Oreo.Extensions.Bindings.Inventory;",
        "",
        "namespace Oreo.Extensions;",
        "",
        f"/// <summary>Generated mod-facing primary handle for the <c>{_xml(model)}</c> inventory model (RFC 0002 R29/G15 inventory projection). "
        f"It wraps one {key_doc} and exposes only executable live read-only properties from the internal inventory runtime; "
        "no host, port, proxy or Bindings type appears in the public surface.</summary>",
        f"public readonly partial struct {name} : {iface}",
        "{",
        f"    private readonly ulong {key_field};",
        "",
        f"    /// <summary>Creates a live <see cref=\"{name}\"/> primary handle from a non-zero {key_doc}.</summary>",
        f"    /// <exception cref=\"ArgumentOutOfRangeException\">Thrown when <paramref name=\"{key_param}\"/> is zero.</exception>",
        f"    public static {name} {factory}(ulong {key_param})",
        "    {",
        f"        if ({key_param} == 0UL)",
        f"            throw new ArgumentOutOfRangeException(nameof({key_param}), {_cs_string('A zero ' + key_doc + ' is not a valid ' + name + ' handle.')});",
        f"        return new {name}({key_param});",
        "    }",
        "",
        f"    private {name}(ulong {key_param}) => {key_field} = {key_param};",
        "",
        f"    /// <summary>The {key_doc} identifying this primary handle. It does not change.</summary>",
        f"    public ulong {key_prop} => {key_field};",
        "",
    ]
    for field in handle["fields"]:
        lines += _emit_property(field, name, state_expr, root)
    lines += [
        f"    private InventoryRecords.{record} ReadPrimaryState()",
        "    {",
        f"        if ({key_field} == 0UL)",
        f"            throw new InvalidOperationException({_cs_string(name + ' handle is unbound (the default value has no ' + key_doc + '); create a handle with ' + name + '.' + factory + '(...).')});",
        f"        return InventoryRuntime.{runtime_method}([{key_field}])[0];",
        "    }",
        "",
        f"    /// <inheritdoc />",
        f"    public bool Equals({name} other) => {key_field} == other.{key_field};",
        f"    public override bool Equals(object? obj) => obj is {name} other && Equals(other);",
        f"    public override int GetHashCode() => {key_field}.GetHashCode();",
        f"    public static bool operator ==({name} left, {name} right) => left.Equals(right);",
        f"    public static bool operator !=({name} left, {name} right) => !left.Equals(right);",
        f"    public override string ToString() => $\"{name}(0x{{{key_field}:X16}})\";",
        "}",
        "",
    ]
    return "\n".join(lines)


def _emit_existing_handle(handle: dict[str, Any], source: str) -> str:
    name = handle["handle"]
    record = handle["record"]
    runtime_method = handle["runtime_method"]
    key_kind = handle["key_kind"]
    root = handle["root"]
    lines = [
        _header(source),
        "#nullable enable",
        "",
        "using System;",
        "using InventoryRuntime = global::Oreo.Extensions.Bindings.Generated.Inventory.InventoryBatchRuntime;",
        "using InventoryRecords = global::Oreo.Extensions.Bindings.Inventory;",
        "",
        "namespace Oreo.Extensions;",
        "",
        f"/// <summary>Generated mod-facing primary-handle members for <see cref=\"global::Oreo.Extensions.{name}\"/> "
        f"(RFC 0002 R29/G15 inventory projection). Only executable inventory fields not already exposed by the existing primary surface are emitted.</summary>",
        f"public readonly partial struct {name}",
        "{",
    ]
    if key_kind == "type":
        lines += [
            "    /// <summary>Creates a live <see cref=\"ObjectType\"/> primary handle from a resolved object-type name hash.</summary>",
            "    /// <exception cref=\"ArgumentOutOfRangeException\">Thrown when <paramref name=\"typeNameHash\"/> is zero.</exception>",
            "    public static ObjectType FromTypeNameHash(ulong typeNameHash)",
            "    {",
            "        if (typeNameHash == 0UL)",
            "            throw new ArgumentOutOfRangeException(nameof(typeNameHash), \"A zero type-name hash is not a valid ObjectType handle.\");",
            "        return new ObjectType(typeNameHash);",
            "    }",
            "",
            "    private ObjectType(ulong typeNameHash) => _typeNameHash = typeNameHash;",
            "",
            "    /// <summary>The resolved object-type name hash identifying this handle; zero for a rule-table index handle created with <see cref=\"FromIndex\"/>.</summary>",
            "    public ulong TypeNameHash => _typeNameHash;",
            "",
            f"    private InventoryRecords.{record} ReadPrimaryState()",
            "    {",
            "        if (_typeNameHash == 0UL)",
            "            throw new InvalidOperationException(\"ObjectType handle has no resolved type-name hash (the default value or a FromIndex handle has no live inventory identity); create a hash-bound handle with ObjectType.FromTypeNameHash(...).\");",
            f"        return InventoryRuntime.{runtime_method}([_typeNameHash])[0];",
            "    }",
            "",
        ]
        state_expr = f"InventoryRecords.{record} state = ReadPrimaryState();"
    elif key_kind == "cell":
        lines += [
            "    private ulong PrimaryCellKey => (((ulong)(uint)X) << 32) | (uint)Y;",
            "",
            f"    private InventoryRecords.{record} ReadPrimaryState() => InventoryRuntime.{runtime_method}([PrimaryCellKey])[0];",
            "",
        ]
        state_expr = f"InventoryRecords.{record} state = ReadPrimaryState();"
    else:  # existing subject handle (Techno)
        lines += [
            f"    private InventoryRecords.{record} ReadPrimaryState()",
            "    {",
            "        _ = Context;",
            f"        return InventoryRuntime.{runtime_method}([Subject])[0];",
            "    }",
            "",
        ]
        state_expr = f"InventoryRecords.{record} state = ReadPrimaryState();"
    for field in handle["fields"]:
        lines += _emit_property(field, name, state_expr, root)
    lines += ["}", ""]
    return "\n".join(lines)


def _emit_runtime_helper(source: str) -> str:
    lines = [
        _header(source),
        "#nullable enable",
        "",
        "using System;",
        "",
        "namespace Oreo.Extensions;",
        "",
        "/// <summary>Internal frozen read-rejection guard for generated primary-handle inventory projections "
        "(RFC 0002 R29/G15; generator plumbing, not public API).</summary>",
        "internal static class PrimaryHandleReads",
        "{",
        "    /// <summary>Throws the frozen legacy read-rejection exception when a record or companion field status is not Present.</summary>",
        "    internal static void RequirePresent(global::Oreo.Extensions.Bindings.ReadStatus status, string operation)",
        "    {",
        "        if (status != global::Oreo.Extensions.Bindings.ReadStatus.Present)",
        "            throw new InvalidOperationException(",
        "                $\"{operation} failed: the host rejected the read (subject unavailable or property unsupported).\");",
        "    }",
        "}",
        "",
    ]
    return "\n".join(lines)


def _emit_coverage(report: dict[str, Any], source: str) -> str:
    handles = report["handles"]
    field_count = sum(len(h["fields"]) for h in handles)
    executable_count = sum(h["fields_executable"] for h in handles)
    deferred_structural = sum(h["fields_deferred_structural"] for h in handles)
    skipped = [s for h in handles for s in h.get("skipped_fields", [])]
    lines = [
        _md_header(source),
        "",
        "# Generated primary-handle inventory projection coverage (RFC 0002 R29/G15)",
        "",
        "Generated from `specs/readmodel/inventory-model.v1.json` and the generated internal `InventoryBatch.g.cs` runtime; "
        "do not edit by hand.",
        "",
        "## Public surface summary",
        "",
        f"- Projected public primary handles: **{len(handles)}** ({', '.join('`' + h['handle'] + '`' for h in handles) or 'none'})",
        f"- Projected executable public properties: **{field_count}** of **{executable_count}** executable inventory fields across projected models",
        f"- Unbound structural inventory fields on projected models (never emitted as public API): **{deferred_structural}**",
        f"- Executable fields skipped for public projection (collision/unsupported type): **{len(skipped)}**",
        f"- Internal runtime readers discovered in `InventoryBatch.g.cs`: **{len(report['runtime_readers'])}**",
        "",
        "Only fields marked `executable: true` in the inventory model are projected. Each generated getter calls the single "
        "internal `InventoryBatchRuntime.Read*Inventory` reader and throws the frozen read-rejection `InvalidOperationException` "
        "when the host/status is not `Present` or the handle is unbound. No host/port/proxy argument is accepted and no internal "
        "Bindings/Inventory type appears in a public signature; consumers need only `using Oreo.Extensions;`.",
        "",
        "## Projected primary handles",
        "",
        "| Public handle | Kind | Factory / construction | Inventory model | Internal runtime reader | Public properties |",
        "| --- | --- | --- | --- | --- | --- |",
    ]
    for h in handles:
        if h["key_kind"] == "type":
            factory = f"`{h['handle']}.FromTypeNameHash(ulong)`"
        elif h["key_kind"] == "subject":
            factory = "existing `Techno` handle" if h["flavor"] == "existing" else f"`{h['handle']}.FromSubject(ulong)`"
        else:
            factory = "existing `MapCell.At(x, y)`"
        props = ", ".join(f"`{f['cs_type']} {f['cs_name']}`" for f in h["fields"])
        kind = f"{h['flavor']} / {h['key_kind']}"
        lines.append(
            f"| `{h['handle']}` | {kind} | {factory} | `{h['model']}` (`{h['root']}`) | "
            f"`{h['runtime_method']}` | {len(h['fields'])}: {props} |"
        )
    lines += [
        "",
        "## Deferred models and handles",
        "",
        "No public property is generated for a model/field without an executable internal inventory route. "
        "Deferred items below are reported honestly and expose no fake public API.",
        "",
    ]
    for dh in report["deferred_handles"]:
        lines.append(f"- Deferred handle `{dh['handle']}`: {dh['reason']}.")
    for item in report["deferred"]:
        handle = f" (`{item['handle']}`)" if item.get("handle") else ""
        lines.append(f"- Deferred model `{item['model']}`{handle}: {item['reason']}.")
    lines.append("")
    if skipped:
        lines += [
            "### Skipped executable fields",
            "",
            "| Model | Handle | Field | Reason |",
            "| --- | --- | --- | --- |",
        ]
        for s in skipped:
            lines.append(f"| `{s['model']}` | `{s['handle']}` | `{s['member']}` | {s['reason']} |")
        lines.append("")
    lines += [
        "## Per-model inventory accounting",
        "",
        "| Inventory model | Handle | Total fields | Executable fields | Structural/deferred fields | Selected public props | Status |",
        "| --- | --- | --- | --- | --- | --- | --- |",
    ]
    for m in report["models"]:
        lines.append(
            f"| `{m['model']}` | {('`' + m['handle'] + '`') if m.get('handle') else '-'} | {m['fields_total']} | "
            f"{m['fields_executable']} | {m['fields_deferred_structural']} | {m['fields_selected']} | "
            f"{m['status']}{(' (' + m['reason'] + ')') if m.get('reason') else ''} |"
        )
    lines.append("")
    return "\n".join(lines)


def render_primary_handles(
    inventory_model_json: str,
    inventory_batch_cs: str,
    *,
    existing_outputs: dict[str, str] | None = None,
    sdk_generated_reldir: str = PRIMARY_HANDLES_GENERATED_RELDIR,
    batch_rel: str = "extensions/src/Oreo.Extensions.Bindings/Generated/Inventory/InventoryBatch.g.cs",
) -> dict[str, str]:
    """Renders generated SDK primary-handle files and the coverage markdown."""
    report = analyze_primary_handles(inventory_model_json, inventory_batch_cs, existing_outputs)
    source = _source_description(
        {"inventory": report.get("inventory", {}), "overlay": report.get("overlay", {})},
        batch_rel,
    )
    outputs: dict[str, str] = {}
    if report["handles"]:
        outputs[f"{sdk_generated_reldir}/PrimaryHandleRuntime.g.cs"] = _emit_runtime_helper(source)
    for handle in report["handles"]:
        if handle["flavor"] == "new":
            content = _emit_new_handle(handle, source)
        else:
            content = _emit_existing_handle(handle, source)
        outputs[f"{sdk_generated_reldir}/{handle['handle']}.g.cs"] = content
    outputs[PRIMARY_HANDLES_COVERAGE_RELPATH] = _emit_coverage(report, source)
    return outputs


def summarize_outputs(outputs: dict[str, str]) -> dict[str, Any]:
    """Small helper for the generator CLI/tests: counts generated primary-handle files."""
    handler_files = [
        rel for rel in outputs
        if rel.startswith(PRIMARY_HANDLES_GENERATED_RELDIR + "/") and rel.endswith(".g.cs")
    ]
    return {
        "files": len(handler_files),
        "public_handles": len([rel for rel in handler_files if not rel.endswith("PrimaryHandleRuntime.g.cs")]),
    }

#!/usr/bin/env python3
"""Full-surface C# generator for ``specs/readmodel/full-surface.v1.json``.

Reads the Rust generic-accessor spec (stable FNV-1a32 accessor ids, resolver
root, wire scalar, parameter encoding) plus the extracted inventory and emits:

* ``extensions/src/Oreo.Extensions.Sdk/Generated/FullSurface/**``: public
  ``Oreo.Extensions.*`` handles/members and source-verified fieldless enums;
* ``extensions/src/Oreo.Extensions.Bindings/Generated/FullSurface/**``: the
  internal single-slot ``ReadSourceFamily.Custom`` batch helper;
* ``docs/generated/full-surface-coverage.md``: the deterministic mapping of
  every implemented accessor to its public member (or its existing primary
  handle member / deferral reason).

Only the current ``state == "implemented"`` scalar accessors are emitted.
Deferred rows are never fabricated as fake zeros.  Output is a pure function
of the spec, the inventory, the existing generated outputs and the checked-in
Rust enum declarations (for fieldless discriminants).
"""
from __future__ import annotations

import collections
import hashlib
import json
import re
from pathlib import Path
from typing import Any

ROOT = Path(__file__).resolve().parents[2]
SPEC_RELPATH = "specs/readmodel/full-surface.v1.json"
INVENTORY_RELPATH = "specs/readmodel/inventory.full.v1.json"
SPEC_SCHEMA = "oreo.readmodel.full-surface.v1"
INVENTORY_SCHEMA = "oreo.readmodel.inventory.v1"

SDK_GENERATED_RELDIR = "extensions/src/Oreo.Extensions.Sdk/Generated"
BINDINGS_GENERATED_RELDIR = "extensions/src/Oreo.Extensions.Bindings/Generated"
FULL_SURFACE_SDK_RELDIR = f"{SDK_GENERATED_RELDIR}/FullSurface"
FULL_SURFACE_BINDINGS_RELDIR = f"{BINDINGS_GENERATED_RELDIR}/FullSurface"
COVERAGE_RELPATH = "docs/generated/full-surface-coverage.md"
GENERATOR_RELPATH = "tools/readmodel_gen/readmodel_gen.py"

# ---------------------------------------------------------------------------
# Root owners -> public handles.  Only owners listed here resolve to a live
# target; every other owner stays deferred by the Rust spec (never emitted).
# ---------------------------------------------------------------------------
ROOT_OWNERS: dict[str, dict[str, str]] = {
    "GameEntity": {"handle": "Techno", "target": "subject", "flavor": "existing", "resolver": "subject"},
    "HouseState": {"handle": "House", "target": "house", "flavor": "existing", "resolver": "house"},
    "Projectile": {"handle": "Projectile", "target": "subject", "flavor": "existing", "resolver": "subject"},
    "AnimObject": {"handle": "Anim", "target": "subject", "flavor": "existing", "resolver": "subject"},
    "ObjectType": {"handle": "ObjectType", "target": "type_hash", "flavor": "existing", "resolver": "type_hash"},
    "WeaponType": {"handle": "Weapon", "target": "type_hash", "flavor": "existing", "resolver": "type_hash"},
    "WarheadType": {"handle": "Warhead", "target": "type_hash", "flavor": "existing", "resolver": "type_hash"},
    "ArtEntry": {"handle": "Art", "target": "type_hash", "flavor": "existing", "resolver": "type_hash"},
    "ArtRegistry": {"handle": "ArtRegistry", "target": "ambient", "flavor": "ambient", "resolver": "art_registry"},
    "ResolvedTerrainCell": {"handle": "MapCell", "target": "cell", "flavor": "existing", "resolver": "cell"},
    "ResolvedTerrainGrid": {"handle": "TerrainGrid", "target": "ambient", "flavor": "ambient", "resolver": "grid"},
    "RuleSet": {"handle": "Rules", "target": "ambient", "flavor": "ambient", "resolver": "ruleset"},
    "Simulation": {"handle": "World", "target": "ambient", "flavor": "ambient", "resolver": "simulation"},
}

_HANDLE_ORDER = (
    "Techno", "House", "ObjectType", "Weapon", "Warhead", "Art", "Projectile", "Anim",
    "MapCell", "TerrainGrid", "Rules", "World", "ArtRegistry",
)

# Public type names already owned by handwritten or generated SDK/Bindings
# code in namespace Oreo.Extensions.  A generated enum never reuses one of
# these names; colliding inventory enums receive a deterministic module
# prefix instead (see _plan_enum_names).
_RESERVED_PUBLIC_TYPE_NAMES = frozenset({
    # Handwritten SDK types (extensions/src/Oreo.Extensions.Sdk/*.cs).
    "AnimType", "ObjectType", "MapCell", "TypeReference", "House", "HouseCollection",
    "Techno", "VariablesFacade", "OreoFeatureIniStatus", "OreoTypeTextStatus",
    "ExtensionContext", "OreoObjectExtension", "OreoTypeExtension", "OreoExtension",
    "OreoObjectExtensionAttribute", "OreoTypeExtensionAttribute", "OreoExtensionAttribute",
    "SaveFieldAttribute", "ObjectCategory", "UiNodeKind", "UiProp", "UiSubmitOp",
    "UiBridge", "UiBridgeProtocol", "OreoRawEncoding", "NativeHost", "ReadBindings",
    "Runtime", "SdkInfo", "IOreoObjectExtension", "IOreoTypeExtension",
    # Generated public Bindings types in namespace Oreo.Extensions.
    "MissionType", "VeterancyRank", "ModifierStat", "ModifierOp",
    # Other names shared with the Bindings assembly surface.
    "CellRef", "TargetKind",
    # Handles emitted by this generator.
    "TerrainGrid", "Rules", "World", "ArtRegistry",
    # Internal generated helper names (defensive; not public API).
    "FullSurfaceReads", "FullSurfaceBatchRuntime", "FullSurfaceValue",
    "FullSurfaceSlotKind", "FullSurfaceAccessors",
})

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

_SCALAR_CS_TYPES = frozenset({
    "bool", "byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong",
    "float", "double",
})

# Encoded (non-automatic) parameter Rust type -> C# public parameter type.
_PARAM_CS_TYPES = {
    "bool": "bool",
    "i8": "sbyte", "i16": "short", "i32": "int", "i64": "long", "isize": "long",
    "u8": "byte", "u16": "ushort", "u32": "uint", "u64": "ulong", "usize": "ulong",
    "f32": "float", "f64": "double",
    "&str": "string", "str": "string", "String": "string",
    "InternedId": "uint", "ArmorId": "ulong", "AnimId": "ulong",
    "NativeF32Bits": "uint", "NativeF64Bits": "ulong", "SimFixed": "int",
    "TypeHandle": "uint", "CountryIdx": "ushort", "SideIdx": "byte",
    "VoxelAnimTypeId": "uint", "ParticleTypeId": "uint", "ParticleSystemTypeId": "uint",
}

_OBJECT_MEMBERS = frozenset({
    "Equals", "GetHashCode", "ToString", "GetType", "MemberwiseClone", "Finalize",
})


class FullSurfaceGeneratorError(Exception):
    """Raised when the full-surface spec or inventory cannot be rendered."""


def _require(condition: bool, message: str) -> None:
    if not condition:
        raise FullSurfaceGeneratorError(message)


def _xml(text: Any) -> str:
    return (
        str(text).replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")
        .replace('"', "&quot;")
    )


def _header(source: str) -> str:
    return (
        f"// <auto-generated> DO NOT EDIT. Source: {source}; "
        f"regenerate with {GENERATOR_RELPATH}. </auto-generated>"
    )


def _short_digest(text: str) -> str:
    return hashlib.sha256(text.encode("utf-8")).hexdigest()[:16]


def _pascal(name: str) -> str:
    parts = [p for p in re.split(r"[^A-Za-z0-9]+", name) if p]
    return "".join(part[:1].upper() + part[1:] for part in parts) or "Value"


def _cs_ident(name: str, fallback: str) -> str:
    ident = name if re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", name or "") else fallback
    if ident in _CS_KEYWORDS:
        return "@" + ident
    return ident


def _public_member_name(handle: str, rust_name: str, accessor_id: int) -> str:
    name = _pascal(rust_name)
    if not re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", name):
        name = f"Accessor_{accessor_id}"
    if name in _CS_KEYWORDS:
        name = "@" + name
    if name == handle:
        name = name + "Member"
    return name


def _safe_pascal(name: str) -> str:
    value = _pascal(name)
    if not re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", value):
        value = "Value" + re.sub(r"[^A-Za-z0-9_]", "", value)
    if not re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", value):
        value = "Value"
    return value


def _is_direct_owner(accessor: dict[str, Any]) -> bool:
    """Direct root accessors use the bare field/getter name; nested graph
    accessors are flattened onto the same root handle with their Rust owner
    type as a deterministic prefix (e.g. BridgeCellFactsDirection)."""
    return bool(accessor.get("root_owner")) and str(accessor.get("owner") or "") == str(accessor.get("root_owner"))


def _preferred_member_name(handle: str, accessor: dict[str, Any]) -> str:
    base = _safe_pascal(str(accessor.get("name") or ""))
    if _is_direct_owner(accessor):
        name = base
    else:
        prefix = _safe_pascal(str(accessor.get("owner_name") or ""))
        name = prefix + base
    if not re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", name):
        name = "Accessor_" + str(accessor.get("accessor_id"))
    if name in _CS_KEYWORDS:
        name = "@" + name
    if name == handle:
        name = name + "Member"
    return name


def _path_member_name(accessor: dict[str, Any]) -> str | None:
    """Fallback deterministic name from the public traversal path + leaf name."""
    components: list[str] = []
    for step in accessor.get("access_path") or []:
        if isinstance(step, dict) and step.get("name"):
            components.append(_safe_pascal(str(step["name"])))
    leaf = _safe_pascal(str(accessor.get("name") or ""))
    candidate = "".join(components) + leaf
    if not re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", candidate):
        return None
    return candidate


# ---------------------------------------------------------------------------
# Source-level fieldless enum verification (discriminants and source order)
# ---------------------------------------------------------------------------
def _mask_code(text: str) -> list[bool]:
    """True where ``text`` is code (comments, strings and char literals masked)."""
    n = len(text)
    mask = [True] * n
    i = 0
    while i < n:
        if text.startswith("//", i):
            j = text.find("\n", i)
            j = n if j < 0 else j
            for k in range(i, j):
                mask[k] = False
            i = j
        elif text.startswith("/*", i):
            depth = 1
            j = i + 2
            while j < n and depth:
                if text.startswith("/*", j):
                    depth += 1
                    j += 2
                elif text.startswith("*/", j):
                    depth -= 1
                    j += 2
                else:
                    j += 1
            for k in range(i, min(j, n)):
                mask[k] = False
            i = j
        elif text[i] == '"':
            j = i + 1
            while j < n:
                if text[j] == "\\":
                    j += 2
                elif text[j] == '"':
                    j += 1
                    break
                else:
                    j += 1
            for k in range(i, min(j, n)):
                mask[k] = False
            i = j
        elif text[i] == "'" and i + 1 < n and (
            (text[i + 1] == "\\" and i + 3 < n and text.find("'", i + 2) >= 0
             and text.find("'", i + 2) <= i + 10)
            or (i + 2 < n and text[i + 2] == "'")
        ):
            j = i + 1
            if text[j] == "\\":
                k = text.find("'", j + 1)
                j = (k + 1) if k >= 0 else j + 1
            else:
                j = i + 3
            for k in range(i, min(j, n)):
                mask[k] = False
            i = j
        else:
            i += 1
    return mask


def _split_top_level(text: str, sep: str) -> list[str]:
    mask = _mask_code(text)
    depth = 0
    parts: list[str] = []
    start = 0
    for i, ch in enumerate(text):
        if not mask[i]:
            continue
        if ch in "([{":
            depth += 1
        elif ch in ")]}":
            depth -= 1
        elif ch == sep and depth == 0:
            parts.append(text[start:i])
            start = i + 1
    parts.append(text[start:])
    return parts


def _extract_enum_body(src: str, name: str, span: Any = None) -> str | None:
    pattern = re.compile(r"\bpub\s+enum\s+" + re.escape(name) + r"\b")
    matches = list(pattern.finditer(src))
    if not matches:
        return None
    chosen = matches[0]
    if isinstance(span, (list, tuple)) and span and isinstance(span[0], int):
        line = span[0]
        for match in matches:
            if src.count("\n", 0, match.start()) + 1 == line:
                chosen = match
                break
    # Scan only the enum declaration itself (not the whole source file) while
    # skipping Rust comments/strings so braces in docs never confuse the match.
    n = len(src)

    def skip_trivia(pos: int) -> int:
        while pos < n:
            if src.startswith("//", pos):
                end = src.find("\n", pos)
                pos = n if end < 0 else end
            elif src.startswith("/*", pos):
                depth = 1
                pos += 2
                while pos < n and depth:
                    if src.startswith("/*", pos):
                        depth += 1
                        pos += 2
                    elif src.startswith("*/", pos):
                        depth -= 1
                        pos += 2
                    else:
                        pos += 1
            elif src[pos] == '"':
                pos += 1
                while pos < n:
                    if src[pos] == "\\":
                        pos += 2
                    elif src[pos] == '"':
                        pos += 1
                        break
                    else:
                        pos += 1
            elif src[pos] == "'" and pos + 1 < n and (
                (src[pos + 1] == "\\" and pos + 3 < n and src.find("'", pos + 2) >= 0
                 and src.find("'", pos + 2) <= pos + 10)
                or (pos + 2 < n and src[pos + 2] == "'")
            ):
                if src[pos + 1] == "\\":
                    end = src.find("'", pos + 2)
                    pos = (end + 1) if end >= 0 else pos + 1
                else:
                    pos += 3
            else:
                break
        return pos

    i = skip_trivia(chosen.end())
    while i < n:
        ch = src[i]
        if ch == ";" and (i == 0 or src[i - 1] != ":"):
            return None
        if ch == "{":
            break
        i = skip_trivia(i + 1)
    if i >= n:
        return None
    start, depth = i, 0
    while i < n:
        if src[i] == "{":
            depth += 1
        elif src[i] == "}":
            depth -= 1
            if depth == 0:
                return src[start + 1:i]
        i = skip_trivia(i + 1)
    return None


_INT_LITERAL_RE = re.compile(r"[+-]?(?:0[xX][0-9a-fA-F_]+|0[oO][0-7_]+|0[bB][01_]+|[0-9][0-9_]*)")


def _parse_int_literal(text: str) -> int | None:
    s = text.strip().replace("_", "")
    if not s or not _INT_LITERAL_RE.fullmatch(s):
        return None
    try:
        return int(s, 0)
    except ValueError:
        return None


def _parse_variant(segment: str) -> tuple[str, str | None, bool, bool] | None:
    """(name, explicit discriminant text, has_cfg, unit_only)."""
    s = segment.strip()
    has_cfg = False
    while s.startswith("#"):
        m = re.match(r"#!?\s*\[", s)
        if not m:
            break
        mask = _mask_code(s)
        start = m.end() - 1
        depth, i = 0, start
        while i < len(s):
            if mask[i]:
                if s[i] == "[":
                    depth += 1
                elif s[i] == "]":
                    depth -= 1
                    if depth == 0:
                        break
            i += 1
        attr = s[start + 1:i]
        if re.search(r"\bcfg\b", attr):
            has_cfg = True
        s = s[i + 1:].strip()
    mask = _mask_code(s)
    i = 0
    while i < len(s) and (not mask[i] or s[i].isspace()):
        i += 1
    if i >= len(s):
        return None
    m = re.match(r"(?:r#)?[A-Za-z_][A-Za-z0-9_]*", s[i:])
    if not m:
        return None
    name = m.group(0).removeprefix("r#")
    rest = ""
    for j in range(i + m.end(), len(s)):
        if mask[j] and not s[j].isspace():
            rest = s[j:]
            break
    if rest.startswith("(") or rest.startswith("{"):
        return (name, None, has_cfg, False)
    discriminant = None
    if rest.startswith("="):
        discriminant = rest[1:].strip()
    return (name, discriminant, has_cfg, True)


class EnumCatalog:
    """Safe fieldless public enums and resolver from spec semantic type ids."""

    def __init__(self, inventory: dict[str, Any], repo_root: Path) -> None:
        self.total = 0
        self.deferred_reasons: dict[str, int] = collections.Counter()
        self.deferred: list[dict[str, Any]] = []
        self.entries: list[dict[str, Any]] = []
        self.by_id: dict[str, dict[str, Any]] = {}
        self.by_public: dict[str, dict[str, Any]] = {}
        self._known_ids: set[str] = set()
        self._known_simple: dict[str, list[str]] = collections.defaultdict(list)
        self._safe_by_simple: dict[str, list[dict[str, Any]]] = collections.defaultdict(list)
        self._read_catalog(inventory, repo_root)

    def _defer(self, t: dict[str, Any], reason: str) -> None:
        self.deferred_reasons[reason] += 1
        self.deferred.append({"type_id": str(t.get("id", "")), "name": str(t.get("name", "")), "reason": reason})

    def _read_catalog(self, inventory: dict[str, Any], repo_root: Path) -> None:
        types = inventory.get("types") if isinstance(inventory, dict) else None
        _require(isinstance(types, list), "inventory has no types array for enum catalog")
        enum_types = [t for t in types if isinstance(t, dict) and t.get("kind") == "enum"]
        self.total = len(enum_types)
        # Public CI has no Oreo checkout: consume the checked-in source-verified
        # enum catalog when present so real generation is a pure function of
        # checked-in specs. Fixture/unit roots without it still parse their own
        # synthetic Rust sources below.
        enum_catalog_path = Path(repo_root) / "specs/readmodel/full-surface-enums.v1.json"
        if enum_catalog_path.is_file():
            for t in enum_types:
                tid = str(t.get("id", ""))
                if tid:
                    self._known_ids.add(tid)
                    self._known_simple[str(t.get("name", ""))].append(tid)
            enum_catalog = json.loads(enum_catalog_path.read_text(encoding="utf-8"))
            _require(enum_catalog.get("schema") == "oreo.readmodel.full-surface-enums.v1",
                     "unsupported full-surface enum catalog schema")
            self.entries = list(enum_catalog.get("entries", []))
            for entry in self.entries:
                entry["variants"] = [(str(name), int(value)) for name, value in entry.get("variants", [])]
            self.deferred = list(enum_catalog.get("deferred", []))
            self.deferred_reasons = collections.Counter(enum_catalog.get("deferred_reasons", {}))
            self.disambiguated = list(enum_catalog.get("disambiguated", []))
            for entry in self.entries:
                self.by_id[entry["type_id"]] = entry
                self.by_public[entry["public_name"]] = entry
                self._safe_by_simple[entry["rust_name"]].append(entry)
            self.entries.sort(key=lambda e: e["public_name"])
            return
        file_cache: dict[str, str | None] = {}
        raw: list[tuple[dict[str, Any], list[tuple[str, int]]]] = []
        for t in enum_types:
            tid = str(t.get("id", ""))
            if tid:
                self._known_ids.add(tid)
                self._known_simple[str(t.get("name", ""))].append(tid)
            if t.get("visibility", "public") != "public":
                self._defer(t, "type-not-public")
                continue
            if t.get("cfg") not in (None, ""):
                self._defer(t, "cfg-conditional-type")
                continue
            if str(t.get("generics") or "").strip():
                self._defer(t, "generic-enum")
                continue
            name = str(t.get("name") or "")
            if not re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", name):
                self._defer(t, "invalid-enum-name")
                continue
            rel = str(t.get("file") or "")
            if rel not in file_cache:
                try:
                    file_cache[rel] = (Path(repo_root) / rel).read_text(encoding="utf-8", errors="replace")
                except OSError:
                    file_cache[rel] = None
            src = file_cache[rel]
            if src is None:
                self._defer(t, "enum-source-unavailable")
                continue
            body = _extract_enum_body(src, name, t.get("span"))
            if body is None:
                self._defer(t, "enum-source-unavailable")
                continue
            variants: list[tuple[str, int]] = []
            next_value = 0
            reason: str | None = None
            seen: set[str] = set()
            for segment in _split_top_level(body, ","):
                parsed = _parse_variant(segment)
                if parsed is None:
                    continue
                vname, expr, has_cfg, unit = parsed
                if not unit:
                    reason = "data-carrying-enum"
                    break
                if has_cfg:
                    reason = "cfg-conditional-variant"
                    break
                if vname in seen or not re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", vname):
                    reason = "unsupported-variant-name"
                    break
                if vname in _CS_KEYWORDS:
                    reason = "variant-cs-keyword"
                    break
                if expr is not None:
                    lit = _parse_int_literal(expr)
                    if lit is None or lit < -(1 << 63) or lit > (1 << 63) - 1:
                        reason = "non-literal-discriminant"
                        break
                    value = lit
                else:
                    value = next_value
                variants.append((vname, value))
                seen.add(vname)
                next_value = value + 1
            if reason is None and not variants:
                reason = "enum-has-no-variants"
            if reason is not None:
                self._defer(t, reason)
                continue
            raw.append((t, variants))

        self._assign_names(raw)

    def _assign_names(self, raw: list[tuple[dict[str, Any], list[tuple[str, int]]]]) -> None:
        counts = collections.Counter(str(t.get("name", "")) for t, _ in raw)
        used: set[str] = set(_RESERVED_PUBLIC_TYPE_NAMES)
        assigned: dict[str, str] = {}
        disambiguated: list[dict[str, str]] = []
        # First pass: unique, non-reserved simple names keep their Rust name.
        for t, _ in sorted(raw, key=lambda item: str(item[0].get("id", ""))):
            raw_name = str(t.get("name", ""))
            if counts[raw_name] == 1 and raw_name not in used:
                assigned[str(t["id"])] = raw_name
                used.add(raw_name)
        # Second pass: collisions receive a deterministic module qualifier.
        for t, _ in sorted(raw, key=lambda item: str(item[0].get("id", ""))):
            tid = str(t["id"])
            if tid in assigned:
                continue
            raw_name = str(t.get("name", ""))
            module = tid.rsplit("::", 1)[0] if "::" in tid else ""
            parts = [p for p in module.split("::") if p]
            if parts and parts[0] in ("vera20k_core", "vera20k"):
                parts = parts[1:]
            candidate = ""
            fallback = ""
            stem = _pascal(parts[-1]) if parts else ""
            for k in range(1, len(parts) + 1):
                prefix_parts = parts[-k:]
                if stem and raw_name.lower().startswith(stem.lower()):
                    # "veterancy" + "VeterancyRank": do not repeat the stem.
                    prefix_parts = prefix_parts[:-1]
                prefix = "".join(_pascal(part) for part in prefix_parts)
                trial = prefix + raw_name
                if trial not in used and trial not in counts and trial not in _CS_KEYWORDS:
                    candidate = trial
                    break
            if not candidate:
                candidate = raw_name + hashlib.sha256(tid.encode("utf-8")).hexdigest()[:8].upper()
            assigned[tid] = candidate
            used.add(candidate)
            disambiguated.append({"type_id": tid, "rust_name": raw_name, "public_name": candidate})
        self.disambiguated = disambiguated
        for t, variants in raw:
            tid = str(t["id"])
            entry = {
                "type_id": tid,
                "rust_name": str(t.get("name", "")),
                "public_name": assigned[tid],
                "module": tid.rsplit("::", 1)[0] if "::" in tid else "",
                "variants": variants,
            }
            self.entries.append(entry)
            self.by_id[tid] = entry
            self.by_public[entry["public_name"]] = entry
            self._safe_by_simple[entry["rust_name"]].append(entry)
        self.entries.sort(key=lambda e: e["public_name"])

    def _candidate_ids(self, semantic: str) -> list[str]:
        s = semantic.strip()
        candidates = [s]
        if s.startswith("crate::"):
            candidates.append("vera20k_core::" + s[len("crate::"):])
        return candidates

    def is_known_enum(self, semantic: str) -> bool:
        s = semantic.strip()
        if "->" in s:
            return False
        for candidate in self._candidate_ids(s):
            if candidate in self._known_ids:
                return True
        if "::" not in s and len(self._known_simple.get(s, [])) == 1:
            return True
        return False

    def resolve_semantic(self, semantic: str) -> dict[str, Any] | None:
        s = semantic.strip()
        if "->" in s:
            return None
        for candidate in self._candidate_ids(s):
            if candidate in self.by_id:
                return self.by_id[candidate]
        if "::" not in s:
            matches = self._safe_by_simple.get(s, [])
            if len(matches) == 1:
                return matches[0]
        return None


# ---------------------------------------------------------------------------
# Existing public members on the primary handles (so full-surface never
# redeclares an already exported member; those accessors count as satisfied).
# ---------------------------------------------------------------------------
_STRUCT_BLOCK_RE = re.compile(
    r"public\s+(?:readonly\s+)?partial\s+struct\s+([A-Za-z_][A-Za-z0-9_]*)[^{]*\{(.*?)\n\}",
    re.DOTALL,
)
_NON_MEMBER_TOKENS = (" operator ", " struct ", " class ", " enum ", " interface ", " delegate ")
_MODIFIERS = frozenset({
    "public", "static", "override", "virtual", "readonly", "sealed", "async",
    "unsafe", "new", "extern", "partial", "required", "abstract",
})


def _member_names_from_block(body: str) -> set[str]:
    names: set[str] = set()
    for raw_line in body.splitlines():
        line = raw_line.strip()
        if not line.startswith("public "):
            continue
        if any(token in f" {line} " for token in _NON_MEMBER_TOKENS):
            continue
        decl = line[len("public "):]
        decl = re.split(r"\s*(?:=>|\{|;|\()", decl, maxsplit=1)[0].strip()
        tokens = re.findall(r"[A-Za-z_][A-Za-z0-9_]*", decl)
        while tokens and tokens[0] in _MODIFIERS:
            tokens.pop(0)
        if not tokens:
            continue
        name = tokens[-1]
        if name in _MODIFIERS or name in ("get", "set", "add", "remove"):
            continue
        names.add(name)
    return names


def _existing_members(existing_outputs: dict[str, str] | None) -> dict[str, set[str]]:
    members: dict[str, set[str]] = collections.defaultdict(set)
    for handle in _HANDLE_ORDER:
        members[handle].update(_OBJECT_MEMBERS)
    if not existing_outputs:
        return members
    # Handwritten partial-handle members (Techno, ObjectType, MapCell).
    try:
        import primary_handles_gen  # local sibling module, same directory
        for handle, names in primary_handles_gen._HANDWRITTEN_PRIMARY_MEMBERS.items():
            members[handle].update(names)
    except Exception:  # pragma: no cover - generator still safe without it
        members["ObjectType"].update({"Index", "FromIndex"})
        members["MapCell"].update({"X", "Y", "At", "FromReference"})
        members["Techno"].update({"Subject", "Context", "IsBound", "IsBoundTo", "Ext", "TypeExt"})
    for rel, content in existing_outputs.items():
        if not isinstance(content, str) or not rel.endswith(".cs"):
            continue
        if "/Generated/PrimaryHandles/" in rel:
            handle = rel.rsplit("/", 1)[-1]
            if handle.endswith(".g.cs"):
                handle = handle[:-5]
            if handle in members:
                # One struct per generated primary-handle file.
                members[handle].update(_member_names_from_block(content))
        elif rel.endswith("/Generated/Operations/DomainOperations.g.cs"):
            for match in _STRUCT_BLOCK_RE.finditer(content):
                handle = match.group(1)
                if handle in _HANDLE_ORDER:
                    members[handle].update(_member_names_from_block(match.group(2)))
    return members


# ---------------------------------------------------------------------------
# Planning: accessors -> public members
# ---------------------------------------------------------------------------
def _load_spec(spec_text: str) -> dict[str, Any]:
    try:
        spec = json.loads(spec_text)
    except json.JSONDecodeError as exc:
        raise FullSurfaceGeneratorError(f"invalid full-surface JSON: {exc}") from exc
    _require(isinstance(spec, dict), "full-surface spec root is not an object")
    _require(spec.get("schema") == SPEC_SCHEMA, f"unexpected full-surface schema: {spec.get('schema')!r}")
    _require(isinstance(spec.get("accessors"), list), "full-surface spec has no accessors array")
    return spec


def _validate_inventory(inventory: Any) -> dict[str, Any]:
    _require(isinstance(inventory, dict), "inventory argument is not an object")
    _require(inventory.get("schema") == INVENTORY_SCHEMA, f"unexpected inventory schema: {inventory.get('schema')!r}")
    _require(isinstance(inventory.get("types"), list), "inventory has no types array")
    _require(isinstance(inventory.get("members"), list), "inventory has no members array")
    return inventory


def _resolve_return(accessor: dict[str, Any], catalog: EnumCatalog) -> tuple[dict[str, Any] | None, str | None]:
    cs_type = accessor.get("cs_type")
    if not isinstance(cs_type, str) or not cs_type:
        return None, "missing-cs-type"
    if cs_type == "void":
        return {"public_type": "void", "base": "void", "kind": "void", "optional": False}, None
    optional = cs_type.endswith("?")
    base = cs_type[:-1] if optional else cs_type
    semantic = str(accessor.get("semantic") or "")
    if base == "long" and "->" not in semantic:
        enum = catalog.resolve_semantic(semantic)
        if enum is not None:
            enum_name = enum["public_name"]
            return {
                "public_type": enum_name + ("?" if optional else ""),
                "base": enum_name, "kind": "enum", "optional": optional,
                "enum_type_id": enum["type_id"], "enum_raw_name": enum["rust_name"],
            }, None
        if catalog.is_known_enum(semantic):
            return None, "unsafe-enum-return"
    if base not in _SCALAR_CS_TYPES:
        return None, f"unsupported-cs-type:{cs_type}"
    return {"public_type": cs_type, "base": base, "kind": base, "optional": optional}, None


def _normalize_param_type(rust_type: str) -> str:
    return rust_type.strip()


def _resolve_params(accessor: dict[str, Any], catalog: EnumCatalog) -> tuple[list[dict[str, Any]] | None, str | None]:
    """Returns the encoded (non-automatic) C# parameters and their arg encoders."""
    params = accessor.get("params") or []
    if not isinstance(params, list):
        return None, "invalid-params"
    param_encoding = accessor.get("param_encoding")
    if not isinstance(param_encoding, list) or len(param_encoding) != len(params):
        # Fall back to deriving from the declared parameter types (older spec rows).
        param_encoding = []
        for p in params:
            ptype = str((p or {}).get("type") or "")
            if ptype in ("&RuleSet", "&crate::rules::ruleset::RuleSet"):
                enc = "automatic:port-rules"
            elif ptype in ("&str", "str", "String"):
                enc = "netstring:utf8"
            elif ptype == "bool":
                enc = "netstring:bool"
            elif ptype in ("f32", "f64", "u64", "usize", "i64", "isize") or ptype in _PARAM_CS_TYPES:
                enc = "netstring:decimal"
            else:
                enc = "netstring:decimal" if catalog.is_known_enum(ptype) else ""
            param_encoding.append({"name": (p or {}).get("name"), "type": ptype, "encoded": not enc.startswith("automatic:"), "encoding": enc})
    resolved: list[dict[str, Any]] = []
    used_names: set[str] = set()
    for index, (param, enc) in enumerate(zip(params, param_encoding)):
        param = param or {}
        enc = enc or {}
        encoding = str(enc.get("encoding") or "")
        ptype = str(param.get("type") or enc.get("type") or "")
        encoded = bool(enc.get("encoded", not encoding.startswith("automatic:")))
        if not encoded or encoding.startswith("automatic:"):
            if not encoding.startswith("automatic:"):
                return None, f"invalid-automatic-encoding:{encoding or 'missing'}"
            continue
        raw_name = str(param.get("name") or f"arg{index}")
        cs_name = _cs_ident(raw_name, f"arg{index}")
        if cs_name in used_names:
            cs_name = _cs_ident(f"{raw_name}_{index}", f"arg{index}")
        used_names.add(cs_name)
        # Determine C# parameter type.
        norm = ptype.strip()
        base_type: str | None = None
        cs_enum = None
        if norm in _PARAM_CS_TYPES:
            base_type = _PARAM_CS_TYPES[norm]
        elif norm.startswith("&"):
            inner = norm[1:].strip()
            if inner.startswith("'"):
                pieces = inner.split(None, 1)
                inner = pieces[1].strip() if len(pieces) > 1 else ""
            if inner in ("str", "String"):
                base_type = "string"
            elif inner.startswith("mut "):
                inner = inner[4:].strip()
            if base_type is None and "::" in inner:
                leaf = inner.rsplit("::", 1)[-1]
                base_type = _PARAM_CS_TYPES.get(leaf)
        elif "::" in norm:
            leaf = norm.rsplit("::", 1)[-1]
            base_type = _PARAM_CS_TYPES.get(leaf)
            if base_type is None:
                cs_enum = catalog.resolve_semantic(norm)
                if cs_enum is not None:
                    base_type = cs_enum["public_name"]
        else:
            cs_enum = catalog.resolve_semantic(norm)
            if cs_enum is not None:
                base_type = cs_enum["public_name"]
        if base_type is None:
            return None, f"unsupported-parameter-type:{ptype or 'missing'}"
        arg_expr = None
        if encoding == "netstring:bool":
            if base_type != "bool":
                return None, f"parameter-encoding-mismatch:{encoding}:{ptype}"
            arg_expr = f"FullSurfaceReads.Arg({cs_name})"
        elif encoding == "netstring:utf8":
            if base_type != "string":
                return None, f"parameter-encoding-mismatch:{encoding}:{ptype}"
            arg_expr = f"FullSurfaceReads.Arg({cs_name})"
        elif encoding == "netstring:decimal" or encoding.startswith("netstring:decimal:") or encoding.startswith("netstring:enum-i64:"):
            if base_type in ("ulong",):
                arg_expr = f"FullSurfaceReads.Arg({cs_name})"
            elif base_type in ("double",):
                arg_expr = f"FullSurfaceReads.Arg({cs_name})"
            elif base_type in ("float",):
                arg_expr = f"FullSurfaceReads.Arg({cs_name})"
            elif base_type in ("bool", "string"):
                return None, f"parameter-encoding-mismatch:{encoding}:{ptype}"
            else:
                # signed/unsigned small integers, wrappers and enums all encode as decimal i64
                arg_expr = f"FullSurfaceReads.Arg((long){cs_name})"
        else:
            return None, f"unsupported-parameter-encoding:{encoding or 'missing'}"
        resolved.append({
            "index": index, "rust_name": raw_name, "cs_name": cs_name,
            "rust_type": ptype, "cs_type": base_type, "encoding": encoding,
            "arg_expr": arg_expr,
        })
    return resolved, None


def _plan_surface(
    spec_text: str,
    inventory: dict[str, Any],
    existing_outputs: dict[str, str] | None,
    repo_root: Path | str | None,
) -> dict[str, Any]:
    repo_root = Path(repo_root) if repo_root is not None else ROOT
    spec = _load_spec(spec_text)
    _validate_inventory(inventory)
    catalog = EnumCatalog(inventory, repo_root)
    existing = _existing_members(existing_outputs)
    public_type_names: set[str] = set(_RESERVED_PUBLIC_TYPE_NAMES) | {e["public_name"] for e in catalog.entries}
    accessors = spec["accessors"]
    implemented = [a for a in accessors if isinstance(a, dict) and a.get("state") == "implemented"]
    deferred = [a for a in accessors if isinstance(a, dict) and a.get("state") != "implemented"]

    handles: dict[str, dict[str, Any]] = {
        h: {
            "handle": h, "implemented": 0, "emitted_property": 0, "emitted_method": 0,
            "satisfied_existing": 0, "skipped": 0, "root_owner": "",
            "owners": set(), "nested_owners": set(), "members": [],
        }
        for h in _HANDLE_ORDER
    }
    rows_by_order: dict[int, dict[str, Any]] = {}
    candidates: list[dict[str, Any]] = []
    satisfied: list[dict[str, Any]] = []
    skipped: list[dict[str, Any]] = []
    seen_ids: dict[int, str] = {}
    unattributed_skipped = 0

    # ---- Phase 1: validate each implemented row and resolve its wire shape.
    for order, a in enumerate(implemented):
        aid = a.get("accessor_id")
        key = str(a.get("key") or "")
        owner_name = str(a.get("owner_name") or "")
        owner_id = str(a.get("owner") or "")
        rust_name = str(a.get("name") or "")
        kind = str(a.get("kind") or "")
        params = a.get("params") or []
        is_method = kind == "method" or bool(params)
        base_row: dict[str, Any] = {
            "accessor_id": aid if isinstance(aid, int) else -1,
            "key": key, "owner": owner_id, "owner_name": owner_name,
            "rust_name": rust_name, "kind": kind, "root": str(a.get("root") or ""),
            "spec_order": order, "is_method": is_method,
        }

        def skip_row(reason: str, handle: str | None = None, member: str | None = None) -> None:
            nonlocal unattributed_skipped
            row = dict(base_row)
            row.update({
                "handle": handle or "", "member": member or "",
                "member_kind": "method" if is_method else "property",
                "cs_type": "", "cs_signature": "", "status": "skipped", "reason": reason,
            })
            rows_by_order[order] = row
            skipped.append({"accessor_id": row["accessor_id"], "key": key, "handle": handle or "", "reason": reason})
            if handle in handles:
                handles[handle]["skipped"] += 1
            else:
                unattributed_skipped += 1

        if not isinstance(aid, int) or aid < 0 or aid > 0xFFFFFFFF:
            skip_row("invalid-accessor-id")
            continue
        if aid in seen_ids:
            skip_row("duplicate-accessor-id")
            continue
        seen_ids[aid] = key

        # Root owner id -> public handle. Nested rows carry root_owner (the
        # direct root whose live target is used); direct rows repeat their own id.
        root_owner_id = str(a.get("root_owner") or "")
        if not root_owner_id:
            root_owner_id = owner_id if owner_name in ROOT_OWNERS else ""
        root_leaf = root_owner_id.rsplit("::", 1)[-1] if root_owner_id else owner_name
        root_info = ROOT_OWNERS.get(root_leaf)
        if root_info is None:
            skip_row("unsupported-root-owner")
            continue
        if str(a.get("root") or "") != root_info["resolver"] or str(a.get("conversion") or "Identity") != "Identity":
            skip_row("root-or-conversion-mismatch")
            continue
        handle = root_info["handle"]
        hinfo = handles[handle]
        hinfo["implemented"] += 1
        hinfo["root_owner"] = root_owner_id
        is_direct = _is_direct_owner(a) if root_owner_id else True
        if is_direct:
            hinfo["owners"].add(owner_id)
        else:
            hinfo["nested_owners"].add(owner_id)
        member = _preferred_member_name(handle, a)
        # Never let a generated member shadow a public Oreo.Extensions type
        # name inside its own handle (e.g. Techno.VeterancyRank shadowing the
        # enum type used by handwritten TypedApi code, or ObjectType.PipScale
        # shadowing the enum returned by that property). Existing primary
        # handle members are kept as-is and reported as satisfied instead.
        if member not in existing.get(handle, set()) and member in public_type_names:
            member = member + ("Method" if is_method else "Value")

        ret, ret_reason = _resolve_return(a, catalog)
        if ret is None:
            skip_row(ret_reason or "unsupported-return", handle, member)
            continue
        if is_method and ret["kind"] == "void" and ret["optional"]:
            skip_row("invalid-nullable-void", handle, member)
            continue
        param_plan: list[dict[str, Any]] = []
        arg_expr: str | None = None
        if is_method:
            params_resolved, param_reason = _resolve_params(a, catalog)
            if params_resolved is None:
                skip_row(param_reason or "unsupported-parameters", handle, member)
                continue
            param_plan = params_resolved
            exprs = [p["arg_expr"] for p in param_plan]
            if len(exprs) == 1:
                arg_expr = exprs[0]
            elif len(exprs) > 1:
                arg_expr = "string.Concat(" + ", ".join(exprs) + ")"
            if not arg_expr and bool(a.get("custom_arg")):
                skip_row("custom-arg-without-encoded-parameter", handle, member)
                continue
        elif params:
            skip_row("parameters-on-property", handle, member)
            continue

        candidates.append({
            "order": order, "base_row": base_row, "handle": handle, "member": member,
            "preferred": member, "is_method": is_method, "orig_kind": kind,
            "ret": ret, "params": param_plan, "arg_expr": arg_expr,
            "path_member": _path_member_name(a),
        })

    # ---- Phase 2: resolve public member names / existing collisions.
    used_names: dict[str, set[str]] = {
        h: set(existing.get(h, set())) | set(public_type_names) | {h} for h in _HANDLE_ORDER
    }
    property_names: dict[str, set[str]] = {
        h: set(existing.get(h, set())) | set(public_type_names) | {h} for h in _HANDLE_ORDER
    }
    method_sigs: dict[tuple[str, str], set[tuple[str, ...]]] = collections.defaultdict(set)
    groups: dict[tuple[str, str], list[dict[str, Any]]] = collections.defaultdict(list)
    for cand in candidates:
        groups[(cand["handle"], cand["preferred"])].append(cand)

    def member_skip(cand: dict[str, Any], reason: str) -> None:
        cand["_finalized"] = True
        base = cand["base_row"]
        row = dict(base)
        row.update({
            "handle": cand["handle"], "member": cand["member"],
            "member_kind": "method" if cand["is_method"] else "property",
            "cs_type": cand["ret"]["public_type"], "cs_signature": "",
            "status": "skipped", "reason": reason,
        })
        rows_by_order[cand["order"]] = row
        skipped.append({"accessor_id": row["accessor_id"], "key": row["key"], "handle": cand["handle"], "reason": reason})
        handles[cand["handle"]]["skipped"] += 1

    def member_existing(cand: dict[str, Any]) -> None:
        cand["_finalized"] = True
        base = cand["base_row"]
        row = dict(base)
        row.update({
            "handle": cand["handle"], "member": cand["preferred"],
            "member_kind": "method" if cand["is_method"] else "property",
            "cs_type": cand["ret"]["public_type"],
            "cs_signature": _signature(cand["handle"], cand["preferred"], cand["ret"], cand["params"], cand["is_method"]),
            "status": "existing", "reason": "existing-primary-handle-member",
            "return": cand["ret"], "params": cand["params"],
        })
        rows_by_order[cand["order"]] = row
        handles[cand["handle"]]["satisfied_existing"] += 1
        satisfied.append({
            "accessor_id": row["accessor_id"], "key": row["key"], "handle": cand["handle"],
            "member": cand["preferred"], "cs_type": cand["ret"]["public_type"],
            "member_kind": row["member_kind"],
        })

    def free_property_name(handle: str, base: str, aid: int) -> str:
        trial = base
        n = 2
        while trial in used_names[handle] or trial in _CS_KEYWORDS or trial == handle:
            trial = f"{base}By{aid}" if n == 2 else f"{base}By{aid}_{n}"
            n += 1
        return trial

    def free_method_name(handle: str, base: str, aid: int, sig: tuple[str, ...]) -> str:
        trial = base
        n = 2
        while (
            trial in property_names[handle] or trial in _CS_KEYWORDS or trial == handle
            or sig in method_sigs[(handle, trial)]
        ):
            trial = f"{base}By{aid}" if n == 2 else f"{base}By{aid}_{n}"
            n += 1
        return trial

    for (handle, pref), group in groups.items():
        # Existing primary-handle members are never redeclared.
        if pref in existing.get(handle, set()):
            for cand in sorted(group, key=lambda c: c["order"]):
                if not cand["is_method"]:
                    member_existing(cand)
                else:
                    member_skip(cand, "existing-member-collision")
            continue

        props = sorted([c for c in group if not c["is_method"]],
                       key=lambda c: (0 if c["orig_kind"] == "field" else 1, c["order"]))
        methods = sorted([c for c in group if c["is_method"]], key=lambda c: c["order"])

        # Zero-argument property candidates: the first (field preferred) keeps
        # the preferred name; duplicates are disambiguated honestly.
        for index, cand in enumerate(props):
            if index == 0 and pref not in used_names[handle]:
                chosen, final_method = pref, False
            else:
                chosen, final_method = "", False
                if cand["orig_kind"] == "getter" and not cand["params"]:
                    alt = "Get" + pref
                    sig: tuple[str, ...] = ()
                    if (
                        alt not in used_names[handle]
                        and alt not in property_names[handle]
                        and alt not in _CS_KEYWORDS and alt != handle
                        and sig not in method_sigs[(handle, alt)]
                    ):
                        chosen, final_method = alt, True
                if not chosen:
                    path_name = cand.get("path_member")
                    if path_name and path_name != pref:
                        alt = free_property_name(handle, path_name, cand["base_row"]["accessor_id"])
                        if alt == path_name:
                            chosen = alt
                if not chosen:
                    chosen = free_property_name(handle, pref, cand["base_row"]["accessor_id"])
            cand["member"] = chosen
            if final_method:
                cand["is_method"] = True
                used_names[handle].add(chosen)
                method_sigs[(handle, chosen)].add(())
            else:
                used_names[handle].add(chosen)
                property_names[handle].add(chosen)

        for cand in methods:
            sig = tuple(p["cs_type"] for p in cand["params"])
            if pref not in property_names[handle] and pref not in method_sigs[(handle, pref)] and pref not in _CS_KEYWORDS and pref != handle:
                chosen = pref
            else:
                chosen = free_method_name(handle, pref, cand["base_row"]["accessor_id"], sig)
            cand["member"] = chosen
            used_names[handle].add(chosen)
            method_sigs[(handle, chosen)].add(sig)

    # ---- Phase 3: materialize rows/groups deterministically.
    for cand in sorted(candidates, key=lambda c: c["order"]):
        if cand.get("_finalized"):
            continue
        handle = cand["handle"]
        hinfo = handles[handle]
        row = dict(cand["base_row"])
        is_method = bool(cand["is_method"])
        row.update({
            "handle": handle, "member": cand["member"],
            "member_kind": "method" if is_method else "property",
            "cs_type": cand["ret"]["public_type"],
            "cs_signature": _signature(handle, cand["member"], cand["ret"], cand["params"], is_method),
            "status": "emitted", "reason": None,
            "return": cand["ret"], "params": cand["params"],
            "arg_expr": cand["arg_expr"],
            "target": ROOT_OWNERS[handle_info_leaf(handle)]["target"],
        })
        rows_by_order[cand["order"]] = row
        hinfo["members"].append(row)
        if is_method:
            hinfo["emitted_method"] += 1
        else:
            hinfo["emitted_property"] += 1

    rows = [rows_by_order[o] for o in sorted(rows_by_order)]
    for h in handles.values():
        h["members"].sort(key=lambda r: r["spec_order"])
        h["owners"] = sorted(h["owners"])
        h["nested_owners"] = sorted(h["nested_owners"])

    emitted_property = sum(h["emitted_property"] for h in handles.values())
    emitted_method = sum(h["emitted_method"] for h in handles.values())
    satisfied_existing = sum(h["satisfied_existing"] for h in handles.values())
    skipped_count = len(skipped)
    _require(
        emitted_property + emitted_method + satisfied_existing + skipped_count == len(implemented),
        f"full-surface accounting mismatch: {emitted_property}+{emitted_method}+{satisfied_existing}+{skipped_count} != {len(implemented)}",
    )
    _require(len(rows) == len(implemented), "full-surface row count mismatch")
    deferred_reasons = collections.Counter(str(a.get("reason") or "deferred") for a in deferred)
    root_owner_types = sorted({h["root_owner"] for h in handles.values() if h["root_owner"]})
    nested_owner_types = sorted({o for h in handles.values() for o in h["nested_owners"]})
    report: dict[str, Any] = {
        "spec_schema": spec.get("schema"),
        "spec_digest": _short_digest(spec_text),
        "inventory_digest": _short_digest(json.dumps(inventory, sort_keys=True, ensure_ascii=True)),
        "generated_by": spec.get("generated_by"),
        "spec_counts": {
            "total_accessors": len(accessors),
            "implemented": len(implemented),
            "deferred": len(deferred),
        },
        "accessors": {
            "implemented": len(implemented),
            "emitted_property": emitted_property,
            "emitted_method": emitted_method,
            "emitted_total": emitted_property + emitted_method,
            "satisfied_existing": satisfied_existing,
            "skipped": skipped_count,
            "unattributed_skipped": unattributed_skipped,
        },
        "handles": [handles[h] for h in _HANDLE_ORDER if handles[h]["implemented"] > 0 or handles[h]["members"] or handles[h]["satisfied_existing"]],
        "owner_types": root_owner_types,
        "owner_type_count": len(root_owner_types),
        "nested_owner_types": nested_owner_types,
        "nested_owner_type_count": len(nested_owner_types),
        "satisfied_existing": satisfied,
        "skipped": skipped,
        "deferred_reasons": dict(sorted(deferred_reasons.items(), key=lambda kv: (-kv[1], kv[0]))),
        "enums": {
            "inventory_total": catalog.total,
            "emitted": len(catalog.entries),
            "deferred": len(catalog.deferred),
            "deferred_reasons": dict(sorted(catalog.deferred_reasons.items(), key=lambda kv: (-kv[1], kv[0]))),
            "disambiguated": catalog.disambiguated,
            "entries": catalog.entries,
        },
        "rows": rows,
        "_catalog": catalog,
    }
    return report


def handle_info_leaf(handle: str) -> str:
    for leaf, info in ROOT_OWNERS.items():
        if info["handle"] == handle:
            return leaf
    raise FullSurfaceGeneratorError(f"unknown public handle {handle!r}")


def _signature(
    handle: str, member: str, ret: dict[str, Any], params: list[dict[str, Any]],
    is_method: bool, *, public_only: bool = True,
) -> str:
    if is_method:
        args = ", ".join(f"{p['cs_type']} {p['cs_name']}" for p in params)
        return f"public {ret['public_type']} {member}({args})"
    return f"public {ret['public_type']} {member} {{ get; }}"


# ---------------------------------------------------------------------------
# C# emission helpers
# ---------------------------------------------------------------------------
def _read_expr(row: dict[str, Any]) -> str:
    aid = row["accessor_id"]
    arg = row.get("arg_expr")
    target = row["target"]
    if target == "subject":
        call = f"FullSurfaceReads.ReadSubject(Subject, {aid}u, \"{row['handle']}\""
    elif target == "type_hash":
        call = f"FullSurfaceReads.ReadTypeHash(_typeNameHash, {aid}u, \"{row['handle']}\""
    elif target == "cell":
        call = f"FullSurfaceReads.ReadCell(X, Y, {aid}u"
    elif target == "house":
        call = f"FullSurfaceReads.ReadHouse(Index, IsBound, {aid}u"
    elif target == "ambient":
        call = f"FullSurfaceReads.ReadAmbient({aid}u"
    else:  # pragma: no cover - validated earlier
        raise FullSurfaceGeneratorError(f"unsupported target {target!r}")
    if arg is not None:
        call += f", {arg}"
    return call + ")"


def _decode_expr(ret: dict[str, Any], operation: str) -> str:
    kind = ret["kind"]
    optional = ret["optional"]
    if kind in ("void",):
        return ""
    slot = "__fullSurfaceSlot"
    if optional:
        if kind == "bool":
            return f"return FullSurfaceReads.TryReadBool({slot}, \"{operation}\");"
        if kind == "double":
            return f"return FullSurfaceReads.TryReadF64({slot}, \"{operation}\");"
        if kind == "ulong":
            return f"return FullSurfaceReads.TryReadU64({slot}, \"{operation}\");"
        if kind == "long":
            return f"return FullSurfaceReads.TryReadI64({slot}, \"{operation}\");"
        if kind == "float":
            return f"return (float?)FullSurfaceReads.TryReadF64({slot}, \"{operation}\");"
        if kind == "enum":
            return f"return ({ret['base']}?)FullSurfaceReads.TryReadI64({slot}, \"{operation}\");"
        return f"return ({kind}?)FullSurfaceReads.TryReadI64({slot}, \"{operation}\");"
    if kind == "bool":
        return f"return FullSurfaceReads.ReadBool({slot}, \"{operation}\");"
    if kind == "double":
        return f"return FullSurfaceReads.ReadF64({slot}, \"{operation}\");"
    if kind == "ulong":
        return f"return FullSurfaceReads.ReadU64({slot}, \"{operation}\");"
    if kind == "long":
        return f"return FullSurfaceReads.ReadI64({slot}, \"{operation}\");"
    if kind == "float":
        return f"return (float)FullSurfaceReads.ReadF64({slot}, \"{operation}\");"
    if kind == "enum":
        return f"return ({ret['base']})FullSurfaceReads.ReadI64({slot}, \"{operation}\");"
    # byte/sbyte/short/ushort/int/uint
    return f"return ({kind})FullSurfaceReads.ReadI64({slot}, \"{operation}\");"


def _emit_member(row: dict[str, Any]) -> list[str]:
    handle = row["handle"]
    member = row["member"]
    ret = row["return"]
    operation = f"{handle}.{member}"
    lines: list[str] = []
    lines.append(f"    /// <summary>Generated live full-surface member for Rust accessor <c>{_xml(row['key'])}</c> ({_xml(row['kind'])} on <c>{_xml(row['owner'])}</c>; resolver <c>{_xml(row['root'])}</c>; accessor id <c>{row['accessor_id']}</c>). The value is read live at the access point through the internal <c>ReadSourceFamily.Custom</c> batch request and is never cached.</summary>")
    if row["member_kind"] == "method":
        params = row.get("params") or []
        sig = f"public {ret['public_type']} {member}({', '.join(f'{p['cs_type']} {p['cs_name']}' for p in params)})"
        lines.append(f"    {sig}")
        lines.append("    {")
        if row.get("arg_expr") is not None:
            lines.append(f"        string? customArg = {row['arg_expr']};")
        lines.append(f"        var __fullSurfaceSlot = {_read_expr(row)};")
        if ret["kind"] == "void":
            lines.append(f"        FullSurfaceReads.RequirePresent(__fullSurfaceSlot, \"{operation}\");")
        else:
            lines.append(f"        {_decode_expr(ret, operation)}")
        lines.append("    }")
    else:
        lines.append(f"    public {ret['public_type']} {member}")
        lines.append("    {")
        lines.append("        get")
        lines.append("        {")
        lines.append(f"            var __fullSurfaceSlot = {_read_expr(row)};")
        lines.append(f"            {_decode_expr(ret, operation)}")
        lines.append("        }")
        lines.append("    }")
    return lines


def _ambient_header(handle: str, root_owner: str, root_resolver: str) -> list[str]:
    return [
        f"/// <summary>Generated live ambient full-surface handle for the <c>{_xml(root_owner)}</c> root (resolver <c>{_xml(root_resolver)}</c>). It carries no target fields; every instance addresses the same host root through <see cref=\"Global\"/>.</summary>",
        f"public readonly partial struct {handle} : IEquatable<{handle}>",
        "{",
        f"    /// <summary>Returns the live ambient <see cref=\"{handle}\"/> handle for the current host root.</summary>",
        f"    public static {handle} Global() => default;",
        "",
        "    /// <inheritdoc />",
        f"    public bool Equals({handle} other) => true;",
        "    public override bool Equals(object? obj) => obj is " + handle + ";",
        "    public override int GetHashCode() => 0;",
        f"    public static bool operator ==({handle} left, {handle} right) => true;",
        f"    public static bool operator !=({handle} left, {handle} right) => false;",
        f"    public override string ToString() => \"{handle}(Global)\";",
        "",
    ]


def _emit_handle_file(handle: str, hinfo: dict[str, Any], info: dict[str, str], source: str) -> str:
    lines: list[str] = [_header(source), "#nullable enable", "", "using System;", "", "namespace Oreo.Extensions;", ""]
    members = hinfo["members"]
    if info["flavor"] == "ambient":
        lines.extend(_ambient_header(handle, hinfo.get("root_owner") or handle, info["resolver"]))
        lines.append("    // ---- Generated full-surface members ----")
        for row in members:
            lines.append("")
            lines.extend(_emit_member(row))
        lines.append("}")
        lines.append("")
        return "\n".join(lines)
    lines.append(f"/// <summary>Generated full-surface members for the <see cref=\"{handle}\"/> handle (existing primary handle, extended as a partial struct). Every member is a live read through the internal full-surface custom accessor route; only the public Oreo.Extensions types and primitives appear in signatures.</summary>")
    lines.append(f"public readonly partial struct {handle}")
    lines.append("{")
    for index, row in enumerate(members):
        if index:
            lines.append("")
        lines.extend(_emit_member(row))
    lines.append("}")
    lines.append("")
    return "\n".join(lines)


def _emit_enums_file(catalog: EnumCatalog, source: str) -> str:
    lines: list[str] = [_header(source), "#nullable enable", "", "namespace Oreo.Extensions;", ""]
    for entry in catalog.entries:
        lines.append(f"/// <summary>Generated fieldless engine enum <c>{_xml(entry['type_id'])}</c>; discriminants follow the Rust source declaration order and explicit values (wire kind I64, <c>as i64</c>).</summary>")
        lines.append(f"public enum {entry['public_name']} : long")
        lines.append("{")
        for vname, value in entry["variants"]:
            lines.append(f"    {vname} = {value},")
        lines.append("}")
        lines.append("")
    return "\n".join(lines)


def _emit_sdk_runtime(source: str) -> str:
    lines = [
        _header(source),
        "#nullable enable",
        "",
        "using System;",
        "using System.Globalization;",
        "using System.Text;",
        "using Oreo.Extensions.Bindings;",
        "using Oreo.Extensions.Bindings.Generated;",
        "using Oreo.Extensions.Bindings.FullSurface;",
        "",
        "namespace Oreo.Extensions;",
        "",
        "/// <summary>Internal generated plumbing for the full-surface custom accessor route (generator helper, not public API). Public handles only expose primitives and generated Oreo.Extensions enums; every read builds one <c>ReadSlotRequest.Provider(new ReadTarget(...), ReadSourceFamily.Custom, 0u, ReadConversion.Identity, auxIndex: accessor_id, customArg: argString)</c> request and validates the final typed slot fail-closed.</summary>",
        "internal static class FullSurfaceReads",
        "{",
        "    /// <summary>Reads one accessor on a subject-rooted handle; zero subject is an unbound handle.</summary>",
        "    internal static FullSurfaceValue ReadSubject(ulong subject, uint accessorId, string handle, string? customArg = null)",
        "    {",
        "        if (subject == 0UL)",
        "            throw new InvalidOperationException($\"{handle} handle is unbound (no subject handle has been bound); obtain it from a live engine subject.\");",
        "        return FullSurfaceBatchRuntime.Read(new ReadTarget(subject: subject), accessorId, customArg);",
        "    }",
        "",
        "    /// <summary>Reads one accessor on a type-name-hash-rooted handle; zero hash is an unbound handle.</summary>",
        "    internal static FullSurfaceValue ReadTypeHash(ulong typeNameHash, uint accessorId, string handle, string? customArg = null)",
        "    {",
        "        if (typeNameHash == 0UL)",
        "            throw new InvalidOperationException($\"{handle} handle is unbound (no resolved type-name hash has been bound); create it with {handle}.FromTypeNameHash(...).\");",
        "        return FullSurfaceBatchRuntime.Read(new ReadTarget(typeNameHash: typeNameHash), accessorId, customArg);",
        "    }",
        "",
        "    /// <summary>Reads one accessor on a map-cell handle; X/Y must fit the 16-bit cell target.</summary>",
        "    internal static FullSurfaceValue ReadCell(int x, int y, uint accessorId, string? customArg = null)",
        "    {",
        "        if ((uint)x > 0xFFFFu || (uint)y > 0xFFFFu)",
        "            throw new InvalidOperationException(\"MapCell handle coordinates are outside the 0..65535 cell target range.\");",
        "        return FullSurfaceBatchRuntime.Read(new ReadTarget(cellX: (ushort)x, cellY: (ushort)y), accessorId, customArg);",
        "    }",
        "",
        "    /// <summary>Reads one accessor on a bound House handle; the wire target is the raw house reference (1&lt;&lt;47)|index.</summary>",
        "    internal static FullSurfaceValue ReadHouse(int index, bool isBound, uint accessorId, string? customArg = null)",
        "    {",
        "        if (!isBound)",
        "            throw new InvalidOperationException(\"House handle is unbound (obtain it from ExtensionContext.Houses or a bound Techno.Owner); the default value has no house identity.\");",
        "        if ((uint)index > 0xFFFFu)",
        "            throw new InvalidOperationException(\"House registration index is outside the 0..65535 range.\");",
        "        ulong houseReference = (1UL << 47) | (ulong)(uint)index;",
        "        return FullSurfaceBatchRuntime.Read(new ReadTarget(houseId: houseReference), accessorId, customArg);",
        "    }",
        "",
        "    /// <summary>Reads one accessor on an ambient root handle (no target fields).</summary>",
        "    internal static FullSurfaceValue ReadAmbient(uint accessorId, string? customArg = null) =>",
        "        FullSurfaceBatchRuntime.Read(default, accessorId, customArg);",
        "",
        "    /// <summary>Throws the frozen read-rejection exception when the accessor did not produce a present value.</summary>",
        "    internal static void RequirePresent(FullSurfaceValue value, string operation)",
        "    {",
        "        if (value.Status != ReadStatus.Present)",
        "            throw new InvalidOperationException($\"{operation} failed: the host rejected the full-surface read ({value.Status}).\");",
        "    }",
        "",
        "    private static void RequireKind(FullSurfaceValue value, FullSurfaceSlotKind expected, string operation)",
        "    {",
        "        if (value.Kind != expected)",
        "            throw new InvalidOperationException($\"{operation} failed: the provider returned slot kind {value.Kind} for a {expected} accessor.\");",
        "    }",
        "",
        "    /// <summary>Reads a present boolean slot.</summary>",
        "    internal static bool ReadBool(FullSurfaceValue value, string operation)",
        "    {",
        "        RequirePresent(value, operation);",
        "        RequireKind(value, FullSurfaceSlotKind.Bool, operation);",
        "        return value.Payload != 0UL;",
        "    }",
        "",
        "    /// <summary>Reads a present signed integer/enum slot (I64 payload).</summary>",
        "    internal static long ReadI64(FullSurfaceValue value, string operation)",
        "    {",
        "        RequirePresent(value, operation);",
        "        RequireKind(value, FullSurfaceSlotKind.I64, operation);",
        "        return unchecked((long)value.Payload);",
        "    }",
        "",
        "    /// <summary>Reads a present unsigned 64-bit slot (U64 payload).</summary>",
        "    internal static ulong ReadU64(FullSurfaceValue value, string operation)",
        "    {",
        "        RequirePresent(value, operation);",
        "        RequireKind(value, FullSurfaceSlotKind.U64, operation);",
        "        return value.Payload;",
        "    }",
        "",
        "    /// <summary>Reads a present binary64 slot (F64 payload).</summary>",
        "    internal static double ReadF64(FullSurfaceValue value, string operation)",
        "    {",
        "        RequirePresent(value, operation);",
        "        RequireKind(value, FullSurfaceSlotKind.F64, operation);",
        "        return BitConverter.Int64BitsToDouble(unchecked((long)value.Payload));",
        "    }",
        "",
        "    /// <summary>Reads an Option boolean: host Missing maps to null; any other failure is rejected.</summary>",
        "    internal static bool? TryReadBool(FullSurfaceValue value, string operation)",
        "    {",
        "        if (value.Status == ReadStatus.Missing) return null;",
        "        return ReadBool(value, operation);",
        "    }",
        "",
        "    /// <summary>Reads an Option signed integer/enum: host Missing maps to null; any other failure is rejected.</summary>",
        "    internal static long? TryReadI64(FullSurfaceValue value, string operation)",
        "    {",
        "        if (value.Status == ReadStatus.Missing) return null;",
        "        return ReadI64(value, operation);",
        "    }",
        "",
        "    /// <summary>Reads an Option unsigned 64-bit value: host Missing maps to null; any other failure is rejected.</summary>",
        "    internal static ulong? TryReadU64(FullSurfaceValue value, string operation)",
        "    {",
        "        if (value.Status == ReadStatus.Missing) return null;",
        "        return ReadU64(value, operation);",
        "    }",
        "",
        "    /// <summary>Reads an Option binary64 value: host Missing maps to null; any other failure is rejected.</summary>",
        "    internal static double? TryReadF64(FullSurfaceValue value, string operation)",
        "    {",
        "        if (value.Status == ReadStatus.Missing) return null;",
        "        return ReadF64(value, operation);",
        "    }",
        "",
        "    /// <summary>Encodes one netstring parameter (UTF-8 byte length, colon, raw text).</summary>",
        "    private static string Netstring(string value) =>",
        "        Encoding.UTF8.GetByteCount(value).ToString(CultureInfo.InvariantCulture) + \":\" + value;",
        "",
        "    /// <summary>Netstring encoding of a boolean custom argument (true/false).</summary>",
        "    internal static string Arg(bool value) => value ? \"4:true\" : \"5:false\";",
        "",
        "    /// <summary>Netstring encoding of a signed decimal custom argument.</summary>",
        "    internal static string Arg(long value) => Netstring(value.ToString(CultureInfo.InvariantCulture));",
        "",
        "    /// <summary>Netstring encoding of an unsigned decimal custom argument.</summary>",
        "    internal static string Arg(ulong value) => Netstring(value.ToString(CultureInfo.InvariantCulture));",
        "",
        "    /// <summary>Netstring encoding of a round-trip single-precision decimal custom argument.</summary>",
        "    internal static string Arg(float value) => Netstring(value.ToString(\"R\", CultureInfo.InvariantCulture));",
        "",
        "    /// <summary>Netstring encoding of a round-trip double-precision decimal custom argument.</summary>",
        "    internal static string Arg(double value) => Netstring(value.ToString(\"R\", CultureInfo.InvariantCulture));",
        "",
        "    /// <summary>Netstring encoding of a UTF-8 string custom argument.</summary>",
        "    internal static string Arg(string value)",
        "    {",
        "        if (value is null) throw new ArgumentNullException(nameof(value));",
        "        return Netstring(value);",
        "    }",
        "}",
        "",
    ]
    return "\n".join(lines)


def _emit_bindings_batch(source: str) -> str:
    lines = [
        _header(source),
        "#nullable enable",
        "",
        "using System;",
        "using Oreo.Extensions.Bindings.Generated;",
        "",
        "namespace Oreo.Extensions.Bindings.FullSurface;",
        "",
        "/// <summary>Internal wire scalar slot kind of one full-surface custom accessor result (final typed slot, conversions already applied by the host).</summary>",
        "internal enum FullSurfaceSlotKind : byte",
        "{",
        "    /// <summary>Failed/non-present result; payload is zero.</summary>",
        "    None = 0,",
        "    /// <summary>Wire kind Bool (payload 0/1).</summary>",
        "    Bool = 1,",
        "    /// <summary>Wire kind I64 (two's-complement payload).</summary>",
        "    I64 = 2,",
        "    /// <summary>Wire kind U64.</summary>",
        "    U64 = 3,",
        "    /// <summary>Wire kind F64 (IEEE-754 bits in payload).</summary>",
        "    F64 = 4,",
        "}",
        "",
        "/// <summary>Internal final result of one generated full-surface custom accessor read.</summary>",
        "internal readonly struct FullSurfaceValue",
        "{",
        "    internal FullSurfaceValue(ReadStatus status, FullSurfaceSlotKind kind, ulong payload)",
        "    {",
        "        Status = status;",
        "        Kind = kind;",
        "        Payload = payload;",
        "    }",
        "",
        "    /// <summary>Per-request semantic outcome.</summary>",
        "    internal ReadStatus Status { get; }",
        "",
        "    /// <summary>Final typed payload kind (None unless Status is Present).</summary>",
        "    internal FullSurfaceSlotKind Kind { get; }",
        "",
        "    /// <summary>Raw payload bits: two's-complement I64, U64 bits, IEEE-754 F64 bits or Bool 0/1.</summary>",
        "    internal ulong Payload { get; }",
        "}",
        "",
        "/// <summary>Internal generated single-slot batch helper for the full-surface custom accessor route (RFC 0002 generic read seam). Every read sends <c>ReadSourceFamily.Custom</c> with <c>aux_index = accessor_id</c> through the single <see cref=\"ReadModelBatchRuntime.BatchPort\"/> and never bypasses the provider with a fake value.</summary>",
        "internal static class FullSurfaceBatchRuntime",
        "{",
        "    /// <summary>Performs one synchronous custom-accessor read; absent batch port yields HostUnavailable.</summary>",
        "    internal static FullSurfaceValue Read(ReadTarget target, uint accessorId, string? customArg)",
        "    {",
        "        ReadSlotRequest request = ReadSlotRequest.Provider(target, ReadSourceFamily.Custom, 0u, ReadConversion.Identity, auxIndex: accessorId, customArg: customArg);",
        "        ReadSlotRequest[] requests = new ReadSlotRequest[] { request };",
        "        ReadBatchResult[] results = new ReadBatchResult[1];",
        "        results[0] = ReadBatchResult.FromStatus(ReadStatus.HostUnavailable);",
        "        IBatchReadModelPort? port = ReadModelBatchRuntime.BatchPort;",
        "        if (port is not null)",
        "            port.ReadBatch(requests.AsSpan(), results.AsSpan());",
        "        ReadBatchResult result = results[0];",
        "        if (result.Status != ReadStatus.Present)",
        "            return new FullSurfaceValue(result.Status, FullSurfaceSlotKind.None, 0UL);",
        "        switch (result.Kind)",
        "        {",
        "            case ReadValueKind.Bool:",
        "                return new FullSurfaceValue(ReadStatus.Present, FullSurfaceSlotKind.Bool, result.Payload);",
        "            case ReadValueKind.I64:",
        "                return new FullSurfaceValue(ReadStatus.Present, FullSurfaceSlotKind.I64, result.Payload);",
        "            case ReadValueKind.U64:",
        "                return new FullSurfaceValue(ReadStatus.Present, FullSurfaceSlotKind.U64, result.Payload);",
        "            case ReadValueKind.F64:",
        "                return new FullSurfaceValue(ReadStatus.Present, FullSurfaceSlotKind.F64, result.Payload);",
        "            default:",
        "                return new FullSurfaceValue(ReadStatus.InvalidArgument, FullSurfaceSlotKind.None, 0UL);",
        "        }",
        "    }",
        "}",
        "",
    ]
    return "\n".join(lines)


def _summary_marker(report: dict[str, Any]) -> str:
    payload = {
        "implemented": report["accessors"]["implemented"],
        "emitted_property": report["accessors"]["emitted_property"],
        "emitted_method": report["accessors"]["emitted_method"],
        "satisfied_existing": report["accessors"]["satisfied_existing"],
        "skipped": report["accessors"]["skipped"],
        "owner_types": report["owner_type_count"],
        "enums_emitted": report["enums"]["emitted"],
        "enums_deferred": report["enums"]["deferred"],
        "deferred_accessors": report["spec_counts"]["deferred"],
        "spec_digest": report["spec_digest"],
    }
    return "<!-- full-surface-summary: " + json.dumps(payload, sort_keys=True, ensure_ascii=True) + " -->"


def _emit_coverage(report: dict[str, Any], files: list[str], source: str) -> str:
    a = report["accessors"]
    sc = report["spec_counts"]
    en = report["enums"]
    lines: list[str] = [
        "<!-- <auto-generated> DO NOT EDIT. " + f"Source: {source}; regenerate with {GENERATOR_RELPATH}. </auto-generated> -->",
        _summary_marker(report),
        "",
        "# Full-surface codegen coverage",
        "",
        f"Generated by `{GENERATOR_RELPATH}` from `{SPEC_RELPATH}` (schema `{report['spec_schema']}`, digest `{report['spec_digest']}`) and `{INVENTORY_RELPATH}` (digest `{report['inventory_digest']}`).",
        "Every `state=implemented` accessor is read live through `ReadSourceFamily.Custom` with `auxIndex = accessor_id` and `ReadConversion.Identity`; nothing here is a cached snapshot or a fake zero.",
        "",
        "## Summary",
        "",
        "| Metric | Count |",
        "| --- | ---: |",
        f"| Spec accessors (all fields/getters/methods) | {sc['total_accessors']} |",
        f"| Spec implemented scalar accessors | {sc['implemented']} |",
        f"| Public properties emitted by this generator | {a['emitted_property']} |",
        f"| Public parameterized methods emitted by this generator | {a['emitted_method']} |",
        f"| Implemented accessors satisfied by an existing primary-handle member | {a['satisfied_existing']} |",
        f"| Implemented accessors skipped (unsupported/deferred by CS generator) | {a['skipped']} |",
        f"| Owner Rust types with >=1 implemented accessor | {report['owner_type_count']} |",
        f"| Public handles emitted/extended | {len(report['handles'])} |",
        f"| Generated public fieldless enums | {en['emitted']} (of {en['inventory_total']} inventory enums; {en['deferred']} not emitted) |",
        f"| Spec deferred accessors (not emitted) | {sc['deferred']} |",
        "",
        f"Accounting: {a['emitted_property']} + {a['emitted_method']} + {a['satisfied_existing']} + {a['skipped']} = {a['implemented']} implemented accessors.",
        "",
        "## Handles",
        "",
        "| Handle | Flavor | Resolver | Rust owner type(s) | Implemented | Properties emitted | Methods emitted | Existing member satisfies | Skipped |",
        "| --- | --- | --- | --- | ---: | ---: | ---: | ---: | ---: |",
    ]
    for h in report["handles"]:
        info = next((value for value in ROOT_OWNERS.values() if value["handle"] == h["handle"]), None)
        flavor = info["flavor"] if info else "existing"
        resolver = info["resolver"] if info else ""
        owners = f"`{_xml(h.get('root_owner') or '')}`"
        nested = f" + {len(h.get('nested_owners') or [])} nested owner type(s)"
        lines.append(
            f"| `{h['handle']}` | {flavor} | `{resolver}` | {owners}{nested if h.get('nested_owners') else ''} | {h['implemented']} | {h['emitted_property']} | {h['emitted_method']} | {h['satisfied_existing']} | {h['skipped']} |"
        )
    lines += ["", "## Owner types", ""]
    lines.append(f"Rust root owner types with implemented accessors ({report['owner_type_count']}):")
    lines.append("")
    for owner in report["owner_types"]:
        lines.append(f"- `{owner}`")
    lines.append("")
    lines.append(f"Nested Rust owner types flattened onto their root handles as owner-prefixed public members ({report.get('nested_owner_type_count', 0)}):")
    lines.append("")
    for owner in report.get("nested_owner_types", []):
        lines.append(f"- `{owner}`")
    lines += [
        "",
        "## Public handles and factories",
        "",
        "- Existing partial handles extended: `Techno` (GameEntity, subject), `House` (HouseState, house reference), `ObjectType` (ObjectType, type hash), `Weapon` (WeaponType, type hash), `Warhead` (WarheadType, type hash), `Art` (ArtEntry, type hash), `Projectile` (Projectile, subject), `Anim` (AnimObject, subject), `MapCell` (ResolvedTerrainCell, cell X/Y).",
        "- New ambient handles: `TerrainGrid.Global()` (ResolvedTerrainGrid), `Rules.Global()` (RuleSet), `World.Global()` (Simulation), `ArtRegistry.Global()` (ArtRegistry).",
        "- New public type-hash/subject handle types were not invented: ArtEntry maps to the existing `Art` type-hash handle; Projectile/Anim already exist.",
        "",
        "## Existing primary-handle members satisfying implemented accessors",
        "",
    ]
    if report["satisfied_existing"]:
        lines += [
            "These accessors already had a public member on the handle (from handwritten TypedApi or the existing inventory primary-handle projection), so no duplicate property was emitted. Existing members may use a wider scalar projection (e.g. existing `MapCell.HeightInPixels` is `int` while the generic accessor wire scalar is `sbyte`).",
            "",
            "| Accessor ID | Handle | Existing member | Generic accessor scalar | Rust accessor |",
            "| ---: | --- | --- | --- | --- |",
        ]
        by_key = {r["key"]: r for r in report["rows"]}
        for item in report["satisfied_existing"]:
            row = by_key.get(item["key"], {})
            lines.append(
                f"| {item['accessor_id']} | `{item['handle']}` | `{item['member']}` ({item['member_kind']}) | `{item['cs_type']}` | `{_xml(item['key'])}` |"
            )
    else:
        lines.append("None.")
    lines += [
        "",
        "## Generated public enums",
        "",
        f"Emitted: {en['emitted']} of {en['inventory_total']} inventory enums. Only source-verified fieldless, non-generic, cfg-free enums with literal discriminants (source order and explicit values) are public; data-carrying, generic, cfg-gated or non-literal enums are not emitted.",
        "",
    ]
    if en["deferred_reasons"]:
        lines.append("Not emitted by reason: " + ", ".join(f"`{k}` {v}" for k, v in en["deferred_reasons"].items()) + ".")
        lines.append("")
    if en["disambiguated"]:
        lines.append("Name collision disambiguations (reserved SDK/Bindings type names or duplicate Rust enum simple names):")
        lines.append("")
        for item in en["disambiguated"]:
            lines.append(f"- `{item['rust_name']}` (`{_xml(item['type_id'])}`) -> `{item['public_name']}`")
        lines.append("")
    lines += [
        "| Public enum | Rust enum type | Variants |",
        "| --- | --- | ---: |",
    ]
    for entry in en["entries"]:
        lines.append(f"| `{entry['public_name']}` | `{_xml(entry['type_id'])}` | {len(entry['variants'])} |")
    lines += [
        "",
        "## Deferred spec accessors (not emitted)",
        "",
        "These rows remain `state=deferred` in the Rust spec and are intentionally absent from the public C# surface (never fake zeros).",
        "",
        "| Reason | Count |",
        "| --- | ---: |",
    ]
    for reason, count in report["deferred_reasons"].items():
        lines.append(f"| `{reason}` | {count} |")
    lines += [
        "",
        "## Accessor -> public member mapping",
        "",
        "| Accessor ID | Rust owner | Rust member | Kind | Resolver | C# public member | Status |",
        "| ---: | --- | --- | --- | --- | --- | --- |",
    ]
    for row in report["rows"]:
        status = row["status"]
        if status == "existing":
            status_text = "existing primary-handle member"
        elif status == "skipped":
            status_text = f"skipped: {row['reason']}"
        else:
            status_text = "emitted"
        sig = row["cs_signature"] or f"{row['cs_type']} {row['member']}"
        lines.append(
            f"| {row['accessor_id']} | `{_xml(row['owner'])}` | `{_xml(row['rust_name'])}` | {row['kind']} | `{row['root']}` | `{_xml(sig)}` | {status_text} |"
        )
    lines += [
        "",
        "## Generated files",
        "",
    ]
    for rel in files:
        lines.append(f"- `{rel}`")
    lines.append("")
    return "\n".join(lines)


def _build_outputs(
    spec_text: str,
    inventory: dict[str, Any],
    existing_outputs: dict[str, str] | None,
    repo_root: Path | str | None,
    *,
    include_rows: bool = False,
) -> tuple[dict[str, str], dict[str, Any]]:
    report = _plan_surface(spec_text, inventory, existing_outputs, repo_root)
    catalog: EnumCatalog = report.pop("_catalog")
    source = f"{SPEC_RELPATH}@{report['spec_digest']} + {INVENTORY_RELPATH}@{report['inventory_digest']}"
    outputs: dict[str, str] = {}
    outputs[f"{FULL_SURFACE_BINDINGS_RELDIR}/FullSurfaceBatch.g.cs"] = _emit_bindings_batch(source)
    outputs[f"{FULL_SURFACE_SDK_RELDIR}/FullSurfaceRuntime.g.cs"] = _emit_sdk_runtime(source)
    if catalog.entries:
        outputs[f"{FULL_SURFACE_SDK_RELDIR}/Enums.g.cs"] = _emit_enums_file(catalog, source)
    handle_info_by_handle = {info["handle"]: info for info in ROOT_OWNERS.values()}
    for h in report["handles"]:
        handle = h["handle"]
        info = handle_info_by_handle[handle]
        emitted_here = h["members"]
        if not emitted_here and info["flavor"] == "existing":
            continue
        outputs[f"{FULL_SURFACE_SDK_RELDIR}/{handle}.g.cs"] = _emit_handle_file(handle, h, info, source)
    files = sorted(outputs)
    outputs[COVERAGE_RELPATH] = _emit_coverage(report, files + [COVERAGE_RELPATH], source)
    if not include_rows:
        report = {k: v for k, v in report.items() if k != "rows"}
    return outputs, report


# ---------------------------------------------------------------------------
# Public API used by readmodel_gen.py and tests
# ---------------------------------------------------------------------------
def analyze_surface(
    spec_text: str,
    inventory: dict[str, Any],
    existing_outputs: dict[str, str] | None = None,
    repo_root: Path | str | None = None,
) -> dict[str, Any]:
    """Returns the deterministic full-surface plan/report without C# sources."""
    _, report = _build_outputs(spec_text, inventory, existing_outputs, repo_root, include_rows=True)
    return report


def render_full_surface(
    spec_text: str,
    inventory: dict[str, Any],
    existing_outputs: dict[str, str] | None = None,
    repo_root: Path | str | None = None,
) -> dict[str, str]:
    """Renders all full-surface generated outputs ({relpath: utf-8 text})."""
    outputs, _ = _build_outputs(spec_text, inventory, existing_outputs, repo_root)
    return outputs


def summarize_outputs(outputs: dict[str, str]) -> dict[str, Any]:
    """Reads the summary embedded in the generated coverage doc."""
    doc = outputs.get(COVERAGE_RELPATH, "")
    marker = re.search(r"<!-- full-surface-summary: (\{.*?\}) -->", doc)
    summary: dict[str, Any] = {}
    if marker:
        try:
            summary = json.loads(marker.group(1))
        except json.JSONDecodeError:
            summary = {}
    sdk_files = sorted(rel for rel in outputs if rel.startswith(FULL_SURFACE_SDK_RELDIR + "/"))
    bindings_files = sorted(rel for rel in outputs if rel.startswith(FULL_SURFACE_BINDINGS_RELDIR + "/"))
    return {
        "files": len(sdk_files) + len(bindings_files) + (1 if COVERAGE_RELPATH in outputs else 0),
        "sdk_files": len(sdk_files),
        "bindings_files": len(bindings_files),
        "implemented": int(summary.get("implemented", 0)),
        "emitted_property": int(summary.get("emitted_property", 0)),
        "emitted_method": int(summary.get("emitted_method", 0)),
        "satisfied_existing": int(summary.get("satisfied_existing", 0)),
        "skipped": int(summary.get("skipped", 0)),
        "owner_types": int(summary.get("owner_types", 0)),
        "enums_emitted": int(summary.get("enums_emitted", 0)),
    }


__all__ = [
    "COVERAGE_RELPATH",
    "FULL_SURFACE_BINDINGS_RELDIR",
    "FULL_SURFACE_SDK_RELDIR",
    "FullSurfaceGeneratorError",
    "EnumCatalog",
    "ROOT_OWNERS",
    "analyze_surface",
    "render_full_surface",
    "summarize_outputs",
]

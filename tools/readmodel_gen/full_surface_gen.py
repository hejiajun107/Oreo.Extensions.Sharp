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
    "TubeId": "ushort", "TiberiumTypeId": "byte",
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


def _param_cs_type(type_text: str, catalog: EnumCatalog) -> str | None:
    """Maps one Rust parameter/component type to its public C# type."""
    norm = str(type_text or "").strip()
    while norm.startswith("&"):
        inner = norm[1:].strip()
        if inner.startswith("'"):
            pieces = inner.split(None, 1)
            inner = pieces[1].strip() if len(pieces) > 1 else ""
        if inner.startswith("mut "):
            inner = inner[4:].strip()
        norm = inner
    if norm in _PARAM_CS_TYPES:
        return _PARAM_CS_TYPES[norm]
    if norm in ("String", "str", "&str"):
        return "string"
    if norm.startswith("Option<") and norm.endswith(">"):
        inner_cs = _param_cs_type(norm[len("Option<"):-1], catalog)
        return (inner_cs + "?") if inner_cs is not None else None
    leaf = norm.rsplit("::", 1)[-1] if "::" in norm else norm
    if leaf in _PARAM_CS_TYPES:
        return _PARAM_CS_TYPES[leaf]
    enum = catalog.resolve_semantic(norm)
    if enum is None and leaf != norm:
        enum = catalog.resolve_semantic(leaf)
    if enum is not None:
        return enum["public_name"]
    return None


def _encode_scalar_arg(expr: str, cs_type: str, encoding: str) -> tuple[str | None, str | None]:
    """Encodes one scalar/enum/wrapper/string expression as a netstring arg."""
    if encoding == "netstring:bool":
        if cs_type != "bool":
            return None, f"parameter-encoding-mismatch:{encoding}:{cs_type}"
        return f"FullSurfaceReads.Arg({expr})", None
    if encoding == "netstring:utf8":
        if cs_type != "string":
            return None, f"parameter-encoding-mismatch:{encoding}:{cs_type}"
        return f"FullSurfaceReads.Arg({expr})", None
    if encoding == "netstring:decimal" or encoding.startswith("netstring:decimal:") or encoding.startswith("netstring:enum-i64:"):
        if cs_type in ("ulong", "double", "float"):
            return f"FullSurfaceReads.Arg({expr})", None
        if cs_type in ("bool", "string"):
            return None, f"parameter-encoding-mismatch:{encoding}:{cs_type}"
        return f"FullSurfaceReads.Arg((long){expr})", None
    return None, f"unsupported-parameter-encoding:{encoding or 'missing'}"


def _resolve_params(accessor: dict[str, Any], catalog: EnumCatalog) -> tuple[list[dict[str, Any]] | None, str | None]:
    """Returns the encoded (non-automatic) C# parameters and their arg encoders.

    Supports scalar, enum/wrapper, string, tuple (netstring:tuple), Option<T>
    (netstring:option) and refs to enums/wrappers/str. Automatic port-rules
    arguments are omitted from both the C# signature and customArg.
    """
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

        if encoding == "netstring:tuple":
            components = enc.get("components") or enc.get("elements")
            if not isinstance(components, list) or not components:
                return None, f"tuple-missing-components:{ptype or 'missing'}"
            component_types: list[str] = []
            component_exprs: list[str] = []
            for cindex, comp in enumerate(components):
                comp = comp or {}
                ctype = str(comp.get("type") or "")
                cenc = str(comp.get("encoding") or enc.get("component_encoding") or "")
                ccs = _param_cs_type(ctype, catalog)
                if ccs is None:
                    return None, f"unsupported-parameter-type:{ctype or 'tuple-component'}"
                component_types.append(ccs)
                cexpr = f"{cs_name}.Item{cindex + 1}"
                expr, reason = _encode_scalar_arg(cexpr, ccs, cenc)
                if expr is None:
                    return None, reason or f"unsupported-parameter-encoding:{cenc or 'missing'}"
                component_exprs.append(expr)
            if len(component_types) == 1:
                cs_type = f"ValueTuple<{component_types[0]}>"
            else:
                cs_type = "(" + ", ".join(component_types) + ")"
            arg_expr = component_exprs[0] if len(component_exprs) == 1 else "string.Concat(" + ", ".join(component_exprs) + ")"
            resolved.append({
                "index": index, "rust_name": raw_name, "cs_name": cs_name,
                "rust_type": ptype, "cs_type": cs_type, "encoding": encoding,
                "arg_expr": arg_expr, "kind": "tuple",
            })
            continue

        if encoding == "netstring:option":
            inner_type = str(enc.get("inner_type") or "")
            inner_encoding = str(enc.get("inner_encoding") or "")
            inner_components = enc.get("components") or enc.get("inner_components")
            if isinstance(inner_components, list) and len(inner_components) == 1 and isinstance(inner_components[0], dict):
                inner_type = inner_type or str(inner_components[0].get("type") or "")
                inner_encoding = inner_encoding or str(inner_components[0].get("encoding") or "")
            if not inner_type and ptype.startswith("Option<") and ptype.endswith(">"):
                inner_type = ptype[len("Option<"):-1].strip()
            if not inner_type or not inner_encoding:
                return None, f"option-missing-inner:{ptype or 'missing'}"
            inner_cs = _param_cs_type(inner_type, catalog)
            if inner_cs is None:
                return None, f"unsupported-parameter-type:{inner_type or 'option-inner'}"
            cs_type = inner_cs + "?"
            if inner_cs == "string":
                some_expr, reason = _encode_scalar_arg(cs_name, inner_cs, inner_encoding)
                if some_expr is None:
                    return None, reason or f"unsupported-parameter-encoding:{inner_encoding or 'missing'}"
                arg_expr = f'({cs_name} is null ? "1:0" : string.Concat("1:1", {some_expr}))'
            else:
                some_expr, reason = _encode_scalar_arg(f"{cs_name}.Value", inner_cs, inner_encoding)
                if some_expr is None:
                    return None, reason or f"unsupported-parameter-encoding:{inner_encoding or 'missing'}"
                arg_expr = f'({cs_name}.HasValue ? string.Concat("1:1", {some_expr}) : "1:0")'
            resolved.append({
                "index": index, "rust_name": raw_name, "cs_name": cs_name,
                "rust_type": ptype, "cs_type": cs_type, "encoding": encoding,
                "arg_expr": arg_expr, "kind": "option",
            })
            continue

        cs_type = _param_cs_type(ptype, catalog)
        if cs_type is None:
            return None, f"unsupported-parameter-type:{ptype or 'missing'}"
        arg_expr, reason = _encode_scalar_arg(cs_name, cs_type, encoding)
        if arg_expr is None:
            return None, reason or f"unsupported-parameter-encoding:{encoding or 'missing'}"
        resolved.append({
            "index": index, "rust_name": raw_name, "cs_name": cs_name,
            "rust_type": ptype, "cs_type": cs_type, "encoding": encoding,
            "arg_expr": arg_expr,
        })
    return resolved, None


_VIEW_TYPE_CODECS = frozenset({"view", "sparse", "vec", "array", "tuple", "enum", "result"})
_VIEW_CODECS = frozenset({"view", "sparse", "string", "vec", "array", "tuple", "enum", "result"})


def _row_codec(a: dict[str, Any]) -> str:
    codec = a.get("codec")
    if isinstance(codec, dict):
        codec = codec.get("kind") or codec.get("codec") or codec.get("name")
    if codec is None or codec == "":
        return "scalar"
    return str(codec)


def _row_optional(a: dict[str, Any]) -> bool:
    if "optional" in a and a.get("optional") is not None:
        return bool(a.get("optional"))
    cs = a.get("cs_type")
    return isinstance(cs, str) and cs.endswith("?")


def _access_path_optional(a: dict[str, Any]) -> bool:
    """True when the live traversal crosses an optional getter/field step.

    Promoted inventory rows (and some derived roots) describe the receiver
    chain in ``access_path``; an optional step there legitimately yields host
    Missing for an otherwise non-Option leaf type.  Root public members must
    surface that as nullable/TryRead instead of a throwing non-nullable read.
    """
    steps = a.get("access_path")
    if isinstance(steps, list):
        for step in steps:
            if isinstance(step, dict) and step.get("optional") is True:
                return True
    return False


def _scalar_accessor_shape(effective: dict[str, Any]) -> dict[str, Any]:
    """Normalizes orthogonal optional/cs_type metadata into a scalar-row shape."""
    synth = dict(effective)
    cs = effective.get("cs_type")
    optional = _row_optional(effective)
    if isinstance(cs, str) and cs:
        base = cs[:-1] if cs.endswith("?") else cs
        synth["cs_type"] = base + ("?" if optional else "")
    return synth


def _view_int(value: Any, default: int = 0) -> int:
    try:
        return int(value)
    except (TypeError, ValueError):
        return default


class _ViewBuildError(Exception):
    pass


class _ViewRegistry:
    """Deterministic public view type-name allocator and emission list."""

    def __init__(self, reserved: set[str]) -> None:
        self.used = set(reserved)
        self.types: list[dict[str, Any]] = []

    def allocate_type(self, base: str) -> str:
        raw = re.sub(r"[^A-Za-z0-9_]", "", base.replace("@", "")) or "View"
        if not re.match(r"[A-Za-z_]", raw):
            raw = "View" + raw
        if raw in _CS_KEYWORDS:
            raw += "View"
        candidate = raw
        n = 2
        while candidate in self.used or candidate in _CS_KEYWORDS or candidate in _RESERVED_PUBLIC_TYPE_NAMES:
            candidate = f"{raw}{n}"
            n += 1
        self.used.add(candidate)
        return candidate


class _ViewPlanner:
    """Builds path-specific public view type descriptors from spec codec rows.

    A generated view type is tied to its accessor path: every leaf property
    reads the real derived/canonical child accessor id on the same root target.
    """

    def __init__(
        self,
        accessors_by_id: dict[int, dict[str, Any]],
        catalog: EnumCatalog,
        registry: _ViewRegistry,
        public_type_names: set[str],
    ) -> None:
        self.accessors_by_id = accessors_by_id
        self.catalog = catalog
        self.registry = registry
        self.public_type_names = public_type_names
        self.handle = ""
        self.target_kind = ""

    def build_root(self, effective: dict[str, Any], handle: str, member: str) -> dict[str, Any]:
        self.handle = handle
        self.target_kind = ROOT_OWNERS[handle_info_leaf(handle)]["target"]
        type_base = f"{handle}{member}" if member.endswith("View") else f"{handle}{member}View"
        node = self._build_node(effective, type_base=type_base, member_name=member, is_root=True)
        if node["codec"] == "string":
            return {
                "kind": "view:string", "codec": "string", "base": "string",
                "public_type": node["public_type"], "optional": node["optional"], "view_node": node,
            }
        return {
            "kind": "view:" + node["codec"], "codec": node["codec"], "base": node["type_name"],
            "public_type": node["public_type"], "optional": node["optional"], "view_node": node,
        }

    def _merge(self, desc: Any) -> dict[str, Any]:
        if isinstance(desc, int):
            row = self.accessors_by_id.get(desc)
            if row is None:
                raise _ViewBuildError(f"unknown-child-accessor:{desc}")
            return dict(row)
        if not isinstance(desc, dict):
            raise _ViewBuildError("invalid-child-descriptor")
        aid = desc.get("accessor_id")
        row = self.accessors_by_id.get(aid, {}) if isinstance(aid, int) else {}
        eff = dict(row)
        for key, value in desc.items():
            if value is None:
                continue
            if key in ("params", "param_encoding", "children") and not value and eff.get(key):
                continue
            eff[key] = value
        return eff

    def _raw_member_name(self, raw: str, index: int) -> str:
        raw = str(raw or "")
        if re.fullmatch(r"-?[0-9]+", raw):
            return f"Item{raw.lstrip('-')}"
        if raw:
            return _safe_pascal(raw)
        return f"Item{index}"

    def _attach_method_metadata(self, child: dict[str, Any], eff: dict[str, Any], role: str = "") -> None:
        is_method = role == "method" or bool(eff.get("params")) or str(eff.get("kind") or "") == "method"
        child["is_method"] = is_method
        child["params"] = []
        child["arg_expr"] = None
        if not is_method:
            return
        params_resolved, reason = _resolve_params(eff, self.catalog)
        if params_resolved is None:
            raise _ViewBuildError(reason or "unsupported-view-method-params")
        exprs = [p["arg_expr"] for p in params_resolved]
        arg_expr: str | None = None
        if len(exprs) == 1:
            arg_expr = exprs[0]
        elif len(exprs) > 1:
            arg_expr = "string.Concat(" + ", ".join(exprs) + ")"
        if arg_expr is None and bool(eff.get("custom_arg")):
            raise _ViewBuildError("view-method-custom-arg-without-encoded-parameter")
        child["params"] = params_resolved
        child["arg_expr"] = arg_expr

    def _assign_view_member_names(self, children: list[dict[str, Any]], type_name: str) -> None:
        reserved = set(_OBJECT_MEMBERS) | set(self.public_type_names) | {type_name}
        used: set[str] = set(reserved)
        for child in children:
            base = str(child.get("member_name") or "Value")
            base = base.replace("@", "")
            if not re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", base):
                base = "Value" + re.sub(r"[^A-Za-z0-9_]", "", base)
            if not base or base[0].isdigit():
                base = "Value" + base
            if base in _CS_KEYWORDS:
                base += "Value"
            name = base
            n = 2
            while name in used:
                name = f"{base}{n}"
                n += 1
            child["member_name"] = name
            used.add(name)

    def _build_node(self, effective: dict[str, Any], *, type_base: str, member_name: str = "", is_root: bool = False) -> dict[str, Any]:
        codec = _row_codec(effective)
        optional = _row_optional(effective)
        aid = effective.get("accessor_id")
        if not isinstance(aid, int) or aid < 0 or aid > 0xFFFFFFFF:
            raise _ViewBuildError("view-missing-accessor-id")
        if codec == "scalar":
            ret, reason = _resolve_return(_scalar_accessor_shape(effective), self.catalog)
            if ret is None:
                raise _ViewBuildError(reason or "unsupported-scalar-view-child")
            return {
                "codec": "scalar", "optional": bool(ret["optional"]), "accessor_id": aid,
                "public_type": ret["public_type"], "ret": ret, "member_name": member_name,
                "is_method": False, "params": [], "arg_expr": None,
            }
        if codec == "string":
            byte_id = effective.get("byte_accessor_id")
            if not isinstance(byte_id, int):
                raise _ViewBuildError("string-missing-byte-accessor")
            return {
                "codec": "string", "optional": optional, "accessor_id": aid,
                "byte_accessor_id": byte_id,
                "public_type": "string" + ("?" if optional else ""),
                "member_name": member_name, "is_method": False, "params": [], "arg_expr": None,
            }
        if codec not in _VIEW_TYPE_CODECS:
            raise _ViewBuildError(f"unsupported-view-codec:{codec}")
        type_name = self.registry.allocate_type(type_base)
        node: dict[str, Any] = {
            "codec": codec, "optional": optional, "accessor_id": aid,
            "type_name": type_name, "public_type": type_name + ("?" if optional else ""),
            "member_name": member_name, "is_root": is_root,
            "handle": self.handle, "target_kind": self.target_kind,
            "is_method": False, "params": [], "arg_expr": None,
        }
        if codec in ("view", "sparse"):
            raw_children = effective.get("children") or []
            if not isinstance(raw_children, list):
                raise _ViewBuildError("view-invalid-children")
            children: list[dict[str, Any]] = []
            for index, desc in enumerate(raw_children):
                eff = self._merge(desc)
                raw_name = str(desc.get("name", eff.get("name") or index)) if isinstance(desc, dict) else str(eff.get("name") or index)
                role = str(desc.get("role") or eff.get("role") or "field") if isinstance(desc, dict) else "field"
                cname = self._raw_member_name(raw_name, index)
                child = self._build_node(eff, type_base=f"{type_name}{cname}View", member_name=cname)
                self._attach_method_metadata(child, eff, role)
                child["role"] = role
                children.append(child)
            self._assign_view_member_names(children, type_name)
            node["children"] = children
            node["presence_id"] = aid
            self.registry.types.append(node)
            return node
        if codec == "vec":
            item_codec_raw = effective.get("item_codec")
            item_codec = str(item_codec_raw or "")
            raw_children = effective.get("children") or []
            has_item_fields = isinstance(raw_children, list) and any(
                isinstance(desc, dict) and desc.get("role") in ("item_field", "item_view")
                for desc in raw_children
            )
            if item_codec == "view" or (
                not item_codec
                and (has_item_fields or not isinstance(effective.get("item_accessor_id"), int))
            ):
                item_type_name = self.registry.allocate_type(f"{type_name}ItemView")
                item_node: dict[str, Any] = {
                    "codec": "view", "optional": False, "accessor_id": None,
                    "type_name": item_type_name, "public_type": item_type_name,
                    "member_name": "Item", "indexed_item": True, "presence_id": None,
                    "handle": self.handle, "target_kind": self.target_kind,
                }
                children: list[dict[str, Any]] = []
                if not isinstance(raw_children, list):
                    raise _ViewBuildError("vec-invalid-children")
                for index, desc in enumerate(raw_children):
                    eff = self._merge(desc)
                    raw_name = str(desc.get("name", eff.get("name") or index)) if isinstance(desc, dict) else str(eff.get("name") or index)
                    cname = self._raw_member_name(raw_name, index)
                    child = self._build_node(eff, type_base=f"{item_type_name}{cname}View", member_name=cname)
                    child["indexed"] = True
                    child["is_method"] = False
                    child["params"] = []
                    child["arg_expr"] = None
                    children.append(child)
                self._assign_view_member_names(children, item_type_name)
                item_node["children"] = children
                self.registry.types.append(item_node)
                node["item_node"] = item_node
                node["item_public_type"] = item_type_name
                node["item_is_view"] = True
            elif item_codec == "string":
                raw_children = effective.get("children") or []
                item_len_id = effective.get("item_accessor_id")
                item_byte_id = effective.get("byte_accessor_id")
                if not isinstance(item_byte_id, int):
                    item_byte_id = effective.get("item_byte_accessor_id")
                if isinstance(raw_children, list):
                    for desc in raw_children:
                        if not isinstance(desc, dict):
                            continue
                        role = str(desc.get("role") or "")
                        if role == "item" and isinstance(desc.get("accessor_id"), int):
                            item_len_id = desc["accessor_id"]
                        elif role == "item_byte" and isinstance(desc.get("accessor_id"), int):
                            item_byte_id = desc["accessor_id"]
                if not isinstance(item_len_id, int) or not isinstance(item_byte_id, int):
                    raise _ViewBuildError("vec-string-missing-item-accessor")
                semantic = str(effective.get("semantic") or "")
                inner_semantic = semantic
                if inner_semantic.startswith("Option<") and inner_semantic.endswith(">"):
                    inner_semantic = inner_semantic[len("Option<"):-1]
                item_optional = (
                    bool(effective.get("item_optional"))
                    or str(effective.get("item_cs_type") or "").endswith("?")
                    or "Option<" in inner_semantic
                )
                item_str = "string" + ("?" if item_optional else "")
                node["item_node"] = {
                    "codec": "string", "optional": item_optional, "accessor_id": item_len_id,
                    "byte_accessor_id": item_byte_id, "public_type": item_str,
                    "indexed": True, "is_method": False, "params": [], "arg_expr": None,
                }
                node["item_public_type"] = item_str
                node["item_is_view"] = False
                node["item_is_string"] = True
            else:
                if item_codec not in ("scalar", ""):
                    raise _ViewBuildError(f"unsupported-vec-item-codec:{item_codec}")
                item_id = effective.get("item_accessor_id")
                if not isinstance(item_id, int):
                    raise _ViewBuildError("vec-missing-item-accessor")
                item_eff = {
                    "codec": "scalar", "accessor_id": item_id,
                    "cs_type": effective.get("item_cs_type") or "int",
                    "semantic": str(effective.get("item_semantic") or ""),
                    "optional": bool(effective.get("item_optional")),
                }
                ret, reason = _resolve_return(_scalar_accessor_shape(item_eff), self.catalog)
                if ret is None:
                    raise _ViewBuildError(reason or "unsupported-vec-item-scalar")
                node["item_node"] = {
                    "codec": "scalar", "optional": bool(ret["optional"]), "accessor_id": item_id,
                    "public_type": ret["public_type"], "ret": ret, "indexed": True,
                    "is_method": False, "params": [], "arg_expr": None,
                }
                node["item_public_type"] = ret["public_type"]
                node["item_is_view"] = False
            node["item_codec"] = item_codec
            self.registry.types.append(node)
            return node
        if codec in ("array", "tuple"):
            raw_children = effective.get("children") or []
            if not isinstance(raw_children, list):
                raise _ViewBuildError(f"{codec}-invalid-children")
            children = []
            for index, desc in enumerate(raw_children):
                eff = self._merge(desc)
                cname = f"Item{index}" if codec == "array" else f"Item{index + 1}"
                child = self._build_node(eff, type_base=f"{type_name}{cname}View", member_name=cname)
                child["index"] = index
                child["member_name"] = cname
                child["is_method"] = False
                child["params"] = []
                child["arg_expr"] = None
                children.append(child)
            node["children"] = children
            node["expected_count"] = len(children)
            self.registry.types.append(node)
            return node
        if codec in ("enum", "result"):
            raw_variants = effective.get("variants") or []
            variants: list[dict[str, Any]] = []
            if isinstance(raw_variants, list):
                for variant in raw_variants:
                    if not isinstance(variant, dict):
                        continue
                    variants.append({
                        "name": str(variant.get("name") or ""),
                        "discriminant": _view_int(variant.get("discriminant"), len(variants)),
                    })
            payload_specs: list[tuple[dict[str, Any], str, Any, int, Any]] = []
            raw_children = effective.get("children") or []
            if isinstance(raw_children, list) and raw_children:
                for index, desc in enumerate(raw_children):
                    eff = self._merge(desc)
                    vname = str((desc.get("variant") if isinstance(desc, dict) and desc.get("variant") is not None else eff.get("variant")) or "")
                    vidx = desc.get("variant_index", eff.get("variant_index")) if isinstance(desc, dict) else eff.get("variant_index")
                    payload_specs.append((eff, vname, vidx, index, desc))
            else:
                for vidx, variant in enumerate(raw_variants if isinstance(raw_variants, list) else []):
                    if not isinstance(variant, dict):
                        continue
                    vname = str(variant.get("name") or "")
                    for pidx, payload in enumerate(variant.get("payload") or []):
                        if not isinstance(payload, dict):
                            continue
                        payload_specs.append((self._merge(payload), vname, vidx, pidx, payload))
            if not variants and payload_specs:
                seen_variants: dict[str, int] = {}
                for _eff, vname, _vidx, _pidx, _desc in payload_specs:
                    if vname and vname not in seen_variants:
                        seen_variants[vname] = len(seen_variants)
                        variants.append({"name": vname, "discriminant": seen_variants[vname]})
            payloads: list[dict[str, Any]] = []
            for eff, vname, vidx, pidx, desc in payload_specs:
                raw_name = str((desc.get("name") if isinstance(desc, dict) and desc.get("name") is not None else eff.get("name")) or pidx)
                base_name = self._raw_member_name(raw_name, pidx)
                vprefix = _safe_pascal(vname) or f"Variant{_view_int(vidx, pidx)}"
                if codec == "result":
                    base_name = vprefix + base_name
                # Payload accessors return data only for the active variant and
                # host Missing for every other variant: expose nullable payload
                # members so inactive branches surface as null instead of throws.
                payload_eff = dict(eff)
                payload_eff["optional"] = True
                pnode = self._build_node(payload_eff, type_base=f"{type_name}{vprefix}{base_name}View", member_name=base_name)
                pnode["payload_raw_name"] = raw_name
                pnode["variant"] = vname
                pnode["variant_index"] = _view_int(vidx, 0)
                pnode["is_method"] = False
                pnode["params"] = []
                pnode["arg_expr"] = None
                payloads.append(pnode)
            used = set(_OBJECT_MEMBERS) | set(self.public_type_names) | {type_name, "Discriminant", "Variant"}
            counts = collections.Counter(str(p.get("member_name") or "Value") for p in payloads)
            for payload in payloads:
                base = str(payload.get("member_name") or "Value").replace("@", "")
                if counts[base] > 1 or base in used:
                    vprefix = _safe_pascal(str(payload.get("variant") or "")) or f"Variant{payload['variant_index']}"
                    base = vprefix + base
                if not re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", base) or base[0].isdigit():
                    base = "Value" + re.sub(r"[^A-Za-z0-9_]", "", base)
                if base in _CS_KEYWORDS:
                    base += "Value"
                name = base
                n = 2
                while name in used:
                    name = f"{base}{n}"
                    n += 1
                payload["member_name"] = name
                used.add(name)
            node["variants"] = variants
            node["payloads"] = payloads
            node["presence_id"] = aid
            self.registry.types.append(node)
            return node
        raise _ViewBuildError(f"unsupported-view-codec:{codec}")  # pragma: no cover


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
            "satisfied_existing": 0, "skipped": 0, "helper": 0, "promoted": 0, "root_owner": "",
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
    accessors_by_id: dict[int, dict[str, Any]] = {
        a["accessor_id"]: a
        for a in implemented
        if isinstance(a.get("accessor_id"), int)
    }
    view_registry = _ViewRegistry(public_type_names)
    view_planner = _ViewPlanner(accessors_by_id, catalog, view_registry, public_type_names)
    # Phase3 promoted inventory rows whose referenced derived implementation is
    # already an exposed public member: alias them to that public member instead
    # of emitting a duplicate top-level member. Promoted rows whose target is a
    # helper-only derived row are emitted as normal public members below.
    promoted_alias_targets: set[int] = set()
    for _a in implemented:
        _pid = _a.get("promoted_from_accessor_id")
        if not isinstance(_pid, int):
            continue
        _target = accessors_by_id.get(_pid)
        if (
            _target is not None
            and _target.get("derived") is True
            and _target.get("exposed") is True
            and _target.get("state") == "implemented"
        ):
            promoted_alias_targets.add(_pid)
    promoted_aliases: dict[int, int] = {}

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
        derived = bool(a.get("derived"))
        exposed = bool(a["exposed"]) if "exposed" in a and a.get("exposed") is not None else not derived
        codec = _row_codec(a)
        base_row: dict[str, Any] = {
            "accessor_id": aid if isinstance(aid, int) else -1,
            "key": key, "owner": owner_id, "owner_name": owner_name,
            "rust_name": rust_name, "kind": kind, "root": str(a.get("root") or ""),
            "spec_order": order, "is_method": is_method,
            "derived": derived, "exposed": exposed, "codec": codec,
            "origin_accessor_id": a.get("origin_accessor_id"),
            "parent_accessor_id": a.get("parent_accessor_id"),
            "promoted_from_accessor_id": a.get("promoted_from_accessor_id"),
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
        promoted_from = a.get("promoted_from_accessor_id")
        if isinstance(promoted_from, int) and promoted_from in promoted_alias_targets:
            row = dict(base_row)
            row.update({
                "handle": handle, "member": "", "member_kind": "alias",
                "cs_type": "", "cs_signature": "", "status": "promoted",
                "reason": "promoted-from-derived-exposed",
                "promoted_alias_of": promoted_from,
            })
            rows_by_order[order] = row
            promoted_aliases[order] = promoted_from
            hinfo["promoted"] += 1
            continue
        if derived and not exposed:
            # Helper-only derived row (indexed byte/item or view leaf): has a
            # real Rust arm but is never emitted as a public handle member.
            row = dict(base_row)
            row.update({
                "handle": handle, "member": "", "member_kind": "helper",
                "cs_type": "", "cs_signature": "", "status": "helper", "reason": "view-helper",
            })
            rows_by_order[order] = row
            hinfo["helper"] += 1
            continue
        explicit_member = str(a.get("member_name") or "") if derived else ""
        if explicit_member:
            explicit_member = explicit_member.lstrip("@")
            member = explicit_member if re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", explicit_member) else _safe_pascal(explicit_member)
            member = _cs_ident(member, _safe_pascal(rust_name))
        else:
            member = _preferred_member_name(handle, a)
        # Never let a generated member shadow a public Oreo.Extensions type
        # name inside its own handle (e.g. Techno.VeterancyRank shadowing the
        # enum type used by handwritten TypedApi code, or ObjectType.PipScale
        # shadowing the enum returned by that property). Existing primary
        # handle members are kept as-is and reported as satisfied instead.
        if member not in existing.get(handle, set()) and member in public_type_names:
            member = member + ("Method" if is_method else "Value")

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

        # Root public members must propagate optionality of any intermediate
        # traversal step (e.g. promoted rows whose access_path crosses `?`).
        root_optional = (
            _row_optional(a)
            or _access_path_optional(a)
            or str(a.get("cs_type") or "").endswith("?")
        )
        if codec != "scalar":
            view_effective = dict(a)
            view_effective["optional"] = root_optional
            candidates.append({
                "order": order, "base_row": base_row, "handle": handle, "member": member,
                "preferred": member, "is_method": is_method, "orig_kind": kind,
                "ret": None, "params": param_plan, "arg_expr": arg_expr,
                "path_member": _path_member_name(a),
                "view_candidate": True, "view_effective": view_effective, "codec": codec,
            })
            continue
        scalar_shape = dict(a)
        scalar_shape["optional"] = root_optional
        ret, ret_reason = _resolve_return(_scalar_accessor_shape(scalar_shape), catalog)
        if ret is None:
            skip_row(ret_reason or "unsupported-return", handle, member)
            continue
        if is_method and ret["kind"] == "void" and ret["optional"]:
            skip_row("invalid-nullable-void", handle, member)
            continue

        candidates.append({
            "order": order, "base_row": base_row, "handle": handle, "member": member,
            "preferred": member, "is_method": is_method, "orig_kind": kind,
            "ret": ret, "params": param_plan, "arg_expr": arg_expr,
            "path_member": _path_member_name(a),
            "view_candidate": False,
        })

    # Composite/string view rows that collide with an existing scalar primary
    # handle member are NOT dropped: the existing scalar member stays, and the
    # new view member gets a deterministic View/Text suffix.
    view_reserved: dict[str, set[str]] = collections.defaultdict(set)
    for cand in candidates:
        if cand.get("_finalized") or not cand.get("view_candidate"):
            continue
        handle = cand["handle"]
        if cand["preferred"] not in existing.get(handle, set()):
            continue
        suffix = "Text" if cand.get("codec") == "string" else "View"
        base = cand["preferred"] + suffix
        trial = base
        n = 2
        forbidden = existing.get(handle, set()) | public_type_names | view_reserved[handle] | {handle}
        while trial in forbidden or trial in _CS_KEYWORDS:
            trial = f"{base}{n}"
            n += 1
        cand["preferred"] = trial
        cand["member"] = trial
        view_reserved[handle].add(trial)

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
            "cs_type": (cand.get("ret") or {}).get("public_type", ""), "cs_signature": "",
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
                if not cand["is_method"] and not cand.get("view_candidate"):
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
            if pref not in property_names[handle] and sig not in method_sigs[(handle, pref)] and pref not in _CS_KEYWORDS and pref != handle:
                chosen = pref
            else:
                chosen = free_method_name(handle, pref, cand["base_row"]["accessor_id"], sig)
            cand["member"] = chosen
            used_names[handle].add(chosen)
            method_sigs[(handle, chosen)].add(sig)

    # ---- Phase 3: materialize rows/groups deterministically.
    for cand in sorted(candidates, key=lambda c: c["order"]):
        if cand.get("_finalized") or not cand.get("view_candidate"):
            continue
        try:
            cand["ret"] = view_planner.build_root(cand["view_effective"], cand["handle"], cand["member"])
        except _ViewBuildError as exc:
            member_skip(cand, str(exc))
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

    # Resolve promoted aliases now that every target row has its final public
    # member/signature; aliases reuse the target's public member and idempotent
    # coverage mapping without adding a duplicate top-level member.
    row_by_accessor = {r["accessor_id"]: r for r in rows_by_order.values()}
    for alias_order, target_id in promoted_aliases.items():
        alias_row = rows_by_order[alias_order]
        target_row = row_by_accessor.get(target_id)
        if target_row is not None and target_row.get("status") in ("emitted", "existing"):
            alias_row.update({
                "member": target_row["member"],
                "member_kind": target_row["member_kind"],
                "cs_type": target_row["cs_type"],
                "cs_signature": target_row["cs_signature"],
                "status": "promoted",
                "reason": "promoted-from-derived-exposed",
                "promoted_alias_of": target_id,
            })
        else:
            alias_row.update({"status": "skipped", "reason": "promoted-target-unavailable"})
            skipped.append({
                "accessor_id": alias_row["accessor_id"], "key": alias_row["key"],
                "handle": alias_row["handle"], "reason": "promoted-target-unavailable",
            })
            handles[alias_row["handle"]]["promoted"] -= 1
            handles[alias_row["handle"]]["skipped"] += 1
    rows = [rows_by_order[o] for o in sorted(rows_by_order)]
    for h in handles.values():
        h["members"].sort(key=lambda r: r["spec_order"])
        h["owners"] = sorted(h["owners"])
        h["nested_owners"] = sorted(h["nested_owners"])

    emitted_property = sum(h["emitted_property"] for h in handles.values())
    emitted_method = sum(h["emitted_method"] for h in handles.values())
    satisfied_existing = sum(h["satisfied_existing"] for h in handles.values())
    helper_only = sum(h["helper"] for h in handles.values())
    promoted_alias = sum(h["promoted"] for h in handles.values())
    skipped_count = len(skipped)
    _require(
        emitted_property + emitted_method + satisfied_existing + helper_only + promoted_alias + skipped_count == len(implemented),
        f"full-surface accounting mismatch: {emitted_property}+{emitted_method}+{satisfied_existing}+{helper_only}+{promoted_alias}+{skipped_count} != {len(implemented)}",
    )
    _require(len(rows) == len(implemented), "full-surface row count mismatch")
    deferred_reasons = collections.Counter(str(a.get("reason") or "deferred") for a in deferred)
    root_owner_types = sorted({h["root_owner"] for h in handles.values() if h["root_owner"]})
    nested_owner_types = sorted({o for h in handles.values() for o in h["nested_owners"]})
    derived_rows = sum(1 for a in implemented if a.get("derived"))
    exposed_derived = sum(1 for a in implemented if a.get("derived") and a.get("exposed"))
    promoted_rows_total = sum(1 for a in implemented if a.get("promoted_from_accessor_id"))
    promoted_emitted = sum(
        1 for r in rows
        if r.get("status") == "emitted" and r.get("promoted_from_accessor_id") is not None
    )
    view_members_total = sum(1 for t in view_registry.types if t.get("codec") == "view")
    view_type_summaries = [
        {
            "type_name": t.get("type_name"), "codec": t.get("codec"),
            "optional": bool(t.get("optional")), "handle": t.get("handle", ""),
            "member_count": (
                len(t.get("children", [])) if t.get("codec") == "view"
                else len(t.get("children", [])) if t.get("codec") in ("array", "tuple")
                else len(t.get("payloads", [])) if t.get("codec") == "enum"
                else (1 if t.get("codec") == "vec" else 0)
            ),
            "indexed_item": bool(t.get("indexed_item")),
        }
        for t in view_registry.types
    ]
    report: dict[str, Any] = {
        "spec_schema": spec.get("schema"),
        "spec_revision": spec.get("spec_revision", 1),
        "extensions": list(spec.get("extensions") or []),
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
            "helper_only": helper_only,
            "promoted_alias": promoted_alias,
            "promoted_emitted": promoted_emitted,
            "promoted_rows": promoted_rows_total,
            "derived_rows": derived_rows,
            "exposed_derived": exposed_derived,
            "view_types": len(view_registry.types),
            "view_members": view_members_total,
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
        "view_types": view_type_summaries,
        "_catalog": catalog,
        "_view_registry": view_registry,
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


def _target_factory_expr(handle: str) -> str:
    target = ROOT_OWNERS[handle_info_leaf(handle)]["target"]
    if target == "subject":
        return f'FullSurfaceTarget.ForSubject(Subject, "{handle}")'
    if target == "type_hash":
        return f'FullSurfaceTarget.ForTypeHash(_typeNameHash, "{handle}")'
    if target == "cell":
        return "FullSurfaceTarget.ForCell(X, Y)"
    if target == "house":
        return "FullSurfaceTarget.ForHouse(Index, IsBound)"
    return "FullSurfaceTarget.Ambient"


def _combine_args_expr(parts: list[str | None]) -> str | None:
    exprs = [part for part in parts if part]
    if not exprs:
        return None
    expr = str(exprs[0])
    for part in exprs[1:]:
        expr = f"FullSurfaceReads.CombineArgs({expr}, {part})"
    return expr


def _effective_arg_expr(node: dict[str, Any], prefix: str | None = "_customArg") -> str | None:
    exprs: list[str | None] = []
    if prefix:
        exprs.append(prefix)
    arg = node.get("arg_expr")
    if arg:
        exprs.append(str(arg))
    if node.get("indexed"):
        exprs.append("FullSurfaceReads.Arg((ulong)_index)")
    return _combine_args_expr(exprs)


def _target_read_call(target_expr: str, accessor_id: Any, arg_expr: str | None) -> str:
    return f"{target_expr}.Read({accessor_id}u" + (f", {arg_expr}" if arg_expr else "") + ")"


def _view_arm_lines(
    node: dict[str, Any],
    read_expr: str,
    optional: bool,
    operation: str,
    ctor_target: str = "_target",
    ctor_custom_arg: str = "null",
) -> list[str]:
    codec = node["codec"]
    lines = [f"var __fullSurfaceSlot = {read_expr};"]
    if codec in ("view", "sparse"):
        if optional:
            lines.append(f'bool? __present = FullSurfaceReads.TryReadBool(__fullSurfaceSlot, "{operation}");')
            lines.append("if (__present != true) return null;")
        else:
            lines.append(
                f'if (!FullSurfaceReads.ReadBool(__fullSurfaceSlot, "{operation}")) '
                f'throw new InvalidOperationException("{operation} failed: the view presence marker was not true.");'
            )
    elif codec in ("vec", "array", "tuple"):
        if optional:
            lines.append(f'ulong? __countValue = FullSurfaceReads.TryReadU64(__fullSurfaceSlot, "{operation}");')
            lines.append("if (__countValue is null) return null;")
            lines.append("ulong __count = __countValue.GetValueOrDefault();")
        else:
            lines.append(f'ulong __count = FullSurfaceReads.ReadU64(__fullSurfaceSlot, "{operation}");')
        if codec in ("array", "tuple"):
            expected = node.get("expected_count", 0)
            lines.append(
                f'if (__count != {expected}UL) throw new InvalidOperationException($"'
                f'{operation} failed: expected {expected} components but the provider returned {{__count}}.");'
            )
    elif codec in ("enum", "result"):
        if optional:
            lines.append(f'long? __tag = FullSurfaceReads.TryReadI64(__fullSurfaceSlot, "{operation}");')
            lines.append("if (__tag is null) return null;")
        else:
            lines.append(f'_ = FullSurfaceReads.ReadI64(__fullSurfaceSlot, "{operation}");')
    else:  # pragma: no cover - callers handle string separately
        raise AssertionError(f"unexpected view codec {codec}")
    lines.append(f"return new {node['type_name']}({ctor_target}, {ctor_custom_arg});")
    return lines


def _emit_view_root_member(row: dict[str, Any]) -> list[str]:
    handle = row["handle"]
    member = row["member"]
    ret = row["return"]
    node = ret["view_node"]
    codec = node["codec"]
    optional = bool(ret.get("optional"))
    is_method = row["member_kind"] == "method"
    params = row.get("params") or []
    arg_expr = row.get("arg_expr")
    operation = f"{handle}.{member}"
    lines: list[str] = [
        f"    /// <summary>Generated live full-surface {codec} view for Rust accessor <c>{_xml(row['key'])}</c> "
        f"({_xml(row['kind'])} on <c>{_xml(row['owner'])}</c>; resolver <c>{_xml(row['root'])}</c>; accessor id "
        f"<c>{row['accessor_id']}</c>). The view reads live leaf accessors on the same target at every access point and is never cached.</summary>"
    ]
    if is_method:
        args = ", ".join(f"{p['cs_type']} {p['cs_name']}" for p in params)
        lines.append(f"    public {ret['public_type']} {member}({args})")
        lines.append("    {")
        if arg_expr is not None:
            lines.append(f"        string? customArg = {arg_expr};")
        body: list[str] = [f"var __target = {_target_factory_expr(handle)};"]
        if codec == "string":
            helper = "TryReadString" if optional else "ReadString"
            suffix = ", customArg" if arg_expr is not None else ""
            body.append(
                f'return FullSurfaceReads.{helper}(__target, {node["accessor_id"]}u, '
                f'{node["byte_accessor_id"]}u, "{operation}"{suffix});'
            )
        elif codec in _VIEW_TYPE_CODECS:
            read = _target_read_call("__target", node["accessor_id"], "customArg" if arg_expr is not None else None)
            body.extend(
                _view_arm_lines(
                    node, read, optional, operation, "__target",
                    "customArg" if arg_expr is not None else "null",
                )
            )
        lines.extend("        " + line for line in body)
        lines.append("    }")
        return lines
    lines.append(f"    public {ret['public_type']} {member}")
    lines.append("    {")
    lines.append("        get")
    lines.append("        {")
    body = [f"var __target = {_target_factory_expr(handle)};"]
    if codec == "string":
        helper = "TryReadString" if optional else "ReadString"
        body.append(
            f'return FullSurfaceReads.{helper}(__target, {node["accessor_id"]}u, '
            f'{node["byte_accessor_id"]}u, "{operation}");'
        )
    elif codec in _VIEW_TYPE_CODECS:
        read = _target_read_call("__target", node["accessor_id"], None)
        body.extend(_view_arm_lines(node, read, optional, operation, "__target", "null"))
    lines.extend("            " + line for line in body)
    lines.append("        }")
    lines.append("    }")
    return lines


def _emit_child_member(node: dict[str, Any], type_name: str, member_override: str | None = None) -> list[str]:
    """Emits one generated member inside a view struct (property or method)."""
    name = member_override or str(node.get("member_name") or "Value")
    codec = node["codec"]
    is_method = bool(node.get("is_method"))
    params = node.get("params") or []
    local_arg_expr = node.get("arg_expr") if is_method else None
    effective_arg = None if is_method else _effective_arg_expr(node)
    operation = f"{type_name}.{name}"
    public_type = node["public_type"]
    lines = [
        f"    /// <summary>Generated live view member for accessor id <c>{node.get('accessor_id')}</c> "
        f"({_xml(codec)}); reads live through the same root target and inherited encoded parent arguments.</summary>"
    ]

    if is_method:
        args = ", ".join(f"{p['cs_type']} {p['cs_name']}" for p in params)
        lines.append(f"    public {public_type} {name}({args})")
        lines.append("    {")
        if local_arg_expr is not None:
            lines.append(f"        string? customArg = FullSurfaceReads.CombineArgs(_customArg, {local_arg_expr});")
        else:
            lines.append("        string? customArg = _customArg;")
        if codec == "scalar":
            read = _target_read_call("_target", node["accessor_id"], "customArg")
            lines.append(f"        var __fullSurfaceSlot = {read};")
            lines.append(f"        {_decode_expr(node['ret'], operation)}")
        elif codec == "string":
            helper = "TryReadString" if node.get("optional") else "ReadString"
            lines.append(
                f'        return FullSurfaceReads.{helper}(_target, {node["accessor_id"]}u, '
                f'{node["byte_accessor_id"]}u, "{operation}", customArg);'
            )
        elif codec in _VIEW_TYPE_CODECS:
            read = _target_read_call("_target", node["accessor_id"], "customArg")
            lines.extend(
                "        " + line
                for line in _view_arm_lines(
                    node, read, bool(node.get("optional")), operation, "_target", "customArg"
                )
            )
        else:
            raise AssertionError(f"unexpected method child codec {codec}")
        lines.append("    }")
        return lines

    lines.append(f"    public {public_type} {name}")
    lines.append("    {")
    lines.append("        get")
    lines.append("        {")
    if codec == "scalar":
        read = _target_read_call("_target", node["accessor_id"], effective_arg)
        lines.append(f"            var __fullSurfaceSlot = {read};")
        lines.append(f"            {_decode_expr(node['ret'], operation)}")
    elif codec == "string":
        helper = "TryReadString" if node.get("optional") else "ReadString"
        lines.append(
            f'            return FullSurfaceReads.{helper}(_target, {node["accessor_id"]}u, '
            f'{node["byte_accessor_id"]}u, "{operation}", _customArg);'
        )
    elif codec in _VIEW_TYPE_CODECS:
        inherited_arg = effective_arg if effective_arg is not None else "_customArg"
        read = _target_read_call("_target", node["accessor_id"], inherited_arg)
        lines.extend(
            "            " + line
            for line in _view_arm_lines(
                node, read, bool(node.get("optional")), operation, "_target", inherited_arg
            )
        )
    else:  # pragma: no cover
        raise AssertionError(f"unexpected child codec {codec}")
    lines.append("        }")
    lines.append("    }")
    return lines


def _emit_view_type(node: dict[str, Any]) -> list[str]:
    type_name = node["type_name"]
    codec = node["codec"]
    lines: list[str] = [
        f"/// <summary>Generated public view type for <c>{_xml(codec)}</c> accessor path on "
        f"<see cref=\"{_xml(node.get('handle') or '')}\"/>; leaf members read live child accessor ids through one shared target and never cache values.</summary>",
        f"public readonly partial struct {type_name}",
        "{",
    ]
    if node.get("indexed_item"):
        lines += [
            "    private readonly FullSurfaceTarget _target;",
            "    private readonly string? _customArg;",
            "    private readonly int _index;",
            "",
            f"    internal {type_name}(FullSurfaceTarget target, string? customArg, int index)",
            "    {",
            "        _target = target;",
            "        _customArg = customArg;",
            "        _index = index;",
            "    }",
            "",
        ]
    else:
        lines += [
            "    private readonly FullSurfaceTarget _target;",
            "    private readonly string? _customArg;",
            "",
            f"    internal {type_name}(FullSurfaceTarget target, string? customArg)",
            "    {",
            "        _target = target;",
            "        _customArg = customArg;",
            "    }",
            "",
        ]
    if codec in ("view", "sparse"):
        for child in node.get("children") or []:
            lines.extend(_emit_child_member(child, type_name))
            lines.append("")
        if not node.get("children"):
            lines.append("")
    elif codec == "vec":
        item_type = node["item_public_type"]
        item_node = node["item_node"]
        lines += [
            "    /// <summary>Live element count read from the vector length arm.</summary>",
            "    public int Count",
            "    {",
            "        get",
            "        {",
            f'            var __fullSurfaceSlot = _target.Read({node["accessor_id"]}u, _customArg);',
            f'            return FullSurfaceReads.ToCount(FullSurfaceReads.ReadU64(__fullSurfaceSlot, "{type_name}.Count"), "{type_name}.Count");',
            "        }",
            "    }",
            "",
            "    /// <summary>Alias for <see cref=\"Count\"/>.</summary>",
            "    public int Length => Count;",
            "",
            "    /// <summary>True when the vector is empty.</summary>",
            "    public bool IsEmpty => Count == 0;",
            "",
            "    /// <summary>Live indexed element read; out-of-range indexes throw.</summary>",
            f"    public {item_type} this[int index]",
            "    {",
            "        get",
            "        {",
            f'            if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));',
        ]
        if node.get("item_is_view"):
            lines.append(f"            return new {item_type}(_target, _customArg, index);")
        elif node.get("item_is_string"):
            item_str_node = node["item_node"]
            item_helper = "TryReadIndexedString" if item_str_node.get("optional") else "ReadIndexedString"
            lines.append("            string? __itemBase = FullSurfaceReads.CombineArgs(_customArg, FullSurfaceReads.Arg((ulong)index));")
            lines.append(
                f'            return FullSurfaceReads.{item_helper}(_target, {item_str_node["accessor_id"]}u, '
                f'{item_str_node["byte_accessor_id"]}u, __itemBase, __itemBase, "{type_name}.this");'
            )
        else:
            index_arg = "FullSurfaceReads.CombineArgs(_customArg, FullSurfaceReads.Arg((ulong)index))"
            read = _target_read_call("_target", item_node["accessor_id"], index_arg)
            lines.append(f"            var __fullSurfaceSlot = {read};")
            lines.append(f"            {_decode_expr(item_node['ret'], type_name + '.this')}")
        lines += [
            "        }",
            "    }",
            "",
            "    /// <summary>Materializes all live elements into a new array.</summary>",
            f"    public {item_type}[] ToArray()",
            "    {",
            "        int count = Count;",
            f"        {item_type}[] result = new {item_type}[count];",
            "        for (int index = 0; index < count; index++) result[index] = this[index];",
            "        return result;",
            "    }",
            "",
        ]
    elif codec == "array":
        children = node.get("children") or []
        n = len(children)
        elem_type = children[0]["public_type"] if children else "object"
        lines += [
            "    /// <summary>Fixed array length.</summary>",
            f"    public int Length => {n};",
            "",
            "    /// <summary>Alias for <see cref=\"Length\"/>.</summary>",
            "    public int Count => Length;",
            "",
        ]
        for index, child in enumerate(children):
            lines.extend(_emit_child_member(child, type_name, f"Item{index}"))
            lines.append("")
        uniform = all(child["public_type"] == elem_type for child in children)
        index_type = elem_type if uniform else "object?"
        lines.append("    /// <summary>Live indexed component read; out-of-range indexes throw.</summary>")
        lines.append(f"    public {index_type} this[int index]")
        lines.append("    {")
        lines.append("        get")
        lines.append("        {")
        lines.append("            switch (index)")
        lines.append("            {")
        for index in range(n):
            lines.append(f"                case {index}: return Item{index};")
        lines.append("                default: throw new ArgumentOutOfRangeException(nameof(index));")
        lines.append("            }")
        lines.append("        }")
        lines.append("    }")
        lines.append("")
        lines.append("    /// <summary>Materializes all live components into a new array.</summary>")
        if uniform:
            lines.append(f"    public {elem_type}[] ToArray()")
            lines.append("    {")
            lines.append(f"        {elem_type}[] result = new {elem_type}[Length];")
            lines.append("        for (int index = 0; index < Length; index++) result[index] = this[index];")
            lines.append("        return result;")
            lines.append("    }")
        else:
            lines.append("    public object?[] ToArray()")
            lines.append("    {")
            lines.append("        object?[] result = new object?[Length];")
            lines.append("        for (int index = 0; index < Length; index++) result[index] = this[index];")
            lines.append("        return result;")
            lines.append("    }")
        lines.append("")
    elif codec == "tuple":
        children = node.get("children") or []
        n = len(children)
        lines += [
            "    /// <summary>Tuple arity.</summary>",
            f"    public int Arity => {n};",
            "",
            "    /// <summary>Alias for <see cref=\"Arity\"/>.</summary>",
            "    public int Length => Arity;",
            "",
        ]
        for index, child in enumerate(children):
            lines.extend(_emit_child_member(child, type_name, f"Item{index + 1}"))
            lines.append("")
        for index, child in enumerate(children):
            lines.append(f"    /// <summary>Zero-based alias for <see cref=\"Item{index + 1}\"/>.</summary>")
            lines.append(f"    public {child['public_type']} Component{index} => Item{index + 1};")
            lines.append("")
        lines.append("    /// <summary>Boxes all live components into a new object array.</summary>")
        lines.append("    public object?[] ToArray()")
        lines.append("    {")
        if n:
            values = ", ".join(f"Item{index + 1}" for index in range(n))
            lines.append(f"        return new object?[] {{ {values} }};")
        else:
            lines.append("        return Array.Empty<object?>();")
        lines.append("    }")
        lines.append("")
    elif codec in ("enum", "result"):
        lines += [
            "    /// <summary>Live discriminant/tag of the active enum variant.</summary>",
            "    public long Discriminant",
            "    {",
            "        get",
            "        {",
            f'            var __fullSurfaceSlot = _target.Read({node["accessor_id"]}u, _customArg);',
            f'            return FullSurfaceReads.ReadI64(__fullSurfaceSlot, "{type_name}.Discriminant");',
            "        }",
            "    }",
            "",
            "    /// <summary>Name of the active variant from its discriminant (or Unknown).</summary>",
            "    public string Variant",
            "    {",
            "        get",
            "        {",
            "            switch (Discriminant)",
            "            {",
        ]
        for variant in node.get("variants") or []:
            lines.append(f'                case {variant["discriminant"]}L: return "{_xml(variant["name"])}";')
        lines += [
            '                default: return "Unknown";',
            "            }",
            "        }",
            "    }",
            "",
        ]
        if codec == "result":
            lines += [
                "    /// <summary>True when this Result is the Ok branch (tag 1).</summary>",
                "    public bool IsOk => Discriminant == 1L;",
                "",
                "    /// <summary>True when this Result is the Err branch (tag 0).</summary>",
                "    public bool IsErr => Discriminant == 0L;",
                "",
            ]
        for payload in node.get("payloads") or []:
            lines.extend(_emit_child_member(payload, type_name))
            lines.append("")
    lines.append("}")
    lines.append("")
    return lines


def _emit_views_file(registry: _ViewRegistry, source: str) -> str:
    lines: list[str] = [
        _header(source),
        "#nullable enable",
        "",
        "using System;",
        "",
        "namespace Oreo.Extensions;",
        "",
    ]
    for node in registry.types:
        lines.extend(_emit_view_type(node))
    return "\n".join(lines)


def _emit_member(row: dict[str, Any]) -> list[str]:
    if str(row["return"].get("kind") or "").startswith("view:"):
        return _emit_view_root_member(row)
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
        "",
        "    /// <summary>Converts a wire U64 length/count to a bounded C# int (fail-closed on overflow).</summary>",
        "    internal static int ToCount(ulong value, string operation)",
        "    {",
        "        if (value > (ulong)int.MaxValue)",
        "            throw new InvalidOperationException($\"{operation} failed: the provider returned a count larger than Int32.MaxValue.\");",
        "        return unchecked((int)value);",
        "    }",
        "",
        "    /// <summary>Concatenates an encoded parent-argument prefix with a local netstring argument.</summary>",
        "    internal static string? CombineArgs(string? prefix, string? suffix)",
        "    {",
        "        if (prefix is null) return suffix;",
        "        if (suffix is null) return prefix;",
        "        return string.Concat(prefix, suffix);",
        "    }",
        "",
        "    /// <summary>Materializes a required string from its length arm and indexed UTF-8 byte helper; customArgPrefix carries encoded parent-method arguments.</summary>",
        "    internal static string ReadString(FullSurfaceTarget target, uint lengthAccessorId, uint byteAccessorId, string operation, string? customArgPrefix = null)",
        "    {",
        "        FullSurfaceValue lengthSlot = target.Read(lengthAccessorId, customArgPrefix);",
        "        ulong length = ReadU64(lengthSlot, operation);",
        "        return MaterializeString(target, length, byteAccessorId, operation, customArgPrefix);",
        "    }",
        "",
        "    /// <summary>Materializes an Option string: host Missing maps to null; any other failure is rejected.</summary>",
        "    internal static string? TryReadString(FullSurfaceTarget target, uint lengthAccessorId, uint byteAccessorId, string operation, string? customArgPrefix = null)",
        "    {",
        "        FullSurfaceValue lengthSlot = target.Read(lengthAccessorId, customArgPrefix);",
        "        ulong? length = TryReadU64(lengthSlot, operation);",
        "        if (length is null) return null;",
        "        return MaterializeString(target, length.GetValueOrDefault(), byteAccessorId, operation, customArgPrefix);",
        "    }",
        "",
        "    private static string MaterializeString(FullSurfaceTarget target, ulong length, uint byteAccessorId, string operation, string? customArgPrefix)",
        "    {",
        "        return MaterializeIndexedString(target, length, byteAccessorId, customArgPrefix, operation);",
        "    }",
        "",
        "    /// <summary>Materializes an indexed Vec&lt;String&gt; item: length arm and byte arm both take the item index argument before the byte index.</summary>",
        "    internal static string ReadIndexedString(FullSurfaceTarget target, uint lengthAccessorId, uint byteAccessorId, string? lengthArg, string? byteArgBase, string operation)",
        "    {",
        "        FullSurfaceValue lengthSlot = target.Read(lengthAccessorId, lengthArg);",
        "        ulong length = ReadU64(lengthSlot, operation);",
        "        return MaterializeIndexedString(target, length, byteAccessorId, byteArgBase, operation);",
        "    }",
        "",
        "    /// <summary>Option variant of <see cref=\"ReadIndexedString\"/>: host Missing maps to null.</summary>",
        "    internal static string? TryReadIndexedString(FullSurfaceTarget target, uint lengthAccessorId, uint byteAccessorId, string? lengthArg, string? byteArgBase, string operation)",
        "    {",
        "        FullSurfaceValue lengthSlot = target.Read(lengthAccessorId, lengthArg);",
        "        ulong? length = TryReadU64(lengthSlot, operation);",
        "        if (length is null) return null;",
        "        return MaterializeIndexedString(target, length.GetValueOrDefault(), byteAccessorId, byteArgBase, operation);",
        "    }",
        "",
        "    private static string MaterializeIndexedString(FullSurfaceTarget target, ulong length, uint byteAccessorId, string? byteArgBase, string operation)",
        "    {",
        "        if (length > 67_108_864UL)",
        "            throw new InvalidOperationException($\"{operation} failed: the provider returned a string length above 64 MiB.\");",
        "        byte[] bytes = new byte[unchecked((int)length)];",
        "        for (ulong index = 0UL; index < length; index++)",
        "        {",
        "            FullSurfaceValue slot = target.Read(byteAccessorId, CombineArgs(byteArgBase, Arg(index)));",
        "            bytes[unchecked((int)index)] = ReadStringByte(slot, operation);",
        "        }",
        "        return Encoding.UTF8.GetString(bytes);",
        "    }",
        "",
        "    private static byte ReadStringByte(FullSurfaceValue value, string operation)",
        "    {",
        "        RequirePresent(value, operation);",
        "        if (value.Kind == FullSurfaceSlotKind.U64)",
        "        {",
        "            if (value.Payload > 255UL)",
        "                throw new InvalidOperationException($\"{operation} failed: the provider returned a string byte above 255.\");",
        "            return (byte)value.Payload;",
        "        }",
        "        if (value.Kind == FullSurfaceSlotKind.I64)",
        "        {",
        "            long signed = unchecked((long)value.Payload);",
        "            if (signed < 0L || signed > 255L)",
        "                throw new InvalidOperationException($\"{operation} failed: the provider returned a string byte outside 0..255.\");",
        "            return (byte)signed;",
        "        }",
        "        throw new InvalidOperationException($\"{operation} failed: the provider returned slot kind {value.Kind} for a string byte.\");",
        "    }",
        "}",
        "",
        "/// <summary>Internal target kind of a resolved full-surface read.</summary>",
        "internal enum FullSurfaceTargetKind : byte",
        "{",
        "    /// <summary>Ambient root without target fields.</summary>",
        "    Ambient = 0,",
        "    /// <summary>GameEntity/Projectile/AnimObject subject target.</summary>",
        "    Subject = 1,",
        "    /// <summary>Type-name-hash target.</summary>",
        "    TypeHash = 2,",
        "    /// <summary>Map-cell X/Y target.</summary>",
        "    Cell = 3,",
        "    /// <summary>House reference target ((1&lt;&lt;47)|index).</summary>",
        "    House = 4,",
        "}",
        "",
        "/// <summary>Internal resolved read target carried by generated view structs; factories fail closed for unbound handles.</summary>",
        "internal readonly struct FullSurfaceTarget",
        "{",
        "    private readonly FullSurfaceTargetKind _kind;",
        "    private readonly ulong _first;",
        "    private readonly ulong _second;",
        "",
        "    private FullSurfaceTarget(FullSurfaceTargetKind kind, ulong first, ulong second)",
        "    {",
        "        _kind = kind;",
        "        _first = first;",
        "        _second = second;",
        "    }",
        "",
        "    /// <summary>Ambient root target (no fields).</summary>",
        "    internal static FullSurfaceTarget Ambient => default;",
        "",
        "    /// <summary>Resolves a non-zero subject target for a view materialization.</summary>",
        "    internal static FullSurfaceTarget ForSubject(ulong subject, string handle)",
        "    {",
        "        if (subject == 0UL)",
        "            throw new InvalidOperationException($\"{handle} handle is unbound (no subject handle has been bound); obtain it from a live engine subject.\");",
        "        return new FullSurfaceTarget(FullSurfaceTargetKind.Subject, subject, 0UL);",
        "    }",
        "",
        "    /// <summary>Resolves a non-zero type-name-hash target for a view materialization.</summary>",
        "    internal static FullSurfaceTarget ForTypeHash(ulong typeNameHash, string handle)",
        "    {",
        "        if (typeNameHash == 0UL)",
        "            throw new InvalidOperationException($\"{handle} handle is unbound (no resolved type-name hash has been bound); create it with {handle}.FromTypeNameHash(...).\");",
        "        return new FullSurfaceTarget(FullSurfaceTargetKind.TypeHash, typeNameHash, 0UL);",
        "    }",
        "",
        "    /// <summary>Resolves a bounded map-cell target for a view materialization.</summary>",
        "    internal static FullSurfaceTarget ForCell(int x, int y)",
        "    {",
        "        if ((uint)x > 0xFFFFu || (uint)y > 0xFFFFu)",
        "            throw new InvalidOperationException(\"MapCell handle coordinates are outside the 0..65535 cell target range.\");",
        "        return new FullSurfaceTarget(FullSurfaceTargetKind.Cell, (ulong)(uint)x, (ulong)(uint)y);",
        "    }",
        "",
        "    /// <summary>Resolves a bound House target for a view materialization.</summary>",
        "    internal static FullSurfaceTarget ForHouse(int index, bool isBound)",
        "    {",
        "        if (!isBound)",
        "            throw new InvalidOperationException(\"House handle is unbound (obtain it from ExtensionContext.Houses or a bound Techno.Owner); the default value has no house identity.\");",
        "        if ((uint)index > 0xFFFFu)",
        "            throw new InvalidOperationException(\"House registration index is outside the 0..65535 range.\");",
        "        return new FullSurfaceTarget(FullSurfaceTargetKind.House, (ulong)(uint)index, 0UL);",
        "    }",
        "",
        "    /// <summary>Performs one generated full-surface read on this target.</summary>",
        "    internal FullSurfaceValue Read(uint accessorId, string? customArg = null)",
        "    {",
        "        switch (_kind)",
        "        {",
        "            case FullSurfaceTargetKind.Subject:",
        "                return FullSurfaceBatchRuntime.Read(new ReadTarget(subject: _first), accessorId, customArg);",
        "            case FullSurfaceTargetKind.TypeHash:",
        "                return FullSurfaceBatchRuntime.Read(new ReadTarget(typeNameHash: _first), accessorId, customArg);",
        "            case FullSurfaceTargetKind.Cell:",
        "                return FullSurfaceBatchRuntime.Read(new ReadTarget(cellX: (ushort)_first, cellY: (ushort)_second), accessorId, customArg);",
        "            case FullSurfaceTargetKind.House:",
        "                return FullSurfaceBatchRuntime.Read(new ReadTarget(houseId: (1UL << 47) | _first), accessorId, customArg);",
        "            default:",
        "                return FullSurfaceBatchRuntime.Read(default, accessorId, customArg);",
        "        }",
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
        "helper_only": report["accessors"].get("helper_only", 0),
        "promoted_alias": report["accessors"].get("promoted_alias", 0),
        "promoted_emitted": report["accessors"].get("promoted_emitted", 0),
        "promoted_rows": report["accessors"].get("promoted_rows", 0),
        "derived_rows": report["accessors"].get("derived_rows", 0),
        "exposed_derived": report["accessors"].get("exposed_derived", 0),
        "view_types": report["accessors"].get("view_types", 0),
        "view_members": report["accessors"].get("view_members", 0),
        "skipped": report["accessors"]["skipped"],
        "owner_types": report["owner_type_count"],
        "enums_emitted": report["enums"]["emitted"],
        "enums_deferred": report["enums"]["deferred"],
        "deferred_accessors": report["spec_counts"]["deferred"],
        "spec_digest": report["spec_digest"],
        "spec_revision": report.get("spec_revision", 1),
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
        f"Generated by `{GENERATOR_RELPATH}` from `{SPEC_RELPATH}` (schema `{report['spec_schema']}`, revision {report.get('spec_revision', 1)}, digest `{report['spec_digest']}`) and `{INVENTORY_RELPATH}` (digest `{report['inventory_digest']}`).",
        "Every `state=implemented` accessor is read live through `ReadSourceFamily.Custom` with `auxIndex = accessor_id` and `ReadConversion.Identity`; nothing here is a cached snapshot or a fake zero.",
        "",
        "## Summary",
        "",
        "| Metric | Count |",
        "| --- | ---: |",
        f"| Spec accessors (all fields/getters/methods) | {sc['total_accessors']} |",
        f"| Spec implemented scalar accessors | {sc['implemented']} |",
        f"| Derived rows in spec (exposed {a.get('exposed_derived', 0)} / helper-only {a.get('helper_only', 0)}) | {a.get('derived_rows', 0)} |",
        f"| Public properties emitted by this generator | {a['emitted_property']} |",
        f"| Public parameterized methods emitted by this generator | {a['emitted_method']} |",
        f"| Implemented accessors satisfied by an existing primary-handle member | {a['satisfied_existing']} |",
        f"| Helper-only derived accessors (view leaf/index helpers, not standalone public members) | {a.get('helper_only', 0)} |",
        f"| Phase3 promoted rows (emitted {a.get('promoted_emitted', 0)} / alias to exposed derived member {a.get('promoted_alias', 0)}) | {a.get('promoted_rows', 0)} |",
        f"| Generated public view types | {a.get('view_types', 0)} |",
        f"| Implemented accessors skipped (unsupported/deferred by CS generator) | {a['skipped']} |",
        f"| Owner Rust types with >=1 implemented accessor | {report['owner_type_count']} |",
        f"| Public handles emitted/extended | {len(report['handles'])} |",
        f"| Generated public fieldless enums | {en['emitted']} (of {en['inventory_total']} inventory enums; {en['deferred']} not emitted) |",
        f"| Spec deferred accessors (not emitted) | {sc['deferred']} |",
        "",
        f"Accounting: {a['emitted_property']} + {a['emitted_method']} + {a['satisfied_existing']} + {a.get('helper_only', 0)} + {a.get('promoted_alias', 0)} + {a['skipped']} = {a['implemented']} implemented accessors.",
        "",
        "## Handles",
        "",
        "| Handle | Flavor | Resolver | Rust owner type(s) | Implemented | Properties emitted | Methods emitted | Existing member satisfies | Helpers | Promoted aliases | Skipped |",
        "| --- | --- | --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |",
    ]
    for h in report["handles"]:
        info = next((value for value in ROOT_OWNERS.values() if value["handle"] == h["handle"]), None)
        flavor = info["flavor"] if info else "existing"
        resolver = info["resolver"] if info else ""
        owners = f"`{_xml(h.get('root_owner') or '')}`"
        nested = f" + {len(h.get('nested_owners') or [])} nested owner type(s)"
        lines.append(
            f"| `{h['handle']}` | {flavor} | `{resolver}` | {owners}{nested if h.get('nested_owners') else ''} | {h['implemented']} | {h['emitted_property']} | {h['emitted_method']} | {h['satisfied_existing']} | {h.get('helper', 0)} | {h.get('promoted', 0)} | {h['skipped']} |"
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
        "## Generated public view types",
        "",
        "Composite/reference/tuple/array/Vec/data-carrying-enum accessors expose generated public `Oreo.Extensions.*View` structs. Each view holds only the resolved root target; every member reads its live child accessor id on the same target. Strings materialize to `string` (UTF-8 byte materialization via the indexed byte helper); Option views are nullable with host `Missing` mapped to `null`.",
        "",
        "| Public view type | Codec | Handle | Optional | Members | Indexed item view |",
        "| --- | --- | --- | --- | ---: | --- |",
    ]
    if report.get("view_types"):
        for item in report["view_types"]:
            lines.append(
                f"| `{item['type_name']}` | {item['codec']} | `{item['handle']}` | "
                f"{'yes' if item['optional'] else 'no'} | {item['member_count']} | "
                f"{'yes' if item.get('indexed_item') else 'no'} |"
            )
    else:
        lines.append("| — | — | — | — | 0 | — |")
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
    if report.get("spec_revision", 1) >= 4:
        lines += [
            "",
            "## Runtime-fix surface contract (spec revision 4+)",
            "",
            "- Rows deferred with `requires-parent-arguments` are never emitted as parameterless C# members; values behind argument-taking intermediate getters are reachable only through their parameterized parent methods/views (whose encoded arguments are threaded to the helper arms).",
            "- Root members whose `access_path` crosses an optional step are emitted as nullable (`T?`, `string?`, nullable view) `TryRead*` members, so legitimate absence returns `null` instead of throwing.",
            "- Variant-gated data-carrying enum and Result payload members are always nullable `TryRead*` members (`Missing` on inactive variants maps to `null`); `Discriminant`/`Variant`/`IsOk`/`IsErr` identify the active branch.",
            "- `Option<T>` method parameters encode numeric netstring tags (`1:0` for None, `1:1` + inner netstring for Some); the Rust decoder accepts both numeric and boolean tag forms.",
            "- `Vec<T>` with composite elements (`item_codec` absent, `role:item_field` indexed leaf children) emits an item view type with indexed leaf properties, `Count`/`Length`/`IsEmpty`, indexer, and `ToArray()`.",
        ]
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
        elif status == "helper":
            status_text = "helper-only derived accessor (view leaf/index)"
        elif status == "promoted":
            status_text = "promoted from derived implementation (alias to exposed member)"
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
    view_registry: _ViewRegistry = report.pop("_view_registry")
    source = f"{SPEC_RELPATH}@{report['spec_digest']} + {INVENTORY_RELPATH}@{report['inventory_digest']}"
    outputs: dict[str, str] = {}
    outputs[f"{FULL_SURFACE_BINDINGS_RELDIR}/FullSurfaceBatch.g.cs"] = _emit_bindings_batch(source)
    outputs[f"{FULL_SURFACE_SDK_RELDIR}/FullSurfaceRuntime.g.cs"] = _emit_sdk_runtime(source)
    if catalog.entries:
        outputs[f"{FULL_SURFACE_SDK_RELDIR}/Enums.g.cs"] = _emit_enums_file(catalog, source)
    if view_registry.types:
        outputs[f"{FULL_SURFACE_SDK_RELDIR}/Views.g.cs"] = _emit_views_file(view_registry, source)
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
        "helper_only": int(summary.get("helper_only", 0)),
        "promoted_alias": int(summary.get("promoted_alias", 0)),
        "promoted_emitted": int(summary.get("promoted_emitted", 0)),
        "promoted_rows": int(summary.get("promoted_rows", 0)),
        "derived_rows": int(summary.get("derived_rows", 0)),
        "exposed_derived": int(summary.get("exposed_derived", 0)),
        "view_types": int(summary.get("view_types", 0)),
        "view_members": int(summary.get("view_members", 0)),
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

#!/usr/bin/env python3
"""Generate the full Rust read-model accessor surface for Oreo.

Reads the full-scope inventory (`specs/readmodel/inventory.full.v1.json`),
assigns every public field/getter/method a stable FNV-1a32 accessor id and
writes:

  * `specs/readmodel/full-surface.v1.json` - the shared, generated accessor
    specification consumed by the C# full-surface generator and the Rust host;
  * `extensions/readmodel-oreo/src/generated/full_accessors.rs` - the single
    generated Rust module implementing the accessors that resolve against
    live engines through `OreoPort`'s public roots.

Accessor id: FNV-1a32 over UTF-8 of ``owner#kind:name#index`` where ``index``
is the zero-based occurrence of ``(owner, kind, name)`` among
``inventory.members`` in inventory order (variants are not accessors).

Only real public Rust expressions are emitted. A field/getter with no honest
scalar projection stays ``deferred`` with a machine-readable reason; no fake
zeros are produced. Primitive returns use the native slot kind (Bool, I64,
U64, F64); fieldless enums travel as their i64 discriminant; ``Option<T>``
returns Missing for None and the scalar for Some. Newtype wrappers expose
their documented public raw projection (e.g. ``InternedId::index()``).
"""
from __future__ import annotations

import argparse
import collections
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
INVENTORY = ROOT / "specs/readmodel/inventory.full.v1.json"
INVENTORY_V2 = ROOT / "specs/readmodel/inventory.full.v2.json"
SPEC = ROOT / "specs/readmodel/full-surface.v1.json"
OUT_RS = ROOT / "extensions/readmodel-oreo/src/generated/full_accessors.rs"

SPEC_SCHEMA = "oreo.readmodel.full-surface.v1"
ARG_ENCODING = (
    "netstring: each non-receiver parameter in declaration order is encoded as "
    "`<utf8-byte-length>:<value>` concatenated with no separator. Empty args = "
    "empty string. bool: true/false; integers: decimal; floats: round-trip "
    "decimal parsed by Rust f32/f64; enums: decimal i64 discriminant; "
    "String/&str: raw UTF-8 bytes of the text."
)

# ---------------------------------------------------------------------------
# FNV-1a 32-bit accessor ids
# ---------------------------------------------------------------------------
FNV32_OFFSET = 2166136261
FNV32_PRIME = 16777619
MASK32 = 0xFFFFFFFF


def fnv1a32(data: bytes) -> int:
    h = FNV32_OFFSET
    for byte in data:
        h ^= byte
        h = (h * FNV32_PRIME) & MASK32
    return h


# ---------------------------------------------------------------------------
# Direct public roots resolvable from OreoPort
# ---------------------------------------------------------------------------
ROOTS = {
    "vera20k_core::sim::game_entity::GameEntity": {
        "resolver": "subject",
        "prelude": "let Some(root) = port.entity(target.subject) else { return ValueSlot::gone(); };",
    },
    "vera20k_core::sim::projectile::Projectile": {
        "resolver": "subject",
        "prelude": "let Some(root) = port.projectile(target.subject) else { return ValueSlot::gone(); };",
    },
    "vera20k_core::sim::anim_class::object::AnimObject": {
        "resolver": "subject",
        "prelude": "let Some(root) = port.anim(target.subject) else { return ValueSlot::gone(); };",
    },
    "vera20k_core::sim::house_state::HouseState": {
        "resolver": "house",
        "prelude": "let Some(root) = port.house(target) else { return ValueSlot::gone(); };",
    },
    "vera20k_core::rules::object_type::ObjectType": {
        "resolver": "type_hash",
        "prelude": "let Some(root) = port.object_by_hash(target.type_name_hash) else { return ValueSlot::missing(); };",
    },
    "vera20k_core::rules::weapon_type::WeaponType": {
        "resolver": "type_hash",
        "prelude": "let Some(root) = port.weapon_by_hash(target.type_name_hash) else { return ValueSlot::missing(); };",
    },
    "vera20k_core::rules::warhead_type::WarheadType": {
        "resolver": "type_hash",
        "prelude": "let Some(root) = port.warhead_by_hash(target.type_name_hash) else { return ValueSlot::missing(); };",
    },
    "vera20k_core::rules::art_data::ArtEntry": {
        "resolver": "type_hash",
        "prelude": (
            "let Some(object) = port.object_by_hash(target.type_name_hash) else { return ValueSlot::missing(); };\n"
            "        let Some(root) = port.rules.art().get(&object.image) else { return ValueSlot::missing(); };"
        ),
    },
    "vera20k_core::rules::art_data::ArtRegistry": {
        "resolver": "art_registry",
        "prelude": "let root = port.rules.art();",
    },
    "vera20k_core::map::resolved_terrain::ResolvedTerrainCell": {
        "resolver": "cell",
        "prelude": "let Some((_grid, root)) = port.terrain_cell(target) else { return ValueSlot::missing(); };",
    },
    "vera20k_core::map::resolved_terrain::ResolvedTerrainGrid": {
        "resolver": "grid",
        "prelude": "let Some(root) = port.sim.resolved_terrain() else { return ValueSlot::missing(); };",
    },
    "vera20k_core::rules::ruleset::RuleSet": {
        "resolver": "ruleset",
        "prelude": "let root = port.rules;",
    },
    "vera20k_core::sim::world::Simulation": {
        "resolver": "simulation",
        "prelude": "let root = port.sim;",
    },
}

# Documented scalar projections for public newtype wrappers returned by roots.
# Each entry: projection expression on a value `v`, raw slot kind, C# type of
# the projected scalar, semantic description.
WRAPPERS = {
    "InternedId": ("u32", "i64", "uint", "InternedId::index() -> u32"),
    "AnimId": ("u64", "u64", "ulong", "AnimId type alias = u64 (raw value)"),
    "NativeF32Bits": ("u32", "i64", "uint", "NativeF32Bits::bits() -> u32 (IEEE-754 binary32 bits)"),
    "NativeF64Bits": ("u64", "u64", "ulong", "NativeF64Bits::bits() -> u64 (IEEE-754 binary64 bits)"),
    "SimFixed": ("i32", "i64", "int", "SimFixed (I16F16)::to_bits() -> i32 raw fixed bits"),
    "ArmorId": ("usize", "u64", "ulong", "ArmorId::index() -> usize"),
    "TypeHandle": ("u32", "i64", "uint", "TypeHandle.0 -> u32"),
    "CountryIdx": ("u16", "i64", "ushort", "CountryIdx.0 -> u16"),
    "SideIdx": ("u8", "i64", "byte", "SideIdx.0 -> u8"),
    "VoxelAnimTypeId": ("u32", "i64", "uint", "VoxelAnimTypeId.0 -> u32"),
    "ParticleTypeId": ("u32", "i64", "uint", "ParticleTypeId.0 -> u32"),
    "ParticleSystemTypeId": ("u32", "i64", "uint", "ParticleSystemTypeId.0 -> u32"),
    "TubeId": ("u16", "i64", "ushort", "TubeId.0 -> u16"),
    "TiberiumTypeId": ("u8", "i64", "byte", "TiberiumTypeId.0 -> u8"),
}

SIGNED = {
    "i8": ("sbyte", "small"),
    "i16": ("short", "small"),
    "i32": ("int", "small"),
    "i64": ("long", "i64"),
    "isize": ("long", "isize"),
}
UNSIGNED = {
    "u8": ("byte", "small"),
    "u16": ("ushort", "small"),
    "u32": ("uint", "small"),
    "u64": ("ulong", "u64"),
    "usize": ("ulong", "usize"),
}
FLOATS = {"f32": ("float", "f32"), "f64": ("double", "f64")}


# ---------------------------------------------------------------------------
# Return-type parsing / classification
# ---------------------------------------------------------------------------
def split_generic_args(text: str) -> list[str]:
    args, depth, start = [], 0, 0
    for i, ch in enumerate(text):
        if ch in "<([" :
            depth += 1
        elif ch in ">)]":
            depth -= 1
        elif ch == "," and depth == 0:
            args.append(text[start:i].strip())
            start = i + 1
    tail = text[start:].strip()
    if tail:
        args.append(tail)
    return args


def mask_code(text: str) -> list[bool]:
    """Marks characters that are Rust code (not comments, strings or chars)."""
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


def remove_comments(text: str) -> str:
    """Removes Rust line/block comments while preserving string/char literals."""
    out = []
    n = len(text)
    i = 0
    while i < n:
        if text.startswith("//", i):
            j = text.find("\n", i)
            if j < 0:
                break
            out.append("\n")
            i = j + 1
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
            out.append(" ")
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
            out.append(text[i:j])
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
            out.append(text[i:j])
            i = j
        else:
            out.append(text[i])
            i += 1
    return "".join(out)


def split_top_level(text: str, sep: str) -> list[str]:
    mask = mask_code(text)
    depth = 0
    parts, start = [], 0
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


def extract_enum_body(src: str, name: str) -> str | None:
    m = re.search(r"\bpub\s+enum\s+" + re.escape(name) + r"\b", src)
    if not m:
        return None
    mask = mask_code(src)
    i = m.end()
    n = len(src)
    while i < n and not (src[i] == "{" and mask[i]):
        if src[i] == ";" and mask[i]:
            return None
        i += 1
    if i >= n:
        return None
    start, depth = i, 0
    while i < n:
        if mask[i]:
            if src[i] == "{":
                depth += 1
            elif src[i] == "}":
                depth -= 1
                if depth == 0:
                    return src[start + 1:i]
        i += 1
    return None


def variant_is_unit(segment: str) -> bool | None:
    """Returns True for a unit variant, False for data-carrying, None if not a variant."""
    s = segment.strip()
    # Strip outer attributes (#[..]) that precede the variant name.
    while s.startswith("#"):
        m = re.match(r"#!?\s*\[", s)
        if not m:
            break
        depth, i = 0, m.end() - 1
        mask = mask_code(s)
        while i < len(s):
            if mask[i]:
                if s[i] == "[":
                    depth += 1
                elif s[i] == "]":
                    depth -= 1
                    if depth == 0:
                        break
            i += 1
        s = s[i + 1:].strip()
    mask = mask_code(s)
    i = 0
    # A variant segment normally begins with its identifier; ignore leading
    # comment text left in the code mask.
    while i < len(s) and (not mask[i] or s[i].isspace()):
        i += 1
    if i >= len(s):
        return None
    m = re.match(r"(?:r#)?[A-Za-z_][A-Za-z0-9_]*", s[i:])
    if not m:
        return None
    rest_start = i + m.end()
    for j in range(rest_start, len(s)):
        if mask[j] and not s[j].isspace():
            return s[j] not in "({"
    return True


def parse_variant(segment: str):
    """Parses one enum variant segment: (name, explicit_discriminant, has_cfg) or None."""
    s = segment.strip()
    has_cfg = False
    while s.startswith("#"):
        m = re.match(r"#!?\s*\[", s)
        if not m:
            break
        mask = mask_code(s)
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
    mask = mask_code(s)
    i = 0
    while i < len(s) and (not mask[i] or s[i].isspace()):
        i += 1
    if i >= len(s):
        return None
    m = re.match(r"(?:r#)?[A-Za-z_][A-Za-z0-9_]*", s[i:])
    if not m:
        return None
    name = m.group(0)
    rest_start = i + m.end()
    rest = ""
    for j in range(rest_start, len(s)):
        if mask[j] and not s[j].isspace():
            rest = s[j:]
            break
    if rest.startswith("(") or rest.startswith("{"):
        return (name, None, has_cfg, False)  # data-carrying
    disc = None
    if rest.startswith("="):
        disc = rest[1:].strip()
    return (name, disc, has_cfg, True)


def parse_int_literal(text: str) -> int | None:
    s = text.strip().replace("_", "")
    if not s:
        return None
    try:
        if re.fullmatch(r"[+-]?0[xX][0-9a-fA-F]+", s):
            return int(s, 16)
        if re.fullmatch(r"[+-]?0[oO][0-7]+", s):
            return int(s, 8)
        if re.fullmatch(r"[+-]?0[bB][01]+", s):
            return int(s, 2)
        if re.fullmatch(r"[+-]?[0-9]+", s):
            return int(s, 10)
    except ValueError:
        return None
    return None


def strip_leading_attrs(text: str):
    """Strips outer attributes from a variant/field segment; returns (rest, attrs_text)."""
    s = text.strip()
    attrs = []
    while s.startswith("#"):
        m = re.match(r"#!?\s*\[", s)
        if not m:
            break
        mask = mask_code(s)
        depth, i = 0, m.end() - 1
        while i < len(s):
            if mask[i]:
                if s[i] == "[":
                    depth += 1
                elif s[i] == "]":
                    depth -= 1
                    if depth == 0:
                        break
            i += 1
        attrs.append(s[m.end():i])
        s = s[i + 1:].strip()
    return s, " ".join(attrs)


def find_matching_delimiter(text: str, start: int, open_ch: str, close_ch: str) -> int:
    mask = mask_code(text)
    depth = 0
    for i in range(start, len(text)):
        if not mask[i]:
            continue
        if text[i] == open_ch:
            depth += 1
        elif text[i] == close_ch:
            depth -= 1
            if depth == 0:
                return i
    return -1


def parse_type(text: str):
    s = text.strip()
    if not s:
        return {"k": "unknown", "text": text}
    if s.startswith("impl ") or s.startswith("impl<") or s.startswith("dyn "):
        return {"k": "opaque", "text": s}
    if s == "()":
        return {"k": "unit", "text": s}
    if s.startswith("&"):
        rest = s[1:].strip()
        if rest.startswith("'"):
            parts = rest.split(None, 1)
            rest = parts[1].strip() if len(parts) > 1 else ""
        if rest.startswith("mut "):
            rest = rest[4:].strip()
        return {"k": "ref", "inner": parse_type(rest), "text": s}
    if s.startswith("["):
        return {"k": "array", "text": s}
    if s.startswith("("):
        return {"k": "tuple", "text": s}
    if s.startswith("*"):
        return {"k": "ptr", "text": s}
    if s.startswith("!"):
        return {"k": "never", "text": s}
    m = re.match(r"^([A-Za-z_][A-Za-z0-9_]*(?:::[A-Za-z_][A-Za-z0-9_]*)*)\s*(<.*>)?$", s, re.S)
    if not m:
        return {"k": "unknown", "text": s}
    full, generics = m.group(1), m.group(2)
    base = full.split("::")[-1]
    args = split_generic_args(generics[1:-1]) if generics else []
    return {"k": "named", "full": full, "base": base, "args": args, "text": s}


class Inventory:
    def __init__(self, path: Path, v2_path: Path | None):
        self.raw = json.loads(path.read_text(encoding="utf-8"))
        self.types = {t["id"]: t for t in self.raw["types"]}
        self.by_name = collections.defaultdict(list)
        self.members_by_owner = collections.defaultdict(list)
        self.member_index = {}
        _occ_probe = collections.Counter()
        for t in self.raw["types"]:
            self.by_name[t["name"]].append(t)
        for m in self.raw["members"]:
            self.members_by_owner[m["owner"]].append(m)
            if m["kind"] != "variant":
                _triple = (m["owner"], m["kind"], m["name"])
                self.member_index[m["id"]] = _occ_probe[_triple]
                _occ_probe[_triple] += 1
        self.v2 = None
        if v2_path is not None and v2_path.exists():
            try:
                self.v2 = json.loads(v2_path.read_text(encoding="utf-8"))
            except (OSError, json.JSONDecodeError):
                self.v2 = None
        self.v2_types = {}
        self.v2_members = {}
        self._fieldless_enum = {}
        self._enum_variants = {}
        self._copy_types = {}
        self._data_enum_variants = {}
        if self.v2 is not None:
            self.v2_types = {t["id"]: t for t in self.v2.get("types", []) if "id" in t}
            for m in self.v2.get("members", []):
                if "id" in m:
                    self.v2_members[m["id"]] = m

    def member_v2(self, m):
        return self.v2_members.get(m["id"], {})

    def type_is_copy(self, owner_id: str) -> bool:
        """Syntactic Copy-derive check used only when inventory v2 is absent."""
        if owner_id in self._copy_types:
            return self._copy_types[owner_id]
        result = False
        t = self.types.get(owner_id)
        if t is not None:
            try:
                src = (ROOT / t["file"]).read_text(encoding="utf-8", errors="replace")
                for m in re.finditer(r"\b(?:pub\s+)?(?:struct|enum)\s+" + re.escape(t["name"]) + r"\b", src):
                    head = src[max(0, m.start() - 800):m.start()]
                    # Only consider the immediately preceding derive attribute block.
                    cut = head.rfind("}")
                    head = head[cut + 1:] if cut >= 0 else head
                    derives = re.findall(r"#\s*\[\s*derive\s*\(([^]]*)\)\s*\]", head, re.S)
                    if any(re.search(r"\bCopy\b", d) for d in derives):
                        result = True
                        break
            except OSError:
                result = False
        self._copy_types[owner_id] = result
        return result

    def is_by_value_copy_getter(self, m: dict) -> bool:
        """True only for a proven-Copy by-value receiver (v2 classification,
        with a syntactic fallback when v2 is unavailable)."""
        v2m = self.member_v2(m)
        if v2m:
            return v2m.get("category") in (
                "auto-getter-by-value-copy",
                "auto-callable-method-by-value-copy",
            ) or (
                m.get("receiver") == "self"
                and m.get("kind") == "getter"
                and v2m.get("receiver_class") == "by-value"
                and v2m.get("eligibility") == "auto"
            )
        return self.type_is_copy(m["owner"])

    def is_fieldless_enum(self, t) -> bool:
        """True only when the declared enum has no data-carrying variants.

        Rust allows `value as i64` only for unit-only (field-less) enums; the
        extractor records variants without payload shapes, so the generator
        reads the declared enum body from its own source file. Unknown or
        unreadable shapes fail closed (deferred, never a bogus cast).
        """
        tid = t["id"]
        if tid in self._fieldless_enum:
            return self._fieldless_enum[tid]
        result = False
        try:
            src = (ROOT / t["file"]).read_text(encoding="utf-8", errors="replace")
            body = extract_enum_body(src, t["name"])
            if body is not None:
                variants = [variant_is_unit(v) for v in split_top_level(body, ",")]
                variants = [v for v in variants if v is not None]
                if variants:
                    result = all(variants)
        except OSError:
            result = False
        self._fieldless_enum[tid] = result
        return result

    def enum_arg_variants(self, t):
        """Source-ordered (variant_path_name, discriminant_i64) for a fieldless enum.

        Returns None when any variant is data-carrying, cfg-gated, or has a
        non-literal explicit discriminant: such an enum cannot be rebuilt
        honestly from a wire i64 without guessing.
        """
        tid = t["id"]
        if tid in self._enum_variants:
            return self._enum_variants[tid]
        result = None
        try:
            src = (ROOT / t["file"]).read_text(encoding="utf-8", errors="replace")
            body = extract_enum_body(src, t["name"])
            if body is not None:
                body = remove_comments(body)
                variants = []
                next_value = 0
                ok = True
                for segment in split_top_level(body, ","):
                    parsed = parse_variant(segment)
                    if parsed is None:
                        continue
                    name, expr, has_cfg, unit = parsed
                    if not unit or has_cfg:
                        ok = False
                        break
                    if expr is not None:
                        lit = parse_int_literal(expr)
                        if lit is None:
                            ok = False
                            break
                        value = lit
                    else:
                        value = next_value
                    variants.append((name, value))
                    next_value = value + 1
                if ok and variants and t["name"] not in WRAPPERS:
                    result = variants
        except OSError:
            result = None
        self._enum_variants[tid] = result
        return result

    def data_enum_variants(self, t):
        """Source-ordered variants with payload field types for data-carrying enums.

        Each entry: {name, kind: unit|tuple|struct, fields:[{name, display}],
        discriminant:int}. Explicit integer discriminants are honoured; plain
        data enums use declaration order. Returns None when a variant cannot be
        parsed honestly (non-literal discriminant, cfg-gated variant, ...)."""
        tid = t["id"]
        if tid in self._data_enum_variants:
            return self._data_enum_variants[tid]
        result = None
        try:
            src = (ROOT / t["file"]).read_text(encoding="utf-8", errors="replace")
            body = extract_enum_body(src, t["name"])
            if body is not None:
                body = remove_comments(body)
                variants = []
                next_disc = 0
                ok = True
                for seg in split_top_level(body, ","):
                    rest, attrs = strip_leading_attrs(seg)
                    if not rest:
                        continue
                    if re.search(r"\bcfg\b", attrs):
                        ok = False
                        break
                    m = re.match(r"(r#[A-Za-z_][A-Za-z0-9_]*|r?[A-Za-z_][A-Za-z0-9_]*)", rest)
                    if not m:
                        continue
                    name = m.group(1)
                    after = rest[m.end():].strip()
                    kind = "unit"
                    fields = []
                    disc = None
                    if after.startswith("("):
                        end = find_matching_delimiter(after, 0, "(", ")")
                        if end < 0:
                            ok = False
                            break
                        kind = "tuple"
                        inner = after[1:end]
                        for i, ftype in enumerate(split_top_level(inner, ",")):
                            ft = ftype.strip()
                            if not ft:
                                continue
                            fields.append({"name": str(i), "display": ft})
                        after = after[end + 1:].strip()
                    elif after.startswith("{"):
                        end = find_matching_delimiter(after, 0, "{", "}")
                        if end < 0:
                            ok = False
                            break
                        kind = "struct"
                        inner = after[1:end]
                        for fseg in split_top_level(inner, ","):
                            frest, _fattrs = strip_leading_attrs(fseg)
                            if not frest:
                                continue
                            fmask = mask_code(frest)
                            colon = -1
                            depth = 0
                            for fi, ch in enumerate(frest):
                                if not fmask[fi]:
                                    continue
                                if ch in "([<":
                                    depth += 1
                                elif ch in ")]>":
                                    depth -= 1
                                elif ch == ":" and depth == 0:
                                    colon = fi
                                    break
                            if colon < 0:
                                ok = False
                                break
                            fname = frest[:colon].strip()
                            ftype = frest[colon + 1:].strip()
                            fields.append({"name": fname, "display": ftype})
                        if not ok:
                            break
                        after = after[end + 1:].strip()
                    elif after.startswith("="):
                        expr = after[1:].strip()
                        lit = parse_int_literal(expr)
                        if lit is None:
                            ok = False
                            break
                        disc = lit
                    if disc is None:
                        disc = next_disc
                    variants.append({"name": name, "kind": kind, "fields": fields, "discriminant": disc})
                    next_disc = disc + 1
                if ok and variants:
                    result = variants
        except OSError:
            result = None
        self._data_enum_variants[tid] = result
        return result

    def public_type_path(self, t):
        """Rust path usable from the extension crate, or None if private."""
        v2t = self.v2_types.get(t["id"])
        if t["id"] in ENUM_PUBLIC_PATHS:
            return ENUM_PUBLIC_PATHS[t["id"]]
        if v2t is not None:
            if not v2t.get("exported", False):
                return None
            reach = v2t.get("reachability") or {}
            if not reach.get("module_public", False):
                return None
        return t["id"]

    def resolve_named(self, node):
        """Resolve a named inventory type: exact crate path first, then unique name."""
        full = node["full"]
        cand = None
        if full.startswith("crate::"):
            cand = "vera20k_core::" + full[len("crate::"):]
        elif full.startswith("vera20k_core::"):
            cand = full
        if cand and cand in self.types:
            return self.types[cand]
        matches = self.by_name.get(node["base"], [])
        if len(matches) == 1:
            return matches[0]
        return None


def scalar_expr(kind: str, v: str) -> str | None:
    """Wraps a non-optional Rust scalar expression `v` into a ValueSlot."""
    if kind in SIGNED:
        mode = SIGNED[kind][1]
        if mode == "small":
            return f"ValueSlot::i64(i64::from({v}))"
        if mode == "i64":
            return f"ValueSlot::i64({v})"
        return f"ValueSlot::i64({v} as i64)"
    if kind in UNSIGNED:
        mode = UNSIGNED[kind][1]
        if mode == "small":
            return f"ValueSlot::i64(i64::from({v}))"
        if mode == "u64":
            return f"ValueSlot::u64({v})"
        return f"ValueSlot::u64({v} as u64)"
    if kind in FLOATS:
        if kind == "f32":
            return f"ValueSlot::f64(f64::from({v}))"
        return f"ValueSlot::f64({v})"
    if kind == "bool":
        return f"ValueSlot::bool({v})"
    if kind == "enum":
        return f"ValueSlot::i64(({v}) as i64)"
    if kind in WRAPPERS:
        target, raw, _cs, _sem = WRAPPERS[kind]
        if kind == "AnimId":
            return f"ValueSlot::u64({v})"
        if kind == "InternedId":
            return f"ValueSlot::i64(i64::from(({v}).index()))"
        if kind == "ArmorId":
            return f"ValueSlot::u64(({v}).index() as u64)"
        if kind == "NativeF32Bits":
            return f"ValueSlot::i64(i64::from(({v}).bits()))"
        if kind == "NativeF64Bits":
            return f"ValueSlot::u64(({v}).bits())"
        if kind == "SimFixed":
            return f"ValueSlot::i64(i64::from(({v}).to_bits()))"
        # public tuple struct fields
        if raw == "u64":
            return f"ValueSlot::u64(({v}).0 as u64)"
        return f"ValueSlot::i64(i64::from(({v}).0))"
    return None


# Public root getters that only exist behind a feature flag unavailable to the
# default read-model host build (the extractor records them under the root's
# impl module rather than the feature module, so the generator filters them).
FEATURE_GATED = {
    ("vera20k_core::sim::world::Simulation", "trainer_available"),
    ("vera20k_core::sim::world::Simulation", "trainer_modified"),
    ("vera20k_core::sim::world::Simulation", "debug_reveal_map"),
    ("vera20k_core::sim::world::Simulation", "debug_event_logging"),
    ("vera20k_core::sim::world::Simulation", "cheat_flags"),
    ("vera20k_core::sim::world::Simulation", "telemetry_snapshot"),
    ("vera20k_core::sim::world::Simulation", "report_point"),
    ("vera20k_core::sim::game_entity::GameEntity", "debug_log"),
}


def classify_display(inv: Inventory, display: str):
    """Returns (plan, None) or (None, reason)."""
    node = parse_type(display)

    def walk(n, optional=False):
        k = n["k"]
        if k == "named":
            base = n["base"]
            if base == "Option":
                if optional:
                    return None, "nested-option-return"
                if len(n["args"]) != 1:
                    return None, "unsupported-type"
                return walk(parse_type(n["args"][0]), True)
            if base in ("Result",):
                return None, "result-return"
            if base in ("Box", "Arc", "Rc", "Cow", "Vec", "BTreeSet", "BTreeMap", "HashMap", "HashSet", "Sparse", "Option"):
                return None, "composite-return" if base != "Option" else "nested-option-return"
            if base in SIGNED or base in UNSIGNED or base in FLOATS or base == "bool":
                return {
                    "kind": base,
                    "optional": optional,
                    "raw": (
                        "bool" if base == "bool"
                        else "f64" if base in FLOATS
                        else "u64" if (base in ("u64", "usize"))
                        else "i64"
                    ),
                    "cs_type": (("bool" if base == "bool" else
                                 SIGNED.get(base, UNSIGNED.get(base, FLOATS.get(base, ("", ""))))[0]) + ("?" if optional else "")),
                    "semantic": display.strip(),
                    "projection": None,
                }, None
            if base in ("str", "String"):
                return None, "non-scalar-string"
            t = inv.resolve_named(n)
            if t is None:
                # Alias / external / unknown named type: only known wrappers.
                if base in WRAPPERS:
                    return wrap_plan(base, optional, display), None
                return None, "composite-return"
            if t["kind"] == "enum":
                if not inv.is_fieldless_enum(t):
                    return None, "data-carrying-enum"
                return {
                    "kind": "enum",
                    "enum_owner": t["id"],
                    "optional": optional,
                    "raw": "i64",
                    "cs_type": "long" + ("?" if optional else ""),
                    "semantic": t["id"],
                    "projection": f"enum discriminant ({t['name']})",
                }, None
            if t["kind"] == "type_alias":
                if base == "AnimId":
                    return wrap_plan("AnimId", optional, display), None
                if base == "SimFixed":
                    return wrap_plan("SimFixed", optional, display), None
                return None, "type-alias-composite"
            # struct (newtype wrappers known by name)
            if base in WRAPPERS:
                return wrap_plan(base, optional, display), None
            return None, "composite-return"
        if k == "ref":
            inner = n["inner"]
            if inner.get("k") == "named" and inner.get("base") in ("str", "String"):
                return None, "non-scalar-string"
            if inner.get("k") == "array":
                return None, "composite-return"
            return None, "reference-return"
        if k == "array" or k == "tuple":
            return None, "composite-return"
        if k == "unit" or k == "never":
            return None, "unit-return"
        if k == "opaque":
            return None, "opaque-return"
        if k == "ptr":
            return None, "pointer-return"
        return None, "unsupported-type"

    def wrap_plan(base, optional, display):
        target, raw, cs, sem = WRAPPERS[base]
        return {
            "kind": base,
            "optional": optional,
            "raw": raw,
            "cs_type": cs + ("?" if optional else ""),
            "semantic": f"{display.strip()} -> {sem}",
            "projection": sem,
            "target_type": target,
        }

    return walk(node, False)


# ---------------------------------------------------------------------------
# Method parameters (netstring customArg decoding)
# ---------------------------------------------------------------------------
RULESET_ID = "vera20k_core::rules::ruleset::RuleSet"

# Inventory owner ids whose declaring module is private but whose type is
# publicly re-exported at another stable path (`pub use` in the engine).
ENUM_PUBLIC_PATHS = {
    "vera20k_core::sim::world::move_cell_input::MoveAction": "vera20k_core::sim::world::MoveAction",
    "vera20k_core::sim::anim_class::object::AnimRemap": "vera20k_core::sim::anim_class::AnimRemap",
    "vera20k_core::sim::world::world_orders::EngineerBuildingAction": "vera20k_core::sim::world::EngineerBuildingAction",
    "vera20k_core::sim::world::world_orders::EntryBaseAction": "vera20k_core::sim::world::EntryBaseAction",
    "vera20k_core::sim::world::world_orders::EntryClickAction": "vera20k_core::sim::world::EntryClickAction",
    "vera20k_core::sim::combat::attack_target::TargetKind": "vera20k_core::sim::combat::TargetKind",
}

WRAPPER_ARG_CTORS = {
    "InternedId": ("u32", "vera20k_core::sim::intern::InternedId::from_index"),
    "TypeHandle": ("u32", "vera20k_core::rules::ruleset::TypeHandle"),
    "CountryIdx": ("u16", "vera20k_core::rules::ruleset::CountryIdx"),
    "SideIdx": ("u8", "vera20k_core::rules::ruleset::SideIdx"),
    "VoxelAnimTypeId": ("u32", "vera20k_core::rules::voxel_anim_type::VoxelAnimTypeId"),
    "ParticleTypeId": ("u32", "vera20k_core::rules::particle_type::ParticleTypeId"),
    "ParticleSystemTypeId": ("u32", "vera20k_core::rules::particle_system_type::ParticleSystemTypeId"),
    "HouseColorIndex": ("u8", "vera20k_core::rules::house_colors::HouseColorIndex"),
    "TubeId": ("u16", "vera20k_core::map::tube_facts::TubeId"),
    "TiberiumTypeId": ("u8", "vera20k_core::rules::tiberium_type::TiberiumTypeId"),
}


def enum_helper_name(tid: str) -> str:
    return f"__enum_{fnv1a32(tid.encode('utf-8')):08x}"


def plan_encoding(pp: dict) -> str:
    mode = pp["mode"]
    if mode == "bool":
        return "netstring:bool"
    if mode in ("str", "string"):
        return "netstring:utf8"
    if mode == "wrapper":
        return f"netstring:decimal:{pp['rust_type']}"
    if mode == "enum":
        return f"netstring:enum-i64:{pp['rust_type']}"
    if mode == "tuple":
        return "netstring:tuple"
    if mode == "option":
        return "netstring:option"
    return "netstring:decimal"


def plan_local_type(pp: dict) -> str:
    mode = pp["mode"]
    if mode == "bool":
        return "bool"
    if mode == "str":
        return "&str"
    if mode == "string":
        return "String"
    if mode == "wrapper":
        return pp["type_path"]
    if mode == "enum":
        return pp["enum_path"]
    if mode == "option":
        return f"Option<{plan_local_type(pp['inner_plan'])}>"
    if mode == "tuple":
        return pp["rust_type"]
    return pp["rust_type"]


def _scalar_component_plan(inv: Inventory, display: str):
    """Param plan restricted to single-netstring scalar forms (tuple members)."""
    pp = param_plan(inv, {"type": display})
    if pp is None:
        return None
    if pp["mode"] not in ("bool", "str", "string", "wrapper", "enum", *SIGNED, *UNSIGNED, *FLOATS, "u64"):
        return None
    if pp.get("pass_ref"):
        return None
    return pp


def _make_enum_or_wrapper_plan(inv: Inventory, node: dict, pass_ref: bool = False):
    base = node.get("base")
    if base in WRAPPER_ARG_CTORS:
        raw, ctor = WRAPPER_ARG_CTORS[base]
        t = inv.resolve_named(node)
        if t is None:
            return None
        type_path = (
            "vera20k_core::sim::intern::InternedId"
            if base == "InternedId"
            else ctor
        )
        return {
            "enc": raw, "rust_type": base, "ctor": ctor, "type_path": type_path,
            "encoding": f"netstring:decimal:{base}", "mode": "wrapper", "raw": raw,
            "pass_ref": pass_ref,
        }
    t = inv.resolve_named(node)
    if t is not None and t["kind"] == "enum" and inv.is_fieldless_enum(t):
        variants = inv.enum_arg_variants(t)
        enum_path = inv.public_type_path(t)
        if variants and enum_path:
            return {
                "enc": "enum", "rust_type": t["name"], "enum_id": t["id"],
                "enum_path": enum_path, "variants": variants,
                "encoding": f"netstring:enum-i64:{t['name']}", "mode": "enum",
                "helper": enum_helper_name(t["id"]), "pass_ref": pass_ref,
            }
    return None


def param_plan(inv: Inventory, param: dict):
    """Returns a parameter decoding plan, or None when the parameter is not
    representable in the netstring customArg channel.

    Modes: scalar primitives/wrappers/enums/str/String, auto (&RuleSet),
    tuple(components...) [flattened netstrings], option(inner) [tag netstring
    "0"/"1" then inner netstring when Some], and pass_ref for &Enum/&Wrapper.
    """
    raw = (param.get("type") or "").strip()
    node = parse_type(raw)
    pass_ref = False
    if node["k"] == "ref":
        inner = node["inner"]
        if inner["k"] == "named":
            base = inner["base"]
            if base == "str":
                return {
                    "enc": "str", "rust_type": "&str", "encoding": "netstring:utf8",
                    "mode": "str",
                }
            if base == "RuleSet":
                t = inv.resolve_named(inner)
                if t is not None and t["id"] == RULESET_ID:
                    return {
                        "enc": "auto", "rust_type": "&RuleSet", "encoding": "automatic:port-rules",
                        "mode": "auto", "expr": "port.rules",
                    }
            ew = _make_enum_or_wrapper_plan(inv, inner, pass_ref=True)
            if ew is not None:
                return ew
            return None
        if inner["k"] == "tuple":
            node = inner
            raw = inner["text"]
            pass_ref = True
        else:
            return None
    if node["k"] == "tuple":
        inner_text = node["text"].strip()
        elems = [e.strip() for e in split_top_level(inner_text[1:-1], ",") if e.strip()]
        if not elems:
            return None
        components = []
        for i, elem in enumerate(elems):
            cp = _scalar_component_plan(inv, elem)
            if cp is None:
                return None
            components.append({
                "name": str(i), "type": elem, "encoding": plan_encoding(cp),
                "mode": cp["mode"], "plan": cp,
            })
        return {
            "enc": "tuple", "rust_type": inner_text, "encoding": "netstring:tuple",
            "mode": "tuple", "components": components, "pass_ref": pass_ref,
        }
    if node["k"] != "named":
        return None
    base = node["base"]
    if base == "Option" and len(node["args"]) == 1:
        inner_raw = node["args"][0].strip()
        ip = _scalar_component_plan(inv, inner_raw)
        if ip is None or ip.get("pass_ref"):
            return None
        return {
            "enc": "option", "rust_type": raw, "encoding": "netstring:option",
            "mode": "option", "inner_plan": ip,
            "inner_type": plan_local_type(ip),
            "inner_encoding": plan_encoding(ip),
            "inner_spec_type": ip["rust_type"],
        }
    if base == "bool":
        return {"enc": "bool", "rust_type": "bool", "encoding": "netstring:bool", "mode": "bool"}
    if base in SIGNED or base in UNSIGNED or base in FLOATS:
        return {
            "enc": base, "rust_type": base,
            "encoding": "netstring:decimal", "mode": base,
        }
    if base == "AnimId":
        return {"enc": "u64", "rust_type": "u64", "encoding": "netstring:decimal", "mode": "u64"}
    if base == "String":
        return {"enc": "string", "rust_type": "String", "encoding": "netstring:utf8", "mode": "string"}
    if base == "str":
        return {"enc": "str", "rust_type": "&str", "encoding": "netstring:utf8", "mode": "str"}
    return _make_enum_or_wrapper_plan(inv, node, pass_ref=False)


# ---------------------------------------------------------------------------
# Object-graph traversal: types reachable from OreoPort's public roots
# ---------------------------------------------------------------------------
def graph_edge_target(inv: Inventory, m: dict):
    """Returns the struct type reached by reading a public field/getter, or None.

    Traversable shapes: `T`, `&T`, `&mut`-free references, `Box<T>`, `Option<T>`
    and `Option<&T>` where T is a non-generic public struct. Collections,
    slices, tuples, trait objects and enums are not receiver paths.
    """
    if m["eligibility"] != "auto" or m["kind"] not in ("field", "getter"):
        return None
    if (m["owner"], m["name"]) in FEATURE_GATED:
        return None
    if m.get("params"):
        return None
    if m["kind"] == "getter" and m.get("receiver") != "&self":
        if not (m.get("receiver") == "self" and inv.is_by_value_copy_getter(m)):
            return None
    node = parse_type((m.get("returns") or {}).get("display") or "")
    optional = False
    ref_kind = False
    boxed = False
    if node["k"] == "named" and node["base"] == "Option":
        if len(node["args"]) != 1:
            return None
        optional = True
        node = parse_type(node["args"][0])
    if node["k"] == "ref":
        ref_kind = True
        node = node["inner"]
    if node["k"] == "named" and node["base"] in ("Box",):
        if len(node["args"]) != 1:
            return None
        boxed = True
        node = parse_type(node["args"][0])
        if node["k"] == "ref":
            return None
    if node["k"] != "named":
        return None
    if node["base"] in (
        "Option", "Result", "Vec", "String", "str", "Arc", "Rc", "Cow", "Sparse",
        "BTreeMap", "BTreeSet", "HashMap", "HashSet", "Box",
    ):
        return None
    t = inv.resolve_named(node)
    if t is None or t["kind"] != "struct" or t.get("generics"):
        return None
    if t["id"] in ROOTS:
        return None
    return {"type": t["id"], "optional": optional, "ref": ref_kind, "boxed": boxed}


def path_step_prelude(parent_var: str, m: dict, edge: dict, child_idx: int):
    var = f"node{child_idx}"
    owned = f"owned{child_idx}"
    name = m["name"]
    optional, ref_kind, boxed = edge["optional"], edge["ref"], edge["boxed"]
    lines = []
    if m["kind"] == "field":
        access = f"{parent_var}.{name}"
        if optional:
            if ref_kind:
                lines.append(f"let Some({var}) = {access} else {{ return ValueSlot::missing(); }};")
            else:
                lines.append(f"let Some({var}) = {access}.as_ref() else {{ return ValueSlot::missing(); }};")
        elif boxed:
            lines.append(f"let {var} = &*{access};")
        elif ref_kind:
            lines.append(f"let {var} = {access};")
        else:
            lines.append(f"let {var} = &{access};")
    else:
        call = f"{parent_var}.{name}()"
        if optional:
            if ref_kind:
                lines.append(f"let Some({var}) = {call} else {{ return ValueSlot::missing(); }};")
            else:
                lines.append(f"let {owned} = {call};")
                lines.append(f"let Some({var}) = {owned}.as_ref() else {{ return ValueSlot::missing(); }};")
        elif ref_kind:
            lines.append(f"let {var} = {call};")
        elif boxed:
            lines.append(f"let {owned} = {call};")
            lines.append(f"let {var} = &*{owned};")
        else:
            lines.append(f"let {owned} = {call};")
            lines.append(f"let {var} = &{owned};")
    return var, lines


def build_paths(inv: Inventory):
    """Breadth-first public receiver paths from every direct OreoPort root."""
    import collections as _c
    paths = {}
    queue = _c.deque()
    for owner, meta in ROOTS.items():
        paths[owner] = {
            "var": "root",
            "path_prelude": "",
            "root_owner": owner,
            "resolver": meta["resolver"],
            "access_path": [],
        }
        queue.append(owner)
    next_idx = 1
    while queue:
        owner = queue.popleft()
        parent = paths[owner]
        for m in inv.members_by_owner[owner]:
            edge = graph_edge_target(inv, m)
            if edge is None:
                continue
            tid = edge["type"]
            if tid in paths:
                continue
            var, lines = path_step_prelude(parent["var"], m, edge, next_idx)
            combined = parent["path_prelude"]
            if combined:
                combined += "\n"
            combined += "\n".join(lines)
            paths[tid] = {
                "var": var,
                "path_prelude": combined,
                "root_owner": parent["root_owner"],
                "resolver": parent["resolver"],
                "access_path": parent["access_path"] + [{
                    "kind": m["kind"],
                    "name": m["name"],
                    "optional": edge["optional"],
                }],
            }
            next_idx += 1
            queue.append(tid)
    return paths


def path_display(root_name: str, access_path: list) -> str:
    text = root_name
    for step in access_path:
        text += "." + step["name"] + ("()" if step["kind"] == "getter" else "")
        if step.get("optional"):
            text += "?"
    return text


# ---------------------------------------------------------------------------
# Accessor construction
# ---------------------------------------------------------------------------
class Accessor:
    __slots__ = (
        "accessor_id", "key", "owner", "owner_name", "name", "kind", "index",
        "receiver", "params", "returns_display", "returns_kind", "state",
        "reason", "rust_expr", "root", "root_owner", "semantic", "cs_type",
        "conversion", "custom_arg", "params_encoded", "plan", "member",
        "prologue", "param_encoding", "enum_helpers", "path_prelude", "path",
        "access_path",
        # Phase 2 composite-view metadata (additive; only emitted when set).
        "derived", "origin_accessor_id", "parent_accessor_id", "exposed",
        "member_name", "codec", "optional", "children", "length_accessor_id",
        "byte_accessor_id", "item_accessor_id", "item_codec", "item_cs_type",
        "item_byte_accessor_id", "variants", "promoted_from_accessor_id",
    )

    def __init__(self, **kw):
        for name in self.__slots__:
            setattr(self, name, kw.get(name))

    def to_spec(self):
        data = {
            "accessor_id": self.accessor_id,
            "key": self.key,
            "owner": self.owner,
            "owner_name": self.owner_name,
            "name": self.name,
            "kind": self.kind,
            "index": self.index,
            "receiver": self.receiver,
            "params": self.params,
            "returns_display": self.returns_display,
            "returns_kind": self.returns_kind,
            "conversion": self.conversion,
            "root": self.root,
            "root_owner": self.root_owner,
            "state": self.state,
            "reason": self.reason,
            "rust_expr": self.rust_expr,
            "cs_type": self.cs_type,
            "semantic": self.semantic,
            "custom_arg": self.custom_arg,
            "param_encoding": self.param_encoding or [],
            "path": self.path,
            "access_path": self.access_path or [],
        }
        for key in (
            "derived", "origin_accessor_id", "parent_accessor_id", "exposed",
            "member_name", "codec", "optional", "children", "length_accessor_id",
            "byte_accessor_id", "item_accessor_id", "item_codec", "item_cs_type",
            "item_byte_accessor_id", "variants", "promoted_from_accessor_id",
        ):
            value = getattr(self, key)
            if value is not None:
                data[key] = value
        return data


def member_receiver(m):
    if m["kind"] == "field":
        return "none"
    return m.get("receiver")


def build_accessors(inv: Inventory):
    occurrences = collections.Counter()
    seen_ids = {}
    accessors = []
    paths = build_paths(inv)
    for m in inv.raw["members"]:
        if m["kind"] == "variant":
            continue
        triple = (m["owner"], m["kind"], m["name"])
        idx = occurrences[triple]
        occurrences[triple] += 1
        key = f"{m['owner']}#{m['kind']}:{m['name']}#{idx}"
        aid = fnv1a32(key.encode("utf-8"))
        if aid in seen_ids:
            raise SystemExit(f"FNV-1a32 collision: {key} vs {seen_ids[aid]}")
        seen_ids[aid] = key
        acc = Accessor(
            accessor_id=aid,
            key=key,
            owner=m["owner"],
            owner_name=m["owner_name"],
            name=m["name"],
            kind=m["kind"],
            index=idx,
            receiver=member_receiver(m),
            params=m.get("params") or [],
            returns_display=(m.get("returns") or {}).get("display"),
            returns_kind=(m.get("returns") or {}).get("kind"),
            conversion="Identity",
            custom_arg=bool(m.get("params")),
            root="none",
            root_owner=None,
            state="deferred",
            reason=None,
            rust_expr=None,
            semantic=None,
            cs_type=None,
            member=m,
        )
        evaluate(inv, acc, paths)
        accessors.append(acc)
    return expand_phase2(inv, accessors, paths)


def evaluate(inv: Inventory, acc: Accessor, paths: dict):
    m = acc.member
    display = acc.returns_display or ""
    # Default semantic/cs_type best effort for deferred rows.
    node = parse_type(display)
    if node["k"] == "named" and node["base"] not in ("Option",):
        acc.semantic = display
        acc.cs_type = None
    elif node["k"] == "unit":
        acc.semantic = "()"
        acc.cs_type = "void"
    else:
        acc.semantic = display

    if m["eligibility"] != "auto":
        acc.reason = m.get("reason") or "deferred"
        return
    if m["kind"] == "method":
        # v1 extractor emits every method as deferred; never auto here.
        acc.reason = m.get("reason") or "method-deferred"
        return
    if m["kind"] == "field" and m.get("const"):
        acc.reason = "associated-const"
        return
    if acc.params and m["kind"] != "getter" and m["kind"] != "method":
        acc.reason = "parameterized-unsupported"
        return
    if m["kind"] == "getter" and acc.receiver == "self":
        if not inv.is_by_value_copy_getter(m):
            acc.reason = "by-value-receiver"
            return
    if m["kind"] == "getter" and acc.receiver != "&self":
        if not (acc.receiver == "self" and inv.is_by_value_copy_getter(m)):
            acc.reason = f"unsupported-receiver:{acc.receiver}"
            return
    if (acc.owner, acc.name) in FEATURE_GATED:
        acc.reason = "feature-gated-unavailable"
        return
    path = paths.get(acc.owner)
    if path is None:
        acc.reason = "no-public-root"
        return
    plan, reason = classify_display(inv, display)
    if plan is None:
        acc.reason = reason
        return
    if acc.params:
        param_plans = [param_plan(inv, p) for p in acc.params]
        if any(
            pp is not None and (pp.get("pass_ref") or pp["mode"] in ("tuple", "option"))
            for pp in param_plans
        ):
            # Tuple/Option/ref-passed parameters use the phase-2 argument
            # channel; leave the canonical row for view expansion/promotion.
            acc.reason = "phase2-parameter-encoding"
            return
        acc.param_encoding = []
        acc.enum_helpers = []
        for p, pp in zip(acc.params, param_plans):
            if pp is None:
                acc.reason = f"unsupported-parameter:{p.get('type')}"
                return
            acc.param_encoding.append({
                "name": p.get("name"),
                "type": p.get("type"),
                "encoded": pp["mode"] != "auto",
                "encoding": pp["encoding"],
                "rust_type": pp["rust_type"],
            })
        encoded_count = sum(1 for pp in param_plans if pp["mode"] != "auto")
        acc.custom_arg = encoded_count > 0
        prologue_lines = []
        if encoded_count:
            prologue_lines.append("let mut rest: &str = arg;")
        call_args = []
        for i, (p, pp) in enumerate(zip(acc.params, param_plans)):
            mode = pp["mode"]
            var = f"arg{i}"
            if mode == "auto":
                call_args.append(pp["expr"])
                continue
            if mode == "bool":
                prologue_lines.append(
                    f"let {var}: bool = match arg_bool(&mut rest) {{ Some(value) => value, None => return ValueSlot::invalid_argument() }};"
                )
            elif mode in SIGNED or mode in UNSIGNED or mode in FLOATS or mode in ("u64",):
                prologue_lines.append(
                    f"let {var}: {pp['rust_type']} = match arg_str(&mut rest).and_then(|value| value.parse::<{pp['rust_type']}>().ok()) "
                    f"{{ Some(value) => value, None => return ValueSlot::invalid_argument() }};"
                )
            elif mode == "str":
                prologue_lines.append(
                    f"let {var}: &str = match arg_str(&mut rest) {{ Some(value) => value, None => return ValueSlot::invalid_argument() }};"
                )
            elif mode == "string":
                prologue_lines.append(
                    f"let {var}: String = match arg_str(&mut rest) {{ Some(value) => value.to_owned(), None => return ValueSlot::invalid_argument() }};"
                )
            elif mode == "wrapper":
                raw = pp["raw"]
                prologue_lines.append(
                    f"let {var}: {pp['type_path']} = "
                    f"match arg_str(&mut rest).and_then(|value| value.parse::<{raw}>().ok()) "
                    f"{{ Some(value) => {pp['ctor']}(value), None => return ValueSlot::invalid_argument() }};"
                )
            elif mode == "enum":
                acc.enum_helpers.append((pp["helper"], pp["enum_path"], pp["variants"]))
                prologue_lines.append(
                    f"let {var}: {pp['enum_path']} = match arg_i64(&mut rest).and_then({pp['helper']}) "
                    f"{{ Some(value) => value, None => return ValueSlot::invalid_argument() }};"
                )
            else:
                acc.reason = f"unsupported-parameter:{p.get('type')}"
                return
            call_args.append(var)
        if encoded_count:
            prologue_lines.append(
                "if !rest.is_empty() { return ValueSlot::invalid_argument(); }"
            )
        acc.prologue = "\n            ".join(prologue_lines)
    else:
        acc.prologue = ""
        acc.param_encoding = []
        acc.enum_helpers = []
    # Build the real public Rust expression.
    base_var = path["var"]
    if m["kind"] == "field":
        value_expr = f"{base_var}.{acc.name}"
    else:
        value_expr = f"{base_var}.{acc.name}({', '.join(call_args) if acc.params else ''})"
    rust_expr = build_value_expr(plan, value_expr)
    if rust_expr is None:
        acc.reason = "unsupported-projection"
        return
    acc.plan = plan
    acc.root = path["resolver"]
    acc.root_owner = path["root_owner"]
    acc.path_prelude = path["path_prelude"]
    acc.access_path = path["access_path"]
    acc.path = path_display(inv.types[path["root_owner"]]["name"], path["access_path"])
    acc.state = "implemented"
    acc.reason = None
    acc.cs_type = plan["cs_type"]
    acc.semantic = plan["semantic"]
    acc.rust_expr = rust_expr


def build_value_expr(plan, value_expr: str) -> str | None:
    if plan["optional"]:
        if plan["kind"] == "enum":
            return (
                f"match &({value_expr}) {{ Some(value) => ValueSlot::i64((*value).clone() as i64), "
                f"None => ValueSlot::missing() }}"
            )
        inner = scalar_expr(plan["kind"], "value")
        if inner is None:
            return None
        return f"match {value_expr} {{ Some(value) => {inner}, None => ValueSlot::missing() }}"
    return scalar_expr(plan["kind"], value_expr)


# ---------------------------------------------------------------------------
# Phase 2: composite / reference / sequence / string / enum views
# ---------------------------------------------------------------------------
PHASE2_SKIP_REASONS = {
    "mutating-receiver", "associated-function", "cfg-conditional",
    "by-value-receiver", "unsafe", "feature-gated-unavailable",
    "unit-return", "opaque-return", "pointer-return", "result-return",
    "nested-option-return", "unsupported-projection", "type-alias-composite",
    "associated-const",
}
MAX_VIEW_DEPTH = 10
EMPTY_ARG_CHECK = "if !rest.is_empty() { return ValueSlot::invalid_argument(); }"
PARSE_CALL_RE = re.compile(r"arg_(?:bool|str|i64)\(&mut rest\)")
ARG_INDEX_PARSE = (
    "let index: usize = match arg_str(&mut rest).and_then(|value| value.parse::<usize>().ok()) "
    "{ Some(value) => value, None => return ValueSlot::invalid_argument() };"
)
ARG_BYTE_INDEX_PARSE = (
    "let byte_index: usize = match arg_str(&mut rest).and_then(|value| value.parse::<usize>().ok()) "
    "{ Some(value) => value, None => return ValueSlot::invalid_argument() };"
)
# Documented panicking getters that have an equivalent public Option-returning
# safe form. Generated arms read the safe form and report Missing when the
# receiver has no value for that component (never call the panicking form).
SAFE_GETTER_SUBSTITUTES = {
    ("vera20k_core::sim::game_entity::GameEntity", "building_construction_control"):
        ("built_construction_control", "Option<[i32; 3]>"),
}


def safe_pascal(text: str) -> str:
    parts = re.split(r"[^A-Za-z0-9]+", text)
    out = "".join(p[:1].upper() + p[1:] for p in parts if p)
    if not out:
        out = "Value"
    if out[0].isdigit():
        out = "N" + out
    return out


class Phase2Builder:
    """Expands readable composite values into views + derived scalar/helper rows.

    Existing inventory rows keep their ids/keys and scalar semantics. A direct
    root member that previously deferred as composite/reference/tuple/array/
    Vec/string/enum becomes the root view row (same id) and all descendants are
    appended as deterministic derived rows (FNV-1a32 of a derived key).
    """

    def __init__(self, inv: Inventory, accessors: list, paths: dict):
        self.inv = inv
        self.rows = accessors
        self.paths = paths
        self.by_id = {a.accessor_id: a for a in accessors}
        self.used_keys = {a.key: a.accessor_id for a in accessors}
        self.used_ids = dict(self.by_id)
        self.derived_by_key = {}
        self.counter = 0
        self.existing_leaf = {}
        self.member_names = set()
        for a in accessors:
            if getattr(a, "derived", None):
                continue
            if a.root_owner and a.state == "implemented":
                key = (
                    a.root_owner, self.steps_tuple(a.access_path or []),
                    a.owner, a.kind, a.name, a.index,
                )
                self.existing_leaf[key] = a

    # -- small helpers ----------------------------------------------------
    @staticmethod
    def steps_tuple(steps):
        return tuple((s.get("kind"), s.get("name"), bool(s.get("optional"))) for s in (steps or []))

    def next_id(self, prefix: str) -> str:
        self.counter += 1
        return f"{prefix}{self.counter}"

    def path_for(self, root_owner: str, steps: list) -> str:
        return path_display(self.inv.types[root_owner]["name"], steps)

    def member_token(self, m: dict) -> str:
        return f"m:{m['kind']}:{m['name']}#{self.inv.member_index[m['id']]}"

    @staticmethod
    def member_role(m: dict) -> str:
        if m.get("params"):
            return "method"
        return "field" if m["kind"] == "field" else "getter"

    def make_member_name(self, steps: list, suffix: str = "") -> str:
        base = "".join(safe_pascal(str(s.get("name") or "")) for s in steps)
        candidate = base + suffix
        if not candidate or candidate[0].isdigit():
            candidate = "View" + candidate
        return candidate

    def aggregate_cs_type(self, shape: dict) -> str:
        codec = shape.get("codec")
        if codec == "view":
            return shape["type"]["name"]
        if codec == "string":
            return "string"
        if codec == "vec":
            return "list"
        if codec == "array":
            return "array"
        if codec == "tuple":
            return "tuple"
        if codec == "enum":
            return shape["type"]["name"]
        if codec == "result":
            return "Result"
        if codec == "sparse":
            return "Sparse"
        return "object"

    # -- parameter parsing (mirrors evaluate's netstring channel) ----------
    def _emit_scalar_param(self, pp: dict, var: str, lines: list, enum_helpers: list) -> bool:
        mode = pp["mode"]
        if mode == "bool":
            lines.append(
                f"let {var}: bool = match arg_bool(&mut rest) {{ Some(value) => value, None => return ValueSlot::invalid_argument() }};"
            )
        elif mode in SIGNED or mode in UNSIGNED or mode in FLOATS or mode == "u64":
            lines.append(
                f"let {var}: {pp['rust_type']} = match arg_str(&mut rest).and_then(|value| value.parse::<{pp['rust_type']}>().ok()) "
                f"{{ Some(value) => value, None => return ValueSlot::invalid_argument() }};"
            )
        elif mode == "str":
            lines.append(
                f"let {var}: &str = match arg_str(&mut rest) {{ Some(value) => value, None => return ValueSlot::invalid_argument() }};"
            )
        elif mode == "string":
            lines.append(
                f"let {var}: String = match arg_str(&mut rest) {{ Some(value) => value.to_owned(), None => return ValueSlot::invalid_argument() }};"
            )
        elif mode == "wrapper":
            raw = pp["raw"]
            lines.append(
                f"let {var}: {pp['type_path']} = match arg_str(&mut rest).and_then(|value| value.parse::<{raw}>().ok()) "
                f"{{ Some(value) => {pp['ctor']}(value), None => return ValueSlot::invalid_argument() }};"
            )
        elif mode == "enum":
            enum_helpers.append((pp["helper"], pp["enum_path"], pp["variants"]))
            lines.append(
                f"let {var}: {pp['enum_path']} = match arg_i64(&mut rest).and_then({pp['helper']}) "
                f"{{ Some(value) => value, None => return ValueSlot::invalid_argument() }};"
            )
        else:
            return False
        return True

    def param_parse(self, params: list):
        if not params:
            return {"encoding": [], "enum_helpers": [], "lines": [], "call_args": [], "custom_arg": False}
        plans = [param_plan(self.inv, p) for p in params]
        encoding = []
        enum_helpers = []
        lines = []
        call_args = []
        encoded_count = 0
        for p, pp in zip(params, plans):
            if pp is None:
                return None
            if pp["mode"] != "auto":
                encoded_count += 1
            if pp["mode"] == "tuple":
                encoding.append({
                    "name": p.get("name"), "type": p.get("type"), "encoded": True,
                    "encoding": "netstring:tuple",
                    "arg_count": len(pp["components"]),
                    "components": [
                        {"name": c["name"], "type": c["type"], "encoding": c["encoding"]}
                        for c in pp["components"]
                    ],
                    "rust_type": pp["rust_type"],
                })
            elif pp["mode"] == "option":
                encoding.append({
                    "name": p.get("name"), "type": p.get("type"), "encoded": True,
                    "encoding": "netstring:option",
                    "inner_type": pp["inner_spec_type"],
                    "inner_encoding": pp["inner_encoding"],
                    "rust_type": pp["rust_type"],
                })
            else:
                encoding.append({
                    "name": p.get("name"), "type": p.get("type"),
                    "encoded": pp["mode"] != "auto", "encoding": pp["encoding"],
                    "rust_type": pp["rust_type"],
                })
        if encoded_count:
            lines.append("let mut rest: &str = arg;")
        for i, (p, pp) in enumerate(zip(params, plans)):
            mode = pp["mode"]
            var = f"arg{i}"
            if mode == "auto":
                call_args.append(pp["expr"])
                continue
            if mode == "tuple":
                comp_vars = []
                for j, comp in enumerate(pp["components"]):
                    cv = f"{var}_c{j}"
                    if not self._emit_scalar_param(comp["plan"], cv, lines, enum_helpers):
                        return None
                    comp_vars.append(cv)
                lines.append(f"let {var} = ({', '.join(comp_vars)});")
                call_args.append(f"&{var}" if pp.get("pass_ref") else var)
                continue
            if mode == "option":
                tag = f"{var}_tag"
                inner_var = f"{var}_inner"
                inner_plan = pp["inner_plan"]
                lines.append(
                    f"let {tag}: bool = match arg_str(&mut rest) {{ Some(\"0\") | Some(\"false\") => false, "
                    f"Some(\"1\") | Some(\"true\") => true, _ => return ValueSlot::invalid_argument() }};"
                )
                inner_lines = []
                if not self._emit_scalar_param(inner_plan, inner_var, inner_lines, enum_helpers):
                    return None
                lines.append(f"let {var}: Option<{plan_local_type(inner_plan)}> = if {tag} {{")
                lines.extend("    " + line for line in inner_lines)
                lines.append(f"    Some({inner_var})")
                lines.append("} else { None };")
                call_args.append(var)
                continue
            if not self._emit_scalar_param(pp, var, lines, enum_helpers):
                return None
            call_args.append(f"&{var}" if pp.get("pass_ref") else var)
        if encoded_count:
            lines.append("if !rest.is_empty() { return ValueSlot::invalid_argument(); }")
        return {"encoding": encoding, "enum_helpers": enum_helpers, "lines": lines,
                "call_args": call_args, "custom_arg": bool(encoded_count)}

    def apply_param_parse(self, row, parse):
        row.param_encoding = parse["encoding"]
        row.enum_helpers = parse["enum_helpers"]
        row.custom_arg = parse["custom_arg"]

    # -- receiver binding --------------------------------------------------
    def binding_parts(self, display: str):
        node = parse_type(display)
        optional = False
        if node["k"] == "named" and node["base"] == "Option" and len(node["args"]) == 1:
            optional = True
            node = parse_type(node["args"][0])
        ref_kind = False
        if node["k"] == "ref":
            ref_kind = True
            node = node["inner"]
        boxed = False
        if node["k"] == "named" and node["base"] in ("Box", "Arc", "Rc") and len(node["args"]) == 1:
            boxed = True
            node = parse_type(node["args"][0])
        return optional, ref_kind, boxed, node

    def bind_member(self, parent_var: str, member: dict, call_args: list, display: str, lines: list):
        substitute = SAFE_GETTER_SUBSTITUTES.get((member.get("owner"), member.get("name")))
        if substitute is not None and member.get("kind") != "field":
            safe_name, _safe_display = substitute
            var = self.next_id("v")
            owned = self.next_id("ow")
            out = list(lines)
            call = f"{parent_var}.{safe_name}({', '.join(call_args)})"
            out.append(f"let Some({owned}) = {call} else {{ return ValueSlot::missing(); }};")
            out.append(f"let {var} = &{owned};")
            return var, out, False
        optional, ref_kind, boxed, _inner = self.binding_parts(display)
        var = self.next_id("v")
        owned = self.next_id("ow")
        name = member["name"]
        out = list(lines)
        if member["kind"] == "field":
            access = f"{parent_var}.{name}"
            if optional:
                if ref_kind:
                    out.append(f"let Some({var}) = {access} else {{ return ValueSlot::missing(); }};")
                else:
                    out.append(f"let Some({var}) = {access}.as_ref() else {{ return ValueSlot::missing(); }};")
            elif boxed:
                out.append(f"let {var} = &*{access};")
            elif ref_kind:
                out.append(f"let {var} = {access};")
            else:
                out.append(f"let {var} = &{access};")
        else:
            call = f"{parent_var}.{name}({', '.join(call_args)})"
            if optional:
                if ref_kind:
                    out.append(f"let Some({var}) = {call} else {{ return ValueSlot::missing(); }};")
                else:
                    out.append(f"let {owned} = {call};")
                    out.append(f"let Some({var}) = {owned}.as_ref() else {{ return ValueSlot::missing(); }};")
            elif ref_kind:
                out.append(f"let {var} = {call};")
            elif boxed:
                out.append(f"let {owned} = {call};")
                out.append(f"let {var} = &*{owned};")
            else:
                out.append(f"let {owned} = {call};")
                out.append(f"let {var} = &{owned};")
        return var, out, optional

    def bind_synthetic(self, access: str, display: str, lines: list):
        optional, ref_kind, boxed, _inner = self.binding_parts(display)
        var = self.next_id("v")
        owned = self.next_id("ow")
        out = list(lines)
        if optional:
            if ref_kind:
                out.append(f"let Some({var}) = {access} else {{ return ValueSlot::missing(); }};")
            else:
                # `access` is a place expression (array/tuple component), so
                # borrow `.as_ref()` directly instead of moving a non-Copy
                # element out of the parent array.
                out.append(f"let Some({var}) = ({access}).as_ref() else {{ return ValueSlot::missing(); }};")
        elif boxed:
            out.append(f"let {var} = &*{access};")
        elif ref_kind:
            out.append(f"let {var} = {access};")
        else:
            out.append(f"let {var} = &{access};")
        return var, out, optional

    def indexed_base_lines(self, parent_row) -> list:
        """Parent argument parsing lines for an indexed helper.

        The parent accessor's final "no trailing bytes" check is removed and
        its `rest` cursor is reused so the helper can parse the index from the
        bytes that follow the parent's encoded arguments. Netstring order for
        indexed helpers is therefore: parent encoded args (declaration order),
        then the index.
        """
        lines = []
        for line in (parent_row.path_prelude or "").split("\n"):
            stripped = line.strip()
            if not stripped or stripped == EMPTY_ARG_CHECK:
                continue
            lines.append(line)
        has_rest = any(line.strip() == "let mut rest: &str = arg;" for line in lines)
        if not has_rest:
            lines.append("let mut rest: &str = arg;")
        return lines

    def wrap_plan_var(self, plan: dict, var: str) -> str | None:
        kind = plan["kind"]
        if kind == "enum":
            return f"ValueSlot::i64((*{var}).clone() as i64)"
        return scalar_expr(kind, f"*{var}")

    # -- shape detection ---------------------------------------------------
    def shape_of(self, display: str):
        node = parse_type(display)
        optional = False
        if node["k"] == "named" and node["base"] == "Option":
            if len(node["args"]) != 1:
                return None
            optional = True
            node = parse_type(node["args"][0])
        if node["k"] == "ref":
            node = node["inner"]
        boxed = False
        if node["k"] == "named" and node["base"] in ("Box", "Arc", "Rc"):
            if len(node["args"]) != 1:
                return None
            boxed = True
            node = parse_type(node["args"][0])
            if node["k"] == "ref":
                node = node["inner"]
        k = node["k"]
        if k == "named":
            base = node["base"]
            if base in ("str", "String"):
                return {"codec": "string", "optional": optional, "semantic": display.strip()}
            if base in ("Vec", "VecDeque") and len(node["args"]) == 1:
                return {"codec": "vec", "optional": optional,
                        "elem_display": node["args"][0].strip(), "semantic": display.strip()}
            if base == "Result" and len(node["args"]) == 2:
                return {"codec": "result", "optional": optional,
                        "ok_display": node["args"][0].strip(),
                        "err_display": node["args"][1].strip(),
                        "semantic": display.strip()}
            if base == "Sparse" and len(node["args"]) == 1:
                return {"codec": "sparse", "optional": optional,
                        "arg_display": node["args"][0].strip(), "semantic": display.strip()}
            t = self.inv.resolve_named(node)
            if t is None:
                return None
            if t["kind"] == "enum":
                if self.inv.is_fieldless_enum(t):
                    return None
                path = self.inv.public_type_path(t)
                return {
                    "codec": "enum" if path else "private_enum_view",
                    "optional": optional, "type": t, "semantic": display.strip(),
                }
            if t["kind"] == "struct":
                return {"codec": "view", "optional": optional, "type": t, "semantic": display.strip()}
            return None
        if k == "tuple":
            text = node["text"].strip()
            inner = text[1:-1]
            elems = [e.strip() for e in split_top_level(inner, ",") if e.strip()]
            if not elems:
                return None
            return {"codec": "tuple", "optional": optional, "elements": elems, "semantic": display.strip()}
        if k == "array":
            text = node["text"].strip()
            if not (text.startswith("[") and text.endswith("]")):
                return None
            inner = text[1:-1]
            parts = split_top_level(inner, ";")
            if len(parts) == 2:
                length = parse_int_literal(parts[1].strip())
                if length is None or length < 0 or length > 256:
                    return None
                return {"codec": "array", "optional": optional, "length": length,
                        "elem_display": parts[0].strip(), "semantic": display.strip()}
            if len(parts) == 1 and parts[0].strip():
                return {"codec": "vec", "optional": optional, "elem_display": parts[0].strip(),
                        "semantic": display.strip()}
            return None
        return None

    # -- derived row factory ----------------------------------------------
    def register_derived(self, origin, parent_row, key_tokens: list, *, owner_id, owner_name,
                         name, kind, index, display, returns_kind=None, params=None,
                         member=None, member_name=None, exposed=False):
        key = origin.key + "/" + "/".join(key_tokens)
        if key in self.used_keys:
            raise SystemExit(f"duplicate derived key: {key}")
        aid = fnv1a32(key.encode("utf-8"))
        if aid in self.used_ids:
            raise SystemExit(f"derived id collision: {key} vs {self.used_ids[aid]}")
        row = Accessor(
            accessor_id=aid, key=key, owner=owner_id, owner_name=owner_name,
            name=name, kind=kind, index=index,
            receiver=member_receiver(member) if member is not None else ("&self" if kind in ("getter", "method") else "none"),
            params=params or [], returns_display=display, returns_kind=returns_kind,
            conversion="Identity", custom_arg=False, root="none", root_owner=None,
            state="deferred", reason=None, rust_expr=None, semantic=None, cs_type=None,
            member=member, derived=True, origin_accessor_id=origin.accessor_id,
            parent_accessor_id=parent_row.accessor_id if parent_row is not None else None,
            exposed=exposed, member_name=member_name, prologue="",
            param_encoding=[], enum_helpers=[],
        )
        self.rows.append(row)
        self.used_keys[key] = aid
        self.used_ids[aid] = key
        self.by_id[aid] = row
        self.derived_by_key[key] = row
        return row

    def remove_rows_from(self, start: int):
        for row in self.rows[start:]:
            self.used_keys.pop(row.key, None)
            self.used_ids.pop(row.accessor_id, None)
            self.by_id.pop(row.accessor_id, None)
            self.derived_by_key.pop(row.key, None)
        del self.rows[start:]

    def descriptor(self, row, *, role=None, name=None, index=None, indexed=False, extra=None):
        d = {
            "role": role or self.descriptor_role(row),
            "name": name if name is not None else row.name,
            "accessor_id": row.accessor_id,
            "codec": row.codec or "scalar",
            "optional": bool(row.optional) if row.optional is not None else (
                bool(row.plan.get("optional")) if row.plan else False
            ),
            "cs_type": row.cs_type,
            "semantic": row.semantic,
        }
        if index is not None:
            d["index"] = index
        if indexed:
            d["indexed"] = True
            d["index_arg"] = "netstring-decimal-usize"
        if row.params:
            d["params"] = row.params
            d["param_encoding"] = row.param_encoding or []
            d["custom_arg"] = bool(row.custom_arg)
        if row.codec and row.codec != "scalar":
            for key in (
                "children", "length_accessor_id", "byte_accessor_id", "item_accessor_id",
                "item_codec", "item_cs_type", "item_byte_accessor_id", "variants",
            ):
                value = getattr(row, key)
                if value is not None:
                    d[key] = value
        if extra:
            d.update(extra)
        return d

    def descriptor_role(self, row) -> str:
        if row.params:
            return "method"
        if row.kind == "field":
            return "field"
        if row.kind == "getter":
            return "getter"
        return row.kind or "component"

    # -- main node expansion ----------------------------------------------
    def expand_node(self, row, display: str, prelude: list, var: str, self_path: list,
                    tokens: list, depth: int, origin, root_owner: str, parent_id,
                    skip_self_return: bool = False):
        if depth > MAX_VIEW_DEPTH:
            return False
        row.state = "implemented"
        row.reason = None
        row.root = ROOTS[root_owner]["resolver"]
        row.root_owner = root_owner
        row.path_prelude = "\n".join(prelude)
        if row.derived:
            row.access_path = self_path
            row.path = self.path_for(root_owner, self_path)
            row.parent_accessor_id = parent_id
            row.origin_accessor_id = origin.accessor_id
            if row.exposed is None:
                row.exposed = False
        else:
            if row.path is None:
                row.path = self.inv.types[root_owner]["name"]
            if row.access_path is None:
                row.access_path = []
        plan, _reason = classify_display(self.inv, display)
        if plan is not None:
            expr = self.wrap_plan_var(plan, var)
            if expr is None:
                return False
            row.codec = "scalar"
            row.optional = bool(plan.get("optional"))
            row.plan = plan
            row.cs_type = plan["cs_type"]
            row.semantic = plan["semantic"]
            row.rust_expr = expr
            if row.derived and row.exposed:
                row.member_name = row.member_name or self.make_member_name(self_path)
            return True
        shape = self.shape_of(display)
        if shape is None:
            return False
        row.codec = shape["codec"]
        if shape["codec"] == "sparse":
            # Sparse<T> is exposed as a plain "view": is_stored() status child
            # plus the Deref<T> public members. No special client codec needed.
            row.codec = "view"
        row.optional = bool(shape.get("optional"))
        row.semantic = shape.get("semantic", display)
        row.cs_type = self.aggregate_cs_type(shape)
        codec = shape["codec"]
        if codec == "view":
            row.rust_expr = "ValueSlot::bool(true)"
            if skip_self_return:
                # A by-value `Self`-returning builder/method: the call yields a
                # fresh owner value. Executing it proves presence; expanding
                # the returned value's members again would duplicate the whole
                # owner tree at every by-value call site (RulePolicy.with_*),
                # so the returned view is presence-only and the method's own
                # scalar accessors remain reachable through the receiver.
                row.children = []
            else:
                row.children = self.expand_struct_children(
                    row, shape["type"]["id"], None, var, self_path, tokens, depth, origin, root_owner,
                    skip_self_return=False,
                )
            return True
        if codec == "sparse":
            row.rust_expr = "ValueSlot::bool(true)"
            row.children = self.expand_sparse_children(row, shape, var, self_path, tokens, depth, origin, root_owner)
            return True
        if codec == "string":
            row.rust_expr = f"ValueSlot::u64({var}.len() as u64)"
            row.length_accessor_id = row.accessor_id
            byte_row = self.make_byte_helper(row, origin, root_owner, var, tokens, self_path)
            row.byte_accessor_id = byte_row.accessor_id
            row.children = [self.descriptor(byte_row, role="byte", name="byte", indexed=True)]
            return True
        if codec == "vec":
            row.rust_expr = f"ValueSlot::u64({var}.len() as u64)"
            row.length_accessor_id = row.accessor_id
            return self.expand_vec(row, shape, var, self_path, tokens, depth, origin, root_owner)
        if codec == "array":
            row.rust_expr = f"ValueSlot::u64({shape['length']} as u64)"
            return self.expand_fixed_children(row, shape, var, self_path, tokens, depth, origin, root_owner, "element", "e")
        if codec == "tuple":
            row.rust_expr = f"ValueSlot::u64({len(shape['elements'])} as u64)"
            return self.expand_fixed_children(row, shape, var, self_path, tokens, depth, origin, root_owner, "component", "c")
        if codec == "enum":
            return self.expand_enum(row, shape, var, self_path, tokens, depth, origin, root_owner)
        if codec == "result":
            return self.expand_result(row, shape, var, self_path, tokens, depth, origin, root_owner)
        if codec == "private_enum_view":
            row.codec = "view"
            row.rust_expr = "ValueSlot::bool(true)"
            row.children = self.expand_struct_children(row, shape["type"]["id"], None, var, self_path, tokens, depth, origin, root_owner)
            return True
        return False

    def expand_result(self, row, shape, var, self_path, tokens, depth, origin, root_owner):
        """Result<T, E> view: own arm is the I64 tag (1 Ok / 0 Err).

        Payload accessors are emitted only when a payload shape can be bound and
        read honestly; first pass exposes the tag with empty payload lists for
        payload shapes not yet expanded (the Err String / Ok scalar cases can
        be added without changing this contract)."""
        row.rust_expr = f"ValueSlot::i64(match {var} {{ Ok(_) => 1, Err(_) => 0 }})"
        row.variants = [
            {"name": "Ok", "discriminant": 1, "payload": []},
            {"name": "Err", "discriminant": 0, "payload": []},
        ]
        row.children = []
        return True

    def member_readable(self, m: dict, type_info) -> bool:
        if m["kind"] == "variant":
            return False
        if (m["owner"], m["name"]) in FEATURE_GATED:
            return False
        if m.get("cfg"):
            return False
        if m["eligibility"] != "auto":
            return False
        if m["kind"] == "field":
            return not m.get("const")
        if m["kind"] in ("getter", "method"):
            recv = m.get("receiver")
            if recv == "&self":
                return True
            if recv == "self":
                return self.inv.is_by_value_copy_getter(m)
            return False
        return False

    def find_existing_leaf(self, root_owner: str, owner_id: str, parent_steps: list, m: dict):
        key = (
            root_owner, self.steps_tuple(parent_steps), owner_id, m["kind"], m["name"],
            self.inv.member_index[m["id"]],
        )
        row = self.existing_leaf.get(key)
        if row is not None and row.state == "implemented" and not getattr(row, "derived", None):
            return row
        return None

    def expand_struct_children(self, parent_row, owner_id: str, _unused, parent_var: str,
                               self_path: list, tokens: list, depth: int, origin, root_owner: str,
                               skip_self_return: bool = False):
        if depth >= MAX_VIEW_DEPTH:
            return []
        parent_prelude = parent_row.path_prelude.split("\n") if parent_row.path_prelude else []
        type_info = self.inv.types.get(owner_id)
        if type_info is None:
            return []
        children = []
        for m in self.inv.members_by_owner.get(owner_id, []):
            if not self.member_readable(m, type_info):
                continue
            raw_display = m["returns"]["display"]
            is_self_return = raw_display.strip() == "Self"
            if is_self_return and skip_self_return:
                continue
            display = owner_id if is_self_return else raw_display
            token = self.member_token(m)
            params = m.get("params") or []
            existing = self.find_existing_leaf(root_owner, owner_id, self_path, m)
            if existing is not None:
                children.append(self.descriptor(existing, role=self.member_role(m), name=m["name"]))
                continue
            parse = self.param_parse(params)
            if parse is None:
                continue
            child_index = self.inv.member_index[m["id"]]
            if m["kind"] == "field":
                var, lines, opt = self.bind_member(parent_var, m, [], display, parent_prelude + parse["lines"])
            else:
                var, lines, opt = self.bind_member(parent_var, m, parse["call_args"], display, parent_prelude + parse["lines"])
            child_steps = self_path + [{"kind": m["kind"], "name": m["name"], "optional": opt}]
            child_tokens = tokens + [token]
            child_row = self.register_derived(
                origin, parent_row, child_tokens, owner_id=owner_id,
                owner_name=type_info["name"], name=m["name"], kind=m["kind"], index=child_index,
                display=raw_display, returns_kind=m["returns"].get("kind"), params=params, member=m,
                exposed=True, member_name=None,
            )
            self.apply_param_parse(child_row, parse)
            start = len(self.rows) - 1
            ok = self.expand_node(
                child_row, display, lines, var, child_steps, child_tokens, depth + 1,
                origin, root_owner, parent_row.accessor_id,
                skip_self_return=is_self_return,
            )
            if not ok:
                self.remove_rows_from(start)
                continue
            if child_row.codec != "scalar":
                child_row.exposed = False
                child_row.member_name = None
            children.append(self.descriptor(child_row, role=self.member_role(m), name=m["name"]))
        return children

    def expand_sparse_children(self, parent_row, shape, parent_var, self_path, tokens, depth, origin, root_owner):
        children = []
        prelude = parent_row.path_prelude.split("\n") if parent_row.path_prelude else []
        # Synthetic is_stored() status child.
        sparse_info = self.inv.by_name.get("Sparse", [None])[0]
        sparse_id = sparse_info["id"] if sparse_info else "core::util::sparse::Sparse"
        stored_steps = self_path + [{"kind": "getter", "name": "is_stored", "optional": False}]
        stored_tokens = tokens + ["synthetic:is_stored"]
        stored = self.register_derived(
            origin, parent_row, stored_tokens, owner_id=sparse_id, owner_name="Sparse",
            name="is_stored", kind="getter", index=0, display="bool", returns_kind="primitive",
            exposed=True, member_name=self.make_member_name(stored_steps),
        )
        stored.codec = "scalar"
        stored.optional = False
        stored.cs_type = "bool"
        stored.semantic = "bool"
        stored.rust_expr = f"ValueSlot::bool({parent_var}.is_stored())"
        stored.path_prelude = parent_row.path_prelude
        stored.state = "implemented"
        stored.root = ROOTS[root_owner]["resolver"]
        stored.root_owner = root_owner
        stored.access_path = stored_steps
        stored.path = self.path_for(root_owner, stored_steps)
        children.append(self.descriptor(stored, role="getter", name="is_stored"))
        arg_display = shape["arg_display"]
        t = self.inv.resolve_named(parse_type(arg_display))
        if t is not None and t["kind"] == "struct" and depth + 1 < MAX_VIEW_DEPTH:
            sub = self.expand_struct_children(parent_row, t["id"], None, parent_var, self_path, tokens, depth + 1, origin, root_owner)
            children.extend(sub)
        return children

    def expand_fixed_children(self, parent_row, shape, parent_var, self_path, tokens, depth, origin, root_owner, role, token_prefix):
        if depth + 1 >= MAX_VIEW_DEPTH:
            return False
        if shape["codec"] == "array":
            elem_displays = [shape["elem_display"]] * shape["length"]
            access_tpl = lambda i: f"{parent_var}[{i}]"
        else:
            elem_displays = shape["elements"]
            access_tpl = lambda i: f"{parent_var}.{i}"
        prelude = parent_row.path_prelude.split("\n") if parent_row.path_prelude else []
        children = []
        type_info = self.inv.types.get(parent_row.owner) if parent_row.owner in self.inv.types else None
        for i, display in enumerate(elem_displays):
            var, lines, opt = self.bind_synthetic(access_tpl(i), display, prelude)
            step = {"kind": role, "name": str(i), "optional": opt}
            child_steps = self_path + [step]
            child_tokens = tokens + [f"{token_prefix}:{i}"]
            child_row = self.register_derived(
                origin, parent_row, child_tokens,
                owner_id=parent_row.owner, owner_name=parent_row.owner_name,
                name=str(i), kind=role, index=i, display=display, returns_kind=None,
                exposed=True, member_name=self.make_member_name(child_steps),
            )
            start = len(self.rows) - 1
            ok = self.expand_node(child_row, display, lines, var, child_steps, child_tokens, depth + 1, origin, root_owner, parent_row.accessor_id)
            if not ok:
                self.remove_rows_from(start)
                for c in children:
                    pass
                # Remove any earlier children of this parent node (caller truncates parent subtree).
                return False
            if child_row.codec != "scalar" and child_row.codec is not None:
                child_row.exposed = False
                child_row.member_name = None
            children.append(self.descriptor(child_row, role=role, name=str(i), index=i))
        parent_row.children = children
        return True

    def make_byte_helper(self, parent_row, origin, root_owner, parent_var, tokens, self_path):
        key_tokens = tokens + ["v:byte"]
        helper = self.register_derived(
            origin, parent_row, key_tokens, owner_id=parent_row.owner, owner_name=parent_row.owner_name,
            name="byte", kind="component", index=0, display="u8", returns_kind="primitive",
            exposed=False, member_name=None,
        )
        helper.codec = "scalar"
        helper.optional = False
        helper.cs_type = "byte"
        helper.semantic = "u8"
        helper.state = "implemented"
        helper.custom_arg = True
        helper.param_encoding = [{
            "name": "index", "type": "usize", "encoded": True,
            "encoding": "netstring:decimal", "rust_type": "usize",
        }]
        helper.root = ROOTS[root_owner]["resolver"]
        helper.root_owner = root_owner
        helper.path = self.path_for(root_owner, self_path + [{"kind": "component", "name": "byte", "optional": False}])
        helper.access_path = self_path + [{"kind": "component", "name": "byte", "optional": False}]
        # Parent encoded args come first (their final emptiness check is
        # removed); the index is parsed from the same remaining `rest`.
        helper.path_prelude = "\n".join(
            self.indexed_base_lines(parent_row) + [ARG_INDEX_PARSE, EMPTY_ARG_CHECK]
        )
        helper.rust_expr = (
            f"let Some(byte) = {parent_var}.as_bytes().get(index) else {{ return ValueSlot::missing(); }};\n"
            "            ValueSlot::u64(u64::from(*byte))"
        )
        return helper

    def expand_vec(self, parent_row, shape, parent_var, self_path, tokens, depth, origin, root_owner):
        elem_display = shape["elem_display"]
        plan, _reason = classify_display(self.inv, elem_display)
        base_lines = self.indexed_base_lines(parent_row)
        idx_lines = [ARG_INDEX_PARSE, EMPTY_ARG_CHECK]
        elem_name = self.next_id("elem")
        lookup = f"let Some({elem_name}) = {parent_var}.get(index) else {{ return ValueSlot::missing(); }};"
        if plan is not None and not plan.get("optional"):
            helper = self.register_derived(
                origin, parent_row, tokens + ["v:item"], owner_id=parent_row.owner,
                owner_name=parent_row.owner_name, name="item", kind="component", index=0,
                display=elem_display, exposed=False, member_name=None,
            )
            helper.codec = "scalar"
            helper.optional = False
            helper.plan = plan
            helper.cs_type = plan["cs_type"]
            helper.semantic = plan["semantic"]
            helper.state = "implemented"
            helper.custom_arg = True
            helper.param_encoding = [{
                "name": "index", "type": "usize", "encoded": True,
                "encoding": "netstring:decimal", "rust_type": "usize",
            }]
            helper.root = ROOTS[root_owner]["resolver"]
            helper.root_owner = root_owner
            helper.path_prelude = "\n".join(base_lines + idx_lines + [lookup])
            helper.path = self.path_for(root_owner, self_path + [{"kind": "item", "name": "item", "optional": False}])
            helper.access_path = self_path + [{"kind": "item", "name": "item", "optional": False}]
            expr = self.wrap_plan_var(plan, elem_name)
            if expr is None:
                self.remove_rows_from(len(self.rows) - 1)
                return False
            helper.rust_expr = expr
            parent_row.item_accessor_id = helper.accessor_id
            parent_row.item_codec = "scalar"
            parent_row.item_cs_type = plan["cs_type"]
            parent_row.children = [self.descriptor(helper, role="item", name="item", indexed=True)]
            return True
        elem_shape = self.shape_of(elem_display)
        if elem_shape is not None and elem_shape["codec"] == "string":
            # Vec<String> / &[String] / Vec<&str> / Vec<Option<String>>:
            # item len helper takes the element index; item byte helper takes
            # index then byte offset (parent args always come first).
            optional_elem = bool(elem_shape.get("optional"))
            lookup_lines = base_lines + idx_lines + [lookup]
            if optional_elem:
                lookup_lines.append(
                    f"let Some({elem_name}) = {elem_name}.as_ref() else {{ return ValueSlot::missing(); }};"
                )
            len_helper = self.register_derived(
                origin, parent_row, tokens + ["v:item:len"], owner_id=parent_row.owner,
                owner_name=parent_row.owner_name, name="item_len", kind="component", index=0,
                display="usize", exposed=False, member_name=None,
            )
            len_helper.codec = "scalar"
            len_helper.optional = False
            len_helper.cs_type = "ulong"
            len_helper.semantic = "usize"
            len_helper.state = "implemented"
            len_helper.custom_arg = True
            len_helper.param_encoding = [{
                "name": "index", "type": "usize", "encoded": True,
                "encoding": "netstring:decimal", "rust_type": "usize",
            }]
            len_helper.root = ROOTS[root_owner]["resolver"]
            len_helper.root_owner = root_owner
            len_helper.path_prelude = "\n".join(lookup_lines)
            len_helper.rust_expr = f"ValueSlot::u64({elem_name}.len() as u64)"
            len_helper.path = self.path_for(root_owner, self_path + [{"kind": "item", "name": "item", "optional": False}])
            len_helper.access_path = self_path + [{"kind": "item", "name": "item", "optional": False}]
            byte_lines = base_lines + [ARG_INDEX_PARSE, ARG_BYTE_INDEX_PARSE, EMPTY_ARG_CHECK, lookup]
            if optional_elem:
                byte_lines.append(
                    f"let Some({elem_name}) = {elem_name}.as_ref() else {{ return ValueSlot::missing(); }};"
                )
            byte_helper = self.register_derived(
                origin, parent_row, tokens + ["v:item:byte"], owner_id=parent_row.owner,
                owner_name=parent_row.owner_name, name="item_byte", kind="component", index=0,
                display="u8", exposed=False, member_name=None,
            )
            byte_helper.codec = "scalar"
            byte_helper.optional = False
            byte_helper.cs_type = "byte"
            byte_helper.semantic = "u8"
            byte_helper.state = "implemented"
            byte_helper.custom_arg = True
            byte_helper.param_encoding = [
                {"name": "index", "type": "usize", "encoded": True,
                 "encoding": "netstring:decimal", "rust_type": "usize"},
                {"name": "byte_index", "type": "usize", "encoded": True,
                 "encoding": "netstring:decimal", "rust_type": "usize"},
            ]
            byte_helper.root = ROOTS[root_owner]["resolver"]
            byte_helper.root_owner = root_owner
            byte_helper.path_prelude = "\n".join(byte_lines)
            byte_helper.rust_expr = (
                f"let Some(byte) = {elem_name}.as_bytes().get(byte_index) else {{ return ValueSlot::missing(); }};\n"
                "            ValueSlot::u64(u64::from(*byte))"
            )
            byte_helper.path = self.path_for(root_owner, self_path + [{"kind": "item", "name": "item_byte", "optional": False}])
            byte_helper.access_path = self_path + [{"kind": "item", "name": "item_byte", "optional": False}]
            parent_row.item_accessor_id = len_helper.accessor_id
            parent_row.item_byte_accessor_id = byte_helper.accessor_id
            parent_row.item_codec = "string"
            parent_row.item_cs_type = "string"
            parent_row.children = [
                self.descriptor(len_helper, role="item", name="item", indexed=True),
                self.descriptor(byte_helper, role="item_byte", name="item_byte", indexed=True),
            ]
            return True
        if elem_shape is not None and elem_shape["codec"] == "view":
            base_prelude = base_lines + idx_lines + [lookup]
            helpers = []
            self.collect_indexed_struct_leaves(
                origin, parent_row, root_owner, elem_shape["type"]["id"], base_prelude,
                elem_name, [], [], depth + 1, helpers, tokens,
            )
            if not helpers:
                return False
            parent_row.item_codec = "view"
            parent_row.item_cs_type = elem_shape["type"]["name"]
            parent_row.children = []
            for helper, rel_name in helpers:
                parent_row.children.append(self.descriptor(
                    helper, role="item_field", name=rel_name, indexed=True,
                ))
            return True
        return False

    def collect_indexed_struct_leaves(self, origin, vec_row, root_owner, owner_id, base_prelude,
                                      parent_var, rel_tokens, rel_names, depth, out, vec_tokens):
        if depth >= MAX_VIEW_DEPTH:
            return
        type_info = self.inv.types.get(owner_id)
        if type_info is None:
            return
        for m in self.inv.members_by_owner.get(owner_id, []):
            if not self.member_readable(m, type_info) or m.get("params"):
                continue
            display = m["returns"]["display"]
            plan, _reason = classify_display(self.inv, display)
            token = self.member_token(m)
            if plan is not None:
                var, lines, opt = self.bind_member(parent_var, m, [], display, [])
                helper = self.register_derived(
                    origin, vec_row, vec_tokens + ["v:item"] + rel_tokens + [token],
                    owner_id=owner_id, owner_name=type_info["name"], name=m["name"], kind=m["kind"],
                    index=self.inv.member_index[m["id"]], display=display,
                    returns_kind=m["returns"].get("kind"), member=m, exposed=False, member_name=None,
                )
                helper.codec = "scalar"
                helper.optional = bool(plan.get("optional"))
                helper.plan = plan
                helper.cs_type = plan["cs_type"]
                helper.semantic = plan["semantic"]
                helper.state = "implemented"
                helper.custom_arg = True
                helper.param_encoding = [{
                    "name": "index", "type": "usize", "encoded": True,
                    "encoding": "netstring:decimal", "rust_type": "usize",
                }]
                helper.root = ROOTS[root_owner]["resolver"]
                helper.root_owner = root_owner
                helper.path_prelude = "\n".join(base_prelude + lines)
                helper.rust_expr = self.wrap_plan_var(plan, var)
                rel_name = ".".join(rel_names + [m["name"]])
                helper.path = self.path_for(root_owner, vec_row.access_path or [] + [{"kind": "item", "name": rel_name, "optional": opt}])
                helper.access_path = vec_row.access_path or []
                out.append((helper, rel_name))
                continue
            shape = self.shape_of(display)
            if shape is not None and shape["codec"] == "view":
                var, lines, _opt = self.bind_member(parent_var, m, [], display, [])
                self.collect_indexed_struct_leaves(
                    origin, vec_row, root_owner, shape["type"]["id"], base_prelude + lines, var,
                    rel_tokens + [token], rel_names + [m["name"]], depth + 1, out, vec_tokens,
                )

    def enum_tag_expr(self, var: str, path: str, variants: list) -> str:
        arms = []
        for v in variants:
            if v["kind"] == "tuple":
                pat = f"{path}::{v['name']}(..)"
            elif v["kind"] == "struct":
                pat = f"{path}::{v['name']} {{ .. }}"
            else:
                pat = f"{path}::{v['name']}"
            arms.append(f"{pat} => {v['discriminant']}i64")
        return "ValueSlot::i64(match " + var + " { " + ", ".join(arms) + " })"

    def expand_enum(self, row, shape, var, self_path, tokens, depth, origin, root_owner):
        t = shape["type"]
        path = self.inv.public_type_path(t)
        variants = self.inv.data_enum_variants(t)
        if path is None:
            return False
        if not variants:
            return False
        row.rust_expr = self.enum_tag_expr(var, path, variants)
        flat_children = []
        variant_descs = []
        for v in variants:
            payload_descs = []
            for j, f in enumerate(v["fields"]):
                plan, _reason = classify_display(self.inv, f["display"])
                if plan is None or plan.get("optional"):
                    continue
                token = f"p:{v['name']}:{f['name']}"
                child_row = self.register_derived(
                    origin, row, tokens + [token], owner_id=t["id"], owner_name=t["name"],
                    name=f["name"], kind="component", index=j, display=f["display"],
                    returns_kind="other", exposed=False, member_name=None,
                )
                child_row.codec = "scalar"
                child_row.optional = False
                child_row.plan = plan
                child_row.cs_type = plan["cs_type"]
                child_row.semantic = plan["semantic"]
                child_row.state = "implemented"
                child_row.root = ROOTS[root_owner]["resolver"]
                child_row.root_owner = root_owner
                child_row.path_prelude = row.path_prelude
                child_row.access_path = self_path + [{"kind": "payload", "name": f"{v['name']}.{f['name']}", "optional": False}]
                child_row.path = self.path_for(root_owner, child_row.access_path)
                child_row.rust_expr = self.enum_payload_expr(var, path, v, j, plan)
                desc = self.descriptor(child_row, role="payload", name=f["name"], extra={
                    "variant": v["name"], "variant_index": v["discriminant"],
                })
                payload_descs.append(desc)
                flat_children.append(desc)
            variant_descs.append({
                "name": v["name"], "discriminant": v["discriminant"], "payload": payload_descs,
            })
        row.variants = variant_descs
        row.children = flat_children
        return True

    def enum_payload_expr(self, var: str, path: str, variant: dict, field_index: int, plan: dict) -> str:
        if variant["kind"] == "tuple":
            args = ["_" if k != field_index else f"field{k}" for k in range(len(variant["fields"]))]
            pat = f"{path}::{variant['name']}({', '.join(args)})"
        elif variant["kind"] == "struct":
            fname = variant["fields"][field_index]["name"]
            pat = f"{path}::{variant['name']} {{ {fname}: field{field_index}, .. }}"
        else:
            return "ValueSlot::missing()"
        field_var = f"field{field_index}"
        if plan["kind"] == "enum":
            wrapped = f"ValueSlot::i64((*{field_var}).clone() as i64)"
        else:
            wrapped = scalar_expr(plan["kind"], f"*{field_var}")
        if wrapped is None:
            return "ValueSlot::missing()"
        return f"match {var} {{ {pat} => {wrapped}, _ => ValueSlot::missing() }}"

    # -- root promotion ----------------------------------------------------
    def try_promote_root(self, acc):
        m = acc.member
        if m is None or acc.state == "implemented" or getattr(acc, "derived", None):
            return False
        if m["kind"] == "variant" or m["eligibility"] != "auto":
            return False
        if m.get("cfg") or (acc.owner, acc.name) in FEATURE_GATED:
            return False
        if m["kind"] == "field":
            if m.get("const"):
                return False
        elif m["kind"] in ("getter", "method"):
            recv = m.get("receiver")
            if recv != "&self" and not (recv == "self" and self.inv.is_by_value_copy_getter(m)):
                return False
        else:
            return False
        if acc.reason in PHASE2_SKIP_REASONS:
            return False
        parse = self.param_parse(m.get("params") or [])
        if parse is None:
            return False
        snapshot = {slot: getattr(acc, slot) for slot in acc.__slots__}
        start = len(self.rows)
        var, lines, opt = self.bind_member("root", m, parse["call_args"], acc.returns_display, parse["lines"])
        self_path = [{"kind": m["kind"], "name": m["name"], "optional": opt}]
        tokens = [self.member_token(m)]
        self.apply_param_parse(acc, parse)
        acc.prologue = ""
        is_self_return = (acc.returns_display or "").strip() == "Self"
        effective_display = acc.owner if is_self_return else acc.returns_display
        ok = self.expand_node(
            acc, effective_display, lines, var, self_path, tokens, 0, acc, acc.owner, None,
            skip_self_return=is_self_return,
        )
        if not ok:
            self.remove_rows_from(start)
            for slot, value in snapshot.items():
                setattr(acc, slot, value)
            return False
        return True

    def run(self):
        initial = list(self.rows)
        for owner in ROOTS:
            for acc in initial:
                if acc.owner != owner:
                    continue
                try:
                    self.try_promote_root(acc)
                except Exception as exc:  # keep batch generation resilient; report loudly
                    print(f"phase2 expansion failed for {acc.key}: {exc}", file=sys.stderr)
                    raise
        self.promote_rows_with_derived_impls()
        self.finalize_phase3()
        return self.rows

    def promote_rows_with_derived_impls(self):
        """Promotes deferred inventory rows that already have a non-indexed
        derived implementation for the same member at a reached instance.

        The derived arm is already self-contained from the root prelude, so the
        inventory row can reuse it under its original stable id/key (e.g.
        ``Health.ratio`` gets the implementation already proven at
        ``GameEntity.health.ratio``). Indexed helpers (``v:item``/``v:byte``)
        are never used as a source because a member row without parameters
        cannot supply their index argument.
        """
        sources = collections.defaultdict(list)
        hidden_sources = collections.defaultdict(list)
        for row in self.rows:
            if row.state != "implemented" or not row.derived:
                continue
            if self.has_hidden_args(row):
                hidden_sources[(row.owner, row.kind, row.name, row.index)].append(row)
                continue
            key = row.key or ""
            if "/v:item/" in key or key.endswith("/v:item") or key.endswith("/v:byte"):
                continue
            sources[(row.owner, row.kind, row.name, row.index)].append(row)
        copied = (
            "root", "root_owner", "path_prelude", "prologue", "rust_expr", "plan",
            "codec", "optional", "children", "length_accessor_id",
            "byte_accessor_id", "item_accessor_id", "item_byte_accessor_id", "item_codec", "item_cs_type",
            "variants", "semantic", "cs_type", "custom_arg", "param_encoding",
            "enum_helpers", "path", "access_path",
        )
        for row in self.rows:
            if row.state == "implemented" or row.derived:
                continue
            if row.kind not in ("field", "getter"):
                continue
            candidates = [
                src for src in sources.get((row.owner, row.kind, row.name, row.index), [])
                if (src.params or []) == (row.params or [])
            ]
            if not candidates:
                continue
            src = candidates[0]
            for slot in copied:
                setattr(row, slot, getattr(src, slot))
            row.state = "implemented"
            row.reason = None
            row.promoted_from_accessor_id = src.accessor_id
        # Original rows whose only derived implementation needs inherited
        # parent arguments are not top-level callable without those parents;
        # report them explicitly instead of promoting a broken arm.
        for row in self.rows:
            if row.state == "implemented" or row.derived or row.kind not in ("field", "getter"):
                continue
            if row.reason in PHASE2_SKIP_REASONS:
                continue
            if (row.owner, row.kind, row.name, row.index) in hidden_sources:
                row.reason = "requires-parent-arguments"

    @staticmethod
    def expected_parse_count(row) -> int:
        n = 0
        for e in row.param_encoding or []:
            if not e.get("encoded", True):
                continue
            enc = e.get("encoding") or ""
            if enc == "netstring:tuple":
                n += int(e.get("arg_count") or len(e.get("components") or []))
            elif enc == "netstring:option":
                n += 2
            else:
                n += 1
        return n

    def has_hidden_args(self, row) -> bool:
        """True when the arm decodes more netstring arguments than the row
        itself declares (i.e. it inherits a parameterized ancestor getter)."""
        text = "\n".join(filter(None, [row.path_prelude, row.prologue, row.rust_expr]))
        return len(PARSE_CALL_RE.findall(text)) > self.expected_parse_count(row)

    def finalize_phase3(self):
        """Visibility/optionality cleanup after expansion + promotion.

        * A derived arm that decodes an ancestor getter's encoded arguments is
          only valid when called underneath that parameterized view (the C#
          view machinery threads the parent customArg). It must never be a
          top-level zero-argument member, so it becomes helper-only
          (exposed=false). Original inventory rows that would inherit such
          arguments stay deferred with reason requires-parent-arguments.
        * Any row reachable through an optional path step is `optional=true`
          (nullable in C#) even when its own return type is not Option.
        """
        by_id = {a.accessor_id: a for a in self.rows}
        for row in self.rows:
            if row.state != "implemented":
                continue
            path_optional = any(bool(s.get("optional")) for s in (row.access_path or []))
            if path_optional and row.optional is not True:
                row.optional = True
                if isinstance(row.cs_type, str) and row.cs_type and not row.cs_type.endswith("?"):
                    row.cs_type += "?"
                if isinstance(row.plan, dict):
                    row.plan = dict(row.plan)
                    row.plan["optional"] = True
                    if isinstance(row.plan.get("cs_type"), str) and not row.plan["cs_type"].endswith("?"):
                        row.plan["cs_type"] += "?"
        for row in self.rows:
            if row.state != "implemented" or not self.has_hidden_args(row):
                continue
            if row.derived:
                if row.exposed:
                    row.exposed = False
                    row.member_name = None
            else:
                row.state = "deferred"
                row.reason = "requires-parent-arguments"
                row.promoted_from_accessor_id = None
                for slot in (
                    "rust_expr", "codec", "optional", "children", "variants",
                    "length_accessor_id", "byte_accessor_id", "item_accessor_id",
                    "item_byte_accessor_id", "item_codec", "item_cs_type", "plan",
                    "semantic", "cs_type", "root_owner", "path", "access_path",
                ):
                    setattr(row, slot, None)
                row.root = "none"
                row.path_prelude = ""
                row.prologue = ""
                row.param_encoding = []
                row.custom_arg = False
                row.enum_helpers = []
        deferred_ids = {a.accessor_id for a in self.rows if a.state != "implemented"}
        for row in self.rows:
            if row.state != "implemented":
                continue
            if row.children:
                cleaned = []
                for d in row.children:
                    if not isinstance(d, dict) or d.get("accessor_id") in deferred_ids:
                        continue
                    target = by_id.get(d.get("accessor_id"))
                    if target is not None:
                        if target.optional is not None:
                            d["optional"] = bool(target.optional)
                        if target.cs_type is not None:
                            d["cs_type"] = target.cs_type
                    cleaned.append(d)
                row.children = cleaned
            if row.variants:
                for v in row.variants:
                    if isinstance(v, dict) and isinstance(v.get("payload"), list):
                        v["payload"] = [
                            p for p in v["payload"]
                            if not (isinstance(p, dict) and p.get("accessor_id") in deferred_ids)
                        ]
            for fld in (
                "length_accessor_id", "byte_accessor_id", "item_accessor_id",
                "item_byte_accessor_id",
            ):
                if getattr(row, fld) in deferred_ids:
                    setattr(row, fld, None)
            if row.item_accessor_id is None and row.item_byte_accessor_id is None and row.item_codec:
                row.item_codec = None
                row.item_cs_type = None


def expand_phase2(inv: Inventory, accessors: list, paths: dict):
    return Phase2Builder(inv, accessors, paths).run()


# ---------------------------------------------------------------------------
# Rust output
# ---------------------------------------------------------------------------
HEADER = """//! GENERATED by `tools/readmodel_gen/full_rust_accessors_gen.py`; do not edit.
//!
//! Full-surface accessors for live Oreo engines. Every arm resolves one of
//! [`OreoPort`]'s public roots, then reads a real public Rust field/getter (or
//! calls a public method with the wire-encoded arguments). Unimplemented,
//! unresolvable or composite accessors are absent from the match and report
//! `Unsupported`; missing receivers/None values report `Gone`/`Missing`.
//!
//! Accessor ids are FNV-1a32 of `owner#kind:name#index`; see
//! `specs/readmodel/full-surface.v1.json` for the complete mapping.

#![allow(unused_variables)]

use oreo_ext_readmodel::provider::{ReadTarget, ValueSlot};

use crate::OreoPort;
"""

ARG_HELPERS = """/// Reads one netstring `<byte_len>:<utf8 bytes>` argument from the front of
/// `rest`, advancing `rest` past it. `None` means malformed or truncated input.
fn arg_str<'a>(rest: &mut &'a str) -> Option<&'a str> {
    let (length_text, tail) = rest.split_once(':')?;
    if length_text.is_empty()
        || !length_text.bytes().all(|byte| byte.is_ascii_digit())
        || (length_text.len() > 1 && length_text.starts_with('0'))
    {
        return None;
    }
    let length: usize = length_text.parse().ok()?;
    if length > tail.len() || !tail.is_char_boundary(length) {
        return None;
    }
    let (value, tail) = tail.split_at(length);
    *rest = tail;
    Some(value)
}

fn arg_bool(rest: &mut &str) -> Option<bool> {
    match arg_str(rest)? {
        "true" => Some(true),
        "false" => Some(false),
        _ => None,
    }
}

fn arg_i64(rest: &mut &str) -> Option<i64> {
    arg_str(rest)?.parse().ok()
}

"""

FOOTER = """        _ => ValueSlot::unsupported(),
    }
}
"""


def render_rust(accessors: list[Accessor]) -> str:
    lines = [HEADER]
    implemented = [a for a in accessors if a.state == "implemented"]
    implemented.sort(key=lambda a: a.accessor_id)
    enum_helpers = {}
    for acc in implemented:
        for helper, path, variants in acc.enum_helpers or []:
            enum_helpers[helper] = (path, variants)
    # The accessor surface is chunked into many small match functions. A single
    # 17k-arm function balloons rustc memory/time; sorted chunks of 200 arms
    # keep each function independently type-checked and MIR-sized while the
    # public entry point dispatches by binary search over chunk upper bounds.
    CHUNK = 200
    chunks = [implemented[i:i + CHUNK] for i in range(0, len(implemented), CHUNK)]
    uppers = [chunk[-1].accessor_id for chunk in chunks]
    lines.append("const CHUNK_UPPER: [u32; %d] = [\n" % len(uppers))
    for upper in uppers:
        lines.append(f"    0x{upper:08X},\n")
    lines.append("];\n\n")
    lines.append(
        "/// Reads one generated full-surface accessor for `target`.\n"
        "pub(crate) fn read_full_accessor(\n"
        "    port: &OreoPort<'_>,\n"
        "    target: ReadTarget,\n"
        "    accessor_id: u32,\n"
        "    arg: &str,\n"
        ") -> ValueSlot {\n"
        "    let _ = arg;\n"
        "    let chunk = CHUNK_UPPER.partition_point(|&upper| upper < accessor_id);\n"
        "    match chunk {\n"
    )
    for index in range(len(chunks)):
        lines.append(
            f"        {index} => read_chunk_{index}(port, target, accessor_id, arg),\n"
        )
    lines.append("        _ => ValueSlot::unsupported(),\n    }\n}\n\n")
    for index, rows in enumerate(chunks):
        lines.append(
            f"/// Accessor chunk {index}: {len(rows)} arms "
            f"(0x{rows[0].accessor_id:08X}..=0x{rows[-1].accessor_id:08X}).\n"
            f"fn read_chunk_{index}(\n"
            "    port: &OreoPort<'_>,\n"
            "    target: ReadTarget,\n"
            "    accessor_id: u32,\n"
            "    arg: &str,\n"
            ") -> ValueSlot {\n"
            "    let _ = arg;\n"
            "    let _ = target;\n"
            "    let _ = port;\n"
            "    match accessor_id {\n"
        )
        for acc in rows:
            owner = acc.root_owner
            prelude = ROOTS[owner]["prelude"]
            lines.append(f"        // [{acc.root}] {acc.key}\n")
            lines.append(f"        0x{acc.accessor_id:08X} => {{\n")
            lines.append(f"            {prelude}\n")
            if acc.path_prelude:
                indented = "\n            ".join(acc.path_prelude.split("\n"))
                lines.append(f"            {indented}\n")
            if acc.prologue:
                lines.append(f"            {acc.prologue}\n")
            lines.append(f"            {acc.rust_expr}\n")
            lines.append("        }\n")
        lines.append("        _ => ValueSlot::unsupported(),\n    }\n}\n\n")
    lines.append(ARG_HELPERS)
    for helper in sorted(enum_helpers):
        path, variants = enum_helpers[helper]
        lines.append(
            f"/// Rebuilds one `{path}` enum argument from its wire i64 discriminant.\n"
            f"fn {helper}(raw: i64) -> Option<{path}> {{\n    match raw {{\n"
        )
        for name, value in variants:
            lines.append(f"        {value} => Some({path}::{name}),\n")
        lines.append("        _ => None,\n    }\n}\n\n")
    return "".join(lines)


# ---------------------------------------------------------------------------
# Spec + report
# ---------------------------------------------------------------------------
def summary(accessors: list[Accessor]):
    implemented = [a for a in accessors if a.state == "implemented"]
    deferred = [a for a in accessors if a.state != "implemented"]
    by_root = collections.Counter(a.root for a in implemented)
    by_root_kind = collections.Counter((a.root_owner or a.root, a.kind) for a in implemented)
    by_return = collections.Counter()
    for a in implemented:
        k = a.plan["kind"] if a.plan else (a.codec or "?")
        opt = a.plan.get("optional") if a.plan else a.optional
        by_return[(k, "option" if opt else "plain")] += 1
    codecs = collections.Counter(a.codec or "scalar" for a in implemented)
    derived_impl = sum(1 for a in implemented if getattr(a, "derived", None))
    view_rows = sum(1 for a in implemented if a.codec and a.codec != "scalar")
    promoted_impl = sum(1 for a in implemented if getattr(a, "promoted_from_accessor_id", None) is not None)
    derived_by_codec = collections.Counter(
        (a.codec or "scalar") for a in implemented if getattr(a, "derived", None)
    )
    reasons = collections.Counter(a.reason for a in deferred)
    reasons_by_root = collections.Counter(
        ((ROOTS[a.owner]["resolver"] if a.owner in ROOTS else "no-root"), a.reason)
        for a in deferred
    )
    return {
        "total_accessors": len(accessors),
        "implemented": len(implemented),
        "deferred": len(deferred),
        "implemented_by_root": dict(sorted(by_root.items())),
        "implemented_by_root_kind": {f"{r}:{k}": v for (r, k), v in sorted(by_root_kind.items())},
        "implemented_by_return_category": {f"{k}:{o}": v for (k, o), v in sorted(by_return.items())},
        "implemented_by_codec": dict(sorted(codecs.items())),
        "implemented_view_rows": view_rows,
        "implemented_derived_rows": derived_impl,
        "implemented_promoted_rows": promoted_impl,
        "implemented_derived_by_codec": dict(sorted(derived_by_codec.items())),
        "deferred_reasons": dict(reasons.most_common()),
        "deferred_reasons_by_root": {f"{r}:{reason}": v for (r, reason), v in sorted(reasons_by_root.items())},
    }


def write_outputs(inv: Inventory, accessors: list[Accessor], check: bool = False):
    report = summary(accessors)
    spec = {
        "schema": SPEC_SCHEMA,
        "spec_revision": 4,
        "extensions": ["composite-views-v1", "phase3-fields", "runtime-fixes"],
        "generated_by": "tools/readmodel_gen/full_rust_accessors_gen.py",
        "inventory": "specs/readmodel/inventory.full.v1.json",
        "inventory_version": inv.raw.get("version"),
        "inventory_schema": inv.raw.get("schema"),
        "id_scheme": {
            "algorithm": "FNV-1a32",
            "offset_basis": FNV32_OFFSET,
            "prime": FNV32_PRIME,
            "input": "UTF-8 bytes of `owner + '#' + kind + ':' + name + '#' + index`",
            "index": "0-based occurrence among inventory.members with the same (owner, kind, name) in inventory order",
            "accessor_kinds": ["field", "getter", "method"],
            "variants": "not accessors; see inventory.members kind=variant",
            "notes": "All three kinds receive stable ids even when deferred. Field/getter/method rows are emitted in inventory order.",
        },
        "derived_id_scheme": {
            "algorithm": "FNV-1a32",
            "input": "UTF-8 bytes of `origin_key + '/' + '/'.join(path_tokens)`",
            "path_tokens": "m:<kind>:<name>#<index> for a member step, c:<i> tuple component, e:<i> array element, p:<variant>:<field> enum payload, v:item vec leaf, v:byte string byte",
            "ordering": "derived rows are appended after all inventory rows in deterministic depth-first expansion order of roots (ROOTS insertion order), members in inventory order",
            "notes": "Every state=implemented row (existing, promoted or derived) has a real Rust match arm. Derived rows are view children/helpers; `exposed` controls top-level emission on the root handle.",
        },
        "codecs": {
            "scalar": "existing scalar semantics (no codec field on legacy rows)",
            "view": "own arm Bool(true) when present, Missing when optional None; children are field/getter/method/component descriptors",
            "string": "own arm U64 UTF-8 byte length; Missing when optional None; byte_accessor_id indexed helper returns byte 0..255 (OOB -> Missing)",
            "vec": "own arm U64 element count; Missing when optional None; scalar item_accessor_id indexed helper, composite item_codec=view with indexed item_field children, or string elements item_codec=string with item_accessor_id=indexed item_len (U64 byte length) and item_byte_accessor_id=indexed item_byte (U64 byte 0..255)",
            "array": "own arm U64 length N; children ordered elements with index 0..N-1",
            "tuple": "own arm U64 arity; children ordered components with index 0..arity-1",
            "enum": "own arm I64 discriminant of a public data-carrying enum; Missing when optional None; variants[].payload and flat children payload accessors return scalar for the active variant and Missing otherwise",
            "result": "own arm I64 tag: 1=Ok, 0=Err (always Present once the receiver resolves; optional wrapper None => Missing). variants is [{name:'Ok',discriminant:1,payload:[...]},{name:'Err',discriminant:0,payload:[...]}], flat children carry role='payload', variant, variant_index; payload arrays may be empty when a payload shape is not yet expanded",
            "notes": "optional is orthogonal: None => Missing on the row itself and every descendant; optional view Some => Bool(true). Indexed helpers take one netstring decimal usize argument.",
        },
        "arg_encoding": ARG_ENCODING,
        "parameterized_arg_encodings": {
            "scalar/enum/wrapper": "one netstring per parameter as before: netstring:decimal | netstring:decimal:<Wrapper> | netstring:enum-i64:<Enum> | netstring:bool | netstring:utf8",
            "tuple": "encoding='netstring:tuple', arg_count=n, components=[{name:'0',type,encoding},...]; emit one netstring per component in order using each component encoding; Rust rebuilds the tuple value",
            "option": "encoding='netstring:option', inner_type, inner_encoding; None emits one netstring '0' (bool false); Some emits netstring '1' (bool true) followed by the inner value in inner_encoding; Rust parses tag then optional inner",
            "references": "&Enum / &Wrapper params encode exactly like the by-value enum/wrapper (netstring:enum-i64:<Enum> or netstring:decimal:<Wrapper>); Rust constructs the value and passes a reference; &str and &RuleSet unchanged",
            "automatic": "automatic:port-rules (&RuleSet / &crate::...::RuleSet) is supplied by Rust from OreoPort.rules and is never encoded",
        },
        "argument_inheritance": {
            "helper_only": "Derived arms reached underneath a parameterized getter/method decode that ancestor's encoded arguments from the same customArg prefix. They are valid only through the parent view (the C# view machinery threads the parent customArg to children) and are emitted with exposed=false/member_name=null as helper-only rows; they are never top-level zero-argument members.",
            "deferred_original": "Original inventory rows whose only derived implementation requires inherited parent arguments remain deferred with reason requires-parent-arguments; they cannot be surfaced as zero-argument properties/methods.",
            "indexed_helpers": "Indexed item/byte helpers under parameterized parents keep the documented parent encoded args + index(es) order; C# view code combines the inherited parent customArg with the helper index/offset arguments.",
            "optionality": "Implemented rows with any optional=true step in access_path are emitted with optional=true (and '?' cs_type) so None along the path is nullable/Missing rather than a non-null contract violation.",
        },
        "indexed_helper_arg_order": (
            "Indexed helpers (byte_accessor_id / item_accessor_id / indexed item_field children) take the "
            "parent accessor's encoded arguments FIRST in declaration order (automatic port-rules args are "
            "still omitted), followed by ONE netstring decimal usize index. The helper reuses the parent's "
            "remaining `rest` cursor: parent args + index are parsed in order and only the final trailing "
            "emptiness check rejects extra bytes. Example: RuleSet.ares_power_plants(id:&str, side:i32) item "
            "accessor at index k receives `<len(id)>:<id><len(side)>:<side><len(k)>:<k>`."
        ),
        "vec_string_item_arg_order": (
            "When a vec row has item_codec='string': item_accessor_id is the indexed item_len helper "
            "(parent encoded args, then element index netstring) returning U64 UTF-8 byte length; "
            "item_byte_accessor_id is the indexed item_byte helper receiving parent encoded args, then "
            "element index netstring, then byte offset netstring. Out-of-range index/offset or a None "
            "optional element returns Missing; malformed/extra args return InvalidArgument."
        ),
        "resolvers": {
            "subject": "target.subject resolves GameEntity / Projectile / AnimObject; missing -> Gone",
            "type_hash": "target.type_name_hash resolves ObjectType / WeaponType / WarheadType / ArtEntry (object type -> image -> ArtRegistry entry); missing -> Missing",
            "cell": "target.cell_x/cell_y resolves ResolvedTerrainCell through resolved_terrain grid; missing -> Missing",
            "grid": "no target fields; resolves sim.resolved_terrain() ResolvedTerrainGrid; missing -> Missing",
            "art_registry": "no target fields; resolves rules.art() ArtRegistry",
            "ruleset": "no target fields; resolves the port's RuleSet",
            "simulation": "no target fields; resolves the port's Simulation",
            "house": "target.house_id native house reference (house_reference(index)); resolves the registered HouseState; missing -> Gone",
            "none": "no live receiver; accessor is deferred (Unsupported)",
        },
        "value_semantics": {
            "bool": "ValueSlot::bool -> wire kind Bool (0/1)",
            "signed integers i8..i64/isize": "ValueSlot::i64 -> wire kind I64 (two's complement)",
            "unsigned u8..u32": "widened with i64::from into ValueSlot::i64 -> wire kind I64",
            "unsigned u64/usize": "ValueSlot::u64 -> wire kind U64",
            "f32": "exact widening f64::from -> ValueSlot::f64 -> wire kind F64",
            "f64": "ValueSlot::f64 -> wire kind F64",
            "enums": "i64 discriminant via `as i64` -> wire kind I64",
            "Option<T>": "None -> status Missing (never a zero); Some -> scalar as above",
            "wrappers": "documented public raw projection in `semantic`; wire kind per raw type",
            "conversion": "Identity for every accessor: the port emits the final native slot kind and the adapter applies no further numeric conversion",
        },
        "roots": {
            owner: {
                "resolver": meta["resolver"],
                "implemented_accessors": report["implemented_by_root"].get(meta["resolver"], 0),
            }
            for owner, meta in ROOTS.items()
        },
        "counts": {
            "total_accessors": report["total_accessors"],
            "implemented": report["implemented"],
            "deferred": report["deferred"],
            "implemented_by_root": report["implemented_by_root"],
            "implemented_by_root_kind": report["implemented_by_root_kind"],
            "implemented_by_return_category": report["implemented_by_return_category"],
            "implemented_by_codec": report["implemented_by_codec"],
            "implemented_view_rows": report["implemented_view_rows"],
            "implemented_derived_rows": report["implemented_derived_rows"],
            "implemented_promoted_rows": report["implemented_promoted_rows"],
            "implemented_derived_by_codec": report["implemented_derived_by_codec"],
            "deferred_reasons": report["deferred_reasons"],
        },
        "accessors": [a.to_spec() for a in accessors],
    }
    spec_text = json.dumps(spec, ensure_ascii=False, indent=1) + "\n"
    rust_text = render_rust(accessors)
    if check:
        ok = True
        for path, text in ((SPEC, spec_text), (OUT_RS, rust_text)):
            if not path.exists() or path.read_text(encoding="utf-8") != text:
                print(f"out of date: {path.relative_to(ROOT)}", file=sys.stderr)
                ok = False
        return ok
    SPEC.parent.mkdir(parents=True, exist_ok=True)
    OUT_RS.parent.mkdir(parents=True, exist_ok=True)
    SPEC.write_text(spec_text, encoding="utf-8", newline="\n")
    OUT_RS.write_text(rust_text, encoding="utf-8", newline="\n")
    report_path = ROOT / "artifacts/round86/full/rust-w1/report.json"
    report_path.parent.mkdir(parents=True, exist_ok=True)
    report_path.write_text(json.dumps(report, ensure_ascii=False, indent=1) + "\n", encoding="utf-8", newline="\n")
    print(json.dumps({k: report[k] for k in ("total_accessors", "implemented", "deferred", "implemented_by_root", "deferred_reasons")}, ensure_ascii=False, indent=1))
    return True


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--inventory", type=Path, default=INVENTORY)
    ap.add_argument("--inventory-v2", type=Path, default=INVENTORY_V2)
    ap.add_argument("--check", action="store_true", help="verify generated outputs are up to date without writing")
    args = ap.parse_args(argv)
    inv = Inventory(ROOT / args.inventory if not args.inventory.is_absolute() else args.inventory,
                    ROOT / args.inventory_v2 if not args.inventory_v2.is_absolute() else args.inventory_v2)
    accessors = build_accessors(inv)
    ok = write_outputs(inv, accessors, check=args.check)
    if not ok:
        raise SystemExit(1)


if __name__ == "__main__":
    main()

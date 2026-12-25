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
        for t in self.raw["types"]:
            self.by_name[t["name"]].append(t)
        for m in self.raw["members"]:
            self.members_by_owner[m["owner"]].append(m)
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
}

WRAPPER_ARG_CTORS = {
    "InternedId": ("u32", "vera20k_core::sim::intern::InternedId::from_index"),
    "TypeHandle": ("u32", "vera20k_core::rules::ruleset::TypeHandle"),
    "CountryIdx": ("u16", "vera20k_core::rules::ruleset::CountryIdx"),
    "SideIdx": ("u8", "vera20k_core::rules::ruleset::SideIdx"),
    "VoxelAnimTypeId": ("u32", "vera20k_core::rules::voxel_anim_type::VoxelAnimTypeId"),
    "ParticleTypeId": ("u32", "vera20k_core::rules::particle_type::ParticleTypeId"),
    "ParticleSystemTypeId": ("u32", "vera20k_core::rules::particle_system_type::ParticleSystemTypeId"),
}


def enum_helper_name(tid: str) -> str:
    return f"__enum_{fnv1a32(tid.encode('utf-8')):08x}"


def param_plan(inv: Inventory, param: dict):
    """Returns a parameter decoding plan, or None when the parameter is not
    representable in the netstring customArg channel."""
    node = parse_type(param.get("type", ""))
    if node["k"] == "ref":
        inner = node["inner"]
        if inner["k"] != "named":
            return None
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
        return None
    if node["k"] != "named":
        return None
    base = node["base"]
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
        }
    t = inv.resolve_named(node)
    if t is not None and t["kind"] == "enum" and inv.is_fieldless_enum(t):
        variants = inv.enum_arg_variants(t)
        if variants:
            return {
                "enc": "enum", "rust_type": t["name"], "enum_id": t["id"],
                "enum_path": ENUM_PUBLIC_PATHS.get(t["id"], t["id"]), "variants": variants,
                "encoding": f"netstring:enum-i64:{t['name']}", "mode": "enum",
                "helper": enum_helper_name(t["id"]),
            }
    return None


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
    )

    def __init__(self, **kw):
        for name in self.__slots__:
            setattr(self, name, kw.get(name))

    def to_spec(self):
        return {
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
    return accessors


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

use oreo_ext_readmodel::provider::{ReadTarget, ValueSlot};

use crate::OreoPort;

/// Reads one generated full-surface accessor for `target`.
pub(crate) fn read_full_accessor(
    port: &OreoPort<'_>,
    target: ReadTarget,
    accessor_id: u32,
    arg: &str,
) -> ValueSlot {
    let _ = arg;
    match accessor_id {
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
    enum_helpers = {}
    for acc in implemented:
        for helper, path, variants in acc.enum_helpers or []:
            enum_helpers[helper] = (path, variants)
    # Group by the starting OreoPort root owner so each arm gets the right
    # root-resolution prelude; nested receiver paths extend that prelude.
    by_root = collections.defaultdict(list)
    for acc in implemented:
        by_root[acc.root_owner].append(acc)
    for owner in ROOTS:
        rows = by_root.get(owner)
        if not rows:
            continue
        direct = sum(1 for acc in rows if acc.owner == owner)
        lines.append(
            f"        // ---- {owner} ({len(rows)} accessors: {direct} direct, "
            f"{len(rows) - direct} via public receiver paths) ----\n"
        )
        for acc in rows:
            prelude = ROOTS[owner]["prelude"]
            lines.append(f"        // {acc.key}\n")
            lines.append(f"        0x{acc.accessor_id:08X} => {{\n")
            lines.append(f"            {prelude}\n")
            if acc.path_prelude:
                indented = "\n            ".join(acc.path_prelude.split("\n"))
                lines.append(f"            {indented}\n")
            if acc.prologue:
                lines.append(f"            {acc.prologue}\n")
            lines.append(f"            {acc.rust_expr}\n")
            lines.append("        }\n")
    # Close the match and emit argument helpers + enum constructors.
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
        k = a.plan["kind"] if a.plan else "?"
        by_return[(k, "option" if a.plan and a.plan["optional"] else "plain")] += 1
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
        "deferred_reasons": dict(reasons.most_common()),
        "deferred_reasons_by_root": {f"{r}:{reason}": v for (r, reason), v in sorted(reasons_by_root.items())},
    }


def write_outputs(inv: Inventory, accessors: list[Accessor], check: bool = False):
    report = summary(accessors)
    spec = {
        "schema": SPEC_SCHEMA,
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
        "arg_encoding": ARG_ENCODING,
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

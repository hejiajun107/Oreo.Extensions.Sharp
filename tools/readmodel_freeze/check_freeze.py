#!/usr/bin/env python3
"""RFC 0002 Phase 0 freeze guard.

Fails when a hand-written read-only property id, type-text metadata key, roster
slot constant or extension INI category is added/changed after the freeze.
Phase 2 migration must update specs/readmodel/freeze-baseline.json deliberately
with parity evidence; until then this guard protects the bootstrap surface.
"""
from __future__ import annotations

import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
BASELINE = ROOT / "specs" / "readmodel" / "freeze-baseline.json"
ABI = ROOT / "specs" / "abi" / "native-abi.v1.json"
EXT_INI = ROOT / "Oreo" / "src" / "rules" / "extension_ini.rs"


def fail(message: str) -> None:
    print(f"readmodel-freeze: FAIL: {message}", file=sys.stderr)
    raise SystemExit(1)


def main() -> int:
    base = json.loads(BASELINE.read_text(encoding="utf-8"))
    schema = json.loads(ABI.read_text(encoding="utf-8"))
    props = {
        c["name"]: int(c["expr"], 0)
        for c in schema["constants"]["OreoProperty"]["consts"]
    }
    expected = {k: int(v) for k, v in base["oreo_property"].items()}
    if props != expected:
        added = sorted(set(props) - set(expected))
        removed = sorted(set(expected) - set(props))
        changed = sorted(k for k in set(props) & set(expected) if props[k] != expected[k])
        fail(
            "OreoProperty frozen surface changed; use the generated ReadModel "
            f"chain instead (added={added}, removed={removed}, changed={changed})"
        )

    roster = base["roster"]
    if props.get("PassengerSlotFirst") != roster["first"] or props.get("PassengerSlotCount") != roster["count"]:
        fail("passenger roster window differs from freeze baseline")

    actions = {
        c["name"]: int(c["expr"], 0)
        for c in schema["constants"]["OreoAction"]["consts"]
    }
    if actions != {k: int(v) for k, v in base.get("oreo_action", {}).items()}:
        fail("OreoAction frozen surface changed; declare new operations in OperationModel instead")
    hooks = {
        c["name"]: int(c["expr"], 0)
        for c in schema["constants"]["OreoAbi"]["consts"]
        if c["name"].startswith("Hook") and not c["name"].startswith("HookCall")
    }
    if hooks != {k: int(v) for k, v in base.get("hooks", {}).items()}:
        fail("hook/event ids changed; declare typed operations/events in Operation/EventModel instead")

    expected_cats = {0: "EXTENSION_INI_CATEGORY_TECHNO", 1: "EXTENSION_INI_CATEGORY_ANIM", 2: "EXTENSION_INI_CATEGORY_PROJECTILE", 3: "EXTENSION_INI_CATEGORY_SUPERWEAPON", 4: "EXTENSION_INI_CATEGORY_FEATURE", 5: "EXTENSION_INI_CATEGORY_TYPE_TEXT"}
    keys = list(base["type_text_keys"])
    if EXT_INI.is_file():
        # Full local checkout (Oreo engine nested but gitignored in the public
        # repository): also verify the engine-side declarations. Public CI
        # checkouts do not contain Oreo/, so the machine baseline above is the
        # authoritative frozen snapshot there.
        text = EXT_INI.read_text(encoding="utf-8")
        m = re.search(r"pub const EXTENSION_INI_TYPE_TEXT_KEYS: &\[&str\] = &\[(.*?)\];", text, re.S)
        if not m:
            fail("EXTENSION_INI_TYPE_TEXT_KEYS declaration not found")
        keys = re.findall(r'"([^"]+)"', m.group(1))
        if keys != base["type_text_keys"]:
            fail(f"category-5 type text keys changed: {keys!r}")
        cats = {int(v): name for name, v in re.findall(r"pub const (EXTENSION_INI_CATEGORY_[A-Z_]+): u8 = (\d+);", text)}
        if cats != expected_cats:
            fail(f"extension INI categories changed: {cats!r}")

    print(
        f"readmodel-freeze: OK: {len(props)} OreoProperty ids, {len(actions)} OreoAction ids, "
        f"{len(hooks)} hook ids, {len(keys)} category-5 keys, "
        f"roster {roster['first']}..{roster['first'] + roster['count'] - 1}, categories 0..5 match freeze baseline "
        f"(engine Rust declarations {'verified' if EXT_INI.is_file() else 'not present in public checkout; baseline checked'})"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

# Oreo Native ABI — single source and generated outputs (Round 52/53)

`native-abi.v1.json` is the **only** source of truth for the Rust↔C# native
extension ABI. Do not add hand-written copies of these structs/constants to the
SDK, the Rust engine crates, or samples.

## Contents of the schema

- `version` / ABI 1.0 metadata and target assembly namespace.
- `enums` (`OreoStatus`), `constants` (`OreoAbi`, `OreoProperty`, `OreoAction`)
  → 83 numeric IDs.
- `structs`: all 41 C# ABI declarations — 21 wire structs (`[StructLayout]`,
  exact Rust↔C# layout) and 20 managed-only Hook Call views.
- `rust_layout`: for the 19 Rust-present wire structs: Rust field names, sizes,
  offsets and which crates define them (`oreo`, `ext-native`, `bridge`).
- `rust_codegen`: per-struct derives, whether the five core ABI structs are
  public in the loader/bridge crates, and public derives.
- `bit_encoding` / `bitpack_helpers`: reference/modify/create-object packing
  and the generated encode/decode helper list.
- `native-abi.lock.json`: append-only baseline of every enum/constant ID/value.

## Generator

```powershell
python tools/abi_gen/abi_gen.py            # regenerate all outputs
python tools/abi_gen/abi_gen.py --check    # verify outputs match + append-only lock
# Only after a reviewed append-only ABI change:
python tools/abi_gen/abi_gen.py --update-lock
```

`build-and-test.ps1` runs `--check` before anything else and fails if a
hand-written `extensions/src/Oreo.Extensions.Sdk/Abi.cs` is present.

### Generated outputs (DO NOT EDIT)

| Output | Contents |
|---|---|
| `extensions/src/Oreo.Extensions.Sdk.Raw/Raw/Abi.g.cs` | C# Raw assembly: enum, 3 constant classes, 41 structs, `OreoRawEncoding` bit-pack/encode/decode helpers, `OreoRawAbiLayout.Verify()` size/offset self-check |
| `ext-native/src/abi_layout_generated.rs` | Rust wire definitions for all 19 Rust-present ABI structs (public fields in the standalone loader crate; reused by `ext_probe` for its 14 payload/result views) + 138 compile-time size/offset assertions |
| `ext-coreclr-bridge/src/abi_layout_generated.rs` | Same 5 generated Rust wire definitions + assertions for the CoreCLR bridge |
| `Oreo/src/sim/abi_layout_generated.rs` | All 19 generated Rust wire definitions (engine-side private fields, core derives) + 138 compile-time size/offset assertions |

Generated Rust function-pointer aliases (Round 54, extended in Round 57): 12
public aliases per loader/bridge crate (`OreoStateWriteFn`, `OreoFrameFn`, ...,
`OreoIniValueFn` from `schema.rust_aliases`) and 12 engine-side private aliases
(`StateWriteFn`, `FrameFn`, ..., `IniValueFn`). No hand-written cross-ABI type
aliases remain in the three crates.

Total Rust assertions: **323** (43 sizes + 280 field offsets); all are evaluated
at compile time when each generated file is `include!`d at module scope.

Round 57 appended `IniValue` to `OreoHostApi` (104 → 112 bytes): a
`ctx, category:u32, type_name_hash:u64, key_ptr, key_len:u32, out_buf,
out_cap:u32 -> i32` callback that returns the required UTF-8 byte length (>0)
for a retained extension INI value and copies it when the buffer fits, `0` when
the key is missing, and negative on invalid argument/refused/unavailable rules.
The C# generated reader (`[OreoTypeExtension]`/`[OreoIni]`) is its only
intended consumer; see `specs/api/oreo-ext-api-v0.json` and
`docs/acceptance-history/typed-ini-r57-2026-12-20.md`.

## Hand-written semantic layer

Only these stay hand-written:

- `OreoScript`/component business classes and generated-runtime policy
  (dispatch, 1C queue, script registry, deterministic RNG, auto-host);
- `TypedApi` parameter validation and business verbs (`Techno`, `House`,
  `MapCell`, `ObjectType`, ...), which call generated `OreoRawEncoding`;
- Rust loader/host/bridge logic, Hook call sites/timing and tests.

Only small `impl Default for OreoHookCall` / `impl OreoHostApi` methods and
loader/host/bridge/test logic remain hand-written; struct layouts, function
pointer aliases, constants and `ext_probe`'s payload/result views all come from
the schema. `ext-native/tests/loader_fixtures.rs` intentionally embeds a tiny
ABI mirror in an independently compiled cdylib fixture string (test-only,
self-contained with its own size assertions).

## Raw isolation (review #12)

- The generated ABI lives in its own assembly **`Oreo.Extensions.Sdk.Raw`**;
  the typed SDK references it and exposes the strongly typed facade as the
  normal surface for mods.
- Raw `ExtensionContext` host methods (`TryGetProperty`, `TrySetProperty`,
  `TryAction`, `TryModify`, `TryGetScenarioSeed`, `TryGetTypeScripts`,
  `TrySubjectExists`, legacy `Random`) are `internal`; only explicit raw
  probe/test samples are listed in `Oreo.Extensions.Sdk/AssemblyInfo.cs`
  `InternalsVisibleTo`.
- Business samples use `MapCell.At`, `House`, `ObjectType`, typed properties
  and verbs. Raw probe samples remain isolated as ABI test harnesses; see
  Round 53 report for remaining raw samples.

## Workflow for adding/changing a cross-ABI field

1. Edit `specs/abi/native-abi.v1.json` (and update `rust_layout`/`rust_codegen`
   if a Rust struct changes).
2. `python tools/abi_gen/abi_gen.py --update-lock` only for reviewed
   append-only additions; never reuse/change an old ID.
3. Regenerate with `python tools/abi_gen/abi_gen.py`.
4. `build-and-test.ps1` (generation diff + append-only lock + builds) and
   `test-engine.ps1 -Full` (Rust runtime tests) must pass.

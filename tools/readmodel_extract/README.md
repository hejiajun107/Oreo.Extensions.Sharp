# readmodel_extract — R29/G15 Wave A source extractor

Deterministic, read-only extractor that turns selected Oreo sources into
`specs/readmodel/inventory.v1.json` (`schema: oreo.readmodel.inventory.v1`).
It is the raw-truth input for the inventory generator; it never emits
generated models and never edits the sources it reads.

- **Ownership**: `tools/readmodel_extract/**`, `specs/readmodel/inventory.v1.json`,
  extract logs under `artifacts/round86/r29-g15/extract/**`.
- **Oreo commit extracted**: `bf7c89fe6d373d47fc136e8431d9a3460af392bd` (nested checkout at `Oreo/`).
- **Checked-in inventory sha256**: `483d2833d60f8e3a6fe41c9bbdc016d0111ce58498f522e2156adad95b883fd7`
  (1,596,214 bytes, canonical pretty JSON, keys sorted alphabetically, trailing newline).
- **Toolchain**: stable Rust/cargo 1.100.1, offline. No rustdoc JSON and no nightly.
  Dependencies (pinned, offline-cached): `syn = "=2.0.117"` (`full`, `extra-traits`),
  `proc-macro2 = "=1.0.107"` (`span-locations`), `quote = "=1.0.47"`,
  `serde_json = "=1.0.157"`. `Cargo.lock` is tracked; `target/` is ignored by
  `tools/readmodel_extract/.gitignore`.

## Commands

Run from the repository root (`I:\vera`):

```powershell
# regenerate the checked-in inventory (default --out)
cargo run --offline --manifest-path tools/readmodel_extract/Cargo.toml -- --oreo-root Oreo --out specs/readmodel/inventory.v1.json

# verify the checked-in inventory as canonical JSON (exit 0 = current, exit 1 = stale, exit 2 = error)
cargo run --offline --manifest-path tools/readmodel_extract/Cargo.toml -- --oreo-root Oreo --out specs/readmodel/inventory.v1.json --check

# unit tests (7 tests: fixture registries/AST, additive rerun, --check stale, fail-closed parse, real inventory match)
cargo test --offline --manifest-path tools/readmodel_extract/Cargo.toml
```

A debug run takes about 4–5 s. Flags: `--oreo-root <dir>` (default `Oreo`),
`--out <path>` (default `specs/readmodel/inventory.v1.json`), `--check`,
`--repo-root <dir>` (default: parent of the Oreo root), `--no-gates` (synthetic
fixtures only), `--help`.

`--check` parses the existing file, re-serializes it canonically and compares
that with the freshly generated canonical JSON; non-canonical whitespace is
therefore accepted, stale content is not. The run is deterministic: no
timestamps, no absolute paths, all arrays explicitly sorted, inputs sorted by
relative posix path. Regenerating twice on bf7c89f produced identical bytes.

## Scope (explicit, `scope.complete = false`)

This is the Wave A first slice, **not** complete G15 coverage of Oreo.

### Registry sources

| Source (repo-relative) | Extracted facts |
|---|---|
| `Oreo/wasm-ext/src/lib.rs` | `PROPERTIES` positional IDs `0..=250` (251 rows) |
| `Oreo/src/sim/ext_modules.rs` | `READABLE` allow-list (158 names; all resolve) and `MODIFIABLE = (first, last)` name range (ids 38..=65, 28 rows) |
| `Oreo/wasm-ext/src/action_kinds.rs` | `STOCK_ACTIONS` (150 slots, 146 named, 4 unnamed at 0/39/49/50), `FIRST_ATOMIC_ACTION` (1000), `ATOMIC_ACTIONS` (48 names → 1000..=1047) |
| `Oreo/src/sim/ext_modules/actions.rs` + `Oreo/wasm-ext/src/triggers.rs` | `ATOMIC: [i32; 36]` execution allow-list: literal/const-identifier array elements resolved through consts in the same file and wasm-ext trigger consts (`ACTION_SET_VAR`, `ACTION_RAISE_EVENT`) |
| `Oreo/src/sim/ext_native.rs` | `host_get` accepted IDs recovered from the `match property` arms: integer literal, `|` alternatives, inclusive range `300..=427`, plus the `HOST_PROPERTY_MONEY` (82) house special case before the match. Arms whose body calls `read_sim_property` are `reader`; others `direct`; 82 is `money-special` |
| `specs/abi/native-abi.v1.json` (single source of truth for the native ABI) | `constants.OreoProperty.consts` (41), `constants.OreoAction.consts` (19), `constants.OreoAbi.consts` names starting `Hook` with integer positive expr (23 hooks; bit-flag expressions such as `HookCallHasResult = 1u << 0` are not hooks and are skipped) |
| `specs/readmodel/operation-model.v1.json` | `operations` (20 = 18 `LocalDeferredAction` + 1 `ReplicatedPlayerCommand` + 1 `ReadQuery`) and `hooks` (14). This is the checked-in ReadModel model; handwritten `extensions/readmodel` sources are not parsed by this extractor |

All Rust tables are read from the `syn` AST (string/option/array/tuple literal
shapes are checked; an unexpected shape or a non-resolvable allow-list element
is an error, not a silent skip).

### AST roots

Primary roots (every public top-level `struct` / `enum` / `union` / `type` alias
is emitted; all their public fields and public enum variants become members):

- `Oreo/src/rules/object_type.rs`
- `Oreo/src/rules/weapon_type.rs`
- `Oreo/src/rules/warhead_type.rs`
- `Oreo/src/rules/art_data.rs`
- `Oreo/src/rules/ruleset.rs`
- `Oreo/src/sim/game_entity.rs`
- `Oreo/src/sim/combat/object_health.rs` — extra read API needed by the Reader
  `Health` property (`Health::current(self) -> i32`; `Health` is re-exported by
  `sim::combat`)

**Companion inherent-impl files.** Several selected types have inherent impls in
sibling modules (`rules/object_type/queries.rs`, `rules/ruleset/*.rs`,
`sim/game_entity/*.rs`, ...). After parsing the primary roots, the extractor
walks `Oreo/src/**/*.rs` (sorted), text-prefilters files that may contain an
`impl` mentioning a selected type name, fully `syn`-parses every candidate, and
keeps files that structurally contain an inherent impl for a selected type.
Those files are listed in `scope.companion_impl_files` and in `source.inputs`.
They contribute **only** inherent impl methods for the selected types; their
other public types are out of scope. A parse error in a candidate file fails the
run. Non-candidate files are only read textually (counted in
`counts.ast.scanned_files`) and are not hashed into `source.inputs`.

On bf7c89f: 7 primary roots + 32 companion files = 39 contributing Rust files,
3,257 `Oreo/src` files scanned; with 6 registry Rust files + 2 JSON specs the
inventory has 47 hashed inputs.

Not parsed/extracted: other `Oreo/src` modules (e.g. `House`, `Techno`,
`EntityStore`, `sim/ext_modules/props.rs` handlers), `wasm-ext/src/host.rs` /
`client_host.rs`, macro expansion, type resolution, reachability, cfg
evaluation beyond literal `test` detection, `ReadModel` handwritten Rust,
C# or generated outputs. Reader status/viewpoint semantics and handler coverage
are **not** inferred from tables; actions/hooks are raw registry facts only.

## Inventory shape (schema stable)

Canonical JSON: all object keys alphabetically sorted (serde_json default map),
arrays in the orders below, trailing newline. Top-level keys:

```
schema   "oreo.readmodel.inventory.v1"
version  "1.0.0"
source   { oreo_commit, inputs: [{ path, sha256 }] }
scope    { complete:false, roots:[...], registry_sources:[...], spec_sources:[...],
           companion_impl_files:[...], notes }
registries { ... }     see below
types    [ { id, name, kind, visibility:"public", file, span:[line,col], doc, generics, cfg } ]
members  [ { id, owner, owner_name, name, kind, visibility:"public", receiver, returns,
             params:[{name,type,type_kind}], unsafe, const, async, mutating, cfg, doc,
             file, span:[line,col], eligibility, reason } ]   (+ discriminant on variants)
counts   { registries:{...}, ast:{...}, conflicts:{total} }
conflicts [ { kind, id?, ids?, name?, names?, ids?, surfaces, detail, evidence } ]
```

- `file`/`origin` paths are repo-relative with `/`; `line` is 1-based, `span`
  column is 0-based (`proc-macro2` `start()`), pointing at the identifier token
  (tuple fields: type token; conflict origins: const/function/arm pattern).
- `source.oreo_commit` is the nested Oreo checkout's `HEAD` only when the git
  top-level is exactly the Oreo root; synthetic fixtures report
  `unversioned-fixture`.
- `sha256` is lowercase hex SHA-256 of each contributing input's UTF-8 bytes,
  implemented in the extractor (no external hashing tool).

### `registries`

Every row carries `surface` and `namespace`. Rows are **never merged by numeric
ID** across surfaces; each registry is its own array.

| Key | Rows | Row fields (besides name/id) |
|---|---:|---|
| `reader_properties` | 251 | `readable` (158 true), `modifiable` (28 true), `surface:"wasm-ext"`, `namespace:"PROPERTIES"`, `origin:"Oreo/wasm-ext/src/lib.rs:232"` |
| `native_properties` | 41 | ABI `OreoProperty`: `host_get` = `"direct"`/`"reader"`/`"money-special"`/`null` (accepted 34, null 7), `wasm_name` (wasm name at same id or null), `surface:"native-abi"`, `namespace:"OreoProperty"`, `origin:"specs/abi/native-abi.v1.json#constants.OreoProperty"` |
| `actions` | 194 | wasm-ext only: 146 named stock rows (`set:"stock"`, `namespace:"STOCK_ACTIONS"`, origin element line) + 48 atomic rows (`set:"atomic"`, `namespace:"ATOMIC_ACTIONS"`), `surface:"wasm-ext"`. Unnamed stock slots are not rows (see counts). |
| `events` | 23 | ABI hooks: `name` = `Hook` stripped, `abi_name` = raw constant, `id`, `set:"abi-hook"`, `surface:"native-abi"`, `namespace:"OreoAbi"`, origin `...#constants.OreoAbi`; sorted by id |
| `native_host_get` | 161 | `id`, `name` (ABI name, else wasm name, else `null` for 301..427), `abi_name`, `wasm_name`, `backing:"direct"|"reader"|"money-special"`, `surface:"native-host-get"`, `namespace:"host_get"`, `origin:"Oreo/src/sim/ext_native.rs:<line>"`; sorted by id |
| `native_actions` | 19 | ABI `OreoAction`: `name`, `id`, `surface:"native-abi"`, `namespace:"OreoAction"`, origin `...#constants.OreoAction` |
| `exec_allowlist` | 36 | `id`, `name` (wasm-ext atomic name at that id, or `null`), `surface:"ext-modules-exec"`, `namespace:"ext_modules::actions::ATOMIC"`, `origin:"Oreo/src/sim/ext_modules/actions.rs:<element line>"`; sorted by id |
| `readmodel_operations` | 20 | `name`, `id`, `class`, `surface:"readmodel"`, `namespace:"specs/readmodel/operation-model.v1.json#operations"`, `origin:"...#operations/<id>"`; sorted by (id,name) |
| `readmodel_hooks` | 14 | `name`, `id`, `kind`, `category`, `set:"readmodel-hook"`, `surface:"readmodel"`, `namespace:"specs/readmodel/operation-model.v1.json#hooks"`, `origin:"...#hooks/<id>"`; sorted by id |

Counts on bf7c89f (`counts.registries`):

```
reader_properties      total 251, readable 158, modifiable 28, modifiable_range [38,65], readable_unresolved 0
native_properties      abi_total 41, host_get_accepted_abi 34, host_get_null 7
native_host_get        accepted 161, direct 148, reader 12, money_special 1, abi_named 34, host_only 127
actions                stock_slots 150, stock_named 146, stock_unnamed 4,
                       stock_unnamed_ids [0,39,49,50], atomic 48, wasm_total 194
native_actions         abi_total 19
exec_allowlist         total 36
events                 abi_hooks 23
readmodel_hooks        total 14
readmodel_operations   total 20, by_class { LocalDeferredAction 18, ReplicatedPlayerCommand 1, ReadQuery 1 }
```

Interpretation notes encoded as data: native `host_get` accepts 161 IDs (148
direct + 12 Reader-delegated + Money 82 special). Only 34 of the 41 ABI
`OreoProperty` constants are accepted: 38–43 and 128 are advertised but fall
through to unsupported. 127 accepted IDs (301..=427) are outside both wasm
`PROPERTIES` and ABI `OreoProperty`; 251–254 and 300 are native-only ABI-named
reads. ID 26 is wasm `Moving` but native `TypeNameHash`; ID 128 is wasm `Sight`
but ABI `PassengerSlotCount` (a count constant, not an accepted read). ID 82
`Money` is a house-scoped special case natively. Action namespaces disagree at
1002/1003 (`ReadModel` PlayAnimation/AttachAnimation vs wasm SpawnAnim/AttachAnim)
and at 1034/1035 (wasm/ext `Convert`/`Push`; ABI `Log`/`Convert`; ReadModel
`ConvertTo` 1035). Log is 1033 in wasm/ext but 1034 in ABI. ABI hooks 2,3,8,9,
10,11,13,22,23 are absent from the ReadModel hook model.

### `types` and `members`

`types` are sorted by `id`; `id` is
`vera20k_core::<module path from Oreo/src>::<TypeName>` (e.g.
`vera20k_core::rules::object_type::ObjectType`,
`vera20k_core::sim::combat::object_health::Health`). `kind` is
`struct|enum|union|type_alias`; `generics` is a compact rendering (`<'a>`);
`cfg` is the normalized cfg predicate or null. `doc` is the first 240 chars of
whitespace-joined `#[doc]` attribute text (inner `//!` module docs are not
attached to types). Trait items are not extracted (`traits_skipped` count).

`members` are sorted by `(owner, name, file, line, column, kind)`. `owner` is
the type id; `owner_name` is the bare type name.

- `kind`: `field` (public named/tuple/unit-struct fields; tuple field names are
  `"0"`, `"1"`, ...), `variant` (public enum variants; `discriminant` is the
  rendered explicit discriminant or null), `getter` (inherent public method
  with receiver `&self` or by-value `self`), `method` (inherent public method
  with receiver `&mut self`, `mut self`, typed `self: ...`, or no receiver).
- `receiver`: `none` | `&self` | `self` | `&mut self` | `mut self` |
  `self: <type>`.
- `returns`: `{kind, name, display}` with `kind` in
  `primitive|named|reference|tuple|slice|array|unit|pointer|other`. `name` is
  the keyword for primitives, the last path segment for named types/paths
  (e.g. `Option`), the inner name for references/slices/arrays/pointers, `()` for
  unit, display for tuples, empty for other; `display` is the full rendered type
  (`Option<&ArtEntry>`, `&'a str`, `[u8; 4]`, `(i32, i32)`). Variants use
  `{kind:"other", name:<enum>, display:<enum>}`. Missing return type is
  `{kind:"unit", name:"()", display:"()"}`.
- `params`: non-receiver parameters `{name, type, type_kind}` (`type` is the
  display string, `type_kind` the same kind vocabulary).
- `unsafe`, `const`, `async`: from the signature. `mutating`: receiver is
  `&mut self`, `mut self`, or a typed `self: &mut ...`. `cfg`: normalized
  predicate or null.
- `doc`: as for types (240-char cap). `span`: `[line, column]` as above.

**Eligibility policy** (`eligibility` = `auto` | `deferred`, `reason`):

| Fact | eligibility | reason |
|---|---|---|
| public field, no cfg / inherited type cfg | auto | null |
| public enum variant, no cfg / inherited type cfg | auto | null |
| inherent public `&self` or `self` getter, safe, not cfg-conditional | auto | null |
| any of the above with a non-test `#[cfg(..)]` | deferred | `cfg-conditional` |
| public getter/method `unsafe` | deferred | `unsafe` |
| public method with `&mut self` / `mut self` / `self: &mut ..` | deferred | `mutating-receiver` |
| public associated function (no receiver) | deferred | `associated-function` |
| typed `self: ...` non-mutating receiver not `&self`/`self` | deferred | `non-read-receiver` |
| private / `pub(crate)` / `pub(super)` / `pub(in ..)` / `#[cfg(test)]` items, trait-impl methods | **not emitted** | counted in `counts.ast.exclusions` |

Notes: by-value `self` getters on Copy-like values (`Health::current(self)`,
`is_full(self, ..)`, `compare_ratio(self, ..)`, `ratio(self, ..)`) are treated as
read-only and auto-eligible (receiver `"self"`). `#[cfg(test)]` detection is
syntactic: any `cfg` token tree containing the ident `test` (so
`cfg(any(test, feature = "test-support"))` is test-only). `#[cfg(feature =
"phobos")]` and `#[cfg(not(feature = "phobos"))]` are non-test cfg and defer.
No cfg evaluation or feature selection is performed; both branches are emitted
as deferred facts.

**Member ids.** Unique names use `owner#name`. Rust allows a public field and a
getter to share a name, and cfg-disjoint impls can declare the same getter
twice, so colliding groups are disambiguated:

- `owner#field:<name>` / `owner#getter:<name>` when field+getter share `<name>`
  (on bf7c89f: RuleSet `insignia_types`, `phobos_draw_globals`,
  `placement_preview_globals`);
- `owner#getter:<name>@<line>` when the same kind+name repeats
  (on bf7c89f: RuleSet `allow_damage_on_self_for` at lines 523 and 531).

All disambiguated ids are listed in `counts.ast.members.disambiguated_ids`.
Every id is unique (the extractor fails closed rather than emit duplicates).
A non-test cfg-conditional getter is still emitted (deferred), so it counts in
`getters` and `eligible_getters` counts only the auto ones.

### `counts`

`counts.registries` — the table above. `counts.conflicts.total` = 23.
`counts.ast`:

```
roots 7, files_parsed 39, scanned_files 3257
types   total 55, by_kind { struct 42, enum 13 }, non_test_cfg 1
members total 1572, auto 1463, deferred 109,
        by_kind { field 991, variant 58, getter 487, method 36 },
        by_eligibility { auto 1463, deferred 109 }, disambiguated_ids [8 ids]
exclusions {
  private_types 5, restricted_types 14, cfg_test_types 0, traits_skipped 0,
  private_fields 291, restricted_fields 114, cfg_test_fields 3, cfg_test_variants 1,
  private_methods 54, restricted_methods 494, cfg_test_methods 104,
  trait_impls 10, trait_impl_methods 10
}
per_type { <TypeName>: { auto, deferred, eligible_getters, fields, variants,
                         getters, methods, unsafe, mutating, assoc_fns,
                         cfg_conditional } }
```

`per_type` covers the 55 selected public types (keyed by bare type name; names
are unique across the selected roots). `exclusions` counts only items of the
selected types in contributing files (public non-test facts are in `members`).

Selected read-API surface on bf7c89f:

| Type | public fields | getters emitted (kind getter) | auto-eligible getters | other |
|---|---:|---:|---:|---|
| `ObjectType` | 425 | 133 (121 auto + 12 cfg-deferred) | 121 | 0 mutating, 1 assoc, 1 unsafe getter |
| `RuleSet` | 65 | 196 (180 auto + 16 deferred) | 180 | 12 mutating, 3 assoc |
| `GameEntity` | 30 | 99 (97 auto + 2 cfg-deferred) | 97 | 4 mutating, 1 assoc |
| `WeaponType` | 96 | 3 | 3 | 1 assoc |
| `WarheadType` | 78 | 5 (4 auto + 1 cfg-deferred) | 4 | 1 assoc |
| `ArtEntry` | 57 | 0 | 0 | — |
| `ArtRegistry` | 0 | 42 | 42 | 6 mutating, 2 assoc |
| `ResolvedObjectArt` | 3 | 0 | 0 | — |
| `Health` (extra root) | 0 (1 private) | 4 (`current(self)` + 3 by-value methods) | 4 | 1 associated `new`; `set`/`set_fraction`/`heal` are `pub(crate)` (excluded), `set_for_test` is cfg(test) |

**Why these differ from the discovery probe.** `discovery/syn_probe` counted
every syntactically public item in all of `Oreo/src` + `wasm-ext/src`, including
`#[cfg(test)]` / `#[cfg(any(test, feature = "test-support"))]` helpers and
cfg-disjoint duplicates. This inventory excludes test-only items: probe
`GameEntity` 140 public fns (99 readonly + 36 `&mut self` + 5 other) vs 99
getters + 5 methods emitted here (36 public test helpers excluded);
`ObjectType` probe 136 readonly vs 133 emitted (3 test-only getters excluded);
`RuleSet` probe 237 inherent pub fns (204 readonly + 24 mut + 9 other) vs 196
getters + 15 methods emitted. Probe public-field counts match extracted fields
before cfg-deferral (ObjectType 425, ArtEntry 57, WeaponType 96, WarheadType 78);
`RuleSet` has 65 public fields, `GameEntity` 30. The remaining probe difference
is test helpers/unsafe/cfg gating, not missing companion files (39 contributing
files auto-discovered).

### `conflicts`

23 entries on bf7c89f, sorted by `(kind, id, name, detail)`; each has `kind`,
`surfaces`, `detail`, `evidence`, plus `id`/`name`/`names`/`ids` as applicable.
They are computed from the extracted tables (plus one factual same-name
different-subject note for Money 82 gated on the three extracted conditions):

- `property-id-collision` ×2 — ids 26 (ABI `TypeNameHash` vs wasm `Moving`) and
  128 (ABI `PassengerSlotCount` vs wasm `Sight`).
- `abi-property-not-native-readable` ×7 — ABI 38,39,40,41,42,43,128 not accepted
  by `host_get`.
- `native-only-property-id` ×5 — host_get ids 251,252,253,254,300 absent from
  wasm `PROPERTIES` (ABI-named).
- `native-only-property-range` ×1 — ids 301..=427 accepted by host_get, absent
  from both wasm and ABI (127 ids; `ids` array, `name:null`).
- `property-semantics-differ` ×1 — id 82 `Money` same name all surfaces but
  native house-scoped special case vs wasm Reader house reference.
- `action-id-name-mismatch` ×4 — ids 1002,1003,1034,1035; `names` maps each
  surface (`native-abi`, `wasm-ext:atomic`, `ext-modules-exec`, `readmodel`) to
  its name. ReadModel rows compared only for `LocalDeferredAction`; replicated
  command id 1 and read-query ids are separate namespaces and not compared to
  stock id 1.
- `action-name-id-mismatch` ×2 — `Log` (wasm/ext 1033 vs ABI 1034) and `Convert`
  (wasm/ext 1034 vs ABI 1035); `ids` maps surface → id.
- `abi-action-not-exec-allowed` ×0 on real (all 19 ABI action ids are in the
  36-id allow-list; fixture exercises the non-zero case).
- `abi-hook-not-in-readmodel` ×1 — `ids:[2,3,8,9,10,11,13,22,23]` with `names`.
- `hook-id-name-mismatch`, `readmodel-hook-not-in-abi` — 0 on real; fixture
  exercises mismatches.

No conflicts are fabricated for fixture-specific shapes; the fixture produces
14 conflicts from the same rules.

## Golden count gates

By default the CLI runs `enforce_real_gates` before writing/checking: exact
expected values for every registry count above, conflicts total 23, AST totals
(55 types / 1572 members / 1463 auto / 109 deferred / exclusions), selected
per-type field/getter/eligible-getter counts, and 47 hashed inputs. Any drift in
the pinned checkout fails loudly with exit 2 and writes nothing; update the
gates deliberately when Oreo changes. `--no-gates` disables gates for synthetic
fixtures only (`--check` on the real inventory uses gates).

## Tests (`src/tests.rs`, 7 tests, ~4 s)

Fixtures: `fixtures/synthetic_oreo/**` is a self-contained miniature repo
(`Oreo/wasm-ext/src/{lib,action_kinds,triggers}.rs`,
`Oreo/src/sim/{ext_modules.rs,ext_modules/actions.rs,ext_native.rs,game_entity.rs,game_entity/companion.rs,combat/object_health.rs}`,
`Oreo/src/rules/{object_type,weapon_type,warhead_type,art_data,ruleset,game_entity}.rs`,
`specs/abi/native-abi.v1.json`, `specs/readmodel/operation-model.v1.json`).
It mirrors the real table/attribute shapes with small data; it is parsed by
`syn`, never compiled, and is not real Oreo data.

1. `sha256_known_vectors` — hashing known answers.
2. `fixture_extracts_registries_with_surfaces_and_real_counts` — fixture
   counts/flags/backing/conflicts, unnamed stock slot not fabricated, Money
   special, Reader-delegated arm, `ATOMIC` const resolution through
   `ACTION_SET_VAR`, ReadModel command id 1 not compared to stock id 1,
   relative sorted inputs with re-computed sha256.
3. `fixture_ast_public_surface_and_eligibility_are_honest` — 11 types / 49
   members (33 auto + 16 deferred), exact exclusion counts, private/restricted/
   cfg(test)/trait-impl members absent, auto/deferred/reason for mutating,
   unsafe, associated, cfg-conditional, by-value self getter, companion
   `GameEntity` getter/mutator, return/param shapes, FIELD+getter id
   disambiguation, per-type tallies.
4. `rerun_reflects_added_reader_property_action_and_public_getter` — copies the
   fixture to a temp dir, then edits **only the fixture copy**: appends
   `"ShieldRegen"` to `PROPERTIES`, `READABLE` and `ATOMIC_ACTIONS`, and adds
   `pub fn shield_regen(&self) -> i32` to `ObjectType`. Rerun (no tool/generator
   edits) yields reader property id 10 readable, action id 1004 atomic, auto
   getter `ObjectType#shield_regen` (i32), member totals 50/34/16,
   `eligible_getters` 6, updated input sha256; checked-in fixture unchanged.
5. `check_and_rerun_detect_staleness_after_fixture_change` — `--check` missing
   file is an error; after generation `--check` exits 0; non-canonical
   whitespace still passes canonical comparison; after fixture edit `--check`
   exits 1; plain rerun refreshes and `--check` exits 0.
6. `parse_error_fails_closed_and_writes_nothing` — corrupt Rust in a selected
   root errors with file name and writes no output; corrupt ABI JSON errors.
7. `checked_in_real_inventory_matches_current_sources_and_gates` — when the
   nested `Oreo/` checkout is present, reruns the real extraction with gates and
   requires canonical equality with `specs/readmodel/inventory.v1.json` (skips
   only if the ignored checkout is absent).

## Limits / honest non-claims

- Syntactic, not semantic: no type resolution, macro expansion, reachability,
  cfg/feature evaluation; a `pub` item in an unreachable private module would
  still appear if in scope. Companion files are discovered syntactically.
- Only the Wave A first-slice roots/registries; `scope.complete=false`. Not a
  claim of complete G15 coverage and no claim that any property/action/hook is
  executable or handler-bound. Public getters are raw facts; Reader-backed
  field mapping/conversion remains overlay/review work.
- Reader status/viewpoint/scale semantics, native handler arms beyond accepted
  get IDs, ABI payload/result structs, and C#/Rust generated artifacts are not
  extracted here.
- Doc text is capped at 240 chars; spans point to identifiers, not full item
  extents.
- Oreo is read-only to this tool; only `--out` is written. `Oreo/` and
  `artifacts/` are ignored by the main checkout; the nested Oreo commit is
  recorded in `source.oreo_commit`. No commit/push is performed by the extractor.

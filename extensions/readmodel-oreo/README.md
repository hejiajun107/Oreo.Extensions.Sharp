# `oreo-ext-readmodel-oreo` — integrated-checkout Oreo engine port (RFC 0002 R25/G11)

Extension-layer companion to [`extensions/readmodel`](../readmodel). It provides
`OreoPort<'a>`, the first real implementation of
`oreo_ext_readmodel::provider::EngineReadPort`, over the **public** API of
`vera20k-core`. It is the only handwritten engine coupling added in this round:
the adapter, source tables, conversions and snapshot fillers remain the
generator-owned `oreo_ext_readmodel` code and are reused unchanged.

This crate lives in the extension layer and is **not** an Oreo engine source
change. R24/G10 remain intact: no file under `Oreo/`, the legacy SDK, the five
review documents, `tools/readmodel_gen/` or `extensions/readmodel/src/` was
modified. No engine binary, executable, client, generated bindings or commit
was produced by this work.

## Why this is not in the default public CI check

`Cargo.toml` uses path dependencies to the integrated checkout:

```toml
oreo-ext-readmodel = { path = "../readmodel" }
vera20k-core = { path = "../../Oreo/src" }
```

`../../Oreo/src` exists only when the nested Oreo development checkout is
present. The public standalone readmodel crate (`extensions/readmodel`) still
has zero dependencies and its tests/mock port are unchanged. Do **not** add
`extensions/readmodel-oreo` to a default public cargo check or CI job. Build it
only from the integrated dev checkout.

`[dev-dependencies]` enables `vera20k-core/test-support` for tests only
(`Simulation::new`, `GameEntity::test_default`, test insertion/mutation
helpers). Normal library builds do not enable that feature.

## Build and test (integrated checkout only)

Run from the repository root (PowerShell):

```powershell
$env:CARGO_TARGET_DIR = 'I:\vera\artifacts\oreo-port-r25-target'
cargo check --lib --offline --manifest-path extensions\readmodel-oreo\Cargo.toml
cargo test --offline --manifest-path extensions\readmodel-oreo\Cargo.toml
```

`extensions/readmodel-oreo/Cargo.lock` was copied from `Oreo/Cargo.lock` and
then adjusted by Cargo for the two path packages; it and `target/` are
generated and ignored by this crate's `.gitignore`. The logs from the run are
under [`artifacts/round86/oreo-port-r25/`](../../artifacts/round86/oreo-port-r25/).

Result (2026-12-23): `cargo check --lib --offline` succeeds; `cargo test
--offline` runs **9 tests, 9 passed, 0 failed**. Oreo itself emitted its
existing compiler warnings during the build; this crate compiles without
warnings.

## Usage

```rust
use oreo_ext_readmodel::generated::snapshots::collect_object_type;
use oreo_ext_readmodel::provider::ReadTarget;
use oreo_ext_readmodel_oreo::{OreoPort, type_name_hash};

let port = OreoPort::new(&sim, &rules);
let adapter = port.adapter(); // Adapter over &dyn EngineReadPort, empty custom registry
let snapshot = collect_object_type(&adapter, type_name_hash("MTNK"));
```

`OreoPort::new(&sim, &rules)` and `OreoPort::adapter(&self)` are the intended
entry points. The generated `collect_*` / `fill_*` functions are also
re-exported under `oreo_ext_readmodel_oreo::collect`. `OreoPort` exposes no
per-field methods; all field access is through the generic `EngineReadPort`
trait (`as_engine_port` is a compile-time object-safety anchor). It holds only
`&Simulation` and `&RuleSet` and never mutates game state.

## Real source coverage

Legend: **Real** = derived from currently public `vera20k-core` APIs;
**Unsupported** = no public derivation, returns `ReadStatus::Unsupported`
(never a fake zero); **Missing/Gone/InvalidArgument** = actual absence/bad
handle, never `Present`.

### `read_type_field` — all 10 fields real

The target's `type_name_hash` is matched against FNV-1a 64-bit hashes of
`rules.all_objects()` `ObjectType::id` (same hash as Host `TypeNameHash` 26).
No matching object returns `Missing`.

| `TypeField` | Source (`ObjectType`, public) | Raw slot |
| --- | --- | --- |
| `Passengers` | `.passengers` (`i32`, negative/zero preserved) | `I64` |
| `SizeLimit` | `.size_limit` binary64 bits | `I64` (adapter `F64Bits` -> `F64`) |
| `Cost` | `.cost` | `I64` |
| `Strength` | `.strength` | `I64` |
| `Speed` | `.speed` | `I64` |
| `Sight` | `.sight` | `I64` |
| `TechLevel` | `.tech_level` | `I64` |
| `Points` | `.points` | `I64` |
| `Insignificant` | `.insignificant` | `Bool` |
| `DontScore` | `.dont_score` | `Bool` |

`collect_object_type` is fully `Present` for a real `RuleSet::from_ini`
fixture, including negative authored `Passengers=`/`SizeLimit=` and
`TechLevel=-1`; unknown hashes yield `Missing` with the target hash preserved.

### `read_art_presence` — all 6 cameo-family fields real

Resolve hash -> `ObjectType` -> `.image` -> `rules.art().get(&image)`. No
type or no resolved ART entry returns `Missing` (binding ART is required:
`RuleSet::from_ini` alone leaves the registry empty; the public
`RuleSet::install_art_data(ArtRegistry::from_ini(...))` route binds it).
`Cameo` / `AltCameo` read the public `ArtEntry::cameo` / `alt_cameo` fields.
The four `pub(crate)` `ArtEntry` fields are **not** touched: the existing
public wrappers `ArtRegistry::resolve_declared_pcx_cameos` and
`resolve_declared_cameo_pictures` expose the same declared PCX/picture
presence. A real rules + ART fixture proves all six flags true for a fully
declared type and false/absent for a type declaring only `Cameo=`.

### `read_house_credits` — real

`HouseState::economy()` is public and returns `&Economy`; `Economy::credits()`
is public. The port resolves `target.house_id` to the native house array and
returns the wallet (`House+30C`) as `I64`, matching Host `Money` (82). It does
**not** use `Economy::available_money()`: that public view is storage-inclusive
(Ares stored tiberium), while the readmodel field and legacy `Money` read the
authoritative wallet balance. Zero/malformed handles return `InvalidArgument`;
an out-of-range house returns `Gone`.

`house_id` canonical form is the native house reference
`house_reference(index) = (1 << 47) | index` (the value returned by reader 1
and the Host `Owner`/`Money` handle). For adapter consumers the port also
accepts a plain registration index (`1..`), never zero. `collect_house` with a
real registered house is fully `Present` (verified credits 2500).

### `read_constant` / `read_custom`

* `RosterSlotFirst` -> `I64(300)`, `RosterSlotCount` -> `I64(128)`. The
  adapter's `NarrowU32` conversion yields `U64(300)` / `U64(128)`, which is
  what `TransportSnapshot::roster_slot_first/count` expect.
* `read_custom` always returns `Unsupported`: no Oreo custom handlers are
  registered by this crate.

### `read_reader_property` — per-id status

Object properties look up the entity by `target.subject` (stable id). An
absent subject on a supported id returns `Gone`; a supported id whose resolved
type is unavailable returns `Missing`; ids outside the table, plus 36, return
`Unsupported`. Legacy Host `Get` sometimes returns `0` for an unresolved type
(e.g. 4, 251-254); this port reports `Missing` instead, following R7
(never silently default a missing value).

| Reader id | Status | Derivation / note |
| ---: | --- | --- |
| 1 Owner | Real | `sim.houses().index_of(entity.owner())` -> `U64(house_reference(index))`, the same `house_ref` value Host `Get` 1 returns. Unknown owner -> `Gone`. |
| 2 Category | Real | Resolved `ObjectType::category` as i64: Infantry 0, Vehicle 1, Aircraft 2, Building 3 (same codes as Host `Category`). Missing type -> `Missing`. |
| 3 Health | Real | `entity.health.current()` as `I64`. |
| 4 Strength | Real | resolved `ObjectType::strength` as `I64`; missing type -> `Missing`. |
| 5 HealthPercent | Real | exact Host semantics `health.current() * 100 / strength` evaluated in `i64`, truncating toward zero, not clamped; `0` when `strength <= 0`; missing type -> `Missing`. |
| 15 ExperiencePercent | Real | legacy Host `Experience`: `(f64::from(f32::from_bits(entity.veterancy.raw().bits())) * 100.0) as i64`. Exact ranks give 0 rookie / 100 veteran / 200 elite; partial raw progress is preserved (e.g. 0.5 -> 50). Uses public `Veterancy::raw()`/`NativeF32Bits::bits()`, not `rank()` (which would quantise partial progress). |
| 17 Storage | Real | if `entity.miner()` is `Some`, `miner.cargo().len()`; else `entity.seldom.slave.cargo().len()` (public `seldom` + public `slave` `Sparse<SlaveLink>` deref and public `SlaveLink::cargo()`); bales count as `I64`. |
| 18 Transport | Real | `passenger_role().inside_transport_id().unwrap_or(0)` as `U64`; `0` is `Present` for "not inside a transport", as Host `Transport` returns. |
| 19 PassengerCount | Real | `i64::from(role.passenger_count()) + i64::from(role.occupants().count().max(0))`. |
| 20 TransportSpaceLeft | Real | cargo with `capacity() > 0`: `capacity - total_size`; otherwise garrison: for a Structure, resolved `max_number_occupants` (u32) minus `max(occupants.count(), 0)`; clamp final result at 0. Missing type for a structure falls back to capacity 0 like legacy Reader; no fake positive room. |
| 25 Cloaked | Real | Public `CloakRuntime::state()`: true when a cloak runtime exists with state 1 (cloaking) or 2 (fully cloaked). Follows Host `Get` 25 / readmodel "active (cloaked or cloaking)". Legacy module Reader `Cloaked` alone used `is_fully_cloaked()`; that is narrower. |
| 26 TypeNameHash | Real | FNV-1a64 of `sim.interner().try_resolve(entity.type_ref())`, returned as `U64` (Host custom id 26; the wasm property id 26 is `Moving` and is not this readmodel field). |
| 27 Facing | Real | `entity.body_facing_byte(sim.session().binary_frame())` as `I64`. |
| 28 TurretFacing | Real per Reader semantics | Requires resolved type. `!object.has_turret` -> `Unsupported`; Structure -> body facing high byte; other object with `entity.barrel_facing = Some(t)` -> `t.current(frame) >> 8`; other object with `None` -> `Unsupported`. Public `barrel_facing` field and `FacingClass::current`. Note: readmodel field doc says "0 when there is no turret"; the existing Reader/Host contract returns Unsupported, so this port follows the Reader. |
| 29 ArmorType | Real | `object.armor_id().index()` via public `ObjectType::armor_id()` + `ArmorId::index()`. `Armor=medium` -> 4. No guessing from name strings; unresolved type -> `Missing`. |
| 36 DoorOpen | **Unsupported (gap)** | Legacy Reader reads `entity.door_phase()`, which is `pub(crate)`, and `DoorPhase` is not publicly reachable; no public wrapper exists. Always `Unsupported`, even for valid door types. |
| 37 Animating | Real for Structure, `Unsupported` otherwise | Structure -> `entity.in_active_bstate()` (public). Non-structure -> `Unsupported`, matching the Host contract test (status 4), not a fake `false`; readmodel doc's "false otherwise" is not what the Reader/Host does. |
| 251 PassengerCapacity | Real | resolved `ObjectType::passengers` (`i32` raw signed) as `I64`; missing type -> `Missing`. |
| 252 SizeLimitBits | Real | resolved `ObjectType::size_limit.to_bits() as i64`; adapter `F64Bits` -> `F64`; missing type -> `Missing`. |
| 253 TypeInsignificant | Real | resolved `ObjectType::insignificant` as `Bool`; missing type -> `Missing`. |
| 254 TypeDontScore | Real | resolved `ObjectType::dont_score` as `Bool`; missing type -> `Missing`. |

All other numeric ids return `Unsupported`.

## What snapshots are reachable now

| Generated snapshot / collector | Result with the real fixture |
| --- | --- |
| `collect_object_type` | **Present**, all 11 fields; verified real `RuleSet::from_ini` with positive and negative authored values. |
| `collect_art` | **Present**, all 7 fields, with a real `ArtRegistry::from_ini` bound through `RuleSet::install_art_data`; cameo/alt cameo and PCX/picture wrappers verified. |
| `collect_transport` | **Present**, all 6 fields for a real carrier entity: 2 cargo passengers of total Size 3 in a `Passengers=7` hold -> count 2, capacity 7, space left 4, slots 300/128. |
| `collect_house` | **Present** for a real registered house: `credits == 2500`. |
| `collect_techno` | **Not yet Present / falls back to `Unsupported`**. Fields 1-19 read correctly through the adapter (tested individually: hash, owner house ref, category 1, health 150, strength 300, health 50%, experience 100%, storage 0, transport 0, passengers 2, space left 4, capacity 7, size 10.5, armor index 4, facing 0x40, turret 0xC0, insignificance/dont-score true, cloak false). Field 20 `door_open` (reader 36) is Unsupported, so the generated `fill_techno` stops and returns `status = Unsupported` with the subject handle preserved. This cannot be fixed in the port without faking door state or editing generated fillers/generator; it needs a public Door state export from the engine (R24). |
| `collect_weapon`, `collect_projectile`, `collect_anim`, `collect_super_weapon`, `collect_map_cell`, `collect_config_section` | Not wired by this round: their source tables remain `deferred` (or only identity targets). `Adapter::read_slot` returns `Unsupported` for deferred fields; the port does not fake them. |

## Exact gaps and handoff to full host/C# wiring

1. **Only remaining blocker for a real `TechnoSnapshot`:** Oreo does not
   publicly export door state (`GameEntity::door_phase()` is `pub(crate)`, and
   `sim::door::DoorPhase` / door timer accessors are not public). With zero
   engine edits the port honestly returns `Unsupported` for reader 36; because
   `door_open` is a required `TechnoSnapshot` field, `collect_techno` falls
   back. Engine-side fix (separate R24 decision): export a read-only public
   accessor such as `pub fn door_open(&self) -> bool` or make `door_phase()`
   public, then map reader 36 to it; no generator change is needed.
2. **Doc/Reader wording differences recorded, not papered over:** id 28
   reports `Unsupported` without a turret (not `0`), and id 37 reports
   `Unsupported` on non-structures (not `false`). Both follow existing
   Reader/Host tests. If the readmodel contract intends 0/false instead, that
   is a contract decision for the generator/docs, not something this port
   should invent.
3. **Id 25 choice:** port follows Host `Get` 25 (cloaking or cloaked); the
   narrower legacy wasm Reader `Cloaked` treated only fully cloaked as true.
   Align callers on the readmodel doc ("cloaked or cloaking") if that matters.
4. **No host binding yet:** this crate is a Rust library only. Nothing calls
   `collect_*` from Oreo's `ext_native` Host `Get`, and the generated C#
   `IReadModelPort` still needs its integrated native bridge/host to forward
   `read_reader_property`, `read_type_field`, `read_art_presence`,
   `read_house_credits`, `read_constant`, `read_custom` to an `OreoPort`
   instance. Existing Host `Get` ids, the legacy SDK, ABI schema, lock/freeze
   artifacts and generator outputs were not changed. No exe/client was built.
5. **Other models** (weapon/projectile/anim/superweapon/config and richer
   fields) still need public engine exports; their source descriptors remain
   `deferred` and the port returns `Unsupported`.

## Files and evidence

* Port: [`src/lib.rs`](src/lib.rs); manifest: [`Cargo.toml`](Cargo.toml).
* Logs/artifacts: [`artifacts/round86/oreo-port-r25/`](../../artifacts/round86/oreo-port-r25/)
  (`cargo-check.log`, `cargo-test.log`, verification status files).
* Build target: `I:\vera\artifacts\oreo-port-r25-target` (generated, outside the repo).

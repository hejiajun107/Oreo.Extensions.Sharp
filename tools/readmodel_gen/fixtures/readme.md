# Generator fixtures (fixture-only, never shipped)

This directory is test input for `tools/readmodel_gen/test_readmodel_gen.py`.
It is a miniature ReadModel + Operation/EventModel tree with its own fixture
models (`FixtureTechnoSnapshot`, `FixtureTransportSnapshot`, `FixtureHeal`).
Nothing here is part of the production contract or the generated binding
assembly.

The tests copy this tree to a temporary directory, add exactly one fixture-only
read field or one fixture-only operation to the Rust model, run the real
generator, and assert that generated C#/Rust types, descriptors, fillers,
contract stubs, schema and coverage docs changed mechanically.

* `readmodel/src/` — fixture Rust contract crate modules (`ReadModel` plus
  `operation_model/`), parsed by the generator. Every read field declares one
  `@source` mapping and the shared status field is `computed(status)`.
* `provider/fixture_read_provider.rs` — handwritten fixture generic adapter
  port/registration stub. The test copy helper copies the production
  handwritten `extensions/readmodel/src/provider.rs` beside it as
  `generic_adapter.rs`, so the stub compiles against the real generic adapter
  shape.
* `provider/fixture_effect_handler.rs` — handwritten operation effect handler
  stub. The generator never reads or emits this file.

R25/G11 fixture proofs:

1. Add one read field using the existing `reader(29) narrow_u8` source family:
   only the model declaration changes and the tree is regenerated. Zero
   handwritten provider edits; generated C#/Rust descriptors, fillers, docs,
   schema and contract stubs update mechanically.
2. Add one adapter-derived gap field using `custom("fixture_gap") narrow_i32`:
   the fixture provider gains one small registered handler function only (the
   generic adapter registry already supports it); regeneration updates every
   generated layer. The custom id is the stable FNV-1a 32-bit hash of the name.

The provider stubs compile with `rustc --edition 2024 --crate-type lib`; the
effect handler stub loads the fixture contract through
`#[path = "../readmodel/src/lib.rs"]`.

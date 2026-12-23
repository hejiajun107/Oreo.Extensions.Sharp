# Generator fixtures (fixture-only, never shipped)

This directory is test input for `tools/readmodel_gen/test_readmodel_gen.py`.
It is a miniature ReadModel + Operation/EventModel tree with its own fixture
models (`FixtureTechnoSnapshot`, `FixtureTransportSnapshot`, `FixtureHeal`).
Nothing here is part of the production contract or the generated binding
assembly.

The tests copy this tree to a temporary directory, add exactly one fixture-only
read field or one fixture-only operation to the Rust model, update only the
matching handwritten provider/effect-handler stub under `provider/`, run the
real generator, and assert that the generated C# types, descriptors, contract
stubs, schema and coverage docs changed mechanically with no other edits.

* `readmodel/src/` - fixture Rust contract crate modules (`ReadModel` plus
  `operation_model/`), parsed by the generator.
* `provider/fixture_read_provider.rs` - handwritten ReadModel provider stub.
* `provider/fixture_effect_handler.rs` - handwritten operation effect handler
  stub. The generator never reads or emits this file.

Both provider stubs compile with `rustc --edition 2024 --crate-type lib` by
loading the fixture contract through `#[path = "../readmodel/src/lib.rs"]`.


use super::*;
use std::sync::atomic::{AtomicU64, Ordering};

fn fixture_root() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("fixtures").join("synthetic_oreo")
}

fn extract_at(oreo_root: &Path, commit: &str) -> Result<Value, String> {
    let oreo_abs = oreo_root.canonicalize().map_err(|e| format!("canonicalize {}: {e}", oreo_root.display()))?;
    let repo_abs = oreo_abs.parent().ok_or("no parent")?.to_path_buf();
    let oreo_name = oreo_abs.file_name().and_then(|s| s.to_str()).ok_or("no name")?.to_string();
    let mut ctx = Ctx { repo_abs, oreo_abs, oreo_name, inputs: BTreeMap::new() };
    extract_inventory(&mut ctx, commit, false)
}

fn extract_fixture() -> Value {
    extract_at(&fixture_root().join("Oreo"), "unversioned-fixture").expect("fixture extraction must succeed")
}

struct TempDir {
    path: PathBuf,
}

impl Drop for TempDir {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.path);
    }
}

fn copy_dir(src: &Path, dst: &Path) {
    std::fs::create_dir_all(dst).unwrap();
    for entry in std::fs::read_dir(src).unwrap() {
        let entry = entry.unwrap();
        let from = entry.path();
        let to = dst.join(entry.file_name());
        if from.is_dir() {
            copy_dir(&from, &to);
        } else {
            std::fs::copy(&from, &to).unwrap();
        }
    }
}

/// Copy the synthetic fixture to a unique temp directory so tests can mutate
/// it without touching the checked-in fixture or any tool source.
fn temp_fixture_copy(tag: &str) -> (TempDir, PathBuf) {
    static COUNTER: AtomicU64 = AtomicU64::new(0);
    let n = COUNTER.fetch_add(1, Ordering::SeqCst);
    let base = std::env::temp_dir().join(format!("readmodel_extract_test_{}_{}_{}", std::process::id(), tag, n));
    let _ = std::fs::remove_dir_all(&base);
    let dst = base.join("synthetic_oreo");
    copy_dir(&fixture_root(), &dst);
    (TempDir { path: base }, dst)
}

fn rows<'a>(inv: &'a Value, pointer: &str) -> &'a Vec<Value> {
    inv.pointer(pointer)
        .and_then(|v| v.as_array())
        .unwrap_or_else(|| panic!("missing array at {pointer}"))
}

fn row<'a>(inv: &'a Value, pointer: &str, key: &str, val: Value) -> &'a Value {
    rows(inv, pointer)
        .iter()
        .find(|r| r.get(key) == Some(&val))
        .unwrap_or_else(|| panic!("no row in {pointer} with {key}={val}"))
}

fn member<'a>(inv: &'a Value, id: &str) -> &'a Value {
    rows(inv, "/members")
        .iter()
        .find(|m| m["id"] == id)
        .unwrap_or_else(|| panic!("no member with id {id}"))
}

fn replace_once(path: &Path, from: &str, to: &str) {
    let src = std::fs::read_to_string(path).unwrap();
    assert!(src.contains(from), "expected to find {from:?} in {}", path.display());
    let new = src.replacen(from, to, 1);
    assert_ne!(src, new);
    std::fs::write(path, new).unwrap();
}

#[test]
fn sha256_known_vectors() {
    assert_eq!(sha256_hex(b""), "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855");
    assert_eq!(sha256_hex(b"abc"), "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
    assert_eq!(sha256_hex(b"hello world"), "b94d27b9934d3e08a52e52d7da7dabfac484efe37a5380ee9088f7ace2efcde9");
}

#[test]
fn fixture_extracts_registries_with_surfaces_and_real_counts() {
    let inv = extract_fixture();
    assert_eq!(inv["schema"], "oreo.readmodel.inventory.v1");
    assert_eq!(inv["version"], "1.0.0");
    assert_eq!(inv["source"]["oreo_commit"], "unversioned-fixture");
    assert_eq!(inv["scope"]["complete"], true);

    // Provenance: relative posix paths only, sorted, with real sha256 values.
    let inputs = rows(&inv, "/source/inputs");
    assert_eq!(inputs.len(), 17);
    let mut prev = "";
    for i in inputs {
        let p = i["path"].as_str().unwrap();
        assert!(p.starts_with("Oreo/") || p.starts_with("specs/"), "unexpected input path {p}");
        assert!(!p.contains('\\') && !p.contains(':') && !p.starts_with('/'), "non-relative path {p}");
        assert!(p > prev, "inputs not sorted: {prev} then {p}");
        prev = p;
        let h = i["sha256"].as_str().unwrap();
        assert_eq!(h.len(), 64);
        assert!(h.chars().all(|c| c.is_ascii_hexdigit()));
    }
    assert_eq!(inv["scope"]["roots"].as_array().unwrap().len(), 15);
    assert_eq!(inv["scope"]["companion_impl_files"], json!([]));

    // wasm-ext PROPERTIES with readable/modifiable flags.
    let rp = "/registries/reader_properties";
    assert_eq!(rows(&inv, rp).len(), 10);
    let shield = row(&inv, rp, "name", json!("Shield"));
    assert_eq!(shield["id"], 6);
    assert_eq!(shield["readable"], true);
    assert_eq!(shield["modifiable"], false);
    assert_eq!(shield["surface"], "wasm-ext");
    assert_eq!(shield["namespace"], "PROPERTIES");
    let armor_mult = row(&inv, rp, "name", json!("ArmorMultiplier"));
    assert_eq!((armor_mult["id"].as_i64(), armor_mult["readable"].as_bool(), armor_mult["modifiable"].as_bool()), (Some(4), Some(false), Some(true)));
    let outage = row(&inv, rp, "name", json!("PowerOutage"));
    assert_eq!((outage["id"].as_i64(), outage["modifiable"].as_bool()), (Some(5), Some(true)));
    assert_eq!(outage["origin"], "Oreo/wasm-ext/src/lib.rs:7");
    assert_eq!(row(&inv, rp, "name", json!("Sight"))["modifiable"], false);
    assert_eq!(inv["counts"]["registries"]["reader_properties"]["total"], 10);
    assert_eq!(inv["counts"]["registries"]["reader_properties"]["readable"], 8);
    assert_eq!(inv["counts"]["registries"]["reader_properties"]["modifiable"], 2);
    assert_eq!(inv["counts"]["registries"]["reader_properties"]["modifiable_range"], json!([4, 5]));
    assert_eq!(inv["counts"]["registries"]["reader_properties"]["readable_unresolved"], 0);

    // ABI OreoProperty rows carry host_get acceptance and the wasm name at the same id.
    let np = "/registries/native_properties";
    assert_eq!(rows(&inv, np).len(), 10);
    let owner = row(&inv, np, "id", json!(1));
    assert_eq!((owner["name"].as_str(), owner["host_get"].as_str(), owner["wasm_name"].as_str()), (Some("Owner"), Some("direct"), Some("Owner")));
    assert_eq!(row(&inv, np, "id", json!(8))["name"], "TypeNameHash");
    assert_eq!(row(&inv, np, "id", json!(8))["wasm_name"], "Moving");
    assert_eq!(row(&inv, np, "id", json!(8))["host_get"], "direct");
    assert_eq!(row(&inv, np, "id", json!(4))["host_get"], Value::Null);
    assert_eq!(row(&inv, np, "id", json!(9))["host_get"], Value::Null);
    assert_eq!(row(&inv, np, "id", json!(9))["name"], "PassengerSlotCount");
    assert_eq!(row(&inv, np, "id", json!(82))["host_get"], "money-special");
    assert_eq!(row(&inv, np, "id", json!(251))["host_get"], "direct");
    assert_eq!(row(&inv, np, "id", json!(300))["host_get"], "direct");
    assert_eq!(row(&inv, np, "id", json!(300))["surface"], "native-abi");
    assert_eq!(row(&inv, np, "id", json!(300))["namespace"], "OreoProperty");
    assert_eq!(inv["counts"]["registries"]["native_properties"]["abi_total"], 10);
    assert_eq!(inv["counts"]["registries"]["native_properties"]["host_get_accepted_abi"], 8);
    assert_eq!(inv["counts"]["registries"]["native_properties"]["host_get_null"], 2);

    // Native host_get accepted IDs (single arms, range, Reader-delegated, money special).
    let hg = "/registries/native_host_get";
    assert_eq!(rows(&inv, hg).len(), 10);
    let ids: Vec<i64> = rows(&inv, hg).iter().map(|r| r["id"].as_i64().unwrap()).collect();
    assert_eq!(ids, vec![0, 1, 2, 3, 6, 8, 82, 251, 300, 301]);
    assert_eq!(row(&inv, hg, "id", json!(0))["backing"], "direct");
    assert_eq!(row(&inv, hg, "id", json!(6))["backing"], "reader");
    assert_eq!(row(&inv, hg, "id", json!(6))["name"], "Shield");
    assert_eq!(row(&inv, hg, "id", json!(82))["backing"], "money-special");
    assert_eq!(row(&inv, hg, "id", json!(301))["backing"], "direct");
    assert_eq!(row(&inv, hg, "id", json!(301))["name"], Value::Null);
    assert_eq!(row(&inv, hg, "id", json!(301))["abi_name"], Value::Null);
    assert_eq!(row(&inv, hg, "id", json!(301))["wasm_name"], Value::Null);
    assert_eq!(inv["counts"]["registries"]["native_host_get"], json!({
        "accepted": 10, "direct": 8, "reader": 1, "money_special": 1, "abi_named": 8, "host_only": 2
    }));

    // wasm actions: stock slots (named + unnamed) and atomic table.
    let actions = rows(&inv, "/registries/actions");
    assert_eq!(actions.len(), 6);
    // Stock id 0 is an unnamed slot (None): only the count records it, never a fabricated name.
    assert!(rows(&inv, "/registries/actions").iter().all(|r| r["id"] != 0));
    let stock1 = row(&inv, "/registries/actions", "id", json!(1));
    assert_eq!(stock1["name"], "DeclareWinner");
    assert_eq!(stock1["set"], "stock");
    assert_eq!(stock1["namespace"], "STOCK_ACTIONS");
    assert_eq!(row(&inv, "/registries/actions", "id", json!(2))["name"], "BeginProduction");
    let atomic = row(&inv, "/registries/actions", "id", json!(1002));
    assert_eq!((atomic["name"].as_str(), atomic["set"].as_str(), atomic["namespace"].as_str()), (Some("Convert"), Some("atomic"), Some("ATOMIC_ACTIONS")));
    assert_eq!(row(&inv, "/registries/actions", "id", json!(1003))["name"], "ShieldBash");
    assert_eq!(inv["counts"]["registries"]["actions"], json!({
        "stock_slots": 3, "stock_named": 2, "stock_unnamed": 1, "stock_unnamed_ids": [0], "atomic": 4, "wasm_total": 6
    }));

    // ext_modules execution allowlist: resolved const identifiers + cross-file trigger const.
    let ea = rows(&inv, "/registries/exec_allowlist");
    assert_eq!(ea.len(), 4);
    assert_eq!(ea.iter().map(|r| r["id"].as_i64().unwrap()).collect::<Vec<_>>(), vec![1000, 1001, 1002, 1024]);
    assert_eq!(row(&inv, "/registries/exec_allowlist", "id", json!(1000))["name"], "FireWeapon");
    assert_eq!(row(&inv, "/registries/exec_allowlist", "id", json!(1024))["name"], Value::Null);
    assert_eq!(row(&inv, "/registries/exec_allowlist", "id", json!(1024))["namespace"], "ext_modules::actions::ATOMIC");

    // ABI OreoAction vs ReadModel operations/hooks.
    assert_eq!(rows(&inv, "/registries/native_actions").len(), 3);
    assert_eq!(row(&inv, "/registries/native_actions", "id", json!(1002))["name"], "Log");
    assert_eq!(row(&inv, "/registries/native_actions", "id", json!(1003))["name"], "Convert");
    assert_eq!(rows(&inv, "/registries/events").len(), 3);
    assert_eq!(row(&inv, "/registries/events", "id", json!(6)), &json!({
        "abi_name": "HookTechnoUpdate", "id": 6, "name": "TechnoUpdate", "namespace": "OreoAbi",
        "origin": "specs/abi/native-abi.v1.json#constants.OreoAbi", "set": "abi-hook", "surface": "native-abi"
    }));
    assert!(rows(&inv, "/registries/events").iter().all(|e| e["name"] != "CallHasResult" && e["name"] != "CallDecision"));
    assert_eq!(rows(&inv, "/registries/readmodel_hooks").len(), 2);
    assert_eq!(row(&inv, "/registries/readmodel_hooks", "id", json!(6))["category"], "Techno");
    assert_eq!(rows(&inv, "/registries/readmodel_operations").len(), 5);
    assert_eq!(inv["counts"]["registries"]["readmodel_operations"]["by_class"], json!({
        "LocalDeferredAction": 3, "ReplicatedPlayerCommand": 1, "ReadQuery": 1
    }));

    // Conflicts: never merged by numeric ID; every known clash is listed.
    assert_eq!(inv["counts"]["conflicts"]["total"], 14);
    let conflicts = rows(&inv, "/conflicts");
    let kinds: BTreeMap<&str, u64> = conflicts.iter().fold(BTreeMap::new(), |mut acc, c| {
        *acc.entry(c["kind"].as_str().unwrap()).or_insert(0) += 1;
        acc
    });
    assert_eq!(kinds.get("property-id-collision"), Some(&2));
    assert_eq!(kinds.get("abi-property-not-native-readable"), Some(&2));
    assert_eq!(kinds.get("native-only-property-id"), Some(&3));
    assert_eq!(kinds.get("native-only-property-range"), Some(&1));
    assert_eq!(kinds.get("action-id-name-mismatch"), Some(&2));
    assert_eq!(kinds.get("action-name-id-mismatch"), Some(&2));
    assert_eq!(kinds.get("abi-action-not-exec-allowed"), Some(&1));
    assert_eq!(kinds.get("abi-hook-not-in-readmodel"), Some(&1));
    let p26 = conflicts.iter().find(|c| c["kind"] == "property-id-collision" && c["id"] == 8).unwrap();
    assert_eq!(p26["names"], json!({"native-abi": "TypeNameHash", "wasm-ext": "Moving"}));
    let a1002 = conflicts.iter().find(|c| c["kind"] == "action-id-name-mismatch" && c["id"] == 1002).unwrap();
    assert_eq!(a1002["names"], json!({
        "native-abi": "Log", "wasm-ext:atomic": "Convert", "ext-modules-exec": "Convert", "readmodel": "ConvertTo"
    }));
    let log_name = conflicts.iter().find(|c| c["kind"] == "action-name-id-mismatch" && c["name"] == "Log").unwrap();
    assert_eq!(log_name["ids"], json!({"wasm-ext:atomic": 1001, "native-abi": 1002, "readmodel": 1001}));
    // Replicated command id 1 is a separate namespace and is not compared to stock action id 1.
    assert!(!conflicts.iter().any(|c| c["kind"] == "action-id-name-mismatch" && c["id"] == 1));
    let hooks = conflicts.iter().find(|c| c["kind"] == "abi-hook-not-in-readmodel").unwrap();
    assert_eq!(hooks["ids"], json!([3]));
    // Sorted deterministically.
    let keys: Vec<(String, i64, String)> = conflicts.iter().map(|c| (c["kind"].as_str().unwrap().to_string(), c["id"].as_i64().unwrap_or(-1), c["name"].as_str().unwrap_or("").to_string())).collect();
    let mut sorted = keys.clone();
    sorted.sort();
    assert_eq!(keys, sorted);
}

#[test]
fn fixture_ast_public_surface_and_eligibility_are_honest() {
    let inv = extract_fixture();
    let ac = &inv["counts"]["ast"];
    assert_eq!(ac["roots"], 15);
    assert_eq!(ac["files_parsed"], 15);
    assert_eq!(ac["scanned_files"], 15);
    assert_eq!(ac["types"]["total"], 14);
    assert_eq!(ac["types"]["by_kind"], json!({"enum": 2, "struct": 12}));

    let type_names: Vec<&str> = rows(&inv, "/types").iter().map(|t| t["name"].as_str().unwrap()).collect();
    assert_eq!(type_names.len(), 14);
    for expected in ["ArtEntry", "ArtRegistry", "CompanionHelper", "GameEntity", "Health", "ObjectCategory", "ObjectType", "Reader", "ResolvedObjectArt", "RuleSet", "ScoreTheme", "UnselectedHelper", "WarheadType", "WeaponType"] {
        assert!(type_names.contains(&expected), "missing public type {expected}");
    }
    // Full scope: every public type in every Rust file is a fact, including
    // types that the old first slice skipped as "unselected" companions.
    assert!(type_names.contains(&"CompanionHelper"));
    assert!(type_names.contains(&"UnselectedHelper"));
    assert!(type_names.contains(&"Reader"));
    // Types are sorted by id and expose relative file + 1-based line / 0-based column span.
    let ids: Vec<&str> = rows(&inv, "/types").iter().map(|t| t["id"].as_str().unwrap()).collect();
    let mut sorted_ids = ids.clone();
    sorted_ids.sort();
    assert_eq!(ids, sorted_ids);
    let object_type = row(&inv, "/types", "name", json!("ObjectType"));
    assert_eq!(object_type["id"], "vera20k_core::rules::object_type::ObjectType");
    assert_eq!(object_type["kind"], "struct");
    assert_eq!(object_type["visibility"], "public");
    assert_eq!(object_type["file"], "Oreo/src/rules/object_type.rs");
    assert_eq!(object_type["span"], json!([11, 11]));
    // Inner `//!` module docs are not attached to the type; only `#[doc = ..]` attributes are extracted.
    assert_eq!(object_type["doc"], "");
    let resolved = row(&inv, "/types", "name", json!("ResolvedObjectArt"));
    assert_eq!(resolved["generics"], "<'a>");
    assert_eq!(resolved["id"], "vera20k_core::rules::art_data::ResolvedObjectArt");
    let health_type = row(&inv, "/types", "name", json!("Health"));
    assert_eq!(health_type["id"], "vera20k_core::sim::combat::object_health::Health");

    // Totals.
    assert_eq!(ac["members"]["total"], 51);
    assert_eq!(ac["members"]["auto"], 35);
    assert_eq!(ac["members"]["deferred"], 16);
    assert_eq!(ac["members"]["by_kind"], json!({"field": 16, "getter": 18, "method": 12, "variant": 5}));
    assert_eq!(ac["members"]["by_eligibility"], json!({"auto": 35, "deferred": 16}));
    assert_eq!(ac["types"]["non_test_cfg"], 0);

    // Exclusions are counted, not emitted as facts.
    let ex = &ac["exclusions"];
    assert_eq!(ex["private_fields"], 5);
    assert_eq!(ex["restricted_fields"], 1);
    assert_eq!(ex["cfg_test_fields"], 0);
    assert_eq!(ex["cfg_test_variants"], 0);
    assert_eq!(ex["private_methods"], 1);
    assert_eq!(ex["restricted_methods"], 1);
    assert_eq!(ex["cfg_test_methods"], 3);
    assert_eq!(ex["trait_impls"], 1);
    assert_eq!(ex["trait_impl_methods"], 1);
    assert_eq!(ex["private_types"], 0);
    assert_eq!(ex["restricted_types"], 0);
    assert_eq!(ex["cfg_test_types"], 0);
    for hidden in ["secret", "hidden", "crate_only", "private_helper", "test_only", "test_impl_only", "fmt"] {
        assert!(rows(&inv, "/members").iter().all(|m| m["name"] != hidden), "excluded member leaked: {hidden}");
    }
    assert_eq!(ex["inherent_impls_non_public"], 0);
    assert_eq!(ex["inherent_impls_unresolved"], 0);
    assert_eq!(ex["trait_impls_non_public"], 0);
    assert_eq!(ex["trait_impls_unresolved"], 0);
    assert_eq!(ex["function_local_types"], 0);
    assert_eq!(ex["traits_skipped"], 0);
    // Newly in-scope public types contribute their public fields as facts.
    let companion_helper = member(&inv, "vera20k_core::sim::game_entity::companion::CompanionHelper#not_in_scope");
    assert_eq!((companion_helper["kind"].as_str(), companion_helper["eligibility"].as_str()), (Some("field"), Some("auto")));
    let unselected_helper = member(&inv, "vera20k_core::rules::game_entity::UnselectedHelper#value");
    assert_eq!((unselected_helper["kind"].as_str(), unselected_helper["returns"]["name"].as_str()), (Some("field"), Some("i32")));
    // `Reader` has only a private tuple field, so it is emitted as a type with
    // no members and the field is counted as a private exclusion.
    assert!(rows(&inv, "/members").iter().all(|m| m["owner"] != "vera20k_core::sim::ext_modules::Reader"));

    let ot = "vera20k_core::rules::object_type::ObjectType";
    // Public fields are auto-eligible facts.
    // Field + getter share the name `strength`, so both ids are disambiguated as
    // `owner#kind:name` (unique names keep plain `owner#name`).
    let strength = member(&inv, &format!("{ot}#field:strength"));
    assert_eq!(strength["kind"], "field");
    assert_eq!(strength["eligibility"], "auto");
    assert_eq!(strength["returns"], json!({"kind": "primitive", "name": "i32", "display": "i32"}));
    assert_eq!(strength["doc"], "Hit points.");
    let strength_getter = member(&inv, &format!("{ot}#getter:strength"));
    assert_eq!(strength_getter["returns"], json!({"kind": "primitive", "name": "i32", "display": "i32"}));
    assert_eq!(strength_getter["kind"], "getter");
    // Ordinary &self getters.
    let is_armored = member(&inv, &format!("{ot}#is_armored"));
    assert_eq!((is_armored["kind"].as_str(), is_armored["receiver"].as_str(), is_armored["eligibility"].as_str()), (Some("getter"), Some("&self"), Some("auto")));
    assert_eq!(is_armored["returns"], json!({"kind": "primitive", "name": "bool", "display": "bool"}));
    assert_eq!(is_armored["mutating"], false);
    assert_eq!(is_armored["reason"], Value::Null);
    // &mut self is emitted as deferred/mutating, never auto.
    let set_strength = member(&inv, &format!("{ot}#set_strength"));
    assert_eq!((set_strength["kind"].as_str(), set_strength["receiver"].as_str()), (Some("method"), Some("&mut self")));
    assert_eq!((set_strength["mutating"].as_bool(), set_strength["eligibility"].as_str(), set_strength["reason"].as_str()), (Some(true), Some("deferred"), Some("mutating-receiver")));
    assert_eq!(set_strength["params"], json!([{"name": "value", "type": "i32", "type_kind": "primitive"}]));
    assert_eq!(set_strength["returns"], json!({"kind": "unit", "name": "()", "display": "()"}));
    // Associated fn (no receiver) is deferred.
    let from_strength = member(&inv, &format!("{ot}#from_strength"));
    assert_eq!((from_strength["kind"].as_str(), from_strength["receiver"].as_str(), from_strength["reason"].as_str()), (Some("method"), Some("none"), Some("associated-function")));
    assert_eq!(from_strength["returns"], json!({"kind": "named", "name": "Self", "display": "Self"}));
    // unsafe &self getter is deferred/unsafe.
    let raw_read = member(&inv, &format!("{ot}#raw_read"));
    assert_eq!((raw_read["kind"].as_str(), raw_read["unsafe"].as_bool(), raw_read["eligibility"].as_str(), raw_read["reason"].as_str()), (Some("getter"), Some(true), Some("deferred"), Some("unsafe")));
    // Non-test cfg attribute is recorded and deferred.
    let extended = member(&inv, &format!("{ot}#extended"));
    assert_eq!((extended["cfg"].as_str(), extended["eligibility"].as_str(), extended["reason"].as_str()), (Some("feature = \"extended\""), Some("deferred"), Some("cfg-conditional")));

    // By-value `self` getter (Health::current) is a read-only eligible getter.
    let current = member(&inv, "vera20k_core::sim::combat::object_health::Health#current");
    assert_eq!((current["kind"].as_str(), current["receiver"].as_str(), current["eligibility"].as_str(), current["const"].as_bool()), (Some("getter"), Some("self"), Some("auto"), Some(true)));
    assert_eq!(current["returns"], json!({"kind": "primitive", "name": "i32", "display": "i32"}));
    let hset = member(&inv, "vera20k_core::sim::combat::object_health::Health#set");
    assert_eq!((hset["kind"].as_str(), hset["reason"].as_str()), (Some("method"), Some("mutating-receiver")));
    let hnew = member(&inv, "vera20k_core::sim::combat::object_health::Health#new");
    assert_eq!((hnew["kind"].as_str(), hnew["reason"].as_str(), hnew["const"].as_bool()), (Some("method"), Some("associated-function"), Some(true)));

    // Companion module's GameEntity impl methods are attached to GameEntity;
    // its own public CompanionHelper type is now also an in-scope fact.
    let cg = member(&inv, "vera20k_core::sim::game_entity::GameEntity#companion_getter");
    assert_eq!((cg["file"].as_str(), cg["kind"].as_str(), cg["eligibility"].as_str()), (Some("Oreo/src/sim/game_entity/companion.rs"), Some("getter"), Some("auto")));
    let cm = member(&inv, "vera20k_core::sim::game_entity::GameEntity#companion_mut");
    assert_eq!((cm["kind"].as_str(), cm["mutating"].as_bool(), cm["reason"].as_str()), (Some("method"), Some(true), Some("mutating-receiver")));

    // Richer return/param shapes.
    let resolve = member(&inv, "vera20k_core::rules::art_data::ArtRegistry#resolve");
    assert_eq!(resolve["returns"], json!({"kind": "named", "name": "Option", "display": "Option<&ArtEntry>"}));
    assert_eq!(resolve["params"], json!([{"name": "name", "type": "&str", "type_kind": "reference"}]));
    let clear = member(&inv, "vera20k_core::rules::art_data::ArtRegistry#clear");
    assert_eq!((clear["kind"].as_str(), clear["mutating"].as_bool(), clear["reason"].as_str()), (Some("method"), Some(true), Some("mutating-receiver")));
    assert_eq!(member(&inv, "vera20k_core::rules::ruleset::RuleSet#empty")["params"], json!([]));
    let variant = member(&inv, "vera20k_core::rules::ruleset::ScoreTheme#Custom");
    assert_eq!((variant["kind"].as_str(), variant["eligibility"].as_str(), variant["receiver"].as_str()), (Some("variant"), Some("auto"), Some("none")));

    // Per-type tallies match the emitted members.
    let pt = &ac["per_type"];
    // per_type is keyed by full type id in the full-scope inventory.
    assert_eq!(pt.as_object().unwrap().len(), 14);
    assert_eq!(pt["vera20k_core::rules::object_type::ObjectType"], json!({"auto": 8, "deferred": 4, "eligible_getters": 5, "fields": 3, "variants": 0, "getters": 7, "methods": 2, "unsafe": 1, "mutating": 1, "assoc_fns": 1, "cfg_conditional": 1}));
    assert_eq!(pt["vera20k_core::sim::game_entity::GameEntity"]["fields"], 2);
    assert_eq!(pt["vera20k_core::sim::game_entity::GameEntity"]["eligible_getters"], 3);
    assert_eq!(pt["vera20k_core::sim::game_entity::GameEntity"]["auto"], 5);
    assert_eq!(pt["vera20k_core::sim::game_entity::GameEntity"]["deferred"], 3);
    assert_eq!(pt["vera20k_core::sim::game_entity::GameEntity"]["methods"], 3);
    assert_eq!(pt["vera20k_core::sim::combat::object_health::Health"], json!({"auto": 1, "deferred": 2, "eligible_getters": 1, "fields": 0, "variants": 0, "getters": 1, "methods": 2, "unsafe": 0, "mutating": 1, "assoc_fns": 1, "cfg_conditional": 0}));
    assert_eq!(pt["vera20k_core::sim::game_entity::companion::CompanionHelper"], json!({"auto": 1, "deferred": 0, "eligible_getters": 0, "fields": 1, "variants": 0, "getters": 0, "methods": 0, "unsafe": 0, "mutating": 0, "assoc_fns": 0, "cfg_conditional": 0}));
    assert_eq!(pt["vera20k_core::sim::ext_modules::Reader"], json!({"auto": 0, "deferred": 0, "eligible_getters": 0, "fields": 0, "variants": 0, "getters": 0, "methods": 0, "unsafe": 0, "mutating": 0, "assoc_fns": 0, "cfg_conditional": 0}));

    // Members sorted by (owner, name, file, line, column, kind) and ids unique.
    let mut seen = BTreeSet::new();
    for m in rows(&inv, "/members") {
        let id = m["id"].as_str().unwrap();
        assert!(seen.insert(id.to_string()), "duplicate member id {id}");
        assert!(m["file"].as_str().unwrap().starts_with("Oreo/src/"));
    }
}

#[test]
fn rerun_reflects_added_reader_property_action_and_public_getter() {
    let (_guard, fixture) = temp_fixture_copy("additive");
    let oreo = fixture.join("Oreo");
    let before = extract_at(&oreo, "unversioned-fixture").unwrap();
    assert_eq!(before["counts"]["registries"]["reader_properties"]["total"], 10);
    assert_eq!(before["counts"]["registries"]["actions"]["atomic"], 4);
    assert_eq!(before["counts"]["ast"]["members"]["total"], 51);
    assert!(rows(&before, "/members").iter().all(|m| m["name"] != "shield_regen"));

    // Mutate only the synthetic fixture copy, never the tool/generator source:
    //   1. register a new Reader property in wasm PROPERTIES,
    //   2. allow-list it in READABLE,
    //   3. append a new wasm atomic action,
    //   4. add a public getter to ObjectType.
    replace_once(
        &oreo.join("wasm-ext/src/lib.rs"),
        "\"Sight\",\n];",
        "\"Sight\",\n    \"ShieldRegen\",\n];",
    );
    replace_once(
        &oreo.join("src/sim/ext_modules.rs"),
        "\"Sight\",\n];",
        "\"Sight\",\n    \"ShieldRegen\",\n];",
    );
    replace_once(
        &oreo.join("wasm-ext/src/action_kinds.rs"),
        "\"ShieldBash\",\n];",
        "\"ShieldBash\", \"ShieldRegen\",\n];",
    );
    replace_once(
        &oreo.join("src/rules/object_type.rs"),
        "    pub fn is_armored(&self) -> bool {\n        true\n    }\n",
        "    pub fn is_armored(&self) -> bool {\n        true\n    }\n\n    /// Regenerates the shield every frame.\n    pub fn shield_regen(&self) -> i32 {\n        0\n    }\n",
    );

    let after = extract_at(&oreo, "unversioned-fixture").unwrap();

    // Reader property: appended at the next positional ID and picked up as readable.
    let rp = "/registries/reader_properties";
    assert_eq!(rows(&after, rp).len(), 11);
    let nr = row(&after, rp, "name", json!("ShieldRegen"));
    assert_eq!((nr["id"].as_i64(), nr["readable"].as_bool(), nr["modifiable"].as_bool()), (Some(10), Some(true), Some(false)));
    assert_eq!(nr["surface"], "wasm-ext");
    assert_eq!(after["counts"]["registries"]["reader_properties"]["total"], 11);
    assert_eq!(after["counts"]["registries"]["reader_properties"]["readable"], 9);
    assert_eq!(after["counts"]["registries"]["reader_properties"]["modifiable"], 2);

    // Action: appended atomic name at FIRST_ATOMIC_ACTION + index.
    let aa = "/registries/actions";
    assert_eq!(rows(&after, aa).len(), 7);
    let na = row(&after, aa, "name", json!("ShieldRegen"));
    assert_eq!((na["id"].as_i64(), na["set"].as_str(), na["surface"].as_str()), (Some(1004), Some("atomic"), Some("wasm-ext")));
    assert_eq!(after["counts"]["registries"]["actions"]["atomic"], 5);
    assert_eq!(after["counts"]["registries"]["actions"]["stock_named"], 2);

    // Public getter: new auto-eligible member with typed return, tallied per type.
    let gm = member(&after, "vera20k_core::rules::object_type::ObjectType#shield_regen");
    assert_eq!((gm["kind"].as_str(), gm["receiver"].as_str(), gm["eligibility"].as_str(), gm["reason"].as_str()), (Some("getter"), Some("&self"), Some("auto"), None));
    assert_eq!(gm["returns"], json!({"kind": "primitive", "name": "i32", "display": "i32"}));
    assert_eq!(gm["doc"], "Regenerates the shield every frame.");
    assert_eq!(gm["file"], "Oreo/src/rules/object_type.rs");
    assert_eq!(after["counts"]["ast"]["members"]["total"], 52);
    assert_eq!(after["counts"]["ast"]["members"]["auto"], 36);
    assert_eq!(after["counts"]["ast"]["members"]["deferred"], 16);
    assert_eq!(after["counts"]["ast"]["members"]["by_kind"]["getter"], 19);
    assert_eq!(after["counts"]["ast"]["per_type"]["vera20k_core::rules::object_type::ObjectType"]["eligible_getters"], 6);
    assert_eq!(after["counts"]["ast"]["per_type"]["vera20k_core::rules::object_type::ObjectType"]["getters"], 8);
    assert_eq!(after["counts"]["ast"]["per_type"]["vera20k_core::rules::object_type::ObjectType"]["auto"], 9);
    assert_eq!(after["counts"]["ast"]["per_type"]["vera20k_core::rules::object_type::ObjectType"]["deferred"], 4);

    // Inputs are re-hashed: sha256 of the four edited fixture files changed.
    let hash_of = |inv: &Value, path: &str| -> String {
        rows(inv, "/source/inputs").iter().find(|i| i["path"] == path).unwrap()["sha256"].as_str().unwrap().to_string()
    };
    for edited in ["Oreo/wasm-ext/src/lib.rs", "Oreo/src/sim/ext_modules.rs", "Oreo/wasm-ext/src/action_kinds.rs", "Oreo/src/rules/object_type.rs"] {
        assert_ne!(hash_of(&before, edited), hash_of(&after, edited), "{edited} hash not updated");
    }
    assert_eq!(hash_of(&after, "Oreo/wasm-ext/src/lib.rs"), sha256_hex(std::fs::read(fixture.join("Oreo/wasm-ext/src/lib.rs")).unwrap().as_slice()));
    assert_eq!(hash_of(&before, "Oreo/wasm-ext/src/lib.rs"), sha256_hex(std::fs::read(fixture_root().join("Oreo/wasm-ext/src/lib.rs")).unwrap().as_slice()));

    // The checked-in fixture itself is untouched: its extraction is unchanged.
    let original_again = extract_fixture();
    assert_eq!(canonical_json(&before).unwrap(), canonical_json(&original_again).unwrap());
}

#[test]
fn check_and_rerun_detect_staleness_after_fixture_change() {
    let (_guard, fixture) = temp_fixture_copy("check");
    let base = fixture.parent().unwrap();
    let out = base.join("out/inventory.v1.json");
    let args = |check: bool| Args {
        oreo_root: fixture.join("Oreo").to_string_lossy().to_string(),
        out: out.to_string_lossy().to_string(),
        check,
        no_gates: true,
        repo_root: None,
    };

    // --check before generation fails loudly (missing file).
    assert!(run(&args(true)).is_err());

    // Plain run writes, --check accepts canonical JSON.
    assert_eq!(run(&args(false)).unwrap(), 0);
    assert_eq!(run(&args(true)).unwrap(), 0);
    let baseline = std::fs::read_to_string(&out).unwrap();
    assert!(baseline.ends_with('\n'));
    assert!(baseline.starts_with("{\n  \"conflicts\":")); // keys sorted alphabetically by canonical serializer

    // Reformatting the file (non-canonical whitespace) is still equal canonical JSON.
    let parsed: Value = serde_json::from_str(&baseline).unwrap();
    std::fs::write(&out, serde_json::to_string(&parsed).unwrap()).unwrap();
    assert_eq!(run(&args(true)).unwrap(), 0, "--check must compare canonical JSON, not bytes");

    // Mutate the fixture: --check reports stale (exit 1), plain rerun refreshes.
    replace_once(
        &fixture.join("Oreo/wasm-ext/src/lib.rs"),
        "\"Sight\",\n];",
        "\"Sight\",\n    \"ShieldRegen\",\n];",
    );
    assert_eq!(run(&args(true)).unwrap(), 1, "--check must fail on stale inventory");
    assert_ne!(std::fs::read_to_string(&out).unwrap(), baseline);
    assert_eq!(run(&args(false)).unwrap(), 0);
    assert_eq!(run(&args(true)).unwrap(), 0);
    let refreshed: Value = serde_json::from_str(&std::fs::read_to_string(&out).unwrap()).unwrap();
    assert!(refreshed.pointer("/registries/reader_properties/10/name").is_some());
    assert_eq!(row(&refreshed, "/registries/reader_properties", "name", json!("ShieldRegen"))["id"], 10);
}

#[test]
fn parse_error_fails_closed_and_writes_nothing() {
    let (_guard, fixture) = temp_fixture_copy("broken");
    let base = fixture.parent().unwrap();
    let out = base.join("out/inventory.v1.json");
    let oreo_broken = fixture.join("Oreo/src/rules/object_type.rs");
    let src = std::fs::read_to_string(&oreo_broken).unwrap();
    std::fs::write(&oreo_broken, format!("{src}\npub fn broken( {{\n")).unwrap();

    let err = extract_at(&fixture.join("Oreo"), "unversioned-fixture").expect_err("parse error must fail closed");
    assert!(err.contains("parse error"), "unexpected error: {err}");
    assert!(err.contains("Oreo/src/rules/object_type.rs"), "error should name the offending source: {err}");

    let args = Args {
        oreo_root: fixture.join("Oreo").to_string_lossy().to_string(),
        out: out.to_string_lossy().to_string(),
        check: false,
        no_gates: true,
        repo_root: None,
    };
    let err = run(&args).expect_err("CLI run must fail on parse error");
    assert!(err.contains("parse error"), "unexpected error: {err}");
    assert!(!out.exists(), "no inventory may be written when a selected root fails to parse");

    // A broken JSON registry spec also fails closed.
    let (_guard2, fixture2) = temp_fixture_copy("broken_spec");
    let abi = fixture2.join("specs/abi/native-abi.v1.json");
    std::fs::write(&abi, "{ not json").unwrap();
    let err = extract_at(&fixture2.join("Oreo"), "unversioned-fixture").expect_err("bad ABI JSON must fail closed");
    assert!(err.contains("native-abi.v1.json"), "unexpected error: {err}");
}

#[test]
fn checked_in_real_inventory_matches_current_sources_and_gates() {
    let manifest = Path::new(env!("CARGO_MANIFEST_DIR"));
    let repo = manifest.parent().unwrap().parent().unwrap().canonicalize().unwrap();
    let oreo = repo.join("Oreo");
    if !oreo.join("src/rules/object_type.rs").is_file() {
        eprintln!("skipping real-inventory test: nested Oreo checkout not present at {}", oreo.display());
        return;
    }
    let built = extract_at(&oreo, &git_commit_if_repo_root(&oreo)).expect("real extraction must succeed");
    // Fixture path uses gates=false above; run the real golden gates explicitly.
    enforce_real_gates(&built).expect("real golden gates must pass for the pinned Oreo checkout");
    let checked_in = std::fs::read_to_string(repo.join("specs/readmodel/inventory.full.v1.json")).expect("checked-in full inventory must exist");
    let existing: Value = serde_json::from_str(&checked_in).unwrap();
    assert_eq!(
        canonical_json(&existing).unwrap(),
        canonical_json(&built).unwrap(),
        "specs/readmodel/inventory.full.v1.json is stale; rerun the extractor"
    );
    assert_eq!(built["source"]["oreo_commit"], "a6b43674b6ae65c29f132850721a258b9ef38933");
    assert_eq!(built["counts"]["registries"]["reader_properties"]["total"], 251);
    assert_eq!(built["counts"]["registries"]["native_host_get"]["accepted"], 161);
    assert_eq!(built["scope"]["complete"], true);
    assert_eq!(built["scope"]["roots"].as_array().unwrap().len(), 3280);
    assert_eq!(built["source"]["inputs"].as_array().unwrap().len(), 3282);
    assert_eq!(built["counts"]["ast"]["types"]["total"], 2424);
    assert_eq!(built["counts"]["ast"]["members"]["total"], 17255);
    assert_eq!(built["counts"]["ast"]["coverage"]["rust_files_live"], 2049);
    assert_eq!(built["counts"]["ast"]["coverage"]["rust_files_cfg_test_only"], 1231);
    assert_eq!(built["counts"]["conflicts"]["total"], 23);
}

#[test]
fn fixture_full_scope_covers_every_rust_file_and_propagates_cfg_test_modules() {
    let inv = extract_fixture();
    let ac = &inv["counts"]["ast"];
    assert_eq!(inv["scope"]["complete"], true);
    assert_eq!(ac["members"]["by_reason"], json!({
        "associated-function": 6, "cfg-conditional": 3, "mutating-receiver": 6, "none": 35, "unsafe": 1
    }));
    assert_eq!(ac["other_public_items"], json!({"constants": 11, "functions": 2, "statics": 0, "trait_items": 0, "traits": 0}));

    // Every Rust file in the fixture is a semantic root, hashed as an input,
    // listed in scope.roots (sorted) and counted exactly once.
    let expected_roots = vec![
        "Oreo/src/rules/art_data.rs",
        "Oreo/src/rules/game_entity.rs",
        "Oreo/src/rules/object_type.rs",
        "Oreo/src/rules/ruleset.rs",
        "Oreo/src/rules/warhead_type.rs",
        "Oreo/src/rules/weapon_type.rs",
        "Oreo/src/sim/combat/object_health.rs",
        "Oreo/src/sim/ext_modules.rs",
        "Oreo/src/sim/ext_modules/actions.rs",
        "Oreo/src/sim/ext_native.rs",
        "Oreo/src/sim/game_entity.rs",
        "Oreo/src/sim/game_entity/companion.rs",
        "Oreo/wasm-ext/src/action_kinds.rs",
        "Oreo/wasm-ext/src/lib.rs",
        "Oreo/wasm-ext/src/triggers.rs",
    ];
    let roots: Vec<&str> = inv["scope"]["roots"].as_array().unwrap().iter().map(|v| v.as_str().unwrap()).collect();
    assert_eq!(roots, expected_roots);
    let input_paths: Vec<&str> = rows(&inv, "/source/inputs").iter().map(|i| i["path"].as_str().unwrap()).collect();
    for r in &expected_roots {
        assert!(input_paths.contains(r), "Rust root not hashed as input: {r}");
    }
    assert!(input_paths.contains(&"specs/abi/native-abi.v1.json"));
    assert!(input_paths.contains(&"specs/readmodel/operation-model.v1.json"));
    assert_eq!(ac["coverage"]["rust_files_total"], 15);
    assert_eq!(ac["coverage"]["rust_files_live"], 15);
    assert_eq!(ac["coverage"]["rust_files_cfg_test_only"], 0);
    // The synthetic fixture has no crate roots declaring its modules, so its
    // files are standalone live roots with file-derived module paths.
    assert_eq!(ac["coverage"]["files_by_crate"], json!({"vera20k_core": 12, "vera20k_wasm_ext": 3}));
    assert_eq!(ac["coverage"]["orphan_live_files"].as_array().unwrap().len(), 14);
    for m in rows(&inv, "/members") {
        let f = m["file"].as_str().unwrap();
        assert!(f.starts_with("Oreo/src/") || f.starts_with("Oreo/wasm-ext/src/"), "member outside full scope: {f}");
    }

    // A cfg(test)-gated module file is parsed, hashed, counted and excluded
    // from facts: its public type never becomes a type or member fact.
    let (_guard, fixture) = temp_fixture_copy("fullscope_cfg_test");
    let oreo = fixture.join("Oreo");
    replace_once(
        &oreo.join("src/rules/object_type.rs"),
        "#[cfg(test)]\nimpl ObjectType {",
        "#[cfg(test)]\nmod scope_tests;\n\n#[cfg(test)]\nimpl ObjectType {",
    );
    std::fs::create_dir_all(oreo.join("src/rules/object_type")).unwrap();
    std::fs::write(
        oreo.join("src/rules/object_type/scope_tests.rs"),
        "pub struct ScopeTestOnly { pub value: i32 }\nimpl ScopeTestOnly { pub fn get(&self) -> i32 { self.value } }\n",
    )
    .unwrap();
    let after = extract_at(&oreo, "unversioned-fixture").unwrap();
    let a = &after["counts"]["ast"];
    assert_eq!(after["scope"]["complete"], true);
    assert_eq!(a["roots"], 16);
    assert_eq!(a["scanned_files"], 16);
    assert_eq!(a["coverage"]["rust_files_live"], 15);
    assert_eq!(a["coverage"]["rust_files_cfg_test_only"], 1);
    assert_eq!(a["types"]["total"], 14);
    assert_eq!(a["members"]["total"], 51);
    assert_eq!(a["exclusions"]["cfg_test_types"], 1);
    assert_eq!(a["exclusions"]["cfg_test_methods"], 3);
    // The impl on the test-local type is not a method of any public type.
    assert_eq!(a["exclusions"]["inherent_impls_non_public"], 1);
    assert!(rows(&after, "/types").iter().all(|t| t["name"] != "ScopeTestOnly"));
    assert!(rows(&after, "/members").iter().all(|m| m["owner_name"] != "ScopeTestOnly"));
    let inputs = rows(&after, "/source/inputs");
    assert_eq!(inputs.len(), 18);
    assert!(inputs.iter().any(|i| i["path"] == "Oreo/src/rules/object_type/scope_tests.rs"));
}

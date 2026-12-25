use super::*;
use std::sync::atomic::{AtomicU64, Ordering};

fn fixture_root() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("fixtures").join("synthetic_oreo")
}

fn extract_at(oreo_root: &Path, commit: &str) -> Result<Value, String> {
    extract_at_version(oreo_root, commit, InvVersion::V1)
}

fn extract_at_version(oreo_root: &Path, commit: &str, version: InvVersion) -> Result<Value, String> {
    let oreo_abs = oreo_root.canonicalize().map_err(|e| format!("canonicalize {}: {e}", oreo_root.display()))?;
    let repo_abs = oreo_abs.parent().ok_or("no parent")?.to_path_buf();
    let oreo_name = oreo_abs.file_name().and_then(|s| s.to_str()).ok_or("no name")?.to_string();
    let mut ctx = Ctx { repo_abs, oreo_abs, oreo_name, inputs: BTreeMap::new() };
    extract_inventory(&mut ctx, commit, false, version)
}

fn extract_fixture() -> Value {
    extract_at(&fixture_root().join("Oreo"), "unversioned-fixture").expect("fixture extraction must succeed")
}

fn extract_fixture_v2() -> Value {
    extract_at_version(&fixture_root().join("Oreo"), "unversioned-fixture", InvVersion::V2)
        .expect("v2 fixture extraction must succeed")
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
        inv_version: Some(InvVersion::V1),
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
        inv_version: Some(InvVersion::V1),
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

// ---------------------------------------------------------------------------
// v2: semantic classification, reachability and type graph
// ---------------------------------------------------------------------------

#[test]
fn v2_fixture_classifies_callables_and_graph_with_v1_ids_stable() {
    let v1 = extract_fixture();
    let v2 = extract_fixture_v2();
    assert_eq!(v2["schema"], "oreo.readmodel.inventory.v2");
    assert_eq!(v2["version"], "2.0.0");
    assert_eq!(v2["scope"]["complete"], true);
    assert_eq!(v2["source"]["oreo_commit"], "unversioned-fixture");
    // Same semantic rows and identical ids/order as v1.
    let ids = |inv: &Value, ptr: &str| -> Vec<Value> { rows(inv, ptr).iter().map(|r| r["id"].clone()).collect() };
    assert_eq!(ids(&v1, "/types"), ids(&v2, "/types"));
    assert_eq!(ids(&v1, "/members"), ids(&v2, "/members"));
    let v1k: Vec<(String, String)> = rows(&v1, "/members").iter().map(|m| (m["id"].as_str().unwrap().into(), m["kind"].as_str().unwrap().into())).collect();
    let v2k: Vec<(String, String)> = rows(&v2, "/members").iter().map(|m| (m["id"].as_str().unwrap().into(), m["kind"].as_str().unwrap().into())).collect();
    assert_eq!(v1k, v2k);
    let a = &v2["counts"]["ast"];
    assert_eq!(a["types"]["total"], 14);
    assert_eq!(a["members"]["total"], 51);
    assert_eq!(a["types"]["exported"], 0, "fixture has no core_lib/src root, so nothing is publicly nameable");
    assert_eq!(a["types"]["not_exported"], 14);
    assert_eq!(a["reachability"]["by_not_exported_reason"]["no-library-root"], 14);
    // Every member carries the v2 classification keys; eligibility and
    // deferred_reasons agree.
    for m in rows(&v2, "/members") {
        for key in ["receiver_class", "access", "read_only", "category", "deferred_reasons", "return_supported", "params_supported"] {
            assert!(m.get(key).is_some(), "member {} misses {key}", m["id"]);
        }
        let reasons = m["deferred_reasons"].as_array().unwrap();
        assert_eq!(m["eligibility"] == "auto", reasons.is_empty(), "member {} eligibility/reasons disagree", m["id"]);
        if matches!(m["kind"].as_str().unwrap(), "field" | "getter" | "method") {
            let r = &m["returns"]["resolution"];
            assert!(r.is_object(), "member {} has no return resolution", m["id"]);
            assert_eq!(r["supported"], m["return_supported"], "member {} return_supported mismatch", m["id"]);
            if m["kind"] == "field" {
                assert_eq!(m["access"], "field");
                if m["eligibility"] == "auto" {
                    assert_eq!(m["category"], "field-auto");
                    assert_eq!(m["reason"], Value::Null);
                } else {
                    assert_eq!(m["category"], "field-cfg-conditional");
                    assert_eq!(m["reason"], "cfg-conditional");
                    assert_eq!(m["deferred_reasons"], json!(["cfg-conditional"]));
                }
            }
        }
    }

    let strength = member(&v2, "vera20k_core::rules::object_type::ObjectType#getter:strength");
    assert_eq!(strength["eligibility"], "auto");
    assert_eq!(strength["category"], "auto-getter-zeroarg");
    assert_eq!(strength["access"], "getter");
    assert_eq!(strength["receiver_class"], "shared-ref");
    assert_eq!(strength["read_only"], true);
    assert_eq!(strength["params_supported"], true);
    assert_eq!(strength["return_supported"], true);
    assert_eq!(strength["returns"]["resolution"]["shape"], "primitive");
    assert_eq!(strength["returns"]["resolution"]["name"], "i32");
    assert_eq!(strength["returns"]["resolution"]["supported"], true);

    let category = member(&v2, "vera20k_core::rules::object_type::ObjectType#getter:category");
    assert_eq!(category["category"], "auto-getter-zeroarg");
    assert_eq!(category["returns"]["resolution"]["shape"], "named");
    assert_eq!(category["returns"]["resolution"]["target"], "vera20k_core::rules::object_type::ObjectCategory");
    assert_eq!(category["returns"]["resolution"]["type_kind"], "enum");
    assert_eq!(category["returns"]["resolution"]["supported"], true);

    let set = member(&v2, "vera20k_core::rules::object_type::ObjectType#set_strength");
    assert_eq!(set["eligibility"], "deferred");
    assert_eq!(set["reason"], "mutating-receiver");
    assert_eq!(set["category"], "deferred-mutating");
    assert_eq!(set["receiver_class"], "mut-ref");
    assert_eq!(set["read_only"], false);
    assert_eq!(set["deferred_reasons"], json!(["mutating-receiver"]));
    assert_eq!(set["returns"]["resolution"]["shape"], "unit");
    assert_eq!(set["returns"]["resolution"]["supported"], false);
    assert_eq!(set["returns"]["resolution"]["unsupported_reasons"], json!(["unit"]));

    let from = member(&v2, "vera20k_core::rules::object_type::ObjectType#from_strength");
    assert_eq!(from["eligibility"], "deferred");
    assert_eq!(from["reason"], "associated-function");
    assert_eq!(from["category"], "deferred-associated");
    assert_eq!(from["receiver_class"], "associated");
    assert_eq!(from["read_only"], false);
    assert_eq!(from["params_supported"], true);
    assert_eq!(from["return_supported"], true);
    assert_eq!(from["returns"]["resolution"]["shape"], "named");
    assert_eq!(from["returns"]["resolution"]["target"], "vera20k_core::rules::object_type::ObjectType");
    assert_eq!(from["deferred_reasons"], json!(["associated-function"]));

    let raw = member(&v2, "vera20k_core::rules::object_type::ObjectType#raw_read");
    assert_eq!(raw["category"], "deferred-unsafe");
    assert_eq!(raw["reason"], "unsafe");
    assert_eq!(raw["deferred_reasons"], json!(["unsafe"]));

    let ext = member(&v2, "vera20k_core::rules::object_type::ObjectType#extended");
    assert_eq!(ext["category"], "deferred-cfg");
    assert_eq!(ext["reason"], "cfg-conditional");
    assert_eq!(ext["deferred_reasons"], json!(["cfg-conditional"]));
    assert_eq!(ext["return_supported"], true);

    // By-value self is auto only because the fixture Health derives Copy.
    let current = member(&v2, "vera20k_core::sim::combat::object_health::Health#current");
    assert_eq!(current["eligibility"], "auto");
    assert_eq!(current["category"], "auto-getter-by-value-copy");
    assert_eq!(current["access"], "getter");
    assert_eq!(current["receiver_class"], "by-value");
    assert_eq!(current["read_only"], true);
    assert_eq!(current["returns"]["display"], "i32");

    let health_field = member(&v2, "vera20k_core::sim::game_entity::GameEntity#field:health");
    assert_eq!(health_field["returns"]["resolution"]["shape"], "named");
    assert_eq!(health_field["returns"]["resolution"]["target"], "vera20k_core::sim::combat::object_health::Health");
    assert_eq!(health_field["returns"]["resolution"]["type_kind"], "struct");
    assert_eq!(health_field["return_supported"], true);

    let new = member(&v2, "vera20k_core::sim::game_entity::GameEntity#new");
    assert_eq!(new["category"], "deferred-associated");
    assert_eq!(new["returns"]["resolution"]["target"], "vera20k_core::sim::game_entity::GameEntity");

    // Type graph: edges for named return references plus Option/Vec inner.
    let graph = &v2["type_graph"];
    let edges = rows(&v2, "/type_graph/edges");
    assert_eq!(graph["counts"]["edges"].as_u64().unwrap() as usize, edges.len());
    assert_eq!(graph["counts"]["local_edges"].as_u64().unwrap() as usize, edges.iter().filter(|e| e["target_kind"] == "local").count());
    assert!(edges.iter().all(|e| (e["target_kind"] == "local") == e["target"].is_string()), "local edges carry a target id; external/unresolved edges carry null");
    let has_edge = |from: &str, member_id: &str, via: &[&str], target: &str| {
        edges.iter().any(|e| {
            e["from"] == from
                && e["member"] == member_id
                && e["via"] == json!(via)
                && (e["target"] == target || e["target_name"] == target)
        })
    };
    let game = "vera20k_core::sim::game_entity::GameEntity";
    assert!(has_edge(game, "vera20k_core::sim::game_entity::GameEntity#field:health", &[], "vera20k_core::sim::combat::object_health::Health"));
    assert!(has_edge(game, "vera20k_core::sim::game_entity::GameEntity#new", &[], game));
    let ot = "vera20k_core::rules::object_type::ObjectType";
    assert!(has_edge(ot, "vera20k_core::rules::object_type::ObjectType#field:category", &[], "vera20k_core::rules::object_type::ObjectCategory"));
    assert_eq!(graph["counts"]["by_member_kind"]["field"], edges.iter().filter(|e| e["member_kind"] == "field").count());
    assert_eq!(graph["counts"]["by_member_kind"]["getter"], edges.iter().filter(|e| e["member_kind"] == "getter").count());
    assert_eq!(graph["counts"]["by_member_kind"]["method"], edges.iter().filter(|e| e["member_kind"] == "method").count());
    // Category partition sums to the member total.
    let cat_sum: u64 = a["members"]["by_category"].as_object().unwrap().values().map(|v| v.as_u64().unwrap()).sum();
    assert_eq!(cat_sum, a["members"]["total"].as_u64().unwrap());
    let cat_auto: u64 = a["members"]["by_category"].as_object().unwrap().iter()
        .filter(|(k, _)| k.starts_with("auto-") || k.ends_with("-auto"))
        .map(|(_, v)| v.as_u64().unwrap())
        .sum();
    assert_eq!(cat_auto, a["members"]["auto"].as_u64().unwrap());
}

#[test]
fn v2_fixture_callable_methods_reachability_and_reexports() {
    let (_guard, fixture) = temp_fixture_copy("v2_semantics");
    let oreo = fixture.join("Oreo");
    // Parameterized read-only methods: supported scalars/enums/&str/Option
    // become auto callable methods; struct references and impl-Trait returns
    // are deferred with explicit reasons.  A by-value self on non-Copy
    // ObjectType is deferred by-value-receiver.
    replace_once(
        &oreo.join("src/rules/object_type.rs"),
        "    pub fn set_strength(&mut self, value: i32) {",
        "    pub fn scaled(&self, factor: i32, label: &str) -> i32 {\n        let _ = label;\n        factor\n    }\n\n    pub fn named(&self, category: ObjectCategory) -> bool {\n        matches!(category, ObjectCategory::Building)\n    }\n\n    pub fn with_option(&self, limit: Option<u8>) -> i32 {\n        limit.unwrap_or(0) as i32\n    }\n\n    pub fn by_rules(&self, other: &ObjectType) -> i32 {\n        other.strength\n    }\n\n    pub fn iterator(&self) -> impl Iterator<Item = i32> {\n        std::iter::empty()\n    }\n\n    pub fn both_bad(&self, other: &ObjectType) -> impl Iterator<Item = i32> {\n        let _ = other;\n        std::iter::empty()\n    }\n\n    pub fn into_strength(self) -> i32 {\n        self.strength\n    }\n\n    pub fn set_strength(&mut self, value: i32) {",
    );
    // Wire a real public module tree from a new core library root to exercise
    // public-module-chain, public-reexport and private-module classification.
    std::fs::write(
        oreo.join("src/core_lib.rs"),
        "pub mod rules;\npub mod sim;\nmod private_root;\nmod hidden_export;\nmod glob_mod;\npub use hidden_export::{ExportedHidden, hidden_child::HiddenChildType};\npub use glob_mod::*;\n",
    )
    .unwrap();
    std::fs::write(
        oreo.join("src/private_root.rs"),
        "pub struct HiddenRoot { pub value: i32 }\npub mod inner { pub struct DeepHidden { pub value: i32 } }\n",
    )
    .unwrap();
    std::fs::write(
        oreo.join("src/hidden_export.rs"),
        "pub struct ExportedHidden { pub value: i32 }\npub struct NotReexported { pub hidden: i32 }\npub mod hidden_child { pub struct HiddenChildType { pub x: i32 } }\n",
    )
    .unwrap();
    std::fs::write(
        oreo.join("src/glob_mod.rs"),
        "pub struct GlobExported { pub n: u8 }\npub struct GlobPrivateHelper;\n",
    )
    .unwrap();
    std::fs::write(
        oreo.join("src/rules/mod.rs"),
        "pub mod art_data;\npub mod object_type;\npub mod ruleset;\npub mod warhead_type;\npub mod weapon_type;\nmod game_entity;\n",
    )
    .unwrap();
    std::fs::write(
        oreo.join("src/sim/mod.rs"),
        "pub mod combat;\npub mod ext_modules;\npub mod ext_native;\npub mod game_entity;\n",
    )
    .unwrap();
    std::fs::write(oreo.join("src/sim/combat/mod.rs"), "pub mod object_health;\n").unwrap();
    let v2 = extract_at_version(&oreo, "unversioned-fixture", InvVersion::V2).expect("v2 extraction must succeed");

    let sc = member(&v2, "vera20k_core::rules::object_type::ObjectType#scaled");
    assert_eq!(sc["eligibility"], "auto");
    assert_eq!(sc["category"], "auto-callable-method");
    assert_eq!(sc["access"], "callable-method");
    assert_eq!(sc["receiver_class"], "shared-ref");
    assert_eq!(sc["read_only"], true);
    assert_eq!(sc["params_supported"], true);
    assert_eq!(sc["return_supported"], true);
    assert_eq!(sc["deferred_reasons"], json!([]));
    assert_eq!(sc["params"][0]["resolution"]["shape"], "primitive");
    assert_eq!(sc["params"][1]["resolution"]["shape"], "reference");
    assert_eq!(sc["params"][1]["resolution"]["inner"]["shape"], "string");
    assert_eq!(sc["params"][1]["resolution"]["supported"], true);

    let named = member(&v2, "vera20k_core::rules::object_type::ObjectType#named");
    assert_eq!(named["category"], "auto-callable-method");
    assert_eq!(named["params"][0]["resolution"]["shape"], "named");
    assert_eq!(named["params"][0]["resolution"]["type_kind"], "enum");
    assert_eq!(named["params"][0]["resolution"]["target"], "vera20k_core::rules::object_type::ObjectCategory");

    let opt = member(&v2, "vera20k_core::rules::object_type::ObjectType#with_option");
    assert_eq!(opt["category"], "auto-callable-method");
    assert_eq!(opt["params"][0]["resolution"]["shape"], "option");
    assert_eq!(opt["params"][0]["resolution"]["inner"]["shape"], "primitive");

    let badp = member(&v2, "vera20k_core::rules::object_type::ObjectType#by_rules");
    assert_eq!(badp["eligibility"], "deferred");
    assert_eq!(badp["category"], "deferred-unsupported-param");
    assert_eq!(badp["reason"], "unsupported-parameter-type");
    assert_eq!(badp["deferred_reasons"], json!(["unsupported-parameter-type"]));
    assert_eq!(badp["access"], "deferred");
    assert_eq!(badp["read_only"], true);
    assert_eq!(badp["params_supported"], false);
    assert_eq!(badp["return_supported"], true);
    assert_eq!(badp["params"][0]["resolution"]["shape"], "reference");
    assert_eq!(badp["params"][0]["resolution"]["inner"]["shape"], "named");
    assert_eq!(badp["params"][0]["resolution"]["inner"]["type_kind"], "struct");
    assert_eq!(badp["params"][0]["resolution"]["inner"]["target"], "vera20k_core::rules::object_type::ObjectType");

    let badr = member(&v2, "vera20k_core::rules::object_type::ObjectType#iterator");
    assert_eq!(badr["category"], "deferred-unsupported-return");
    assert_eq!(badr["reason"], "unsupported-return-type");
    assert_eq!(badr["deferred_reasons"], json!(["unsupported-return-type"]));
    assert_eq!(badr["read_only"], true);
    assert_eq!(badr["params_supported"], true);
    assert_eq!(badr["return_supported"], false);
    assert_eq!(badr["returns"]["resolution"]["shape"], "impl-trait");
    assert_eq!(badr["returns"]["resolution"]["supported"], false);
    assert_eq!(badr["returns"]["resolution"]["unsupported_reasons"], json!(["impl-trait"]));

    let both = member(&v2, "vera20k_core::rules::object_type::ObjectType#both_bad");
    assert_eq!(both["category"], "deferred-unsupported-param");
    assert_eq!(both["reason"], "unsupported-parameter-type");
    assert_eq!(both["deferred_reasons"], json!(["unsupported-parameter-type", "unsupported-return-type"]));
    assert_eq!(both["params_supported"], false);
    assert_eq!(both["return_supported"], false);

    let into = member(&v2, "vera20k_core::rules::object_type::ObjectType#into_strength");
    assert_eq!(into["eligibility"], "deferred");
    assert_eq!(into["category"], "deferred-by-value-non-copy");
    assert_eq!(into["reason"], "by-value-receiver");
    assert_eq!(into["receiver_class"], "by-value");
    assert_eq!(into["read_only"], false);
    assert_eq!(into["deferred_reasons"], json!(["by-value-receiver"]));
    assert_eq!(into["params_supported"], true);
    assert_eq!(into["return_supported"], true);

    // Copy-proven by-value getter/method on Health stays auto.
    let cur = member(&v2, "vera20k_core::sim::combat::object_health::Health#current");
    assert_eq!(cur["category"], "auto-getter-by-value-copy");

    // Reachability.
    let t = |id: &str| row(&v2, "/types", "id", json!(id));
    let ot = t("vera20k_core::rules::object_type::ObjectType");
    assert_eq!(ot["exported"], true);
    assert_eq!(ot["reachability"]["via"], "public-module-chain");
    assert_eq!(ot["reachability"]["module"], json!(["rules", "object_type"]));
    assert_eq!(ot["reachability"]["module_public"], true);
    assert_eq!(ot["reachability"]["crate_root"], "Oreo/src/core_lib.rs");
    let unselected = t("vera20k_core::rules::game_entity::UnselectedHelper");
    assert_eq!(unselected["exported"], false);
    assert_eq!(unselected["reachability"]["reason"], "private-module");
    assert_eq!(unselected["reachability"]["module_public"], false);
    let hidden_root = t("vera20k_core::private_root::HiddenRoot");
    assert_eq!(hidden_root["exported"], false);
    assert_eq!(hidden_root["reachability"]["reason"], "private-module");
    let deep = t("vera20k_core::private_root::inner::DeepHidden");
    assert_eq!(deep["exported"], false);
    assert_eq!(deep["reachability"]["reason"], "private-module");
    let re = t("vera20k_core::hidden_export::ExportedHidden");
    assert_eq!(re["exported"], true);
    assert_eq!(re["reachability"]["via"], "public-reexport");
    assert_eq!(re["reachability"]["module_public"], false);
    assert_eq!(re["reachability"]["reexported"], true);
    let child = t("vera20k_core::hidden_export::hidden_child::HiddenChildType");
    assert_eq!(child["exported"], true);
    assert_eq!(child["reachability"]["via"], "public-reexport");
    assert_eq!(child["reachability"]["module_public"], false);
    let not_re = t("vera20k_core::hidden_export::NotReexported");
    assert_eq!(not_re["exported"], false);
    assert_eq!(not_re["reachability"]["reason"], "private-module");
    let glob = t("vera20k_core::glob_mod::GlobExported");
    assert_eq!(glob["exported"], true);
    assert_eq!(glob["reachability"]["via"], "public-reexport");
    let glob_private = t("vera20k_core::glob_mod::GlobPrivateHelper");
    // The untagged unit struct is still a pub item in a glob-reexported
    // module, so it is publicly nameable too.
    assert_eq!(glob_private["exported"], true);
    // Orphan companion file is not declared from the root, so its own helper
    // type is not reachable even though its inherent impl on GameEntity is.
    let companion = t("vera20k_core::sim::game_entity::companion::CompanionHelper");
    assert_eq!(companion["exported"], false);
    assert_eq!(companion["reachability"]["reason"], "not-reachable-from-crate-root");
    let a = &v2["counts"]["ast"];
    assert!(a["reachability"]["by_via"]["public-reexport"].as_u64().unwrap() >= 4);
    assert!(a["reachability"]["exported"].as_u64().unwrap() >= 7);
    assert_eq!(a["types"]["exported"].as_u64().unwrap() + a["types"]["not_exported"].as_u64().unwrap(), a["types"]["total"].as_u64().unwrap());
    // Graph edge from ObjectType::category field follows the local enum type.
    let edges = rows(&v2, "/type_graph/edges");
    assert!(edges.iter().any(|e| e["from"] == "vera20k_core::rules::object_type::ObjectType"
        && e["member"] == "vera20k_core::rules::object_type::ObjectType#field:category"
        && e["member_kind"] == "field"
        && e["target"] == "vera20k_core::rules::object_type::ObjectCategory"
        && e["target_kind"] == "local"));
}

#[test]
fn v2_cli_selects_version_and_check_detects_staleness() {
    let (_guard, fixture) = temp_fixture_copy("v2_cli");
    let base = fixture.parent().unwrap();
    let oreo_arg = fixture.join("Oreo").to_string_lossy().to_string();
    let make = |out: &Path, check: bool, version: Option<InvVersion>| Args {
        oreo_root: oreo_arg.clone(),
        out: out.to_string_lossy().to_string(),
        check,
        no_gates: true,
        repo_root: None,
        inv_version: version,
    };
    let out_v2 = base.join("out/inventory.full.v2.json");
    let out_v1 = base.join("out/inventory.full.v1.json");
    let out_custom = base.join("out/custom.json");

    // Unspecified version: `.v1.json` selects v1; anything else defaults to v2.
    assert_eq!(run(&make(&out_v1, false, None)).unwrap(), 0);
    let v1: Value = serde_json::from_str(&std::fs::read_to_string(&out_v1).unwrap()).unwrap();
    assert_eq!(v1["schema"], "oreo.readmodel.inventory.v1");
    assert!(v1["type_graph"].is_null());
    assert_eq!(run(&make(&out_v2, false, None)).unwrap(), 0);
    let v2: Value = serde_json::from_str(&std::fs::read_to_string(&out_v2).unwrap()).unwrap();
    assert_eq!(v2["schema"], "oreo.readmodel.inventory.v2");
    assert!(v2["type_graph"]["edges"].is_array());
    assert_eq!(run(&make(&out_v2, true, None)).unwrap(), 0);
    let baseline = std::fs::read_to_string(&out_v2).unwrap();

    // Explicit version overrides path inference.
    assert_eq!(run(&make(&out_custom, false, Some(InvVersion::V1))).unwrap(), 0);
    let custom: Value = serde_json::from_str(&std::fs::read_to_string(&out_custom).unwrap()).unwrap();
    assert_eq!(custom["schema"], "oreo.readmodel.inventory.v1");
    assert_eq!(run(&make(&out_custom, false, Some(InvVersion::V2))).unwrap(), 0);
    let custom: Value = serde_json::from_str(&std::fs::read_to_string(&out_custom).unwrap()).unwrap();
    assert_eq!(custom["schema"], "oreo.readmodel.inventory.v2");
    // Same sources, same semantic rows regardless of output variant.
    assert_eq!(custom["types"], v2["types"]);
    assert_eq!(custom["members"], v2["members"]);
    assert_eq!(custom["type_graph"], v2["type_graph"]);

    // Staleness: change the fixture, --check v2 must fail, rerun refreshes.
    replace_once(
        &fixture.join("Oreo/wasm-ext/src/lib.rs"),
        "\"Sight\",\n];",
        "\"Sight\",\n    \"ShieldRegen\",\n];",
    );
    assert_eq!(run(&make(&out_v2, true, None)).unwrap(), 1);
    assert_eq!(run(&make(&out_v2, false, None)).unwrap(), 0);
    assert_eq!(run(&make(&out_v2, true, None)).unwrap(), 0);
    assert_ne!(std::fs::read_to_string(&out_v2).unwrap(), baseline);
}

#[test]
fn checked_in_real_v2_inventory_matches_current_sources_and_gates() {
    let manifest = Path::new(env!("CARGO_MANIFEST_DIR"));
    let repo = manifest.parent().unwrap().parent().unwrap().canonicalize().unwrap();
    let oreo = repo.join("Oreo");
    if !oreo.join("src/rules/object_type.rs").is_file() {
        eprintln!("skipping real-inventory test: nested Oreo checkout not present at {}", oreo.display());
        return;
    }
    let built = extract_at_version(&oreo, &git_commit_if_repo_root(&oreo), InvVersion::V2).expect("real v2 extraction must succeed");
    enforce_real_gates_v2(&built).expect("v2 golden gates must pass for the pinned Oreo checkout");
    let checked_in = std::fs::read_to_string(repo.join("specs/readmodel/inventory.full.v2.json")).expect("checked-in v2 inventory must exist");
    let existing: Value = serde_json::from_str(&checked_in).unwrap();
    assert_eq!(
        canonical_json(&existing).unwrap(),
        canonical_json(&built).unwrap(),
        "specs/readmodel/inventory.full.v2.json is stale; rerun the extractor"
    );
    assert_eq!(built["source"]["oreo_commit"], "a6b43674b6ae65c29f132850721a258b9ef38933");
    assert_eq!(built["scope"]["complete"], true);
    assert_eq!(built["counts"]["registries"]["reader_properties"]["total"], 251);
    assert_eq!(built["counts"]["conflicts"]["total"], 23);
    assert_eq!(built["counts"]["ast"]["types"]["total"], 2424);
    assert_eq!(built["counts"]["ast"]["types"]["exported"], 2277);
    assert_eq!(built["counts"]["ast"]["members"]["total"], 17255);
    assert_eq!(built["counts"]["ast"]["members"]["auto"], 14322);
    assert_eq!(built["counts"]["ast"]["members"]["deferred"], 2933);
    assert_eq!(built["counts"]["ast"]["reachability"]["by_via"]["public-reexport"], 327);
    assert_eq!(built["counts"]["ast"]["type_graph"]["edges"], 4742);
    assert_eq!(built["type_graph"]["edges"].as_array().unwrap().len(), 4742);
    // v1 remains a separate, untouched artifact with its own schema.
    let v1: Value = serde_json::from_str(&std::fs::read_to_string(repo.join("specs/readmodel/inventory.full.v1.json")).unwrap()).unwrap();
    assert_eq!(v1["schema"], "oreo.readmodel.inventory.v1");
    assert_eq!(v1["counts"]["ast"]["members"]["auto"], 15310);
    assert!(v1.get("type_graph").is_none());
}

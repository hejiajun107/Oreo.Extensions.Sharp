//! readmodel_extract — deterministic, read-only Oreo source extractor.
//!
//! Produces `oreo.readmodel.inventory.v1` (see `README.md` next to this crate and
//! `artifacts/round86/r29-g15/CONTRACT.md`).  It never writes into the Oreo
//! sources it reads: the only file it writes is `--out` (and only when
//! `--check` is not given).
//!
//! * Rust sources are parsed with `syn` (fail-closed on any parse error).  The
//!   first slice covers the wasm-ext/ABI registries and the public type/member
//!   surface of the selected core read-API roots.
//! * `specs/abi/native-abi.v1.json` is the single source of truth for the
//!   native ABI constants (`OreoProperty`, `OreoAction`, `OreoAbi::Hook*`).
//! * Every registry row keeps its `surface` and `namespace`; rows are never
//!   merged by numeric ID and cross-surface disagreements are listed in
//!   `conflicts`.

use proc_macro2::{TokenStream, TokenTree};
use quote::ToTokens;
use serde_json::{json, Map, Value};
use std::collections::{BTreeMap, BTreeSet};
use std::path::{Path, PathBuf};
use syn::spanned::Spanned;

const SCHEMA: &str = "oreo.readmodel.inventory.v1";
const VERSION: &str = "1.0.0";
const CORE_CRATE: &str = "vera20k_core";

/// Primary AST roots: every public top-level type/enum in these files is
/// emitted.  `object_health.rs` is the extra read API needed by the Reader
/// `Health` property (`Health::current(self)`).
const PRIMARY_ROOTS: &[&str] = &[
    "src/rules/art_data.rs",
    "src/rules/object_type.rs",
    "src/rules/ruleset.rs",
    "src/rules/warhead_type.rs",
    "src/rules/weapon_type.rs",
    "src/sim/combat/object_health.rs",
    "src/sim/game_entity.rs",
];

/// Registry source files (Rust), relative to the Oreo root.
const REGISTRY_SOURCES: &[&str] = &[
    "src/sim/ext_modules.rs",
    "src/sim/ext_modules/actions.rs",
    "src/sim/ext_native.rs",
    "wasm-ext/src/action_kinds.rs",
    "wasm-ext/src/lib.rs",
    "wasm-ext/src/triggers.rs",
];

/// Registry source files (JSON), relative to the repository root.
const SPEC_SOURCES: &[&str] = &[
    "specs/abi/native-abi.v1.json",
    "specs/readmodel/operation-model.v1.json",
];

// ---------------------------------------------------------------------------
// CLI
// ---------------------------------------------------------------------------

struct Args {
    oreo_root: String,
    out: String,
    check: bool,
    no_gates: bool,
    repo_root: Option<String>,
}

fn usage() -> &'static str {
    "usage: readmodel_extract [--oreo-root Oreo] [--out specs/readmodel/inventory.v1.json] [--check] [--repo-root DIR] [--no-gates]"
}

fn parse_args() -> Result<Args, String> {
    let mut a = Args {
        oreo_root: "Oreo".to_string(),
        out: "specs/readmodel/inventory.v1.json".to_string(),
        check: false,
        no_gates: false,
        repo_root: None,
    };
    let mut it = std::env::args().skip(1);
    while let Some(arg) = it.next() {
        match arg.as_str() {
            "--oreo-root" => {
                a.oreo_root = it.next().ok_or("--oreo-root needs a value")?;
            }
            "--out" => {
                a.out = it.next().ok_or("--out needs a value")?;
            }
            "--repo-root" => {
                a.repo_root = Some(it.next().ok_or("--repo-root needs a value")?);
            }
            "--check" => a.check = true,
            "--no-gates" => a.no_gates = true,
            "--help" | "-h" => {
                println!("{}", usage());
                std::process::exit(0);
            }
            other => return Err(format!("unknown argument `{other}` (try --help)")),
        }
    }
    Ok(a)
}

fn main() {
    let args = match parse_args() {
        Ok(a) => a,
        Err(e) => {
            eprintln!("readmodel_extract: error: {e}\n{}", usage());
            std::process::exit(2);
        }
    };
    match run(&args) {
        Ok(0) => {}
        Ok(code) => std::process::exit(code),
        Err(e) => {
            eprintln!("readmodel_extract: error: {e}");
            std::process::exit(2);
        }
    }
}

fn run(args: &Args) -> Result<i32, String> {
    let cwd = std::env::current_dir().map_err(|e| format!("cannot read cwd: {e}"))?;
    let oreo_abs = if Path::new(&args.oreo_root).is_absolute() {
        PathBuf::from(&args.oreo_root)
    } else {
        cwd.join(&args.oreo_root)
    };
    let oreo_abs = oreo_abs
        .canonicalize()
        .map_err(|e| format!("cannot resolve --oreo-root {}: {e}", args.oreo_root))?;
    if !oreo_abs.is_dir() {
        return Err(format!("--oreo-root {} is not a directory", oreo_abs.display()));
    }
    let repo_abs = match &args.repo_root {
        Some(r) => {
            let p = if Path::new(r).is_absolute() { PathBuf::from(r) } else { cwd.join(r) };
            p.canonicalize().map_err(|e| format!("cannot resolve --repo-root {r}: {e}"))?
        }
        None => oreo_abs
            .parent()
            .ok_or_else(|| format!("--oreo-root {} has no parent repository directory", oreo_abs.display()))?
            .to_path_buf(),
    };
    let oreo_name = oreo_abs
        .file_name()
        .and_then(|s| s.to_str())
        .ok_or_else(|| format!("--oreo-root {} has no usable directory name", oreo_abs.display()))?
        .to_string();

    let mut ctx = Ctx {
        repo_abs: repo_abs.clone(),
        oreo_abs: oreo_abs.clone(),
        oreo_name,
        inputs: BTreeMap::new(),
    };
    let commit = git_commit_if_repo_root(&oreo_abs);
    let inventory = extract_inventory(&mut ctx, &commit, !args.no_gates)?;
    let canonical = canonical_json(&inventory)?;

    let out_abs = if Path::new(&args.out).is_absolute() { PathBuf::from(&args.out) } else { cwd.join(&args.out) };
    if args.check {
        let existing = std::fs::read_to_string(&out_abs)
            .map_err(|e| format!("--check: cannot read {}: {e}", args.out))?;
        let parsed: Value = serde_json::from_str(&existing)
            .map_err(|e| format!("--check: {} is not valid JSON: {e}", args.out))?;
        let existing_canonical = canonical_json(&parsed)?;
        if existing_canonical == canonical {
            println!("inventory up to date: {}", args.out);
            Ok(0)
        } else {
            eprintln!("inventory is stale: {} (run the extractor without --check)", args.out);
            Ok(1)
        }
    } else {
        if let Some(parent) = out_abs.parent() {
            std::fs::create_dir_all(parent)
                .map_err(|e| format!("cannot create output directory {}: {e}", parent.display()))?;
        }
        std::fs::write(&out_abs, canonical)
            .map_err(|e| format!("cannot write {}: {e}", args.out))?;
        println!("wrote {} ({} bytes)", args.out, std::fs::metadata(&out_abs).map(|m| m.len()).unwrap_or(0));
        Ok(0)
    }
}

fn canonical_json(v: &Value) -> Result<String, String> {
    let mut s = serde_json::to_string_pretty(v).map_err(|e| format!("cannot serialize inventory: {e}"))?;
    s.push('\n');
    Ok(s)
}

/// The nested Oreo checkout is its own git repository.  Only accept a commit
/// when the git top-level is exactly the Oreo root (a synthetic fixture inside
/// another repository must not inherit that repository's commit).
fn git_commit_if_repo_root(oreo_abs: &Path) -> String {
    let top = std::process::Command::new("git")
        .arg("-C")
        .arg(oreo_abs)
        .args(["rev-parse", "--show-toplevel"])
        .output();
    let Ok(top) = top else { return "unversioned-fixture".to_string() };
    if !top.status.success() {
        return "unversioned-fixture".to_string();
    }
    let top_s = String::from_utf8_lossy(&top.stdout).trim().to_string();
    let norm = |s: &str| s.replace('\\', "/").trim_end_matches('/').to_ascii_lowercase();
    let top_canon = PathBuf::from(&top_s).canonicalize().unwrap_or_else(|_| PathBuf::from(&top_s));
    let oreo_canon = oreo_abs.canonicalize().unwrap_or_else(|_| oreo_abs.to_path_buf());
    if norm(&top_canon.to_string_lossy()) != norm(&oreo_canon.to_string_lossy()) {
        return "unversioned-fixture".to_string();
    }
    let head = std::process::Command::new("git").arg("-C").arg(oreo_abs).args(["rev-parse", "HEAD"]).output();
    match head {
        Ok(h) if h.status.success() => {
            let s = String::from_utf8_lossy(&h.stdout).trim().to_string();
            if s.len() == 40 && s.chars().all(|c| c.is_ascii_hexdigit()) {
                s
            } else {
                "unversioned-fixture".to_string()
            }
        }
        _ => "unversioned-fixture".to_string(),
    }
}

// ---------------------------------------------------------------------------
// Source loading / hashing
// ---------------------------------------------------------------------------

struct Ctx {
    repo_abs: PathBuf,
    oreo_abs: PathBuf,
    oreo_name: String,
    /// repo-relative posix path -> content, for every contributing input.
    inputs: BTreeMap<String, String>,
}

impl Ctx {
    fn load_oreo(&mut self, rel: &str) -> Result<String, String> {
        let key = format!("{}/{}", self.oreo_name, rel);
        if let Some(s) = self.inputs.get(&key) {
            return Ok(s.clone());
        }
        let p = self.oreo_abs.join(rel);
        let s = std::fs::read_to_string(&p).map_err(|e| format!("cannot read source {key}: {e}"))?;
        self.inputs.insert(key, s.clone());
        Ok(s)
    }

    fn load_repo(&mut self, rel: &str) -> Result<String, String> {
        if let Some(s) = self.inputs.get(rel) {
            return Ok(s.clone());
        }
        let p = self.repo_abs.join(rel);
        let s = std::fs::read_to_string(&p).map_err(|e| format!("cannot read source {rel}: {e}"))?;
        self.inputs.insert(rel.to_string(), s.clone());
        Ok(s)
    }
}

fn sha256_hex(data: &[u8]) -> String {
    const K: [u32; 64] = [
        0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
        0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
        0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
        0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
        0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
        0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
        0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
        0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2,
    ];
    let mut h: [u32; 8] = [
        0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19,
    ];
    let mut msg = data.to_vec();
    let bit_len = (data.len() as u64).wrapping_mul(8);
    msg.push(0x80);
    while msg.len() % 64 != 56 {
        msg.push(0);
    }
    msg.extend_from_slice(&bit_len.to_be_bytes());
    for chunk in msg.chunks_exact(64) {
        let mut w = [0u32; 64];
        for i in 0..16 {
            w[i] = u32::from_be_bytes([chunk[4 * i], chunk[4 * i + 1], chunk[4 * i + 2], chunk[4 * i + 3]]);
        }
        for i in 16..64 {
            let s0 = w[i - 15].rotate_right(7) ^ w[i - 15].rotate_right(18) ^ (w[i - 15] >> 3);
            let s1 = w[i - 2].rotate_right(17) ^ w[i - 2].rotate_right(19) ^ (w[i - 2] >> 10);
            w[i] = w[i - 16].wrapping_add(s0).wrapping_add(w[i - 7]).wrapping_add(s1);
        }
        let (mut a, mut b, mut c, mut d, mut e, mut f, mut g, mut hh) = (h[0], h[1], h[2], h[3], h[4], h[5], h[6], h[7]);
        for i in 0..64 {
            let s1 = e.rotate_right(6) ^ e.rotate_right(11) ^ e.rotate_right(25);
            let ch = (e & f) ^ ((!e) & g);
            let t1 = hh.wrapping_add(s1).wrapping_add(ch).wrapping_add(K[i]).wrapping_add(w[i]);
            let s0 = a.rotate_right(2) ^ a.rotate_right(13) ^ a.rotate_right(22);
            let maj = (a & b) ^ (a & c) ^ (b & c);
            let t2 = s0.wrapping_add(maj);
            hh = g;
            g = f;
            f = e;
            e = d.wrapping_add(t1);
            d = c;
            c = b;
            b = a;
            a = t1.wrapping_add(t2);
        }
        h[0] = h[0].wrapping_add(a);
        h[1] = h[1].wrapping_add(b);
        h[2] = h[2].wrapping_add(c);
        h[3] = h[3].wrapping_add(d);
        h[4] = h[4].wrapping_add(e);
        h[5] = h[5].wrapping_add(f);
        h[6] = h[6].wrapping_add(g);
        h[7] = h[7].wrapping_add(hh);
    }
    let mut out = String::with_capacity(64);
    for word in h {
        out.push_str(&format!("{word:08x}"));
    }
    out
}

fn parse_ast(repo_path: &str, src: &str) -> Result<syn::File, String> {
    syn::parse_file(src).map_err(|e| format!("parse error (fail-closed) in {repo_path}: {e}"))
}

// ---------------------------------------------------------------------------
// Small JSON / AST helpers
// ---------------------------------------------------------------------------

fn obj(pairs: Vec<(&str, Value)>) -> Value {
    let mut m = Map::new();
    for (k, v) in pairs {
        m.insert(k.to_string(), v);
    }
    Value::Object(m)
}

fn parse_i64_expr(s: &str) -> Option<i64> {
    let t = s.trim().trim_end_matches(|c: char| c == 'u' || c == 'i' || c == 'L');
    if let Some(hex) = t.strip_prefix("0x").or_else(|| t.strip_prefix("0X")) {
        i64::from_str_radix(hex, 16).ok()
    } else {
        t.parse::<i64>().ok()
    }
}

fn int_lit_value(lit: &syn::Lit) -> Option<i128> {
    match lit {
        syn::Lit::Int(i) => i.base10_parse::<i128>().ok(),
        _ => None,
    }
}

fn toks<T: ToTokens>(t: &T) -> String {
    t.to_token_stream().to_string()
}

fn render_expr(e: &syn::Expr) -> String {
    match e {
        syn::Expr::Lit(l) => match &l.lit {
            syn::Lit::Str(s) => format!("{:?}", s.value()),
            syn::Lit::Int(i) => i.base10_digits().to_string(),
            syn::Lit::Bool(b) => b.value.to_string(),
            other => toks(other),
        },
        syn::Expr::Path(p) => render_path(&p.path),
        syn::Expr::Paren(p) => format!("({})", render_expr(&p.expr)),
        syn::Expr::Group(g) => render_expr(&g.expr),
        syn::Expr::Unary(u) => format!("{}{}", if matches!(u.op, syn::UnOp::Neg(_)) { "-" } else { "" }, render_expr(&u.expr)),
        other => toks(other),
    }
}

fn render_type(ty: &syn::Type) -> String {
    match ty {
        syn::Type::Path(tp) => {
            if tp.qself.is_some() {
                toks(tp)
            } else {
                render_path(&tp.path)
            }
        }
        syn::Type::Reference(r) => {
            let mut s = String::from("&");
            if let Some(l) = &r.lifetime {
                s.push_str(&l.to_string());
                s.push(' ');
            }
            if r.mutability.is_some() {
                s.push_str("mut ");
            }
            s.push_str(&render_type(&r.elem));
            s
        }
        syn::Type::Tuple(t) => {
            if t.elems.is_empty() {
                "()".to_string()
            } else {
                format!("({})", t.elems.iter().map(render_type).collect::<Vec<_>>().join(", "))
            }
        }
        syn::Type::Slice(s) => format!("[{}]", render_type(&s.elem)),
        syn::Type::Array(a) => format!("[{}; {}]", render_type(&a.elem), render_expr(&a.len)),
        syn::Type::Ptr(p) => format!("*{} {}", if p.const_token.is_some() { "const" } else { "mut" }, render_type(&p.elem)),
        syn::Type::Paren(p) => format!("({})", render_type(&p.elem)),
        syn::Type::Group(g) => render_type(&g.elem),
        syn::Type::Never(_) => "!".to_string(),
        syn::Type::Infer(_) => "_".to_string(),
        other => toks(other),
    }
}

fn render_path(p: &syn::Path) -> String {
    let mut s = String::new();
    if p.leading_colon.is_some() {
        s.push_str("::");
    }
    let segs: Vec<String> = p
        .segments
        .iter()
        .map(|seg| {
            let mut x = seg.ident.to_string();
            match &seg.arguments {
                syn::PathArguments::None => {}
                syn::PathArguments::AngleBracketed(a) => {
                    x.push('<');
                    x.push_str(&a.args.iter().map(render_generic_arg).collect::<Vec<_>>().join(", "));
                    x.push('>');
                }
                syn::PathArguments::Parenthesized(a) => {
                    x.push('(');
                    x.push_str(&a.inputs.iter().map(render_type).collect::<Vec<_>>().join(", "));
                    x.push(')');
                    if let syn::ReturnType::Type(_, t) = &a.output {
                        x.push_str(" -> ");
                        x.push_str(&render_type(t));
                    }
                }
            }
            x
        })
        .collect();
    s.push_str(&segs.join("::"));
    s
}

fn render_generic_arg(a: &syn::GenericArgument) -> String {
    match a {
        syn::GenericArgument::Type(t) => render_type(t),
        syn::GenericArgument::Lifetime(l) => l.to_string(),
        syn::GenericArgument::Const(c) => render_expr(c),
        syn::GenericArgument::AssocType(x) => format!("{} = {}", x.ident, render_type(&x.ty)),
        syn::GenericArgument::AssocConst(x) => format!("{} = {}", x.ident, render_expr(&x.value)),
        syn::GenericArgument::Constraint(x) => format!("{}: {}", x.ident, toks(&x.bounds)),
        other => toks(other),
    }
}

fn render_generics(g: &syn::Generics) -> String {
    if g.params.is_empty() {
        return String::new();
    }
    let parts: Vec<String> = g
        .params
        .iter()
        .map(|p| match p {
            syn::GenericParam::Lifetime(l) => l.lifetime.to_string(),
            syn::GenericParam::Type(t) => t.ident.to_string(),
            syn::GenericParam::Const(c) => format!("const {}: {}", c.ident, render_type(&c.ty)),
        })
        .collect();
    format!("<{}>", parts.join(", "))
}

fn is_primitive(name: &str) -> bool {
    matches!(
        name,
        "bool" | "char" | "str" | "i8" | "i16" | "i32" | "i64" | "i128" | "isize" | "u8" | "u16" | "u32" | "u64" | "u128" | "usize" | "f32" | "f64"
    )
}

fn type_repr(ty: &syn::Type) -> Value {
    let display = render_type(ty);
    let (kind, name): (&str, String) = match ty {
        syn::Type::Path(tp) => {
            let last = tp.path.segments.last();
            let n = last.map(|s| s.ident.to_string()).unwrap_or_default();
            let prim = tp.qself.is_none()
                && tp.path.segments.len() == 1
                && last.map(|s| matches!(s.arguments, syn::PathArguments::None)).unwrap_or(false)
                && is_primitive(&n);
            (if prim { "primitive" } else { "named" }, n)
        }
        syn::Type::Reference(r) => ("reference", inner_type_name(&r.elem)),
        syn::Type::Tuple(t) => {
            if t.elems.is_empty() {
                ("unit", "()".to_string())
            } else {
                ("tuple", display.clone())
            }
        }
        syn::Type::Slice(s) => ("slice", inner_type_name(&s.elem)),
        syn::Type::Array(a) => ("array", inner_type_name(&a.elem)),
        syn::Type::Ptr(p) => ("pointer", inner_type_name(&p.elem)),
        syn::Type::Paren(p) => return type_repr(&p.elem),
        syn::Type::Group(g) => return type_repr(&g.elem),
        _ => ("other", String::new()),
    };
    obj(vec![("kind", json!(kind)), ("name", json!(name)), ("display", json!(display))])
}

fn inner_type_name(ty: &syn::Type) -> String {
    match ty {
        syn::Type::Path(tp) => tp.path.segments.last().map(|s| s.ident.to_string()).unwrap_or_default(),
        syn::Type::Reference(r) => inner_type_name(&r.elem),
        syn::Type::Paren(p) => inner_type_name(&p.elem),
        syn::Type::Group(g) => inner_type_name(&g.elem),
        _ => String::new(),
    }
}

// ---------------------------------------------------------------------------
// Config / doc attributes
// ---------------------------------------------------------------------------

fn token_stream_contains_ident(ts: &TokenStream, name: &str) -> bool {
    for tt in ts.clone() {
        match tt {
            TokenTree::Ident(i) if i == name => return true,
            TokenTree::Group(g) => {
                if token_stream_contains_ident(&g.stream(), name) {
                    return true;
                }
            }
            _ => {}
        }
    }
    false
}

/// Returns (normalized cfg predicate, is_cfg_test).  Multiple `#[cfg(..)]`
/// attributes are combined with `all(..)` for the recorded `cfg` string.
fn cfg_info(attrs: &[syn::Attribute]) -> Result<(Option<String>, bool), String> {
    let mut parts: Vec<String> = Vec::new();
    let mut is_test = false;
    for attr in attrs {
        if attr.path().is_ident("cfg") {
            match &attr.meta {
                syn::Meta::List(list) => {
                    if token_stream_contains_ident(&list.tokens, "test") {
                        is_test = true;
                    }
                    parts.push(list.tokens.to_string());
                }
                _ => return Err(format!("unsupported cfg attribute form: {}", toks(attr))),
            }
        }
    }
    let cfg = match parts.len() {
        0 => None,
        1 => Some(parts.remove(0)),
        _ => Some(format!("all({})", parts.join(", "))),
    };
    Ok((cfg, is_test))
}

fn doc_of(attrs: &[syn::Attribute]) -> String {
    let mut lines: Vec<String> = Vec::new();
    for attr in attrs {
        if attr.path().is_ident("doc") {
            if let syn::Meta::NameValue(nv) = &attr.meta {
                if let syn::Expr::Lit(el) = &nv.value {
                    if let syn::Lit::Str(s) = &el.lit {
                        lines.push(s.value());
                    }
                }
            }
        }
    }
    let joined = lines.iter().flat_map(|l| l.split_whitespace()).collect::<Vec<_>>().join(" ");
    if joined.chars().count() > 240 {
        let mut s: String = joined.chars().take(239).collect();
        s.push('…');
        s
    } else {
        joined
    }
}

fn vis_public(vis: &syn::Visibility) -> bool {
    matches!(vis, syn::Visibility::Public(_))
}

fn bump(map: &mut BTreeMap<String, u64>, key: &str) {
    *map.entry(key.to_string()).or_insert(0) += 1;
}

const EXCL_KEYS: &[&str] = &[
    "private_types",
    "restricted_types",
    "cfg_test_types",
    "traits_skipped",
    "private_fields",
    "restricted_fields",
    "cfg_test_fields",
    "cfg_test_variants",
    "private_methods",
    "restricted_methods",
    "cfg_test_methods",
    "trait_impls",
    "trait_impl_methods",
];

// ---------------------------------------------------------------------------
// Constant evaluation (numeric table IDs)
// ---------------------------------------------------------------------------

fn const_item<'a>(file: &'a syn::File, name: &str) -> Option<&'a syn::ItemConst> {
    file.items.iter().find_map(|it| match it {
        syn::Item::Const(c) if c.ident == name => Some(c),
        _ => None,
    })
}

fn eval_expr(expr: &syn::Expr, env: &BTreeMap<String, i128>) -> Option<i128> {
    match expr {
        syn::Expr::Lit(l) => int_lit_value(&l.lit),
        syn::Expr::Path(p) => {
            if p.qself.is_none() {
                p.path.segments.last().and_then(|s| env.get(&s.ident.to_string()).copied())
            } else {
                None
            }
        }
        syn::Expr::Unary(u) if matches!(u.op, syn::UnOp::Neg(_)) => eval_expr(&u.expr, env).map(|v| -v),
        syn::Expr::Paren(p) => eval_expr(&p.expr, env),
        syn::Expr::Group(g) => eval_expr(&g.expr, env),
        syn::Expr::Cast(c) => eval_expr(&c.expr, env),
        syn::Expr::Binary(b) => {
            let l = eval_expr(&b.left, env)?;
            let r = eval_expr(&b.right, env)?;
            match b.op {
                syn::BinOp::Add(_) => Some(l.checked_add(r)?),
                syn::BinOp::Sub(_) => Some(l.checked_sub(r)?),
                syn::BinOp::Mul(_) => Some(l.checked_mul(r)?),
                syn::BinOp::BitOr(_) => Some(l | r),
                syn::BinOp::BitAnd(_) => Some(l & r),
                _ => None,
            }
        }
        _ => None,
    }
}

/// Resolve a numeric constant expression, following paths to other constants
/// in the same file or to pre-seeded external constants.
fn resolve_expr(
    expr: &syn::Expr,
    exprs: &BTreeMap<String, &syn::Expr>,
    env: &BTreeMap<String, i128>,
    visiting: &mut BTreeSet<String>,
) -> Option<i128> {
    match expr {
        syn::Expr::Lit(l) => int_lit_value(&l.lit),
        syn::Expr::Path(p) if p.qself.is_none() => {
            let name = p.path.segments.last()?.ident.to_string();
            if let Some(v) = env.get(&name) {
                return Some(*v);
            }
            let e = *exprs.get(&name)?;
            if !visiting.insert(name.clone()) {
                return None;
            }
            let v = resolve_expr(e, exprs, env, visiting);
            visiting.remove(&name);
            v
        }
        syn::Expr::Unary(u) if matches!(u.op, syn::UnOp::Neg(_)) => resolve_expr(&u.expr, exprs, env, visiting).map(|v| -v),
        syn::Expr::Paren(p) => resolve_expr(&p.expr, exprs, env, visiting),
        syn::Expr::Group(g) => resolve_expr(&g.expr, exprs, env, visiting),
        syn::Expr::Cast(c) => resolve_expr(&c.expr, exprs, env, visiting),
        _ => None,
    }
}

fn str_slice_array<'a>(expr: &'a syn::Expr) -> Option<&'a syn::ExprArray> {
    match expr {
        syn::Expr::Reference(r) => str_slice_array(&r.expr),
        syn::Expr::Array(a) => Some(a),
        syn::Expr::Group(g) => str_slice_array(&g.expr),
        syn::Expr::Paren(p) => str_slice_array(&p.expr),
        _ => None,
    }
}

fn str_elem(expr: &syn::Expr) -> Option<String> {
    match expr {
        syn::Expr::Lit(el) => match &el.lit {
            syn::Lit::Str(s) => Some(s.value()),
            _ => None,
        },
        syn::Expr::Group(g) => str_elem(&g.expr),
        syn::Expr::Paren(p) => str_elem(&p.expr),
        _ => None,
    }
}

fn option_str_elem(expr: &syn::Expr) -> Result<Option<String>, String> {
    match expr {
        syn::Expr::Path(p) if p.qself.is_none() && p.path.is_ident("None") => Ok(None),
        syn::Expr::Call(c) => {
            let is_some = match &*c.func {
                syn::Expr::Path(p) => p.path.is_ident("Some"),
                _ => false,
            };
            if !is_some || c.args.len() != 1 {
                return Err(format!("unsupported STOCK_ACTIONS element: {}", toks(expr)));
            }
            str_elem(c.args.first().unwrap())
                .map(Some)
                .ok_or_else(|| format!("unsupported STOCK_ACTIONS Some(..) payload: {}", toks(expr)))
        }
        syn::Expr::Group(g) => option_str_elem(&g.expr),
        other => Err(format!("unsupported STOCK_ACTIONS element: {}", toks(other))),
    }
}

// ---------------------------------------------------------------------------
// Registries
// ---------------------------------------------------------------------------

struct HostGetRow {
    id: i64,
    backing: &'static str,
    line: usize,
}

fn event_expr_path(expr: &syn::Expr, name: &str) -> bool {
    match expr {
        syn::Expr::Path(p) => p.qself.is_none() && p.path.is_ident(name),
        syn::Expr::Paren(p) => event_expr_path(&p.expr, name),
        syn::Expr::Group(g) => event_expr_path(&g.expr, name),
        _ => false,
    }
}

fn pat_ids(pat: &syn::Pat, line: usize, out: &mut Vec<i64>) -> Result<(), String> {
    match pat {
        syn::Pat::Lit(pl) => {
            let v = int_lit_value(&pl.lit).ok_or_else(|| format!("unsupported literal pattern: {}", toks(pat)))?;
            out.push(v as i64);
            Ok(())
        }
        syn::Pat::Range(pr) => {
            let start = match pr.start.as_deref() {
                Some(e) => eval_expr(e, &BTreeMap::new()).ok_or_else(|| format!("unsupported range start: {}", toks(pr)))? as i64,
                None => return Err(format!("unsupported open range pattern at line {line}: {}", toks(pr))),
            };
            let end = match pr.end.as_deref() {
                Some(e) => eval_expr(e, &BTreeMap::new()).ok_or_else(|| format!("unsupported range end: {}", toks(pr)))? as i64,
                None => return Err(format!("unsupported open range pattern at line {line}: {}", toks(pr))),
            };
            let inclusive = matches!(pr.limits, syn::RangeLimits::Closed(_));
            let last = if inclusive { end } else { end - 1 };
            if last < start || last - start > 4096 {
                return Err(format!("unsupported host_get range {start}..={last} at line {line}"));
            }
            for id in start..=last {
                out.push(id);
            }
            Ok(())
        }
        syn::Pat::Or(o) => {
            for case in &o.cases {
                pat_ids(case, line, out)?;
            }
            Ok(())
        }
        syn::Pat::Paren(p) => pat_ids(&p.pat, line, out),
        syn::Pat::Wild(_) => Ok(()),
        other => Err(format!("unsupported host_get match pattern at line {line}: {}", toks(other))),
    }
}

/// `host_get` accepted IDs are recovered syntactically from the `match
/// property { .. }` arms (integer literals, `|` alternatives and inclusive
/// ranges), plus the house-`Money` special case guarded by
/// `HOST_PROPERTY_MONEY` before the match.  Arms whose body calls
/// `read_sim_property` are the Reader-delegated backing; all others are
/// direct.
fn extract_host_get(file: &syn::File, src: &str, repo_path: &str) -> Result<Vec<HostGetRow>, String> {
    let func = file
        .items
        .iter()
        .find_map(|it| match it {
            syn::Item::Fn(f) if f.sig.ident == "host_get" => Some(f),
            _ => None,
        })
        .ok_or_else(|| format!("{repo_path}: `host_get` function not found"))?;
    let mut found_match: Option<&syn::ExprMatch> = None;
    for stmt in &func.block.stmts {
        if let syn::Stmt::Local(l) = stmt {
            if let Some(init) = &l.init {
                if let syn::Expr::Match(em) = &*init.expr {
                    if event_expr_path(&em.expr, "property") {
                        found_match = Some(em);
                        break;
                    }
                }
            }
        }
    }
    let em = found_match.ok_or_else(|| format!("{repo_path}: `match property` in host_get not found"))?;
    let mut rows: Vec<HostGetRow> = Vec::new();
    for arm in &em.arms {
        if arm.guard.is_some() {
            return Err(format!("{repo_path}: unsupported guard on host_get arm at line {}", arm.pat.span().start().line));
        }
        let line = arm.pat.span().start().line;
        let mut ids = Vec::new();
        pat_ids(&arm.pat, line, &mut ids)?;
        if ids.is_empty() {
            continue;
        }
        let body = toks(&arm.body);
        let backing: &'static str = if body.contains("read_sim_property") { "reader" } else { "direct" };
        for id in ids {
            rows.push(HostGetRow { id, backing, line });
        }
    }
    let money = const_item(file, "HOST_PROPERTY_MONEY")
        .and_then(|c| eval_expr(&c.expr, &BTreeMap::new()))
        .map(|v| v as i64);
    if let Some(money_id) = money {
        if !rows.iter().any(|r| r.id == money_id) && toks(&func.block).contains("HOST_PROPERTY_MONEY") {
            let line = src
                .lines()
                .enumerate()
                .find(|(_, l)| l.contains("if property == HOST_PROPERTY_MONEY"))
                .map(|(i, _)| i + 1)
                .unwrap_or_else(|| func.sig.ident.span().start().line);
            rows.push(HostGetRow { id: money_id, backing: "money-special", line });
        }
    }
    rows.sort_by_key(|r| r.id);
    for w in rows.windows(2) {
        if w[0].id == w[1].id {
            return Err(format!("{repo_path}: host_get accepts id {} more than once", w[0].id));
        }
    }
    Ok(rows)
}

struct ExecRow {
    id: i64,
    line: usize,
}

/// Resolve `const ATOMIC: [i32; N] = [..]` in ext_modules/actions.rs.  Array
/// elements may be integer literals or paths to numeric consts in the same
/// file (`FIRE_WEAPON`, `VIOLET_WALLS`, ..) or to wasm-ext trigger consts
/// (`ACTION_SET_VAR`, `ACTION_RAISE_EVENT`).
fn extract_exec_allowlist(actions_file: &syn::File, triggers_file: &syn::File, repo_path: &str) -> Result<Vec<ExecRow>, String> {
    let mut env: BTreeMap<String, i128> = BTreeMap::new();
    for it in &triggers_file.items {
        if let syn::Item::Const(c) = it {
            if let Some(v) = eval_expr(&c.expr, &env) {
                env.insert(c.ident.to_string(), v);
            }
        }
    }
    let mut exprs: BTreeMap<String, &syn::Expr> = BTreeMap::new();
    for it in &actions_file.items {
        if let syn::Item::Const(c) = it {
            exprs.insert(c.ident.to_string(), &c.expr);
        }
    }
    let arr = match &*const_item(actions_file, "ATOMIC")
        .ok_or_else(|| format!("{repo_path}: `ATOMIC` allowlist const not found"))?
        .expr
    {
        syn::Expr::Array(a) => a,
        other => return Err(format!("{repo_path}: ATOMIC is not an array literal: {}", toks(other))),
    };
    let mut rows = Vec::new();
    for elem in &arr.elems {
        let line = elem.span().start().line;
        let id = match elem {
            syn::Expr::Lit(l) => int_lit_value(&l.lit).ok_or_else(|| format!("{repo_path}: unsupported ATOMIC element at line {line}"))? as i64,
            syn::Expr::Path(_) => {
                let mut visiting = BTreeSet::new();
                resolve_expr(elem, &exprs, &env, &mut visiting)
                    .ok_or_else(|| format!("{repo_path}: cannot resolve ATOMIC element {} at line {line}", toks(elem)))?
                    as i64
            }
            other => return Err(format!("{repo_path}: unsupported ATOMIC element at line {line}: {}", toks(other))),
        };
        rows.push(ExecRow { id, line });
    }
    rows.sort_by_key(|r| r.id);
    for w in rows.windows(2) {
        if w[0].id == w[1].id {
            return Err(format!("{repo_path}: duplicate id {} in ATOMIC allowlist", w[0].id));
        }
    }
    Ok(rows)
}

fn abi_consts<'a>(abi: &'a Value, key: &str) -> Result<&'a Vec<Value>, String> {
    abi.pointer(&format!("/constants/{key}/consts"))
        .and_then(|v| v.as_array())
        .ok_or_else(|| format!("specs/abi/native-abi.v1.json: /constants/{key}/consts is not an array"))
}

fn json_int_field(v: &Value, field: &str, ctx: &str) -> Result<i64, String> {
    v.get(field)
        .and_then(|x| x.as_i64())
        .ok_or_else(|| format!("{ctx}: missing integer field `{field}`"))
}

fn json_str_field<'a>(v: &'a Value, field: &str, ctx: &str) -> Result<&'a str, String> {
    v.get(field)
        .and_then(|x| x.as_str())
        .ok_or_else(|| format!("{ctx}: missing string field `{field}`"))
}

struct RegOutcome {
    registries: Map<String, Value>,
    counts: Value,
    conflicts: Vec<Value>,
}

fn extract_registries(ctx: &mut Ctx) -> Result<RegOutcome, String> {
    // --- Rust registry files -------------------------------------------------
    let prop_rel = "wasm-ext/src/lib.rs";
    let prop_repo = format!("{}/{}", ctx.oreo_name, prop_rel);
    let prop_src = ctx.load_oreo(prop_rel)?;
    let prop_ast = parse_ast(&prop_repo, &prop_src)?;

    let action_rel = "wasm-ext/src/action_kinds.rs";
    let action_repo = format!("{}/{}", ctx.oreo_name, action_rel);
    let action_src = ctx.load_oreo(action_rel)?;
    let action_ast = parse_ast(&action_repo, &action_src)?;

    let em_rel = "src/sim/ext_modules.rs";
    let em_repo = format!("{}/{}", ctx.oreo_name, em_rel);
    let em_src = ctx.load_oreo(em_rel)?;
    let em_ast = parse_ast(&em_repo, &em_src)?;

    let acts_rel = "src/sim/ext_modules/actions.rs";
    let acts_repo = format!("{}/{}", ctx.oreo_name, acts_rel);
    let acts_src = ctx.load_oreo(acts_rel)?;
    let acts_ast = parse_ast(&acts_repo, &acts_src)?;

    let trig_rel = "wasm-ext/src/triggers.rs";
    let trig_repo = format!("{}/{}", ctx.oreo_name, trig_rel);
    let trig_src = ctx.load_oreo(trig_rel)?;
    let trig_ast = parse_ast(&trig_repo, &trig_src)?;

    let native_rel = "src/sim/ext_native.rs";
    let native_repo = format!("{}/{}", ctx.oreo_name, native_rel);
    let native_src = ctx.load_oreo(native_rel)?;
    let native_ast = parse_ast(&native_repo, &native_src)?;

    // PROPERTIES: positional ID = index.
    let prop_c = const_item(&prop_ast, "PROPERTIES").ok_or_else(|| format!("{prop_repo}: `PROPERTIES` const not found"))?;
    let prop_arr = str_slice_array(&prop_c.expr).ok_or_else(|| format!("{prop_repo}: `PROPERTIES` is not a string slice literal"))?;
    let prop_const_line = prop_c.ident.span().start().line;
    let mut props: Vec<(i64, String, usize)> = Vec::new();
    for (i, e) in prop_arr.elems.iter().enumerate() {
        let name = str_elem(e).ok_or_else(|| format!("{prop_repo}: PROPERTIES[{i}] is not a string literal"))?;
        props.push((i as i64, name, e.span().start().line));
    }
    let mut prop_name_by_id: BTreeMap<i64, String> = BTreeMap::new();
    let mut prop_id_by_name: BTreeMap<String, i64> = BTreeMap::new();
    for (id, name, _) in &props {
        if prop_name_by_id.insert(*id, name.clone()).is_some() {
            return Err(format!("{prop_repo}: duplicate PROPERTIES id {id}"));
        }
        if prop_id_by_name.insert(name.clone(), *id).is_some() {
            return Err(format!("{prop_repo}: duplicate PROPERTIES name `{name}`"));
        }
    }

    // READABLE allowlist (ext_modules.rs).
    let readable_c = const_item(&em_ast, "READABLE").ok_or_else(|| format!("{em_repo}: `READABLE` const not found"))?;
    let readable_arr = str_slice_array(&readable_c.expr).ok_or_else(|| format!("{em_repo}: `READABLE` is not a string slice literal"))?;
    let mut readable_names: BTreeSet<String> = BTreeSet::new();
    for (i, e) in readable_arr.elems.iter().enumerate() {
        let name = str_elem(e).ok_or_else(|| format!("{em_repo}: READABLE[{i}] is not a string literal"))?;
        if !readable_names.insert(name.clone()) {
            return Err(format!("{em_repo}: duplicate READABLE name `{name}`"));
        }
    }
    let readable_unresolved: Vec<String> = readable_names.iter().filter(|n| !prop_id_by_name.contains_key(*n)).cloned().collect();

    // MODIFIABLE range (ext_modules.rs): (first, last) names into PROPERTIES.
    let mod_c = const_item(&em_ast, "MODIFIABLE").ok_or_else(|| format!("{em_repo}: `MODIFIABLE` const not found"))?;
    let (mod_first, mod_last) = match &*mod_c.expr {
        syn::Expr::Tuple(t) if t.elems.len() == 2 => {
            let a = str_elem(t.elems.first().unwrap()).ok_or_else(|| format!("{em_repo}: MODIFIABLE.0 is not a string"))?;
            let b = str_elem(t.elems.last().unwrap()).ok_or_else(|| format!("{em_repo}: MODIFIABLE.1 is not a string"))?;
            (a, b)
        }
        syn::Expr::Group(g) => match &*g.expr {
            syn::Expr::Tuple(t) if t.elems.len() == 2 => {
                let a = str_elem(t.elems.first().unwrap()).ok_or_else(|| format!("{em_repo}: MODIFIABLE.0 is not a string"))?;
                let b = str_elem(t.elems.last().unwrap()).ok_or_else(|| format!("{em_repo}: MODIFIABLE.1 is not a string"))?;
                (a, b)
            }
            other => return Err(format!("{em_repo}: unsupported MODIFIABLE literal: {}", toks(other))),
        },
        other => return Err(format!("{em_repo}: unsupported MODIFIABLE literal: {}", toks(other))),
    };
    let mod_start = *prop_id_by_name.get(&mod_first).ok_or_else(|| format!("{em_repo}: MODIFIABLE start `{mod_first}` is not in PROPERTIES"))?;
    let mod_end = *prop_id_by_name.get(&mod_last).ok_or_else(|| format!("{em_repo}: MODIFIABLE end `{mod_last}` is not in PROPERTIES"))?;
    if mod_end < mod_start {
        return Err(format!("{em_repo}: MODIFIABLE range is inverted ({mod_start}..={mod_end})"));
    }
    let modifiable_ids: BTreeSet<i64> = (mod_start..=mod_end).collect();

    let mut reader_rows: Vec<Value> = Vec::new();
    for (id, name, _line) in &props {
        reader_rows.push(obj(vec![
            ("name", json!(name)),
            ("id", json!(id)),
            ("readable", json!(readable_names.contains(name))),
            ("modifiable", json!(modifiable_ids.contains(id))),
            ("surface", json!("wasm-ext")),
            ("namespace", json!("PROPERTIES")),
            ("origin", json!(format!("{prop_repo}:{prop_const_line}"))),
        ]));
    }
    reader_rows.sort_by_key(|r| r["id"].as_i64().unwrap_or(0));

    // Actions: STOCK_ACTIONS, FIRST_ATOMIC_ACTION, ATOMIC_ACTIONS.
    let stock_c = const_item(&action_ast, "STOCK_ACTIONS").ok_or_else(|| format!("{action_repo}: `STOCK_ACTIONS` const not found"))?;
    let stock_arr = match &*stock_c.expr {
        syn::Expr::Array(a) => a,
        other => return Err(format!("{action_repo}: STOCK_ACTIONS is not an array literal: {}", toks(other))),
    };
    let mut stock_rows: Vec<Value> = Vec::new();
    let mut stock_slots: u64 = 0;
    let mut stock_unnamed_ids: Vec<i64> = Vec::new();
    let mut wasm_stock_by_id: BTreeMap<i64, String> = BTreeMap::new();
    for (i, e) in stock_arr.elems.iter().enumerate() {
        stock_slots += 1;
        let id = i as i64;
        match option_str_elem(e)? {
            Some(name) => {
                wasm_stock_by_id.insert(id, name.clone());
                stock_rows.push(obj(vec![
                    ("name", json!(name)),
                    ("id", json!(id)),
                    ("set", json!("stock")),
                    ("surface", json!("wasm-ext")),
                    ("namespace", json!("STOCK_ACTIONS")),
                    ("origin", json!(format!("{action_repo}:{}", e.span().start().line))),
                ]));
            }
            None => stock_unnamed_ids.push(id),
        }
    }
    let first_atomic_c = const_item(&action_ast, "FIRST_ATOMIC_ACTION").ok_or_else(|| format!("{action_repo}: `FIRST_ATOMIC_ACTION` not found"))?;
    let first_atomic = eval_expr(&first_atomic_c.expr, &BTreeMap::new()).ok_or_else(|| format!("{action_repo}: FIRST_ATOMIC_ACTION is not a numeric literal"))? as i64;
    let atomic_c = const_item(&action_ast, "ATOMIC_ACTIONS").ok_or_else(|| format!("{action_repo}: `ATOMIC_ACTIONS` not found"))?;
    let atomic_arr = str_slice_array(&atomic_c.expr).ok_or_else(|| format!("{action_repo}: ATOMIC_ACTIONS is not a string slice literal"))?;
    let mut atomic_rows: Vec<Value> = Vec::new();
    let mut wasm_atomic_by_id: BTreeMap<i64, String> = BTreeMap::new();
    for (i, e) in atomic_arr.elems.iter().enumerate() {
        let name = str_elem(e).ok_or_else(|| format!("{action_repo}: ATOMIC_ACTIONS[{i}] is not a string literal"))?;
        let id = first_atomic + i as i64;
        wasm_atomic_by_id.insert(id, name.clone());
        atomic_rows.push(obj(vec![
            ("name", json!(name)),
            ("id", json!(id)),
            ("set", json!("atomic")),
            ("surface", json!("wasm-ext")),
            ("namespace", json!("ATOMIC_ACTIONS")),
            ("origin", json!(format!("{action_repo}:{}", e.span().start().line))),
        ]));
    }
    let mut action_rows = stock_rows;
    action_rows.extend(atomic_rows);
    action_rows.sort_by_key(|r| r["id"].as_i64().unwrap_or(0));

    // ext_modules atomic execution allowlist.
    let exec = extract_exec_allowlist(&acts_ast, &trig_ast, &acts_repo)?;
    let mut exec_rows: Vec<Value> = Vec::new();
    let mut exec_ids: BTreeSet<i64> = BTreeSet::new();
    for r in &exec {
        exec_ids.insert(r.id);
        exec_rows.push(obj(vec![
            ("id", json!(r.id)),
            ("name", match wasm_atomic_by_id.get(&r.id) {
                Some(n) => json!(n),
                None => Value::Null,
            }),
            ("surface", json!("ext-modules-exec")),
            ("namespace", json!("ext_modules::actions::ATOMIC")),
            ("origin", json!(format!("{acts_repo}:{}", r.line))),
        ]));
    }
    exec_rows.sort_by_key(|r| r["id"].as_i64().unwrap_or(0));

    // Native host_get accepted IDs.
    let host_rows = extract_host_get(&native_ast, &native_src, &native_repo)?;
    let host_by_id: BTreeMap<i64, &HostGetRow> = host_rows.iter().map(|r| (r.id, r)).collect();

    // --- ABI JSON ------------------------------------------------------------
    let abi_src = ctx.load_repo("specs/abi/native-abi.v1.json")?;
    let abi: Value = serde_json::from_str(&abi_src).map_err(|e| format!("specs/abi/native-abi.v1.json: {e}"))?;
    let abi_prop_consts = abi_consts(&abi, "OreoProperty")?;
    let mut abi_prop_by_id: BTreeMap<i64, String> = BTreeMap::new();
    for (i, c) in abi_prop_consts.iter().enumerate() {
        let cctx = format!("OreoProperty[{i}]");
        let name = json_str_field(c, "name", &cctx)?.to_string();
        let expr = json_str_field(c, "expr", &cctx)?;
        let id = parse_i64_expr(expr).ok_or_else(|| format!("OreoProperty `{name}`: expr `{expr}` is not an integer literal"))?;
        if abi_prop_by_id.insert(id, name.clone()).is_some() {
            return Err(format!("OreoProperty: duplicate id {id}"));
        }
    }
    let mut native_prop_rows: Vec<Value> = Vec::new();
    for (i, c) in abi_prop_consts.iter().enumerate() {
        let cctx = format!("OreoProperty[{i}]");
        let name = json_str_field(c, "name", &cctx)?.to_string();
        let id = parse_i64_expr(json_str_field(c, "expr", &cctx)?).unwrap();
        let host_get = match host_by_id.get(&id) {
            Some(r) => json!(r.backing),
            None => Value::Null,
        };
        native_prop_rows.push(obj(vec![
            ("name", json!(name)),
            ("id", json!(id)),
            ("host_get", host_get),
            ("wasm_name", match prop_name_by_id.get(&id) {
                Some(n) => json!(n),
                None => Value::Null,
            }),
            ("surface", json!("native-abi")),
            ("namespace", json!("OreoProperty")),
            ("origin", json!("specs/abi/native-abi.v1.json#constants.OreoProperty")),
        ]));
    }
    native_prop_rows.sort_by_key(|r| r["id"].as_i64().unwrap_or(0));

    let mut native_host_rows: Vec<Value> = Vec::new();
    for r in &host_rows {
        let abi_name = abi_prop_by_id.get(&r.id).cloned();
        let wasm_name = prop_name_by_id.get(&r.id).cloned();
        let display = abi_name.clone().or_else(|| wasm_name.clone());
        native_host_rows.push(obj(vec![
            ("id", json!(r.id)),
            ("name", match display {
                Some(n) => json!(n),
                None => Value::Null,
            }),
            ("abi_name", match &abi_name {
                Some(n) => json!(n),
                None => Value::Null,
            }),
            ("wasm_name", match &wasm_name {
                Some(n) => json!(n),
                None => Value::Null,
            }),
            ("backing", json!(r.backing)),
            ("surface", json!("native-host-get")),
            ("namespace", json!("host_get")),
            ("origin", json!(format!("{native_repo}:{}", r.line))),
        ]));
    }

    let abi_action_consts = abi_consts(&abi, "OreoAction")?;
    let mut abi_action_by_id: BTreeMap<i64, String> = BTreeMap::new();
    let mut abi_action_rows: Vec<Value> = Vec::new();
    for (i, c) in abi_action_consts.iter().enumerate() {
        let cctx = format!("OreoAction[{i}]");
        let name = json_str_field(c, "name", &cctx)?.to_string();
        let expr = json_str_field(c, "expr", &cctx)?;
        let id = parse_i64_expr(expr).ok_or_else(|| format!("OreoAction `{name}`: expr `{expr}` is not an integer literal"))?;
        if let Some(prev) = abi_action_by_id.insert(id, name.clone()) {
            return Err(format!("OreoAction: id {id} used by both `{prev}` and `{name}`"));
        }
        abi_action_rows.push(obj(vec![
            ("name", json!(name)),
            ("id", json!(id)),
            ("surface", json!("native-abi")),
            ("namespace", json!("OreoAction")),
            ("origin", json!("specs/abi/native-abi.v1.json#constants.OreoAction")),
        ]));
    }
    abi_action_rows.sort_by_key(|r| r["id"].as_i64().unwrap_or(0));

    let abi_abi_consts = abi_consts(&abi, "OreoAbi")?;
    let mut abi_hook_by_id: BTreeMap<i64, String> = BTreeMap::new();
    let mut event_rows: Vec<Value> = Vec::new();
    for (i, c) in abi_abi_consts.iter().enumerate() {
        let cctx = format!("OreoAbi[{i}]");
        let raw_name = json_str_field(c, "name", &cctx)?;
        let Some(hook_name) = raw_name.strip_prefix("Hook") else { continue };
        let expr = json_str_field(c, "expr", &cctx)?;
        let Some(id) = parse_i64_expr(expr) else { continue };
        if id <= 0 {
            continue;
        }
        if let Some(prev) = abi_hook_by_id.insert(id, hook_name.to_string()) {
            return Err(format!("OreoAbi: hook id {id} used by both `{prev}` and `{hook_name}`"));
        }
        event_rows.push(obj(vec![
            ("name", json!(hook_name)),
            ("abi_name", json!(raw_name)),
            ("id", json!(id)),
            ("set", json!("abi-hook")),
            ("surface", json!("native-abi")),
            ("namespace", json!("OreoAbi")),
            ("origin", json!("specs/abi/native-abi.v1.json#constants.OreoAbi")),
        ]));
    }
    event_rows.sort_by_key(|r| r["id"].as_i64().unwrap_or(0));

    // --- ReadModel operation-model spec --------------------------------------
    let om_src = ctx.load_repo("specs/readmodel/operation-model.v1.json")?;
    let om: Value = serde_json::from_str(&om_src).map_err(|e| format!("specs/readmodel/operation-model.v1.json: {e}"))?;
    let om_ops = om.get("operations").and_then(|v| v.as_array()).ok_or("operation-model.v1.json: missing operations array")?;
    let mut readmodel_op_rows: Vec<Value> = Vec::new();
    let mut readmodel_op_by_id: BTreeMap<i64, (String, String)> = BTreeMap::new();
    let mut rm_class_counts: BTreeMap<String, u64> = BTreeMap::new();
    for (i, op) in om_ops.iter().enumerate() {
        let cctx = format!("operation-model.v1.json operations[{i}]");
        let name = json_str_field(op, "name", &cctx)?.to_string();
        let id = json_int_field(op, "id", &cctx)?;
        let class = json_str_field(op, "class", &cctx)?.to_string();
        *rm_class_counts.entry(class.clone()).or_insert(0) += 1;
        readmodel_op_by_id.insert(id, (name.clone(), class.clone()));
        readmodel_op_rows.push(obj(vec![
            ("name", json!(name)),
            ("id", json!(id)),
            ("class", json!(class)),
            ("surface", json!("readmodel")),
            ("namespace", json!("specs/readmodel/operation-model.v1.json#operations")),
            ("origin", json!(format!("specs/readmodel/operation-model.v1.json#operations/{id}"))),
        ]));
    }
    readmodel_op_rows.sort_by_key(|r| (r["id"].as_i64().unwrap_or(0), r["name"].as_str().unwrap_or("").to_string()));
    let om_hooks = om.get("hooks").and_then(|v| v.as_array()).ok_or("operation-model.v1.json: missing hooks array")?;
    let mut readmodel_hook_rows: Vec<Value> = Vec::new();
    let mut readmodel_hook_by_id: BTreeMap<i64, String> = BTreeMap::new();
    for (i, h) in om_hooks.iter().enumerate() {
        let cctx = format!("operation-model.v1.json hooks[{i}]");
        let name = json_str_field(h, "name", &cctx)?.to_string();
        let id = json_int_field(h, "id", &cctx)?;
        let kind = json_str_field(h, "kind", &cctx)?.to_string();
        let category = json_str_field(h, "category", &cctx)?.to_string();
        readmodel_hook_by_id.insert(id, name.clone());
        readmodel_hook_rows.push(obj(vec![
            ("name", json!(name)),
            ("id", json!(id)),
            ("kind", json!(kind)),
            ("category", json!(category)),
            ("set", json!("readmodel-hook")),
            ("surface", json!("readmodel")),
            ("namespace", json!("specs/readmodel/operation-model.v1.json#hooks")),
            ("origin", json!(format!("specs/readmodel/operation-model.v1.json#hooks/{id}"))),
        ]));
    }
    readmodel_hook_rows.sort_by_key(|r| r["id"].as_i64().unwrap_or(0));

    // --- Counts --------------------------------------------------------------
    let rd_total = reader_rows.len() as u64;
    let rd_readable = reader_rows.iter().filter(|r| r["readable"] == true).count() as u64;
    let rd_modifiable = reader_rows.iter().filter(|r| r["modifiable"] == true).count() as u64;
    let direct_n = host_rows.iter().filter(|r| r.backing == "direct").count() as u64;
    let reader_n = host_rows.iter().filter(|r| r.backing == "reader").count() as u64;
    let money_n = host_rows.iter().filter(|r| r.backing == "money-special").count() as u64;
    let abi_named_host = host_rows.iter().filter(|r| abi_prop_by_id.contains_key(&r.id)).count() as u64;
    let host_only = host_rows.len() as u64 - abi_named_host;
    let stock_named = wasm_stock_by_id.len() as u64;
    let wasm_total = action_rows.len() as u64;
    let mut reg_counts = Map::new();
    reg_counts.insert(
        "reader_properties".into(),
        obj(vec![
            ("total", json!(rd_total)),
            ("readable", json!(rd_readable)),
            ("modifiable", json!(rd_modifiable)),
            ("modifiable_range", json!([mod_start, mod_end])),
            ("readable_unresolved", json!(readable_unresolved.len())),
        ]),
    );
    reg_counts.insert(
        "native_properties".into(),
        obj(vec![
            ("abi_total", json!(native_prop_rows.len())),
            ("host_get_accepted_abi", json!(abi_named_host)),
            ("host_get_null", json!(native_prop_rows.len() as u64 - abi_named_host)),
        ]),
    );
    reg_counts.insert(
        "native_host_get".into(),
        obj(vec![
            ("accepted", json!(host_rows.len())),
            ("direct", json!(direct_n)),
            ("reader", json!(reader_n)),
            ("money_special", json!(money_n)),
            ("abi_named", json!(abi_named_host)),
            ("host_only", json!(host_only)),
        ]),
    );
    reg_counts.insert(
        "actions".into(),
        obj(vec![
            ("stock_slots", json!(stock_slots)),
            ("stock_named", json!(stock_named)),
            ("stock_unnamed", json!(stock_unnamed_ids.len())),
            ("stock_unnamed_ids", json!(stock_unnamed_ids)),
            ("atomic", json!(atomic_rows_count(&wasm_atomic_by_id))),
            ("wasm_total", json!(wasm_total)),
        ]),
    );
    reg_counts.insert("native_actions".into(), obj(vec![("abi_total", json!(abi_action_rows.len()))]));
    reg_counts.insert("exec_allowlist".into(), obj(vec![("total", json!(exec_rows.len()))]));
    reg_counts.insert("events".into(), obj(vec![("abi_hooks", json!(event_rows.len()))]));
    reg_counts.insert("readmodel_hooks".into(), obj(vec![("total", json!(readmodel_hook_rows.len()))]));
    reg_counts.insert(
        "readmodel_operations".into(),
        obj(vec![
            ("total", json!(readmodel_op_rows.len())),
            ("by_class", {
                let mut m = Map::new();
                for (k, v) in &rm_class_counts {
                    m.insert(k.clone(), json!(v));
                }
                Value::Object(m)
            }),
        ]),
    );

    // --- Conflicts (cross-surface, never merging by numeric ID) --------------
    let mut conflicts: Vec<Value> = Vec::new();
    let raw = format!("{prop_repo}:{prop_const_line}");
    let abi_origin = "specs/abi/native-abi.v1.json#constants/OreoProperty";

    // Property id/name collisions between wasm-ext PROPERTIES and ABI OreoProperty.
    for (id, abi_name) in &abi_prop_by_id {
        if let Some(wasm_name) = prop_name_by_id.get(id) {
            if wasm_name != abi_name {
                conflicts.push(obj(vec![
                    ("kind", json!("property-id-collision")),
                    ("id", json!(id)),
                    ("name", json!(abi_name)),
                    ("surfaces", json!(["native-abi", "wasm-ext"])),
                    ("names", json!({"native-abi": abi_name, "wasm-ext": wasm_name})),
                    ("detail", json!(format!("Numeric property id {id} has different names on different surfaces: native ABI OreoProperty `{abi_name}` vs wasm-ext PROPERTIES `{wasm_name}`. Never merge property rows by id; keep surface/namespace on every row."))),
                    ("evidence", json!([abi_origin, raw])),
                ]));
            }
        }
    }
    // ABI constants not accepted by the native host_get switch.
    for (id, abi_name) in &abi_prop_by_id {
        if !host_by_id.contains_key(id) {
            conflicts.push(obj(vec![
                ("kind", json!("abi-property-not-native-readable")),
                ("id", json!(id)),
                ("name", json!(abi_name)),
                ("surfaces", json!(["native-abi", "native-host-get"])),
                ("detail", json!(format!("ABI OreoProperty `{abi_name}` = {id} is not an accepted host_get id (the current native switch falls through to unsupported). Advertised ABI constant is not a readable native property."))),
                ("evidence", json!([abi_origin, format!("{native_repo}:{}", func_line(&native_ast, "host_get").unwrap_or(0))])),
            ]));
        }
    }
    // Native-only read ids: accepted by host_get but absent from wasm PROPERTIES.
    let mut native_only: Vec<i64> = host_rows.iter().filter(|r| !prop_name_by_id.contains_key(&r.id)).map(|r| r.id).collect();
    native_only.sort_unstable();
    let mut native_only_abi_named: Vec<i64> = Vec::new();
    let mut native_only_range: Vec<i64> = Vec::new();
    for id in &native_only {
        if abi_prop_by_id.contains_key(id) {
            native_only_abi_named.push(*id);
        } else {
            native_only_range.push(*id);
        }
    }
    for id in &native_only_abi_named {
        conflicts.push(obj(vec![
            ("kind", json!("native-only-property-id")),
            ("id", json!(id)),
            ("name", json!(abi_prop_by_id.get(id).cloned().unwrap_or_default())),
            ("surfaces", json!(["native-abi", "native-host-get"])),
            ("detail", json!(format!("Native host_get reads id {id} (`{}` from ABI OreoProperty); id is outside the wasm-ext PROPERTIES registry (0..={}). Native-only read.", abi_prop_by_id.get(id).cloned().unwrap_or_default(), prop_name_by_id.keys().max().copied().unwrap_or(0)))),
            ("evidence", json!([abi_origin, native_repo])),
        ]));
    }
    if !native_only_range.is_empty() {
        // Only one contiguous run is expected (PassengerSlotFirst+1 ..= first+count-1).
        let mut runs: Vec<Vec<i64>> = Vec::new();
        for id in &native_only_range {
            match runs.last_mut() {
                Some(run) if *id == *run.last().unwrap() + 1 => run.push(*id),
                _ => runs.push(vec![*id]),
            }
        }
        for run in runs {
            conflicts.push(obj(vec![
                ("kind", json!("native-only-property-range")),
                ("id", json!(run.first().copied().unwrap_or(0))),
                ("ids", json!(run)),
                ("name", Value::Null),
                ("surfaces", json!(["native-host-get"])),
                ("detail", json!(format!("Native host_get accepts {} ids ({}..={}) that are absent from both wasm-ext PROPERTIES and ABI OreoProperty; they are native-only passenger-slot reads and are not named constants in the ABI.", run.len(), run.first().copied().unwrap_or(0), run.last().copied().unwrap_or(0)))),
                ("evidence", json!([native_repo])),
            ]));
        }
    }
    // Money 82: same id and name, different subject/backing.
    if abi_prop_by_id.get(&82).map(|s| s.as_str()) == Some("Money")
        && prop_name_by_id.get(&82).map(|s| s.as_str()) == Some("Money")
        && host_by_id.get(&82).map(|r| r.backing) == Some("money-special")
    {
        conflicts.push(obj(vec![
            ("kind", json!("property-semantics-differ")),
            ("id", json!(82)),
            ("name", json!("Money")),
            ("surfaces", json!(["native-abi", "native-host-get", "wasm-ext"])),
            ("names", json!({"native-abi": "Money", "native-host-get": "Money", "wasm-ext": "Money"})),
            ("detail", json!("Same id and name on all surfaces but different subject: native host_get 82 is a house-scoped special case (packed house reference bit 47 + index, reads house credits, not an entity property); wasm Reader 82 reads Money through its own house-reference decoding. Do not treat native 82 as a generic entity field.")),
            ("evidence", json!([abi_origin, raw, format!("{native_repo}:{}", host_by_id.get(&82).map(|r| r.line).unwrap_or(0))])),
        ]));
    }

    // Action surfaces: 0..149 stock, ATOMIC 1000.., native ABI, exec allowlist, readmodel operations.
    // Gather names per numeric id per surface to report every cross-surface clash.
    let mut names_by_id: BTreeMap<i64, BTreeMap<String, String>> = BTreeMap::new();
    for (id, name) in &wasm_stock_by_id {
        names_by_id.entry(*id).or_default().insert("wasm-ext:stock".to_string(), name.clone());
    }
    for (id, name) in &wasm_atomic_by_id {
        names_by_id.entry(*id).or_default().insert("wasm-ext:atomic".to_string(), name.clone());
    }
    for (id, name) in &abi_action_by_id {
        names_by_id.entry(*id).or_default().insert("native-abi".to_string(), name.clone());
    }
    for (id, name) in &wasm_atomic_by_id {
        if exec_ids.contains(id) {
            names_by_id.entry(*id).or_default().insert("ext-modules-exec".to_string(), name.clone());
        }
    }
    for (id, (name, _class)) in &readmodel_op_by_id {
        // Only ReadModel local deferred actions share the Oreo action id space.
        // Replicated commands (id 1) and read queries (id 2001+) are separate
        // operation namespaces and are not compared with stock/wasm action ids.
        if matches!(om_class(&om, *id).as_deref(), Some("LocalDeferredAction")) {
            names_by_id.entry(*id).or_default().insert("readmodel".to_string(), name.clone());
        }
    }
    let _ = &readmodel_op_rows;
    for (id, names) in &names_by_id {
        let distinct: BTreeSet<&String> = names.values().collect();
        if distinct.len() > 1 {
            let surfaces: Vec<String> = names.iter().filter(|(s, _)| s.as_str() != "wasm-ext:stock").map(|(s, _)| s.clone()).collect();
            conflicts.push(obj(vec![
                ("kind", json!("action-id-name-mismatch")),
                ("id", json!(id)),
                ("names", json!(names)),
                ("surfaces", json!(surfaces)),
                ("detail", json!(format!("Numeric action id {id} carries different names across action surfaces ({}). Each surface is a separate namespace; never merge action rows by numeric id or take a last-writer-wins name.", distinct.iter().map(|s| s.as_str()).collect::<Vec<_>>().join(" / ")))),
                ("evidence", json!([action_repo, "specs/abi/native-abi.v1.json#constants.OreoAction", acts_repo, "specs/readmodel/operation-model.v1.json#operations"])),
            ]));
        }
    }
    // Same action name at different ids across surfaces (Log, Convert).
    let mut ids_by_name: BTreeMap<String, BTreeMap<String, i64>> = BTreeMap::new();
    for (id, name) in &wasm_stock_by_id {
        ids_by_name.entry(name.clone()).or_default().insert("wasm-ext:stock".to_string(), *id);
    }
    for (id, name) in &wasm_atomic_by_id {
        ids_by_name.entry(name.clone()).or_default().insert("wasm-ext:atomic".to_string(), *id);
    }
    for (id, name) in &abi_action_by_id {
        ids_by_name.entry(name.clone()).or_default().insert("native-abi".to_string(), *id);
    }
    for (id, (name, _)) in &readmodel_op_by_id {
        if let Some(class) = om_class(&om, *id) {
            if class == "LocalDeferredAction" {
                ids_by_name.entry(name.clone()).or_default().insert("readmodel".to_string(), *id);
            }
        }
    }
    for (name, ids) in &ids_by_name {
        let distinct: BTreeSet<i64> = ids.values().copied().collect();
        if distinct.len() > 1 {
            conflicts.push(obj(vec![
                ("kind", json!("action-name-id-mismatch")),
                ("name", json!(name)),
                ("ids", json!(ids)),
                ("surfaces", json!(ids.keys().cloned().collect::<Vec<_>>())),
                ("detail", json!(format!("Action name `{name}` resolves to different numeric ids across surfaces ({}). Resolve by surface+name, not by name alone.", distinct.iter().map(|i| i.to_string()).collect::<Vec<_>>().join(" / ")))),
                ("evidence", json!([action_repo, "specs/abi/native-abi.v1.json#constants.OreoAction", "specs/readmodel/operation-model.v1.json#operations"])),
            ]));
        }
    }
    // ABI actions absent from the execution allowlist.
    for (id, name) in &abi_action_by_id {
        if !exec_ids.contains(id) {
            conflicts.push(obj(vec![
                ("kind", json!("abi-action-not-exec-allowed")),
                ("id", json!(id)),
                ("name", json!(name)),
                ("surfaces", json!(["native-abi", "ext-modules-exec"])),
                ("detail", json!(format!("ABI OreoAction `{name}` = {id} has no ext_modules atomic execution allowlist entry."))),
                ("evidence", json!(["specs/abi/native-abi.v1.json#constants.OreoAction", acts_repo])),
            ]));
        }
    }

    // Hooks: ABI OreoAbi Hook* vs ReadModel operation-model hooks.
    for (id, name) in &readmodel_hook_by_id {
        match abi_hook_by_id.get(id) {
            Some(abi_name) if abi_name != name => conflicts.push(obj(vec![
                ("kind", json!("hook-id-name-mismatch")),
                ("id", json!(id)),
                ("names", json!({"native-abi": abi_name, "readmodel": name})),
                ("surfaces", json!(["native-abi", "readmodel"])),
                ("detail", json!(format!("Hook id {id} is `{abi_name}` in ABI OreoAbi but `{name}` in the ReadModel operation model."))),
                ("evidence", json!(["specs/abi/native-abi.v1.json#constants.OreoAbi", "specs/readmodel/operation-model.v1.json#hooks"])),
            ])),
            None => conflicts.push(obj(vec![
                ("kind", json!("readmodel-hook-not-in-abi")),
                ("id", json!(id)),
                ("name", json!(name)),
                ("surfaces", json!(["readmodel", "native-abi"])),
                ("detail", json!(format!("ReadModel hook `{name}` = {id} has no matching ABI OreoAbi Hook* constant."))),
                ("evidence", json!(["specs/readmodel/operation-model.v1.json#hooks", "specs/abi/native-abi.v1.json#constants.OreoAbi"])),
            ])),
            _ => {}
        }
    }
    let missing_hooks: Vec<i64> = abi_hook_by_id.keys().filter(|id| !readmodel_hook_by_id.contains_key(id)).copied().collect();
    if !missing_hooks.is_empty() {
        let mut names = Map::new();
        for id in &missing_hooks {
            names.insert(id.to_string(), json!(abi_hook_by_id.get(id).cloned().unwrap_or_default()));
        }
        let mut ids_named: Vec<String> = missing_hooks.iter().map(|id| format!("{id} {}", abi_hook_by_id.get(id).cloned().unwrap_or_default())).collect();
        ids_named.sort();
        conflicts.push(obj(vec![
            ("kind", json!("abi-hook-not-in-readmodel")),
            ("ids", json!(missing_hooks)),
            ("names", Value::Object(names)),
            ("surfaces", json!(["native-abi", "readmodel"])),
            ("detail", json!(format!("{} ABI OreoAbi Hook* constants have no ReadModel operation-model hook declaration: {}. Raw ABI-discovered only; handler coverage is not established by this inventory.", missing_hooks.len(), ids_named.join(", ")))),
            ("evidence", json!(["specs/abi/native-abi.v1.json#constants.OreoAbi", "specs/readmodel/operation-model.v1.json#hooks"])),
        ]));
    }

    // Deterministic ordering: (kind, numeric id, name).
    conflicts.sort_by(|a, b| {
        let ka = a["kind"].as_str().unwrap_or("");
        let kb = b["kind"].as_str().unwrap_or("");
        ka.cmp(kb)
            .then_with(|| a["id"].as_i64().unwrap_or(-1).cmp(&b["id"].as_i64().unwrap_or(-1)))
            .then_with(|| a["name"].as_str().unwrap_or("").cmp(b["name"].as_str().unwrap_or("")))
            .then_with(|| a["detail"].as_str().unwrap_or("").cmp(b["detail"].as_str().unwrap_or("")))
    });

    let mut registries = Map::new();
    registries.insert("reader_properties".into(), Value::Array(reader_rows));
    registries.insert("native_properties".into(), Value::Array(native_prop_rows));
    registries.insert("actions".into(), Value::Array(action_rows));
    registries.insert("events".into(), Value::Array(event_rows));
    registries.insert("native_host_get".into(), Value::Array(native_host_rows));
    registries.insert("native_actions".into(), Value::Array(abi_action_rows));
    registries.insert("exec_allowlist".into(), Value::Array(exec_rows));
    registries.insert("readmodel_operations".into(), Value::Array(readmodel_op_rows));
    registries.insert("readmodel_hooks".into(), Value::Array(readmodel_hook_rows));

    Ok(RegOutcome { registries, counts: Value::Object(reg_counts), conflicts })
}

fn atomic_rows_count(map: &BTreeMap<i64, String>) -> usize {
    map.len()
}

fn func_line(file: &syn::File, name: &str) -> Option<usize> {
    file.items.iter().find_map(|it| match it {
        syn::Item::Fn(f) if f.sig.ident == name => Some(f.sig.ident.span().start().line),
        _ => None,
    })
}

fn om_class(om: &Value, id: i64) -> Option<String> {
    om.get("operations")
        .and_then(|v| v.as_array())?
        .iter()
        .find(|op| op.get("id").and_then(|x| x.as_i64()) == Some(id))
        .and_then(|op| op.get("class").and_then(|x| x.as_str()))
        .map(|s| s.to_string())
}

// ---------------------------------------------------------------------------
// AST public type/member inventory
// ---------------------------------------------------------------------------

struct AstCollector {
    selected: BTreeMap<String, String>,
    types: Vec<Value>,
    members: Vec<Value>,
    excl: BTreeMap<String, u64>,
}

impl AstCollector {
    fn new() -> Self {
        let mut excl = BTreeMap::new();
        for k in EXCL_KEYS {
            excl.insert((*k).to_string(), 0u64);
        }
        Self { selected: BTreeMap::new(), types: Vec::new(), members: Vec::new(), excl }
    }
}

fn module_path_from_core_rel(rel: &str) -> String {
    let p = rel.strip_prefix("src/").unwrap_or(rel);
    let p = p.strip_suffix(".rs").unwrap_or(p);
    let p = if p == "mod" {
        ""
    } else if let Some(stripped) = p.strip_suffix("/mod") {
        stripped
    } else {
        p
    };
    p.split('/').filter(|s| !s.is_empty()).collect::<Vec<_>>().join("::")
}

fn type_id_for(rel: &str, name: &str) -> String {
    let module = module_path_from_core_rel(rel);
    if module.is_empty() {
        format!("{CORE_CRATE}::{name}")
    } else {
        format!("{CORE_CRATE}::{module}::{name}")
    }
}

fn self_type_name(ty: &syn::Type) -> Option<String> {
    match ty {
        syn::Type::Path(tp) => tp.path.segments.last().map(|s| s.ident.to_string()),
        syn::Type::Reference(r) => self_type_name(&r.elem),
        syn::Type::Paren(p) => self_type_name(&p.elem),
        syn::Type::Group(g) => self_type_name(&g.elem),
        _ => None,
    }
}

fn register_type(
    attrs: &[syn::Attribute],
    vis: &syn::Visibility,
    ident: &syn::Ident,
    generics: &syn::Generics,
    kind: &str,
    repo_path: &str,
    rel: &str,
    col: &mut AstCollector,
) -> Result<Option<(String, String, Option<String>)>, String> {
    let (cfg, is_test) = cfg_info(attrs)?;
    if is_test {
        bump(&mut col.excl, "cfg_test_types");
        return Ok(None);
    }
    if !vis_public(vis) {
        if matches!(vis, syn::Visibility::Restricted(_)) {
            bump(&mut col.excl, "restricted_types");
        } else {
            bump(&mut col.excl, "private_types");
        }
        return Ok(None);
    }
    let name = ident.to_string();
    let id = type_id_for(rel, &name);
    if col.selected.contains_key(&name) {
        return Err(format!("{repo_path}: duplicate selected public type name `{name}` (ids are keyed by type name)"));
    }
    let lc = ident.span().start();
    col.types.push(obj(vec![
        ("id", json!(id)),
        ("name", json!(name)),
        ("kind", json!(kind)),
        ("visibility", json!("public")),
        ("file", json!(repo_path)),
        ("span", json!([lc.line, lc.column])),
        ("doc", json!(doc_of(attrs))),
        ("generics", json!(render_generics(generics))),
        ("cfg", match &cfg {
            Some(c) => json!(c),
            None => Value::Null,
        }),
    ]));
    col.selected.insert(name.clone(), id.clone());
    Ok(Some((name, id, cfg)))
}

#[allow(clippy::too_many_arguments)]
fn emit_field(
    attrs: &[syn::Attribute],
    vis: &syn::Visibility,
    ty: &syn::Type,
    name: &str,
    ident_span: Option<proc_macro2::Span>,
    owner_id: &str,
    owner_name: &str,
    type_cfg: &Option<String>,
    repo_path: &str,
    col: &mut AstCollector,
) -> Result<(), String> {
    let (own_cfg, is_test) = cfg_info(attrs)?;
    if is_test {
        bump(&mut col.excl, "cfg_test_fields");
        return Ok(());
    }
    if !vis_public(vis) {
        if matches!(vis, syn::Visibility::Restricted(_)) {
            bump(&mut col.excl, "restricted_fields");
        } else {
            bump(&mut col.excl, "private_fields");
        }
        return Ok(());
    }
    let cfg = own_cfg.or_else(|| type_cfg.clone());
    let (eligibility, reason) = if cfg.is_some() { ("deferred", Some("cfg-conditional")) } else { ("auto", None) };
    let span = ident_span.unwrap_or_else(|| ty.span()).start();
    col.members.push(obj(vec![
        ("id", json!(format!("{owner_id}#{name}"))),
        ("owner", json!(owner_id)),
        ("owner_name", json!(owner_name)),
        ("name", json!(name)),
        ("kind", json!("field")),
        ("visibility", json!("public")),
        ("receiver", json!("none")),
        ("returns", type_repr(ty)),
        ("params", json!([])),
        ("unsafe", json!(false)),
        ("const", json!(false)),
        ("async", json!(false)),
        ("mutating", json!(false)),
        ("cfg", match &cfg {
            Some(c) => json!(c),
            None => Value::Null,
        }),
        ("doc", json!(doc_of(attrs))),
        ("file", json!(repo_path)),
        ("span", json!([span.line, span.column])),
        ("eligibility", json!(eligibility)),
        ("reason", match reason {
            Some(r) => json!(r),
            None => Value::Null,
        }),
    ]));
    Ok(())
}

fn process_fields(
    fields: &syn::Fields,
    owner_id: &str,
    owner_name: &str,
    type_cfg: &Option<String>,
    repo_path: &str,
    col: &mut AstCollector,
) -> Result<(), String> {
    match fields {
        syn::Fields::Named(named) => {
            for f in &named.named {
                let name = f.ident.as_ref().map(|i| i.to_string()).unwrap_or_default();
                emit_field(&f.attrs, &f.vis, &f.ty, &name, f.ident.as_ref().map(|i| i.span()), owner_id, owner_name, type_cfg, repo_path, col)?;
            }
        }
        syn::Fields::Unnamed(unnamed) => {
            for (i, f) in unnamed.unnamed.iter().enumerate() {
                let name = i.to_string();
                emit_field(&f.attrs, &f.vis, &f.ty, &name, None, owner_id, owner_name, type_cfg, repo_path, col)?;
            }
        }
        syn::Fields::Unit => {}
    }
    Ok(())
}

fn process_variants(
    variants: &syn::punctuated::Punctuated<syn::Variant, syn::Token![,]>,
    owner_id: &str,
    owner_name: &str,
    type_cfg: &Option<String>,
    repo_path: &str,
    col: &mut AstCollector,
) -> Result<(), String> {
    for v in variants {
        let (own_cfg, is_test) = cfg_info(&v.attrs)?;
        if is_test {
            bump(&mut col.excl, "cfg_test_variants");
            continue;
        }
        let name = v.ident.to_string();
        let cfg = own_cfg.or_else(|| type_cfg.clone());
        let (eligibility, reason) = if cfg.is_some() { ("deferred", Some("cfg-conditional")) } else { ("auto", None) };
        let lc = v.ident.span().start();
        let disc = match &v.discriminant {
            Some((_, e)) => json!(render_expr(e)),
            None => Value::Null,
        };
        col.members.push(obj(vec![
            ("id", json!(format!("{owner_id}#{name}"))),
            ("owner", json!(owner_id)),
            ("owner_name", json!(owner_name)),
            ("name", json!(name)),
            ("kind", json!("variant")),
            ("visibility", json!("public")),
            ("receiver", json!("none")),
            ("returns", obj(vec![("kind", json!("other")), ("name", json!(owner_name)), ("display", json!(owner_name))])),
            ("params", json!([])),
            ("unsafe", json!(false)),
            ("const", json!(false)),
            ("async", json!(false)),
            ("mutating", json!(false)),
            ("cfg", match &cfg {
                Some(c) => json!(c),
                None => Value::Null,
            }),
            ("discriminant", disc),
            ("doc", json!(doc_of(&v.attrs))),
            ("file", json!(repo_path)),
            ("span", json!([lc.line, lc.column])),
            ("eligibility", json!(eligibility)),
            ("reason", match reason {
                Some(r) => json!(r),
                None => Value::Null,
            }),
        ]));
    }
    Ok(())
}

fn receiver_info(inputs: &syn::punctuated::Punctuated<syn::FnArg, syn::Token![,]>) -> (String, bool) {
    let Some(first) = inputs.first() else { return ("none".to_string(), false) };
    let syn::FnArg::Receiver(r) = first else { return ("none".to_string(), false) };
    if r.colon_token.is_some() {
        let rendered = render_type(&r.ty);
        let mutating = matches!(&*r.ty, syn::Type::Reference(rf) if rf.mutability.is_some());
        (format!("self: {rendered}"), mutating)
    } else if r.reference.is_some() {
        if r.mutability.is_some() {
            ("&mut self".to_string(), true)
        } else {
            ("&self".to_string(), false)
        }
    } else if r.mutability.is_some() {
        ("mut self".to_string(), true)
    } else {
        ("self".to_string(), false)
    }
}

#[allow(clippy::too_many_arguments)]
fn emit_method(
    attrs: &[syn::Attribute],
    vis: &syn::Visibility,
    sig: &syn::Signature,
    owner_id: &str,
    owner_name: &str,
    parent_cfg: &Option<String>,
    repo_path: &str,
    col: &mut AstCollector,
) -> Result<(), String> {
    let (own_cfg, is_test) = cfg_info(attrs)?;
    if is_test {
        bump(&mut col.excl, "cfg_test_methods");
        return Ok(());
    }
    if !vis_public(vis) {
        if matches!(vis, syn::Visibility::Restricted(_)) {
            bump(&mut col.excl, "restricted_methods");
        } else {
            bump(&mut col.excl, "private_methods");
        }
        return Ok(());
    }
    let cfg = own_cfg.or_else(|| parent_cfg.clone());
    let name = sig.ident.to_string();
    let (receiver, mutating) = receiver_info(&sig.inputs);
    let kind = if receiver == "&self" || receiver == "self" { "getter" } else { "method" };
    let unsafe_flag = sig.unsafety.is_some();
    let is_const = sig.constness.is_some();
    let is_async = sig.asyncness.is_some();
    let reason: Option<&str> = if unsafe_flag {
        Some("unsafe")
    } else if mutating {
        Some("mutating-receiver")
    } else if receiver == "none" {
        Some("associated-function")
    } else if kind == "getter" {
        if cfg.is_some() {
            Some("cfg-conditional")
        } else {
            None
        }
    } else {
        Some("non-read-receiver")
    };
    let eligibility = if reason.is_none() { "auto" } else { "deferred" };
    let mut params: Vec<Value> = Vec::new();
    for arg in sig.inputs.iter().skip(1) {
        match arg {
            syn::FnArg::Typed(pt) => {
                let pname = match &*pt.pat {
                    syn::Pat::Ident(pi) => pi.ident.to_string(),
                    other => toks(other),
                };
                let tr = type_repr(&pt.ty);
                params.push(obj(vec![
                    ("name", json!(pname)),
                    ("type", tr.get("display").cloned().unwrap_or(Value::Null)),
                    ("type_kind", tr.get("kind").cloned().unwrap_or(Value::Null)),
                ]));
            }
            syn::FnArg::Receiver(_) => {
                return Err(format!("{repo_path}: unexpected non-first receiver in `{owner_name}::{name}`"));
            }
        }
    }
    let returns = match &sig.output {
        syn::ReturnType::Default => obj(vec![("kind", json!("unit")), ("name", json!("()")), ("display", json!("()"))]),
        syn::ReturnType::Type(_, ty) => type_repr(ty),
    };
    let lc = sig.ident.span().start();
    col.members.push(obj(vec![
        ("id", json!(format!("{owner_id}#{name}"))),
        ("owner", json!(owner_id)),
        ("owner_name", json!(owner_name)),
        ("name", json!(name)),
        ("kind", json!(kind)),
        ("visibility", json!("public")),
        ("receiver", json!(receiver)),
        ("returns", returns),
        ("params", Value::Array(params)),
        ("unsafe", json!(unsafe_flag)),
        ("const", json!(is_const)),
        ("async", json!(is_async)),
        ("mutating", json!(mutating)),
        ("cfg", match &cfg {
            Some(c) => json!(c),
            None => Value::Null,
        }),
        ("doc", json!(doc_of(attrs))),
        ("file", json!(repo_path)),
        ("span", json!([lc.line, lc.column])),
        ("eligibility", json!(eligibility)),
        ("reason", match reason {
            Some(r) => json!(r),
            None => Value::Null,
        }),
    ]));
    Ok(())
}

fn process_impls(repo_path: &str, ast: &syn::File, col: &mut AstCollector) -> Result<(), String> {
    for item in &ast.items {
        let syn::Item::Impl(im) = item else { continue };
        let Some(name) = self_type_name(&im.self_ty) else { continue };
        if !col.selected.contains_key(&name) {
            continue;
        }
        if im.trait_.is_some() {
            bump(&mut col.excl, "trait_impls");
            for it in &im.items {
                if matches!(it, syn::ImplItem::Fn(_)) {
                    bump(&mut col.excl, "trait_impl_methods");
                }
            }
            continue;
        }
        let owner_id = col.selected.get(&name).cloned().unwrap();
        let (impl_cfg, impl_test) = cfg_info(&im.attrs)?;
        for it in &im.items {
            let syn::ImplItem::Fn(m) = it else { continue };
            if impl_test {
                bump(&mut col.excl, "cfg_test_methods");
                continue;
            }
            emit_method(&m.attrs, &m.vis, &m.sig, &owner_id, &name, &impl_cfg, repo_path, col)?;
        }
    }
    Ok(())
}

fn ast_impls_selected(ast: &syn::File, selected: &BTreeSet<String>) -> bool {
    for item in &ast.items {
        if let syn::Item::Impl(im) = item {
            if im.trait_.is_none() {
                if let Some(name) = self_type_name(&im.self_ty) {
                    if selected.contains(&name) {
                        return true;
                    }
                }
            }
        }
    }
    false
}

fn line_has_ident(line: &str, name: &str) -> bool {
    let bytes = line.as_bytes();
    let mut from = 0usize;
    while let Some(pos) = line[from..].find(name) {
        let i = from + pos;
        let j = i + name.len();
        let before_ok = i == 0 || !(bytes[i - 1].is_ascii_alphanumeric() || bytes[i - 1] == b'_');
        let after_ok = j == bytes.len() || !(bytes[j].is_ascii_alphanumeric() || bytes[j] == b'_');
        if before_ok && after_ok {
            return true;
        }
        from = i + 1;
    }
    false
}

/// Cheap textual prefilter for companion files: a line whose first token is
/// `impl` and which mentions one of the selected type names.  Every candidate
/// is still fully syn-parsed and checked structurally; this only avoids
/// syn-parsing the ~3k unrelated engine files in a debug build.
fn text_may_impl_selected(src: &str, selected: &BTreeSet<String>) -> bool {
    for line in src.lines() {
        let t = line.trim_start();
        if t.starts_with("impl") && !t.starts_with("impl_") {
            for name in selected {
                if line_has_ident(t, name) {
                    return true;
                }
            }
        }
    }
    false
}

fn collect_rs_files(dir: &Path, out: &mut Vec<PathBuf>) -> Result<(), String> {
    let mut entries: Vec<PathBuf> = std::fs::read_dir(dir)
        .map_err(|e| format!("cannot list {}: {e}", dir.display()))?
        .filter_map(|e| e.ok().map(|e| e.path()))
        .collect();
    entries.sort();
    for p in entries {
        if p.is_dir() {
            collect_rs_files(&p, out)?;
        } else if p.extension().and_then(|s| s.to_str()) == Some("rs") {
            out.push(p);
        }
    }
    Ok(())
}

struct PrimaryFile {
    rel: String,
    repo_path: String,
    ast: syn::File,
}

struct CompanionFile {
    repo_path: String,
    ast: syn::File,
}

struct AstOutcome {
    types: Vec<Value>,
    members: Vec<Value>,
    counts: Value,
    companion_paths: Vec<String>,
}

fn extract_ast(ctx: &mut Ctx) -> Result<AstOutcome, String> {
    let mut primary: Vec<PrimaryFile> = Vec::new();
    for rel in PRIMARY_ROOTS {
        let repo_path = format!("{}/{}", ctx.oreo_name, rel);
        let src = ctx.load_oreo(rel)?;
        let ast = parse_ast(&repo_path, &src)?;
        primary.push(PrimaryFile { rel: (*rel).to_string(), repo_path, ast });
    }
    let mut col = AstCollector::new();

    // 1. Public top-level types/enums in the primary roots.
    for pf in &primary {
        for item in &pf.ast.items {
            match item {
                syn::Item::Struct(s) => {
                    if let Some((name, id, cfg)) = register_type(&s.attrs, &s.vis, &s.ident, &s.generics, "struct", &pf.repo_path, &pf.rel, &mut col)? {
                        process_fields(&s.fields, &id, &name, &cfg, &pf.repo_path, &mut col)?;
                    }
                }
                syn::Item::Enum(e) => {
                    if let Some((name, id, cfg)) = register_type(&e.attrs, &e.vis, &e.ident, &e.generics, "enum", &pf.repo_path, &pf.rel, &mut col)? {
                        process_variants(&e.variants, &id, &name, &cfg, &pf.repo_path, &mut col)?;
                    }
                }
                syn::Item::Union(u) => {
                    if let Some((name, id, cfg)) = register_type(&u.attrs, &u.vis, &u.ident, &u.generics, "union", &pf.repo_path, &pf.rel, &mut col)? {
                        process_fields(&syn::Fields::Named(u.fields.clone()), &id, &name, &cfg, &pf.repo_path, &mut col)?;
                    }
                }
                syn::Item::Type(t) => {
                    let _ = register_type(&t.attrs, &t.vis, &t.ident, &t.generics, "type_alias", &pf.repo_path, &pf.rel, &mut col)?;
                }
                syn::Item::Trait(t) => {
                    let (_, is_test) = cfg_info(&t.attrs)?;
                    if !is_test && vis_public(&t.vis) {
                        bump(&mut col.excl, "traits_skipped");
                    }
                }
                _ => {}
            }
        }
    }

    // 2. Discover companion inherent-impl files under Oreo/src by syn parse.
    //    Only impl blocks of the selected primary types are consumed from them.
    let selected_names: BTreeSet<String> = col.selected.keys().cloned().collect();
    let primary_abs: BTreeSet<PathBuf> = PRIMARY_ROOTS.iter().map(|r| ctx.oreo_abs.join(r)).collect();
    let mut all_rs: Vec<PathBuf> = Vec::new();
    let src_root = ctx.oreo_abs.join("src");
    collect_rs_files(&src_root, &mut all_rs)?;
    let mut companions: Vec<CompanionFile> = Vec::new();
    let mut scanned_files: u64 = 0;
    let mut primary_skipped = 0u64;
    for abs in all_rs {
        if primary_abs.contains(&abs) {
            primary_skipped += 1;
            continue;
        }
        let rel = abs.strip_prefix(&ctx.oreo_abs).map_err(|e| format!("path strip: {e}"))?.to_string_lossy().replace('\\', "/");
        let repo_path = format!("{}/{}", ctx.oreo_name, rel);
        let src = std::fs::read_to_string(&abs).map_err(|e| format!("cannot read scanned source {repo_path}: {e}"))?;
        scanned_files += 1;
        if !text_may_impl_selected(&src, &selected_names) {
            continue;
        }
        let ast = parse_ast(&repo_path, &src)?;
        if ast_impls_selected(&ast, &selected_names) {
            ctx.inputs.insert(repo_path.clone(), src);
            let _ = rel;
            companions.push(CompanionFile { repo_path, ast });
        }
    }
    companions.sort_by(|a, b| a.repo_path.cmp(&b.repo_path));

    // 3. Inherent (and trait, for exclusion counts) impls for selected types.
    let primary_refs: Vec<(&str, &syn::File)> = primary.iter().map(|p| (p.repo_path.as_str(), &p.ast)).collect();
    for (repo_path, ast) in &primary_refs {
        process_impls(repo_path, ast, &mut col)?;
    }
    for c in &companions {
        process_impls(&c.repo_path, &c.ast, &mut col)?;
    }

    // 4. Sort types/members deterministically and detect id collisions.
    col.types.sort_by(|a, b| a["id"].as_str().unwrap_or("").cmp(b["id"].as_str().unwrap_or("")));
    col.members.sort_by(|a, b| {
        a["owner"].as_str().unwrap_or("")
            .cmp(b["owner"].as_str().unwrap_or(""))
            .then_with(|| a["name"].as_str().unwrap_or("").cmp(b["name"].as_str().unwrap_or("")))
            .then_with(|| a["file"].as_str().unwrap_or("").cmp(b["file"].as_str().unwrap_or("")))
            .then_with(|| a["span"][0].as_u64().unwrap_or(0).cmp(&b["span"][0].as_u64().unwrap_or(0)))
            .then_with(|| a["span"][1].as_u64().unwrap_or(0).cmp(&b["span"][1].as_u64().unwrap_or(0)))
            .then_with(|| a["kind"].as_str().unwrap_or("").cmp(b["kind"].as_str().unwrap_or("")))
    });
    let mut name_counts: BTreeMap<(String, String), u64> = BTreeMap::new();
    let mut kind_name_counts: BTreeMap<(String, String, String), u64> = BTreeMap::new();
    for m in &col.members {
        let key = (m["owner"].as_str().unwrap_or("").to_string(), m["name"].as_str().unwrap_or("").to_string());
        *name_counts.entry(key).or_insert(0) += 1;
        let key3 = (
            m["owner"].as_str().unwrap_or("").to_string(),
            m["kind"].as_str().unwrap_or("").to_string(),
            m["name"].as_str().unwrap_or("").to_string(),
        );
        *kind_name_counts.entry(key3).or_insert(0) += 1;
    }
    // Rust allows a field and a getter (or two cfg-disjoint impls) to share a
    // name.  `owner#name` stays the id for unique names; only colliding groups
    // are disambiguated as `owner#kind:name`.
    let mut disambiguated: Vec<String> = Vec::new();
    for m in &mut col.members {
        let owner = m["owner"].as_str().unwrap_or("").to_string();
        let name = m["name"].as_str().unwrap_or("").to_string();
        if name_counts.get(&(owner.clone(), name.clone())).copied().unwrap_or(0) > 1 {
            let kind = m["kind"].as_str().unwrap_or("").to_string();
            let mut key = format!("{owner}#{kind}:{name}");
            // Same kind+name can still repeat for cfg-disjoint declarations
            // (e.g. `#[cfg(feature = "phobos")]` vs `#[cfg(not(feature = "phobos"))]`):
            // suffix the declaration line so every id is unique.
            if kind_name_counts
                .get(&(owner.clone(), kind.clone(), name.clone()))
                .copied()
                .unwrap_or(0)
                > 1
            {
                key.push_str(&format!("@{}", m["span"][0].as_u64().unwrap_or(0)));
            }
            m["id"] = json!(key.clone());
            disambiguated.push(key);
        }
    }
    disambiguated.sort();
    let mut id_counts: BTreeMap<String, u64> = BTreeMap::new();
    for m in &col.members {
        *id_counts.entry(m["id"].as_str().unwrap_or("").to_string()).or_insert(0) += 1;
    }
    let duplicate_ids: Vec<String> = id_counts.iter().filter(|(_, n)| **n > 1).map(|(id, _)| id.clone()).collect();
    if !duplicate_ids.is_empty() {
        return Err(format!(
            "member id collision (owner#name not unique): {}. Refusing to emit an ambiguous inventory.",
            duplicate_ids.join(", ")
        ));
    }

    // 5. Counts.
    let mut by_type_kind: BTreeMap<String, u64> = BTreeMap::new();
    let mut non_test_cfg_types = 0u64;
    for t in &col.types {
        *by_type_kind.entry(t["kind"].as_str().unwrap_or("").to_string()).or_insert(0) += 1;
        if !t["cfg"].is_null() {
            non_test_cfg_types += 1;
        }
    }
    let mut by_kind: BTreeMap<String, u64> = BTreeMap::new();
    let mut by_eligibility: BTreeMap<String, u64> = BTreeMap::new();
    let mut per_type: BTreeMap<String, BTreeMap<String, u64>> = BTreeMap::new();
    for id in col.selected.values() {
        let _ = id;
    }
    for t in &col.types {
        let name = t["name"].as_str().unwrap_or("").to_string();
        let mut m = BTreeMap::new();
        for k in ["auto", "deferred", "eligible_getters", "fields", "variants", "getters", "methods", "unsafe", "mutating", "assoc_fns", "cfg_conditional"] {
            m.insert(k.to_string(), 0u64);
        }
        per_type.insert(name, m);
    }
    for m in &col.members {
        let kind = m["kind"].as_str().unwrap_or("").to_string();
        let elig = m["eligibility"].as_str().unwrap_or("").to_string();
        *by_kind.entry(kind.clone()).or_insert(0) += 1;
        *by_eligibility.entry(elig.clone()).or_insert(0) += 1;
        let owner_name = m["owner_name"].as_str().unwrap_or("").to_string();
        if let Some(pt) = per_type.get_mut(&owner_name) {
            *pt.entry(elig.clone()).or_insert(0) += 1;
            if kind == "getter" && elig == "auto" {
                *pt.entry("eligible_getters".into()).or_insert(0) += 1;
            }
            let k = match kind.as_str() {
                "field" => "fields",
                "variant" => "variants",
                "getter" => "getters",
                _ => "methods",
            };
            *pt.entry(k.to_string()).or_insert(0) += 1;
            if m["unsafe"] == true {
                *pt.entry("unsafe".into()).or_insert(0) += 1;
            }
            if m["mutating"] == true {
                *pt.entry("mutating".into()).or_insert(0) += 1;
            }
            if m["reason"] == "associated-function" {
                *pt.entry("assoc_fns".into()).or_insert(0) += 1;
            }
            if m["reason"] == "cfg-conditional" {
                *pt.entry("cfg_conditional".into()).or_insert(0) += 1;
            }
        }
    }
    let auto_members = by_eligibility.get("auto").copied().unwrap_or(0);
    let deferred_members = by_eligibility.get("deferred").copied().unwrap_or(0);

    let mut exclusions = Map::new();
    for k in EXCL_KEYS {
        exclusions.insert((*k).to_string(), json!(col.excl.get(*k).copied().unwrap_or(0)));
    }
    let mut pt_json = Map::new();
    for (name, m) in &per_type {
        let mut o = Map::new();
        for (k, v) in m {
            o.insert(k.clone(), json!(v));
        }
        pt_json.insert(name.clone(), Value::Object(o));
    }
    let ast_counts = obj(vec![
        ("roots", json!(PRIMARY_ROOTS.len() as u64)),
        ("files_parsed", json!(primary.len() as u64 + companions.len() as u64)),
        ("scanned_files", json!(scanned_files + primary_skipped)),
        ("types", obj(vec![
            ("total", json!(col.types.len() as u64)),
            ("by_kind", Value::Object(by_type_kind.into_iter().map(|(k, v)| (k, json!(v))).collect())),
            ("non_test_cfg", json!(non_test_cfg_types)),
        ])),
        ("members", obj(vec![
            ("total", json!(col.members.len() as u64)),
            ("by_kind", Value::Object(by_kind.into_iter().map(|(k, v)| (k, json!(v))).collect())),
            ("by_eligibility", obj(vec![("auto", json!(auto_members)), ("deferred", json!(deferred_members))])),
            ("auto", json!(auto_members)),
            ("deferred", json!(deferred_members)),
            ("disambiguated_ids", json!(disambiguated)),
        ])),
        ("exclusions", Value::Object(exclusions)),
        ("per_type", Value::Object(pt_json)),
    ]);

    let companion_paths = companions.iter().map(|c| c.repo_path.clone()).collect();
    Ok(AstOutcome {
        types: col.types,
        members: col.members,
        counts: ast_counts,
        companion_paths,
    })
}

// ---------------------------------------------------------------------------
// Assembly
// ---------------------------------------------------------------------------

fn extract_inventory(ctx: &mut Ctx, commit: &str, enforce_gates: bool) -> Result<Value, String> {
    let reg = extract_registries(ctx)?;
    let ast = extract_ast(ctx)?;
    let inputs: Vec<Value> = ctx
        .inputs
        .iter()
        .map(|(p, s)| obj(vec![("path", json!(p)), ("sha256", json!(sha256_hex(s.as_bytes())))]))
        .collect();
    let primary_repo: Vec<String> = PRIMARY_ROOTS.iter().map(|r| format!("{}/{}", ctx.oreo_name, r)).collect();
    let registry_repo: Vec<String> = REGISTRY_SOURCES.iter().map(|r| format!("{}/{}", ctx.oreo_name, r)).collect();
    let scope = obj(vec![
        ("complete", json!(false)),
        ("roots", json!(primary_repo)),
        ("registry_sources", json!(registry_repo)),
        ("spec_sources", json!(SPEC_SOURCES)),
        ("companion_impl_files", json!(ast.companion_paths)),
        ("notes", json!(
            "First slice only; NOT complete G15. Rust facts are syntactic syn 2.0.117 AST of the listed primary roots: every public top-level struct/enum/union/type alias, their public fields, and public enum variants. Inherent impl methods are collected from the primary roots plus companion files under Oreo/src auto-discovered by syn parse that contain inherent impl blocks for those selected types; companion files contribute only those types' inherent impls (their other public items are out of scope). Trait-impl methods and private/pub(crate)/pub(super)/pub(in) items are not emitted as facts; cfg(test) items are excluded; other cfg-conditional, unsafe, mutating (&mut self/mut self), and associated (no receiver) public methods are emitted as deferred with a reason. No macro expansion, type resolution, cfg evaluation beyond literal test detection, reachability or runtime behavior is performed. Registries are read from wasm-ext/ext_modules/ext_native Rust tables and from specs/abi/native-abi.v1.json plus specs/readmodel/operation-model.v1.json (checked-in model). Every row retains surface+namespace; see conflicts for cross-surface disagreements. Property/Reader status semantics and handler coverage are not inferred."
        )),
    ]);
    let mut counts = Map::new();
    counts.insert("registries".into(), reg.counts);
    counts.insert("ast".into(), ast.counts);
    counts.insert("conflicts".into(), obj(vec![("total", json!(reg.conflicts.len() as u64))]));
    let inventory = obj(vec![
        ("schema", json!(SCHEMA)),
        ("version", json!(VERSION)),
        ("source", obj(vec![
            ("oreo_commit", json!(commit)),
            ("inputs", Value::Array(inputs)),
        ])),
        ("scope", scope),
        ("registries", Value::Object(reg.registries)),
        ("types", Value::Array(ast.types)),
        ("members", Value::Array(ast.members)),
        ("counts", Value::Object(counts)),
        ("conflicts", Value::Array(reg.conflicts)),
    ]);
    if enforce_gates {
        enforce_real_gates(&inventory).map_err(|e| format!("golden count gate failed (source drift?): {e}"))?;
    }
    Ok(inventory)
}

fn count_at(v: &Value, pointer: &str) -> Option<u64> {
    v.pointer(pointer).and_then(|x| x.as_u64())
}

/// Expected-count gates for the real bf7c89f checkout.  Any drift in the
/// selected registry tables fails the run loudly; `--no-gates` is only for
/// synthetic fixtures.
fn enforce_real_gates(inv: &Value) -> Result<(), String> {
    let mut errs: Vec<String> = Vec::new();
    let mut check = |ptr: &str, want: u64| {
        match count_at(inv, ptr) {
            Some(got) if got == want => {}
            Some(got) => errs.push(format!("{ptr}: expected {want}, got {got}")),
            None => errs.push(format!("{ptr}: missing")),
        }
    };
    check("/counts/registries/reader_properties/total", 251);
    check("/counts/registries/reader_properties/readable", 158);
    check("/counts/registries/reader_properties/modifiable", 28);
    check("/counts/registries/reader_properties/readable_unresolved", 0);
    check("/counts/registries/native_properties/abi_total", 41);
    check("/counts/registries/native_properties/host_get_accepted_abi", 34);
    check("/counts/registries/native_properties/host_get_null", 7);
    check("/counts/registries/native_host_get/accepted", 161);
    check("/counts/registries/native_host_get/direct", 148);
    check("/counts/registries/native_host_get/reader", 12);
    check("/counts/registries/native_host_get/money_special", 1);
    check("/counts/registries/native_host_get/abi_named", 34);
    check("/counts/registries/native_host_get/host_only", 127);
    check("/counts/registries/actions/stock_slots", 150);
    check("/counts/registries/actions/stock_named", 146);
    check("/counts/registries/actions/stock_unnamed", 4);
    check("/counts/registries/actions/atomic", 48);
    check("/counts/registries/actions/wasm_total", 194);
    check("/counts/registries/native_actions/abi_total", 19);
    check("/counts/registries/exec_allowlist/total", 36);
    check("/counts/registries/events/abi_hooks", 23);
    check("/counts/registries/readmodel_hooks/total", 14);
    check("/counts/registries/readmodel_operations/total", 20);
    check("/counts/registries/readmodel_operations/by_class/LocalDeferredAction", 18);
    check("/counts/registries/readmodel_operations/by_class/ReplicatedPlayerCommand", 1);
    check("/counts/registries/readmodel_operations/by_class/ReadQuery", 1);
    check("/counts/conflicts/total", 23);

    // AST totals for the selected roots + auto-discovered companion impl files.
    // These are the filtered (cfg(test)/private/trait-impl excluded) counts.
    check("/counts/ast/roots", 7);
    check("/counts/ast/files_parsed", 39);
    check("/counts/ast/scanned_files", 3257);
    check("/counts/ast/types/total", 55);
    check("/counts/ast/types/by_kind/struct", 42);
    check("/counts/ast/types/by_kind/enum", 13);
    check("/counts/ast/members/total", 1572);
    check("/counts/ast/members/auto", 1463);
    check("/counts/ast/members/deferred", 109);
    check("/counts/ast/members/by_kind/field", 991);
    check("/counts/ast/members/by_kind/variant", 58);
    check("/counts/ast/members/by_kind/getter", 487);
    check("/counts/ast/members/by_kind/method", 36);
    check("/counts/ast/exclusions/private_types", 5);
    check("/counts/ast/exclusions/restricted_types", 14);
    check("/counts/ast/exclusions/cfg_test_types", 0);
    check("/counts/ast/exclusions/private_fields", 291);
    check("/counts/ast/exclusions/restricted_fields", 114);
    check("/counts/ast/exclusions/cfg_test_fields", 3);
    check("/counts/ast/exclusions/cfg_test_variants", 1);
    check("/counts/ast/exclusions/private_methods", 54);
    check("/counts/ast/exclusions/restricted_methods", 494);
    check("/counts/ast/exclusions/cfg_test_methods", 104);
    check("/counts/ast/exclusions/trait_impls", 10);
    check("/counts/ast/exclusions/trait_impl_methods", 10);

    // Selected read-API surface (compare with discovery probe, which counted
    // cfg(test) helpers too: GameEntity 99 getters / ObjectType 136 / RuleSet
    // 204 include test-only helpers; eligibility here is the honest subset).
    check("/counts/ast/per_type/GameEntity/fields", 30);
    check("/counts/ast/per_type/GameEntity/getters", 99);
    check("/counts/ast/per_type/GameEntity/eligible_getters", 97);
    check("/counts/ast/per_type/GameEntity/methods", 5);
    check("/counts/ast/per_type/ObjectType/fields", 425);
    check("/counts/ast/per_type/ObjectType/getters", 133);
    check("/counts/ast/per_type/ObjectType/eligible_getters", 121);
    check("/counts/ast/per_type/RuleSet/fields", 65);
    check("/counts/ast/per_type/RuleSet/getters", 196);
    check("/counts/ast/per_type/RuleSet/eligible_getters", 180);
    check("/counts/ast/per_type/WeaponType/fields", 96);
    check("/counts/ast/per_type/WeaponType/getters", 3);
    check("/counts/ast/per_type/WeaponType/eligible_getters", 3);
    check("/counts/ast/per_type/WarheadType/fields", 78);
    check("/counts/ast/per_type/WarheadType/getters", 5);
    check("/counts/ast/per_type/WarheadType/eligible_getters", 4);
    check("/counts/ast/per_type/ArtEntry/fields", 57);
    check("/counts/ast/per_type/ArtRegistry/getters", 42);
    check("/counts/ast/per_type/ArtRegistry/eligible_getters", 42);
    check("/counts/ast/per_type/Health/getters", 4);
    check("/counts/ast/per_type/Health/eligible_getters", 4);
    if !errs.is_empty() {
        return Err(errs.join("; "));
    }
    let n_inputs = inv.pointer("/source/inputs").and_then(|v| v.as_array()).map(|a| a.len()).unwrap_or(0);
    if n_inputs != 47 {
        return Err(format!("/source/inputs: expected 47, got {n_inputs}"));
    }
    Ok(())
}

#[cfg(test)]
mod tests;

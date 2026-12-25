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
const SCHEMA_V2: &str = "oreo.readmodel.inventory.v2";
const VERSION_V2: &str = "2.0.0";

mod semantic;

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
enum InvVersion {
    V1,
    V2,
}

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
    inv_version: Option<InvVersion>,
}

fn usage() -> &'static str {
    "usage: readmodel_extract [--oreo-root Oreo] [--out PATH] [--inventory-version v1|v2] [--check] [--repo-root DIR] [--no-gates]"
}

fn parse_args() -> Result<Args, String> {
    let mut a = Args {
        oreo_root: "Oreo".to_string(),
        out: "specs/readmodel/inventory.full.v2.json".to_string(),
        check: false,
        no_gates: false,
        repo_root: None,
        inv_version: None,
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
            "--inventory-version" => {
                let v = it.next().ok_or("--inventory-version needs a value (v1|v2)")?;
                a.inv_version = Some(match v.as_str() {
                    "v1" => InvVersion::V1,
                    "v2" => InvVersion::V2,
                    other => return Err(format!("unknown inventory version `{other}` (expected v1 or v2)")),
                });
            }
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
    // Inventory version selection: an explicit --inventory-version always
    // wins.  Otherwise `--out .../inventory.full.v1.json` keeps the frozen v1
    // schema (so the legacy v1 check command and its golden bytes stay
    // reproducible), and every other output path emits v2.
    let version = args.inv_version.unwrap_or_else(|| {
        if args.out.replace('\\', "/").ends_with("inventory.full.v1.json") {
            InvVersion::V1
        } else {
            InvVersion::V2
        }
    });
    let commit = git_commit_if_repo_root(&oreo_abs);
    let inventory = extract_inventory(&mut ctx, &commit, !args.no_gates, version)?;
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
    "trait_impls_non_public",
    "trait_impls_unresolved",
    "inherent_impls_non_public",
    "inherent_impls_unresolved",
    "function_local_types",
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
// Full-scope AST public type/member inventory
//
// Every `.rs` file under `Oreo/src` and `Oreo/wasm-ext/src` is read, parsed
// with `syn` (fail-closed) and extracted in parallel into plain owned facts.
// A module-declaration graph then decides the crate, logical module path and
// cfg(test)-only status of each file; `include!` targets inherit their
// including module.  Types are keyed by crate + module path + name, copies of
// the same type (cfg-disjoint aliases in one module) are disambiguated with
// `@<line>`.
// ---------------------------------------------------------------------------

const SCOPE_RUST_DIRS: &[&str] = &["src", "wasm-ext/src"];

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
enum Vis {
    Public,
    Restricted,
    Private,
}

impl Vis {
    fn of(v: &syn::Visibility) -> Self {
        match v {
            syn::Visibility::Public(_) => Vis::Public,
            syn::Visibility::Restricted(_) => Vis::Restricted,
            syn::Visibility::Inherited => Vis::Private,
        }
    }
}

#[derive(Clone)]
enum TyNode {
    Path { display: String, segs: Vec<String>, args: Vec<TyArg>, qself: bool },
    Ref { display: String, lifetime: Option<String>, mutable: bool, inner: Box<TyNode> },
    Tuple { display: String, elems: Vec<TyNode> },
    Array { display: String, elem: Box<TyNode>, len: String },
    Slice { display: String, elem: Box<TyNode> },
    Ptr { display: String, mutable: bool, elem: Box<TyNode> },
    BareFn { display: String },
    TraitObject { display: String },
    ImplTrait { display: String },
    Never { display: String },
    Infer { display: String },
    Other { display: String },
}

#[allow(dead_code)]
#[derive(Clone)]
enum TyArg {
    Type(TyNode),
    Lifetime(String),
    Const(String),
    Other(String),
}

#[derive(Clone)]
struct RawModDecl {
    /// Inline module path of the parent, relative to the file module.
    inline: Vec<String>,
    name: String,
    vis: Vis,
    is_test: bool,
}

#[derive(Clone)]
struct PubUse {
    /// Inline module path in which the `pub use` appears.
    inline: Vec<String>,
    local: String,
    target: Vec<String>,
}

#[derive(Clone)]
struct RawField {
    name: String,
    vis: Vis,
    ty: Value,
    node: TyNode,
    own_cfg: Option<String>,
    is_test: bool,
    line: usize,
    col: usize,
    doc: String,
}

#[derive(Clone)]
struct RawVariant {
    name: String,
    own_cfg: Option<String>,
    is_test: bool,
    line: usize,
    col: usize,
    doc: String,
    disc: Value,
}

#[derive(Clone)]
struct RawType {
    name: String,
    kind: &'static str,
    vis: Vis,
    inline: Vec<String>,
    line: usize,
    col: usize,
    doc: String,
    generics: String,
    type_params: Vec<String>,
    derives_copy: bool,
    alias_ty: Option<TyNode>,
    cfg: Option<String>,
    is_test: bool,
    fields: Vec<RawField>,
    variants: Vec<RawVariant>,
}

#[derive(Clone)]
struct RawMethod {
    name: String,
    vis: Vis,
    receiver: String,
    returns: Value,
    params: Vec<Value>,
    returns_node: TyNode,
    param_nodes: Vec<TyNode>,
    generic_params: Vec<String>,
    is_unsafe: bool,
    is_const: bool,
    is_async: bool,
    mutating: bool,
    kind: &'static str,
    own_cfg: Option<String>,
    is_test: bool,
    line: usize,
    col: usize,
    doc: String,
}

#[derive(Clone)]
struct RawImpl {
    trait_impl: bool,
    trait_is_copy: bool,
    target: Vec<String>,
    inline: Vec<String>,
    generic_params: Vec<String>,
    is_test: bool,
    impl_cfg: Option<String>,
    methods: Vec<RawMethod>,
    trait_fn_count: u64,
}

#[derive(Clone)]
struct RawEdge {
    /// Candidate repo-relative file paths; the first existing one wins.
    candidates: Vec<String>,
    /// Module segments appended to the including file's module path.
    subpath: Vec<String>,
    /// cfg(test)-only module declaration (or include! inside a test module).
    test: bool,
}

#[derive(Clone)]
struct UseBind {
    local: String,
    target: Vec<String>,
}

struct RawFile {
    rel: String,
    types: Vec<RawType>,
    impls: Vec<RawImpl>,
    imports: Vec<UseBind>,
    pub_uses: Vec<PubUse>,
    mod_decls: Vec<RawModDecl>,
    edges: Vec<RawEdge>,
    fn_local_types: u64,
    pub_fns: u64,
    pub_consts: u64,
    pub_statics: u64,
    pub_traits: u64,
    pub_trait_items: u64,
}

impl RawFile {
    fn new(rel: &str) -> Self {
        Self {
            rel: rel.to_string(),
            types: Vec::new(),
            impls: Vec::new(),
            imports: Vec::new(),
            pub_uses: Vec::new(),
            mod_decls: Vec::new(),
            edges: Vec::new(),
            fn_local_types: 0,
            pub_fns: 0,
            pub_consts: 0,
            pub_statics: 0,
            pub_traits: 0,
            pub_trait_items: 0,
        }
    }
}

fn combine_cfg(a: Option<String>, b: Option<String>) -> Option<String> {
    match (a, b) {
        (None, None) => None,
        (Some(x), None) => Some(x),
        (None, Some(y)) => Some(y),
        (Some(x), Some(y)) => Some(format!("all({x}, {y})")),
    }
}

fn normalize_rel(base: &str, more: &str) -> String {
    let mut parts: Vec<String> = Vec::new();
    for seg in format!("{base}/{more}").split('/') {
        match seg {
            "" | "." => {}
            ".." => {
                parts.pop();
            }
            x => parts.push(x.to_string()),
        }
    }
    parts.join("/")
}

fn dirname(rel: &str) -> String {
    match rel.rfind('/') {
        Some(i) => rel[..i].to_string(),
        None => String::new(),
    }
}

/// Directory in which plain `mod name;` children of `rel` are looked up.
fn plain_child_dir(rel: &str, inline: &[String]) -> String {
    let parent = dirname(rel);
    let fname = rel.rsplit('/').next().unwrap_or(rel);
    let special = matches!(fname, "lib.rs" | "main.rs" | "mod.rs" | "core_lib.rs" | "core_build.rs" | "ice_build.rs")
        || rel.starts_with("src/bin/")
        || rel.starts_with("wasm-ext/src/bin/");
    let mut base = if special {
        parent
    } else {
        let stem = fname.strip_suffix(".rs").unwrap_or(fname);
        format!("{parent}/{stem}")
    };
    for seg in inline {
        base = format!("{base}/{seg}");
    }
    base
}

fn flatten_use(tree: &syn::UseTree, prefix: &mut Vec<String>, out: &mut Vec<UseBind>) {
    match tree {
        syn::UseTree::Path(p) => {
            prefix.push(p.ident.to_string());
            flatten_use(&p.tree, prefix, out);
            prefix.pop();
        }
        syn::UseTree::Name(n) => {
            let mut target = prefix.clone();
            target.push(n.ident.to_string());
            out.push(UseBind { local: n.ident.to_string(), target });
        }
        syn::UseTree::Rename(r) => {
            let mut target = prefix.clone();
            target.push(r.ident.to_string());
            out.push(UseBind { local: r.rename.to_string(), target });
        }
        syn::UseTree::Group(g) => {
            for t in &g.items {
                let mut p = prefix.clone();
                flatten_use(t, &mut p, out);
            }
        }
        syn::UseTree::Glob(_) => {
            out.push(UseBind { local: "*".to_string(), target: prefix.clone() });
        }
    }
}

fn count_fn_local_types(block: &syn::Block) -> u64 {
    let mut n = 0u64;
    for stmt in &block.stmts {
        match stmt {
            syn::Stmt::Item(it) => match it {
                syn::Item::Struct(_) | syn::Item::Enum(_) | syn::Item::Union(_) | syn::Item::Type(_) => n += 1,
                syn::Item::Fn(f) => n += count_fn_local_types(&f.block),
                syn::Item::Mod(m) => {
                    if let Some((_, items)) = &m.content {
                        n += count_items_local_types(items);
                    }
                }
                _ => {}
            },
            syn::Stmt::Expr(e, _) => n += count_expr_local_types(e),
            syn::Stmt::Local(l) => {
                if let Some(init) = &l.init {
                    n += count_expr_local_types(&init.expr);
                }
            }
            syn::Stmt::Macro(_) => {}
        }
    }
    n
}

fn count_items_local_types(items: &[syn::Item]) -> u64 {
    let mut n = 0u64;
    for it in items {
        match it {
            syn::Item::Fn(f) => n += count_fn_local_types(&f.block),
            syn::Item::Impl(im) => {
                for i in &im.items {
                    if let syn::ImplItem::Fn(f) = i {
                        n += count_fn_local_types(&f.block);
                    }
                }
            }
            _ => {}
        }
    }
    n
}

fn count_expr_local_types(e: &syn::Expr) -> u64 {
    let mut n = 0u64;
    match e {
        syn::Expr::Block(b) => n += count_fn_local_types(&b.block),
        syn::Expr::Async(a) => n += count_fn_local_types(&a.block),
        syn::Expr::Closure(c) => n += count_expr_local_types(&c.body),
        syn::Expr::If(i) => {
            n += count_expr_local_types(&i.cond);
            n += count_fn_local_types(&i.then_branch);
            if let Some((_, e)) = &i.else_branch {
                n += count_expr_local_types(e);
            }
        }
        syn::Expr::Match(m) => {
            n += count_expr_local_types(&m.expr);
            for arm in &m.arms {
                n += count_expr_local_types(&arm.body);
            }
        }
        syn::Expr::Loop(l) => n += count_fn_local_types(&l.body),
        syn::Expr::While(w) => {
            n += count_expr_local_types(&w.cond);
            n += count_fn_local_types(&w.body);
        }
        syn::Expr::ForLoop(f) => n += count_fn_local_types(&f.body),
        syn::Expr::Unsafe(u) => n += count_fn_local_types(&u.block),
        syn::Expr::TryBlock(t) => n += count_fn_local_types(&t.block),
        syn::Expr::Call(c) => {
            for a in &c.args {
                n += count_expr_local_types(a);
            }
        }
        syn::Expr::MethodCall(c) => {
            n += count_expr_local_types(&c.receiver);
            for a in &c.args {
                n += count_expr_local_types(a);
            }
        }
        syn::Expr::Binary(b) => {
            n += count_expr_local_types(&b.left);
            n += count_expr_local_types(&b.right);
        }
        syn::Expr::Unary(u) => n += count_expr_local_types(&u.expr),
        syn::Expr::Paren(p) => n += count_expr_local_types(&p.expr),
        syn::Expr::Group(g) => n += count_expr_local_types(&g.expr),
        syn::Expr::Return(r) => {
            if let Some(v) = &r.expr {
                n += count_expr_local_types(v);
            }
        }
        syn::Expr::Let(l) => n += count_expr_local_types(&l.expr),
        _ => {}
    }
    n
}

fn item_own_test(attrs: &[syn::Attribute]) -> Result<(Option<String>, bool), String> {
    let (cfg, is_test) = cfg_info(attrs)?;
    Ok((if is_test { None } else { cfg }, is_test))
}

/// Names of type/const generic parameters in a generics clause (lifetimes are
/// intentionally omitted: they never make a type reference a generic value).
fn generic_param_names(g: &syn::Generics) -> Vec<String> {
    let mut out = Vec::new();
    for p in &g.params {
        match p {
            syn::GenericParam::Type(t) => out.push(t.ident.to_string()),
            syn::GenericParam::Const(c) => out.push(c.ident.to_string()),
            syn::GenericParam::Lifetime(_) => {}
        }
    }
    out
}

/// Syntactic proof that a type is `Copy`: an explicit `#[derive(.., Copy, ..)]`.
fn derives_copy(attrs: &[syn::Attribute]) -> bool {
    for attr in attrs {
        if attr.path().is_ident("derive") {
            if let syn::Meta::List(list) = &attr.meta {
                for tt in list.tokens.clone() {
                    if let TokenTree::Ident(i) = tt {
                        if i == "Copy" {
                            return true;
                        }
                    }
                }
            }
        }
    }
    false
}

#[allow(clippy::too_many_arguments)]
fn walk_type(
    attrs: &[syn::Attribute],
    vis: &syn::Visibility,
    ident: &syn::Ident,
    generics: &syn::Generics,
    kind: &'static str,
    fields: Option<&syn::Fields>,
    variants: Option<&syn::punctuated::Punctuated<syn::Variant, syn::Token![,]>>,
    alias_ty: Option<&syn::Type>,
    inline: &[String],
    in_test: bool,
    outer_cfg: &Option<String>,
    rf: &mut RawFile,
    repo_path: &str,
) -> Result<(), String> {
    let (own_cfg, own_test) = item_own_test(attrs)?;
    let is_test = in_test || own_test;
    let cfg = if is_test { None } else { combine_cfg(outer_cfg.clone(), own_cfg) };
    let v = Vis::of(vis);
    let mut rt = RawType {
        name: ident.to_string(),
        kind,
        vis: v,
        inline: inline.to_vec(),
        line: ident.span().start().line,
        col: ident.span().start().column,
        doc: doc_of(attrs),
        generics: render_generics(generics),
        type_params: generic_param_names(generics),
        derives_copy: derives_copy(attrs),
        alias_ty: alias_ty.map(semantic::ty_node),
        cfg,
        is_test,
        fields: Vec::new(),
        variants: Vec::new(),
    };
    // Only public types can become facts; their fields/variants are needed for
    // member emission and exclusion accounting.  Non-public types only need
    // their declaration for impl-target resolution and type exclusion counts.
    if v == Vis::Public && !is_test {
        if let Some(fs) = fields {
            match fs {
                syn::Fields::Named(named) => {
                    for f in &named.named {
                        let (fcfg, ftest) = item_own_test(&f.attrs)?;
                        let name = f.ident.as_ref().map(|i| i.to_string()).unwrap_or_default();
                        let sp = f.ident.as_ref().map(|i| i.span()).unwrap_or_else(|| f.ty.span()).start();
                        rt.fields.push(RawField {
                            name,
                            vis: Vis::of(&f.vis),
                            ty: type_repr(&f.ty),
                            node: semantic::ty_node(&f.ty),
                            own_cfg: if ftest { None } else { fcfg },
                            is_test: ftest,
                            line: sp.line,
                            col: sp.column,
                            doc: doc_of(&f.attrs),
                        });
                    }
                }
                syn::Fields::Unnamed(unnamed) => {
                    for (i, f) in unnamed.unnamed.iter().enumerate() {
                        let (fcfg, ftest) = item_own_test(&f.attrs)?;
                        let sp = f.ty.span().start();
                        rt.fields.push(RawField {
                            name: i.to_string(),
                            vis: Vis::of(&f.vis),
                            ty: type_repr(&f.ty),
                            node: semantic::ty_node(&f.ty),
                            own_cfg: if ftest { None } else { fcfg },
                            is_test: ftest,
                            line: sp.line,
                            col: sp.column,
                            doc: doc_of(&f.attrs),
                        });
                    }
                }
                syn::Fields::Unit => {}
            }
        }
        if let Some(vs) = variants {
            for var in vs {
                let (vcfg, vtest) = item_own_test(&var.attrs)?;
                let lc = var.ident.span().start();
                let disc = match &var.discriminant {
                    Some((_, e)) => json!(render_expr(e)),
                    None => Value::Null,
                };
                rt.variants.push(RawVariant {
                    name: var.ident.to_string(),
                    own_cfg: if vtest { None } else { vcfg },
                    is_test: vtest,
                    line: lc.line,
                    col: lc.column,
                    doc: doc_of(&var.attrs),
                    disc,
                });
            }
        }
    }
    let _ = repo_path;
    rf.types.push(rt);
    Ok(())
}

fn impl_target(ty: &syn::Type) -> (Vec<String>, String, bool) {
    let display = render_type(ty);
    match ty {
        syn::Type::Path(tp) if tp.qself.is_none() => {
            let segs: Vec<String> = tp.path.segments.iter().map(|s| s.ident.to_string()).collect();
            let ok = !segs.is_empty();
            (segs, display, ok)
        }
        syn::Type::Paren(p) => impl_target(&p.elem),
        syn::Type::Group(g) => impl_target(&g.elem),
        _ => (Vec::new(), display, false),
    }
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
fn walk_impl(
    im: &syn::ItemImpl,
    inline: &[String],
    in_test: bool,
    outer_cfg: &Option<String>,
    rf: &mut RawFile,
    repo_path: &str,
) -> Result<(), String> {
    let (own_cfg, own_test) = item_own_test(&im.attrs)?;
    let is_test = in_test || own_test;
    let impl_cfg = if is_test { None } else { combine_cfg(outer_cfg.clone(), own_cfg) };
    let (target, target_display, _ok) = impl_target(&im.self_ty);
    let trait_is_copy = im
        .trait_
        .as_ref()
        .and_then(|(_, p, _)| p.segments.last())
        .map(|s| s.ident == "Copy")
        .unwrap_or(false);
    let impl_generics = generic_param_names(&im.generics);
    let mut methods: Vec<RawMethod> = Vec::new();
    let mut trait_fn_count = 0u64;
    for it in &im.items {
        let syn::ImplItem::Fn(m) = it else { continue };
        if im.trait_.is_some() {
            trait_fn_count += 1;
            continue;
        }
        let (mcfg, mtest) = item_own_test(&m.attrs)?;
        let name = m.sig.ident.to_string();
        let (receiver, mutating) = receiver_info(&m.sig.inputs);
        let kind = if receiver == "&self" || receiver == "self" { "getter" } else { "method" };
        let mut params: Vec<Value> = Vec::new();
        let mut param_nodes: Vec<TyNode> = Vec::new();
        for arg in m.sig.inputs.iter().skip(1) {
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
                    param_nodes.push(semantic::ty_node(&pt.ty));
                }
                syn::FnArg::Receiver(_) => {
                    return Err(format!("{repo_path}: unexpected non-first receiver in `{target_display}::{name}`"));
                }
            }
        }
        let returns = match &m.sig.output {
            syn::ReturnType::Default => obj(vec![("kind", json!("unit")), ("name", json!("()")), ("display", json!("()"))]),
            syn::ReturnType::Type(_, ty) => type_repr(ty),
        };
        let returns_node = match &m.sig.output {
            syn::ReturnType::Default => TyNode::Tuple { display: "()".to_string(), elems: Vec::new() },
            syn::ReturnType::Type(_, ty) => semantic::ty_node(ty),
        };
        let lc = m.sig.ident.span().start();
        methods.push(RawMethod {
            name,
            vis: Vis::of(&m.vis),
            receiver,
            returns,
            params,
            returns_node,
            param_nodes,
            generic_params: generic_param_names(&m.sig.generics),
            is_unsafe: m.sig.unsafety.is_some(),
            is_const: m.sig.constness.is_some(),
            is_async: m.sig.asyncness.is_some(),
            mutating,
            kind,
            own_cfg: if mtest { None } else { mcfg },
            is_test: mtest,
            line: lc.line,
            col: lc.column,
            doc: doc_of(&m.attrs),
        });
    }
    rf.impls.push(RawImpl {
        trait_impl: im.trait_.is_some(),
        trait_is_copy,
        target,
        inline: inline.to_vec(),
        generic_params: impl_generics,
        is_test,
        impl_cfg,
        methods,
        trait_fn_count,
    });
    Ok(())
}

fn walk_items(
    items: &[syn::Item],
    rel: &str,
    inline: &[String],
    in_test: bool,
    outer_cfg: &Option<String>,
    rf: &mut RawFile,
    repo_path: &str,
) -> Result<(), String> {
    for item in items {
        match item {
            syn::Item::Struct(s) => {
                walk_type(&s.attrs, &s.vis, &s.ident, &s.generics, "struct", Some(&s.fields), None, None, inline, in_test, outer_cfg, rf, repo_path)?;
            }
            syn::Item::Enum(e) => {
                walk_type(&e.attrs, &e.vis, &e.ident, &e.generics, "enum", None, Some(&e.variants), None, inline, in_test, outer_cfg, rf, repo_path)?;
            }
            syn::Item::Union(u) => {
                let named = syn::Fields::Named(syn::FieldsNamed { brace_token: u.fields.brace_token, named: u.fields.named.clone() });
                walk_type(&u.attrs, &u.vis, &u.ident, &u.generics, "union", Some(&named), None, None, inline, in_test, outer_cfg, rf, repo_path)?;
            }
            syn::Item::Type(t) => {
                walk_type(&t.attrs, &t.vis, &t.ident, &t.generics, "type_alias", None, None, Some(&t.ty), inline, in_test, outer_cfg, rf, repo_path)?;
            }
            syn::Item::Trait(t) => {
                let (_, own_test) = item_own_test(&t.attrs)?;
                if !(in_test || own_test) && vis_public(&t.vis) {
                    rf.pub_traits += 1;
                    rf.pub_trait_items += t.items.len() as u64;
                }
            }
            syn::Item::Impl(im) => {
                walk_impl(im, inline, in_test, outer_cfg, rf, repo_path)?;
            }
            syn::Item::Mod(m) => {
                let (own_cfg, own_test) = item_own_test(&m.attrs)?;
                let decl_test = in_test || own_test;
                rf.mod_decls.push(RawModDecl {
                    inline: inline.to_vec(),
                    name: m.ident.to_string(),
                    vis: Vis::of(&m.vis),
                    is_test: decl_test,
                });
                if let Some((_, content)) = &m.content {
                    let child_test = in_test || own_test;
                    let child_cfg = if child_test { None } else { combine_cfg(outer_cfg.clone(), own_cfg) };
                    let mut next_inline = inline.to_vec();
                    next_inline.push(m.ident.to_string());
                    walk_items(content, rel, &next_inline, child_test, &child_cfg, rf, repo_path)?;
                } else {
                    let child_test = in_test || own_test;
                    let mut subpath = inline.to_vec();
                    subpath.push(m.ident.to_string());
                    let mut candidates: Vec<String> = Vec::new();
                    let mut explicit: Option<String> = None;
                    for attr in &m.attrs {
                        if attr.path().is_ident("path") {
                            if let syn::Meta::NameValue(nv) = &attr.meta {
                                if let syn::Expr::Lit(el) = &nv.value {
                                    if let syn::Lit::Str(s) = &el.lit {
                                        explicit = Some(s.value());
                                    }
                                }
                            }
                        }
                    }
                    if let Some(p) = explicit {
                        let base = if inline.is_empty() { dirname(rel) } else { plain_child_dir(rel, inline) };
                        if p.starts_with('/') {
                            candidates.push(p.trim_start_matches('/').to_string());
                        } else {
                            candidates.push(normalize_rel(&base, &p));
                        }
                    } else {
                        let cdir = plain_child_dir(rel, inline);
                        candidates.push(normalize_rel(&cdir, &format!("{}.rs", m.ident)));
                        candidates.push(normalize_rel(&cdir, &format!("{}/mod.rs", m.ident)));
                    }
                    rf.edges.push(RawEdge { candidates, subpath, test: child_test });
                }
            }
            syn::Item::Use(u) => {
                let (_, use_test) = item_own_test(&u.attrs)?;
                if vis_public(&u.vis) && !(in_test || use_test) {
                    let mut binds: Vec<UseBind> = Vec::new();
                    let mut prefix: Vec<String> = Vec::new();
                    flatten_use(&u.tree, &mut prefix, &mut binds);
                    for b in binds {
                        rf.pub_uses.push(PubUse { inline: inline.to_vec(), local: b.local, target: b.target });
                    }
                }
                if inline.is_empty() {
                    let mut prefix: Vec<String> = Vec::new();
                    flatten_use(&u.tree, &mut prefix, &mut rf.imports);
                }
            }
            syn::Item::Macro(m) => {
                if m.mac.path.is_ident("include") {
                    if let Ok(syn::Lit::Str(s)) = syn::parse2::<syn::Lit>(m.mac.tokens.clone()) {
                        let p = s.value();
                        if !p.contains("$") && !p.starts_with('/') && p.ends_with(".rs") {
                            let target = normalize_rel(&dirname(rel), &p);
                            // include! is only followed at item level (top-level or
                            // inline modules); items land in the current module.
                            rf.edges.push(RawEdge { candidates: vec![target], subpath: inline.to_vec(), test: in_test });
                        }
                    }
                }
            }
            syn::Item::Fn(f) => {
                let (_, own_test) = item_own_test(&f.attrs)?;
                if !(in_test || own_test) && vis_public(&f.vis) {
                    rf.pub_fns += 1;
                }
                if !(in_test || own_test) {
                    rf.fn_local_types += count_fn_local_types(&f.block);
                }
            }
            syn::Item::Const(c) => {
                let (_, own_test) = item_own_test(&c.attrs)?;
                if !(in_test || own_test) && vis_public(&c.vis) {
                    rf.pub_consts += 1;
                }
            }
            syn::Item::Static(s) => {
                let (_, own_test) = item_own_test(&s.attrs)?;
                if !(in_test || own_test) && vis_public(&s.vis) {
                    rf.pub_statics += 1;
                }
            }
            _ => {}
        }
    }
    Ok(())
}

fn extract_raw_file(rel: &str, repo_path: &str, src: &str) -> Result<RawFile, String> {
    let ast = parse_ast(repo_path, src)?;
    let mut rf = RawFile::new(rel);
    walk_items(&ast.items, rel, &[], false, &None, &mut rf, repo_path)?;
    Ok(rf)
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

fn file_module_from_rel(rel: &str) -> Vec<String> {
    let p = if let Some(x) = rel.strip_prefix("wasm-ext/src/") {
        x
    } else if let Some(x) = rel.strip_prefix("src/bin/") {
        x
    } else if let Some(x) = rel.strip_prefix("src/") {
        x
    } else {
        rel
    };
    let p = p.strip_suffix(".rs").unwrap_or(p);
    let p = if p == "mod" {
        ""
    } else if let Some(stripped) = p.strip_suffix("/mod") {
        stripped
    } else {
        p
    };
    p.split('/').filter(|s| !s.is_empty()).map(|s| s.to_string()).collect()
}

/// Crate attribution for files that are not reached from a declared crate
/// root (standalone binaries, build-script helpers, include!-only or platform
/// backend files, unwired test modules).  Mirrors the workspace manifests:
/// `vera20k-core` owns the engine modules, `vera20k` the client modules,
/// `vera20k-wasm-ext` everything under `wasm-ext/src`.
fn crate_for_rel(rel: &str) -> String {
    if rel.starts_with("wasm-ext/src/") {
        return "vera20k_wasm_ext".to_string();
    }
    if let Some(rest) = rel.strip_prefix("src/bin/") {
        let stem = rest.strip_suffix(".rs").unwrap_or(rest).replace('-', "_");
        return format!("vera20k_bin_{stem}");
    }
    let rest = rel.strip_prefix("src/").unwrap_or(rel);
    let first = rest.split('/').next().unwrap_or("");
    let core_dirs = ["assets", "rules", "sim", "map", "net", "util", "tests"];
    let core_files = [
        "core_lib.rs",
        "headless_scenario.rs",
        "rng_continuation.rs",
        "skirmish_launch.rs",
        "skirmish_modes.rs",
        "test_fixture.rs",
        "test_group_cfgs.rs",
        "core_build.rs",
        "ice_build.rs",
        "core_build.rs",
    ];
    if core_dirs.contains(&first) || core_files.contains(&rest) {
        return "vera20k_core".to_string();
    }
    if first == "bin" {
        let stem = rest.strip_prefix("bin/").unwrap_or(rest).strip_suffix(".rs").unwrap_or(rest).replace('-', "_");
        return format!("vera20k_bin_{stem}");
    }
    // Client library modules (`src/lib.rs`: app, render, ui, i18n, audio,
    // asset_tools, architecture_guards, web, entry, subtitle_preview, touch_hud).
    "vera20k".to_string()
}

fn looks_test_path(rel: &str) -> bool {
    let b = rel.rsplit('/').next().unwrap_or(rel);
    b.ends_with("_tests.rs")
        || b == "tests.rs"
        || b.starts_with("test_")
        || rel.contains("/tests/")
        || b == "test_support.rs"
        || b == "test_service.rs"
        || b == "ext_native_host_contract.rs"
}

#[derive(Clone)]
struct Assigned {
    crate_name: String,
    module: Vec<String>,
    is_test: bool,
}

#[derive(Clone)]
struct TypeDecl {
    crate_name: String,
    module: Vec<String>,
    name: String,
    is_emitted: bool,
    is_test: bool,
    emitted_id: Option<String>,
}

#[derive(Clone, Copy, PartialEq, Eq)]
enum Resolution {
    Public(usize),
    NonPublic,
    Unresolved,
}

fn id_for(crate_name: &str, module: &[String], name: &str) -> String {
    if module.is_empty() {
        format!("{crate_name}::{name}")
    } else {
        format!("{crate_name}::{}::{name}", module.join("::"))
    }
}

/// Resolve a path as written inside `module`: `crate::` from the crate root,
/// `self::`/`super::` relative to `module`, anything else relative to `module`
/// (uniform paths, used by `use` declarations and child-module references).
fn canonicalize_path(module: &[String], segs: &[String]) -> Vec<String> {
    let first = segs.first().map(|s| s.as_str()).unwrap_or("");
    let mut out: Vec<String> = Vec::new();
    let mut i = 0usize;
    match first {
        "crate" => {
            i = 1;
        }
        "self" => {
            out = module.to_vec();
            i = 1;
        }
        "super" => {
            out = module.to_vec();
            while i < segs.len() && segs[i] == "super" {
                out.pop();
                i += 1;
            }
        }
        _ => {
            out = module.to_vec();
        }
    }
    for s in &segs[i..] {
        out.push(s.clone());
    }
    out
}

type AliasMap = BTreeMap<(String, Vec<String>, String), (Vec<String>, Vec<String>)>;

/// Look up a crate-relative path directly, then through `use` re-export
/// aliases (named re-exports and globs) declared in the referenced modules.
fn lookup_with_aliases(
    crate_name: &str,
    full: &[String],
    by_module_name: &BTreeMap<(String, Vec<String>, String), usize>,
    aliases: &AliasMap,
) -> Option<usize> {
    if let Some(i) = lookup_decl(by_module_name, &[], crate_name, full) {
        return Some(i);
    }
    // Named re-export: longest module prefix first.
    for k in (1..full.len()).rev() {
        let prefix = full[..k].to_vec();
        let name = full[k].clone();
        if let Some((def_module, target)) = aliases.get(&(crate_name.to_string(), prefix, name)) {
            let mut t = canonicalize_path(def_module, target);
            t.extend_from_slice(&full[k + 1..]);
            if let Some(i) = lookup_decl(by_module_name, &[], crate_name, &t) {
                return Some(i);
            }
        }
    }
    // Glob re-export: `use submodule::*;` / `pub use submodule::*;`.
    for ((c, def_module, local), (target_module, target)) in aliases.iter() {
        if c != crate_name || local != "*" {
            continue;
        }
        if full.len() > def_module.len() && full[..def_module.len()] == def_module[..] {
            let mut t = canonicalize_path(target_module, target);
            t.extend_from_slice(&full[def_module.len()..]);
            if let Some(i) = lookup_decl(by_module_name, &[], crate_name, &t) {
                return Some(i);
            }
        }
    }
    None
}


fn lookup_decl(
    by_module_name: &BTreeMap<(String, Vec<String>, String), usize>,
    decls: &[TypeDecl],
    crate_name: &str,
    full: &[String],
) -> Option<usize> {
    let last = full.last()?.clone();
    let module = full[..full.len() - 1].to_vec();
    by_module_name.get(&(crate_name.to_string(), module, last)).copied().map(|i| {
        let _ = decls;
        i
    })
}

#[allow(clippy::too_many_arguments)]
fn resolve_target(
    imp: &RawImpl,
    file_idx: usize,
    files: &[RawFile],
    assigned: &[Assigned],
    decls: &[TypeDecl],
    by_module_name: &BTreeMap<(String, Vec<String>, String), usize>,
    by_name: &BTreeMap<(String, String), Vec<usize>>,
    aliases: &AliasMap,
) -> Resolution {
    let asg = &assigned[file_idx];
    let crate_name = &asg.crate_name;
    if imp.target.is_empty() {
        return Resolution::Unresolved;
    }
    let mut module = asg.module.clone();
    module.extend(imp.inline.iter().cloned());
    let segs = &imp.target;
    let last = segs.last().unwrap().clone();
    let finish = |idx: usize| -> Resolution {
        if decls[idx].is_emitted {
            Resolution::Public(idx)
        } else {
            Resolution::NonPublic
        }
    };
    // 1. Absolute / explicitly relative first segment.
    let first = segs[0].as_str();
    if matches!(first, "crate" | "self" | "super") {
        let full = canonicalize_path(&module, segs);
        if let Some(idx) = lookup_with_aliases(crate_name, &full, by_module_name, aliases) {
            return finish(idx);
        }
        return Resolution::Unresolved;
    }
    // 2. Directly relative: `impl foo::Bar` inside the same module.
    let mut direct = module.clone();
    direct.extend_from_slice(&segs[..segs.len() - 1]);
    direct.push(last.clone());
    if let Some(idx) = lookup_with_aliases(crate_name, &direct, by_module_name, aliases) {
        return finish(idx);
    }
    // 3. Imported binding in this file (`use super::Foo;`, `use crate::x::Foo;`).
    let rf = &files[file_idx];
    for b in &rf.imports {
        if b.local == first {
            let mut t = canonicalize_path(&module, &b.target);
            t.extend_from_slice(&segs[1..]);
            if let Some(idx) = lookup_with_aliases(crate_name, &t, by_module_name, aliases) {
                return finish(idx);
            }
        }
    }
    // 4. Ancestor modules (a child module can name a parent module's type
    //    through `super::` or an inherited import; unqualified names may also
    //    refer to it in syntactic code).
    if segs.len() == 1 {
        let mut k = module.len();
        while k > 0 {
            k -= 1;
            let mut candidate = module[..k].to_vec();
            candidate.push(last.clone());
            if let Some(idx) = lookup_with_aliases(crate_name, &candidate, by_module_name, aliases) {
                return finish(idx);
            }
        }
    }
    // 5. Unique type with that name in the same crate.
    if let Some(cands) = by_name.get(&(crate_name.clone(), last.clone())) {
        if cands.len() == 1 {
            return finish(cands[0]);
        }
    }
    Resolution::Unresolved
}

struct AstOutcome {
    types: Vec<Value>,
    members: Vec<Value>,
    counts: Value,
    rust_roots: Vec<String>,
    type_graph: Option<Value>,
}

struct EmittedType {
    file_idx: usize,
    raw_idx: usize,
    base_id: String,
    final_id: String,
    line: usize,
    col: usize,
}

fn extract_ast(ctx: &mut Ctx, version: InvVersion) -> Result<AstOutcome, String> {
    let v2 = version == InvVersion::V2;
    let mut all: Vec<PathBuf> = Vec::new();
    for d in SCOPE_RUST_DIRS {
        let root = ctx.oreo_abs.join(d);
        if root.is_dir() {
            collect_rs_files(&root, &mut all)?;
        }
    }
    let mut files: Vec<(String, String)> = Vec::new(); // (rel, repo_path)
    for abs in all {
        let rel = abs
            .strip_prefix(&ctx.oreo_abs)
            .map_err(|e| format!("path strip: {e}"))?
            .to_string_lossy()
            .replace('\\', "/");
        files.push((rel, String::new()));
    }
    files.sort_by(|a, b| a.0.cmp(&b.0));
    if files.is_empty() {
        return Err("no Rust sources found under Oreo/src or Oreo/wasm-ext/src".to_string());
    }
    // Load every source (also records it as a hashed provenance input).
    let mut loaded: Vec<(String, String, String)> = Vec::new();
    for (rel, _) in &files {
        let src = ctx.load_oreo(rel)?;
        let repo_path = format!("{}/{}", ctx.oreo_name, rel);
        loaded.push((rel.clone(), repo_path, src));
    }
    // Parallel per-file parse + raw extraction.  syn ASTs are not Send, so each
    // worker parses and immediately lowers to owned, Send facts.
    let n_workers = std::thread::available_parallelism().map(|n| n.get()).unwrap_or(1).clamp(1, 8);
    let chunk = (loaded.len() + n_workers - 1) / n_workers;
    let mut raw: Vec<RawFile> = Vec::with_capacity(loaded.len());
    let mut errors: Vec<String> = Vec::new();
    std::thread::scope(|scope| {
        let mut handles = Vec::new();
        for part in loaded.chunks(chunk) {
            handles.push(scope.spawn(move || -> Vec<Result<RawFile, String>> {
                part.iter().map(|(rel, repo_path, src)| extract_raw_file(rel, repo_path, src)).collect()
            }));
        }
        for h in handles {
            match h.join() {
                Ok(results) => {
                    for r in results {
                        match r {
                            Ok(rf) => raw.push(rf),
                            Err(e) => errors.push(e),
                        }
                    }
                }
                Err(_) => errors.push("extractor worker thread panicked".to_string()),
            }
        }
    });
    if !errors.is_empty() {
        errors.sort();
        return Err(errors.join("; "));
    }
    raw.sort_by(|a, b| a.rel.cmp(&b.rel));
    if raw.len() != loaded.len() {
        return Err(format!("internal error: extracted {} files but loaded {}", raw.len(), loaded.len()));
    }
    let file_index: BTreeMap<String, usize> = raw.iter().enumerate().map(|(i, f)| (f.rel.clone(), i)).collect();

    // Resolve module edges to existing files.
    let mut adj: Vec<Vec<(usize, Vec<String>, bool)>> = vec![Vec::new(); raw.len()];
    let mut unresolved_mod_edges: u64 = 0;
    for (i, f) in raw.iter().enumerate() {
        for e in &f.edges {
            match e.candidates.iter().find_map(|c| file_index.get(c).copied()) {
                Some(t) => adj[i].push((t, e.subpath.clone(), e.test)),
                None => unresolved_mod_edges += 1,
            }
        }
    }

    // Roots in priority order: library roots first (they own the public API),
    // then binaries, then build-script roots.
    let mut roots: Vec<(String, String)> = vec![
        ("src/core_lib.rs".to_string(), "vera20k_core".to_string()),
        ("src/lib.rs".to_string(), "vera20k".to_string()),
        ("wasm-ext/src/lib.rs".to_string(), "vera20k_wasm_ext".to_string()),
        ("src/main.rs".to_string(), "vera20k_bin_main".to_string()),
    ];
    for f in &raw {
        if f.rel.starts_with("src/bin/") {
            roots.push((f.rel.clone(), crate_for_rel(&f.rel)));
        }
    }
    for (rel, crate_name) in [("src/core_build.rs", "vera20k_core_build"), ("src/ice_build.rs", "vera20k_ice_build")] {
        roots.push((rel.to_string(), crate_name.to_string()));
    }
    let mut assigned: Vec<Option<Assigned>> = vec![None; raw.len()];
    let mut orphan_live: Vec<String> = Vec::new();
    let mut orphan_test: Vec<String> = Vec::new();
    for (root_rel, crate_name) in &roots {
        let Some(&ri) = file_index.get(root_rel) else { continue };
        if assigned[ri].is_some() {
            continue;
        }
        assigned[ri] = Some(Assigned { crate_name: crate_name.clone(), module: Vec::new(), is_test: false });
        let mut queue: std::collections::VecDeque<usize> = std::collections::VecDeque::new();
        queue.push_back(ri);
        while let Some(cur) = queue.pop_front() {
            let Some(parent) = assigned[cur].clone() else { continue };
            for (to, subpath, edge_test) in &adj[cur] {
                let child_test = parent.is_test || *edge_test;
                let mut child_module = parent.module.clone();
                child_module.extend(subpath.iter().cloned());
                match &mut assigned[*to] {
                    None => {
                        assigned[*to] = Some(Assigned { crate_name: parent.crate_name.clone(), module: child_module, is_test: child_test });
                        queue.push_back(*to);
                    }
                    Some(old) => {
                        if old.is_test && !child_test {
                            old.is_test = false;
                            queue.push_back(*to);
                        }
                    }
                }
            }
        }
    }
    // Files not reachable from any declared root: test-looking orphans are
    // cfg(test)-only targets (e.g. unwired `*_tests.rs`); all others are live
    // standalone semantic sources and are inventoried with a file-derived
    // module path (e.g. platform backends selected by `cfg_attr(path = ..)`).
    for (i, f) in raw.iter().enumerate() {
        if assigned[i].is_some() {
            continue;
        }
        let crate_name = crate_for_rel(&f.rel);
        let module = file_module_from_rel(&f.rel);
        let test = looks_test_path(&f.rel);
        if test {
            orphan_test.push(f.rel.clone());
        } else {
            orphan_live.push(f.rel.clone());
        }
        assigned[i] = Some(Assigned { crate_name, module, is_test: test });
    }
    let assigned: Vec<Assigned> = assigned.into_iter().map(|a| a.unwrap()).collect();

    // ------------------------------------------------------------------
    // Types: emit every non-test public declaration, count exclusions.
    // ------------------------------------------------------------------
    let mut excl: BTreeMap<String, u64> = BTreeMap::new();
    for k in EXCL_KEYS {
        excl.insert((*k).to_string(), 0u64);
    }
    let mut pending_types: Vec<EmittedType> = Vec::new();
    let mut other_public: BTreeMap<String, u64> = BTreeMap::new();
    for key in ["functions", "constants", "statics", "traits", "trait_items"] {
        other_public.insert(key.to_string(), 0u64);
    }
    for (fi, rf) in raw.iter().enumerate() {
        let asg = &assigned[fi];
        if asg.is_test {
            for _t in &rf.types {
                bump(&mut excl, "cfg_test_types");
            }
            continue;
        }
        *other_public.entry("functions".into()).or_insert(0) += rf.pub_fns;
        *other_public.entry("constants".into()).or_insert(0) += rf.pub_consts;
        *other_public.entry("statics".into()).or_insert(0) += rf.pub_statics;
        *other_public.entry("traits".into()).or_insert(0) += rf.pub_traits;
        *other_public.entry("trait_items".into()).or_insert(0) += rf.pub_trait_items;
        excl.entry("traits_skipped".into()).and_modify(|v| *v += rf.pub_traits);
        excl.entry("function_local_types".into()).and_modify(|v| *v += rf.fn_local_types);
        for (ti, t) in rf.types.iter().enumerate() {
            if t.is_test {
                bump(&mut excl, "cfg_test_types");
                continue;
            }
            match t.vis {
                Vis::Restricted => {
                    bump(&mut excl, "restricted_types");
                }
                Vis::Private => {
                    bump(&mut excl, "private_types");
                }
                Vis::Public => {
                    let mut module = asg.module.clone();
                    module.extend(t.inline.iter().cloned());
                    let base_id = id_for(&asg.crate_name, &module, &t.name);
                    let _ = &module;
                    pending_types.push(EmittedType {
                        file_idx: fi,
                        raw_idx: ti,
                        base_id,
                        final_id: String::new(),
                        line: t.line,
                        col: t.col,
                    });
                }
            }
        }
    }
    pending_types.sort_by(|a, b| {
        a.base_id
            .cmp(&b.base_id)
            .then_with(|| raw[a.file_idx].rel.cmp(&raw[b.file_idx].rel))
            .then_with(|| a.line.cmp(&b.line))
            .then_with(|| a.col.cmp(&b.col))
    });
    let mut disambiguated_type_ids: Vec<String> = Vec::new();
    let mut used_ids: BTreeSet<String> = BTreeSet::new();
    for pt in &mut pending_types {
        let mut candidate = pt.base_id.clone();
        if used_ids.contains(&candidate) {
            candidate = format!("{}@{}", pt.base_id, pt.line);
            if used_ids.contains(&candidate) {
                candidate = format!("{}@{}:{}", pt.base_id, pt.line, pt.col);
            }
            let mut extra = 1u64;
            while used_ids.contains(&candidate) {
                extra += 1;
                candidate = format!("{}@{}:{}#{}", pt.base_id, pt.line, pt.col, extra);
            }
            disambiguated_type_ids.push(candidate.clone());
        }
        used_ids.insert(candidate.clone());
        pt.final_id = candidate;
    }
    disambiguated_type_ids.sort();
    // decl map (file_idx, raw_idx) -> emitted type index
    let mut emitted_by_raw: BTreeMap<(usize, usize), usize> = BTreeMap::new();
    for (ei, pt) in pending_types.iter().enumerate() {
        emitted_by_raw.insert((pt.file_idx, pt.raw_idx), ei);
    }
    // Declarations available to impl resolution.  Live impls resolve against
    // non-test declarations only; impls inside cfg(test) modules may also
    // target test-local types (which are never emitted as facts).
    let mut decls: Vec<TypeDecl> = Vec::new();
    for (fi, rf) in raw.iter().enumerate() {
        let asg = &assigned[fi];
        for (ti, t) in rf.types.iter().enumerate() {
            let mut module = asg.module.clone();
            module.extend(t.inline.iter().cloned());
            let emitted = emitted_by_raw.get(&(fi, ti)).map(|ei| pending_types[*ei].final_id.clone());
            decls.push(TypeDecl {
                crate_name: asg.crate_name.clone(),
                module,
                name: t.name.clone(),
                is_emitted: emitted.is_some(),
                is_test: asg.is_test || t.is_test,
                emitted_id: emitted,
            });
        }
    }
    let mut by_module_name: BTreeMap<(String, Vec<String>, String), usize> = BTreeMap::new();
    let mut by_name: BTreeMap<(String, String), Vec<usize>> = BTreeMap::new();
    let mut by_module_name_live: BTreeMap<(String, Vec<String>, String), usize> = BTreeMap::new();
    let mut by_name_live: BTreeMap<(String, String), Vec<usize>> = BTreeMap::new();
    for (di, d) in decls.iter().enumerate() {
        by_name.entry((d.crate_name.clone(), d.name.clone())).or_default().push(di);
        let key = (d.crate_name.clone(), d.module.clone(), d.name.clone());
        match by_module_name.get(&key).copied() {
            None => {
                by_module_name.insert(key.clone(), di);
            }
            Some(prev) => {
                // Prefer the emitted (public) declaration in cfg-disjoint
                // duplicates; otherwise keep the first declaration.
                if d.is_emitted && !decls[prev].is_emitted {
                    by_module_name.insert(key.clone(), di);
                }
            }
        }
        if !d.is_test {
            by_name_live.entry((d.crate_name.clone(), d.name.clone())).or_default().push(di);
            match by_module_name_live.get(&key).copied() {
                None => {
                    by_module_name_live.insert(key, di);
                }
                Some(prev) => {
                    if d.is_emitted && !decls[prev].is_emitted {
                        by_module_name_live.insert(key, di);
                    }
                }
            }
        }
    }
    // Re-export aliases: (crate, defining module, local name) -> (defining
    // module, target path as written).  Used to follow `pub use`/`pub(crate)
    // use` paths (`crate::sim::world::ObjectSubstrate` -> substrate module).
    let mut aliases: AliasMap = BTreeMap::new();
    for (fi, rf) in raw.iter().enumerate() {
        let asg = &assigned[fi];
        for b in &rf.imports {
            aliases
                .entry((asg.crate_name.clone(), asg.module.clone(), b.local.clone()))
                .or_insert((asg.module.clone(), b.target.clone()));
        }
    }

    // ------------------------------------------------------------------
    // v2 preparation: type ids/kinds, alias contexts, Copy proofs, resolver
    // and public reachability.  None of these mutate the v1 fact stream.
    // ------------------------------------------------------------------
    let type_kinds: BTreeMap<String, &'static str> = pending_types
        .iter()
        .map(|pt| (pt.final_id.clone(), raw[pt.file_idx].types[pt.raw_idx].kind))
        .collect();
    let emitted_type_params: BTreeMap<String, Vec<String>> = pending_types
        .iter()
        .map(|pt| (pt.final_id.clone(), raw[pt.file_idx].types[pt.raw_idx].type_params.clone()))
        .collect();
    let mut alias_ctx: semantic::AliasCtx = BTreeMap::new();
    for pt in &pending_types {
        let t = &raw[pt.file_idx].types[pt.raw_idx];
        if let Some(alias) = &t.alias_ty {
            let mut module = assigned[pt.file_idx].module.clone();
            module.extend(t.inline.iter().cloned());
            alias_ctx.insert(
                pt.final_id.clone(),
                (
                    alias.clone(),
                    semantic::RCtx {
                        crate_name: assigned[pt.file_idx].crate_name.clone(),
                        file_idx: pt.file_idx,
                        module,
                        generics: t.type_params.clone(),
                        owner_id: Some(pt.final_id.clone()),
                    },
                ),
            );
        }
    }
    let mut copy_ids: BTreeSet<String> = BTreeSet::new();
    for pt in &pending_types {
        if raw[pt.file_idx].types[pt.raw_idx].derives_copy {
            copy_ids.insert(pt.final_id.clone());
        }
    }
    for (fi, rf) in raw.iter().enumerate() {
        if assigned[fi].is_test {
            continue;
        }
        for imp in &rf.impls {
            if !imp.trait_impl || !imp.trait_is_copy || imp.is_test || imp.impl_cfg.is_some() {
                continue;
            }
            let res = resolve_target(imp, fi, &raw, &assigned, &decls, &by_module_name_live, &by_name_live, &aliases);
            if let Resolution::Public(di) = res {
                if let Some(id) = &decls[di].emitted_id {
                    copy_ids.insert(id.clone());
                }
            }
        }
    }
    let resolver = semantic::TypeResolver {
        raw: &raw,
        decls: &decls,
        by_module_name: &by_module_name_live,
        by_name: &by_name_live,
        aliases: &aliases,
        alias_ctx: &alias_ctx,
        type_kinds: &type_kinds,
    };
    let reach = if v2 {
        let pending: Vec<semantic::PendingType> = pending_types
            .iter()
            .map(|pt| semantic::PendingType { final_id: pt.final_id.clone(), file_idx: pt.file_idx, raw_idx: pt.raw_idx })
            .collect();
        Some(semantic::compute_reachability(&raw, &assigned, &pending, &decls, &by_module_name_live))
    } else {
        None
    };

    // ------------------------------------------------------------------
    // Emit type rows + fields/variants; then impls/methods.
    // ------------------------------------------------------------------
    let mut types_out: Vec<Value> = Vec::new();
    let mut members_out: Vec<Value> = Vec::new();
    let mut per_type: BTreeMap<String, BTreeMap<String, u64>> = BTreeMap::new();
    let pt_keys = ["auto", "deferred", "eligible_getters", "fields", "variants", "getters", "methods", "unsafe", "mutating", "assoc_fns", "cfg_conditional"];
    let pt_v2_keys = [
        "auto_getter_zeroarg",
        "auto_callable_method",
        "auto_by_value_copy",
        "deferred_unsupported_param",
        "deferred_unsupported_return",
        "deferred_by_value_non_copy",
        "read_only",
        "return_supported",
        "params_supported",
    ];
    for (ei, pt) in pending_types.iter().enumerate() {
        let _ = ei;
        let rf = &raw[pt.file_idx];
        let t = &rf.types[pt.raw_idx];
        let repo_path = format!("{}/{}", ctx.oreo_name, rf.rel);
        let mut type_pairs: Vec<(&str, Value)> = vec![
            ("id", json!(pt.final_id)),
            ("name", json!(t.name)),
            ("kind", json!(t.kind)),
            ("visibility", json!("public")),
            ("file", json!(repo_path)),
            ("span", json!([t.line, t.col])),
            ("doc", json!(t.doc)),
            ("generics", json!(t.generics)),
            ("cfg", match &t.cfg {
                Some(c) => json!(c),
                None => Value::Null,
            }),
        ];
        if v2 {
            let reach_obj = reach
                .as_ref()
                .and_then(|r| r.per_type.get(&pt.final_id))
                .cloned()
                .unwrap_or(Value::Null);
            let exported = reach_obj["exported"].as_bool().unwrap_or(false);
            type_pairs.push(("exported", json!(exported)));
            type_pairs.push(("reachability", reach_obj));
            if let Some((alias_node, alias_ctx)) = alias_ctx.get(&pt.final_id) {
                type_pairs.push(("alias_of", resolver.resolve(alias_node, alias_ctx)));
            }
        }
        types_out.push(obj(type_pairs));
        let mut m = BTreeMap::new();
        for k in pt_keys {
            m.insert(k.to_string(), 0u64);
        }
        if v2 {
            for k in pt_v2_keys {
                m.insert(k.to_string(), 0u64);
            }
        }
        per_type.insert(pt.final_id.clone(), m);
        let field_ctx = {
            let mut module = assigned[pt.file_idx].module.clone();
            module.extend(t.inline.iter().cloned());
            semantic::RCtx {
                crate_name: assigned[pt.file_idx].crate_name.clone(),
                file_idx: pt.file_idx,
                module,
                generics: t.type_params.clone(),
                owner_id: Some(pt.final_id.clone()),
            }
        };
        // Fields.
        for f in &t.fields {
            if f.is_test {
                bump(&mut excl, "cfg_test_fields");
                continue;
            }
            match f.vis {
                Vis::Restricted => {
                    bump(&mut excl, "restricted_fields");
                    continue;
                }
                Vis::Private => {
                    bump(&mut excl, "private_fields");
                    continue;
                }
                Vis::Public => {}
            }
            let cfg = combine_cfg(t.cfg.clone(), f.own_cfg.clone());
            let (eligibility, reason) = if cfg.is_some() { ("deferred", Some("cfg-conditional")) } else { ("auto", None) };
            let mut returns = f.ty.clone();
            let mut field_pairs: Vec<(&str, Value)> = vec![
                ("id", json!(format!("{}#{}", pt.final_id, f.name))),
                ("owner", json!(pt.final_id)),
                ("owner_name", json!(t.name)),
                ("name", json!(f.name)),
                ("kind", json!("field")),
                ("visibility", json!("public")),
                ("receiver", json!("none")),
                ("returns", returns.clone()),
                ("params", json!([])),
                ("unsafe", json!(false)),
                ("const", json!(false)),
                ("async", json!(false)),
                ("mutating", json!(false)),
                ("cfg", match &cfg {
                    Some(c) => json!(c),
                    None => Value::Null,
                }),
                ("doc", json!(f.doc)),
                ("file", json!(repo_path)),
                ("span", json!([f.line, f.col])),
                ("eligibility", json!(eligibility)),
                ("reason", match reason {
                    Some(r) => json!(r),
                    None => Value::Null,
                }),
            ];
            if v2 {
                let res = resolver.resolve(&f.node, &field_ctx);
                let ret_supported = res["supported"].as_bool().unwrap_or(false);
                if let Some(o) = returns.as_object_mut() {
                    o.insert("resolution".to_string(), res);
                }
                for p in field_pairs.iter_mut() {
                    if p.0 == "returns" {
                        p.1 = returns.clone();
                    }
                }
                let deferred: Vec<&str> = if cfg.is_some() { vec!["cfg-conditional"] } else { vec![] };
                field_pairs.push(("receiver_class", json!("none")));
                field_pairs.push(("access", json!("field")));
                field_pairs.push(("read_only", json!(false)));
                field_pairs.push(("category", json!(if eligibility == "auto" { "field-auto" } else { "field-cfg-conditional" })));
                field_pairs.push(("deferred_reasons", json!(deferred)));
                field_pairs.push(("return_supported", json!(ret_supported)));
                field_pairs.push(("params_supported", json!(true)));
            }
            members_out.push(obj(field_pairs));
        }
        // Enum variants.
        for v in &t.variants {
            if v.is_test {
                bump(&mut excl, "cfg_test_variants");
                continue;
            }
            let cfg = combine_cfg(t.cfg.clone(), v.own_cfg.clone());
            let (eligibility, reason) = if cfg.is_some() { ("deferred", Some("cfg-conditional")) } else { ("auto", None) };
            let mut variant_pairs: Vec<(&str, Value)> = vec![
                ("id", json!(format!("{}#{}", pt.final_id, v.name))),
                ("owner", json!(pt.final_id)),
                ("owner_name", json!(t.name)),
                ("name", json!(v.name)),
                ("kind", json!("variant")),
                ("visibility", json!("public")),
                ("receiver", json!("none")),
                ("returns", obj(vec![("kind", json!("other")), ("name", json!(t.name)), ("display", json!(t.name))])),
                ("params", json!([])),
                ("unsafe", json!(false)),
                ("const", json!(false)),
                ("async", json!(false)),
                ("mutating", json!(false)),
                ("cfg", match &cfg {
                    Some(c) => json!(c),
                    None => Value::Null,
                }),
                ("discriminant", v.disc.clone()),
                ("doc", json!(v.doc)),
                ("file", json!(repo_path)),
                ("span", json!([v.line, v.col])),
                ("eligibility", json!(eligibility)),
                ("reason", match reason {
                    Some(r) => json!(r),
                    None => Value::Null,
                }),
            ];
            if v2 {
                let deferred: Vec<&str> = if cfg.is_some() { vec!["cfg-conditional"] } else { vec![] };
                variant_pairs.push(("receiver_class", json!("none")));
                variant_pairs.push(("access", json!("variant")));
                variant_pairs.push(("read_only", json!(false)));
                variant_pairs.push(("category", json!(if eligibility == "auto" { "variant-auto" } else { "variant-cfg-conditional" })));
                variant_pairs.push(("deferred_reasons", json!(deferred)));
                variant_pairs.push(("return_supported", json!(true)));
                variant_pairs.push(("params_supported", json!(true)));
            }
            members_out.push(obj(variant_pairs));
        }
    }

    // Impls.
    for (fi, rf) in raw.iter().enumerate() {
        let asg = &assigned[fi];
        let file_test = asg.is_test;
        let repo_path = format!("{}/{}", ctx.oreo_name, rf.rel);
        for imp in &rf.impls {
            let res = if file_test || imp.is_test {
                resolve_target(imp, fi, &raw, &assigned, &decls, &by_module_name, &by_name, &aliases)
            } else {
                resolve_target(imp, fi, &raw, &assigned, &decls, &by_module_name_live, &by_name_live, &aliases)
            };
            if imp.trait_impl {
                match res {
                    Resolution::Public(_) => {
                        bump(&mut excl, "trait_impls");
                        excl.entry("trait_impl_methods".into()).and_modify(|v| *v += imp.trait_fn_count);
                    }
                    Resolution::NonPublic => {
                        bump(&mut excl, "trait_impls_non_public");
                    }
                    Resolution::Unresolved => {
                        bump(&mut excl, "trait_impls_unresolved");
                    }
                }
                continue;
            }
            let Resolution::Public(di) = res else {
                match res {
                    Resolution::NonPublic => {
                        bump(&mut excl, "inherent_impls_non_public");
                    }
                    Resolution::Unresolved => {
                        bump(&mut excl, "inherent_impls_unresolved");
                    }
                    Resolution::Public(_) => {}
                }
                continue;
            };
            let decl = &decls[di];
            let Some(owner_id) = decl.emitted_id.clone() else { continue };
            let owner_name = decl.name.clone();
            for m in &imp.methods {
                if file_test || imp.is_test || m.is_test {
                    bump(&mut excl, "cfg_test_methods");
                    continue;
                }
                match m.vis {
                    Vis::Restricted => {
                        bump(&mut excl, "restricted_methods");
                        continue;
                    }
                    Vis::Private => {
                        bump(&mut excl, "private_methods");
                        continue;
                    }
                    Vis::Public => {}
                }
                let cfg = combine_cfg(imp.impl_cfg.clone(), m.own_cfg.clone());
                let v1_reason: Option<&str> = if m.is_unsafe {
                    Some("unsafe")
                } else if m.mutating {
                    Some("mutating-receiver")
                } else if m.receiver == "none" {
                    Some("associated-function")
                } else if m.kind == "getter" {
                    if cfg.is_some() {
                        Some("cfg-conditional")
                    } else {
                        None
                    }
                } else {
                    Some("non-read-receiver")
                };
                let mut eligibility = if v1_reason.is_none() { "auto" } else { "deferred" };
                let mut reason_string: Option<String> = v1_reason.map(|s| s.to_string());
                let mut returns_val = m.returns.clone();
                let mut params_val = Value::Array(m.params.clone());
                let mut extra: Vec<(&str, Value)> = Vec::new();
                if v2 {
                    let mut module = assigned[fi].module.clone();
                    module.extend(imp.inline.iter().cloned());
                    let mut generics = emitted_type_params.get(&owner_id).cloned().unwrap_or_default();
                    generics.extend(imp.generic_params.iter().cloned());
                    generics.extend(m.generic_params.iter().cloned());
                    let mctx = semantic::RCtx {
                        crate_name: assigned[fi].crate_name.clone(),
                        file_idx: fi,
                        module,
                        generics,
                        owner_id: Some(owner_id.clone()),
                    };
                    let ret_res = resolver.resolve(&m.returns_node, &mctx);
                    let ret_sup = semantic::return_supported(&ret_res);
                    if let Some(o) = returns_val.as_object_mut() {
                        o.insert("resolution".to_string(), ret_res.clone());
                    }
                    let mut params_arr: Vec<Value> = Vec::new();
                    let mut any_param_bad = false;
                    for (idx, pv) in m.params.iter().enumerate() {
                        let mut po = pv.as_object().cloned().unwrap_or_default();
                        let pr = match m.param_nodes.get(idx) {
                            Some(pn) => resolver.resolve(pn, &mctx),
                            None => json!({"shape": "unknown", "supported": false, "unsupported_reasons": ["unknown"]}),
                        };
                        if !semantic::param_supported(&pr) {
                            any_param_bad = true;
                        }
                        po.insert("resolution".to_string(), pr);
                        params_arr.push(Value::Object(po));
                    }
                    params_val = Value::Array(params_arr);
                    let recv_class = match m.receiver.as_str() {
                        "&self" => "shared-ref",
                        "self" => "by-value",
                        "&mut self" => "mut-ref",
                        "mut self" => "mut-value",
                        "none" => "associated",
                        _ => "typed",
                    };
                    let owner_copy = copy_ids.contains(&owner_id);
                    let read_only = recv_class == "shared-ref" || (recv_class == "by-value" && owner_copy);
                    let mut reasons: Vec<&str> = Vec::new();
                    if m.is_unsafe {
                        reasons.push("unsafe");
                    }
                    if m.is_async {
                        reasons.push("async");
                    }
                    if m.mutating {
                        reasons.push("mutating-receiver");
                    } else if m.receiver == "none" {
                        reasons.push("associated-function");
                    } else if recv_class == "typed" {
                        reasons.push("non-read-receiver");
                    } else if recv_class == "by-value" && !owner_copy {
                        reasons.push("by-value-receiver");
                    }
                    if cfg.is_some() {
                        reasons.push("cfg-conditional");
                    }
                    if read_only {
                        if any_param_bad {
                            reasons.push("unsupported-parameter-type");
                        }
                        if !ret_sup {
                            reasons.push("unsupported-return-type");
                        }
                    }
                    let auto = reasons.is_empty();
                    eligibility = if auto { "auto" } else { "deferred" };
                    reason_string = reasons.first().map(|s| s.to_string());
                    let access = if auto {
                        if m.params.is_empty() { "getter" } else { "callable-method" }
                    } else {
                        "deferred"
                    };
                    let category = if auto {
                        if recv_class == "shared-ref" {
                            if m.params.is_empty() { "auto-getter-zeroarg" } else { "auto-callable-method" }
                        } else if m.params.is_empty() {
                            "auto-getter-by-value-copy"
                        } else {
                            "auto-callable-method-by-value-copy"
                        }
                    } else {
                        match reasons.first().copied().unwrap_or("") {
                            "unsafe" => "deferred-unsafe",
                            "async" => "deferred-async",
                            "mutating-receiver" => "deferred-mutating",
                            "associated-function" => "deferred-associated",
                            "non-read-receiver" => "deferred-typed-receiver",
                            "by-value-receiver" => "deferred-by-value-non-copy",
                            "cfg-conditional" => "deferred-cfg",
                            "unsupported-parameter-type" => "deferred-unsupported-param",
                            "unsupported-return-type" => "deferred-unsupported-return",
                            other => return Err(format!("internal: unknown deferred reason {other}")),
                        }
                    };
                    extra.push(("receiver_class", json!(recv_class)));
                    extra.push(("access", json!(access)));
                    extra.push(("read_only", json!(read_only)));
                    extra.push(("category", json!(category)));
                    extra.push(("deferred_reasons", json!(reasons)));
                    extra.push(("return_supported", json!(ret_sup)));
                    extra.push(("params_supported", json!(!any_param_bad)));
                }
                let mut method_pairs: Vec<(&str, Value)> = vec![
                    ("id", json!(format!("{owner_id}#{}", m.name))),
                    ("owner", json!(owner_id)),
                    ("owner_name", json!(owner_name)),
                    ("name", json!(m.name)),
                    ("kind", json!(m.kind)),
                    ("visibility", json!("public")),
                    ("receiver", json!(m.receiver)),
                    ("returns", returns_val),
                    ("params", params_val),
                    ("unsafe", json!(m.is_unsafe)),
                    ("const", json!(m.is_const)),
                    ("async", json!(m.is_async)),
                    ("mutating", json!(m.mutating)),
                    ("cfg", match &cfg {
                        Some(c) => json!(c),
                        None => Value::Null,
                    }),
                    ("doc", json!(m.doc)),
                    ("file", json!(repo_path)),
                    ("span", json!([m.line, m.col])),
                    ("eligibility", json!(eligibility)),
                    ("reason", match &reason_string {
                        Some(r) => json!(r),
                        None => Value::Null,
                    }),
                ];
                method_pairs.extend(extra);
                members_out.push(obj(method_pairs));
            }
        }
    }

    // Deterministic ordering + member id disambiguation (same policy as the
    // first slice: plain `owner#name`, colliding groups get `owner#kind:name`,
    // repeated same-kind declarations get `@line`).
    types_out.sort_by(|a, b| a["id"].as_str().unwrap_or("").cmp(b["id"].as_str().unwrap_or("")));
    members_out.sort_by(|a, b| {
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
    for m in &members_out {
        let key = (m["owner"].as_str().unwrap_or("").to_string(), m["name"].as_str().unwrap_or("").to_string());
        *name_counts.entry(key).or_insert(0) += 1;
        let key3 = (
            m["owner"].as_str().unwrap_or("").to_string(),
            m["kind"].as_str().unwrap_or("").to_string(),
            m["name"].as_str().unwrap_or("").to_string(),
        );
        *kind_name_counts.entry(key3).or_insert(0) += 1;
    }
    let mut disambiguated_ids: Vec<String> = Vec::new();
    for m in &mut members_out {
        let owner = m["owner"].as_str().unwrap_or("").to_string();
        let name = m["name"].as_str().unwrap_or("").to_string();
        if name_counts.get(&(owner.clone(), name.clone())).copied().unwrap_or(0) > 1 {
            let kind = m["kind"].as_str().unwrap_or("").to_string();
            let mut key = format!("{owner}#{kind}:{name}");
            if kind_name_counts
                .get(&(owner.clone(), kind.clone(), name.clone()))
                .copied()
                .unwrap_or(0)
                > 1
            {
                key.push_str(&format!("@{}", m["span"][0].as_u64().unwrap_or(0)));
            }
            m["id"] = json!(key.clone());
            disambiguated_ids.push(key);
        }
    }
    disambiguated_ids.sort();
    let mut id_counts: BTreeMap<String, u64> = BTreeMap::new();
    for m in &members_out {
        *id_counts.entry(m["id"].as_str().unwrap_or("").to_string()).or_insert(0) += 1;
    }
    let duplicate_ids: Vec<String> = id_counts.iter().filter(|(_, n)| **n > 1).map(|(id, _)| id.clone()).collect();
    if !duplicate_ids.is_empty() {
        return Err(format!("member id collision (owner#name not unique): {}. Refusing to emit an ambiguous inventory.", duplicate_ids.join(", ")));
    }

    // Counts.
    let mut by_type_kind: BTreeMap<String, u64> = BTreeMap::new();
    let mut non_test_cfg_types = 0u64;
    for t in &types_out {
        *by_type_kind.entry(t["kind"].as_str().unwrap_or("").to_string()).or_insert(0) += 1;
        if !t["cfg"].is_null() {
            non_test_cfg_types += 1;
        }
    }
    let mut by_kind: BTreeMap<String, u64> = BTreeMap::new();
    let mut by_eligibility: BTreeMap<String, u64> = BTreeMap::new();
    let mut by_reason: BTreeMap<String, u64> = BTreeMap::new();
    by_reason.insert("none".to_string(), 0);
    let mut by_category: BTreeMap<String, u64> = BTreeMap::new();
    let mut by_access: BTreeMap<String, u64> = BTreeMap::new();
    let mut by_receiver_class: BTreeMap<String, u64> = BTreeMap::new();
    let mut by_deferred_reason: BTreeMap<String, u64> = BTreeMap::new();
    let mut by_kind_eligibility: BTreeMap<String, BTreeMap<String, u64>> = BTreeMap::new();
    let mut by_kind_reason: BTreeMap<String, BTreeMap<String, u64>> = BTreeMap::new();
    let mut return_support_counts: [u64; 2] = [0, 0];
    let mut callable_return_support: [u64; 2] = [0, 0];
    let mut callable_param_support: [u64; 2] = [0, 0];
    let mut callable_read_only = 0u64;
    let mut unsupported_return_reasons: BTreeMap<String, u64> = BTreeMap::new();
    let mut unsupported_param_reasons: BTreeMap<String, u64> = BTreeMap::new();
    for m in &members_out {
        let kind = m["kind"].as_str().unwrap_or("").to_string();
        let elig = m["eligibility"].as_str().unwrap_or("").to_string();
        *by_kind.entry(kind.clone()).or_insert(0) += 1;
        *by_eligibility.entry(elig.clone()).or_insert(0) += 1;
        let reason = m["reason"].as_str().unwrap_or("none").to_string();
        *by_reason.entry(reason.clone()).or_insert(0) += 1;
        if v2 {
            let cat = m["category"].as_str().unwrap_or("unknown").to_string();
            *by_category.entry(cat.clone()).or_insert(0) += 1;
            *by_access.entry(m["access"].as_str().unwrap_or("unknown").to_string()).or_insert(0) += 1;
            *by_receiver_class.entry(m["receiver_class"].as_str().unwrap_or("unknown").to_string()).or_insert(0) += 1;
            if let Some(arr) = m["deferred_reasons"].as_array() {
                for r in arr {
                    if let Some(s) = r.as_str() {
                        *by_deferred_reason.entry(s.to_string()).or_insert(0) += 1;
                    }
                }
            }
            *by_kind_eligibility.entry(kind.clone()).or_insert_with(BTreeMap::new).entry(elig.clone()).or_insert(0) += 1;
            *by_kind_reason.entry(kind.clone()).or_insert_with(BTreeMap::new).entry(reason.clone()).or_insert(0) += 1;
            let ret_ok = m["return_supported"] == true;
            return_support_counts[ret_ok as usize] += 1;
            let is_callable = kind == "getter" || kind == "method";
            if is_callable {
                callable_return_support[ret_ok as usize] += 1;
                let par_ok = m["params_supported"] == true;
                callable_param_support[par_ok as usize] += 1;
                if m["read_only"] == true {
                    callable_read_only += 1;
                }
            }
            if !ret_ok {
                if let Some(arr) = m["returns"]["resolution"]["unsupported_reasons"].as_array() {
                    for r in arr {
                        if let Some(s) = r.as_str() {
                            *unsupported_return_reasons.entry(s.to_string()).or_insert(0) += 1;
                        }
                    }
                }
            }
            if is_callable {
                if let Some(ps) = m["params"].as_array() {
                    for p in ps {
                        if let Some(arr) = p["resolution"]["unsupported_reasons"].as_array() {
                            for r in arr {
                                if let Some(s) = r.as_str() {
                                    *unsupported_param_reasons.entry(s.to_string()).or_insert(0) += 1;
                                }
                            }
                        }
                    }
                }
            }
        }
        let owner = m["owner"].as_str().unwrap_or("").to_string();
        if let Some(pt) = per_type.get_mut(&owner) {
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
            if v2 {
                match m["category"].as_str().unwrap_or("") {
                    "auto-getter-zeroarg" => {
                        *pt.get_mut("auto_getter_zeroarg").unwrap() += 1;
                    }
                    "auto-callable-method" | "auto-callable-method-by-value-copy" => {
                        *pt.get_mut("auto_callable_method").unwrap() += 1;
                    }
                    "auto-getter-by-value-copy" => {
                        *pt.get_mut("auto_by_value_copy").unwrap() += 1;
                    }
                    "deferred-unsupported-param" => {
                        *pt.get_mut("deferred_unsupported_param").unwrap() += 1;
                    }
                    "deferred-unsupported-return" => {
                        *pt.get_mut("deferred_unsupported_return").unwrap() += 1;
                    }
                    "deferred-by-value-non-copy" => {
                        *pt.get_mut("deferred_by_value_non_copy").unwrap() += 1;
                    }
                    _ => {}
                }
                if m["read_only"] == true {
                    *pt.get_mut("read_only").unwrap() += 1;
                }
                if m["return_supported"] == true {
                    *pt.get_mut("return_supported").unwrap() += 1;
                }
                if m["params_supported"] == true {
                    *pt.get_mut("params_supported").unwrap() += 1;
                }
            }
        }
    }
    let type_graph = if v2 { Some(semantic::build_type_graph(&members_out)) } else { None };
    let auto_members = by_eligibility.get("auto").copied().unwrap_or(0);
    let deferred_members = by_eligibility.get("deferred").copied().unwrap_or(0);
    let mut exclusions = Map::new();
    for k in EXCL_KEYS {
        exclusions.insert((*k).to_string(), json!(excl.get(*k).copied().unwrap_or(0)));
    }
    let mut pt_json = Map::new();
    for (id, m) in &per_type {
        let mut o = Map::new();
        for (k, v) in m {
            o.insert(k.clone(), json!(v));
        }
        pt_json.insert(id.clone(), Value::Object(o));
    }
    let live_files = assigned.iter().filter(|a| !a.is_test).count() as u64;
    let test_files = assigned.iter().filter(|a| a.is_test).count() as u64;
    let mut crate_files: BTreeMap<String, u64> = BTreeMap::new();
    for a in &assigned {
        *crate_files.entry(a.crate_name.clone()).or_insert(0) += 1;
    }
    let rust_roots: Vec<String> = raw.iter().map(|f| format!("{}/{}", ctx.oreo_name, f.rel)).collect();
    let mut type_counts_pairs: Vec<(&str, Value)> = vec![
        ("total", json!(types_out.len() as u64)),
        ("by_kind", Value::Object(by_type_kind.into_iter().map(|(k, v)| (k, json!(v))).collect())),
        ("non_test_cfg", json!(non_test_cfg_types)),
        ("disambiguated_ids", json!(disambiguated_type_ids)),
    ];
    if v2 {
        let exported = types_out.iter().filter(|t| t["exported"] == true).count() as u64;
        type_counts_pairs.push(("exported", json!(exported)));
        type_counts_pairs.push(("not_exported", json!(types_out.len() as u64 - exported)));
    }
    let mut member_counts_pairs: Vec<(&str, Value)> = vec![
        ("total", json!(members_out.len() as u64)),
        ("by_kind", Value::Object(by_kind.into_iter().map(|(k, v)| (k, json!(v))).collect())),
        ("by_eligibility", obj(vec![("auto", json!(auto_members)), ("deferred", json!(deferred_members))])),
        ("by_reason", Value::Object(by_reason.into_iter().map(|(k, v)| (k, json!(v))).collect())),
        ("auto", json!(auto_members)),
        ("deferred", json!(deferred_members)),
        ("disambiguated_ids", json!(disambiguated_ids)),
    ];
    if v2 {
        let map_json = |m: BTreeMap<String, u64>| Value::Object(m.into_iter().map(|(k, v)| (k, json!(v))).collect());
        let nested_json = |m: BTreeMap<String, BTreeMap<String, u64>>| {
            Value::Object(
                m.into_iter()
                    .map(|(k, inner)| (k, Value::Object(inner.into_iter().map(|(k2, v)| (k2, json!(v))).collect())))
                    .collect(),
            )
        };
        let callable_total = callable_return_support[0] + callable_return_support[1];
        member_counts_pairs.push(("by_category", map_json(by_category)));
        member_counts_pairs.push(("by_access", map_json(by_access)));
        member_counts_pairs.push(("by_receiver_class", map_json(by_receiver_class)));
        member_counts_pairs.push(("by_deferred_reason", map_json(by_deferred_reason)));
        member_counts_pairs.push(("by_kind_eligibility", nested_json(by_kind_eligibility)));
        member_counts_pairs.push(("by_kind_reason", nested_json(by_kind_reason)));
        member_counts_pairs.push((
            "callable",
            obj(vec![
                ("total", json!(callable_total)),
                ("read_only_receiver", json!(callable_read_only)),
                ("return_supported", json!(callable_return_support[1])),
                ("return_unsupported", json!(callable_return_support[0])),
                ("params_supported", json!(callable_param_support[1])),
                ("params_unsupported", json!(callable_param_support[0])),
            ]),
        ));
        member_counts_pairs.push((
            "return_support",
            obj(vec![("supported", json!(return_support_counts[1])), ("unsupported", json!(return_support_counts[0]))]),
        ));
        member_counts_pairs.push(("unsupported_return_reasons", map_json(unsupported_return_reasons)));
        member_counts_pairs.push(("unsupported_param_reasons", map_json(unsupported_param_reasons)));
    }
    let mut ast_pairs: Vec<(&str, Value)> = vec![
        ("roots", json!(raw.len() as u64)),
        ("files_parsed", json!(raw.len() as u64)),
        ("scanned_files", json!(raw.len() as u64)),
        ("coverage", obj(vec![
            ("rust_files_total", json!(raw.len() as u64)),
            ("rust_files_live", json!(live_files)),
            ("rust_files_cfg_test_only", json!(test_files)),
            ("cfg_test_files", json!(orphan_test.len() as u64)),
            ("orphan_live_files", json!(orphan_live)),
            ("orphan_test_files", json!(orphan_test)),
            ("unresolved_module_edges", json!(unresolved_mod_edges)),
            ("files_by_crate", Value::Object(crate_files.into_iter().map(|(k, v)| (k, json!(v))).collect())),
            ("cfg_test_detection", json!("syntactic: any #[cfg(..)] token tree containing the ident `test` on a mod declaration/item, propagated through the module graph and include! edges")),
            ("include_edges", json!("static string include!(\"*.rs\") at item level; items inherit the including module; test-module includes inherit cfg(test)")),
        ])),
        ("types", obj(type_counts_pairs)),
        ("members", obj(member_counts_pairs)),
        ("exclusions", Value::Object(exclusions)),
        ("other_public_items", Value::Object(other_public.into_iter().map(|(k, v)| (k, json!(v))).collect())),
        ("per_type", Value::Object(pt_json)),
    ];
    if v2 {
        ast_pairs.push(("reachability", reach.as_ref().map(|r| r.counts.clone()).unwrap_or(Value::Null)));
        ast_pairs.push(("type_graph", type_graph.as_ref().map(|g| g["counts"].clone()).unwrap_or(Value::Null)));
    }
    let ast_counts = obj(ast_pairs);

    Ok(AstOutcome { types: types_out, members: members_out, counts: ast_counts, rust_roots, type_graph })
}

// ---------------------------------------------------------------------------
// Assembly
// ---------------------------------------------------------------------------

fn extract_inventory(ctx: &mut Ctx, commit: &str, enforce_gates: bool, version: InvVersion) -> Result<Value, String> {
    let v2 = version == InvVersion::V2;
    let reg = extract_registries(ctx)?;
    let ast = extract_ast(ctx, version)?;
    let inputs: Vec<Value> = ctx
        .inputs
        .iter()
        .map(|(p, s)| obj(vec![("path", json!(p)), ("sha256", json!(sha256_hex(s.as_bytes())))]))
        .collect();
    let registry_repo: Vec<String> = REGISTRY_SOURCES.iter().map(|r| format!("{}/{}", ctx.oreo_name, r)).collect();
    let notes_v2 = "Full-scope semantic inventory (v2) of the Oreo checkout: every .rs file under Oreo/src and Oreo/wasm-ext/src is read, hashed, parsed with syn 2.0.117 (fail-closed) and accounted for in counts.ast.coverage. Types carry `exported`/`reachability` computed from library crate roots through public `mod` declarations and `pub use` re-exports (no fake reachability; private modules and binary/build/orphan modules are not exported). Members keep the v1 rows and add receiver_class, access, read_only, category, deferred_reasons, return_supported/params_supported, structured returns.resolution and params[].resolution. v2 eligibility: fields/variants auto unless cfg-conditional (return support is reported separately); callable members are auto only when safe, non-async, non-cfg, with a read-only receiver (&self, or by-value self only for a type proven Copy by derive/impl Copy) and either a zero-argument getter or a parameterized callable method whose parameter and return types are supported. Parameterized methods stay in the member list for typed method projections; unsupported parameter/return types, by-value non-Copy receivers, mutating receivers, associated functions, unsafe and async are explicit deferred reasons. type_graph edges connect field/getter/method return type references (including Option inner, Result ok/err, Vec/slice/array element, reference, tuple element) to resolved emitted local type ids or external/unresolved names. Syntactic only: no macro expansion, trait resolution beyond inherent impls, cfg/feature evaluation or runtime behavior; registries are raw facts from the same sources as v1.";
    let mut scope_pairs = vec![
        ("complete", json!(true)),
        ("roots", json!(ast.rust_roots)),
        ("registry_sources", json!(registry_repo)),
        ("spec_sources", json!(SPEC_SOURCES)),
        ("companion_impl_files", json!([])),
    ];
    if v2 {
        scope_pairs.push(("notes", json!(notes_v2)));
    } else {
        scope_pairs.push(("notes", json!(
            "Full-scope syntactic inventory of the Oreo checkout: every .rs file under Oreo/src and Oreo/wasm-ext/src is read, hashed in source.inputs, parsed with syn 2.0.117 (fail-closed) and accounted for in counts.ast.coverage (live vs cfg(test)-only). Every public non-test type declaration (struct/enum/union/type alias) at file or inline-module level is emitted; its public fields and enum variants are members and its inherent impl methods are collected from every module of the same crate, resolved by module path, imports or unique crate-wide name. Trait-impl methods, private/pub(crate)/pub(super)/pub(in) items, cfg(test)-only modules/items and function-local types are not emitted as facts and are counted in counts.ast.exclusions; other cfg-conditional, unsafe, mutating (&mut self/mut self), non-read typed receivers and associated (no receiver) public methods are emitted as deferred with a reason. Public traits, free functions, constants and statics are not types/members and are counted in counts.ast.other_public_items. cfg(test) detection is syntactic (any cfg token tree containing the ident test), propagated through module declarations and item-level include! edges; no macro expansion, type resolution beyond the above, feature evaluation, reachability pruning or runtime behavior is performed. Registries are read from wasm-ext/ext_modules/ext_native Rust tables and from specs/abi/native-abi.v1.json plus specs/readmodel/operation-model.v1.json (checked-in model). Every row retains surface+namespace; see conflicts for cross-surface disagreements. Property/Reader status semantics and handler coverage are not inferred."
        )));
    }
    let scope = obj(scope_pairs);
    let mut counts = Map::new();
    counts.insert("registries".into(), reg.counts);
    counts.insert("ast".into(), ast.counts);
    counts.insert("conflicts".into(), obj(vec![("total", json!(reg.conflicts.len() as u64))]));
    let mut inv_pairs = vec![
        ("schema", json!(if v2 { SCHEMA_V2 } else { SCHEMA })),
        ("version", json!(if v2 { VERSION_V2 } else { VERSION })),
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
    ];
    if v2 {
        inv_pairs.push(("type_graph", ast.type_graph.clone().unwrap_or(Value::Null)));
    }
    let inventory = obj(inv_pairs);
    if enforce_gates {
        let gate = if v2 { enforce_real_gates_v2(&inventory) } else { enforce_real_gates(&inventory) };
        gate.map_err(|e| format!("golden count gate failed (source drift?): {e}"))?;
    }
    Ok(inventory)
}

fn count_at(v: &Value, pointer: &str) -> Option<u64> {
    v.pointer(pointer).and_then(|x| x.as_u64())
}

/// Expected-count gates for the real a6b4367 checkout (full scope: all 3,280
/// Rust files).  Any drift fails the run loudly; `--no-gates` is only for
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

    // Full-scope AST totals: all 3,280 Rust files under Oreo/src and
    // Oreo/wasm-ext/src parsed; 2,049 live + 1,231 cfg(test)-only.
    check("/counts/ast/roots", 3280);
    check("/counts/ast/files_parsed", 3280);
    check("/counts/ast/scanned_files", 3280);
    check("/counts/ast/coverage/rust_files_total", 3280);
    check("/counts/ast/coverage/rust_files_live", 2049);
    check("/counts/ast/coverage/rust_files_cfg_test_only", 1231);
    check("/counts/ast/types/total", 2424);
    check("/counts/ast/types/by_kind/struct", 1785);
    check("/counts/ast/types/by_kind/enum", 593);
    check("/counts/ast/types/by_kind/type_alias", 46);
    check("/counts/ast/types/non_test_cfg", 17);
    check("/counts/ast/members/total", 17255);
    check("/counts/ast/members/auto", 15310);
    check("/counts/ast/members/deferred", 1945);
    check("/counts/ast/members/by_kind/field", 7836);
    check("/counts/ast/members/by_kind/variant", 3341);
    check("/counts/ast/members/by_kind/getter", 4289);
    check("/counts/ast/members/by_kind/method", 1789);
    check("/counts/ast/members/by_reason/associated-function", 753);
    check("/counts/ast/members/by_reason/cfg-conditional", 155);
    check("/counts/ast/members/by_reason/mutating-receiver", 1036);
    check("/counts/ast/members/by_reason/unsafe", 1);
    check("/counts/ast/exclusions/private_types", 1677);
    check("/counts/ast/exclusions/restricted_types", 2721);
    check("/counts/ast/exclusions/cfg_test_types", 660);
    check("/counts/ast/exclusions/traits_skipped", 29);
    check("/counts/ast/exclusions/private_fields", 3334);
    check("/counts/ast/exclusions/restricted_fields", 503);
    check("/counts/ast/exclusions/cfg_test_fields", 45);
    check("/counts/ast/exclusions/cfg_test_variants", 3);
    check("/counts/ast/exclusions/private_methods", 1575);
    check("/counts/ast/exclusions/restricted_methods", 4460);
    check("/counts/ast/exclusions/cfg_test_methods", 1351);
    check("/counts/ast/exclusions/trait_impls", 528);
    check("/counts/ast/exclusions/trait_impl_methods", 556);
    check("/counts/ast/exclusions/trait_impls_non_public", 728);
    check("/counts/ast/exclusions/trait_impls_unresolved", 44);
    check("/counts/ast/exclusions/inherent_impls_non_public", 2146);
    check("/counts/ast/exclusions/inherent_impls_unresolved", 1);
    check("/counts/ast/exclusions/function_local_types", 37);
    check("/counts/ast/other_public_items/functions", 1935);
    check("/counts/ast/other_public_items/constants", 1236);
    check("/counts/ast/other_public_items/statics", 0);
    check("/counts/ast/other_public_items/traits", 29);

    // Selected read-API surface (per_type is keyed by full type id in the
    // full-scope inventory).  These are the legacy Wave A read roots plus the
    // extra Health root; the same eligibility rules still apply to them.
    check("/counts/ast/per_type/vera20k_core::sim::game_entity::GameEntity/fields", 30);
    check("/counts/ast/per_type/vera20k_core::sim::game_entity::GameEntity/getters", 99);
    check("/counts/ast/per_type/vera20k_core::sim::game_entity::GameEntity/eligible_getters", 97);
    check("/counts/ast/per_type/vera20k_core::sim::game_entity::GameEntity/methods", 5);
    check("/counts/ast/per_type/vera20k_core::rules::object_type::ObjectType/fields", 425);
    check("/counts/ast/per_type/vera20k_core::rules::object_type::ObjectType/getters", 133);
    check("/counts/ast/per_type/vera20k_core::rules::object_type::ObjectType/eligible_getters", 121);
    check("/counts/ast/per_type/vera20k_core::rules::ruleset::RuleSet/fields", 65);
    check("/counts/ast/per_type/vera20k_core::rules::ruleset::RuleSet/getters", 196);
    check("/counts/ast/per_type/vera20k_core::rules::ruleset::RuleSet/eligible_getters", 180);
    check("/counts/ast/per_type/vera20k_core::rules::weapon_type::WeaponType/fields", 96);
    check("/counts/ast/per_type/vera20k_core::rules::weapon_type::WeaponType/getters", 3);
    check("/counts/ast/per_type/vera20k_core::rules::warhead_type::WarheadType/fields", 78);
    check("/counts/ast/per_type/vera20k_core::rules::warhead_type::WarheadType/getters", 5);
    check("/counts/ast/per_type/vera20k_core::rules::warhead_type::WarheadType/eligible_getters", 4);
    check("/counts/ast/per_type/vera20k_core::rules::art_data::ArtEntry/fields", 57);
    check("/counts/ast/per_type/vera20k_core::rules::art_data::ArtRegistry/getters", 42);
    check("/counts/ast/per_type/vera20k_core::rules::art_data::ArtRegistry/eligible_getters", 42);
    check("/counts/ast/per_type/vera20k_core::sim::combat::object_health::Health/getters", 4);
    check("/counts/ast/per_type/vera20k_core::sim::combat::object_health::Health/eligible_getters", 4);
    if inv.pointer("/scope/complete") != Some(&json!(true)) {
        errs.push("/scope/complete: expected true".to_string());
    }
    let n_types = inv.pointer("/types").and_then(|v| v.as_array()).map(|a| a.len()).unwrap_or(0);
    let n_members = inv.pointer("/members").and_then(|v| v.as_array()).map(|a| a.len()).unwrap_or(0);
    if n_types != 2424 {
        errs.push(format!("/types: expected 2424 rows, got {n_types}"));
    }
    if n_members != 17255 {
        errs.push(format!("/members: expected 17255 rows, got {n_members}"));
    }
    if !errs.is_empty() {
        return Err(errs.join("; "));
    }
    let n_inputs = inv.pointer("/source/inputs").and_then(|v| v.as_array()).map(|a| a.len()).unwrap_or(0);
    if n_inputs != 3282 {
        errs.push(format!("/source/inputs: expected 3282, got {n_inputs}"));
    }
    let n_roots = inv.pointer("/scope/roots").and_then(|v| v.as_array()).map(|a| a.len()).unwrap_or(0);
    if n_roots != 3280 {
        errs.push(format!("/scope/roots: expected 3280, got {n_roots}"));
    }
    Ok(())
}

/// Golden count gates for the v2 inventory.  Exact values are pinned for the
/// a6b4367 checkout (see README); any drift fails loudly before writing.
fn enforce_real_gates_v2(inv: &Value) -> Result<(), String> {
    let mut errs: Vec<String> = Vec::new();
    let mut check = |ptr: &str, want: u64| match count_at(inv, ptr) {
        Some(got) if got == want => {}
        Some(got) => errs.push(format!("{ptr}: expected {want}, got {got}")),
        None => errs.push(format!("{ptr}: missing")),
    };
    // Registry and source-coverage totals are identical to v1.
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
    check("/counts/ast/roots", 3280);
    check("/counts/ast/files_parsed", 3280);
    check("/counts/ast/scanned_files", 3280);
    check("/counts/ast/coverage/rust_files_total", 3280);
    check("/counts/ast/coverage/rust_files_live", 2049);
    check("/counts/ast/coverage/rust_files_cfg_test_only", 1231);
    check("/counts/ast/types/total", 2424);
    check("/counts/ast/types/by_kind/struct", 1785);
    check("/counts/ast/types/by_kind/enum", 593);
    check("/counts/ast/types/by_kind/type_alias", 46);
    check("/counts/ast/types/non_test_cfg", 17);
    check("/counts/ast/exclusions/private_types", 1677);
    check("/counts/ast/exclusions/restricted_types", 2721);
    check("/counts/ast/exclusions/cfg_test_types", 660);
    check("/counts/ast/exclusions/traits_skipped", 29);
    check("/counts/ast/exclusions/private_fields", 3334);
    check("/counts/ast/exclusions/restricted_fields", 503);
    check("/counts/ast/exclusions/cfg_test_fields", 45);
    check("/counts/ast/exclusions/cfg_test_variants", 3);
    check("/counts/ast/exclusions/private_methods", 1575);
    check("/counts/ast/exclusions/restricted_methods", 4460);
    check("/counts/ast/exclusions/cfg_test_methods", 1351);
    check("/counts/ast/exclusions/trait_impls", 528);
    check("/counts/ast/exclusions/trait_impl_methods", 556);
    check("/counts/ast/exclusions/trait_impls_non_public", 728);
    check("/counts/ast/exclusions/trait_impls_unresolved", 44);
    check("/counts/ast/exclusions/inherent_impls_non_public", 2146);
    check("/counts/ast/exclusions/inherent_impls_unresolved", 1);
    check("/counts/ast/exclusions/function_local_types", 37);
    check("/counts/ast/other_public_items/functions", 1935);
    check("/counts/ast/other_public_items/constants", 1236);
    check("/counts/ast/other_public_items/statics", 0);
    check("/counts/ast/other_public_items/traits", 29);
    // v2 member classification.
    check("/counts/ast/members/total", 17255);
    check("/counts/ast/members/auto", 14322);
    check("/counts/ast/members/deferred", 2933);
    check("/counts/ast/members/by_kind/field", 7836);
    check("/counts/ast/members/by_kind/variant", 3341);
    check("/counts/ast/members/by_kind/getter", 4289);
    check("/counts/ast/members/by_kind/method", 1789);
    check("/counts/ast/members/by_reason/none", 14322);
    check("/counts/ast/members/by_reason/associated-function", 753);
    check("/counts/ast/members/by_reason/by-value-receiver", 35);
    check("/counts/ast/members/by_reason/cfg-conditional", 151);
    check("/counts/ast/members/by_reason/mutating-receiver", 1036);
    check("/counts/ast/members/by_reason/unsafe", 1);
    check("/counts/ast/members/by_reason/unsupported-parameter-type", 603);
    check("/counts/ast/members/by_reason/unsupported-return-type", 354);
    check("/counts/ast/members/by_category/field-auto", 7739);
    check("/counts/ast/members/by_category/field-cfg-conditional", 97);
    check("/counts/ast/members/by_category/variant-auto", 3338);
    check("/counts/ast/members/by_category/variant-cfg-conditional", 3);
    check("/counts/ast/members/by_category/auto-getter-zeroarg", 2058);
    check("/counts/ast/members/by_category/auto-getter-by-value-copy", 362);
    check("/counts/ast/members/by_category/auto-callable-method", 723);
    check("/counts/ast/members/by_category/auto-callable-method-by-value-copy", 102);
    check("/counts/ast/members/by_category/deferred-unsupported-param", 603);
    check("/counts/ast/members/by_category/deferred-unsupported-return", 354);
    check("/counts/ast/members/by_category/deferred-by-value-non-copy", 35);
    check("/counts/ast/members/by_category/deferred-mutating", 1036);
    check("/counts/ast/members/by_category/deferred-associated", 753);
    check("/counts/ast/members/by_category/deferred-cfg", 51);
    check("/counts/ast/members/by_category/deferred-unsafe", 1);
    check("/counts/ast/members/by_access/getter", 2420);
    check("/counts/ast/members/by_access/callable-method", 825);
    check("/counts/ast/members/by_access/deferred", 2833);
    check("/counts/ast/members/by_access/field", 7836);
    check("/counts/ast/members/by_access/variant", 3341);
    check("/counts/ast/members/by_receiver_class/shared-ref", 3719);
    check("/counts/ast/members/by_receiver_class/by-value", 570);
    check("/counts/ast/members/by_receiver_class/mut-ref", 991);
    check("/counts/ast/members/by_receiver_class/mut-value", 45);
    check("/counts/ast/members/by_receiver_class/associated", 753);
    check("/counts/ast/members/by_receiver_class/none", 11177);
    check("/counts/ast/members/by_deferred_reason/mutating-receiver", 1036);
    check("/counts/ast/members/by_deferred_reason/associated-function", 753);
    check("/counts/ast/members/by_deferred_reason/by-value-receiver", 35);
    check("/counts/ast/members/by_deferred_reason/cfg-conditional", 184);
    check("/counts/ast/members/by_deferred_reason/unsafe", 1);
    check("/counts/ast/members/by_deferred_reason/unsupported-parameter-type", 616);
    check("/counts/ast/members/by_deferred_reason/unsupported-return-type", 457);
    check("/counts/ast/members/callable/total", 6078);
    check("/counts/ast/members/callable/read_only_receiver", 4254);
    check("/counts/ast/members/callable/return_supported", 4947);
    check("/counts/ast/members/callable/return_unsupported", 1131);
    check("/counts/ast/members/callable/params_supported", 4732);
    check("/counts/ast/members/callable/params_unsupported", 1346);
    check("/counts/ast/members/return_support/supported", 15622);
    check("/counts/ast/members/return_support/unsupported", 1633);
    check("/counts/ast/members/unsupported_return_reasons/external-named", 595);
    check("/counts/ast/members/unsupported_return_reasons/impl-trait", 124);
    check("/counts/ast/members/unsupported_return_reasons/generic-arguments", 92);
    check("/counts/ast/members/unsupported_return_reasons/mutable-reference", 87);
    check("/counts/ast/members/unsupported_return_reasons/generic-parameter", 50);
    check("/counts/ast/members/unsupported_return_reasons/unit", 640);
    check("/counts/ast/members/unsupported_param_reasons/external-named", 192);
    check("/counts/ast/members/unsupported_param_reasons/mutable-reference", 164);
    check("/counts/ast/members/unsupported_param_reasons/impl-trait", 131);
    check("/counts/ast/members/unsupported_param_reasons/generic-arguments", 129);
    // Reachability.
    check("/counts/ast/types/exported", 2277);
    check("/counts/ast/types/not_exported", 147);
    check("/counts/ast/reachability/total", 2424);
    check("/counts/ast/reachability/exported", 2277);
    check("/counts/ast/reachability/not_exported", 147);
    check("/counts/ast/reachability/by_via/public-module-chain", 1950);
    check("/counts/ast/reachability/by_via/public-reexport", 327);
    check("/counts/ast/reachability/by_not_exported_reason/private-module", 147);
    check("/counts/ast/reachability/by_crate/vera20k_core/exported", 1676);
    check("/counts/ast/reachability/by_crate/vera20k_core/total", 1761);
    check("/counts/ast/reachability/by_crate/vera20k/exported", 554);
    check("/counts/ast/reachability/by_crate/vera20k/total", 614);
    check("/counts/ast/reachability/by_crate/vera20k_wasm_ext/exported", 47);
    check("/counts/ast/reachability/by_crate/vera20k_wasm_ext/total", 49);
    check("/counts/ast/reachability/modules/declared", 2087);
    check("/counts/ast/reachability/modules/public_chain_accessible", 722);
    check("/counts/ast/reachability/modules/reexport_accessible_total", 724);
    check("/counts/ast/reachability/modules/types_reexported_by_pub_use", 361);
    // Type graph.
    check("/counts/ast/type_graph/edges", 4742);
    check("/counts/ast/type_graph/local_edges", 4139);
    check("/counts/ast/type_graph/external_edges", 603);
    check("/counts/ast/type_graph/source_types", 1199);
    check("/counts/ast/type_graph/target_types", 1685);
    check("/counts/ast/type_graph/by_member_kind/field", 2016);
    check("/counts/ast/type_graph/by_member_kind/getter", 1557);
    check("/counts/ast/type_graph/by_member_kind/method", 1169);
    check("/counts/ast/type_graph/by_target_kind/local", 4139);
    check("/counts/ast/type_graph/by_target_kind/external", 590);
    check("/counts/ast/type_graph/by_target_kind/non-public-local", 10);
    check("/counts/ast/type_graph/by_target_kind/unresolved", 3);
    check("/counts/ast/type_graph/by_relation/direct", 2282);
    check("/counts/ast/type_graph/by_relation/option-inner", 831);
    check("/counts/ast/type_graph/by_relation/vec-element", 236);
    check("/counts/ast/type_graph/by_relation/result-ok", 199);
    check("/counts/ast/type_graph/by_relation/result-err", 253);
    check("/counts/ast/type_graph/by_relation/reference", 347);
    // Legacy read-API roots under the stricter v2 policy.
    check("/counts/ast/per_type/vera20k_core::rules::object_type::ObjectType/fields", 425);
    check("/counts/ast/per_type/vera20k_core::rules::object_type::ObjectType/getters", 133);
    check("/counts/ast/per_type/vera20k_core::rules::object_type::ObjectType/eligible_getters", 113);
    check("/counts/ast/per_type/vera20k_core::rules::object_type::ObjectType/auto_getter_zeroarg", 101);
    check("/counts/ast/per_type/vera20k_core::rules::object_type::ObjectType/auto_callable_method", 12);
    check("/counts/ast/per_type/vera20k_core::rules::ruleset::RuleSet/getters", 196);
    check("/counts/ast/per_type/vera20k_core::rules::ruleset::RuleSet/auto_getter_zeroarg", 46);
    check("/counts/ast/per_type/vera20k_core::rules::ruleset::RuleSet/auto_callable_method", 87);
    check("/counts/ast/per_type/vera20k_core::sim::game_entity::GameEntity/getters", 99);
    check("/counts/ast/per_type/vera20k_core::sim::game_entity::GameEntity/auto_getter_zeroarg", 81);
    check("/counts/ast/per_type/vera20k_core::sim::game_entity::GameEntity/auto_callable_method", 6);
    check("/counts/ast/per_type/vera20k_core::sim::combat::object_health::Health/auto_by_value_copy", 1);
    check("/counts/ast/per_type/vera20k_core::sim::combat::object_health::Health/auto_callable_method", 3);
    if inv.pointer("/scope/complete") != Some(&json!(true)) {
        errs.push("/scope/complete: expected true".to_string());
    }
    if inv.pointer("/schema") != Some(&json!(SCHEMA_V2)) {
        errs.push(format!("/schema: expected {SCHEMA_V2}"));
    }
    if inv.pointer("/version") != Some(&json!(VERSION_V2)) {
        errs.push(format!("/version: expected {VERSION_V2}"));
    }
    let n_types = inv.pointer("/types").and_then(|v| v.as_array()).map(|a| a.len()).unwrap_or(0);
    let n_members = inv.pointer("/members").and_then(|v| v.as_array()).map(|a| a.len()).unwrap_or(0);
    if n_types != 2424 {
        errs.push(format!("/types: expected 2424 rows, got {n_types}"));
    }
    if n_members != 17255 {
        errs.push(format!("/members: expected 17255 rows, got {n_members}"));
    }
    let n_edges = inv.pointer("/type_graph/edges").and_then(|v| v.as_array()).map(|a| a.len()).unwrap_or(0);
    if n_edges != 4742 {
        errs.push(format!("/type_graph/edges: expected 4742 rows, got {n_edges}"));
    }
    if !errs.is_empty() {
        return Err(errs.join("; "));
    }
    let n_inputs = inv.pointer("/source/inputs").and_then(|v| v.as_array()).map(|a| a.len()).unwrap_or(0);
    if n_inputs != 3282 {
        errs.push(format!("/source/inputs: expected 3282, got {n_inputs}"));
    }
    let n_roots = inv.pointer("/scope/roots").and_then(|v| v.as_array()).map(|a| a.len()).unwrap_or(0);
    if n_roots != 3280 {
        errs.push(format!("/scope/roots: expected 3280, got {n_roots}"));
    }
    if !errs.is_empty() {
        return Err(errs.join("; "));
    }
    Ok(())
}

#[cfg(test)]
mod tests;

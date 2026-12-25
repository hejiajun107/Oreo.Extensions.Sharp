//! v2 semantic enrichment: structured type resolution, support predicates,
//! public reachability from crate roots and the generated type graph.
//!
//! Everything here is derived syntactically from the same `syn` facts as the
//! v1 inventory.  No new source files are read and no macros are expanded.

use crate::{
    canonicalize_path, lookup_decl, lookup_with_aliases, obj, render_expr, render_type, toks, AliasMap, Assigned, PubUse, RawFile,
    TyArg, TyNode, TypeDecl, Value, Vis,
};
use serde_json::{json, Value as Json};
use std::collections::{BTreeMap, BTreeSet, VecDeque};

// ---------------------------------------------------------------------------
// AST type -> owned node
// ---------------------------------------------------------------------------

fn node_args(a: &syn::PathArguments) -> Vec<TyArg> {
    match a {
        syn::PathArguments::None => Vec::new(),
        syn::PathArguments::AngleBracketed(ab) => ab
            .args
            .iter()
            .map(|g| match g {
                syn::GenericArgument::Type(t) => TyArg::Type(ty_node(t)),
                syn::GenericArgument::Lifetime(l) => TyArg::Lifetime(l.to_string()),
                syn::GenericArgument::Const(c) => TyArg::Const(render_expr(c)),
                other => TyArg::Other(toks(other)),
            })
            .collect(),
        syn::PathArguments::Parenthesized(p) => vec![TyArg::Other(toks(p))],
    }
}

pub fn ty_node(ty: &syn::Type) -> TyNode {
    let display = render_type(ty);
    match ty {
        syn::Type::Path(tp) => {
            if tp.qself.is_some() {
                TyNode::Other { display }
            } else {
                let mut segs: Vec<String> = Vec::new();
                let mut args: Vec<TyArg> = Vec::new();
                for (i, seg) in tp.path.segments.iter().enumerate() {
                    if i + 1 == tp.path.segments.len() {
                        segs.push(seg.ident.to_string());
                        args = node_args(&seg.arguments);
                    } else {
                        segs.push(seg.ident.to_string());
                    }
                }
                TyNode::Path { display, segs, args, qself: false }
            }
        }
        syn::Type::Reference(r) => {
            let inner = ty_node(&r.elem);
            TyNode::Ref { display, lifetime: r.lifetime.as_ref().map(|l| l.to_string()), mutable: r.mutability.is_some(), inner: Box::new(inner) }
        }
        syn::Type::Tuple(t) => TyNode::Tuple { display, elems: t.elems.iter().map(ty_node).collect() },
        syn::Type::Array(a) => TyNode::Array { display, elem: Box::new(ty_node(&a.elem)), len: render_expr(&a.len) },
        syn::Type::Slice(s) => TyNode::Slice { display, elem: Box::new(ty_node(&s.elem)) },
        syn::Type::Ptr(p) => TyNode::Ptr { display, mutable: p.mutability.is_some(), elem: Box::new(ty_node(&p.elem)) },
        syn::Type::BareFn(_) => TyNode::BareFn { display },
        syn::Type::TraitObject(_) => TyNode::TraitObject { display },
        syn::Type::ImplTrait(_) => TyNode::ImplTrait { display },
        syn::Type::Never(_) => TyNode::Never { display },
        syn::Type::Infer(_) => TyNode::Infer { display },
        syn::Type::Paren(p) => ty_node(&p.elem),
        syn::Type::Group(g) => ty_node(&g.elem),
        _ => TyNode::Other { display },
    }
}

// ---------------------------------------------------------------------------
// Resolution context
// ---------------------------------------------------------------------------

#[derive(Clone)]
pub struct RCtx {
    pub crate_name: String,
    pub file_idx: usize,
    pub module: Vec<String>,
    pub generics: Vec<String>,
    pub owner_id: Option<String>,
}

pub type AliasCtx = BTreeMap<String, (TyNode, RCtx)>;

pub struct TypeResolver<'a> {
    pub raw: &'a [RawFile],
    pub decls: &'a [TypeDecl],
    pub by_module_name: &'a BTreeMap<(String, Vec<String>, String), usize>,
    pub by_name: &'a BTreeMap<(String, String), Vec<usize>>,
    pub aliases: &'a AliasMap,
    pub alias_ctx: &'a AliasCtx,
    pub type_kinds: &'a BTreeMap<String, &'static str>,
}

fn svec(v: &Json) -> Vec<String> {
    v.as_array()
        .map(|a| a.iter().filter_map(|x| x.as_str().map(|s| s.to_string())).collect())
        .unwrap_or_default()
}

fn reasons_json(v: &[String]) -> Json {
    Json::Array(v.iter().map(|s| json!(s)).collect())
}

fn dedup(rs: &mut Vec<String>) {
    let mut seen = BTreeSet::new();
    rs.retain(|r| seen.insert(r.clone()));
}

/// The type name of a local id (`vera20k_core::x::Foo` -> `Foo`).
fn bare_name(id: &str) -> String {
    let last = id.rsplit("::").next().unwrap_or(id);
    last.split('@').next().unwrap_or(last).to_string()
}

fn is_primitive_name(n: &str) -> bool {
    matches!(
        n,
        "bool" | "char" | "i8" | "i16" | "i32" | "i64" | "i128" | "isize" | "u8" | "u16" | "u32" | "u64" | "u128" | "usize" | "f32" | "f64"
    )
}

/// `Option`/`Result`/`Vec`/`String` as written in ordinary std/core/alloc
/// paths or the prelude (bare).  `io::Result`, `anyhow::Result` and local
/// `crate::..::Result` aliases deliberately do NOT match.
fn std_kind(segs: &[String]) -> Option<&'static str> {
    let last = segs.last()?.as_str();
    let prefix = &segs[..segs.len() - 1];
    let empty = prefix.is_empty();
    match last {
        "Option" if empty || prefix == ["std", "option"] || prefix == ["core", "option"] => Some("option"),
        "Result" if empty || prefix == ["std", "result"] || prefix == ["core", "result"] => Some("result"),
        "Vec" if empty || prefix == ["std", "vec"] || prefix == ["alloc", "vec"] => Some("vec"),
        "String" if empty || prefix == ["std", "string"] || prefix == ["alloc", "string"] || prefix == ["std", "prelude", "v1"] => Some("string"),
        _ => None,
    }
}

impl<'a> TypeResolver<'a> {
    pub fn resolve(&self, node: &TyNode, ctx: &RCtx) -> Value {
        self.resolve_depth(node, ctx, 0)
    }

    fn type_args(&self, args: &[TyArg]) -> Vec<TyNode> {
        args.iter()
            .filter_map(|a| match a {
                TyArg::Type(t) => Some(t.clone()),
                _ => None,
            })
            .collect()
    }

    fn resolve_depth(&self, node: &TyNode, ctx: &RCtx, depth: u8) -> Value {
        match node {
            TyNode::Path { display, segs, args, qself } => {
                if *qself || segs.is_empty() {
                    return self.unknown(display);
                }
                let last = segs.last().unwrap().as_str();
                if let Some(kind) = std_kind(segs) {
                    let targs = self.type_args(args);
                    return match kind {
                        "string" => obj(vec![
                            ("shape", json!("string")),
                            ("display", json!(display)),
                            ("name", json!("String")),
                            ("supported", json!(true)),
                            ("unsupported_reasons", json!([])),
                        ]),
                        "option" | "vec" => {
                            let shape = if kind == "option" { "option" } else { "vec" };
                            let inner = match targs.first() {
                                Some(t) => self.resolve_depth(t, ctx, depth),
                                None => self.unknown(display),
                            };
                            let supported = inner["supported"].as_bool().unwrap_or(false);
                            let mut rs = svec(&inner["unsupported_reasons"]);
                            dedup(&mut rs);
                            obj(vec![
                                ("shape", json!(shape)),
                                ("display", json!(display)),
                                ("inner", inner),
                                ("supported", json!(supported)),
                                ("unsupported_reasons", reasons_json(&rs)),
                            ])
                        }
                        "result" => {
                            let ok = match targs.first() {
                                Some(t) => self.resolve_depth(t, ctx, depth),
                                None => self.unknown(display),
                            };
                            let err = targs.get(1).map(|t| self.resolve_depth(t, ctx, depth));
                            let ok_ok = ok["supported"].as_bool().unwrap_or(false);
                            let err_ok = err.as_ref().map(|e| e["supported"].as_bool().unwrap_or(false)).unwrap_or(true);
                            let mut rs = svec(&ok["unsupported_reasons"]);
                            if let Some(e) = &err {
                                rs.extend(svec(&e["unsupported_reasons"]));
                            }
                            dedup(&mut rs);
                            obj(vec![
                                ("shape", json!("result")),
                                ("display", json!(display)),
                                ("ok", ok),
                                ("err", err.unwrap_or(Json::Null)),
                                ("supported", json!(ok_ok && err_ok)),
                                ("unsupported_reasons", reasons_json(&rs)),
                            ])
                        }
                        _ => self.unknown(display),
                    };
                }
                if segs.len() == 1 && last == "str" {
                    return obj(vec![
                        ("shape", json!("string")),
                        ("display", json!(display)),
                        ("name", json!("str")),
                        ("supported", json!(true)),
                        ("unsupported_reasons", json!([])),
                    ]);
                }
                if segs.len() == 1 && is_primitive_name(last) {
                    return obj(vec![
                        ("shape", json!("primitive")),
                        ("display", json!(display)),
                        ("name", json!(last)),
                        ("supported", json!(true)),
                        ("unsupported_reasons", json!([])),
                    ]);
                }
                // The `fixed` crate's I16F16 (and sibling Q-format scalars) is
                // the engine's fixed-point scalar: a 32-bit transparent value
                // type that the generator maps to raw bits (SimFixed is
                // `pub type SimFixed = I16F16`).  Treat it as a supported
                // scalar leaf rather than an opaque external struct.
                if matches!(last, "I16F16" | "I32F32" | "U16F16" | "U32F32") && !ctx.generics.iter().any(|g| g == last) {
                    return obj(vec![
                        ("shape", json!("external-scalar")),
                        ("display", json!(display)),
                        ("name", json!(last)),
                        ("target_kind", json!("external-scalar")),
                        ("target", Json::Null),
                        ("supported", json!(true)),
                        ("unsupported_reasons", json!([])),
                    ]);
                }
                if segs.len() == 1 && last == "Self" {
                    if let Some(owner) = &ctx.owner_id {
                        return self.named_local(owner, args, display, depth);
                    }
                }
                if segs.len() == 1 && ctx.generics.iter().any(|g| g == last) {
                    return obj(vec![
                        ("shape", json!("generic-parameter")),
                        ("display", json!(display)),
                        ("name", json!(last)),
                        ("target_kind", json!("generic")),
                        ("target", Json::Null),
                        ("supported", json!(false)),
                        ("unsupported_reasons", json!(["generic-parameter"])),
                    ]);
                }
                match self.find_local_decl(segs, ctx) {
                    LocalLookup::One(di) => {
                        if let Some(id) = &self.decls[di].emitted_id {
                            self.named_local(id, args, display, depth)
                        } else {
                            obj(vec![
                                ("shape", json!("external-named")),
                                ("display", json!(display)),
                                ("name", json!(last)),
                                ("target_kind", json!("non-public-local")),
                                ("target", Json::Null),
                                ("supported", json!(false)),
                                ("unsupported_reasons", json!(["non-public-local-type"])),
                            ])
                        }
                    }
                    LocalLookup::Ambiguous => obj(vec![
                        ("shape", json!("external-named")),
                        ("display", json!(display)),
                        ("name", json!(last)),
                        ("target_kind", json!("unresolved")),
                        ("target", Json::Null),
                        ("supported", json!(false)),
                        ("unsupported_reasons", json!(["ambiguous-local-name"])),
                    ]),
                    LocalLookup::None => {
                        let first = segs.first().map(|s| s.as_str()).unwrap_or("");
                        let internal = matches!(first, "crate" | "self" | "super");
                        let (tk, reason) = if internal { ("unresolved", "unresolved-named") } else { ("external", "external-named") };
                        obj(vec![
                            ("shape", json!("external-named")),
                            ("display", json!(display)),
                            ("name", json!(last)),
                            ("target_kind", json!(tk)),
                            ("target", Json::Null),
                            ("supported", json!(false)),
                            ("unsupported_reasons", json!([reason])),
                        ])
                    }
                }
            }
            TyNode::Ref { display, lifetime, mutable, inner } => {
                let i = self.resolve_depth(inner, ctx, depth);
                let inner_ok = i["supported"].as_bool().unwrap_or(false);
                let mut rs = Vec::new();
                if *mutable {
                    rs.push("mutable-reference".to_string());
                }
                rs.extend(svec(&i["unsupported_reasons"]));
                dedup(&mut rs);
                obj(vec![
                    ("shape", json!("reference")),
                    ("display", json!(display)),
                    ("mutable", json!(mutable)),
                    ("lifetime", match lifetime {
                        Some(l) => json!(l),
                        None => Json::Null,
                    }),
                    ("inner", i),
                    ("supported", json!(!*mutable && inner_ok)),
                    ("unsupported_reasons", reasons_json(&rs)),
                ])
            }
            TyNode::Tuple { display, elems } => {
                if elems.is_empty() {
                    return obj(vec![
                        ("shape", json!("unit")),
                        ("display", json!("()")),
                        ("supported", json!(false)),
                        ("unsupported_reasons", json!(["unit"])),
                    ]);
                }
                let mut rs: Vec<String> = Vec::new();
                let mut all = true;
                let mut vals: Vec<Json> = Vec::new();
                for e in elems {
                    let r = self.resolve_depth(e, ctx, depth);
                    if r["supported"].as_bool() != Some(true) {
                        all = false;
                    }
                    rs.extend(svec(&r["unsupported_reasons"]));
                    vals.push(r);
                }
                dedup(&mut rs);
                obj(vec![
                    ("shape", json!("tuple")),
                    ("display", json!(display)),
                    ("elements", Json::Array(vals)),
                    ("supported", json!(all)),
                    ("unsupported_reasons", reasons_json(&rs)),
                ])
            }
            TyNode::Array { display, elem, len } => {
                let i = self.resolve_depth(elem, ctx, depth);
                let ok = i["supported"].as_bool().unwrap_or(false);
                let mut rs = svec(&i["unsupported_reasons"]);
                dedup(&mut rs);
                obj(vec![
                    ("shape", json!("array")),
                    ("display", json!(display)),
                    ("length", json!(len)),
                    ("inner", i),
                    ("supported", json!(ok)),
                    ("unsupported_reasons", reasons_json(&rs)),
                ])
            }
            TyNode::Slice { display, elem } => {
                let i = self.resolve_depth(elem, ctx, depth);
                let ok = i["supported"].as_bool().unwrap_or(false);
                let mut rs = svec(&i["unsupported_reasons"]);
                dedup(&mut rs);
                obj(vec![
                    ("shape", json!("slice")),
                    ("display", json!(display)),
                    ("inner", i),
                    ("supported", json!(ok)),
                    ("unsupported_reasons", reasons_json(&rs)),
                ])
            }
            TyNode::Ptr { display, mutable, elem } => {
                let i = self.resolve_depth(elem, ctx, depth);
                let mut rs = vec!["raw-pointer".to_string()];
                rs.extend(svec(&i["unsupported_reasons"]));
                dedup(&mut rs);
                obj(vec![
                    ("shape", json!("raw-pointer")),
                    ("display", json!(display)),
                    ("mutable", json!(mutable)),
                    ("inner", i),
                    ("supported", json!(false)),
                    ("unsupported_reasons", reasons_json(&rs)),
                ])
            }
            TyNode::BareFn { display } => self.leaf_unsupported("function-pointer", display, "function-pointer"),
            TyNode::TraitObject { display } => self.leaf_unsupported("trait-object", display, "trait-object"),
            TyNode::ImplTrait { display } => self.leaf_unsupported("impl-trait", display, "impl-trait"),
            TyNode::Never { display } => self.leaf_unsupported("never", display, "never"),
            TyNode::Infer { display } | TyNode::Other { display } => self.unknown(display),
        }
    }

    fn leaf_unsupported(&self, shape: &str, display: &str, reason: &str) -> Value {
        obj(vec![
            ("shape", json!(shape)),
            ("display", json!(display)),
            ("supported", json!(false)),
            ("unsupported_reasons", json!([reason])),
        ])
    }

    fn unknown(&self, display: &str) -> Value {
        self.leaf_unsupported("unknown", display, "unknown")
    }

    fn named_local(&self, id: &str, args: &[TyArg], display: &str, depth: u8) -> Value {
        let kind = self.type_kinds.get(id).copied().unwrap_or("unknown");
        let name = bare_name(id);
        let mut o = vec![
            ("shape", json!("named")),
            ("display", json!(display)),
            ("name", json!(name)),
            ("target_kind", json!("local")),
            ("target", json!(id)),
            ("type_kind", json!(kind)),
        ];
        if !args.is_empty() {
            o.push(("supported", json!(false)));
            o.push(("unsupported_reasons", json!(["generic-arguments"])));
            return obj(o);
        }
        if kind == "type_alias" {
            if depth >= 8 {
                o.push(("supported", json!(false)));
                o.push(("unsupported_reasons", json!(["alias-cycle"])));
                return obj(o);
            }
            if let Some((alias_node, alias_ctx)) = self.alias_ctx.get(id) {
                let a = self.resolve_depth(alias_node, alias_ctx, depth + 1);
                let supported = a["supported"].as_bool().unwrap_or(false);
                let mut rs = svec(&a["unsupported_reasons"]);
                dedup(&mut rs);
                o.push(("alias_of", a));
                o.push(("supported", json!(supported)));
                o.push(("unsupported_reasons", reasons_json(&rs)));
                return obj(o);
            }
            o.push(("supported", json!(false)));
            o.push(("unsupported_reasons", json!(["alias-unresolved"])));
            return obj(o);
        }
        o.push(("supported", json!(true)));
        o.push(("unsupported_reasons", json!([])));
        obj(o)
    }

    fn find_local_decl(&self, segs: &[String], ctx: &RCtx) -> LocalLookup {
        let Some(first) = segs.first() else { return LocalLookup::None };
        let Some(last) = segs.last() else { return LocalLookup::None };
        let cur = ctx.crate_name.as_str();
        // Paths that start with another library crate's name.
        if is_library_crate(first) && first != cur {
            let rest = &segs[1..];
            if !rest.is_empty() {
                if let Some(di) = self.lookup_type_in(first, rest, 8) {
                    return LocalLookup::One(di);
                }
            }
            return LocalLookup::None;
        }
        if matches!(first.as_str(), "crate" | "self" | "super") {
            let full = canonicalize_path(&ctx.module, segs);
            return match self.lookup_type_in(cur, &full, 8) {
                Some(di) => LocalLookup::One(di),
                None => LocalLookup::None,
            };
        }
        let mut cands: Vec<Vec<String>> = Vec::new();
        let push = |c: Vec<String>, out: &mut Vec<Vec<String>>| {
            if !out.contains(&c) {
                out.push(c);
            }
        };
        // Explicit `use` bindings win over local candidates.  A binding whose
        // target is an external crate (std, wgpu, vera20k_gui, ...) proves the
        // name is external and blocks the unique-local-name fallback below.
        let mut imported_external = false;
        for b in &self.raw[ctx.file_idx].imports {
            if b.local != *first {
                continue;
            }
            if let Some(t0) = b.target.first() {
                if is_library_crate(t0) {
                    let mut t = b.target[1..].to_vec();
                    t.extend_from_slice(&segs[1..]);
                    if let Some(di) = self.lookup_type_in(t0, &t, 8) {
                        return LocalLookup::One(di);
                    }
                    imported_external = true;
                    continue;
                }
            }
            let mut t = canonicalize_path(&ctx.module, &b.target);
            t.extend_from_slice(&segs[1..]);
            if let Some(di) = self.lookup_type_in(cur, &t, 8) {
                return LocalLookup::One(di);
            }
            // A binding to a non-library crate or an unresolved external path
            // is external (e.g. `use std::path::Path;`, `use at::T;`,
            // `use fixed::types::I16F16;`).
            if !matches!(b.target.first().map(|s| s.as_str()), Some("crate") | Some("self") | Some("super")) {
                imported_external = true;
            }
        }
        if imported_external {
            return LocalLookup::None;
        }
        {
            let mut direct = ctx.module.clone();
            direct.extend_from_slice(segs);
            push(direct, &mut cands);
            // crate-root relative (uniform paths written from deep modules)
            push(segs.to_vec(), &mut cands);
            for k in (0..ctx.module.len()).rev() {
                let mut c = ctx.module[..k].to_vec();
                c.extend_from_slice(segs);
                push(c, &mut cands);
            }
        }
        for cand in &cands {
            if let Some(di) = self.lookup_type_in(cur, cand, 8) {
                return LocalLookup::One(di);
            }
        }
        if segs.len() == 1 {
            if let Some(cands) = self.by_name.get(&(ctx.crate_name.clone(), last.clone())) {
                if cands.len() == 1 {
                    return LocalLookup::One(cands[0]);
                }
                if cands.len() > 1 {
                    return LocalLookup::Ambiguous;
                }
            }
        }
        LocalLookup::None
    }

    /// Resolve a canonical path inside a given crate, following `use`
    /// re-exports (named and glob), including re-exports from another library
    /// crate (`pub use vera20k_core::{sim, ...};` in the client crate).
    fn lookup_type_in(&self, crate_name: &str, full: &[String], depth: u8) -> Option<usize> {
        if depth == 0 || full.is_empty() {
            return None;
        }
        if let Some(di) = lookup_decl(self.by_module_name, &[], crate_name, full) {
            return Some(di);
        }
        // Named re-exports: longest module prefix first.  k starts at 0 so a
        // crate-root module alias (`pub use vera20k_core::{sim, ...};`) can
        // rewrite the first path segment.
        for k in (0..full.len()).rev() {
            let prefix = full[..k].to_vec();
            let name = full[k].clone();
            if let Some((def_module, target)) = self.aliases.get(&(crate_name.to_string(), prefix, name)) {
                let (nc, mut t) = if let Some(first) = target.first() {
                    if is_library_crate(first) {
                        (first.clone(), target[1..].to_vec())
                    } else {
                        (crate_name.to_string(), canonicalize_path(def_module, target))
                    }
                } else {
                    continue;
                };
                t.extend_from_slice(&full[k + 1..]);
                if t == full && nc == crate_name {
                    continue;
                }
                if let Some(di) = self.lookup_type_in(&nc, &t, depth - 1) {
                    return Some(di);
                }
            }
        }
        // Glob re-exports.
        for ((c, def_module, local), (target_module, target)) in self.aliases.iter() {
            if c != crate_name || local != "*" {
                continue;
            }
            if full.len() > def_module.len() && full[..def_module.len()] == def_module[..] {
                let (nc, mut t) = if let Some(first) = target.first() {
                    if is_library_crate(first) {
                        (first.clone(), target[1..].to_vec())
                    } else {
                        (crate_name.to_string(), canonicalize_path(target_module, target))
                    }
                } else {
                    continue;
                };
                t.extend_from_slice(&full[def_module.len()..]);
                if let Some(di) = self.lookup_type_in(&nc, &t, depth - 1) {
                    return Some(di);
                }
            }
        }
        None
    }
}

fn is_library_crate(name: &str) -> bool {
    matches!(name, "vera20k_core" | "vera20k" | "vera20k_wasm_ext")
}

/* old tail removed */
/*
        if let Some(cands) = self.by_name.get(&(ctx.crate_name.clone(), last.clone())) {
            if cands.len() == 1 {
                return LocalLookup::One(cands[0]);
            }
            if cands.len() > 1 {
                return LocalLookup::Ambiguous;
            }
        }
        LocalLookup::None
    }
}
*/

enum LocalLookup {
    One(usize),
    Ambiguous,
    None,
}

// ---------------------------------------------------------------------------
// Support predicates for auto-eligibility
// ---------------------------------------------------------------------------

/// True when the resolved return type is representable by the generated
/// accessor/component projection surface: scalar primitives, String/&str,
/// emitted local named types (non-generic, aliases followed), Option/Result/
/// Vec/tuple/array/reference/slice wrapping supported types.
pub fn return_supported(res: &Json) -> bool {
    res["supported"].as_bool().unwrap_or(false)
}

/// Parameter support is deliberately narrower than return support: scalars,
/// emitted fieldless/data enums (or aliases resolving to them), String/&str,
/// immutable references to those, and Option of those.  Structs, tuples,
/// arrays, Vec, slices and generic arguments are rejected.
pub fn param_supported(res: &Json) -> bool {
    match res["shape"].as_str().unwrap_or("") {
        "primitive" | "string" | "external-scalar" => true,
        "named" => {
            let kind = res["type_kind"].as_str().unwrap_or("");
            match kind {
                "enum" => res["supported"] == true,
                "type_alias" => res["alias_of"].is_object() && param_scalar_like(&res["alias_of"]),
                _ => false,
            }
        }
        "reference" => {
            if res["mutable"] == true {
                return false;
            }
            let inner = &res["inner"];
            match inner["shape"].as_str().unwrap_or("") {
                "primitive" | "string" | "external-scalar" | "enum" => true,
                "named" => {
                    let kind = inner["type_kind"].as_str().unwrap_or("");
                    match kind {
                        "enum" => inner["supported"] == true,
                        "type_alias" => inner["alias_of"].is_object() && param_scalar_like(&inner["alias_of"]),
                        _ => false,
                    }
                }
                _ => false,
            }
        }
        "option" => {
            let inner = &res["inner"];
            match inner["shape"].as_str().unwrap_or("") {
                "primitive" | "string" | "external-scalar" => true,
                "named" => {
                    let kind = inner["type_kind"].as_str().unwrap_or("");
                    match kind {
                        "enum" => inner["supported"] == true,
                        "type_alias" => inner["alias_of"].is_object() && param_scalar_like(&inner["alias_of"]),
                        _ => false,
                    }
                }
                "reference" => param_supported(inner),
                _ => false,
            }
        }
        _ => false,
    }
}

fn param_scalar_like(res: &Json) -> bool {
    match res["shape"].as_str().unwrap_or("") {
        "primitive" | "string" | "external-scalar" => true,
        "named" => res["type_kind"] == "enum" && res["supported"] == true,
        "reference" => res["mutable"] != true && param_scalar_like(&res["inner"]),
        "option" => param_scalar_like(&res["inner"]),
        _ => false,
    }
}

// ---------------------------------------------------------------------------
// Public reachability
// ---------------------------------------------------------------------------

/// One emitted type, as needed by the reachability pass.
pub struct PendingType {
    pub final_id: String,
    pub file_idx: usize,
    pub raw_idx: usize,
}

fn canonical_use_candidates(from: &[String], target: &[String]) -> Vec<Vec<String>> {
    let mut out: Vec<Vec<String>> = Vec::new();
    let push = |c: Vec<String>, out: &mut Vec<Vec<String>>| {
        if !out.contains(&c) {
            out.push(c);
        }
    };
    let Some(first) = target.first() else { return out };
    if matches!(first.as_str(), "crate" | "self" | "super") {
        push(canonicalize_path(from, target), &mut out);
        return out;
    }
    let mut rel = from.to_vec();
    rel.extend_from_slice(target);
    push(rel, &mut out);
    if !from.is_empty() {
        push(target.to_vec(), &mut out);
    }
    for k in (0..from.len()).rev() {
        if k == 0 {
            continue;
        }
        let mut c = from[..k].to_vec();
        c.extend_from_slice(target);
        push(c, &mut out);
    }
    out
}

fn expand_module_alias(crate_name: &str, full: &[String], aliases: &AliasMap, depth: u8) -> Option<Vec<String>> {
    if depth == 0 {
        return None;
    }
    // Longest module prefix + alias name.
    for k in (1..full.len()).rev() {
        let prefix = full[..k].to_vec();
        let name = full[k].clone();
        if let Some((def_module, target)) = aliases.get(&(crate_name.to_string(), prefix.clone(), name)) {
            let mut t = canonicalize_path(def_module, target);
            t.extend_from_slice(&full[k + 1..]);
            if t == full {
                continue;
            }
            if let Some(x) = expand_module_alias(crate_name, &t, aliases, depth - 1) {
                return Some(x);
            }
            return Some(t);
        }
    }
    None
}

fn resolve_module(
    crate_name: &str,
    from: &[String],
    target: &[String],
    all_modules: &BTreeSet<(String, Vec<String>)>,
    aliases: &AliasMap,
    depth: u8,
) -> Option<Vec<String>> {
    for full in canonical_use_candidates(from, target) {
        if all_modules.contains(&(crate_name.to_string(), full.clone())) {
            return Some(full);
        }
        if let Some(expanded) = expand_module_alias(crate_name, &full, aliases, 4) {
            if all_modules.contains(&(crate_name.to_string(), expanded.clone())) {
                return Some(expanded);
            }
        }
        if depth > 0 {
            if let Some(expanded) = expand_module_alias(crate_name, &full, aliases, 4) {
                // alias target may itself be relative to a re-exporting module
                for cand in canonical_use_candidates(&full[..full.len().saturating_sub(1)], &expanded) {
                    if all_modules.contains(&(crate_name.to_string(), cand.clone())) {
                        return Some(cand);
                    }
                }
            }
        }
    }
    None
}

pub struct ReachInfo {
    pub per_type: BTreeMap<String, Value>,
    pub counts: Value,
}

pub fn compute_reachability(
    raw: &[RawFile],
    assigned: &[Assigned],
    pending: &[PendingType],
    decls: &[TypeDecl],
    by_module_name: &BTreeMap<(String, Vec<String>, String), usize>,
) -> ReachInfo {
    // Library crate roots that exist as files in this checkout.
    let mut library_roots: BTreeMap<String, String> = BTreeMap::new();
    for f in raw {
        match f.rel.as_str() {
            "src/core_lib.rs" => {
                library_roots.insert("vera20k_core".to_string(), f.rel.clone());
            }
            "src/lib.rs" => {
                library_roots.insert("vera20k".to_string(), f.rel.clone());
            }
            "wasm-ext/src/lib.rs" => {
                library_roots.insert("vera20k_wasm_ext".to_string(), f.rel.clone());
            }
            _ => {}
        }
    }
    let mut all_modules: BTreeSet<(String, Vec<String>)> = BTreeSet::new();
    let mut public_children: BTreeMap<(String, Vec<String>), BTreeSet<Vec<String>>> = BTreeMap::new();
    for (fi, f) in raw.iter().enumerate() {
        let asg = &assigned[fi];
        // roots exist for every assigned crate
        all_modules.insert((asg.crate_name.clone(), Vec::new()));
        for d in &f.mod_decls {
            let mut parent = asg.module.clone();
            parent.extend(d.inline.iter().cloned());
            let mut child = parent.clone();
            child.push(d.name.clone());
            let public = d.vis == Vis::Public && !d.is_test && !asg.is_test;
            if !d.is_test && !asg.is_test {
                all_modules.insert((asg.crate_name.clone(), child.clone()));
                if public {
                    public_children.entry((asg.crate_name.clone(), parent.clone())).or_default().insert(child.clone());
                }
            }
        }
    }
    // Public module chain closure from library roots.
    let mut chain: BTreeSet<(String, Vec<String>)> = BTreeSet::new();
    let mut q: VecDeque<(String, Vec<String>)> = VecDeque::new();
    for c in library_roots.keys() {
        let k = (c.clone(), Vec::new());
        if chain.insert(k.clone()) {
            q.push_back(k);
        }
    }
    while let Some(m) = q.pop_front() {
        if let Some(kids) = public_children.get(&m) {
            for k in kids {
                let key = (m.0.clone(), k.clone());
                if chain.insert(key.clone()) {
                    q.push_back(key);
                }
            }
        }
    }
    // pub use bindings, grouped by logical module, and a pub-only alias map.
    let mut pub_uses_by_mod: BTreeMap<(String, Vec<String>), Vec<PubUse>> = BTreeMap::new();
    let mut pub_aliases: AliasMap = BTreeMap::new();
    for (fi, f) in raw.iter().enumerate() {
        let asg = &assigned[fi];
        if asg.is_test {
            continue;
        }
        for pu in &f.pub_uses {
            let mut m = asg.module.clone();
            m.extend(pu.inline.iter().cloned());
            pub_uses_by_mod.entry((asg.crate_name.clone(), m.clone())).or_default().push(pu.clone());
            pub_aliases
                .entry((asg.crate_name.clone(), m, pu.local.clone()))
                .or_insert((asg.module.clone(), pu.target.clone()));
        }
    }
    // Re-export closure: modules made accessible from pub uses of accessible
    // modules, plus pub children of those modules.
    let mut accessible: BTreeSet<(String, Vec<String>)> = chain.clone();
    let mut processed: BTreeSet<(String, Vec<String>)> = BTreeSet::new();
    let mut aq: VecDeque<(String, Vec<String>)> = chain.iter().cloned().collect();
    let mut reexported_types: BTreeSet<String> = BTreeSet::new();
    while let Some(m) = aq.pop_front() {
        if !processed.insert(m.clone()) {
            continue;
        }
        if let Some(kids) = public_children.get(&m) {
            for k in kids {
                let key = (m.0.clone(), k.clone());
                if accessible.insert(key.clone()) {
                    aq.push_back(key);
                }
            }
        }
        let Some(uses) = pub_uses_by_mod.get(&m) else { continue };
        let cr = m.0.clone();
        let from = m.1.clone();
        for pu in uses {
            // A glob re-export makes the target module's public items accessible.
            if pu.local == "*" {
                if let Some(target_mod) = resolve_module(&cr, &from, &pu.target, &all_modules, &pub_aliases, 1) {
                    let key = (cr.clone(), target_mod);
                    if accessible.insert(key.clone()) {
                        aq.push_back(key);
                    }
                }
                continue;
            }
            // Named re-export: it can re-export a type and/or a module.
            let cands = canonical_use_candidates(&from, &pu.target);
            for full in &cands {
                if let Some(di) = lookup_with_aliases(&cr, full, by_module_name, &pub_aliases) {
                    if let Some(id) = &decls[di].emitted_id {
                        reexported_types.insert(id.clone());
                    }
                }
            }
            if let Some(target_mod) = resolve_module(&cr, &from, &pu.target, &all_modules, &pub_aliases, 1) {
                let key = (cr.clone(), target_mod);
                if accessible.insert(key.clone()) {
                    aq.push_back(key);
                }
            }
        }
    }

    let mut per_type: BTreeMap<String, Value> = BTreeMap::new();
    let mut by_via: BTreeMap<String, u64> = BTreeMap::new();
    let mut by_reason: BTreeMap<String, u64> = BTreeMap::new();
    let mut by_crate: BTreeMap<String, (u64, u64)> = BTreeMap::new();
    for pt in pending {
        let f = &raw[pt.file_idx];
        let t = &f.types[pt.raw_idx];
        let asg = &assigned[pt.file_idx];
        let cr = &asg.crate_name;
        let mut module = asg.module.clone();
        module.extend(t.inline.iter().cloned());
        let library = library_roots.contains_key(cr);
        let key = (cr.clone(), module.clone());
        let in_chain = chain.contains(&key);
        let reachable_mod = accessible.contains(&key);
        let reexp = reexported_types.contains(&pt.final_id);
        let (exported, via, reason) = if !library {
            let build = cr.ends_with("_build") || cr == "vera20k_core_build" || cr == "vera20k_ice_build";
            let r = if build { "build-script-crate" } else if cr.starts_with("vera20k_bin_") { "binary-crate-root" } else { "no-library-root" };
            (false, None, Some(r))
        } else if in_chain {
            (true, Some("public-module-chain"), None)
        } else if reachable_mod || reexp {
            (true, Some("public-reexport"), None)
        } else if !all_modules.contains(&key) {
            (false, None, Some("not-reachable-from-crate-root"))
        } else {
            (false, None, Some("private-module"))
        };
        let e = by_crate.entry(cr.clone()).or_insert((0, 0));
        e.1 += 1;
        if exported {
            e.0 += 1;
            *by_via.entry(via.unwrap().to_string()).or_insert(0) += 1;
        } else {
            *by_reason.entry(reason.unwrap().to_string()).or_insert(0) += 1;
        }
        let root_file = library_roots.get(cr).cloned();
        let reach = obj(vec![
            ("exported", json!(exported)),
            ("via", match via {
                Some(v) => json!(v),
                None => Json::Null,
            }),
            ("reason", match reason {
                Some(r) => json!(r),
                None => Json::Null,
            }),
            ("library_crate", json!(library)),
            ("crate_root", match &root_file {
                Some(p) => json!(format!("Oreo/{}", p)),
                None => Json::Null,
            }),
            ("module", json!(module)),
            ("module_public", json!(in_chain)),
            ("reexported", json!(reexp)),
        ]);
        per_type.insert(pt.final_id.clone(), reach);
    }
    let exported = by_via.values().sum::<u64>();
    let total = pending.len() as u64;
    let mut crate_json = BTreeMap::new();
    for (c, (ex, tot)) in &by_crate {
        crate_json.insert(c.clone(), obj(vec![("exported", json!(ex)), ("total", json!(tot))]));
    }
    let counts = obj(vec![
        ("total", json!(total)),
        ("exported", json!(exported)),
        ("not_exported", json!(total - exported)),
        ("by_via", Value::Object(by_via.into_iter().map(|(k, v)| (k, json!(v))).collect())),
        ("by_not_exported_reason", Value::Object(by_reason.into_iter().map(|(k, v)| (k, json!(v))).collect())),
        ("by_crate", Value::Object(crate_json.into_iter().collect())),
        ("modules", obj(vec![
            ("declared", json!(all_modules.len() as u64)),
            ("public_chain_accessible", json!(chain.len() as u64)),
            ("reexport_accessible_total", json!(accessible.len() as u64)),
            ("types_reexported_by_pub_use", json!(reexported_types.len() as u64)),
        ])),
    ]);
    ReachInfo { per_type, counts }
}

// ---------------------------------------------------------------------------
// Type graph
// ---------------------------------------------------------------------------

fn push_edge(
    out: &mut Vec<Json>,
    from: &str,
    member: &str,
    member_kind: &str,
    via: &[String],
    target: Json,
    target_kind: &str,
    target_name: &str,
    target_display: &str,
) {
    out.push(obj(vec![
        ("from", json!(from)),
        ("member", json!(member)),
        ("member_kind", json!(member_kind)),
        ("via", json!(via)),
        ("target", target),
        ("target_kind", json!(target_kind)),
        ("target_name", json!(target_name)),
        ("target_display", json!(target_display)),
    ]));
}

fn walk_return_edges(
    out: &mut Vec<Json>,
    from: &str,
    member: &str,
    member_kind: &str,
    res: &Json,
    via: &mut Vec<String>,
) {
    let Some(shape) = res["shape"].as_str() else { return };
    match shape {
        "named" => {
            let target = res["target"].clone();
            let name = res["name"].as_str().unwrap_or("");
            let display = res["display"].as_str().unwrap_or("");
            push_edge(out, from, member, member_kind, via, target, "local", name, display);
            // Alias targets are still emitted as local nodes; their alias_of
            // expansion is intentionally not traversed here (follow it in
            // `returns.resolution.alias_of` when an alias must be resolved).
        }
        "external-named" => {
            let tk = res["target_kind"].as_str().unwrap_or("external");
            let name = res["name"].as_str().unwrap_or("");
            let display = res["display"].as_str().unwrap_or("");
            push_edge(out, from, member, member_kind, via, Json::Null, tk, name, display);
        }
        "external-scalar" => {
            let name = res["name"].as_str().unwrap_or("");
            let display = res["display"].as_str().unwrap_or("");
            push_edge(out, from, member, member_kind, via, Json::Null, "external-scalar", name, display);
        }
        "reference" | "option" | "vec" | "slice" | "array" => {
            let label = match shape {
                "reference" => "reference",
                "option" => "option-inner",
                "vec" => "vec-element",
                "slice" => "slice-element",
                _ => "array-element",
            };
            if res["inner"].is_object() {
                via.push(label.to_string());
                walk_return_edges(out, from, member, member_kind, &res["inner"], via);
                via.pop();
            }
        }
        "result" => {
            if res["ok"].is_object() {
                via.push("result-ok".to_string());
                walk_return_edges(out, from, member, member_kind, &res["ok"], via);
                via.pop();
            }
            if res["err"].is_object() {
                via.push("result-err".to_string());
                walk_return_edges(out, from, member, member_kind, &res["err"], via);
                via.pop();
            }
        }
        "tuple" => {
            if let Some(elems) = res["elements"].as_array() {
                for (i, e) in elems.iter().enumerate() {
                    via.push(format!("tuple-element:{i}"));
                    walk_return_edges(out, from, member, member_kind, e, via);
                    via.pop();
                }
            }
        }
        _ => {}
    }
}

pub fn build_type_graph(members: &[Value]) -> Value {
    let mut edges: Vec<Json> = Vec::new();
    for m in members {
        let kind = m["kind"].as_str().unwrap_or("");
        if !matches!(kind, "field" | "getter" | "method") {
            continue;
        }
        let Some(res) = m.get("returns").and_then(|r| r.get("resolution")) else { continue };
        if !res.is_object() {
            continue;
        }
        let from = m["owner"].as_str().unwrap_or("");
        let member = m["id"].as_str().unwrap_or("");
        let mut via: Vec<String> = Vec::new();
        walk_return_edges(&mut edges, from, member, kind, res, &mut via);
    }
    edges.sort_by(|a, b| {
        let key = |e: &Json| {
            (
                e["from"].as_str().unwrap_or("").to_string(),
                e["member"].as_str().unwrap_or("").to_string(),
                e["via"].as_array().map(|a| a.iter().filter_map(|x| x.as_str()).collect::<Vec<_>>().join(">")).unwrap_or_default(),
                e["target_name"].as_str().unwrap_or("").to_string(),
                e["target_kind"].as_str().unwrap_or("").to_string(),
                e["target_display"].as_str().unwrap_or("").to_string(),
            )
        };
        key(a).cmp(&key(b))
    });
    let mut by_member_kind: BTreeMap<String, u64> = BTreeMap::new();
    let mut by_target_kind: BTreeMap<String, u64> = BTreeMap::new();
    let mut by_relation: BTreeMap<String, u64> = BTreeMap::new();
    let mut from_types: BTreeSet<String> = BTreeSet::new();
    let mut local_targets: BTreeSet<String> = BTreeSet::new();
    let mut local_edges = 0u64;
    for e in &edges {
        *by_member_kind.entry(e["member_kind"].as_str().unwrap_or("").to_string()).or_insert(0) += 1;
        *by_target_kind.entry(e["target_kind"].as_str().unwrap_or("").to_string()).or_insert(0) += 1;
        let via = e["via"].as_array().map(|a| a.iter().filter_map(|x| x.as_str()).collect::<Vec<_>>().join(">")).unwrap_or_default();
        let rel = if via.is_empty() { "direct".to_string() } else { via };
        *by_relation.entry(rel).or_insert(0) += 1;
        from_types.insert(e["from"].as_str().unwrap_or("").to_string());
        if let Some(t) = e["target"].as_str() {
            local_edges += 1;
            local_targets.insert(t.to_string());
        }
    }
    let total = edges.len() as u64;
    let counts = obj(vec![
        ("edges", json!(total)),
        ("local_edges", json!(local_edges)),
        ("external_edges", json!(total - local_edges)),
        ("source_types", json!(from_types.len() as u64)),
        ("target_types", json!(local_targets.len() as u64)),
        ("by_member_kind", Value::Object(by_member_kind.into_iter().map(|(k, v)| (k, json!(v))).collect())),
        ("by_target_kind", Value::Object(by_target_kind.into_iter().map(|(k, v)| (k, json!(v))).collect())),
        ("by_relation", Value::Object(by_relation.into_iter().map(|(k, v)| (k, json!(v))).collect())),
    ]);
    obj(vec![("edges", Value::Array(edges)), ("counts", counts)])
}

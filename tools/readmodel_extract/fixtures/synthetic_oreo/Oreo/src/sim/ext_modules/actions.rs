//! Synthetic ext_modules atomic execution allowlist. Consts intentionally
//! include a cross-file path (ACTION_SET_VAR) like the real file.

pub const FIRE_WEAPON: i32 = 1000;
pub const LOG: i32 = 1001;
pub const CONVERT: i32 = 1002;
pub const SET_VAR: i32 = vera20k_wasm_ext::triggers::ACTION_SET_VAR;
const VIOLET_WALLS: i32 = 1047;

const ATOMIC: [i32; 4] = [FIRE_WEAPON, LOG, CONVERT, SET_VAR];

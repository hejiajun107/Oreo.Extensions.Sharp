//! @domain anim
//! One live anim instance: stable identity, absolute world position and the
//! public frame/lifecycle runtime state of the engine `AnimObject`.
//!
//! Appended fields read public `AnimObject` getters through the closed
//! `anim_field` family. Positions come from `Simulation::anim_absolute_coord`,
//! which resolves the stored owner-relative coordinate against the live owner;
//! the raw relative `world_coord` is not projected separately. Owner-house
//! lookup is test-only (`#[cfg(test)]`), and optional slots (building slot,
//! stop sound, invoker, remap, bounce) have no scalar encoding in this slice.

use crate::{ObjectId, ReadStatus};

/// Semantic snapshot for one anim instance.
#[derive(Debug, Clone, PartialEq)]
pub struct AnimSnapshot {
    /// @id 0 Stable subject handle of this anim.
    /// @source target(subject) identity
    pub subject: ObjectId,
    /// @id 1 FNV-1a 64-bit hash of the anim's interned type name; stable lookup key. An interned id that no longer resolves reports Missing.
    /// @source anim_field(type_name_hash) raw_u64
    pub type_name_hash: u64,
    /// @id 2 Snapshot-level read outcome; field values are authoritative only when Present.
    /// @source computed(status) identity
    pub status: ReadStatus,
    /// @id 3 Absolute world X coordinate in signed leptons: stored coordinate plus the live owner's coordinate when the anim is attached to an existing owner, otherwise the stored coordinate unchanged.
    /// @source anim_field(world_x) narrow_i32
    pub world_x: i32,
    /// @id 4 Absolute world Y coordinate in signed leptons.
    /// @source anim_field(world_y) narrow_i32
    pub world_y: i32,
    /// @id 5 Absolute world Z coordinate in signed leptons.
    /// @source anim_field(world_z) narrow_i32
    pub world_z: i32,
    /// @id 6 Current animation frame index (`AnimRuntime.current_frame`), signed.
    /// @source anim_field(current_frame) narrow_i32
    pub current_frame: i32,
    /// @id 7 Per-frame animation step (`AnimRuntime.frame_step`), signed.
    /// @source anim_field(frame_step) narrow_i32
    pub frame_step: i32,
    /// @id 8 Remaining constructor or `RandomLoopDelay=` pause in frames (`delay_remaining`), signed.
    /// @source anim_field(delay_remaining) narrow_i32
    pub delay_remaining: i32,
    /// @id 9 Rate reload countdown (`rate_reload`).
    /// @source anim_field(rate_reload) narrow_u16
    pub rate_reload: u16,
    /// @id 10 Remaining loops encoded by the runtime (`loop_remaining`).
    /// @source anim_field(loop_remaining) narrow_u8
    pub loop_remaining: u8,
    /// @id 11 Effective end frame of this instance (resolved from the anim type and instance overrides), signed.
    /// @source anim_field(effective_end) narrow_i32
    pub effective_end: i32,
    /// @id 12 Effective loop end frame of this instance, signed.
    /// @source anim_field(effective_loop_end) narrow_i32
    pub effective_loop_end: i32,
    /// @id 13 Z draw adjustment in signed leptons (`z_adjust`).
    /// @source anim_field(z_adjust) narrow_i32
    pub z_adjust: i32,
    /// @id 14 Raw draw flags without the internal full-bright weapon-flash presentation bit.
    /// @source anim_field(draw_flags) narrow_u32
    pub draw_flags: u32,
    /// @id 15 True while the anim is scheduled inactive (`AnimRuntime.inactive`).
    /// @source anim_field(inactive) bool_nonzero
    pub inactive: bool,
    /// @id 16 True while the anim is paused (`AnimRuntime.paused`); the absolute frame timer keeps running.
    /// @source anim_field(paused) bool_nonzero
    pub paused: bool,
    /// @id 17 True once the anim has completed (`AnimObject::completed`).
    /// @source anim_field(completed) bool_nonzero
    pub completed: bool,
}

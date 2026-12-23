//! @domain map
//! Resolved map cell: stable coordinate identity plus the public resolved
//! terrain and bridge fields of the live `ResolvedTerrainGrid` cell.
//!
//! Appended fields read public `ResolvedTerrainCell` fields through the closed
//! `map_cell_field` family. A cell whose coordinate has no resolved terrain
//! entry (including a simulation with no installed terrain grid) reports
//! Missing; coordinates are kept from the target. The raw `OverlayGrid`
//! overlay id/data are not projected: `OverlayGrid` is an optional separate
//! grid and `OverlayCell::overlay_id` is itself nullable, so they need an
//! optional/null encoding. Other nullable cell fields (`canonical_ramp`,
//! `terrain_object_occupation`, `overlay_zone_type`, `bridge_layer`,
//! `tube_index`, `tileset_index`, speed-cost tables, radar colour bytes,
//! `source_*` and render offsets) are likewise left out of this scalar slice.

use crate::ReadStatus;

/// Semantic snapshot for one resolved map cell.
#[derive(Debug, Clone, PartialEq)]
pub struct MapCellSnapshot {
    /// @id 0 Cell X coordinate, in map cells from the west edge.
    /// @source target(cell_x) identity
    pub cell_x: u16,
    /// @id 1 Cell Y coordinate, in map cells from the north edge.
    /// @source target(cell_y) identity
    pub cell_y: u16,
    /// @id 2 Snapshot-level read outcome; field values are authoritative only when Present.
    /// @source computed(status) identity
    pub status: ReadStatus,
    /// @id 3 Resolved terrain grid width in cells.
    /// @source map_cell_field(map_width) narrow_u16
    pub map_width: u16,
    /// @id 4 Resolved terrain grid height in cells.
    /// @source map_cell_field(map_height) narrow_u16
    pub map_height: u16,
    /// @id 5 Current resolved `CellClass+0xEC` land type after TMP and overlay derivation; not the reduced movement zone.
    /// @source map_cell_field(land_type) narrow_u8
    pub land_type: u8,
    /// @id 6 Underlying land type before any overlay override (tiberium, road, bridge recalc).
    /// @source map_cell_field(base_land_type) narrow_u8
    pub base_land_type: u8,
    /// @id 7 Raw slope type byte.
    /// @source map_cell_field(slope_type) narrow_u8
    pub slope_type: u8,
    /// @id 8 Registered pristine TMP `+0x28` template height byte.
    /// @source map_cell_field(template_height) narrow_u8
    pub template_height: u8,
    /// @id 9 Signed low-byte pixel height of the pristine TMP effective-height formula.
    /// @source map_cell_field(height_in_pixels) narrow_i32
    pub height_in_pixels: i8,
    /// @id 10 Current resolved cell level.
    /// @source map_cell_field(level) narrow_u8
    pub level: u8,
    /// @id 11 Cached movement zone classification (0..=7: ground, crushable overlay, wall, beach, water, building/terrain object, impassable, outside).
    /// @source map_cell_field(zone_type) narrow_u8
    pub zone_type: u8,
    /// @id 12 True when terrain or overlays block ground walking.
    /// @source map_cell_field(ground_walk_blocked) bool_nonzero
    pub ground_walk_blocked: bool,
    /// @id 13 True when base terrain blocks walking, excluding overlays and terrain objects.
    /// @source map_cell_field(base_ground_walk_blocked) bool_nonzero
    pub base_ground_walk_blocked: bool,
    /// @id 14 True when the base terrain blocks building placement.
    /// @source map_cell_field(base_build_blocked) bool_nonzero
    pub base_build_blocked: bool,
    /// @id 15 True when the current overlay blocks the cell.
    /// @source map_cell_field(overlay_blocks) bool_nonzero
    pub overlay_blocks: bool,
    /// @id 16 True when the cell lies outside the production playfield.
    /// @source map_cell_field(outside_playfield) bool_nonzero
    pub outside_playfield: bool,
    /// @id 17 True when the cell structurally carries a bridge deck.
    /// @source map_cell_field(has_bridge_deck) bool_nonzero
    pub has_bridge_deck: bool,
    /// @id 18 True when the bridge deck is walkable.
    /// @source map_cell_field(bridge_walkable) bool_nonzero
    pub bridge_walkable: bool,
    /// @id 19 True when the cell is a bridge transition.
    /// @source map_cell_field(bridge_transition) bool_nonzero
    pub bridge_transition: bool,
    /// @id 20 Bridge deck level byte.
    /// @source map_cell_field(bridge_deck_level) narrow_u8
    pub bridge_deck_level: u8,
    /// @id 21 Raw bridge facts flags (`BridgeCellFacts::raw_flags`).
    /// @source map_cell_field(bridge_flags) narrow_u32
    pub bridge_flags: u32,
    /// @id 22 Final resolved terrain tile index, signed (includes the engine's no-tile sentinel).
    /// @source map_cell_field(final_tile_index) narrow_i32
    pub final_tile_index: i32,
    /// @id 23 Final resolved terrain sub-tile index.
    /// @source map_cell_field(final_sub_tile) narrow_u8
    pub final_sub_tile: u8,
}

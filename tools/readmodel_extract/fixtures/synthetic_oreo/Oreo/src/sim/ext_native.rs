//! Synthetic native host_get: same syntactic shapes as Oreo ext_native.rs.

const HOST_PROPERTY_MONEY: i32 = 82;

unsafe extern "C" fn host_get(_ctx: *mut u8, subject: u64, property: i32, out: *mut i64) -> i32 {
    if property == HOST_PROPERTY_MONEY && subject != 0 {
        *out = 100;
        return 0;
    }
    let _ = subject;
    let value = match property {
        0 => 1,
        1 => 2,
        2 => 3,
        3 => 4,
        8 => 0xfeed,
        251 => 5,
        300..=301 => 6,
        6 => match read_sim_property(property) {
            Some(v) => v,
            None => return 4,
        },
        _ => return 4,
    };
    *out = value;
    0
}

fn read_sim_property(_property: i32) -> Option<i64> {
    Some(7)
}

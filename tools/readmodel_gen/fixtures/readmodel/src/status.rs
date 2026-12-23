//! Fixture-only read status vocabulary.

/// @enum Fixture outcome of reading a semantic snapshot.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
#[repr(i32)]
pub enum ReadStatus {
    /// The value is present and valid.
    Present = 0,
    /// The subject exists but the value is absent.
    Missing = 1,
    /// The value is not supported for this subject.
    Unsupported = 2,
    /// The caller supplied an invalid handle, index or argument.
    InvalidArgument = 3,
    /// The subject no longer exists.
    Gone = 4,
    /// The value exists but does not fit the declared fixed-size representation.
    Overflow = 5,
    /// The host refused access to the requested state under current policy.
    AccessRefused = 6,
    /// The engine host or provider is not available in the current runtime.
    HostUnavailable = 7,
}

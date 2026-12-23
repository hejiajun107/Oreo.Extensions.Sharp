//! Shared read status vocabulary.
//!
//! `ReadStatus` is the uniform outcome for snapshot and field reads. A provider
//! reports the actual outcome; it must not turn a missing or unsupported read
//! into a successful default value.

/// @enum Uniform outcome of reading a semantic snapshot or field.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
#[repr(i32)]
pub enum ReadStatus {
    /// The value is present and valid for the requested subject.
    Present = 0,
    /// The subject exists but the requested semantic value is absent.
    Missing = 1,
    /// The requested semantic value is not supported for this subject or domain.
    Unsupported = 2,
    /// The caller supplied an invalid handle, index or argument.
    InvalidArgument = 3,
    /// The subject no longer exists (destroyed, unloaded or out of range).
    Gone = 4,
    /// The value exists but does not fit the declared fixed-size representation.
    Overflow = 5,
    /// The host refused access to the requested state under current policy.
    AccessRefused = 6,
    /// The engine host or provider is not available in the current runtime.
    HostUnavailable = 7,
}


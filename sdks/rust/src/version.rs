/// The SDK version (`sdks/VERSION`; a test fails when it differs from the one in `Cargo.toml`).
pub const VERSION: &str = "1.4.0";

/// The `User-Agent` of every request: `vinoc-omni-rust/<version>` plus the optional application suffix.
pub(crate) fn user_agent(suffix: Option<&str>) -> String {
    match suffix.map(str::trim).filter(|s| !s.is_empty()) {
        Some(s) => format!("vinoc-omni-rust/{VERSION} {s}"),
        None => format!("vinoc-omni-rust/{VERSION}"),
    }
}

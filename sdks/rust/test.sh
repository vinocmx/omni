#!/bin/sh
# Rust SDK checks. Runs INSIDE the pinned rust image with the sdks/ tree copied to /build and cwd /build/rust
# (sdks/scripts/sdks.sh test rust). CARGO_TARGET_DIR is outside the tree; the registry cache is a named volume.
set -eu

echo "rust: rustfmt (hand-written files only; src/generated is skipped)"
rustup component list --installed 2>/dev/null | grep -q '^rustfmt' || rustup component add rustfmt clippy >/dev/null 2>&1 || true
cargo fmt --check

echo "rust: build (default features, examples included)"
cargo build --locked --all-targets

echo "rust: clippy (warnings are errors; src/generated is allowed, see lib.rs)"
cargo clippy --locked --all-targets -- -D warnings

echo "rust: test"
cargo test --locked

echo "rust: native-tls feature builds"
cargo build --locked --lib --no-default-features --features native-tls

echo "rust: cargo package (what crates.io would receive)"
cargo package --locked --allow-dirty --list > /tmp/package.list
grep -q '^src/lib.rs$' /tmp/package.list
if grep -q -E '^(tests/|test.sh|samples.sh)' /tmp/package.list; then echo "package contains test files" >&2; exit 1; fi
cargo package --locked --allow-dirty --no-verify >/dev/null

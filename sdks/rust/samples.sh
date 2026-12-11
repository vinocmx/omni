#!/bin/sh
# Runs inside the pinned rust image with cwd=/build/rust (sdks/scripts/sdks.sh samples rust).
set -eu
cargo run --locked --quiet --example flows

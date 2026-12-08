#!/bin/sh
# Runs INSIDE node:22-alpine with cwd=/build/node (see sdks/scripts/sdks.sh test). Installs, builds, type-checks the examples, runs the tests.
set -eu
cd "$(dirname "$0")"
if [ -f package-lock.json ]; then npm ci --no-audit --no-fund --ignore-scripts; else npm install --no-audit --no-fund --ignore-scripts; fi
echo "== build"
npm run build
echo "== typecheck examples"
npm run typecheck:examples
echo "== unit tests"
npm test
echo "sdk-node: OK (build, examples type-check, tests passed)"

#!/bin/sh
# Runs INSIDE node:22-alpine with cwd=/build/node (sdks/scripts/sdks.sh samples node): the flows sample against the mock server.
set -eu
cd "$(dirname "$0")"
if [ -f package-lock.json ]; then npm ci --no-audit --no-fund --ignore-scripts >/dev/null; else npm install --no-audit --no-fund --ignore-scripts >/dev/null; fi
npm run build >/dev/null
mkdir -p node_modules/@vinoc && ln -sfn ../.. node_modules/@vinoc/omni
node --experimental-strip-types --no-warnings examples/flows.ts

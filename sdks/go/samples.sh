#!/bin/sh
# Runs inside golang:1.24-alpine with cwd=/build/go (sdks/scripts/sdks.sh samples go).
set -eu
go run ./examples/flows

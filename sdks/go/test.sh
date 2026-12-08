#!/bin/sh
# Go SDK checks. Runs INSIDE golang:1.24-alpine with the sdks/ tree copied to /build and cwd /build/go
# (sdks/scripts/sdks.sh test go). GOFLAGS=-mod=mod and CGO_ENABLED=0 come from the runner (no cgo: no -race).
set -eu

echo "go: gofmt (hand-written files only; generated/ is skipped)"
bad=$(gofmt -l $(find . -name '*.go' -not -path './generated/*' | sort))
if [ -n "$bad" ]; then
  echo "gofmt needs to be run on:" >&2
  echo "$bad" >&2
  exit 1
fi

echo "go: vet"
go vet ./...

echo "go: build (examples included)"
go build ./...

echo "go: test"
go test ./... -count=1

#!/bin/sh
# Runs INSIDE mcr.microsoft.com/dotnet/sdk:8.0 with the whole sdks/ tree copied to /build and cwd /build/dotnet
# (see sdks/scripts/sdks.sh test). Restores, builds everything (library, tests, examples; hand-written code is warning-clean
# and warnings are errors), then runs the xunit suite against the in-process mock server. Non-zero on any failure.
set -eu
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
cd "$(dirname "$0")"
dotnet restore Vinoc.Omni.sln
dotnet build Vinoc.Omni.sln -c Release --no-restore
dotnet test Vinoc.Omni.sln -c Release --no-build --logger "console;verbosity=normal"

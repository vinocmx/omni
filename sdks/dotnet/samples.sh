#!/bin/sh
# Runs inside mcr.microsoft.com/dotnet/sdk:8.0 with cwd=/build/dotnet (sdks/scripts/sdks.sh samples dotnet).
set -eu
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
cd "$(dirname "$0")"
dotnet run -c Release --project examples/Examples -- flows

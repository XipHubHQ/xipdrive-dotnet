#!/bin/sh
# The SDK's specs, the quickstart's walks among them, which stand in for the API in their own
# process and call no one else: run in CI and before each release. Before any runs, the specs'
# program strips every variable shaped like a credential, and a spec holds that none is left.
set -eu
cd "$(dirname "$0")/.."
export DOTNET_CLI_TELEMETRY_OPTOUT=1 TESTINGPLATFORM_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
export MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_USE_MSBUILD_SERVER=0 UseSharedCompilation=false

dotnet restore XipHub.XipDrive.Sdk.slnx --locked-mode
dotnet build XipHub.XipDrive.Sdk.slnx --configuration Release --no-restore
dotnet run --project test/XipHub.XipDrive.Sdk.Tests/XipHub.XipDrive.Sdk.Tests.csproj \
  --configuration Release --no-build

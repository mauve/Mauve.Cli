#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$root"

dotnet tool restore --tool-manifest eng/mtp-evidence/dotnet-tools.json --configfile NuGet.Config
packages="$(dotnet nuget locals global-packages --list)"
packages="${packages#global-packages: }"
tool="$packages/mauve.governance.tool/0.15.0/tools/net10.0/any/Mauve.Governance.Tool.dll"
dotnet "$tool" test-results "$@"

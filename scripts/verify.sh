#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$root"

dotnet tool restore --configfile NuGet.Config
dotnet tool run governance -- doctor --root .
dotnet tool run governance -- validate --root . --strict-planned
dotnet tool run governance -- generate --root . --output artifacts/traceability.json
dotnet restore Mauve.Cli.slnx --locked-mode
dotnet build Mauve.Cli.slnx -c Release --no-restore
bash scripts/replay-fuzz-corpus.sh all
# dotnet format loads the generator from its default Debug configuration.
dotnet build src/Mauve.Cli.Generators/Mauve.Cli.Generators.csproj --no-restore
dotnet format Mauve.Cli.slnx --verify-no-changes --no-restore
bash tests/verify-requirement-evidence.sh
if [[ -n "${RELEASE_TEST_RESULTS:-}" ]]; then
    mkdir -p "$RELEASE_TEST_RESULTS"
    if [[ -n "$(find "$RELEASE_TEST_RESULTS" -mindepth 1 -maxdepth 1 -print -quit)" ]]; then
        echo "Release test-results directory must be empty: $RELEASE_TEST_RESULTS" >&2
        exit 1
    fi
    RELEASE_TEST_RESULTS="$(realpath "$RELEASE_TEST_RESULTS")"
    export RELEASE_TEST_RESULTS
    dotnet test Mauve.Cli.slnx -c Release --no-build --report-trx \
        --results-directory "$RELEASE_TEST_RESULTS"
else
    dotnet test Mauve.Cli.slnx -c Release --no-build
fi
bash scripts/verify-tooling.sh

bash scripts/verify-aot.sh
if [[ -n "${RELEASE_TEST_RESULTS:-}" ]]; then
    mapfile -t trx_files < <(find "$RELEASE_TEST_RESULTS" -maxdepth 1 -type f -name '*.trx' | LC_ALL=C sort)
    if (( ${#trx_files[@]} != 5 )); then
        echo "Expected three product and two AOT TRX reports; found ${#trx_files[@]}." >&2
        exit 1
    fi
    trx_args=()
    for file in "${trx_files[@]}"; do trx_args+=(--trx "$file"); done
    dotnet tool run governance -- test-results "${trx_args[@]}" \
        --output "$RELEASE_TEST_RESULTS/test-evidence.json"
    bash scripts/requirement-evidence.sh "$RELEASE_TEST_RESULTS/test-evidence.json" \
        docs/validation-gaps.md "$RELEASE_TEST_RESULTS/requirements-evidence.json"
fi
if [[ -n "${PACKAGE_OUTPUT:-}" ]]; then
    bash scripts/verify-packages.sh "${PACKAGE_VERSION:-1.0.0-local.1}" "$PACKAGE_OUTPUT"
else
    bash scripts/verify-packages.sh "${PACKAGE_VERSION:-1.0.0-local.1}"
fi

dotnet tool run governance -- update --root . --check
dotnet tool run governance -- validate --root . --strict-planned
echo "Repository verification complete."

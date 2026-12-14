#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
version="${1:-1.1.0}"
if [[ ! "$version" =~ ^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-[0-9A-Za-z.-]+)?$ ]]; then
    echo "Expected a package version such as 1.0.0 or 1.0.0-preview.1." >&2
    exit 1
fi
mkdir -p "$root/artifacts/obj"
work="$(mktemp -d "$root/artifacts/obj/package-check.XXXXXXXX")"
trap 'rm -rf -- "$work"' EXIT
output="${2:-$work/feed}"
mkdir -p "$output"
output="$(realpath "$output")"
if [[ -n "$(find "$output" -mindepth 1 -maxdepth 1 -print -quit)" ]]; then
    echo "Package output directory must be empty: $output" >&2
    exit 1
fi

cd "$root"
commit="$(git rev-parse HEAD)"
for project in Mauve.Cli Mauve.Cli.Generators; do
    dotnet pack "src/$project/$project.csproj" -c Release --no-restore -o "$output" \
        "-p:Version=$version" "-p:PackageVersion=$version" "-p:SourceRevisionId=$commit" \
        -p:ContinuousIntegrationBuild=true
done

python3 - "$output" "$version" "$root/CHANGELOG.md" <<'PY'
import pathlib
import re
import sys
import xml.etree.ElementTree as ET
import zipfile

output, version, changelog = sys.argv[1:]
text = pathlib.Path(changelog).read_text(encoding="utf-8")
heading = re.search(r"(?m)^## \[" + re.escape(version) + r"\] - \d{4}-\d{2}-\d{2}\s*$", text)
if heading is None:
    raise SystemExit(f"Changelog section missing for {version}")
end = re.search(r"(?m)^## ", text[heading.end():])
body = text[heading.end():heading.end() + end.start() if end else None].strip()
notes = []
for package in ("Mauve.Cli", "Mauve.Cli.Generators"):
    with zipfile.ZipFile(pathlib.Path(output) / f"{package}.{version}.nupkg") as archive:
        nuspec = next(name for name in archive.namelist() if name.endswith(".nuspec"))
        metadata = ET.fromstring(archive.read(nuspec))
        value = next((element.text for element in metadata.iter() if element.tag.endswith("}releaseNotes")), None)
    if not body or not value or body not in value:
        raise SystemExit(f"{package} is missing the current changelog section")
    notes.append(value)
if notes[0] != notes[1]:
    raise SystemExit("Package release notes differ")
PY

cat >"$work/changelog.md" <<'EOF'
## [1.1.0] - 2026-12-05

### Fixed

- Quotes "x" and 'y', ampersands &, XML <tag>, percent %, equals = and semicolon ; are preserved.
- CDATA terminator ]]> and dollar $ are preserved.
EOF
printf '## [1.1.0] - 2026-12-05\n' >"$work/changelog-empty.md"
for project in Mauve.Cli Mauve.Cli.Generators; do
    dotnet pack "src/$project/$project.csproj" -c Release --no-build --no-restore -o "$work/special" \
        -p:PackageVersion=1.1.0 "-p:MauveGovernanceChangelogPath=$work/changelog.md" --verbosity quiet
    if dotnet pack "src/$project/$project.csproj" -c Release --no-build --no-restore -o "$work/missing" \
        -p:PackageVersion=9.9.9 "-p:MauveGovernanceChangelogPath=$work/changelog.md" --verbosity quiet >"$work/missing.log" 2>&1; then
        echo "$project unexpectedly accepted a missing changelog version." >&2
        exit 1
    fi
    grep -q "does not match a changelog heading" "$work/missing.log"
    if dotnet pack "src/$project/$project.csproj" -c Release --no-build --no-restore -o "$work/empty" \
        -p:PackageVersion=1.1.0 "-p:MauveGovernanceChangelogPath=$work/changelog-empty.md" --verbosity quiet >"$work/empty.log" 2>&1; then
        echo "$project unexpectedly accepted an empty changelog section." >&2
        exit 1
    fi
    grep -q "is empty" "$work/empty.log"
done
python3 - "$work/special" <<'PY'
import pathlib
import sys
import xml.etree.ElementTree as ET
import zipfile

expected = """### Fixed

- Quotes "x" and 'y', ampersands &, XML <tag>, percent %, equals = and semicolon ; are preserved.
- CDATA terminator ]]> and dollar $ are preserved."""
for package in ("Mauve.Cli", "Mauve.Cli.Generators"):
    with zipfile.ZipFile(pathlib.Path(sys.argv[1]) / f"{package}.1.1.0.nupkg") as archive:
        nuspec = next(name for name in archive.namelist() if name.endswith(".nuspec"))
        metadata = ET.fromstring(archive.read(nuspec))
        value = next((element.text for element in metadata.iter() if element.tag.endswith("}releaseNotes")), None)
    if value != expected:
        raise SystemExit(f"{package} did not preserve release notes punctuation")
PY

jq --arg version "$version" \
    '(.packages[].dependencies[]? | select(.version == "[$VERSION]") | .version) = ("[" + $version + "]")' \
    eng/package-manifest.json > "$work/package-manifest.json"
dotnet tool run governance -- maintainer packages verify "$output" \
    "$version" "$work/package-manifest.json"

cat >"$work/NuGet.Config" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<configuration><packageSources><clear /><add key="local" value="$output" /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources></configuration>
EOF
printf '<Project />\n' >"$work/Directory.Build.props"
printf '<Project />\n' >"$work/Directory.Packages.props"
for framework in net10.0 net11.0; do
    for kind in runtime declarative; do
        mkdir "$work/$kind-$framework"
        package="Mauve.Cli"
        if [[ "$kind" == declarative ]]; then
            package="Mauve.Cli.Generators"
            cp examples/01-Hello/Declarative/Program.cs "$work/$kind-$framework/Program.cs"
        else
            cat >"$work/$kind-$framework/Program.cs" <<'EOF'
using Mauve.Cli.Definitions;
CommandModel.Create(new CommandBuilder("hello"));
System.Console.WriteLine("Runtime OK");
EOF
        fi
        cat >"$work/$kind-$framework/Consumer.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>$framework</TargetFramework></PropertyGroup>
  <ItemGroup><PackageReference Include="$package" Version="[$version]" /></ItemGroup>
</Project>
EOF
        dotnet restore "$work/$kind-$framework/Consumer.csproj" --configfile "$work/NuGet.Config" \
            --packages "$work/packages"
        dotnet build "$work/$kind-$framework/Consumer.csproj" -c Release --no-restore
        result="$(dotnet run --project "$work/$kind-$framework/Consumer.csproj" -c Release --no-build --no-restore)"
        expected="Runtime OK"
        if [[ "$kind" == declarative ]]; then expected="Hello, world!"; fi
        if [[ "$result" != "$expected" ]]; then
            echo "$kind consumer for $framework returned unexpected output: $result" >&2
            exit 1
        fi
    done
done
echo "Package layout and both consumer paths verified for $version."

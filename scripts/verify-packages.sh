#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
version="${1:-1.0.0-local.1}"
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

jq --arg version "$version" \
    '(.packages[].dependencies[]? | select(.version == "[$VERSION]") | .version) = ("[" + $version + "]")' \
    eng/package-manifest.json > "$work/package-manifest.json"
dotnet tool run governance -- verify-packages --directory "$output" \
    --version "$version" --manifest "$work/package-manifest.json"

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

#!/bin/sh
# Builds the tool the first time (or when its source changes) and runs it.
HERE=$(cd "$(dirname "$0")" && pwd)
OUT=$(dotnet build "$HERE/cli/tmodlab.csproj" -c Release -v q -nologo -clp:ErrorsOnly 2>&1) || { echo "$OUT" >&2; exit 4; }
exec dotnet "$HERE/cli/bin/Release/net8.0/tmodlab.dll" "$@"

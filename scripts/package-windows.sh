#!/usr/bin/env bash
# The zip a release gives to who installs DataRelay on Windows: the program as
# published, with the script that removes it, and beside it the one that
# installs it. Runs on Windows, in Git Bash.
#
# Usage: scripts/package-windows.sh <folder>
#        writes <folder>/DataRelay-<version>-win-x64.zip and prints its path

set -euo pipefail
out="${1:?usage: scripts/package-windows.sh <folder>}"
mkdir -p "$out"
out="$(cd "$out" && pwd)"
cd "$(dirname "$0")/.."
export DOTNET_CLI_UI_LANGUAGE=en DOTNET_NOLOGO=1

version="$(dotnet msbuild src/DataRelay.WebStudio -getProperty:Version)"
name="DataRelay-$version-win-x64"
work="$(mktemp -d "${TMPDIR:-/tmp}/datarelay-package.XXXXXX")"
trap 'rm -rf "$work"' EXIT

dotnet publish src/DataRelay.WebStudio -c Release -r win-x64 -o "$(cygpath -w "$work/$name/program")" >&2

# Installed with the program, so that it is still there when the zip is not.
cp scripts/uninstall-service.ps1 "$work/$name/program/"
cp scripts/install-service.ps1 "$work/$name/"
cat >"$work/$name/INSTALL.txt" <<END
DataRelay $version for Windows (x64)

1. Install the ASP.NET Core Runtime 11 (x64):
   https://dotnet.microsoft.com/download/dotnet/11.0
2. In a PowerShell opened as administrator, in this folder:
   powershell -ExecutionPolicy Bypass -File .\install-service.ps1
3. Open http://localhost:5100 on this computer.

The same command updates an installation. The guide, settings and removal
included:
https://github.com/Neolympia/DataRelay/blob/v$version/docs/windows-service.md
END

# Windows' own tar, which writes zip files: Git Bash brings no zip.
rm -f "$out/$name.zip"
"$(cygpath "$WINDIR")/System32/tar.exe" -a -cf "$(cygpath -w "$out/$name.zip")" -C "$(cygpath -w "$work")" "$name"
echo "$out/$name.zip"

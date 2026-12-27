#!/usr/bin/env bash
# Run from any directory. Keep cloud-specific settings local to this process.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."
case "${1:-all}" in
  persistence) filter=(--filter 'FullyQualifiedName~PersistenceTests|FullyQualifiedName~ActivityRetentionTests') ;;
  all) filter=() ;;
  *) echo "Usage: $0 [persistence|all]" >&2; exit 2 ;;
esac
if [[ -x /workspace/.dotnet/dotnet ]]; then
  export DOTNET_ROOT=/workspace/.dotnet DOTNET_CLI_HOME=/workspace/.dotnet-home
  export PATH="$DOTNET_ROOT:$PATH" NUGET_PACKAGES=/workspace/.nuget/packages
  export HOME="$DOTNET_CLI_HOME" XDG_DATA_HOME="$DOTNET_CLI_HOME/.local/share"
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1
command -v dotnet >/dev/null || { echo 'Install the .NET 10 SDK per global.json.' >&2; exit 1; }
command -v python3 >/dev/null || { echo 'Python 3 is required to verify TRX results.' >&2; exit 1; }
dotnet --version
dotnet restore LaptopCare.sln
dotnet build LaptopCare.sln --configuration Release --no-restore
mkdir -p artifacts
results=$(mktemp -d "$PWD/artifacts/portable.XXXXXXXX")
echo "Test results in $results"
dotnet test tests/LaptopCare.UnitTests/LaptopCare.UnitTests.csproj \
  --configuration Release --no-build "${filter[@]}" \
  --results-directory "$results" --logger 'trx;LogFileName=portable.trx'
python3 - "$results/portable.trx" <<'PY'
import sys
import xml.etree.ElementTree as ET

summary = ET.parse(sys.argv[1]).find(".//{*}ResultSummary/{*}Counters")
if summary is None or int(summary.get("passed", 0)) == 0:
    sys.exit("No passing portable tests in this run")
PY

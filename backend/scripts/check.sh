#!/usr/bin/env sh
set -eu
cd "$(dirname "$0")/.."
: "${PINE_TEST_DATABASE:?Set PostgreSQL connection string with CREATEDB permissions}"
mkdir -p TestResults
results=$(mktemp -d TestResults/check.XXXXXX)
dotnet restore Pine.sln
dotnet build Pine.sln -c Release --no-restore
dotnet format Pine.sln --verify-no-changes --no-restore
dotnet test Pine.sln -c Release --no-build --filter Category=Unit \
  --collect:'XPlat Code Coverage' --results-directory "$results/unit"
python3 scripts/check-coverage.py "$results/unit" --unit
dotnet test Pine.sln -c Release --no-build \
  --collect:'XPlat Code Coverage' --results-directory "$results/all"
python3 scripts/check-coverage.py "$results/all"

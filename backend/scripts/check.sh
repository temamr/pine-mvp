#!/usr/bin/env sh
set -eu
cd "$(dirname "$0")/.."
: "${PINE_TEST_DATABASE:?Set PostgreSQL connection string with CREATEDB permissions}"
dotnet restore Pine.sln
dotnet build Pine.sln -c Release --no-restore
dotnet format Pine.sln --verify-no-changes --no-restore
dotnet test Pine.sln -c Release --no-build --collect:'XPlat Code Coverage' --results-directory TestResults
python3 scripts/check-coverage.py TestResults

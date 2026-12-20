#!/usr/bin/env bash
# Tests the packed MCP server as a client gets it: PackedToolTests check the .nupkg and start it with
# `dotnet dnx` from the given folder. Fails if those tests were skipped, so a broken setup cannot pass quietly.
#
# Usage: scripts/mcp-package-test.sh <folder with Mdturin.InvoiceLint.Mcp.<version>.nupkg>
# Needs a Release build of tests/InvoiceLint.Mcp.Tests (it runs with --no-build).
set -euo pipefail

dir="$(cd "${1:?package folder}" && pwd)"
log="$(mktemp)"
INVOICELINT_MCP_PACKAGE_DIR="$dir" dotnet test --project tests/InvoiceLint.Mcp.Tests -c Release --no-build \
  --filter-class "*PackedToolTests" | tee "$log"
grep -q "succeeded: 2" "$log" || { echo "PackedToolTests did not both run and pass"; exit 1; }

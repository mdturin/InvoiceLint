#!/usr/bin/env bash
# Runs the KoSIT validator (the reference implementation) over the parity corpus and writes
# its reports to artifacts/kosit/<corpus-dir>/<file>-report.xml. Needs Java 11+.
#
# Usage: scripts/kosit-oracle.sh            (uses $JAVA, else java on PATH)
set -euo pipefail

VERSION="1.6.3"
JAR_SHA256="799e64befca97d4080e03608c80b85dd5a5ecc5f4ae4f35d1116ec2855b9a7c9"
JAR_URL="https://repo1.maven.org/maven2/org/kosit/validator/${VERSION}/validator-${VERSION}-standalone.jar"
RULES_ZIP="rules/xrechnung-3.0.2-validator-configuration-2026-08-31.zip"

root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"
java_bin="${JAVA:-java}"
tools="artifacts/tools"
jar="$tools/validator-${VERSION}-standalone.jar"
rules="$tools/rules"
out="artifacts/kosit"

mkdir -p "$tools"
if [ ! -f "$jar" ]; then
  curl -fsSL -o "$jar" "$JAR_URL"
fi
actual="$(sha256sum "$jar" | cut -d' ' -f1)"
if [ "$actual" != "$JAR_SHA256" ]; then
  echo "KoSIT validator jar hash mismatch: $actual" >&2
  exit 1
fi

rm -rf "$rules" "$out"
mkdir -p "$rules" "$out"
unzip -q "$RULES_ZIP" -d "$rules"

run_dir() {
  local src="$1" dest="$2"
  mkdir -p "$out/$dest"
  # The validator exits non-zero when any document is rejected; that is expected here.
  "$java_bin" -jar "$jar" -s "$rules/scenarios.xml" -r "$rules" -o "$out/$dest" "$src"/*.xml > "$out/$dest.log" 2>&1 || true
  local count
  count="$(find "$out/$dest" -name '*-report.xml' | wc -l)"
  echo "$dest: $count reports"
}

for dir in business-cases/standard business-cases/extension technical-cases/cius technical-cases/cvd; do
  run_dir "tests/corpus/kosit/$dir" "kosit/$dir"
done
run_dir "tests/corpus/generated" "generated"

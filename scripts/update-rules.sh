#!/usr/bin/env bash
# Switches InvoiceLint to another KoSIT XRechnung validator-configuration release.
#
# Usage: scripts/update-rules.sh <release-tag>      e.g. scripts/update-rules.sh v2026-08-31
#
# It downloads the release zip, prints its SHA-256, replaces rules/*.zip, and updates the
# pinned hash and version everywhere they appear. Then regenerate the KoSIT oracle reports
# and run the parity tests before you commit.
set -euo pipefail

tag="${1:?usage: scripts/update-rules.sh <release-tag>}"
repo="itplr-kosit/validator-configuration-xrechnung"
root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"

url="$(curl -fsSL "https://api.github.com/repos/$repo/releases/tags/$tag" \
  | grep -o '"browser_download_url": *"[^"]*validator-configuration[^"]*\.zip"' \
  | head -1 | sed 's/.*"\(https[^"]*\)"/\1/')"
if [ -z "$url" ]; then
  echo "No validator-configuration zip found in release $tag" >&2
  exit 1
fi
new_zip="$(basename "$url")"                      # xrechnung-3.0.2-validator-configuration-2026-08-31.zip
new_version="$(echo "$new_zip" | sed -E 's/^(xrechnung-[0-9.]+)-validator-configuration-([0-9-]+)\.zip$/\1-\2/')"
old_zip="$(basename "$(ls rules/*.zip)")"
old_sha="$(grep -o 'ExpectedSha256 = "[0-9a-f]*"' src/InvoiceLint.Core/Rules/RulePack.cs | cut -d'"' -f2)"
old_version="$(grep -o 'DefaultVersion = "[^"]*"' src/InvoiceLint.Core/Rules/RulePack.cs | cut -d'"' -f2)"

tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
curl -fsSL -o "$tmp/$new_zip" "$url"
new_sha="$(sha256sum "$tmp/$new_zip" | cut -d' ' -f1)"
echo "Release:  $tag"
echo "File:     $new_zip"
echo "SHA-256:  $new_sha"
echo "Version:  $new_version"

if [ "$old_zip" != "$new_zip" ]; then
  git rm -q "rules/$old_zip"
fi
cp "$tmp/$new_zip" "rules/$new_zip"

# Every live file that names the zip, its hash or the version string. docs/ and the
# changelog are history (benchmarks were measured with the old pack), so they stay as they are.
literal() { printf '%s' "$1" | sed 's/[.[\*^$/]/\\&/g'; }
mapfile -t files < <(git grep -l -F -e "$old_zip" -e "$old_sha" -e "$old_version" -- \
  ':!rules' ':!tests/corpus' ':!docs' ':!CHANGELOG.md' ':!scripts/update-rules.sh' || true)
for f in "${files[@]}"; do
  sed -i -e "s/$(literal "$old_zip")/$new_zip/g" -e "s/$old_sha/$new_sha/g" -e "s/$(literal "$old_version")/$new_version/g" "$f"
done
printf 'Updated:  %s\n' "${files[@]}"

cat <<NEXT

Next:
  1. scripts/kosit-oracle.sh                      (regenerate the KoSIT reference reports)
  2. dotnet test --solution InvoiceLint.slnx      (unit, CLI and parity tests)
  3. Check KoSIT's release notes for new or changed rules; update hints.en.json if needed.
  4. Add a CHANGELOG entry and commit.
NEXT

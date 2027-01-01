#!/usr/bin/env bash
# Publishes the Release build and packages the mod into dist/<id>-<version>.zip
set -euo pipefail

cd "$(dirname "$0")/.."

echo "==> Publishing Release build..."
dotnet publish NegativeHealth.csproj -c Release

version=$(grep -o '"version": *"[^"]*"' NegativeHealth.json | head -1 | sed 's/.*"version": *"//; s/"$//' || true)
version=${version:-unknown}

mods_dir="/mnt/Data/SteamLibrary/steamapps/common/Slay the Spire 2/mods/NegativeHealth"
stage_dir="dist/staging"
zip_path="dist/NegativeHealth-${version}.zip"

echo "==> Packaging ${zip_path}..."
rm -rf dist
mkdir -p "$stage_dir/NegativeHealth"
cp "$mods_dir/NegativeHealth.dll" "$mods_dir/NegativeHealth.pck" "$mods_dir/NegativeHealth.json" "$stage_dir/NegativeHealth/"

if command -v zip >/dev/null 2>&1; then
    (cd "$stage_dir" && zip -rq -9 "../../${zip_path}" NegativeHealth)
else
    python3 - "$zip_path" "$stage_dir" <<'PY'
import os, shutil, sys
zip_path, stage = sys.argv[1], sys.argv[2]
base = os.path.splitext(os.path.abspath(zip_path))[0]
shutil.make_archive(base, "zip", stage, "NegativeHealth")
PY
fi

rm -rf "$stage_dir"

echo "==> Created ${zip_path}:"
ls -la "$zip_path"
sha256sum "$zip_path"
unzip -l "$zip_path" 2>/dev/null || true

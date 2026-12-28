#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DIST="$ROOT/dist"
PUBLISH="$DIST/publish"
CERT_DIR="$ROOT/packaging/certs"
CONFIG="${CONFIG:-Release}"

rm -rf "$PUBLISH"
mkdir -p "$PUBLISH" "$DIST" "$CERT_DIR"

export VSTEST_CONNECTION_TIMEOUT="${VSTEST_CONNECTION_TIMEOUT:-180}"
dotnet test "$ROOT/tests/WinDevManage.Tests/WinDevManage.Tests.csproj" -c "$CONFIG" --nologo

dotnet publish "$ROOT/src/WinDevManage.App/WinDevManage.App.csproj" \
  -c "$CONFIG" -r win-x64 --self-contained true \
  -p:PublishSingleFile=false \
  -o "$PUBLISH"

dotnet publish "$ROOT/src/WinDevManage.Helper/WinDevManage.Helper.csproj" \
  -c "$CONFIG" -r win-x64 --self-contained true \
  -p:PublishSingleFile=false \
  -o "$DIST/helper-publish"

cp -f "$DIST/helper-publish/WinDevManage.Helper.exe" "$PUBLISH/"
# ヘルパーは自己完結のランタイムをアプリ側と共有する。不足 DLL があれば上書きコピーする。
cp -n "$DIST/helper-publish/"*.dll "$PUBLISH/" 2>/dev/null || true

if [[ ! -f "$CERT_DIR/dev-signing.pfx" ]]; then
  openssl req -x509 -newkey rsa:2048 -sha256 -days 825 -nodes \
    -subj "/CN=WinDevManage Development Signing/O=win_dev_manage" \
    -keyout "$CERT_DIR/dev-signing.key" \
    -out "$CERT_DIR/dev-signing.crt"
  openssl pkcs12 -export -inkey "$CERT_DIR/dev-signing.key" -in "$CERT_DIR/dev-signing.crt" \
    -out "$CERT_DIR/dev-signing.pfx" -passout pass:windevmanage
fi

if command -v osslsigncode >/dev/null 2>&1; then
  osslsigncode sign -pkcs12 "$CERT_DIR/dev-signing.pfx" -pass windevmanage \
    -n "WinDevManage.Helper" -in "$PUBLISH/WinDevManage.Helper.exe" -out "$PUBLISH/WinDevManage.Helper.signed.exe"
  mv -f "$PUBLISH/WinDevManage.Helper.signed.exe" "$PUBLISH/WinDevManage.Helper.exe"
  osslsigncode sign -pkcs12 "$CERT_DIR/dev-signing.pfx" -pass windevmanage \
    -n "WinDevManage" -in "$PUBLISH/WinDevManage.exe" -out "$PUBLISH/WinDevManage.signed.exe"
  mv -f "$PUBLISH/WinDevManage.signed.exe" "$PUBLISH/WinDevManage.exe"
fi

makensis "$ROOT/packaging/windevmanage.nsi"

if command -v osslsigncode >/dev/null 2>&1; then
  osslsigncode sign -pkcs12 "$CERT_DIR/dev-signing.pfx" -pass windevmanage \
    -n "WinDevManage Setup" -in "$DIST/WinDevManage-Setup-x64.exe" -out "$DIST/WinDevManage-Setup-x64.signed.exe"
  mv -f "$DIST/WinDevManage-Setup-x64.signed.exe" "$DIST/WinDevManage-Setup-x64.exe"
fi

echo "Installer: $DIST/WinDevManage-Setup-x64.exe"
ls -lh "$DIST/WinDevManage-Setup-x64.exe"

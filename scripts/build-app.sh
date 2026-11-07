#!/usr/bin/env bash
# Builds build/Brim.app from source.
#   ./scripts/build-app.sh            build only
#   ./scripts/build-app.sh --install  build, copy to /Applications and open
#   SIGN_ID="Your Cert" ./scripts/build-app.sh   sign with a real identity instead of ad-hoc
set -euo pipefail
cd "$(dirname "$0")/.."

echo "→ Compiling (release, arm64)…"
swift build -c release --arch arm64
BIN="$(swift build -c release --arch arm64 --show-bin-path)/Brim"

APP="build/Brim.app"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN" "$APP/Contents/MacOS/Brim"
cp Resources/Info.plist "$APP/Contents/Info.plist"

echo "→ Signing (${SIGN_ID:-ad-hoc})…"
codesign --force --sign "${SIGN_ID:--}" "$APP"

echo "✓ Built $APP"

if [[ "${1:-}" == "--install" ]]; then
  pkill -x Brim 2>/dev/null || true
  rm -rf /Applications/Brim.app
  cp -R "$APP" /Applications/Brim.app
  open /Applications/Brim.app
  echo "✓ Installed to /Applications and launched"
fi

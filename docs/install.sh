#!/bin/bash
# Brim installer — https://github.com/joelgjojo/brim
#   curl -fsSL https://joelgjojo.github.io/brim/install.sh | bash
#
# Downloads the latest Brim.zip from GitHub Releases, installs Brim.app into
# /Applications (or ~/Applications if that isn't writable) and opens it.
# Files fetched with curl aren't quarantined, so macOS doesn't show the
# "can't verify" warning that browser downloads of un-notarized apps get.
set -euo pipefail

URL="https://github.com/joelgjojo/brim/releases/latest/download/Brim.zip"
DEST="${BRIM_INSTALL_DIR:-/Applications}"

say() { printf '\033[1;32m→\033[0m %s\n' "$1"; }
die() { printf '\033[1;31m✗\033[0m %s\n' "$1" >&2; exit 1; }

[[ "$(uname -s)" == "Darwin" ]] || die "Brim is a macOS app."
[[ "$(uname -m)" == "arm64" ]] || die "Brim needs an Apple silicon Mac (M1 or newer)."
major="$(sw_vers -productVersion | cut -d. -f1)"
(( major >= 14 )) || die "Brim needs macOS 14 Sonoma or later (you have $(sw_vers -productVersion))."

if [[ ! -w "$DEST" ]]; then
  DEST="$HOME/Applications"
  mkdir -p "$DEST"
fi

TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT

say "Downloading the latest Brim…"
curl -fsSL "$URL" -o "$TMP/Brim.zip" || die "Download failed. Check your connection, or grab it from https://github.com/joelgjojo/brim/releases"
ditto -x -k "$TMP/Brim.zip" "$TMP" || die "Couldn't unzip Brim.zip."
[[ -d "$TMP/Brim.app" ]] || die "Brim.app wasn't in the download."

if pgrep -x Brim >/dev/null; then
  say "Quitting the running Brim…"
  pkill -x Brim || true
  sleep 1
fi

say "Installing to $DEST/Brim.app…"
rm -rf "$DEST/Brim.app"
ditto "$TMP/Brim.app" "$DEST/Brim.app"
xattr -dr com.apple.quarantine "$DEST/Brim.app" 2>/dev/null || true

if [[ -z "${BRIM_NO_OPEN:-}" ]]; then
  open "$DEST/Brim.app"
fi

say "Done! Brim is in your menu bar."
cat <<'EOF'

  One last step: allow Accessibility so Brim can see edge clicks.
  System Settings → Privacy & Security → Accessibility → turn on Brim.

  Updating from an older Brim? Remove it from that list with – and add it
  again — each build has a new signature, so macOS forgets the old one.

EOF

#!/bin/bash
# Brim for Linux installer (beta) — https://github.com/joelgjojo/brim
#   curl -fsSL https://joelgjojo.github.io/brim/install-linux.sh | bash
#
# What it does:
#   1. downloads brim.py (one Python file, no dependencies) to ~/.local/share/brim
#   2. with sudo, adds /etc/udev/rules.d/70-brim.rules so the logged-in user can read
#      *touchpads* (not keyboards) and create virtual input devices (/dev/uinput) — the same
#      approach Steam uses for controllers — and loads the uinput module at boot
#   3. starts Brim now and at every login (~/.config/autostart/brim.desktop)
set -euo pipefail

say() { printf '\033[1;32m→\033[0m %s\n' "$1"; }
die() { printf '\033[1;31m✗\033[0m %s\n' "$1" >&2; exit 1; }

[[ "$(uname -s)" == "Linux" ]] || die "This installer is for Linux. Mac/Windows: https://joelgjojo.github.io/brim"
command -v python3 >/dev/null || die "Brim needs python3 (install it with your package manager)."
python3 -c 'import sys; sys.exit(sys.version_info < (3, 8))' || die "Brim needs Python 3.8 or newer."

APP="$HOME/.local/share/brim"
BIN="$HOME/.local/bin"
mkdir -p "$APP" "$BIN" "$HOME/.config/autostart"

say "Finding the latest Brim for Linux…"
TAG="$(curl -fsSL 'https://api.github.com/repos/joelgjojo/brim/releases?per_page=30' 2>/dev/null \
      | grep -o '"tag_name": *"linux-v[^"]*"' | head -1 | sed 's/.*"\(linux-v[^"]*\)"/\1/' || true)"
if [[ -n "$TAG" ]]; then
  URL="https://github.com/joelgjojo/brim/releases/download/$TAG/brim.py"
else
  TAG="main"
  URL="https://raw.githubusercontent.com/joelgjojo/brim/main/linux/brim.py"
fi
say "Downloading Brim ($TAG)…"
curl -fsSL "$URL" -o "$APP/brim.py.new" || die "Download failed. Check your connection."
python3 -m py_compile "$APP/brim.py.new" 2>/dev/null || die "The download looks broken; try again."
mv "$APP/brim.py.new" "$APP/brim.py"
chmod +x "$APP/brim.py"
ln -sf "$APP/brim.py" "$BIN/brim"

RULES=/etc/udev/rules.d/70-brim.rules
if [[ ! -f "$RULES" ]]; then
  say "Brim needs access to your touchpad and to /dev/uinput. This asks for your password once."
  sudo tee "$RULES" >/dev/null <<'EOF'
# Brim (https://github.com/joelgjojo/brim): let the logged-in user read touchpads
# and create virtual input devices. Keyboards stay private.
KERNEL=="uinput", SUBSYSTEM=="misc", TAG+="uaccess", OPTIONS+="static_node=uinput"
SUBSYSTEM=="input", KERNEL=="event*", ENV{ID_INPUT_TOUCHPAD}=="1", TAG+="uaccess"
EOF
  echo uinput | sudo tee /etc/modules-load.d/brim.conf >/dev/null
  sudo modprobe uinput || true
  sudo udevadm control --reload-rules
  sudo udevadm trigger --subsystem-match=misc --subsystem-match=input --action=change
  sleep 1
fi

cat > "$HOME/.config/autostart/brim.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=Brim
Comment=Edge controls for your touchpad
Exec=$APP/brim.py
X-GNOME-Autostart-enabled=true
NoDisplay=true
EOF

say "Starting Brim…"
pkill -f "$APP/brim.py" 2>/dev/null || true
sleep 0.5
nohup "$APP/brim.py" >/dev/null 2>&1 &
sleep 2

LOG="${XDG_STATE_HOME:-$HOME/.local/state}/brim/brim.log"
if pgrep -f "$APP/brim.py" >/dev/null && [[ -w /dev/uinput ]]; then
  say "Done! Brim is running: $(tail -1 "$LOG" 2>/dev/null | cut -c21-)"
else
  printf '\033[1;33m!\033[0m %s\n' "Brim is installed but couldn't start yet. Log out and back in (or reboot) once, then it starts by itself."
  [[ -f "$LOG" ]] && tail -3 "$LOG"
fi
cat <<EOF

  Click and slide on the right edge for volume, left for brightness, bottom to seek.
  Settings: ~/.config/brim/config.json   then:  pkill -HUP -f brim.py   (reload)
  Log:      $LOG
  Uninstall: pkill -f brim.py; rm -rf $APP $BIN/brim ~/.config/autostart/brim.desktop
             sudo rm $RULES /etc/modules-load.d/brim.conf

EOF

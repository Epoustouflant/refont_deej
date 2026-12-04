#!/usr/bin/env bash
# Builds deej·studio and installs it for the current user (no sudo needed):
#   - app:       ~/.local/opt/DeejControl/ (self-contained, ReadyToRun — no .NET runtime needed)
#   - menu:      ~/.local/share/applications/deejcontrol.desktop
#   - autostart: ~/.config/autostart/deejcontrol.desktop  (starts in the tray at login)
#
#   scripts/install-linux.sh              build + install (re-run to update)
#   scripts/install-linux.sh --uninstall  remove everything above (config.json is kept)
#
# The installed app then updates itself from the GitHub releases published on every merge
# to main (see AppUpdater). Its version is the commit count of the checkout it was built from,
# so a build from a branch ahead of main is kept until main catches up.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
APP_DIR="$HOME/.local/opt/DeejControl"
MENU_FILE="$HOME/.local/share/applications/deejcontrol.desktop"
AUTOSTART_FILE="${XDG_CONFIG_HOME:-$HOME/.config}/autostart/deejcontrol.desktop"
ICON_FILE="$HOME/.local/share/icons/hicolor/256x256/apps/deejcontrol.png"

stop_running() {
  # Exact process name only: a `pkill -f` pattern would also match this very shell.
  if pkill -x DeejControl 2>/dev/null; then
    for _ in $(seq 1 20); do pgrep -x DeejControl >/dev/null || break; sleep 0.1; done
  fi
}

if [[ "${1:-}" == "--uninstall" ]]; then
  stop_running
  rm -rf "$APP_DIR"
  rm -f "$MENU_FILE" "$AUTOSTART_FILE" "$ICON_FILE"
  echo "[deej] Uninstalled. Config left in ${XDG_CONFIG_HOME:-$HOME/.config}/DeejControl/"
  exit 0
fi

# dotnet may be installed per-user (dotnet-install.sh) without being on PATH.
DOTNET="$(command -v dotnet || true)"
[[ -z "$DOTNET" && -x "$HOME/.dotnet/dotnet" ]] && DOTNET="$HOME/.dotnet/dotnet" && export DOTNET_ROOT="$HOME/.dotnet"
if [[ -z "$DOTNET" ]]; then
  echo "[deej] .NET 10 SDK not found. Install it with:"
  echo "       curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0"
  exit 1
fi

command -v pactl >/dev/null || echo "[deej] Warning: 'pactl' missing — sudo apt install pulseaudio-utils"
id -nG "$USER" | grep -qw dialout || echo "[deej] Warning: not in 'dialout' — sudo usermod -aG dialout \"$USER\" then re-login"

BUILD_DIR="$(mktemp -d)"
trap 'rm -rf "$BUILD_DIR"' EXIT
"$DOTNET" publish "$ROOT/src/DeejControl.App/DeejControl.App.csproj" \
  -c Release -f net10.0 -r linux-x64 --self-contained true -p:DeejAutoUpdate=true -o "$BUILD_DIR" --nologo

stop_running
rm -rf "$APP_DIR"
mkdir -p "$APP_DIR" "$(dirname "$MENU_FILE")" "$(dirname "$AUTOSTART_FILE")" "$(dirname "$ICON_FILE")"
cp -a "$BUILD_DIR/." "$APP_DIR/"
chmod +x "$APP_DIR/DeejControl"
cp "$ROOT/src/DeejControl.App/Assets/icon.png" "$ICON_FILE"

# Menu entry: opens the window (or brings up the already-running tray instance).
cat > "$MENU_FILE" <<EOF
[Desktop Entry]
Type=Application
Name=deej·studio
Comment=Arduino volume mixer
Exec=$APP_DIR/DeejControl
Icon=deejcontrol
Terminal=false
Categories=AudioVideo;Audio;Mixer;
StartupWMClass=DeejControl
EOF

# Login autostart: straight to the tray, no window.
cat > "$AUTOSTART_FILE" <<EOF
[Desktop Entry]
Type=Application
Name=deej·studio
Comment=Arduino volume mixer (tray)
Exec=$APP_DIR/DeejControl --minimized
Icon=deejcontrol
Terminal=false
X-GNOME-Autostart-enabled=true
X-GNOME-Autostart-Delay=0
EOF

command -v update-desktop-database >/dev/null && update-desktop-database "$(dirname "$MENU_FILE")" 2>/dev/null || true

# Start it now (detached) so there's no need to log out and back in.
setsid "$APP_DIR/DeejControl" --minimized >/dev/null 2>&1 < /dev/null &

echo "[deej] Installed to $APP_DIR — running in the tray, and will start at every login."

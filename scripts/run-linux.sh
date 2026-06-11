#!/usr/bin/env bash
# Launcher for deej·studio on Linux. Place next to the DeejControl binary
# (publish-linux.ps1 copies it into dist/linux-x64 as run.sh).
set -euo pipefail
cd "$(dirname "$0")"

# 1. pactl (PulseAudio / PipeWire control) — required for volume control.
if ! command -v pactl >/dev/null 2>&1; then
  echo "[deej] 'pactl' not found — audio control needs it."
  echo "       Install: sudo apt install pulseaudio-utils   (works with PulseAudio and PipeWire)"
  echo "[deej] Continuing — the UI/serial will run, but volume control won't work yet."
fi

# 2. Serial port permissions — the user must be in the 'dialout' group.
if ! id -nG "$USER" 2>/dev/null | grep -qw dialout; then
  echo "[deej] You are not in the 'dialout' group; opening the serial port may fail."
  echo "       Fix: sudo usermod -aG dialout \"$USER\"   then log out and back in."
fi

# 3. Ensure the binary is executable (copying/unzipping can drop the +x bit).
chmod +x ./DeejControl 2>/dev/null || true

exec ./DeejControl "$@"

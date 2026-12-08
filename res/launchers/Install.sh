#!/bin/sh
# WhisperX Lite installer for Linux: run   ./Install.sh   in a terminal.
cd "$(dirname "$0")" || exit 1
chmod +x ./wxl-setup
exec ./wxl-setup install "$@"

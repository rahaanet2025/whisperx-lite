#!/bin/bash
# WhisperX Lite installer for macOS: double-click this file.
# (If macOS says it is from an unidentified developer: right-click it, choose Open, then Open.)
cd "$(dirname "$0")" || exit 1
xattr -dr com.apple.quarantine . 2>/dev/null
chmod +x ./wxl-setup
./wxl-setup install "$@"
echo
read -r -p "Press Enter to close this window…" _

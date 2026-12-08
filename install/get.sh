#!/usr/bin/env bash
# WhisperX Lite — one-line installer for macOS and Linux.
#
#   curl -fsSL https://raw.githubusercontent.com/rahaanet2025/whisperx-lite/main/install/get.sh | bash
#
# What it does, step by step (nothing else):
#   1. works out your system (macOS or Linux, Intel/AMD or ARM);
#   2. downloads the matching package from the project's GitHub Releases page;
#   3. unpacks it into a temporary folder;
#   4. starts the installer (wxl-setup), which explains every step before doing it.
# Nothing is sent anywhere; no administrator password is needed.
set -euo pipefail

REPO="rahaanet2025/whisperx-lite"
say()  { printf '\033[1;36m==>\033[0m %s\n' "$*"; }
fail() { printf '\033[1;31mError:\033[0m %s\n' "$*" >&2; exit 1; }

case "$(uname -s)" in
  Darwin) os=macos ;;
  Linux)  os=linux ;;
  *) fail "This script is for macOS and Linux. On Windows use the PowerShell line from the README." ;;
esac
case "$(uname -m)" in
  x86_64|amd64)  arch=x64 ;;
  arm64|aarch64) arch=arm64 ;;
  *) fail "Unsupported processor: $(uname -m)" ;;
esac
# A Mac with Apple Silicon may run this script under Rosetta; prefer the native build.
if [ "$os" = macos ] && [ "$arch" = x64 ] && [ "$(sysctl -n hw.optional.arm64 2>/dev/null || echo 0)" = 1 ]; then arch=arm64; fi

name="WhisperX-Lite-$os-$arch.tar.gz"
url="https://github.com/$REPO/releases/latest/download/$name"
tmp="$(mktemp -d "${TMPDIR:-/tmp}/wxl.XXXXXX")"
trap 'rm -rf "$tmp"' EXIT

say "Your system: $os ($arch)"
say "Downloading $name (about 60 MB) from GitHub Releases…"
if command -v curl >/dev/null 2>&1; then
  curl -fL --retry 5 --retry-delay 3 -C - --progress-bar -o "$tmp/$name" "$url" || fail "Download failed. Check your connection (or VPN) and run the line again."
elif command -v wget >/dev/null 2>&1; then
  wget -c -q --show-progress -O "$tmp/$name" "$url" || fail "Download failed. Check your connection (or VPN) and run the line again."
else
  fail "Neither curl nor wget is installed."
fi

say "Unpacking…"
mkdir -p "$tmp/pkg"
tar -xzf "$tmp/$name" -C "$tmp/pkg"
pkg="$(find "$tmp/pkg" -maxdepth 2 -name wxl-setup -type f | head -n 1)"
[ -n "$pkg" ] || fail "The package looks incomplete (wxl-setup not found)."
chmod +x "$pkg"
# Files fetched by curl are not quarantined, but be safe on macOS.
[ "$os" = macos ] && xattr -dr com.apple.quarantine "$tmp/pkg" 2>/dev/null || true

say "Starting the installer. It explains each step before doing it."
echo
# Read answers from the keyboard even though this script came through a pipe.
if [ -r /dev/tty ]; then
  (cd "$(dirname "$pkg")" && ./wxl-setup install "$@" </dev/tty)
else
  (cd "$(dirname "$pkg")" && ./wxl-setup install --yes "$@")
fi

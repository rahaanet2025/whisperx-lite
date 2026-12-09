**2.0.1:** fixes the Windows installer stopping after "Speech engine: already installed" on some PCs (mostly with an NVIDIA card). Just run the installer again; nothing is downloaded twice.

**Download the file for your system**, unpack it, and run the installer inside
(`Install.bat` on Windows, right-click → Open on `Install.command` on macOS,
`./Install.sh` on Linux). Or use the one-line commands in the README.

| System | File |
|---|---|
| Windows (most PCs) | `WhisperX-Lite-windows-x64.zip` |
| Windows on ARM | `WhisperX-Lite-windows-arm64.zip` |
| Mac with Apple Silicon (M1–M4) | `WhisperX-Lite-macos-arm64.tar.gz` |
| Mac with Intel | `WhisperX-Lite-macos-x64.tar.gz` |
| Linux (most PCs) | `WhisperX-Lite-linux-x64.tar.gz` |
| Linux on ARM | `WhisperX-Lite-linux-arm64.tar.gz` |

The installer downloads the engines and models it needs and explains every step.
An existing installation is updated in place: settings, models and your word list are kept.

`SHA256SUMS.txt` lists the checksums of the downloads. Full instructions:
[English](README.md) · [فارسی](README.fa.md) · [Türkçe](README.tr.md)

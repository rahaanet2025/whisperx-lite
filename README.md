# WhisperX Lite

**English** · [فارسی](README.fa.md) · [Türkçe](README.tr.md)

Subtitles for your videos, made on your own computer. Drop in videos or audio,
press **Start**, and get `.srt` subtitles — in Persian, English or Turkish —
with an optional translation into the other two languages.

* **Private.** Everything runs on your computer. No account, no upload, no
  cloud service. The internet is only used to download the programs and models once.
* **Accurate.** Uses models tuned for each language (Persian, English, Turkish), a
  speech detector so music and silence are skipped, and your own word list to fix
  the terms your subject uses.
* **Fast.** Uses your graphics card when it can: NVIDIA (CUDA) on Windows,
  Apple Silicon (Metal) on Mac, Vulkan on Linux — and the processor otherwise.
* **Windows, macOS and Linux**, Intel/AMD and ARM.

![WhisperX Lite](https://raw.githubusercontent.com/rahaanet2025/whisperx-lite/ci-logs/screens/main-en-light.png)

<details>
<summary>More screenshots (dark, Persian, Turkish)</summary>

![Dark](https://raw.githubusercontent.com/rahaanet2025/whisperx-lite/ci-logs/screens/main-en-dark.png)
![Persian](https://raw.githubusercontent.com/rahaanet2025/whisperx-lite/ci-logs/screens/main-fa-light.png)
![Turkish](https://raw.githubusercontent.com/rahaanet2025/whisperx-lite/ci-logs/screens/main-tr-dark.png)

</details>

---

## Contents

1. [Install](#install)
2. [What the installer does](#what-the-installer-does)
3. [Using the app](#using-the-app)
4. [Models](#models)
5. [Your word list](#your-word-list)
6. [Command line](#command-line)
7. [Updating, adding models, uninstalling](#updating-adding-models-uninstalling)
8. [Where things are kept](#where-things-are-kept)
9. [Privacy](#privacy)
10. [Troubleshooting](#troubleshooting)
11. [Building from source](#building-from-source)
12. [Credits and licences](#credits-and-licences)

---

## Install

You need about **10 GB** of free disk space for the recommended models (less if you
pick fewer), and an internet connection during installation.

### Windows (10 or 11, x64 or ARM64)

**Option A — download:**

1. Open the [latest release](https://github.com/rahaanet2025/whisperx-lite/releases/latest)
   and download `WhisperX-Lite-windows-x64.zip` (or `-windows-arm64.zip` on an ARM laptop).
2. Right-click the zip → **Extract All…**
3. Open the extracted folder and double-click **`Install.bat`**.
   If Windows shows *“Windows protected your PC”*, click **More info → Run anyway**
   (the program is not signed with a paid certificate).

**Option B — one line in PowerShell:**

```powershell
irm https://raw.githubusercontent.com/rahaanet2025/whisperx-lite/main/install/get.ps1 | iex
```

### macOS (12 Monterey or newer, Apple Silicon or Intel)

**Option A — one line in Terminal (easiest):**

```bash
curl -fsSL https://raw.githubusercontent.com/rahaanet2025/whisperx-lite/main/install/get.sh | bash
```

**Option B — download:**

1. Download `WhisperX-Lite-macos-arm64.tar.gz` (Apple Silicon: M1, M2, M3, M4…) or
   `WhisperX-Lite-macos-x64.tar.gz` (Intel Mac) from the
   [latest release](https://github.com/rahaanet2025/whisperx-lite/releases/latest).
2. Double-click it to unpack.
3. In the unpacked folder, **right-click `Install.command` → Open → Open**.
   (A plain double-click is refused the first time because the app is not notarised by Apple.)

The app is placed in your **Applications** folder.

### Linux (x64 or ARM64; glibc 2.35+, e.g. Ubuntu 22.04, Debian 12, Fedora 36 or newer)

```bash
curl -fsSL https://raw.githubusercontent.com/rahaanet2025/whisperx-lite/main/install/get.sh | bash
```

Or download `WhisperX-Lite-linux-x64.tar.gz` / `-linux-arm64.tar.gz`, then:

```bash
tar -xzf WhisperX-Lite-linux-x64.tar.gz
cd WhisperX-Lite
./Install.sh
```

For the graphics card to be used, install your Vulkan driver
(`sudo apt install mesa-vulkan-drivers libvulkan1` on Ubuntu/Debian; the NVIDIA
driver already includes it). Without it, the processor is used.

The app appears in your applications menu.

### Automatic installation

All options of the installer can be given on the command line, for example:

```bash
./wxl-setup install --dir ~/WhisperX-Lite --models 1,3,7 --yes
```

`--yes` accepts every recommended answer without asking.

---

## What the installer does

The installer is a text window that explains each step **before** doing it, shows a
progress bar with speed and time left for every download, and can be stopped and
started again at any time — downloads continue where they stopped.

| Step | What happens |
|---|---|
| 1. Your computer | Checks the system, memory, free disk space and graphics card, and picks the fastest engine for it. |
| 2. Folder | Asks where to install. An earlier installation is found and **updated in place** — nothing of yours is overwritten. |
| 3. Word list | Keeps your existing word list, or starts you with an example. |
| 4. Models | Shows the available models with size and memory needs, and ticks the ones that suit your computer. |
| 5. Prerequisites | Windows: Microsoft Visual C++ runtime (if missing). Linux: checks the Vulkan driver. |
| 6. Engines | Downloads whisper.cpp (speech) and llama.cpp (translation) built for your system. |
| 7. ffmpeg | Reads every audio/video format. An ffmpeg already on your computer is reused. |
| 8. Speech detector | Silero VAD, which finds where people speak. |
| 9. The app | Copies the app and creates shortcuts (Start menu + desktop / Applications / applications menu). |
| 10. Models | Downloads the chosen models; converts and compresses them to 8-bit where needed. |
| 11. Test | Runs each engine and model once, so you know everything works before you start. |

Nothing needs administrator rights, except the optional Visual C++ runtime on
Windows, which Windows asks you to approve.

---

## Using the app

1. **Add files** — drag videos, audio or whole folders onto the window, or use the
   **+** button. An `.srt` file is only corrected and translated.
2. **Choose a speech model** — pick the one for the language spoken in the video.
3. **Translate to** (optional) — tick English, Persian and/or Turkish.
4. Press **Start**. Each file shows its progress; the computer is kept awake until the queue is done.

Subtitles are saved next to each video (or in a folder you choose) as
`video.srt`, `video.en.srt`, `video.tr.srt`, …

| Option | What it does |
|---|---|
| Line length | Short / Normal / Long: at most about 5, 8 or 12 seconds per subtitle. |
| Formats | SRT (works everywhere), VTT (web players), TXT (plain text). |
| Fix my words | Corrects misheard words with your word list. **Edit** opens the list. |
| Hint my words to the model | Tells a Persian model which special terms to expect. Turn it off if you see repeated lines. |
| Skip files already done | Files that already have subtitles are skipped; right-click → **Do again** to redo one. |
| Use the graphics card | Much faster when supported; turn off if you see errors. |

Right-click a file for *Show in folder*, *Open subtitle*, *Do again* and *Remove*.
The **appearance** button switches light/dark, the accent colour and the language
of the app (English, فارسی, Türkçe).

---

## Models

| No | Name | Language | Size | Memory | Notes |
|---|---|---|---|---|---|
| 1 | Persian givia turbo | Persian | 3.2 GB download → 0.9 GB | 2 GB | most accurate for Persian |
| 2 | Persian Gholizadeh turbo | Persian | 3.2 GB → 0.9 GB | 2 GB | a second opinion |
| 3 | English TheWhisper turbo | English | 3.2 GB → 0.9 GB | 2 GB | most accurate for English |
| 4 | English Parakeet v3 | English | 0.7 GB | 1.5 GB | very fast |
| 5 | Turkish Whisper large-v3 | Turkish | 3.1 GB → 1.6 GB | 2.5 GB | most accurate for Turkish |
| 6 | Turkish Whisper turbo | Turkish | 0.9 GB | 1.5 GB | faster |
| 7 | Hy-MT3 7B | translation | 5.2 GB | 6.5 GB | best translation |
| 8 | Hy-MT3 1.8B | translation | 1.9 GB | 2.5 GB | lighter translation |

“Memory” is graphics memory when the graphics card is used, otherwise normal memory.
The installer recommends models from what your computer has. You can add or remove
models later (see below). Any other whisper.cpp model works too: put the `.bin` file
in the `models` folder and name it `<Language> <name>.bin`, for example
`Persian my-model.bin`.

---

## Your word list

The word list fixes words that speech models often get wrong — names, technical terms,
the vocabulary of your field. It is **yours**: the installer never replaces it, and it
is not part of this repository (the repository only has a neutral example).

One rule per line:

```text
wrong spelling | another wrong spelling => right text
```

* `=>?` marks a guess: it is still changed, and listed in the log so you can check it.
* A space at the very start or end is written as `\s`.
* Rules are applied from top to bottom; lines starting with `#` are ignored.
* Rules can also turn numbers written in words into digits (`بیست و پنج => ۲۵`).
* Save the file as UTF-8.

Open it with the **Edit** button in the app. To move it to another computer, copy the file
(see [Where things are kept](#where-things-are-kept)); the installer also asks if you
have one to import.

---

## Command line

The installer program doubles as a command-line tool:

```text
wxl-setup install    [--dir DIR] [--models 1,3,7] [--yes]
wxl-setup transcribe [--model NAME] [--translate en,fa,tr] [--out DIR] [--cpu] [--no-fix] FILES...
wxl-setup fix        FILE.srt...            # apply the word list only
wxl-setup convert    HF_FOLDER OUT.bin      # Hugging Face Whisper → whisper.cpp
wxl-setup uninstall  [--all]
wxl-setup selftest
wxl-setup version
```

Example: `wxl-setup transcribe --model "English Parakeet v3" --translate fa ~/Videos/*.mp4`

---

## Updating, adding models, uninstalling

* **Update:** run the installer of a newer release (or the one-line command again).
  It finds your installation and updates only what changed. Settings, models and your
  word list are kept.
* **Add models:** in the app, click **Add or update models…** (it opens the installer).
* **Uninstall:** `wxl-setup uninstall` removes the app, engines and models, and keeps
  your settings and word list; `wxl-setup uninstall --all` removes those too.

---

## Where things are kept

| What | Windows | macOS | Linux |
|---|---|---|---|
| App, engines, models | `%LOCALAPPDATA%\WhisperX-Lite` | `~/WhisperX-Lite` (app in `~/Applications`) | `~/.local/share/whisperx-lite` |
| Settings, word list | `%APPDATA%\WhisperX Lite` | `~/Library/Application Support/WhisperX Lite` | `~/.config/whisperx-lite` |

(You can choose another folder for the app during installation. On Windows, use a
folder name with only English letters, because the speech engine cannot open others.)

---

## Privacy

* Audio, video, subtitles, translations and your word list **never leave your computer**.
* The app makes no network connections at all. The translator runs as a local program
  that only listens on `127.0.0.1` (your own computer).
* The installer downloads only from: GitHub (this project's releases, whisper.cpp,
  llama.cpp, ffmpeg builds), Hugging Face (models), gyan.dev (ffmpeg for Windows) and
  Microsoft (Visual C++ runtime). No analytics, no telemetry.
* The programs are built from this repository by GitHub Actions; the build logs and
  checksums (`SHA256SUMS.txt`) are published with every release.

---

## Troubleshooting

**Downloads fail or are very slow.** Run the installer again — downloads continue where
they stopped. If `huggingface.co` is blocked where you are, use a VPN, or point model
downloads to a mirror:

```bash
HF_ENDPOINT=https://hf-mirror.com ./wxl-setup install        # macOS / Linux
```
```powershell
$env:HF_ENDPOINT="https://hf-mirror.com"; .\wxl-setup.exe install   # Windows
```

**“Some parts are missing.”** Run the installer again; it repairs what is missing.

**Errors with the graphics card.** Switch off *Use the graphics card*. On Windows,
update the NVIDIA driver; on Linux, install the Vulkan driver.

**Repeated lines in Persian subtitles.** Switch off *Hint my words to the model*, or
try the other Persian model.

**macOS says the app “is damaged” or “can’t be opened”.** Run once in Terminal:
`xattr -dr com.apple.quarantine ~/Applications/"WhisperX Lite.app"`

**Something else.** Open the log (the list button in the toolbar), or run
`wxl-setup selftest`, and open an issue with what it shows.

---

## Building from source

Requirements: .NET 8 SDK, Python 3 with Pillow.

```bash
python3 tools/make_assets.py          # vocabulary, icons and fonts (downloaded and checked)
dotnet publish src/Setup -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o out
dotnet publish src/App   -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o out/app
./out/wxl-setup selftest
```

Use the runtime identifier of your system: `win-x64`, `win-arm64`, `osx-arm64`,
`osx-x64`, `linux-x64`, `linux-arm64`. The `build` workflow does the same for every
system, takes screenshots and makes the release; the `engines` workflow builds
whisper.cpp for macOS and Linux.

| Folder | What |
|---|---|
| `src/Core` | Engine pipeline, subtitles, word list, translator, model converter (no UI) |
| `src/Setup` | `wxl-setup`: the installer and command-line tool |
| `src/App` | The desktop app (Avalonia) |
| `tests/Screens` | Renders the app off-screen for screenshots |
| `install` | The one-line installers |
| `tools` | Generates the assets that are not stored in git |

---

## Credits and licences

WhisperX Lite is released under the [MIT licence](LICENSE). It stands on these projects:

| Project | Use | Licence |
|---|---|---|
| [whisper.cpp](https://github.com/ggml-org/whisper.cpp) | speech engine | MIT |
| [llama.cpp](https://github.com/ggml-org/llama.cpp) | translation engine | MIT |
| [OpenAI Whisper](https://github.com/openai/whisper) | model design, tokenizer | MIT |
| [Silero VAD](https://github.com/snakers4/silero-vad) | speech detector | MIT |
| [Hy-MT3](https://huggingface.co/tencent) | translation models | see the model page |
| Speech models (givia, MohammadGholizadeh, TheStageAI, NVIDIA Parakeet) | speech recognition | see each model page |
| [FFmpeg](https://ffmpeg.org) | reading audio and video | LGPL/GPL (downloaded separately) |
| [Avalonia](https://avaloniaui.net) | user interface | MIT |
| [Vazirmatn](https://github.com/rastikerdar/vazirmatn) | Persian font | OFL 1.1 |
| [Inter](https://rsms.me/inter/) | Latin font | OFL 1.1 |

Models are downloaded from their authors' pages and keep their own licences.

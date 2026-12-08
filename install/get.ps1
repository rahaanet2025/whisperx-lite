# WhisperX Lite — one-line installer for Windows (PowerShell).
#
#   irm https://raw.githubusercontent.com/rahaanet2025/whisperx-lite/main/install/get.ps1 | iex
#
# What it does, step by step (nothing else):
#   1. works out your Windows type (x64 or ARM64);
#   2. downloads the matching package from the project's GitHub Releases page;
#   3. unpacks it into a temporary folder;
#   4. starts the installer (wxl-setup.exe), which explains every step before doing it.
# Nothing is sent anywhere; no administrator rights are needed (except an optional
# Microsoft Visual C++ runtime, which Windows asks you to approve).

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # the progress bar makes Invoke-WebRequest very slow
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$repo = 'rahaanet2025/whisperx-lite'
function Say($t) { Write-Host "==> $t" -ForegroundColor Cyan }

$arch = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64' -or $env:PROCESSOR_ARCHITEW6432 -eq 'ARM64') { 'arm64' } else { 'x64' }
$name = "WhisperX-Lite-windows-$arch.zip"
$url  = "https://github.com/$repo/releases/latest/download/$name"
$tmp  = Join-Path $env:TEMP ("wxl-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $tmp | Out-Null

Say "Your system: Windows ($arch)"
Say "Downloading $name (about 60 MB) from GitHub Releases..."
$zip = Join-Path $tmp $name
$ok = $false
for ($i = 1; $i -le 5 -and -not $ok; $i++) {
    try { Invoke-WebRequest -Uri $url -OutFile $zip -UseBasicParsing; $ok = $true }
    catch { Write-Host "  attempt $i failed: $($_.Exception.Message)"; Start-Sleep -Seconds 3 }
}
if (-not $ok) { Write-Host "Download failed. Check your connection (or VPN) and run the line again." -ForegroundColor Red; return }

Say "Unpacking..."
Expand-Archive -Path $zip -DestinationPath (Join-Path $tmp 'pkg') -Force
$setup = Get-ChildItem -Path (Join-Path $tmp 'pkg') -Filter 'wxl-setup.exe' -Recurse | Select-Object -First 1
if (-not $setup) { Write-Host "The package looks incomplete (wxl-setup.exe not found)." -ForegroundColor Red; return }
Get-ChildItem -Path (Join-Path $tmp 'pkg') -Recurse | Unblock-File -ErrorAction SilentlyContinue

Say "Starting the installer. It explains each step before doing it."
Write-Host ""
Push-Location $setup.DirectoryName
try { & $setup.FullName install @args } finally { Pop-Location }
Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue

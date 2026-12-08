// Which ready-made engines fit this computer, and where they come from.
//
//   whisper.cpp (speech)      Windows: the whisper.cpp project's own builds
//                             macOS and Linux: built by this project's CI from the same
//                             whisper.cpp version (Metal on Apple Silicon, Vulkan on Linux)
//   llama.cpp (translation)   the llama.cpp project's own builds, for every system
//   ffmpeg (reads videos)     one already on the computer, or a ready-made build

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace WhisperLite.Setup
{
    class EnginePlan
    {
        public string Flavor;           // cuda, metal, vulkan, cpu
        public string WhisperUrl, WhisperFile;
        public string LlamaUrl, LlamaFile;
        public string[] FfmpegUrls;
        public bool FfmpegGz;           // a single gzip-compressed program (macOS builds)
        public Regex WhisperKeep, LlamaKeep;
        public string Describe;
    }

    static class Engines
    {
        const string GH = "https://github.com/";

        static string WhisperUp(string file) => GH + "ggml-org/whisper.cpp/releases/download/" + Catalog.WhisperTag + "/" + file;
        static string LlamaUp(string file) => GH + "ggml-org/llama.cpp/releases/download/" + Catalog.LlamaTag + "/" + file;
        static string Ours(string file) => GH + Catalog.Repo + "/releases/download/" + Catalog.EnginesRelease + "/" + file;

        static readonly Regex WinWhisper = new Regex(
            @"(^|/)(whisper-cli|whisper-vad-speech-segments|whisper-quantize|parakeet-cli)\.exe$|(^|/)(whisper|parakeet|ggml[^/]*|cudart64_\d+|cublas64_\d+|cublasLt64_\d+)\.dll$",
            RegexOptions.IgnoreCase);
        static readonly Regex WinLlama = new Regex(
            @"(^|/)llama-server\.exe$|(^|/)(llama-server-impl|llama-common|llama|mtmd|ggml[^/]*|libomp\d*|cudart64_\d+|cublas64_\d+|cublasLt64_\d+)\.dll$",
            RegexOptions.IgnoreCase);
        static readonly Regex UnixWhisper = new Regex(
            @"(^|/)(whisper-cli|whisper-vad-speech-segments|whisper-quantize|parakeet-cli)$|(^|/)lib[^/]*\.(so[.\d]*|dylib)$");
        static readonly Regex UnixLlama = new Regex(
            @"(^|/)llama-server$|(^|/)lib[^/]*\.(so[.\d]*|dylib)$");

        public static EnginePlan For(Platform.Gpu gpu)
        {
            string id = Platform.Id;
            var p = new EnginePlan();
            switch (id)
            {
                case "windows-x64":
                    if (gpu.Kind == "cuda")
                    {
                        p.Flavor = "cuda";
                        p.WhisperFile = "whisper-bin-win-cuda-12.4.0-x64.zip";
                        p.LlamaFile = "llama-" + Catalog.LlamaTag + "-bin-win-cuda-12.4-x64.zip";
                        p.Describe = "NVIDIA graphics card (CUDA)";
                    }
                    else if (gpu.Kind == "vulkan")
                    {
                        // whisper.cpp has no Windows Vulkan build: speech runs on the processor,
                        // translation on the graphics card
                        p.Flavor = "vulkan";
                        p.WhisperFile = "whisper-bin-x64.zip";
                        p.LlamaFile = "llama-" + Catalog.LlamaTag + "-bin-win-vulkan-x64.zip";
                        p.Describe = "processor for speech, " + gpu.Name + " (Vulkan) for translation";
                    }
                    else
                    {
                        p.Flavor = "cpu";
                        p.WhisperFile = "whisper-bin-x64.zip";
                        p.LlamaFile = "llama-" + Catalog.LlamaTag + "-bin-win-cpu-x64.zip";
                        p.Describe = "processor only (no supported graphics card found)";
                    }
                    p.WhisperUrl = WhisperUp(p.WhisperFile);
                    p.LlamaUrl = LlamaUp(p.LlamaFile);
                    p.FfmpegUrls = new[] {
                        "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip",
                        "https://github.com/GyanD/codexffmpeg/releases/download/9.0.1/ffmpeg-9.0.1-essentials_build.zip",
                        "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip" };
                    p.WhisperKeep = WinWhisper;
                    p.LlamaKeep = WinLlama;
                    break;

                case "windows-arm64":
                    p.Flavor = "cpu";
                    p.WhisperFile = "whisper-bin-win-cpu-arm64.zip";
                    p.LlamaFile = "llama-" + Catalog.LlamaTag + "-bin-win-cpu-arm64.zip";
                    p.WhisperUrl = WhisperUp(p.WhisperFile);
                    p.LlamaUrl = LlamaUp(p.LlamaFile);
                    p.FfmpegUrls = new[] { "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-winarm64-gpl.zip" };
                    p.WhisperKeep = WinWhisper;
                    p.LlamaKeep = WinLlama;
                    p.Describe = "processor (Windows on ARM)";
                    break;

                case "macos-arm64":
                    p.Flavor = "metal";
                    p.WhisperFile = "whisper-" + Catalog.WhisperTag + "-macos-arm64.tar.gz";
                    p.WhisperUrl = Ours(p.WhisperFile);
                    p.LlamaFile = "llama-" + Catalog.LlamaTag + "-bin-macos-arm64.tar.gz";
                    p.LlamaUrl = LlamaUp(p.LlamaFile);
                    p.FfmpegUrls = new[] { "https://github.com/eugeneware/ffmpeg-static/releases/download/b6.1.1/ffmpeg-darwin-arm64.gz" };
                    p.FfmpegGz = true;
                    p.WhisperKeep = UnixWhisper;
                    p.LlamaKeep = UnixLlama;
                    p.Describe = "Apple Silicon graphics (Metal)";
                    break;

                case "macos-x64":
                    p.Flavor = "cpu";
                    p.WhisperFile = "whisper-" + Catalog.WhisperTag + "-macos-x64.tar.gz";
                    p.WhisperUrl = Ours(p.WhisperFile);
                    p.LlamaFile = "llama-" + Catalog.LlamaTag + "-bin-macos-x64.tar.gz";
                    p.LlamaUrl = LlamaUp(p.LlamaFile);
                    p.FfmpegUrls = new[] { "https://github.com/eugeneware/ffmpeg-static/releases/download/b6.1.1/ffmpeg-darwin-x64.gz" };
                    p.FfmpegGz = true;
                    p.WhisperKeep = UnixWhisper;
                    p.LlamaKeep = UnixLlama;
                    p.Describe = "processor (Intel Mac)";
                    break;

                case "linux-x64":
                    p.WhisperFile = "whisper-" + Catalog.WhisperTag + "-linux-x64.tar.gz";
                    p.WhisperUrl = Ours(p.WhisperFile);
                    if (gpu.Kind == "vulkan")
                    {
                        p.Flavor = "vulkan";
                        p.LlamaFile = "llama-" + Catalog.LlamaTag + "-bin-ubuntu-vulkan-x64.tar.gz";
                        p.Describe = (gpu.Name.Length > 0 ? gpu.Name : "graphics card") + " (Vulkan)";
                    }
                    else
                    {
                        p.Flavor = "cpu";
                        p.LlamaFile = "llama-" + Catalog.LlamaTag + "-bin-ubuntu-x64.tar.gz";
                        p.Describe = "processor (no Vulkan graphics driver found)";
                    }
                    p.LlamaUrl = LlamaUp(p.LlamaFile);
                    p.FfmpegUrls = new[] { "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-linux64-gpl.tar.xz" };
                    p.WhisperKeep = UnixWhisper;
                    p.LlamaKeep = UnixLlama;
                    break;

                case "linux-arm64":
                    p.Flavor = "cpu";
                    p.WhisperFile = "whisper-" + Catalog.WhisperTag + "-linux-arm64.tar.gz";
                    p.WhisperUrl = Ours(p.WhisperFile);
                    p.LlamaFile = "llama-" + Catalog.LlamaTag + "-bin-ubuntu-arm64.tar.gz";
                    p.LlamaUrl = LlamaUp(p.LlamaFile);
                    p.FfmpegUrls = new[] { "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-linuxarm64-gpl.tar.xz" };
                    p.WhisperKeep = UnixWhisper;
                    p.LlamaKeep = UnixLlama;
                    p.Describe = "processor (Linux on ARM)";
                    break;

                default:
                    throw new PlatformNotSupportedException(id);
            }
            return p;
        }
    }
}

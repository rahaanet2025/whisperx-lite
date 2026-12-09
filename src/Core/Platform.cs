// What differs between Windows, macOS and Linux: file names, folders, how to
// show a file, keeping the computer awake, and the graphics card.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace WhisperLite
{
    public static class Platform
    {
        public static bool Windows => OperatingSystem.IsWindows();
        public static bool Mac => OperatingSystem.IsMacOS();
        public static bool Linux => OperatingSystem.IsLinux();
        public static bool Arm => RuntimeInformation.OSArchitecture == Architecture.Arm64;

        // e.g. "windows-x64", "macos-arm64", "linux-x64"
        public static string Id => (Windows ? "windows" : Mac ? "macos" : "linux") + "-" + (Arm ? "arm64" : "x64");

        public static string Exe(string name) => Windows ? name + ".exe" : name;

        // Settings live with the user, not next to the program.
        public static string ConfigDir
        {
            get
            {
                string dir;
                if (Windows) dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WhisperX Lite");
                else if (Mac) dir = Path.Combine(Home, "Library", "Application Support", "WhisperX Lite");
                else
                {
                    string xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
                    dir = Path.Combine(string.IsNullOrEmpty(xdg) ? Path.Combine(Home, ".config") : xdg, "whisperx-lite");
                }
                return dir;
            }
        }

        public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        public static string DefaultInstallDir
        {
            get
            {
                if (Windows)
                {
                    // the earlier versions defaulted to E:\ when there is one; keep that so an
                    // existing install is found
                    if (Directory.Exists(@"E:\") && Directory.Exists(@"E:\WhisperX-Lite")) return @"E:\WhisperX-Lite";
                    return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WhisperX-Lite");
                }
                if (Mac) return Path.Combine(Home, "WhisperX-Lite");
                string data = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
                return Path.Combine(string.IsNullOrEmpty(data) ? Path.Combine(Home, ".local", "share") : data, "whisperx-lite");
            }
        }

        // ---------------------------------------------------------------- files

        public static void Reveal(string path)
        {
            try
            {
                if (Windows)
                {
                    if (File.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = false });
                    else Process.Start(new ProcessStartInfo("explorer.exe", "\"" + (Directory.Exists(path) ? path : Path.GetDirectoryName(path)) + "\"") { UseShellExecute = false });
                }
                else if (Mac)
                    Run("open", File.Exists(path) ? new[] { "-R", path } : new[] { Directory.Exists(path) ? path : Path.GetDirectoryName(path) });
                else
                    Run("xdg-open", Directory.Exists(path) ? path : Path.GetDirectoryName(path));
            }
            catch { }
        }

        public static void Open(string path)
        {
            try
            {
                if (Windows) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                else if (Mac) Run("open", path);
                else Run("xdg-open", path);
            }
            catch { }
        }

        static void Run(string exe, params string[] args)
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            Process.Start(psi);
        }

        public static bool IsAscii(string s)
        {
            foreach (char c in s) if (c > 126) return false;
            return true;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern int GetShortPathNameW(string longPath, StringBuilder shortPath, int bufferLength);

        // whisper.cpp on Windows reads file names in the old code page, so paths it
        // gets must be plain ASCII. Elsewhere file names are UTF-8 and any path works.
        public static string EnginePath(string path)
        {
            if (!Windows || IsAscii(path)) return path;
            try
            {
                var sb = new StringBuilder(1024);
                if (GetShortPathNameW(path, sb, sb.Capacity) > 0 && IsAscii(sb.ToString())) return sb.ToString();
            }
            catch { }
            throw new Exception("The program folder has non-English letters in its path. Install it in a folder like C:\\WhisperX-Lite.");
        }

        // ---------------------------------------------------------------- staying awake

        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
        static Process caffeinate;

        public static void KeepAwake(bool on)
        {
            try
            {
                if (Windows) SetThreadExecutionState(on ? 0x80000001u : 0x80000000u);
                else if (Mac)
                {
                    if (on && caffeinate == null)
                        caffeinate = Process.Start(new ProcessStartInfo("caffeinate", "-i -w " + Environment.ProcessId) { UseShellExecute = false, CreateNoWindow = true });
                    else if (!on && caffeinate != null) { try { caffeinate.Kill(); } catch { } caffeinate = null; }
                }
                else if (Linux)
                {
                    if (on && caffeinate == null && File.Exists("/usr/bin/systemd-inhibit"))
                        caffeinate = Process.Start(new ProcessStartInfo("systemd-inhibit",
                            "--what=sleep:idle --who=\"WhisperX Lite\" --why=\"Making subtitles\" --mode=block sleep infinity")
                            { UseShellExecute = false, CreateNoWindow = true });
                    else if (!on && caffeinate != null) { try { caffeinate.Kill(true); } catch { } caffeinate = null; }
                }
            }
            catch { }
        }

        // ---------------------------------------------------------------- hardware

        public class Gpu
        {
            public string Name = "";
            public string Kind = "none";     // cuda, metal, vulkan, none
            public double MemoryGB;
        }

        public static Gpu DetectGpu()
        {
            var g = new Gpu();
            if (Mac)
            {
                if (Arm)
                {
                    g.Kind = "metal";
                    g.Name = "Apple Silicon";
                    // unified memory: about two thirds of it is usable by the GPU
                    g.MemoryGB = RamGB() * 0.66;
                }
                return g;
            }
            string smi = Windows ? "nvidia-smi.exe" : "nvidia-smi";
            var nv = Capture(smi, "--query-gpu=name,memory.total --format=csv,noheader,nounits");
            if (nv != null)
            {
                var first = nv.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
                if (first != null)
                {
                    var parts = first.Split(',');
                    g.Name = parts[0].Trim();
                    double mb;
                    if (parts.Length > 1 && double.TryParse(parts[1].Trim(), System.Globalization.NumberStyles.Float,
                                                            System.Globalization.CultureInfo.InvariantCulture, out mb))
                        g.MemoryGB = mb / 1024.0;
                    g.Kind = Windows ? "cuda" : "vulkan";
                    return g;
                }
            }
            if (Windows)
            {
                var wmi = Capture("powershell.exe", "-NoProfile -Command \"(Get-CimInstance Win32_VideoController | Select-Object -ExpandProperty Name) -join '|'\"");
                if (wmi != null)
                {
                    var names = wmi.Trim().Split('|').Where(n => n.Length > 0).ToList();
                    var nvidia = names.FirstOrDefault(n => n.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (nvidia != null) { g.Name = nvidia; g.Kind = "cuda"; return g; }
                    var other = names.FirstOrDefault(n => n.IndexOf("Basic", StringComparison.OrdinalIgnoreCase) < 0);
                    if (other != null) { g.Name = other; g.Kind = "vulkan"; }
                }
                return g;
            }
            // Linux: any GPU with a Vulkan driver
            var vk = Capture("vulkaninfo", "--summary");
            if (vk != null)
            {
                var line = vk.Split('\n').FirstOrDefault(l => l.Trim().StartsWith("deviceName"));
                var type = vk.Split('\n').FirstOrDefault(l => l.Trim().StartsWith("deviceType"));
                if (line != null && (type == null || type.IndexOf("CPU", StringComparison.OrdinalIgnoreCase) < 0))
                {
                    g.Name = line.Split('=').Last().Trim();
                    g.Kind = "vulkan";
                }
            }
            return g;
        }

        public static double RamGB()
        {
            try
            {
                var info = GC.GetGCMemoryInfo();
                if (info.TotalAvailableMemoryBytes > 0) return info.TotalAvailableMemoryBytes / 1073741824.0;
            }
            catch { }
            return 8;
        }

        public static string Capture(string exe, string args, int timeoutMs = 60000)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    RedirectStandardInput = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                };
                using (var p = Process.Start(psi))
                {
                    // Both streams are read at the same time: a program that writes a lot to one
                    // of them (whisper-cli prints its help and CUDA messages to stderr) would
                    // otherwise fill the pipe (4 KB on Windows) and wait forever.
                    try { p.StandardInput.Close(); } catch { }
                    var o = p.StandardOutput.ReadToEndAsync();
                    var e = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(true); } catch { }
                        return null;
                    }
                    p.WaitForExit();
                    if (!System.Threading.Tasks.Task.WaitAll(new System.Threading.Tasks.Task[] { o, e }, 5000)) return null;
                    return p.ExitCode == 0 ? o.Result : null;
                }
            }
            catch { return null; }
        }
    }
}

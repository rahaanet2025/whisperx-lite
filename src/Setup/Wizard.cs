// The installer, step by step. Safe to run again at any time: whatever is
// already in place is kept, broken downloads continue, and your own files
// (settings, word list, models) are never replaced.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace WhisperLite.Setup
{
    class Wizard
    {
        readonly string package = AppContext.BaseDirectory;   // the unpacked download
        string appDir, engineDir, llamaDir, modelsDir, downloads;
        Platform.Gpu gpu;
        EnginePlan plan;
        List<CatalogModel> wanted = new List<CatalogModel>(), installed = new List<CatalogModel>();
        readonly List<string> oldPythonRoots = new List<string>();
        bool keepDownloads;
        readonly string presetDir;
        readonly List<int> presetModels;

        public Wizard(string dir, List<int> models) { presetDir = dir; presetModels = models; }

        static string InstallRecord => Path.Combine(Platform.ConfigDir, "install.ini");

        public static string RecordedDir()
        {
            try
            {
                foreach (var l in File.ReadAllLines(InstallRecord))
                    if (l.StartsWith("dir=")) return l.Substring(4).Trim();
            }
            catch { }
            return null;
        }

        public int Run()
        {
            Con.Banner("WhisperX Lite - installer", "Subtitles for Persian, English and Turkish videos, with translation. All on this computer.");
            Con.Explain(
                "This installer puts the app, its engines and the speech and translation models together in one folder. " +
                "It downloads them from GitHub (the engines), Hugging Face (the models) and an ffmpeg build site. " +
                "After that the app works without internet: your videos and subtitles never leave this computer.\n" +
                "You can run the installer again at any time to add models or repair the installation. " +
                "Finished steps are kept and interrupted downloads continue.");

            CheckSystem();
            ChooseFolder();
            WordList();
            ChooseModels();
            Prerequisites();
            InstallEngines();
            InstallFfmpeg();
            InstallVad();
            InstallApp();
            InstallModels();
            Test();
            Finish();
            return 0;
        }

        // ---------------------------------------------------------------- 1. system

        void CheckSystem()
        {
            Con.Step("Checking this computer",
                "The installer looks at the system and the graphics card to pick the fastest engine. " +
                "A graphics card makes subtitles several times faster, but everything also works on the processor.");
            Con.Info("System:   " + Platform.Id + " (" + System.Runtime.InteropServices.RuntimeInformation.OSDescription.Trim() + ")");
            Con.Info("Memory:   " + Platform.RamGB().ToString("0") + " GB");
            gpu = Platform.DetectGpu();
            Con.Info("Graphics: " + (gpu.Kind == "none" ? "none the engines can use" :
                     gpu.Name + (gpu.MemoryGB > 0 ? " (" + gpu.MemoryGB.ToString("0.#") + " GB)" : "")));
            plan = Engines.For(gpu);
            Con.Good("The engines will run on: " + plan.Describe);
            if (Platform.Linux && gpu.Kind == "none")
                Con.Explain("Tip: with a graphics card and its driver installed (NVIDIA, AMD or Intel), run the installer again: " +
                            "it then picks the faster Vulkan version. 'vulkaninfo' (package vulkan-tools) must work.");
        }

        // ---------------------------------------------------------------- 2. folder

        void ChooseFolder()
        {
            Con.Step("Choosing the folder",
                "Everything goes in one folder: the app, the engines and the models (they need 2 to 15 GB). " +
                "Pick a drive with enough free space. If WhisperX Lite is already installed, use the same folder: " +
                "your models and settings are kept and only what is new is added.");
            var found = new List<string>();
            foreach (var d in new[] { RecordedDir(), @"E:\WhisperX-Lite", Platform.DefaultInstallDir })
                if (!string.IsNullOrEmpty(d) && Directory.Exists(Path.Combine(d, "models")) && !found.Contains(d)) found.Add(d);
            if (found.Count > 0) Con.Good("Found an existing installation: " + string.Join(", ", found));
            string def = found.FirstOrDefault() ?? Platform.DefaultInstallDir;
            string dir = presetDir ?? Con.Ask("Install folder [" + def + "]", def);
            dir = Environment.ExpandEnvironmentVariables(dir.Trim().Trim('"'));
            if (dir == "~" || dir.StartsWith("~/")) dir = Platform.Home + dir.Substring(1);
            dir = Path.GetFullPath(dir);
            if (Platform.Windows && !Platform.IsAscii(dir))
                Con.Fail("Please use a folder name with only English letters (for example C:\\WhisperX-Lite): the speech engine cannot open other names on Windows.");
            appDir = dir;
            engineDir = Path.Combine(appDir, "engine");
            llamaDir = Path.Combine(engineDir, "llama");
            modelsDir = Path.Combine(appDir, "models");
            downloads = Path.Combine(appDir, "downloads");
            foreach (var d in new[] { appDir, engineDir, modelsDir, Path.Combine(modelsDir, "translate"), downloads })
                Directory.CreateDirectory(d);
            Con.Good("Folder: " + appDir);

            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(appDir));
                Con.Info("Free space there: " + Con.Size(drive.AvailableFreeSpace));
            }
            catch { }

            if (Platform.Windows) FindOldPythonSetup();
        }

        // The very first WhisperX (Python) kept converted Persian models in
        // <folder>\persian-model\...; they can be converted again without a download.
        void FindOldPythonSetup()
        {
            var roots = new List<string>();
            try
            {
                foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
                    roots.AddRange(SafeDirs(d.RootDirectory.FullName));
            }
            catch { }
            roots.AddRange(SafeDirs(Platform.Home));
            foreach (var r in roots)
                if (Directory.Exists(Path.Combine(r, "persian-model")) && !string.Equals(r, appDir, StringComparison.OrdinalIgnoreCase))
                    oldPythonRoots.Add(r);
            if (oldPythonRoots.Count > 0) Con.Info("Earlier Python setup found in " + string.Join(", ", oldPythonRoots) + ": its Persian models are reused.");
        }

        static IEnumerable<string> SafeDirs(string root)
        {
            try { return Directory.GetDirectories(root); } catch { return new string[0]; }
        }

        string OldSource(CatalogModel m)
        {
            foreach (var r in oldPythonRoots)
                foreach (var o in m.OldNames)
                {
                    string p = Path.Combine(r, "persian-model", o);
                    var f = new FileInfo(Path.Combine(p, "model.bin"));
                    if (f.Exists && f.Length > 1L << 30) return p;
                }
            return null;
        }

        // ---------------------------------------------------------------- 3. word list

        void WordList()
        {
            Con.Step("Your word list",
                "\"Fix my words\" corrects words the speech model often mishears, using a list you can edit. " +
                "Your list is kept in your settings folder, outside the program, so updates and reinstalls never touch it.");
            string mine = Path.Combine(Platform.ConfigDir, "trading-words.txt");
            Directory.CreateDirectory(Platform.ConfigDir);
            if (File.Exists(mine))
            {
                Con.Good("Kept your list: " + mine + " (" + Rules(mine) + " rules)");
                return;
            }
            string old = Path.Combine(appDir, "trading-words.txt");
            if (File.Exists(old))
            {
                File.Copy(old, mine);
                Con.Good("Moved your list from the program folder to " + mine + " (" + Rules(mine) + " rules). The old copy is left where it was.");
                return;
            }
            string other = Con.Ask("Do you have a word list from another computer? Type its path, or press Enter to start with the example:", "");
            if (other.Length > 0 && File.Exists(other.Trim('"')))
            {
                File.Copy(other.Trim('"'), mine);
                Con.Good("Imported " + Rules(mine) + " rules into " + mine);
                return;
            }
            string example = Path.Combine(package, "trading-words.example.txt");
            if (File.Exists(example))
            {
                File.Copy(example, mine);
                Con.Good("Started with the example list: " + mine + ". Edit it any time (the app has a button for it).");
            }
        }

        static int Rules(string path)
        {
            try { return File.ReadAllLines(path).Count(l => l.Contains("=>") && !l.TrimStart().StartsWith("#")); }
            catch { return 0; }
        }

        // ---------------------------------------------------------------- 4. models

        void ChooseModels()
        {
            Con.Step("Choosing the models",
                "Speech models turn speech into text; each one is trained for one language. Translation models translate " +
                "the subtitles between Persian, English and Turkish. Installed models are always kept. " +
                "You can add more later by running the installer again.");
            double mem = gpu.MemoryGB > 0 ? gpu.MemoryGB : Platform.RamGB() * 0.5;
            Console.WriteLine();
            Console.WriteLine("      No  For        Model               Best for         Status");
            Console.WriteLine("      --  ---------  ------------------  ---------------  ----------------------------");
            foreach (var m in Catalog.Models)
            {
                if (m.No == 7) Console.WriteLine("      -- translation between Persian, English and Turkish (runs on this computer) --");
                bool have = Catalog.IsInstalled(m, appDir);
                string state = have ? "installed" : OldSource(m) != null ? "reused from the old setup" : m.SizeGB.ToString("0.0") + " GB download";
                if (!have && m.MemoryGB > mem + 0.5) state += "  (needs ~" + m.MemoryGB.ToString("0") + " GB, slow here)";
                bool tick = have || (m.Pick && !(m.IsTranslator && m.MemoryGB > mem + 0.5));
                if (!have && m.No == 8 && Catalog.Models[6].MemoryGB > mem + 0.5) tick = true;   // smaller translator instead
                Console.WriteLine(string.Format("  {0} {1,2}  {2,-9}  {3,-18}  {4,-15}  {5}", tick ? "[x]" : "[ ]", m.No,
                    m.Language, m.Short, m.Note, state));
                m.Pick = tick;
            }
            Console.WriteLine();
            List<int> numbers;
            if (presetModels != null) numbers = presetModels;
            else
            {
                string a = Con.Ask("Press Enter for the ticked ones, or type the numbers you want (for example: 1 3 7):", "");
                numbers = a.Length == 0 ? Catalog.Models.Where(m => m.Pick).Select(m => m.No).ToList()
                                        : Regex.Matches(a, @"\d+").Select(x => int.Parse(x.Value)).ToList();
            }
            wanted = Catalog.Models.Where(m => numbers.Contains(m.No) && !Catalog.IsInstalled(m, appDir)).ToList();
            installed = Catalog.Models.Where(m => Catalog.IsInstalled(m, appDir)).ToList();
            if (wanted.Count == 0 && installed.Count == 0) Con.Fail("No model chosen. Run the installer again and pick at least one.");
            if (wanted.Count > 0)
            {
                double gb = wanted.Sum(m => OldSource(m) != null ? 0 : m.SizeGB);
                Con.Info("Will install: " + string.Join(", ", wanted.Select(m => m.Name)) + "  (about " + gb.ToString("0.0") + " GB to download)");
                try
                {
                    var drive = new DriveInfo(Path.GetPathRoot(appDir));
                    if (drive.AvailableFreeSpace < (gb + 2) * 1073741824.0)
                        Con.Warn("Only " + Con.Size(drive.AvailableFreeSpace) + " free there; about " + (gb + 2).ToString("0") + " GB is needed while installing.");
                }
                catch { }
            }
            else Con.Info("No new models: checking the rest of the installation.");
        }

        bool NeedParakeet => wanted.Concat(installed).Any(m => m.IsParakeet);
        bool NeedLlama => wanted.Concat(installed).Any(m => m.IsTranslator);

        // ---------------------------------------------------------------- 5. prerequisites

        void Prerequisites()
        {
            Con.Step("System parts the engines need",
                Platform.Windows ? "The engines are C++ programs that need Microsoft's Visual C++ runtime. If it is missing or old, " +
                                   "the installer gets it from Microsoft (Windows asks for permission)."
                : Platform.Mac ? "Nothing extra is needed on macOS."
                : "The engines need the Vulkan loader for the graphics card (libvulkan1) and a few standard libraries.");
            if (Platform.Windows) VcRuntime();
            else if (Platform.Linux)
            {
                if (plan.Flavor == "vulkan" && !File.Exists("/usr/lib/x86_64-linux-gnu/libvulkan.so.1") && !File.Exists("/usr/lib64/libvulkan.so.1")
                    && !File.Exists("/usr/lib/libvulkan.so.1"))
                    Con.Warn("libvulkan.so.1 was not found. Install it (Ubuntu/Debian: sudo apt install libvulkan1 mesa-vulkan-drivers) " +
                             "or the engines will use the processor.");
                else Con.Good("OK.");
            }
            else Con.Good("OK.");
        }

        void VcRuntime()
        {
            string sys = Environment.SystemDirectory;
            bool need = new[] { "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll", "vcomp140.dll" }
                .Any(d => !File.Exists(Path.Combine(sys, d)));
            if (!need)
            {
                var v = FileVersionInfo.GetVersionInfo(Path.Combine(sys, "msvcp140.dll"));
                if (v.FileMajorPart < 14 || (v.FileMajorPart == 14 && v.FileMinorPart < 44)) need = true;
            }
            if (!need) { Con.Good("Already installed."); return; }
            Con.Info("Installing the latest version (Windows will ask for permission)...");
            string vc = Path.Combine(downloads, "vc_redist.x64.exe");
            string url = Platform.Arm ? "https://aka.ms/vc14/vc_redist.arm64.exe" : "https://aka.ms/vc14/vc_redist.x64.exe";
            if (!Download.Get(url, vc, 1 << 20, "Visual C++ runtime")) Con.Fail("Could not download the Visual C++ runtime from Microsoft.");
            try
            {
                var p = Process.Start(new ProcessStartInfo(vc, "/install /quiet /norestart") { UseShellExecute = true, Verb = "runas" });
                p.WaitForExit();
                if (p.ExitCode != 0 && p.ExitCode != 3010 && p.ExitCode != 1638)
                    Con.Warn("The Visual C++ runtime was not installed (code " + p.ExitCode + "). If the engine test fails, install it by hand: " + url);
                else Con.Good("Installed.");
            }
            catch (Exception e) { Con.Warn("The Visual C++ runtime was not installed (" + e.Message + "). If the engine test fails, install it by hand: " + url); }
        }

        // ---------------------------------------------------------------- 6. engines

        void InstallEngines()
        {
            Con.Step("Engines: whisper.cpp for speech, llama.cpp for translation",
                "These are the programs that run the models. They are ready-made builds of two open-source projects, " +
                "matched to this computer: " + plan.Describe + ".");
            string marker = Path.Combine(engineDir, "engine-" + Catalog.WhisperTag + "-" + plan.Flavor + ".txt");
            bool ok = File.Exists(marker) && File.Exists(Path.Combine(engineDir, Platform.Exe("whisper-cli")));
            if (ok && NeedParakeet && !File.Exists(Path.Combine(engineDir, Platform.Exe("parakeet-cli"))))
            {
                Con.Info("Adding the Parakeet part of the engine (the engine is downloaded once more).");
                ok = false;
            }
            if (ok) Con.Good("Speech engine: already installed.");
            else
            {
                string zip = Path.Combine(downloads, plan.WhisperFile);
                Con.Info("Downloading the speech engine (" + plan.WhisperFile + ")...");
                if (!Download.Get(plan.WhisperUrl, zip, 1 << 20, "whisper.cpp"))
                    Con.Fail("Could not download the speech engine from " + plan.WhisperUrl);
                foreach (var f in Directory.GetFiles(engineDir, "engine-*.txt")) File.Delete(f);
                int n = Archive.Extract(zip, engineDir, rel => plan.WhisperKeep.IsMatch(rel));
                if (!File.Exists(Path.Combine(engineDir, Platform.Exe("whisper-cli"))))
                    Con.Fail("The speech engine download looks incomplete. Delete " + zip + " and run the installer again.");
                foreach (var exe in new[] { "whisper-cli", "whisper-vad-speech-segments", "whisper-quantize", "parakeet-cli" })
                    Archive.MakeExecutable(Path.Combine(engineDir, exe));
                File.WriteAllText(marker, "whisper.cpp " + Catalog.WhisperTag + " (" + plan.Flavor + ")\n");
                try { File.Delete(zip); } catch { }
                Con.Good("Speech engine installed (" + n + " files).");
            }
            var check = Platform.Capture(Path.Combine(engineDir, Platform.Exe("whisper-cli")), "--help");
            if (check == null && !Platform.Windows)
            {
                // --help exits with 0 on current versions; check the program at least starts
                check = Platform.Capture(Path.Combine(engineDir, Platform.Exe("whisper-cli")), "--version");
            }
            if (check == null)
            {
                if (Platform.Windows) Con.Fail("The speech engine does not start. Install https://aka.ms/vc14/vc_redist.x64.exe and run the installer again.");
                Con.Warn("The speech engine may not start on this system; the test at the end will tell.");
            }

            if (!NeedLlama) return;
            string lmarker = Path.Combine(llamaDir, "llama-" + Catalog.LlamaTag + "-" + plan.Flavor + ".txt");
            if (File.Exists(lmarker) && File.Exists(Path.Combine(llamaDir, Platform.Exe("llama-server"))))
            {
                Con.Good("Translation engine: already installed.");
                return;
            }
            Directory.CreateDirectory(llamaDir);
            string lzip = Path.Combine(downloads, plan.LlamaFile);
            Con.Info("Downloading the translation engine (" + plan.LlamaFile + ")...");
            if (!Download.Get(plan.LlamaUrl, lzip, 1 << 20, "llama.cpp"))
                Con.Fail("Could not download llama.cpp from " + plan.LlamaUrl);
            foreach (var f in Directory.GetFiles(llamaDir, "llama-*.txt")) File.Delete(f);
            int ln = Archive.Extract(lzip, llamaDir, rel => plan.LlamaKeep.IsMatch(rel));
            if (!File.Exists(Path.Combine(llamaDir, Platform.Exe("llama-server"))))
                Con.Fail("The llama.cpp download looks incomplete. Delete " + lzip + " and run the installer again.");
            Archive.MakeExecutable(Path.Combine(llamaDir, "llama-server"));
            if (Platform.Windows && plan.Flavor == "cuda")
            {
                // the same CUDA runtime as the speech engine: link it instead of downloading it again
                foreach (var dll in Directory.GetFiles(engineDir, "cu*64_*.dll"))
                {
                    string dst = Path.Combine(llamaDir, Path.GetFileName(dll));
                    if (File.Exists(dst)) continue;
                    if (!HardLink(dll, dst)) File.Copy(dll, dst, true);
                }
            }
            File.WriteAllText(lmarker, "llama.cpp " + Catalog.LlamaTag + " (" + plan.Flavor + ")\n");
            try { File.Delete(lzip); } catch { }
            Con.Good("Translation engine installed (" + ln + " files).");
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern bool CreateHardLinkW(string newFile, string existing, IntPtr reserved);

        static bool HardLink(string existing, string link)
        {
            try { return CreateHardLinkW(link, existing, IntPtr.Zero); } catch { return false; }
        }

        // ---------------------------------------------------------------- 7. ffmpeg

        void InstallFfmpeg()
        {
            Con.Step("ffmpeg (reads the sound from videos)",
                "ffmpeg opens almost any video or audio file. An ffmpeg already on this computer is used when there is one.");
            string ff = Path.Combine(engineDir, Platform.Exe("ffmpeg"));
            if (File.Exists(ff)) { Con.Good("Already installed."); return; }
            string found = null;
            foreach (var r in oldPythonRoots)
            {
                try
                {
                    var c = Directory.GetFiles(Path.Combine(r, ".venv", "Lib", "site-packages", "imageio_ffmpeg", "binaries"), "ffmpeg*.exe").FirstOrDefault();
                    if (c != null) { found = c; break; }
                }
                catch { }
            }
            if (found == null)
                foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
                                     .Concat(new[] { "/opt/homebrew/bin", "/usr/local/bin", "/usr/bin" }))
                {
                    try
                    {
                        string p = Path.Combine(dir.Trim('"'), Platform.Exe("ffmpeg"));
                        if (File.Exists(p)) { found = p; break; }
                    }
                    catch { }
                }
            if (found != null)
            {
                if (Platform.Windows) { File.Copy(found, ff, true); Con.Good("Reused " + found); }
                else Con.Good("Using " + found + " (already on this computer).");
                return;
            }
            foreach (var url in plan.FfmpegUrls)
            {
                string name = url.Substring(url.LastIndexOf('/') + 1);
                string arc = Path.Combine(downloads, name);
                Con.Info("Downloading ffmpeg (" + name + ")...");
                if (!Download.Get(url, arc, 1 << 20, "ffmpeg")) continue;
                try
                {
                    if (plan.FfmpegGz) Archive.Gunzip(arc, ff);
                    else Archive.Extract(arc, engineDir, rel => Regex.IsMatch(rel, @"(^|/)bin/ffmpeg(\.exe)?$", RegexOptions.IgnoreCase));
                    Archive.MakeExecutable(ff);
                }
                catch (Exception e) { Con.Warn("Could not unpack ffmpeg: " + e.Message); }
                try { File.Delete(arc); } catch { }
                if (File.Exists(ff)) { Con.Good("Installed."); return; }
            }
            if (Platform.Linux) Con.Fail("Could not get ffmpeg. Install it with your package manager (for example: sudo apt install ffmpeg) and run the installer again.");
            if (Platform.Mac) Con.Fail("Could not get ffmpeg. Install it with Homebrew (brew install ffmpeg) and run the installer again.");
            Con.Fail("Could not download ffmpeg.");
        }

        // ---------------------------------------------------------------- 8. speech detector

        void InstallVad()
        {
            Con.Step("Speech detector (Silero)",
                "A tiny model that finds where people speak, so music and silence are skipped and every subtitle " +
                "starts and ends with the speech.");
            string dest = Path.Combine(engineDir, Catalog.VadFile);
            if (File.Exists(dest) && new FileInfo(dest).Length > 500000) { Con.Good("Already installed."); return; }
            string bundled = Path.Combine(package, Catalog.VadFile);
            if (File.Exists(bundled)) { File.Copy(bundled, dest, true); Con.Good("Installed."); return; }
            foreach (var u in Catalog.VadUrls)
                if (Download.Get(u, dest, 500000, "speech detector")) { Con.Good("Installed."); return; }
            Con.Warn("The speech detector could not be downloaded; the app finds speech by loudness instead (less precise). Run the installer again later.");
        }

        // ---------------------------------------------------------------- 9. app

        void InstallApp()
        {
            Con.Step("The app",
                "Copies WhisperX Lite into the folder and adds it to the " +
                (Platform.Windows ? "Start menu and the desktop." : Platform.Mac ? "Applications folder." : "applications menu."));
            string src = Path.Combine(package, "app");
            if (!Directory.Exists(src) && SameDir(package, appDir))
            {
                // started from the installed copy (the app's "Add models" button): the app is already here
                Con.Good("Already installed; only the models and parts above were checked.");
                Directory.CreateDirectory(Platform.ConfigDir);
                File.WriteAllText(InstallRecord, "# where WhisperX Lite is installed\ndir=" + appDir + "\n");
                NewSettings();
                return;
            }
            if (!Directory.Exists(src)) Con.Fail("The 'app' folder is missing next to the installer. Unpack the whole download and run it from there.");
            foreach (var p in Process.GetProcessesByName("WhisperXLite"))
            {
                Con.Warn("WhisperX Lite is open: close it so it can be updated.");
                Con.Ask("Press Enter when it is closed.", "");
                break;
            }
            if (Platform.Mac)
            {
                string bundle = Directory.GetDirectories(src, "*.app").FirstOrDefault();
                if (bundle == null) Con.Fail("The app bundle is missing from the download.");
                string apps = Path.Combine(Platform.Home, "Applications");
                Directory.CreateDirectory(apps);
                string dst = Path.Combine(apps, "WhisperX Lite.app");
                if (Directory.Exists(dst)) Directory.Delete(dst, true);
                CopyTree(bundle, dst);
                foreach (var f in Directory.GetFiles(Path.Combine(dst, "Contents", "MacOS"))) Archive.MakeExecutable(f);
                // downloaded files are marked "from the internet"; ours are known
                Platform.Capture("xattr", "-dr com.apple.quarantine \"" + dst + "\"");
                Con.Good("WhisperX Lite is in your Applications folder (" + dst + ").");
            }
            else
            {
                CopyTree(src, appDir);
                Archive.MakeExecutable(Path.Combine(appDir, "WhisperXLite"));
            }
            // the installer itself stays with the app, for adding models later
            string self = Environment.ProcessPath;
            if (self != null && !Path.GetDirectoryName(self).Equals(appDir.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(self, Path.Combine(appDir, Path.GetFileName(self)), true);
                Archive.MakeExecutable(Path.Combine(appDir, Path.GetFileName(self)));
            }
            foreach (var doc in Directory.GetFiles(package, "README*").Concat(Directory.GetFiles(package, "*.example.txt")))
                File.Copy(doc, Path.Combine(appDir, Path.GetFileName(doc)), true);
            if (File.Exists(Path.Combine(package, "icon.png"))) File.Copy(Path.Combine(package, "icon.png"), Path.Combine(appDir, "icon.png"), true);

            Directory.CreateDirectory(Platform.ConfigDir);
            File.WriteAllText(InstallRecord, "# where WhisperX Lite is installed\ndir=" + appDir + "\n");
            NewSettings();
            Shortcuts();
            if (Platform.Windows) Unblock();
        }

        static bool SameDir(string a, string b) =>
            string.Equals(Path.GetFullPath(a).TrimEnd('/', '\\'), Path.GetFullPath(b).TrimEnd('/', '\\'),
                          Platform.Linux ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

        static void CopyTree(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var d in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
            foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                string dst = Path.Combine(to, Path.GetRelativePath(from, f));
                var info = new FileInfo(f);
                if (info.LinkTarget != null)
                {
                    if (File.Exists(dst)) File.Delete(dst);
                    File.CreateSymbolicLink(dst, info.LinkTarget);
                }
                else File.Copy(f, dst, true);
            }
        }

        void NewSettings()
        {
            var s = new Settings(appDir);
            if (s.Has("model")) return;
            var first = wanted.Concat(installed).FirstOrDefault(m => !m.IsTranslator);
            s.Set("model", first != null ? first.Name : "Persian givia turbo");
            var tr = wanted.Concat(installed).FirstOrDefault(m => m.IsTranslator);
            if (tr != null) s.Set("translator", tr.Name);
            s.Set("gpu", plan.Flavor != "cpu");
            s.Save();
        }

        void Shortcuts()
        {
            if (Platform.Windows)
            {
                string exe = Path.Combine(appDir, "WhisperXLite.exe");
                var script = new StringBuilder("$ws = New-Object -ComObject WScript.Shell\n");
                foreach (var folder in new[] { Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                                               Environment.GetFolderPath(Environment.SpecialFolder.Programs) })
                {
                    string lnk = Path.Combine(folder, "WhisperX Lite.lnk").Replace("'", "''");
                    script.Append("$l = $ws.CreateShortcut('" + lnk + "'); $l.TargetPath = '" + exe.Replace("'", "''") +
                                  "'; $l.WorkingDirectory = '" + appDir.Replace("'", "''") + "'; $l.IconLocation = '" + exe.Replace("'", "''") +
                                  ",0'; $l.Description = 'Subtitles for videos'; $l.Save()\n");
                }
                string ps1 = Path.Combine(downloads, "shortcuts.ps1");
                File.WriteAllText(ps1, script.ToString(), new UTF8Encoding(true));
                if (Platform.Capture("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + ps1 + "\"") != null)
                    Con.Good("Shortcut 'WhisperX Lite' is on the desktop and in the Start menu. You can drop videos onto it.");
                else Con.Warn("Could not create the shortcuts. Start the app from " + exe);
            }
            else if (Platform.Linux)
            {
                string apps = Path.Combine(Environment.GetEnvironmentVariable("XDG_DATA_HOME") is string x && x.Length > 0 ? x
                                           : Path.Combine(Platform.Home, ".local", "share"), "applications");
                Directory.CreateDirectory(apps);
                string exe = Path.Combine(appDir, "WhisperXLite");
                File.WriteAllText(Path.Combine(apps, "whisperx-lite.desktop"),
                    "[Desktop Entry]\nType=Application\nName=WhisperX Lite\nComment=Subtitles for videos\n" +
                    "Exec=\"" + exe + "\" %F\nIcon=" + Path.Combine(appDir, "icon.png") + "\nTerminal=false\n" +
                    "Categories=AudioVideo;Video;\nMimeType=video/mp4;video/x-matroska;video/quicktime;video/webm;audio/mpeg;audio/x-wav;\n");
                Platform.Capture("update-desktop-database", "\"" + apps + "\"");
                Con.Good("WhisperX Lite is in your applications menu.");
            }
        }

        void Unblock()
        {
            // Files unpacked from a download carry a "from the internet" mark; without it
            // Windows does not stop the app with a SmartScreen warning.
            Platform.Capture("powershell.exe", "-NoProfile -Command \"Get-ChildItem -LiteralPath '" + appDir.Replace("'", "''") +
                "' -Recurse -File -Include *.exe,*.dll | Unblock-File\"", 60000);
        }

        // ---------------------------------------------------------------- 10. models

        void InstallModels()
        {
            Con.Step("Models",
                "Each model is downloaded from Hugging Face. Whisper models published for Python are converted here for " +
                "whisper.cpp and compressed to 8-bit, which halves their size with the same accuracy. " +
                "Big downloads take a while; if one stops, run the installer again and it continues.");
            if (wanted.Count == 0) Con.Good("Nothing new to install.");
            foreach (var m in wanted)
            {
                Console.WriteLine();
                Console.WriteLine("  --- " + m.Name + " (" + m.Note.ToLowerInvariant() + ")");
                bool ok;
                try { ok = InstallModel(m); }
                catch (Exception e) { Con.Warn(e.Message); ok = false; }
                if (!ok)
                {
                    keepDownloads = true;
                    Con.Warn(m.Name + " was not installed. Run the installer again to retry (downloads continue).");
                }
            }
            installed = Catalog.Models.Where(m => Catalog.IsInstalled(m, appDir)).ToList();
            if (installed.Count == 0) Con.Fail("No model could be installed. Check the internet connection (Hugging Face) and run the installer again.");
        }

        bool InstallModel(CatalogModel m)
        {
            string output = m.PathIn(appDir);
            if (Catalog.IsInstalled(m, appDir)) { Con.Good("Already installed."); return true; }
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            string dl = Path.Combine(downloads, m.No.ToString());
            Directory.CreateDirectory(dl);

            if (m.Kind == ModelKind.Ggml || m.Kind == ModelKind.Gguf)
            {
                Con.Info("Downloading (" + m.SizeGB.ToString("0.0") + " GB)...");
                if (!Download.Get(m.Url, Path.Combine(dl, "model.bin"), m.MinBytes, m.Name)) return false;
                File.Move(Path.Combine(dl, "model.bin"), output, true);
            }
            else if (m.Kind == ModelKind.GgmlQ8)
            {
                Con.Info("Downloading (" + m.SizeGB.ToString("0.0") + " GB)...");
                if (!Download.Get(m.Url, Path.Combine(dl, "model.bin"), m.MinBytes, m.Name)) return false;
                Compress(Path.Combine(dl, "model.bin"), output);
            }
            else
            {
                string f16 = Path.Combine(modelsDir, m.Name + ".f16.tmp");
                string source = OldSource(m);
                if (source != null)
                {
                    Con.Info("Converting the copy from the earlier setup (" + source + "), no download needed...");
                    if (!Convert(source, f16)) { Con.Info("That copy could not be converted; downloading instead."); source = null; }
                }
                if (source == null)
                {
                    string b = Catalog.Hf + "/" + m.Repo + "/resolve/main/";
                    Con.Info("Downloading from Hugging Face (" + m.Repo + ", about " + m.SizeGB.ToString("0.0") + " GB)...");
                    if (!Download.Get(b + "config.json", Path.Combine(dl, "config.json"), 100)) {
                        Con.Warn("Could not reach Hugging Face.");
                        Con.Explain("If huggingface.co is blocked where you are, use a VPN, or set the HF_ENDPOINT variable to a mirror " +
                                    "(for example https://hf-mirror.com) and run the installer again. Downloads continue where they stopped.");
                        return false;
                    }
                    if (Download.Exists(b + "model.safetensors"))
                    {
                        if (!Download.Get(b + "model.safetensors", Path.Combine(dl, "model.safetensors"), 1L << 30, m.Name)) return false;
                    }
                    else
                    {
                        if (!Download.Get(b + "model.safetensors.index.json", Path.Combine(dl, "model.safetensors.index.json"), 100))
                        { Con.Warn("No model files found in " + m.Repo + "."); return false; }
                        var index = Json.Parse(File.ReadAllText(Path.Combine(dl, "model.safetensors.index.json")));
                        var map = Json.Get(index, "weight_map") as Dictionary<string, object>;
                        foreach (var shard in map.Values.Select(v => (string)v).Distinct())
                            if (!Download.Get(b + shard, Path.Combine(dl, shard), 1 << 20, shard)) return false;
                    }
                    Con.Info("Converting for whisper.cpp...");
                    if (!Convert(dl, f16)) { Con.Warn("Conversion failed."); return false; }
                }
                Compress(f16, output);
            }
            try { Directory.Delete(dl, true); } catch { }
            Con.Good("Ready: " + m.Name + " (" + Con.Size(new FileInfo(output).Length) + ")");
            return true;
        }

        static bool Convert(string folder, string output)
        {
            try
            {
                var c = new ModelConverter();
                c.Log = s => Con.Info(s.Trim());
                c.Progress = p => Con.Percent("converting", p);
                c.Convert(Path.GetFullPath(folder), Path.GetFullPath(output));
                Con.EndProgress();
                return true;
            }
            catch (Exception e)
            {
                Con.EndProgress();
                Con.Info("Conversion error: " + e.Message);
                return false;
            }
        }

        void Compress(string f16, string output)
        {
            Con.Info("Compressing to 8-bit (same accuracy, about half the size)...");
            string tmp = output + ".tmp";
            string q = Path.Combine(engineDir, Platform.Exe("whisper-quantize"));
            int code = -1;
            try
            {
                var psi = new ProcessStartInfo(q) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
                psi.ArgumentList.Add(Platform.EnginePath(f16));
                psi.ArgumentList.Add(Platform.EnginePath(Path.GetDirectoryName(tmp)) + Path.DirectorySeparatorChar + Path.GetFileName(tmp));
                psi.ArgumentList.Add("q8_0");
                using (var p = Process.Start(psi))
                {
                    var log = new StringBuilder();
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (log) log.AppendLine(e.Data); };
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (log) log.AppendLine(e.Data); };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    p.WaitForExit();
                    code = p.ExitCode;
                    File.WriteAllText(Path.Combine(downloads, "quantize.log"), log.ToString());
                }
            }
            catch (Exception e) { Con.Info("whisper-quantize: " + e.Message); }
            if (code == 0 && File.Exists(tmp) && new FileInfo(tmp).Length > 400L << 20)
            {
                File.Move(tmp, output, true);
                File.Delete(f16);
            }
            else
            {
                Con.Warn("Compression failed; using the full-size model instead.");
                try { File.Delete(tmp); } catch { }
                File.Move(f16, output, true);
            }
        }

        // ---------------------------------------------------------------- 11. test

        void Test()
        {
            Con.Step("Testing",
                "Runs each engine once on a short silent clip, and the translator on one sentence, to make sure " +
                "everything starts and to see whether the graphics card is used.");
            string wav = Path.Combine(downloads, "test.wav");
            Wav.WriteSilence(wav, 3);
            var speech = installed.FirstOrDefault(m => !m.IsParakeet && !m.IsTranslator);
            if (speech != null)
                TestEngine(speech.Name, Path.Combine(engineDir, Platform.Exe("whisper-cli")),
                           new[] { "-m", Platform.EnginePath(speech.PathIn(appDir)), "-f", Platform.EnginePath(wav), "-nt" });
            var pk = installed.FirstOrDefault(m => m.IsParakeet);
            if (pk != null)
                TestEngine(pk.Name, Path.Combine(engineDir, Platform.Exe("parakeet-cli")),
                           new[] { "-m", Platform.EnginePath(pk.PathIn(appDir)), Platform.EnginePath(wav) });
            try { File.Delete(wav); } catch { }

            var tm = installed.Where(m => m.IsTranslator).OrderBy(m => m.SizeGB).FirstOrDefault();
            string server = Path.Combine(llamaDir, Platform.Exe("llama-server"));
            if (tm == null || !File.Exists(server)) return;
            Con.Info("Testing the translator (" + tm.Name + "); loading it can take a minute the first time...");
            var tr = new Translator(server, Platform.EnginePath(tm.PathIn(appDir))) { Log = s => Con.Info(s.Trim()) };
            try
            {
                var sw = Stopwatch.StartNew();
                tr.Start(plan.Flavor != "cpu", Math.Max(2, Math.Min(8, Environment.ProcessorCount)));
                string text = tr.Translate("سلام، امروز حالت چطور است؟", "English");
                Con.Good("Translator: OK in " + sw.Elapsed.TotalSeconds.ToString("0") + " s: \"" + text + "\"");
            }
            catch (Exception e)
            {
                keepDownloads = true;
                Con.Warn("The translator did not work: " + e.Message);
            }
            finally { tr.Dispose(); }
        }

        void TestEngine(string name, string exe, string[] args)
        {
            var log = new StringBuilder();
            int code;
            try
            {
                var psi = new ProcessStartInfo(exe)
                {
                    UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
                    WorkingDirectory = engineDir,
                };
                foreach (var a in args) psi.ArgumentList.Add(a);
                using (var p = Process.Start(psi))
                {
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (log) log.AppendLine(e.Data); };
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (log) log.AppendLine(e.Data); };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(600000)) { try { p.Kill(true); } catch { } }
                    p.WaitForExit();
                    code = p.ExitCode;
                }
            }
            catch (Exception e) { Con.Warn(name + " could not start: " + e.Message); return; }
            string text = log.ToString();
            var dev = Regex.Match(text, @"Device \d+: ([^,\n]+)");
            bool usedGpu = Regex.IsMatch(text, @"CUDA0|using CUDA|Vulkan0|using Vulkan|MTL0|using Metal|Metal backend|ggml_metal_init");
            if (code != 0)
            {
                foreach (var l in text.Split('\n').Where(l => l.Trim().Length > 0).TakeLast(8)) Console.WriteLine("    " + l.TrimEnd());
                Con.Warn(name + " could not run (code " + code + ").");
            }
            else if (usedGpu) Con.Good(name + ": OK on the graphics card" + (dev.Success ? " (" + dev.Groups[1].Value.Trim() + ")" : ""));
            else if (plan.Flavor != "cpu" && !(Platform.Windows && plan.Flavor == "vulkan"))
                Con.Warn(name + ": OK, but the graphics card was not used. Update the graphics driver; it still works, just slower.");
            else Con.Good(name + ": OK on the processor.");
        }

        // ---------------------------------------------------------------- done

        void Finish()
        {
            if (!keepDownloads) try { Directory.Delete(downloads, true); } catch { }
            Console.WriteLine();
            Con.Banner("Done.", "Models: " + string.Join(", ", installed.Select(m => m.Name)));
            Con.Info("Program folder:  " + appDir);
            Con.Info("Your settings:   " + Platform.ConfigDir);
            Con.Info("Start it from:   " + (Platform.Windows ? "the desktop or the Start menu" : Platform.Mac ? "Applications > WhisperX Lite" : "the applications menu"));
            if (Con.Warnings.Count > 0)
            {
                Console.WriteLine();
                Con.Info("Notes:");
                foreach (var w in Con.Warnings) Con.Info(" - " + w);
            }
            if (oldPythonRoots.Count > 0)
            {
                Console.WriteLine();
                Con.Info("The old Python version is still in: " + string.Join(", ", oldPythonRoots));
                Con.Info("Once you are happy with WhisperX Lite you can delete that folder to free several GB.");
            }
            Console.WriteLine();
            if (!Con.Quiet && Con.YesNo("Open WhisperX Lite now?", true)) Launch();
        }

        void Launch()
        {
            try
            {
                if (Platform.Mac) Process.Start(new ProcessStartInfo("open", "-a \"WhisperX Lite\"") { UseShellExecute = false });
                else Process.Start(new ProcessStartInfo(Path.Combine(appDir, Platform.Exe("WhisperXLite"))) { UseShellExecute = Platform.Windows, WorkingDirectory = appDir });
            }
            catch (Exception e) { Con.Info("Could not open it (" + e.Message + ")."); }
        }
    }
}

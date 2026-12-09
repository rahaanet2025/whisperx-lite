// wxl-setup: the installer, and a few tools for the command line.
//
//   wxl-setup                          install, update or add models (asks questions)
//   wxl-setup install [--dir D] [--models 1,3,7] [--yes]
//   wxl-setup transcribe [--model NAME] [--translate en,tr] [--out DIR] FILES...
//   wxl-setup fix FILE.srt ...         word-list corrections -> FILE.fixed.srt
//   wxl-setup convert FOLDER OUT.bin   Hugging Face Whisper model -> whisper.cpp file
//   wxl-setup uninstall [--all]
//   wxl-setup selftest                 checks used by the build

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;

namespace WhisperLite.Setup
{
    static class Program
    {
        static int Main(string[] args)
        {
            Con.Init();
            var rest = new List<string>(args);
            string cmd = rest.Count > 0 && !rest[0].StartsWith("-") ? rest[0].ToLowerInvariant() : "install";
            if (rest.Count > 0 && !rest[0].StartsWith("-")) rest.RemoveAt(0);
            try
            {
                switch (cmd)
                {
                    case "install": return Install(rest);
                    case "transcribe": return Transcribe(rest);
                    case "fix": return Fix(rest);
                    case "convert": return rest.Count == 2 ? Convert(rest[0], rest[1]) : Usage();
                    case "uninstall": return Uninstall(rest);
                    case "selftest": return SelfTest.Run();
                    case "_noise":
                        // used by the self-test: much more on stderr than a pipe holds
                        Console.Error.Write(new string('x', 300000));
                        Console.Out.Write("quiet ok");
                        return 0;
                    case "version": case "--version":
                        Console.WriteLine("WhisperX Lite " + Version());
                        return 0;
                    default: return Usage();
                }
            }
            catch (Exception e)
            {
                Con.EndProgress();
                Console.WriteLine();
                Console.WriteLine("  [error] " + e.Message);
                if (Environment.GetEnvironmentVariable("WXL_DEBUG") == "1") Console.WriteLine(e);
                Con.Pause();
                return 1;
            }
        }

        public static string Version() =>
            Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "?";

        static int Usage()
        {
            Console.WriteLine("WhisperX Lite " + Version());
            Console.WriteLine("  wxl-setup                          install, update or add models");
            Console.WriteLine("  wxl-setup install [--dir D] [--models 1,3,7] [--yes]");
            Console.WriteLine("  wxl-setup transcribe [--model NAME] [--translate en,fa,tr] [--out DIR] FILES...");
            Console.WriteLine("  wxl-setup fix FILE.srt ...");
            Console.WriteLine("  wxl-setup convert FOLDER OUT.bin");
            Console.WriteLine("  wxl-setup uninstall [--all]");
            return 2;
        }

        static string Option(List<string> a, string name)
        {
            int i = a.IndexOf(name);
            if (i < 0) return null;
            if (i + 1 >= a.Count) throw new ArgumentException(name + " needs a value");
            string v = a[i + 1];
            a.RemoveRange(i, 2);
            return v;
        }

        static bool Flag(List<string> a, string name)
        {
            bool has = a.Remove(name);
            return has;
        }

        static int Install(List<string> a)
        {
            string dir = Option(a, "--dir");
            string models = Option(a, "--models");
            Con.Quiet = Flag(a, "--yes") | Flag(a, "-y");
            var list = models == null ? null : models.Split(',', ' ').Where(s => s.Trim().Length > 0).Select(s => int.Parse(s.Trim())).ToList();
            return new Wizard(dir, list).Run();
        }

        public static string FindAppDir()
        {
            string env = Environment.GetEnvironmentVariable("WXL_HOME");
            if (!string.IsNullOrEmpty(env) && Directory.Exists(env)) return env;
            string here = AppContext.BaseDirectory;
            if (Directory.Exists(Path.Combine(here, "engine"))) return here;
            string rec = Wizard.RecordedDir();
            if (rec != null && Directory.Exists(rec)) return rec;
            throw new Exception("WhisperX Lite is not installed yet. Run wxl-setup without arguments first.");
        }

        static int Transcribe(List<string> a)
        {
            string appDir = FindAppDir();
            var settings = new Settings(appDir);
            string model = Option(a, "--model") ?? settings.Get("model", "Persian givia turbo");
            string translate = Option(a, "--translate") ?? "";
            string outDir = Option(a, "--out");
            string translator = Option(a, "--translator") ?? settings.Get("translator", "Hy-MT3 7B");
            bool cpu = Flag(a, "--cpu");
            bool noFix = Flag(a, "--no-fix");
            if (a.Count == 0) { Console.WriteLine("  no files given"); return 2; }

            string modelPath = File.Exists(model) ? model : Path.Combine(appDir, "models", model + ".bin");
            if (!File.Exists(modelPath)) throw new Exception("model not found: " + model + " (installed: " +
                string.Join(", ", Directory.GetFiles(Path.Combine(appDir, "models"), "*.bin").Select(Path.GetFileNameWithoutExtension)) + ")");
            var o = new JobOptions
            {
                ModelPath = modelPath,
                UseGpu = !cpu,
                FixWords = !noFix,
                SkipExisting = false,
                OutputFolder = outDir,
                TranslatorPath = Path.Combine(appDir, "models", "translate", translator + ".gguf"),
            };
            foreach (var c in translate.Split(',').Select(s => s.Trim().ToLowerInvariant()).Where(s => s.Length > 0))
                o.TranslateTo.Add(c);

            var engine = new Engine(appDir) { Log = s => Console.WriteLine(s) };
            string lastStage = "";
            engine.Stage = (t, f) =>
            {
                string head = t.Split(' ')[0];
                if (head != lastStage) { Con.EndProgress(); lastStage = head; }
                Con.Percent(t, f);
            };
            Console.CancelKeyPress += (s, e) => { e.Cancel = true; engine.Cancel(); };
            int failed = 0;
            var files = new List<string>();
            foreach (var f in a)
            {
                if (Directory.Exists(f)) files.AddRange(Directory.GetFiles(f, "*", SearchOption.AllDirectories).Where(Engine.IsMedia).OrderBy(x => x));
                else files.Add(f);
            }
            try
            {
                foreach (var f in files)
                {
                    Console.WriteLine(Path.GetFileName(f));
                    var r = engine.Run(Path.GetFullPath(f), o);
                    Con.EndProgress();
                    Console.WriteLine("  -> " + r.State + ": " + r.Message);
                    if (r.State == JobState.Failed) failed++;
                    if (r.State == JobState.Cancelled) break;
                }
            }
            finally { engine.EndQueue(); }
            return failed == 0 ? 0 : 1;
        }

        static int Fix(List<string> a)
        {
            var fixer = TradingFixer.Load(Engine.WordListPath(SafeAppDir()));
            Console.WriteLine("  " + fixer.RuleCount + " rules");
            int bad = 0;
            foreach (var f in a)
            {
                if (!File.Exists(f)) { Console.WriteLine("  not found: " + f); bad++; continue; }
                Console.WriteLine(fixer.FixFile(f).Summary());
            }
            return bad == 0 ? 0 : 1;
        }

        static string SafeAppDir()
        {
            try { return FindAppDir(); } catch { return AppContext.BaseDirectory; }
        }

        static int Convert(string folder, string output)
        {
            var c = new ModelConverter();
            c.Log = s => Console.WriteLine(s);
            c.Progress = p => Con.Percent("converting", p);
            var sw = Stopwatch.StartNew();
            c.Convert(Path.GetFullPath(folder), Path.GetFullPath(output));
            Con.EndProgress();
            Console.WriteLine("  done in " + (int)sw.Elapsed.TotalSeconds + " s: " + output);
            return 0;
        }

        static int Uninstall(List<string> a)
        {
            bool all = Flag(a, "--all");
            string appDir = Wizard.RecordedDir();
            Con.Banner("WhisperX Lite - remove", "");
            Con.Explain("This removes the program folder with its engines and models, and the shortcuts. " +
                        (all ? "Your settings and word list are removed too." :
                               "Your settings and your word list stay in " + Platform.ConfigDir + " (add --all to remove them too)."));
            if (appDir == null || !Directory.Exists(appDir)) { Con.Info("No installation recorded."); }
            else if (Con.YesNo("Delete " + appDir + " (models included)?", false))
            {
                try { Directory.Delete(appDir, true); Con.Good("Deleted " + appDir); }
                catch (Exception e) { Con.Warn("Could not delete everything: " + e.Message); }
            }
            try
            {
                if (Platform.Windows)
                    foreach (var d in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.Programs })
                        File.Delete(Path.Combine(Environment.GetFolderPath(d), "WhisperX Lite.lnk"));
                else if (Platform.Mac)
                {
                    string app = Path.Combine(Platform.Home, "Applications", "WhisperX Lite.app");
                    if (Directory.Exists(app)) Directory.Delete(app, true);
                }
                else File.Delete(Path.Combine(Platform.Home, ".local", "share", "applications", "whisperx-lite.desktop"));
                Con.Good("Shortcuts removed.");
            }
            catch { }
            try
            {
                if (all) Directory.Delete(Platform.ConfigDir, true);
                else File.Delete(Path.Combine(Platform.ConfigDir, "install.ini"));
            }
            catch { }
            return 0;
        }
    }
}

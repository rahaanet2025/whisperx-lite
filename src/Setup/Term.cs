// The installer's console: numbered steps, short explanations, questions with
// defaults, and one progress line that redraws in place.

using System;
using System.Collections.Generic;
using System.Text;

namespace WhisperLite.Setup
{
    static class Con
    {
        public static int StepNo, StepCount = 11;
        public static readonly List<string> Warnings = new List<string>();
        public static bool Quiet;   // --yes: take every default, never wait for a key

        static int Width
        {
            get { try { return Math.Max(60, Math.Min(100, Console.WindowWidth)); } catch { return 80; } }
        }

        public static void Init()
        {
            try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }
            try { Console.InputEncoding = new UTF8Encoding(false); } catch { }
        }

        static void Color(ConsoleColor c, Action a)
        {
            var old = Console.ForegroundColor;
            try { Console.ForegroundColor = c; a(); } finally { Console.ForegroundColor = old; }
        }

        public static void Banner(string title, string sub)
        {
            string line = new string('=', Math.Min(Width - 2, 64));
            Console.WriteLine();
            Color(ConsoleColor.Cyan, () =>
            {
                Console.WriteLine("  " + line);
                Console.WriteLine("    " + title);
                if (sub.Length > 0) Console.WriteLine("    " + sub);
                Console.WriteLine("  " + line);
            });
        }

        // A new step: its number, title, and a few lines on what it does and why.
        public static void Step(string title, string why = null)
        {
            StepNo++;
            Console.WriteLine();
            Color(ConsoleColor.Cyan, () => Console.WriteLine(string.Format("[{0}/{1}] {2}", StepNo, StepCount, title)));
            if (!string.IsNullOrEmpty(why)) Explain(why);
        }

        // Grey, wrapped explanation text.
        public static void Explain(string text)
        {
            Color(ConsoleColor.DarkGray, () =>
            {
                foreach (var para in text.Split('\n'))
                    foreach (var l in Wrap(para, Width - 6)) Console.WriteLine("    " + l);
            });
        }

        public static IEnumerable<string> Wrap(string text, int width)
        {
            var words = text.Split(' ');
            var sb = new StringBuilder();
            foreach (var w in words)
            {
                if (sb.Length > 0 && sb.Length + 1 + w.Length > width)
                {
                    yield return sb.ToString();
                    sb.Clear();
                }
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(w);
            }
            yield return sb.ToString();
        }

        public static void Info(string text) { EndProgress(); Console.WriteLine("  " + text); }
        public static void Good(string text) { EndProgress(); Color(ConsoleColor.Green, () => Console.WriteLine("  " + text)); }
        public static void Warn(string text)
        {
            EndProgress();
            Color(ConsoleColor.Yellow, () => Console.WriteLine("  [!] " + text));
            Warnings.Add(text);
        }

        public static void Fail(string text)
        {
            EndProgress();
            Console.WriteLine();
            Color(ConsoleColor.Red, () =>
            {
                Console.WriteLine("  [X] " + text);
                Console.WriteLine("  Fix the problem above and run the installer again: finished steps are kept,");
                Console.WriteLine("  and downloads continue where they stopped.");
            });
            Pause();
            Environment.Exit(1);
        }

        public static void Pause()
        {
            if (Quiet || Console.IsInputRedirected) return;
            Console.WriteLine();
            Console.Write("  Press Enter to close... ");
            try { Console.ReadLine(); } catch { }
        }

        public static string Ask(string question, string def)
        {
            EndProgress();
            if (Quiet || Console.IsInputRedirected) { Console.WriteLine("  " + question + " " + def); return def; }
            Console.Write("  " + question + " ");
            string a = null;
            try { a = Console.ReadLine(); } catch { }
            return string.IsNullOrWhiteSpace(a) ? def : a.Trim();
        }

        public static bool YesNo(string question, bool def)
        {
            string a = Ask(question + (def ? " [Y/n]" : " [y/N]"), def ? "y" : "n");
            return a.Trim().ToLowerInvariant().StartsWith("y");
        }

        // ---------------------------------------------------------------- progress

        static bool inProgress;
        static DateTime lastDraw;

        public static void Progress(string label, long done, long total, double bytesPerSec)
        {
            if (Console.IsOutputRedirected)
            {
                // logs: one line every 10%
                return;
            }
            if ((DateTime.UtcNow - lastDraw).TotalMilliseconds < 200 && done < total) return;
            lastDraw = DateTime.UtcNow;
            var sb = new StringBuilder("\r  ");
            if (total > 0)
            {
                double f = Math.Min(1, (double)done / total);
                int bar = 24, full = (int)(f * bar);
                sb.Append('[').Append(new string('#', full)).Append(new string('.', bar - full)).Append("] ");
                sb.Append(((int)(f * 100)).ToString().PadLeft(3)).Append("%  ");
                sb.Append(Size(done)).Append(" / ").Append(Size(total));
                if (bytesPerSec > 0)
                {
                    sb.Append("  ").Append(Size((long)bytesPerSec)).Append("/s");
                    double left = (total - done) / bytesPerSec;
                    if (done < total) sb.Append("  ").Append(Duration(left)).Append(" left");
                }
            }
            else sb.Append(Size(done)).Append("  ").Append(label);
            string s = sb.ToString();
            int w = Width - 1;
            if (s.Length > w) s = s.Substring(0, w);
            Console.Write(s.PadRight(w));
            inProgress = true;
        }

        public static void Percent(string label, double fraction)
        {
            if (Console.IsOutputRedirected) return;
            if ((DateTime.UtcNow - lastDraw).TotalMilliseconds < 200 && fraction < 1) return;
            lastDraw = DateTime.UtcNow;
            int bar = 24, full = (int)(Math.Min(1, fraction) * bar);
            string s = "\r  [" + new string('#', full) + new string('.', bar - full) + "] " +
                       ((int)(fraction * 100)).ToString().PadLeft(3) + "%  " + label;
            int w = Width - 1;
            if (s.Length > w) s = s.Substring(0, w);
            Console.Write(s.PadRight(w));
            inProgress = true;
        }

        public static void EndProgress()
        {
            if (!inProgress) return;
            inProgress = false;
            Console.WriteLine();
        }

        public static string Size(long bytes)
        {
            if (bytes >= 1L << 30) return (bytes / 1073741824.0).ToString("0.0") + " GB";
            if (bytes >= 1L << 20) return (bytes / 1048576.0).ToString("0") + " MB";
            if (bytes >= 1L << 10) return (bytes / 1024.0).ToString("0") + " KB";
            return bytes + " B";
        }

        public static string Duration(double s)
        {
            if (s < 0 || double.IsNaN(s) || double.IsInfinity(s)) return "?";
            if (s < 60) return (int)s + " s";
            if (s < 3600) return (int)(s / 60) + " min";
            return (int)(s / 3600) + " h " + (int)(s % 3600 / 60) + " min";
        }
    }
}

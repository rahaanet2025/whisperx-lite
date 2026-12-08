// Subtitle translation with a local translation model (Tencent Hy-MT3, GGUF)
// run by llama.cpp's llama-server on this computer. Nothing is sent online.
//
// Lines are translated a few at a time, so the model sees the sentences around
// each line. If the model returns a different number of lines than it was given,
// that group is translated again line by line, so timings always stay aligned.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace WhisperLite
{
    public static class Lang
    {
        public static readonly string[] Codes = { "en", "fa", "tr" };
        public static string Name(string code)
        {
            switch (code) { case "en": return "English"; case "fa": return "Persian"; case "tr": return "Turkish"; default: return code; }
        }

        // Good enough for these three languages: Persian script, Turkish letters, else English
        public static string Detect(IEnumerable<string> lines)
        {
            int arabic = 0, turkish = 0, latin = 0;
            foreach (var l in lines)
                foreach (char c in l)
                {
                    if (c >= '؀' && c <= 'ۿ') arabic++;
                    else if ("ğĞşŞıİçÇöÖüÜ".IndexOf(c) >= 0) turkish++;
                    else if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) latin++;
                }
            if (arabic > latin) return "fa";
            if (turkish > 0 && turkish * 40 >= latin) return "tr";
            return "en";
        }
    }

    // Child processes die with the app (no stray llama-server holding the graphics card).
    // Windows does this for us with a job object; elsewhere the app stops them on exit.
    static class ChildJob
    {
        static readonly List<Process> others = new List<Process>();
        static bool hooked;

        public static void Track(Process p)
        {
            if (OperatingSystem.IsWindows()) { Add(p); return; }
            lock (others)
            {
                others.Add(p);
                if (!hooked)
                {
                    hooked = true;
                    AppDomain.CurrentDomain.ProcessExit += (s, e) => KillAll();
                }
            }
        }

        public static void KillAll()
        {
            lock (others)
            {
                foreach (var p in others) try { if (!p.HasExited) p.Kill(true); } catch { }
                others.Clear();
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Basic
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct IoCounters { public ulong a, b, c, d, e, f; }
        [StructLayout(LayoutKind.Sequential)]
        struct Extended
        {
            public Basic BasicLimitInformation;
            public IoCounters IoInfo;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int cls, ref Extended info, int size);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        static IntPtr job = IntPtr.Zero;

        static void Add(Process p)
        {
            try
            {
                if (job == IntPtr.Zero)
                {
                    var j = CreateJobObject(IntPtr.Zero, null);
                    var info = new Extended();
                    info.BasicLimitInformation.LimitFlags = 0x2000;   // kill on job close
                    if (!SetInformationJobObject(j, 9, ref info, Marshal.SizeOf(typeof(Extended)))) return;
                    job = j;
                }
                AssignProcessToJobObject(job, p.Handle);
            }
            catch { }
        }
    }

    public class Translator : IDisposable
    {
        public Action<string> Log = delegate { };
        public Func<bool> Cancelled = () => false;
        readonly string exe, model;
        Process proc;
        int port;
        readonly Queue<string> tail = new Queue<string>();
        static readonly HttpClient Http = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromMinutes(5) };

        public Translator(string serverExe, string modelPath) { exe = serverExe; model = modelPath; }

        static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int p = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return p;
        }

        public void Start(bool gpu, int threads)
        {
            port = FreePort();
            var args = new List<string> { "-m", model, "--host", "127.0.0.1", "--port", port.ToString(),
                                          "-c", "4096", "-np", "1", "--no-webui", "--jinja", "--reasoning-budget", "0",
                                          "-t", threads.ToString() };
            if (!gpu) { args.Add("-ngl"); args.Add("0"); }
            var psi = new ProcessStartInfo(exe, Engine.Args(args.ToArray()))
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
                WorkingDirectory = Path.GetDirectoryName(exe),
            };
            proc = new Process { StartInfo = psi };
            DataReceivedEventHandler keep = (s, e) =>
            {
                if (e.Data == null) return;
                lock (tail) { tail.Enqueue(e.Data); if (tail.Count > 12) tail.Dequeue(); }
            };
            proc.OutputDataReceived += keep;
            proc.ErrorDataReceived += keep;
            proc.Start();
            ChildJob.Track(proc);
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            var sw = Stopwatch.StartNew();
            while (true)
            {
                if (Cancelled()) throw new OperationCanceledException();
                if (proc.HasExited) throw new Exception("the translator could not start (" + Tail() + ")");
                if (sw.Elapsed.TotalSeconds > 240) throw new Exception("the translator took too long to start (" + Tail() + ")");
                try
                {
                    using (var cts = new CancellationTokenSource(2000))
                    using (var res = Http.GetAsync("http://127.0.0.1:" + port + "/health", cts.Token).GetAwaiter().GetResult())
                        if (res.StatusCode == HttpStatusCode.OK) break;
                }
                catch { }
                Thread.Sleep(400);
            }
            string dev = Tail();
            var m = Regex.Match(dev, @"Device \d+: ([^,]+)");
            Log("  translator ready in " + (int)sw.Elapsed.TotalSeconds + " s" + (m.Success ? " on " + m.Groups[1].Value.Trim() : ""));
        }

        public bool Alive { get { try { return proc != null && !proc.HasExited; } catch { return false; } } }

        string Tail()
        {
            lock (tail) return string.Join(" | ", tail.Where(l => l.Trim().Length > 0).ToArray());
        }

        // One request: translate `text` into the language called `target`
        public string Translate(string text, string target)
        {
            if (Cancelled()) throw new OperationCanceledException();
            string prompt = "Translate the following segment into " + target + ", without additional explanation.\n\n" + text;
            var body = new Dictionary<string, object>
            {
                { "messages", new object[] { new Dictionary<string, object> { { "role", "user" }, { "content", prompt } } } },
                { "temperature", 0.7 }, { "top_p", 0.6 }, { "top_k", 20 }, { "repeat_penalty", 1.05 },
                { "max_tokens", Math.Max(256, text.Length * 4) },
                { "chat_template_kwargs", new Dictionary<string, object> { { "enable_thinking", false } } },
            };
            string data = Json.Write(body);
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    using (var content = new StringContent(data, Encoding.UTF8, "application/json"))
                    using (var res = Http.PostAsync("http://127.0.0.1:" + port + "/v1/chat/completions", content).GetAwaiter().GetResult())
                    {
                        string json = res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                        if (!res.IsSuccessStatusCode) throw new Exception("HTTP " + (int)res.StatusCode + " " + json);
                        return Clean(Json.Get(Json.Parse(json), "choices", 0, "message", "content") as string ?? "");
                    }
                }
                catch (Exception e)
                {
                    if (Cancelled()) throw new OperationCanceledException();
                    if (proc.HasExited || attempt >= 2) throw new Exception("translation failed (" + e.Message + "; " + Tail() + ")");
                    Thread.Sleep(1000);
                }
            }
        }

        static string Clean(string s)
        {
            s = Regex.Replace(s, @"<think>[\s\S]*?</think>", "");
            s = s.Trim();
            if (s.Length > 1 && ((s[0] == '"' && s[s.Length - 1] == '"') || (s[0] == '“' && s[s.Length - 1] == '”')))
                s = s.Substring(1, s.Length - 2).Trim();
            return s;
        }

        public void Dispose()
        {
            try { if (proc != null && !proc.HasExited) { proc.Kill(true); proc.WaitForExit(5000); } } catch { }
            proc = null;
        }

        // Translate subtitle texts in small groups, keeping one output line per input line
        public List<string> TranslateLines(IList<string> lines, string target, Action<int> progress)
        {
            var result = new List<string>(new string[lines.Count]);
            int i = 0;
            while (i < lines.Count)
            {
                var group = new List<int>();
                int chars = 0;
                while (i < lines.Count && group.Count < 8 && (group.Count == 0 || chars + lines[i].Length < 600))
                {
                    group.Add(i);
                    chars += lines[i].Length;
                    i++;
                }
                bool done = false;
                if (group.Count > 1)
                {
                    string joined = string.Join("\n", group.Select(k => lines[k]).ToArray());
                    var outLines = Translate(joined, target).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
                    if (outLines.Count == group.Count)
                    {
                        for (int k = 0; k < group.Count; k++) result[group[k]] = outLines[k];
                        done = true;
                    }
                }
                if (!done)
                    foreach (int k in group)
                        result[k] = lines[k].Trim().Length == 0 ? "" : Translate(lines[k], target).Replace("\n", " ").Trim();
                progress(i);
            }
            return result;
        }
    }

    public static class SrtFile
    {
        static readonly Regex Time = new Regex(@"(\d+):(\d+):(\d+)[,.](\d+)\s*-->\s*(\d+):(\d+):(\d+)[,.](\d+)");

        public static List<Cue> Read(string path)
        {
            var cues = new List<Cue>();
            string raw = File.ReadAllText(path, Encoding.UTF8).TrimStart('﻿');
            foreach (var block in Regex.Split(raw.Trim(), @"\r?\n\s*\r?\n"))
            {
                var lines = Regex.Split(block.Trim(), "\r\n|\n|\r");
                int t = Array.FindIndex(lines, l => Time.IsMatch(l));
                if (t < 0) continue;
                var m = Time.Match(lines[t]);
                Func<int, double> sec = g => int.Parse(m.Groups[g].Value) * 3600 + int.Parse(m.Groups[g + 1].Value) * 60
                                              + int.Parse(m.Groups[g + 2].Value) + int.Parse(m.Groups[g + 3].Value.PadRight(3, '0').Substring(0, 3)) / 1000.0;
                string text = string.Join(" ", lines.Skip(t + 1).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray());
                cues.Add(new Cue { Start = sec(1), End = sec(5), Text = text });
            }
            return cues;
        }
    }
}

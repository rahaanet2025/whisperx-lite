// The transcription pipeline. For each file:
//   1. ffmpeg turns the audio track into 16 kHz mono WAV
//   2. the Silero speech detector (whisper.cpp) finds where people speak
//   3. speech is cut into pieces of a few seconds at the quietest moments
//   4. whisper.cpp transcribes every piece in one run (model loaded once)
//   5. each piece becomes one subtitle, timed by the speech detector
//
// This is how WhisperX used these Persian models too (speech detection, then
// text without timestamp tokens), so the models see what they were trained on.
//
// Translation (optional) follows: a local llama.cpp server runs the translation
// model. It is started once and kept loaded for the whole queue.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace WhisperLite
{
    public class JobOptions
    {
        public string ModelPath;
        public bool Srt = true, Vtt, Txt;
        public bool FixWords = true;
        public bool UseGpu = true;
        public bool SkipExisting = true;
        public string OutputFolder;         // null or empty = next to each file
        public double MaxPiece = 8.0;       // seconds per subtitle (at most)
        public int Threads = Math.Max(2, Math.Min(8, Environment.ProcessorCount));
        public ModelInfo Model { get { return ModelInfo.Describe(ModelPath); } }
        public List<string> TranslateTo = new List<string>();   // language codes, e.g. "en"
        public string TranslatorPath;                            // .gguf file
        public bool HintWords;              // give the model the corrected words from the word list as a hint
    }

    public enum JobState { Waiting, Working, Done, Skipped, Failed, Cancelled }

    public class JobResult
    {
        public JobState State;
        public string Message = "";
        public string MainOutput;
        public double AudioSeconds, Seconds;
        public string Device = "";
    }

    public class Engine
    {
        public readonly string AppDir, EngineDir, TempRoot;
        public Action<string> Log = delegate { };
        public Action<string, double> Stage = delegate { };   // text, 0..1 within this file
        public Action<string> Preview = delegate { };

        volatile bool cancelled;
        Process current;
        readonly object gate = new object();

        public Engine(string appDir)
        {
            AppDir = Path.GetFullPath(appDir);
            EngineDir = Path.Combine(AppDir, "engine");
            TempRoot = Path.Combine(AppDir, "temp");
        }

        static string Exe(string name) { return Platform.Exe(name); }
        public string WordList { get { return WordListPath(AppDir); } }

        // Your corrections live with your settings, so reinstalling never touches them.
        // An earlier version kept them next to the program; that copy is taken over.
        public static string WordListPath(string appDir)
        {
            string mine = Path.Combine(Platform.ConfigDir, "trading-words.txt");
            string old = Path.Combine(appDir, "trading-words.txt");
            try
            {
                if (!File.Exists(mine) && File.Exists(old))
                {
                    Directory.CreateDirectory(Platform.ConfigDir);
                    File.Copy(old, mine);
                }
            }
            catch { }
            return File.Exists(mine) ? mine : old;
        }
        public string Cli { get { return Path.Combine(EngineDir, Exe("whisper-cli")); } }
        public string VadExe { get { return Path.Combine(EngineDir, Exe("whisper-vad-speech-segments")); } }
        public string ParakeetCli { get { return Path.Combine(EngineDir, Exe("parakeet-cli")); } }
        public string LlamaServer { get { return Path.Combine(EngineDir, "llama", Exe("llama-server")); } }
        double spanEnd = 0.99;     // where transcription progress ends (translation follows)
        Translator translator;

        public string VadModel
        {
            get
            {
                if (!Directory.Exists(EngineDir)) return null;
                return Directory.GetFiles(EngineDir, "ggml-silero*.bin").OrderByDescending(f => f).FirstOrDefault();
            }
        }

        public string Ffmpeg
        {
            get
            {
                string local = Path.Combine(EngineDir, Exe("ffmpeg"));
                if (File.Exists(local)) return local;
                foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
                {
                    try
                    {
                        string p = Path.Combine(dir.Trim('"'), Exe("ffmpeg"));
                        if (File.Exists(p)) return p;
                    }
                    catch { }
                }
                return null;
            }
        }

        public string MissingParts()
        {
            var l = new List<string>();
            if (!File.Exists(Cli)) l.Add(Path.Combine("engine", Exe("whisper-cli")));
            if (Ffmpeg == null) l.Add(Path.Combine("engine", Exe("ffmpeg")));
            return string.Join(", ", l.ToArray());
        }

        public void Cancel()
        {
            cancelled = true;
            StopTranslator();
            lock (gate)
            {
                try { if (current != null && !current.HasExited) current.Kill(); } catch { }
            }
        }

        public static readonly string[] MediaExtensions = {
            ".mp4", ".mkv", ".mov", ".avi", ".wmv", ".flv", ".webm", ".m4v", ".ts", ".mts", ".m2ts", ".3gp",
            ".mpg", ".mpeg", ".vob", ".mp3", ".wav", ".m4a", ".aac", ".flac", ".ogg", ".oga", ".opus", ".wma",
            ".amr", ".aiff", ".aif", ".mka" };

        public static bool IsMedia(string path)
        {
            return MediaExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());
        }

        public static string OutputBase(string input, JobOptions o)
        {
            string dir = string.IsNullOrEmpty(o.OutputFolder) ? Path.GetDirectoryName(input) : o.OutputFolder;
            return Path.Combine(dir, Path.GetFileNameWithoutExtension(input));
        }

        public static string FirstOutput(string input, JobOptions o)
        {
            string b = OutputBase(input, o);
            return b + (o.Srt ? ".srt" : o.Vtt ? ".vtt" : ".txt");
        }

        // ------------------------------------------------------------------ one file

        public JobResult Run(string input, JobOptions o)
        {
            cancelled = false;
            var res = new JobResult();
            var sw = Stopwatch.StartNew();
            string work = null;
            try
            {
                spanEnd = o.TranslateTo.Count > 0 ? 0.70 : 0.99;
                if (string.Equals(Path.GetExtension(input), ".srt", StringComparison.OrdinalIgnoreCase))
                    return FromSrt(input, input, res, o, true);

                if (o.SkipExisting && File.Exists(FirstOutput(input, o)))
                {
                    string existing = OutputBase(input, o) + ".srt";
                    if (File.Exists(existing) && MissingTranslations(OutputBase(input, o), o).Count > 0)
                        return FromSrt(existing, input, res, o, false);
                    res.State = JobState.Skipped;
                    res.Message = "already has subtitles";
                    res.MainOutput = FirstOutput(input, o);
                    return res;
                }
                if (!File.Exists(o.ModelPath)) throw new Exception("Model file not found: " + o.ModelPath);
                if (o.Model.Parakeet && !File.Exists(ParakeetCli))
                    throw new Exception("the Parakeet engine is missing. Run the installer again.");
                string missing = MissingParts();
                if (missing.Length > 0) throw new Exception("Missing: " + missing + ". Run the installer again.");

                work = MakeWorkDir();

                // 1. audio
                Stage("Reading audio", 0);
                string wav = Path.Combine(work, "audio.wav");
                ExtractAudio(input, wav);
                Check();
                var info = Wav.Read(wav);
                res.AudioSeconds = info.Seconds;
                if (info.Samples < Wav.Rate / 4) throw new Exception("the file has no usable audio");

                // 2. speech
                Stage("Finding speech", 0.04);
                var speech = DetectSpeech(wav, info, o);
                Check();
                var energy = Wav.FrameEnergy(info);
                var pieces = Plan(speech, energy, info.Seconds, o.MaxPiece);
                Log(string.Format("  {0} of audio, {1} speech pieces", Clock(info.Seconds), pieces.Count));

                var cues = new List<Cue>();
                if (pieces.Count > 0)
                {
                    // 3. cut
                    for (int i = 0; i < pieces.Count; i++)
                        Wav.WriteSlice(info, pieces[i].AudioFrom, pieces[i].AudioTo, Path.Combine(work, PieceName(i)));
                    try { File.Delete(wav); } catch { }

                    // 4. transcribe
                    string device = Transcribe(work, pieces.Count, o);
                    res.Device = device;
                    Check();

                    // 5. assemble
                    int empty = 0;
                    for (int i = 0; i < pieces.Count; i++)
                    {
                        string txt = Path.Combine(work, PieceName(i) + ".txt");
                        string text = File.Exists(txt)
                            ? string.Join(" ", File.ReadAllLines(txt, Encoding.UTF8).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray())
                            : "";
                        text = Regex.Replace(text, @"\s+", " ").Trim();
                        if (text.Length == 0 || IsNoise(text)) { empty++; continue; }
                        AddCues(cues, pieces[i].Start, pieces[i].End, text);
                    }
                    if (empty > 0) Log("  " + empty + " piece(s) gave no text (music, noise or very short sounds)");
                }
                else
                    Log("  no speech found in this file");

                // 6. save
                Stage("Saving", spanEnd);
                string outBase = OutputBase(input, o);
                Directory.CreateDirectory(Path.GetDirectoryName(outBase));
                if (o.Srt) SubtitleWriter.Srt(cues, outBase + ".srt");
                if (o.Vtt) SubtitleWriter.Vtt(cues, outBase + ".vtt");
                if (o.Txt) SubtitleWriter.Txt(cues, outBase + ".txt");
                res.MainOutput = FirstOutput(input, o);

                string lang = o.Model.Language == "auto" ? Lang.Detect(cues.Select(c => c.Text)) : o.Model.Language;
                var source = cues;
                if (o.FixWords && lang == "fa")
                {
                    var fixer = TradingFixer.Load(WordList);
                    if (fixer.RuleCount > 0)
                    {
                        string fixIn = outBase + ".srt";
                        if (!o.Srt) SubtitleWriter.Srt(cues, fixIn);
                        var rep = fixer.FixFile(fixIn);
                        Log("  " + rep.Summary().Replace("\n", "\n  "));
                        if (!o.Srt) try { File.Delete(fixIn); } catch { }
                        source = SrtFile.Read(rep.Target);       // translate the corrected wording
                    }
                }
                string translated = TranslateAll(source, lang, outBase, o);

                res.State = JobState.Done;
                res.Seconds = sw.Elapsed.TotalSeconds;
                res.Message = string.Format("{0} subtitles{3}, {1}x real time{2}", cues.Count,
                    res.Seconds > 0 ? Math.Max(1, (int)Math.Round(res.AudioSeconds / res.Seconds)) : 0,
                    res.Device.Length > 0 ? " on " + res.Device : "", translated);
                return res;
            }
            catch (OperationCanceledException)
            {
                res.State = JobState.Cancelled;
                res.Message = "stopped";
                return res;
            }
            catch (Exception e)
            {
                res.State = cancelled ? JobState.Cancelled : JobState.Failed;
                res.Message = cancelled ? "stopped" : e.Message;
                return res;
            }
            finally
            {
                if (cancelled) StopTranslator();
                if (work != null && Environment.GetEnvironmentVariable("WXL_KEEP_TEMP") != "1") try { Directory.Delete(work, true); } catch { }
            }
        }

        // An existing subtitle file: trading-word fixes (Persian) and translations
        JobResult FromSrt(string srt, string input, JobResult res, JobOptions o, bool dropped)
        {
            var cues = SrtFile.Read(srt);
            string lang = Lang.Detect(cues.Select(c => c.Text));
            var parts = new List<string>();
            var source = cues;
            if (lang == "fa" && (dropped || o.FixWords))
            {
                string fixedPath = Path.ChangeExtension(srt, ".fixed.srt");
                if (dropped || !File.Exists(fixedPath))
                {
                    var fixer = TradingFixer.Load(WordList);
                    var rep = fixer.FixFile(srt);
                    Log("  " + rep.Summary().Replace("\n", "\n  "));
                    parts.Add(rep.Total + " corrections" + (rep.Flags.Count > 0 ? ", " + rep.Flags.Count + " to check" : ""));
                    res.MainOutput = rep.Target;
                }
                if (File.Exists(fixedPath)) source = SrtFile.Read(fixedPath);
            }
            string outBase = dropped ? Path.Combine(string.IsNullOrEmpty(o.OutputFolder) ? Path.GetDirectoryName(srt) : o.OutputFolder,
                                                    Path.GetFileNameWithoutExtension(srt))
                                     : OutputBase(input, o);
            string translated = TranslateAll(source, lang, outBase, o);
            if (translated.Length > 0) parts.Add(translated.TrimStart(' ', ',', '·').Trim());
            if (res.MainOutput == null) res.MainOutput = srt;
            res.State = JobState.Done;
            res.Message = parts.Count > 0 ? string.Join(", ", parts.ToArray()) : (lang == "fa" ? "nothing to fix" : "nothing to do");
            return res;
        }

        // ------------------------------------------------------------------ translation

        List<string> MissingTranslations(string outBase, JobOptions o)
        {
            return o.TranslateTo.Where(c => !File.Exists(outBase + "." + c + ".srt")).ToList();
        }

        // Returns a note like ", translated to English, Turkish" ("" if nothing was translated)
        string TranslateAll(List<Cue> cues, string lang, string outBase, JobOptions o)
        {
            var targets = o.TranslateTo.Where(c => c != lang).ToList();
            if (targets.Count == 0 || cues.Count == 0) return "";
            if (string.IsNullOrEmpty(o.TranslatorPath) || !File.Exists(o.TranslatorPath))
                throw new Exception("no translation model installed - run the installer and pick a translator");
            if (!File.Exists(LlamaServer)) throw new Exception("the translation engine is missing - run the installer again");

            // one translator for the whole queue: loading the model takes longer than
            // translating a typical video
            string key = Path.GetFullPath(o.TranslatorPath) + "|" + o.UseGpu;
            if (translator == null || translatorKey != key || !translator.Alive)
            {
                StopTranslator();
                Stage("Starting the translator", spanEnd);
                translator = new Translator(LlamaServer, Platform.EnginePath(Path.GetFullPath(o.TranslatorPath)))
                {
                    Log = s => Log(s),
                    Cancelled = () => cancelled,
                };
                translator.Start(o.UseGpu, o.Threads);
                translatorKey = key;
            }
            var lines = cues.Select(c => c.Text.Replace("\n", " ")).ToList();
            var names = new List<string>();
            for (int k = 0; k < targets.Count; k++)
            {
                string code = targets[k], name = Lang.Name(code);
                int kk = k;
                var sw = Stopwatch.StartNew();
                var outLines = translator.TranslateLines(lines, name, n =>
                    Stage(string.Format("Translating to {0} {1}/{2}", name, n, lines.Count),
                          spanEnd + (0.99 - spanEnd) * (kk + (double)n / lines.Count) / targets.Count));
                var tcues = cues.Select((c, i) => new Cue { Start = c.Start, End = c.End, Text = outLines[i] })
                                .Where(c => c.Text.Length > 0).ToList();
                string b = outBase + "." + code;
                if (o.Srt || (!o.Vtt && !o.Txt)) SubtitleWriter.Srt(tcues, b + ".srt");
                if (o.Vtt) SubtitleWriter.Vtt(tcues, b + ".vtt");
                if (o.Txt) SubtitleWriter.Txt(tcues, b + ".txt");
                Log(string.Format("  translated to {0}: {1} lines in {2:0} s -> {3}", name, tcues.Count, sw.Elapsed.TotalSeconds, Path.GetFileName(b + ".srt")));
                names.Add(name);
            }
            return ", translated to " + string.Join(", ", names.ToArray());
        }

        // Call when the queue ends: frees the graphics memory the translator holds.
        public void EndQueue() { StopTranslator(); }

        string translatorKey;

        void StopTranslator()
        {
            var t = translator;
            translator = null;
            if (t != null) t.Dispose();
        }

        void Check()
        {
            if (cancelled) throw new OperationCanceledException();
        }

        static string PieceName(int i) { return "p" + (i + 1).ToString("00000") + ".wav"; }

        public static string Clock(double s)
        {
            var t = TimeSpan.FromSeconds(s);
            return t.TotalHours >= 1 ? string.Format("{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds)
                                     : string.Format("{0}:{1:00}", t.Minutes, t.Seconds);
        }

        // whisper.cpp reads file names in the old Windows code page, so everything it
        // touches must have a plain-ASCII path.
        string MakeWorkDir()
        {
            string root = TempRoot;
            if (Platform.Windows && !Platform.IsAscii(root))
            {
                root = Path.Combine(Path.GetTempPath(), "WhisperXLite");
                if (!Platform.IsAscii(root)) root = Path.Combine(Path.GetPathRoot(AppDir), "WhisperXLite-temp");
            }
            string dir = Path.Combine(root, "job-" + DateTime.Now.ToString("HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            Directory.CreateDirectory(dir);
            return dir;
        }

        static string AsciiPath(string path) { return Platform.EnginePath(path); }

        // ------------------------------------------------------------------ 1. audio

        void ExtractAudio(string input, string wav)
        {
            double duration = 0;
            var tail = new Queue<string>();
            var durRe = new Regex(@"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)");
            string args = Args("-nostdin", "-hide_banner", "-nostats", "-loglevel", "info", "-y", "-i", input,
                               "-vn", "-sn", "-dn", "-map_metadata", "-1", "-ac", "1", "-ar", "16000",
                               "-c:a", "pcm_s16le", "-f", "wav", "-progress", "pipe:1", wav);
            int code = RunProcess(Ffmpeg, args, Path.GetDirectoryName(wav),
                line =>
                {
                    if (line.StartsWith("out_time_us=") && duration > 0)
                    {
                        long us;
                        if (long.TryParse(line.Substring(12), out us))
                            Stage("Reading audio", 0.04 * Math.Min(1, us / 1e6 / duration));
                    }
                },
                line =>
                {
                    var m = durRe.Match(line);
                    if (m.Success && duration == 0)
                        duration = int.Parse(m.Groups[1].Value) * 3600 + int.Parse(m.Groups[2].Value) * 60
                                   + double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                    tail.Enqueue(line);
                    if (tail.Count > 6) tail.Dequeue();
                });
            Check();
            if (code != 0 || !File.Exists(wav))
            {
                string why = string.Join(" ", tail.Where(l => l.Trim().Length > 0).ToArray());
                if (why.Contains("does not contain any stream") || why.Contains("Output file is empty"))
                    throw new Exception("this file has no sound track");
                throw new Exception("could not read the audio (" + (why.Length > 200 ? why.Substring(why.Length - 200) : why) + ")");
            }
        }

        // ------------------------------------------------------------------ 2. speech

        public class Span { public double S, E; }

        List<Span> DetectSpeech(string wav, WavInfo info, JobOptions o)
        {
            var spans = new List<Span>();
            string model = VadModel;
            if (model != null && File.Exists(VadExe))
            {
                var re = new Regex(@"Speech segment \d+: start = ([\d.]+), end = ([\d.]+)");
                var errs = new List<string>();
                int code = RunProcess(VadExe,
                    Args("-f", Path.GetFileName(wav), "-vm", AsciiPath(model), "-t", o.Threads.ToString()),
                    Path.GetDirectoryName(wav),
                    line =>
                    {
                        var m = re.Match(line);
                        if (m.Success)
                            spans.Add(new Span
                            {
                                S = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / 100.0,
                                E = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) / 100.0
                            });
                    },
                    line => errs.Add(line));
                Check();
                if (code == 0) return spans;
                Log("  speech detector failed (" + string.Join(" ", errs.Skip(Math.Max(0, errs.Count - 2)).ToArray())
                    + "), using loudness instead");
                spans.Clear();
            }
            else
                Log("  speech detector not installed, using loudness instead");

            // Fallback: everything that is not near-silent.
            var e = Wav.FrameEnergy(info);
            double floor = Percentile(e, 0.10), thr = Math.Max(floor * 8, 2000);
            Span cur = null;
            for (int i = 0; i < e.Length; i++)
            {
                bool loud = e[i] > thr;
                double t = i * 0.02;
                if (loud && cur == null) cur = new Span { S = t };
                if (!loud && cur != null && t - cur.E > 0.3) { spans.Add(cur); cur = null; }
                if (loud && cur != null) cur.E = t + 0.02;
            }
            if (cur != null) spans.Add(cur);
            return spans.Where(s => s.E - s.S >= 0.25).ToList();
        }

        static double Percentile(float[] v, double p)
        {
            if (v.Length == 0) return 0;
            var c = (float[])v.Clone();
            Array.Sort(c);
            return c[(int)Math.Min(c.Length - 1, p * c.Length)];
        }

        // ------------------------------------------------------------------ 3. pieces

        public class Piece
        {
            public double Start, End;          // subtitle time
            public double AudioFrom, AudioTo;  // audio given to the model (a little wider)
        }

        public static List<Piece> Plan(List<Span> speech, float[] energy, double total, double maxLen)
        {
            const double maxGap = 0.8, minLen = 1.2;
            var sorted = speech.Where(s => s.E > s.S).OrderBy(s => s.S).ToList();

            // join overlapping detections
            var joined = new List<Span>();
            foreach (var s in sorted)
            {
                if (joined.Count > 0 && s.S <= joined[joined.Count - 1].E) joined[joined.Count - 1].E = Math.Max(joined[joined.Count - 1].E, s.E);
                else joined.Add(new Span { S = Math.Max(0, s.S), E = Math.Min(total, s.E) });
            }

            // long stretches of talk: cut at the quietest moments into even parts
            var parts = new List<Span>();
            foreach (var s in joined)
            {
                double len = s.E - s.S;
                if (len <= maxLen) { parts.Add(s); continue; }
                int k = (int)Math.Ceiling(len / maxLen);
                double from = s.S;
                for (int i = 1; i < k; i++)
                {
                    double target = s.S + len * i / k, slack = len / k * 0.3;
                    double lo = Math.Max(from + 1.0, target - slack), hi = Math.Min(s.E - 1.0, target + slack);
                    double cut = Quietest(energy, lo, hi);
                    parts.Add(new Span { S = from, E = cut });
                    from = cut;
                }
                parts.Add(new Span { S = from, E = s.E });
            }

            // short neighbours separated by tiny pauses: join them
            var merged = new List<Span>();
            foreach (var s in parts)
            {
                if (merged.Count > 0)
                {
                    var c = merged[merged.Count - 1];
                    double gap = s.S - c.E, joinedLen = s.E - c.S;
                    if ((gap <= maxGap && joinedLen <= maxLen) ||
                        ((c.E - c.S < minLen || s.E - s.S < minLen) && gap <= 2.0 && joinedLen <= maxLen * 1.25))
                    {
                        c.E = s.E;
                        continue;
                    }
                }
                merged.Add(new Span { S = s.S, E = s.E });
            }

            var pieces = new List<Piece>();
            for (int i = 0; i < merged.Count; i++)
            {
                double prevEnd = i > 0 ? merged[i - 1].E : 0;
                double nextStart = i + 1 < merged.Count ? merged[i + 1].S : total;
                var p = new Piece
                {
                    Start = merged[i].S,
                    End = merged[i].E,
                    AudioFrom = Math.Max(Math.Max(0, merged[i].S - 0.2), (prevEnd + merged[i].S) / 2),
                    AudioTo = Math.Min(Math.Min(total, merged[i].E + 0.3), (merged[i].E + nextStart) / 2),
                };
                // keep each subtitle on screen a moment longer, but never into the next one
                p.End = Math.Min(Math.Max(p.End + 0.2, p.Start + 0.8), nextStart - 0.05);
                if (p.End <= p.Start) p.End = merged[i].E;
                pieces.Add(p);
            }
            return pieces;
        }

        static double Quietest(float[] e, double lo, double hi)
        {
            if (hi <= lo) return (lo + hi) / 2;
            int a = Math.Max(1, (int)(lo / 0.02)), b = Math.Min(e.Length - 2, (int)(hi / 0.02));
            int best = a;
            double bestV = double.MaxValue;
            for (int i = a; i <= b; i++)
            {
                double v = e[i - 1] + 2 * e[i] + e[i + 1];   // a little smoothing
                if (v < bestV) { bestV = v; best = i; }
            }
            return best * 0.02 + 0.01;
        }

        static void AddCues(List<Cue> cues, double start, double end, string text)
        {
            // very long lines: two subtitles, time shared by length
            if (text.Length > 95)
            {
                int mid = text.Length / 2, cut = -1;
                for (int d = 0; d < mid; d++)
                {
                    if (mid + d < text.Length && text[mid + d] == ' ') { cut = mid + d; break; }
                    if (text[mid - d] == ' ') { cut = mid - d; break; }
                }
                if (cut > 0)
                {
                    string a = text.Substring(0, cut).Trim(), b = text.Substring(cut).Trim();
                    double t = start + (end - start) * a.Length / (a.Length + b.Length);
                    cues.Add(new Cue { Start = start, End = t, Text = a });
                    cues.Add(new Cue { Start = t, End = end, Text = b });
                    return;
                }
            }
            cues.Add(new Cue { Start = start, End = end, Text = text });
        }

        // Typical non-speech outputs: only punctuation, or one short word repeated many times
        static bool IsNoise(string text)
        {
            if (!text.Any(char.IsLetterOrDigit)) return true;
            var words = text.Split(' ');
            return words.Length >= 8 && words.Distinct().Count() == 1;
        }

        // ------------------------------------------------------------------ 4. transcribe

        string Transcribe(string work, int count, JobOptions o)
        {
            if (o.Model.Parakeet) return TranscribeParakeet(work, count, o);
            bool gpu = o.UseGpu;
            string device = "";
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var todo = Enumerable.Range(0, count).Where(i => !File.Exists(Path.Combine(work, PieceName(i) + ".txt"))).ToList();
                if (todo.Count == 0) break;

                var args = new List<string> {
                    "-m", AsciiPath(Path.GetFullPath(o.ModelPath)), "-l", o.Model.Language, "-nt", "-otxt",
                    "-t", o.Threads.ToString(), "-bs", "5", "-bo", "5" };
                if (!gpu) args.Add("-ng");
                string hint = o.HintWords && o.Model.Language == "fa" ? TradingFixer.Load(WordList).Hint() : "";
                if (hint.Length > 0) { args.Add("--prompt"); args.Add(hint); }
                foreach (int i in todo) { args.Add("-f"); args.Add(PieceName(i)); }
                File.WriteAllText(Path.Combine(work, "args.txt"), string.Join("\n", args.ToArray()) + "\n", new UTF8Encoding(false));

                int done = count - todo.Count;
                var tail = new Queue<string>();
                var procRe = new Regex(@"processing 'p(\d+)\.wav'");
                var devRe = new Regex(@"Device \d+: ([^,]+)");
                bool sawGpu = false;
                string gpuName = "";
                Stage(string.Format("Transcribing {0}/{1}", done, count), 0.05 + (spanEnd - 0.05) * done / count);
                int code = RunProcess(Cli, "@args.txt", work,
                    line =>
                    {
                        string t = line.Trim();
                        if (t.Length > 0 && !t.StartsWith("[")) Preview(t);
                    },
                    line =>
                    {
                        var m = procRe.Match(line);
                        if (m.Success)
                        {
                            int n = int.Parse(m.Groups[1].Value);
                            int pos = todo.IndexOf(n - 1);
                            int d = done + Math.Max(0, pos);
                            Stage(string.Format("Transcribing {0}/{1}", d + 1, count), 0.05 + (spanEnd - 0.05) * d / count);
                        }
                        var dm = devRe.Match(line);
                        if (dm.Success && gpuName.Length == 0) gpuName = dm.Groups[1].Value.Trim();
                        if (line.Contains("using CUDA") || line.Contains("using Vulkan") || line.Contains("using Metal") || line.Contains("ggml_metal_init")) sawGpu = true;
                        tail.Enqueue(line);
                        if (tail.Count > 8) tail.Dequeue();
                    });
                Check();
                device = gpu && (sawGpu || gpuName.Length > 0) ? (gpuName.Length > 0 ? gpuName : "graphics card") : "processor";
                if (code == 0) return device;

                string why = string.Join(" | ", tail.Where(l => l.Trim().Length > 0).ToArray());
                if (gpu)
                {
                    Log("  graphics card run failed (" + why + "), trying again on the processor");
                    gpu = false;
                    continue;
                }
                throw new Exception("transcription failed (" + why + ")");
            }
            return device;
        }

        // NVIDIA Parakeet (whisper.cpp's parakeet-cli): same pieces, a different engine.
        // It has no argument file, so the pieces go in groups to stay under the
        // Windows command-line limit.
        string TranscribeParakeet(string work, int count, JobOptions o)
        {
            bool gpu = o.UseGpu;
            string device = "";
            var procRe = new Regex(@"Processing file: p(\d+)\.wav");
            var devRe = new Regex(@"Device \d+: ([^,]+)");
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var todo = Enumerable.Range(0, count).Where(i => !File.Exists(Path.Combine(work, PieceName(i) + ".txt"))).ToList();
                if (todo.Count == 0) break;
                bool sawGpu = false, failed = false;
                string gpuName = "";
                var tail = new Queue<string>();
                for (int g = 0; g < todo.Count && !failed; g += 300)
                {
                    var group = todo.Skip(g).Take(300).ToList();
                    var args = new List<string> { "-m", AsciiPath(Path.GetFullPath(o.ModelPath)), "-otxt", "-t", o.Threads.ToString() };
                    if (!gpu) args.Add("-ng");
                    foreach (int i in group) args.Add(PieceName(i));
                    int doneBefore = count - todo.Count + g;
                    Stage(string.Format("Transcribing {0}/{1}", doneBefore, count), 0.05 + (spanEnd - 0.05) * doneBefore / count);
                    int code = RunProcess(ParakeetCli, Args(args.ToArray()), work,
                        line =>
                        {
                            string t = line.Trim();
                            if (t.Length > 0) Preview(t);
                        },
                        line =>
                        {
                            var m = procRe.Match(line);
                            if (m.Success)
                            {
                                int pos = group.IndexOf(int.Parse(m.Groups[1].Value) - 1);
                                int d = doneBefore + Math.Max(0, pos);
                                Stage(string.Format("Transcribing {0}/{1}", d + 1, count), 0.05 + (spanEnd - 0.05) * d / count);
                            }
                            var dm = devRe.Match(line);
                            if (dm.Success && gpuName.Length == 0) gpuName = dm.Groups[1].Value.Trim();
                            if (line.Contains("using CUDA") || line.Contains("CUDA0")) sawGpu = true;
                            tail.Enqueue(line);
                            if (tail.Count > 8) tail.Dequeue();
                        });
                    Check();
                    if (code != 0) failed = true;
                }
                device = gpu && (sawGpu || gpuName.Length > 0) ? (gpuName.Length > 0 ? gpuName : "graphics card") : "processor";
                if (!failed) return device;
                string why = string.Join(" | ", tail.Where(l => l.Trim().Length > 0).ToArray());
                if (gpu)
                {
                    Log("  graphics card run failed (" + why + "), trying again on the processor");
                    gpu = false;
                    continue;
                }
                throw new Exception("transcription failed (" + why + ")");
            }
            return device;
        }

        // ------------------------------------------------------------------ processes

        public static string Args(params string[] a)
        {
            return string.Join(" ", a.Select(Quote).ToArray());
        }

        static string Quote(string a)
        {
            if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return a;
            var sb = new StringBuilder("\"");
            int bs = 0;
            foreach (char c in a)
            {
                if (c == '\\') { bs++; continue; }
                if (c == '"') { sb.Append('\\', bs * 2 + 1); sb.Append('"'); bs = 0; continue; }
                sb.Append('\\', bs); bs = 0;
                sb.Append(c);
            }
            sb.Append('\\', bs * 2);
            sb.Append('"');
            return sb.ToString();
        }

        int RunProcess(string exe, string args, string workDir, Action<string> onOut, Action<string> onErr)
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = false,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false),
                WorkingDirectory = workDir,
            };
            using (var p = new Process { StartInfo = psi })
            {
                p.OutputDataReceived += (s, e) => { if (e.Data != null) try { onOut(e.Data); } catch { } };
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) try { onErr(e.Data); } catch { } };
                lock (gate)
                {
                    Check();
                    p.Start();
                    current = p;
                }
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                p.WaitForExit();
                lock (gate) current = null;
                return p.ExitCode;
            }
        }
    }
}

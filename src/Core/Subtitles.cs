using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace WhisperLite
{
    // ------------------------------------------------------------------ 16 kHz mono WAV files

    public class WavInfo
    {
        public string Path;
        public long DataOffset;
        public long Samples;
        public double Seconds { get { return Samples / 16000.0; } }
    }

    public static class Wav
    {
        public const int Rate = 16000;

        public static WavInfo Read(string path)
        {
            using (var f = File.OpenRead(path))
            using (var r = new BinaryReader(f))
            {
                if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "RIFF") throw new IOException("not a WAV file");
                r.ReadUInt32();
                if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "WAVE") throw new IOException("not a WAV file");
                bool fmtOk = false;
                while (f.Position + 8 <= f.Length)
                {
                    string id = Encoding.ASCII.GetString(r.ReadBytes(4));
                    long size = r.ReadUInt32();
                    if (id == "fmt ")
                    {
                        int format = r.ReadUInt16(), channels = r.ReadUInt16();
                        int rate = r.ReadInt32();
                        r.ReadInt32(); r.ReadUInt16();
                        int bits = r.ReadUInt16();
                        fmtOk = (format == 1 || format == 0xFFFE) && channels == 1 && rate == Rate && bits == 16;
                        f.Seek(size - 16 + (size & 1), SeekOrigin.Current);
                    }
                    else if (id == "data")
                    {
                        if (!fmtOk) throw new IOException("unexpected WAV format");
                        long avail = f.Length - f.Position;
                        if (size == 0 || size == 0xFFFFFFFF || size > avail) size = avail;
                        return new WavInfo { Path = path, DataOffset = f.Position, Samples = size / 2 };
                    }
                    else
                        f.Seek(size + (size & 1), SeekOrigin.Current);
                }
            }
            throw new IOException("no audio data in WAV file");
        }

        // Loudness of every 20 ms frame (mean square), for choosing quiet cut points.
        public static float[] FrameEnergy(WavInfo w)
        {
            const int frame = 320;
            var e = new float[(int)(w.Samples / frame) + 1];
            var buf = new byte[frame * 2 * 512];
            using (var f = File.OpenRead(w.Path))
            {
                f.Seek(w.DataOffset, SeekOrigin.Begin);
                long left = w.Samples * 2;
                int fi = 0, inFrame = 0;
                double acc = 0;
                while (left > 0)
                {
                    int n = f.Read(buf, 0, (int)Math.Min(buf.Length, left));
                    if (n <= 0) break;
                    left -= n;
                    for (int i = 0; i + 1 < n; i += 2)
                    {
                        double s = (short)(buf[i] | (buf[i + 1] << 8));
                        acc += s * s;
                        if (++inFrame == frame)
                        {
                            if (fi < e.Length) e[fi++] = (float)(acc / frame);
                            acc = 0; inFrame = 0;
                        }
                    }
                }
                if (inFrame > 0 && fi < e.Length) e[fi] = (float)(acc / inFrame);
            }
            return e;
        }

        static void Header(BinaryWriter o, long samples)
        {
            o.Write(Encoding.ASCII.GetBytes("RIFF"));
            o.Write((uint)(36 + samples * 2));
            o.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            o.Write(16); o.Write((ushort)1); o.Write((ushort)1);
            o.Write(Rate); o.Write(Rate * 2); o.Write((ushort)2); o.Write((ushort)16);
            o.Write(Encoding.ASCII.GetBytes("data"));
            o.Write((uint)(samples * 2));
        }

        public static void WriteSlice(WavInfo w, double from, double to, string outPath)
        {
            long a = Math.Max(0, (long)(from * Rate)), b = Math.Min(w.Samples, (long)(to * Rate));
            if (b <= a) b = Math.Min(w.Samples, a + Rate / 10);
            using (var src = File.OpenRead(w.Path))
            using (var o = new BinaryWriter(File.Create(outPath)))
            {
                Header(o, b - a);
                src.Seek(w.DataOffset + a * 2, SeekOrigin.Begin);
                var buf = new byte[65536];
                long left = (b - a) * 2;
                while (left > 0)
                {
                    int n = src.Read(buf, 0, (int)Math.Min(buf.Length, left));
                    if (n <= 0) break;
                    o.Write(buf, 0, n);
                    left -= n;
                }
            }
        }

        public static void WriteSilence(string outPath, double seconds)
        {
            long n = (long)(seconds * Rate);
            using (var o = new BinaryWriter(File.Create(outPath)))
            {
                Header(o, n);
                o.Write(new byte[n * 2]);
            }
        }
    }

    // ------------------------------------------------------------------ subtitle files

    public class Cue
    {
        public double Start, End;
        public string Text;
    }

    public static class SubtitleWriter
    {
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        static string Stamp(double t, char sep)
        {
            if (t < 0) t = 0;
            long ms = (long)Math.Round(t * 1000);
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}{3}{4:000}",
                ms / 3600000, ms / 60000 % 60, ms / 1000 % 60, sep, ms % 1000);
        }

        public static void Srt(IList<Cue> cues, string path)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < cues.Count; i++)
            {
                sb.Append(i + 1).Append('\n');
                sb.Append(Stamp(cues[i].Start, ',')).Append(" --> ").Append(Stamp(cues[i].End, ',')).Append('\n');
                sb.Append(cues[i].Text).Append("\n\n");
            }
            File.WriteAllText(path, sb.ToString(), Utf8);
        }

        public static void Vtt(IList<Cue> cues, string path)
        {
            var sb = new StringBuilder("WEBVTT\n\n");
            foreach (var c in cues)
            {
                sb.Append(Stamp(c.Start, '.')).Append(" --> ").Append(Stamp(c.End, '.')).Append('\n');
                sb.Append(c.Text).Append("\n\n");
            }
            File.WriteAllText(path, sb.ToString(), Utf8);
        }

        public static void Txt(IList<Cue> cues, string path)
        {
            var sb = new StringBuilder();
            foreach (var c in cues) sb.Append(c.Text).Append('\n');
            File.WriteAllText(path, sb.ToString(), Utf8);
        }
    }

    // ------------------------------------------------------------------ trading-word corrections

    public class FixReport
    {
        public string File, Target;
        public int Subtitles, Total;
        public Dictionary<string, int> Counts = new Dictionary<string, int>();
        public List<string> Flags = new List<string>();

        public string Summary()
        {
            var sb = new StringBuilder();
            sb.AppendFormat("{0}  ->  {1}\n", Path.GetFileName(File), Path.GetFileName(Target));
            sb.AppendFormat("  {0} corrections in {1} subtitles\n", Total, Subtitles);
            foreach (var kv in Counts.OrderByDescending(k => k.Value))
                sb.AppendFormat("    {0,3}  {1}\n", kv.Value, kv.Key);
            if (Flags.Count > 0)
            {
                sb.AppendFormat("  {0} spot(s) worth a quick look:\n", Flags.Count);
                foreach (var f in Flags) sb.Append("    ").Append(f).Append('\n');
            }
            return sb.ToString().TrimEnd();
        }
    }

    // Same rules as fix_persian_srt.py, read from trading-words.txt so they can be edited.
    public class TradingFixer
    {
        class Rule
        {
            public Regex Pattern;
            public string Correct;
            public bool Unsure;
        }

        const string Digits = "0123456789۰۱۲۳۴۵۶۷۸۹";
        readonly List<Rule> rules = new List<Rule>();
        public int RuleCount { get { return rules.Count; } }

        readonly List<string> terms = new List<string>();

        // The corrected words, as a short hint for the speech model ("these words
        // may come up"). Numbers and times are left out: they come out right anyway.
        public string Hint()
        {
            var sb = new StringBuilder();
            foreach (var t in terms)
            {
                if (t.Any(c => Digits.IndexOf(c) >= 0 || c == ':')) continue;
                if (sb.Length + t.Length + 2 > 220) break;
                if (sb.Length > 0) sb.Append("، ");
                sb.Append(t);
            }
            return sb.ToString();
        }

        public static TradingFixer Load(string path)
        {
            var fx = new TradingFixer();
            if (!System.IO.File.Exists(path)) return fx;
            foreach (var raw in System.IO.File.ReadAllLines(path, Encoding.UTF8))
            {
                string line = raw.Trim().TrimStart('﻿');
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int arrow = line.IndexOf("=>", StringComparison.Ordinal);
                if (arrow < 0) continue;
                string right = line.Substring(arrow + 2);
                bool unsure = right.StartsWith("?");
                if (unsure) right = right.Substring(1);
                // a space that matters at the start or end of a text is written as \s
                string correct = right.Trim().Replace("\\s", " ");
                var variants = line.Substring(0, arrow).Split('|')
                    .Select(v => v.Trim().Replace("\\s", " "))
                    .Where(v => v.Length > 0 && v.Trim() != correct.Trim())
                    .OrderByDescending(v => v.Length);   // stable, like Python's sorted()
                foreach (var v in variants)
                    fx.rules.Add(new Rule { Pattern = new Regex(PatternFor(v)), Correct = correct, Unsure = unsure });
                string term = correct.Trim();
                if (!unsure && term.Length > 1 && !fx.terms.Contains(term)) fx.terms.Add(term);
            }
            return fx;
        }

        static string PatternFor(string text)
        {
            var sb = new StringBuilder();
            if (Digits.IndexOf(text[0]) >= 0) sb.Append("(?<![" + Digits + "])");
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == ' ') sb.Append("[\\s‌]+");
                else
                {
                    sb.Append(Regex.Escape(ch.ToString()));
                    if (i < text.Length - 1) sb.Append("‌?");
                }
            }
            if (Digits.IndexOf(text[text.Length - 1]) >= 0) sb.Append("(?![" + Digits + "])");
            return sb.ToString();
        }

        static readonly Regex Spaces = new Regex("[ \t]{2,}");

        public string FixText(string text, List<KeyValuePair<string, bool>> changes)
        {
            text = text.Replace('ي', 'ی').Replace('ك', 'ک').Replace('ۀ', 'ه').Replace('ة', 'ه');
            foreach (var r in rules)
            {
                int n = 0;
                text = r.Pattern.Replace(text, m => { n++; return r.Correct; });
                for (int i = 0; i < n; i++) changes.Add(new KeyValuePair<string, bool>(r.Correct.Trim() + (r.Unsure ? "?" : ""), r.Unsure));
            }
            var sb = new StringBuilder(text.Length);
            foreach (char c in text) sb.Append(c >= '0' && c <= '9' ? (char)('۰' + (c - '0')) : c);
            return Spaces.Replace(sb.ToString(), " ").Trim();
        }

        public FixReport FixFile(string path)
        {
            string raw = System.IO.File.ReadAllText(path, Encoding.UTF8).TrimStart('﻿');
            var blocks = Regex.Split(raw.Trim(), "\r?\n\r?\n");
            var outBlocks = new List<string>();
            string target = Path.ChangeExtension(path, ".fixed.srt");
            var rep = new FixReport { File = path, Target = target, Subtitles = blocks.Length };
            foreach (var block in blocks)
            {
                var lines = Regex.Split(block, "\r\n|\n|\r");
                if (lines.Length < 3 || !lines[1].Contains("-->"))
                {
                    outBlocks.Add(block);
                    continue;
                }
                string stamp = lines[1].Split(new[] { " --> " }, StringSplitOptions.None)[0];
                var fixedLines = new List<string> { lines[0], lines[1] };
                for (int i = 2; i < lines.Length; i++)
                {
                    var changes = new List<KeyValuePair<string, bool>>();
                    string fixedText = FixText(lines[i], changes);
                    fixedLines.Add(fixedText);
                    foreach (var c in changes)
                    {
                        int n;
                        rep.Counts.TryGetValue(c.Key, out n);
                        rep.Counts[c.Key] = n + 1;
                        rep.Total++;
                        if (c.Value)
                        {
                            string shortLine = fixedText.Length <= 70 ? fixedText : fixedText.Substring(0, 67) + "...";
                            rep.Flags.Add(stamp + "  [" + c.Key + "]  " + shortLine);
                        }
                    }
                }
                outBlocks.Add(string.Join("\n", fixedLines.ToArray()));
            }
            System.IO.File.WriteAllText(target, string.Join("\n\n", outBlocks.ToArray()) + "\n", new UTF8Encoding(false));
            return rep;
        }
    }
}

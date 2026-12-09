// Checks run by the build on Windows, macOS and Linux: the parts of the
// pipeline that do not need a model or a graphics card.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace WhisperLite.Setup
{
    static class SelfTest
    {
        static int failed;

        static void Check(bool ok, string what)
        {
            Console.WriteLine((ok ? "  ok    " : "  FAIL  ") + what);
            if (!ok) failed++;
        }

        public static int Run()
        {
            Console.WriteLine("selftest on " + Platform.Id);
            string dir = Path.Combine(Path.GetTempPath(), "wxl-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            Directory.CreateDirectory(dir);
            try
            {
                Vocab();
                JsonRoundTrip();
                Subtitles(dir);
                Fixer(dir);
                Waves(dir);
                Planning();
                Languages();
                Converter(dir);
                Engines();
                Programs();
            }
            catch (Exception e)
            {
                Console.WriteLine("  FAIL  " + e);
                failed++;
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
            Console.WriteLine(failed == 0 ? "all passed" : failed + " failed");
            return failed == 0 ? 0 : 1;
        }

        static void Vocab()
        {
            var m = typeof(ModelConverter).GetMethod("VocabMel", BindingFlags.NonPublic | BindingFlags.Static);
            var b = (byte[])m.Invoke(null, null);
            Check(b.Length == 611009, "word list and mel filters built in (" + b.Length + " bytes)");
        }

        static void JsonRoundTrip()
        {
            var o = Json.Parse("{\"a\":[1,2.5,\"x\\" + "u00e9\\n\"],\"b\":{\"c\":true,\"d\":null},\"n\":9007199254740993}");
            Check(Json.Get(o, "a", 1) is double d && d == 2.5, "json numbers");
            Check((string)Json.Get(o, "a", 2) == "xé\n", "json strings");
            Check((long)Json.Get(o, "n") == 9007199254740993L, "json big integers");
            string w = Json.Write(new Dictionary<string, object> { { "t", "سلام \"x\"" }, { "v", new object[] { 1, 0.5, false } } });
            Check(Json.Get(Json.Parse(w), "t") as string == "سلام \"x\"", "json writes what it reads");
        }

        static void Subtitles(string dir)
        {
            var cues = new List<Cue> {
                new Cue { Start = 1.2, End = 3.456, Text = "سلام دنیا" },
                new Cue { Start = 3661.001, End = 3662.5, Text = "Hello" } };
            string srt = Path.Combine(dir, "a.srt");
            SubtitleWriter.Srt(cues, srt);
            string text = File.ReadAllText(srt, Encoding.UTF8);
            Check(text.StartsWith("1\n00:00:01,200 --> 00:00:03,456\nسلام دنیا\n\n"), "srt format");
            Check(text.Contains("01:01:01,001 --> 01:01:02,500"), "srt hours");
            var back = SrtFile.Read(srt);
            Check(back.Count == 2 && back[0].Text == "سلام دنیا" && Math.Abs(back[1].Start - 3661.001) < 0.0005, "srt read back");
            SubtitleWriter.Vtt(cues, Path.Combine(dir, "a.vtt"));
            Check(File.ReadAllText(Path.Combine(dir, "a.vtt")).StartsWith("WEBVTT\n\n00:00:01.200 --> "), "vtt format");
        }

        static void Fixer(string dir)
        {
            string list = Path.Combine(dir, "words.txt");
            File.WriteAllText(list, "# test\nاینیستاگرام | اینستا گرام => اینستاگرام\nچهار و نیم | 4:30 => ۴:۳۰\nپایتن =>? پایتون\n", new UTF8Encoding(false));
            var fx = TradingFixer.Load(list);
            Check(fx.RuleCount == 5, "word list rules (" + fx.RuleCount + ")");
            var changes = new List<KeyValuePair<string, bool>>();
            string fixedText = fx.FixText("اینیستاگرام در ساعت 4:30 و عدد 12 و يك", changes);
            Check(fixedText == "اینستاگرام در ساعت ۴:۳۰ و عدد ۱۲ و یک", "corrections, Persian digits and letters: " + fixedText);
            Check(fx.Hint() == "اینستاگرام، پایتون" || fx.Hint() == "اینستاگرام", "hint words: " + fx.Hint());
            string srt = Path.Combine(dir, "f.srt");
            File.WriteAllText(srt, "1\n00:00:01,000 --> 00:00:02,000\nپایتن خوب است\n", new UTF8Encoding(false));
            var rep = fx.FixFile(srt);
            Check(File.Exists(Path.Combine(dir, "f.fixed.srt")) && rep.Total == 1 && rep.Flags.Count == 1, "fixed file and flagged guess");
        }

        static void Waves(string dir)
        {
            string w = Path.Combine(dir, "s.wav");
            Wav.WriteSilence(w, 2.5);
            var info = Wav.Read(w);
            Check(info.Samples == 40000 && Math.Abs(info.Seconds - 2.5) < 1e-9, "wav header");
            Wav.WriteSlice(info, 0.5, 1.0, Path.Combine(dir, "p.wav"));
            Check(Wav.Read(Path.Combine(dir, "p.wav")).Samples == 8000, "wav slice");
            Check(Wav.FrameEnergy(info).Length == 126, "loudness frames");
        }

        static void Planning()
        {
            var speech = new List<Engine.Span> {
                new Engine.Span { S = 0.5, E = 2.0 }, new Engine.Span { S = 2.3, E = 3.0 },
                new Engine.Span { S = 10, E = 30 } };
            var energy = new float[60 * 50];
            var pieces = Engine.Plan(speech, energy, 60, 8);
            Check(pieces.Count >= 4, "speech split into pieces (" + pieces.Count + ")");
            Check(pieces.All(p => p.End > p.Start && p.End - p.Start <= 10.5), "pieces no longer than the limit");
            Check(pieces.Zip(pieces.Skip(1), (a, b) => a.End <= b.Start).All(x => x), "pieces do not overlap");
        }

        static void Languages()
        {
            Check(Lang.Detect(new[] { "سلام دنیا" }) == "fa", "detects Persian");
            Check(Lang.Detect(new[] { "Merhaba dünya, nasılsın? Çok güzel bir gün." }) == "tr", "detects Turkish");
            Check(Lang.Detect(new[] { "Hello world" }) == "en", "detects English");
        }

        // A tiny made-up model with Whisper's layout, through the real converter.
        static void Converter(string dir)
        {
            int d = 8, ff = 32, vocab = 16, actx = 4, tctx = 4;
            var t = new List<(string name, int[] shape)>();
            t.Add(("model.encoder.conv1.weight", new[] { d, 128, 3 }));
            t.Add(("model.encoder.conv1.bias", new[] { d }));
            t.Add(("model.encoder.conv2.weight", new[] { d, d, 3 }));
            t.Add(("model.encoder.conv2.bias", new[] { d }));
            t.Add(("model.encoder.embed_positions.weight", new[] { actx, d }));
            t.Add(("model.encoder.layer_norm.weight", new[] { d }));
            t.Add(("model.encoder.layer_norm.bias", new[] { d }));
            t.Add(("model.decoder.embed_tokens.weight", new[] { vocab, d }));
            t.Add(("model.decoder.embed_positions.weight", new[] { tctx, d }));
            t.Add(("model.decoder.layer_norm.weight", new[] { d }));
            t.Add(("model.decoder.layer_norm.bias", new[] { d }));
            t.Add(("proj_out.weight", new[] { vocab, d }));
            foreach (var side in new[] { "encoder", "decoder" })
            {
                string p = "model." + side + ".layers.0.";
                var attn = new List<string> { "self_attn" };
                if (side == "decoder") attn.Add("encoder_attn");
                foreach (var a in attn)
                {
                    foreach (var w in new[] { "q_proj", "k_proj", "v_proj", "out_proj" })
                    {
                        t.Add((p + a + "." + w + ".weight", new[] { d, d }));
                        if (w != "k_proj") t.Add((p + a + "." + w + ".bias", new[] { d }));
                    }
                    t.Add((p + a + "_layer_norm.weight", new[] { d }));
                    t.Add((p + a + "_layer_norm.bias", new[] { d }));
                }
                t.Add((p + "fc1.weight", new[] { ff, d }));
                t.Add((p + "fc1.bias", new[] { ff }));
                t.Add((p + "fc2.weight", new[] { d, ff }));
                t.Add((p + "fc2.bias", new[] { d }));
                t.Add((p + "final_layer_norm.weight", new[] { d }));
                t.Add((p + "final_layer_norm.bias", new[] { d }));
            }
            string folder = Path.Combine(dir, "tiny");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "config.json"), Json.Write(new Dictionary<string, object> {
                { "vocab_size", vocab }, { "max_source_positions", actx }, { "d_model", d }, { "encoder_attention_heads", 2 },
                { "encoder_layers", 1 }, { "max_target_positions", tctx }, { "decoder_attention_heads", 2 }, { "decoder_layers", 1 },
                { "num_mel_bins", 128 } }));
            var header = new Dictionary<string, object>();
            long off = 0;
            foreach (var x in t)
            {
                long n = x.shape.Aggregate(1L, (a, b) => a * b) * 4;
                header[x.name] = new Dictionary<string, object> {
                    { "dtype", "F32" }, { "shape", x.shape.Select(v => (object)v).ToArray() }, { "data_offsets", new object[] { off, off + n } } };
                off += n;
            }
            byte[] hb = Encoding.UTF8.GetBytes(Json.Write(header));
            using (var f = File.Create(Path.Combine(folder, "model.safetensors")))
            {
                f.Write(BitConverter.GetBytes((long)hb.Length), 0, 8);
                f.Write(hb, 0, hb.Length);
                var data = new byte[off];
                for (long i = 0; i < off / 4; i++) BitConverter.GetBytes((float)((i % 7) * 0.25 - 0.5)).CopyTo(data, i * 4);
                f.Write(data, 0, data.Length);
            }
            string outPath = Path.Combine(dir, "tiny.bin");
            new ModelConverter().Convert(folder, outPath);
            long expect = 12 * 4 + 611009;
            int tensors = 0;
            foreach (var x in t)
            {
                if (x.name == "proj_out.weight") continue;
                tensors++;
                var shape = x.shape.Where(v => v != 1).ToArray();
                string mapped = x.name;
                bool f32 = shape.Length < 2 || mapped.EndsWith("conv1.bias") || mapped.EndsWith("conv2.bias") || mapped.Contains("embed_positions");
                int dims = mapped.EndsWith("conv1.bias") || mapped.EndsWith("conv2.bias") ? 2 : shape.Length;
                expect += 12 + dims * 4 + Encoding.UTF8.GetByteCount(GgmlName(mapped)) + shape.Aggregate(1L, (a, b) => a * b) * (f32 ? 4 : 2);
            }
            var bytes = File.ReadAllBytes(outPath);
            Check(BitConverter.ToUInt32(bytes, 0) == 0x67676d6c && BitConverter.ToInt32(bytes, 4) == vocab
                  && BitConverter.ToInt32(bytes, 40) == 128, "converter header");
            Check(bytes.Length == expect, "converter output size (" + bytes.Length + " vs " + expect + ", " + tensors + " tensors)");
        }

        // the converter's renaming, enough to know each name's length
        static string GgmlName(string hf)
        {
            string n = hf.StartsWith("model.") ? hf.Substring(6) : hf;
            n = n.Replace(".layers.", ".blocks.")
                 .Replace("self_attn.k_proj", "attn.key").Replace("self_attn.q_proj", "attn.query")
                 .Replace("self_attn.v_proj", "attn.value").Replace("self_attn.out_proj", "attn.out")
                 .Replace("self_attn_layer_norm", "attn_ln")
                 .Replace("encoder_attn.k_proj", "cross_attn.key").Replace("encoder_attn.q_proj", "cross_attn.query")
                 .Replace("encoder_attn.v_proj", "cross_attn.value").Replace("encoder_attn.out_proj", "cross_attn.out")
                 .Replace("encoder_attn_layer_norm", "cross_attn_ln")
                 .Replace("fc1", "mlp.0").Replace("fc2", "mlp.2").Replace("final_layer_norm", "mlp_ln");
            switch (n)
            {
                case "encoder.layer_norm.weight": return "encoder.ln_post.weight";
                case "encoder.layer_norm.bias": return "encoder.ln_post.bias";
                case "encoder.embed_positions.weight": return "encoder.positional_embedding";
                case "decoder.layer_norm.weight": return "decoder.ln.weight";
                case "decoder.layer_norm.bias": return "decoder.ln.bias";
                case "decoder.embed_positions.weight": return "decoder.positional_embedding";
                case "decoder.embed_tokens.weight": return "decoder.token_embedding.weight";
            }
            return n;
        }

        static void Programs()
        {
            // a program that fills its error stream must not hang the caller (this is how
            // the installer checks the engines: whisper-cli prints its help to stderr)
            string self = Environment.ProcessPath;
            var t = System.Diagnostics.Stopwatch.StartNew();
            string o = self == null ? null : Platform.Capture(self, "_noise", 60000);
            Check(o == "quiet ok", "running a program with a full error stream (" + t.ElapsedMilliseconds + " ms)");
        }

        static void Engines()
        {
            var plan = WhisperLite.Setup.Engines.For(new Platform.Gpu { Kind = Platform.Mac ? "metal" : "none" });
            Check(plan.WhisperUrl.StartsWith("https://github.com/") && plan.LlamaUrl.StartsWith("https://github.com/"), "engine downloads for " + Platform.Id);
            Check(Catalog.Models.Count == 8 && Catalog.Models.Select(m => m.No).Distinct().Count() == 8, "model list");
        }
    }
}

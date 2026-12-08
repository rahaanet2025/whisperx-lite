// Converts a Whisper large-v3 / turbo model into the whisper.cpp ("ggml") format.
//
// Two sources are understood:
//   * a Hugging Face model folder: config.json + model.safetensors (or several
//     model-0000x-of-0000y.safetensors with model.safetensors.index.json)
//   * a CTranslate2 folder (what the old WhisperX setup made): model.bin
//
// The output is the same file whisper.cpp's own models/convert-h5-to-ggml.py
// writes (16-bit floats; 1-D tensors, conv biases and position embeddings as
// 32-bit floats holding the 16-bit-rounded values). The word list and the 128
// mel filters are identical for every large-v3 based model and are embedded in
// this program (res/vocab_mel128.bin, taken from OpenAI's whisper assets).

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace WhisperLite
{
    public class ConvertException : Exception
    {
        public ConvertException(string msg) : base(msg) { }
    }

    public static class Half
    {
        // float32 bits -> float16 bits, round to nearest even (same as numpy / torch)
        public static ushort FromFloatBits(uint f)
        {
            uint fExp, fSig;
            ushort hSgn = (ushort)((f & 0x80000000u) >> 16);
            fExp = f & 0x7f800000u;
            if (fExp >= 0x47800000u)
            {
                if (fExp == 0x7f800000u)
                {
                    fSig = f & 0x007fffffu;
                    if (fSig != 0)
                    {
                        ushort ret = (ushort)(0x7c00u + (fSig >> 13));
                        if (ret == 0x7c00u) ret++;
                        return (ushort)(hSgn + ret);
                    }
                    return (ushort)(hSgn + 0x7c00u);
                }
                return (ushort)(hSgn + 0x7c00u);
            }
            if (fExp <= 0x38000000u)
            {
                if (fExp < 0x33000000u) return hSgn;
                fExp >>= 23;
                fSig = 0x00800000u + (f & 0x007fffffu);
                fSig >>= (int)(113 - fExp);
                if (((fSig & 0x00003fffu) != 0x00001000u) || (f & 0x000007ffu) != 0)
                    fSig += 0x00001000u;
                return (ushort)(hSgn + (ushort)(fSig >> 13));
            }
            ushort hExp = (ushort)((fExp - 0x38000000u) >> 13);
            fSig = f & 0x007fffffu;
            if ((fSig & 0x00003fffu) != 0x00001000u) fSig += 0x00001000u;
            ushort hSig = (ushort)(fSig >> 13);
            return (ushort)(hSgn + (ushort)(hExp + hSig));
        }

        // float16 bits -> float32 bits (exact)
        public static uint ToFloatBits(ushort h)
        {
            uint hExp = (uint)(h & 0x7c00u);
            uint fSgn = ((uint)h & 0x8000u) << 16;
            if (hExp == 0)
            {
                uint hSig = (uint)(h & 0x03ffu);
                if (hSig == 0) return fSgn;
                hSig <<= 1;
                while ((hSig & 0x0400u) == 0) { hSig <<= 1; hExp++; }
                uint fExp = (uint)(127 - 15 - hExp) << 23;
                uint fSig = (hSig & 0x03ffu) << 13;
                return fSgn + fExp + fSig;
            }
            if (hExp == 0x7c00u) return fSgn + 0x7f800000u + (((uint)(h & 0x03ffu)) << 13);
            return fSgn + ((((uint)(h & 0x7fffu)) + 0x1c000u) << 13);
        }

        public static ushort FromBf16(ushort b)
        {
            return FromFloatBits(((uint)b) << 16);
        }
    }

    // One tensor in a source file: where its bytes are and how they are stored.
    class SourceTensor
    {
        public string File;
        public long Offset;
        public long Bytes;
        public string DType;     // "F32", "F16", "BF16"
        public long[] Shape;     // as stored (row-major, outermost first)
        public long RowStart;    // first row to take (CTranslate2 fused tensors)
        public long RowCount;    // rows to take, -1 = all
        public long Elements()
        {
            long n = 1;
            foreach (var d in Shape) n *= d;
            return n;
        }
    }

    class OutTensor
    {
        public string Name;
        public SourceTensor Src;
        public long[] Shape;     // ggml shape, outermost first (before reversing)
    }

    public class ModelConverter
    {
        public Action<string> Log = delegate { };
        public Action<double> Progress = delegate { };

        int nVocab, nAudioCtx, nAudioState, nAudioHead, nAudioLayer;
        int nTextCtx, nTextState, nTextHead, nTextLayer, nMels;
        readonly List<OutTensor> tensors = new List<OutTensor>();

        public static bool LooksConvertible(string folder)
        {
            return File.Exists(Path.Combine(folder, "model.bin")) && !IsGgml(Path.Combine(folder, "model.bin"))
                || (File.Exists(Path.Combine(folder, "config.json"))
                    && Directory.GetFiles(folder, "*.safetensors").Length > 0);
        }

        static bool IsGgml(string path)
        {
            try
            {
                using (var f = File.OpenRead(path))
                {
                    var b = new byte[4];
                    return f.Read(b, 0, 4) == 4 && BitConverter.ToUInt32(b, 0) == 0x67676d6c;
                }
            }
            catch { return false; }
        }

        public void Convert(string folder, string outPath)
        {
            tensors.Clear();
            string ct2 = Path.Combine(folder, "model.bin");
            if (Directory.GetFiles(folder, "*.safetensors").Length > 0)
            {
                Log("Reading the Hugging Face model in " + folder);
                LoadSafetensors(folder);
            }
            else if (File.Exists(ct2))
            {
                Log("Reading the CTranslate2 model " + ct2);
                LoadCt2(ct2);
            }
            else
                throw new ConvertException("No model files found in " + folder);

            Check();
            Write(outPath);
        }

        // ---------------------------------------------------------------- Hugging Face

        static Dictionary<string, object> ReadJson(string path)
        {
            return (Dictionary<string, object>)Json.Parse(File.ReadAllText(path, Encoding.UTF8));
        }

        static int GetInt(Dictionary<string, object> d, string key, int fallback)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null)
            {
                try { return System.Convert.ToInt32(v); } catch { }
            }
            return fallback;
        }

        void LoadSafetensors(string folder)
        {
            var cfg = ReadJson(Path.Combine(folder, "config.json"));
            nVocab = GetInt(cfg, "vocab_size", 51866);
            nAudioCtx = GetInt(cfg, "max_source_positions", 1500);
            nAudioState = GetInt(cfg, "d_model", 1280);
            nAudioHead = GetInt(cfg, "encoder_attention_heads", 20);
            nAudioLayer = GetInt(cfg, "encoder_layers", 32);
            // The decoder's real context is the size of its position table.
            nTextCtx = GetInt(cfg, "max_target_positions", GetInt(cfg, "max_length", 448));
            nTextState = nAudioState;
            nTextHead = GetInt(cfg, "decoder_attention_heads", 20);
            nTextLayer = GetInt(cfg, "decoder_layers", 4);
            nMels = GetInt(cfg, "num_mel_bins", 128);

            var files = new List<string>();
            string index = Path.Combine(folder, "model.safetensors.index.json");
            if (File.Exists(Path.Combine(folder, "model.safetensors")))
                files.Add(Path.Combine(folder, "model.safetensors"));
            else if (File.Exists(index))
            {
                var map = (Dictionary<string, object>)ReadJson(index)["weight_map"];
                foreach (var v in map.Values)
                {
                    string p = Path.Combine(folder, (string)v);
                    if (!files.Contains(p)) files.Add(p);
                }
            }
            else
                files.AddRange(Directory.GetFiles(folder, "*.safetensors"));

            foreach (var file in files)
            {
                if (!File.Exists(file)) throw new ConvertException("Missing file: " + file);
                long dataStart;
                Dictionary<string, object> header;
                using (var f = File.OpenRead(file))
                {
                    var b8 = new byte[8];
                    ReadExact(f, b8, 8);
                    long n = BitConverter.ToInt64(b8, 0);
                    if (n <= 0 || n > 100000000) throw new ConvertException("Not a safetensors file: " + file);
                    var hb = new byte[n];
                    ReadExact(f, hb, (int)n);
                    header = (Dictionary<string, object>)Json.Parse(Encoding.UTF8.GetString(hb));
                    dataStart = 8 + n;
                }
                foreach (var kv in header)
                {
                    if (kv.Key == "__metadata__") continue;
                    var t = (Dictionary<string, object>)kv.Value;
                    var shapeObj = (object[])t["shape"];
                    var offs = (object[])t["data_offsets"];
                    var src = new SourceTensor
                    {
                        File = file,
                        DType = (string)t["dtype"],
                        Shape = new long[shapeObj.Length],
                        Offset = dataStart + System.Convert.ToInt64(offs[0]),
                        Bytes = System.Convert.ToInt64(offs[1]) - System.Convert.ToInt64(offs[0]),
                        RowCount = -1,
                    };
                    for (int i = 0; i < shapeObj.Length; i++) src.Shape[i] = System.Convert.ToInt64(shapeObj[i]);
                    AddHf(kv.Key, src);
                }
            }
        }

        static readonly Dictionary<string, string> ConvMap = new Dictionary<string, string>
        {
            {"self_attn.k_proj", "attn.key"},
            {"self_attn.q_proj", "attn.query"},
            {"self_attn.v_proj", "attn.value"},
            {"self_attn.out_proj", "attn.out"},
            {"self_attn_layer_norm", "attn_ln"},
            {"encoder_attn.q_proj", "cross_attn.query"},
            {"encoder_attn.v_proj", "cross_attn.value"},
            {"encoder_attn.out_proj", "cross_attn.out"},
            {"encoder_attn_layer_norm", "cross_attn_ln"},
            {"fc1", "mlp.0"},
            {"fc2", "mlp.2"},
            {"final_layer_norm", "mlp_ln"},
            {"encoder.layer_norm.bias", "encoder.ln_post.bias"},
            {"encoder.layer_norm.weight", "encoder.ln_post.weight"},
            {"encoder.embed_positions.weight", "encoder.positional_embedding"},
            {"decoder.layer_norm.bias", "decoder.ln.bias"},
            {"decoder.layer_norm.weight", "decoder.ln.weight"},
            {"decoder.embed_positions.weight", "decoder.positional_embedding"},
            {"decoder.embed_tokens.weight", "decoder.token_embedding.weight"},
        };

        // Same renaming as whisper.cpp's convert-h5-to-ggml.py
        void AddHf(string name, SourceTensor src)
        {
            if (name == "proj_out.weight") return;       // tied to the token embedding
            string[] parts = name.Split('.');
            int skip = parts[0] == "model" ? 1 : 0;
            var nn = new List<string>();
            for (int i = skip; i < parts.Length; i++) nn.Add(parts[i]);
            string mapped;
            if (nn.Count > 1 && nn[1] == "layers")
            {
                nn[1] = "blocks";
                string mid = string.Join(".", nn.GetRange(3, nn.Count - 4).ToArray());
                string m;
                if (mid == "encoder_attn.k_proj") m = nn[0] == "encoder" ? "attn.key" : "cross_attn.key";
                else if (!ConvMap.TryGetValue(mid, out m)) throw new ConvertException("Unexpected tensor: " + name);
                var outParts = new List<string>(nn.GetRange(0, 3));
                outParts.Add(m);
                outParts.Add(nn[nn.Count - 1]);
                mapped = string.Join(".", outParts.ToArray());
            }
            else
            {
                mapped = string.Join(".", nn.ToArray());
                string m;
                if (ConvMap.TryGetValue(mapped, out m)) mapped = m;
            }
            Add(mapped, src, Squeeze(src.Shape));
        }

        static long[] Squeeze(long[] shape)
        {
            var l = new List<long>();
            foreach (var d in shape) if (d != 1) l.Add(d);
            return l.ToArray();
        }

        void Add(string name, SourceTensor src, long[] shape)
        {
            if (name == "encoder.conv1.bias" || name == "encoder.conv2.bias")
                shape = new long[] { shape[0], 1 };
            tensors.Add(new OutTensor { Name = name, Src = src, Shape = shape });
        }

        // ---------------------------------------------------------------- CTranslate2

        void LoadCt2(string path)
        {
            var vars = new Dictionary<string, SourceTensor>();
            var scalars = new Dictionary<string, long>();
            using (var f = File.OpenRead(path))
            using (var r = new BinaryReader(f))
            {
                uint version = r.ReadUInt32();
                if (version < 5 || version > 6)
                    throw new ConvertException("Unknown CTranslate2 file version " + version);
                string spec = Ct2String(r);
                if (spec != "WhisperSpec") throw new ConvertException("Not a Whisper model (" + spec + ")");
                r.ReadUInt32(); // spec revision
                uint n = r.ReadUInt32();
                for (uint i = 0; i < n; i++)
                {
                    string name = Ct2String(r);
                    int rank = r.ReadByte();
                    var shape = new long[rank];
                    for (int k = 0; k < rank; k++) shape[k] = r.ReadUInt32();
                    int dt = r.ReadByte();
                    long bytes = r.ReadUInt32();
                    long pos = f.Position;
                    if (rank == 0)
                    {
                        var b = r.ReadBytes((int)bytes);
                        long v = 0;
                        if (dt == 1) v = (sbyte)b[0];
                        else if (dt == 2) v = BitConverter.ToInt16(b, 0);
                        else if (dt == 3) v = BitConverter.ToInt32(b, 0);
                        scalars[name] = v;
                        continue;
                    }
                    string dtype = dt == 0 ? "F32" : dt == 4 ? "F16" : dt == 5 ? "BF16" : "INT" + dt;
                    vars[name] = new SourceTensor
                    {
                        File = path, Offset = pos, Bytes = bytes, DType = dtype, Shape = shape, RowCount = -1
                    };
                    f.Seek(bytes, SeekOrigin.Current);
                }
            }

            Func<string, SourceTensor> get = delegate (string key)
            {
                SourceTensor t;
                if (!vars.TryGetValue(key, out t)) throw new ConvertException("Missing in model.bin: " + key);
                if (t.DType.StartsWith("INT"))
                    throw new ConvertException("This model.bin is compressed to 8-bit numbers and cannot be converted. " +
                                               "Use the original model from Hugging Face instead.");
                return t;
            };

            var conv1 = get("encoder/conv1/weight");
            nAudioState = (int)conv1.Shape[0];
            nMels = (int)conv1.Shape[1];
            nTextState = nAudioState;
            nAudioCtx = (int)get("encoder/position_encodings/encodings").Shape[0];
            nTextCtx = (int)get("decoder/position_encodings/encodings").Shape[0];
            nVocab = (int)get("decoder/embeddings/weight").Shape[0];
            long h;
            nAudioHead = scalars.TryGetValue("encoder/num_heads", out h) ? (int)h : nAudioState / 64;
            nTextHead = scalars.TryGetValue("decoder/num_heads", out h) ? (int)h : nTextState / 64;
            nAudioLayer = 0;
            while (vars.ContainsKey("encoder/layer_" + nAudioLayer + "/self_attention/linear_0/weight")) nAudioLayer++;
            nTextLayer = 0;
            while (vars.ContainsKey("decoder/layer_" + nTextLayer + "/self_attention/linear_0/weight")) nTextLayer++;
            long d = nAudioState;

            Action<string, string> plain = delegate (string ggml, string key)
            {
                var t = get(key);
                Add(ggml, t, Squeeze(t.Shape));
            };
            // rows [part*d, (part+1)*d) of a fused projection
            Action<string, string, int> part = delegate (string ggml, string key, int p)
            {
                var t = get(key);
                var s = new SourceTensor
                {
                    File = t.File, Offset = t.Offset, Bytes = t.Bytes, DType = t.DType, Shape = t.Shape,
                    RowStart = p * d, RowCount = d
                };
                long[] shape = (long[])t.Shape.Clone();
                shape[0] = d;
                Add(ggml, s, Squeeze(shape));
            };

            plain("encoder.positional_embedding", "encoder/position_encodings/encodings");
            plain("encoder.conv1.weight", "encoder/conv1/weight");
            plain("encoder.conv1.bias", "encoder/conv1/bias");
            plain("encoder.conv2.weight", "encoder/conv2/weight");
            plain("encoder.conv2.bias", "encoder/conv2/bias");
            for (int i = 0; i < nAudioLayer; i++)
            {
                string c = "encoder/layer_" + i + "/", g = "encoder.blocks." + i + ".";
                AttnSelf(plain, part, c, g);
                Mlp(plain, c, g);
            }
            plain("encoder.ln_post.weight", "encoder/layer_norm/gamma");
            plain("encoder.ln_post.bias", "encoder/layer_norm/beta");

            plain("decoder.positional_embedding", "decoder/position_encodings/encodings");
            plain("decoder.token_embedding.weight", "decoder/embeddings/weight");
            for (int i = 0; i < nTextLayer; i++)
            {
                string c = "decoder/layer_" + i + "/", g = "decoder.blocks." + i + ".";
                AttnSelf(plain, part, c, g);
                plain(g + "cross_attn.query.weight", c + "attention/linear_0/weight");
                plain(g + "cross_attn.query.bias", c + "attention/linear_0/bias");
                part(g + "cross_attn.key.weight", c + "attention/linear_1/weight", 0);
                part(g + "cross_attn.value.weight", c + "attention/linear_1/weight", 1);
                part(g + "cross_attn.value.bias", c + "attention/linear_1/bias", 1);
                plain(g + "cross_attn.out.weight", c + "attention/linear_2/weight");
                plain(g + "cross_attn.out.bias", c + "attention/linear_2/bias");
                plain(g + "cross_attn_ln.weight", c + "attention/layer_norm/gamma");
                plain(g + "cross_attn_ln.bias", c + "attention/layer_norm/beta");
                Mlp(plain, c, g);
            }
            plain("decoder.ln.weight", "decoder/layer_norm/gamma");
            plain("decoder.ln.bias", "decoder/layer_norm/beta");
        }

        static void AttnSelf(Action<string, string> plain, Action<string, string, int> part, string c, string g)
        {
            part(g + "attn.query.weight", c + "self_attention/linear_0/weight", 0);
            part(g + "attn.query.bias", c + "self_attention/linear_0/bias", 0);
            part(g + "attn.key.weight", c + "self_attention/linear_0/weight", 1);
            part(g + "attn.value.weight", c + "self_attention/linear_0/weight", 2);
            part(g + "attn.value.bias", c + "self_attention/linear_0/bias", 2);
            plain(g + "attn.out.weight", c + "self_attention/linear_1/weight");
            plain(g + "attn.out.bias", c + "self_attention/linear_1/bias");
            plain(g + "attn_ln.weight", c + "self_attention/layer_norm/gamma");
            plain(g + "attn_ln.bias", c + "self_attention/layer_norm/beta");
        }

        static void Mlp(Action<string, string> plain, string c, string g)
        {
            plain(g + "mlp.0.weight", c + "ffn/linear_0/weight");
            plain(g + "mlp.0.bias", c + "ffn/linear_0/bias");
            plain(g + "mlp.2.weight", c + "ffn/linear_1/weight");
            plain(g + "mlp.2.bias", c + "ffn/linear_1/bias");
            plain(g + "mlp_ln.weight", c + "ffn/layer_norm/gamma");
            plain(g + "mlp_ln.bias", c + "ffn/layer_norm/beta");
        }

        static string Ct2String(BinaryReader r)
        {
            int n = r.ReadUInt16();
            var b = r.ReadBytes(n);
            return Encoding.UTF8.GetString(b, 0, Math.Max(0, n - 1));
        }

        // ---------------------------------------------------------------- checks

        void Check()
        {
            if (nMels != 128)
                throw new ConvertException("This model uses " + nMels + " mel bands; only large-v3 / turbo models (128) are supported.");
            var names = new HashSet<string>();
            foreach (var t in tensors)
            {
                if (!names.Add(t.Name)) throw new ConvertException("Tensor listed twice: " + t.Name);
                if (t.Src.DType != "F32" && t.Src.DType != "F16" && t.Src.DType != "BF16")
                    throw new ConvertException("Unsupported number format " + t.Src.DType + " in " + t.Name);
            }
            // what whisper.cpp will ask for
            var need = new List<string> {
                "encoder.positional_embedding", "encoder.conv1.weight", "encoder.conv1.bias",
                "encoder.conv2.weight", "encoder.conv2.bias", "encoder.ln_post.weight", "encoder.ln_post.bias",
                "decoder.positional_embedding", "decoder.token_embedding.weight", "decoder.ln.weight", "decoder.ln.bias" };
            string[] blk = { "mlp_ln.weight", "mlp_ln.bias", "mlp.0.weight", "mlp.0.bias", "mlp.2.weight", "mlp.2.bias",
                             "attn_ln.weight", "attn_ln.bias", "attn.query.weight", "attn.query.bias", "attn.key.weight",
                             "attn.value.weight", "attn.value.bias", "attn.out.weight", "attn.out.bias" };
            string[] cross = { "cross_attn_ln.weight", "cross_attn_ln.bias", "cross_attn.query.weight", "cross_attn.query.bias",
                               "cross_attn.key.weight", "cross_attn.value.weight", "cross_attn.value.bias",
                               "cross_attn.out.weight", "cross_attn.out.bias" };
            for (int i = 0; i < nAudioLayer; i++) foreach (var s in blk) need.Add("encoder.blocks." + i + "." + s);
            for (int i = 0; i < nTextLayer; i++)
            {
                foreach (var s in blk) need.Add("decoder.blocks." + i + "." + s);
                foreach (var s in cross) need.Add("decoder.blocks." + i + "." + s);
            }
            foreach (var s in need)
                if (!names.Contains(s)) throw new ConvertException("The model is missing " + s);
            if (names.Count != need.Count)
            {
                foreach (var s in names)
                    if (!need.Contains(s)) throw new ConvertException("Unexpected tensor " + s);
            }
            Log(string.Format("  {0} encoder layers, {1} decoder layers, width {2}, {3} tensors",
                nAudioLayer, nTextLayer, nAudioState, tensors.Count));
        }

        // ---------------------------------------------------------------- writing

        static byte[] VocabMel()
        {
            var asm = Assembly.GetExecutingAssembly();
            using (var s = asm.GetManifestResourceStream("vocab_mel128.bin"))
            {
                if (s == null) throw new ConvertException("Built-in word list is missing from the program.");
                var ms = new MemoryStream();
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }

        void Write(string outPath)
        {
            string tmp = outPath + ".part";
            long total = 0, done = 0;
            foreach (var t in tensors) total += Elements(t.Shape);

            using (var o = new BinaryWriter(new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20)))
            {
                foreach (int v in new[] { 0x67676d6c, nVocab, nAudioCtx, nAudioState, nAudioHead, nAudioLayer,
                                          nTextCtx, nTextState, nTextHead, nTextLayer, nMels, 1 })
                    o.Write(v);
                o.Write(VocabMel());

                var open = new Dictionary<string, FileStream>();
                try
                {
                    foreach (var t in tensors)
                    {
                        bool f32 = t.Shape.Length < 2 || t.Name == "encoder.conv1.bias" || t.Name == "encoder.conv2.bias"
                                   || t.Name == "encoder.positional_embedding" || t.Name == "decoder.positional_embedding";
                        byte[] nameBytes = Encoding.UTF8.GetBytes(t.Name);
                        o.Write(t.Shape.Length);
                        o.Write(nameBytes.Length);
                        o.Write(f32 ? 0 : 1);
                        for (int i = t.Shape.Length - 1; i >= 0; i--) o.Write((int)t.Shape[i]);
                        o.Write(nameBytes);

                        FileStream fs;
                        if (!open.TryGetValue(t.Src.File, out fs))
                        {
                            fs = new FileStream(t.Src.File, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
                            open[t.Src.File] = fs;
                        }
                        CopyTensor(fs, t, f32, o);
                        done += Elements(t.Shape);
                        Progress((double)done / total);
                    }
                }
                finally
                {
                    foreach (var fs in open.Values) fs.Dispose();
                }
            }
            if (File.Exists(outPath)) File.Delete(outPath);
            File.Move(tmp, outPath);
        }

        static long Elements(long[] shape)
        {
            long n = 1;
            foreach (var d in shape) n *= d;
            return n;
        }

        static void CopyTensor(FileStream fs, OutTensor t, bool asF32, BinaryWriter o)
        {
            var s = t.Src;
            int esz = s.DType == "F32" ? 4 : 2;
            long rowElems = 1;
            for (int i = 1; i < s.Shape.Length; i++) rowElems *= s.Shape[i];
            long start = s.Offset + (s.RowCount < 0 ? 0 : s.RowStart * rowElems * esz);
            long count = s.RowCount < 0 ? s.Elements() : s.RowCount * rowElems;
            if (count != Elements(t.Shape)) throw new ConvertException("Size mismatch in " + t.Name);
            if (s.RowCount < 0 && count * esz != s.Bytes) throw new ConvertException("Size mismatch in " + t.Name);

            fs.Seek(start, SeekOrigin.Begin);
            const int chunk = 1 << 20; // elements per block
            var inBuf = new byte[chunk * esz];
            var outBuf = new byte[chunk * (asF32 ? 4 : 2)];
            long left = count;
            while (left > 0)
            {
                int n = (int)Math.Min(chunk, left);
                ReadExact(fs, inBuf, n * esz);
                for (int i = 0; i < n; i++)
                {
                    ushort h;
                    if (s.DType == "F16") h = (ushort)(inBuf[2 * i] | (inBuf[2 * i + 1] << 8));
                    else if (s.DType == "BF16") h = Half.FromBf16((ushort)(inBuf[2 * i] | (inBuf[2 * i + 1] << 8)));
                    else h = Half.FromFloatBits(BitConverter.ToUInt32(inBuf, 4 * i));
                    if (asF32)
                    {
                        uint fb = Half.ToFloatBits(h);
                        outBuf[4 * i] = (byte)fb;
                        outBuf[4 * i + 1] = (byte)(fb >> 8);
                        outBuf[4 * i + 2] = (byte)(fb >> 16);
                        outBuf[4 * i + 3] = (byte)(fb >> 24);
                    }
                    else
                    {
                        outBuf[2 * i] = (byte)h;
                        outBuf[2 * i + 1] = (byte)(h >> 8);
                    }
                }
                o.Write(outBuf, 0, n * (asF32 ? 4 : 2));
                left -= n;
            }
        }

        static void ReadExact(Stream s, byte[] buf, int n)
        {
            int off = 0;
            while (off < n)
            {
                int r = s.Read(buf, off, n - off);
                if (r <= 0) throw new ConvertException("The model file ended early (incomplete download?)");
                off += r;
            }
        }
    }
}

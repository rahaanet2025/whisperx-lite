// Everything the installer downloads: the models, the engines for each
// system, ffmpeg and the speech detector. The app reads the same list to name
// and describe the models it finds.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace WhisperLite
{
    public enum ModelKind
    {
        HfWhisper,   // Hugging Face Whisper model, converted here for whisper.cpp
        Ggml,        // ready-made whisper.cpp / parakeet file
        GgmlQ8,      // ready-made whisper.cpp file, then compressed to 8-bit here
        Gguf,        // translation model for llama.cpp
    }

    public class CatalogModel
    {
        public int No;
        public string Name;          // file name without extension, and what the app shows
        public string Language;      // Persian, English, Turkish or Translate
        public string Short, Note;
        public ModelKind Kind;
        public double SizeGB;        // download size
        public double MemoryGB;      // graphics memory (or RAM) it needs to run well
        public string Repo, Url;
        public long MinBytes;
        public string[] OldNames = new string[0];   // folders in the earlier Python setup
        public bool Pick;

        public bool IsTranslator => Kind == ModelKind.Gguf;
        public bool IsParakeet => Name.IndexOf("Parakeet", StringComparison.OrdinalIgnoreCase) >= 0;

        public string PathIn(string appDir) =>
            IsTranslator ? System.IO.Path.Combine(appDir, "models", "translate", Name + ".gguf")
                         : System.IO.Path.Combine(appDir, "models", Name + ".bin");
    }

    public static class Catalog
    {
        public const string WhisperTag = "b5454";          // whisper.cpp 1.9.5
        public const string LlamaTag = "b12728";           // llama.cpp
        public const string Hf = "https://huggingface.co";
        public const string Repo = "rahaanet2025/whisperx-lite";   // engines for macOS and Linux are built here
        public const string EnginesRelease = "engines-" + WhisperTag;

        public static readonly string[] VadUrls = {
            Hf + "/ggml-org/whisper-vad/resolve/main/ggml-silero-v6.2.0.bin",
        };
        public const string VadFile = "ggml-silero-v6.2.0.bin";

        public static readonly List<CatalogModel> Models = new List<CatalogModel>
        {
            new CatalogModel { No = 1, Name = "Persian givia turbo", Language = "Persian", Short = "givia turbo", Note = "Most accurate",
                Kind = ModelKind.HfWhisper, SizeGB = 3.2, MemoryGB = 2.0, Repo = "givia/whisper-large-v3-turbo-persian",
                OldNames = new[] { "givia-turbo", "whisper-fa-turbo" }, Pick = true },
            new CatalogModel { No = 2, Name = "Persian Gholizadeh turbo", Language = "Persian", Short = "Gholizadeh turbo", Note = "Second opinion",
                Kind = ModelKind.HfWhisper, SizeGB = 3.2, MemoryGB = 2.0, Repo = "MohammadGholizadeh/whisper-large-v3-turbo-persian",
                OldNames = new[] { "gholizadeh-turbo" } },
            new CatalogModel { No = 3, Name = "English TheWhisper turbo", Language = "English", Short = "TheWhisper turbo", Note = "Most accurate",
                Kind = ModelKind.HfWhisper, SizeGB = 3.2, MemoryGB = 2.0, Repo = "TheStageAI/thewhisper-large-v3-turbo", Pick = true },
            new CatalogModel { No = 4, Name = "English Parakeet v3", Language = "English", Short = "Parakeet v3", Note = "Fastest",
                Kind = ModelKind.Ggml, SizeGB = 0.7, MemoryGB = 1.5, MinBytes = 500L << 20,
                Url = Hf + "/ggml-org/parakeet-GGUF/resolve/main/ggml-parakeet-tdt-0.6b-v3-q8_0.bin", Pick = true },
            new CatalogModel { No = 5, Name = "Turkish Whisper large-v3", Language = "Turkish", Short = "Whisper large-v3", Note = "Most accurate",
                Kind = ModelKind.GgmlQ8, SizeGB = 3.1, MemoryGB = 2.5, MinBytes = 2500L << 20,
                Url = Hf + "/ggerganov/whisper.cpp/resolve/main/ggml-large-v3.bin", Pick = true },
            new CatalogModel { No = 6, Name = "Turkish Whisper turbo", Language = "Turkish", Short = "Whisper turbo", Note = "Faster",
                Kind = ModelKind.Ggml, SizeGB = 0.9, MemoryGB = 1.5, MinBytes = 700L << 20,
                Url = Hf + "/ggerganov/whisper.cpp/resolve/main/ggml-large-v3-turbo-q8_0.bin" },
            new CatalogModel { No = 7, Name = "Hy-MT3 7B", Language = "Translate", Short = "Hy-MT3 7B", Note = "Most accurate",
                Kind = ModelKind.Gguf, SizeGB = 5.2, MemoryGB = 6.5, MinBytes = 4500L << 20,
                Url = Hf + "/tencent/Hy-MT3-7B-GGUF/resolve/main/Hy-MT3-7B-Q4_K_M.gguf", Pick = true },
            new CatalogModel { No = 8, Name = "Hy-MT3 1.8B", Language = "Translate", Short = "Hy-MT3 1.8B", Note = "Fastest",
                Kind = ModelKind.Gguf, SizeGB = 1.9, MemoryGB = 2.5, MinBytes = 1500L << 20,
                Url = Hf + "/tencent/Hy-MT3-1.8B-GGUF/resolve/main/Hy-MT3-1.8B-Q8_0.gguf" },
        };

        public static CatalogModel Find(string name) =>
            Models.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));

        public static bool IsInstalled(CatalogModel m, string appDir)
        {
            var f = new FileInfo(m.PathIn(appDir));
            return f.Exists && f.Length > 400L << 20;
        }
    }

    // What a model file is, from its name: "<Language> <name>.bin"
    public class ModelInfo
    {
        public string Name, Language, LanguageName, Note;
        public bool Parakeet;

        static readonly string[][] Languages = {
            new[] { "Persian", "fa" }, new[] { "English", "en" }, new[] { "Turkish", "tr" },
            new[] { "Arabic", "ar" }, new[] { "German", "de" }, new[] { "French", "fr" }, new[] { "Spanish", "es" } };

        public static ModelInfo Describe(string pathOrName)
        {
            string name = Path.GetFileNameWithoutExtension(pathOrName ?? "");
            var m = new ModelInfo { Name = name, Language = "auto", LanguageName = "Any language", Note = "" };
            foreach (var l in Languages)
                if (name.StartsWith(l[0] + " ", StringComparison.OrdinalIgnoreCase)) { m.Language = l[1]; m.LanguageName = l[0]; }
            m.Parakeet = name.IndexOf("parakeet", StringComparison.OrdinalIgnoreCase) >= 0;
            var c = Catalog.Find(name);
            if (c != null) m.Note = c.Note;
            return m;
        }
    }
}

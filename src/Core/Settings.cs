using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace WhisperLite
{
    // Plain "key=value" settings in the user's settings folder
    // (%APPDATA%\WhisperX Lite, ~/Library/Application Support/WhisperX Lite,
    // ~/.config/whisperx-lite). A settings.ini left next to the program by an
    // earlier version is taken over the first time.
    public class Settings
    {
        readonly Dictionary<string, string> values = new Dictionary<string, string>();
        public readonly string Path;

        public Settings(string appDir)
        {
            Path = System.IO.Path.Combine(Platform.ConfigDir, "settings.ini");
            string old = System.IO.Path.Combine(appDir, "settings.ini");
            try
            {
                if (!File.Exists(Path) && File.Exists(old))
                {
                    Directory.CreateDirectory(Platform.ConfigDir);
                    File.Copy(old, Path);
                }
            }
            catch { }
            Load(File.Exists(Path) ? Path : old);
        }

        void Load(string file)
        {
            try
            {
                if (!File.Exists(file)) return;
                foreach (var line in File.ReadAllLines(file, Encoding.UTF8))
                {
                    int i = line.IndexOf('=');
                    if (i > 0 && !line.StartsWith("#")) values[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                }
            }
            catch { }
        }

        public bool Has(string key) => values.ContainsKey(key);

        public string Get(string key, string fallback)
        {
            string v;
            return values.TryGetValue(key, out v) ? v : fallback;
        }

        public bool Get(string key, bool fallback)
        {
            string v = Get(key, fallback ? "1" : "0");
            return v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        public double Get(string key, double fallback)
        {
            double d;
            return double.TryParse(Get(key, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : fallback;
        }

        public void Set(string key, string value) { values[key] = (value ?? "").Replace("\r", "").Replace("\n", ""); }
        public void Set(string key, bool value) { values[key] = value ? "1" : "0"; }
        public void Set(string key, double value) { values[key] = value.ToString(CultureInfo.InvariantCulture); }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
                var sb = new StringBuilder("# WhisperX Lite settings\n");
                foreach (var kv in values) sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\n');
                string tmp = Path + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                File.Move(tmp, Path, true);
            }
            catch { }
        }
    }
}

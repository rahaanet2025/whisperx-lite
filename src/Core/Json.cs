// Small JSON helpers on top of System.Text.Json.
//
// Parse() turns a document into plain objects (Dictionary<string, object>,
// object[], string, long, double, bool, null), which is what the model
// converter and the translator read. Write() does the reverse.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace WhisperLite
{
    public static class Json
    {
        public static object Parse(string text)
        {
            using (var doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }))
                return Convert(doc.RootElement);
        }

        static object Convert(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    var d = new Dictionary<string, object>();
                    foreach (var p in e.EnumerateObject()) d[p.Name] = Convert(p.Value);
                    return d;
                case JsonValueKind.Array:
                    var l = new List<object>();
                    foreach (var v in e.EnumerateArray()) l.Add(Convert(v));
                    return l.ToArray();
                case JsonValueKind.String:
                    return e.GetString();
                case JsonValueKind.Number:
                    long n;
                    if (e.TryGetInt64(out n)) return n;
                    return e.GetDouble();
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                default: return null;
            }
        }

        public static string Write(object value)
        {
            var sb = new StringBuilder();
            WriteValue(sb, value);
            return sb.ToString();
        }

        static void WriteValue(StringBuilder sb, object v)
        {
            if (v == null) { sb.Append("null"); return; }
            if (v is string s) { WriteString(sb, s); return; }
            if (v is bool b) { sb.Append(b ? "true" : "false"); return; }
            if (v is int || v is long || v is short || v is byte) { sb.Append(System.Convert.ToInt64(v).ToString(CultureInfo.InvariantCulture)); return; }
            if (v is double || v is float || v is decimal)
            {
                sb.Append(System.Convert.ToDouble(v).ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (v is IDictionary<string, object> dict)
            {
                sb.Append('{');
                bool first = true;
                foreach (var kv in dict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(sb, kv.Key);
                    sb.Append(':');
                    WriteValue(sb, kv.Value);
                }
                sb.Append('}');
                return;
            }
            if (v is IEnumerable list)
            {
                sb.Append('[');
                bool first = true;
                foreach (var item in list)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteValue(sb, item);
                }
                sb.Append(']');
                return;
            }
            WriteString(sb, v.ToString());
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // Path-style lookups on parsed JSON: Get(obj, "choices", 0, "message", "content")
        public static object Get(object root, params object[] path)
        {
            object cur = root;
            foreach (var key in path)
            {
                if (cur == null) return null;
                if (key is string k)
                {
                    var d = cur as Dictionary<string, object>;
                    object next;
                    if (d == null || !d.TryGetValue(k, out next)) return null;
                    cur = next;
                }
                else
                {
                    var a = cur as object[];
                    int i = System.Convert.ToInt32(key);
                    if (a == null || i < 0 || i >= a.Length) return null;
                    cur = a[i];
                }
            }
            return cur;
        }
    }
}

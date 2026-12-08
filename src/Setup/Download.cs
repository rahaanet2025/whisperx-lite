// Downloads that survive bad connections: a ".part" file is resumed where it
// stopped, each download is tried several times, and the system proxy is used.

using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;

namespace WhisperLite.Setup
{
    static class Download
    {
        static readonly HttpClient Http = MakeClient();

        static HttpClient MakeClient()
        {
            var h = new HttpClientHandler
            {
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 10,
                AutomaticDecompression = DecompressionMethods.None,
            };
            var c = new HttpClient(h) { Timeout = Timeout.InfiniteTimeSpan };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("WhisperX-Lite-Setup/2");
            return c;
        }

        static long Size(string path) => System.IO.File.Exists(path) ? new FileInfo(path).Length : 0;

        // HF_ENDPOINT (the same variable the Hugging Face tools use) points model downloads
        // at a mirror, for places where huggingface.co is blocked or slow.
        public static string Mirror(string url)
        {
            string m = Environment.GetEnvironmentVariable("HF_ENDPOINT");
            if (string.IsNullOrWhiteSpace(m) || !url.StartsWith(Catalog.Hf + "/", StringComparison.Ordinal)) return url;
            return m.Trim().TrimEnd('/') + url.Substring(Catalog.Hf.Length);
        }

        // Returns true when `dest` holds at least `minBytes`.
        public static bool Get(string url, string dest, long minBytes, string label = null)
        {
            url = Mirror(url);
            if (minBytes > 0 && Size(dest) >= minBytes) return true;
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            string part = dest + ".part";
            for (int attempt = 1; attempt <= 5; attempt++)
            {
                try
                {
                    if (Fetch(url, part, label))
                    {
                        if (Size(part) >= Math.Max(1, minBytes))
                        {
                            if (System.IO.File.Exists(dest)) System.IO.File.Delete(dest);
                            System.IO.File.Move(part, dest);
                            return true;
                        }
                        Con.Warn("The download was smaller than expected (" + Con.Size(Size(part)) + "); starting it again.");
                        System.IO.File.Delete(part);
                    }
                }
                catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound || e.StatusCode == HttpStatusCode.Forbidden
                                                     || e.StatusCode == HttpStatusCode.Unauthorized)
                {
                    Con.EndProgress();
                    Con.Info("Not available at " + Short(url) + " (" + (int)e.StatusCode + ").");
                    return false;
                }
                catch (Exception e)
                {
                    Con.EndProgress();
                    Con.Info("Interrupted (" + e.Message + ")" + (attempt < 5 ? "; trying again in a few seconds..." : ""));
                    Thread.Sleep(Math.Min(30, 3 * attempt) * 1000);
                }
            }
            return false;
        }

        static string Short(string url)
        {
            try { var u = new Uri(url); return u.Host; } catch { return url; }
        }

        static bool Fetch(string url, string part, string label)
        {
            long have = Size(part);
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (have > 0) req.Headers.Range = new RangeHeaderValue(have, null);
            using (var res = Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
            {
                if (res.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
                {
                    // the part file is already complete (or the server changed): start over once
                    System.IO.File.Delete(part);
                    return false;
                }
                res.EnsureSuccessStatusCode();
                bool resumed = have > 0 && res.StatusCode == HttpStatusCode.PartialContent;
                if (!resumed) have = 0;
                long? len = res.Content.Headers.ContentLength;
                long total = len.HasValue ? have + len.Value : -1;
                if (resumed) Con.Info("Continuing where it stopped (" + Con.Size(have) + " already here).");
                using (var src = res.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                using (var dst = new FileStream(part, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                {
                    var buf = new byte[1 << 20];
                    var sw = Stopwatch.StartNew();
                    long done = have, startDone = have;
                    while (true)
                    {
                        int n = ReadWithTimeout(src, buf);
                        if (n == 0) break;
                        dst.Write(buf, 0, n);
                        done += n;
                        double rate = sw.Elapsed.TotalSeconds > 1 ? (done - startDone) / sw.Elapsed.TotalSeconds : 0;
                        Con.Progress(label ?? "", done, total, rate);
                    }
                    Con.Progress(label ?? "", done, total > 0 ? total : done, 0);
                    Con.EndProgress();
                    if (total > 0 && done < total) throw new IOException("connection closed early");
                }
            }
            return true;
        }

        static int ReadWithTimeout(Stream s, byte[] buf)
        {
            var task = s.ReadAsync(buf, 0, buf.Length);
            if (!task.Wait(TimeSpan.FromSeconds(90))) throw new IOException("no data for 90 seconds");
            return task.Result;
        }

        // Is the file there? (a 1-byte request)
        public static bool Exists(string url)
        {
            url = Mirror(url);
            try
            {
                var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Range = new RangeHeaderValue(0, 0);
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
                using (var res = Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).GetAwaiter().GetResult())
                    return res.IsSuccessStatusCode;
            }
            catch { return false; }
        }

        public static string Text(string url)
        {
            url = Mirror(url);
            using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60)))
                return Http.GetStringAsync(url, cts.Token).GetAwaiter().GetResult();
        }
    }
}

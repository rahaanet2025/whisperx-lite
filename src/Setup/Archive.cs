// Unpacks .zip (everywhere) and .tar.gz / .tar.xz (macOS and Linux, with the
// system's tar) and keeps only the files that are wanted, all in one folder.

using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace WhisperLite.Setup
{
    static class Archive
    {
        // `want` gets each file's path inside the archive, with '/' separators.
        public static int Extract(string archive, string destDir, Func<string, bool> want)
        {
            Directory.CreateDirectory(destDir);
            string tmp = Path.Combine(Path.GetDirectoryName(archive), "unpack-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmp);
            try
            {
                if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    ZipFile.ExtractToDirectory(archive, tmp, true);
                else
                {
                    var psi = new ProcessStartInfo("tar") { UseShellExecute = false, RedirectStandardError = true };
                    psi.ArgumentList.Add("-xf");
                    psi.ArgumentList.Add(archive);
                    psi.ArgumentList.Add("-C");
                    psi.ArgumentList.Add(tmp);
                    using (var p = Process.Start(psi))
                    {
                        string err = p.StandardError.ReadToEnd();
                        p.WaitForExit();
                        if (p.ExitCode != 0) throw new IOException("tar could not unpack " + Path.GetFileName(archive) + ": " + err.Trim());
                    }
                }
                int n = 0;
                foreach (var f in new DirectoryInfo(tmp).EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
                {
                    if (f is DirectoryInfo && f.LinkTarget == null) continue;
                    string rel = Path.GetRelativePath(tmp, f.FullName).Replace('\\', '/');
                    if (!want(rel)) continue;
                    string to = Path.Combine(destDir, f.Name);
                    if (File.Exists(to) || Directory.Exists(to) || new FileInfo(to).LinkTarget != null)
                    {
                        try { File.Delete(to); } catch { }
                    }
                    if (f.LinkTarget != null)
                        File.CreateSymbolicLink(to, Path.GetFileName(f.LinkTarget));   // same-folder links (libfoo.so -> libfoo.so.1)
                    else
                        File.Move(f.FullName, to, true);
                    n++;
                }
                return n;
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        public static void Gunzip(string gz, string dest)
        {
            using (var src = new GZipStream(File.OpenRead(gz), CompressionMode.Decompress))
            using (var dst = File.Create(dest))
                src.CopyTo(dst);
        }

        public static void MakeExecutable(string path)
        {
            if (OperatingSystem.IsWindows()) return;
            try
            {
                var mode = File.GetUnixFileMode(path);
                File.SetUnixFileMode(path, mode | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute
                                            | UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            }
            catch { }
        }
    }
}

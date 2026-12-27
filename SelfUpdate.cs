// SelfUpdate.cs: looks at the program's own GitHub page for a newer version and puts it in place when the user says so. Mods never come this way.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

[assembly: AssemblyTitle("H3 Mod Loader")]
[assembly: AssemblyProduct("H3 Mod Loader")]
[assembly: AssemblyVersion(H3ModLoader.SelfUpdate.Version + ".0")]
[assembly: AssemblyFileVersion(H3ModLoader.SelfUpdate.Version + ".0")]

namespace H3ModLoader
{
    public class News { public string version = "", url = "", sha = "", notes = ""; public long size; }

    public static class SelfUpdate
    {
        public const string Version = "1.1.0";
        public static string Repo = "overseeringeyes/H3-Mod-Loader"; // "account/repository"; empty = never looks
        public const string Asset = "H3ModLoader.exe"; const long Most = 50L << 20;
        public static string Page { get { return Web.Files + "/" + Repo + "/releases"; } }
        public static bool On { get { return Regex.IsMatch(Repo, @"^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$"); } }

        /// <summary>The newest version when it is newer than this one, otherwise null.</summary>
        public static async Task<News> Look()
        {
            if (!On) return null; var s = await Web.Text(Web.Api + "/repos/" + Repo + "/releases/latest"); return s == null ? null : Read(s, Version);
        }
        public static News Read(string json, string mine)
        {
            var d = Store.Json.DeserializeObject(json) as Dictionary<string, object>; if (d == null) return null; object q;
            if (d.TryGetValue("draft", out q) && true.Equals(q) || d.TryGetValue("prerelease", out q) && true.Equals(q)) return null; var tag = Web.T(d, "tag_name").TrimStart('v'); if (!Regex.IsMatch(tag, @"^\d+\.\d+\.\d+$") || !Web.Newer(tag, mine)) return null;
            var f = Web.L(d, "assets").FirstOrDefault(x => Web.T(x, "name") == Asset); if (f == null) return null;
            var n = new News { version = tag, url = Web.T(f, "browser_download_url"), sha = Regex.Match(Web.T(f, "digest"), "^sha256:([0-9a-f]{64})$").Groups[1].Value, notes = Web.T(d, "body"), size = Web.N(f, "size") };
            // only this program's own page counts, and only with a checksum
            return n.sha != "" && n.size > 0 && n.size <= Most && n.url.StartsWith(Web.Files + "/" + Repo + "/releases/download/", StringComparison.OrdinalIgnoreCase) && !n.url.Contains("..") ? n : null;
        }

        /// <summary>Fetches the new program next to this one and checks it. Nothing is replaced yet.</summary>
        public static async Task<string> Fetch(News n, string exe, Action<string, double> say, CancellationToken stop)
        {
            string to = exe + ".new"; bool good = false;
            try
            {
                await Web.Down(n.url, to, n.size, n.sha, "The new version", k => say("Getting version " + n.version, Math.Min(.99, k / (double)n.size)), stop);
                var v = FileVersionInfo.GetVersionInfo(to); if (v.ProductName != "H3 Mod Loader" || v.FileVersion != n.version + ".0") throw new IOException("What is on the page isn't version " + n.version + " of this program. Nothing was changed."); good = true; return to;
            }
            catch (UnauthorizedAccessException) { throw new IOException("Windows doesn't let this program write in its own folder. Move the folder somewhere else, for example to Documents."); }
            finally { say("", -1); if (!good) try { File.Delete(to); } catch { } }
        }
        /// <summary>A running program can't be overwritten, but it can be renamed. The old one is kept until the new one has started.</summary>
        public static void Swap(string fresh, string exe)
        {
            var old = exe + ".old"; if (File.Exists(old)) File.Delete(old); File.Move(exe, old); try { File.Move(fresh, exe); } catch { File.Move(old, exe); throw; }
        }
        public static void Start(string exe) { Process.Start(new ProcessStartInfo(exe, "--after " + Process.GetCurrentProcess().Id) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) }); }
        /// <summary>The new program waits for the old one to close, then clears it away.</summary>
        public static void After(string[] args)
        {
            int id; if (args.Length == 2 && args[0] == "--after" && int.TryParse(args[1], out id)) try { using (var p = Process.GetProcessById(id)) p.WaitForExit(20000); } catch { }
        }
        public static void Clear(string exe) { foreach (var f in new[] { exe + ".old", exe + ".new" }) for (int n = 0; n < 5 && File.Exists(f); n++) try { File.Delete(f); } catch { Thread.Sleep(200); } }
        public static string Me { get { return Assembly.GetExecutingAssembly().Location; } }
    }
}

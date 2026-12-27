// Online.cs: reads STALKERLOVESONG's public pages on GitHub: FootlongMods (the mods the guns need) and the mod packs that belong to it.
// It only reads. Nothing about the user is sent, and every file is checked against the checksum in the release before it is used.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace H3ModLoader
{
    public class ModSet { public string version = "", tag = "", notes = ""; public List<ModFile> files = new List<ModFile>(); }
    public class ModFile { public string name = "", sha = ""; public long size; }
    public class StalkerPack { public string id = "", name = "", version = "", text = "", file = "", sha = "", minMods = ""; public long size; }

    public static class Web
    {
        public static string Api = "https://api.github.com", Files = "https://github.com";   // the tests put their own here
        public static bool Newer(string a, string b) { Version x, y; return System.Version.TryParse(a, out x) && System.Version.TryParse(b, out y) && x > y; }
        public static string T(Dictionary<string, object> o, string k) { object v; return o.TryGetValue(k, out v) && v != null ? v as string ?? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        public static List<Dictionary<string, object>> L(Dictionary<string, object> o, string k) { object v; var l = o.TryGetValue(k, out v) ? v as IList : null; return l == null ? new List<Dictionary<string, object>>() : l.OfType<Dictionary<string, object>>().ToList(); }
        public static long N(Dictionary<string, object> o, string k) { long n; return long.TryParse(T(o, k), out n) ? n : 0; }

        // the calls that wait are used on purpose: only they keep to the time limits
        static HttpWebResponse Ask(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; var r = (HttpWebRequest)WebRequest.Create(url); r.UserAgent = "H3-Mod-Loader"; r.Accept = "application/vnd.github+json, */*"; r.Timeout = 20000; r.ReadWriteTimeout = 30000; var a = (HttpWebResponse)r.GetResponse(); var u = a.ResponseUri;
            if (Files.StartsWith("https:") && (u.Scheme != "https" || !Regex.IsMatch(u.Host, @"(^|\.)(github\.com|githubusercontent\.com)$", RegexOptions.IgnoreCase))) { a.Close(); throw new IOException("GitHub sent this program somewhere else. Nothing was changed."); } return a;
        }
        /// <summary>A small text, or null when the page doesn't exist.</summary>
        public static Task<string> Text(string url)
        {
            return Task.Run(() =>
            {
                try { using (var r = Ask(url)) using (var i = r.GetResponseStream()) using (var m = new MemoryStream()) { var b = new byte[1 << 15]; int k; while ((k = i.Read(b, 0, b.Length)) > 0) { m.Write(b, 0, k); if (m.Length > 4 << 20) throw new IOException("GitHub sent something unexpected."); } return Encoding.UTF8.GetString(m.ToArray()).TrimStart('\uFEFF'); } }
                catch (WebException x) { var h = x.Response as HttpWebResponse; if (h != null && h.StatusCode == HttpStatusCode.NotFound) return null; if (h != null && ((int)h.StatusCode == 403 || (int)h.StatusCode == 429)) throw new IOException("GitHub wants a break from this internet connection. Try again in an hour."); throw new IOException("GitHub can't be reached right now."); }
            });
        }
        public static async Task<Dictionary<string, object>> Json(string url) { var s = await Text(url); if (s == null) return null; try { return Store.Json.DeserializeObject(s) as Dictionary<string, object>; } catch (Exception x) { if (x is ArgumentException || x is InvalidOperationException) return null; throw; } }

        /// <summary>Fetches one file and checks it. It only gets its real name when it is whole.</summary>
        public static Task Down(string url, string to, long size, string sha, string what, Action<long> got, CancellationToken stop)
        {
            return Task.Run(() =>
            {
                if (File.Exists(to) && new FileInfo(to).Length == size && Sum.Fresh(to) == sha) { got(size); return; } Directory.CreateDirectory(Path.GetDirectoryName(to)); string part = to + ".part";
                try
                {
                    using (var r = Ask(url)) using (var i = r.GetResponseStream()) using (var o = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        var b = new byte[1 << 16]; long all = 0; int k; while ((k = i.Read(b, 0, b.Length)) > 0) { stop.ThrowIfCancellationRequested(); all += k; if (all > size) break; o.Write(b, 0, k); got(all); }
                    }
                    if (new FileInfo(part).Length != size || Sum.Fresh(part) != sha) throw new IOException(what + " didn't arrive whole. Nothing was changed, try again later."); if (File.Exists(to)) File.Delete(to); File.Move(part, to);
                }
                catch (WebException) { throw new IOException("GitHub can't be reached right now. Nothing was changed."); }
                finally { try { File.Delete(part); } catch { } }
            });
        }
    }

    public static class Stalker
    {
        public const string Mods = "STALKERLOVESONG/FootlongMods-releases", Installer = "STALKERLOVESONG/H3Loader", Editor = "STALKERLOVESONG/Anvil"; const long Most = 64L << 20, MostPack = 1L << 30;
        static readonly Regex Dll = new Regex(@"^[A-Za-z0-9_][A-Za-z0-9_.\-]*\.dll$"), Sha = new Regex("^[0-9a-f]{64}$"), Num = new Regex(@"^\d+\.\d+(\.\d+){0,2}$");
        public static string Page(string repo) { return "https://github.com/" + repo + "/releases"; }
        static string Link(string tag, string file) { return Web.Files + "/" + Mods + "/releases/download/" + Uri.EscapeDataString(tag) + "/" + Uri.EscapeDataString(file); }
        static string Folder(string v) { return Path.Combine(Store.Dir, "Online", v); }

        /// <summary>The newest FootlongMods, or null when the page has nothing usable.</summary>
        public static async Task<ModSet> Latest()
        {
            var d = await Web.Json(Web.Api + "/repos/" + Mods + "/releases/latest"); if (d == null) return null; var tag = Web.T(d, "tag_name"); if (!Regex.IsMatch(tag, @"^[A-Za-z0-9._-]{1,40}$")) return null;
            var m = await Web.Json(Link(tag, "manifest.json")); return m == null ? null : Read(m, tag, Web.T(d, "body"));
        }
        public static ModSet Read(Dictionary<string, object> m, string tag, string notes)
        {
            var s = new ModSet { version = Web.T(m, "version"), tag = tag, notes = notes }; foreach (var f in Web.L(m, "files")) s.files.Add(new ModFile { name = Web.T(f, "name"), sha = Web.T(f, "sha256").ToLowerInvariant(), size = Web.N(f, "size") });
            // one strange line and none of it is used
            return Num.IsMatch(s.version) && s.files.Count > 0 && s.files.Count <= 40 && s.files.All(f => Dll.IsMatch(f.name) && Sha.IsMatch(f.sha) && f.size > 0 && f.size <= Most) && s.files.Select(f => f.name.ToLowerInvariant()).Distinct().Count() == s.files.Count && s.files.Any(f => f.name == "H3VR2Lib.dll") ? s : null;
        }
        public static async Task<List<Wanted>> Fetch(ModSet s, Action<string, double> say, CancellationToken stop)
        {
            var l = new List<Wanted>(); long all = s.files.Sum(f => f.size), done = 0; foreach (var f in s.files) { var to = Path.Combine(Folder("FootlongMods " + s.version), f.name); long before = done; await Web.Down(Link(s.tag, f.name), to, f.size, f.sha, f.name, n => say("Getting FootlongMods " + s.version, Math.Min(.99, (before + n) / (double)all)), stop); done += f.size; l.Add(new Wanted { name = f.name, path = to, sha = f.sha, size = f.size, title = "FootlongMods " + s.version }); }
            return l;
        }

        public static async Task<List<StalkerPack>> Packs() { var d = await Web.Json(Link("pallets", "pallets.json")); return d == null ? new List<StalkerPack>() : ReadPacks(d); }
        public static List<StalkerPack> ReadPacks(Dictionary<string, object> d)
        {
            return Web.L(d, "pallets").Select(p => new StalkerPack { id = Web.T(p, "id"), name = Web.T(p, "name"), version = Web.T(p, "version"), text = Web.T(p, "description"), file = Web.T(p, "file"), sha = Web.T(p, "sha256").ToLowerInvariant(), minMods = Web.T(p, "minMods"), size = Web.N(p, "size") })
                .Where(p => Regex.IsMatch(p.id, @"^[a-z0-9_]+(\.[a-z0-9_]+)+$") && p.name != "" && Num.IsMatch(p.version) && Regex.IsMatch(p.file, @"^[A-Za-z0-9_][A-Za-z0-9_.\-]*\.mustard$") && Sha.IsMatch(p.sha) && p.size > 0 && p.size <= MostPack).GroupBy(p => p.id).Select(g => g.First()).ToList();
        }
        public static async Task<Wanted> Fetch(StalkerPack p, Action<string, double> say, CancellationToken stop)
        {
            var to = Path.Combine(Folder("Packs"), p.id + ".mustard"); await Web.Down(Link("pallets", p.file), to, p.size, p.sha, p.name, n => say("Getting " + p.name, Math.Min(.99, n / (double)p.size)), stop); return new Wanted { name = p.id + ".mustard", path = to, sha = p.sha, size = p.size, title = p.name };
        }
        /// <summary>The newest version number of one of the other programs, "" when it isn't known.</summary>
        public static async Task<string> Newest(string repo) { var d = await Web.Json(Web.Api + "/repos/" + repo + "/releases/latest"); var v = d == null ? "" : Web.T(d, "tag_name").TrimStart('v'); return Num.IsMatch(v) ? v : ""; }
    }
}

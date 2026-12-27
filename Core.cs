// Core.cs: settings on disk, what is inside a .mustard file, checksums, links
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace H3ModLoader
{
    public class ModEntry { public string path = ""; public bool on = true; }

    public class OwnPack
    {
        public string id = "", name = "";
        public List<ModEntry> mods = new List<ModEntry>();
        public List<string> picks = new List<string>();   // ids of things in the library
        public bool shared;
        public string key = "";      // the secret part of the link
    }

    public class PackFile { public string name = "", sha = "", title = "", version = ""; public long size; }

    public class PackList   // what a host tells a friend
    {
        public int v = 1;
        public string name = "", rev = "", game = "";
        public int kept;             // mods the host has in the pack that are never shared
        public List<PackFile> files = new List<PackFile>();
        public List<string> addrs = new List<string>();
    }

    public class FriendPack
    {
        public string id = "", name = "", key = "", cert = "", pack = "", game = "", rev = "";   // pack: the host's own number for it
        public int kept;
        public List<string> addrs = new List<string>();
        public List<PackFile> files = new List<PackFile>();
        public string lastOk = "";
    }

    public class Config
    {
        public List<OwnPack> packs = new List<OwnPack>();
        public List<FriendPack> friends = new List<FriendPack>();
        public string active = "", adb = "", player = "Player", publicAddress = "", gameVersion = "";
        public bool autoHeadset = true, internet, background;
        public int port = 47632;
        public Dictionary<string, string> put = new Dictionary<string, string>();   // headset -> the pack it got last
        public Dictionary<string, List<string>> managed = new Dictionary<string, List<string>>();   // headset -> files this program put there
    }

    public static class Store
    {
        public static string Dir;
        static readonly object gate = new object();
        public static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 32 << 20, RecursionLimit = 64 };

        public static void Open(string dir) { Dir = dir; Directory.CreateDirectory(dir); }

        public static string DefaultDir()
        {
            var here = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data");
            try { Directory.CreateDirectory(here); var t = Path.Combine(here, ".write"); File.WriteAllText(t, ""); File.Delete(t); return here; }
            catch { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "H3 Mod Loader"); }
        }

        public static Config Load()
        {
            foreach (var f in new[] { "settings.json", "settings.backup.json" })
            {
                var p = Path.Combine(Dir, f);
                try { if (File.Exists(p)) { var c = Json.Deserialize<Config>(File.ReadAllText(p, Encoding.UTF8)); if (c != null) return c; } } catch { }
            }
            return new Config();
        }

        public static void Save(Config c)
        {
            lock (gate)
            {
                string p = Path.Combine(Dir, "settings.json"), t = p + ".new", b = Path.Combine(Dir, "settings.backup.json");
                File.WriteAllText(t, Json.Serialize(c), new UTF8Encoding(false));
                if (File.Exists(p)) File.Replace(t, p, b); else File.Move(t, p);
            }
        }
        public static string FriendDir(FriendPack f) { return Path.Combine(Dir, "Friends", f.id); }
    }

    /// <summary>What the manifest of a .mustard file says.</summary>
    public class ModInfo
    {
        public string Path, File, Id = "", Name = "", Author = "", Version = "", Description = "", Kind = "", Type = "", Problem = "";
        public long Size;
        public DateTime Time;
        public bool Private;                                   // its maker says: don't share
        public bool Gun; public HashSet<string> Gives = new HashSet<string>(), Needs = new HashSet<string>();   // kinds of magazine that aren't the game's own, and "rounds:(id of a pack with ammunition)"
        public HashSet<string> Inside = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // ids of all packs in it, its own included
        public bool Own;                                       // a pack of packs that also has things of its own
        /// <summary>Is everything in it also in the others? The name of a pack of packs doesn't count, only what is in it.</summary>
        public bool Within(ICollection<string> others) { return Inside.Count > 0 && Inside.All(x => others.Contains(x) || !Own && Inside.Count > 1 && string.Equals(x, Id, StringComparison.OrdinalIgnoreCase)); }

        static readonly Regex Closed = new Regex(@"\b(don['’]?t|do not|never)\s+(share|upload|distribute|pass)|^\s*private\s*[:.]", RegexOptions.IgnoreCase);
        static readonly ConcurrentDictionary<string, ModInfo> cache = new ConcurrentDictionary<string, ModInfo>(StringComparer.OrdinalIgnoreCase);

        public static ModInfo Of(string path)
        {
            var fi = new FileInfo(path);
            if (!fi.Exists) return new ModInfo { Path = path, File = System.IO.Path.GetFileName(path), Name = System.IO.Path.GetFileNameWithoutExtension(path), Problem = "The file is gone" };
            ModInfo m;
            if (cache.TryGetValue(path, out m) && m.Size == fi.Length && m.Time == fi.LastWriteTimeUtc) return m;
            m = Read(path, fi); cache[path] = m; return m;
        }

        static ModInfo Read(string path, FileInfo fi)
        {
            var m = new ModInfo { Path = path, File = fi.Name, Name = System.IO.Path.GetFileNameWithoutExtension(path), Size = fi.Length, Time = fi.LastWriteTimeUtc };
            try
            {
                using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var z = new ZipArchive(s, ZipArchiveMode.Read))
                {
                    m.Problem = Unsafe(z) ?? "";
                    var e = z.GetEntry("manifest.json"); if (e == null) { m.Problem = "Not a mod: it has no manifest"; return m; }
                    var d = Parse(e); m.Take(d);
                    var packs = Get(d, "packs") as IList;
                    if (packs != null)
                    {
                        m.Own = Has(d, "items") || Has(d, "levels");
                        foreach (var p in packs)
                        {
                            var o = p as Dictionary<string, object>; var dir = (o != null ? Str(o, "path") : p as string) ?? ""; dir = dir.Replace('\\', '/').Trim('/'); if (dir == "") continue;
                            var ie = z.GetEntry(dir + "/manifest.json"); string id = dir.Substring(dir.LastIndexOf('/') + 1);
                            if (ie != null) { var x = Parse(ie); if (Str(x, "id") != "") id = Str(x, "id"); if (Shut(x)) m.Private = true; }
                            m.Inside.Add(id);
                        }
                        m.Kind = m.Inside.Count == 1 ? "1 pack inside" : m.Inside.Count + " packs inside";
                    }
                    else
                    {
                        var items = Get(d, "items") as IList; var t = Str(d, "type"); m.Type = t; if (items != null && t == "items") foreach (var x in items) Magazines(m, z.GetEntry(x as string ?? "")); if (m.Id != "" && z.GetEntry("ammo/calibres.json") != null) m.Gives.Add("rounds:" + Key(m.Id));
                        m.Kind = items != null ? (items.Count == 1 ? "1 item" : items.Count + " items") : t == "" ? "mod" : t == "level" ? "map" : t;
                    }
                    if (m.Id != "") m.Inside.Add(m.Id);
                }
            }
            catch (InvalidDataException) { m.Problem = "The file is damaged"; }
            catch (Exception x) { m.Problem = "Can't be read: " + x.Message; }
            return m;
        }

        static readonly Regex KindOf = new Regex("\"kind\"\\s*:\\s*\"(gun|magazine)\""), MagOf = new Regex("\"magazineType\"\\s*:\\s*\"extref://anvil\\.mustard/([^\"]+)\""), RoundOf = new Regex("\"defaultRound\"\\s*:\\s*\"extref://mustard\\.([^/\"]+)/ItemDef/");
        static void Magazines(ModInfo m, ZipArchiveEntry e)   // only looked for, not parsed: the hand poses make these files long
        {
            if (e == null || e.Length > 8 << 20) return; string s; using (var r = new StreamReader(e.Open(), Encoding.UTF8)) s = r.ReadToEnd(); var k = KindOf.Match(s); if (!k.Success) return; bool gun = k.Groups[1].Value == "gun"; if (gun) m.Gun = true;
            foreach (Match x in MagOf.Matches(s)) (gun ? m.Needs : m.Gives).Add(x.Groups[1].Value);
            if (gun) foreach (Match x in RoundOf.Matches(s)) if (Key(x.Groups[1].Value) != Key(m.Id)) m.Needs.Add("rounds:" + Key(x.Groups[1].Value));
        }
        static string Key(string id) { return new string(id.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_').ToArray()); }   // the way the game writes a pack's id
        void Take(Dictionary<string, object> d)
        {
            Id = Str(d, "id"); if (Str(d, "name") != "") Name = Str(d, "name"); Author = Str(d, "author"); Version = Str(d, "version"); Description = Str(d, "description"); if (Shut(d)) Private = true;
        }
        static bool Has(Dictionary<string, object> d, string k) { var l = Get(d, k) as IList; return l != null && l.Count > 0; }
        static bool Shut(Dictionary<string, object> d) { object v = Get(d, "private"); return v is bool && (bool)v || Closed.IsMatch(Str(d, "description")) || Closed.IsMatch(Str(d, "license")); }
        static object Get(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) ? v : null; }
        static string Str(Dictionary<string, object> d, string k) { var v = Get(d, k) as string; if (v == null) return ""; v = Regex.Replace(v, @"[\p{C}\s]+", " ").Trim(); return v.Length > 300 ? v.Substring(0, 300) : v; }
        static Dictionary<string, object> Parse(ZipArchiveEntry e)
        {
            if (e.Length > 8 << 20) throw new InvalidDataException();
            using (var r = new StreamReader(e.Open(), Encoding.UTF8)) return Store.Json.DeserializeObject(r.ReadToEnd()) as Dictionary<string, object> ?? new Dictionary<string, object>();
        }
        public static ModInfo FromManifest(string file, string json)   // a file that is on the headset only
        {
            var m = new ModInfo { File = file, Name = System.IO.Path.GetFileNameWithoutExtension(file) };
            try
            {
                var d = Store.Json.DeserializeObject(json) as Dictionary<string, object>; if (d == null) return m; m.Take(d); if (m.Id != "") m.Inside.Add(m.Id);
                var l = Get(d, "packs") as IList; m.Own = l != null && (Has(d, "items") || Has(d, "levels")); if (l != null) foreach (var p in l) { var o = p as Dictionary<string, object>; var q = ((o != null ? Str(o, "path") : p as string) ?? "").Trim('/'); if (q != "") m.Inside.Add(q.Substring(q.LastIndexOf('/') + 1)); }
            }
            catch { }
            return m;
        }

        static readonly Regex Program = new Regex(@"\.(dll|exe|so|apk|jar|dex|bat|cmd|ps1|vbs|js|sh|py|scr|msi|lnk)$", RegexOptions.IgnoreCase);
        /// <summary>A mod is data. Programs, files that climb out of the zip and zip bombs are turned down.</summary>
        public static string Unsafe(ZipArchive z)
        {
            long all = 0; if (z.Entries.Count > 60000) return "Too many files inside";
            foreach (var e in z.Entries)
            {
                var n = e.FullName.Replace('\\', '/');
                if (n.StartsWith("/") || n.Contains(":") || n.Split('/').Contains("..")) return "Has a file with an unsafe name";
                if (Program.IsMatch(n)) return "Has a program inside (" + n.Substring(n.LastIndexOf('/') + 1) + ")";
                all += e.Length; if (e.Length > 20 << 20 && e.CompressedLength > 0 && e.Length / e.CompressedLength > 200) return "Is packed in a way the game turns down";
            }
            return all > 6L << 30 ? "Too big when unpacked" : null;
        }
        public static string CheckFile(string path)
        {
            try { using (var z = ZipFile.OpenRead(path)) return z.GetEntry("manifest.json") == null ? "not a mod" : Unsafe(z); }
            catch { return "damaged"; }
        }
    }

    public static class Sum
    {
        class Known { public long size; public long time; public string sha = ""; }
        static Dictionary<string, Known> known; static readonly object gate = new object();
        static string FileName { get { return Path.Combine(Store.Dir, "checksums.json"); } }

        public static string Of(string path)
        {
            var fi = new FileInfo(path); var k = path.ToLowerInvariant();
            lock (gate)
            {
                if (known == null) { try { known = Store.Json.Deserialize<Dictionary<string, Known>>(File.ReadAllText(FileName)); } catch { } if (known == null) known = new Dictionary<string, Known>(); }
                Known v; if (known.TryGetValue(k, out v) && v.size == fi.Length && v.time == fi.LastWriteTimeUtc.Ticks) return v.sha;
            }
            long size = fi.Length, time = fi.LastWriteTimeUtc.Ticks; var s = Fresh(path); fi.Refresh();
            if (fi.Length == size && fi.LastWriteTimeUtc.Ticks == time) lock (gate) { known[k] = new Known { size = size, time = time, sha = s }; try { File.WriteAllText(FileName, Store.Json.Serialize(known)); } catch { } }
            return s;
        }
        public static string Fresh(string path)
        {
            using (var h = SHA256.Create()) using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20)) return Hex(h.ComputeHash(f));
        }
        public static string Text(string s) { using (var h = SHA256.Create()) return Hex(h.ComputeHash(Encoding.UTF8.GetBytes(s))); }
        public static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }
    }

    public static class Names
    {
        static readonly Regex Ok = new Regex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,120}\.mustard$", RegexOptions.CultureInvariant);   // the same rule as in the game
        public static bool Good(string n) { return n != null && Ok.IsMatch(n) && !n.Contains(".."); }
        public static string Make(string file)
        {
            var s = Path.GetFileNameWithoutExtension(file); s = Regex.Replace(s, @"[^A-Za-z0-9._-]+", "-"); s = Regex.Replace(s, @"\.{2,}", ".").Trim('-', '.', '_'); if (s == "") s = "mod-" + Sum.Text(file).Substring(0, 6); if (s.Length > 110) s = s.Substring(0, 110); return s + ".mustard";
        }
        /// <summary>File names for a whole pack; two different files never get the same one.</summary>
        public static List<KeyValuePair<string, string>> For(IEnumerable<string> paths)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var l = new List<KeyValuePair<string, string>>();
            foreach (var p in paths) { var n = Make(p); if (!used.Add(n)) { n = n.Substring(0, n.Length - 8) + "-" + Sum.Text(p.ToLowerInvariant()).Substring(0, 4) + ".mustard"; used.Add(n); } l.Add(new KeyValuePair<string, string>(n, p)); }
            return l;
        }
    }

    public class Link   // h3mods://…  = address + key + the host's certificate, so nobody else can answer
    {
        public string name = "", key = "", cert = "", pack = ""; public List<string> addrs = new List<string>();
        public const string Head = "h3mods://";
        public static string B64(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
        public static byte[] UnB64(string s) { s = s.Replace('-', '+').Replace('_', '/'); return Convert.FromBase64String(s + new string('=', (4 - s.Length % 4) % 4)); }
        public static byte[] Bytes(string hex) { return Enumerable.Range(0, hex.Length / 2).Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16)).ToArray(); }
        public static string NewKey() { var b = new byte[16]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return Sum.Hex(b); }
        public override string ToString()
        {
            using (var m = new MemoryStream()) using (var w = new BinaryWriter(m))
            {
                w.Write((byte)1); w.Write(Bytes(key)); w.Write(Bytes(cert)); w.Write(Bytes(pack)); var a = addrs.Take(8).ToList(); w.Write((byte)a.Count);
                foreach (var x in a) { var b = Encoding.UTF8.GetBytes(x); w.Write((byte)b.Length); w.Write(b); }
                var n = Encoding.UTF8.GetBytes(name); if (n.Length > 80) n = Encoding.UTF8.GetBytes(name.Substring(0, 20)); w.Write((byte)n.Length); w.Write(n); w.Flush(); return Head + B64(m.ToArray());
            }
        }
        public static Link Read(string text)
        {
            var t = Regex.Match(text ?? "", Regex.Escape(Head) + @"([A-Za-z0-9_-]{60,2000})"); if (!t.Success) return null;
            try
            {
                using (var r = new BinaryReader(new MemoryStream(UnB64(t.Groups[1].Value))))
                {
                    if (r.ReadByte() != 1) return null; var l = new Link { key = Sum.Hex(r.ReadBytes(16)), cert = Sum.Hex(r.ReadBytes(32)), pack = Sum.Hex(r.ReadBytes(6)) }; int n = r.ReadByte();
                    for (int i = 0; i < n; i++) { var a = Encoding.UTF8.GetString(r.ReadBytes(r.ReadByte())); if (Address(a) != null) l.addrs.Add(a); }
                    l.name = Clean(Encoding.UTF8.GetString(r.ReadBytes(r.ReadByte()))); return l.key.Length == 32 && l.cert.Length == 64 && l.addrs.Count > 0 ? l : null;
                }
            }
            catch { return null; }
        }
        public static string Clean(string s) { s = Regex.Replace(s ?? "", @"[\p{C}]+", " ").Trim(); return s.Length > 60 ? s.Substring(0, 60) : s; }
        public static KeyValuePair<string, int>? Address(string a)
        {
            var m = Regex.Match(a ?? "", @"^([A-Za-z0-9.-]{1,120}|\[[0-9a-fA-F:.%]{2,60}\]):(\d{1,5})$"); int p; if (!m.Success || !int.TryParse(m.Groups[2].Value, out p) || p < 1 || p > 65535) return null;
            return new KeyValuePair<string, int>(m.Groups[1].Value.Trim('[', ']'), p);
        }
    }

    public static class Say
    {
        public static string Mb(long b) { return b >= 1L << 30 ? (b / 1073741824.0).ToString("0.0") + " GB" : b >= 1 << 20 ? (b / 1048576.0).ToString("0") + " MB" : Math.Max(1, b / 1024) + " KB"; }
        public static string Few(List<string> l) { return string.Join(", ", l.Take(5)) + (l.Count > 5 ? " and " + (l.Count - 5) + " more" : ""); }
        public static string Mods(int n) { return n == 1 ? "1 mod" : n + " mods"; }
        public static string Things(int n) { return n == 1 ? "1 thing" : n + " things"; }
    }
}

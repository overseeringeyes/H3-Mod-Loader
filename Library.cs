// Library.cs: the folder "Library" next to the program. Every gun, part or sight is its own file in its own folder: Library\<collection>\<category>\<name>\<file>.mustard
// You tick single things; what goes on the headset is a few big files made out of them, so the mod folder there stays tidy. Fixing one gun = replacing one file.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace H3ModLoader
{
    public class LibItem
    {
        public string Id = "", Path = "", Collection = "", Category = "", Name = "", Picture; public ModInfo Info;
        public string Group { get { return Category == "" ? Collection : Collection + ": " + Category; } }
        public string Folder { get { return System.IO.Path.GetDirectoryName(Path); } }
        /// <summary>What this one gets from the other: "magazine", "rounds" or "magazine and rounds".</summary>
        public string Lacks(LibItem from)
        {
            var l = Info.Needs.Where(t => !Info.Gives.Contains(t) && from.Info.Gives.Contains(t)).ToList(); bool r = l.Any(t => t.StartsWith("rounds:")), m = l.Any(t => !t.StartsWith("rounds:")); return m && r ? "magazine and rounds" : r ? "rounds" : "magazine";
        }
    }
    /// <summary>One file for the headset. File is set when it is copied the way it is.</summary>
    public class Bundle { public string Slug = "", Title = "", File; public List<LibItem> Items = new List<LibItem>(); }

    public class Library
    {
        public const string Mine = "My mods", Pulled = "From my headset";   // these stay single files, exactly as they are
        public static long Limit = 148L << 20;                               // bigger files are slow for friends who join
        public readonly string Dir, Old; volatile List<LibItem> items = new List<LibItem>(); public List<string> Twice = new List<string>(); string sign = ""; readonly object gate = new object();
        public Library(string home) { Dir = Path.Combine(home, "Library"); Old = Path.Combine(home, "Old versions"); }
        public bool Exists { get { return Directory.Exists(Dir); } }
        public List<LibItem> Items { get { return items; } }
        public LibItem Get(string id) { return items.FirstOrDefault(i => string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase)); }

        /// <summary>Looks at the folder again. true when something in it changed.</summary>
        public bool Scan()
        {
            lock (gate)
            {
                if (!Exists) { bool had = items.Count > 0; items = new List<LibItem>(); sign = ""; return had; }
                var files = new DirectoryInfo(Dir).GetFiles("*.mustard", SearchOption.AllDirectories).OrderBy(f => f.FullName, StringComparer.OrdinalIgnoreCase).ToList();
                var now = string.Join("|", files.Select(f => f.FullName + f.Length + f.LastWriteTimeUtc.Ticks)); if (now == sign) return false;
                var l = new List<LibItem>(); var by = new Dictionary<string, LibItem>(StringComparer.OrdinalIgnoreCase); var twice = new List<string>();
                foreach (var f in files)
                {
                    var s = f.FullName.Substring(Dir.Length).Trim('\\').Split('\\'); var i = ModInfo.Of(f.FullName); var x = new LibItem { Path = f.FullName, Info = i, Id = i.Id != "" ? i.Id : "file:" + f.Name.ToLowerInvariant() };
                    x.Collection = s.Length > 1 ? s[0] : Mine; x.Category = s.Length > 3 ? s[1] : ""; x.Name = s.Length > 2 ? s[s.Length - 2] : i.Name; var pic = Path.Combine(x.Folder, "picture.png"); if (File.Exists(pic)) x.Picture = pic;
                    LibItem was; if (by.TryGetValue(x.Id, out was)) { twice.Add(x.Name + " (" + x.Group + ") and " + was.Name + " (" + was.Group + ")"); if (!Later(x, was)) continue; l.Remove(was); }
                    by[x.Id] = x; l.Add(x);
                }
                items = l.OrderBy(Rank).ThenBy(i => i.Collection, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Category, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList(); Twice = twice; sign = now; return true;
            }
        }
        /// <summary>Two files of the same mod: the higher version counts, then the newer file. A copy saved from the headset only counts when it is a higher version.</summary>
        static bool Later(LibItem x, LibItem was) { if (Web.Newer(x.Info.Version, was.Info.Version)) return true; if (Web.Newer(was.Info.Version, x.Info.Version)) return false; bool a = x.Collection == Pulled, b = was.Collection == Pulled; return a != b ? b : x.Info.Time > was.Info.Time; }
        /// <summary>Files with the same mod in them: only the newest of each stays in the list.</summary>
        public static List<string> Newest(List<string> files)
        {
            var best = new Dictionary<string, ModInfo>(StringComparer.OrdinalIgnoreCase); foreach (var f in files) { var i = ModInfo.Of(f); ModInfo w; if (i.Id == "") continue; if (!best.TryGetValue(i.Id, out w) || Web.Newer(i.Version, w.Version) || !Web.Newer(w.Version, i.Version) && i.Time > w.Time) best[i.Id] = i; }
            return files.Where(f => { var i = ModInfo.Of(f); return i.Id == "" || best[i.Id] == i || string.Equals(best[i.Id].Path, f, StringComparison.OrdinalIgnoreCase); }).ToList();
        }
        static int Rank(LibItem i) { return i.Collection == Pulled ? 2 : i.Collection == Mine ? 1 : 0; }

        // ---- magazines and rounds: a gun can need the magazine that is in another gun's file, or a pack with its ammunition
        public List<LibItem> Of(IEnumerable<string> ids) { var h = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase); return items.Where(i => h.Contains(i.Id)).ToList(); }
        /// <summary>Things whose magazine this one needs and that aren't chosen yet.</summary>
        public List<LibItem> Missing(LibItem i, ICollection<LibItem> chosen)
        {
            var l = new List<LibItem>(); foreach (var t in i.Info.Needs) { if (i.Info.Gives.Contains(t) || chosen.Any(c => c.Info.Gives.Contains(t))) continue; var p = items.FirstOrDefault(c => c.Info.Gives.Contains(t) && c.Info.Problem == ""); if (p != null && !l.Contains(p)) l.Add(p); } return l;
        }
        /// <summary>Chosen guns that have no magazine left when this one goes.</summary>
        public List<LibItem> Left(LibItem i, ICollection<LibItem> chosen) { return chosen.Where(c => c != i && c.Info.Needs.Any(t => i.Info.Gives.Contains(t) && !c.Info.Gives.Contains(t) && !chosen.Any(o => o != i && o.Info.Gives.Contains(t)))).ToList(); }

        // ---- the big files
        static bool Loose(LibItem i) { return i.Collection == Mine || i.Collection == Pulled || i.Info.Kind == "" || i.Info.Type != "items" || !Regex.IsMatch(i.Id, @"^[A-Za-z0-9][A-Za-z0-9._-]{0,150}$"); }
        /// <summary>Which big file every thing belongs to. It depends on the library only, not on what is chosen: so choosing one more gun changes one file, not all of them.</summary>
        public List<Bundle> Shape()
        {
            var l = new List<Bundle>();
            foreach (var c in items.Where(i => i.Info.Problem == "" && !Loose(i)).GroupBy(i => i.Collection))
            {
                var title = Regex.Replace(c.Key, @"\s+guns$", "", RegexOptions.IgnoreCase); if (c.Sum(i => i.Info.Size) <= Limit) { l.Add(Make(title, c)); continue; }
                foreach (var g in c.GroupBy(i => i.Category))
                {
                    var parts = new List<List<LibItem>> { new List<LibItem>() }; long n = 0; foreach (var i in g) { if (n + i.Info.Size > Limit && n > 0) { parts.Add(new List<LibItem>()); n = 0; } parts.Last().Add(i); n += i.Info.Size; }
                    for (int k = 0; k < parts.Count; k++) l.Add(Make((title + " " + g.Key).Trim() + (parts.Count > 1 ? " " + (k + 1) : ""), parts[k]));
                }
            }
            l.AddRange(items.Where(i => i.Info.Problem == "" && Loose(i)).Select(i => new Bundle { Title = i.Name, File = i.Path, Items = { i } })); return l;
        }
        static Bundle Make(string title, IEnumerable<LibItem> what) { return new Bundle { Title = title, Slug = Regex.Replace(title.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-'), Items = what.ToList() }; }
        public List<Bundle> Plan(IEnumerable<string> ids)
        {
            var h = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase); return Shape().Select(b => new Bundle { Slug = b.Slug, Title = b.Title, File = b.File, Items = b.Items.Where(i => h.Contains(i.Id)).ToList() }).Where(b => b.Items.Count > 0).ToList();
        }
        public static string FileFor(Bundle b, string dir) { return b.File ?? Path.Combine(dir, b.Slug + ".mustard"); }

        /// <summary>Makes the files that aren't there yet or are out of date, and takes away the ones that aren't needed any more.</summary>
        public void Build(List<Bundle> plan, string dir, Action<string, double> say = null)
        {
            Directory.CreateDirectory(dir); var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase); int n = 0;
            foreach (var b in plan)
            {
                if (say != null) say("Packing " + b.Title, n++ / (double)plan.Count); if (b.File != null) continue; string to = FileFor(b, dir), note = to + ".from"; keep.Add(to); keep.Add(note);
                var from = Sum.Text("2|" + b.Title + "|" + string.Join("|", b.Items.Select(i => i.Id + Section(i) + i.Path + i.Info.Size + i.Info.Time.Ticks))); if (File.Exists(to) && File.Exists(note) && File.ReadAllText(note) == from) continue;
                bool closed = b.Items.Any(i => i.Info.Private); var why = b.Items.Select(i => i.Info).FirstOrDefault(i => i.Private && i.Description != "");
                var man = Store.Json.Serialize(new Dictionary<string, object> { { "format", "mustard" }, { "formatVersion", 1 }, { "type", "pallet" }, { "id", b.Slug }, { "name", b.Title }, { "author", "me" }, { "version", Version(b) }, { "private", closed }, { "description", why != null ? why.Description : closed ? "Private: don't share." : "" }, { "packs", b.Items.Select(i => new Dictionary<string, object> { { "path", "packs/" + i.Id + "/" }, { "section", Section(i) } }).ToList() } });
                if (File.Exists(note)) File.Delete(note); string part = to + ".part"; try { ZipJoin.Write(part, man, b.Items.Select(i => new KeyValuePair<string, string>("packs/" + i.Id + "/", i.Path))); if (File.Exists(to)) File.Delete(to); File.Move(part, to); } finally { if (File.Exists(part)) File.Delete(part); } File.WriteAllText(note, from);
            }
            foreach (var f in Directory.GetFiles(dir).Where(f => !keep.Contains(f) && Regex.IsMatch(f, @"\.mustard(\.from|\.part)?$"))) File.Delete(f);
        }
        static string Section(LibItem i) { return i.Category != "" && Regex.IsMatch(i.Collection, @"\bparts$", RegexOptions.IgnoreCase) ? i.Category : i.Name; }   // small parts share a folder in the spawner, guns and sights have their own
        static string Version(Bundle b) { Version v = new Version(1, 0, 0), x; foreach (var i in b.Items) if (System.Version.TryParse(i.Info.Version, out x) && x > v) v = x; return v.ToString(); }

        // ---- fixed and new things
        public class Taken { public List<string> Updated = new List<string>(), Added = new List<string>(), Same = new List<string>(), Bad = new List<string>(); }
        /// <summary>A file with the id of something in the library takes its place, and the one before goes to "Old versions". Anything else is new.</summary>
        public Taken Take(IEnumerable<string> files, bool add)
        {
            var t = new Taken(); Scan();
            foreach (var f in files.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var i = ModInfo.Of(f); if (i.Problem != "") { t.Bad.Add(i.File + ": " + i.Problem); continue; } var was = i.Id != "" ? Get(i.Id) : null; if (was != null && string.Equals(was.Path, Path.GetFullPath(f), StringComparison.OrdinalIgnoreCase)) { t.Same.Add(was.Name); continue; }
                if (was != null) { if (was.Info.Size == i.Size && Sum.Fresh(was.Path) == Sum.Fresh(f)) { t.Same.Add(was.Name); continue; } Keep(was); Copy(f, was.Path); t.Updated.Add(was.Name); }
                else if (add) { var d = Path.Combine(Dir, Mine, Clean(i.Name)); if (Directory.Exists(d) && Directory.GetFiles(d, "*.mustard").Length > 0) d += " " + Sum.Text(i.Id + f).Substring(0, 4); Directory.CreateDirectory(d); Copy(f, Path.Combine(d, Names.Make(f))); t.Added.Add(i.Name); }
                Scan();
            }
            return t;
        }
        public static string Clean(string s) { s = Regex.Replace(s ?? "", "[<>:\"/\\\\|?*\\p{C}]+", "-").Trim(' ', '.'); return s == "" ? "Mod" : s.Length > 80 ? s.Substring(0, 80).Trim(' ', '.') : s; }
        string OldDir(LibItem i) { return Path.Combine(Old, Clean(i.Collection + " - " + i.Name)); }
        void Keep(LibItem i) { var d = Path.Combine(OldDir(i), DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss")); Directory.CreateDirectory(d); File.Copy(i.Path, Path.Combine(d, Path.GetFileName(i.Path)), true); }
        static void Copy(string from, string to) { var t = to + ".part"; File.Copy(from, t, true); File.SetLastWriteTimeUtc(t, DateTime.UtcNow); if (File.Exists(to)) File.Replace(t, to, null); else File.Move(t, to); }
        public string Last(LibItem i) { var d = OldDir(i); return !Directory.Exists(d) ? null : Directory.GetFiles(d, "*.mustard", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal).LastOrDefault(); }
        /// <summary>Puts the version from before back. The one it replaces is kept too, so doing it again undoes it.</summary>
        public bool Back(LibItem i) { var f = Last(i); if (f == null) return false; var t = f + ".take"; File.Move(f, t); Keep(i); Copy(t, i.Path); File.Delete(t); var d = Path.GetDirectoryName(f); if (Directory.GetFileSystemEntries(d).Length == 0) Directory.Delete(d); Scan(); return true; }
    }

    /// <summary>Puts whole zips into folders of a new zip. The packed bytes are copied as they are, so it is as quick as copying the files.</summary>
    public static class ZipJoin
    {
        class Entry { public byte[] name; public ushort flags, method, time, date; public uint crc, packed, size, at; }
        public static void Write(string to, string manifest, IEnumerable<KeyValuePair<string, string>> zips)
        {
            var all = new List<Entry>(); var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var buf = new byte[1 << 20];
            using (var o = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20)) using (var w = new BinaryWriter(o))
            {
                var m = Encoding.UTF8.GetBytes(manifest); var e = new Entry { name = Encoding.ASCII.GetBytes("manifest.json"), date = 0x21, crc = Crc(m), packed = (uint)m.Length, size = (uint)m.Length }; Head(w, e); w.Write(m); all.Add(e);
                foreach (var z in zips)
                    using (var f = new FileStream(z.Value, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16)) using (var r = new BinaryReader(f))
                        foreach (var x in Read(r, z.Value))
                        {
                            var n = Encoding.UTF8.GetString(x.name).Replace('\\', '/'); if (n.EndsWith("/")) continue; n = z.Key + n; if (!used.Add(n)) throw new InvalidDataException(Path.GetFileName(z.Value) + " has the same file in it twice.");
                            f.Position = x.at; if (r.ReadUInt32() != 0x04034b50) throw new InvalidDataException(Path.GetFileName(z.Value) + " is damaged."); f.Position = x.at + 26; int skip = r.ReadUInt16() + r.ReadUInt16(); f.Position = x.at + 30 + skip;
                            var b = Encoding.UTF8.GetBytes(n); x.name = b; x.flags = (ushort)(x.flags & 0x0006 | (b.Length != n.Length ? 0x0800 : 0)); if (o.Position + x.packed > 0xF0000000L) throw new InvalidDataException("This pack is too big for one file."); Head(w, x); w.Flush();
                            long left = x.packed; while (left > 0) { int k = f.Read(buf, 0, (int)Math.Min(buf.Length, left)); if (k <= 0) throw new InvalidDataException(Path.GetFileName(z.Value) + " is cut off."); o.Write(buf, 0, k); left -= k; } all.Add(x);
                        }
                if (all.Count > 65000) throw new InvalidDataException("Too many files for one pack."); w.Flush(); long at = o.Position;
                foreach (var x in all) { w.Write(0x02014b50u); w.Write((ushort)20); w.Write((ushort)20); Tail(w, x); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0); w.Write(0u); w.Write(x.at); w.Write(x.name); }
                w.Flush(); long end = o.Position; w.Write(0x06054b50u); w.Write(0u); w.Write((ushort)all.Count); w.Write((ushort)all.Count); w.Write((uint)(end - at)); w.Write((uint)at); w.Write((ushort)0);
            }
            using (var z = ZipFile.OpenRead(to)) if (z.Entries.Count != all.Count) throw new InvalidDataException("The packed file didn't turn out right.");
        }
        static void Head(BinaryWriter w, Entry x) { w.Flush(); x.at = (uint)w.BaseStream.Position; w.Write(0x04034b50u); w.Write((ushort)20); Tail(w, x); w.Write(x.name); }
        static void Tail(BinaryWriter w, Entry x) { w.Write(x.flags); w.Write(x.method); w.Write(x.time); w.Write(x.date); w.Write(x.crc); w.Write(x.packed); w.Write(x.size); w.Write((ushort)x.name.Length); w.Write((ushort)0); }
        static List<Entry> Read(BinaryReader r, string file)
        {
            var s = r.BaseStream; int n = (int)Math.Min(s.Length, 65557); s.Position = s.Length - n; var b = r.ReadBytes(n); int p = n - 22; while (p >= 0 && !(b[p] == 0x50 && b[p + 1] == 0x4b && b[p + 2] == 5 && b[p + 3] == 6)) p--;
            if (p < 0) throw new InvalidDataException(Path.GetFileName(file) + " is damaged."); int count = BitConverter.ToUInt16(b, p + 10); uint at = BitConverter.ToUInt32(b, p + 16); if (count == 0xFFFF || at == 0xFFFFFFFF) throw new InvalidDataException(Path.GetFileName(file) + " is too big to pack with others.");
            s.Position = at; var l = new List<Entry>();
            for (int i = 0; i < count; i++)
            {
                if (r.ReadUInt32() != 0x02014b50) throw new InvalidDataException(Path.GetFileName(file) + " is damaged."); r.ReadUInt32(); var x = new Entry { flags = r.ReadUInt16(), method = r.ReadUInt16(), time = r.ReadUInt16(), date = r.ReadUInt16(), crc = r.ReadUInt32(), packed = r.ReadUInt32(), size = r.ReadUInt32() };
                int a = r.ReadUInt16(), c = r.ReadUInt16(), d = r.ReadUInt16(); r.ReadUInt64(); x.at = r.ReadUInt32(); x.name = r.ReadBytes(a); s.Position += c + d; if ((x.flags & 1) != 0) throw new InvalidDataException(Path.GetFileName(file) + " has a password."); if (x.packed == 0xFFFFFFFF || x.at == 0xFFFFFFFF) throw new InvalidDataException(Path.GetFileName(file) + " is too big to pack with others."); l.Add(x);
            }
            return l;
        }
        static uint Crc(byte[] d) { uint c = 0xFFFFFFFF; foreach (var b in d) { c ^= b; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? c >> 1 ^ 0xEDB88320u : c >> 1; } return ~c; }
    }
}

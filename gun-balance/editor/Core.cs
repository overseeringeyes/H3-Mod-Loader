// Core.cs: the items in the .mustard files, what they cost now, and balance.json
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace GunBalanceEditor
{
    public class Values
    {
        public int? Meat, Mustard, Metal, Money; public double? Recoil, Accuracy; public string Rarity = "normal"; public int Level;
        public Values Copy() { return (Values)MemberwiseClone(); }
    }

    public partial class Item : INotifyPropertyChanged
    {
        public string Key = "", Id = "", File = "", Base = "", Picture; public int Rank; public Values Now = new Values(), Was = new Values();
        public string Name { get; set; } public string Kind { get; set; } public string Group { get; set; } public string Pack { get; set; }
        public bool IsGun { get { return Kind == "Gun"; } } public bool HasMaterials { get { return Was.Metal.HasValue; } } public bool HasMoney { get { return Was.Money.HasValue; } } public bool HasAccuracy { get { return IsGun; } }

        public string Meat { get { return S(Now.Meat); } set { if (HasMaterials) Now.Meat = I(value, Was.Meat, 1000000); Tell(); } }
        public string Mustard { get { return S(Now.Mustard); } set { if (HasMaterials) Now.Mustard = I(value, Was.Mustard, 1000000); Tell(); } }
        public string Metal { get { return S(Now.Metal); } set { if (HasMaterials) Now.Metal = I(value, Was.Metal, 1000000); Tell(); } }
        public string Money { get { return S(Now.Money); } set { if (HasMoney) Now.Money = I(value, Was.Money, 1000000); Tell(); } }
        public string Recoil { get { return D(Now.Recoil); } set { if (IsGun) Now.Recoil = N(value, Was.Recoil, 10); Tell(); } }
        public string Accuracy { get { return D(Now.Accuracy); } set { if (IsGun) Now.Accuracy = N(value, Was.Accuracy, 100); Tell(); } }
        public string Rarity { get { return Now.Rarity; } set { Now.Rarity = string.IsNullOrEmpty(value) ? "normal" : value; Tell(); } }
        public string Level { get { return Now.Level.ToString(); } set { Now.Level = I(value, 0, 1000) ?? 0; Tell(); } }

        public bool CMeat { get { return Now.Meat != Was.Meat; } } public bool CMustard { get { return Now.Mustard != Was.Mustard; } } public bool CMetal { get { return Now.Metal != Was.Metal; } } public bool CMoney { get { return Now.Money != Was.Money; } }
        public bool CRecoil { get { return Now.Recoil != Was.Recoil; } } public bool CAccuracy { get { return Now.Accuracy != Was.Accuracy; } } public bool CRarity { get { return Now.Rarity != Was.Rarity; } } public bool CLevel { get { return Now.Level != Was.Level; } }
        public bool Changed { get { return CMeat || CMustard || CMetal || CMoney || CRecoil || CAccuracy || CRarity || CLevel; } }

        public event PropertyChangedEventHandler PropertyChanged; public static Action Touched;
        public void Tell() { var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs("")); if (Touched != null) Touched(); }
        static string S(int? v) { return v.HasValue ? v.Value.ToString(CultureInfo.InvariantCulture) : ""; } static string D(double? v) { return v.HasValue ? v.Value.ToString("0.##", CultureInfo.InvariantCulture) : ""; }
        // empty = back to what it was; anything that is not a number is refused
        static int? I(string s, int? was, int max) { var n = N(s, was, max); return n.HasValue ? (int?)(int)Math.Round(n.Value) : null; }
        static double? N(string s, double? was, double max) { s = (s ?? "").Trim().Replace(',', '.'); if (s == "") return was; double n; if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out n) || double.IsNaN(n) || n < 0 || n > max) throw new ArgumentException("A number from 0 to " + max); return Math.Round(n, 2); }

        /// <summary>What a column is sorted by; null (nothing known) always comes last.</summary>
        public IComparable By(string k)
        {
            switch (k)
            {
                case "Money": return Now.Money; case "Meat": return Now.Meat; case "Mustard": return Now.Mustard; case "Metal": return Now.Metal; case "Recoil": return Now.Recoil; case "Accuracy": return Now.Accuracy; case "Level": return Now.Level;
                case "Rarity": return Array.IndexOf(Book.Rarities, Now.Rarity); case "Changed": return Changed ? 0 : 1; case "Name": return new Natural(Name); default: return new Natural(Pack);
            }
        }
        /// <summary>Numbers the items in the order they should have. The numbers stay until the next time, so a row doesn't jump away while you type in it.</summary>
        public static void Sort(IEnumerable<Item> all, string by, bool down)
        {
            var l = all.Select(x => new { x, k = x.By(by), n = new Natural(x.Name) }).ToList(); var some = l.Where(x => x.k != null); int r = 0;
            foreach (var x in (down ? some.OrderByDescending(x => x.k) : some.OrderBy(x => x.k)).ThenBy(x => x.n).Concat(l.Where(x => x.k == null).OrderBy(x => x.n)).ToList()) x.x.Rank = r++;
        }

        /// <summary>All of its cost goes up or down together.</summary>
        public void Scale(double by) { Now.Meat = R(Now.Meat, by); Now.Mustard = R(Now.Mustard, by); Now.Metal = R(Now.Metal, by); Now.Money = R(Now.Money, by); Tell(); }
        static int? R(int? v, double by) { if (!v.HasValue || v == 0) return v; var x = v.Value * by; var step = x >= 200 ? 10 : 5; return Math.Max(step, (int)Math.Round(x / step) * step); }
        public void Suggest(int money) { if (!HasMoney || Was.Money.Value <= 0) return; double by = money / (double)Was.Money.Value; Now.Meat = R(Was.Meat, by); Now.Mustard = R(Was.Mustard, by); Now.Metal = R(Was.Metal, by); Now.Money = money; if (IsGun) Now.Rarity = money < 1000 ? "common" : money < 2000 ? "uncommon" : money < 3000 ? "rare" : money < 4500 ? "epic" : "veryRare"; Tell(); }
        public void Reset() { Now = Was.Copy(); Tell(); }
    }

    /// <summary>Text in the order people expect: 8 inch before 12 inch.</summary>
    public class Natural : IComparable
    {
        readonly string s; public Natural(string t) { s = t ?? ""; }
        [System.Runtime.InteropServices.DllImport("shlwapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int StrCmpLogicalW(string a, string b);
        public int CompareTo(object o) { return StrCmpLogicalW(s, ((Natural)o).s); }
    }

    /// <summary>The chance that a new gun comes with attachments, in percent.</summary>
    public class Chance { public double One = 30, Two = 15; public bool Loot = true, Spawner = true; }

    public static class Book
    {
        public static readonly string[] Rarities = { "normal", "common", "uncommon", "rare", "epic", "veryRare", "never" };
        static JavaScriptSerializer Js { get { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 }; } }
        public static Dictionary<string, object> Obj(string s) { return Js.DeserializeObject(s.TrimStart('\uFEFF')) as Dictionary<string, object> ?? new Dictionary<string, object>(); }
        public static string Res(string n) { using (var r = new StreamReader(typeof(Book).Assembly.GetManifestResourceStream(n))) return r.ReadToEnd(); }
        static object G(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) ? v : null; } static string T(Dictionary<string, object> d, string k) { return G(d, k) as string ?? ""; }
        static int? Int(object o) { return o == null ? (int?)null : Convert.ToInt32(o, CultureInfo.InvariantCulture); } static double? Num(object o) { return o == null || o is string ? (double?)null : Math.Round(Convert.ToDouble(o, CultureInfo.InvariantCulture), 2); }
        static readonly Dictionary<string, object> game = Obj(Res("game-prices.json"));
        /// <summary>Prices for the button "Suggested prices": suggested-prices.json next to the program, { "item id": money }.</summary>
        public static Dictionary<string, object> Suggested = new Dictionary<string, object>();

        public static void LoadSuggested(string file) { Suggested = new Dictionary<string, object>(); if (File.Exists(file)) try { foreach (var x in Obj(File.ReadAllText(file))) if (x.Value is int && (int)x.Value > 0) Suggested[x.Key] = x.Value; } catch { } }

        /// <summary>The way H3VR2Lib writes pack and item ids (MustardPacks.Clean).</summary>
        public static string Clean(string s) { return new string((s ?? "").Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_').ToArray()); }

        /// <summary>The picture of an item: "picture (id).png" or "(id).png" next to its .mustard, or picture.png when the folder has just that one mod.</summary>
        static string Picture(string path, string id, bool magazine)
        {
            var d = Path.GetDirectoryName(Path.GetFullPath(path)); var f = new[] { "picture " + id + ".png", id + ".png" }.Select(x => Path.Combine(d, x)).FirstOrDefault(File.Exists); if (f != null || magazine) return f;
            f = Path.Combine(d, "picture.png"); return File.Exists(f) && Directory.GetFiles(d, "*.mustard").Length == 1 ? f : null;
        }

        public static List<Item> Read(string path)
        {
            var l = new List<Item>();
            using (var z = ZipFile.OpenRead(path))
            {
                var e = z.Entries.ToDictionary(x => x.FullName.Replace('\\', '/'), StringComparer.OrdinalIgnoreCase);
                Func<string, Dictionary<string, object>> json = n => { ZipArchiveEntry x; if (!e.TryGetValue(n, out x) || x.Length > 64 << 20) return null; using (var r = new StreamReader(x.Open(), Encoding.UTF8)) return Obj(r.ReadToEnd()); };
                var top = json("manifest.json"); if (top == null) return l;
                var packs = G(top, "packs") as object[];
                if (packs == null) Pack(l, path, T(top, "name"), T(top, "name"), "", top, json);
                else foreach (Dictionary<string, object> p in packs) { var at = T(p, "path"); var m = json(at + "manifest.json"); if (m != null) Pack(l, path, T(top, "name"), T(p, "section"), at, m, json); }
            }
            foreach (var i in l) i.Picture = Picture(path, i.Id, i.Kind == "Magazine" || l.Count(x => x.Kind != "Magazine") > 1); return l;
        }

        static void Pack(List<Item> l, string path, string pack, string section, string at, Dictionary<string, object> m, Func<string, Dictionary<string, object>> json)
        {
            var files = G(m, "items") as object[]; if (files == null) return;
            foreach (var f in files.OfType<string>())
            {
                var j = json(at + f); if (j == null) continue; var id = Clean(T(j, "id")); var kind = T(j, "kind").ToLowerInvariant(); if (id == "") continue;
                var it = new Item { Id = id, Key = Clean(T(m, "id")) + "/" + id, File = path, Base = T(j, "base"), Name = T(j, "name") == "" ? id : T(j, "name"), Pack = pack, Group = section, Kind = kind == "gun" || kind == "" ? "Gun" : kind == "magazine" ? "Magazine" : kind == "attachment" ? "Part or sight" : "Other" };
                object b; var g = game.TryGetValue(it.Base.ToLowerInvariant(), out b) ? b as Dictionary<string, object> : null; var st = G(j, "settings") as Dictionary<string, object>; var w = it.Was;
                w.Meat = Int(G(g, "meat")); w.Mustard = Int(G(g, "mustard")); w.Metal = Int(G(g, "metal")); w.Money = Int(G(g, "money"));
                if (it.IsGun) { w.Recoil = Num(G(st, "recoil")) ?? 1; w.Accuracy = Num(G(st, "inaccuracy")) ?? Num(G(g, "accuracy")); }
                var lo = G(j, "loot"); var ld = lo as Dictionary<string, object>; var ra = Rarities.FirstOrDefault(x => string.Equals(x, lo as string ?? T(ld, "rarity"), StringComparison.OrdinalIgnoreCase)); if (ra != null) w.Rarity = ra; w.Level = Int(G(ld, "fromLevel")) ?? 0;
                it.Now = w.Copy(); l.Add(it);
            }
        }

        public static Chance LoadChance(string file)
        {
            var c = new Chance(); if (!File.Exists(file)) return c; var a = G(Obj(File.ReadAllText(file)), "attachments") as Dictionary<string, object>; if (a == null) return c;
            c.One = Math.Min(100, Math.Max(0, Num(G(a, "one")) ?? 0)); c.Two = Math.Min(100 - c.One, Math.Max(0, Num(G(a, "two")) ?? 0)); c.Loot = !false.Equals(G(a, "loot")); c.Spawner = !false.Equals(G(a, "spawner")); return c;
        }

        /// <summary>Puts the numbers of a balance.json into the items. Rows for mods that aren't open are given back, so saving keeps them.</summary>
        public static Dictionary<string, object> Load(string file, IEnumerable<Item> items)
        {
            var rest = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase); if (!File.Exists(file)) return rest; var rows = G(Obj(File.ReadAllText(file)), "items") as Dictionary<string, object>; if (rows == null) return rest;
            var by = items.GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.ToList(), StringComparer.OrdinalIgnoreCase);
            foreach (var r in rows)
            {
                var v = r.Value as Dictionary<string, object>; List<Item> l; if (v == null) continue; if (!by.TryGetValue(r.Key, out l)) { rest[r.Key] = v; continue; }
                foreach (var i in l) { var n = i.Now; n.Meat = Int(G(v, "meat")) ?? n.Meat; n.Mustard = Int(G(v, "mustard")) ?? n.Mustard; n.Metal = Int(G(v, "metal")) ?? n.Metal; n.Money = Int(G(v, "money")) ?? n.Money; n.Recoil = Num(G(v, "recoil")) ?? n.Recoil; n.Accuracy = Num(G(v, "accuracy")) ?? n.Accuracy; if (T(v, "rarity") != "") n.Rarity = T(v, "rarity"); n.Level = Int(G(v, "fromLevel")) ?? n.Level; }
            }
            return rest;
        }

        public static int Save(string file, IEnumerable<Item> items, Dictionary<string, object> rest, Chance x)
        {
            var c = CultureInfo.InvariantCulture; var rows = new List<string>(); int n = 0; var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var i in items.Where(x => x.Changed).OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                if (!done.Add(i.Key)) continue; n++; var p = new List<string> { "\"name\": " + Js.Serialize(i.Name) }; var w = i.Now;
                if (i.CMeat) p.Add("\"meat\": " + w.Meat); if (i.CMustard) p.Add("\"mustard\": " + w.Mustard); if (i.CMetal) p.Add("\"metal\": " + w.Metal); if (i.CMoney) p.Add("\"money\": " + w.Money);
                if (i.CRecoil) p.Add("\"recoil\": " + w.Recoil.Value.ToString("0.##", c)); if (i.CAccuracy) p.Add("\"accuracy\": " + w.Accuracy.Value.ToString("0.##", c));
                // "normal" means: let the mod decide. It isn't a rarity the game knows, so it is only ever left out.
                if (i.CRarity && w.Rarity != "normal") p.Add("\"rarity\": \"" + w.Rarity + "\""); if (i.CLevel) p.Add("\"fromLevel\": " + w.Level);
                rows.Add("    " + Js.Serialize(i.Key) + ": { " + string.Join(", ", p) + " }");
            }
            foreach (var r in rest) if (!done.Contains(r.Key)) rows.Add("    " + Js.Serialize(r.Key) + ": " + Js.Serialize(r.Value));
            var t = file + ".tmp"; File.WriteAllText(t, "{\r\n  \"attachments\": { \"one\": " + x.One.ToString("0.##", c) + ", \"two\": " + x.Two.ToString("0.##", c) + ", \"loot\": " + (x.Loot ? "true" : "false") + ", \"spawner\": " + (x.Spawner ? "true" : "false") + " },\r\n  \"items\": {\r\n" + string.Join(",\r\n", rows) + "\r\n  }\r\n}\r\n", new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(t, file, file + ".bak"); else File.Move(t, file); return n;
        }
    }

    public static class Quest
    {
        const string Files = "/sdcard/Android/data/com.rustltd.h3vr2/files", Plugins = Files + "/BepInEx/plugins", Loader = Files + "/H3Loader";
        public static string Adb()
        {
            var app = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData); var loc = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            return new[] { Path.Combine(app, @"SideQuest\platform-tools\adb.exe"), Path.Combine(loc, @"Programs\SideQuest\resources\app.asar.unpacked\build\platform-tools\adb.exe"), Path.Combine(pf, @"Meta Quest Developer Hub\resources\bin\adb.exe"), Path.Combine(loc, @"Android\Sdk\platform-tools\adb.exe") }.FirstOrDefault(File.Exists);
        }
        public static Func<string, string> Runner;   // the tests put their own here
        static string Run(string args)
        {
            if (Runner != null) return Runner(args); var a = Adb(); if (a == null) throw new Exception("Can't find adb. It comes with SideQuest: install SideQuest and try again.");
            var i = new ProcessStartInfo(a, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
            using (var p = new Process { StartInfo = i }) { var o = new StringBuilder(); p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (o) o.AppendLine(e.Data); }; p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (o) o.AppendLine(e.Data); }; p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine(); if (!p.WaitForExit(60000)) { try { p.Kill(); } catch { } throw new Exception("The headset doesn't answer. Unplug it, plug it in again and retry."); } p.WaitForExit(); lock (o) return o.ToString(); }
        }
        static string Sha(string f) { using (var h = System.Security.Cryptography.SHA256.Create()) return string.Concat(h.ComputeHash(File.ReadAllBytes(f)).Select(b => b.ToString("x2"))); }

        public static string Put(string dll, string json)
        {
            if (!File.Exists(dll)) throw new Exception("GunBalance.dll is missing: it should be next to this program.");
            var d = Run("devices").Split('\n').Select(x => Regex.Match(x.Trim(), @"^(\S+)\s+(device|unauthorized|offline)\b")).Where(m => m.Success).ToList();
            if (d.Count == 0) throw new Exception("No headset found. Plug it in with the cable and put it on."); var ok = d.Where(m => m.Groups[2].Value == "device").Select(m => m.Groups[1].Value).ToList();
            if (ok.Count == 0) throw new Exception("Put the headset on and allow USB debugging, then try again."); if (ok.Count > 1) throw new Exception("More than one headset or phone is plugged in. Leave only the headset you want.");
            var s = "-s " + ok[0] + " "; if (Run(s + "shell \"[ -d " + Plugins + " ] && [ -d " + Loader + " ] && echo yes\"").Trim() != "yes") throw new Exception("H3VR2 with the mod loader isn't on this headset.");
            if (Regex.IsMatch(Run(s + "shell pidof com.rustltd.h3vr2").Trim(), @"^\d+")) throw new Exception("H3VR2 is running. Close it on the headset first, then try again.");
            foreach (var f in new[] { new[] { json, Loader + "/balance.json" }, new[] { dll, Plugins + "/GunBalance.dll" } })
            {
                var part = f[1] + ".part"; Run(s + "push \"" + f[0] + "\" " + part);
                if (!Run(s + "shell sha256sum " + part).Trim().StartsWith(Sha(f[0]))) { Run(s + "shell rm -f " + part); throw new Exception(Path.GetFileName(f[1]) + " didn't arrive whole. Try again, or use another cable."); }
                Run(s + "shell mv -f " + part + " " + f[1]);
            }
            return "Done. Start H3VR2 and your numbers are in.";
        }
        public static string TakeOff()
        {
            var x = Run("shell \"rm -f " + Plugins + "/GunBalance.dll && echo gone\""); if (!x.Contains("gone")) throw new Exception(x.Trim() == "" ? "No headset found." : x.Trim()); return "The mod is off the headset. Every gun has its old numbers again after a restart of the game.";
        }
    }
}

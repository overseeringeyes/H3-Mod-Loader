// Engine.cs: packs, sharing and the headset put together. The window only shows what this knows.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace H3ModLoader
{
    public class Check { public bool? ok; public string title = "", text = "", act = "", button = ""; public object item; }   // ok: null = just so you know

    public class Engine : IDisposable
    {
        public Library Lib; public string Home;
        public Config C; public Host Host; public Headset H = new Headset(); public Device Plugged; public string HeadsetNote = "Looking for a headset", NetNote = "";
        public List<Visitor> Visitors = new List<Visitor>(); public Dictionary<string, string> FriendNote = new Dictionary<string, string>();
        public event Action Changed; public event Action<string, double> Progress;    // progress < 0: finished
        readonly Dictionary<string, PackList> lists = new Dictionary<string, PackList>(); readonly Dictionary<string, Dictionary<string, string>> paths = new Dictionary<string, Dictionary<string, string>>(); readonly Dictionary<string, string> sign = new Dictionary<string, string>(); readonly object gate = new object();
        readonly SemaphoreSlim cable = new SemaphoreSlim(1), line = new SemaphoreSlim(1), books = new SemaphoreSlim(1); public CancellationTokenSource Stop = new CancellationTokenSource(); bool routerOpen;

        public Engine(string dir, string home = null)
        {
            Home = home ?? AppDomain.CurrentDomain.BaseDirectory; Lib = new Library(Home);
            Store.Open(dir); C = Store.Load(); if (C.packs.Count == 0) C.packs.Add(new OwnPack { id = Id(), name = "My mods" }); H.Adb = Headset.FindAdb(C.adb); Host = new Host(dir) { Internet = C.internet, List = k => { lock (gate) { PackList l; return lists.TryGetValue(k, out l) ? l : null; } }, FileOf = (k, s) => { lock (gate) { Dictionary<string, string> d; string f; return paths.TryGetValue(k, out d) && d.TryGetValue(s, out f) ? f : null; } } };
            Host.Seen += v => { lock (Visitors) { Visitors.RemoveAll(x => x.where == v.where && x.name == v.name && x.pack == v.pack); Visitors.Insert(0, v); if (Visitors.Count > 12) Visitors.RemoveAt(12); } Tell(); };
        }
        public static string Id() { return Guid.NewGuid().ToString("N").Substring(0, 12); }
        public void Tell() { var e = Changed; if (e != null) e(); }
        void Say(string s, double p) { var e = Progress; if (e != null) e(s, p); }
        public void Save() { Store.Save(C); }

        // ---- what goes on the headset
        public static IEnumerable<ModInfo> Live(OwnPack p) { return p.mods.Where(m => m.on).Select(m => ModInfo.Of(m.path)).Where(i => i.Problem == ""); }
        public List<ModInfo> All(OwnPack p) { return Live(p).Concat(Lib.Of(p.picks).Select(i => i.Info).Where(i => i.Problem == "")).ToList(); }   // every mod by itself, the way friends get them
        public string Count(OwnPack p) { int n = Lib.Of(p.picks).Count(i => i.Info.Problem == ""), m = Live(p).Count(); return n + m == 0 ? "empty" : n == 0 ? H3ModLoader.Say.Mods(m) : n + " from the library" + (m > 0 ? ", " + H3ModLoader.Say.Mods(m) : ""); }
        static string Built(OwnPack p) { return Path.Combine(Store.Dir, "Built", p.id); }
        List<Wanted> Own(OwnPack p, bool sums)
        {
            var plan = Lib.Plan(p.picks); var dir = Built(p); if (sums && (plan.Count > 0 || Directory.Exists(dir))) Lib.Build(plan, dir, Say); var by = plan.ToDictionary(b => Library.FileFor(b, dir), StringComparer.OrdinalIgnoreCase); var l = new List<Wanted>();
            foreach (var n in Names.For(by.Keys.Concat(Live(p).Select(i => i.Path)).Distinct(StringComparer.OrdinalIgnoreCase)))
            {
                Bundle b; if (by.TryGetValue(n.Value, out b)) { if (sums) Say("Checking " + b.Title, 0); var w = new Wanted { name = n.Key, path = n.Value, title = b.Title, size = b.File != null || sums ? new FileInfo(n.Value).Length : 0, sha = sums ? Sum.Of(n.Value) : "" }; foreach (var i in b.Items) w.inside.UnionWith(i.Info.Inside); l.Add(w); }
                else { var i = ModInfo.Of(n.Value); l.Add(new Wanted { name = n.Key, path = i.Path, size = i.Size, title = i.Name, inside = i.Inside, sha = sums ? Sum.Of(i.Path) : "" }); }
            }
            return l;
        }
        public void Forget(OwnPack p) { var d = Built(p); if (System.Text.RegularExpressions.Regex.IsMatch(p.id, "^[0-9a-f]{12}$") && Directory.Exists(d)) Directory.Delete(d, true); }   // only the files this program packed itself
        public string Quick(string id)   // changes when the pack changes
        {
            var o = C.packs.FirstOrDefault(p => p.id == id); if (o != null) return Sum.Text(string.Join("|", All(o).Select(i => i.Path + i.Size + i.Time.Ticks))); var f = C.friends.FirstOrDefault(p => p.id == id); return f != null ? Sum.Text(string.Join("|", f.files.Select(x => x.name + x.sha))) : "";
        }
        public List<Wanted> Wants(string id, bool sums = true)   // sums: reads every file whole, only needed for copying
        {
            var l = new List<Wanted>(); var o = C.packs.FirstOrDefault(p => p.id == id);
            if (o != null) l.AddRange(Own(o, sums));
            var f = C.friends.FirstOrDefault(p => p.id == id);
            if (f != null) foreach (var x in f.files) { var p = Path.Combine(Store.FriendDir(f), x.name); if (!File.Exists(p)) continue; var i = ModInfo.Of(p); l.Add(new Wanted { name = x.name, path = p, size = x.size, sha = x.sha, title = x.title != "" ? x.title : x.name, inside = i.Inside }); }
            return l;
        }
        List<string> Mine(string serial) { List<string> l; if (!C.managed.TryGetValue(serial, out l) || l == null) C.managed[serial] = l = new List<string>(); return l; }

        public async Task<string> Put(string id)
        {
            var d = Plugged; if (d == null) throw new HeadsetError(HeadsetNote); await cable.WaitAsync();
            try
            {
                Say("Reading the pack", 0); var q = Quick(id); var w = await Task.Run(() => Wants(id)); var r = await H.Put(d.serial, w, Mine(d.serial), Say, Stop.Token); C.active = id; C.put[d.serial] = id + q; if (r.game != "") C.gameVersion = r.game; Save();
                var t = r.copied + r.back + r.off == 0 ? "Everything was already on the headset." : "Done: " + string.Join(", ", new[] { r.copied > 0 ? H3ModLoader.Say.Mods(r.copied) + " copied (" + H3ModLoader.Say.Mb(r.bytes) + ")" : null, r.back > 0 ? r.back + " switched back on" : null, r.off > 0 ? r.off + " moved aside" : null }.Where(x => x != null)) + ".";
                if (r.copied + r.back + r.off > 0) t += r.playing ? " Restart the game to use them." : " They load the next time the game starts.";
                t += Swapped(r.replaced); var part = r.others.Where(o => o.clash != "").Select(o => o.title).ToList(); if (part.Count > 0) t += " " + H3ModLoader.Say.Few(part) + (part.Count == 1 ? " has some of the same things, but also others, so it stayed on." : " have some of the same things, but also others, so they stayed on."); else if (r.replaced.Count == 0 && r.others.Count > 0) t += " " + H3ModLoader.Say.Mods(r.others.Count) + " from elsewhere stayed on; see Installed Mods.";
                var f = C.friends.FirstOrDefault(p => p.id == id); if (f != null && f.game != "" && r.game != "" && f.game != r.game) t += " Your game is version " + r.game + " and the host has " + f.game + ". Update so you both have the same.";
                return t;
            }
            finally { Say("", -1); cable.Release(); Tell(); }
        }
        public bool Waiting { get { string s; return Plugged != null && C.active != "" && (C.packs.Any(p => p.id == C.active) || C.friends.Any(p => p.id == C.active)) && !(C.put.TryGetValue(Plugged.serial, out s) && s == C.active + Quick(C.active)); } }
        public async Task<List<OnHeadset>> Look()
        {
            var d = Plugged; if (d == null) throw new HeadsetError(HeadsetNote); await cable.WaitAsync();
            try { var no = await H.Ready(d.serial); if (no != null) throw new HeadsetError(no); var w = await Task.Run(() => Wants(C.active, false)); var l = await H.List(d.serial, Mine(d.serial), w, false); l.AddRange(await H.Plugins(d.serial)); return l; } finally { cable.Release(); }
        }
        public async Task Flip(string name, bool on) { var d = Plugged; if (d == null) throw new HeadsetError(HeadsetNote); await cable.WaitAsync(); try { await H.Switch(d.serial, name, on); } finally { cable.Release(); } }

        /// <summary>Is everything in this mod also on this PC: in the library, in a pack or from a friend?</summary>
        public bool Kept(OnHeadset o)
        {
            if (o.inPack) return true; if (o.info == null) return false; var files = C.packs.SelectMany(p => p.mods).Select(m => m.path).Concat(C.friends.SelectMany(f => f.files.Select(x => Path.Combine(Store.FriendDir(f), x.name))));
            return o.info.Within(new HashSet<string>(Lib.Items.Select(i => i.Info).Concat(files.Select(ModInfo.Of)).Where(i => i.Problem == "").SelectMany(i => i.Inside), StringComparer.OrdinalIgnoreCase));
        }
        /// <summary>How many guns, parts and mods are in this one file.</summary>
        public int Things(OnHeadset o)
        {
            var w = o.inPack ? Wants(C.active, false).FirstOrDefault(x => x.name == o.name) : null; if (w != null) return w.inside.Count; if (o.info == null) return 1; int n = o.info.Inside.Count; return o.info.Own || n < 2 ? n : n - 1;
        }
        public async Task Uninstall(string serial, OnHeadset o)
        {
            var d = Plugged; if (d == null) throw new HeadsetError(HeadsetNote); if (d.serial != serial) throw new HeadsetError("This is another headset now. Nothing was deleted."); await cable.WaitAsync();
            try { if (await H.Delete(serial, o) && Mine(serial).RemoveAll(n => n == o.name) > 0) Save(); } finally { cable.Release(); }
        }

        public async Task Watch()   // is a headset plugged in?
        {
            string note; Device got = null;
            if (H.Adb == null) H.Adb = Headset.FindAdb(C.adb);
            if (H.Adb == null) note = "Needs adb to reach the headset";
            else try
            {
                var l = await H.Devices(); got = l.FirstOrDefault(x => x.state == "device" && x.model.StartsWith("Quest", StringComparison.OrdinalIgnoreCase)) ?? l.FirstOrDefault(x => x.state == "device");
                note = got != null ? (got.model != "" ? got.model : "Headset") + " is plugged in" : l.Any(x => x.state == "unauthorized") ? "Put the headset on and allow USB debugging" : l.Count > 0 ? "The headset is starting up" : "No headset plugged in";
            }
            catch (Exception) { note = "The headset can't be reached"; }
            bool same = note == HeadsetNote && (got == null) == (Plugged == null) && (got == null || got.serial == Plugged.serial); HeadsetNote = note; Plugged = got; if (!same) Tell();
        }

        // ---- FootlongMods and the packs from GitHub
        public ModSet Set; public List<StalkerPack> Packs = new List<StalkerPack>(); public string Anvil = "", GitNote = "", SetNew = ""; DateTime asked = DateTime.MinValue; readonly SemaphoreSlim git = new SemaphoreSlim(1);
        /// <summary>What is new on GitHub. It asks at most every ten minutes.</summary>
        public async Task Online()
        {
            await git.WaitAsync();
            try { if (DateTime.Now - asked < TimeSpan.FromMinutes(10)) return; var s = Stalker.Latest(); var p = Stalker.Packs(); var a = Stalker.Newest(Stalker.Editor); await Task.WhenAll(s, p, a); Set = s.Result; Packs = p.Result; Anvil = a.Result; GitNote = Set == null ? "Stalker's page has nothing this program can read." : ""; asked = DateTime.Now; }
            catch (IOException x) { GitNote = x.Message; } finally { git.Release(); }
        }
        bool Same(Dictionary<string, string> there) { string s; return Set != null && Set.files.All(f => there.TryGetValue(f.name, out s) && s == f.sha); }
        /// <summary>Is there a newer FootlongMods than the one on the headset?</summary>
        public async Task Compare()
        {
            await Online(); var d = Plugged; if (d == null || Set == null) return; await cable.WaitAsync(); string n = "";
            try { if (await H.Ready(d.serial) == null) { var sums = await H.PluginSums(d.serial); if (sums.Count > 0 && !Same(sums) && !Web.Newer(await H.ModSet(d.serial), Set.version)) n = Set.version; } } catch (HeadsetError) { return; } finally { cable.Release(); }
            if (n != SetNew) { SetNew = n; Tell(); }
        }
        public async Task<string> PutMods()
        {
            await Online(); var s = Set; var d = Plugged; if (d == null) throw new HeadsetError(HeadsetNote); if (s == null) throw new IOException(GitNote); await cable.WaitAsync();
            try { var no = await H.Ready(d.serial); if (no != null) throw new HeadsetError(no); if (await H.Playing(d.serial)) throw new HeadsetError("Close H3VR2 on the headset first, then try again."); var l = await Stalker.Fetch(s, Say, Stop.Token); await H.PutMods(d.serial, l, Say, Stop.Token); SetNew = ""; return "FootlongMods " + s.version + " is on the headset. It counts from the next start of the game."; }
            finally { Say("", -1); cable.Release(); Tell(); }
        }
        static string Swapped(List<OnHeadset> l) { return l.Count == 0 ? "" : " Replaced: " + H3ModLoader.Say.Few(l.Select(o => o.title).ToList()) + ". The old " + (l.Count == 1 ? "one is" : "ones are") + " switched off under Installed Mods."; }
        public async Task<string> PutPack(StalkerPack p)
        {
            var d = Plugged; if (d == null) throw new HeadsetError(HeadsetNote); await cable.WaitAsync();
            try
            {
                var no = await H.Ready(d.serial); if (no != null) throw new HeadsetError(no); var have = Same(await H.PluginSums(d.serial)) ? Set.version : await H.ModSet(d.serial); if (Web.Newer(p.minMods, have)) throw new HeadsetError(p.name + " needs FootlongMods " + p.minMods + ". Update FootlongMods first.");
                var w = await Stalker.Fetch(p, Say, Stop.Token); var gone = await H.PutPack(d.serial, w, Mine(d.serial), Say, Stop.Token); return p.name + " is on the headset. It loads the next time the game starts, and the game keeps it up to date." + Swapped(gone);
            }
            finally { Say("", -1); cable.Release(); Tell(); }
        }

        Check Foot(bool foot, bool old, string set, Dictionary<string, string> sums)
        {
            bool same = Same(sums), newer = foot && Set != null && !same && !Web.Newer(set, Set.version); SetNew = newer ? Set.version : ""; if (same) old = false;
            return !foot ? new Check { ok = false, title = "FootlongMods is missing", text = "The guns don't load without it.", act = Set != null ? "mods" : "", button = "Install" } : newer ? new Check { ok = old ? false : (bool?)null, title = "FootlongMods " + Set.version + " is out", text = (set != "" ? "The headset had " + set + " at the last start. " : "") + "Everyone you play with needs the same version.", act = "mods", button = "Update" } : same ? new Check { ok = true, title = "FootlongMods is the newest", text = "Version " + Set.version } : new Check { ok = !old, title = old ? "FootlongMods is too old" : "FootlongMods is there", text = old ? "You have " + set + ". The guns need 1.4.25 or newer." : set != "" ? "Version " + set + " at the last start of the game" : "" };
        }
        /// <summary>The page with STALKERLOVESONG's mods: what is out and what the headset has.</summary>
        public async Task<List<Check>> Official()
        {
            var l = new List<Check>(); await Online(); if (GitNote != "") l.Add(new Check { title = "Can't look for updates of the mods", text = GitNote }); await Watch(); var d = Plugged; string no = d == null ? HeadsetNote : null;
            if (d != null)
            {
                await cable.WaitAsync();
                try
                {
                    no = await H.Ready(d.serial); if (no == null)
                    {
                        var set = await H.ModSet(d.serial); Version have; bool old = System.Version.TryParse(set, out have) && have < new Version(1, 4, 25); l.Add(Foot((await H.Plugins(d.serial)).Any(p => p.title.Equals("H3VR2Lib", StringComparison.OrdinalIgnoreCase)), old, set, await H.PluginSums(d.serial))); var on = await H.List(d.serial, new List<string>(), new List<Wanted>(), false);
                        foreach (var p in Packs)
                        {
                            var o = on.FirstOrDefault(x => x.info != null && x.info.Id == p.id) ?? on.FirstOrDefault(x => x.info != null && x.info.Inside.Contains(p.id)); bool late = o != null && o.info.Id == p.id && Web.Newer(p.version, o.info.Version);
                            l.Add(o == null ? new Check { title = p.name, text = p.text, act = "spack", button = "Add, " + H3ModLoader.Say.Mb(p.size), item = p } : new Check { ok = late || !o.on ? (bool?)null : true, title = p.name, text = !o.on ? "On the headset, but switched off under Installed Mods" : late ? p.version + " is out and you have " + o.info.Version + ". The game gets it by itself when it starts, and uses it from the start after that." : p.text });
                        }
                        return l;
                    }
                }
                finally { cable.Release(); }
            }
            l.Add(new Check { ok = d != null ? false : (bool?)null, title = d != null ? "The mod loader is missing" : no, text = d != null ? no : "Plug it in to see what it has and to add or update something", act = d != null ? "h3loader" : "", button = "Get H3Loader" }); if (Set != null) l.Add(new Check { title = "FootlongMods", text = "Newest version: " + Set.version }); foreach (var p in Packs) l.Add(new Check { title = p.name, text = p.text }); return l;
        }

        /// <summary>Copies the mods that are only on the headset into the library, each in its own folder. The headset stays as it is.</summary>
        public async Task<string> Pull()
        {
            var d = Plugged; if (d == null) throw new HeadsetError(HeadsetNote); await cable.WaitAsync();
            try
            {
                var no = await H.Ready(d.serial); if (no != null) throw new HeadsetError(no); Say("Looking at the headset", 0); await Task.Run(() => Lib.Scan()); var here = new HashSet<string>(Lib.Items.SelectMany(i => i.Info.Inside), StringComparer.OrdinalIgnoreCase);
                var l = (await H.List(d.serial, new List<string>(), new List<Wanted>(), false)).Where(o => Names.Good(o.name) && (o.info == null || o.info.Inside.Count == 0 || !o.info.Inside.All(x => here.Contains(x) || o.info.Inside.Count > 1 && x == o.info.Id))).ToList(); if (l.Count == 0) return "Everything on the headset is in the library already.";
                long all = l.Sum(o => o.size), done = 0; var disk = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Home))).AvailableFreeSpace; if (disk < all + (1L << 30)) throw new HeadsetError("Not enough space on this drive: " + H3ModLoader.Say.Mb(all) + " needed, " + H3ModLoader.Say.Mb(disk) + " free."); int n = 0; var bad = new List<string>();
                foreach (var o in l)
                {
                    Stop.Token.ThrowIfCancellationRequested(); Say("Saving " + o.title, done / (double)all); var dir = Path.Combine(Lib.Dir, Library.Pulled, Library.Clean(o.title)); if (Directory.Exists(dir) && Directory.GetFiles(dir, "*.mustard").Length > 0) dir += " (" + Path.GetFileNameWithoutExtension(o.name) + ")"; string to = Path.Combine(dir, o.name), part = to + ".part"; if (File.Exists(to)) { done += o.size; continue; }
                    Directory.CreateDirectory(dir); bool good = false; try { await H.Fetch(d.serial, o, part, Stop.Token); good = new FileInfo(part).Length == o.size && await Task.Run(() => ModInfo.CheckFile(part)) == null; if (good) { File.Move(part, to); n++; } else bad.Add(o.title); } finally { if (File.Exists(part)) File.Delete(part); if (!good && Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir); } done += o.size;
                }
                await Task.Run(() => Lib.Scan()); return H3ModLoader.Say.Mods(n) + " saved to the library, under “" + Library.Pulled + "”." + (bad.Count > 0 ? " Not saved, because they are damaged: " + string.Join(", ", bad) + "." : "");
            }
            finally { Say("", -1); cable.Release(); Tell(); }
        }
        /// <summary>Goes through everything that can be wrong, in plain words.</summary>
        public async Task<List<Check>> CheckUp()
        {
            var l = new List<Check>(); await Task.Run(() => Lib.Scan()); var broken = Lib.Items.Where(i => i.Info.Problem != "").ToList();
            if (Lib.Exists) l.Add(broken.Count == 0 ? new Check { ok = true, title = "The library is fine", text = Lib.Items.Count + " guns, parts and mods, all readable" } : new Check { ok = false, title = H3ModLoader.Say.Things(broken.Count) + " in the library can't be used", text = string.Join(", ", broken.Take(6).Select(i => i.Name + " (" + i.Info.Problem + ")")), act = "openhome", button = "Open the folder" });
            if (Lib.Twice.Count > 0) l.Add(new Check { title = "In the library twice", text = string.Join(", ", Lib.Twice.Take(4)) + ". The newest is used, so you can delete the other one.", act = "openhome", button = "Open the folder" });
            await Online(); if (GitNote != "") l.Add(new Check { title = "Can't look for updates of the mods", text = GitNote });
            await Watch(); if (H.Adb == null) { l.Add(new Check { ok = false, title = "adb is missing", text = "It copies over USB and comes with SideQuest. Install SideQuest, or choose adb.exe.", act = "adb", button = "Choose adb.exe" }); return l; }
            var d = Plugged; if (d == null) { l.Add(new Check { ok = false, title = HeadsetNote, text = "Connect it with a USB cable, put it on and press Allow. It needs developer mode." }); return l; } l.Add(new Check { ok = true, title = HeadsetNote, text = "" });
            await cable.WaitAsync();
            try
            {
                var v = await H.Version(d.serial); if (v == "") { l.Add(new Check { ok = false, title = "H3VR2 isn't on this headset", text = "Install it from the store and start it once." }); return l; } l.Add(new Check { ok = true, title = "H3VR2 is installed", text = "Version " + v });
                var no = await H.Ready(d.serial); if (no != null) { l.Add(new Check { ok = false, title = "The mod loader is missing", text = no, act = "h3loader", button = "Get H3Loader" }); return l; }
                var plug = await H.Plugins(d.serial); var set = await H.ModSet(d.serial); bool foot = plug.Any(p => p.title.Equals("H3VR2Lib", StringComparison.OrdinalIgnoreCase)); Version have; bool old = System.Version.TryParse(set, out have) && have < new Version(1, 4, 25);
                l.Add(Foot(foot, old, set, await H.PluginSums(d.serial)));
                var g = plug.Any(p => p.title.Equals("GunBalance", StringComparison.OrdinalIgnoreCase)); l.Add(new Check { title = g ? "Gun Balance is on the headset" : "Gun Balance isn't on the headset", text = g ? "Your prices and recoil count from the next start" : "Only needed if you want your own prices and recoil" });
                var free = await H.Free(d.serial); if (free > 0) l.Add(new Check { ok = free > 2L << 30, title = H3ModLoader.Say.Mb(free) + " free on the headset", text = free > 2L << 30 ? "" : "That is little. Big packs may not fit." });
                var on = await H.List(d.serial, Mine(d.serial), C.active == "" ? new List<Wanted>() : await Task.Run(() => Wants(C.active, false)), false); var twice = on.Where(o => o.on && o.clash != "").ToList(); l.Add(new Check { ok = twice.Count == 0, title = twice.Count == 0 ? H3ModLoader.Say.Mods(on.Count(o => o.on)) + " switched on" : H3ModLoader.Say.Mods(twice.Count) + " on the headset " + (twice.Count == 1 ? "has" : "have") + " the same things as your pack", text = twice.Count == 0 ? "None of them has the same things as your pack" : string.Join(", ", twice.Take(6).Select(o => o.title)) + (twice.Count > 6 ? "…" : ""), act = twice.Count == 0 ? "" : "seehead", button = twice.Count == 0 ? "" : "Show them" });
                l.Add(C.active == "" || !C.packs.Any(p => p.id == C.active) && !C.friends.Any(p => p.id == C.active) ? new Check { title = "No pack was put on this headset yet", text = "Choose a pack and press “Put on headset”" } : new Check { ok = !Waiting, title = Waiting ? "There are changes that aren't on the headset yet" : "The headset has the newest version of your pack", text = Waiting ? "Open the pack and press “Put on headset”" : "" });
            }
            finally { cable.Release(); } return l;
        }

        // ---- sharing
        public static bool CanShare(ModInfo i) { return i.Problem == "" && !i.Private; }
        void Prune()   // a link that was replaced or switched off stops working at once
        {
            var now = new HashSet<string>(C.packs.Where(p => p.shared && p.key != "").Select(p => p.key)); lock (gate) { foreach (var k in lists.Keys.Where(k => !now.Contains(k)).ToList()) { lists.Remove(k); paths.Remove(k); } foreach (var i in sign.Keys.Where(i => !C.packs.Any(p => p.id == i && p.shared)).ToList()) sign.Remove(i); }
        }
        public async Task Books()   // keeps the lists friends see the same as the files on this PC
        {
            Prune(); await books.WaitAsync();
            try
            {
                foreach (var p in C.packs.ToList())
                {
                    if (!p.shared || p.key == "") continue; var key = p.key;
                    var live = await Task.Run(() => All(p)); var q = p.key + p.name + C.gameVersion + string.Join("|", Addresses()) + string.Join("|", live.Select(i => i.Path + i.Size + i.Time.Ticks)); string old; lock (gate) if (sign.TryGetValue(p.id, out old) && old == q) continue;
                    var ok = live.Where(CanShare).ToList(); var l = new PackList { name = p.name, kept = live.Count - ok.Count, game = C.gameVersion, addrs = Addresses() }; var d = new Dictionary<string, string>();
                    try { await Task.Run(() => { foreach (var n in Names.For(ok.Select(i => i.Path))) { var i = ModInfo.Of(n.Value); var s = Sum.Of(n.Value); l.files.Add(new PackFile { name = n.Key, sha = s, size = i.Size, title = Link.Clean(i.Name), version = Link.Clean(i.Version) }); d[s] = n.Value; } }); } catch (IOException) { continue; }   // a file is being written: next time
                    l.rev = Sum.Text(string.Join("|", l.files.Select(f => f.name + f.sha))).Substring(0, 16); lock (gate) { if (p.key != key || !p.shared) continue; lists[key] = l; paths[key] = d; sign[p.id] = q; } Tell();
                }
            }
            finally { books.Release(); }
        }
        public List<string> Addresses() { var l = Net.Mine().Take(6).Select(a => a + ":" + (Host.Port > 0 ? Host.Port : C.port)).ToList(); if (C.internet && Link.Address(C.publicAddress) != null) l.Add(C.publicAddress); return l; }
        public string LinkOf(OwnPack p) { return new Link { name = p.name, key = p.key, cert = Host.Cert, pack = p.id, addrs = Addresses() }.ToString(); }
        public static IPAddress Bind = IPAddress.Any;
        public void Door()   // open the door only while something is shared
        {
            bool want = C.packs.Any(p => p.shared); Host.Internet = C.internet; if (want == Host.Running) return; if (!want) { Host.Stop(); return; }
            foreach (var port in new[] { C.port, C.port + 1, C.port + 2, 0 }) try { Host.Start(Bind, port); if (port != 0) C.port = port; return; } catch { }
            throw new IOException("Sharing couldn't start: Windows doesn't let this program listen.");
        }
        public async Task Outside(bool on)
        {
            C.internet = on; Host.Internet = on; NetNote = on ? "Asking your router…" : ""; Tell();
            if (on && Host.Running)
            {
                var r = await Router.Open(Host.Port);
                if (r.Key != null) { C.publicAddress = r.Key + ":" + Host.Port; routerOpen = true; NetNote = "Friends can reach you from anywhere. Anyone with the link can see your internet address (IP)."; }
                else NetNote = r.Value + " Easiest way: you and your friends install the same free VPN (Tailscale or Radmin VPN), then this isn't needed. Or open TCP port " + Host.Port + " in the router yourself.";
            }
            else if (!on) { if (routerOpen) { routerOpen = false; await Router.Close(Host.Port > 0 ? Host.Port : C.port); } C.publicAddress = ""; }
            Save(); await Books(); Tell();
        }

        // ---- friends
        public async Task<FriendPack> Join(Link l)
        {
            var f = C.friends.FirstOrDefault(x => x.cert == l.cert && x.pack == l.pack); bool fresh = f == null; if (fresh) f = new FriendPack { id = Id(), name = l.name, cert = l.cert, pack = l.pack };
            var key = f.key; var addrs = f.addrs; f.key = l.key; f.addrs = l.addrs.Concat(f.addrs).Distinct().Take(10).ToList(); if (fresh) C.friends.Add(f); FriendNote[f.id] = "Getting it for the first time"; Tell();
            try { await Renew(f); } catch { if (fresh && f.files.Count == 0) C.friends.Remove(f); else if (!fresh) { f.key = key; f.addrs = addrs; } Save(); throw; }
            return f;
        }
        public async Task<bool> Renew(FriendPack f)
        {
            await line.WaitAsync();
            try { var news = await Updater.Update(f, C.player, Say, Stop.Token); FriendNote[f.id] = "Same as the host"; Save(); return news; }
            catch (OperationCanceledException) { FriendNote[f.id] = "Stopped"; throw; }
            catch (Exception x) { FriendNote[f.id] = x.Message.StartsWith("This link") ? Dead : f.lastOk == "" ? "Not here yet" : "Host is offline"; throw new IOException(x.Message == "changed" ? "The host is changing the pack right now. It will be tried again." : x.Message); }
            finally { Say("", -1); line.Release(); Tell(); }
        }
        public const string Dead = "Needs a new link";
        public bool Asks(FriendPack f) { string n; return !(FriendNote.TryGetValue(f.id, out n) && n == Dead); }   // a dead link isn't tried again and again
        public void Leave(FriendPack f) { C.friends.Remove(f); if (C.active == f.id) C.active = ""; Save(); var d = Store.FriendDir(f); if (System.Text.RegularExpressions.Regex.IsMatch(f.id, "^[0-9a-f]{12}$") && Directory.Exists(d)) Directory.Delete(d, true); Tell(); }
        public void Halt() { var s = Stop; Stop = new CancellationTokenSource(); s.Cancel(); }
        public void Dispose() { Stop.Cancel(); if (routerOpen) try { Task.Run(() => Router.Close(Host.Port)).Wait(6000); } catch { } Host.Dispose(); }
    }
}

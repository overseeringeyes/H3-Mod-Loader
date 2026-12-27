// Headset.cs: talks to the headset over USB with adb. A mod that is switched off moves to the folder "mustard-off". Only "Uninstall" deletes one.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace H3ModLoader
{
    public class Device { public string serial = "", model = "", state = ""; }
    public class Wanted { public string name = "", path = "", sha = "", title = ""; public long size; public HashSet<string> inside = new HashSet<string>(StringComparer.OrdinalIgnoreCase); }
    public class OnHeadset { public string name = "", sha = "", title = "", clash = ""; public long size; public bool on, mine, inPack, plugin; public ModInfo info; }
    public class HeadsetError : Exception { public HeadsetError(string m) : base(m) { } }

    public class Headset
    {
        public const string Game = "com.rustltd.h3vr2", Base = "/sdcard/Android/data/com.rustltd.h3vr2/files/H3Loader", On = Base + "/mustard", Off = Base + "/mustard-off", PluginDir = "/sdcard/Android/data/com.rustltd.h3vr2/files/BepInEx/plugins", Tmp = "/data/local/tmp/h3ml-";
        public string Adb;
        readonly Dictionary<string, KeyValuePair<string, ModInfo>> seen = new Dictionary<string, KeyValuePair<string, ModInfo>>();   // serial|name|size|time -> checksum, manifest

        public static string FindAdb(string chosen)
        {
            var app = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData); var loc = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles); var here = AppDomain.CurrentDomain.BaseDirectory; var l = new List<string>();
            if (!string.IsNullOrEmpty(chosen)) l.Add(chosen);
            l.Add(Path.Combine(here, "adb.exe")); l.Add(Path.Combine(here, "platform-tools", "adb.exe")); l.Add(Path.Combine(app, @"SideQuest\platform-tools\adb.exe")); l.Add(Path.Combine(loc, @"Programs\SideQuest\resources\app.asar.unpacked\build\platform-tools\adb.exe"));
            l.Add(Path.Combine(pf, @"Meta Quest Developer Hub\resources\bin\adb.exe")); l.Add(Path.Combine(loc, @"Android\Sdk\platform-tools\adb.exe"));
            foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')) try { if (d.Trim() != "") l.Add(Path.Combine(d.Trim().Trim('"'), "adb.exe")); } catch { }
            return l.FirstOrDefault(File.Exists);
        }

        public Task<KeyValuePair<int, string>> Run(string args, int ms, CancellationToken stop = default(CancellationToken))
        {
            return Task.Run(() =>
            {
                var i = new ProcessStartInfo(Adb, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = Path.GetDirectoryName(Adb) };
                using (var p = new Process { StartInfo = i })
                {
                    var o = new StringBuilder(); var e = new StringBuilder(); p.OutputDataReceived += (s, a) => { if (a.Data != null) lock (o) o.Append(a.Data).Append('\n'); }; p.ErrorDataReceived += (s, a) => { if (a.Data != null) lock (o) e.Append(a.Data).Append('\n'); };
                    p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine(); var t = Stopwatch.StartNew();
                    while (!p.WaitForExit(100)) if (stop.IsCancellationRequested || t.ElapsedMilliseconds > ms) { try { p.Kill(); } catch { } stop.ThrowIfCancellationRequested(); throw new HeadsetError("The headset doesn't answer. Unplug the cable, plug it in again and put the headset on for a moment."); }
                    p.WaitForExit(1500); lock (o) return new KeyValuePair<int, string>(p.ExitCode, p.ExitCode == 0 ? o.ToString() : o.ToString() + e);
                }
            });
        }
        public async Task<List<Device>> Devices()
        {
            var r = await Run("devices -l", 15000); var l = new List<Device>();
            foreach (var x in r.Value.Split('\n')) { var m = Regex.Match(x.Trim(), @"^(\S+)\s+(device|unauthorized|offline|no permissions)\b(.*)$"); if (m.Success) l.Add(new Device { serial = m.Groups[1].Value, state = m.Groups[2].Value, model = Regex.Match(m.Groups[3].Value, @"model:(\S+)").Groups[1].Value.Replace('_', ' ') }); }
            return l;
        }
        static string Q(string s) { return "'" + s.Replace("'", "'\\''") + "'"; }
        public async Task<string> Shell(string serial, string cmd, int ms = 30000, bool must = false)
        {
            var r = await Run("-s " + Arg(serial) + " shell " + Arg(cmd + (must ? " && echo __ok" : "")), ms); if (must && !r.Value.TrimEnd().EndsWith("__ok")) throw new HeadsetError("The headset said: " + r.Value.Trim().Split('\n').Last()); return must ? r.Value.TrimEnd().Substring(0, r.Value.TrimEnd().Length - 4) : r.Value;
        }
        static string Arg(string s) { return "\"" + Regex.Replace(s, @"(\\*)""", "$1$1\\\"") + (s.EndsWith("\\") ? "\\" : "") + "\""; }

        /// <summary>null when everything needed is there, otherwise what is missing.</summary>
        public async Task<string> Ready(string serial)
        {
            var r = await Shell(serial, "pm path " + Game + " 2>/dev/null | head -n 1; [ -d " + Base + " ] && echo __loader"); if (!r.Contains("package:")) return "H3VR2 isn't installed on this headset."; return r.Contains("__loader") ? null : "The mod loader (H3Loader with FootlongMods) isn't on this headset yet, or the game was never started with it.";
        }
        public async Task<string> Version(string serial) { return Regex.Match(await Shell(serial, "dumpsys package " + Game + " | grep -m 1 versionName"), @"versionName=(\S+)").Groups[1].Value; }
        public async Task<bool> Playing(string serial) { return Regex.IsMatch(await Shell(serial, "pidof " + Game), @"^\d+", RegexOptions.Multiline); }

        public async Task<List<OnHeadset>> List(string serial, ICollection<string> mine, IEnumerable<Wanted> pack, bool sums)
        {
            var l = new List<OnHeadset>(); var want = pack.ToList();
            var r = await Shell(serial, "for d in mustard mustard-off; do cd " + Base + "/$d 2>/dev/null || continue; for f in *.mustard; do [ -f \"$f\" ] && stat -c \"$d|%s|%Y|%n\" \"$f\"; done; done; true");
            await Manifests(serial, r, want);
            foreach (var x in r.Split('\n'))
            {
                var m = Regex.Match(x.TrimEnd('\r'), @"^(mustard|mustard-off)\|(\d+)\|(\d+)\|(.+)$"); if (!m.Success) continue;
                var o = new OnHeadset { on = m.Groups[1].Value == "mustard", size = long.Parse(m.Groups[2].Value), name = m.Groups[4].Value }; string k = serial + x.TrimEnd('\r'); KeyValuePair<string, ModInfo> v;
                if (!seen.TryGetValue(k, out v)) v = new KeyValuePair<string, ModInfo>("", null); string p = (o.on ? On : Off) + "/" + o.name, sha = v.Key; var info = v.Value; bool same = want.Any(w => w.name == o.name && w.size == o.size);
                if (sums && sha == "" && same) sha = Regex.Match(await Shell(serial, "sha256sum " + Q(p), 180000), @"^\\?([0-9a-f]{64})").Groups[1].Value;
                if (info == null && !want.Any(w => w.name == o.name)) info = ModInfo.FromManifest(o.name, await Shell(serial, "unzip -p " + Q(p) + " manifest.json 2>/dev/null | head -c 400000"));
                seen[k] = new KeyValuePair<string, ModInfo>(sha, info); o.sha = sha; o.info = info; o.mine = mine.Contains(o.name); var hit = want.FirstOrDefault(w => w.name == o.name); o.inPack = hit != null; o.title = hit != null ? hit.title : info != null ? info.Name : o.name;
                if (hit == null && info != null) { var c = want.FirstOrDefault(w => w.inside.Overlaps(info.Inside)); if (c != null) o.clash = c.title; }
                l.Add(o);
            }
            return l;
        }
        /// <summary>Reads what is inside the mods it hasn't seen yet, many at a time: asking for them one by one takes long with a full headset.</summary>
        async Task Manifests(string serial, string list, List<Wanted> want)
        {
            var todo = new List<string>(); foreach (var x in list.Split('\n').Select(y => y.TrimEnd('\r'))) { var m = Regex.Match(x, @"^(mustard|mustard-off)\|\d+\|\d+\|(.+)$"); KeyValuePair<string, ModInfo> v; if (m.Success && !want.Any(w => w.name == m.Groups[2].Value) && !(seen.TryGetValue(serial + x, out v) && v.Value != null)) todo.Add(x); }
            for (int n = 0; n < todo.Count; n += 25)
            {
                var part = todo.Skip(n).Take(25).ToList(); var mark = "__" + Guid.NewGuid().ToString("N"); var cmd = new StringBuilder("cd " + Base);
                foreach (var x in part) { var s = x.Split(new[] { '|' }, 4); cmd.Append("; unzip -p " + Q(s[0] + "/" + s[3]) + " manifest.json 2>/dev/null | head -c 400000; echo; echo " + mark); }
                var got = Regex.Split(await Shell(serial, cmd.ToString(), 90000), mark); if (got.Length != part.Count + 1) continue;   // List asks for them one by one then
                for (int i = 0; i < part.Count; i++) { KeyValuePair<string, ModInfo> v; seen.TryGetValue(serial + part[i], out v); seen[serial + part[i]] = new KeyValuePair<string, ModInfo>(v.Key ?? "", ModInfo.FromManifest(part[i].Split(new[] { '|' }, 4)[3], got[i].Trim())); }
            }
        }
        /// <summary>The plugins (.dll) the game loads. They are only shown.</summary>
        public async Task<List<OnHeadset>> Plugins(string serial)
        {
            var r = await Shell(serial, "cd " + PluginDir + " 2>/dev/null && for f in *.dll; do [ -f \"$f\" ] && stat -c \"%s|%n\" \"$f\"; done; true"); var l = new List<OnHeadset>();
            foreach (var x in r.Split('\n')) { var m = Regex.Match(x.TrimEnd('\r'), @"^(\d+)\|(.+)$"); if (m.Success) l.Add(new OnHeadset { plugin = true, on = true, size = long.Parse(m.Groups[1].Value), name = m.Groups[2].Value, title = Path.GetFileNameWithoutExtension(m.Groups[2].Value) }); }
            return l;
        }
        public async Task Fetch(string serial, OnHeadset o, string to, CancellationToken stop) { var r = await Run("-s " + Arg(serial) + " pull " + Arg((o.on ? On : Off) + "/" + o.name) + " " + Arg(to), 60 * 60 * 1000, stop); if (r.Key != 0 || !File.Exists(to)) throw new HeadsetError("Copying " + o.title + " from the headset failed: " + r.Value.Trim().Split('\n').Last()); }
        /// <summary>The version of FootlongMods, as the game wrote it down when it last started. Empty when it isn't known.</summary>
        public async Task<string> ModSet(string serial) { return Regex.Match(await Shell(serial, "grep -m 1 -o 'Mod set version [0-9.]*' " + PluginDir.Replace("/plugins", "/LogOutput.log") + " 2>/dev/null"), @"version (\d+\.\d+(\.\d+)?)").Groups[1].Value; }
        public async Task<long> Free(string serial) { var df = (await Shell(serial, "df -k /sdcard | tail -n 1")).Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries); long f; return df.Length > 3 && long.TryParse(df[3], out f) ? f * 1024 : 0; }
        public async Task Switch(string serial, string name, bool on)
        {
            await Shell(serial, "mkdir -p " + On + " " + Off + " && mv -f " + Q((on ? Off : On) + "/" + name) + " " + Q((on ? On : Off) + "/" + name), 30000, true);
        }

        /// <summary>Deletes one mod from the headset, for good. True when no other file with its name is left there, switched on or off.</summary>
        public async Task<bool> Delete(string serial, OnHeadset o)
        {
            if (o.plugin || !o.name.EndsWith(".mustard", StringComparison.OrdinalIgnoreCase) || o.name.IndexOfAny(new[] { '/', '\n', '\r', '\0' }) >= 0) throw new HeadsetError("Only mods can be uninstalled here.");
            string p = Q((o.on ? On : Off) + "/" + o.name), r = await Shell(serial, "if [ ! -f " + p + " ]; then echo __none; elif rm -f " + p + " 2>&1 && [ ! -e " + p + " ]; then [ -e " + Q((o.on ? Off : On) + "/" + o.name) + " ] && echo __twin; echo __gone; fi", 60000);
            if (r.Contains("__none")) throw new HeadsetError(o.title + " isn't in its place on the headset any more. The list is read again."); if (!r.Contains("__gone")) throw new HeadsetError("The headset didn't let go of " + o.title + ": " + r.Trim().Split('\n').Last()); return !r.Contains("__twin");
        }

        public class Result { public int copied, back, off; public long bytes; public string game = ""; public bool playing; public List<OnHeadset> others = new List<OnHeadset>(), replaced = new List<OnHeadset>(); }

        /// <summary>Puts exactly this pack on the headset. Mods of the pack before it are moved aside, and so are other copies of what is in this one. Mods from elsewhere stay as they are.</summary>
        public async Task<Result> Put(string serial, List<Wanted> pack, List<string> mine, Action<string, double> say, CancellationToken stop)
        {
            var no = await Ready(serial); if (no != null) throw new HeadsetError(no); var z = new Result(); say("Looking at what is on the headset", 0);
            await Shell(serial, "mkdir -p " + On + " " + Off + "; chmod 777 " + On + " 2>/dev/null; rm -f " + On + "/*.part " + Tmp + "*", 30000);
            var there = await List(serial, mine, pack, true); var push = new List<Wanted>();
            foreach (var w in pack)
            {
                if (there.Any(o => o.on && o.name == w.name && o.sha == w.sha)) continue;
                if (there.Any(o => !o.on && o.name == w.name && o.sha == w.sha)) { await Switch(serial, w.name, true); z.back++; if (!mine.Contains(w.name)) mine.Add(w.name); } else push.Add(w);
            }
            foreach (var o in there.Where(o => o.on && !o.inPack && o.mine)) { await Switch(serial, o.name, false); z.off++; }
            long all = push.Sum(w => w.size), done = 0;
            if (push.Count > 0) { var df = (await Shell(serial, "df -k /sdcard | tail -n 1")).Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries); long free; if (df.Length > 3 && long.TryParse(df[3], out free) && free * 1024 < all + push.Max(w => w.size) + (300L << 20)) throw new HeadsetError("Not enough space on the headset: " + Say.Mb(all) + " needed, " + Say.Mb(free * 1024) + " free."); }
            foreach (var w in push)
            {
                await Copy(serial, w, On, done, all, say, stop); if (!mine.Contains(w.name)) mine.Add(w.name); done += w.size; z.copied++; z.bytes += w.size;
            }
            say("Checking", 1); z.others = (await List(serial, mine, pack, false)).Where(o => o.on && !o.inPack).ToList(); z.replaced = await Replace(serial, z.others, pack, say); z.others.RemoveAll(z.replaced.Contains); z.game = await Version(serial); z.playing = await Playing(serial); return z;
        }
        /// <summary>The new files take the place of older copies: a mod with nothing in it that the new ones don't have is switched off. One that also has other things stays on, or those would be gone.</summary>
        async Task<List<OnHeadset>> Replace(string serial, List<OnHeadset> there, List<Wanted> with, Action<string, double> say)
        {
            var have = new HashSet<string>(with.SelectMany(w => w.inside), StringComparer.OrdinalIgnoreCase); var l = there.Where(o => o.on && o.clash != "" && o.info != null && o.info.Within(have)).ToList();
            foreach (var o in l) { say("Replacing " + o.title, 1); await Switch(serial, o.name, false); o.on = false; } return l;
        }
        /// <summary>One file, checked on the headset before it gets its real name. It goes through the headset's own temp folder: newer headsets don't let adb push straight into a game's folder ("remote fchown failed").</summary>
        async Task Copy(string serial, Wanted w, string dir, long done, long all, Action<string, double> say, CancellationToken stop)
        {
            string tmp = Tmp + Guid.NewGuid().ToString("N"), part = dir + "/" + w.name + ".part"; bool good = false;
            try
            {
                for (int n = 0; n < 2 && !good; n++)
                {
                    stop.ThrowIfCancellationRequested(); say("Copying " + w.title, done / (double)all); var t = Run("-s " + Arg(serial) + " push " + Arg(w.path) + " " + Arg(tmp), 60 * 60 * 1000, stop);
                    while (await Task.WhenAny(t, Task.Delay(1500)) != t) { long s; try { if (long.TryParse((await Shell(serial, "stat -c %s " + Q(tmp) + " 2>/dev/null", 10000)).Trim(), out s)) say("Copying " + w.title, (done + Math.Min(s, w.size)) / (double)all); } catch (HeadsetError) { } }
                    var r = await t; if (r.Key != 0) throw new HeadsetError("Copying " + w.title + " failed: " + r.Value.Trim().Split('\n').Last());
                    await Shell(serial, "cp " + Q(tmp) + " " + Q(part) + " && chmod 666 " + Q(part), 600000, true);   // 666, or the game can't read it
                    good = Regex.IsMatch(await Shell(serial, "sha256sum " + Q(part), 180000), @"^\\?" + w.sha);
                }
                if (!good) throw new HeadsetError(w.title + " arrived damaged twice. Try another cable or USB port.");
                await Shell(serial, "mv -f " + Q(part) + " " + Q(dir + "/" + w.name), 30000, true);
            }
            finally { try { Shell(serial, "rm -f " + Q(tmp) + " " + Q(part), 15000).Wait(16000); } catch { } }
        }
        async Task Room(string serial, long all) { var free = await Free(serial); if (free > 0 && free < all + (300L << 20)) throw new HeadsetError("Not enough space on the headset: " + Say.Mb(all) + " needed, " + Say.Mb(free) + " free."); }

        public async Task<Dictionary<string, string>> PluginSums(string serial)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); foreach (var x in (await Shell(serial, "cd " + PluginDir + " 2>/dev/null && sha256sum *.dll 2>/dev/null; true", 60000)).Split('\n')) { var m = Regex.Match(x.TrimEnd('\r'), @"^\\?([0-9a-f]{64})\s+\*?(.+)$"); if (m.Success) d[m.Groups[2].Value] = m.Groups[1].Value; } return d;
        }
        /// <summary>Puts the files of FootlongMods in place. All of them have to be on the headset and checked first, and the ones from before are kept in "mods-old".</summary>
        public async Task PutMods(string serial, List<Wanted> files, Action<string, double> say, CancellationToken stop)
        {
            string fresh = Base + "/mods-new", old = Base + "/mods-old/" + DateTime.Now.ToString("yyyyMMdd-HHmmss"); long all = files.Sum(f => f.size), done = 0; await Room(serial, all * 2); await Shell(serial, "rm -rf " + fresh + " " + Tmp + "*; mkdir -p " + fresh + " " + PluginDir, 30000, true);
            foreach (var f in files) { await Copy(serial, f, fresh, done, all, say, stop); done += f.size; }
            stop.ThrowIfCancellationRequested(); if (await Playing(serial)) throw new HeadsetError("H3VR2 was started in the meantime. Close it and try again, nothing was changed."); say("Putting it in place", 1); var names = string.Join(" ", files.Select(f => Q(f.name)));
            await Shell(serial, "mkdir -p " + old + " && cd " + PluginDir + " && for f in " + names + "; do if [ -f \"$f\" ]; then cp \"$f\" " + old + "/ || exit 1; fi; done", 60000, true);
            await Shell(serial, "cd " + PluginDir + " && for f in " + names + "; do mv -f " + fresh + "/\"$f\" \"$f\" || exit 1; done", 60000, true);
            await Shell(serial, "cd " + PluginDir + " && chmod a+rw *.dll 2>/dev/null; rmdir " + fresh + " 2>/dev/null; if [ -n \"$(ls -A .h3update 2>/dev/null)\" ]; then mkdir -p " + old + "/waiting && mv .h3update/* " + old + "/waiting/ 2>/dev/null; fi; true");   // an older update the game still had waiting would undo this one
            var now = await PluginSums(serial); string s; if (!files.All(f => now.TryGetValue(f.name, out s) && s == f.sha)) throw new HeadsetError("Not every file arrived in its place. Press Update again.");
        }
        /// <summary>A pack that the game keeps up to date by itself from then on.</summary>
        public async Task<List<OnHeadset>> PutPack(string serial, Wanted w, ICollection<string> mine, Action<string, double> say, CancellationToken stop)
        {
            await Room(serial, w.size * 2); await Shell(serial, "mkdir -p " + On + "; chmod 777 " + On + " 2>/dev/null; true", 30000, true); await Copy(serial, w, On, 0, w.size, say, stop);
            var one = new List<Wanted> { w }; if (w.inside.Count == 0) w.inside.UnionWith(ModInfo.Of(w.path).Inside); say("Checking", 1);
            return await Replace(serial, (await List(serial, mine, one, false)).Where(o => !o.inPack && !o.mine).ToList(), one, say);   // what the chosen pack put there stays
        }
    }
}

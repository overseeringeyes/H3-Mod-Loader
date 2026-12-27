using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Footlong;
using Footlong.Content;
using Footlong.PCG;
using H3VR2Lib.Content;
using HarmonyLib;
using UnityEngine;
using Math = System.Math;
using Object = UnityEngine.Object;

namespace GunBalance
{
    /// <summary>Gives new guns from levels and the item spawner a chance of one or two attachments.
    /// Saved, carried and dropped guns are left alone: only a gun that a loot point or the spawner has just made counts.</summary>
    internal sealed class Attacher
    {
        private sealed class Gun { public GameObject Go; public ItemDef Def; public float Since; public int Held; }
        private sealed class Part { public ItemDef Def; public Kind Kind; public bool Scope; public string Name; public HashSet<IntPtr> Mounts = new HashSet<IntPtr>(); }
        private struct Point { public LootPoint P; public Vector3 At; }

        private static readonly Dictionary<IntPtr, float> Ordered = new Dictionary<IntPtr, float>();   // what the spawner was asked for, and when
        private readonly System.Random _r = new System.Random();
        private readonly HashSet<int> _seen = new HashSet<int>();
        private readonly Dictionary<IntPtr, bool> _isGun = new Dictionary<IntPtr, bool>();
        private readonly List<Gun> _wait = new List<Gun>();
        private readonly List<Point> _points = new List<Point>();
        private List<Part> _parts;
        private float _pointsAt = -100, _next;
        private int _count, _at, _errors;
        private static PropertyInfo _mpActive, _mpHost;

        internal static void Hook()
        {
            var t = AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == "H3VR2MP").Select(a => a.GetType("H3VR2MP.Session.MpSession")).FirstOrDefault(x => x != null);
            if (t != null) { _mpActive = t.GetProperty("Active"); _mpHost = t.GetProperty("IsHost"); }
            if (!Plugin.B.Extras.Spawner) return;
            var h = new Harmony("gunbalance"); var pre = new HarmonyMethod(typeof(Attacher).GetMethod("Asked", BindingFlags.NonPublic | BindingFlags.Static));
            foreach (var m in new[] { AccessTools.Method(typeof(Footlong.VendOS.ItemSpawner.ItemSpawner), "SpawnItem"), AccessTools.Method(typeof(Footlong.VendOS.ItemSpawner.ItemSpawner), "SpawnItems"), AccessTools.Method(typeof(BladeMenu_ItemSpawner), "Spawn") })
                try { h.Patch(m, prefix: pre); } catch (Exception e) { Plugin.L.LogWarning((object)("Attachments: the item spawner can't be followed: " + e.Message)); }
        }

        private static void Asked(ItemDef item) { try { if (item != null) Ordered[item.Pointer] = Time.realtimeSinceStartup; } catch { } }

        /// <summary>In co-op the host makes the guns, and its attachments reach the others by themselves.</summary>
        private static bool Guest() { return _mpActive != null && _mpHost != null && (bool)_mpActive.GetValue(null) && !(bool)_mpHost.GetValue(null); }

        internal void Update()
        {
            if (_errors > 20) return;
            try { Look(); if (_wait.Count > 0 && Time.realtimeSinceStartup >= _next) { _next = Time.realtimeSinceStartup + 0.25f; Work(); } }
            catch (Exception e) { _errors++; Plugin.L.LogWarning((object)("Attachments: " + e.Message + (_errors > 20 ? " (stopped for this session)" : ""))); }
        }

        // New items are at the end of the game's list. A few of the others are checked every frame too, because the list shifts when items go.
        private void Look()
        {
            var items = Singleton<Items>.I; if (items == null) return;
            var l = items._spawnedObjects; if (l == null) return;
            int n = l.Count;
            for (int i = n - 1, end = Math.Max(0, Math.Min(_count, n) - 2), k = 0; n != _count && i >= end && k < 12; i--, k++) See(l[i]);
            _count = n;
            for (int k = 0; k < 4 && n > 0; k++) { _at = (_at + 1) % n; See(l[_at]); }
        }

        private void See(SpawnedItem s)
        {
            var def = s.ItemDef; if (def == null) return;
            bool gun;
            if (!_isGun.TryGetValue(def.Pointer, out gun)) _isGun[def.Pointer] = gun = ItemProps.Prop<ItemFirearmDef>(def) != null && !def.name.StartsWith("SosigGun");
            if (!gun) return;
            var go = s.Instance; if (go == null || !_seen.Add(go.GetInstanceID())) return;
            _wait.Add(new Gun { Go = go, Def = def, Since = Time.realtimeSinceStartup });
        }

        private void Work()
        {
            float now = Time.realtimeSinceStartup;
            for (int i = 0; i < _wait.Count; i++)
            {
                var g = _wait[i];
                if (g.Go == null || g.Held > 80) { _wait.RemoveAt(i--); continue; }
                if (now - g.Since < 0.6f) continue;   // the mod library finishes the gun first
                float asked; bool spawner = Plugin.B.Extras.Spawner && Ordered.TryGetValue(g.Def.Pointer, out asked) && now - asked < 12f;
                if (Guest() || !spawner && !(Plugin.B.Extras.Loot && FromLoot(g, now))) { _wait.RemoveAt(i--); continue; }
                var hold = g.Go.GetComponentInChildren<Interactable>(true);
                if (hold != null && hold.IsBeingHeldCompound) { g.Held++; continue; }   // not out of someone's hands
                _wait.RemoveAt(i);
                int want = HasParts(g.Go) ? 0 : Plugin.B.Extras.Roll(_r);
                if (want > 0) Give(g, want);
                return;   // one gun at a time, so a new level doesn't stutter
            }
        }

        private bool FromLoot(Gun g, float now)
        {
            if (now - _pointsAt > 5f)
            {
                _pointsAt = now; _points.Clear();
                foreach (var p in Object.FindObjectsOfType<LootPoint>()) if (p != null) _points.Add(new Point { P = p, At = p.transform.position });
            }
            var at = g.Go.transform.position; var tr = g.Go.transform.Pointer;
            foreach (var p in _points)
            {
                if ((p.At - at).sqrMagnitude > 4f || p.P == null) continue;
                var l = p.P._currentLayout; if (l == null) continue;
                for (int i = 0; i < l.Count; i++) { var x = l[i]; if (x == null) continue; if (x.Transform != null && x.Transform.Pointer == tr || x.ItemDef != null && x.ItemDef.Pointer == g.Def.Pointer) return true; }
            }
            return false;
        }

        private static bool HasParts(GameObject gun)
        {
            foreach (var m in gun.GetComponentsInChildren<AttachmentMount>(true))
            {
                var l = m == null ? null : m.Mounts; if (l == null) continue;
                foreach (var x in l) if (x != null && !x.IsSemiPermanent && x.MountedAttachments != null && x.MountedAttachments.Count > 0) return true;
            }
            return false;
        }

        private void ReadParts()
        {
            _parts = new List<Part>(); var had = new HashSet<IntPtr>(); var all = new List<ItemDef>();
            var db = ItemDb.AllItems; if (db != null) for (int i = 0; i < db.Count; i++) all.Add(db[i]);
            foreach (var e in CustomItems.Entries) if (e.Item != null && string.IsNullOrEmpty(e.Error)) all.Add(e.Item);
            foreach (var d in all)
            {
                if (d == null || !had.Add(d.Pointer)) continue;
                try
                {
                    var a = ItemProps.Prop<ItemAttachmentDef>(d); if (a == null) continue;
                    var e = CustomItems.Find(d); string name = e != null ? (e.Base != null ? e.Base.name : "") : d.name;
                    var k = e != null ? Extras.KindOfPack(e.Def.Attachment == null ? null : e.Def.Attachment.Type, e.Def.Attachment == null ? null : e.Def.Attachment.Mounts, name) : Extras.KindOf(name);
                    if (k == Kind.None) continue;
                    var sp = ItemProps.Prop<ItemSpawnerDef>(d); if (sp != null && sp.IsHidden) continue;
                    var p = new Part { Def = d, Kind = k, Scope = name.StartsWith("Scope_"), Name = e != null ? e.Def.Id : name };
                    var t = a.MountTypes; if (t != null) foreach (var m in t) if (m != null) p.Mounts.Add(m.Pointer);
                    if (p.Mounts.Count > 0) _parts.Add(p);
                }
                catch (Exception x) { Plugin.L.LogDebug((object)("Attachments: " + x.Message)); }
            }
            Plugin.L.LogInfo((object)("Attachments: " + string.Join(", ", _parts.GroupBy(p => p.Kind).Select(q => q.Count() + " " + q.Key))));
        }

        private void Give(Gun g, int want)
        {
            if (_parts == null) ReadParts();
            var gun = ItemProps.Prop<ItemFirearmDef>(g.Def); bool small = gun != null && gun.BarrelLengthMillimeters > 0 && gun.BarrelLengthMillimeters < 200;
            var types = new List<KeyValuePair<IntPtr, KeyValuePair<float, bool>>>();   // free places on the gun: mount type, how much it faces up, threaded
            Each(g.Go, delegate (AttachmentMount m, int i, AttachmentMount.Mount x, float up) { types.Add(new KeyValuePair<IntPtr, KeyValuePair<float, bool>>(x.MountType.Pointer, new KeyValuePair<float, bool>(up, x.IsThreaded))); });
            var got = new List<string>();
            foreach (var k in Extras.Order(_r))
            {
                if (got.Count >= want) break;
                var fit = _parts.Where(p => p.Kind == k && !(p.Scope && small) && types.Any(t => p.Mounts.Contains(t.Key) && Extras.Goes(k, t.Value.Key, t.Value.Value))).ToList();
                for (int n = 0; n < 2 && fit.Count > 0; n++) { var p = fit[_r.Next(fit.Count)]; fit.Remove(p); if (Mount(g.Go, p)) { got.Add(p.Name); break; } }
            }
            Plugin.L.LogInfo((object)("Attachments: " + g.Def.name + " came with " + (got.Count == 0 ? "nothing, there is no free place that fits" : string.Join(" and ", got))));
        }

        private static void Each(GameObject gun, Action<AttachmentMount, int, AttachmentMount.Mount, float> f)
        {
            var top = gun.transform.up;
            foreach (var m in gun.GetComponentsInChildren<AttachmentMount>(true))
            {
                var l = m == null ? null : m.Mounts; if (l == null) continue;
                for (int i = 0; i < l.Length; i++)
                {
                    var x = l[i]; if (x == null || x.MountType == null || x.IsSemiPermanent || !x.IsRail && x.MountedAttachments != null && x.MountedAttachments.Count > 0) continue;
                    var q = m.transform.rotation; if (x.Point != null) q = q * x.Point.localRotation;
                    f(m, i, x, Vector3.Dot(q * Vector3.up, top));
                }
            }
        }

        private static bool Mount(GameObject gun, Part p)
        {
            var tr = gun.transform; GameObject go = null; bool ok = false;
            try
            {
                go = Items.SpawnItem(p.Def, tr.position + Vector3.up * 0.15f, tr.rotation); if (go == null) return false;
                var a = go.GetComponentInChildren<Attachment>(true); if (a == null) return false;
                int points = a.AttachPoints == null ? 1 : Math.Max(1, Math.Min(4, a.AttachPoints.Length));
                AttachmentMount best = null; AttachmentMount.Mount slot = null; int bi = 0, bp = 0; float rail = 0, top = float.MinValue;
                Each(gun, delegate (AttachmentMount m, int i, AttachmentMount.Mount x, float up)
                {
                    if (!p.Mounts.Contains(x.MountType.Pointer) || !Extras.Goes(p.Kind, up, x.IsThreaded)) return;
                    var places = new List<float>(); if (x.IsRail && x.RailSlots != null) foreach (var s in x.RailSlots) places.Add(s); if (places.Count == 0) places.Add(0);
                    var mid = x.Point != null ? x.Point.WorldPosition(m.transform) : m.transform.position; var along = (m.transform.rotation * (x.Point != null ? x.Point.localRotation : Quaternion.identity)) * Vector3.forward;
                    for (int c = 0; c < points; c++)
                        foreach (var s in places)
                        {
                            float r, z; if (!m.CanFit(a, i, c, s, false, out r)) continue;
                            z = Extras.Score(p.Kind, Vector3.Dot(mid + along * r - tr.position, tr.forward));
                            if (z > top) { top = z; best = m; slot = x; bi = i; bp = c; rail = r; }
                        }
                });
                if (best == null) return false;
                ok = a.DirectAttach(best, bi, bp, rail, false, 0f) && a.Attached;
                if (ok && slot.IsThreaded) Tighten(a, slot, tr);
                return ok;
            }
            catch (Exception e) { Plugin.L.LogWarning((object)("Attachments: " + p.Name + ": " + e.Message)); return ok; }
            finally { if (!ok && go != null) Object.Destroy(go); }
        }

        /// <summary>Screws it on all the way: of the two ends of the thread, the one closest to the gun.</summary>
        private static void Tighten(Attachment a, AttachmentMount.Mount slot, Transform gun)
        {
            a.AlignToMount(true); float loose = Vector3.Dot(a.transform.position - gun.position, gun.forward);
            a.SetThreaded(slot.ThreadTurns); a.AlignToMount(true);
            if (a.Attached && Vector3.Dot(a.transform.position - gun.position, gun.forward) > loose + 0.0005f) { a.SetThreaded(0f); a.AlignToMount(true); }
        }
    }

    public class AttachTicker : MonoBehaviour
    {
        private readonly Attacher _a = new Attacher();
        public AttachTicker(IntPtr p) : base(p) { }
        private void Update() { _a.Update(); }
    }
}

using System;
using System.Collections.Generic;
using System.Text.Json;

namespace GunBalance
{
    public enum Kind { None, Sight, Grip, Muzzle, Laser }
    

    /// <summary>"attachments": { "one": 30, "two": 15, "loot": true, "spawner": true }  one/two: of 100 guns, how many come with one and how many with two.</summary>
    public sealed class Extras
    {
        public float One, Two;
        public bool Loot = true, Spawner = true;
        public bool Any { get { return One + Two > 0 && (Loot || Spawner); } }

        public static Extras Read(JsonElement root, Action<string> warn)
        {
            var x = new Extras();
            JsonElement a;
            if (!root.TryGetProperty("attachments", out a) || a.ValueKind != JsonValueKind.Object) return x;
            x.One = Percent(a, "one", warn); x.Two = Percent(a, "two", warn);
            if (x.One + x.Two > 100) { warn("attachments: one and two are over 100 together, two is lowered"); x.Two = 100 - x.One; }
            x.Loot = Yes(a, "loot"); x.Spawner = Yes(a, "spawner");
            return x;
        }

        private static bool Yes(JsonElement a, string n) { JsonElement v; return !a.TryGetProperty(n, out v) || v.ValueKind != JsonValueKind.False; }

        private static float Percent(JsonElement a, string n, Action<string> warn)
        {
            JsonElement v; double d;
            if (!a.TryGetProperty(n, out v)) return 0;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out d) && d >= 0 && d <= 100) return (float)d;
            warn("attachments: " + n + " " + v.GetRawText() + " isn't a number from 0 to 100, taken as 0");
            return 0;
        }

        /// <summary>How many this gun gets: 0, 1 or 2.</summary>
        public int Roll(Random r)
        {
            double d = r.NextDouble() * 100;
            return d < Two ? 2 : d < Two + One ? 1 : 0;
        }

        /// <summary>The order in which kinds are tried: sights most often first, lasers least.</summary>
        public static List<Kind> Order(Random r)
        {
            var left = new List<KeyValuePair<Kind, int>> { new KeyValuePair<Kind, int>(Kind.Sight, 40), new KeyValuePair<Kind, int>(Kind.Grip, 25), new KeyValuePair<Kind, int>(Kind.Muzzle, 20), new KeyValuePair<Kind, int>(Kind.Laser, 15) };
            var l = new List<Kind>();
            while (left.Count > 0)
            {
                int all = 0; foreach (var k in left) all += k.Value;
                int d = r.Next(all), i = 0;
                while (d >= left[i].Value) d -= left[i++].Value;
                l.Add(left[i].Key); left.RemoveAt(i);
            }
            return l;
        }

        /// <summary>What a game attachment is, by the name of its record. Loose iron sights, adapters, covers and thread protectors aren't used.</summary>
        public static Kind KindOf(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Contains("Airhorn") || name.Contains("ThreadProtector")) return Kind.None;
            if (name.StartsWith("Reflex_") || name.StartsWith("Scope_")) return Kind.Sight;
            if (name.StartsWith("Foregrip_")) return Kind.Grip;
            if (name.StartsWith("Suppressor_") || name.StartsWith("MuzzleDevice_")) return Kind.Muzzle;
            return name.StartsWith("Laser_") ? Kind.Laser : Kind.None;
        }

        /// <summary>What a pack's attachment is. Only parts for the game's own rails and threads: stocks, handguards and pistol grips have mounts of their own.</summary>
        public static Kind KindOfPack(string type, IEnumerable<string> mounts, string baseName)
        {
            bool any = false;
            if (mounts != null) foreach (var m in mounts) { any = true; if (m == null || !m.StartsWith("extref://footlong.base/", StringComparison.OrdinalIgnoreCase)) return Kind.None; }
            if (!any) return KindOf(baseName);
            switch ((type ?? "").Trim().ToLowerInvariant())
            {
                case "sight": return Kind.Sight;
                case "muzzle": return Kind.Muzzle;
                case "laserlight": case "laser": return Kind.Laser;
                case "decorative": return Kind.None;
                default: return KindOf(baseName);
            }
        }

        /// <summary>up: how much the rail faces the gun's top (1 = top, -1 = underneath, 0 = side).</summary>
        public static bool Goes(Kind k, float up, bool threaded)
        {
            switch (k)
            {
                case Kind.Sight: return !threaded && up > 0.7f;
                case Kind.Grip: return !threaded && up < -0.7f;
                case Kind.Laser: return !threaded && up < 0.7f;
                case Kind.Muzzle: return threaded;
                default: return false;
            }
        }

        /// <summary>Where on a rail it looks right; z is metres in front of the gun's origin. Highest wins.</summary>
        public static float Score(Kind k, float z) { return k == Kind.Sight ? -Math.Abs(z - 0.03f) : k == Kind.Grip ? -Math.Abs(z - 0.22f) : z; }
    }
}

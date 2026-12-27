using System;
using System.Collections.Generic;
using System.Text.Json;
using H3VR2Lib.Content;

namespace GunBalance
{
    public sealed class Row
    {
        public int? Meat, Mustard, Metal, Money, FromLevel;
        public float? Recoil, Accuracy;
        public string Rarity;
        public bool HasCost { get { return Meat.HasValue || Mustard.HasValue || Metal.HasValue || Money.HasValue; } }
    }

    /// <summary>balance.json: { "items": { "pack id/item id": { "meat": 400, "mustard": 0, "metal": 2000, "money": 2400, "recoil": 1.0, "accuracy": 1.2, "rarity": "rare", "fromLevel": 3 } } }
    /// A value that is left out stays as the pack or the game has it.</summary>
    public sealed class Balance
    {
        public readonly Dictionary<string, Row> Rows = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);

        public Extras Extras = new Extras();

        public static Balance Read(string json, Action<string> warn)
        {
            var b = new Balance();
            using (var d = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }))
            {
                b.Extras = Extras.Read(d.RootElement, warn);
                JsonElement items;
                if (!d.RootElement.TryGetProperty("items", out items)) { warn("balance.json has no \"items\""); return b; }
                foreach (var p in items.EnumerateObject())
                {
                    if (p.Value.ValueKind != JsonValueKind.Object) continue;
                    var r = new Row();
                    r.Meat = Int(p, "meat", warn); r.Mustard = Int(p, "mustard", warn); r.Metal = Int(p, "metal", warn); r.Money = Int(p, "money", warn);
                    r.FromLevel = Int(p, "fromLevel", warn);
                    r.Recoil = Num(p, "recoil", 0, 10, warn); r.Accuracy = Num(p, "accuracy", 0, 100, warn);
                    JsonElement s;
                    if (p.Value.TryGetProperty("rarity", out s) && s.ValueKind == JsonValueKind.String && s.GetString().Trim().Length > 0) r.Rarity = s.GetString().Trim();
                    b.Rows[p.Name] = r;
                }
            }
            return b;
        }

        private static float? Num(JsonProperty item, string name, float min, float max, Action<string> warn)
        {
            JsonElement v;
            double n;
            if (!item.Value.TryGetProperty(name, out v) || v.ValueKind == JsonValueKind.Null) return null;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out n) && n >= min && n <= max) return (float)n;
            warn(item.Name + ": " + name + " " + v.GetRawText() + " isn't a number from " + min + " to " + max + ", left as it was");
            return null;
        }

        private static int? Int(JsonProperty item, string name, Action<string> warn)
        {
            var n = Num(item, name, 0, 1000000, warn);
            return n.HasValue ? (int?)(int)Math.Round(n.Value) : null;
        }

        public Row Find(string pack, string item)
        {
            Row r;
            return Rows.TryGetValue(pack + "/" + item, out r) ? r : null;
        }

        /// <summary>The settings that H3VR2Lib itself applies: they only have to be in the item before it is made.</summary>
        public bool ApplyDef(string pack, CustomItemDef def)
        {
            var r = Find(pack, def.Id);
            if (r == null || !r.Recoil.HasValue && !r.Accuracy.HasValue && r.Rarity == null && !r.FromLevel.HasValue) return false;
            if (r.Recoil.HasValue || r.Accuracy.HasValue)
            {
                if (def.Settings == null) def.Settings = new GunSettings();
                if (r.Recoil.HasValue) def.Settings.Recoil = r.Recoil;
                if (r.Accuracy.HasValue) def.Settings.Inaccuracy = r.Accuracy;
            }
            if (r.Rarity != null || r.FromLevel.HasValue)
            {
                if (def.Loot == null) def.Loot = new LootDef();
                if (r.Rarity != null) def.Loot.Rarity = r.Rarity;
                if (r.FromLevel.HasValue) def.Loot.FromLevel = r.FromLevel.Value;
            }
            return true;
        }
    }
}

using System;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Footlong.Content;
using H3VR2Lib.Content;
using UnityEngine;

[assembly: AssemblyVersion("1.1.0.0")]

namespace GunBalance
{
    /// <summary>Your own cost, recoil, accuracy and loot rarity for custom (.mustard) items, and a chance of attachments on new guns, from H3Loader/balance.json. The packs stay as they are.</summary>
    [BepInPlugin("gunbalance", "Gun Balance", "1.1.0")]
    [BepInDependency("h3vr2lib")]
    public class Plugin : BasePlugin
    {
        internal static ManualLogSource L;
        internal static Balance B;

        public override void Load()
        {
            L = Log;
            string file = Path.Combine(Application.persistentDataPath, "H3Loader", "balance.json");
            if (!File.Exists(file)) { L.LogInfo((object)("No " + file + ": nothing to change.")); return; }
            try { B = Balance.Read(File.ReadAllText(file), delegate (string s) { L.LogWarning((object)s); }); }
            catch (Exception e) { L.LogError((object)("balance.json can't be read, nothing is changed: " + e.Message)); return; }

            // H3VR2Lib has read the packs by now (it loads first) and turns them into items later on, so this is in time.
            int n = 0;
            foreach (var pack in MustardPacks.Packs)
                foreach (var def in pack.Items)
                    try { if (B.ApplyDef(pack.Id, def)) n++; }
                    catch (Exception e) { L.LogWarning((object)(pack.Id + "/" + def.Id + ": " + e.Message)); }
            L.LogInfo((object)("Recoil, accuracy or rarity set on " + n + " items."));
            AddComponent<Ticker>();
            if (B.Extras.Any)
                try { Attacher.Hook(); AddComponent<AttachTicker>(); L.LogInfo((object)("Attachments: " + B.Extras.One + " % of new guns come with one, " + B.Extras.Two + " % with two.")); }
                catch (Exception e) { L.LogError((object)("Attachments are off: " + e.Message)); }
        }
    }

    /// <summary>Costs belong to the game's own item records, which exist once the items are registered.</summary>
    public class Ticker : MonoBehaviour
    {
        private float _next;
        private int _done;

        public Ticker(IntPtr p) : base(p) { }

        private void Update()
        {
            if (Time.realtimeSinceStartup < _next) return;
            _next = Time.realtimeSinceStartup + 1f;
            if (!CustomItems.Registered || CustomItems.Entries.Count == _done) return;
            int n = 0;
            for (; _done < CustomItems.Entries.Count; _done++)
            {
                var e = CustomItems.Entries[_done];
                try { if (SetCost(e)) n++; }
                catch (Exception x) { Plugin.L.LogWarning((object)(e.RefId + ": cost: " + x.Message)); }
            }
            Plugin.L.LogInfo((object)("Cost set on " + n + " items."));
        }

        private static bool SetCost(CustomEntry e)
        {
            var row = Plugin.B.Find(e.Pack.Id, e.Def.Id);
            if (row == null || !row.HasCost || e.Item == null || !string.IsNullOrEmpty(e.Error)) return false;
            // the record is this item's own copy, so the game gun it is based on keeps its cost
            bool any = false;
            var v = ItemProps.Prop<ItemVendableDef>(e.Item);
            if (v != null)
            {
                if (row.Meat.HasValue) { v._meat = row.Meat.Value; any = true; }
                if (row.Mustard.HasValue) { v._mustard = row.Mustard.Value; any = true; }
                if (row.Metal.HasValue) { v._metal = row.Metal.Value; any = true; }
            }
            var s = ItemProps.Prop<ItemSellableDef>(e.Item);
            if (s != null && row.Money.HasValue) { s._price = row.Money.Value; any = true; }
            if (!any) Plugin.L.LogWarning((object)(e.RefId + ": the item it is based on has no cost to change"));
            return any;
        }
    }
}

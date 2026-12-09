using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using Overhaul.Utility;
using UnityEngine;

namespace Overhaul.Currency
{
    // Wallet: coins and mystic powder are no longer inventory items. Picked up, taken from a chest or received from a trader,
    // they go straight into int64 counters saved in the character's custom data (Overhaul.Wallet). Items of these kinds only
    // still exist on the ground, in chests (converted when taken) and when a player withdraws some to give them away.
    // Everything that counts or removes them from the player's inventory by name (recipes, traders, Overhaul storage)
    // sees the counters through the Inventory patches below. On death the counters move into the tombstone.
    internal static class Wallet
    {
        internal sealed class Kind
        {
            internal string ID, Prefab, SharedName;
            internal ItemDrop Drop => ObjectDB.instance ? ObjectDB.instance.GetItemPrefab(Prefab)?.GetComponent<ItemDrop>() : null;
            internal Sprite Icon => Drop ? Drop.m_itemData.GetIcon() : null;
        }

        // Display and save order. New currencies: add a line (the ID is the save key, never rename it).
        internal static readonly Kind[] Kinds =
        {
            new Kind { ID = "Coins", Prefab = "Coins", SharedName = "$item_coins" },
            new Kind { ID = "MysticPowder", Prefab = Rarity.MysticPowder.Name, SharedName = "$overhaul_mystic_powder" },
        };

        const string SaveKey = "Overhaul.Wallet", TombKey = "Overhaul.Wallet", DropKey = "Overhaul.WalletDrop";
        internal const float OwnPickupDelay = 5f;
        internal static event Action Changed;

        internal static Kind ByName(string sharedName) => sharedName == null ? null : Kinds.FirstOrDefault(k => k.SharedName == sharedName);
        internal static Kind ByID(string id) => Kinds.FirstOrDefault(k => k.ID == id);
        internal static Kind Of(ItemDrop.ItemData item) => item?.m_shared == null ? null : ByName(item.m_shared.m_name);

        static string cachedText; static Dictionary<string, long> cached = new Dictionary<string, long>();
        static Dictionary<string, long> Parse(string text)
        {
            var values = new Dictionary<string, long>();
            if (string.IsNullOrEmpty(text)) return values;
            foreach (var part in text.Split(';'))
            {
                int colon = part.IndexOf(':');
                if (colon > 0 && long.TryParse(part.Substring(colon + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) && v > 0) values[part.Substring(0, colon)] = v;
            }
            return values;
        }
        static string Format(Dictionary<string, long> values) => string.Join(";", values.Where(v => v.Value > 0).Select(v => v.Key + ":" + v.Value.ToString(CultureInfo.InvariantCulture)));

        static Dictionary<string, long> Read(Player player)
        {
            if (!player) return new Dictionary<string, long>();
            player.m_customData.TryGetValue(SaveKey, out string text);
            if (text != cachedText) { cachedText = text; cached = Parse(text); }
            return cached;
        }
        static void Write(Player player, Dictionary<string, long> values)
        {
            string text = Format(values);
            if (string.IsNullOrEmpty(text)) player.m_customData.Remove(SaveKey); else player.m_customData[SaveKey] = text;
            // The cache is set to what was just written (a missing key and an emptied cache must never look alike).
            cachedText = string.IsNullOrEmpty(text) ? null : text; cached = Parse(text); Changed?.Invoke();
        }

        internal static long Get(Kind kind, Player player = null) => kind != null && Read(player ?? Player.m_localPlayer).TryGetValue(kind.ID, out long v) ? v : 0;

        internal static void Add(Kind kind, long amount, Player player = null)
        {
            player = player ?? Player.m_localPlayer; if (kind == null || amount <= 0 || !player) return;
            var values = new Dictionary<string, long>(Read(player));
            values.TryGetValue(kind.ID, out long v);
            values[kind.ID] = v > long.MaxValue - amount ? long.MaxValue : v + amount;
            Write(player, values);
        }

        internal static bool Spend(Kind kind, long amount, Player player = null)
        {
            player = player ?? Player.m_localPlayer; if (kind == null || amount < 0 || !player) return false;
            var values = new Dictionary<string, long>(Read(player));
            values.TryGetValue(kind.ID, out long v); if (v < amount) return false;
            values[kind.ID] = v - amount; Write(player, values);
            return true;
        }

        static bool Local(Inventory inventory) => inventory != null && Player.m_localPlayer && Player.m_localPlayer.GetInventory() == inventory;

        // Withdraw as items: dropped at the player's feet in normal stacks, ignored by the same player for a few seconds
        // (otherwise they would come straight back) so they can be left for someone else.
        internal static long Withdraw(Kind kind, long amount)
        {
            var player = Player.m_localPlayer; var drop = kind?.Drop;
            if (!player || !drop || amount <= 0) return 0;
            amount = Math.Min(amount, Get(kind)); if (amount <= 0 || !Spend(kind, amount)) return 0;
            int max = Math.Max(1, drop.m_itemData.m_shared.m_maxStackSize);
            long left = amount; float now = (float)ZNet.instance.GetTimeSeconds();
            while (left > 0)
            {
                int stack = (int)Math.Min(left, max); left -= stack;
                var position = player.transform.position + player.transform.forward * .7f + Vector3.up * .6f + UnityEngine.Random.insideUnitSphere * .25f;
                var go = UnityEngine.Object.Instantiate(drop.gameObject, position, Quaternion.Euler(0, UnityEngine.Random.Range(0, 360f), 0));
                var item = go.GetComponent<ItemDrop>(); item.SetStack(stack);
                item.m_nview?.GetZDO()?.Set(DropKey, player.GetPlayerID().ToString(CultureInfo.InvariantCulture) + "|" + now.ToString("R", CultureInfo.InvariantCulture));
            }
            return amount;
        }

        static bool OwnFreshDrop(ItemDrop drop)
        {
            var player = Player.m_localPlayer; var zdo = drop && drop.m_nview ? drop.m_nview.GetZDO() : null;
            string mark = zdo?.GetString(DropKey, ""); if (string.IsNullOrEmpty(mark) || !player) return false;
            var parts = mark.Split('|');
            return parts.Length == 2 && parts[0] == player.GetPlayerID().ToString(CultureInfo.InvariantCulture)
                && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float at)
                && ZNet.instance.GetTimeSeconds() - at < OwnPickupDelay;
        }

        // --- Inventory: currency items never stay in the player's inventory ---

        [HarmonyPatch(typeof(Inventory), nameof(Inventory.AddItem), typeof(ItemDrop.ItemData))]
        private static class AddPicked
        {
            // Pickups land here: credited even with a full bag.
            private static bool Prefix(Inventory __instance, ItemDrop.ItemData item, ref bool __result)
            {
                var kind = Of(item); if (kind == null || !Local(__instance)) return true;
                Add(kind, item.m_stack); __result = true; return false;
            }
        }

        [HarmonyPatch(typeof(Inventory), nameof(Inventory.AddItem), typeof(string), typeof(int), typeof(int), typeof(int), typeof(long), typeof(string), typeof(Vector2i), typeof(bool), typeof(bool), typeof(bool))]
        private static class AddByName
        {
            // Traders paying a sale, commands, rewards.
            private static bool Prefix(Inventory __instance, string name, int stack, ref ItemDrop.ItemData __result)
            {
                if (!Local(__instance) || stack <= 0) return true;
                var kind = Kinds.FirstOrDefault(k => k.Prefab == name); var drop = kind?.Drop; if (!drop) return true;
                Add(kind, stack); __result = drop.m_itemData.Clone(); __result.m_stack = stack; return false;
            }
        }

        [HarmonyPatch(typeof(Inventory), nameof(Inventory.CanAddItem), typeof(ItemDrop.ItemData), typeof(int))]
        private static class CanAdd
        {
            private static void Postfix(Inventory __instance, ItemDrop.ItemData item, ref bool __result) { if (!__result && Of(item) != null && Local(__instance)) __result = true; }
        }

        [HarmonyPatch(typeof(Inventory), "Changed")]
        private static class Sweep
        {
            static bool busy;
            // Anything that slipped in by another path (chest transfers, drag and drop, old saves) is moved into the wallet.
            private static void Postfix(Inventory __instance)
            {
                if (busy || !Local(__instance)) return;
                var found = __instance.m_inventory.Where(i => Of(i) != null).ToList(); if (found.Count == 0) return;
                busy = true;
                try { foreach (var item in found) { __instance.m_inventory.Remove(item); Add(Of(item), item.m_stack); } __instance.Changed(); }
                finally { busy = false; }
            }
        }

        [HarmonyPatch(typeof(Inventory), nameof(Inventory.CountItems))]
        private static class Count
        {
            private static void Postfix(Inventory __instance, string name, ref int __result)
            {
                var kind = ByName(name); if (kind == null || !Local(__instance)) return;
                __result = (int)Math.Min(int.MaxValue, __result + Get(kind));
            }
        }

        [HarmonyPatch(typeof(Inventory), nameof(Inventory.HaveItem), typeof(string), typeof(bool))]
        private static class Have
        {
            private static void Postfix(Inventory __instance, string name, ref bool __result) { if (!__result && Local(__instance) && Get(ByName(name)) > 0) __result = true; }
        }

        [HarmonyPatch(typeof(Inventory), nameof(Inventory.RemoveItem), typeof(string), typeof(int), typeof(int), typeof(bool))]
        private static class RemoveByName
        {
            // Recipes and purchases: paid from the wallet.
            private static bool Prefix(Inventory __instance, string name, int amount)
            {
                var kind = ByName(name); if (kind == null || !Local(__instance)) return true;
                Spend(kind, Math.Min(amount, Get(kind))); return false;
            }
        }

        [HarmonyPatch(typeof(ItemDrop), nameof(ItemDrop.CanPickup))]
        private static class FreshDrop
        {
            private static void Postfix(ItemDrop __instance, ref bool __result) { if (__result && Of(__instance.m_itemData) != null && OwnFreshDrop(__instance)) __result = false; }
        }

        // --- Death: the wallet goes into the tombstone, whoever opens it takes it ---

        [HarmonyPatch(typeof(Player), nameof(Player.CreateTombStone))]
        private static class Death
        {
            // Native code makes no tombstone for an empty bag: one is made for the money alone.
            private static void Prefix(Player __instance)
            {
                if (__instance != Player.m_localPlayer || __instance.GetInventory().NrOfItems() > 0 || ZoneSystem.instance.GetGlobalKey(GlobalKeys.DeathKeepInventory)) return;
                if (!Kinds.Any(k => Get(k, __instance) > 0)) return;
                var go = UnityEngine.Object.Instantiate(__instance.m_tombstone, __instance.GetCenterPoint(), __instance.transform.rotation);
                var profile = Game.instance.GetPlayerProfile();
                go.GetComponent<TombStone>().Setup(profile.GetName(), profile.GetPlayerID());
            }
        }

        [HarmonyPatch(typeof(TombStone), nameof(TombStone.Setup))]
        private static class TombSetup
        {
            private static void Postfix(TombStone __instance)
            {
                var player = Player.m_localPlayer; var zdo = __instance.m_nview?.GetZDO(); if (!player || zdo == null) return;
                if (ZoneSystem.instance.GetGlobalKey(GlobalKeys.DeathKeepInventory)) return;
                var values = new Dictionary<string, long>(Read(player)); if (values.Count == 0) return;
                zdo.Set(TombKey, Format(values)); Write(player, new Dictionary<string, long>());
            }
        }

        const string TombRpc = "Overhaul_TombWallet", TombGiveRpc = "Overhaul_TombWalletGive";

        [HarmonyPatch(typeof(TombStone), "Awake")]
        private static class TombAwake
        {
            private static void Postfix(TombStone __instance)
            {
                var view = __instance.m_nview; if (!view || !view.IsValid()) return;
                // Owner side: hands the whole content to the requester once, then clears it.
                view.Register(TombRpc, sender =>
                {
                    if (!view.IsOwner()) return; var zdo = view.GetZDO(); string text = zdo.GetString(TombKey, "");
                    if (string.IsNullOrEmpty(text)) return; zdo.Set(TombKey, "");
                    view.InvokeRPC(sender, TombGiveRpc, text);
                });
                view.Register<string>(TombGiveRpc, (sender, text) =>
                {
                    foreach (var v in Parse(text)) Add(ByID(v.Key), v.Value);
                    if (Player.m_localPlayer) Player.m_localPlayer.Message(MessageHud.MessageType.TopLeft, string.Join("  ", Parse(text).Where(v => ByID(v.Key) != null).Select(v => ByID(v.Key).SharedName + " +" + v.Value.ToString("N0"))));
                });
            }
        }

        [HarmonyPatch(typeof(TombStone), nameof(TombStone.Interact))]
        private static class TombOpen
        {
            private static bool Prefix(TombStone __instance, bool hold, ref bool __result)
            {
                var view = __instance.m_nview; if (hold || !view || !view.IsValid() || string.IsNullOrEmpty(view.GetZDO().GetString(TombKey, ""))) return true;
                view.InvokeRPC(TombRpc);
                if (__instance.m_container.GetInventory().NrOfItems() > 0) return true;
                __result = true; return false;
            }
        }

        [HarmonyPatch(typeof(TombStone), "UpdateDespawn")]
        private static class TombKeep
        {
            // A tombstone still holding money stays until it is taken.
            private static bool Prefix(TombStone __instance)
            {
                var view = __instance.m_nview;
                return !(view && view.IsValid() && view.IsOwner() && !string.IsNullOrEmpty(view.GetZDO().GetString(TombKey, "")) && __instance.m_container.GetInventory().NrOfItems() <= 0);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Jotunn.Managers;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Overhaul.Currency
{
    // The decorative treasure chest (piece_chest_treasure) stores wallet money. Its balances live in the chest's ZDO in the
    // wallet format, so they are shared and saved with the world. Anyone can look inside; only the player who built it can
    // deposit or take. Deposits and withdrawals are RPCs to the ZDO owner, which checks the balance, so two players can't
    // take the same money. Window: prefab TreasureChestWallet (OverhaulLab TreasureChestWindowAuthoring, bundle stationwindows),
    // opened with the inventory and placed beside the bag like the device windows.
    internal sealed class TreasureChest : MonoBehaviour, Hoverable, Interactable
    {
        internal const string PrefabName = "piece_chest_treasure";
        const string BalanceKey = "Overhaul.ChestWallet", OwnerNameKey = "Overhaul.ChestOwner";
        const string DepositRpc = "Overhaul_ChestDeposit", WithdrawRpc = "Overhaul_ChestWithdraw", GiveRpc = "Overhaul_ChestGive";

        ZNetView view; Piece piece;

        internal static void Initialize() { PrefabManager.OnVanillaPrefabsAvailable -= Register; PrefabManager.OnVanillaPrefabsAvailable += Register; }
        internal static void Shutdown() { PrefabManager.OnVanillaPrefabsAvailable -= Register; Window.Close(); }

        static void Register()
        {
            var prefab = PrefabManager.Instance.GetPrefab(PrefabName);
            if (prefab && !prefab.GetComponent<TreasureChest>()) prefab.AddComponent<TreasureChest>();
        }

        void Awake()
        {
            view = GetComponent<ZNetView>(); piece = GetComponent<Piece>();
            if (!view || !view.IsValid()) return;
            view.Register<string, long>(DepositRpc, (sender, id, amount) => { if (view.IsOwner() && amount > 0 && Wallet.ByID(id) != null) Change(id, amount); });
            view.Register<string, long>(WithdrawRpc, (sender, id, amount) =>
            {
                if (!view.IsOwner() || amount <= 0) return;
                long taken = Math.Min(amount, Balance(id)); if (taken <= 0) return;
                Change(id, -taken); view.InvokeRPC(sender, GiveRpc, id, taken);
            });
            view.Register<string, long>(GiveRpc, (sender, id, amount) => Wallet.Add(Wallet.ByID(id), amount));
        }

        internal long Balance(string id)
        {
            var zdo = view && view.IsValid() ? view.GetZDO() : null; if (zdo == null) return 0;
            foreach (var part in zdo.GetString(BalanceKey, "").Split(';'))
            {
                int colon = part.IndexOf(':');
                if (colon > 0 && part.Substring(0, colon) == id && long.TryParse(part.Substring(colon + 1), out long v)) return v;
            }
            return 0;
        }

        void Change(string id, long delta)
        {
            var values = Wallet.Kinds.ToDictionary(k => k.ID, k => Balance(k.ID));
            values.TryGetValue(id, out long v);
            values[id] = delta > 0 && v > long.MaxValue - delta ? long.MaxValue : Math.Max(0, v + delta);
            view.GetZDO().Set(BalanceKey, string.Join(";", values.Where(p => p.Value > 0).Select(p => p.Key + ":" + p.Value)));
        }

        internal bool IsMine => piece && Player.m_localPlayer && piece.GetCreator() == Player.m_localPlayer.GetPlayerID();
        internal string OwnerName => view && view.IsValid() ? view.GetZDO().GetString(OwnerNameKey, "") : "";

        internal void Deposit(Wallet.Kind kind, long amount)
        {
            amount = Math.Min(amount, Wallet.Get(kind)); if (!IsMine || amount <= 0 || !Wallet.Spend(kind, amount)) return;
            view.InvokeRPC(DepositRpc, kind.ID, amount);
        }

        internal void Withdraw(Wallet.Kind kind, long amount) { if (IsMine && amount > 0) view.InvokeRPC(WithdrawRpc, kind.ID, amount); }

        public string GetHoverText() => Localization.instance.Localize("$overhaul_treasure_chest" + (OwnerName.Length > 0 ? " (" + OwnerName + ")" : "") + "\n[<color=yellow><b>$KEY_Use</b></color>] $piece_container_open");
        public string GetHoverName() => Localization.instance.Localize("$overhaul_treasure_chest");
        public bool Interact(Humanoid user, bool hold, bool alt) { if (hold || user != Player.m_localPlayer) return false; Window.Open(this); return true; }
        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;
        public float GetHoverOffset() => 0f;

        // The builder's name, kept for the window title (the piece only stores the builder's id).
        [HarmonyPatch(typeof(Piece), nameof(Piece.SetCreator))]
        private static class Builder
        {
            private static void Postfix(Piece __instance)
            {
                if (!__instance.GetComponent<TreasureChest>() || !Player.m_localPlayer || !__instance.m_nview || !__instance.m_nview.IsValid()) return;
                __instance.m_nview.GetZDO().Set(OwnerNameKey, Player.m_localPlayer.GetPlayerName());
            }
        }

        internal static class Window
        {
            static GameObject panel; static TreasureChest chest;
            static readonly Dictionary<Wallet.Kind, Transform> rows = new Dictionary<Wallet.Kind, Transform>();
            static TMP_InputField amount;

            internal static void Open(TreasureChest target)
            {
                var gui = InventoryGui.instance; if (!gui || !target) return;
                Close(); chest = target;
                gui.Show(null);
                panel = UnityEngine.Object.Instantiate(Storage.DeviceWindow.Prefab("TreasureChestWallet"), gui.m_player.parent, false);
                var rect = (RectTransform)panel.transform; var bag = gui.m_player;
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
                var corners = new Vector3[4]; bag.GetWorldCorners(corners);
                var topRight = rect.parent.InverseTransformPoint(corners[2]);
                var parent = (RectTransform)rect.parent;
                rect.localPosition = new Vector3(topRight.x + 18f, parent.rect.center.y + rect.sizeDelta.y / 2f, 0);
                foreach (var text in panel.GetComponentsInChildren<TMP_Text>(true)) text.text = Localization.instance.Localize(text.text);
                panel.transform.Find("Owner").GetComponent<TMP_Text>().text = chest.OwnerName;
                amount = panel.transform.Find("Amount").GetComponent<TMP_InputField>();
                var rowsRoot = panel.transform.Find("Rows"); var template = rowsRoot.Find("Row"); template.gameObject.SetActive(false);
                float height = ((RectTransform)template).sizeDelta.y; int i = 0;
                rows.Clear();
                foreach (var kind in Wallet.Kinds)
                {
                    var row = UnityEngine.Object.Instantiate(template.gameObject, rowsRoot, false).transform; row.gameObject.SetActive(true);
                    ((RectTransform)row).anchoredPosition = new Vector2(0, -height * i++);
                    row.Find("Icon").GetComponent<Image>().sprite = kind.Icon;
                    var k = kind;
                    Click(row.Find("Deposit"), () => chest.Deposit(k, Requested(k, true)));
                    Click(row.Find("Withdraw"), () => chest.Withdraw(k, Requested(k, false)));
                    rows[kind] = row;
                }
                Click(panel.transform.Find("Buttons/TakeAll"), () => { foreach (var k in Wallet.Kinds) chest.Withdraw(k, chest.Balance(k.ID)); });
                Click(panel.transform.Find("Buttons/DepositAll"), () => { foreach (var k in Wallet.Kinds) chest.Deposit(k, Wallet.Get(k)); });
                Click(panel.transform.Find("Buttons/Close"), () => InventoryGui.instance?.Hide());
                bool mine = chest.IsMine;
                foreach (var n in new[] { "AmountLabel", "Amount", "MineHeader", "Buttons/TakeAll", "Buttons/DepositAll" }) panel.transform.Find(n).gameObject.SetActive(mine);
                panel.transform.Find("Locked").gameObject.SetActive(!mine);
                foreach (var row in rows.Values) foreach (var n in new[] { "Mine", "Deposit", "Withdraw" }) row.Find(n).gameObject.SetActive(mine);
                panel.AddComponent<Updater>();
                Refresh();
            }

            static void Click(Transform node, Action action)
            {
                var button = node.GetComponent<Button>(); button.onClick = new Button.ButtonClickedEvent(); button.onClick.AddListener(() => action());
            }

            // The typed amount, or everything there is when the field is empty.
            static long Requested(Wallet.Kind kind, bool deposit)
            {
                long all = deposit ? Wallet.Get(kind) : chest.Balance(kind.ID);
                return amount && long.TryParse(amount.text, out long v) && v > 0 ? Math.Min(v, all) : all;
            }

            static void Refresh()
            {
                if (!panel || !chest) return;
                foreach (var pair in rows)
                {
                    pair.Value.Find("Mine").GetComponent<TMP_Text>().text = WalletStrip.Amount(Wallet.Get(pair.Key));
                    pair.Value.Find("Chest").GetComponent<TMP_Text>().text = WalletStrip.Amount(chest.Balance(pair.Key.ID));
                }
            }

            internal static void Close() { if (panel) UnityEngine.Object.Destroy(panel); panel = null; chest = null; rows.Clear(); }

            sealed class Updater : MonoBehaviour
            {
                float next;
                void Update()
                {
                    var player = Player.m_localPlayer;
                    if (!chest || !player || Vector3.Distance(player.transform.position, chest.transform.position) > 6f) { InventoryGui.instance?.Hide(); return; }
                    if (Time.time >= next) { next = Time.time + .2f; Refresh(); }
                }
            }

            [HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.Hide))]
            private static class Hidden { private static void Postfix() => Close(); }
        }
    }
}

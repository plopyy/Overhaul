using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Overhaul.Currency
{
    // Wallet in the bag's footer (prefab Inventory_screen root/Player/Wallet, OverhaulLab CurrencyStripAuthoring): one entry per
    // currency cloned from Content/Entry between the two halves of the footer line. A click opens the inventory's split dialog to
    // choose an amount, dropped as items at the player's feet (Wallet.Withdraw) so it can be given to someone else.
    internal static class WalletStrip
    {
        static readonly Dictionary<Wallet.Kind, GameObject> entries = new Dictionary<Wallet.Kind, GameObject>();
        static Transform content;
        static Wallet.Kind pending;
        static readonly NumberFormatInfo Groups = new NumberFormatInfo { NumberGroupSeparator = " ", NumberDecimalDigits = 0 };

        internal static string Amount(long value) => value.ToString("N0", Groups);

        static bool Build()
        {
            var gui = InventoryGui.instance; if (!gui || !gui.m_player) return false;
            var found = gui.m_player.Find("Wallet/Content");
            if (found == content && content) return true;
            entries.Clear(); content = found; if (!content) return false;
            var template = content.Find("Entry"); var right = content.Find("LineRight"); if (!template || !right) { content = null; return false; }
            template.gameObject.SetActive(false);
            foreach (var kind in Wallet.Kinds)
            {
                var entry = UnityEngine.Object.Instantiate(template.gameObject, content, false); entry.name = "Entry " + kind.ID;
                entry.transform.SetSiblingIndex(right.GetSiblingIndex());
                var k = kind; entry.GetComponent<Button>().onClick.AddListener(() => Open(k));
                entries[kind] = entry;
            }
            return true;
        }

        static void Refresh()
        {
            if (!Build()) return;
            foreach (var pair in entries)
            {
                long value = Wallet.Get(pair.Key);
                var icon = pair.Value.transform.Find("Icon").GetComponent<Image>(); if (!icon.sprite) icon.sprite = pair.Key.Icon;
                pair.Value.transform.Find("Amount").GetComponent<TMP_Text>().text = Amount(value);
                var tip = pair.Value.GetComponent<UITooltip>();
                if (tip) { tip.m_topic = pair.Key.SharedName; tip.m_text = Localization.instance.Localize("$overhaul_wallet_withdraw_hint"); }
                pair.Value.SetActive(true);
            }
        }

        static void Open(Wallet.Kind kind)
        {
            var gui = InventoryGui.instance; long balance = Wallet.Get(kind);
            if (!gui || balance <= 0 || gui.m_splitDialog.IsActive) return;
            pending = kind;
            var dialog = gui.m_splitDialog;
            dialog.UpdateLimits((int)Math.Min(int.MaxValue, balance), false);
            dialog.UpdateIcon(kind.Icon, Localization.instance.Localize(kind.SharedName));
            dialog.SplitAccepted += Accepted; dialog.SplitCanceled += Canceled;
            dialog.SetActive(true);
        }

        static void Close()
        {
            var gui = InventoryGui.instance; pending = null; if (!gui) return;
            gui.m_splitDialog.SplitAccepted -= Accepted; gui.m_splitDialog.SplitCanceled -= Canceled;
            gui.m_splitDialog.SetActive(false);
        }

        static void Accepted()
        {
            var gui = InventoryGui.instance; var kind = pending;
            long amount = gui ? (long)gui.m_splitDialog.m_splitSlider.value : 0;
            Close();
            if (kind != null && amount > 0) Wallet.Withdraw(kind, amount);
        }

        static void Canceled() => Close();

        internal static void Initialize() { Wallet.Changed += Refresh; }
        internal static void Shutdown() { Wallet.Changed -= Refresh; entries.Clear(); content = null; }

        [HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.Show))]
        private static class Shown { private static void Postfix() => Refresh(); }

        // Native splits (and Escape closing the dialog) must never reach the withdraw handlers.
        [HarmonyPatch(typeof(InventoryGui), "ShowSplitDialog")]
        private static class NativeSplit { private static void Prefix() { if (pending != null) Close(); } }

        [HarmonyPatch(typeof(InventoryGui), "OnSplitCancel")]
        private static class NativeCancel { private static void Prefix() { if (pending != null) Close(); } }
    }
}

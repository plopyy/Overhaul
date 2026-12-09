using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Overhaul.Endgame
{
    // The threat gauge on the HUD: the war horn (OverhaulLab ThreatGaugeAuthoring, prefab ThreatGauge in the stationwindows
    // bundle), right next to the left edge of the minimap, shown only while the gauge isn't empty. The blood follows the
    // points smoothly and beats; full, the horn sounds: waves come out of the bell and the blood beats harder.
    internal sealed class ThreatHud : MonoBehaviour
    {
        RectTransform rect; Image blood; RectTransform waves; Image wavesImage; TMP_Text value;
        float shown; Vector2 wavesHome;

        [HarmonyPatch(typeof(Hud), "Awake")]
        private static class Install
        {
            private static void Postfix(Hud __instance)
            {
                var prefab = Storage.DeviceWindow.Prefab("ThreatGauge"); if (!prefab) return;
                var go = Instantiate(prefab, __instance.m_rootObject.transform, false);
                foreach (var text in go.GetComponentsInChildren<TMP_Text>(true)) if (text.text.Contains("$")) text.text = Localization.instance.Localize(text.text);
                go.AddComponent<ThreatHud>();
            }
        }

        void Awake()
        {
            rect = (RectTransform)transform;
            blood = transform.Find("Horn/Blood").GetComponent<Image>();
            waves = (RectTransform)transform.Find("Horn/Waves"); wavesImage = waves.GetComponent<Image>(); wavesHome = waves.anchoredPosition;
            value = transform.Find("Value").GetComponent<TMP_Text>();
            Threat.Changed += Refresh; Refresh();
        }

        void OnDestroy() => Threat.Changed -= Refresh;

        void Refresh()
        {
            bool visible = Threat.Points > 0 && Threat.Max > 0;
            foreach (Transform child in transform) child.gameObject.SetActive(visible);
            if (visible) value.text = Threat.Points + " / " + Threat.Max;
        }

        // Heartbeat like the mock-up: two quick beats, then rest.
        static float Beat(float t)
        {
            t = t % 1.4f / 1.4f;
            if (t < .12f) return t / .12f; if (t < .24f) return 1 - (t - .12f) / .12f;
            if (t < .36f) return .6f * (t - .24f) / .12f; if (t < .5f) return .6f * (1 - (t - .36f) / .14f);
            return 0;
        }

        void LateUpdate()
        {
            var map = Minimap.instance ? Minimap.instance.m_smallRoot : null;
            if (map && map.activeInHierarchy)
            {
                // Right edge 10 px left of the minimap, tops aligned.
                var corners = new Vector3[4]; ((RectTransform)map.transform).GetWorldCorners(corners);
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1, 1);
                rect.position = new Vector3(corners[1].x, corners[1].y, rect.position.z);
                rect.anchoredPosition += new Vector2(-10, 0);
            }
            if (Threat.Max <= 0) return;
            float target = Mathf.Clamp01((float)Threat.Points / Threat.Max);
            shown = Mathf.MoveTowards(shown, target, Time.deltaTime * .8f);
            blood.fillAmount = shown;
            bool full = target >= 1f;
            float beat = Beat(Time.time) * (full ? 1f : .5f);
            blood.color = Color.Lerp(new Color(.82f, .82f, .82f), Color.white, beat);
            waves.gameObject.SetActive(full && Threat.Points > 0);
            if (full)
            {
                float x = Time.time % 1f;
                waves.anchoredPosition = wavesHome + new Vector2(14f * x, 0);
                wavesImage.color = new Color(1, 1, 1, x < .2f ? x / .2f : 1 - (x - .2f) / .8f);
            }
        }
    }
}

using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ONI_Together.UI;

public class UIBanner
{
    private static GameObject _banner;
    private static TextMeshProUGUI _label;

    public static void ShowBanner(string text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        if (_banner == null)
        {
            var canvas = GameScreenManager.Instance != null
                ? GameScreenManager.Instance.ssOverlayCanvas
                : null;
            if (canvas == null)
                return;

            _banner = new GameObject("MP_UIBanner", typeof(RectTransform));
            _banner.transform.SetParent(canvas.transform, false);
            _banner.layer = LayerMask.NameToLayer("UI");

            var rect = _banner.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 1f);
            rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -72f);
            rect.sizeDelta = new Vector2(360f, 32f);

            var background = _banner.AddComponent<Image>();
            background.color = new Color(0f, 0f, 0f, 0.55f);
            background.raycastTarget = false;

            var labelGo = new GameObject("Label", typeof(RectTransform));
            labelGo.transform.SetParent(_banner.transform, false);

            var labelRect = labelGo.GetComponent<RectTransform>();
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(12f, 4f);
            labelRect.offsetMax = new Vector2(-12f, -4f);

            _label = labelGo.AddComponent<TextMeshProUGUI>();
            _label.font = Localization.FontAsset;
            _label.fontSize = 16f;
            _label.alignment = TextAlignmentOptions.Center;
            _label.color = new Color(1f, 0.85f, 0.3f, 1f);
            _label.textWrappingMode = TextWrappingModes.NoWrap;
            _label.raycastTarget = false;
        }

        _label.text = text;
        _banner.SetActive(true);
    }

    public static void HideBanner()
    {
        if (_banner != null)
            _banner.SetActive(false);
    }
}

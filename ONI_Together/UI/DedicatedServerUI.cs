using System.Collections.Generic;
using TMPro;
using UI.lib;
using UI.lib.UIcmp;
using UnityEngine;
using UnityEngine.UI;

namespace ONI_Together.UI
{
	internal static class DedicatedServerUI
	{
		internal enum Kind { Primary, Normal, Quiet, Row, Danger, Selected }

		internal static readonly Color Window = Rgb(38, 41, 54);
		internal static readonly Color Side = Rgb(31, 33, 44);
		internal static readonly Color Card = Rgb(52, 56, 73);
		internal static readonly Color CardHover = Rgb(62, 67, 88);
		internal static readonly Color Field = Rgb(24, 26, 35);
		internal static readonly Color Pink = Rgb(127, 61, 94);
		internal static readonly Color PinkHover = Rgb(156, 78, 117);
		internal static readonly Color Red = Rgb(150, 54, 62);
		internal static readonly Color RedHover = Rgb(184, 70, 78);
		internal static readonly Color Green = Rgb(104, 196, 128);
		internal static readonly Color Warning = Rgb(232, 110, 110);
		internal static readonly Color Bright = Rgb(240, 240, 245);
		internal static readonly Color Dim = Rgb(164, 169, 188);

		private static Sprite _rounded, _circle;
		private static GameObject _label, _input;

		private static Color Rgb(int r, int g, int b) => new(r / 255f, g / 255f, b / 255f);

		private static Sprite Rounded => _rounded != null ? _rounded : _rounded = Draw(32, 9f);

		private static Sprite Circle => _circle != null ? _circle : _circle = Draw(32, 16f);

		private static Sprite Draw(int size, float radius)
		{
			var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
			for (int y = 0; y < size; y++)
				for (int x = 0; x < size; x++)
				{
					float dx = Mathf.Max(radius - x - 0.5f, x + 0.5f - (size - radius), 0f);
					float dy = Mathf.Max(radius - y - 0.5f, y + 0.5f - (size - radius), 0f);
					texture.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f)));
				}
			texture.Apply();
			var sprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, Vector4.one * (radius + 1f));
			sprite.hideFlags = HideFlags.HideAndDontSave;
			return sprite;
		}

		internal static GameObject Node(Transform parent, string name)
		{
			var node = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
			node.transform.SetParent(parent, false);
			return node;
		}

		internal static GameObject Box(Transform parent, string name, Color color, bool rounded = true)
		{
			GameObject node = Node(parent, name);
			var image = node.AddComponent<Image>();
			image.color = color;
			if (rounded)
			{
				image.sprite = Rounded;
				image.type = Image.Type.Sliced;
			}
			return node;
		}

		internal static RectTransform Fill(GameObject node, float left = 0f, float bottom = 0f, float right = 0f, float top = 0f)
		{
			var rect = node.GetComponent<RectTransform>();
			rect.anchorMin = Vector2.zero;
			rect.anchorMax = Vector2.one;
			rect.offsetMin = new Vector2(left, bottom);
			rect.offsetMax = new Vector2(-right, -top);
			return rect;
		}

		internal static GameObject Vertical(GameObject node, float spacing, int x = 0, int y = 0, TextAnchor align = TextAnchor.UpperLeft) =>
			Layout(node.AddComponent<VerticalLayoutGroup>(), spacing, x, y, align, true);

		internal static GameObject Horizontal(GameObject node, float spacing, int x = 0, int y = 0, TextAnchor align = TextAnchor.MiddleLeft) =>
			Layout(node.AddComponent<HorizontalLayoutGroup>(), spacing, x, y, align, false);

		private static GameObject Layout(HorizontalOrVerticalLayoutGroup group, float spacing, int x, int y, TextAnchor align, bool expandWidth)
		{
			group.spacing = spacing;
			group.padding = new RectOffset(x, x, y, y);
			group.childAlignment = align;
			group.childControlWidth = group.childControlHeight = true;
			group.childForceExpandWidth = expandWidth;
			group.childForceExpandHeight = false;
			return group.gameObject;
		}

		internal static GameObject Size(GameObject node, float width = -1f, float height = -1f, float flexible = -1f)
		{
			var element = node.AddOrGet<LayoutElement>();
			if (width >= 0f)
				element.minWidth = element.preferredWidth = width;
			if (height >= 0f)
				element.minHeight = element.preferredHeight = height;
			if (flexible >= 0f)
				element.flexibleWidth = flexible;
			return node;
		}

		private static void FindPrefabs()
		{
			if (_label != null && _input != null)
				return;
			Transform row = ModAssets.MP_ScreenPrefab.transform.Find("AdditionalHostSettings/ScrollArea/Content/NumInputPrefab");
			_label = row.Find("Label").gameObject;
			_input = row.Find("Input").gameObject;
		}

		internal static LocText Text(Transform parent, string text, float size, Color color, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft, bool wrap = false)
		{
			FindPrefabs();
			GameObject node = Util.KInstantiateUI(_label, parent.gameObject, true);
			LocText label = node.AddOrGet<LocText>();
			Style(label, size, color, align, wrap);
			label.margin = Vector4.zero;
			label.raycastTarget = false;
			label.SetText(text);
			foreach (LayoutElement old in node.GetComponents<LayoutElement>())
				Object.DestroyImmediate(old);
			return label;
		}

		private static void Style(LocText label, float size, Color color, TextAlignmentOptions align, bool wrap)
		{
			label.key = string.Empty;
			label.enableAutoSizing = false;
			label.fontSize = size;
			label.characterSpacing = 0f;
			label.lineSpacing = 12f;
			label.maxVisibleLines = 99999;
			label.color = color;
			label.alignment = align;
			label.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
			label.overflowMode = wrap ? TextOverflowModes.Overflow : TextOverflowModes.Ellipsis;
			if (!label.TryGetComponent<TMPImportFix>(out var fix))
				return;
			fix.alignment = align;
			fix.textOverflow = label.overflowMode;
			fix.fontSizeMin = fix.fontSizeMax = size;
			fix.autoResize = false;
		}

		internal static FButton Button(Transform parent, string text, Kind kind, float width, System.Action click, float height = 40f, float size = 16f)
		{
			GameObject node = Size(Box(parent, "Button", Color.white), width, height);
			LocText label = Text(node.transform, text, size, kind is Kind.Quiet or Kind.Row ? Dim : Bright, TextAlignmentOptions.Center);
			Fill(label.gameObject, 8f, 2f, 8f, 2f);
			if (kind == Kind.Selected)
				Edge(node.transform, false);
			return Clickable(node, kind, click);
		}

		internal static void Edge(Transform parent, bool left)
		{
			GameObject edge = Box(parent, "Edge", PinkHover, false);
			edge.GetComponent<Image>().raycastTarget = false;
			edge.AddComponent<LayoutElement>().ignoreLayout = true;
			var rect = edge.GetComponent<RectTransform>();
			rect.anchorMin = Vector2.zero;
			rect.anchorMax = left ? new Vector2(0f, 1f) : new Vector2(1f, 0f);
			rect.offsetMin = new Vector2(left ? 0f : 8f, left ? 8f : 0f);
			rect.offsetMax = new Vector2(left ? 4f : -8f, left ? -8f : 4f);
		}

		internal static void Cross(Transform parent)
		{
			foreach (float angle in new[] { 45f, -45f })
			{
				GameObject bar = Box(parent, "Bar", Bright, false);
				bar.GetComponent<Image>().raycastTarget = false;
				var rect = bar.GetComponent<RectTransform>();
				rect.sizeDelta = new Vector2(20f, 2f);
				rect.localRotation = Quaternion.Euler(0f, 0f, angle);
			}
		}

		internal static FButton Clickable(GameObject node, Kind kind, System.Action click)
		{
			FButton button = node.AddOrGet<FButton>();
			(button.normalColor, button.hoverColor) = kind switch
			{
				Kind.Primary => (Pink, PinkHover),
				Kind.Danger => (Red, RedHover),
				Kind.Selected => (CardHover, CardHover),
				Kind.Row => (Window, Red),
				Kind.Quiet => (Card, CardHover),
				_ => (CardHover, new Color(0.31f, 0.34f, 0.45f)),
			};
			button.disabledColor = new Color(0.2f, 0.21f, 0.27f);
			node.GetComponent<Image>().color = button.normalColor;
			button.OnClick += click;
			return button;
		}

		internal static FInputField2 Input(Transform parent, string value, string hint, int limit, TMP_InputField.ContentType type, float width = -1f)
		{
			FindPrefabs();
			GameObject node = Util.KInstantiateUI(_input, parent.gameObject, true);
			foreach (LayoutElement old in node.GetComponents<LayoutElement>())
				Object.DestroyImmediate(old);
			Size(node, width, 40f, width < 0f ? 1f : 0f);
			FInputField2 input = node.AddOrGet<FInputField2>();
			input.Text = string.Empty;
			TMP_InputField field = input.inputField;
			field.contentType = type;
			field.characterLimit = limit;
			field.transition = Selectable.Transition.None;
			// The text was linked after the field was enabled, only enabling it again creates cursor and highlight
			field.enabled = false;
			field.enabled = true;
			field.customCaretColor = true;
			field.caretColor = Bright;
			field.caretWidth = 2;
			field.caretBlinkRate = 0.85f;
			field.selectionColor = new Color(0.31f, 0.62f, 1f, 0.45f);
			foreach (Image image in node.GetComponentsInChildren<Image>(true))
				image.enabled = image.gameObject == node;
			if (node.TryGetComponent<Image>(out var background))
			{
				background.sprite = Rounded;
				background.type = Image.Type.Sliced;
				background.color = Field;
			}
			Fill(field.textViewport.gameObject, 12f, 2f, 12f, 2f);
			foreach (LocText text in new[] { field.textComponent as LocText, field.placeholder as LocText })
			{
				Style(text, 16f, text == field.textComponent ? Bright : Dim * 0.8f, TextAlignmentOptions.MidlineLeft, false);
				text.overflowMode = TextOverflowModes.Overflow;
				if (text.TryGetComponent<TMPImportFix>(out var fix))
					fix.textOverflow = TextOverflowModes.Overflow;
				Fill(text.gameObject);
			}
			(field.placeholder as LocText).SetText(hint);
			input.SetTextFromData(value);
			return input;
		}

		internal static GameObject Dot(Transform parent, Color color, float size = 12f)
		{
			GameObject node = Size(Node(parent, "Dot"), size, size);
			var image = node.AddComponent<Image>();
			image.sprite = Circle;
			image.color = color;
			return node;
		}

		internal static FButton Switch(Transform parent, bool on, System.Action<bool> changed)
		{
			GameObject track = Size(Node(parent, "Switch"), 54f, 28f);
			var image = track.AddComponent<Image>();
			image.sprite = Circle;
			image.type = Image.Type.Sliced;
			image.pixelsPerUnitMultiplier = 1.15f;
			GameObject knob = Node(track.transform, "Knob");
			var knobImage = knob.AddComponent<Image>();
			knobImage.sprite = Circle;
			knobImage.raycastTarget = false;
			var rect = knob.GetComponent<RectTransform>();
			rect.sizeDelta = new Vector2(20f, 20f);

			FButton button = track.AddOrGet<FButton>();
			void Show()
			{
				rect.anchorMin = rect.anchorMax = new Vector2(on ? 1f : 0f, 0.5f);
				rect.anchoredPosition = new Vector2(on ? -14f : 14f, 0f);
				knobImage.color = on ? Bright : Dim;
				button.normalColor = on ? Pink : Field;
				button.hoverColor = on ? PinkHover : Card;
				image.color = button.normalColor;
			}
			Show();
			button.OnClick += () =>
			{
				on = !on;
				Show();
				changed(on);
			};
			return button;
		}

		internal static (ScrollRect scroll, Transform content) Scroll(Transform parent, float spacing, int padding)
		{
			GameObject area = Node(parent, "Scroll");
			area.AddComponent<RectMask2D>();
			area.AddComponent<Image>().color = Color.clear;
			GameObject content = Vertical(Node(area.transform, "Content"), spacing, padding, padding);
			var group = content.GetComponent<VerticalLayoutGroup>();
			group.padding = new RectOffset(padding, padding + 14, padding, padding);
			var rect = content.GetComponent<RectTransform>();
			rect.anchorMin = new Vector2(0f, 1f);
			rect.anchorMax = Vector2.one;
			rect.pivot = new Vector2(0.5f, 1f);
			rect.offsetMin = rect.offsetMax = Vector2.zero;
			content.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

			GameObject bar = Box(area.transform, "Bar", Field);
			var barRect = bar.GetComponent<RectTransform>();
			barRect.anchorMin = new Vector2(1f, 0f);
			barRect.anchorMax = Vector2.one;
			barRect.pivot = new Vector2(1f, 0.5f);
			barRect.offsetMin = new Vector2(-10f, 6f);
			barRect.offsetMax = new Vector2(-2f, -6f);
			GameObject handle = Box(bar.transform, "Handle", Pink);
			Fill(handle);
			var scrollbar = bar.AddComponent<Scrollbar>();
			scrollbar.handleRect = handle.GetComponent<RectTransform>();
			scrollbar.targetGraphic = handle.GetComponent<Image>();
			scrollbar.transition = Selectable.Transition.None;
			scrollbar.direction = Scrollbar.Direction.BottomToTop;

			var scroll = area.AddComponent<ScrollRect>();
			scroll.content = rect;
			scroll.viewport = area.GetComponent<RectTransform>();
			scroll.horizontal = false;
			scroll.movementType = ScrollRect.MovementType.Clamped;
			scroll.scrollSensitivity = 400f;
			scroll.verticalScrollbar = scrollbar;
			scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
			return (scroll, content.transform);
		}

		internal static void Clear(Transform parent)
		{
			var old = new List<GameObject>();
			foreach (Transform child in parent)
				old.Add(child.gameObject);
			foreach (GameObject child in old)
			{
				child.transform.SetParent(null, false);
				child.SetActive(false);
				Object.Destroy(child);
			}
		}
	}
}

using System.Collections.Generic;
using ONI_Together.Networking;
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

		internal static readonly Color Window = Rgb(34, 37, 47);
		internal static readonly Color Page = Rgb(31, 34, 43);
		internal static readonly Color Side = Rgb(26, 28, 36);
		internal static readonly Color Card = Rgb(39, 42, 54);
		internal static readonly Color CardAlt = Rgb(44, 48, 61);
		internal static readonly Color CardOn = Rgb(90, 51, 72);
		internal static readonly Color SectionColor = Rgb(52, 56, 73);
		internal static readonly Color Field = Rgb(19, 21, 27);
		internal static readonly Color Pink = Rgb(128, 61, 92);
		internal static readonly Color PinkHover = Rgb(149, 73, 108);
		internal static readonly Color Red = Rgb(138, 51, 60);
		internal static readonly Color RedHover = Rgb(170, 64, 74);
		internal static readonly Color RedText = Rgb(240, 163, 163);
		internal static readonly Color Green = Rgb(104, 196, 128);
		internal static readonly Color Warning = Rgb(232, 110, 110);
		internal static readonly Color Yellow = Rgb(240, 199, 102);
		internal static readonly Color Bright = Rgb(240, 240, 245);
		internal static readonly Color Dim = Rgb(180, 185, 204);

		private static readonly Color Line = Rgb(11, 12, 16);
		private static Sprite _frame, _bevel, _row, _arrow, _check;
		private static GameObject _label, _input;

		private static Color Rgb(int r, int g, int b) => new(r / 255f, g / 255f, b / 255f);

		private static bool Edge(int x, int y, int width) => x < width || y < width || x >= 8 - width || y >= 8 - width;

		// Black border, the inside takes the color of the image
		private static Sprite Frame => _frame != null ? _frame : _frame = Draw(8, Vector4.one * 3f, (x, y) => Edge(x, y, 2) ? Line : Color.white);

		// Like the buttons of the game: black border, lighter line inside
		private static Sprite Bevel => _bevel != null ? _bevel : _bevel = Draw(8, Vector4.one * 3f, (x, y) => Edge(x, y, 2) ? Line : Edge(x, y, 3) ? Color.white : new Color(BevelShade, BevelShade, BevelShade));

		private static Sprite RowSprite => _row != null ? _row : _row = Draw(8, new Vector4(0f, 1f, 0f, 0f), (_, y) => y == 0 ? Line : Color.white);

		private static Sprite Arrow => _arrow != null ? _arrow : _arrow = Draw(16, Vector4.zero, (x, y) => Mathf.Abs(x - 7.5f) <= (y - 3f) * 0.7f && y is > 3 and < 13 ? Color.white : Color.clear);

		private static Sprite Check => _check != null ? _check : _check = Draw(16, Vector4.zero, (x, y) => Near(x, y, 2f, 8f, 6f, 4f) || Near(x, y, 6f, 4f, 14f, 13f) ? Color.white : Color.clear);

		private const float BevelShade = 0.82f;

		private static bool Near(float x, float y, float x1, float y1, float x2, float y2)
		{
			float t = Mathf.Clamp01(((x - x1) * (x2 - x1) + (y - y1) * (y2 - y1)) / ((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1)));
			return Mathf.Abs(x - x1 - t * (x2 - x1)) + Mathf.Abs(y - y1 - t * (y2 - y1)) < 1.6f;
		}

		private static Sprite Draw(int size, Vector4 border, System.Func<int, int, Color> color)
		{
			var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = border == Vector4.zero ? FilterMode.Bilinear : FilterMode.Point };
			for (int y = 0; y < size; y++)
				for (int x = 0; x < size; x++)
					texture.SetPixel(x, y, color(x, y));
			texture.Apply();
			var sprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
			sprite.hideFlags = HideFlags.HideAndDontSave;
			return sprite;
		}

		internal static GameObject Node(Transform parent, string name)
		{
			var node = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
			node.transform.SetParent(parent, false);
			return node;
		}

		internal static GameObject Box(Transform parent, string name, Color color, bool framed = true)
		{
			GameObject node = Node(parent, name);
			var image = node.AddComponent<Image>();
			image.color = color;
			if (framed)
				Sliced(image, Frame);
			return node;
		}

		private static Image Sliced(Image image, Sprite sprite)
		{
			image.sprite = sprite;
			image.type = Image.Type.Sliced;
			return image;
		}

		internal static GameObject RowBox(Transform parent, string name, Color color)
		{
			GameObject node = Box(parent, name, color, false);
			Sliced(node.GetComponent<Image>(), RowSprite);
			return node;
		}

		private static RectTransform Icon(Transform parent, Sprite sprite, float size)
		{
			GameObject node = Size(Box(parent, "Icon", Bright, false), size, size);
			var image = node.GetComponent<Image>();
			image.sprite = sprite;
			image.raycastTarget = false;
			return node.GetComponent<RectTransform>();
		}

		// A bar with a title that folds its rows in and out, like the panels of the game
		internal static Transform Section(Transform parent, string title, string count, bool open, System.Action<bool> changed)
		{
			GameObject bar = Horizontal(Size(RowBox(parent, "Section", SectionColor), -1f, 32f), 8f, 12, 0);
			RectTransform arrow = Icon(bar.transform, Arrow, 14f);
			Size(Text(bar.transform, title, 18f, Bright).gameObject, 40f, -1f, 1f);
			if (!string.IsNullOrEmpty(count))
				Text(bar.transform, count, 16f, Dim, TextAlignmentOptions.MidlineRight);
			GameObject rows = Vertical(Node(parent, "Rows"), 0f);
			void Show()
			{
				rows.SetActive(open);
				arrow.localRotation = Quaternion.Euler(0f, 0f, open ? 0f : 90f);
			}
			Show();
			Paint(bar, SectionColor, CardOn).OnClick += () =>
			{
				open = !open;
				Show();
				changed(open);
			};
			return rows.transform;
		}

		internal static FButton Paint(GameObject node, Color normal, Color hover)
		{
			FButton button = node.AddOrGet<FButton>();
			button.normalColor = normal;
			button.hoverColor = hover;
			node.GetComponent<Image>().color = normal;
			return button;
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

		internal static FButton Button(Transform parent, string text, Kind kind, float width, System.Action click, float height = 36f, float size = 16f)
		{
			GameObject node = Size(Box(parent, "Button", Color.white), width, height);
			LocText label = Text(node.transform, text, size, kind == Kind.Row ? RedText : kind == Kind.Quiet ? Dim : Bright, TextAlignmentOptions.Center);
			Fill(label.gameObject, 8f, 2f, 8f, 2f);
			Sliced(node.GetComponent<Image>(), Bevel);
			return Clickable(node, kind, click);
		}

		internal static void Cross(Transform parent)
		{
			foreach (float angle in new[] { 45f, -45f })
			{
				GameObject bar = Box(parent, "Bar", Bright, false);
				bar.GetComponent<Image>().raycastTarget = false;
				var rect = bar.GetComponent<RectTransform>();
				rect.sizeDelta = new Vector2(16f, 2f);
				rect.localRotation = Quaternion.Euler(0f, 0f, angle);
			}
		}

		private static FButton Clickable(GameObject node, Kind kind, System.Action click)
		{
			var (normal, hover) = kind switch
			{
				Kind.Primary or Kind.Selected => (Pink, PinkHover),
				Kind.Danger => (Red, RedHover),
				Kind.Row => (Rgb(47, 50, 66), Red),
				Kind.Quiet => (Rgb(47, 50, 66), Rgb(62, 67, 87)),
				_ => (Rgb(62, 67, 87), Rgb(74, 80, 105)),
			};
			FButton button = Paint(node, normal / BevelShade, hover / BevelShade);
			button.disabledColor = new Color(0.2f, 0.21f, 0.27f);
			button.OnClick += click;
			return button;
		}

		internal static FInputField2 Input(Transform parent, string value, string hint, int limit, TMP_InputField.ContentType type, float width = -1f)
		{
			FindPrefabs();
			GameObject node = Util.KInstantiateUI(_input, parent.gameObject, true);
			foreach (LayoutElement old in node.GetComponents<LayoutElement>())
				Object.DestroyImmediate(old);
			Size(node, width, 36f, width < 0f ? 1f : 0f);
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
				Sliced(background, Frame).color = Field;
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

		internal enum Reach { Asking, Online, Offline, OtherVersion }

		internal static Color PingColor(Reach reach, int ping) =>
			reach == Reach.Offline ? Warning
			: reach == Reach.OtherVersion ? Yellow
			: reach == Reach.Asking || ping < 0 ? Dim
			: ping <= NetworkConfig.PingRanges.DEGRADED ? Green
			: ping <= NetworkConfig.PingRanges.BAD ? Yellow : Warning;

		// Four bars, the number of lit ones tells the same as their color. Offline has a cross, another version an exclamation mark.
		internal static void Bars(Transform parent, Reach reach, int ping)
		{
			GameObject node = Size(Node(parent, "Bars"), 30f, 24f);
			int lit = reach != Reach.Online ? 0 : ping <= NetworkConfig.PingRanges.DEGRADED / 2 ? 4 : ping <= NetworkConfig.PingRanges.DEGRADED ? 3 : ping <= NetworkConfig.PingRanges.BAD ? 2 : 1;
			for (int i = 0; i < 4; i++)
			{
				GameObject bar = Box(node.transform, "Bar", i < lit ? (ping < 0 ? Green : PingColor(reach, ping)) : SectionColor);
				bar.GetComponent<Image>().raycastTarget = false;
				var rect = bar.GetComponent<RectTransform>();
				rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
				rect.anchoredPosition = new Vector2(i * 7f, 0f);
				rect.sizeDelta = new Vector2(9f, 9f + i * 5f);
			}
			if (reach == Reach.Asking)
				node.AddComponent<PingSweep>();
			if (reach == Reach.OtherVersion)
			{
				foreach (var (y, height) in new[] { (-9f, 15f), (-20f, 7f) })
				{
					var mark = Box(node.transform, "Mark", Yellow).GetComponent<RectTransform>();
					mark.GetComponent<Image>().raycastTarget = false;
					mark.anchorMin = mark.anchorMax = new Vector2(0f, 1f);
					mark.anchoredPosition = new Vector2(6f, y);
					mark.sizeDelta = new Vector2(8f, height);
				}
			}
			if (reach != Reach.Offline)
				return;
			foreach (var (angle, size, color) in new[] { (45f, new Vector2(20f, 7f), Line), (-45f, new Vector2(20f, 7f), Line), (45f, new Vector2(16f, 3f), Warning), (-45f, new Vector2(16f, 3f), Warning) })
			{
				GameObject stroke = Box(node.transform, "Cross", color, false);
				stroke.GetComponent<Image>().raycastTarget = false;
				var rect = stroke.GetComponent<RectTransform>();
				rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
				rect.anchoredPosition = new Vector2(8f, -8f);
				rect.sizeDelta = size;
				rect.localRotation = Quaternion.Euler(0f, 0f, angle);
			}
		}

		internal static FButton Switch(Transform parent, bool on, System.Action<bool> changed)
		{
			GameObject box = Size(Box(parent, "Switch", Field), 36f, 36f);
			RectTransform check = Icon(box.transform, Check, 22f);
			check.sizeDelta = new Vector2(22f, 22f);
			FButton button = box.AddOrGet<FButton>();
			void Show()
			{
				check.gameObject.SetActive(on);
				Paint(box, on ? Pink : Field, on ? PinkHover : CardAlt);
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

		// One of a few values, with an arrow to each side
		internal static void Stepper(Transform parent, int[] values, int value, string format, System.Action<int> changed)
		{
			int index = Mathf.Max(0, System.Array.IndexOf(values, value));
			LocText label = null;
			void Step(int by)
			{
				index = Mathf.Clamp(index + by, 0, values.Length - 1);
				label.SetText(string.Format(format, values[index]));
				changed(values[index]);
			}
			void ArrowButton(int by)
			{
				FButton button = Button(parent, string.Empty, Kind.Normal, 40f, () => Step(by));
				RectTransform icon = Icon(button.transform, Arrow, 16f);
				icon.sizeDelta = new Vector2(16f, 16f);
				icon.localRotation = Quaternion.Euler(0f, 0f, by < 0 ? -90f : 90f);
			}
			ArrowButton(-1);
			label = Text(parent, string.Format(format, values[index]), 16f, Bright, TextAlignmentOptions.Center);
			Size(label.gameObject, 80f);
			ArrowButton(1);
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
			barRect.offsetMin = new Vector2(-14f, 0f);
			barRect.offsetMax = Vector2.zero;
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

	// A white bar runs from left to right until there is a first answer
	internal class PingSweep : MonoBehaviour
	{
		private const float StepSeconds = 0.12f;

		private Image[] _bars;
		private Color[] _colors;
		private int _shown = -1;

		private void Start()
		{
			_bars = new Image[4];
			_colors = new Color[4];
			for (int i = 0; i < 4; i++)
			{
				_bars[i] = transform.GetChild(i).GetComponent<Image>();
				_colors[i] = _bars[i].color;
			}
		}

		private void Update()
		{
			// From the clock, so that it goes on smoothly when the list is built again
			int at = (int)(Time.unscaledTime / StepSeconds) % 5;
			if (at == _shown)
				return;
			_shown = at;
			for (int i = 0; i < 4; i++)
				_bars[i].color = i == at ? Color.white : _colors[i];
		}
	}
}

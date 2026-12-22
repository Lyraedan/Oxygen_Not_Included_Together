using ONI_Together.DebugTools;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking
{
	public class PlayerTileVisualizer
	{
		private const string HoverSpriteName = "cursorIcon_fade";
		private const float CellScale = 25f / 64f;

		private GameObject _visualizer;
		private SpriteRenderer _renderer;
		private Material _material;
		private bool _warnedMissingSprite;

		public void UpdateTile(Color color, Vector3 cursorPos, bool visible)
		{
			using var _ = Profiler.Scope();

			if (!visible)
			{
				Hide();
				return;
			}

			int cell = Grid.PosToCell(cursorPos);
			if (!Grid.IsValidCell(cell) || !Grid.IsVisible(cell))
			{
				Hide();
				return;
			}

			if (_visualizer == null && !EnsureVisualizer())
				return;

			_renderer.color = color;

			Vector3 position = Grid.CellToPosCCC(cell, Grid.SceneLayer.FXFront);
			_visualizer.transform.SetPosition(position);

			if (!_visualizer.activeSelf)
				_visualizer.SetActive(true);
		}

		private bool EnsureVisualizer()
		{
			Sprite sprite = Assets.GetSprite(HoverSpriteName);
			if (sprite == null)
			{
				if (!_warnedMissingSprite)
				{
					_warnedMissingSprite = true;
					DebugConsole.LogWarning($"[PlayerTileVisualizer] Sprite '{HoverSpriteName}' not found.");
				}
				return false;
			}

			_visualizer = new GameObject("PlayerTileVisualizer");
			_renderer = _visualizer.AddComponent<SpriteRenderer>();
			_material = new Material(Shader.Find("TextMeshPro/Sprite"))
			{
				renderQueue = 4501
			};
			_material.SetInt("_ZWrite", 1);
			_renderer.material = _material;
			_renderer.sprite = sprite;
			_renderer.color = Color.white;
			_visualizer.transform.localScale = Vector3.one * CellScale;
			_visualizer.SetActive(false);
			return true;
		}

		private void Hide()
		{
			if (_visualizer != null && _visualizer.activeSelf)
				_visualizer.SetActive(false);
		}

		public void Destroy()
		{
			using var _ = Profiler.Scope();

			if (_visualizer != null)
			{
				Util.KDestroyGameObject(_visualizer);
				if (_material != null)
				{
					Object.Destroy(_material);
					_material = null;
				}
				_visualizer = null;
				_renderer = null;
			}
		}
	}
}

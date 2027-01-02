using KSerialization;
using ONI_Together.Networking.Components;
using Shared.Profiling;
using System.Collections.Generic;
using System.Runtime.Serialization;
using UnityEngine;

namespace ONI_Together.Networking.Orders
{
	/// <summary>
	/// Saved attribution for a planning order (dig, mop, construction ghost).
	/// The visual itself is applied at runtime so removing the mod leaves vanilla visuals untouched.
	/// </summary>
	[SerializationConfig(MemberSerialization.OptIn)]
	public sealed class PlanningOrderOwner : KMonoBehaviour
	{
		[Serialize]
		private bool hasOwner;

		// KSerialization reliably handles primitive ints/bools/Color; store the ulong id as two halves.
		[Serialize]
		private int ownerIdLow;

		[Serialize]
		private int ownerIdHigh;

		[Serialize]
		private Color savedColor = Color.white;

		private static readonly Dictionary<BuildingDef, Sprite> TileSprites = new Dictionary<BuildingDef, Sprite>();

		private GameObject tileOverlayRoot;
		private Material tileOverlayMaterial;
		private BuildingDef tileOverlayDef;
		private bool rebuildTileOverlay;
		private readonly List<SpriteRenderer> tileOverlayRenderers = new List<SpriteRenderer>();
		private Color nativeOverlayColor = Color.white;
		private bool hasNativeOverlayColor;
		private Color nativeAnimTint = Color.white;
		private bool hasNativeAnimTint;
		private Color lastAppliedOverlayColor = Color.white;
		private bool hasAppliedOverlayColor;
		private Color lastAppliedAnimTint = Color.white;
		private bool hasAppliedAnimTint;

		public bool HasOwner => hasOwner;

		public ulong OwnerId
		{
			get
			{
				return ((ulong)(uint)ownerIdHigh << 32) | (uint)ownerIdLow;
			}
		}

		public Color SavedColor => savedColor;

		public void SetOwner(ulong playerId, Color color)
		{
			using var _ = Profiler.Scope();

			hasOwner = playerId != 0;
			ownerIdLow = unchecked((int)(uint)playerId);
			ownerIdHigh = unchecked((int)(uint)(playerId >> 32));
			savedColor = PlanningOrderOwnership.SanitizeColor(color);
			RefreshVisual();
		}

		public void SetOwnerIfMissing(ulong playerId, Color color)
		{
			if (hasOwner)
				return;
			SetOwner(playerId, color);
		}

		public bool TryResolveColor(out Color color)
		{
			color = Color.white;
			if (!hasOwner)
				return false;

			if (PlanningOrderOwnership.TryGetLiveColor(OwnerId, out Color liveColor))
			{
				color = liveColor;
				return true;
			}

			color = savedColor;
			return true;
		}

		public override void OnSpawn()
		{
			using var _ = Profiler.Scope();

			base.OnSpawn();
			if (hasOwner)
				RefreshVisual();
		}

		public override void OnCleanUp()
		{
			DestroyTileOverlay();
			base.OnCleanUp();
		}

		public void RefreshAfterSpawn()
		{
			rebuildTileOverlay = true;
			RefreshVisual();
		}

		public void RefreshVisual()
		{
			using var _ = Profiler.Scope();

			if (this == null || gameObject == null)
				return;

			bool hasColor = TryResolveColor(out Color ownerColor);
			if (!PlanningOrderOwnership.PlayerTintsEnabled)
			{
				hasColor = false;
				ownerColor = Color.white;
			}
			if (hasColor)
				ownerColor = PlanningOrderOwnership.GetVisualTint(ownerColor);

			if (gameObject.TryGetComponent(out Diggable diggable) && diggable != null)
			{
				RefreshDiggableTint(diggable, hasColor, ownerColor);
				return;
			}

			if (gameObject.TryGetComponent(out Moppable moppable) && moppable != null)
			{
				RefreshMoppableTint(moppable, hasColor, ownerColor);
				return;
			}

			if (gameObject.TryGetComponent(out Constructable constructable) && constructable != null)
			{
				RefreshConstructableTint(constructable, hasColor, ownerColor);
			}
		}

		public static void RefreshIfPresent(GameObject go)
		{
			if (go == null)
				return;
			if (go.TryGetComponent(out PlanningOrderOwner owner) && owner != null && owner.HasOwner)
				owner.RefreshVisual();
		}

		public static void RefreshNativeIfPresent(GameObject go)
		{
			if (go == null)
				return;
			if (go.TryGetComponent(out PlanningOrderOwner owner) && owner != null && owner.HasOwner)
			{
				owner.CaptureNativeVisual();
				owner.RefreshVisual();
			}
		}

		private void CaptureNativeVisual()
		{
			if (gameObject.TryGetComponent(out Diggable diggable) && diggable != null)
			{
				MeshRenderer renderer = GetOverlayRenderer(diggable);
				if (renderer != null)
					CaptureNativeOverlayColor(renderer.material.color);
				return;
			}
			if (gameObject.TryGetComponent(out Moppable moppable) && moppable != null)
			{
				MeshRenderer renderer = GetOverlayRenderer(moppable);
				if (renderer != null)
					CaptureNativeOverlayColor(renderer.material.color);
				return;
			}
			if (gameObject.TryGetComponent(out Constructable constructable) && constructable != null)
			{
				var anim = constructable.GetComponent<KAnimControllerBase>();
				if (anim != null)
					CaptureNativeAnimTint(anim.TintColour);
			}
		}

		private void CaptureNativeOverlayColor(Color current)
		{
			if (hasAppliedOverlayColor && current == lastAppliedOverlayColor)
				return;
			nativeOverlayColor = current;
			hasNativeOverlayColor = true;
		}

		private void CaptureNativeAnimTint(Color current)
		{
			if (hasAppliedAnimTint && current == lastAppliedAnimTint)
				return;
			nativeAnimTint = current;
			hasNativeAnimTint = true;
		}

		private static MeshRenderer GetOverlayRenderer(Diggable diggable)
		{
			MeshRenderer renderer = diggable.materialDisplay;
			if (renderer == null)
				renderer = diggable.GetComponentInChildren<MeshRenderer>();
			return renderer;
		}

		private static MeshRenderer GetOverlayRenderer(Moppable moppable)
		{
			return moppable.GetComponentInChildren<MeshRenderer>();
		}

		private void RefreshDiggableTint(Diggable diggable, bool hasColor, Color ownerColor)
		{
			if (Game.Instance == null)
				return;
			RefreshOverlayMaterialTint(GetOverlayRenderer(diggable), hasColor, ownerColor);
		}

		private void RefreshMoppableTint(Moppable moppable, bool hasColor, Color ownerColor)
		{
			if (Game.Instance == null)
				return;
			RefreshOverlayMaterialTint(GetOverlayRenderer(moppable), hasColor, ownerColor);
		}

		private void RefreshOverlayMaterialTint(MeshRenderer renderer, bool hasColor, Color ownerColor)
		{
			if (renderer == null)
				return;
			Material material = renderer.material;
			if (hasColor)
			{
				if (!hasNativeOverlayColor)
				{
					nativeOverlayColor = material.color;
					hasNativeOverlayColor = true;
				}
				material.color = ownerColor;
				lastAppliedOverlayColor = ownerColor;
				hasAppliedOverlayColor = true;
			}
			else
			{
				if (hasNativeOverlayColor)
					material.color = nativeOverlayColor;
				hasAppliedOverlayColor = false;
			}
		}

		private void RefreshConstructableTint(Constructable constructable, bool hasColor, Color ownerColor)
		{
			if (constructable == null)
				return;

			var anim = constructable.GetComponent<KAnimControllerBase>();
			if (anim != null)
			{
				if (hasColor)
				{
					if (!hasNativeAnimTint)
					{
						nativeAnimTint = anim.TintColour;
						hasNativeAnimTint = true;
					}
					anim.TintColour = ownerColor;
					lastAppliedAnimTint = ownerColor;
					hasAppliedAnimTint = true;
				}
				else
				{
					if (hasNativeAnimTint)
						anim.TintColour = nativeAnimTint;
					hasAppliedAnimTint = false;
				}
			}

			RefreshTileOverlay(constructable, hasColor, ownerColor);
		}

		private static bool IsTileBlueprint(BuildingDef def)
		{
			if (def == null || !def.IsTilePiece || !def.isKAnimTile)
				return false;
			if (def.BuildingComplete == null || def.BuildingComplete.GetComponent<Door>() != null)
				return false;
			if (def.TileLayer == ObjectLayer.LadderTile)
				return false;
			if (def.BuildingComplete.GetComponent<IHaveUtilityNetworkMgr>() != null)
				return false;
			if (def.BuildingComplete.GetComponent<KBatchedAnimController>() != null)
				return false;
			return true;
		}

		private void RefreshTileOverlay(Constructable constructable, bool hasColor, Color ownerColor)
		{
			var building = constructable.GetComponent<Building>();
			BuildingDef def = building != null ? building.Def : null;
			if (!hasColor || !IsTileBlueprint(def))
			{
				DestroyTileOverlay();
				return;
			}

			if (tileOverlayRoot == null || tileOverlayDef != def || rebuildTileOverlay)
			{
				rebuildTileOverlay = false;
				BuildTileOverlay(constructable, building, def);
			}

			for (int i = 0; i < tileOverlayRenderers.Count; i++)
			{
				SpriteRenderer renderer = tileOverlayRenderers[i];
				if (renderer != null)
					renderer.color = ownerColor;
			}
		}

		private void BuildTileOverlay(Constructable constructable, Building building, BuildingDef def)
		{
			DestroyTileOverlay();

			int originCell = Grid.PosToCell(constructable);
			if (!Grid.IsValidCell(originCell))
				return;

			Sprite sprite = GetTileSprite(def);
			if (sprite == null)
				return;

			Shader shader = Shader.Find("TextMeshPro/Sprite");
			if (shader == null)
				return;

			tileOverlayDef = def;
			tileOverlayRoot = new GameObject("PlanningOrderTileTint");
			tileOverlayMaterial = new Material(shader)
			{
				renderQueue = 4501
			};
			tileOverlayMaterial.SetInt("_ZWrite", 1);

			building.RunOnArea(cell => AddTileOverlayRenderer(cell, def, sprite));
		}

		private void AddTileOverlayRenderer(int cell, BuildingDef def, Sprite sprite)
		{
			if (tileOverlayRoot == null || tileOverlayMaterial == null || !Grid.IsValidCell(cell))
				return;

			var go = new GameObject("TileTint");
			go.transform.SetParent(tileOverlayRoot.transform, false);
			go.transform.position = Grid.CellToPosCCC(cell, Grid.SceneLayer.FXFront);

			SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
			renderer.sprite = sprite;
			renderer.sharedMaterial = tileOverlayMaterial;
			tileOverlayRenderers.Add(renderer);
		}

		private static Sprite GetTileSprite(BuildingDef def)
		{
			if (TileSprites.TryGetValue(def, out Sprite sprite) && sprite != null)
				return sprite;

			TextureAtlas atlas = def.BlockTilePlaceAtlas;
			if (atlas == null || atlas.texture == null || atlas.items == null || atlas.items.Length == 0)
				return null;

			Texture2D texture = atlas.texture;
			Vector4 uv = atlas.items[0].uvBox;
			var rect = new Rect(
				uv.x * texture.width,
				uv.y * texture.height,
				(uv.z - uv.x) * texture.width,
				(uv.w - uv.y) * texture.height);

			sprite = Sprite.Create(texture, rect, new Vector2(0.5f, 0.5f), 128f);
			TileSprites[def] = sprite;
			return sprite;
		}

		private void DestroyTileOverlay()
		{
			for (int i = 0; i < tileOverlayRenderers.Count; i++)
			{
				SpriteRenderer renderer = tileOverlayRenderers[i];
				if (renderer != null && renderer.gameObject != null)
					Util.KDestroyGameObject(renderer.gameObject);
			}
			tileOverlayRenderers.Clear();

			if (tileOverlayRoot != null)
				Util.KDestroyGameObject(tileOverlayRoot);
			tileOverlayRoot = null;

			if (tileOverlayMaterial != null)
			{
				Object.Destroy(tileOverlayMaterial);
				tileOverlayMaterial = null;
			}
			tileOverlayDef = null;
			rebuildTileOverlay = false;
		}
	}

	/// <summary>
	/// Resolves player colors and carries the player who initiated a placement through the local game call
	/// that creates the Constructable.
	/// </summary>
	internal static class PlanningOrderOwnership
	{
		private struct PlacementContext
		{
			public ulong OwnerId;
			public Color Color;
		}

		private static readonly Stack<PlacementContext> Contexts = new Stack<PlacementContext>();

		public const ulong LocalSinglePlayerId = ulong.MaxValue;

		public static ulong LocalPlayerId => MultiplayerSession.InActiveSession && MultiplayerSession.LocalUserID.IsValid()
			? MultiplayerSession.LocalUserID
			: LocalSinglePlayerId;

		public static bool PlayerTintsEnabled => MultiplayerSession.InActiveSession
			&& (Configuration.Instance == null || Configuration.GetClientProperty<bool>("EnablePlayerTints"));

		public static Color SanitizeColor(Color color)
		{
			if (float.IsNaN(color.r) || float.IsInfinity(color.r)
				|| float.IsNaN(color.g) || float.IsInfinity(color.g)
				|| float.IsNaN(color.b) || float.IsInfinity(color.b))
				return Color.white;
			return new Color(Mathf.Clamp01(color.r), Mathf.Clamp01(color.g), Mathf.Clamp01(color.b), 1f);
		}

		public static Color GetVisualTint(Color ownerColor)
		{
			return Color.Lerp(SanitizeColor(ownerColor), Color.white, 0.5f);
		}

		public static Color ResolvePlayerColor(ulong playerId)
		{
			using var _ = Profiler.Scope();

			if (TryGetLiveColor(playerId, out Color color))
				return color;
			return Color.white;
		}

		public static bool TryGetLiveColor(ulong playerId, out Color color)
		{
			color = Color.white;
			if (playerId == 0)
				return false;

			if (playerId == LocalSinglePlayerId)
			{
				if (MultiplayerSession.InActiveSession)
				{
					if (MultiplayerSession.IsHost && CursorManager.Instance != null)
					{
						color = SanitizeColor(CursorManager.Instance.color);
						return true;
					}
					if (MultiplayerSession.TryGetPlayerColor(MultiplayerSession.HostUserID, out color))
					{
						color = SanitizeColor(color);
						return true;
					}
					return false;
				}
				if (CursorManager.Instance != null)
				{
					color = SanitizeColor(CursorManager.Instance.color);
					return true;
				}
				return false;
			}

			if (MultiplayerSession.LocalUserID.IsValid() && playerId == MultiplayerSession.LocalUserID
				&& CursorManager.Instance != null)
			{
				color = SanitizeColor(CursorManager.Instance.color);
				return true;
			}

			if (!MultiplayerSession.InActiveSession)
				return false;

			if (MultiplayerSession.TryGetPlayerColor(playerId, out color))
			{
				color = SanitizeColor(color);
				return true;
			}

			return false;
		}

		public static bool HasPlacementContext => Contexts.Count > 0;

		public static void PushLocalPlacement()
		{
			ulong ownerId = LocalPlayerId;
			Color color = CursorManager.Instance != null ? CursorManager.Instance.color : Color.white;
			PushPlacement(ownerId, color);
		}

		public static void PushPlacement(ulong ownerId, Color color)
		{
			Contexts.Push(new PlacementContext { OwnerId = ownerId, Color = color });
		}

		public static void PopPlacement()
		{
			if (Contexts.Count > 0)
				Contexts.Pop();
		}

		public static bool TryGetPlacementOwner(out ulong ownerId, out Color color)
		{
			ownerId = 0;
			color = Color.white;
			if (Contexts.Count == 0)
				return false;

			PlacementContext context = Contexts.Peek();
			if (context.OwnerId == 0)
				return false;

			ownerId = context.OwnerId;
			color = context.Color;
			return true;
		}

		public static void AttachFromPlacementContext(GameObject go)
		{
			if (go == null || !TryGetPlacementOwner(out ulong ownerId, out Color color))
				return;
			Attach(go, ownerId, color, onlyIfMissing: true);
		}

		public static void Attach(GameObject go, ulong ownerId, Color color, bool onlyIfMissing)
		{
			if (go == null || ownerId == 0)
				return;

			PlanningOrderOwner owner = go.GetComponent<PlanningOrderOwner>();
			if (owner == null)
				owner = go.AddComponent<PlanningOrderOwner>();

			if (onlyIfMissing)
				owner.SetOwnerIfMissing(ownerId, color);
			else
				owner.SetOwner(ownerId, color);
		}

		public static void RefreshAllVisuals()
		{
			var owners = Resources.FindObjectsOfTypeAll<PlanningOrderOwner>();
			for (int i = 0; i < owners.Length; i++)
			{
				PlanningOrderOwner owner = owners[i];
				if (owner == null || !owner.HasOwner || !owner.isSpawned || !owner.gameObject.scene.IsValid())
					continue;
				owner.RefreshVisual();
			}
		}
	}

	public sealed class PlanningOrderTintWatcher : MonoBehaviour
	{
		private bool _lastEnabled;
		private bool _initialized;

		private void Update()
		{
			bool enabled = PlanningOrderOwnership.PlayerTintsEnabled;
			if (_initialized && enabled == _lastEnabled)
				return;
			_initialized = true;
			_lastEnabled = enabled;
			PlanningOrderOwnership.RefreshAllVisuals();
			PlanningStatusOwners.RefreshAllRendererEntries();
		}
	}
}

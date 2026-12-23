using ONI_Together.DebugTools;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;
using Shared.Profiling;
using System.IO;
using UnityEngine;

namespace ONI_Together.Networking.Packets.World
{
	public enum ItemPopFXStyle : byte
	{
		PickedUp = 0,
		Delivered = 1,
		DigDrop = 2,
		Produced = 3
	}

	/// <summary>
	/// Host -> clients: replay a floating text popup that vanilla spawned on the host.
	/// Structured data lets the client format the text using its own localization.
	/// </summary>
	public class ItemPopFXPacket : IPacket, IBulkablePacket
	{
		public byte Style;
		public int PrefabHash;
		public float Amount;
		public Vector3 Position;

		public int MaxPackSize => 500;
		public uint IntervalMs => 50;

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();
			writer.Write(Style);
			writer.Write(PrefabHash);
			writer.Write(Amount);
			writer.Write(Position.x);
			writer.Write(Position.y);
			writer.Write(Position.z);
		}

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();
			Style = reader.ReadByte();
			PrefabHash = reader.ReadInt32();
			Amount = reader.ReadSingle();
			Position = new Vector3(
				reader.ReadSingle(),
				reader.ReadSingle(),
				reader.ReadSingle());
		}

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();

			if (MultiplayerSession.IsHost || PopFXManager.Instance == null)
				return;

			Tag tag = new Tag(PrefabHash);
			switch ((ItemPopFXStyle)Style)
			{
				case ItemPopFXStyle.PickedUp:
					SpawnStoragePopFX(tag, global::STRINGS.UI.PICKEDUP, PopFXManager.Instance.sprite_Negative);
					break;
				case ItemPopFXStyle.Delivered:
					SpawnStoragePopFX(tag, global::STRINGS.UI.DELIVERED, PopFXManager.Instance.sprite_Plus);
					break;
				case ItemPopFXStyle.DigDrop:
					SpawnDigDropPopFX(tag);
					break;
				case ItemPopFXStyle.Produced:
					SpawnProducedPopFX(tag);
					break;
				default:
					DebugConsole.LogWarning($"[ItemPopFXPacket] Unknown popup style {Style}");
					break;
			}
		}

		private void SpawnStoragePopFX(Tag prefabTag, LocString locString, Sprite secondaryIcon)
		{
			GameObject prefab = Assets.GetPrefab(prefabTag);
			Element element = prefab == null ? ElementLoader.GetElement(prefabTag) : null;
			if (prefab == null && element == null)
				return;

			string properName = prefab != null ? prefab.GetProperName() : element.name;
			Sprite icon = prefab != null
				? global::Def.GetUISprite(prefab).first
				: global::Def.GetUISprite(element).first;

			string text = Assets.IsTagCountable(prefabTag)
				? string.Format(locString, (int)Amount, properName)
				: string.Format(locString, GameUtil.GetFormattedMass(Amount), properName);

			PopFXManager.Instance.SpawnFX(icon, secondaryIcon, text, null, Position);
		}

		// Mirrors ComplexFabricator.SpawnOrderProduct (decompilation): products
		// announce themselves with icon + plus + proper name at their position.
		private void SpawnProducedPopFX(Tag prefabTag)
		{
			GameObject prefab = Assets.GetPrefab(prefabTag);
			Element element = prefab == null ? ElementLoader.GetElement(prefabTag) : null;
			if (prefab == null && element == null)
				return;

			string properName = prefab != null ? prefab.GetProperName() : element.name;
			Sprite icon = prefab != null
				? global::Def.GetUISprite(prefab).first
				: global::Def.GetUISprite(element).first;

			PopFXManager.Instance.SpawnFX(
				icon,
				PopFXManager.Instance.sprite_Plus,
				properName,
				null,
				Position);
		}

		private void SpawnDigDropPopFX(Tag elementTag)
		{
			Element element = ElementLoader.GetElement(elementTag);
			if (element == null)
				return;

			string text = Mathf.RoundToInt(Amount) + " " + element.name;
			PopFXManager.Instance.SpawnFX(
				global::Def.GetUISprite(element).first,
				PopFXManager.Instance.sprite_Plus,
				text,
				null,
				Position);
		}
	}
}

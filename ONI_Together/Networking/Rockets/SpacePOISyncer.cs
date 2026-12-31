using ONI_Together.Networking.Components;
using ONI_Together.Networking.States;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using System.Collections.Generic;
using System.IO;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// A space POI as the host has it: what a drill can still take (HarvestablePOIStates), the artifact charge
	/// (ArtifactPOIStates) and what lies in its starmap hex (StarmapHexCellInventory: the drill puts mass there,
	/// the artifact appears there, rockets collect from there). A client harvests nothing itself (RocketFlightPatches
	/// blocks the drill and the collectors, SpacePOIPatches its recharge and artifact roll), so all of this is the host's.
	/// The hex inventory has no identity of its own (each peer makes them as it needs them), the POI does: it comes
	/// from the world the host made and is loaded from the host's save.
	/// </summary>
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[SyncPriority(130)]
	public class SpacePOISyncer : NetworkBehaviour, ISim1000ms
	{
		[SyncVar(Hook = nameof(OnHostCapacity), SendMode = (int)PacketSendMode.Reliable)]
		private float _capacity = -1f;

		// a day of recharge (0.01-0.02) is below the default epsilon, and a change below it would be lost: when another
		// SyncVar of this POI goes out, the current charge counts as sent too
		[SyncVar(Hook = nameof(OnHostCharge), SendMode = (int)PacketSendMode.Reliable, Epsilon = 0.0001f)]
		private float _charge = -1f;

		[SyncVar(Hook = nameof(OnHostHex), SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _hex;

		[MyCmpGet] private ClusterGridEntity entity;
		private bool askedHost;
		private byte[] pendingHex;

		public override void OnSpawn()
		{
			// the identity first, so OxySync registers this behaviour under the POI's NetId
			gameObject.AddOrGet<NetworkIdentity>().RegisterIdentity();
			base.OnSpawn();
		}

		public void Sim1000ms(float dt)
		{
			if (!inSession)
				return;
			if (isServer)
			{
				ReadHost();
				return;
			}
			if (GameClient.State != ClientState.InGame)
				return;
			if (!askedHost)
			{
				// SyncVars go out when they change: a client that came in later (a join, a hard sync) asks once
				askedHost = true;
				CallCommand(nameof(CmdResend));
			}
			if (pendingHex != null)
			{
				var hex = pendingHex;
				pendingHex = null;
				ApplyHex(hex);
			}
		}

		[Command]
		private void CmdResend() => MarkAllDirty();

		private void ReadHost()
		{
			var harvestable = gameObject.GetSMI<HarvestablePOIStates.Instance>();
			// the last harvest can take it below 0, and -1 here means "not read yet"
			if (harvestable != null)
				_capacity = UnityEngine.Mathf.Max(0f, harvestable.poiCapacity);
			var artifact = gameObject.GetSMI<ArtifactPOIStates.Instance>();
			if (artifact != null)
				_charge = artifact.poiCharge;
			// a hex nobody made yet holds nothing: the host does not make one just to read it
			StarmapHexCellInventory.AllInventories.TryGetValue(entity.Location, out var inventory);
			_hex = Encode(inventory);
		}

		private static byte[] Encode(StarmapHexCellInventory inventory)
		{
			using var ms = new MemoryStream();
			using var writer = new BinaryWriter(ms);
			if (inventory == null)
			{
				writer.Write(0);
				return ms.ToArray();
			}
			writer.Write(inventory.Items.Count);
			foreach (var item in inventory.Items)
			{
				writer.Write(item.ID.Name);
				writer.Write(item.Mass);
			}
			return ms.ToArray();
		}

		private void OnHostCapacity(float oldValue, float newValue)
		{
			var harvestable = gameObject.GetSMI<HarvestablePOIStates.Instance>();
			if (harvestable != null && newValue >= 0f)
				harvestable.poiCapacity = newValue;
		}

		private void OnHostCharge(float oldValue, float newValue)
		{
			var artifact = gameObject.GetSMI<ArtifactPOIStates.Instance>();
			if (artifact != null && newValue >= 0f)
				artifact.poiCharge = newValue;
		}

		private void OnHostHex(byte[] oldValue, byte[] newValue)
		{
			if (newValue == null)
				return;
			// while the client loads, its saved hex inventories are not all there yet: one made now would take
			// in the saved one's items when that one spawns (StarmapHexCellInventoryVisuals), so they wait
			if (GameClient.State == ClientState.InGame)
				ApplyHex(newValue);
			else
				pendingHex = newValue;
		}

		private void ApplyHex(byte[] blob)
		{
			var items = new List<StarmapHexCellInventory.SerializedItem>();
			using (var reader = new BinaryReader(new MemoryStream(blob)))
			{
				int count = reader.ReadInt32();
				for (int i = 0; i < count; i++)
				{
					var item = new StarmapHexCellInventory.SerializedItem(new Tag(reader.ReadString()), reader.ReadSingle());
					item.RecalculateState();
					items.Add(item);
				}
			}
			StarmapHexCellInventory.AllInventories.TryGetValue(entity.Location, out var inventory);
			if (inventory == null && items.Count == 0)
				return;
			if (inventory == null)
				inventory = ClusterGrid.Instance.AddOrGetHexCellInventory(entity.Location);
			// the same list: the hex's hover card keeps it (StatusItemGroup does not take a new one for the same item)
			inventory.Items.Clear();
			inventory.Items.AddRange(items);
			foreach (var item in items)
			{
				// HarvestFromPOI marks what the drill finds as discovered; it runs on the host only
				var element = ElementLoader.GetElement(item.ID);
				if (element != null && !DiscoveredResources.Instance.IsDiscovered(element.tag))
					DiscoveredResources.Instance.Discover(element.tag, element.GetMaterialCategoryTag());
			}
			// the starmap, the info panel, the POI's state machine and the rockets' collectors refresh on this
			inventory.Trigger((int)GameHashes.OnStorageChange);
		}
	}
}

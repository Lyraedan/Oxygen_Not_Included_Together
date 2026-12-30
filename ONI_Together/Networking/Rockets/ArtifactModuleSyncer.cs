using ONI_Together.Networking.Components;
using ONI_Together.Networking.States;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// The artifact in a rocket's artifact bay, as the host has it. The host's module takes it out of its hex as a
	/// new object (ArtifactHarvestModule.HarvestFromHexCell, blocked on clients in RocketFlightPatches); a client makes
	/// the same artifact with the host's NetId (its hex follows the host's, SpacePOISyncer). An artifact a dupe brings
	/// is the client's own copy of it. When the host's bay lets it go, the client's does too, and the item moves on as
	/// any other.
	/// </summary>
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[SyncPriority(140)]
	public class ArtifactModuleSyncer : NetworkBehaviour, ISim1000ms
	{
		// before the NetId: a batch applies them in this order, so the NetId's hook sees the prefab that goes with it
		[SyncVar(SendMode = (int)PacketSendMode.Reliable)]
		private HashedString _artifactPrefab;

		// 0: the bay holds nothing
		[SyncVar(Hook = nameof(OnHostArtifact), SendMode = (int)PacketSendMode.Reliable)]
		private int _artifactNetId;

		[MyCmpGet] private ArtifactModule bay;
		[MyCmpGet] private Storage storage;
		private bool askedHost;

		public override void OnSpawn()
		{
			// the identity first, so OxySync registers this behaviour under the module's NetId (not 0, shared with others)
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
			if (!askedHost && GameClient.State == ClientState.InGame)
			{
				askedHost = true;
				CallCommand(nameof(CmdResend));
			}
		}

		[Command]
		private void CmdResend() => MarkAllDirty();

		/// <summary>The Remove button of a client: the host lets the artifact out, and this bay follows.</summary>
		public void RequestRemove() => CallCommand(nameof(CmdRemove));

		[Command]
		private void CmdRemove()
		{
			// the screen offers Remove only for an occupied bay
			if (bay.Occupant != null)
				bay.OrderRemoveOccupant();
		}

		private void ReadHost()
		{
			var occupant = bay.Occupant;
			if (occupant == null)
			{
				_artifactNetId = 0;
				return;
			}
			// a new artifact gets its NetId when it spawns, a frame after the module took it (0 until then)
			_artifactPrefab = new HashedString(occupant.PrefabID().GetHash());
			_artifactNetId = occupant.GetComponent<KPrefabID>().GetNetId();
		}

		private void OnHostArtifact(int oldValue, int netId)
		{
			var occupant = bay.Occupant;
			if (netId == 0)
			{
				if (occupant != null)
				{
					// not OrderRemoveOccupant: on a client that asks the host
					bay.ClearOccupant();
					RocketLog.Info($"client: artifact bay #{NetId} lets {occupant.name} out, as on the host");
				}
				return;
			}
			if (occupant != null && occupant.GetComponent<KPrefabID>().GetNetId() == netId)
				return;
			var tag = new Tag(_artifactPrefab.HashValue);
			if (NetworkIdentityRegistry.TryGetGameObject(netId, out var artifact))
			{
				// one a dupe brought: the same object, out of the storage that holds it here
				if (artifact.PrefabID() != tag)
				{
					RocketLog.Warn($"client: artifact bay #{NetId}: #{netId} is {artifact.name}, not the host's artifact");
					return;
				}
				if (artifact.TryGetComponent<Pickupable>(out var pickupable) && pickupable.storage != null)
					pickupable.storage.Remove(artifact);
			}
			else if (occupant != null && occupant.PrefabID() == tag)
			{
				// the same artifact already there (a save from before the host's NetId came): it takes the host's
				occupant.AddOrGet<NetworkIdentity>().OverrideNetId(netId);
				return;
			}
			else
			{
				// harvested on the host: made as the hex would make it
				var prefab = Assets.GetPrefab(tag);
				if (prefab == null)
				{
					RocketLog.Warn($"client: artifact bay #{NetId} has no prefab {tag} for the host's artifact #{netId}");
					return;
				}
				artifact = Util.KInstantiate(prefab, transform.GetPosition());
				artifact.SetActive(true);
				artifact.AddOrGet<NetworkIdentity>().OverrideNetId(netId);
			}
			bay.ForceDeposit(artifact);
			storage.Store(artifact);
			RocketLog.Info($"client: artifact bay #{NetId} holds {artifact.name} #{netId}, as on the host");
		}
	}
}

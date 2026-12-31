using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Networking.OxySync.Components;
using System.IO;
using Shared.Profiling;

namespace ONI_Together.Networking.Components
{
	[SerializationConfig(MemberSerialization.OptIn)]
	public class NetworkIdentity : KMonoBehaviour
	{
		[Serialize]
		public int NetId = 0;

		[SkipSaveFileSerialization]
		private bool IsRegistered = false;

		public override void OnSpawn()
		{
			using var _ = Profiler.Scope();

			base.OnSpawn();
			RegisterIdentity();
		}

		public void RegisterIdentity()
		{
			using var _ = Profiler.Scope();

			if (IsRegistered)
				return;

			if (Grid.WidthInCells == 0)
			{
				// DebugConsole.LogWarning($"[NetworkIdentity] Skipping registration for {gameObject.name} - Grid not ready");
				return;
			}

			int oldNetId = NetId;

			// A rocket and its modules fly, land on other pads, and the next rocket is built where they stood,
			// so their cells say nothing about them. An old save can hold two modules with one cell-based id:
			// the second one to load gives it up here.
			bool isRocket = GetComponent<Clustercraft>() != null || GetComponent<RocketModuleCluster>() != null;
			if (isRocket && NetId != 0 && NetworkIdentityRegistry.Exists(NetId)
				&& NetworkIdentityRegistry.TryGet(NetId, out var holder) && holder != this)
			{
				NetId = 0;
			}

			// Try to handle deterministic ID for buildings first
			if (NetId == 0)
			{
				if (isRocket)
				{
					// Like Minions: a unique random NetId below. It is saved with the rocket, and clients take the host's.
				}
				else if (TryGetComponent<Building>(out var building))
				{
					int detId = NetIdHelper.GetDeterministicBuildingId(gameObject);
					if (detId != 0)
					{
						NetId = detId;
					}
				}
				else if (TryGetComponent<MinionIdentity>(out var minionComp) || (TryGetComponent<KPrefabID>(out var kpid) && (kpid.HasTag(GameTags.BaseMinion) || kpid.HasTag(GameTags.Creature))) || TryGetComponent<CreatureBrain>(out var brainComp))
				{
					// Minions and Creatures must ALWAYS receive unique random NetIds to prevent collisions/overwrites!
					NetId = 0;
				}
				else if(TryGetComponent<Workable>(out var workable))
				{
					int detId = NetIdHelper.GetDeterministicWorkableId(gameObject);
					if (detId != 0)
					{
						NetId = detId;
					}
				}
				else
				{
					int detId = NetIdHelper.GetDeterministicEntityId(gameObject);
					if (detId != 0)
					{
						NetId = detId;
					}
				}
				//DebugConsole.Log($"[NetworkIdentity] Generated Deterministic NetId {NetId} for {gameObject.name}");
			}

			if (NetId == 0)
			{
				NetId = NetworkIdentityRegistry.Register(this);
				//DebugConsole.Log($"[NetworkIdentity] Generated Random NetId {NetId} for {gameObject.name}");
			}
			else
			{
				NetworkIdentityRegistry.RegisterExisting(this, NetId);
				// DebugConsole.Log($"[NetworkIdentity] Registered Existing NetId {NetId} for {gameObject.name}");
			}
			IsRegistered = true;

			if (NetId != oldNetId)
				OxySyncManager.OnIdentityNetIdChanged(this, oldNetId, NetId);
		}

		/// <summary>
		/// This will be primarily used when the host spawns in an object and the client and host need to sync the netid
		/// </summary>
		/// <param name="netIdOverride"></param>
		public void OverrideNetId(int netIdOverride)
		{
			using var _ = Profiler.Scope();

			int oldNetId = NetId;
			// Unregister old NetId only if it still resolves to this identity. A deferred
			// destruction of an older object must not remove a newer replacement's mapping.
			if (oldNetId != netIdOverride)
				NetworkIdentityRegistry.Unregister(this);

			// Override internal value
			NetId = netIdOverride;
			IsRegistered = true;

			// Re-register with new NetId
			NetworkIdentityRegistry.RegisterOverride(this, netIdOverride);

			OxySyncManager.OnIdentityNetIdChanged(this, oldNetId, netIdOverride);

			//DebugConsole.Log($"[NetworkIdentity] Overridden NetId. New NetId = {NetId} for {gameObject.name}");
		}


		public override void OnCleanUp()
		{
			using var _ = Profiler.Scope();

			RemoteProgressRegistry.Clear(NetId);
			NetworkIdentityRegistry.Unregister(this);
			//DebugConsole.Log($"[NetworkIdentity] Unregistered NetId {NetId} for {gameObject.name}");
			base.OnCleanUp();
		}
	}
}

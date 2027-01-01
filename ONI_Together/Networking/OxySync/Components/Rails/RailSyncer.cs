using System.Collections.Generic;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Networking.OxySync.Codecs.Rails;
using Shared.Intervals;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// Syncs items on conveyor rails. Only the host runs the flow, clients just show it.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[SyncPriority(250)]
	public class RailSyncer : NetworkBehaviour, IIntervalTickable
	{
		public static RailSyncer Instance { get; private set; }

		// no flow ticks while paused, but players can still scroll
		private const float IdleInterval = 1f;
		private const float SubscribeRetryInterval = 2f;
		private const float RepairInterval = 1f;
		private const int MaxBlobBytes = 800;

		private int _worldSignature;

		private readonly Dictionary<ulong, RailViewState> _views = new Dictionary<ulong, RailViewState>();
		private readonly Dictionary<int, RailItem> _hostItems = new Dictionary<int, RailItem>();
		private readonly List<(int Group, RailCell Cell)> _hostCells = new List<(int, RailCell)>();
		private readonly List<ulong> _gonePlayers = new List<ulong>();
		private bool _flowTicked;

		private readonly ClientRailItems _client = new ClientRailItems();
		private RailBatch _incoming;
		private bool _subscribed;

		public override void OnSpawn()
		{
			NetId = nameof(RailSyncer).GetHashCode();
			base.OnSpawn();
			Instance = this;
			InterestGroup = -1;
		}

		public override void OnCleanUp()
		{
			if (Instance == this)
				Instance = null;
			base.OnCleanUp();
		}

		public void NotifyFlowTick()
		{
			_flowTicked = true;
		}

		public void OnClientRailRemoved(int cell)
		{
			_client.OnRailRemoved(cell);
		}

		private void Update()
		{
			using var _ = Profiler.Scope();
			bool ready = inSession && Game.Instance != null && Game.Instance.isSpawned && Game.Instance.solidConduitFlow != null;
			int signature = ready ? Game.Instance.GetInstanceID() : 0;
			if (signature != _worldSignature)
				ResetWorld(signature);
			if (!ready)
				return;

			if (isServer)
				UpdateHost();
		}

		private void ResetWorld(int signature)
		{
			_worldSignature = signature;
			_views.Clear();
			_flowTicked = false;
			_client.Clear();
			_incoming = null;
			_subscribed = false;
		}

		// --- Host side ---

		// The rails stand still while the game is paused, but someone may still have changed them.
		[Every(IdleInterval)]
		private void SendWhileIdleOnInterval()
		{
			if (isServer && inSession)
				_flowTicked = true;
		}

		private void UpdateHost()
		{
			if (_views.Count == 0)
				return;
			if (!_flowTicked)
				return;
			_flowTicked = false;

			_gonePlayers.Clear();
			foreach (ulong player in _views.Keys)
			{
				if (!MultiplayerSession.ConnectedPlayers.ContainsKey(player))
					_gonePlayers.Add(player);
			}
			for (int i = 0; i < _gonePlayers.Count; i++)
				_views.Remove(_gonePlayers[i]);

			CaptureRails();
			foreach (var kvp in _views)
				SendChanges(kvp.Key, kvp.Value);
		}

		private void CaptureRails()
		{
			_hostCells.Clear();
			_hostItems.Clear();
			var flow = Game.Instance.solidConduitFlow;
			var soa = flow.GetSOAInfo();
			for (int i = 0; i < soa.NumEntries; i++)
			{
				int cell = soa.GetCell(i);
				if (!Grid.IsValidCell(cell))
					continue;

				var state = new RailCell { Cell = cell, Direction = (byte)soa.GetLastFlowInfo(i).direction };
				var pickupable = flow.GetPickupable(flow.GetContents(cell).pickupableHandle);
				if (pickupable != null && TryCapture(pickupable, out var item))
				{
					state.ItemId = item.Id;
					_hostItems[item.Id] = item;
				}
				_hostCells.Add((WorldChunkHelper.GetGroupId(Grid.WorldIdx[cell], cell), state));
			}
		}

		private static bool TryCapture(Pickupable pickupable, out RailItem item)
		{
			item = default;
			var element = pickupable.PrimaryElement;
			if (element == null || element.Mass <= 0f || element.Temperature <= 0f)
				return false;
			item = new RailItem
			{
				Id = pickupable.gameObject.GetInstanceID(),
				PrefabHash = pickupable.PrefabID().GetHashCode(),
				ElementId = (int)element.ElementID,
				Mass = element.Mass,
				Temperature = element.Temperature,
				DiseaseIdx = element.DiseaseIdx,
				DiseaseCount = element.DiseaseCount,
			};
			return true;
		}

		private void SendChanges(ulong player, RailViewState view)
		{
			var visible = new List<RailCell>();
			for (int i = 0; i < _hostCells.Count; i++)
			{
				if (InterestGroupManager.IsPlayerInGroup(player, _hostCells[i].Group))
					visible.Add(_hostCells[i].Cell);
			}

			var items = new List<RailItem>();
			var cells = new List<RailCell>();
			view.Diff(visible, _hostItems, items, cells);
			if (items.Count == 0 && cells.Count == 0 && !view.NeedsReset)
				return;

			var parts = RailBatchCodec.Split(items, cells, view.NeedsReset, MaxBlobBytes);
			view.NeedsReset = false;
			for (int i = 0; i < parts.Count; i++)
				CallTargetRpc(player, nameof(TargetRpcRailBatch), RailBatchCodec.Instance.Encode(parts[i]));
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdSubscribe(ulong playerId)
		{
			using var _ = Profiler.Scope();
			if (!isServer || playerId == MultiplayerSession.HostUserID || !MultiplayerSession.ConnectedPlayers.ContainsKey(playerId))
				return;
			_views[playerId] = new RailViewState();
		}

		// --- Client side ---

		[Every(SubscribeRetryInterval)]
		private void SubscribeOnInterval()
		{
			if (IsClientReady && !_subscribed)
				CallCommand(nameof(CmdSubscribe), MultiplayerSession.LocalUserID);
		}

		[Every(RepairInterval)]
		private void RepairOnInterval()
		{
			if (IsClientReady && _subscribed)
				_client.Repair();
		}

		// Update clears the signature when the colony is gone.
		private bool IsClientReady => !isServer && isClient && inSession && _worldSignature != 0
			&& Game.Instance != null && Game.Instance.solidConduitFlow != null;

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetRpcRailBatch(byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (isServer || !inSession || _worldSignature == 0 || Game.Instance == null
				|| Game.Instance.GetInstanceID() != _worldSignature)
				return;
			if (!RailBatchCodec.Instance.TryDecode(blob, out var part))
			{
				DebugConsole.LogWarning("[RailSyncer] Malformed rail batch, asking for the full state");
				_incoming = null;
				_subscribed = false;
				return;
			}

			if (part.Reset)
			{
				_incoming = null;
				_subscribed = true;
			}
			else if (!_subscribed)
			{
				return;
			}

			// an item can be in two parts when it moves, so wait for all of them
			_incoming ??= new RailBatch();
			_incoming.Items.AddRange(part.Items);
			_incoming.Cells.AddRange(part.Cells);
			if (!part.IsLast)
				return;

			var complete = _incoming;
			_incoming = null;
			_client.Apply(complete.Items, complete.Cells);
		}
	}
}

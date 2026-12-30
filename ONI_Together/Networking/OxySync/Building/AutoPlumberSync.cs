using System.Collections;
using System.Collections.Generic;
using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.World;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Building
{
	internal enum AutoPlumberOperation
	{
		All = 0,
		Electrical = 1,
		LiquidAndGas = 2,
		SolidOre = 3,
		Minion = 4,
	}

	internal static class AutoPlumberSync
	{
		private const float PumpConfigBroadcastDelay = 0.5f;

		private static int _hostDepth;
		private static HashSet<GameObject> _pumpsBefore;

		internal static bool RunOnHost(global::Building building, AutoPlumberOperation operation)
		{
			if (building == null)
				return false;

			switch (operation)
			{
				case AutoPlumberOperation.All:
					DevAutoPlumber.AutoPlumbBuilding(building);
					return true;
				case AutoPlumberOperation.Electrical:
					DevAutoPlumber.DoElectricalPlumbing(building);
					return true;
				case AutoPlumberOperation.LiquidAndGas:
					DevAutoPlumber.DoLiquidAndGasPlumbing(building);
					return true;
				case AutoPlumberOperation.SolidOre:
					DevAutoPlumber.SetupSolidOreDelivery(building);
					return true;
				case AutoPlumberOperation.Minion:
					return SpawnMinion(building);
				default:
					return false;
			}
		}

		private static bool SpawnMinion(global::Building building)
		{
			if (building == null)
				return false;

			// Matches AutoPlumberSideScreen.SpawnMinion for host-authoritative execution.
			var stats = new MinionStartingStats(is_starter_minion: false, null, null, isDebugMinion: true);
			Vector3 position = Grid.CellToPos(Grid.PosToCell(building), CellAlignment.Bottom, Grid.SceneLayer.Move);
			return SpawnUtils.SpawnMinion(stats, position) != null;
		}

		internal static bool BeginHostOperation()
		{
			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsHost)
				return false;

			if (_hostDepth == 0)
				_pumpsBefore = CapturePumps();
			_hostDepth++;
			return true;
		}

		internal static void EndHostOperation()
		{
			if (_hostDepth <= 0)
				return;

			_hostDepth--;
			if (_hostDepth > 0)
				return;

			var before = _pumpsBefore;
			_pumpsBefore = null;
			BroadcastNewPumpTags(before);
		}

		private static HashSet<GameObject> CapturePumps()
		{
			var pumps = new HashSet<GameObject>();
			var completes = global::Components.BuildingCompletes.Items;
			for (int i = 0; i < completes.Count; i++)
			{
				var complete = completes[i];
				if (complete != null && complete.GetComponent<DevPump>() != null)
					pumps.Add(complete.gameObject);
			}
			return pumps;
		}

		private static void BroadcastNewPumpTags(HashSet<GameObject> before)
		{
			if (before == null || !MultiplayerSession.InActiveSession || !MultiplayerSession.IsHost)
				return;

			var pumps = new List<GameObject>();
			var tags = new List<string>();
			var completes = global::Components.BuildingCompletes.Items;
			for (int i = 0; i < completes.Count; i++)
			{
				var complete = completes[i];
				if (complete == null || before.Contains(complete.gameObject))
					continue;
				var pump = complete.GetComponent<DevPump>();
				if (pump == null || !pump.SelectedTag.IsValid)
					continue;
				pumps.Add(complete.gameObject);
				tags.Add(pump.SelectedTag.Name);
			}

			if (pumps.Count > 0)
				CoroutineRunner.RunOne(DelayedBroadcastPumpTags(pumps, tags));
		}

		private static IEnumerator DelayedBroadcastPumpTags(List<GameObject> pumps, List<string> tags)
		{
			yield return new WaitForSecondsRealtime(PumpConfigBroadcastDelay);
			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsHost)
				yield break;

			using var _ = Profiler.Scope();
			for (int i = 0; i < pumps.Count; i++)
			{
				var pump = pumps[i];
				if (pump == null)
					continue;

				var identity = pump.AddOrGet<NetworkIdentity>();
				if (identity.NetId == 0)
					identity.RegisterIdentity();

				PacketSender.SendToAllClients(new BuildingConfigPacket
				{
					NetId = identity.NetId,
					Cell = Grid.PosToCell(pump),
					ConfigHash = "FilterTagString".GetHashCode(),
					ConfigType = BuildingConfigType.String,
					StringValue = tags[i],
				});
			}
		}
	}
}

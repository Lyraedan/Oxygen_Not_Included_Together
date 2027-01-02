using System;
using KSerialization;
using Shared.Intervals;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// Which recipe is being made. Clients don't start orders on their own anymore.
	[SkipSaveFileSerialization]
	public class FabricatorOrderSyncer : NetworkBehaviour, IIntervalTickable
	{
		private const float CheckInterval = 0.5f;

		[MyCmpGet]
		private ComplexFabricator _fabricator;

		[SyncVar(Hook = nameof(OnRecipeChanged), SendMode = (int)PacketSendMode.Reliable)]
		private string _recipe = "";

		[SyncVar(Hook = nameof(OnOpenOrdersChanged), SendMode = (int)PacketSendMode.Reliable)]
		private bool _openOrders;

		[Every(CheckInterval)]
		private void CheckOnInterval()
		{
			if (!isServer || !inSession || _fabricator == null)
				return;
			_recipe = _fabricator.CurrentWorkingOrder?.id ?? "";
			_openOrders = _fabricator.hasOpenOrders;
		}

		private void OnRecipeChanged(string oldValue, string newValue) => Apply(newValue, _openOrders);

		private void OnOpenOrdersChanged(bool oldValue, bool newValue) => Apply(_recipe, newValue);

		private void Apply(string recipe, bool openOrders)
		{
			using var _ = Profiler.Scope();
			if (isServer || _fabricator == null)
				return;
			_fabricator.workingOrderIdx = Array.FindIndex(_fabricator.GetRecipes(), r => r.id == recipe);
			_fabricator.hasOpenOrders = openOrders;
			_fabricator.Trigger((int)GameHashes.FabricatorOrdersUpdated, _fabricator);
		}
	}
}

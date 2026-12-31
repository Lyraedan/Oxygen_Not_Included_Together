using KSerialization;
using Shared.Intervals;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Clients never have a working order, so ComplexFabricatorWorkable.OnStartWork
	// can't show the product there. The host sends the recipe it is showing instead.
	[SkipSaveFileSerialization]
	[SyncPriority(0)]
	public class FabricationVisualSyncer : NetworkBehaviour, IIntervalTickable
	{
		[MyCmpGet]
		private ComplexFabricator _fabricator;
		[MyCmpGet]
		private ComplexFabricatorWorkable _workable;

		private GameObject _shownVisualizer;

		[SyncVar(Hook = nameof(OnRecipeChanged), SendMode = (int)PacketSendMode.Reliable)]
		private string _recipeId = string.Empty;

		[Every(100, IntervalUnit.Milliseconds)]
		private void PublishRecipeOnInterval()
		{
			if (!inSession || !isServer || _fabricator == null || _workable == null)
				return;

			PublishRecipe();
		}

		[Every(0.05f)]
		private void UpdateOrderProgressOnInterval()
		{
			if (!inSession || isServer || _fabricator == null || _workable == null)
				return;

			if (_workable.visualizer != null)
				_workable.meter?.SetPositionPercent(_fabricator.OrderProgress); // moves the product
		}

		private void PublishRecipe()
		{
			var visualizer = _workable.visualizer;
			if (visualizer == null)
			{
				_shownVisualizer = null;
				_recipeId = string.Empty;
				return;
			}

			// A canceled order keeps its product on screen while the next order is already set,
			// so only read the recipe when a new visualizer appears.
			if (visualizer == _shownVisualizer)
				return;
			_shownVisualizer = visualizer;
			_recipeId = _workable.CurrentWorkingOrder?.id ?? string.Empty;
		}

		private void OnRecipeChanged(string oldValue, string newValue)
		{
			if (isServer || _workable == null)
				return;

			var recipe = string.IsNullOrEmpty(newValue) ? null : ComplexRecipeManager.Get().GetRecipe(newValue);
			if (recipe == null || _workable.meter == null)
				_workable.DestroyVisualizer();
			else
				_workable.InstantiateVisualizer(recipe);
		}
	}
}

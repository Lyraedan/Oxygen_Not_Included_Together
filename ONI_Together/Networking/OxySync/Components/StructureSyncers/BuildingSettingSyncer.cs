using KSerialization;
using ONI_Together.Misc;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// A setting from a building's side screen. It compares what is set instead of patching every button,
	// so copied settings are covered as well.
	[SkipSaveFileSerialization]
	public abstract class BuildingSettingSyncer : NetworkBehaviour
	{
		private const float CheckInterval = 0.25f;
		// Time for the host to answer, or its old value would undo the change.
		private const float AnswerTime = 2f;

		[SyncVar(SendMode = (int)PacketSendMode.Reliable)]
		private string _item = "";

		[SyncVar(SendMode = (int)PacketSendMode.Reliable)]
		private float _amount;

		private string _knownItem;
		private float _knownAmount;
		private float _timer;
		private float _answerTimer;

		protected virtual Tag Item { get => Tag.Invalid; set { } }
		protected virtual float Amount { get => 0f; set { } }
		protected virtual bool IsAllowed(Tag item) => true;

		public override void OnSpawn()
		{
			base.OnSpawn();
			_item = _knownItem = Item.Name ?? "";
			_amount = _knownAmount = Amount;
		}

		private void Update()
		{
			if (!inSession || !isSpawned)
				return;
			_timer += Time.unscaledDeltaTime;
			if (_timer < CheckInterval)
				return;
			_answerTimer -= _timer;
			_timer = 0f;

			using var _ = Profiler.Scope();
			string item = Item.Name ?? "";
			float amount = Amount;
			if (isServer)
			{
				_item = item;
				_amount = amount;
				return;
			}

			if (item != _knownItem || amount != _knownAmount)
			{
				_knownItem = item;
				_knownAmount = amount;
				_answerTimer = AnswerTime;
				CallCommand(nameof(CmdSet), item, amount);
			}
			else if (_answerTimer <= 0f && (item != _item || amount != _amount))
			{
				Set(_item, _amount);
			}
			UpdateClient();
		}

		protected virtual void UpdateClient() { }

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdSet(string item, float amount)
		{
			using var _ = Profiler.Scope();
			if (isServer && item != null && !float.IsNaN(amount) && IsAllowed(new Tag(item)))
				Set(item, amount);
		}

		private void Set(string item, float amount)
		{
			if (item != (Item.Name ?? ""))
				Item = new Tag(item);
			if (amount != Amount)
				Amount = amount;
			// The building may round it or refuse it. That is no change by the player.
			_knownItem = Item.Name ?? "";
			_knownAmount = Amount;

			var details = DetailsScreen.Instance;
			if (details != null && details.target == gameObject && details.gameObject.activeInHierarchy && !Utils.IsEditingInputField())
				details.Refresh(gameObject);
		}
	}

	[SkipSaveFileSerialization]
	public class StorageTileSyncer : BuildingSettingSyncer
	{
		private StorageTile.Instance _tile;

		[MyCmpGet]
		private Storage _storage;

		public override void OnSpawn()
		{
			_tile = gameObject.GetSMI<StorageTile.Instance>();
			base.OnSpawn();
		}

		protected override Tag Item
		{
			get => _tile.TargetTag;
			set => _tile.SetTargetItem(value);
		}

		protected override float Amount
		{
			get => _tile.UserMaxCapacity;
			set => _tile.UserMaxCapacity = Mathf.Clamp(value, _tile.MinCapacity, _tile.MaxCapacity);
		}

		protected override bool IsAllowed(Tag item)
		{
			var prefab = item == StorageTile.INVALID_TAG ? null : Assets.GetPrefab(item);
			return item == StorageTile.INVALID_TAG || (prefab != null && prefab.HasAnyTags(_storage.storageFilters));
		}

		// A dupe has to switch the tile over, and on clients none ever will. The new filter does come from the
		// host, but the tile waits for its fucking errand forever unless someone tells it.
		protected override void UpdateClient()
		{
			if (_tile.IsInsideState(_tile.sm.change) && !_tile.IsPendingChange)
				gameObject.Trigger((int)GameHashes.StorageTileTargetItemChanged);
		}
	}

	[SkipSaveFileSerialization]
	public class RehydratorSyncer : BuildingSettingSyncer
	{
		[MyCmpGet]
		private FoodRehydrator.DehydratedManager _rehydrator;

		protected override Tag Item
		{
			get => _rehydrator.ChosenContent;
			set => _rehydrator.ChosenContent = value;
		}

		protected override bool IsAllowed(Tag item)
		{
			var prefab = item == GameTags.Dehydrated ? null : Assets.GetPrefab(item);
			return item == GameTags.Dehydrated || (prefab != null && prefab.HasTag(GameTags.Dehydrated));
		}
	}

	// Liquid tepidizer and astronaut training center
	[SkipSaveFileSerialization]
	public class TurboModeSyncer : BuildingSettingSyncer
	{
		private ITurboModeControl _control;

		public override void OnSpawn()
		{
			_control = GetComponent<ITurboModeControl>() ?? gameObject.GetSMI<ITurboModeControl>();
			base.OnSpawn();
		}

		protected override float Amount
		{
			get => _control.IsTurboModeActive ? 1f : 0f;
			set => _control.SetTurboModeActive(value > 0.5f);
		}
	}
}

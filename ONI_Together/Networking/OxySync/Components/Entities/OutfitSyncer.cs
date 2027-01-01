using System;
using System.Collections.Generic;
using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// The clothes a player picked for a duplicant.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[SyncPriority(200)]
	public class OutfitSyncer : NetworkBehaviour
	{
		private const char TypeSeparator = '\n';
		private const char ItemSeparator = ',';

		private static readonly ClothingOutfitUtility.OutfitType[] Types =
		{
			ClothingOutfitUtility.OutfitType.Clothing,
			ClothingOutfitUtility.OutfitType.AtmoSuit,
			ClothingOutfitUtility.OutfitType.JetSuit,
		};

		[MyCmpGet]
		private WearableAccessorizer _accessorizer;

		[SyncVar(Hook = nameof(OnOutfitsChanged), SendMode = (int)PacketSendMode.Reliable)]
		private string _outfits = "";

		// What everyone agreed on, per type. Can contain items that are missing here.
		private readonly string[] _shared = new string[Types.Length];
		private bool _applying;

		internal bool IsApplyingSyncedOutfit => _applying;

		public override void OnSpawn()
		{
			base.OnSpawn();
			InterestGroup = -1;
			for (int i = 0; i < Types.Length; i++)
				_shared[i] = Read(i);
			_outfits = JoinShared();
		}

		private string JoinShared() => string.Join(TypeSeparator.ToString(), _shared);

		private string Read(int type) => string.Join(ItemSeparator.ToString(), _accessorizer.GetClothingItemsIds(Types[type]));

		// Without the items from a DLC or a mod that this player doesn't have. Those show the default.
		private static List<Database.ClothingItemResource> FindItems(string ids)
		{
			var items = new List<Database.ClothingItemResource>();
			foreach (var id in ids.Split(new[] { ItemSeparator }, StringSplitOptions.RemoveEmptyEntries))
			{
				var item = Db.Get().Permits.ClothingItems.TryGet(id);
				if (item != null)
					items.Add(item);
			}
			return items;
		}

		private bool IsShown(int type, string ids)
		{
			string[] shown = _accessorizer.GetClothingItemsIds(Types[type]);
			var available = FindItems(ids);
			if (shown.Length != available.Count)
				return false;
			if (shown.Length == 0)
				return true;

			var expected = new string[available.Count];
			for (int i = 0; i < available.Count; i++)
				expected[i] = available[i].Id;
			Array.Sort(shown, StringComparer.Ordinal);
			Array.Sort(expected, StringComparer.Ordinal);
			for (int i = 0; i < shown.Length; i++)
			{
				if (!string.Equals(shown[i], expected[i], StringComparison.Ordinal))
					return false;
			}
			return true;
		}

		// Called after the outfit changed here. Only sends the type that changed, because we used to send the
		// whole wardrobe and stripped everyone else of the items we don't own. Real fucking classy.
		internal void OnApplied()
		{
			using var _ = Profiler.Scope();
			if (_applying || !isSpawned)
				return;
			for (int i = 0; i < Types.Length; i++)
			{
				// Missing items are omitted from the local display, so compare against the
				// locally available subset and retain the full authoritative IDs.
				if (IsShown(i, _shared[i]))
					continue;
				_shared[i] = Read(i);
				if (MultiplayerSession.InActiveSession && MultiplayerSession.IsClient)
					CallCommand(nameof(CmdSetOutfit), i, _shared[i]);
				else
					_outfits = JoinShared();
			}
		}

		// Passed on as it is, even when the host doesn't have an item. Others may have it.
		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdSetOutfit(int type, string ids)
		{
			if (!isServer || type < 0 || type >= Types.Length || ids == null || ids.IndexOf(TypeSeparator) >= 0)
				return;
			Apply(type, ids);
			_outfits = JoinShared();
		}

		private void OnOutfitsChanged(string oldValue, string newValue)
		{
			if (isServer)
				return;
			var parts = newValue.Split(TypeSeparator);
			if (parts.Length != Types.Length)
				return;
			for (int i = 0; i < Types.Length; i++)
				Apply(i, parts[i]);
		}

		private void Apply(int type, string ids)
		{
			using var _ = Profiler.Scope();
			_shared[type] = ids;
			if (IsShown(type, ids))
				return;
			_applying = true;
			try
			{
				_accessorizer.ApplyClothingItems(Types[type], FindItems(ids));
			}
			finally
			{
				_applying = false;
			}
		}
	}
}

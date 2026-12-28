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

		private bool _applying;

		public override void OnSpawn()
		{
			base.OnSpawn();
			InterestGroup = -1;
			_outfits = Read();
		}

		private string Read()
		{
			var outfits = new string[Types.Length];
			for (int i = 0; i < Types.Length; i++)
				outfits[i] = string.Join(ItemSeparator.ToString(), _accessorizer.GetClothingItemsIds(Types[i]));
			return string.Join(TypeSeparator.ToString(), outfits);
		}

		// Called after the outfit changed here.
		internal void OnApplied()
		{
			using var _ = Profiler.Scope();
			if (_applying || !isSpawned)
				return;
			string outfits = Read();
			if (outfits == _outfits)
				return;
			if (MultiplayerSession.InActiveSession && MultiplayerSession.IsClient)
				CallCommand(nameof(CmdSetOutfits), outfits);
			else
				_outfits = outfits;
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdSetOutfits(string outfits)
		{
			if (!isServer)
				return;
			Apply(outfits);
			_outfits = Read();
		}

		private void OnOutfitsChanged(string oldValue, string newValue)
		{
			if (!isServer && Read() != newValue)
				Apply(newValue);
		}

		private void Apply(string outfits)
		{
			using var _ = Profiler.Scope();
			var parts = outfits.Split(TypeSeparator);
			if (parts.Length != Types.Length)
				return;
			_applying = true;
			try
			{
				for (int i = 0; i < Types.Length; i++)
				{
					if (parts[i] == string.Join(ItemSeparator.ToString(), _accessorizer.GetClothingItemsIds(Types[i])))
						continue;
					var items = new List<Database.ClothingItemResource>();
					foreach (var id in parts[i].Split(new[] { ItemSeparator }, StringSplitOptions.RemoveEmptyEntries))
					{
						var item = Db.Get().Permits.ClothingItems.TryGet(id);
						if (item != null)
							items.Add(item);
					}
					_accessorizer.ApplyClothingItems(Types[i], items);
				}
			}
			finally
			{
				_applying = false;
			}
		}
	}
}

using System;
using System.Collections.Generic;
using System.IO;
using KSerialization;
using ONI_Together.DebugTools;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Which plant mutations the colony has found and which of them are identified.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class MutationSyncer : NetworkBehaviour
	{
		private const float CheckInterval = 1f;

		private static readonly int CatalogHash = nameof(_catalog).GetHashCode();

		internal sealed class Entry
		{
			public string Species;
			public string[] Mutations;
			public bool Identified;
		}

		[SyncVar(SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _catalog = Array.Empty<byte>();

		private float _timer;
		private int _sentCount;
		private byte[] _applied;
		private PlantSubSpeciesCatalog _current;

		public override void OnSpawn()
		{
			NetId = nameof(MutationSyncer).GetHashCode();
			base.OnSpawn();
			SyncInterval = 0.1f;
		}

		private void Update()
		{
			if (!inSession)
			{
				// The next colony has its own plants.
				_catalog = Array.Empty<byte>();
				_current = null;
				return;
			}
			_timer += Time.unscaledDeltaTime;
			if (_timer < CheckInterval)
				return;
			_timer = 0f;

			var catalog = PlantSubSpeciesCatalog.Instance;
			if (catalog == null || !catalog.isSpawned || !DlcManager.FeaturePlantMutationsEnabled())
				return;

			bool loaded = _current != catalog;
			_current = catalog;
			if (isServer)
			{
				// Nothing ever gets removed from it, so the count is enough. Lazy? Yes. It's 3 AM, shut up.
				int count = Count(catalog);
				if (!loaded && count == _sentCount)
					return;
				_sentCount = count;
				_catalog = Encode(Read(catalog));
			}
			else
			{
				if (loaded)
				{
					_applied = null;
					// Something may have been found while this player was loading.
					CallCommand(nameof(CmdRequest));
				}
				if (_catalog != _applied)
				{
					_applied = _catalog;
					Apply(catalog, _catalog);
				}
			}
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequest()
		{
			if (isServer)
				MarkSyncVarAsDirty(CatalogHash);
		}

		private static int Count(PlantSubSpeciesCatalog catalog)
		{
			int count = catalog.identifiedSubSpecies.Count;
			foreach (var species in catalog.discoveredSubspeciesBySpecies)
				count += species.Value.Count;
			return count;
		}

		private static List<Entry> Read(PlantSubSpeciesCatalog catalog)
		{
			var entries = new List<Entry>();
			foreach (var species in catalog.discoveredSubspeciesBySpecies)
			{
				foreach (var info in species.Value)
				{
					// Every game knows the originals by itself.
					if (!info.IsOriginal)
						entries.Add(new Entry { Species = species.Key.Name, Mutations = info.mutationIDs.ToArray(), Identified = catalog.IsSubSpeciesIdentified(info.ID) });
				}
			}
			return entries;
		}

		private static void Apply(PlantSubSpeciesCatalog catalog, byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (blob == null || blob.Length == 0)
				return;
			if (!TryDecode(blob, out var entries))
			{
				DebugConsole.LogWarning("[MutationSyncer] Could not read the mutations from the host");
				return;
			}

			bool found = false;
			foreach (var entry in entries)
			{
				var info = new PlantSubSpeciesCatalog.SubSpeciesInfo(new Tag(entry.Species), new List<string>(entry.Mutations));
				if (!catalog.discoveredSubspeciesBySpecies.TryGetValue(info.speciesID, out var known))
					continue;
				if (!known.Contains(info))
				{
					// Not DiscoverSubSpecies: that one wants the seed for its notification.
					known.Add(info);
					found = true;
				}
				if (entry.Identified)
					catalog.IdentifySubSpecies(info.ID);
			}
			if (!found)
				return;
			// The names of all plants of a species change with its first mutation.
			foreach (MutantPlant plant in global::Components.MutantPlants)
				plant.UpdateNameAndTags();
		}

		internal static byte[] Encode(List<Entry> entries)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			writer.Write(entries.Count);
			foreach (var entry in entries)
			{
				writer.Write(entry.Species);
				writer.Write(entry.Identified);
				writer.Write((byte)entry.Mutations.Length);
				foreach (var mutation in entry.Mutations)
					writer.Write(mutation);
			}
			writer.Flush();
			return stream.ToArray();
		}

		internal static bool TryDecode(byte[] blob, out List<Entry> entries)
		{
			entries = new List<Entry>();
			if (blob == null)
				return false;
			try
			{
				using var reader = new BinaryReader(new MemoryStream(blob));
				int count = reader.ReadInt32();
				for (int i = 0; i < count; i++)
				{
					var entry = new Entry { Species = reader.ReadString(), Identified = reader.ReadBoolean(), Mutations = new string[reader.ReadByte()] };
					for (int j = 0; j < entry.Mutations.Length; j++)
						entry.Mutations[j] = reader.ReadString();
					entries.Add(entry);
				}
				return true;
			}
			catch (IOException)
			{
				return false;
			}
		}
	}
}

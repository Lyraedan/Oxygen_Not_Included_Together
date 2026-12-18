using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Rockets;
using System.Collections.Generic;
using System.Reflection;

namespace ONI_Together.Patches.World
{
	/// <summary>
	/// Space POIs (drillable fields, artifact sites) carry the host's state (<see cref="SpacePOISyncer"/>). They get
	/// their NetworkIdentity in the prefab, so the NetId is saved with them and a client loads the host's.
	/// </summary>
	internal static class SpacePOIPatches
	{
		/// <summary>
		/// Each space POI prefab as it is registered. Not a postfix on HarvestablePOIConfig / ArtifactPOIConfig:
		/// patching any of their methods runs their static initialisers when the mod loads, before the database they
		/// read exists, and the mod fails to load.
		/// </summary>
		[HarmonyPatch(typeof(Assets), nameof(Assets.AddPrefab))]
		public static class Assets_AddPrefab_Patch
		{
			public static void Postfix(KPrefabID prefab)
			{
				if (prefab == null || (!prefab.TryGetComponent<HarvestablePOIClusterGridEntity>(out _) && !prefab.TryGetComponent<ArtifactPOIClusterGridEntity>(out _)))
					return;
				prefab.gameObject.AddOrGet<NetworkIdentity>();
				prefab.gameObject.AddOrGet<SpacePOISyncer>();
			}
		}

		/// <summary>The artifact a site puts in its hex is a random pick (ArtifactSelector): the host's comes by its hex.</summary>
		[HarmonyPatch(typeof(ArtifactPOIStates.Instance), nameof(ArtifactPOIStates.Instance.SpawnArtifactOnHexCell))]
		public static class ArtifactPOIStates_SpawnArtifactOnHexCell_Patch
		{
			public static bool Prefix() => !MultiplayerSession.IsClient;
		}

		/// <summary>
		/// The daily recharge of a POI: the host's value comes as a SyncVar, which is not sent again when it
		/// arrives before the client's own new day; a recharge on the client after it would stay until the next day.
		/// </summary>
		[HarmonyPatch]
		public static class POIStates_RechargePOI_Patch
		{
			internal static IEnumerable<MethodBase> TargetMethods()
			{
				yield return AccessTools.Method(typeof(HarvestablePOIStates.Instance), nameof(HarvestablePOIStates.Instance.RechargePOI));
				yield return AccessTools.Method(typeof(ArtifactPOIStates.Instance), nameof(ArtifactPOIStates.Instance.RechargePOI));
			}

			public static bool Prefix() => !MultiplayerSession.IsClient;
		}
	}
}

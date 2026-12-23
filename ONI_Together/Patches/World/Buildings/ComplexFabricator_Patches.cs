using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Networking.Packets.World.Buildings;
using Shared.Profiling;
using System.Collections.Generic;
using UnityEngine;

namespace ONI_Together.Patches.World.Buildings
{
	internal class ComplexFabricator_Patches
	{
		private const float SEND_INTERVAL = 0.5f;
		private static readonly Dictionary<int, float> _nextSendTime = new();

		[HarmonyPatch(typeof(ComplexFabricatorWorkable), nameof(ComplexFabricatorWorkable.UpdateOrderProgress))]
		public class ComplexFabricatorWorkable_UpdateOrderProgress_Patch
		{
			public static void Postfix(ComplexFabricatorWorkable __instance)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.IsHost || !MultiplayerSession.InActiveSession || __instance.IsNullOrDestroyed())
					return;

				if (!__instance.TryGetComponent<ComplexFabricator>(out var fabricator) || fabricator == null || fabricator.IsNullOrDestroyed())
					return;

				int netId = fabricator.GetNetId();
				if (netId == 0)
					return;

				float now = Time.time;
				if (_nextSendTime.TryGetValue(netId, out float next) && now < next)
					return;

				_nextSendTime[netId] = now + SEND_INTERVAL;
				PacketSender.SendToAllClients(WorkableProgressPacket.CreateComplexFabricator(fabricator, showProgressBar: true), PacketSendMode.Unreliable);
			}
		}

		[HarmonyPatch(typeof(ComplexFabricator), nameof(ComplexFabricator.CancelWorkingOrder))]
		public class ComplexFabricator_CancelWorkingOrder_Patch
		{
			public static void Postfix(ComplexFabricator __instance)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.IsHost || !MultiplayerSession.InActiveSession || __instance.IsNullOrDestroyed())
					return;

				PacketSender.SendToAllClients(WorkableProgressPacket.CreateComplexFabricator(__instance, showProgressBar: false), PacketSendMode.ReliableImmediate);
			}
		}

		[HarmonyPatch(typeof(ComplexFabricator), nameof(ComplexFabricator.SpawnOrderProduct))]
		public class ComplexFabricator_SpawnOrderProduct_Patch
		{
			public static void Postfix(ComplexFabricator __instance, ComplexRecipe recipe, List<GameObject> __result)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsHost)
					return;

				PacketSender.SendToAllClients(WorkableProgressPacket.CreateComplexFabricator(__instance, showProgressBar: false), PacketSendMode.ReliableImmediate);
				PacketSender.SendToAllClients(new ComplexFabricatorSpawnProductPacket(__instance));

				// Vanilla spawns a PopFX per product inside ComplexFabricator.SpawnOrderProduct
				// (decompilation): solid/dehydrated products at their own transform, melted
				// results (no GameObject) at the output storage. Replay them on clients.
				if (__result != null)
				{
					for (int i = 0; i < __result.Count; i++)
					{
						var product = __result[i];
						if (product == null || product.IsNullOrDestroyed())
							continue;

						ItemPopFXSync.SendProducedPopFX(
							product.PrefabID().GetHashCode(),
							product.transform.GetPosition());
					}
				}

				if (recipe != null && __instance.outStorage != null && !__instance.outStorage.IsNullOrDestroyed())
				{
					for (int i = 0; i < recipe.results.Length; i++)
					{
						var result = recipe.results[i];
						if (result.temperatureOperation != ComplexRecipe.RecipeElement.TemperatureOperation.Melted)
							continue;
						if (!__instance.storeProduced && !result.storeElement)
							continue;

						var element = ElementLoader.GetElement(result.material);
						if (element == null)
							continue;

						ItemPopFXSync.SendProducedPopFX(
							element.tag.GetHashCode(),
							__instance.outStorage.transform.GetPosition());
					}
				}
			}
		}

		[HarmonyPatch(typeof(ComplexFabricatorSideScreen), nameof(ComplexFabricatorSideScreen.HasAllRecipeRequirements))]
		public static class ComplexFabricatorSideScreen_HasAllRecipeRequirements_Patch
		{
			public static bool Prefix(ComplexFabricatorSideScreen __instance, ComplexRecipe recipe, ref bool __result)
			{
				using var _ = Profiler.Scope();

				var fabricator = __instance?.targetFab;
				if (recipe != null && fabricator != null && !fabricator.IsNullOrDestroyed() &&
					fabricator.inStorage != null && fabricator.buildStorage != null && fabricator.GetMyWorld() != null)
					return true;

				__result = false;
				return false;
			}
		}

		[HarmonyPatch(typeof(ComplexFabricatorSideScreen), nameof(ComplexFabricatorSideScreen.RefreshIngredientAvailabilityVis))]
		public static class ComplexFabricatorSideScreen_RefreshIngredientAvailabilityVis_Patch
		{
			public static bool Prefix(ComplexFabricatorSideScreen __instance)
			{
				using var _ = Profiler.Scope();
				return __instance != null && __instance.targetFab != null &&
					!__instance.targetFab.IsNullOrDestroyed() && __instance.recipeCategoryToggleMap != null;
			}
		}
	}
}

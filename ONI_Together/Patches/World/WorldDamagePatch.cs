using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using System;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	[HarmonyPatch(typeof(WorldDamage), nameof(WorldDamage.OnDigComplete))]
	public static class WorldDamagePatch
	{
		[HarmonyPrefix]
		public static bool Prefix(int cell, float mass, float temperature, ushort element_idx, byte disease_idx, int disease_count)
		{
			using var _ = Profiler.Scope();

			// The host owns dig completion and spawns the resulting drop. GroundItemLifecycleSyncer
			// announces it through Pickupable.OnSpawn and reconciles any missed drops.
			if (MultiplayerSession.IsClient)
				return false;

			// The cell change comes from the sim after Dig; wake the tile domain once it lands.
			WorldTileLifecycleSyncer.NotifyCellMutation(cell);
			try
			{
				OnDigCompletedUpdated(cell, mass, temperature, element_idx, disease_idx, disease_count);
				return false;
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[WorldDamagePatch.Prefix] {ex}");
				return true;
			}
		}

		private static void OnDigCompletedUpdated(int cell, float mass, float temperature, ushort element_idx, byte disease_idx, int disease_count)
		{
			using var _ = Profiler.Scope();

			Vector3 vector = Grid.CellToPos(cell, CellAlignment.RandomInternal, Grid.SceneLayer.Ore);
			Element element = ElementLoader.elements[element_idx];
			Grid.Damage[cell] = 0f;
			InvokePlaySoundForSubstance(element, vector);
			float num = mass * 0.5f;
			if (!(num <= 0f))
			{
				GameObject gameObject = element.substance.SpawnResource(vector, num, temperature, disease_idx, disease_count);

				Pickupable component = gameObject.GetComponent<Pickupable>();
				if (component != null && component.GetMyWorld() != null && component.GetMyWorld().worldInventory.IsReachable(component))
				{
					if (PopFXManager.Instance != null)
					{
						PopFXManager.Instance.SpawnFX(
							global::Def.GetUISprite(element).first,
							PopFXManager.Instance.sprite_Plus,
							Mathf.RoundToInt(num) + " " + element.name,
							gameObject.transform,
							Vector3.zero);
					}
					ItemPopFXSync.SendDigDropPopFX(element, num, gameObject.transform.GetPosition());
				}
			}
		}

		private static void InvokePlaySoundForSubstance(Element element, Vector3 position)
		{
			using var _ = Profiler.Scope();

			var method = typeof(WorldDamage).GetMethod("PlaySoundForSubstance", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

			if (method == null)
			{
				DebugConsole.LogWarning("[Multiplayer] Could not find PlaySoundForSubstance via reflection.");
				return;
			}

			var worldDamage = WorldDamage.Instance;

			if (worldDamage == null)
			{
				DebugConsole.LogWarning("[Multiplayer] WorldDamage.Instance is null.");
				return;
			}

			method.Invoke(worldDamage, new object[] { element, position });
		}
	}
}

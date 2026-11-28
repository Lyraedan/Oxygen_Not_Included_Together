using System;
using HarmonyLib;
using Klei.CustomSettings;
using ONI_Together.DebugTools;
using ONI_Together.Misc.World;
using ONI_Together.Networking;
using ONI_Together.Networking.Transport.Steamworks;
using ProcGenGame;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
	[HarmonyPatch]
	public static class SaveLoaderPatch
	{
		[HarmonyPrefix]
		[HarmonyPatch(typeof(SaveLoader), nameof(SaveLoader.LoadFromWorldGen))]
		public static bool Prefix_LoadFromWorldGen(ref bool __result)
		{
			using var _ = Profiler.Scope();

			// A save received from the host failed to load. Do not fall back to the
			// leftover WorldGenDataSave.worldgen; it is unrelated/stale, and Klei's
			// fallback NREs because CustomGameSettings.LoadClusters() never ran.
			// Returning false lets SaveLoader.OnSpawn take its normal failure path.
			if (SaveHelper.IsLoadingMultiplayerSave)
			{
				__result = false;
				DebugConsole.LogError("[Multiplayer] Host save failed to load; skipping worldgen fallback.");
				SaveHelper.QueueLoadError(ONI_Together.STRINGS.UI.MP_OVERLAY.CLIENT.SAVE_LOAD_FAILED);
				return false;
			}

			// Defense in depth for non-multiplayer loads: ClusterLayout.levels is only
			// populated by LoadClusters(), and LoadFromWorldGen calls GetCurrentClusterLayout().
			try
			{
				var levels = CustomGameSettingConfigs.ClusterLayout?.GetLevels();
				if (levels == null || levels.Count == 0)
				{
					WorldGen.LoadSettings();
					CustomGameSettings.Instance?.LoadClusters();
				}
			}
			catch (Exception ex)
			{
				DebugConsole.LogWarning($"[Multiplayer] Could not pre-load cluster settings: {ex.Message}");
			}

			return true;
		}

		[HarmonyPostfix]
		[HarmonyPatch(typeof(SaveLoader), nameof(SaveLoader.LoadFromWorldGen))]
		public static void Postfix_LoadFromWorldGen(bool __result)
		{
			using var _ = Profiler.Scope();

			if (__result)
				TryCreateLobbyAfterLoad("[Multiplayer] Lobby created after new world gen.");

		}

		[HarmonyPostfix]
		[HarmonyPatch(typeof(SaveLoader), nameof(SaveLoader.OnSpawn))]
		public static void Postfix_OnSpawn()
		{
			using var _ = Profiler.Scope();

			SaveHelper.ClearMultiplayerSaveLoad();
		}

        [HarmonyPostfix]
        [HarmonyPatch(typeof(SaveLoader),
					  nameof(SaveLoader.Load),
					  new Type[] { typeof(IReader) })]
        public static void Postfix(IReader reader, ref bool __result)
        {
	        using var _ = Profiler.Scope();

            // __result == true means the save loaded successfully
            if (!__result)
                return;

            OnSaveLoaded();
        }

        private static void OnSaveLoaded()
        {
	        using var _ = Profiler.Scope();

            TryCreateLobbyAfterLoad("[Multiplayer] Lobby created after world load.");
            if (MultiplayerSession.InActiveSession)
            {
				//SpeedControlScreen.Instance?.Unpause(true); // Force pause the game
			}
            //ReadyManager.SendReadyStatusPacket(Networking.States.ClientReadyState.Ready);

        }

        private static void TryCreateLobbyAfterLoad(string logMessage)
		{
			using var _ = Profiler.Scope();

			if (MultiplayerSession.ShouldHostAfterLoad)
			{
				MultiplayerSession.ShouldHostAfterLoad = false;

				NetworkConfig.StartServer();
			}
		}
	}
}


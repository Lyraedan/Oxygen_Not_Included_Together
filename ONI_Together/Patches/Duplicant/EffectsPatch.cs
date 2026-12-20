using HarmonyLib;
using Klei.AI;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.DuplicantActions;
using System;
using System.Collections.Generic;
using Shared.Profiling;

namespace ONI_Together.Patches.Duplicant
{
	internal class EffectsPatch
	{
		private static bool TogglingEffectFromPacket = false;

		public static void AddEffect(Effects minionEffects, string effectId, bool shouldSave)
		{
			using var _ = Profiler.Scope();

			TogglingEffectFromPacket = true;
			try
			{
				Effect newEffect = Db.Get().effects.TryGet(effectId);
				if (newEffect != null)
				{
					minionEffects.Add(newEffect, shouldSave);
				}
				else
					DebugConsole.LogWarning("Could not find effect with id " + effectId);
			}
			finally
			{
				TogglingEffectFromPacket = false;
			}
		}

		public static void RemoveEffect(Effects minionEffects, HashedString effectId)
		{
			using var _ = Profiler.Scope();

			TogglingEffectFromPacket = true;
			try
			{
				minionEffects.Remove(effectId);
			}
			finally
			{
				TogglingEffectFromPacket = false;
			}
		}

		private const int SendNone = 0;
		private const int SendNew = 1;
		private const int SendTimedRefresh = 2;

		// Repeated Add calls for a timed effect refresh its remaining duration on the host.
		// Refresh the client copy at a bounded rate instead of sending every game tick.
		private const float MinTimedRefreshInterval = 0.05f;
		private const float MaxTimedRefreshInterval = 1f;
		private static readonly Dictionary<(int, int), float> lastTimedRefresh = new Dictionary<(int, int), float>();

		private static bool ShouldSendTimedRefresh(Effects effects, Effect effect)
		{
			if (effect.duration <= 0f)
				return false;

			var key = (effects.GetInstanceID(), effect.IdHash.HashValue);
			float now = UnityEngine.Time.unscaledTime;
			float interval = Math.Min(MaxTimedRefreshInterval, Math.Max(MinTimedRefreshInterval, effect.duration * 0.5f));
			if (lastTimedRefresh.TryGetValue(key, out float last) && now - last < interval)
				return false;

			lastTimedRefresh[key] = now;
			return true;
		}

		[HarmonyPatch(typeof(Effects), nameof(Effects.Add), [typeof(Effect), typeof(bool), typeof(Func<string, object, string>)])]
		public class Effects_Add_Patch
		{
			public static void Prefix(Effects __instance, Effect newEffect, out int __state)
			{
				using var _ = Profiler.Scope();

				__state = SendNone;
				if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsHost)
					return;
				if (!__instance.HasTag(GameTags.BaseMinion) || newEffect == null)
					return;

				if (!__instance.HasEffect(newEffect))
					__state = SendNew;
				else if (ShouldSendTimedRefresh(__instance, newEffect))
					__state = SendTimedRefresh;
			}

			public static void Postfix(Effects __instance, Effect newEffect, bool should_save, EffectInstance __result, int __state)
			{
				using var _ = Profiler.Scope();

				if (__state == SendNone || __result == null)
					return;
				if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsHost)
					return;
				if (!__instance.HasTag(GameTags.BaseMinion) || newEffect == null)
					return;

				if (__state == SendNew)
					lastTimedRefresh[(__instance.GetInstanceID(), newEffect.IdHash.HashValue)] = UnityEngine.Time.unscaledTime;

				PacketSender.SendToAllClients(new ToggleEffectPacket(__instance, newEffect, should_save));
			}
		}

		[HarmonyPatch(typeof(Effects), nameof(Effects.Remove), [typeof(Effect)])]
		public class Effects_RemoveEffect_Patch
		{
			public static bool Prefix(Effects __instance)
			{
				using var _ = Profiler.Scope();

				return !MultiplayerSession.IsClient || TogglingEffectFromPacket;
			}
		}

		[HarmonyPatch(typeof(Effects), nameof(Effects.Remove), [typeof(HashedString)])]
		public class Effects_RemoveHash_Patch
		{
			public static bool Prefix(Effects __instance, HashedString effect_id)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.InActiveSession) return true;
				if (MultiplayerSession.IsClient && !TogglingEffectFromPacket)
					return false;

				if (!__instance.HasTag(GameTags.BaseMinion))
					return true;

				if (MultiplayerSession.IsHost && ShouldSendRemove(__instance, effect_id))
					PacketSender.SendToAllClients(new ToggleEffectPacket(__instance, effect_id));

				return true;
			}
		}

		[HarmonyPatch(typeof(Effects), nameof(Effects.Remove), [typeof(string)])]
		public class Effects_RemoveString_Patch
		{
			public static bool Prefix(Effects __instance, string effect_id)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.InActiveSession) return true;
				if (MultiplayerSession.IsClient && !TogglingEffectFromPacket)
					return false;

				if (!__instance.HasTag(GameTags.BaseMinion))
					return true;

				if (MultiplayerSession.IsHost && !string.IsNullOrEmpty(effect_id))
				{
					var effectHash = new HashedString(effect_id);
					if (ShouldSendRemove(__instance, effectHash))
						PacketSender.SendToAllClients(new ToggleEffectPacket(__instance, effectHash));
				}

				return true;
			}
		}

		// Game state machines call Remove every frame for effects a duplicant does not have.
		// Removing an effect the duplicant has goes out at once; an absent one goes out at most
		// every 5 s, which lets the host clear effects a client added on its own.
		private const float AbsentRemoveInterval = 5f;
		private static readonly Dictionary<(int, int), float> lastAbsentRemove = new Dictionary<(int, int), float>();

		private static bool ShouldSendRemove(Effects effects, HashedString effectId)
		{
			if (effects.HasEffect(effectId))
				return true;
			var key = (effects.GetInstanceID(), effectId.HashValue);
			float now = UnityEngine.Time.unscaledTime;
			if (lastAbsentRemove.TryGetValue(key, out float last) && now - last < AbsentRemoveInterval)
				return false;
			lastAbsentRemove[key] = now;
			return true;
		}
	}
}

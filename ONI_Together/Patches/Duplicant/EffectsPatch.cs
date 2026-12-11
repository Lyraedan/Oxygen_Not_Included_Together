using HarmonyLib;
using Klei.AI;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.DuplicantActions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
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

			Effect newEffect = Db.Get().effects.TryGet(effectId);
			if (newEffect != null)
			{
				minionEffects.Add(newEffect, shouldSave);
			}
			else
				DebugConsole.LogWarning("Could not find effect with id " + effectId);

			TogglingEffectFromPacket = false;
		}
		public static void RemoveEffect(Effects minionEffects, HashedString effectId)
		{
			using var _ = Profiler.Scope();

			TogglingEffectFromPacket = true;

			minionEffects.Remove(effectId);

			TogglingEffectFromPacket = false;
		}



		[HarmonyPatch(typeof(Effects), nameof(Effects.Add), [typeof(Effect), typeof(bool), typeof(Func<string, object, string>)])]
		public class TargetType_TargetMethod_Patch
		{
			public static bool Prefix(Effects __instance, Effect newEffect, bool should_save)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.InActiveSession) return true;

				if (!__instance.HasTag(GameTags.BaseMinion))
					return true;

				//if (MultiplayerSession.IsClient && !TogglingEffectFromPacket)
				//	return false;

				// Clients also run Effects.Add locally: several game state machines
				// use the returned EffectInstance directly (e.g. BionicOilMonitor.noOil,
				// RoomType.TriggerRoomEffects, Clinic), so returning null here crashes them.
				// The host still broadcasts its own Add calls; Effects.Add de-duplicates
				// by effect instance.
				
				if (MultiplayerSession.IsHost)
					PacketSender.SendToAllClients(new ToggleEffectPacket(__instance, newEffect, should_save));

				return true;
			}
		}

		[HarmonyPatch(typeof(Effects), nameof(Effects.Remove), [typeof(HashedString)])]
		public class Effects_Remove_Patch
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

			// Game state machines call Remove every frame for effects a duplicant does not have, and each
			// call went out as a packet (about 900 a second for 7 duplicants). Removing an effect the
			// duplicant has goes out at once; one it does not have goes out at most every 5 s per duplicant
			// and effect, which still clears an effect a client added on its own (clients run Add locally).
			private const float AbsentRemoveInterval = 5f;
			private static readonly Dictionary<(int, int), float> lastAbsentRemove = new Dictionary<(int, int), float>();

			private static bool ShouldSendRemove(Effects effects, HashedString effectId)
			{
				// a dupe put into storage (MinionStorage.RedirectInstanceTracker hands its instance id to the stored
				// copy and sets its own to -1) is destroyed this frame. Its monitors remove effects as they stop:
				// no change for the clients, whose dupe goes into storage too, and the stored copy keeps them
				if (effects.TryGetComponent<KPrefabID>(out var prefabId) && prefabId.InstanceID == -1)
					return false;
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
}

using System;
using System.Reflection;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Patches.Duplicant;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class VitalSyncTests
	{
		[UnitTest(name: "VitalStatsSyncer: continuous and discrete sync lanes", category: "OxySync")]
		public static UnitTestResult SyncVarLanes()
		{
			var type = typeof(VitalStatsSyncer);
			var continuous = type.GetField("_syncedVitals", BindingFlags.Instance | BindingFlags.NonPublic);
			var state = type.GetField("_syncedVitalState", BindingFlags.Instance | BindingFlags.NonPublic);
			if (continuous == null || state == null)
				return UnitTestResult.Fail("VitalStatsSyncer sync var fields are missing");

			var continuousAttr = continuous.GetCustomAttribute<SyncVarAttribute>();
			var stateAttr = state.GetCustomAttribute<SyncVarAttribute>();
			if (continuousAttr == null || stateAttr == null)
				return UnitTestResult.Fail("VitalStatsSyncer sync vars are missing [SyncVar]");

			if (continuousAttr.SendMode != (int)PacketSendMode.Unreliable)
				return UnitTestResult.Fail($"Continuous vitals should be unreliable, got send mode {continuousAttr.SendMode}");
			if (stateAttr.SendMode != (int)PacketSendMode.ReliableImmediate)
				return UnitTestResult.Fail($"Discrete vital state should be reliable immediate, got send mode {stateAttr.SendMode}");

			return UnitTestResult.Pass("VitalStatsSyncer uses separate unreliable continuous and reliable discrete lanes");
		}

		[UnitTest(name: "Vital sync: critter attributes are included in the attribute table", category: "OxySync")]
		public static UnitTestResult CritterAttributesIndexed()
		{
			var ensure = typeof(VitalStatsSyncer).GetMethod("EnsureAttributeTable", BindingFlags.NonPublic | BindingFlags.Static);
			var field = typeof(VitalStatsSyncer).GetField("_attributeTable", BindingFlags.NonPublic | BindingFlags.Static);
			if (ensure == null || field == null)
				return UnitTestResult.Fail("VitalStatsSyncer attribute table is missing");
			ensure.Invoke(null, null);
			if (field.GetValue(null) is not System.Collections.IEnumerable table)
				return UnitTestResult.Fail("Attribute table was not initialized");

			bool foundHappiness = false;
			foreach (var item in table)
			{
				if (item is Klei.AI.Attribute attribute && attribute.Id == "Happiness")
				{
					foundHappiness = true;
					break;
				}
			}
			if (!foundHappiness)
				return UnitTestResult.Fail("Critter Happiness attribute is not in the sync index");
			return UnitTestResult.Pass("Critter attributes are part of the VitalStatsSyncer sync index");
		}

		[UnitTest(name: "Vital sync: client health damage is blocked for synced entities", category: "OxySync")]
		public static UnitTestResult ClientHealthDamageGate()
		{
			bool oldInSession = MultiplayerSession.InActiveSession;
			bool oldIsHost = MultiplayerSession.IsHost;
			GameObject go = null;
			try
			{
				go = new GameObject("VitalSyncTest");
				go.AddComponent<VitalStatsSyncer>();
				var health = go.AddComponent<Health>();

				MultiplayerSession.InActiveSession = true;
				MultiplayerSession.IsHost = false;
				if (VitalSyncClientPatches.Health_Damage_Patch.Prefix(health))
					return UnitTestResult.Fail("Client Health.Damage was allowed on a synced entity");

				MultiplayerSession.IsHost = true;
				if (!VitalSyncClientPatches.Health_Damage_Patch.Prefix(health))
					return UnitTestResult.Fail("Host Health.Damage was blocked on a synced entity");

				return UnitTestResult.Pass("Client health damage is host-authoritative");
			}
			finally
			{
				MultiplayerSession.InActiveSession = oldInSession;
				MultiplayerSession.IsHost = oldIsHost;
				if (go != null)
					UnityEngine.Object.DestroyImmediate(go);
			}
		}
	}
}

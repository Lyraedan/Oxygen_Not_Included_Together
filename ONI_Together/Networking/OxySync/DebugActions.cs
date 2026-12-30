using System;
using System.Collections.Generic;
using System.IO;
using Klei.AI;
using ONI_Together.Networking.Components;
using UnityEngine;

namespace ONI_Together.Networking.OxySync
{
	internal enum DevToolAction
	{
		SpawnEverything, SetAmount, AddEffect, RemoveEffect, LevelUp, AddTrait, RemoveTrait, Kill, AddGerms, Infect, Cure,
		AddExperience, AddSkillPoint, MasterSkill, UnmasterSkill, MakeOverjoyed, GoTo, UnlockTech, SetResearchPoints,
		SetPrinterTime, ShiftGeyser,
	}

	internal struct DebugPaint
	{
		public const int MaxPerCommand = 1000;
		private const int EntrySize = 21;

		public int Cell;
		public int Element;
		public float Mass;
		public float Temperature;
		public byte Disease;
		public int DiseaseCount;

		public static byte[] Encode(List<DebugPaint> cells, int start, int count)
		{
			using var stream = new MemoryStream(count * EntrySize);
			using var writer = new BinaryWriter(stream);
			for (int i = start; i < start + count; i++)
			{
				var paint = cells[i];
				writer.Write(paint.Cell);
				writer.Write(paint.Element);
				writer.Write(paint.Mass);
				writer.Write(paint.Temperature);
				writer.Write(paint.Disease);
				writer.Write(paint.DiseaseCount);
			}
			writer.Flush();
			return stream.ToArray();
		}

		public static bool TryDecode(byte[] blob, out List<DebugPaint> cells)
		{
			cells = new List<DebugPaint>();
			if (blob == null || blob.Length == 0 || blob.Length % EntrySize != 0 || blob.Length > MaxPerCommand * EntrySize)
				return false;
			using var reader = new BinaryReader(new MemoryStream(blob));
			for (int i = 0; i < blob.Length / EntrySize; i++)
			{
				var paint = new DebugPaint
				{
					Cell = reader.ReadInt32(),
					Element = reader.ReadInt32(),
					Mass = reader.ReadSingle(),
					Temperature = reader.ReadSingle(),
					Disease = reader.ReadByte(),
					DiseaseCount = reader.ReadInt32(),
				};
				// The simulation doesn't check this and crashes the whole game.
				if (!(paint.Mass >= 0f) || float.IsInfinity(paint.Mass) || float.IsNaN(paint.Temperature) || float.IsInfinity(paint.Temperature))
					return false;
				cells.Add(paint);
			}
			return true;
		}
	}

	// What the dev tools of the game do, run on the host for a client.
	internal static class DebugActions
	{
		private const string Reason = "debug menu";

		// Tools that only need the cell and not the settings of the paint window.
		internal static bool IsSimpleTool(DebugTool.Type type)
		{
			switch (type)
			{
				case DebugTool.Type.Clear:
				case DebugTool.Type.Destroy:
				case DebugTool.Type.Deconstruct:
				case DebugTool.Type.Dig:
				case DebugTool.Type.Heat:
				case DebugTool.Type.Cool:
				case DebugTool.Type.AddPressure:
				case DebugTool.Type.RemovePressure:
					return true;
				default:
					return false;
			}
		}

		internal static int GetNetId(Component component)
		{
			return component != null && component.TryGetComponent<NetworkIdentity>(out var identity) ? identity.NetId : 0;
		}

		internal static bool TryGet<T>(int netId, out T component) where T : Component
		{
			component = null;
			return netId != 0 && NetworkIdentityRegistry.TryGet(netId, out var identity) && identity != null
				&& identity.TryGetComponent(out component);
		}

		internal static bool TryGetGeyser(int cell, out Geyser result)
		{
			result = null;
			foreach (var geyser in UnityEngine.Object.FindObjectsByType<Geyser>(FindObjectsSortMode.None))
				if (Grid.PosToCell(geyser) == cell)
					result = geyser;
			return result != null;
		}

		internal static void Run(DevToolAction action, int target, string id, float value)
		{
			var db = Db.Get();
			switch (action)
			{
				case DevToolAction.SpawnEverything:
					SaveGame.Instance.worldGenSpawner.SpawnEverything();
					break;
				case DevToolAction.SetAmount:
					if (TryGet<Modifiers>(target, out var modifiers) && modifiers.GetAmounts()?.Get(id) is AmountInstance amount)
						amount.amount.DebugSetValue(amount, Mathf.Clamp(value, amount.GetMin(), amount.GetMax()));
					break;
				case DevToolAction.AddEffect:
					if (TryGet<Effects>(target, out var effects) && db.effects.TryGet(id) is Effect effect)
						effects.Add(effect, should_save: false);
					break;
				case DevToolAction.RemoveEffect:
					if (TryGet<Effects>(target, out var oldEffects) && db.effects.TryGet(id) is Effect oldEffect)
						oldEffects.Remove(oldEffect);
					break;
				case DevToolAction.LevelUp:
					if (TryGet<AttributeLevels>(target, out var levels))
						levels.GetAttributeLevel(id)?.LevelUp(levels);
					break;
				case DevToolAction.AddTrait:
					if (TryGet<Traits>(target, out var traits) && db.traits.TryGet(id) is Trait trait && !traits.HasTrait(trait))
						traits.Add(trait);
					break;
				case DevToolAction.RemoveTrait:
					if (TryGet<Traits>(target, out var oldTraits) && db.traits.TryGet(id) is Trait oldTrait && oldTraits.HasTrait(oldTrait))
						oldTraits.Remove(oldTrait);
					break;
				case DevToolAction.Kill:
					if (TryGet<KPrefabID>(target, out var victim) && db.Deaths.TryGet(id) is Death death)
						victim.GetSMI<DeathMonitor.Instance>()?.Kill(death);
					break;
				case DevToolAction.AddGerms:
					if (TryGet<PrimaryElement>(target, out var element) && value >= 0f && value < db.Diseases.Count)
						element.AddDisease((byte)value, 100, Reason);
					break;
				case DevToolAction.Infect:
					if (TryGet<MinionModifiers>(target, out var minion) && db.Sicknesses.TryGet(id) != null)
						minion.sicknesses.Infect(new SicknessExposureInfo(id, Reason));
					break;
				case DevToolAction.Cure:
					if (TryGet<MinionModifiers>(target, out var patient))
						patient.sicknesses.Cure(id);
					break;
				case DevToolAction.AddExperience:
					if (TryGet<MinionResume>(target, out var student))
						student.AddExperience(value);
					break;
				case DevToolAction.AddSkillPoint:
					if (TryGet<MinionResume>(target, out var resume))
						resume.ForceAddSkillPoint();
					break;
				case DevToolAction.MasterSkill:
					if (TryGet<MinionResume>(target, out var master) && db.Skills.TryGet(id) != null && !master.HasMasteredSkill(id))
						master.MasterSkill(id);
					break;
				case DevToolAction.UnmasterSkill:
					if (TryGet<MinionResume>(target, out var pupil) && pupil.HasMasteredSkill(id))
						pupil.UnmasterSkill(id);
					break;
				case DevToolAction.MakeOverjoyed:
					if (TryGet<KPrefabID>(target, out var happy))
						happy.GetSMI<JoyBehaviourMonitor.Instance>()?.GoToOverjoyed();
					break;
				case DevToolAction.GoTo:
					if (TryGet<KPrefabID>(target, out var walker) && Grid.IsValidCell((int)value))
					{
						walker.GetSMI<DebugGoToMonitor.Instance>()?.GoToCell((int)value);
						walker.GetSMI<CreatureDebugGoToMonitor.Instance>()?.GoToCell((int)value);
					}
					break;
				case DevToolAction.UnlockTech:
					db.TechItems.TryGet(id)?.POIUnlocked();
					break;
				case DevToolAction.SetResearchPoints:
					var research = Research.Instance.GetActiveResearch();
					if (research != null && research.tech.costsByResearchTypeID.TryGetValue(id, out float cost))
						research.progressInventory.PointsByTypeID[id] = Mathf.Clamp(value, 0f, cost);
					break;
				case DevToolAction.SetPrinterTime:
					Immigration.Instance.timeBeforeSpawn = Mathf.Max(0f, value);
					break;
				case DevToolAction.ShiftGeyser:
					// The target is a cell here.
					if (TryGetGeyser(target, out var geyser) && Enum.IsDefined(typeof(Geyser.TimeShiftStep), (int)value))
						geyser.ShiftTimeTo((Geyser.TimeShiftStep)(int)value);
					break;
			}
		}

		internal static byte[] Encode(Geyser.GeyserModification m)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			writer.Write(m.originID ?? "");
			writer.Write(m.massPerCycleModifier);
			writer.Write(m.temperatureModifier);
			writer.Write(m.iterationDurationModifier);
			writer.Write(m.iterationPercentageModifier);
			writer.Write(m.yearDurationModifier);
			writer.Write(m.yearPercentageModifier);
			writer.Write(m.maxPressureModifier);
			writer.Write(m.modifyElement);
			writer.Write((int)m.newElement);
			writer.Flush();
			return stream.ToArray();
		}

		internal static bool TryDecode(byte[] blob, out Geyser.GeyserModification m)
		{
			m = default;
			if (blob == null)
				return false;
			try
			{
				using var reader = new BinaryReader(new MemoryStream(blob));
				m.originID = reader.ReadString();
				m.massPerCycleModifier = reader.ReadSingle();
				m.temperatureModifier = reader.ReadSingle();
				m.iterationDurationModifier = reader.ReadSingle();
				m.iterationPercentageModifier = reader.ReadSingle();
				m.yearDurationModifier = reader.ReadSingle();
				m.yearPercentageModifier = reader.ReadSingle();
				m.maxPressureModifier = reader.ReadSingle();
				m.modifyElement = reader.ReadBoolean();
				m.newElement = (SimHashes)reader.ReadInt32();
				return reader.BaseStream.Position == blob.Length;
			}
			catch (EndOfStreamException)
			{
				return false;
			}
		}
	}
}

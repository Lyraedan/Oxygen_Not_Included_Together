using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Klei;
using Klei.AI;
using ONI_Together.Networking.Components;
using UnityEngine;

namespace ONI_Together.Networking.OxySync
{
	internal enum DevToolAction
	{
		SpawnEverything, SetAmount, AddEffect, RemoveEffect, LevelUp, AddTrait, RemoveTrait, Kill, AddGerms, Infect, Cure,
		AddExperience, AddSkillPoint, MasterSkill, UnmasterSkill, MakeOverjoyed, GoTo, UnlockTech, SetResearchPoints,
		SetPrinterTime, ShiftGeyser, SetTamed, AddUrge, RemoveUrge, SetPercentCured, SetEffectTime, SetStomach, ResetLore, AutoPlumb, RestoreGeyser,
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
				case DevToolAction.RestoreGeyser:
					if (TryGetGeyser(target, out var shifted))
						shifted.AlterTime(0f);
					break;
				case DevToolAction.SetTamed:
					if (TryGet<KPrefabID>(target, out var critter) && critter.GetSMI<WildnessMonitor.Instance>() is WildnessMonitor.Instance wildness)
					{
						bool tame = value > 0.5f;
						wildness.wildness.SetValue(tame ? 0f : wildness.wildness.GetMax());
						wildness.GoTo(tame ? (StateMachine.BaseState)wildness.sm.tame : wildness.sm.wild);
					}
					break;
				case DevToolAction.AddUrge:
					if (TryGet<ChoreConsumer>(target, out var consumer) && db.Urges.TryGet(id) is Urge urge && !consumer.HasUrge(urge))
						consumer.AddUrge(urge);
					break;
				case DevToolAction.RemoveUrge:
					if (TryGet<ChoreConsumer>(target, out var oldConsumer) && db.Urges.TryGet(id) is Urge oldUrge && oldConsumer.HasUrge(oldUrge))
						oldConsumer.RemoveUrge(oldUrge);
					break;
				case DevToolAction.SetPercentCured:
					if (TryGet<MinionModifiers>(target, out var sick) && db.Sicknesses.TryGet(id) is Sickness sickness)
						sick.sicknesses.Get(sickness)?.SetPercentCured(Mathf.Clamp01(value));
					break;
				case DevToolAction.SetEffectTime:
					if (TryGet<Effects>(target, out var timed) && timed.Get(id) is EffectInstance instance)
						instance.timeRemaining = Mathf.Max(0f, value);
					break;
				case DevToolAction.SetStomach:
					if (TryGet<KPrefabID>(target, out var eater) && eater.GetSMI<CreatureCalorieMonitor.Instance>() is CreatureCalorieMonitor.Instance calories)
					{
						var entries = calories.stomach.GetCalorieEntries();
						for (int i = 0; i < entries.Count; i++)
							if (entries[i].tag.Name == id)
								entries[i] = new CreatureCalorieMonitor.Stomach.CaloriesConsumedEntry { tag = entries[i].tag, calories = value };
					}
					break;
				case DevToolAction.ResetLore:
					if (TryGet<LoreBearer>(target, out var lore))
						lore.Debug_ResetSearched();
					break;
				case DevToolAction.AutoPlumb:
					if (TryGet<global::Building>(target, out var building))
						AutoPlumb(building, id);
					break;
			}
		}

		private static void AutoPlumb(global::Building building, string method)
		{
			switch (method)
			{
				case nameof(DevAutoPlumber.AutoPlumbBuilding):
					DevAutoPlumber.AutoPlumbBuilding(building);
					break;
				case nameof(DevAutoPlumber.DoElectricalPlumbing):
					DevAutoPlumber.DoElectricalPlumbing(building);
					break;
				case nameof(DevAutoPlumber.DoLiquidAndGasPlumbing):
					DevAutoPlumber.DoLiquidAndGasPlumbing(building);
					break;
				case nameof(DevAutoPlumber.SetupSolidOreDelivery):
					DevAutoPlumber.SetupSolidOreDelivery(building);
					break;
			}
		}

		internal static float[] GetRolls(Geyser geyser)
		{
			var c = geyser.configuration;
			return new[] { c.rateRoll, c.iterationLengthRoll, c.iterationPercentRoll, c.yearLengthRoll, c.yearPercentRoll };
		}

		internal static bool SetRolls(Geyser geyser, float[] rolls)
		{
			if (rolls == null || rolls.Length != 5 || Array.Exists(rolls, r => !(r >= 0f && r <= 1f)))
				return false;
			var c = geyser.configuration;
			(c.rateRoll, c.iterationLengthRoll, c.iterationPercentRoll, c.yearLengthRoll, c.yearPercentRoll) = (rolls[0], rolls[1], rolls[2], rolls[3], rolls[4]);
			c.Init(reinit: true);
			geyser.UpdateModifier();
			return true;
		}

		internal static void SetDevLight(int target, int slider, float value)
		{
			if (!TryGet<DevLightGenerator>(target, out var light) || slider < 0 || slider >= light.sliderControls.Length)
				return;
			var control = light.sliderControls[slider];
			control.SetSliderValue(Mathf.Clamp(value, control.GetSliderMin(0), control.GetSliderMax(0)), 0);
		}

		private const int MaxTemplateChars = 16 * 1024 * 1024;

		internal static byte[] Encode(TemplateContainer template)
		{
			// The game can only write this to a file.
			string path = Path.GetTempFileName();
			try
			{
				YamlIO.Save(template, path);
				using var stream = new MemoryStream();
				using (var zip = new DeflateStream(stream, System.IO.Compression.CompressionLevel.Optimal))
				using (var file = File.OpenRead(path))
					file.CopyTo(zip);
				return stream.ToArray();
			}
			finally
			{
				File.Delete(path);
			}
		}

		internal static bool TryDecode(byte[] blob, out TemplateContainer template)
		{
			template = null;
			if (blob == null || blob.Length == 0)
				return false;
			try
			{
				using var reader = new StreamReader(new DeflateStream(new MemoryStream(blob), CompressionMode.Decompress));
				var text = new System.Text.StringBuilder();
				var buffer = new char[8192];
				int count;
				while ((count = reader.Read(buffer, 0, buffer.Length)) > 0)
				{
					text.Append(buffer, 0, count);
					if (text.Length > MaxTemplateChars)
						return false;
				}
				template = YamlIO.Parse<TemplateContainer>(text.ToString(), default);
			}
			catch (Exception ex)
			{
				DebugTools.DebugConsole.LogWarning($"[DebugSyncer] Template can't be read: {ex.Message}");
			}
			return template?.info != null;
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

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking.Packets.Architecture;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	// Checks all packets, SyncVars, RPCs and patches. Fails if something from the baseline is gone.
	// Can also run without the game, see Tools/run-sync-tests.ps1.
	public static class SyncContractTests
	{
		private const string BaselineResource = "sync-contract.txt";
		private const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
		private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

		// can't be filled with sample data
		private static readonly HashSet<string> PacketsNotSampled = new HashSet<string>
		{
			"RedAlertStatePacket", "BuildPacket", "ConsumablePermissionPacket", "HostBroadcastPacket",
			"PlayerCursorPacket", "MultiToolSyncPacket", "SymbolVisibilityTogglePacket", "SyncVarBatchPacket",
		};

		private static IEnumerable<Type> AllTypes => typeof(SyncContractTests).Assembly.GetTypes();

		private static IEnumerable<Type> SyncTypes => AllTypes.Where(t => typeof(NetworkBehaviour).IsAssignableFrom(t));

		private static IEnumerable<Type> PacketTypes => AllTypes.Where(t =>
			typeof(IPacket).IsAssignableFrom(t) && t.IsClass && !t.IsAbstract && !t.ContainsGenericParameters
			&& t.GetConstructor(Type.EmptyTypes) != null);

		[UnitTest(name: "Sync contract: nothing that was synced has disappeared", category: "SyncContract")]
		public static UnitTestResult BaselineIsKept()
		{
			var assembly = typeof(SyncContractTests).Assembly;
			string resource = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(BaselineResource));
			if (resource == null)
				return UnitTestResult.Fail($"{BaselineResource} is not embedded");

			using var reader = new StreamReader(assembly.GetManifestResourceStream(resource));
			var expected = reader.ReadToEnd().Split('\n').Select(l => l.Trim())
				.Where(l => l.Length > 0 && !l.StartsWith("#")).ToList();
			var actual = new HashSet<string>(DescribeContract());
			int added = actual.Except(expected).Count();
			return Report(expected.Where(e => !actual.Contains(e)).Select(e => "missing: " + e),
				$"All {expected.Count} known entries still exist, {added} new ones are not in the baseline yet");
		}

		[UnitTest(name: "Sync contract: SyncVars have a sendable type and a valid hook", category: "SyncContract")]
		public static UnitTestResult SyncVars()
		{
			var problems = new List<string>();
			int count = 0;
			foreach (var type in SyncTypes)
			{
				foreach (var field in type.GetFields(Declared))
				{
					var attribute = field.GetCustomAttribute<SyncVarAttribute>();
					if (attribute == null)
						continue;
					count++;
					string name = $"{type.Name}.{field.Name}";
					if (!RpcSerializer.IsSupportedType(field.FieldType))
						problems.Add($"{name}: {TypeName(field.FieldType)} cannot be sent");
					if (string.IsNullOrEmpty(attribute.Hook))
						continue;

					// same lookup as in NetworkBehaviour
					foreach (var concrete in SyncTypes.Where(t => !t.IsAbstract && type.IsAssignableFrom(t)))
					{
						var hook = concrete.GetMethod(attribute.Hook, Any);
						var parameters = hook?.GetParameters();
						if (hook == null)
							problems.Add($"{name}: hook {attribute.Hook} not found on {concrete.Name}");
						else if (parameters.Length != 2 || parameters.Any(p => p.ParameterType != field.FieldType))
							problems.Add($"{name}: hook {attribute.Hook} needs two {TypeName(field.FieldType)} parameters");
					}
				}
			}
			return Report(problems, $"{count} SyncVars are valid");
		}

		[UnitTest(name: "Sync contract: RPC parameters can be sent and ids are unique", category: "SyncContract")]
		public static UnitTestResult Rpcs()
		{
			var problems = new List<string>();
			int count = 0;
			foreach (var type in SyncTypes)
			{
				var names = new HashSet<string>();
				foreach (var method in type.GetMethods(Declared))
				{
					string kind = RpcKind(method);
					if (kind == null)
						continue;
					count++;
					string name = $"{type.Name}.{method.Name}";
					if (!names.Add(method.Name))
						problems.Add($"{name}: overloads share one id");
					if (method.ReturnType != typeof(void))
						problems.Add($"{name}: must return void");
					foreach (var parameter in method.GetParameters())
					{
						if (!RpcSerializer.IsSupportedType(parameter.ParameterType))
							problems.Add($"{name}: {TypeName(parameter.ParameterType)} {parameter.Name} cannot be sent");
					}
				}
			}
			return Report(problems, $"{count} RPCs are valid");
		}

		[UnitTest(name: "Sync contract: packets read back exactly what they wrote", category: "SyncContract")]
		public static UnitTestResult Packets()
		{
			var problems = new List<string>();
			int count = 0;
			foreach (var type in PacketTypes.Where(t => !PacketsNotSampled.Contains(t.Name)))
			{
				count++;
				string problem = CheckPacket(type);
				if (problem != null)
					problems.Add($"{type.Name}: {problem}");
			}
			return Report(problems, $"{count} packets roundtrip, {PacketsNotSampled.Count} are not sampled");
		}

		[UnitTest(name: "Sync contract: Harmony patch targets exist in this game build", category: "SyncContract")]
		public static UnitTestResult PatchTargets()
		{
			var problems = new List<string>();
			int count = 0;
			foreach (var type in AllTypes)
			{
				foreach (var patch in GetPatches(type))
				{
					count++;
					if (ResolveTarget(patch) == null)
						problems.Add($"{type.FullName}: {DescribePatch(patch)} not found");
				}
			}
			return Report(problems, $"{count} patch targets found");
		}

		// also used to write the baseline
		public static string[] DescribeContract()
		{
			var lines = new List<string>();
			lines.AddRange(PacketTypes.Select(t => $"packet {t.FullName}"));
			foreach (var type in SyncTypes)
			{
				foreach (var field in type.GetFields(Declared).Where(f => f.GetCustomAttribute<SyncVarAttribute>() != null))
					lines.Add($"syncvar {type.FullName}.{field.Name} {TypeName(field.FieldType)}");
				foreach (var method in type.GetMethods(Declared).Where(m => RpcKind(m) != null))
				{
					string args = string.Join(", ", method.GetParameters().Select(p => TypeName(p.ParameterType)));
					lines.Add($"{RpcKind(method)} {type.FullName}.{method.Name}({args})");
				}
			}
			foreach (var type in AllTypes)
				lines.AddRange(GetPatches(type).Select(p => $"patch {type.FullName} -> {DescribePatch(p)}"));
			return lines.Distinct().OrderBy(l => l, StringComparer.Ordinal).ToArray();
		}

		private static string CheckPacket(Type type)
		{
			try
			{
				var source = (IPacket)Activator.CreateInstance(type);
				int seed = 1;
				foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public).Where(f => !f.IsInitOnly))
				{
					object value = Sample(field.FieldType, ref seed);
					if (value != null)
						field.SetValue(source, value);
				}

				byte[] first = Write(source);
				var copy = (IPacket)Activator.CreateInstance(type);
				using var stream = new MemoryStream(first);
				using var reader = new BinaryReader(stream);
				copy.Deserialize(reader);
				if (stream.Position != stream.Length)
					return $"read {stream.Position} of {stream.Length} bytes";
				return first.SequenceEqual(Write(copy)) ? null : "data changed in the roundtrip";
			}
			catch (Exception ex)
			{
				return $"{ex.GetType().Name}: {ex.Message}";
			}
		}

		private static byte[] Write(IPacket packet)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			packet.Serialize(writer);
			writer.Flush();
			return stream.ToArray();
		}

		// all values are different, so swapped fields get noticed
		private static object Sample(Type type, ref int seed)
		{
			int n = seed++;
			if (type.IsEnum)
			{
				var values = Enum.GetValues(type);
				return values.Length > 0 ? values.GetValue(n % values.Length) : null;
			}
			if (type == typeof(bool)) return true;
			if (type == typeof(string)) return "s" + n;
			if (type == typeof(float)) return n + 0.5f;
			if (type == typeof(Vector3)) return new Vector3(n, n + 0.25f, n + 0.5f);
			if (type == typeof(Vector2)) return new Vector2(n, n + 0.25f);
			if (type == typeof(byte[])) return new[] { (byte)n, (byte)(n + 1) };
			if (type.IsPrimitive && type != typeof(IntPtr) && type != typeof(UIntPtr))
				return Convert.ChangeType(n % 100, type);
			if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
			{
				object item = Sample(type.GetGenericArguments()[0], ref seed);
				if (item == null)
					return null;
				var list = (IList)Activator.CreateInstance(type);
				list.Add(item);
				return list;
			}
			return null;
		}

		private static string RpcKind(MethodInfo method)
		{
			if (method.GetCustomAttribute<CommandAttribute>() != null) return "command";
			if (method.GetCustomAttribute<ClientRpcAttribute>() != null) return "clientrpc";
			if (method.GetCustomAttribute<TargetRpcAttribute>() != null) return "targetrpc";
			return null;
		}

		// patches with a TargetMethod are skipped
		private static IEnumerable<HarmonyMethod> GetPatches(Type type)
		{
			var onClass = HarmonyMethodExtensions.GetFromType(type);
			if (onClass.Count == 0)
				yield break;
			var merged = HarmonyMethod.Merge(onClass);
			if (HasTarget(merged))
			{
				yield return merged;
				yield break;
			}
			foreach (var method in type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
			{
				var onMethod = HarmonyMethodExtensions.GetFromMethod(method);
				if (onMethod.Count == 0)
					continue;
				var patch = merged.Merge(HarmonyMethod.Merge(onMethod));
				if (HasTarget(patch))
					yield return patch;
			}
		}

		private static bool HasTarget(HarmonyMethod patch)
		{
			return patch.declaringType != null && (patch.methodName != null
				|| patch.methodType == MethodType.Constructor || patch.methodType == MethodType.StaticConstructor);
		}

		private static MethodBase ResolveTarget(HarmonyMethod patch)
		{
			try
			{
				switch (patch.methodType ?? MethodType.Normal)
				{
					case MethodType.Getter:
						return AccessTools.DeclaredProperty(patch.declaringType, patch.methodName)?.GetGetMethod(true);
					case MethodType.Setter:
						return AccessTools.DeclaredProperty(patch.declaringType, patch.methodName)?.GetSetMethod(true);
					case MethodType.Constructor:
						return AccessTools.DeclaredConstructor(patch.declaringType, patch.argumentTypes);
					case MethodType.StaticConstructor:
						return patch.declaringType.TypeInitializer;
					default:
						return AccessTools.DeclaredMethod(patch.declaringType, patch.methodName, patch.argumentTypes);
				}
			}
			catch (AmbiguousMatchException)
			{
				return null;
			}
		}

		private static string DescribePatch(HarmonyMethod patch)
		{
			string kind = patch.methodType.HasValue && patch.methodType != MethodType.Normal ? $" [{patch.methodType}]" : "";
			string args = patch.argumentTypes != null ? $"({string.Join(", ", patch.argumentTypes.Select(TypeName))})" : "";
			return $"{patch.declaringType.FullName}.{patch.methodName}{args}{kind}";
		}

		private static string TypeName(Type type)
		{
			return type.IsGenericType
				? $"{type.Name.Split('`')[0]}<{string.Join(", ", type.GetGenericArguments().Select(TypeName))}>"
				: type.Name;
		}

		private static UnitTestResult Report(IEnumerable<string> problems, string success)
		{
			var list = problems.ToList();
			return list.Count == 0
				? UnitTestResult.Pass(success)
				: UnitTestResult.Fail($"{list.Count} problem(s):\n" + string.Join("\n", list));
		}
	}
}

using System.Diagnostics.Eventing.Reader;
using System.Runtime.InteropServices;
using AutoOS.Core.Data.Spoofs;
using AutoOS.Core.Data.Models.CPU;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.SystemInformation;

namespace AutoOS.Core.Helpers.CPU;

public static partial class CpuHelper
{
	private static CpuTopology? _topology;
	private static List<CpuSet>? _topologySpoofedSets;
	private static Dictionary<int, CppcRating>? _cppcRatings;

	public static CpuArchitecture GetCpuArchitecture()
	{
		using RegistryKey? key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");

		string vendorId = key?.GetValue("VendorIdentifier")?.ToString() ?? "";
		string processorName = key?.GetValue("ProcessorNameString")?.ToString() ?? "";
		string identifier = key?.GetValue("Identifier")?.ToString() ?? "";

		CpuVendor vendor = CpuVendor.Unknown;
		if (vendorId.Contains("GenuineIntel", StringComparison.OrdinalIgnoreCase))
			vendor = CpuVendor.Intel;
		else if (vendorId.Contains("AuthenticAMD", StringComparison.OrdinalIgnoreCase))
			vendor = CpuVendor.AMD;

		uint family = 0, model = 0, stepping = 0;

		string[] parts = identifier.Split(' ');
		for (int i = 0; i < parts.Length; i++)
		{
			if (parts[i] == "Family" && i + 1 < parts.Length && uint.TryParse(parts[i + 1], out uint f))
				family = f;
			else if (parts[i] == "Model" && i + 1 < parts.Length && uint.TryParse(parts[i + 1], out uint m))
				model = m;
			else if (parts[i] == "Stepping" && i + 1 < parts.Length && uint.TryParse(parts[i + 1], out uint s))
				stepping = s;
		}

		uint displayFamily = family;
		uint displayModel = model;

		var arch = new CpuArchitecture
		{
			Vendor = vendor,
			Family = family,
			Model = model,
			Stepping = stepping,
			DisplayFamily = displayFamily,
			DisplayModel = displayModel
		};

		if (vendor == CpuVendor.Intel)
		{
			arch.DisplayName = processorName;
			arch.ArchitectureName = GetIntelArchName(displayFamily, displayModel);
			arch.DisplayFamily = 0x06;
		}
		else if (vendor == CpuVendor.AMD)
		{
			arch.DisplayName = processorName;
			arch.ArchitectureName = GetAmdArchName(displayFamily, displayModel);
		}

		return arch;
	}

	private static string GetIntelArchName(uint family, uint model)
	{
		if (family != 0x06) return "Unknown Intel";

		return model switch
		{
			0x97 or 0x9A => "Alder Lake",
			0xBA or 0xB7 or 0xBF => "Raptor Lake",
			0xAA => "Meteor Lake",
			0xBD => "Lunar Lake",
			0xAC or 0xAE => "Granite Rapids",
			0xAF => "Sierra Forest",
			0xCF => "Emerald Rapids",
			0x8F => "Sapphire Rapids",
			0x8C or 0x8D => "Tiger Lake",
			0xA7 => "Rocket Lake",
			0x7E => "Ice Lake",
			0xA5 or 0xA6 => "Comet Lake",
			0x66 => "Cannon Lake",
			0x8E or 0x9E => "Kaby Lake / Coffee Lake",
			0x55 => "Skylake-X / Cascade Lake",
			0x4E or 0x5E => "Skylake",
			0x3D or 0x47 or 0x4F or 0x56 => "Broadwell",
			0x3C or 0x45 or 0x46 or 0x3F => "Haswell",
			0x3A or 0x3E => "Ivy Bridge",
			0x2A or 0x2D => "Sandy Bridge",
			0xBE => "Gracemont (N-series)",
			_ => $"Intel Model {model:X2}H"
		};
	}

	private static string GetAmdArchName(uint family, uint model)
	{
		if (family == 0x17)
		{
			if (model <= 0x0F || (model >= 0x10 && model <= 0x1F) || model == 0x20)
			{
				if (model == 0x08 || model == 0x18) return "Zen+";
				return "Zen 1";
			}
			if ((model >= 0x30 && model <= 0x3F) || (model >= 0x60 && model <= 0x6F) || (model >= 0x70 && model <= 0x7F) || (model >= 0x90 && model <= 0x9F))
				return "Zen 2";
		}
		else if (family == 0x19)
		{
			if ((model >= 0x00 && model <= 0x0F) || (model >= 0x20 && model <= 0x2F) || (model >= 0x50 && model <= 0x5F))
				return "Zen 3";
			if ((model >= 0x10 && model <= 0x1F) || (model >= 0x60 && model <= 0x6F) || (model >= 0x70 && model <= 0x7F))
				return "Zen 4";
		}
		else if (family == 0x1A)
		{
			return "Zen 5";
		}

		return $"AMD Family {family:X2}H Model {model:X2}H";
	}

	public static CpuTopology GetTopology()
	{
		List<CpuSet>? fakeCpuSets = CpuSetSpoofs.SpoofedCpuSets;
		if (_topology != null && ReferenceEquals(_topologySpoofedSets, fakeCpuSets))
			return _topology;

		CpuTopology topology = GetTopologyCore(fakeCpuSets);
		_topology = topology;
		_topologySpoofedSets = fakeCpuSets;
		return topology;
	}

	private static unsafe CpuTopology GetTopologyCore(List<CpuSet>? fakeCpuSets)
	{
		var info = new CpuTopology();

		if (fakeCpuSets is { Count: > 0 })
		{
			info.CpuSets = [.. fakeCpuSets.OrderBy(c => c.EfficiencyClass).ThenBy(c => c.CoreIndex).ThenBy(c => c.LogicalProcessorIndex)];
			ProcessCpuSets(info.CpuSets, info);
			(info.PCores, info.ECores) = GroupCpuSetsByEfficiencyClass(info);
			return info;
		}

		var cpuSets = new List<CpuSet>();

		uint bufferSize = 0;
		PInvoke.GetSystemCpuSetInformation(null, 0, &bufferSize, HANDLE.Null, 0);

		if (bufferSize == 0) return info;

		IntPtr buffer = Marshal.AllocHGlobal((int)bufferSize);
		try
		{
			uint returnedLength = 0;
			if (PInvoke.GetSystemCpuSetInformation(
				(SYSTEM_CPU_SET_INFORMATION*)buffer,
				bufferSize,
				&returnedLength,
				HANDLE.Null,
				0))
			{
				int offset = 0;
				while (offset < (int)returnedLength)
				{
					SYSTEM_CPU_SET_INFORMATION cpuSetInfo = Marshal.PtrToStructure<SYSTEM_CPU_SET_INFORMATION>(IntPtr.Add(buffer, offset));
					if (cpuSetInfo.Size == 0) break;

					SYSTEM_CPU_SET_INFORMATION._Anonymous_e__Union._CpuSet_e__Struct cpuSet = cpuSetInfo.Anonymous.CpuSet;
					cpuSets.Add(new CpuSet
					{
						Id = cpuSet.Id,
						CoreIndex = cpuSet.CoreIndex,
						LogicalProcessorIndex = cpuSet.LogicalProcessorIndex,
						EfficiencyClass = cpuSet.EfficiencyClass,
						LastLevelCacheIndex = cpuSet.LastLevelCacheIndex,
						NumaNodeIndex = cpuSet.NumaNodeIndex
					});

					offset += (int)cpuSetInfo.Size;
				}
			}

			info.CpuSets = [.. cpuSets.OrderBy(c => c.EfficiencyClass).ThenBy(c => c.CoreIndex).ThenBy(c => c.LogicalProcessorIndex)];
			ProcessCpuSets(info.CpuSets, info);
			(info.PCores, info.ECores) = GroupCpuSetsByEfficiencyClass(info);
		}
		finally
		{
			Marshal.FreeHGlobal(buffer);
		}

		return info;
	}

	private static Dictionary<int, CppcRating> GetCppcRatings()
	{
		if (_cppcRatings == null)
		{
			int processorCount = Environment.ProcessorCount;
			var percentages = new Dictionary<int, int>(processorCount);

			try
			{
				var query = new EventLogQuery("System", PathType.LogName, "*[System[Provider[@Name='Microsoft-Windows-Kernel-Processor-Power'] and EventID=55]]")
				{
					ReverseDirection = true
				};

				using EventLogReader reader = new(query);

				while (percentages.Count < processorCount)
				{
					using EventRecord? record = reader.ReadEvent();
					if (record == null)
						break;

					IList<EventProperty> properties = record.Properties;
					if (properties.Count < 7 || Convert.ToInt32(properties[0].Value) != 0)
						continue;

					int number = Convert.ToInt32(properties[1].Value);
					if (percentages.ContainsKey(number))
						continue;

					percentages[number] = Convert.ToInt32(properties[5].Value);
				}
			}
			catch
			{
			}

			List<int> distinct = [.. percentages.Values.Distinct().OrderByDescending(p => p)];
			var ratings = new Dictionary<int, CppcRating>(percentages.Count);
			if (distinct.Count > 1)
			{
				var rankByPercent = new Dictionary<int, int>(distinct.Count);
				for (int i = 0; i < distinct.Count; i++)
					rankByPercent[distinct[i]] = i + 1;

				foreach ((int number, int percent) in percentages)
					ratings[number] = new CppcRating(percent, rankByPercent[percent]);
			}

			_cppcRatings = ratings;
		}

		return _cppcRatings;
	}

	private static void ProcessCpuSets(List<CpuSet> cpuSets, CpuTopology info)
	{
		if (cpuSets.Count == 0) return;

		info.CoreCount = cpuSets.Count;
		byte firstEfficiencyClass = cpuSets[0].EfficiencyClass;
		byte firstLevelCache = cpuSets[0].LastLevelCacheIndex;
		byte firstNumaNodeIndex = cpuSets[0].NumaNodeIndex;

		foreach (CpuSet cpuSet in cpuSets)
		{
			if (cpuSet.CoreIndex != cpuSet.LogicalProcessorIndex)
			{
				info.HyperThreading = true;
				int threadsDiff = Math.Abs(cpuSet.LogicalProcessorIndex - cpuSet.CoreIndex);
				if (info.MaxThreadsPerCore < threadsDiff)
					info.MaxThreadsPerCore = threadsDiff + 1;
			}

			if (cpuSet.EfficiencyClass != firstEfficiencyClass)
				info.EfficiencyClass = true;

			if (cpuSet.LastLevelCacheIndex != firstLevelCache)
				info.LastLevelCache = true;

			if (cpuSet.NumaNodeIndex != firstNumaNodeIndex)
				info.NumaNode = true;
		}
	}

	public static (List<CpuCore> PCores, List<CpuCore> ECores) GroupCpuSetsByEfficiencyClass(CpuTopology cpuSetsInfo)
	{
		var pCores = new List<CpuCore>();
		var eCores = new List<CpuCore>();

		if (!cpuSetsInfo.EfficiencyClass)
		{
			pCores.AddRange(GroupCpuSetsByCore(cpuSetsInfo.CpuSets));
			return (pCores, eCores);
		}

		var groupedByEfficiency = cpuSetsInfo.CpuSets
			.GroupBy(c => c.EfficiencyClass)
			.OrderBy(g => g.Key)
			.ToList();

		foreach (IGrouping<byte, CpuSet>? group in groupedByEfficiency)
		{
			List<CpuCore> cores = GroupCpuSetsByCore([.. group]);
			if (GetCpuArchitecture().Vendor == CpuVendor.Intel)
			{
				if (group.Key == 0) eCores.AddRange(cores);
				else pCores.AddRange(cores);
			}
			else
			{
				pCores.AddRange(cores);
			}
		}

		return (pCores, eCores);
	}

	public static List<CpuCore> GroupCpuSetsByCore(List<CpuSet> cpuSets, int offset = 0)
	{
		var cores = new Dictionary<byte, CpuCore>();
		Dictionary<int, CppcRating> cppcRatings = GetCppcRatings();
		int sequentialNumber = offset;

		foreach (CpuSet? cpuSet in cpuSets.OrderBy(c => c.LogicalProcessorIndex))
		{
			if (!cores.TryGetValue(cpuSet.CoreIndex, out CpuCore? core))
			{
				core = new CpuCore
				{
					CoreIndex = cpuSet.CoreIndex,
					Name = $"Core {sequentialNumber++}"
				};
				cores[cpuSet.CoreIndex] = core;
			}

			core.Threads.Add(new CpuThread
			{
				CpuId = cpuSet.Id,
				LogicalProcessorIndex = cpuSet.LogicalProcessorIndex,
				Name = $"Thread {cpuSet.LogicalProcessorIndex}",
				BitMask = 1UL << cpuSet.LogicalProcessorIndex,
				CppcRating = cppcRatings.TryGetValue(cpuSet.LogicalProcessorIndex, out CppcRating rating) ? rating : null
			});
		}

		return [.. cores.Values];
	}
}

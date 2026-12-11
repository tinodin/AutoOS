using AutoOS.Core.Data.Enums.Scheduling;
using AutoOS.Core.Data.Models.CPU;
using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.Network;
using AutoOS.Core.Data.Models.Scheduling;
using AutoOS.Core.Helpers.CPU;
using AutoOS.Core.Helpers.Devices;
using AutoOS.Core.Helpers.Network;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Devices.DeviceAndDriverInstallation;
using Windows.Win32.Foundation;

namespace AutoOS.Core.Helpers.Scheduling;

public static partial class SchedulingHelper
{
	private static CpuTopology? _maskTopology;
	private static Dictionary<DeviceCategory, ulong>? _optimizedMasks;

	public static DeviceScheduling GetScheduling(Device device)
	{
		Settings settings = GetSettings(device);
		Capabilities capabilities = GetCapabilities(device);
		return new DeviceScheduling(settings, capabilities, GetOptimizedSettings(device, settings, capabilities));
	}

	public static Capabilities GetCapabilities(Device device)
	{
		uint maxMsiLimit = 0;
		uint interruptSupport = 0;
		bool supportsInterrupts = false;

		unsafe
		{
			using SetupDiDestroyDeviceInfoListSafeHandle deviceInfoSet = PInvoke.SetupDiCreateDeviceInfoList(null, default);
			if (!deviceInfoSet.IsInvalid)
			{
				var hDevInfo = (HDEVINFO)deviceInfoSet.DangerousGetHandle();
				SP_DEVINFO_DATA deviceInfoData = new() { cbSize = (uint)sizeof(SP_DEVINFO_DATA) };
				if (PInvoke.SetupDiOpenDeviceInfo(deviceInfoSet, device.InstanceId, HWND.Null, 0, ref deviceInfoData))
				{
					uint requiredSize;
					Windows.Win32.Devices.Properties.DEVPROPTYPE propertyType;
					byte[] buffer = new byte[4];
					fixed (byte* pBuffer = buffer)
					{
						DEVPROPKEY msiPropKey = PInvoke.DEVPKEY_PciDevice_InterruptMessageMaximum;
						if (PInvoke.SetupDiGetDeviceProperty(hDevInfo, &deviceInfoData, &msiPropKey, &propertyType, pBuffer, (uint)buffer.Length, &requiredSize, 0) && requiredSize >= 4)
							maxMsiLimit = BitConverter.ToUInt32(buffer, 0);

						DEVPROPKEY interruptSupportKey = PInvoke.DEVPKEY_PciDevice_InterruptSupport;
						if (PInvoke.SetupDiGetDeviceProperty(hDevInfo, &deviceInfoData, &interruptSupportKey, &propertyType, pBuffer, (uint)buffer.Length, &requiredSize, 0) && requiredSize >= 4)
							interruptSupport = BitConverter.ToUInt32(buffer, 0);
					}
				}
			}

			fixed (char* pId = device.InstanceId)
			{
				if (PInvoke.CM_Locate_DevNode(out uint devInst, pId, CM_LOCATE_DEVNODE_FLAGS.CM_LOCATE_DEVNODE_NORMAL) == CONFIGRET.CR_SUCCESS)
				{
					foreach (CM_LOG_CONF confType in new[] { CM_LOG_CONF.ALLOC_LOG_CONF, CM_LOG_CONF.FILTERED_LOG_CONF, CM_LOG_CONF.BASIC_LOG_CONF })
					{
						if (PInvoke.CM_Get_First_Log_Conf(out nuint logConf, devInst, confType) != CONFIGRET.CR_SUCCESS)
							continue;

						try
						{
							if (PInvoke.CM_Get_Next_Res_Des(out nuint resDes, logConf, (CM_RESTYPE)4, out _, 0) == CONFIGRET.CR_SUCCESS)
							{
								PInvoke.CM_Free_Res_Des_Handle(resDes);
								supportsInterrupts = true;
								break;
							}
						}
						finally
						{
							PInvoke.CM_Free_Log_Conf_Handle(logConf);
						}
					}
				}
			}
		}

		return new Capabilities(supportsInterrupts, (interruptSupport & 4) != 0, maxMsiLimit);
	}

	public static Settings GetSettings(Device device)
	{
		uint msiMode = 2, msiLimit = 0, interruptPolicy = 0, interruptPriority = 0;
		ulong assignmentSetOverride = 0;

		using RegistryKey? deviceRegKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\{device.InstanceId}\Device Parameters", false);
		if (deviceRegKey != null)
		{
			using (RegistryKey? msiKey = deviceRegKey.OpenSubKey(@"Interrupt Management\MessageSignaledInterruptProperties"))
			{
				if (msiKey != null)
				{
					msiMode = Convert.ToUInt32(msiKey.GetValue("MSISupported") ?? 2);
					msiLimit = Convert.ToUInt32(msiKey.GetValue("MessageNumberLimit") ?? 0);
				}
			}

			using RegistryKey? affinityKey = deviceRegKey.OpenSubKey(@"Interrupt Management\Affinity Policy");
			if (affinityKey != null)
			{
				interruptPolicy = Convert.ToUInt32(affinityKey.GetValue("DevicePolicy") ?? 0);
				interruptPriority = Convert.ToUInt32(affinityKey.GetValue("DevicePriority") ?? 0);
				if (affinityKey.GetValue("AssignmentSetOverride") is byte[] bytes && bytes.Length > 0)
				{
					byte[] full = new byte[8];
					Array.Copy(bytes, full, Math.Min(bytes.Length, 8));
					assignmentSetOverride = BitConverter.ToUInt64(full, 0);
				}
			}
		}

		return new Settings(
			msiMode == 1 ? Msi.On : Msi.Off,
			msiLimit,
			(InterruptPriority)interruptPriority,
			(InterruptPolicy)interruptPolicy,
			assignmentSetOverride);
	}

	public static void SetSettings(Device device, Settings settings)
	{
		Settings current = GetSettings(device);
		ulong effectiveMask = settings.InterruptPolicy == InterruptPolicy.SpecifiedProcessors ? settings.AssignmentSetOverride : 0;
		bool msiChanged = current.MsiMode != settings.MsiMode || current.MsiLimit != settings.MsiLimit;
		bool affinityChanged = current.InterruptPolicy != settings.InterruptPolicy || current.InterruptPriority != settings.InterruptPriority || current.AssignmentSetOverride != effectiveMask;

		if (!msiChanged && !affinityChanged)
			return;

		using RegistryKey? devParamsKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\{device.InstanceId}\Device Parameters", true);
		if (devParamsKey == null)
			return;

		if (msiChanged)
		{
			using RegistryKey interruptKey = devParamsKey.CreateSubKey("Interrupt Management");
			using RegistryKey msiKey = interruptKey.CreateSubKey("MessageSignaledInterruptProperties");
			msiKey.SetValue("MSISupported", (uint)settings.MsiMode, RegistryValueKind.DWord);

			if (settings.MsiMode == Msi.Off || settings.MsiLimit == 0)
				msiKey.DeleteValue("MessageNumberLimit", false);
			else
				msiKey.SetValue("MessageNumberLimit", settings.MsiLimit, RegistryValueKind.DWord);
		}

		if (affinityChanged)
		{
			if (settings.InterruptPolicy == InterruptPolicy.MachineDefault && settings.InterruptPriority == InterruptPriority.Undefined && effectiveMask == 0)
			{
				devParamsKey.OpenSubKey("Interrupt Management", true)?.DeleteSubKeyTree("Affinity Policy", false);
			}
			else
			{
				using RegistryKey affinityKey = devParamsKey.CreateSubKey("Interrupt Management").CreateSubKey("Affinity Policy");
				affinityKey.SetValue("DevicePolicy", (uint)settings.InterruptPolicy, RegistryValueKind.DWord);

				if (settings.InterruptPolicy == InterruptPolicy.SpecifiedProcessors)
				{
					byte[] bytes = BitConverter.GetBytes(effectiveMask);
					int length = bytes.Length;
					while (length > 1 && bytes[length - 1] == 0)
						length--;

					byte[] trimmed = new byte[length];
					Array.Copy(bytes, trimmed, length);
					affinityKey.SetValue("AssignmentSetOverride", trimmed, RegistryValueKind.Binary);
				}
				else
					affinityKey.DeleteValue("AssignmentSetOverride", false);

				if (settings.InterruptPriority == InterruptPriority.Undefined)
					affinityKey.DeleteValue("DevicePriority", false);
				else
					affinityKey.SetValue("DevicePriority", (uint)settings.InterruptPriority, RegistryValueKind.DWord);
			}
		}

		if (device.Category == DeviceCategory.NetworkAdapter && NetworkHelper.GetAdapter(device).DriverType == DriverType.NDIS)
			SetRss(device, settings.InterruptPolicy, effectiveMask);
	}

	public static List<int> GetInterruptRequests(Device device)
	{
		var requests = new List<int>();

		unsafe
		{
			fixed (char* pId = device.InstanceId)
			{
				if (PInvoke.CM_Locate_DevNode(out uint devInst, pId, CM_LOCATE_DEVNODE_FLAGS.CM_LOCATE_DEVNODE_NORMAL) != CONFIGRET.CR_SUCCESS)
					return requests;

				foreach (CM_LOG_CONF confType in new[] { CM_LOG_CONF.ALLOC_LOG_CONF, CM_LOG_CONF.FILTERED_LOG_CONF, CM_LOG_CONF.BASIC_LOG_CONF })
				{
					if (PInvoke.CM_Get_First_Log_Conf(out nuint logConf, devInst, confType) != CONFIGRET.CR_SUCCESS)
						continue;

					try
					{
						nuint resDes = 0;
						nuint current = logConf;
						while (PInvoke.CM_Get_Next_Res_Des(&resDes, current, (CM_RESTYPE)4, null, 0) == CONFIGRET.CR_SUCCESS)
						{
							if (current != logConf)
								PInvoke.CM_Free_Res_Des_Handle(current);
							current = resDes;

							uint dataSize;
							if (PInvoke.CM_Get_Res_Des_Data_Size(&dataSize, resDes, 0) == CONFIGRET.CR_SUCCESS && dataSize >= 16)
							{
								byte[] data = new byte[dataSize];
								fixed (byte* pData = data)
								{
									if (PInvoke.CM_Get_Res_Des_Data(resDes, pData, dataSize, 0) == CONFIGRET.CR_SUCCESS)
										requests.Add(BitConverter.ToInt32(data, 12));
								}
							}
						}

						if (current != logConf)
							PInvoke.CM_Free_Res_Des_Handle(current);
					}
					finally
					{
						PInvoke.CM_Free_Log_Conf_Handle(logConf);
					}

					if (requests.Count > 0)
						return requests;
				}
			}
		}

		return requests;
	}

	public static void Optimize()
	{
		Dictionary<DeviceCategory, ulong> masks = GetOptimizedMasks();
		if (masks.Count == 0)
			return;

		foreach (DeviceCategory category in masks.Keys)
		{
			foreach (Device device in DevicesHelper.GetDevices(category))
			{
				Settings settings = GetSettings(device);
				Capabilities capabilities = GetCapabilities(device);
				if (GetOptimizedSettings(device, settings, capabilities, masks) is not { } optimized || optimized == settings)
					continue;

				SetSettings(device, optimized);
				DevicesHelper.Restart(device);
			}
		}
	}

	private static Settings? GetOptimizedSettings(Device device, Settings settings, Capabilities capabilities, Dictionary<DeviceCategory, ulong>? masks = null)
	{
		if (!capabilities.SupportsInterrupts)
			return null;

		masks ??= GetOptimizedMasks();
		if (!masks.TryGetValue(device.Category, out ulong mask))
			return null;

		if (device.Category == DeviceCategory.Gpu && capabilities.MaxMsiLimit == 1 && System.Numerics.BitOperations.PopCount(mask) > 1)
			mask &= 0UL - mask;

		uint limit = settings.MsiLimit;
		if (!(device.Category == DeviceCategory.NetworkAdapter && NetworkHelper.GetAdapter(device).DriverType == DriverType.NDIS))
		{
			limit = Math.Max(settings.MsiLimit, (uint)GetAssignedCoreCount(mask));

			if (capabilities.MaxMsiLimit > 0)
				limit = Math.Min(limit, capabilities.MaxMsiLimit);
		}

		return new Settings(Msi.On, limit, InterruptPriority.Undefined, InterruptPolicy.SpecifiedProcessors, mask);
	}

	public static int GetAssignedCoreCount(ulong processorMask)
	{
		if (processorMask == 0)
			return 0;

		CpuTopology topology = CpuHelper.GetTopology();
		return topology.PCores.Concat(topology.ECores).Count(core => core.Threads.Any(thread => (processorMask & thread.BitMask) != 0));
	}

	public static (bool WarnCore0, bool WarnCppc, bool WarnContention) GetWarningRules(CpuTopology topology)
	{
		Dictionary<DeviceCategory, ulong> masks = GetOptimizedMasks();
		ulong optimizedMask = 0;
		ulong seen = 0;
		bool hasContention = false;
		foreach (ulong mask in masks.Values)
		{
			if ((seen & mask) != 0)
				hasContention = true;

			seen |= mask;
			optimizedMask |= mask;
		}

		ulong core0Mask = 0;
		ulong cppcMask = 0;
		foreach (CpuCore core in topology.PCores)
		{
			bool isCore0 = core.Threads.Any(thread => thread.LogicalProcessorIndex == 0);
			foreach (CpuThread thread in core.Threads)
			{
				if (isCore0)
					core0Mask |= thread.BitMask;
				if (thread.CppcRating?.Rank == 1)
					cppcMask |= thread.BitMask;
			}
		}

		return (
			topology.PCores.Count > 4 && (optimizedMask & core0Mask) == 0,
			(optimizedMask & cppcMask) == 0,
			topology.PCores.Count > 2 && !hasContention);
	}

	private static Dictionary<DeviceCategory, ulong> GetOptimizedMasks()
	{
		CpuTopology topology = CpuHelper.GetTopology();
		if (_optimizedMasks != null && ReferenceEquals(_maskTopology, topology))
			return _optimizedMasks;

		var masks = new Dictionary<DeviceCategory, ulong>();
		List<CpuCore> pCores = topology.PCores;
		List<CpuCore> eCores = topology.ECores;
		int pCount = pCores.Count;
		int eCount = eCores.Count;

		if (pCount == 2 && eCount == 0)
		{
			ulong core0Mask = pCores[0].Threads.First().BitMask;
			masks[DeviceCategory.AudioController] = core0Mask;
			masks[DeviceCategory.Gpu] = pCores[1].Threads.First().BitMask;
			masks[DeviceCategory.Xhci] = core0Mask;
			masks[DeviceCategory.NetworkAdapter] = core0Mask;
		}
		else if (pCount >= 4 || (pCount >= 2 && eCount > 0))
		{
			bool gpuSupportsTwoCores = pCount >= 3 && DevicesHelper.GetDevices(DeviceCategory.Gpu)
				.Any(gpu => GetCapabilities(gpu).MaxMsiLimit >= 2);

			var orderedPCores = pCores
				.Select((core, index) =>
				{
					bool isCore0 = core.Threads.Any(thread => thread.LogicalProcessorIndex == 0);
					int rank = core.Threads.Select(thread => thread.CppcRating?.Rank).FirstOrDefault(r => r.HasValue) ?? 0;
					bool isRank1 = rank == 1;
					int tier = pCount == 4 && eCount == 0
						? (isRank1 ? 1 : 0)
						: (!isRank1 ? (!isCore0 ? 0 : 1) : (!isCore0 ? 2 : 3));

					return (core.Threads.First().BitMask, Tier: tier, Rank: rank, Index: index);
				})
				.OrderBy(core => core.Tier)
				.ThenByDescending(core => core.Rank)
				.ThenByDescending(core => core.Index)
				.ToList();

			var orderedECores = eCores
				.Select((core, index) => (
					BitMask: core.Threads.First().BitMask,
					Rank: core.Threads.Select(thread => thread.CppcRating?.Rank).FirstOrDefault(r => r.HasValue) ?? 0,
					Index: index))
				.OrderByDescending(core => core.Rank)
				.ThenByDescending(core => core.Index)
				.ToList();

			int gpuCoreCount = gpuSupportsTwoCores ? 2 : 1;
			ulong gpuMask = orderedPCores[0].BitMask;
			if (gpuCoreCount == 2)
				gpuMask |= orderedPCores[1].BitMask;

			var remainingPCores = orderedPCores.Skip(gpuCoreCount).ToList();
			List<ulong> devicePool =
			[
				.. remainingPCores.Where(core => core.Tier == 0).Select(core => core.BitMask),
				.. orderedECores.Select(core => core.BitMask),
				.. remainingPCores.Where(core => core.Tier > 0).Select(core => core.BitMask),
			];

			ulong nicMask = devicePool[0];
			ulong xhciMask = devicePool[devicePool.Count >= 3 ? 1 : 0];
			ulong audioMask = devicePool[devicePool.Count >= 3 ? 2 : 1];

			masks[DeviceCategory.AudioController] = audioMask;
			masks[DeviceCategory.Gpu] = gpuMask;
			masks[DeviceCategory.Xhci] = xhciMask;
			masks[DeviceCategory.NetworkAdapter] = nicMask;
		}

		_maskTopology = topology;
		return _optimizedMasks = masks;
	}

	private static void SetRss(Device device, InterruptPolicy policy, ulong processorMask)
	{
		using RegistryKey? classKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(device.RegistryPath["HKEY_LOCAL_MACHINE\\".Length..], true);
		if (classKey?.GetValue("*PhysicalMediaType")?.ToString() != "14")
			return;

		(int BaseProcNumber, int MaxProcNumber, int CoreCount)? placement = policy == InterruptPolicy.SpecifiedProcessors ? GetRssPlacement(processorMask) : null;

		if (placement is not { } rss)
		{
			classKey.SetValue("*RSS", "0", RegistryValueKind.String);
			foreach (string key in new[] { "*RSSProfile", "*RssBaseProcGroup", "*RssBaseProcNumber", "*RssMaxProcNumber", "*MaxRssProcessors", "*NumRSSQueues" })
				classKey.DeleteValue(key, false);
			return;
		}

		IReadOnlyList<int> allowedQueues = NetworkHelper.GetMaxRssQueueCount(device);
		int queues = allowedQueues.Where(count => count >= rss.CoreCount).DefaultIfEmpty(allowedQueues.Max()).Min();

		classKey.SetValue("*RSS", "1", RegistryValueKind.String);
		classKey.SetValue("*RSSProfile", "4", RegistryValueKind.String);
		classKey.SetValue("*RssBaseProcGroup", "0", RegistryValueKind.String);
		classKey.SetValue("*RssBaseProcNumber", rss.BaseProcNumber.ToString(), RegistryValueKind.String);
		classKey.SetValue("*RssMaxProcNumber", rss.MaxProcNumber.ToString(), RegistryValueKind.String);
		classKey.SetValue("*MaxRssProcessors", queues.ToString(), RegistryValueKind.String);
		classKey.SetValue("*NumRSSQueues", queues.ToString(), RegistryValueKind.String);
	}

	private static (int BaseProcNumber, int MaxProcNumber, int CoreCount)? GetRssPlacement(ulong processorMask)
	{
		if (processorMask == 0)
			return null;

		CpuTopology topology = CpuHelper.GetTopology();
		List<(int Min, int Max)> selected = [.. topology.PCores.Concat(topology.ECores)
			.Where(core => core.Threads.Any(thread => (processorMask & thread.BitMask) != 0))
			.Select(core => (Min: core.Threads.Min(thread => thread.LogicalProcessorIndex), Max: core.Threads.Max(thread => thread.LogicalProcessorIndex)))
			.OrderBy(core => core.Min)];

		if (selected.Count == 0 || selected.Any(core => core.Max > 63))
			return null;

		int baseProcNumber = selected[0].Min;
		int maxProcNumber = selected[^1].Max;
		if (selected.Sum(core => core.Max - core.Min + 1) != maxProcNumber - baseProcNumber + 1)
			return null;

		return (baseProcNumber, maxProcNumber, selected.Count);
	}
}

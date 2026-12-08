using AutoOS.App.Data.Models.CPU;
using AutoOS.App.Data.Models.Scheduling;
using AutoOS.Core.Data.Enums.Scheduling;
using AutoOS.Core.Data.Models.CPU;
using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.Network;
using AutoOS.Core.Helpers.CPU;
using AutoOS.Core.Helpers.Scheduling;
using NetworkHelper = AutoOS.Core.Helpers.Network.NetworkHelper;

namespace AutoOS.App.ViewModels.Dialogs.Scheduling;

public sealed partial class ProcessorsDialogViewModel : BaseDialogViewModel
{
	private readonly int? _maxRssQueues;
	private readonly int? _maxMsiLimit;

	[ObservableProperty]
	public partial ObservableCollection<CpuCoreGroup> CpuGroups { get; set; } = [];

	[ObservableProperty]
	public partial ulong AssignmentSetOverride { get; set; }

	public string DeviceName { get; }

	private sealed record CoreSelection(CpuCoreItem Core, CpuThreadItem FirstThread, int MinProcessor, int MaxProcessor);

	public ProcessorsDialogViewModel(ulong assignmentSetOverride, CpuTopology cpuTopology, Device device,
		IEnumerable<DeviceSchedulingItem> schedulingItems)
	{
		DeviceName = device.FriendlyName;
		AssignmentSetOverride = assignmentSetOverride;
		Title = "Edit specified processors";
		PrimaryButtonText = "Save";
		CloseButtonText = "Cancel";
		IsPrimaryButtonEnabled = true;
		CpuGroups = [.. GroupCpuSetsSequentially(cpuTopology)];

		if (device.Category == DeviceCategory.NetworkAdapter && NetworkHelper.GetAdapter(device) is { DriverType: DriverType.NDIS, Type: AdapterType.Ethernet })
			_maxRssQueues = NetworkHelper.GetMaxRssQueueCount(device).Max();

		if (schedulingItems.FirstOrDefault(item => item.Device == device)?.Capabilities.MaxMsiLimit is > 0 and uint maxMsiLimit)
			_maxMsiLimit = (int)maxMsiLimit;

		(bool warnCore0, bool warnCppc, bool warnContention) = SchedulingHelper.GetWarningRules(cpuTopology);

		if (warnCore0)
		{
			foreach (CpuCoreItem core in CpuGroups.SelectMany(group => group.Cores))
			{
				if (!core.Threads.Any(thread => thread.LogicalProcessorIndex == 0))
					continue;

				foreach (CpuThreadItem thread in core.Threads)
					thread.HasCore0Warning = true;

				break;
			}
		}

		Dictionary<int, List<Device>> assignments = BuildInterruptAssignments(device, schedulingItems);
		List<CpuThreadItem> threads = [.. CpuGroups.SelectMany(group => group.Cores).SelectMany(core => core.Threads)];
		foreach (CpuThreadItem thread in threads)
		{
			int index = thread.LogicalProcessorIndex;

			if (assignments.TryGetValue(index, out List<Device>? devices))
				thread.AssignedDevices = devices;

			thread.Device = device;
			thread.IgnoreCppcWarning = !warnCppc;
			thread.IgnoreCategoryContention = !warnContention;
			thread.IsSelected = (AssignmentSetOverride & thread.BitMask) != 0;
			thread.PropertyChanged += (_, args) =>
			{
				if (args.PropertyName == nameof(CpuThreadItem.IsSelected))
				{
					AssignmentSetOverride = thread.IsSelected ? AssignmentSetOverride | thread.BitMask : AssignmentSetOverride & ~thread.BitMask;
					RefreshSelectionState();
				}
			};
		}

		RefreshSelectionState();
	}

	private void RefreshSelectionState()
	{
		if (_maxRssQueues == null && _maxMsiLimit == null)
			return;

		List<CoreSelection> entries = [.. CpuGroups.SelectMany(group => group.Cores)
			.Select(core => new CoreSelection(
				core,
				core.Threads.MinBy(thread => thread.LogicalProcessorIndex)!,
				core.Threads.Min(thread => thread.LogicalProcessorIndex),
				core.Threads.Max(thread => thread.LogicalProcessorIndex)))
			.OrderBy(entry => entry.MinProcessor)];

		List<CoreSelection> selected = [.. entries.Where(entry => entry.Core.Threads.Any(thread => thread.IsSelected))];
		int maxCores = Math.Min(_maxRssQueues ?? int.MaxValue, _maxMsiLimit ?? int.MaxValue);
		bool capReached = selected.Count >= maxCores;
		bool isRss = _maxRssQueues != null;

		foreach (CoreSelection entry in entries)
		{
			bool coreSelected = entry.Core.Threads.Any(thread => thread.IsSelected);
			bool adjacent = !isRss || selected.Count == 0 || selected.Any(other => other.MaxProcessor + 1 == entry.MinProcessor || entry.MaxProcessor + 1 == other.MinProcessor);

			foreach (CpuThreadItem thread in entry.Core.Threads)
			{
				bool threadAllowed = !isRss || ReferenceEquals(thread, entry.FirstThread) || thread.IsSelected;
				thread.IsEnabled = threadAllowed && (coreSelected || (!capReached && adjacent));
			}
		}

		if (isRss)
			IsPrimaryButtonEnabled = selected.Zip(selected.Skip(1)).All(pair => pair.First.MaxProcessor + 1 == pair.Second.MinProcessor);
	}

	private static List<CpuCoreGroup> GroupCpuSetsSequentially(CpuTopology cpuSetsInfo)
	{
		var groups = new List<CpuCoreGroup>();
		var cpuSets = cpuSetsInfo.CpuSets.OrderBy(c => c.LogicalProcessorIndex).ToList();
		if (cpuSets.Count == 0) return groups;

		var currentSets = new List<CpuSet> { cpuSets[0] };
		int groupIndex = 0;
		int coreOffset = 0;

		for (int i = 1; i < cpuSets.Count; i++)
		{
			CpuSet previous = cpuSets[i - 1];
			CpuSet current = cpuSets[i];

			if (previous.EfficiencyClass != current.EfficiencyClass || previous.LastLevelCacheIndex != current.LastLevelCacheIndex || previous.NumaNodeIndex != current.NumaNodeIndex)
			{
				CpuCoreGroup group = CreateGroup(currentSets, previous, cpuSetsInfo, groupIndex++, coreOffset);
				groups.Add(group);
				coreOffset += group.Cores.Count;
				currentSets = [];
			}
			currentSets.Add(current);
		}

		if (currentSets.Count > 0)
		{
			groups.Add(CreateGroup(currentSets, currentSets[0], cpuSetsInfo, groupIndex, coreOffset));
		}

		return groups;
	}

	private static CpuCoreGroup CreateGroup(List<CpuSet> cpuSets, CpuSet sample, CpuTopology info, int groupIndex, int coreOffset)
	{
		string name = "P-Cores";

		if (info.EfficiencyClass)
		{
			name = (sample.EfficiencyClass == 0) ? "E-Cores" : "P-Cores";
		}
		else if (info.LastLevelCache || info.NumaNode)
		{
			name = $"CCD {groupIndex}";
		}

		return new CpuCoreGroup
		{
			Name = name,
			Cores = [.. CpuHelper.GroupCpuSetsByCore(cpuSets, coreOffset).Select(core => new CpuCoreItem(core))]
		};
	}

	private static Dictionary<int, List<Device>> BuildInterruptAssignments(Device device, IEnumerable<DeviceSchedulingItem> schedulingItems)
	{
		var assignments = new Dictionary<int, List<Device>>();
		foreach (DeviceSchedulingItem item in schedulingItems)
		{
			if (item.InterruptPolicy != InterruptPolicy.SpecifiedProcessors || item.AssignmentSetOverride == 0 || item.Device.InstanceId == device.InstanceId)
				continue;

			ulong bits = item.AssignmentSetOverride;
			while (bits != 0)
			{
				int i = System.Numerics.BitOperations.TrailingZeroCount(bits);
				bits &= bits - 1;

				if (!assignments.TryGetValue(i, out List<Device>? devices))
					assignments[i] = devices = [];
				devices.Add(item.Device);
			}
		}

		return assignments;
	}
}

using AutoOS.Core.Data.Models.CPU;
using AutoOS.Core.Data.Models.Devices;
using Microsoft.UI.Xaml;

namespace AutoOS.App.Data.Models.CPU;

public sealed partial class CpuThreadItem(CpuThread thread) : ObservableObject
{
	public CpuThread Thread { get; } = thread;
	public uint CpuId => Thread.CpuId;
	public int LogicalProcessorIndex => Thread.LogicalProcessorIndex;
	public string Name => Thread.Name;
	public ulong BitMask => Thread.BitMask;
	public CppcRating? CppcRating => Thread.CppcRating;
	public IReadOnlyList<Device> AssignedDevices { get; internal set; } = [];
	public Device? Device { get; internal set; }
	internal IReadOnlyList<CpuThreadItem>? CoreThreads { get; set; }
	public bool HasCppcWarning => !IgnoreCppcWarning && CppcRating?.Rank == 1;
	public bool HasCore0Warning { get; internal set; }
	public bool IgnoreCppcWarning { get; internal set; }
	public bool HasSiblingSelection => CoreThreads?.Any(sibling => !ReferenceEquals(sibling, this) && sibling.IsSelected) == true;
	public bool IgnoreCategoryContention { get; internal set; }
	public bool HasCategoryContention
	{
		get
		{
			if (IgnoreCategoryContention)
				return false;

			HashSet<DeviceCategory> categories = [];
			foreach (Device device in EffectiveDevices)
				categories.Add(device.Category);

			return categories.Count > 1;
		}
	}
	public bool HasWarning => HasCppcWarning || HasCore0Warning || HasSiblingSelection || HasCategoryContention;
	public Style? BadgeStyle => HasWarning && Application.Current.Resources.TryGetValue("CautionValueInfoBadgeStyle", out object? resource) ? resource as Style : null;
	public string InfoBadgeToolTip
	{
		get
		{
			List<string> lines = [];
			if (HasCore0Warning)
				lines.Add("Avoid assigning Core 0!");
			if (HasCppcWarning)
				lines.Add("Avoid assigning devices to #1 CPPC cores!");
			if (HasSiblingSelection)
				lines.Add("Avoid assigning both threads of the same core!");
			if (HasCategoryContention)
				lines.Add("Avoid assigning multiple devices to the same core!");
			if (AssignmentToolTip.Length > 0)
				lines.Add(AssignmentToolTip);

			return string.Join("\n\n", lines);
		}
	}
	public int AssignedDeviceCount => AssignedDevices.Count + (IsSelected && Device != null ? 1 : 0);
	public bool HasAssignment => AssignedDeviceCount > 0;
	public string AssignmentToolTip => string.Join("\n", EffectiveDevices.Select(device => device.FriendlyName));

	private IEnumerable<Device> EffectiveDevices
	{
		get
		{
			foreach (Device device in AssignedDevices)
				yield return device;

			if (IsSelected && Device is { } owner)
				yield return owner;
		}
	}

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(AssignedDeviceCount))]
	[NotifyPropertyChangedFor(nameof(HasAssignment))]
	[NotifyPropertyChangedFor(nameof(AssignmentToolTip))]
	[NotifyPropertyChangedFor(nameof(HasSiblingSelection))]
	[NotifyPropertyChangedFor(nameof(HasCategoryContention))]
	[NotifyPropertyChangedFor(nameof(HasWarning))]
	[NotifyPropertyChangedFor(nameof(BadgeStyle))]
	[NotifyPropertyChangedFor(nameof(InfoBadgeToolTip))]
	public partial bool IsSelected { get; set; }

	[ObservableProperty]
	public partial bool IsEnabled { get; set; } = true;

	partial void OnIsSelectedChanged(bool value)
	{
		if (CoreThreads is not { } siblings)
			return;

		foreach (CpuThreadItem sibling in siblings)
		{
			if (!ReferenceEquals(sibling, this))
				sibling.NotifySelectionChanged();
		}
	}

	internal void NotifySelectionChanged() => OnPropertyChanged(string.Empty);
}

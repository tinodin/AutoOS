using System.Diagnostics.CodeAnalysis;
using AutoOS.App.Data.Enums.Scheduling;
using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.Scheduling;

namespace AutoOS.App.Data.Models.Scheduling;

public sealed partial class Node : ObservableObject, INotifyDataErrorInfo, INotifyPropertyChanged, IOrderedNode
{
	[DynamicDependency(nameof(IsExpanded), typeof(Node))]
	[DynamicDependency(nameof(Children), typeof(Node))]
	[DynamicDependency(nameof(DisplayName), typeof(Node))]
	[DynamicDependency(nameof(DisplayMsi), typeof(Node))]
	[DynamicDependency(nameof(DisplayMsiLimit), typeof(Node))]
	[DynamicDependency(nameof(DisplayInterruptPriority), typeof(Node))]
	[DynamicDependency(nameof(DisplayInterruptPolicy), typeof(Node))]
	[DynamicDependency(nameof(DisplayInterruptRequests), typeof(Node))]
	[DynamicDependency(nameof(DisplayProcessors), typeof(Node))]
	[DynamicDependency(nameof(ChangeSetting), typeof(Node))]
	[DynamicDependency(nameof(ChangeOriginal), typeof(Node))]
	[DynamicDependency(nameof(ChangeNew), typeof(Node))]
	internal Node(NodeKind nodeKind, string baseDisplayName, DeviceSchedulingItem? item = null, DeviceCategory? groupCategory = null)
	{
		NodeKind = nodeKind;
		BaseDisplayName = baseDisplayName;
		DisplayName = baseDisplayName;
		Item = item;
		GroupCategory = groupCategory;
		Description = item?.Device.Location ?? string.Empty;
	}

	public NodeKind NodeKind { get; }

	[ObservableProperty]
	public partial DeviceSchedulingItem? Item { get; set; }

	public Device? Device => Item?.Device;

	public DeviceCategory? GroupCategory { get; }

	public string BaseDisplayName { get; }

	public string Description { get; }

	public bool IsExpanded { get; set; } = true;

	public ObservableCollection<Node> Children { get; } = [];

	internal int Order { get; set; }

	int IOrderedNode.Order => Order;

	[ObservableProperty]
	public partial string DisplayName { get; set; }

	public bool IsDevice => NodeKind == NodeKind.Device;

	public bool CanEditAssignmentSetOverride => Item?.CanEditAssignmentSetOverride == true;

	public bool HasDeviceError => Item?.HasDeviceError == true;

	public bool HasMsiLimitWarning => Item?.HasMsiLimitWarning == true;

	public bool HasInterruptRequestWarning => Item?.HasInterruptRequestWarning == true;

	public bool HasProcessorsWarning => Item?.HasProcessorsWarning == true;

	public int AssignmentSetOverrideCount => Item?.AssignmentSetOverrideCount ?? 0;

	public bool HasErrors => HasDeviceError || HasMsiLimitWarning || HasInterruptRequestWarning || HasProcessorsWarning;

	public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

	public IEnumerable GetErrors(string? propertyName)
	{
		if (propertyName == nameof(DisplayName) && Item?.ProblemStatus is { Length: > 0 } problemStatus)
			return new[] { problemStatus };

		if (propertyName == nameof(DisplayProcessors) && Item?.ProcessorWarning is { Length: > 0 } processorWarning)
			return new[] { processorWarning };

		if (propertyName == nameof(DisplayInterruptRequests) && HasInterruptRequestWarning)
			return new[] { "MSI Mode is on but device uses line-based interrupts!" };

		if (propertyName is not null and not nameof(DisplayMsiLimit) || !HasMsiLimitWarning)
			return Array.Empty<string>();

		return new[] { $"Should be at least {AssignmentSetOverrideCount}" };
	}

	public double EffectiveMaxMsiLimit => Item?.EffectiveMaxMsiLimit ?? 0;

	public IReadOnlyList<Option> MsiOptions => Item?.MsiOptions ?? [];

	public IReadOnlyList<Option> InterruptPriorityOptions => SchedulingSettings.InterruptPriorityOptions;

	public IReadOnlyList<Option> InterruptPolicyOptions => SchedulingSettings.InterruptPolicyOptions;

	public string DisplayMsi => Item?.DisplayMsi ?? string.Empty;

	public string DisplayMsiLimit => Item?.DisplayMsiLimit ?? string.Empty;

	public string DisplayInterruptPriority => Item?.DisplayInterruptPriority ?? string.Empty;

	public string DisplayInterruptPolicy => Item?.DisplayInterruptPolicy ?? string.Empty;

	public string DisplayInterruptRequests => Item?.DisplayInterruptRequests ?? string.Empty;

	public string DisplayProcessors => Item?.DisplayProcessors ?? string.Empty;

	public string? ChangeSetting { get; init; }

	public string? ChangeOriginal { get; init; }

	public string? ChangeNew { get; init; }

	internal static Node ForChange(string device, string setting, string original, string @new)
		=> new(NodeKind.Change, device) { ChangeSetting = setting, ChangeOriginal = original, ChangeNew = @new };

	partial void OnItemChanged(DeviceSchedulingItem? value)
	{
		if (value != null)
			value.PropertyChanged += OnItemPropertyChanged;
	}

	private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		OnPropertyChanged(e.PropertyName ?? string.Empty);
		OnPropertyChanged(nameof(DisplayMsi));
		OnPropertyChanged(nameof(DisplayMsiLimit));
		OnPropertyChanged(nameof(DisplayInterruptPriority));
		OnPropertyChanged(nameof(DisplayInterruptPolicy));
		OnPropertyChanged(nameof(DisplayInterruptRequests));
		OnPropertyChanged(nameof(DisplayProcessors));
		OnPropertyChanged(nameof(CanEditAssignmentSetOverride));
		OnPropertyChanged(nameof(HasDeviceError));
		OnPropertyChanged(nameof(HasMsiLimitWarning));
		OnPropertyChanged(nameof(HasInterruptRequestWarning));
		OnPropertyChanged(nameof(HasProcessorsWarning));
		OnPropertyChanged(nameof(AssignmentSetOverrideCount));
		OnPropertyChanged(nameof(HasErrors));
		ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(nameof(DisplayName)));
		ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(nameof(DisplayMsiLimit)));
		ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(nameof(DisplayInterruptRequests)));
		ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(nameof(DisplayProcessors)));
	}
}

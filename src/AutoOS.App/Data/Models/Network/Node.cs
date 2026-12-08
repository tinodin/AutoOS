using System.Diagnostics.CodeAnalysis;
using AutoOS.App.Data.Enums.Network;
using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.Network;

namespace AutoOS.App.Data.Models.Network;

public sealed partial class Node : ObservableObject, INotifyDataErrorInfo, IOrderedNode
{
	[DynamicDependency(nameof(IsExpanded), typeof(Node))]
	[DynamicDependency(nameof(Children), typeof(Node))]
	[DynamicDependency(nameof(DisplayName), typeof(Node))]
	[DynamicDependency(nameof(DisplayCurrent), typeof(Node))]
	[DynamicDependency(nameof(DisplayRecommended), typeof(Node))]
	[DynamicDependency(nameof(HasPendingRecommendation), typeof(Node))]
	[DynamicDependency(nameof(DisplayOriginal), typeof(Node))]
	[DynamicDependency(nameof(DisplayDefault), typeof(Node))]
	[DynamicDependency(nameof(HasErrors), typeof(Node))]
	internal Node(NodeKind nodeKind, AdapterItem item, SettingState? state = null)
	{
		NodeKind = nodeKind;
		Item = item;
		State = state;
		BaseDisplayName = state?.Setting.Name ?? item.Device.FriendlyName;
		DisplayName = BaseDisplayName;

		if (nodeKind == NodeKind.Adapter)
			item.PropertyChanged += OnItemPropertyChanged;
	}

	public NodeKind NodeKind { get; }

	public AdapterItem Item { get; }

	public Device Device => Item.Device;

	public Adapter Adapter => Item.Adapter;

	public Setting? Setting => State?.Setting;

	public string BaseDisplayName { get; }

	public string Description => Setting?.Key ?? $"{Adapter.DriverType} {Device.DriverVersion}";

	public bool IsExpanded { get; set; } = true;

	public ObservableCollection<Node> Children { get; } = [];

	internal int Order { get; set; }

	int IOrderedNode.Order => Order;

	[ObservableProperty]
	public partial string DisplayName { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(DisplayCurrent))]
	[NotifyPropertyChangedFor(nameof(DisplayRecommended))]
	[NotifyPropertyChangedFor(nameof(DisplayOriginal))]
	[NotifyPropertyChangedFor(nameof(DisplayDefault))]
	[NotifyPropertyChangedFor(nameof(IsModified))]
	[NotifyPropertyChangedFor(nameof(HasPendingRecommendation))]
	[NotifyPropertyChangedFor(nameof(IsDefault))]
	[NotifyPropertyChangedFor(nameof(HasErrors))]
	public partial SettingState? State { get; set; }

	public bool IsModified => State?.IsModified == true;

	public bool HasErrors => (NodeKind == NodeKind.Setting && State?.HasErrors == true) || HasDeviceError;

	public bool HasDeviceError => NodeKind == NodeKind.Adapter && Item.HasDeviceError;

	public bool HasPendingRecommendation => State?.HasPendingRecommendation == true;

	public bool IsDefault => State?.IsDefault == true;

	public string DisplayCurrent => State?.DisplayCurrent ?? string.Empty;

	public string DisplayRecommended => State?.DisplayRecommended ?? string.Empty;

	public string DisplayOriginal => State?.DisplayOriginal ?? string.Empty;

	public string DisplayDefault => State == null || Setting == null ? string.Empty : State.GetDisplayValue(Setting.Default);

	public IReadOnlyList<Option>? Options => Setting?.Options;

	public string ValueToolTip => GetRangeToolTipOr(DisplayCurrent);

	public string OriginalValueToolTip => GetRangeToolTipOr(DisplayOriginal);

	private string GetRangeToolTipOr(string displayValue) =>
		Setting is { } setting && setting.Options.Count == 0 && (setting.Min.HasValue || setting.Max.HasValue) ? SettingState.GetRangeToolTip(setting) : displayValue;

	public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

	public IEnumerable GetErrors(string? propertyName)
	{
		if (NodeKind == NodeKind.Adapter)
		{
			if (propertyName is null or nameof(DisplayName) && Item.ProblemStatus is { Length: > 0 } problemStatus)
				return new[] { problemStatus };

			return Array.Empty<string>();
		}

		if (propertyName is not null and not nameof(DisplayCurrent))
			return Array.Empty<string>();
		if (State == null || Setting == null)
			return Array.Empty<string>();

		return Validation.GetErrors(State, Setting);
	}

	partial void OnStateChanged(SettingState? value)
	{
		if (value != null)
			value.PropertyChanged += OnStatePropertyChanged;
	}

	private void OnStatePropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		OnPropertyChanged(e.PropertyName ?? string.Empty);
		if (e.PropertyName == nameof(SettingState.Value))
		{
			OnPropertyChanged(nameof(HasErrors));
			ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(nameof(DisplayCurrent)));
		}
	}

	private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		OnPropertyChanged(e.PropertyName ?? string.Empty);
		OnPropertyChanged(nameof(HasDeviceError));
		OnPropertyChanged(nameof(HasErrors));
		ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(nameof(DisplayName)));
	}
}

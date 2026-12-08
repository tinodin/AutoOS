using System.Windows.Input;
using AutoOS.App.Data.Commands;
using AutoOS.App.Data.Enums;
using AutoOS.App.Data.Enums.Scheduling;
using AutoOS.App.Data.Models.Scheduling;
using AutoOS.App.Extensions;
using AutoOS.App.Helpers.StatusCenter;
using AutoOS.App.Services;
using AutoOS.App.ViewModels.Dialogs.Scheduling;
using AutoOS.Core.Data.Enums.Scheduling;
using AutoOS.Core.Data.Models.CPU;
using AutoOS.Core.Helpers.CPU;
using AutoOS.Core.Helpers.Devices;
using AutoOS.Core.Helpers.Scheduling;
using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.Scheduling;
using Microsoft.Win32;
using Microsoft.UI.Xaml;

namespace AutoOS.App.ViewModels;

public sealed partial class SchedulingPageViewModel(IDialogService dialogService) : ObservableObject
{
	private readonly Stack<(Device Device, Settings Settings)> _undoStates = [];
	private readonly Stack<(Device Device, Settings Settings)> _redoStates = [];
	private readonly Dictionary<Device, DeviceSchedulingItem> _items = [];
	public Action? RefreshFilterAction { get; set; }

	public Action? RefreshFilterOnlyAction { get; set; }

	public ObservableCollection<Device> Devices { get; } = [];

	public ObservableCollection<Node> TreeNodes { get; } = [];

	public ObservableCollection<Node> ChangesNodes { get; } = [];

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(UndoCommand))]
	[NotifyCanExecuteChangedFor(nameof(RedoCommand))]
	[NotifyCanExecuteChangedFor(nameof(OptimizeCommand))]
	[NotifyCanExecuteChangedFor(nameof(SaveChangesCommand))]
	[NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
	public partial bool IsLoaded { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(SwitchPresenterValue))]
	public partial PageMode PageState { get; set; } = PageMode.Loading;

	public string SwitchPresenterValue => PageState switch
	{
		PageMode.Loading => "Loading",
		PageMode.Loaded => "Loaded",
		_ => throw new UnreachableException()
	};

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(NormalVisibility))]
	[NotifyPropertyChangedFor(nameof(ViewChangesVisibility))]
	public partial bool ViewChangesActive { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ViewChangesLabel))]
	[NotifyCanExecuteChangedFor(nameof(SaveChangesCommand))]
	public partial int ModifiedCount { get; set; }

	public string ViewChangesLabel => $"View Changes ({ModifiedCount})";

	public Visibility NormalVisibility => ViewChangesActive ? Visibility.Collapsed : Visibility.Visible;

	public Visibility ViewChangesVisibility => ViewChangesActive ? Visibility.Visible : Visibility.Collapsed;

	[ObservableProperty]
	public partial string SearchText { get; set; } = string.Empty;

	[ObservableProperty]
	public partial bool FilterDevice { get; set; } = true;

	[ObservableProperty]
	public partial bool FilterLocation { get; set; }

	[ObservableProperty]
	public partial bool FilterInstanceId { get; set; }

	[ObservableProperty]
	public partial bool FilterVendorId { get; set; }

	[ObservableProperty]
	public partial bool FilterDeviceId { get; set; }

	[ObservableProperty]
	public partial bool FilterDriverVersion { get; set; }

	[ObservableProperty]
	public partial bool FilterMsi { get; set; } = true;

	[ObservableProperty]
	public partial bool FilterMsiLimit { get; set; } = true;

	[ObservableProperty]
	public partial bool FilterInterruptPriority { get; set; } = true;

	[ObservableProperty]
	public partial bool FilterInterruptPolicy { get; set; } = true;

	[ObservableProperty]
	public partial bool FilterAssignmentSetOverride { get; set; } = true;

	[ObservableProperty]
	public partial FilterMode FilterMode { get; set; } = FilterMode.Contains;

	public bool CanUndo => IsLoaded && _undoStates.Count > 0;

	public bool CanRedo => IsLoaded && _redoStates.Count > 0;

	public bool CanSave => IsLoaded && ModifiedCount > 0;

	public bool CanRestore => IsLoaded && Devices.Any(HasPendingDefaults);

	public bool CanOptimize => IsLoaded && Devices.Any(HasPendingOptimization);

	public ICommand CopyTextCommand { get; } = new CopyTextCommand();

	[RelayCommand(CanExecute = nameof(CanUndo))]
	private void Undo() => MoveState(_undoStates, _redoStates);

	[RelayCommand(CanExecute = nameof(CanRedo))]
	private void Redo() => MoveState(_redoStates, _undoStates);

	[RelayCommand(CanExecute = nameof(CanOptimize))]
	private async Task OptimizeAsync()
	{
		var viewModel = new OptimizeDialogViewModel(Devices, HasPendingOptimization);
		if (await dialogService.ShowDialogAsync(viewModel) != DialogResult.Primary || viewModel.SelectedDevices.Count == 0)
			return;

		var workItems = new List<(DeviceSchedulingItem Item, Settings Settings)>();
		foreach (Device device in viewModel.SelectedDevices)
		{
			if (_items.TryGetValue(device, out DeviceSchedulingItem? item) && item.HasPendingOptimization)
				workItems.Add((item, item.Optimized!));
		}

		if (workItems.Count == 0)
			return;

		StatusCenterItem card = StatusCenterHelper.AddCard_OptimizeSettings(ReturnResult.InProgress, "scheduling settings", "device", workItems.Count);
		var applied = new Dictionary<Device, Settings>();
		var failedDevices = new List<string>();
		IsLoaded = false;
		try
		{
			foreach ((DeviceSchedulingItem item, Settings settings) in workItems)
			{
				try
				{
					SchedulingHelper.SetSettings(item.Device, settings);
				}
				catch
				{
					failedDevices.Add(item.Device.FriendlyName);
					continue;
				}

				applied[item.Device] = settings;
			}
		}
		finally
		{
			IsLoaded = true;
		}

		foreach ((Device device, Settings settings) in applied)
		{
			if (!await Task.Run(() => DevicesHelper.Restart(device)))
				failedDevices.Add(device.FriendlyName);
			else
			{
				RefreshDeviceState(device);
				RefreshInterruptRequests(device);
			}

			_items[device].MarkApplied(settings);
		}

		StatusCenterHelper.RemoveItem(card);
		if (failedDevices.Count == 0)
			StatusCenterHelper.AddCard_OptimizeSettings(ReturnResult.Success, "scheduling settings", "device", workItems.Count, applied.Count);
		else
			StatusCenterHelper.AddCard_OptimizeSettings(ReturnResult.Failed, "scheduling settings", "device", workItems.Count);
		RefreshAfterEdit();
	}

	[RelayCommand(CanExecute = nameof(CanSave))]
	private async Task SaveChangesAsync()
	{
		var workItems = _items.Values.Where(item => item.IsModified).ToList();
		if (workItems.Count == 0)
			return;

		int totalChanges = workItems.Sum(item => item.ModifiedFieldCount);
		string changesText = totalChanges == 1 ? "1 change" : $"{totalChanges} changes";
		StatusCenterItem card = StatusCenterHelper.AddCard_SaveChanges(ReturnResult.InProgress, changesText);
		var applied = new Dictionary<Device, Settings>();
		int succeededChanges = 0;
		IsLoaded = false;
		try
		{
			foreach (DeviceSchedulingItem item in workItems)
			{
				Settings staged = item.CaptureSnapshot();
				int fieldCount = item.ModifiedFieldCount;
				try
				{
					SchedulingHelper.SetSettings(item.Device, staged);
				}
				catch
				{
					continue;
				}

				applied[item.Device] = staged;
				succeededChanges += fieldCount;
			}
		}
		finally
		{
			IsLoaded = true;
		}

		int failedChanges = totalChanges - succeededChanges;
		StatusCenterHelper.RemoveItem(card);
		if (failedChanges == 0)
			StatusCenterHelper.AddCard_SaveChanges(ReturnResult.Success, changesText, succeededChanges);
		else if (succeededChanges == 0)
			StatusCenterHelper.AddCard_SaveChanges(ReturnResult.Failed, changesText, failedChanges);
		else
		{
			StatusCenterHelper.AddCard_SaveChanges(ReturnResult.Success, changesText, succeededChanges);
			StatusCenterHelper.AddCard_SaveChanges(ReturnResult.Failed, changesText, failedChanges);
		}

		foreach ((Device device, Settings staged) in applied)
		{
			StatusCenterItem restartCard = StatusCenterHelper.AddCard_DeviceRestart(ReturnResult.InProgress, device);
			bool restarted = await Task.Run(() => DevicesHelper.Restart(device));
			StatusCenterHelper.RemoveItem(restartCard);
			StatusCenterHelper.AddCard_DeviceRestart(restarted ? ReturnResult.Success : ReturnResult.Failed, device);
			if (restarted)
			{
				RefreshDeviceState(device);
				RefreshInterruptRequests(device);
			}

			_items[device].MarkApplied(staged);
		}
		_undoStates.Clear();
		_redoStates.Clear();
		if (failedChanges == 0)
			ViewChangesActive = false;
		RefreshAfterEdit();
	}

	[RelayCommand(CanExecute = nameof(CanRestore))]
	private async Task RestoreAsync()
	{
		var viewModel = new RestoreDialogViewModel(Devices, HasPendingDefaults);
		if (await dialogService.ShowDialogAsync(viewModel) != DialogResult.Primary || viewModel.SelectedDevices.Count == 0)
			return;

		var workItems = viewModel.SelectedDevices
			.Where(device => _items.ContainsKey(device))
			.Select(device => (_items[device], new Settings(device.Category == DeviceCategory.AudioController ? Msi.Off : Msi.On, 0, InterruptPriority.Undefined, InterruptPolicy.MachineDefault, 0)))
			.ToList();

		if (workItems.Count == 0)
			return;

		StatusCenterItem card = StatusCenterHelper.AddCard_RestoreSettings(ReturnResult.InProgress, "scheduling settings", "device", workItems.Count);
		var applied = new Dictionary<Device, Settings>();
		var failedDevices = new List<string>();
		IsLoaded = false;
		try
		{
			foreach ((DeviceSchedulingItem item, Settings settings) in workItems)
			{
				try
				{
					SchedulingHelper.SetSettings(item.Device, settings);
				}
				catch
				{
					failedDevices.Add(item.Device.FriendlyName);
					continue;
				}

				applied[item.Device] = settings;
			}
		}
		finally
		{
			IsLoaded = true;
		}

		foreach ((Device device, Settings settings) in applied)
		{
			if (!await Task.Run(() => DevicesHelper.Restart(device)))
				failedDevices.Add(device.FriendlyName);
			else
			{
				RefreshDeviceState(device);
				RefreshInterruptRequests(device);
			}

			_items[device].MarkApplied(settings);
		}

		StatusCenterHelper.RemoveItem(card);
		if (failedDevices.Count == 0)
			StatusCenterHelper.AddCard_RestoreSettings(ReturnResult.Success, "scheduling settings", "device", workItems.Count, applied.Count);
		else
			StatusCenterHelper.AddCard_RestoreSettings(ReturnResult.Failed, "scheduling settings", "device", workItems.Count);
		RefreshAfterEdit();
	}

	[RelayCommand]
	private void SetFilterMode(string mode)
	{
		if (Enum.TryParse(mode, out FilterMode filterMode))
			FilterMode = filterMode;
	}

	public async Task LoadSchedulingDevicesAsync()
	{
		PageState = PageMode.Loading;

		TreeNodes.Clear();
		ChangesNodes.Clear();
		Devices.Clear();
		_items.Clear();
		_undoStates.Clear();
		_redoStates.Clear();

		var groups = new (DeviceCategory Category, string Name)[]
		{
			(DeviceCategory.AudioController, "Audio Controllers"),
			(DeviceCategory.Gpu, "Graphics Cards"),
			(DeviceCategory.Xhci, "XHCI Controllers"),
			(DeviceCategory.NetworkAdapter, "Network Interface Controllers")
		};

		List<(DeviceCategory Category, string Name, List<(Device Device, DeviceSchedulingItem Item)> Entries)> loaded = await Task.Run(() =>
		{
			var result = new List<(DeviceCategory, string, List<(Device, DeviceSchedulingItem)>)>();
			foreach ((DeviceCategory category, string name) in groups)
			{
				var entries = new List<(Device Device, DeviceSchedulingItem Item)>();
				foreach (Device device in DevicesHelper.GetDevices(category))
				{
					if (!device.HasDriver)
						continue;

					DeviceScheduling scheduling = SchedulingHelper.GetScheduling(device);
					if (!scheduling.Capabilities.SupportsInterrupts)
						continue;

					var item = new DeviceSchedulingItem(device)
					{
						ProblemStatus = device.State == DeviceState.Error ? DevicesHelper.GetDeviceProblemStatus(device.InstanceId) : null
					};
					item.ApplyState(scheduling);
					item.InterruptRequests = SchedulingHelper.GetInterruptRequests(device);
					entries.Add((device, item));
				}

				entries = [.. entries.OrderBy(entry => entry.Device.FriendlyName, StringComparer.CurrentCultureIgnoreCase)];
				result.Add((category, name, entries));
			}

			return result;
		});

		int order = 0;
		foreach ((DeviceCategory category, string name, List<(Device Device, DeviceSchedulingItem Item)> entries) in loaded)
		{
			if (entries.Count == 0)
				continue;

			var groupNode = new Node(NodeKind.Category, name, groupCategory: category) { Order = order++ };
			foreach ((Device device, DeviceSchedulingItem item) in entries)
			{
				Devices.Add(device);
				_items.Add(device, item);
				groupNode.Children.InsertOrdered(new Node(NodeKind.Device, device.FriendlyName, item) { Order = order++ });
			}

			TreeNodes.InsertOrdered(groupNode);
		}

		PageState = PageMode.Loaded;
		IsLoaded = true;
		RefreshAfterEdit();
	}

	public void BeginEdit(Node? node, string mappingName)
	{
		if (node?.Item is not { } item || node.NodeKind != NodeKind.Device)
			return;

		switch (mappingName)
		{
			case nameof(Node.DisplayMsi):
				item.EditMsiOption = item.MsiOptions.FirstOrDefault(option => option.Value == (uint)item.MsiMode);
				break;
			case nameof(Node.DisplayMsiLimit):
				item.EditMsiLimit = item.MsiLimit;
				break;
			case nameof(Node.DisplayInterruptPriority):
				item.EditInterruptPriorityOption = DeviceSchedulingItem.InterruptPriorityOptions.FirstOrDefault(option => option.Value == (uint)item.InterruptPriority);
				break;
			case nameof(Node.DisplayInterruptPolicy):
				item.EditInterruptPolicyOption = DeviceSchedulingItem.InterruptPolicyOptions.FirstOrDefault(option => option.Value == (uint)item.InterruptPolicy);
				break;
		}
	}

	public bool CommitEdit(Node? node, string mappingName)
	{
		if (node?.Item is not { } item || node.NodeKind != NodeKind.Device)
			return false;

		switch (mappingName)
		{
			case nameof(Node.DisplayMsi):
				if ((Msi)(item.EditMsiOption?.Value ?? (uint)item.MsiMode) == item.MsiMode)
					return false;
				break;
			case nameof(Node.DisplayMsiLimit):
				uint limit = (uint)Math.Clamp(item.EditMsiLimit, 0, item.EffectiveMaxMsiLimit);
				if (limit == item.MsiLimit)
					return false;
				break;
			case nameof(Node.DisplayInterruptPriority):
				if ((InterruptPriority)(item.EditInterruptPriorityOption?.Value ?? (uint)item.InterruptPriority) == item.InterruptPriority)
					return false;
				break;
			case nameof(Node.DisplayInterruptPolicy):
				if ((InterruptPolicy)(item.EditInterruptPolicyOption?.Value ?? (uint)item.InterruptPolicy) == item.InterruptPolicy)
					return false;
				break;
			default:
				return false;
		}

		Settings previous = item.CaptureSnapshot();
		switch (mappingName)
		{
			case nameof(Node.DisplayMsi):
				item.MsiMode = (Msi)(item.EditMsiOption?.Value ?? (uint)item.MsiMode);
				break;
			case nameof(Node.DisplayMsiLimit):
				item.MsiLimit = (uint)Math.Clamp(item.EditMsiLimit, 0, item.EffectiveMaxMsiLimit);
				break;
			case nameof(Node.DisplayInterruptPriority):
				item.InterruptPriority = (InterruptPriority)(item.EditInterruptPriorityOption?.Value ?? (uint)item.InterruptPriority);
				break;
			case nameof(Node.DisplayInterruptPolicy):
				item.InterruptPolicy = (InterruptPolicy)(item.EditInterruptPolicyOption?.Value ?? (uint)item.InterruptPolicy);
				break;
		}

		PushUndoState(item, previous);
		return true;
	}

	public async Task EditProcessorsAsync(Node node)
	{
		if (node?.Item is not { } item || node.Device is not { } device)
			return;

		CpuTopology topology = CpuHelper.GetTopology();
		var viewModel = new ProcessorsDialogViewModel(item.AssignmentSetOverride, topology, device, _items.Values);
		if (await dialogService.ShowDialogAsync(viewModel) != DialogResult.Primary || viewModel.AssignmentSetOverride == item.AssignmentSetOverride)
			return;

		Settings previous = item.CaptureSnapshot();
		item.AssignmentSetOverride = viewModel.AssignmentSetOverride;
		PushUndoState(item, previous);
		RefreshAfterEdit();
	}

	public static (string Text, string Value)[] GetContextFlyoutItems(Node node, string columnMappingName)
	{
		if (node.NodeKind == NodeKind.Category)
			return [];

		if (node.NodeKind == NodeKind.Change)
		{
			string changeValue = columnMappingName switch
			{
				nameof(Node.DisplayName) => node.DisplayName,
				nameof(Node.ChangeSetting) => node.ChangeSetting ?? string.Empty,
				nameof(Node.ChangeOriginal) => node.ChangeOriginal ?? string.Empty,
				nameof(Node.ChangeNew) => node.ChangeNew ?? string.Empty,
				_ => string.Empty
			};

			return string.IsNullOrEmpty(changeValue) ? [] : [("Copy Value", changeValue)];
		}

		if (columnMappingName == nameof(Node.DisplayName))
		{
			return
			[
				("Copy Friendly Name", node.BaseDisplayName),
				("Copy Location", node.Description),
				("Copy Instance ID", node.Device?.InstanceId ?? string.Empty),
				("Copy Vendor ID", node.Device?.VendorId ?? string.Empty),
				("Copy Device ID", node.Device?.DeviceId ?? string.Empty),
				("Copy Driver Version", node.Device?.DriverVersion ?? string.Empty)
			];
		}

		if (node.Item is not { } item)
			return [];

		return columnMappingName switch
		{
			nameof(Node.DisplayMsi) => [("Copy MSI Mode", node.DisplayMsi)],
			nameof(Node.DisplayMsiLimit) =>
			[
				("Copy MSI Limit", node.DisplayMsiLimit),
				("Copy Max MSI Limit", item.EffectiveMaxMsiLimit.ToString("F0"))
			],
			nameof(Node.DisplayInterruptPriority) => [("Copy Interrupt Priority", node.DisplayInterruptPriority)],
			nameof(Node.DisplayInterruptPolicy) => [("Copy Interrupt Policy", node.DisplayInterruptPolicy)],
			nameof(Node.DisplayInterruptRequests) => [("Copy Interrupt Requests", node.DisplayInterruptRequests)],
			nameof(Node.DisplayProcessors) => [("Copy Processors", node.DisplayProcessors)],
			_ => []
		};
	}

	public IReadOnlyList<(string Text, string Glyph, Action Action)> GetContextActions(Node node, string columnMappingName)
	{
		if (node.NodeKind != NodeKind.Device || columnMappingName != nameof(Node.DisplayName) || node.Device is not { } device)
			return [];

		var actions = new List<(string Text, string Glyph, Action Action)>();

		if (device.RegistryPath.Length > 0)
		{
			actions.Add(("Open Registry Path", "\uE8A7", () =>
			{
				Registry.SetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Applets\Regedit", "LastKey", $"Computer\\{device.RegistryPath}");
				Process.Start("regedit.exe");
			}));
		}

		actions.Add(("Restart Device", "\uE777", () => _ = RestartDeviceAsync(device)));

		return actions;
	}

	public void RefreshAfterEdit()
	{
		ModifiedCount = _items.Values.Sum(item => item.ModifiedFieldCount);
		UndoCommand.NotifyCanExecuteChanged();
		RedoCommand.NotifyCanExecuteChanged();
		OptimizeCommand.NotifyCanExecuteChanged();
		RestoreCommand.NotifyCanExecuteChanged();
		SaveChangesCommand.NotifyCanExecuteChanged();
		UpdateWarnings();
		SyncChanges();
		UpdateNodeCounts();
		RefreshFilterOnlyAction?.Invoke();
	}

	public void UpdateNodeCounts()
	{
		foreach (Node group in TreeNodes)
			group.DisplayName = $"{group.BaseDisplayName} ({group.Children.Count(MatchesFilter)})";
	}

	public void RefreshFilter() => RefreshFilterAction?.Invoke();

	public bool MatchesFilter(object item)
	{
		if (item is not Node node)
			return true;
		if (node.NodeKind == NodeKind.Change)
			return true;
		if (node.NodeKind == NodeKind.Category)
			return node.Children.Any(MatchesFilter);

		string query = SearchText.Trim();
		return query.Length == 0
			|| (FilterDevice && TextMatches(node.BaseDisplayName, query))
			|| (FilterLocation && TextMatches(node.Description, query))
			|| (FilterInstanceId && TextMatches(node.Device?.InstanceId ?? string.Empty, query))
			|| (FilterVendorId && TextMatches(node.Device?.VendorId ?? string.Empty, query))
			|| (FilterDeviceId && TextMatches(node.Device?.DeviceId ?? string.Empty, query))
			|| (FilterDriverVersion && TextMatches(node.Device?.DriverVersion ?? string.Empty, query))
			|| (FilterMsi && TextMatches(node.DisplayMsi, query))
			|| (FilterMsiLimit && (TextMatches(node.DisplayMsiLimit, query) || TextMatches(node.EffectiveMaxMsiLimit.ToString("F0"), query)))
			|| (FilterInterruptPriority && TextMatches(node.DisplayInterruptPriority, query))
			|| (FilterInterruptPolicy && TextMatches(node.DisplayInterruptPolicy, query))
			|| (FilterAssignmentSetOverride && TextMatches(node.DisplayProcessors, query));
	}

	partial void OnSearchTextChanged(string value) => RefreshFilter();

	partial void OnFilterDeviceChanged(bool value) => RefreshFilter();

	partial void OnFilterLocationChanged(bool value) => RefreshFilter();

	partial void OnFilterInstanceIdChanged(bool value) => RefreshFilter();

	partial void OnFilterVendorIdChanged(bool value) => RefreshFilter();

	partial void OnFilterDeviceIdChanged(bool value) => RefreshFilter();

	partial void OnFilterDriverVersionChanged(bool value) => RefreshFilter();

	partial void OnFilterMsiChanged(bool value) => RefreshFilter();

	partial void OnFilterMsiLimitChanged(bool value) => RefreshFilter();

	partial void OnFilterInterruptPriorityChanged(bool value) => RefreshFilter();

	partial void OnFilterInterruptPolicyChanged(bool value) => RefreshFilter();

	partial void OnFilterAssignmentSetOverrideChanged(bool value) => RefreshFilter();

	partial void OnFilterModeChanged(FilterMode value) => RefreshFilter();

	private async Task RestartDeviceAsync(Device device)
	{
		StatusCenterItem card = StatusCenterHelper.AddCard_DeviceRestart(ReturnResult.InProgress, device);
		bool restarted = await Task.Run(() => DevicesHelper.Restart(device));
		StatusCenterHelper.RemoveItem(card);
		StatusCenterHelper.AddCard_DeviceRestart(restarted ? ReturnResult.Success : ReturnResult.Failed, device);
		RefreshDeviceState(device);
		if (restarted)
			RefreshInterruptRequests(device);
		RefreshAfterEdit();
	}

	private void RefreshDeviceState(Device device)
	{
		device.State = DevicesHelper.GetState(device.InstanceId);
		if (_items.TryGetValue(device, out DeviceSchedulingItem? item))
			item.ProblemStatus = device.State == DeviceState.Error ? DevicesHelper.GetDeviceProblemStatus(device.InstanceId) : null;
	}

	private void RefreshInterruptRequests(Device device)
	{
		if (_items.TryGetValue(device, out DeviceSchedulingItem? item))
			item.InterruptRequests = SchedulingHelper.GetInterruptRequests(device);
	}

	private void UpdateWarnings()
	{
		CpuTopology topology = CpuHelper.GetTopology();
		List<CpuCore> cores = [.. topology.PCores.Concat(topology.ECores)];

		ulong cppcMask = 0;
		List<(CpuCore Core, ulong Mask)> coreMasks = [];
		foreach (CpuCore core in cores)
		{
			ulong mask = 0;
			foreach (CpuThread thread in core.Threads)
			{
				mask |= 1UL << thread.LogicalProcessorIndex;
				if (thread.CppcRating?.Rank == 1)
					cppcMask |= 1UL << thread.LogicalProcessorIndex;
			}
			coreMasks.Add((core, mask));
		}

		Dictionary<int, HashSet<DeviceCategory>> lpCategories = [];
		foreach (DeviceSchedulingItem item in _items.Values)
		{
			if (item.InterruptPolicy != InterruptPolicy.SpecifiedProcessors || item.AssignmentSetOverride == 0)
				continue;

			ulong bits = item.AssignmentSetOverride;
			while (bits != 0)
			{
				int i = System.Numerics.BitOperations.TrailingZeroCount(bits);
				bits &= bits - 1;

				if (!lpCategories.TryGetValue(i, out HashSet<DeviceCategory>? categories))
					lpCategories[i] = categories = [];
				categories.Add(item.Device.Category);
			}
		}

		ulong contendedMask = 0;
		foreach ((int lp, HashSet<DeviceCategory> categories) in lpCategories)
		{
			if (categories.Count > 1)
				contendedMask |= 1UL << lp;
		}

		foreach (DeviceSchedulingItem item in _items.Values)
		{
			ulong mask = item.AssignmentSetOverride;
			if (item.InterruptPolicy != InterruptPolicy.SpecifiedProcessors || mask == 0)
			{
				item.ProcessorWarning = null;
				continue;
			}

			List<string> warnings = [];

			if (topology.PCores.Count > 4 && (mask & coreMasks.FirstOrDefault(c => (c.Mask & 1UL) != 0).Mask) != 0)
				warnings.Add("Avoid assigning Core 0!");
			if ((mask & cppcMask) != 0)
				warnings.Add("Avoid assigning devices to #1 CPPC cores!");
			if (coreMasks.Any(c => c.Core.Threads.Count > 1 && (mask & c.Mask) == c.Mask))
				warnings.Add("Avoid assigning both threads of the same core!");
			if ((mask & contendedMask) != 0)
				warnings.Add("Avoid assigning multiple devices to the same core!");

			item.ProcessorWarning = warnings.Count > 0 ? string.Join("\n\n", warnings) : null;
		}
	}

	private bool HasPendingDefaults(Device device)
	{
		if (!_items.TryGetValue(device, out DeviceSchedulingItem? item))
			return false;

		return item.Original is { } original
			&& (original.MsiMode != (item.Device.Category == DeviceCategory.AudioController ? Msi.Off : Msi.On)
				|| original.InterruptPolicy != InterruptPolicy.MachineDefault
				|| original.InterruptPriority != InterruptPriority.Undefined
				|| original.AssignmentSetOverride != 0);
	}

	private bool HasPendingOptimization(Device device)
		=> _items.TryGetValue(device, out DeviceSchedulingItem? item) && item.HasPendingOptimization;

	private bool TextMatches(string text, string query) => FilterMode == FilterMode.ExactMatch
		? text.Equals(query, StringComparison.OrdinalIgnoreCase)
		: text.Contains(query, StringComparison.OrdinalIgnoreCase);

	private void MoveState(Stack<(Device Device, Settings Settings)> from, Stack<(Device Device, Settings Settings)> to)
	{
		if (from.Count == 0)
			return;

		(Device device, Settings settings) = from.Pop();
		if (_items.TryGetValue(device, out DeviceSchedulingItem? item))
		{
			to.Push((device, item.CaptureSnapshot()));
			item.RestoreSnapshot(settings);
		}

		RefreshAfterEdit();
	}

	private void SyncChanges()
	{
		ChangesNodes.Clear();
		int order = 0;
		foreach (Node group in TreeNodes)
		{
			foreach (Node device in group.Children)
			{
				if (device.Item is not { IsModified: true } item)
					continue;

				foreach ((string? setting, string? original, string? newValue) in item.GetChanges())
				{
					var changeNode = Node.ForChange(device.BaseDisplayName, setting, original, newValue);
					changeNode.Order = order++;
					ChangesNodes.Add(changeNode);
				}
			}
		}
	}

	private void PushUndoState(DeviceSchedulingItem item, Settings previous)
	{
		if (item.CaptureSnapshot() == previous)
			return;

		_undoStates.Push((item.Device, previous));
		_redoStates.Clear();
	}
}

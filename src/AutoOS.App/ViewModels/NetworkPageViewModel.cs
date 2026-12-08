using System.Globalization;
using System.Windows.Input;
using AutoOS.App.Data.Commands;
using AutoOS.App.Data.Enums;
using AutoOS.App.Data.Enums.Network;
using AutoOS.App.Data.Models.Network;
using AutoOS.App.Extensions;
using AutoOS.App.Helpers.Network;
using AutoOS.App.Helpers.StatusCenter;
using AutoOS.App.Services;
using AutoOS.App.ViewModels.Dialogs.Network;
using AutoOS.Core.Data.Enums.Network;
using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.Network;
using AutoOS.Core.Helpers.Devices;
using Microsoft.Win32;
using Microsoft.UI.Xaml;
using NetworkHelper = AutoOS.Core.Helpers.Network.NetworkHelper;

namespace AutoOS.App.ViewModels;

public sealed partial class NetworkPageViewModel(IDialogService dialogService) : ObservableObject
{
	private readonly Stack<(Setting Setting, string Value)> _undoStates = [];
	private readonly Stack<(Setting Setting, string Value)> _redoStates = [];
	private readonly Dictionary<Setting, SettingState> _settingStates = [];
	private readonly Dictionary<Setting, Node> _changeNodes = [];
	private readonly Dictionary<AdapterItem, Node> _changeAdapters = [];
	private readonly Dictionary<Setting, Node> _compareNodes = [];
	private readonly Dictionary<AdapterItem, Node> _compareAdapters = [];
	public Action? RefreshFilterAction { get; set; }

	public Action? RefreshFilterOnlyAction { get; set; }

	public ObservableCollection<AdapterItem> Adapters { get; } = [];

	public ObservableCollection<Node> TreeNodes { get; } = [];

	public ObservableCollection<Node> ChangesNodes { get; } = [];

	public ObservableCollection<Node> CompareNodes { get; } = [];

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(UndoCommand))]
	[NotifyCanExecuteChangedFor(nameof(RedoCommand))]
	[NotifyCanExecuteChangedFor(nameof(OptimizeCommand))]
	[NotifyCanExecuteChangedFor(nameof(SaveChangesCommand))]
	[NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
	[NotifyCanExecuteChangedFor(nameof(ToggleCompareToDefaultsCommand))]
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
	[NotifyPropertyChangedFor(nameof(CompareToDefaultsVisibility))]
	public partial bool CompareToDefaults { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CompareToDefaultsLabel))]
	public partial int CompareToDefaultsCount { get; set; }

	public string CompareToDefaultsLabel => $"Compare to Defaults ({CompareToDefaultsCount})";

	public bool CanToggleCompareToDefaults => IsLoaded;

	public Visibility CompareToDefaultsVisibility => CompareToDefaults ? Visibility.Visible : Visibility.Collapsed;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(NormalVisibility))]
	[NotifyPropertyChangedFor(nameof(ViewChangesVisibility))]
	public partial bool ViewChangesActive { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ViewChangesLabel))]
	[NotifyCanExecuteChangedFor(nameof(SaveChangesCommand))]
	public partial int ModifiedCount { get; set; }

	public string ViewChangesLabel => $"View Changes ({ModifiedCount})";

	public Visibility NormalVisibility => ViewChangesActive || CompareToDefaults ? Visibility.Collapsed : Visibility.Visible;

	public Visibility ViewChangesVisibility => ViewChangesActive ? Visibility.Visible : Visibility.Collapsed;

	[ObservableProperty]
	public partial string SearchText { get; set; } = string.Empty;

	[ObservableProperty]
	public partial bool FilterAdapter { get; set; } = true;

	[ObservableProperty]
	public partial bool FilterDriverType { get; set; }

	[ObservableProperty]
	public partial bool FilterDriverVersion { get; set; }

	[ObservableProperty]
	public partial bool FilterSetting { get; set; } = true;

	[ObservableProperty]
	public partial bool FilterKey { get; set; } = true;

	[ObservableProperty]
	public partial bool FilterCurrent { get; set; }

	[ObservableProperty]
	public partial bool FilterRecommended { get; set; }

	[ObservableProperty]
	public partial bool FilterDefault { get; set; }

	[ObservableProperty]
	public partial FilterMode FilterMode { get; set; } = FilterMode.Contains;

	public bool CanUndo => IsLoaded && _undoStates.Count > 0;

	public bool CanRedo => IsLoaded && _redoStates.Count > 0;

	public bool CanSave => IsLoaded && ModifiedCount > 0 && _settingStates.Values.Where(state => state.IsModified).All(state => !state.HasErrors);

	public bool CanRestore => IsLoaded && _settingStates.Count > 0 && Adapters.Any(HasPendingDefaults);

	public bool CanOptimize => IsLoaded && Adapters.Any(HasPendingRecommendations);

	public ICommand CopyTextCommand { get; } = new CopyTextCommand();

	[RelayCommand(CanExecute = nameof(CanToggleCompareToDefaults))]
	private void ToggleCompareToDefaults() => RefreshFilter();

	[RelayCommand(CanExecute = nameof(CanUndo))]
	private void Undo() => MoveState(_undoStates, _redoStates);

	[RelayCommand(CanExecute = nameof(CanRedo))]
	private void Redo() => MoveState(_redoStates, _undoStates);

	[RelayCommand(CanExecute = nameof(CanOptimize))]
	private async Task OptimizeAsync()
	{
		var viewModel = new OptimizeDialogViewModel(Adapters, HasPendingRecommendations);
		if (await dialogService.ShowDialogAsync(viewModel) != DialogResult.Primary)
			return;

		var workItems = new List<(AdapterItem Item, List<(Setting Setting, string Value)> Changes)>();
		foreach (AdapterItem item in viewModel.SelectedAdapters)
		{
			var changes = new List<(Setting, string)>();
			foreach (Setting setting in item.Adapter.Settings)
			{
				if (!_settingStates[setting].HasPendingRecommendation)
					continue;

				changes.Add((setting, setting.Recommended));
			}

			if (changes.Count > 0)
				workItems.Add((item, changes));
		}

		if (workItems.Count == 0)
			return;

		StatusCenterItem card = StatusCenterHelper.AddCard_OptimizeSettings(ReturnResult.InProgress, "network settings", "adapter", workItems.Count);
		var applied = new List<AdapterItem>();
		var failedAdapters = new List<string>();
		IsLoaded = false;
		try
		{
			foreach ((AdapterItem item, List<(Setting Setting, string Value)> changes) in workItems)
			{
				try
				{
					NetworkHelper.SetSettings(item.Device, changes.Select(change => (change.Setting.Key, change.Value)));
				}
				catch
				{
					failedAdapters.Add(item.Device.FriendlyName);
					continue;
				}

				applied.Add(item);
				foreach ((Setting setting, string value) in changes)
				{
					setting.Value = value;
					_settingStates[setting].Value = value;
					_settingStates[setting].OriginalValue = value;
				}
			}
		}
		finally
		{
			IsLoaded = true;
		}

		foreach (AdapterItem item in applied)
		{
			if (!await Task.Run(() => DevicesHelper.Restart(item.Device)))
				failedAdapters.Add(item.Device.FriendlyName);
			else
				RefreshDeviceState(item);
		}

		StatusCenterHelper.RemoveItem(card);
		if (failedAdapters.Count == 0)
			StatusCenterHelper.AddCard_OptimizeSettings(ReturnResult.Success, "network settings", "adapter", workItems.Count, applied.Count);
		else
			StatusCenterHelper.AddCard_OptimizeSettings(ReturnResult.Failed, "network settings", "adapter", workItems.Count);
		RefreshAfterEdit();
	}

	[RelayCommand(CanExecute = nameof(CanSave))]
	private async Task SaveChangesAsync()
	{
		var workItems = new List<(AdapterItem Item, List<(Setting Setting, string Value)> Changes)>();
		int totalChanges = 0;
		foreach (AdapterItem item in Adapters)
		{
			var changes = new List<(Setting, string)>();
			foreach (Setting setting in item.Adapter.Settings.Where(setting => _settingStates[setting].IsModified))
				changes.Add((setting, _settingStates[setting].Value));

			if (changes.Count == 0)
				continue;

			workItems.Add((item, changes));
			totalChanges += changes.Count;
		}

		if (workItems.Count == 0)
			return;

		string changesText = totalChanges == 1 ? "1 change" : $"{totalChanges} changes";
		StatusCenterItem card = StatusCenterHelper.AddCard_SaveChanges(ReturnResult.InProgress, changesText);
		var applied = new List<AdapterItem>();
		int succeededChanges = 0;
		IsLoaded = false;
		try
		{
			foreach ((AdapterItem item, List<(Setting Setting, string Value)> changes) in workItems)
			{
				bool saved;
				try
				{
					NetworkHelper.SetSettings(item.Device, changes.Select(change => (change.Setting.Key, change.Value)));
					saved = true;
				}
				catch
				{
					saved = false;
				}

				if (saved)
				{
					applied.Add(item);
					succeededChanges += changes.Count;
					foreach ((Setting setting, string value) in changes)
					{
						setting.Value = value;
						_settingStates[setting].OriginalValue = value;
					}
				}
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

		foreach (AdapterItem item in applied)
		{
			StatusCenterItem restartCard = StatusCenterHelper.AddCard_DeviceRestart(ReturnResult.InProgress, item.Device);
			bool restarted = await Task.Run(() => DevicesHelper.Restart(item.Device));
			StatusCenterHelper.RemoveItem(restartCard);
			StatusCenterHelper.AddCard_DeviceRestart(restarted ? ReturnResult.Success : ReturnResult.Failed, item.Device);
			if (restarted)
				RefreshDeviceState(item);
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
		var viewModel = new RestoreDialogViewModel(Adapters, HasPendingDefaults);
		if (await dialogService.ShowDialogAsync(viewModel) != DialogResult.Primary)
			return;

		if (viewModel.SelectedAdapters.Count == 0)
		{
			RefreshAfterEdit();
			return;
		}

		var workItems = new List<(AdapterItem Item, List<(Setting Setting, string Value)> Changes)>();
		foreach (AdapterItem item in viewModel.SelectedAdapters)
		{
			var changes = new List<(Setting, string)>();
			foreach (Setting setting in item.Adapter.Settings)
			{
				if (_settingStates[setting].IsDefault)
					continue;

				changes.Add((setting, setting.Default));
			}

			if (changes.Count > 0)
				workItems.Add((item, changes));
		}

		if (workItems.Count == 0)
			return;

		StatusCenterItem card = StatusCenterHelper.AddCard_RestoreSettings(ReturnResult.InProgress, "network settings", "adapter", workItems.Count);
		var applied = new List<AdapterItem>();
		var failedAdapters = new List<string>();
		IsLoaded = false;
		try
		{
			foreach ((AdapterItem item, List<(Setting Setting, string Value)> changes) in workItems)
			{
				try
				{
					NetworkHelper.SetSettings(item.Device, changes.Select(change => (change.Setting.Key, change.Value)));
				}
				catch
				{
					failedAdapters.Add(item.Device.FriendlyName);
					continue;
				}

				applied.Add(item);
				foreach ((Setting setting, string value) in changes)
				{
					setting.Value = value;
					_settingStates[setting].Value = value;
					_settingStates[setting].OriginalValue = value;
				}
			}
		}
		finally
		{
			IsLoaded = true;
		}

		foreach (AdapterItem item in applied)
		{
			if (!await Task.Run(() => DevicesHelper.Restart(item.Device)))
				failedAdapters.Add(item.Device.FriendlyName);
			else
				RefreshDeviceState(item);
		}

		StatusCenterHelper.RemoveItem(card);
		if (failedAdapters.Count == 0)
			StatusCenterHelper.AddCard_RestoreSettings(ReturnResult.Success, "network settings", "adapter", workItems.Count, applied.Count);
		else
			StatusCenterHelper.AddCard_RestoreSettings(ReturnResult.Failed, "network settings", "adapter", workItems.Count);
		RefreshAfterEdit();
	}

	private static void RefreshDeviceState(AdapterItem item)
	{
		item.Device.State = DevicesHelper.GetState(item.Device.InstanceId);
		item.ProblemStatus = item.Device.State == DeviceState.Error ? DevicesHelper.GetDeviceProblemStatus(item.Device.InstanceId) : null;
	}

	[RelayCommand]
	private void SetFilterMode(string mode)
	{
		if (Enum.TryParse(mode, out FilterMode filterMode))
			FilterMode = filterMode;
	}

	public async Task LoadAdaptersAsync()
	{
		PageState = PageMode.Loading;

		TreeNodes.Clear();
		ChangesNodes.Clear();
		CompareNodes.Clear();
		Adapters.Clear();
		_changeAdapters.Clear();
		_changeNodes.Clear();
		_compareNodes.Clear();
		_compareAdapters.Clear();
		_settingStates.Clear();
		_undoStates.Clear();
		_redoStates.Clear();

		List<AdapterItem> adapters = await Task.Run(() =>
		{
			var result = new List<AdapterItem>();
			foreach (Device device in DevicesHelper.GetDevices(DeviceCategory.NetworkAdapter))
			{
				Adapter adapter = NetworkHelper.GetAdapter(device);
				if (adapter.Type is AdapterType.WiFi or AdapterType.Ethernet)
				{
					result.Add(new AdapterItem(device, adapter)
					{
						ProblemStatus = device.State == DeviceState.Error ? DevicesHelper.GetDeviceProblemStatus(device.InstanceId) : null
					});
				}
			}

			return result;
		});

		int order = 0;
		foreach (AdapterItem item in adapters)
		{
			Adapters.Add(item);
			var adapterNode = new Node(NodeKind.Adapter, item) { Order = order++ };
			var changesAdapter = new Node(NodeKind.Adapter, item) { Order = adapterNode.Order };
			_changeAdapters.Add(item, changesAdapter);
			_compareAdapters.Add(item, new Node(NodeKind.Adapter, item) { Order = adapterNode.Order });
			foreach (Setting setting in item.Adapter.Settings.OrderBy(setting => setting.Name, NetworkSettingHelper.Instance))
			{
				setting.Options.Sort((left, right) => NetworkSettingHelper.Instance.Compare(left.Name, right.Name));
				var state = new SettingState(setting);
				_settingStates.Add(setting, state);
				adapterNode.Children.Add(new Node(NodeKind.Setting, item, state) { Order = order++ });
				_changeNodes.Add(setting, new Node(NodeKind.Setting, item, state) { Order = order - 1 });
				_compareNodes.Add(setting, new Node(NodeKind.Setting, item, state) { Order = order - 1 });
			}
			TreeNodes.Add(adapterNode);
		}

		PageState = PageMode.Loaded;
		IsLoaded = true;
		RefreshAfterEdit();
	}

	public void BeginEdit(Node? node, string mappingName)
	{
		if (node?.State is not { } state || mappingName != nameof(Node.DisplayCurrent))
			return;

		state.EditValue = state.Value;
		state.EditOption = state.Setting.Options.FirstOrDefault(option => option.Value == state.Value);
	}

	public bool CommitEdit(Node? node, string mappingName)
	{
		if (node?.State is not { } state || mappingName != nameof(Node.DisplayCurrent))
			return false;

		string value = state.Setting.Type == SettingType.Enum
			? state.EditOption?.Value ?? state.Value
			: state.Setting.UpperCase ? state.EditValue.ToUpperInvariant() : state.EditValue;

		if (value == state.Value)
			return false;

		string previous = state.Value;
		state.Value = value;
		PushUndoState(state, previous);
		return true;
	}

	public static (string Text, string Value)[] GetContextFlyoutItems(Node node, string columnMappingName)
	{
		if (columnMappingName == nameof(Node.DisplayName))
		{
			if (node.NodeKind == NodeKind.Adapter)
			{
				return
				[
					("Copy Adapter", node.BaseDisplayName),
					("Copy Driver Type", node.Adapter.DriverType.ToString()),
					("Copy Driver Version", node.Device.DriverVersion)
				];
			}

			return
			[
				("Copy Setting", node.BaseDisplayName),
				("Copy Key", node.Description)
			];
		}

		if (node.Setting is not { } setting)
			return [];

		string displayValue = columnMappingName switch
		{
			nameof(Node.DisplayOriginal) => node.DisplayOriginal,
			nameof(Node.DisplayRecommended) => node.DisplayRecommended,
			nameof(Node.DisplayDefault) => node.DisplayDefault,
			_ => node.DisplayCurrent
		};

		if (setting.Options.Count > 0)
		{
			return
			[
				("Copy Value", displayValue)
			];
		}
		else
		{
			return
			[
				("Copy Value", displayValue),
				("Copy Minimum", setting.Min?.ToString(CultureInfo.InvariantCulture) ?? string.Empty),
				("Copy Maximum", setting.Max?.ToString(CultureInfo.InvariantCulture) ?? string.Empty),
				("Copy Increment", setting.Step?.ToString(CultureInfo.InvariantCulture) ?? string.Empty)
			];
		}
	}

	public IReadOnlyList<(string Text, string Glyph, Action Action)> GetContextActions(Node node, string columnMappingName)
	{
		if (node.NodeKind != NodeKind.Adapter || columnMappingName != nameof(Node.DisplayName) || node.Device is not { } device)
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
		ModifiedCount = _settingStates.Values.Count(state => state.IsModified);
		UndoCommand.NotifyCanExecuteChanged();
		RedoCommand.NotifyCanExecuteChanged();
		OptimizeCommand.NotifyCanExecuteChanged();
		RestoreCommand.NotifyCanExecuteChanged();
		SaveChangesCommand.NotifyCanExecuteChanged();
		CompareToDefaultsCount = _compareNodes.Values.Count(node => !node.IsDefault);
		SyncTree(ChangesNodes, _changeAdapters, _changeNodes, static node => node.IsModified);
		SyncTree(CompareNodes, _compareAdapters, _compareNodes, static node => !node.IsDefault);

		UpdateNodeCounts();
		RefreshFilterOnlyAction?.Invoke();
	}

	public void UpdateNodeCounts()
	{
		foreach (Node adapter in TreeNodes.Concat(CompareNodes).Concat(ChangesNodes))
			adapter.DisplayName = $"{adapter.BaseDisplayName} ({adapter.Children.Count(MatchesFilter)})";
	}

	public void RefreshFilter() => RefreshFilterAction?.Invoke();

	public bool MatchesFilter(object item)
	{
		if (item is not Node node)
			return true;
		if (node.NodeKind == NodeKind.Adapter)
			return node.Children.Any(MatchesFilter);

		if (CompareToDefaults && node.IsDefault)
			return false;

		string query = SearchText.Trim();
		return query.Length == 0
			|| (FilterAdapter && TextMatches(node.Device.FriendlyName, query))
			|| (FilterDriverType && TextMatches(node.Adapter.DriverType.ToString(), query))
			|| (FilterDriverVersion && TextMatches(node.Device.DriverVersion, query))
			|| (FilterSetting && TextMatches(node.BaseDisplayName, query))
			|| (FilterKey && TextMatches(node.Description, query))
			|| (FilterCurrent && (TextMatches(node.DisplayCurrent, query) || (ViewChangesActive && TextMatches(node.DisplayOriginal, query))))
			|| (FilterRecommended && TextMatches(node.DisplayRecommended, query))
			|| (FilterDefault && TextMatches(node.DisplayDefault, query));
	}

	partial void OnSearchTextChanged(string value) => RefreshFilter();

	partial void OnFilterAdapterChanged(bool value) => RefreshFilter();

	partial void OnFilterDriverTypeChanged(bool value) => RefreshFilter();

	partial void OnFilterDriverVersionChanged(bool value) => RefreshFilter();

	partial void OnFilterSettingChanged(bool value) => RefreshFilter();

	partial void OnFilterKeyChanged(bool value) => RefreshFilter();

	partial void OnFilterCurrentChanged(bool value) => RefreshFilter();

	partial void OnFilterRecommendedChanged(bool value) => RefreshFilter();

	partial void OnFilterDefaultChanged(bool value) => RefreshFilter();

	partial void OnFilterModeChanged(FilterMode value) => RefreshFilter();

	partial void OnCompareToDefaultsChanged(bool value)
	{
		if (value)
			ViewChangesActive = false;
		RefreshFilter();
	}

	partial void OnViewChangesActiveChanged(bool value)
	{
		if (value)
			CompareToDefaults = false;
		RefreshFilter();
	}

	private bool HasPendingRecommendations(AdapterItem item) => item.Adapter.Settings.Any(setting => _settingStates[setting].HasPendingRecommendation);

	private bool HasPendingDefaults(AdapterItem item) => item.Adapter.Settings.Any(setting => !_settingStates[setting].IsDefault);

	private bool TextMatches(string text, string query) => FilterMode == FilterMode.ExactMatch
		? text.Equals(query, StringComparison.OrdinalIgnoreCase)
		: text.Contains(query, StringComparison.OrdinalIgnoreCase);

	private void MoveState(Stack<(Setting Setting, string Value)> from, Stack<(Setting Setting, string Value)> to)
	{
		if (from.Count == 0)
			return;

		(Setting setting, string value) = from.Pop();
		if (_settingStates.TryGetValue(setting, out SettingState? state))
		{
			to.Push((setting, state.Value));
			state.Value = value;
		}

		RefreshAfterEdit();
	}

	private void SyncTree(ObservableCollection<Node> collection, Dictionary<AdapterItem, Node> adapters, Dictionary<Setting, Node> nodes, Func<Node, bool> include)
	{
		foreach ((AdapterItem item, Node parent) in adapters)
		{
			foreach (Setting setting in item.Adapter.Settings)
			{
				Node node = nodes[setting];
				bool included = include(node);
				bool present = parent.Children.Contains(node);
				if (included && !present)
					parent.Children.InsertOrdered(node);
				else if (!included && present)
					parent.Children.Remove(node);
			}

			if (parent.Children.Count > 0 && !collection.Contains(parent))
				collection.InsertOrdered(parent);
			else if (parent.Children.Count == 0)
				collection.Remove(parent);
		}
	}

	private void PushUndoState(SettingState state, string previous)
	{
		if (state.Value == previous)
			return;

		_undoStates.Push((state.Setting, previous));
		_redoStates.Clear();
	}

	private async Task RestartDeviceAsync(Device device)
	{
		StatusCenterItem card = StatusCenterHelper.AddCard_DeviceRestart(ReturnResult.InProgress, device);
		bool restarted = await Task.Run(() => DevicesHelper.Restart(device));
		StatusCenterHelper.RemoveItem(card);
		StatusCenterHelper.AddCard_DeviceRestart(restarted ? ReturnResult.Success : ReturnResult.Failed, device);
		if (Adapters.FirstOrDefault(adapter => adapter.Device == device) is { } item)
		{
			RefreshDeviceState(item);
			RefreshAfterEdit();
		}
	}
}

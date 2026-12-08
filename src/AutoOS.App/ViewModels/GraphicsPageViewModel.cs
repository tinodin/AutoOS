using AutoOS.App.Data.Contracts.GPU;
using AutoOS.App.Data.Enums.GPU;
using AutoOS.App.Data.Models.GPU;
using AutoOS.App.Helpers.StatusCenter;
using AutoOS.Core.Common;
using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.GPU;
using AutoOS.Core.Data.Models.Scheduling;
using AutoOS.Core.Helpers.Devices;
using AutoOS.Core.Helpers.GPU;
using AutoOS.Core.Helpers.Scheduling;
using Windows.Storage;

namespace AutoOS.App.ViewModels;

public sealed partial class GraphicsPageViewModel(IGpuService gpuService) : ObservableObject
{
	private const string ActionGlyph = "\uE945";

	private readonly ApplicationDataContainer _localSettings = ApplicationData.Current.LocalSettings;
	private bool _appliedObsEnabled;

	public ObservableCollection<GpuState> GPUs { get; } = [];

	[ObservableProperty]
	public partial bool IsObsEnabled { get; set; }

	public void LoadGpus()
	{
		RefreshGpus();
		LoadObsState();
	}

	public void RefreshGpus()
	{
		List<Device> detectedGpus = DevicesHelper.GetDevices(DeviceCategory.Gpu);
		var gpuDetails = detectedGpus.ToDictionary(device => device.InstanceId, GpuHelper.GetGpu);

		foreach (Device gpu in detectedGpus.Where(g => g.HasDriver == false))
		{
			Gpu details = gpuDetails[gpu.InstanceId];
			gpuDetails[gpu.InstanceId] = details with
			{
				Ecc = _localSettings.Values.TryGetValue($"ECC_{gpu.InstanceId}", out object? ecc) ? Convert.ToBoolean(ecc) : details.Ecc,
				GspFirmware = _localSettings.Values.TryGetValue($"GspFirmware_{gpu.InstanceId}", out object? gspfirmware) ? Convert.ToBoolean(gspfirmware) : details.GspFirmware,
				Hdcp = _localSettings.Values.TryGetValue($"HDCP_{gpu.InstanceId}", out object? hdcp) ? Convert.ToBoolean(hdcp) : details.Hdcp,
				HdmiDpAudio = _localSettings.Values.TryGetValue($"HDMIDPAudio_{gpu.InstanceId}", out object? hdmidpaudio) ? Convert.ToBoolean(hdmidpaudio) : details.HdmiDpAudio
			};
		}

		for (int i = GPUs.Count - 1; i >= 0; i--)
		{
			Device? match = detectedGpus.FirstOrDefault(g => g.InstanceId == GPUs[i].Device.InstanceId);
			if (match == null)
				GPUs.RemoveAt(i);
			else
				GPUs[i] = new GpuState(match, gpuDetails[match.InstanceId]) { Install = GPUs[i].Install, ActionContent = GPUs[i].ActionContent, DriverState = GPUs[i].DriverState };
		}

		foreach (Device gpu in detectedGpus.Where(g => GPUs.All(s => s.Device.InstanceId != g.InstanceId)))
			GPUs.Add(new GpuState(gpu, gpuDetails[gpu.InstanceId]));
	}

	public async Task<bool> OnProgressButtonCheckedAsync(GpuState state, IStatusReporter reporter)
	{
		return state.DriverState switch
		{
			DriverState.UpdateAvailable => await RunUpdateAsync(state, reporter),
			DriverState.Missing => await RunInstallAsync(state, reporter),
			_ => await CheckForUpdatesAsync(state)
		};
	}

	private async Task<bool> CheckForUpdatesAsync(GpuState state)
	{
		try
		{
			(string? newestVersion, _) = await gpuService.CheckUpdateAsync(state.Device, state.Gpu);
			await Task.Delay(500);

			if (state.HasDriver)
			{
				if (Version.TryParse(newestVersion, out Version? newestVer) && Version.TryParse(state.DriverVersion, out Version? currentVer) && newestVer > currentVer)
				{
					state.ActionContent = $"Update to {newestVersion}";
					state.DriverState = DriverState.UpdateAvailable;
				}
				else
				{
					state.ActionContent = "No updates available";
					state.DriverState = DriverState.Latest;
				}
			}
			else
			{
				state.ActionContent = $"Install {newestVersion}";
				state.DriverState = DriverState.Missing;
			}
		}
		catch
		{
			state.ActionContent = "Failed to check for updates";
			state.DriverState = DriverState.Latest;
		}

		return true;
	}

	private async Task<bool> RunUpdateAsync(GpuState state, IStatusReporter reporter)
	{
		if (gpuService.IsDriverServicesEnabled() == false)
			return false;

		IReadOnlyDictionary<string, Settings> savedDevices = await Task.Run(SaveGpuSettings);
		await gpuService.CloseObsStudioAsync();

		(string? newestVersion, string? newestDownloadUrl) = await gpuService.CheckUpdateAsync(state.Device, state.Gpu);
		await RunActionsAsync(gpuService.GetActions(state.Device, state.CurrentGpu, newestVersion ?? "", newestDownloadUrl, reporter), reporter);
		await Task.Run(() => ReapplyGpuSettings(savedDevices));
		await gpuService.ApplyMsiAfterburnerProfileAsync();
		await LaunchObsIfEnabledAsync();

		await RefreshAndRecheckAsync(state);
		return true;
	}

	private async Task<bool> RunInstallAsync(GpuState state, IStatusReporter reporter)
	{
		if (gpuService.IsDriverServicesEnabled() == false)
			return false;

		await gpuService.CloseObsStudioAsync();

		bool wasInstalled = state.HasDriver;
		(string? newestVersion, string? newestDownloadUrl) = await gpuService.CheckUpdateAsync(state.Device, state.Gpu);
		await RunActionsAsync(gpuService.GetActions(state.Device, state.CurrentGpu, newestVersion ?? "", newestDownloadUrl, reporter), reporter);

		if (wasInstalled == false)
		{
			Device? device = (await Task.Run(() => DevicesHelper.GetDevices(DeviceCategory.Gpu))).FirstOrDefault(d => d.InstanceId == state.Device.InstanceId);
			if (device != null && SchedulingHelper.GetScheduling(device).Optimized is { } optimized)
				SchedulingHelper.SetSettings(device, optimized);
		}

		await gpuService.ApplyMsiAfterburnerProfileAsync();
		await LaunchObsIfEnabledAsync();

		await RefreshAndRecheckAsync(state);
		return true;
	}

	private async Task RefreshAndRecheckAsync(GpuState state)
	{
		string instanceId = state.Device.InstanceId;
		RefreshGpus();
		GpuState? refreshed = GPUs.FirstOrDefault(s => s.Device.InstanceId == instanceId);
		if (refreshed != null)
			await CheckForUpdatesAsync(refreshed);
	}

	private async Task RunActionsAsync(List<(string Title, Func<Task> Action, Func<bool>? Condition)> actions, IStatusReporter reporter)
	{
		var filteredActions = actions.Where(a => a.Condition == null || a.Condition()).ToList();
		if (filteredActions.Count == 0)
			return;

		List<Func<Task>> currentGroup = [];
		string previousTitle = string.Empty;

		foreach ((string title, Func<Task> action, Func<bool>? _) in filteredActions)
		{
			if (string.IsNullOrEmpty(previousTitle) == false && previousTitle != title && currentGroup.Count > 0)
			{
				reporter.SetTitle(previousTitle);

				foreach (Func<Task> groupedAction in currentGroup)
					await groupedAction();

				currentGroup.Clear();
				await Task.Delay(250);
			}

			currentGroup.Add(action);
			previousTitle = title;
		}

		if (currentGroup.Count > 0)
		{
			reporter.SetTitle(previousTitle);
			foreach (Func<Task> groupedAction in currentGroup)
				await groupedAction();
			await Task.Delay(250);
		}
	}

	private static IReadOnlyDictionary<string, Settings> SaveGpuSettings()
	{
		var settingsConfig = new Dictionary<string, Settings>();
		foreach (Device device in DevicesHelper.GetDevices(DeviceCategory.Gpu))
			settingsConfig[device.InstanceId] = SchedulingHelper.GetSettings(device);
		return settingsConfig;
	}

	private static void ReapplyGpuSettings(IReadOnlyDictionary<string, Settings> savedSettings)
	{
		var changedDevices = new List<Device>();
		foreach (Device device in DevicesHelper.GetDevices(DeviceCategory.Gpu))
		{
			Settings current = SchedulingHelper.GetSettings(device);
			if (savedSettings.TryGetValue(device.InstanceId, out Settings? saved) == false
				|| (current.InterruptPolicy == saved.InterruptPolicy && current.InterruptPriority == saved.InterruptPriority && current.AssignmentSetOverride == saved.AssignmentSetOverride))
				continue;

			SchedulingHelper.SetSettings(device, current with
			{
				InterruptPolicy = saved.InterruptPolicy,
				InterruptPriority = saved.InterruptPriority,
				AssignmentSetOverride = saved.AssignmentSetOverride
			});
			changedDevices.Add(device);
		}

		foreach (Device device in changedDevices)
			DevicesHelper.Restart(device);
	}

	public async Task SetEccAsync(GpuState state, bool enable)
	{
		if (PersistDriverlessPreference(state, "ECC", enable))
			return;

		StatusCenterItem card = StatusCenterHelper.AddCard_SettingToggle(ReturnResult.InProgress, "Error Code Correction (ECC)", enable, ActionGlyph);
		try
		{
			await gpuService.SetEccAsync(state.Device, enable);
			await RestartGraphicsStackAsync();
			StatusCenterHelper.RemoveItem(card);
			StatusCenterHelper.AddCard_SettingToggle(ReturnResult.Success, "Error Code Correction (ECC)", enable, ActionGlyph);
		}
		catch
		{
			StatusCenterHelper.RemoveItem(card);
			StatusCenterHelper.AddCard_SettingToggle(ReturnResult.Failed, "Error Code Correction (ECC)", enable, ActionGlyph);
		}
	}

	public async Task SetGspFirmwareAsync(GpuState state, bool enable)
	{
		if (PersistDriverlessPreference(state, "GspFirmware", enable))
			return;

		StatusCenterItem card = StatusCenterHelper.AddCard_SettingToggle(ReturnResult.InProgress, "GPU System Processor (GSP) Firmware", enable, ActionGlyph);
		try
		{
			gpuService.SetGspFirmware(state.Device, enable);
			await RestartGraphicsStackAsync();
			StatusCenterHelper.RemoveItem(card);
			StatusCenterHelper.AddCard_SettingToggle(ReturnResult.Success, "GPU System Processor (GSP) Firmware", enable, ActionGlyph);
		}
		catch
		{
			StatusCenterHelper.RemoveItem(card);
			StatusCenterHelper.AddCard_SettingToggle(ReturnResult.Failed, "GPU System Processor (GSP) Firmware", enable, ActionGlyph);
		}
	}

	public async Task SetHdcpAsync(GpuState state, bool enable)
	{
		if (PersistDriverlessPreference(state, "HDCP", enable))
			return;

		StatusCenterItem card = StatusCenterHelper.AddCard_SettingToggle(ReturnResult.InProgress, "High-Bandwidth Digital Content Protection (HDCP)", enable, ActionGlyph);
		try
		{
			gpuService.SetHdcp(state.Device, enable);
			await RestartGraphicsStackAsync();
			StatusCenterHelper.RemoveItem(card);
			StatusCenterHelper.AddCard_SettingToggle(ReturnResult.Success, "High-Bandwidth Digital Content Protection (HDCP)", enable, ActionGlyph);
		}
		catch
		{
			StatusCenterHelper.RemoveItem(card);
			StatusCenterHelper.AddCard_SettingToggle(ReturnResult.Failed, "High-Bandwidth Digital Content Protection (HDCP)", enable, ActionGlyph);
		}
	}

	public async Task SetHdmiDpAudioAsync(GpuState state, bool enable)
	{
		if (PersistDriverlessPreference(state, "HDMIDPAudio", enable))
			return;

		StatusCenterItem card = StatusCenterHelper.AddCard_SettingToggle(ReturnResult.InProgress, "High-Definition Multimedia Interface (HDMI)/DisplayPort (DP) Audio", enable, ActionGlyph);
		try
		{
			gpuService.SetHdmiDpAudio(state.Device, enable);
			await Task.Delay(500);
			StatusCenterHelper.RemoveItem(card);
			StatusCenterHelper.AddCard_SettingToggle(ReturnResult.Success, "High-Definition Multimedia Interface (HDMI)/DisplayPort (DP) Audio", enable, ActionGlyph);
		}
		catch
		{
			StatusCenterHelper.RemoveItem(card);
			StatusCenterHelper.AddCard_SettingToggle(ReturnResult.Failed, "High-Definition Multimedia Interface (HDMI)/DisplayPort (DP) Audio", enable, ActionGlyph);
		}
	}

	public async Task SetObsEnabledAsync(bool enable)
	{
		if (enable == _appliedObsEnabled)
			return;

		IsObsEnabled = enable;
		_localSettings.Values["OBS"] = enable ? 1 : 0;

		StatusCenterItem card = StatusCenterHelper.AddCard_AppToggle(ReturnResult.InProgress, "OBS Studio", enable, ActionGlyph);
		try
		{
			if (enable)
			{
				await gpuService.LaunchObsStudioAsync();
				await Task.Delay(1500);
			}
			else
			{
				await gpuService.CloseObsStudioAsync();
				await Task.Delay(400);
			}

			_appliedObsEnabled = enable;
			StatusCenterHelper.RemoveItem(card);
			StatusCenterHelper.AddCard_AppToggle(ReturnResult.Success, "OBS Studio", enable, ActionGlyph);
		}
		catch
		{
			IsObsEnabled = _appliedObsEnabled;
			_localSettings.Values["OBS"] = _appliedObsEnabled ? 1 : 0;
			StatusCenterHelper.RemoveItem(card);
			StatusCenterHelper.AddCard_AppToggle(ReturnResult.Failed, "OBS Studio", enable, ActionGlyph);
		}
	}

	public async Task ImportMsiProfileAsync(string filePath)
	{
		StatusCenterItem card = StatusCenterHelper.AddCard_MsiAfterburnerProfile(ReturnResult.InProgress);
		try
		{
			string fileContent = await File.ReadAllTextAsync(filePath);
			if (fileContent.Contains("[Startup]") == false)
			{
				StatusCenterHelper.RemoveItem(card);
				StatusCenterHelper.AddCard("The selected file is not a valid MSI Afterburner profile.", null, ReturnResult.Failed);
				return;
			}

			string profilesPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "MSI Afterburner", "Profiles");
			if (filePath.Contains(profilesPath, StringComparison.OrdinalIgnoreCase))
			{
				StatusCenterHelper.RemoveItem(card);
				StatusCenterHelper.AddCard("The selected MSI Afterburner profile is already imported.", null, ReturnResult.Failed);
				return;
			}

			await Task.Delay(300);

			foreach (string file in Directory.GetFiles(profilesPath).Where(f => Path.GetFileName(f) != "MSIAfterburner.cfg"))
				File.Delete(file);

			File.Copy(filePath, Path.Combine(profilesPath, Path.GetFileName(filePath)), true);
			await gpuService.ApplyMsiAfterburnerProfileAsync();

			StatusCenterHelper.RemoveItem(card);
			StatusCenterHelper.AddCard_MsiAfterburnerProfile(ReturnResult.Success);
		}
		catch
		{
			StatusCenterHelper.RemoveItem(card);
			StatusCenterHelper.AddCard_MsiAfterburnerProfile(ReturnResult.Failed);
		}
	}

	public async Task LaunchMsiAfterburnerAsync()
	{
		StatusCenterItem card = StatusCenterHelper.AddCard_MsiAfterburner(ReturnResult.InProgress);
		try
		{
			gpuService.LaunchMsiAfterburner();
			await Task.Delay(1000);
			StatusCenterHelper.RemoveItem(card);
			StatusCenterHelper.AddCard_MsiAfterburner(ReturnResult.Success);
		}
		catch
		{
			StatusCenterHelper.RemoveItem(card);
			StatusCenterHelper.AddCard_MsiAfterburner(ReturnResult.Failed);
		}
	}

	private async Task RestartGraphicsStackAsync()
	{
		await gpuService.CloseObsStudioAsync();
		await Task.Delay(400);
		await gpuService.RestartGraphicsDriverAsync();
		await gpuService.ApplyMsiAfterburnerProfileAsync();
		await LaunchObsIfEnabledAsync();
	}

	private async Task LaunchObsIfEnabledAsync()
	{
		if (IsObsEnabled == false)
			return;

		if (File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "obs-studio", "bin", "64bit", "obs64.exe")))
			await gpuService.LaunchObsStudioAsync();
	}

	private bool PersistDriverlessPreference(GpuState state, string setting, bool enable)
	{
		if (state.HasDriver)
			return false;

		_localSettings.Values[$"{setting}_{state.Device.InstanceId}"] = enable;
		return true;
	}

	private void LoadObsState()
	{
		if (_localSettings.Values.TryGetValue("OBS", out object? value) == false)
			_localSettings.Values["OBS"] = 0;
		else
		{
			IsObsEnabled = (int)value == 1;
			_appliedObsEnabled = IsObsEnabled;
		}
	}
}

using AutoOS.Core.Common;
using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.GPU;

namespace AutoOS.App.Data.Contracts.GPU;

public interface IGpuService
{
	bool IsDriverServicesEnabled();
	Task<(string? Version, string? DownloadUrl)> CheckUpdateAsync(Device device, Gpu gpu);
	List<(string Title, Func<Task> Action, Func<bool>? Condition)> GetInstallActions(Device device, Gpu gpu, string newestVersion, string? newestDownloadUrl, IStatusReporter? reporter = null);
	List<(string Title, Func<Task> Action, Func<bool>? Condition)> GetTweakActions(Device device, Gpu gpu, string newestVersion);
	List<(string Title, Func<Task> Action, Func<bool>? Condition)> GetActions(Device device, Gpu gpu, string newestVersion, string? newestDownloadUrl, IStatusReporter? reporter = null);
	Task SetEccAsync(Device device, bool enable);
	void SetGspFirmware(Device device, bool enable);
	void SetHdcp(Device device, bool enable);
	void SetHdmiDpAudio(Device device, bool enable);
	Task RestartGraphicsDriverAsync();
	Task ApplyMsiAfterburnerProfileAsync();
	void LaunchMsiAfterburner();
	Task LaunchObsStudioAsync();
	Task CloseObsStudioAsync();
}

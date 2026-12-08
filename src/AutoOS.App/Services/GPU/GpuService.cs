using System.ServiceProcess;
using AutoOS.App.Data.Contracts.GPU;
using AutoOS.Core.Common;
using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.GPU;
using AutoOS.Core.Helpers.Devices;
using AutoOS.Core.Helpers.GPU;
using AutoOS.Core.Helpers.Registry;
using AutoOS.Core.Helpers.Sound;
using Microsoft.Win32;

namespace AutoOS.App.Services.GPU;

public sealed class GpuService : IGpuService
{
	public bool IsDriverServicesEnabled() => new ServiceController("Beep").Status == ServiceControllerStatus.Running;

	public async Task<(string? Version, string? DownloadUrl)> CheckUpdateAsync(Device device, Gpu gpu) => device.VendorId switch
	{
		"10de" => await NvidiaHelper.CheckUpdate(device),
		"1002" => await AmdHelper.CheckUpdate(device),
		"8086" => await IntelHelper.CheckUpdate(device, gpu),
		_ => (null, null)
	};

	public List<(string Title, Func<Task> Action, Func<bool>? Condition)> GetInstallActions(Device device, Gpu gpu, string newestVersion, string? newestDownloadUrl, IStatusReporter? reporter = null) => device.VendorId switch
	{
		"10de" => [.. NvidiaHelper.InstallActions(device, newestVersion, newestDownloadUrl ?? "", reporter)],
		"1002" => [.. AmdHelper.InstallActions(device, newestVersion, newestDownloadUrl ?? "", reporter)],
		"8086" => [.. IntelHelper.InstallActions(device, gpu, newestVersion, newestDownloadUrl ?? "", reporter)],
		_ => []
	};

	public List<(string Title, Func<Task> Action, Func<bool>? Condition)> GetTweakActions(Device device, Gpu gpu, string newestVersion) => device.VendorId switch
	{
		"10de" => [.. NvidiaHelper.TweakActions(device, gpu, newestVersion)],
		"1002" => [.. AmdHelper.TweakActions(device, gpu)],
		"8086" => [.. IntelHelper.TweakActions(device, gpu)],
		_ => []
	};

	public List<(string Title, Func<Task> Action, Func<bool>? Condition)> GetActions(Device device, Gpu gpu, string newestVersion, string? newestDownloadUrl, IStatusReporter? reporter = null)
		=> [.. GetInstallActions(device, gpu, newestVersion, newestDownloadUrl, reporter), .. GetTweakActions(device, gpu, newestVersion)];

	public async Task SetEccAsync(Device device, bool enable)
	{
		if (device.VendorId != "10de")
			return;

		if (enable)
		{
			await RegistryHelper.RunAs(RegistryHelper.Identity.TrustedInstaller, new ProcessStartInfo { FileName = "nvidia-smi.exe", Arguments = "-e 1", CreateNoWindow = true });
			using RegistryKey? key = Registry.LocalMachine.OpenSubKey(device.RegistryPath["HKEY_LOCAL_MACHINE\\".Length..], writable: true);
			key?.DeleteValue("RMEnableL1ECC", false);
			key?.DeleteValue("RMEnableSMECC", false);
			key?.DeleteValue("RMEnableSHMECC", false);
			key?.DeleteValue("RMAssertOnEccErrors", false);
		}
		else
		{
			await RegistryHelper.RunAs(RegistryHelper.Identity.TrustedInstaller, new ProcessStartInfo { FileName = "nvidia-smi.exe", Arguments = "-e 0", CreateNoWindow = true });
			Registry.SetValue(device.RegistryPath, "RMEnableL1ECC", 0, RegistryValueKind.DWord);
			Registry.SetValue(device.RegistryPath, "RMEnableSMECC", 0, RegistryValueKind.DWord);
			Registry.SetValue(device.RegistryPath, "RMEnableSHMECC", 0, RegistryValueKind.DWord);
			Registry.SetValue(device.RegistryPath, "RMAssertOnEccErrors", 0, RegistryValueKind.DWord);
		}
	}

	public void SetGspFirmware(Device device, bool enable)
	{
		if (device.VendorId != "10de")
			return;

		if (enable)
		{
			Registry.SetValue(device.RegistryPath, "EnableGpuFirmware", 1, RegistryValueKind.DWord);
			Registry.SetValue(device.RegistryPath, "EnableGpuFirmwareLogs", 0, RegistryValueKind.DWord);
		}
		else
		{
			using RegistryKey? key = Registry.LocalMachine.OpenSubKey(device.RegistryPath["HKEY_LOCAL_MACHINE\\".Length..], writable: true);
			key?.DeleteValue("EnableGpuFirmware", false);
			key?.DeleteValue("EnableGpuFirmwareLogs", false);
		}
	}

	public void SetHdcp(Device device, bool enable)
	{
		if (device.VendorId != "10de")
			return;

		if (enable)
		{
			Registry.SetValue(device.RegistryPath, "RMHdcpKeyglobZero", 0, RegistryValueKind.DWord);
			using RegistryKey? key = Registry.LocalMachine.OpenSubKey(device.RegistryPath["HKEY_LOCAL_MACHINE\\".Length..], writable: true);
			key?.DeleteValue("RmDisableHdcp22", false);
		}
		else
		{
			Registry.SetValue(device.RegistryPath, "RMHdcpKeyglobZero", 1, RegistryValueKind.DWord);
			Registry.SetValue(device.RegistryPath, "RmDisableHdcp22", 1, RegistryValueKind.DWord);
		}
	}

	public void SetHdmiDpAudio(Device device, bool enable)
	{
		foreach (string id in DevicesHelper.GetSiblingInstanceIds(device.Location, Constants.Device.SystemClassGuid))
			DevicesHelper.SetState(id, enable);
	}

	public async Task RestartGraphicsDriverAsync()
		=> await Process.Start(new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "Applications", "CRU", "restart64.exe")) { Arguments = "/q" })!.WaitForExitAsync();

	public async Task ApplyMsiAfterburnerProfileAsync()
	{
		string profilesPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "MSI Afterburner", "Profiles");
		if (!File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "MSI Afterburner", "MSIAfterburner.exe"))
			|| !Directory.Exists(profilesPath)
			|| !Directory.GetFiles(profilesPath).Any(file => !file.EndsWith("MSIAfterburner.cfg", StringComparison.OrdinalIgnoreCase)))
			return;

		await Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "MSI Afterburner", "MSIAfterburner.exe")) { Arguments = "/Profile1 /q" })!.WaitForExitAsync();
	}

	public void LaunchMsiAfterburner()
		=> Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "MSI Afterburner", "MSIAfterburner.exe"));

	public async Task LaunchObsStudioAsync()
	{
		string sentinelPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio", ".sentinel");
		if (Directory.Exists(sentinelPath))
		{
			foreach (string file in Directory.EnumerateFiles(sentinelPath, "*", SearchOption.AllDirectories))
			{
				try
				{
					File.Delete(file);
				}
				catch
				{
				}
			}
		}

		Process.Start(new ProcessStartInfo
		{
			FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "obs-studio", "bin", "64bit", "obs64.exe"),
			Arguments = "--disable-updater --startreplaybuffer --minimize-to-tray",
			WorkingDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "obs-studio", "bin", "64bit")
		});
		await Task.CompletedTask;
	}

	public async Task CloseObsStudioAsync()
	{
		foreach (Process process in Process.GetProcessesByName("obs64"))
		{
			process.Kill();
			await process.WaitForExitAsync();
		}
	}
}

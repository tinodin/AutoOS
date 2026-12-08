using System.ServiceProcess;
using AutoOS.App.Helpers.StatusCenter;
using AutoOS.Core.Helpers.Registry;
using AutoOS.Core.Helpers.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.Win32;
using Windows.Win32;

namespace AutoOS.App.Views.Settings;

public sealed partial class SecurityPage : Page
{
	private bool initialUACState = false;
	private bool initialMemoryIntegrityState = false;
	private bool initialVBSState = false;
	private bool initialSpectreMeltdownState = false;
	private bool initialProcessMitigationsState = false;
	private bool isInitializingWindowsDefenderState = true;
	private bool isInitializingUACState = true;
	private bool isInitializingDEPState = true;
	private bool isInitializingMemoryIntegrityState = true;
	private bool isInitializingVBSState = true;
	private bool isInitializingSpectreMeltdownState = true;
	private bool isInitializingProcessMitigationsState = true;
	private bool isInitializingPowerShellExecutionPolicyState = true;

	public SecurityPage()
	{
		InitializeComponent();
		GetWindowsDefenderState();
		GetUACState();
		GetDEPState();
		GetMemoryIntegrityState();
		GetVBSState();
		GetSpectreMeltdownState();
		GetProcessMitigationsState();
		GetPowerShellExecutionPolicyState();
	}

	private void GetWindowsDefenderState()
	{
		// declare services and drivers
		(string[], int)[] groups =
		[
			(["SecurityHealthService", "Sense", "WdNisDrv", "WdNisSvc", "webthreatdefsvc"], 3),
			(["webthreatdefusersvc", "WinDefend"], 2),
			(["MsSecCore", "WdBoot", "WdFilter"], 0)
		];

		// check if values match
		bool isEnabled = true;
		foreach ((string[], int) group in groups)
		{
			foreach (string service in group.Item1)
			{
				using RegistryKey? key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{service}");
				if (key == null)
					continue;

				object? startValue = key.GetValue("Start");
				if (startValue == null || (int)startValue != group.Item2)
				{
					isEnabled = false;
					break;
				}
			}
			if (!isEnabled)
				break;
		}

		WindowsDefender.IsOn = isEnabled;

		bool isRunning = false;
		try
		{
			isRunning = new ServiceController("WinDefend").Status == ServiceControllerStatus.Running;
		}
		catch (InvalidOperationException)
		{
			WindowsDefender.IsOn = false;
		}

		if (WindowsDefender.IsOn && !isRunning || !WindowsDefender.IsOn && isRunning)
		{
			StatusCenterHelper.AddCard(
				(WindowsDefender.IsOn ? "Windows Defender is enabled." : "Windows Defender is disabled.") + " Restart required.",
				null,
				ReturnResult.Success,
				"\uEA18");
		}
		isInitializingWindowsDefenderState = false;
	}

	private async void WindowsDefender_Toggled(object sender, RoutedEventArgs e)
	{
		if (isInitializingWindowsDefenderState)
			return;

		// disable hittestvisible to avoid double-clicking
		WindowsDefender.IsHitTestVisible = false;

		StatusCenterItem card = StatusCenterHelper.AddCard_SettingToggle(ReturnResult.InProgress, "Windows Defender", WindowsDefender.IsOn, "\uEA18");

		// toggle windows defender
		if (WindowsDefender.IsOn)
		{
			RegistryHelper.RunAs(RegistryHelper.Identity.TrustedInstaller, () => ServicesHelper.StopService("wscsvc"));
			RegistryHelper.DeleteValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows Defender", "PassiveMode");
			RegistryHelper.DeleteValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiSpyware");
			RegistryHelper.DeleteValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiVirus");

			if (File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MsMpEng.exee")))
			{
				try
				{
					RegistryHelper.RunAs(RegistryHelper.Identity.TrustedInstaller, () => File.Move(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MsMpEng.exee"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MsMpEng.exe")));
				}
				catch { }
			}
			if (Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\MsSecCore", false)?.GetValue("Start") as int? != 0)
				RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\MsSecCore", "Start", 0, RegistryValueKind.DWord);
			if (Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\SecurityHealthService", false)?.GetValue("Start") as int? != 3)
				RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\SecurityHealthService", "Start", 3, RegistryValueKind.DWord);
			if (Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Sense", false)?.GetValue("Start") as int? != 3)
				RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Sense", "Start", 3, RegistryValueKind.DWord);
			if (Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\WdBoot", false)?.GetValue("Start") as int? != 0)
				RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\WdBoot", "Start", 0, RegistryValueKind.DWord);
			if (Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\WdFilter", false)?.GetValue("Start") as int? != 0)
				RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\WdFilter", "Start", 0, RegistryValueKind.DWord);
			if (Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\WdNisDrv", false)?.GetValue("Start") as int? != 3)
				RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\WdNisDrv", "Start", 3, RegistryValueKind.DWord);
			if (Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\WdNisSvc", false)?.GetValue("Start") as int? != 3)
				RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\WdNisSvc", "Start", 3, RegistryValueKind.DWord);
			if (Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\webthreatdefsvc", false)?.GetValue("Start") as int? != 3)
				RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\webthreatdefsvc", "Start", 3, RegistryValueKind.DWord);
			if (Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\webthreatdefusersvc", false)?.GetValue("Start") as int? != 2)
				RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\webthreatdefusersvc", "Start", 2, RegistryValueKind.DWord);
			if (Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\WinDefend", false)?.GetValue("Start") as int? != 2)
				RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\WinDefend", "Start", 2, RegistryValueKind.DWord);
			if (Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\wscsvc", false)?.GetValue("Start") as int? != 2)
				RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\wscsvc", "Start", 2, RegistryValueKind.DWord);

			await RegistryHelper.RunAs(RegistryHelper.Identity.TrustedInstaller, new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe"), "-EnableService -HighPriority") { CreateNoWindow = true });
		}
		else
		{
			bool IsTamperOn()
			{
				return (Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows Defender\Features", false)?.GetValue("TamperProtection") as int?) != 4;
			}

			bool IsRealtimeOn()
			{
				return (Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows Defender\Real-Time Protection", false)?.GetValue("DisableRealtimeMonitoring") as int?) != 1;
			}

			if (IsTamperOn() || IsRealtimeOn())
			{
				var panel = new StackPanel
				{
					Spacing = 8
				};

				var dialogProgressBar = new ProgressBar
				{
					IsIndeterminate = true
				};
				panel.Children.Add(dialogProgressBar);

				var dialogInfoText = new TextBlock { };

				var dialogHyperlink = new Hyperlink { };
				dialogHyperlink.Inlines.Add(new Run
				{
					Text = "Windows Security"
				});

				dialogHyperlink.Click += async (_, __) =>
				{
					await Task.Run(() =>
					{
						try
						{
							Process.Start(new ProcessStartInfo
							{
								FileName = "windowsdefender://threatsettings",
								UseShellExecute = true
							});
						}
						catch { }
					});
				};

				dialogInfoText.Inlines.Add(new Run { Text = "Open " });
				dialogInfoText.Inlines.Add(dialogHyperlink);
				dialogInfoText.Inlines.Add(new Run
				{
					Text = " and disable Real-time protection and Tamper Protection."
				});

				var dialogInfoBar = new InfoBar
				{
					IsOpen = true,
					Severity = InfoBarSeverity.Informational,
					IsClosable = false,
					Content = new Grid
					{
						Padding = new Thickness(12, 0, 16, 0),
						Children = { dialogInfoText }
					}
				};

				panel.Children.Add(dialogInfoBar);

				var contentDialog = new ContentDialog
				{
					Title = "Disable Windows Security",
					Content = panel,
					PrimaryButtonText = "Done",
					IsPrimaryButtonEnabled = false,
					XamlRoot = XamlRoot!
				};

				contentDialog.Resources["ContentDialogMaxWidth"] = 800;

				contentDialog.Opened += async (_, __) =>
				{
					while (true)
					{
						await Task.Delay(1000);

						if (!IsTamperOn() && !IsRealtimeOn())
						{
							contentDialog.IsPrimaryButtonEnabled = true;
							dialogProgressBar.IsIndeterminate = false;
							dialogProgressBar.Value = 100;
							dialogProgressBar.Foreground = new SolidColorBrush((Windows.UI.Color)Application.Current.Resources["SystemFillColorSuccess"]);
							dialogInfoBar.Severity = InfoBarSeverity.Success;
							dialogInfoText.Inlines.Clear();
							dialogInfoText.Inlines.Add(new Run
							{
								Text = "Windows Security is disabled. Click done to continue."
							});

							foreach (Process process in Process.GetProcessesByName("SecHealthUI"))
								process.Kill();

							break;
						}
					}
				};

				await contentDialog.ShowAsync();
			}

			RegistryHelper.RunAs(RegistryHelper.Identity.TrustedInstaller, () => ServicesHelper.StopService("wscsvc"));
			RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows Defender", "PassiveMode", 1, RegistryValueKind.DWord);
			RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiSpyware", 1, RegistryValueKind.DWord);
			RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiVirus", 1, RegistryValueKind.DWord);
			await RegistryHelper.RunAs(RegistryHelper.Identity.TrustedInstaller, new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe"), "-DisableService -HighPriority") { CreateNoWindow = true });
			while (new ServiceController("WdFilter").Status != ServiceControllerStatus.Stopped)
				await Task.Delay(100);
			foreach (Process process in Process.GetProcessesByName("SecurityHealthSystray"))
			{
				process.Kill();
				process.WaitForExit();
			}
			RegistryHelper.RunAs(RegistryHelper.Identity.TrustedInstaller, () => ServicesHelper.KillServiceProcess("SecurityHealthService"));
			RegistryHelper.RunAs(RegistryHelper.Identity.TrustedInstaller, () => ServicesHelper.StopService("webthreatdefsvc"));
			RegistryHelper.RunAs(RegistryHelper.Identity.TrustedInstaller, () => ServicesHelper.StopService("webthreatdefusersvc"));
			RegistryHelper.RunAs(RegistryHelper.Identity.TrustedInstaller, () => ServicesHelper.StopService("wscsvc"));

			if (File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MsMpEng.exe")))
			{
				try
				{
					RegistryHelper.RunAs(RegistryHelper.Identity.TrustedInstaller, () => File.Move(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MsMpEng.exe"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MsMpEng.exee")));
				}
				catch { }
			}

			RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\MsSecCore", "Start", 4, RegistryValueKind.DWord);
			RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\SecurityHealthService", "Start", 4, RegistryValueKind.DWord);
			RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Sense", "Start", 4, RegistryValueKind.DWord);
			RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\WdBoot", "Start", 4, RegistryValueKind.DWord);
			RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\WdFilter", "Start", 4, RegistryValueKind.DWord);
			RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\WdNisDrv", "Start", 4, RegistryValueKind.DWord);
			RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\WdNisSvc", "Start", 4, RegistryValueKind.DWord);
			RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\webthreatdefsvc", "Start", 4, RegistryValueKind.DWord);
			RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\webthreatdefusersvc", "Start", 4, RegistryValueKind.DWord);
			RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\WinDefend", "Start", 4, RegistryValueKind.DWord);
			RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\wscsvc", "Start", 4, RegistryValueKind.DWord);
		}

		var serviceController = new ServiceController("WinDefend");
		bool isRunning = serviceController.Status == ServiceControllerStatus.Running;

		StatusCenterHelper.RemoveItem(card);
		StatusCenterHelper.AddCard_SettingToggle(
			ReturnResult.Success,
			"Windows Defender",
			WindowsDefender.IsOn,
			"\uEA18",
			WindowsDefender.IsOn && !isRunning || !WindowsDefender.IsOn && isRunning);

		// re-enable hittestvisible
		WindowsDefender.IsHitTestVisible = true;
	}

	private void GetUACState()
	{
		// check registry value
		if ((int?)Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System")?.GetValue("EnableLUA") == 1)
		{
			UAC.IsOn = true;
			initialUACState = true;
		}
		isInitializingUACState = false;
	}

	private void UAC_Toggled(object sender, RoutedEventArgs e)
	{
		if (isInitializingUACState)
			return;

		// disable hittestvisible to avoid double-clicking
		UAC.IsHitTestVisible = false;

		StatusCenterItem card = StatusCenterHelper.AddCard_SettingToggle(ReturnResult.InProgress, "User Account Control (UAC)", UAC.IsOn, "\uEA18");

		// toggle uac
		using (RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", true))
		{
			key?.SetValue("EnableLUA", UAC.IsOn ? 1 : 0, RegistryValueKind.DWord);
			key?.SetValue("PromptOnSecureDesktop", UAC.IsOn ? 1 : 0, RegistryValueKind.DWord);
			key?.SetValue("ConsentPromptBehaviorAdmin", UAC.IsOn ? 5 : 0, RegistryValueKind.DWord);
		}

		StatusCenterHelper.RemoveItem(card);
		StatusCenterHelper.AddCard_SettingToggle(
			ReturnResult.Success,
			"User Account Control (UAC)",
			UAC.IsOn,
			"\uEA18",
			UAC.IsOn != initialUACState);

		// re-enable hittestvisible
		UAC.IsHitTestVisible = true;
	}

	private void GetDEPState()
	{
		// get active state
		int policy = (int)PInvoke.GetSystemDEPPolicy();

		// get state
		string output = Process.Start(new ProcessStartInfo("cmd.exe", "/c bcdedit /enum {current}") { CreateNoWindow = true, RedirectStandardOutput = true })?.StandardOutput.ReadToEnd() ?? string.Empty;

		if (output.Contains("nx                      OptIn"))
		{
			if (policy == 0)
			{
				StatusCenterHelper.AddCard(
					"Data Execution Prevention (DEP) is enabled. Restart required.",
					null,
					ReturnResult.Success,
					"\uEA18");
			}

			DEP.IsOn = true;
		}
		else if (output.Contains("nx                      AlwaysOff"))
		{
			if (policy == 2)
			{
				StatusCenterHelper.AddCard(
					"Data Execution Prevention (DEP) is disabled. Restart required.",
					null,
					ReturnResult.Success,
					"\uEA18");
			}
		}

		isInitializingDEPState = false;
	}

	private void DEP_Toggled(object sender, RoutedEventArgs e)
	{
		if (isInitializingDEPState)
			return;

		// disable hittestvisible to avoid double-clicking
		DEP.IsHitTestVisible = false;

		// get active state
		int policy = (int)PInvoke.GetSystemDEPPolicy();

		StatusCenterItem card = StatusCenterHelper.AddCard_SettingToggle(ReturnResult.InProgress, "Data Execution Prevention (DEP)", DEP.IsOn, "\uEA18");

		// toggle dep
		string output = Process.Start(new ProcessStartInfo("cmd.exe", $"/c {(DEP.IsOn ? "bcdedit /set nx OptIn" : "bcdedit /set nx AlwaysOff")}") { CreateNoWindow = true, RedirectStandardOutput = true })?.StandardOutput.ReadToEnd() ?? string.Empty;

		if (output.Contains("error"))
		{
			StatusCenterHelper.RemoveItem(card);

			// toggle back
			isInitializingDEPState = true;
			DEP.IsOn = !DEP.IsOn;
			isInitializingDEPState = false;

			StatusCenterHelper.AddCard("Failed to disable Data Execution Prevention (DEP) because secure boot is enabled.", null, ReturnResult.Failed, "\uEA18");
		}
		else
		{
			bool restartRequired = (DEP.IsOn && policy == 0) || (!DEP.IsOn && policy == 2);

			StatusCenterHelper.RemoveItem(card);
			StatusCenterHelper.AddCard_SettingToggle(
				ReturnResult.Success,
				"Data Execution Prevention (DEP)",
				DEP.IsOn,
				"\uEA18",
				restartRequired);
		}

		// re-enable hittestvisible
		DEP.IsHitTestVisible = true;
	}

	private void GetMemoryIntegrityState()
	{
		// get state
		if ((Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 0) is int val && val == 1))
		{
			MemoryIntegrity.IsOn = true;
			initialMemoryIntegrityState = true;
		}
		isInitializingMemoryIntegrityState = false;
	}

	private void MemoryIntegrity_Toggled(object sender, RoutedEventArgs e)
	{
		if (isInitializingMemoryIntegrityState)
			return;

		// disable hittestvisible to avoid double-clicking
		MemoryIntegrity.IsHitTestVisible = false;

		StatusCenterItem card = StatusCenterHelper.AddCard_SettingToggle(ReturnResult.InProgress, "Hypervisor Enforced Code Integrity (HVCI)", MemoryIntegrity.IsOn, "\uEA18");

		// toggle
		Registry.SetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", MemoryIntegrity.IsOn ? 1 : 0, RegistryValueKind.DWord);

		StatusCenterHelper.RemoveItem(card);
		StatusCenterHelper.AddCard_SettingToggle(
			ReturnResult.Success,
			"Hypervisor Enforced Code Integrity (HVCI)",
			MemoryIntegrity.IsOn,
			"\uEA18",
			MemoryIntegrity.IsOn != initialMemoryIntegrityState);

		// re-enable hittestvisible
		MemoryIntegrity.IsHitTestVisible = true;
	}

	private void GetVBSState()
	{
		// get state
		if ((Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\WindowsHello", "Enabled", 0) is int helloVal && helloVal == 1) || (Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity", 0) is int vbsVal && vbsVal == 1))
		{
			VirtualizationBasedSecurity.IsOn = true;
			initialVBSState = true;
		}

		isInitializingVBSState = false;
	}

	private async void VirtualizationBasedSecurity_Toggled(object sender, RoutedEventArgs e)
	{
		if (isInitializingVBSState)
			return;

		// disable hittestvisible to avoid double-clicking
		VirtualizationBasedSecurity.IsHitTestVisible = false;

		StatusCenterItem card = StatusCenterHelper.AddCard_SettingToggle(ReturnResult.InProgress, "Virtualization-based Security (VBS)", VirtualizationBasedSecurity.IsOn, "\uEA18");

		// toggle
		Registry.SetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity", VirtualizationBasedSecurity.IsOn ? 1 : 0, RegistryValueKind.DWord);

		if (!VirtualizationBasedSecurity.IsOn)
		{
			if (Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\WindowsHello", "Enabled", 0) is int helloVal && helloVal == 1)
			{
				var dialog = new ContentDialog
				{
					Title = "Disable Windows Hello",
					Content = "Windows Hello has to be disabled in order to disable Virtualization-based Security (VBS). Do you want to disable Windows Hello?",
					PrimaryButtonText = "Yes",
					DefaultButton = ContentDialogButton.Close,
					CloseButtonText = "No",
					XamlRoot = XamlRoot!
				};

				ContentDialogResult result = await dialog.ShowAsync();

				if (result == ContentDialogResult.Primary)
				{
					Registry.SetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\WindowsHello", "Enabled", 0, RegistryValueKind.DWord);
				}
				else
				{
					isInitializingVBSState = true;
					VirtualizationBasedSecurity.IsOn = true;
					isInitializingVBSState = false;

					StatusCenterHelper.RemoveItem(card);

					// re-enable hittestvisible
					VirtualizationBasedSecurity.IsHitTestVisible = true;

					return;
				}
			}
		}

		StatusCenterHelper.RemoveItem(card);
		StatusCenterHelper.AddCard_SettingToggle(
			ReturnResult.Success,
			"Virtualization-based Security (VBS)",
			VirtualizationBasedSecurity.IsOn,
			"\uEA18",
			VirtualizationBasedSecurity.IsOn != initialVBSState);

		// re-enable hittestvisible
		VirtualizationBasedSecurity.IsHitTestVisible = true;
	}

	private void GetSpectreMeltdownState()
	{
		// check registry
		string cpuVendor = (string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "VendorIdentifier", null!)!;
		int? featureSettings = (int?)Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "FeatureSettings", null!);
		int? featureSettingsOverrideMask = (int?)Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "FeatureSettingsOverrideMask", null!);
		int? featureSettingsOverride = (int?)Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "FeatureSettingsOverride", null!);

		if (cpuVendor.Contains("GenuineIntel"))
		{
			if (featureSettings == 0 && featureSettingsOverrideMask == null && featureSettingsOverride == null)
			{
				initialSpectreMeltdownState = true;
				SpectreMeltdown.IsOn = true;
			}
		}
		else if (cpuVendor.Contains("AuthenticAMD"))
		{
			if (featureSettings == 1 && featureSettingsOverrideMask == 3 && featureSettingsOverride == 64)
			{
				initialSpectreMeltdownState = true;
				SpectreMeltdown.IsOn = true;
			}
		}
		isInitializingSpectreMeltdownState = false;
	}

	private void SpectreMeltdown_Toggled(object sender, RoutedEventArgs e)
	{
		if (isInitializingSpectreMeltdownState)
			return;

		// disable hittestvisible to avoid double-clicking
		SpectreMeltdown.IsHitTestVisible = false;

		StatusCenterItem card = StatusCenterHelper.AddCard_SettingToggle(ReturnResult.InProgress, "Spectre & Meltdown Mitigations", SpectreMeltdown.IsOn, "\uEA18");

		if (SpectreMeltdown.IsOn)
		{
			string cpuVendor = (string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "VendorIdentifier", null!)!;

			if (cpuVendor.Contains("GenuineIntel"))
			{
				// restore default values for enabling on intel
				Registry.SetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "FeatureSettings", 0, RegistryValueKind.DWord);
				Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", writable: true)?.DeleteValue("FeatureSettingsOverrideMask", throwOnMissingValue: false);
				Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", writable: true)?.DeleteValue("FeatureSettingsOverride", throwOnMissingValue: false);
			}
			else if (cpuVendor.Contains("AuthenticAMD"))
			{
				// set custom values to enable all mitigations on amd
				Registry.SetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "FeatureSettings", 1, RegistryValueKind.DWord);
				Registry.SetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "FeatureSettingsOverrideMask", 3, RegistryValueKind.DWord);
				Registry.SetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "FeatureSettingsOverride", 64, RegistryValueKind.DWord);
			}
		}
		else
		{
			// disable spectre & meltdown
			Registry.SetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "FeatureSettings", 1, RegistryValueKind.DWord);
			Registry.SetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "FeatureSettingsOverrideMask", 3, RegistryValueKind.DWord);
			Registry.SetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "FeatureSettingsOverride", 3, RegistryValueKind.DWord);
		}

		StatusCenterHelper.RemoveItem(card);
		StatusCenterHelper.AddCard_SettingToggle(
			ReturnResult.Success,
			"Spectre & Meltdown Mitigations",
			SpectreMeltdown.IsOn,
			"\uEA18",
			SpectreMeltdown.IsOn != initialSpectreMeltdownState);

		// re-enable hittestvisible
		SpectreMeltdown.IsHitTestVisible = true;
	}

	private void GetProcessMitigationsState()
	{
		// get state
		if (Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "MitigationOptions", null!) == null && Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "MitigationAuditOptions", null!) == null)
		{
			ProcessMitigations.IsOn = true;
			initialProcessMitigationsState = true;
		}
		isInitializingProcessMitigationsState = false;
	}

	private void ProcessMitigations_Toggled(object sender, RoutedEventArgs e)
	{
		if (isInitializingProcessMitigationsState)
			return;

		// disable hittestvisible to avoid double-clicking
		ProcessMitigations.IsHitTestVisible = false;

		StatusCenterItem card = StatusCenterHelper.AddCard_SettingToggle(ReturnResult.InProgress, "Process Mitigations", ProcessMitigations.IsOn, "\uEA18");

		// toggle process mitigations
		RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", true);
		if (key != null)
		{
			if (ProcessMitigations.IsOn)
			{
				key.DeleteValue("MitigationAuditOptions", false);
				key.DeleteValue("MitigationOptions", false);
			}
			else
			{
				key.SetValue("MitigationAuditOptions", new byte[] { 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22 });
				key.SetValue("MitigationOptions", new byte[] { 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22, 0x22 });
			}
		}

		StatusCenterHelper.RemoveItem(card);
		StatusCenterHelper.AddCard_SettingToggle(
			ReturnResult.Success,
			"Process Mitigations",
			ProcessMitigations.IsOn,
			"\uEA18",
			ProcessMitigations.IsOn != initialProcessMitigationsState);

		// re-enable hittestvisible
		ProcessMitigations.IsHitTestVisible = true;
	}

	private void GetPowerShellExecutionPolicyState()
	{
		string? policy = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\PowerShell\1\ShellIds\Microsoft.PowerShell", "ExecutionPolicy", null) as string
			?? Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\PowerShell\1\ShellIds\Microsoft.PowerShell", "ExecutionPolicy", null) as string
			?? "Restricted";

		foreach (object element in PowerShellExecutionPolicy.Items)
		{
			if (element is ComboBoxItem item && item.Tag as string == policy)
			{
				PowerShellExecutionPolicy.SelectedItem = item;
				break;
			}
		}

		isInitializingPowerShellExecutionPolicyState = false;
	}

	private void PowerShellExecutionPolicy_SelectionChanged(object sender, SelectionChangedEventArgs e)
	{
		if (isInitializingPowerShellExecutionPolicyState)
			return;

		if (PowerShellExecutionPolicy.SelectedItem is ComboBoxItem item && item.Tag is string policy)
			Registry.SetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\PowerShell\1\ShellIds\Microsoft.PowerShell", "ExecutionPolicy", policy, RegistryValueKind.String);
	}
}

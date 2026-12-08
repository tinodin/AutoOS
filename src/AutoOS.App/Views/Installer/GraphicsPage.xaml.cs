using System.Text.Json.Nodes;
using AutoOS.App.Data.Models.GPU;
using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.GPU;
using AutoOS.Core.Helpers.Devices;
using AutoOS.Core.Helpers.GPU;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.Storage.Pickers;
using Windows.Storage;

namespace AutoOS.App.Views.Installer;

public sealed partial class GraphicsPage : Page
{
	private bool isInitializingOBSState = true;
	private readonly ApplicationDataContainer localSettings = ApplicationData.Current.LocalSettings;
	public ObservableCollection<GpuState> GPUs { get; } = [];
	public GraphicsPage()
	{
		InitializeComponent();
		GetGpus();
		GetMsiProfile();
		GetOBSState();
		Unloaded += GraphicsPage_Unloaded;
	}

	protected override void OnNavigatedTo(NavigationEventArgs e)
	{
		base.OnNavigatedTo(e);
		MainWindow.Instance.MarkVisited(nameof(GraphicsPage));
		MainWindow.Instance.CheckAllPagesVisited();
	}

	private void GraphicsPage_Unloaded(object sender, RoutedEventArgs e)
	{
		var array = new JsonArray();
		foreach (GpuState gpu in GPUs)
		{
			array.Add((JsonNode)new JsonObject
			{
				["Name"] = gpu.Device.FriendlyName,
				["PnPDeviceId"] = gpu.Device.InstanceId,
				["VendorId"] = gpu.Device.VendorId,
				["DeviceId"] = gpu.Device.DeviceId,
				["Codename"] = gpu.Codename,
				["Install"] = gpu.Install,
				["IsInstalled"] = gpu.HasDriver,
				["RegistryPath"] = gpu.Device.RegistryPath,
				["Location"] = gpu.Location,
				["ECC"] = gpu.Ecc,
				["GspFirmware"] = gpu.GspFirmware,
				["HDCP"] = gpu.Hdcp,
				["HDMIDPAudio"] = gpu.HdmiDpAudio,
				["CurrentVersion"] = gpu.DriverVersion
			});
		}
		localSettings.Values["GPUs"] = array.ToJsonString();
	}

	public void GetGpus()
	{
		GPUs.Clear();

		List<GpuSelection> savedGpus = [];

		if (localSettings.Values.TryGetValue("GPUs", out object? savedObj))
		{
			try
			{
				JsonArray? array = JsonNode.Parse(savedObj!.ToString()!)?.AsArray();
				if (array != null)
				{
					foreach (JsonNode? node in array)
					{
						JsonObject? obj = node?.AsObject();
						if (obj == null)
							continue;

						savedGpus.Add(new GpuSelection
						{
							Device = new Device
							{
								InstanceId = obj["PnPDeviceId"]?.ToString() ?? string.Empty,
								VendorId = obj["VendorId"]?.ToString() ?? string.Empty,
								DeviceId = obj["DeviceId"]?.ToString() ?? string.Empty
							},
							Gpu = new Gpu(
								obj["Codename"]?.ToString() ?? string.Empty,
								obj["ECC"]?.GetValue<bool>() ?? false,
								obj["GspFirmware"]?.GetValue<bool>() ?? false,
								obj["HDCP"]?.GetValue<bool>() ?? false,
								obj["HDMIDPAudio"]?.GetValue<bool>() ?? false),
							Install = obj["Install"]?.GetValue<bool>() ?? false
						});
					}
				}
			}
			catch { }
		}

		List<Device> detectedGpus = DevicesHelper.GetDevices(DeviceCategory.Gpu);

		foreach (Device gpu in detectedGpus)
		{
			Gpu details = GpuHelper.GetGpu(gpu);
			GpuSelection? saved = savedGpus?.FirstOrDefault(x => x.Device.InstanceId == gpu.InstanceId);

			if (saved != null)
			{
				details = details with
				{
					Codename = saved.Gpu.Codename,
					Ecc = saved.Gpu.Ecc,
					GspFirmware = saved.Gpu.GspFirmware,
					Hdcp = saved.Gpu.Hdcp,
					HdmiDpAudio = saved.Gpu.HdmiDpAudio
				};
			}

			GPUs.Add(new GpuState(gpu, details) { Install = saved?.Install ?? true });
		}
	}

	private void GetMsiProfile()
	{
		string? value = localSettings.Values["MsiProfile"] as string;
		if (!string.IsNullOrEmpty(value))
		{
			var infoBar = new InfoBar
			{
				Title = value,
				IsClosable = true,
				IsOpen = true,
				Severity = InfoBarSeverity.Success,
				Margin = new Thickness(0, 0, 0, 12)
			};

			infoBar.CloseButtonClick += (_, _) =>
			{
				localSettings.Values.Remove("MsiProfile");
				MsiAfterburnerInfo.Children.Clear();
			};
			MsiAfterburnerInfo.Children.Add(infoBar);
		}
	}

	private async void BrowseMsi_Click(object sender, RoutedEventArgs e)
	{
		var senderButton = sender as Button;
		senderButton!.IsEnabled = false;
		MsiAfterburnerInfo.Children.Clear();

		MsiAfterburnerInfo.Children.Add(new InfoBar
		{
			Title = "Please select a MSI Afterburner profile (.cfg).",
			IsClosable = false,
			IsOpen = true,
			Severity = InfoBarSeverity.Informational,
			Margin = new Thickness(0, 0, 0, 12)
		});

		await Task.Delay(300);

		var picker = new FileOpenPicker(XamlRoot.ContentIslandEnvironment.AppWindowId);
		picker.FileTypeFilter.Add(".cfg");
		PickFileResult? result = await picker.PickSingleFileAsync();
		string? filePath = result?.Path;

		if (!string.IsNullOrEmpty(filePath))
		{
			string fileContent = await File.ReadAllTextAsync(filePath);

			if (fileContent.Contains("[Startup]"))
			{
				senderButton!.IsEnabled = true;
				MsiAfterburnerInfo.Children.Clear();

				localSettings.Values["MsiProfile"] = filePath;

				var infoBar = new InfoBar
				{
					Title = filePath,
					IsClosable = true,
					IsOpen = true,
					Severity = InfoBarSeverity.Success,
					Margin = new Thickness(0, 0, 0, 12)
				};

				infoBar.CloseButtonClick += (_, _) =>
				{
					localSettings.Values.Remove("MsiProfile");
					MsiAfterburnerInfo.Children.Clear();
				};
				MsiAfterburnerInfo.Children.Add(infoBar);
			}
			else
			{
				senderButton!.IsEnabled = true;
				MsiAfterburnerInfo.Children.Clear();

				MsiAfterburnerInfo.Children.Add(new InfoBar
				{
					Title = "The selected file is not a valid MSI Afterburner profile.",
					IsClosable = false,
					IsOpen = true,
					Severity = InfoBarSeverity.Error,
					Margin = new Thickness(0, 0, 0, 12)
				});

				await Task.Delay(2000);
				MsiAfterburnerInfo.Children.Clear();
			}
		}
		else
		{
			senderButton!.IsEnabled = true;
			MsiAfterburnerInfo.Children.Clear();
			GetMsiProfile();
		}
	}

	private void GetOBSState()
	{
		if (!localSettings.Values.TryGetValue("OBS", out object? value))
		{
			localSettings.Values["OBS"] = 0;
		}
		else
		{
			OBS.IsOn = (int)value == 1;
		}

		isInitializingOBSState = false;
	}

	private void OBS_Toggled(object sender, RoutedEventArgs e)
	{
		if (isInitializingOBSState)
			return;
		localSettings.Values["OBS"] = OBS.IsOn ? 1 : 0;
	}
}

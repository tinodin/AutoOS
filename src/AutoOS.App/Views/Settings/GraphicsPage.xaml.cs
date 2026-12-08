using AutoOS.App.Common;
using AutoOS.App.Data.Models.GPU;
using AutoOS.App.ViewModels;
using CommunityToolkit.Mvvm.DependencyInjection;
using DevWinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace AutoOS.App.Views.Settings;

public sealed partial class GraphicsPage : Page
{
	public GraphicsPageViewModel ViewModel { get; } = Ioc.Default.GetRequiredService<GraphicsPageViewModel>();

	private bool isInitializing = true;

	public GraphicsPage()
	{
		InitializeComponent();
		Loaded += GraphicsPage_Loaded;
	}

	private void GraphicsPage_Loaded(object sender, RoutedEventArgs e)
	{
		ViewModel.LoadGpus();
		isInitializing = false;
	}

	private void ProgressButton_Loaded(object sender, RoutedEventArgs e)
	{
		((ProgressButton)sender).IsChecked = true;
	}

	private async void ProgressButton_Checked(object sender, RoutedEventArgs e)
	{
		var progressButton = (ProgressButton)sender;
		var gpu = (GpuState)progressButton.DataContext;

		progressButton.IsHitTestVisible = false;
		progressButton.CheckedContent = gpu.HasDriver ? "Checking for updates..." : "Checking for latest version...";

		try
		{
			bool completed = await ViewModel.OnProgressButtonCheckedAsync(gpu, new ProgressButtonReporter(progressButton));

			if (completed == false)
			{
				progressButton.IsChecked = false;

				var dialog = new ContentDialog
				{
					Title = "Services & Drivers are disabled",
					Content = $"Please enable Services & Drivers before {(gpu.HasDriver ? "updating" : "installing")}.",
					CloseButtonText = "OK",
					DefaultButton = ContentDialogButton.Close,
					XamlRoot = App.MainWindow.Content.XamlRoot
				};
				await dialog.ShowAsync();
			}
		}
		finally
		{
			progressButton.IsChecked = false;
			progressButton.IsHitTestVisible = true;
		}
	}

	private async void ECC_Toggled(object sender, RoutedEventArgs e)
	{
		if (isInitializing)
			return;

		var toggleSwitch = (ToggleSwitch)sender;
		if (toggleSwitch.DataContext is not GpuState gpu)
			return;

		toggleSwitch.IsHitTestVisible = false;
		await ViewModel.SetEccAsync(gpu, toggleSwitch.IsOn);
		toggleSwitch.IsHitTestVisible = true;
	}

	private async void GspFirmware_Toggled(object sender, RoutedEventArgs e)
	{
		if (isInitializing)
			return;

		var toggleSwitch = (ToggleSwitch)sender;
		if (toggleSwitch.DataContext is not GpuState gpu)
			return;

		toggleSwitch.IsHitTestVisible = false;
		await ViewModel.SetGspFirmwareAsync(gpu, toggleSwitch.IsOn);
		toggleSwitch.IsHitTestVisible = true;
	}

	private async void HDCP_Toggled(object sender, RoutedEventArgs e)
	{
		if (isInitializing)
			return;

		var toggleSwitch = (ToggleSwitch)sender;
		if (toggleSwitch.DataContext is not GpuState gpu)
			return;

		toggleSwitch.IsHitTestVisible = false;
		await ViewModel.SetHdcpAsync(gpu, toggleSwitch.IsOn);
		toggleSwitch.IsHitTestVisible = true;
	}

	private async void HDMIDPAudio_Toggled(object sender, RoutedEventArgs e)
	{
		if (isInitializing)
			return;

		var toggleSwitch = (ToggleSwitch)sender;
		if (toggleSwitch.DataContext is not GpuState gpu)
			return;

		toggleSwitch.IsHitTestVisible = false;
		await ViewModel.SetHdmiDpAudioAsync(gpu, toggleSwitch.IsOn);
		toggleSwitch.IsHitTestVisible = true;
	}

	private async void BrowseMsi_Click(object sender, RoutedEventArgs e)
	{
		var picker = new FileOpenPicker(XamlRoot.ContentIslandEnvironment.AppWindowId);
		picker.FileTypeFilter.Add(".cfg");
		PickFileResult? result = await picker.PickSingleFileAsync();

		if (result?.Path is { } filePath)
			await ViewModel.ImportMsiProfileAsync(filePath);
	}

	private async void LaunchMsi_Click(object sender, RoutedEventArgs e) => await ViewModel.LaunchMsiAfterburnerAsync();

	private async void OBS_Toggled(object sender, RoutedEventArgs e)
	{
		if (isInitializing)
			return;

		await ViewModel.SetObsEnabledAsync(((ToggleSwitch)sender).IsOn);
	}
}

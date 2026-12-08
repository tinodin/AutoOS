using AutoOS.App.Data.Models;
using AutoOS.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AutoOS.App.Views.Settings;

public sealed partial class DevicesPage : Page
{
	public DevicesPageViewModel ViewModel { get; } = Ioc.Default.GetRequiredService<DevicesPageViewModel>();

	private bool isInitializingIMODState = true;

	public DevicesPage()
	{
		InitializeComponent();
		Loaded += DevicesPage_Loaded;
	}

	private void DevicesPage_Loaded(object sender, RoutedEventArgs e)
	{
		ViewModel.LoadControllers();
		isInitializingIMODState = false;
	}

	private async void IMOD_Toggled(object sender, RoutedEventArgs e)
	{
		if (isInitializingIMODState)
			return;

		var toggleSwitch = (ToggleSwitch)sender;
		if (toggleSwitch.DataContext is not XhciController controller)
			return;

		toggleSwitch.IsHitTestVisible = false;
		await ViewModel.SetModerationAsync(controller, toggleSwitch.IsOn);
		toggleSwitch.IsHitTestVisible = true;
	}
}

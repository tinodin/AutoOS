using AutoOS.App.Data.Enums;
using AutoOS.App.ViewModels.Dialogs;
using AutoOS.App.ViewModels.Dialogs.Scheduling;
using AutoOS.Core.Data.Models.Devices;
using Microsoft.UI.Xaml.Controls;

namespace AutoOS.App.Dialogs.Scheduling;

public sealed partial class OptimizeDialog : ContentDialog, IDialog<OptimizeDialogViewModel>
{
	public OptimizeDialogViewModel ViewModel
	{
		get => (OptimizeDialogViewModel)DataContext;
		set => DataContext = value;
	}

	public OptimizeDialog()
	{
		InitializeComponent();
	}

	public new async Task<DialogResult> ShowAsync()
	{
		return (DialogResult)await base.ShowAsync();
	}

	private void Devices_SelectionChanged(object sender, SelectionChangedEventArgs e)
		=> ViewModel.SelectedDevices = Devices.SelectedItems.OfType<Device>().ToList();
}

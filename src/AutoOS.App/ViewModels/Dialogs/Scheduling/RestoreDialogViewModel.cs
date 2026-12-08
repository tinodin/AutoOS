using AutoOS.Core.Data.Models.Devices;

namespace AutoOS.App.ViewModels.Dialogs.Scheduling;

public sealed partial class RestoreDialogViewModel : BaseDialogViewModel
{
	public IReadOnlyList<Device> Devices { get; }

	[ObservableProperty]
	public partial IReadOnlyList<Device> SelectedDevices { get; set; } = [];

	public RestoreDialogViewModel(IEnumerable<Device> devices, Func<Device, bool> canApply)
	{
		Devices = devices.Where(canApply).ToList();
		Title = "Restore scheduling settings";
		PrimaryButtonText = "Restore";
		CloseButtonText = "Cancel";
		IsPrimaryButtonEnabled = false;
	}

	partial void OnSelectedDevicesChanged(IReadOnlyList<Device> value) => IsPrimaryButtonEnabled = value.Count > 0;
}

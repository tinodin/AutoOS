using AutoOS.Core.Data.Models.Devices;

namespace AutoOS.App.ViewModels.Dialogs.Scheduling;

public sealed partial class OptimizeDialogViewModel : BaseDialogViewModel
{
	public IReadOnlyList<Device> Devices { get; }

	[ObservableProperty]
	public partial IReadOnlyList<Device> SelectedDevices { get; set; } = [];

	public OptimizeDialogViewModel(IEnumerable<Device> devices, Func<Device, bool> canApply)
	{
		Devices = devices.Where(canApply).ToList();
		Title = "Optimize scheduling settings";
		PrimaryButtonText = "Optimize";
		CloseButtonText = "Cancel";
		IsPrimaryButtonEnabled = false;
	}

	partial void OnSelectedDevicesChanged(IReadOnlyList<Device> value) => IsPrimaryButtonEnabled = value.Count > 0;
}

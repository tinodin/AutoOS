using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.Network;

namespace AutoOS.App.Data.Models.Network;

public sealed partial class AdapterItem(Device device, Adapter adapter) : ObservableObject
{
	public Device Device { get; } = device;

	public Adapter Adapter { get; } = adapter;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasDeviceError))]
	public partial string? ProblemStatus { get; set; }

	public bool HasDeviceError => !string.IsNullOrEmpty(ProblemStatus);
}

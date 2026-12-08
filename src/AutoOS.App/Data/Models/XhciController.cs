using AutoOS.Core.Data.Models.Devices;

namespace AutoOS.App.Data.Models;

public sealed partial class XhciController(Device device) : ObservableObject
{
	public Device Device { get; } = device;

	public string FriendlyName => Device.FriendlyName;

	public string Location => Device.Location;

	[ObservableProperty]
	public partial bool IsInterruptModerationEnabled { get; set; }
}

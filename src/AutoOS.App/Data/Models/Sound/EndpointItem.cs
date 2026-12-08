using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.Sound;

namespace AutoOS.App.Data.Models.Sound;

public sealed partial class EndpointItem(Device device) : ObservableObject
{
	public Device Device { get; } = device;

	public string Title => Device.FriendlyName[..Device.FriendlyName.IndexOf('(')].Trim();

	public string DeviceName => Device.FriendlyName[(Device.FriendlyName.IndexOf('(') + 1)..^1].Trim();

	[ObservableProperty]
	public partial bool SupportsPerChannelVolume { get; set; }

	[ObservableProperty]
	public partial float Volume { get; set; }

	[ObservableProperty]
	public partial bool IsMuted { get; set; }

	[ObservableProperty]
	public partial float LeftVolume { get; set; }

	[ObservableProperty]
	public partial float RightVolume { get; set; }

	[ObservableProperty]
	public partial List<Format> AvailableFormats { get; set; } = [];

	[ObservableProperty]
	public partial Format? SelectedFormat { get; set; }

	[ObservableProperty]
	public partial List<BufferSize> BufferSizes { get; set; } = [];

	[ObservableProperty]
	public partial BufferSize? SelectedBufferSize { get; set; }

	[ObservableProperty]
	public partial EndpointFormFactor FormFactor { get; set; }

	[ObservableProperty]
	public partial bool IsInput { get; set; }

	public void ApplyState(Endpoint endpoint)
	{
		SupportsPerChannelVolume = endpoint.SupportsPerChannelVolume;
		FormFactor = endpoint.FormFactor;
		IsInput = endpoint.IsInput;
		IsMuted = endpoint.IsMuted;
		Volume = endpoint.Volume;
		LeftVolume = endpoint.LeftVolume;
		RightVolume = endpoint.RightVolume;
		AvailableFormats = endpoint.Formats;
		SelectedFormat = endpoint.Format;
		BufferSizes = endpoint.BufferSizes;
		SelectedBufferSize = endpoint.BufferSize;
	}
}

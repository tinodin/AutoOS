using AutoOS.App.Data.Enums.GPU;
using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.GPU;

namespace AutoOS.App.Data.Models.GPU;

public sealed partial class GpuState(Device device, Gpu gpu) : ObservableObject
{
	public Device Device { get; } = device;

	public Gpu Gpu { get; } = gpu;

	public Gpu CurrentGpu => Gpu with { Ecc = Ecc, GspFirmware = GspFirmware, Hdcp = Hdcp, HdmiDpAudio = HdmiDpAudio };

	public string Codename => Gpu.Codename;
	public string Location => Device.Location;
	public string DriverVersion => Device.DriverVersion;
	public bool HasDriver => Device.HasDriver;
	public bool IsNvidia => Device.VendorId == "10de";
	public bool IsAmd => Device.VendorId == "1002";
	public bool IsIntel => Device.VendorId == "8086";
	public bool IsRtx => IsNvidia && Device.FriendlyName.Contains("RTX");
	public bool HasEccSupport => IsNvidia && (Device.FriendlyName.Contains("RTX 3090") || Device.FriendlyName.Contains("RTX 3090 Ti") || Device.FriendlyName.Contains("RTX 4090"));

	public DriverState DriverState { get; set; } = DriverState.Latest;

	[ObservableProperty]
	public partial string ActionContent { get; set; } = device.HasDriver ? "Check for updates" : "Install";

	[ObservableProperty]
	public partial bool Install { get; set; } = true;

	[ObservableProperty]
	public partial bool Ecc { get; set; } = gpu.Ecc;

	[ObservableProperty]
	public partial bool GspFirmware { get; set; } = gpu.GspFirmware;

	[ObservableProperty]
	public partial bool Hdcp { get; set; } = gpu.Hdcp;

	[ObservableProperty]
	public partial bool HdmiDpAudio { get; set; } = gpu.HdmiDpAudio;
}

namespace AutoOS.Core.Data.Models.Devices;

public sealed partial class Device
{
	public string FriendlyName { get; set; } = string.Empty;
	public string InstanceId { get; init; } = string.Empty;
	public string VendorId { get; init; } = string.Empty;
	public string DeviceId { get; init; } = string.Empty;
	public string Location { get; init; } = string.Empty;
	public string RegistryPath { get; init; } = string.Empty;
	public string DriverVersion { get; set; } = string.Empty;
	public bool HasDriver { get; init; }
	public DeviceCategory Category { get; init; }
	public DeviceState State { get; set; }
}

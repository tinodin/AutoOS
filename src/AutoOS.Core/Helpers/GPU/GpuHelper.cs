using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.GPU;
using AutoOS.Core.Helpers.Devices;

namespace AutoOS.Core.Helpers.GPU;

public static class GpuHelper
{
	public static Gpu GetGpu(Device device)
	{
		string codename = string.Empty;
		string driverVersion = device.DriverVersion;
		bool ecc = false;
		bool gspFirmware = false;
		bool hdcp = false;

		if (device.HasDriver)
		{
			switch (device.VendorId)
			{
				case "10de":
					string[] versionParts = driverVersion.Split('.');
					if (versionParts.Length >= 4)
						driverVersion = string.Concat(versionParts[2].AsSpan()[1..], versionParts[3].AsSpan()[..2], ".", versionParts[3].AsSpan(2, 2));
					(ecc, gspFirmware, hdcp) = NvidiaHelper.GetSettings(device.RegistryPath);
					break;
				case "1002":
					driverVersion = (Microsoft.Win32.Registry.GetValue(device.RegistryPath, "RadeonSoftwareVersion", null)
						?? Microsoft.Win32.Registry.GetValue(device.RegistryPath, "FireproSoftwareVersion", null))?.ToString() ?? driverVersion;
					break;
				case "8086":
					if (PciIds.Lookup(device.VendorId, device.DeviceId) is string intelPciName)
						codename = intelPciName.Split('[')[0].Trim();
					break;
			}
		}
		else if (device.VendorId == "8086" && PciIds.Lookup(device.VendorId, device.DeviceId) is string intelPciName)
			codename = intelPciName.Split('[')[0].Trim();

		bool hdmiDpAudio = !device.HasDriver || DevicesHelper.GetSiblingInstanceIds(device.Location, Constants.Device.SystemClassGuid).All(id => DevicesHelper.GetState(id) == DeviceState.Enabled);

		device.DriverVersion = driverVersion;

		return new Gpu(codename, ecc, gspFirmware, hdcp, hdmiDpAudio);
	}
}

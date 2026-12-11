using System.Runtime.InteropServices;
using AutoOS.Core.Data.Models.Devices;
using Windows.Win32;
using Windows.Win32.Devices.DeviceAndDriverInstallation;
using Windows.Win32.Devices.Properties;
using Windows.Win32.Foundation;
using Windows.Win32.System.Diagnostics.Debug;
using static Windows.Win32.Devices.DeviceAndDriverInstallation.SETUP_DI_GET_CLASS_DEVS_FLAGS;
using static Windows.Win32.Devices.DeviceAndDriverInstallation.SETUP_DI_REGISTRY_PROPERTY;

namespace AutoOS.Core.Helpers.Devices;

public static partial class DevicesHelper
{
	public static List<Device> GetDevices(DeviceCategory category)
	{
		var devices = new List<Device>();

		Guid classGuid = category switch
		{
			DeviceCategory.Gpu => Constants.Device.DisplayClassGuid,
			DeviceCategory.Xhci => Constants.Device.UsbClassGuid,
			DeviceCategory.NetworkAdapter => Constants.Device.NetClassGuid,
			DeviceCategory.HdAudio => Constants.Device.HdAudioClassGuid,
			DeviceCategory.AudioEndpoint => Constants.Device.AudioEndpointClassGuid,
			DeviceCategory.AudioController => Constants.Device.SystemClassGuid,
			_ => throw new ArgumentException("Unknown device category", nameof(category))
		};

		EnumerateClass(classGuid, category, devices);
		if (GetDriverlessBaseClass(category) is not null)
			EnumerateClass(Constants.Device.OthersClassGuid, category, devices);

		return devices;
	}

	public static unsafe IReadOnlyList<string> GetSiblingInstanceIds(string location, Guid classGuid)
	{
		var ids = new List<string>();
		string busDevice = GetBusDevice(location);
		if (string.IsNullOrEmpty(busDevice)) return ids;

		HDEVINFO hDeviceInfo = PInvoke.SetupDiGetClassDevs(&classGuid, null, HWND.Null, SETUP_DI_GET_CLASS_DEVS_FLAGS.DIGCF_PRESENT);
		if (hDeviceInfo.Value == (IntPtr)(-1)) return ids;

		try
		{
			const int MAX_DEVICE_ID_LEN = 256;
			char* pIdBuffer = stackalloc char[MAX_DEVICE_ID_LEN];
			uint index = 0;
			while (true)
			{
				SP_DEVINFO_DATA devData = new() { cbSize = (uint)sizeof(SP_DEVINFO_DATA) };
				if (!PInvoke.SetupDiEnumDeviceInfo(hDeviceInfo, index++, &devData)) break;

				string deviceLocation = GetDeviceRegistryPropertyString(hDeviceInfo, &devData, SPDRP_LOCATION_INFORMATION);
				if (busDevice != GetBusDevice(deviceLocation)) continue;

				uint requiredSize = 0;
				PInvoke.SetupDiGetDeviceInstanceId(hDeviceInfo, &devData, null, 0, &requiredSize);
				if (requiredSize == 0 || requiredSize > MAX_DEVICE_ID_LEN) continue;
				if (!PInvoke.SetupDiGetDeviceInstanceId(hDeviceInfo, &devData, pIdBuffer, MAX_DEVICE_ID_LEN, null)) continue;

				string id = new string(pIdBuffer).TrimEnd('\0');
				if (!string.IsNullOrEmpty(id)) ids.Add(id);
			}
		}
		finally
		{
			PInvoke.SetupDiDestroyDeviceInfoList(hDeviceInfo);
		}

		return ids;
	}

	private static uint? GetDriverlessBaseClass(DeviceCategory category) => category switch
	{
		DeviceCategory.Gpu => 0x03u,
		_ => null
	};

	private static unsafe void EnumerateClass(Guid classGuid, DeviceCategory category, List<Device> devices)
	{
		HDEVINFO deviceInfoSetHandle = PInvoke.SetupDiGetClassDevs(&classGuid, null, HWND.Null, DIGCF_PRESENT);
		if ((IntPtr)deviceInfoSetHandle == (-1)) return;

		try
		{
			const int MAX_DEVICE_ID_LEN = 256;
			char* pIdBuffer = stackalloc char[MAX_DEVICE_ID_LEN];
			Span<byte> pciBuffer = stackalloc byte[4];

			uint index = 0;
			while (true)
			{
				SP_DEVINFO_DATA deviceInfoData = default;
				deviceInfoData.cbSize = (uint)sizeof(SP_DEVINFO_DATA);

				if (!PInvoke.SetupDiEnumDeviceInfo(deviceInfoSetHandle, index++, &deviceInfoData)) break;

				string enumerator = GetDeviceRegistryPropertyString(deviceInfoSetHandle, &deviceInfoData, SPDRP_ENUMERATOR_NAME);
				string service = GetDeviceRegistryPropertyString(deviceInfoSetHandle, &deviceInfoData, SPDRP_SERVICE);

				(uint? BaseClass, uint? SubClass) pciClass = (null, null);
				if (classGuid == Constants.Device.OthersClassGuid || category == DeviceCategory.AudioController)
				{
					uint propertySize;
					DEVPROPTYPE propertyType;
					fixed (byte* pBuffer = pciBuffer)
					{
						DEVPROPKEY baseClassKey = PInvoke.DEVPKEY_PciDevice_BaseClass;
						uint? baseClass = PInvoke.SetupDiGetDeviceProperty(deviceInfoSetHandle, &deviceInfoData, &baseClassKey, &propertyType, pBuffer, (uint)pciBuffer.Length, &propertySize, 0) && propertySize == 4
							? BitConverter.ToUInt32(pciBuffer)
							: null;

						DEVPROPKEY subClassKey = PInvoke.DEVPKEY_PciDevice_SubClass;
						uint? subClass = PInvoke.SetupDiGetDeviceProperty(deviceInfoSetHandle, &deviceInfoData, &subClassKey, &propertyType, pBuffer, (uint)pciBuffer.Length, &propertySize, 0) && propertySize == 4
							? BitConverter.ToUInt32(pciBuffer)
							: null;

						pciClass = (baseClass, subClass);
					}
				}

				if (classGuid == Constants.Device.OthersClassGuid)
				{
					if (!string.Equals(enumerator, "PCI", StringComparison.OrdinalIgnoreCase)) continue;
					if (pciClass.BaseClass != GetDriverlessBaseClass(category)) continue;
				}
				else if (category == DeviceCategory.Gpu)
				{
					if (!string.Equals(enumerator, "PCI", StringComparison.OrdinalIgnoreCase)) continue;
				}
				else if (category == DeviceCategory.Xhci)
				{
					if (!string.Equals(service, "USBXHCI", StringComparison.OrdinalIgnoreCase)) continue;
				}
				else if (category == DeviceCategory.AudioController)
				{
					if (pciClass.BaseClass != 0x04 || pciClass.SubClass != 0x03) continue;
				}
				else if (category == DeviceCategory.NetworkAdapter)
				{
					if (!string.Equals(enumerator, "PCI", StringComparison.OrdinalIgnoreCase) &&
						!string.Equals(enumerator, "USB", StringComparison.OrdinalIgnoreCase)) continue;
				}

				string pnpDeviceId = string.Empty;
				uint requiredSize = 0;
				PInvoke.SetupDiGetDeviceInstanceId(deviceInfoSetHandle, &deviceInfoData, null, 0, &requiredSize);
				if (requiredSize > 0)
				{
					if (requiredSize <= MAX_DEVICE_ID_LEN)
					{
						if (PInvoke.SetupDiGetDeviceInstanceId(deviceInfoSetHandle, &deviceInfoData, pIdBuffer, MAX_DEVICE_ID_LEN, null))
							pnpDeviceId = new string(pIdBuffer).TrimEnd('\0');
					}
					else
					{
						char[] heapBuffer = new char[requiredSize];
						fixed (char* pHeap = heapBuffer)
							if (PInvoke.SetupDiGetDeviceInstanceId(deviceInfoSetHandle, &deviceInfoData, pHeap, requiredSize, null))
								pnpDeviceId = new string(pHeap).TrimEnd('\0');
					}
				}

				if (string.IsNullOrEmpty(pnpDeviceId)) continue;

				string vendorId = string.Empty;
				string deviceId = string.Empty;

				if (pnpDeviceId.Contains("VEN_"))
					vendorId = pnpDeviceId.Substring(pnpDeviceId.IndexOf("VEN_") + 4, 4).ToLowerInvariant();
				else if (pnpDeviceId.Contains("VID_"))
					vendorId = pnpDeviceId.Substring(pnpDeviceId.IndexOf("VID_") + 4, 4).ToLowerInvariant();

				if (pnpDeviceId.Contains("DEV_"))
					deviceId = pnpDeviceId.Substring(pnpDeviceId.IndexOf("DEV_") + 4, 4).ToLowerInvariant();
				else if (pnpDeviceId.Contains("PID_"))
					deviceId = pnpDeviceId.Substring(pnpDeviceId.IndexOf("PID_") + 4, 4).ToLowerInvariant();

				if (category == DeviceCategory.Gpu && PciIds.Lookup(vendorId, deviceId) == null) continue;

				string registryPath = $@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Class\{GetDeviceRegistryPropertyString(deviceInfoSetHandle, &deviceInfoData, SPDRP_DRIVER)}";

				string? driverVersion = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(registryPath["HKEY_LOCAL_MACHINE\\".Length..])?.GetValue("DriverVersion")?.ToString();

				bool hasDriver = !string.IsNullOrEmpty(service)
					&& !string.Equals(service, "BasicDisplay", StringComparison.OrdinalIgnoreCase)
					&& !string.Equals(service, "BasicRender", StringComparison.OrdinalIgnoreCase);

				if (classGuid == Constants.Device.OthersClassGuid && !string.IsNullOrEmpty(driverVersion)) continue;

				if (hasDriver == false)
					driverVersion = "N/A";

				string friendlyName = GetDeviceRegistryPropertyString(deviceInfoSetHandle, &deviceInfoData, SPDRP_FRIENDLYNAME);
				if (string.IsNullOrWhiteSpace(friendlyName))
					friendlyName = GetDeviceRegistryPropertyString(deviceInfoSetHandle, &deviceInfoData, SPDRP_DEVICEDESC);

				string location = GetBusDevice(GetDeviceRegistryPropertyString(deviceInfoSetHandle, &deviceInfoData, SPDRP_LOCATION_INFORMATION));

				if (category == DeviceCategory.Gpu && !hasDriver && PciIds.Lookup(vendorId, deviceId) is string pciName)
				{
					string gpuName = pciName.Split('[', ']') is { Length: > 1 } parts ? parts[1].Trim() : pciName;
					friendlyName = vendorId switch
					{
						"10de" => "NVIDIA " + gpuName,
						"1002" => "AMD " + gpuName,
						"8086" => "Intel " + gpuName,
						_ => gpuName
					};
				}

				DeviceState state = GetState(pnpDeviceId);
				if (state == DeviceState.Disabled) continue;

				devices.Add(new Device
				{
					FriendlyName = friendlyName,
					InstanceId = pnpDeviceId,
					VendorId = vendorId,
					DeviceId = deviceId,
					Location = location,
					RegistryPath = registryPath,
					DriverVersion = driverVersion ?? string.Empty,
					HasDriver = hasDriver,
					Category = category,
					State = state
				});
			}
		}
		finally
		{
			PInvoke.SetupDiDestroyDeviceInfoList(deviceInfoSetHandle);
		}
	}

	public static DeviceState GetState(string instanceId)
	{
		unsafe
		{
			fixed (char* pId = instanceId)
			{
				if (PInvoke.CM_Locate_DevNode(out uint devInst, pId, CM_LOCATE_DEVNODE_FLAGS.CM_LOCATE_DEVNODE_NORMAL) == CONFIGRET.CR_SUCCESS)
				{
					if (PInvoke.CM_Get_DevNode_Status(out CM_DEVNODE_STATUS_FLAGS status, out CM_PROB prob, devInst, 0) == CONFIGRET.CR_SUCCESS)
					{
						if ((status & CM_DEVNODE_STATUS_FLAGS.DN_STARTED) != 0)
							return DeviceState.Enabled;

						if (prob == CM_PROB.CM_PROB_DISABLED)
							return DeviceState.Disabled;

						if ((status & CM_DEVNODE_STATUS_FLAGS.DN_HAS_PROBLEM) != 0)
							return DeviceState.Error;

						return DeviceState.Disabled;
					}
				}
			}
		}
		return DeviceState.Error;
	}

	public static unsafe void SetState(string instanceId, bool enable)
	{
		using SetupDiDestroyDeviceInfoListSafeHandle hDevInfo = PInvoke.SetupDiCreateDeviceInfoList(null, default);
		if (hDevInfo.IsInvalid) return;

		SP_DEVINFO_DATA devData = new() { cbSize = (uint)sizeof(SP_DEVINFO_DATA) };

		if (!PInvoke.SetupDiOpenDeviceInfo(hDevInfo, instanceId, HWND.Null, 0, ref devData))
			return;

		var changeParams = new SP_PROPCHANGE_PARAMS
		{
			ClassInstallHeader = new()
			{
				cbSize = (uint)sizeof(SP_CLASSINSTALL_HEADER),
				InstallFunction = DI_FUNCTION.DIF_PROPERTYCHANGE
			},
			StateChange = enable ? SETUP_DI_STATE_CHANGE.DICS_ENABLE : SETUP_DI_STATE_CHANGE.DICS_DISABLE,
			Scope = SETUP_DI_PROPERTY_CHANGE_SCOPE.DICS_FLAG_GLOBAL,
			HwProfile = 0
		};

		var hDev = (HDEVINFO)hDevInfo.DangerousGetHandle();

		if (PInvoke.SetupDiSetClassInstallParams(hDev, &devData, (SP_CLASSINSTALL_HEADER*)&changeParams, (uint)sizeof(SP_PROPCHANGE_PARAMS)))
			PInvoke.SetupDiCallClassInstaller(DI_FUNCTION.DIF_PROPERTYCHANGE, hDev, &devData);
	}

	public static unsafe bool Restart(Device device)
	{
		using SetupDiDestroyDeviceInfoListSafeHandle hDevInfo = PInvoke.SetupDiCreateDeviceInfoList(null, default);
		if (hDevInfo.IsInvalid) return false;

		SP_DEVINFO_DATA devData = new() { cbSize = (uint)sizeof(SP_DEVINFO_DATA) };

		if (!PInvoke.SetupDiOpenDeviceInfo(hDevInfo, device.InstanceId, HWND.Null, 0, ref devData))
			return false;

		var changeParams = new SP_PROPCHANGE_PARAMS
		{
			ClassInstallHeader = new()
			{
				cbSize = (uint)sizeof(SP_CLASSINSTALL_HEADER),
				InstallFunction = DI_FUNCTION.DIF_PROPERTYCHANGE
			},
			StateChange = SETUP_DI_STATE_CHANGE.DICS_PROPCHANGE,
			Scope = SETUP_DI_PROPERTY_CHANGE_SCOPE.DICS_FLAG_CONFIGSPECIFIC
		};

		var hDev = (HDEVINFO)hDevInfo.DangerousGetHandle();

		if (PInvoke.SetupDiSetClassInstallParams(hDev, &devData, (SP_CLASSINSTALL_HEADER*)&changeParams, (uint)sizeof(SP_PROPCHANGE_PARAMS)))
			return PInvoke.SetupDiCallClassInstaller(DI_FUNCTION.DIF_PROPERTYCHANGE, hDev, &devData);

		return false;
	}

	internal static unsafe string GetDeviceRegistryPropertyString(HDEVINFO deviceInfoSet, SP_DEVINFO_DATA* deviceInfoData, SETUP_DI_REGISTRY_PROPERTY property)
	{
		uint requiredSize = 0;
		uint regType;

		PInvoke.SetupDiGetDeviceRegistryProperty(deviceInfoSet, deviceInfoData, property, &regType, null, 0, &requiredSize);

		if (requiredSize == 0) return string.Empty;

		Span<byte> buffer = requiredSize <= 512 ? stackalloc byte[(int)requiredSize] : new byte[requiredSize];
		fixed (byte* pBuffer = buffer)
		{
			if (PInvoke.SetupDiGetDeviceRegistryProperty(deviceInfoSet, deviceInfoData, property, &regType, pBuffer, (uint)buffer.Length, null))
			{
				return System.Text.Encoding.Unicode.GetString(buffer).TrimEnd('\0');
			}
		}
		return string.Empty;
	}

	internal static string GetBusDevice(string location)
	{
		int functionIndex = location.IndexOf(", function", StringComparison.OrdinalIgnoreCase);
		return functionIndex > -1 ? location[..functionIndex] : location;
	}

	internal static unsafe ulong? GetBaseAddress(string instanceId)
	{
		fixed (char* pId = instanceId)
		{
			if (PInvoke.CM_Locate_DevNode(out uint devInst, pId, CM_LOCATE_DEVNODE_FLAGS.CM_LOCATE_DEVNODE_NORMAL) != CONFIGRET.CR_SUCCESS)
				return null;

			if (PInvoke.CM_Get_First_Log_Conf(out nuint logConf, devInst, CM_LOG_CONF.ALLOC_LOG_CONF) != CONFIGRET.CR_SUCCESS && PInvoke.CM_Get_First_Log_Conf(out logConf, devInst, CM_LOG_CONF.BOOT_LOG_CONF) != CONFIGRET.CR_SUCCESS)
				return null;

			try
			{
				nuint resDes = 0;
				nuint currentHandle = logConf;
				bool isFirst = true;
				uint resType = 0;

				while (true)
				{
					CONFIGRET result = PInvoke.CM_Get_Next_Res_Des(out nuint nextResDes, currentHandle, 0, out CM_RESTYPE outResType, 0);
					if (result != CONFIGRET.CR_SUCCESS)
						break;

					if (!isFirst && resDes != 0)
						PInvoke.CM_Free_Res_Des_Handle(resDes);

					resType = (uint)outResType;
					resDes = nextResDes;
					isFirst = false;
					currentHandle = resDes;

					if (resType == (uint)CM_RESTYPE.ResType_Mem || resType == (uint)CM_RESTYPE.ResType_MemLarge)
					{
						uint dataSize;
						if (PInvoke.CM_Get_Res_Des_Data_Size(&dataSize, resDes, 0) == CONFIGRET.CR_SUCCESS && dataSize >= 24)
						{
							byte[] data = new byte[dataSize];
							fixed (byte* pData = data)
							{
								if (PInvoke.CM_Get_Res_Des_Data(resDes, pData, dataSize, 0) == CONFIGRET.CR_SUCCESS)
								{
									ulong addr = BitConverter.ToUInt64(data, 8);
									PInvoke.CM_Free_Res_Des_Handle(resDes);
									return addr;
								}
							}
						}
					}
				}

				if (resDes != 0)
					PInvoke.CM_Free_Res_Des_Handle(resDes);
			}
			finally
			{
				PInvoke.CM_Free_Log_Conf_Handle(logConf);
			}
		}
		return null;
	}

	public static unsafe string GetDeviceProblemStatus(string instanceId)
	{
		fixed (char* pId = instanceId)
		{
			if (PInvoke.CM_Locate_DevNode(out uint devInst, pId, CM_LOCATE_DEVNODE_FLAGS.CM_LOCATE_DEVNODE_NORMAL) != CONFIGRET.CR_SUCCESS)
				return "Unknown error";

			string? problemText = null;
			Span<byte> buffer = stackalloc byte[4];
			uint bufferSize = 4;
			DEVPROPKEY problemCodeKey = PInvoke.DEVPKEY_Device_ProblemCode;
			if (PInvoke.CM_Get_DevNode_Property(devInst, problemCodeKey, out _, buffer, ref bufferSize, 0) == CONFIGRET.CR_SUCCESS && bufferSize == 4)
			{
				uint problemCode = BitConverter.ToUInt32(buffer);
				uint length = DeviceProblemTextW(0, devInst, problemCode, null, 0);
				if (length > 0)
				{
					Span<char> text = length < 1024 ? stackalloc char[(int)length + 1] : new char[length + 1];
					fixed (char* pText = text)
					{
						if (DeviceProblemTextW(0, devInst, problemCode, pText, (uint)text.Length) > 0 && pText[0] != '\0')
							problemText = new string(pText).Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\r', '\n');
					}
				}

				problemText ??= $"Code {problemCode}";
			}

			string? statusText = null;
			bufferSize = 4;
			DEVPROPKEY problemStatusKey = PInvoke.DEVPKEY_Device_ProblemStatus;
			if (PInvoke.CM_Get_DevNode_Property(devInst, problemStatusKey, out DEVPROPTYPE propertyType, buffer, ref bufferSize, 0) == CONFIGRET.CR_SUCCESS && bufferSize == 4 && propertyType == DEVPROPTYPE.DEVPROP_TYPE_NTSTATUS)
			{
				uint statusCode = BitConverter.ToUInt32(buffer);
				if (statusCode != 0)
				{
					using FreeLibrarySafeHandle ntdll = PInvoke.GetModuleHandle("ntdll.dll");
					if (!ntdll.IsInvalid)
					{
						Span<char> message = stackalloc char[1024];
						fixed (char* pMessage = message)
						{
							uint chars = PInvoke.FormatMessage(
								FORMAT_MESSAGE_OPTIONS.FORMAT_MESSAGE_FROM_HMODULE | FORMAT_MESSAGE_OPTIONS.FORMAT_MESSAGE_IGNORE_INSERTS,
								(void*)ntdll.DangerousGetHandle(),
								statusCode,
								0,
								new PWSTR(pMessage),
								(uint)message.Length,
								null);
							if (chars > 0)
								statusText = new string(pMessage, 0, (int)chars).Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\r', '\n', ' ');
						}
					}
				}
			}

			if (!string.IsNullOrWhiteSpace(problemText) && !string.IsNullOrWhiteSpace(statusText))
				return $"{problemText}\n\n{statusText}";

			return problemText ?? statusText ?? "Unknown error";
		}
	}

	[LibraryImport("devmgr.dll")]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static unsafe partial uint DeviceProblemTextW(nint hMachine, uint dnDevInst, uint uProblemId, char* pszString, uint uMaxString);
}

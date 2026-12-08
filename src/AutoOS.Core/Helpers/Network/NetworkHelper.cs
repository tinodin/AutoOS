using System.Text;
using AutoOS.Core.Data.Enums.Network;
using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.Network;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.NetworkManagement.IpHelper;
using Windows.Win32.NetworkManagement.Ndis;

namespace AutoOS.Core.Helpers.Network;

public static partial class NetworkHelper
{
	public static Adapter GetAdapter(Device device)
		=> new(GetActive(device.InstanceId), GetNetworkType(device), GetDriverType(device), GetSettings(device));

	public static AdapterType GetNetworkType(Device device)
	{
		using RegistryKey? classKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(device.RegistryPath["HKEY_LOCAL_MACHINE\\".Length..]);
		return classKey?.GetValue("*PhysicalMediaType")?.ToString() switch
		{
			"9" => AdapterType.WiFi,
			"14" => AdapterType.Ethernet,
			_ => AdapterType.Virtual
		};
	}

	public static unsafe bool GetActive(string instanceId)
	{
		const uint IF_TYPE_SOFTWARE_LOOPBACK = 24;

		if (PInvoke.GetIfTable2(out MIB_IF_TABLE2* table) != WIN32_ERROR.ERROR_SUCCESS || table == null)
			return false;

		try
		{
			for (uint i = 0; i < table->NumEntries; i++)
			{
				ref MIB_IF_ROW2 row = ref table->Table[(int)i];
				if (row.Type == IF_TYPE_SOFTWARE_LOOPBACK || row.OperStatus != IF_OPER_STATUS.IfOperStatusUp)
					continue;

				string guid = row.InterfaceGuid.ToString("B");
				using RegistryKey? netKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Control\NETWORK\{{4D36E972-E325-11CE-BFC1-08002BE10318}}\{guid}\Connection");
				if (string.Equals(netKey?.GetValue("PnpInstanceID")?.ToString(), instanceId, StringComparison.OrdinalIgnoreCase))
					return true;
			}
		}
		finally
		{
			PInvoke.FreeMibTable(table);
		}

		return false;
	}

	public static DriverType GetDriverType(Device device)
	{
		using RegistryKey? classKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(device.RegistryPath["HKEY_LOCAL_MACHINE\\".Length..]);
		using RegistryKey? ndiKey = classKey?.OpenSubKey("Ndi");
		string? serviceName = ndiKey?.GetValue("Service")?.ToString()?.TrimEnd('.');
		if (string.IsNullOrEmpty(serviceName))
			return DriverType.NDIS;

		using RegistryKey? serviceKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{serviceName}");
		if (serviceKey?.GetValue("ImagePath") is not string imagePath)
			return DriverType.NDIS;

		string systemRoot = Environment.GetEnvironmentVariable("SystemRoot")!;
		string resolved = Environment.ExpandEnvironmentVariables(imagePath.StartsWith(@"\??") ? imagePath[4..] : imagePath);

		resolved = resolved.StartsWith(@"\SystemRoot", StringComparison.OrdinalIgnoreCase)
			? resolved.Replace(@"\SystemRoot", systemRoot, StringComparison.OrdinalIgnoreCase)
			: resolved.StartsWith("System32", StringComparison.OrdinalIgnoreCase)
				? Path.Combine(systemRoot, resolved)
				: resolved;

		return File.Exists(resolved) && Encoding.ASCII.GetString(File.ReadAllBytes(resolved)).Contains("NetAdapter", StringComparison.OrdinalIgnoreCase)
			? DriverType.NetAdapterCx
			: DriverType.NDIS;
	}

	public static List<Setting> GetSettings(Device device)
	{
		var settings = new List<Setting>();
		if (string.IsNullOrEmpty(device.RegistryPath))
			return settings;

		using RegistryKey? deviceKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(device.RegistryPath["HKEY_LOCAL_MACHINE\\".Length..]);
		if (deviceKey == null)
			return settings;

		using RegistryKey? paramsKey = deviceKey.OpenSubKey(@"Ndi\Params");
		if (paramsKey == null)
			return settings;

		foreach (string paramKeyName in paramsKey.GetSubKeyNames())
		{
			using RegistryKey? paramKey = paramsKey.OpenSubKey(paramKeyName);
			if (paramKey == null)
				continue;

			SettingType type = paramKey.GetValue("type")?.ToString()?.ToLowerInvariant() switch
			{
				"dword" => SettingType.Dword,
				"int" => SettingType.Int,
				"edit" => SettingType.Edit,
				_ => SettingType.Enum
			};

			bool isEdit = type == SettingType.Edit;
			string? desc = paramKey.GetValue("ParamDesc")?.ToString();
			string? upperCase = paramKey.GetValue("UpperCase")?.ToString();
			string? optional = paramKey.GetValue("Optional")?.ToString();
			var setting = new Setting
			{
				Key = paramKeyName,
				Name = string.IsNullOrWhiteSpace(desc) ? paramKeyName : desc,
				Value = deviceKey.GetValue(paramKeyName)?.ToString() ?? string.Empty,
				Default = paramKey.GetValue("default")?.ToString() ?? string.Empty,
				Type = type,
				Base = int.TryParse(paramKey.GetValue("base")?.ToString(), out int numberBase) && numberBase == 16 ? 16 : 10,
				Min = int.TryParse(paramKey.GetValue("min")?.ToString(), out int min) ? min : null,
				Max = int.TryParse(paramKey.GetValue("max")?.ToString(), out int max) ? max : null,
				Step = int.TryParse(paramKey.GetValue("step")?.ToString(), out int step) ? step : null,
				LimitText = isEdit && int.TryParse(paramKey.GetValue("LimitText")?.ToString(), out int limitText) ? limitText : null,
				UpperCase = isEdit && (upperCase == "1" || string.Equals(upperCase, "true", StringComparison.OrdinalIgnoreCase)),
				Optional = isEdit && (optional == "1" || string.Equals(optional, "true", StringComparison.OrdinalIgnoreCase))
			};

			if (type == SettingType.Enum)
			{
				using RegistryKey? enumKey = paramKey.OpenSubKey("Enum");
				if (enumKey != null)
				{
					foreach (string valueName in enumKey.GetValueNames())
					{
						setting.Options.Add(new Option
						{
							Value = valueName,
							Name = enumKey.GetValue(valueName)?.ToString() ?? valueName
						});
					}
				}

				if (setting.Options.Count == 0)
					continue;
			}

			settings.Add(setting);
		}

		foreach (Recommendation recommendation in Recommendations.Rules.Where(recommendation => recommendation.Type == GetNetworkType(device)))
		{
			if (recommendation.Condition != null && !recommendation.Condition(settings))
				continue;

			Setting? setting = settings.FirstOrDefault(setting => setting.Name == recommendation.Name);
			Option? option = setting?.Options.FirstOrDefault(option => option.Name == recommendation.Recommended);
			if (setting != null && option != null)
				setting.Recommended = option.Value;
		}

		return settings;
	}

	public static void SetSettings(Device device, IEnumerable<(string Key, string Value)> settings)
	{
		using RegistryKey deviceKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(device.RegistryPath["HKEY_LOCAL_MACHINE\\".Length..], true)!;
		foreach ((string key, string value) in settings)
			deviceKey.SetValue(key, value, RegistryValueKind.String);
	}

	public static List<(string Key, string Value)> Optimize(Device device)
	{
		List<Setting> settings = GetSettings(device);
		var changes = settings
			.Where(setting => !string.IsNullOrEmpty(setting.Recommended) && !string.Equals(setting.Value.Trim(), setting.Recommended.Trim(), StringComparison.OrdinalIgnoreCase))
			.Select(setting => (setting.Key, setting.Recommended))
			.ToList();
		if (changes.Count > 0)
			SetSettings(device, changes);

		return changes;
	}

	public static IReadOnlyList<int> GetMaxRssQueueCount(Device device)
	{
		using RegistryKey? classKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(device.RegistryPath["HKEY_LOCAL_MACHINE\\".Length..]);
		using RegistryKey? enumKey = classKey?.OpenSubKey(@"Ndi\Params\*NumRSSQueues\Enum");
		if (enumKey != null)
		{
			int[] counts = [.. enumKey.GetValueNames()
				.Select(name => int.TryParse(name, out int value) ? value : 0)
				.Where(value => value > 0)];
			if (counts.Length > 0)
				return counts;
		}

		return new[] { 1, 2, 4 };
	}
}

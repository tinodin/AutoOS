using System.Text.Json.Nodes;
using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Helpers.Devices;
using AutoOS.Core.Helpers.ReadWrite;
using Windows.Storage;

namespace AutoOS.Core.Helpers.Xhci;

public static class XhciHelper
{
	public static bool GetInterruptModerationState(Device device, ReadWriteHelper? sharedHw = null)
	{
		using ReadWriteHelper? localHw = sharedHw == null ? new ReadWriteHelper() : null;
		ReadWriteHelper? hw = sharedHw ?? localHw;

		if (!TryGetRuntimeOffset(hw, device, out ulong runtime, out int max)) return false;

		for (int i = 0; i < max; i++)
		{
			if (!hw!.ReadMemory32(runtime + 0x24 + (0x20 * (ulong)i), out uint moderation)) return false;
			if (moderation != 0) return true;
		}

		return false;
	}

	public static void SetInterruptModerationState(Device device, bool enable)
	{
		using var hw = new ReadWriteHelper();

		if (!TryGetRuntimeOffset(hw, device, out ulong runtime, out int max)) return;

		string? json = ApplicationData.Current.LocalSettings.Values["XHCIs"]?.ToString();
		JsonArray? array = !string.IsNullOrEmpty(json) ? (JsonNode.Parse(json)?.AsArray() ?? []) : [];

		JsonObject? obj = array.OfType<JsonObject>().FirstOrDefault(o => o["PnpDeviceId"]?.ToString() == device.InstanceId);
		if (obj == null)
		{
			obj = new JsonObject { ["PnpDeviceId"] = device.InstanceId };
			array.Add((JsonNode)obj);
		}

		obj["IsActive"] = enable;
		ApplicationData.Current.LocalSettings.Values["XHCIs"] = array.ToJsonString();

		if (enable)
		{
			JsonObject intervals = (obj["Intervals"]?.AsObject()) ?? throw new Exception("No saved intervals found.");
			foreach (KeyValuePair<string, JsonNode?> kvp in intervals)
				if (ulong.TryParse(kvp.Key, out ulong addr) && uint.TryParse(kvp.Value?.ToString(), out uint val))
					hw.WriteMemory32(addr, val);
		}
		else
		{
			SaveInterruptModerationState(device, hw);
			for (int i = 0; i < max; i++)
				hw.WriteMemory32(runtime + 0x24 + (0x20 * (ulong)i), 0);
		}
	}

	public static void SaveInterruptModerationState(Device device, ReadWriteHelper? sharedHw = null)
	{
		using ReadWriteHelper? localHw = sharedHw == null ? new ReadWriteHelper() : null;
		ReadWriteHelper? hw = sharedHw ?? localHw;

		if (!GetInterruptModerationState(device, hw)) return;
		if (!TryGetRuntimeOffset(hw, device, out ulong runtime, out int max)) return;

		var intervals = new JsonObject();
		for (int i = 0; i < max; i++)
		{
			ulong addr = runtime + 0x24 + (0x20 * (ulong)i);
			if (!hw!.ReadMemory32(addr, out uint val)) return;
			intervals[addr.ToString()] = val;
		}

		string? json = ApplicationData.Current.LocalSettings.Values["XHCIs"]?.ToString();
		JsonArray? array = !string.IsNullOrEmpty(json) ? (JsonNode.Parse(json)?.AsArray() ?? []) : [];

		JsonObject? obj = array.OfType<JsonObject>().FirstOrDefault(o => o["PnpDeviceId"]?.ToString() == device.InstanceId);
		if (obj == null)
		{
			obj = new JsonObject { ["PnpDeviceId"] = device.InstanceId };
			array.Add((JsonNode)obj);
		}

		obj["Intervals"] = intervals;
		ApplicationData.Current.LocalSettings.Values["XHCIs"] = array.ToJsonString();
	}

	private static bool TryGetRuntimeOffset(ReadWriteHelper? hw, Device device, out ulong runtime, out int max)
	{
		runtime = 0;
		max = 0;

		if (hw is null) return false;

		ulong? baseAddress = DevicesHelper.GetBaseAddress(device.InstanceId);
		if (baseAddress is null || baseAddress == 0) return false;

		if (!hw.ReadMemory32(baseAddress.Value + 0x18, out uint rtsoff)) return false;
		if (rtsoff == 0xFFFFFFFF || rtsoff == 0) return false;

		runtime = baseAddress.Value + (rtsoff & ~0x1Fu);

		if (!hw.ReadMemory32(baseAddress.Value + 0x04, out uint hcs1)) return false;
		if (hcs1 == 0xFFFFFFFF) return false;

		max = (int)((hcs1 >> 8) & 0x7FF);
		return max <= 128;
	}
}

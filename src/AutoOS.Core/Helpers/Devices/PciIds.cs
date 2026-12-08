namespace AutoOS.Core.Helpers.Devices;

public static partial class PciIds
{
	private static readonly Dictionary<string, (string Vendor, Dictionary<string, string> Devices)> database = Load();

	public static string? Lookup(string vendorId, string deviceId)
	{
		if (database.TryGetValue(vendorId.ToLowerInvariant(), out (string Vendor, Dictionary<string, string> Devices) vendor) && vendor.Devices.TryGetValue(deviceId.ToLowerInvariant(), out string? name))
			return name;

		return null;
	}

	private static Dictionary<string, (string Vendor, Dictionary<string, string> Devices)> Load()
	{
		string pciPath = Path.Combine(AppContext.BaseDirectory, "pci.ids");

		var db = new Dictionary<string, (string Vendor, Dictionary<string, string> Devices)>(StringComparer.OrdinalIgnoreCase);
		string currentVendor = null!;

		foreach (string line in File.ReadLines(pciPath))
		{
			if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
				continue;
			if (!char.IsWhiteSpace(line[0]))
			{
				string[] parts = line.Split(' ', 2);
				if (parts.Length < 2)
					continue;
				currentVendor = parts[0].ToLowerInvariant();
				db[currentVendor] = (parts[1].Trim(), new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
			}
			else if (line.StartsWith('\t') && currentVendor != null)
			{
				string[] parts = line.Trim().Split(' ', 2);
				if (parts.Length < 2)
					continue;
				db[currentVendor].Devices[parts[0].ToLowerInvariant()] = parts[1].Trim();
			}
		}

		return db;
	}
}

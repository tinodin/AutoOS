namespace AutoOS.Core.Data.Models.Network;

public sealed record Adapter(
	bool IsActive,
	AdapterType Type,
	DriverType DriverType,
	List<Setting> Settings);

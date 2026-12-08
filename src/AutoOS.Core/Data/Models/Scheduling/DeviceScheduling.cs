namespace AutoOS.Core.Data.Models.Scheduling;

public sealed record DeviceScheduling(
	Settings Settings,
	Capabilities Capabilities,
	Settings? Optimized);

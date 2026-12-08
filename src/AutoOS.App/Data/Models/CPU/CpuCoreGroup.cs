namespace AutoOS.App.Data.Models.CPU;

public sealed class CpuCoreGroup
{
	public required string Name { get; init; }
	public required List<CpuCoreItem> Cores { get; init; }
}

namespace AutoOS.Core.Data.Models.CPU;

public sealed class CpuArchitecture
{
	public CpuVendor Vendor { get; set; }
	public uint Family { get; set; }
	public uint Model { get; set; }
	public uint Stepping { get; set; }
	public uint DisplayFamily { get; set; }
	public uint DisplayModel { get; set; }
	public string DisplayName { get; set; } = string.Empty;
	public string ArchitectureName { get; set; } = string.Empty;
}

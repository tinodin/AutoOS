namespace AutoOS.Core.Data.Models.CPU;

public sealed partial class CpuThread
{
	public uint CpuId { get; set; }
	public string Name { get; set; } = string.Empty;
	public ulong BitMask { get; set; }
}

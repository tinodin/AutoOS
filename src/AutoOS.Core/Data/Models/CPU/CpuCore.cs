namespace AutoOS.Core.Data.Models.CPU;

public sealed partial class CpuCore
{
	public byte CoreIndex { get; set; }
	public string Name { get; set; } = string.Empty;
	public List<CpuThread> Threads { get; set; } = [];
}

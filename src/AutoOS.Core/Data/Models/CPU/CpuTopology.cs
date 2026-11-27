namespace AutoOS.Core.Data.Models.CPU;

public sealed class CpuTopology
{
	public bool HyperThreading { get; set; }
	public int CoreCount { get; set; }
	public int MaxThreadsPerCore { get; set; }
	public bool NumaNode { get; set; }
	public bool LastLevelCache { get; set; }
	public bool EfficiencyClass { get; set; }
	public List<CpuSet> CpuSets { get; set; } = [];
	public List<CpuCore> PCores { get; set; } = [];
	public List<CpuCore> ECores { get; set; } = [];
}

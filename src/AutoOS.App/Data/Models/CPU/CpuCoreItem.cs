using AutoOS.Core.Data.Models.CPU;

namespace AutoOS.App.Data.Models.CPU;

public sealed class CpuCoreItem(CpuCore core)
{
	public CpuCore Core { get; } = core;
	public byte CoreIndex => Core.CoreIndex;
	public string Name => Core.Name;
	public List<CpuThreadItem> Threads { get; } = [.. core.Threads.Select(thread => new CpuThreadItem(thread))];
}

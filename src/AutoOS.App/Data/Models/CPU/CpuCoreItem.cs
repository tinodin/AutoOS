using AutoOS.Core.Data.Models.CPU;

namespace AutoOS.App.Data.Models.CPU;

public sealed class CpuCoreItem
{
	private readonly CpuCore _core;

	public CpuCoreItem(CpuCore core)
	{
		_core = core;
		Threads = [.. core.Threads.Select(thread => new CpuThreadItem(thread))];
		foreach (CpuThreadItem thread in Threads)
			thread.CoreThreads = Threads;
	}

	public string Name => _core.Name;
	public List<CpuThreadItem> Threads { get; }
	public string Title => Threads.Select(thread => thread.CppcRating?.Rank).Min() is { } rank ? $"{Name} (#{rank})" : Name;
}

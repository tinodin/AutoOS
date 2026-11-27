using AutoOS.Core.Data.Models.CPU;

namespace AutoOS.App.Data.Models.CPU;

public sealed partial class CpuThreadItem(CpuThread thread) : ObservableObject
{
	public CpuThread Thread { get; } = thread;
	public uint CpuId => Thread.CpuId;
	public string Name => Thread.Name;
	public ulong BitMask => Thread.BitMask;

	[ObservableProperty]
	public partial bool IsSelected { get; set; }
}

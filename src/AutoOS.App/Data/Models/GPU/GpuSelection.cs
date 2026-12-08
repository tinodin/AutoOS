using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.GPU;

namespace AutoOS.App.Data.Models.GPU;

public sealed class GpuSelection
{
	public Device Device { get; set; } = null!;
	public Gpu Gpu { get; set; } = null!;
	public bool Install { get; set; } = true;
}

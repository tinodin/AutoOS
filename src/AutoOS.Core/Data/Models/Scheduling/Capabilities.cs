namespace AutoOS.Core.Data.Models.Scheduling;

public sealed record Capabilities(
	bool SupportsInterrupts,
	bool SupportsMsiX,
	uint MaxMsiLimit);

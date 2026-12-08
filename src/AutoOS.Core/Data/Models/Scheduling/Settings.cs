using AutoOS.Core.Data.Enums.Scheduling;

namespace AutoOS.Core.Data.Models.Scheduling;

public sealed record Settings(
	Msi MsiMode,
	uint MsiLimit,
	InterruptPriority InterruptPriority,
	InterruptPolicy InterruptPolicy,
	ulong AssignmentSetOverride);

namespace AutoOS.Core.Data.Enums.Scheduling;

public enum InterruptPolicy
{
	MachineDefault = 0,
	AllCloseProcessors = 1,
	OneCloseProcessor = 2,
	AllProcessorsInMachine = 3,
	SpecifiedProcessors = 4,
	SpreadMessagesAcrossAllProcessors = 5
}

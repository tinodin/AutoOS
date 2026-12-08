using AutoOS.Core.Data.Enums.Scheduling;
using AutoOS.Core.Data.Models.Scheduling;

namespace AutoOS.App.Data.Models.Scheduling;

public static class SchedulingSettings
{
	public static IReadOnlyList<Option> MsiOptions { get; } = new Option[]
	{
		new() { Value = (uint)Msi.Off, Name = "Off" },
		new() { Value = (uint)Msi.On, Name = "On (MSI)" }
	};

	public static IReadOnlyList<Option> MsiXOptions { get; } = new Option[]
	{
		new() { Value = (uint)Msi.Off, Name = "Off" },
		new() { Value = (uint)Msi.On, Name = "On (MSI • MSI-X)" }
	};

	public static IReadOnlyList<Option> InterruptPriorityOptions { get; } = new Option[]
	{
		new() { Value = (uint)InterruptPriority.Undefined, Name = "Undefined" },
		new() { Value = (uint)InterruptPriority.Low, Name = "Low" },
		new() { Value = (uint)InterruptPriority.Normal, Name = "Normal" },
		new() { Value = (uint)InterruptPriority.High, Name = "High" }
	};

	public static IReadOnlyList<Option> InterruptPolicyOptions { get; } = new Option[]
	{
		new() { Value = (uint)InterruptPolicy.MachineDefault, Name = "Machine default" },
		new() { Value = (uint)InterruptPolicy.AllCloseProcessors, Name = "All close processors" },
		new() { Value = (uint)InterruptPolicy.OneCloseProcessor, Name = "One close processor" },
		new() { Value = (uint)InterruptPolicy.AllProcessorsInMachine, Name = "All processors in machine" },
		new() { Value = (uint)InterruptPolicy.SpecifiedProcessors, Name = "Specified processors" },
		new() { Value = (uint)InterruptPolicy.SpreadMessagesAcrossAllProcessors, Name = "Spread messages across all processors" }
	};

	private static readonly IReadOnlyDictionary<uint, string> InterruptPolicyNames = InterruptPolicyOptions.ToDictionary(option => option.Value, option => option.Name);

	private static readonly IReadOnlyDictionary<uint, string> InterruptPriorityNames = InterruptPriorityOptions.ToDictionary(option => option.Value, option => option.Name);

	public static string FormatMsi(Msi mode, bool supportsMsiX) => mode == Msi.Off ? "Off" : supportsMsiX ? "On (MSI • MSI-X)" : "On (MSI)";

	public static string FormatMsiLimit(uint limit) => limit.ToString("F0");

	public static string FormatInterruptPriority(InterruptPriority interruptPriority) => InterruptPriorityNames.GetValueOrDefault((uint)interruptPriority, ((uint)interruptPriority).ToString());

	public static string FormatInterruptPolicy(InterruptPolicy interruptPolicy) => InterruptPolicyNames.GetValueOrDefault((uint)interruptPolicy, ((uint)interruptPolicy).ToString());

	public static string FormatAssignmentSetOverride(ulong assignmentSetOverride)
	{
		if (assignmentSetOverride == 0)
			return string.Empty;

		var processors = new List<string>();
		for (int index = 0; assignmentSetOverride != 0; index++, assignmentSetOverride >>= 1)
		{
			if ((assignmentSetOverride & 1UL) != 0)
				processors.Add(index.ToString());
		}

		return string.Join(", ", processors);
	}
}

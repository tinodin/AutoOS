using AutoOS.Core.Data.Enums.Scheduling;
using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.Scheduling;
using AutoOS.Core.Helpers.Scheduling;

namespace AutoOS.App.Data.Models.Scheduling;

public sealed partial class DeviceSchedulingItem(Device device) : ObservableObject
{
	public Device Device { get; } = device;

	public Capabilities Capabilities { get; private set; } = new(false, false, 0);

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(DisplayInterruptRequests))]
	[NotifyPropertyChangedFor(nameof(HasInterruptRequestWarning))]
	public partial IReadOnlyList<int> InterruptRequests { get; set; } = [];

	public Settings? Optimized { get; private set; }

	public Settings? Original { get; private set; } 

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsModified))]
	[NotifyPropertyChangedFor(nameof(ModifiedFieldCount))]
	[NotifyPropertyChangedFor(nameof(DisplayMsi))]
	public partial Msi MsiMode { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsModified))]
	[NotifyPropertyChangedFor(nameof(ModifiedFieldCount))]
	[NotifyPropertyChangedFor(nameof(DisplayMsiLimit))]
	[NotifyPropertyChangedFor(nameof(HasMsiLimitWarning))]
	public partial uint MsiLimit { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsModified))]
	[NotifyPropertyChangedFor(nameof(ModifiedFieldCount))]
	[NotifyPropertyChangedFor(nameof(DisplayInterruptPriority))]
	public partial InterruptPriority InterruptPriority { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsModified))]
	[NotifyPropertyChangedFor(nameof(ModifiedFieldCount))]
	[NotifyPropertyChangedFor(nameof(CanEditAssignmentSetOverride))]
	[NotifyPropertyChangedFor(nameof(DisplayInterruptPolicy))]
	[NotifyPropertyChangedFor(nameof(DisplayProcessors))]
	[NotifyPropertyChangedFor(nameof(HasMsiLimitWarning))]
	public partial InterruptPolicy InterruptPolicy { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsModified))]
	[NotifyPropertyChangedFor(nameof(ModifiedFieldCount))]
	[NotifyPropertyChangedFor(nameof(DisplayProcessors))]
	[NotifyPropertyChangedFor(nameof(AssignmentSetOverrideCount))]
	[NotifyPropertyChangedFor(nameof(HasMsiLimitWarning))]
	public partial ulong AssignmentSetOverride { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasDeviceError))]
	[NotifyPropertyChangedFor(nameof(HasInterruptRequestWarning))]
	public partial string? ProblemStatus { get; set; }

	[ObservableProperty]
	public partial Option? EditMsiOption { get; set; }

	[ObservableProperty]
	public partial double EditMsiLimit { get; set; }

	[ObservableProperty]
	public partial Option? EditInterruptPriorityOption { get; set; }

	[ObservableProperty]
	public partial Option? EditInterruptPolicyOption { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasProcessorsWarning))]
	public partial string? ProcessorWarning { get; set; }

	public bool IsModified => Original != null && CaptureSnapshot() != Original;

	public bool HasPendingOptimization => Optimized != null && Optimized != CaptureSnapshot();

	public int ModifiedFieldCount => GetChanges().Count;

	public bool CanEditAssignmentSetOverride => InterruptPolicy == InterruptPolicy.SpecifiedProcessors;

	public int AssignmentSetOverrideCount => SchedulingHelper.GetAssignedCoreCount(AssignmentSetOverride);

	public bool HasDeviceError => !string.IsNullOrEmpty(ProblemStatus);

	public bool HasMsiLimitWarning => InterruptPolicy == InterruptPolicy.SpecifiedProcessors && MsiLimit > 0 && MsiLimit < Math.Min(AssignmentSetOverrideCount, EffectiveMaxMsiLimit);

	public bool HasInterruptRequestWarning => Original?.MsiMode == Msi.On && !HasDeviceError && InterruptRequests.Any(request => request >= 0);

	public bool HasProcessorsWarning => !string.IsNullOrEmpty(ProcessorWarning);

	public double EffectiveMaxMsiLimit => Capabilities.MaxMsiLimit > 0 ? Capabilities.MaxMsiLimit : 2048;

	public IReadOnlyList<Option> MsiOptions => Capabilities.SupportsMsiX ? SchedulingSettings.MsiXOptions : SchedulingSettings.MsiOptions;

	public static IReadOnlyList<Option> InterruptPriorityOptions => SchedulingSettings.InterruptPriorityOptions;

	public static IReadOnlyList<Option> InterruptPolicyOptions => SchedulingSettings.InterruptPolicyOptions;

	public string DisplayMsi => SchedulingSettings.FormatMsi(MsiMode, Capabilities.SupportsMsiX);

	public string DisplayMsiLimit => SchedulingSettings.FormatMsiLimit(MsiLimit);

	public string DisplayInterruptPriority => SchedulingSettings.FormatInterruptPriority(InterruptPriority);

	public string DisplayInterruptPolicy => SchedulingSettings.FormatInterruptPolicy(InterruptPolicy);

	public string DisplayInterruptRequests => string.Join(", ", InterruptRequests);

	public string DisplayProcessors => InterruptPolicy == InterruptPolicy.SpecifiedProcessors ? SchedulingSettings.FormatAssignmentSetOverride(AssignmentSetOverride) : string.Empty;

	public void ApplyState(DeviceScheduling scheduling)
	{
		Capabilities = scheduling.Capabilities;
		Optimized = scheduling.Optimized;
		MsiMode = scheduling.Settings.MsiMode;
		MsiLimit = scheduling.Settings.MsiLimit;
		InterruptPriority = scheduling.Settings.InterruptPriority;
		InterruptPolicy = scheduling.Settings.InterruptPolicy;
		AssignmentSetOverride = scheduling.Settings.AssignmentSetOverride;
		Original = CaptureSnapshot();
		EditMsiOption = null;
		EditMsiLimit = 0;
		EditInterruptPriorityOption = null;
		EditInterruptPolicyOption = null;
		OnPropertyChanged(nameof(IsModified));
		OnPropertyChanged(nameof(ModifiedFieldCount));
		OnPropertyChanged(nameof(HasInterruptRequestWarning));
	}

	public Settings CaptureSnapshot() => new(MsiMode, MsiLimit, InterruptPriority, InterruptPolicy, AssignmentSetOverride);

	public void RestoreSnapshot(Settings settings)
	{
		MsiMode = settings.MsiMode;
		MsiLimit = settings.MsiLimit;
		InterruptPriority = settings.InterruptPriority;
		InterruptPolicy = settings.InterruptPolicy;
		AssignmentSetOverride = settings.AssignmentSetOverride;
	}

	public void MarkApplied(Settings settings)
	{
		RestoreSnapshot(settings);
		Original = settings;
		OnPropertyChanged(nameof(IsModified));
		OnPropertyChanged(nameof(ModifiedFieldCount));
		OnPropertyChanged(nameof(HasInterruptRequestWarning));
	}

	public IReadOnlyList<(string Setting, string OriginalValue, string NewValue)> GetChanges()
	{
		if (Original is not { } original)
			return [];

		Settings current = CaptureSnapshot();
		var changes = new List<(string, string, string)>();
		if (current.MsiMode != original.MsiMode)
			changes.Add(("MSI Mode", SchedulingSettings.FormatMsi(original.MsiMode, Capabilities.SupportsMsiX), SchedulingSettings.FormatMsi(current.MsiMode, Capabilities.SupportsMsiX)));
		if (current.MsiLimit != original.MsiLimit)
			changes.Add(("MSI Limit", SchedulingSettings.FormatMsiLimit(original.MsiLimit), SchedulingSettings.FormatMsiLimit(current.MsiLimit)));
		if (current.InterruptPriority != original.InterruptPriority)
			changes.Add(("Interrupt Priority", SchedulingSettings.FormatInterruptPriority(original.InterruptPriority), SchedulingSettings.FormatInterruptPriority(current.InterruptPriority)));
		if (current.InterruptPolicy != original.InterruptPolicy)
			changes.Add(("Interrupt Policy", SchedulingSettings.FormatInterruptPolicy(original.InterruptPolicy), SchedulingSettings.FormatInterruptPolicy(current.InterruptPolicy)));
		if (current.AssignmentSetOverride != original.AssignmentSetOverride)
			changes.Add(("Assignment Set Override", SchedulingSettings.FormatAssignmentSetOverride(original.AssignmentSetOverride), SchedulingSettings.FormatAssignmentSetOverride(current.AssignmentSetOverride)));
		return changes;
	}
}

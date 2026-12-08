using AutoOS.App.Data.Models.Network;

namespace AutoOS.App.ViewModels.Dialogs.Network;

public sealed partial class OptimizeDialogViewModel : BaseDialogViewModel
{
	public IReadOnlyList<AdapterItem> Adapters { get; }

	[ObservableProperty]
	public partial IReadOnlyList<AdapterItem> SelectedAdapters { get; set; } = [];

	public OptimizeDialogViewModel(IEnumerable<AdapterItem> adapters, Func<AdapterItem, bool> canApply)
	{
		Adapters = adapters.Where(canApply).ToList();
		Title = "Optimize network adapters settings";
		PrimaryButtonText = "Optimize";
		CloseButtonText = "Cancel";
		IsPrimaryButtonEnabled = false;
	}

	partial void OnSelectedAdaptersChanged(IReadOnlyList<AdapterItem> value) => IsPrimaryButtonEnabled = value.Count > 0;
}

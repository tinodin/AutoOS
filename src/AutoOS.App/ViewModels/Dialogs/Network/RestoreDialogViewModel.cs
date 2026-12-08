using AutoOS.App.Data.Models.Network;

namespace AutoOS.App.ViewModels.Dialogs.Network;

public sealed partial class RestoreDialogViewModel : BaseDialogViewModel
{
	public IReadOnlyList<AdapterItem> Adapters { get; }

	[ObservableProperty]
	public partial IReadOnlyList<AdapterItem> SelectedAdapters { get; set; } = [];

	public RestoreDialogViewModel(IEnumerable<AdapterItem> adapters, Func<AdapterItem, bool> canApply)
	{
		Adapters = adapters.Where(canApply).ToList();
		Title = "Restore network adapters settings";
		PrimaryButtonText = "Restore";
		CloseButtonText = "Cancel";
		IsPrimaryButtonEnabled = false;
	}

	partial void OnSelectedAdaptersChanged(IReadOnlyList<AdapterItem> value) => IsPrimaryButtonEnabled = value.Count > 0;
}

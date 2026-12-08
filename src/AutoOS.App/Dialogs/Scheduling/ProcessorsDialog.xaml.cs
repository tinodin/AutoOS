using AutoOS.App.Data.Enums;
using AutoOS.App.Data.Models.CPU;
using AutoOS.App.ViewModels.Dialogs;
using AutoOS.App.ViewModels.Dialogs.Scheduling;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AutoOS.App.Dialogs.Scheduling;

public sealed partial class ProcessorsDialog : ContentDialog, IDialog<ProcessorsDialogViewModel>
{
	private Dictionary<CpuCoreGroup, int>? _columns;

	public ProcessorsDialogViewModel ViewModel
	{
		get => (ProcessorsDialogViewModel)DataContext;
		set => DataContext = value;
	}

	public ProcessorsDialog()
	{
		InitializeComponent();
		Resources["ContentDialogMaxWidth"] = 1350;
		Resources["ContentDialogMaxHeight"] = 900;
	}

	public new async Task<DialogResult> ShowAsync()
	{
		return (DialogResult)await base.ShowAsync();
	}

	private void GroupsItemsControl_Loaded(object sender, RoutedEventArgs e)
	{
		if (sender is ItemsControl { ItemsPanelRoot: CommunityToolkit.WinUI.Controls.UniformGrid uniformGrid })
			uniformGrid.Columns = ViewModel.CpuGroups.Count;
	}

	private void GroupItemsControl_Loaded(object sender, RoutedEventArgs e)
	{
		if (sender is ItemsControl { DataContext: CpuCoreGroup group, ItemsPanelRoot: CommunityToolkit.WinUI.Controls.UniformGrid uniformGrid })
			uniformGrid.Columns = GetColumns(group);
	}

	private int GetColumns(CpuCoreGroup group)
	{
		_columns ??= ComputeColumns();

		return _columns.TryGetValue(group, out int columns) ? columns : 1;
	}

	private Dictionary<CpuCoreGroup, int> ComputeColumns()
	{
		List<CpuCoreGroup> groups = [.. ViewModel.CpuGroups];
		int maxColumns = groups.Count switch
		{
			1 => 5,
			2 => 4,
			_ => 3
		};

		int[] recommended = [.. groups.Select(group => Math.Min(GetRecommendedColumns(group.Cores.Count), maxColumns))];
		int maxRows = groups.Count > 1 ? groups.Select((group, i) => (group.Cores.Count + recommended[i] - 1) / recommended[i]).Max() : 0;

		Dictionary<CpuCoreGroup, int> columns = [];
		for (int i = 0; i < groups.Count; i++)
		{
			int columnsCount = recommended[i];

			if (groups.Count > 1)
			{
				int target = (groups[i].Cores.Count + maxRows - 1) / maxRows;
				if (target > 0 && target < columnsCount)
					columnsCount = target;
			}

			columns[groups[i]] = columnsCount;
		}

		return columns;
	}

	private static int GetRecommendedColumns(int count) => count switch
	{
		0 => 1,
		_ when count % 5 == 0 => 5,
		_ when count % 4 == 0 => 4,
		_ when count % 3 == 0 => 3,
		_ when count % 2 == 0 => 2,
		_ => 3
	};
}

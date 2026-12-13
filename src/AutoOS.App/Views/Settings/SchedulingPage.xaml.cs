using AutoOS.App.Data.Enums.Scheduling;
using AutoOS.App.Data.Models.Scheduling;
using AutoOS.App.Helpers.TreeGrid;
using AutoOS.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Syncfusion.UI.Xaml.DataGrid;
using Syncfusion.UI.Xaml.TreeGrid;

namespace AutoOS.App.Views.Settings;

public sealed partial class SchedulingPage : Page
{
	public SchedulingPageViewModel ViewModel { get; } = Ioc.Default.GetRequiredService<SchedulingPageViewModel>();

	public SchedulingPage()
	{
		InitializeComponent();
	}

	protected override void OnNavigatedTo(NavigationEventArgs e)
	{
		base.OnNavigatedTo(e);
		ViewModel.RefreshFilterAction = RefreshSearchFilter;
		ViewModel.RefreshFilterOnlyAction = RefreshFilterOnly;
		_ = ViewModel.LoadSchedulingDevicesAsync();
	}

	protected override void OnNavigatedFrom(NavigationEventArgs e)
	{
		ViewModel.RefreshFilterAction = null;
		ViewModel.RefreshFilterOnlyAction = null;
		base.OnNavigatedFrom(e);
	}

	private void Search_AcceleratorInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
	{
		Search.Focus(FocusState.Programmatic);
		args.Handled = true;
	}

	private void TreeGrid_SizeChanged(object sender, SizeChangedEventArgs e)
	{
		if (e.NewSize.Width <= 0 || e.NewSize.Width == e.PreviousSize.Width)
			return;

		if (sender is not SfTreeGrid treeGrid)
			return;

		foreach (TreeGridColumn column in treeGrid.Columns)
			column.Width = double.NaN;
		treeGrid.InvalidateMeasure();
		treeGrid.UpdateLayout();

		RefreshFilterOnly();
	}

	private void TreeGrid_CellToolTipOpening(object? sender, TreeGridCellToolTipOpeningEventArgs e)
	{
		string? content = e.Record switch
		{
			Node { NodeKind: NodeKind.Change } change => e.Column?.MappingName switch
			{
				nameof(Node.DisplayName) => change.DisplayName,
				nameof(Node.ChangeSetting) => change.ChangeSetting,
				nameof(Node.ChangeOriginal) => change.ChangeOriginal,
				nameof(Node.ChangeNew) => change.ChangeNew,
				_ => null
			},
			Node node => e.Column?.MappingName switch
			{
				nameof(Node.DisplayName) => node.Description,
				nameof(Node.DisplayMsi) => node.DisplayMsi,
				nameof(Node.DisplayMsiLimit) => node.DisplayMsiLimit,
				nameof(Node.DisplayInterruptPriority) => node.DisplayInterruptPriority,
				nameof(Node.DisplayInterruptPolicy) => node.DisplayInterruptPolicy,
				nameof(Node.DisplayInterruptRequests) => node.DisplayInterruptRequests,
				_ => null
			},
			_ => null
		};

		if (string.IsNullOrWhiteSpace(content))
		{
			e.ToolTip.Visibility = Visibility.Collapsed;
			return;
		}

		e.ToolTip.Content = content;
		e.ToolTip.Visibility = Visibility.Visible;
	}

	private void TreeGrid_CurrentCellBeginEdit(object? sender, TreeGridCurrentCellBeginEditEventArgs e)
	{
		if (sender is not SfTreeGrid treeGrid)
			return;

		Node? node = treeGrid.GetNodeAtRowIndex(e.RowColumnIndex.RowIndex)?.Item as Node ?? treeGrid.CurrentItem as Node;
		if (node is not { NodeKind: NodeKind.Device } || !ViewModel.IsLoaded)
		{
			e.Cancel = true;
			return;
		}

		ViewModel.BeginEdit(node, e.Column?.MappingName ?? string.Empty);
	}

	private void TreeGrid_CurrentCellEndEdit(object? sender, CurrentCellEndEditEventArgs e)
	{
		if (sender is not SfTreeGrid treeGrid)
			return;

		Node? node = treeGrid.GetNodeAtRowIndex(e.RowColumnIndex.RowIndex)?.Item as Node ?? treeGrid.CurrentItem as Node;
		int visibleIndex = treeGrid.ResolveToGridVisibleColumnIndex(e.RowColumnIndex.ColumnIndex);
		string mappingName = treeGrid.Columns[visibleIndex].MappingName;
		if (ViewModel.CommitEdit(node, mappingName))
			ViewModel.RefreshAfterEdit();
	}

	private void ProcessorsButton_Click(object sender, RoutedEventArgs e)
	{
		if (sender is Button { DataContext: Node node })
			_ = ViewModel.EditProcessorsAsync(node);
	}

	private void EditControl_Loaded(object? sender, RoutedEventArgs e)
	{
		if (sender is Control control)
			control.Focus(FocusState.Programmatic);
		if (sender is Microsoft.UI.Xaml.Controls.TextBox textBox)
			textBox.SelectAll();
	}

	private void EditComboBox_DropDownClosed(object? sender, object e)
	{
		TreeGrid.SelectionController.CurrentCellManager.EndEdit();
		ChangesTreeGrid.SelectionController.CurrentCellManager.EndEdit();
	}

	private void TreeGrid_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
		=> TreeGridContextFlyoutHelper.HandleCellContextRequested<Node>(sender, args, SchedulingPageViewModel.GetContextFlyoutItems, ViewModel.CopyTextCommand, ViewModel.GetContextActions);

	private void TreeGrid_TreeGridContextFlyoutOpening(object? sender, TreeGridContextFlyoutEventArgs e) => TreeGridContextFlyoutHelper.ShowHeaderContextFlyout(sender!, e);

	private void RefreshFilterOnly()
	{
		ApplyFilter(TreeGrid, ViewModel);
		ApplyFilter(ChangesTreeGrid, ViewModel);
	}

	private void RefreshSearchFilter()
	{
		ViewModel.UpdateNodeCounts();
		RefreshFilterOnly();
	}

	private static void ApplyFilter(SfTreeGrid treeGrid, SchedulingPageViewModel viewModel)
	{
		TreeGridView? view = treeGrid.View;
		if (view == null)
			return;
		view.Filter = viewModel.MatchesFilter;
		view.RefreshFilter();
	}
}

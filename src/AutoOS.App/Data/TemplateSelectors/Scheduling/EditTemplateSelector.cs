using AutoOS.App.Data.Models.Scheduling;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Syncfusion.UI.Xaml.TreeGrid;

namespace AutoOS.App.Data.TemplateSelectors.Scheduling;

public sealed partial class EditTemplateSelector : DataTemplateSelector
{
	public DataTemplate? MsiComboBoxTemplate { get; set; }

	public DataTemplate? NumberBoxTemplate { get; set; }

	public DataTemplate? InterruptPriorityComboBoxTemplate { get; set; }

	public DataTemplate? InterruptPolicyComboBoxTemplate { get; set; }

	protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container)
	{
		if (item is not Node || container is not TreeGridCell cell)
			return null;

		return cell.ColumnBase?.TreeGridColumn?.MappingName switch
		{
			nameof(Node.DisplayMsi) => MsiComboBoxTemplate,
			nameof(Node.DisplayMsiLimit) => NumberBoxTemplate,
			nameof(Node.DisplayInterruptPriority) => InterruptPriorityComboBoxTemplate,
			nameof(Node.DisplayInterruptPolicy) => InterruptPolicyComboBoxTemplate,
			_ => null
		};
	}
}

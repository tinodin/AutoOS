using AutoOS.App.Data.Models.Scheduling;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Syncfusion.UI.Xaml.TreeGrid;

namespace AutoOS.App.Data.TemplateSelectors.Scheduling;

public sealed partial class CellStyleSelector : StyleSelector
{
	public Style? CautionStyle { get; set; }

	public Style? CautionExpanderStyle { get; set; }

	protected override Style? SelectStyleCore(object item, DependencyObject container)
	{
		if (item is not Node { NodeKind: Data.Enums.Scheduling.NodeKind.Device } node || container is not TreeGridCell cell)
			return null;

		if (cell is TreeGridExpanderCell)
			return node.HasDeviceError ? CautionExpanderStyle : null;

		return cell.ColumnBase?.TreeGridColumn?.MappingName switch
		{
			nameof(Node.DisplayMsiLimit) when node.HasMsiLimitWarning => CautionStyle,
			nameof(Node.DisplayInterruptRequests) when node.HasInterruptRequestWarning => CautionStyle,
			nameof(Node.DisplayProcessors) when node.HasProcessorsWarning => CautionStyle,
			_ => null
		};
	}
}

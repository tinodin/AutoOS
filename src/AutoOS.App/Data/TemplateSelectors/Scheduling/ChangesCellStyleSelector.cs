using AutoOS.App.Data.Enums.Scheduling;
using AutoOS.App.Data.Models.Scheduling;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Syncfusion.UI.Xaml.TreeGrid;

namespace AutoOS.App.Data.TemplateSelectors.Scheduling;

public sealed partial class ChangesCellStyleSelector : StyleSelector
{
	public Style? CriticalStyle { get; set; }

	public Style? SuccessStyle { get; set; }

	protected override Style? SelectStyleCore(object item, DependencyObject container)
	{
		if (item is not Node { NodeKind: NodeKind.Change } || container is not TreeGridCell cell)
			return null;

		string? mappingName = cell.ColumnBase?.TreeGridColumn?.MappingName;
		if (mappingName == nameof(Node.ChangeOriginal))
			return CriticalStyle;

		if (mappingName == nameof(Node.ChangeNew))
			return SuccessStyle;

		return null;
	}
}

namespace AutoOS.App.Data.Models.CPU;

public sealed partial class CpuCoreGroup : ObservableObject
{
	[ObservableProperty]
	public partial string Name { get; set; } = string.Empty;

	public List<CpuCoreItem> Cores { get; set; } = [];
	public int ColumnIndex { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(RecommendedColumns))]
	public partial int MaxColumns { get; set; } = 5;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(RecommendedColumns))]
	public partial int? FixedColumns { get; set; }

	public int RecommendedColumns
	{
		get
		{
			if (FixedColumns.HasValue) return FixedColumns.Value;

			int count = Cores.Count;
			if (count == 0) return 1;

			int cols;
			if (count % 5 == 0) cols = 5;
			else if (count % 4 == 0) cols = 4;
			else if (count % 3 == 0) cols = 3;
			else if (count % 2 == 0) cols = 2;
			else cols = 3;

			return Math.Min(cols, MaxColumns);
		}
	}
}

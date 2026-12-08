namespace AutoOS.Core.Data.Models.Sound;

public partial class BufferSize
{
	public string DisplayName { get; set; } = string.Empty;
	public uint Frames { get; set; }
	public float Ms { get; set; }
	public bool Current { get; set; }
	public bool Default { get; set; }
}

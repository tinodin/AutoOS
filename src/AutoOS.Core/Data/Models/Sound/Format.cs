namespace AutoOS.Core.Data.Models.Sound;

public partial class Format
{
	public string DisplayName { get; set; } = string.Empty;
	public uint SampleRate { get; set; }
	public ushort Bits { get; set; }
	public ushort Channels { get; set; }
	public ushort ActualBitsPerSample { get; set; }
	public Guid SubFormat { get; set; }
}

namespace AutoOS.Core.Data.Models.Sound;

public partial class Endpoint
{
	public EndpointFormFactor FormFactor { get; set; }
	public bool IsInput { get; set; }
	public float Volume { get; set; }
	public float LeftVolume { get; set; }
	public float RightVolume { get; set; }
	public bool SupportsPerChannelVolume { get; set; } = true;
	public bool IsMuted { get; set; }
	public uint SampleRate => Format?.SampleRate ?? 0;
	public ushort BitDepth => Format is null ? (ushort)0 : Format.ActualBitsPerSample > 0 ? Format.ActualBitsPerSample : Format.Bits;
	public ushort Channels => Format?.Channels ?? 0;
	public Format? Format { get; set; }
	public List<Format> Formats { get; set; } = [];
	public BufferSize? BufferSize { get; set; }
	public List<BufferSize> BufferSizes { get; set; } = [];
}

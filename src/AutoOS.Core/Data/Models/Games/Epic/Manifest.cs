namespace AutoOS.Core.Data.Models.Games.Epic;

public sealed class Manifest
{
	public required byte[] Raw { get; init; }
	public required ManifestMeta Meta { get; init; }
	public List<ManifestFile> Files { get; init; } = [];
	public Dictionary<string, ChunkInfo> Chunks { get; init; } = [with(StringComparer.OrdinalIgnoreCase)];
}

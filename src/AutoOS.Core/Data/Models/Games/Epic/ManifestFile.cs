namespace AutoOS.Core.Data.Models.Games.Epic;

public sealed class ManifestFile
{
	public string Filename { get; init; } = string.Empty;
	public string Sha1 { get; init; } = string.Empty;
	public long Size { get; init; }
	public int Flags { get; init; }
	public List<string> InstallTags { get; init; } = [];
	public List<ChunkPart> ChunkParts { get; init; } = [];
}

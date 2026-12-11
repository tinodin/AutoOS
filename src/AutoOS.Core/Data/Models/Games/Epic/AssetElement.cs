namespace AutoOS.Core.Data.Models.Games.Epic;

public sealed class AssetElement
{
	public string AppName { get; init; } = string.Empty;
	public string LabelName { get; init; } = string.Empty;
	public string? BuildVersion { get; init; }
	public string? Hash { get; init; }
	public List<ManifestMirror> Manifests { get; init; } = [];
	public List<ManifestMirror> SelectiveDownload { get; init; } = [];
	public List<string> CdBaseUrls { get; init; } = [];
}

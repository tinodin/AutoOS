namespace AutoOS.Core.Data.Models.Games.Epic;

public sealed class LibraryItem
{
	public string CatalogItemId { get; init; } = string.Empty;
	public string CatalogNamespace { get; init; } = string.Empty;
	public string AppName { get; init; } = string.Empty;
	public string? ProductId { get; init; }
	public string? SandboxName { get; init; }
	public string? Title { get; init; }
	public string? Description { get; init; }
	public string? Developer { get; init; }
	public string? ArtifactId { get; init; }
	public string? Slug { get; init; }
	public List<string> Genres { get; init; } = [];
	public List<string> Features { get; init; } = [];
	public List<Image> KeyImages { get; init; } = [];
}

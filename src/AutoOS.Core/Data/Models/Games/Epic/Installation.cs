namespace AutoOS.Core.Data.Models.Games.Epic;

public sealed class Installation
{
	public string InstallationId { get; init; } = string.Empty;
	public string CatalogNamespace { get; init; } = string.Empty;
	public string CatalogItemId { get; init; } = string.Empty;
	public string ArtifactId { get; init; } = string.Empty;
	public string? Title { get; init; }
	public string? Slug { get; init; }
	public string Provider { get; init; } = "Epic Games";
	public string InstallLocation { get; init; } = string.Empty;
	public string? LaunchCommand { get; init; }
	public string? LaunchExecutable { get; init; }
	public string? Version { get; init; }
	public bool IsComplete { get; init; } = true;
	public List<string> Tags { get; init; } = [];
	public List<string> ProcessNames { get; init; } = [];
	public long? InstallSize { get; init; }
	public long? DownloadSize { get; init; }
	public int? FileCount { get; init; }
}

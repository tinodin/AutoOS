namespace AutoOS.Core.Data.Models.Games.Epic;

public sealed class Artwork
{
	public string Slug { get; init; } = string.Empty;
	public string? LogoUrl { get; init; }
	public string? LandscapeUrl { get; init; }
	public string? PortraitUrl { get; init; }
	public string? VideoUrl { get; init; }
	public List<string> Media { get; init; } = [];
}

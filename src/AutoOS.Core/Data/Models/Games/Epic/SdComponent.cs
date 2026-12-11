namespace AutoOS.Core.Data.Models.Games.Epic;

public sealed class SdComponent
{
	public string UniqueId { get; init; } = string.Empty;
	public string? Title { get; init; }
	public string? Description { get; init; }
	public bool IsRequired { get; init; }
	public bool IsDefaultSelected { get; init; }
	public bool Invisible { get; init; }
	public List<string> Tags { get; init; } = [];
}

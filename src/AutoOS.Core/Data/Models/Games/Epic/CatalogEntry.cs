namespace AutoOS.Core.Data.Models.Games.Epic;

public sealed record CatalogEntry(string? Title, string? Description, string? Developer, string? ArtifactId, List<Image> KeyImages);

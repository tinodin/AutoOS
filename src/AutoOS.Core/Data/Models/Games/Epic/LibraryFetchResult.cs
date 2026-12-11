namespace AutoOS.Core.Data.Models.Games.Epic;

public sealed record LibraryFetchResult(List<LibraryItem> Items, string? StateToken);

namespace AutoOS.Core.Data.Models.Games.Epic;

public sealed record LibraryCacheResult(List<LibraryItem> Items, long ExpiresAt, string? StateToken);

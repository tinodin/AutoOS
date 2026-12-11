namespace AutoOS.Core.Data.Models.Games.Epic;

public sealed record DownloadProgress(long BytesDownloaded, long TotalBytes, int FilesCompleted, int FilesTotal, string? FileName, bool IsApplying = false);

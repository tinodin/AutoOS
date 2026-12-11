namespace AutoOS.Core.Data.Models.Games.Epic;

public sealed record ChunkInfo(string Guid, ulong RollingHash, string Sha1, int Group, long FileSize);

namespace AutoOS.Core.Data.Models.Games.Epic;

public sealed class Account
{
	public string AccountId { get; init; } = string.Empty;
	public string DisplayName { get; init; } = string.Empty;
	public string? Email { get; init; }
	public string? Country { get; init; }
	public bool IsCabined { get; init; }
	public bool IsActive { get; init; }
}

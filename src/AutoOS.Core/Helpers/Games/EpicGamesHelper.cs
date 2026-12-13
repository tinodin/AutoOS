using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using AutoOS.Core.Data.Models.Games;
using AutoOS.Core.Data.Models.Games.Epic;
using AutoOS.Core.Helpers.Games.Epic;
using AutoOS.Core.Helpers.Logging;

namespace AutoOS.Core.Helpers.Games;

public static partial class EpicGamesHelper
{
	private static readonly HttpClient Client = new();

	public static bool IsInstalled => File.Exists(LauncherPath);

	public static bool HasSession
	{
		get
		{
			AccessToken accessToken = CacheHelper.ReadAccessToken(DataDirectory);
			long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

			return !string.IsNullOrEmpty(accessToken.Token) && (accessToken.ExpiresAt <= 0L || accessToken.ExpiresAt > now);
		}
	}

	private static bool IsRunning => Process.GetProcessesByName(Constants.Epic.ProcessName).Length > 0;

	private static string LauncherPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Constants.Epic.LauncherRelativePath);

	private static string DataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Constants.Epic.DataDirectoryName);

	public static string? GetInstallLocation(string id) =>
		CacheHelper.ReadInstallations(DataDirectory)
			.FirstOrDefault(installation => string.Equals(installation.CatalogItemId, id, StringComparison.OrdinalIgnoreCase)
				|| string.Equals(installation.ArtifactId, id, StringComparison.OrdinalIgnoreCase))
			?.InstallLocation;

	public static Account? GetActiveAccount()
	{
		string? accountId = CacheHelper.ReadAccessToken(DataDirectory).AccountId;

		if (string.IsNullOrEmpty(accountId))
		{
			return null;
		}

		Account? info = CacheHelper.ReadAccountInfo(DataDirectory);

		return new Account
		{
			AccountId = accountId,
			DisplayName = string.IsNullOrEmpty(info?.DisplayName) ? accountId : info.DisplayName,
			Email = info?.Email,
			Country = info?.Country,
			IsCabined = info?.IsCabined ?? false,
			IsActive = true
		};
	}

	public static List<Account> GetEpicGamesAccounts()
	{
		Account? active = GetActiveAccount();
		List<Account> saved = SessionHelper.GetSavedAccounts(DataDirectory)
			.Where(account => active == null || !string.Equals(account.AccountId, active.AccountId, StringComparison.OrdinalIgnoreCase))
			.ToList();

		return active == null ? saved : [active, .. saved];
	}

	private static async Task<string?> GetAccessTokenAsync()
	{
		AccessToken accessToken = CacheHelper.ReadAccessToken(DataDirectory);

		if (string.IsNullOrEmpty(accessToken.Token))
		{
			return null;
		}

		long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

		if (accessToken.ExpiresAt > 0L && now >= accessToken.ExpiresAt)
		{
			(bool refreshed, string? refreshError) = await SessionHelper.TryRefreshAccessTokenAsync(DataDirectory);

			if (!refreshed)
			{
				LogHelper.LogError(
					new UnauthorizedAccessException($"The cached Epic Games access token has expired. Refresh failed: {refreshError ?? "unknown error"}."),
					"The Epic Games Launcher has to refresh its session before the library can be loaded.");

				return null;
			}

			accessToken = CacheHelper.ReadAccessToken(DataDirectory);
			now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

			if (string.IsNullOrEmpty(accessToken.Token) || (accessToken.ExpiresAt > 0L && now >= accessToken.ExpiresAt))
			{
				return null;
			}
		}

		return accessToken.Token;
	}

	public static async Task<List<GameModel>> GetGames()
	{
		if (!IsInstalled)
		{
			return [];
		}

		try
		{
			List<Installation> installations = CacheHelper.ReadInstallations(DataDirectory);

			if (installations.Count == 0)
			{
				return [];
			}

			Account? account = GetActiveAccount();

			if (account == null)
			{
				string? savedAccountId = SessionHelper.GetSavedAccounts(DataDirectory).FirstOrDefault()?.AccountId;

				if (!string.IsNullOrEmpty(savedAccountId) && SessionHelper.RestoreSession(DataDirectory, savedAccountId))
				{
					account = GetActiveAccount();
				}
			}

			string? accessToken = await GetAccessTokenAsync();

			if (account == null || accessToken == null)
			{
				return [];
			}

			Task<List<LibraryItem>> libraryTask = GetLibraryAsync(account.AccountId, accessToken);
			Task<Dictionary<string, int>> playtimeTask = GetPlaytimeAsync(account.AccountId, accessToken);
			Dictionary<string, Artwork> artwork = CacheHelper.ReadArtwork(DataDirectory);

			await Task.WhenAll(libraryTask, playtimeTask);

			List<Build> builds = await LibraryHelper.FetchBuildsAsync(accessToken, CancellationToken.None);

			return await LibraryHelper.BuildGamesAsync(
				accessToken,
				installations,
				await libraryTask,
				await playtimeTask,
				builds,
				artwork);
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "Failed to load the Epic Games library");

			return [];
		}
	}

	private static async Task<List<LibraryItem>> GetLibraryAsync(string accountId, string accessToken)
	{
		LibraryCacheResult cache = CacheHelper.ReadLibrary(DataDirectory, accountId);
		bool isFresh = cache.ExpiresAt <= 0L || cache.ExpiresAt > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

		if (cache.Items.Count > 0 && isFresh)
		{
			return cache.Items;
		}

		LibraryFetchResult response = await LibraryHelper.FetchLibraryAsync(accessToken, CancellationToken.None);

		bool isCurrent = cache.Items.Count > 0
			&& response.Items.Count > 0
			&& string.Equals(response.StateToken, cache.StateToken, StringComparison.Ordinal);

		if (isCurrent)
		{
			return cache.Items;
		}

		return response.Items.Count > 0 ? response.Items : cache.Items;
	}

	private static async Task<Dictionary<string, int>> GetPlaytimeAsync(string accountId, string accessToken)
	{
		Dictionary<string, int> playtime = CacheHelper.ReadPlaytime(DataDirectory, accountId);

		if (playtime.Count > 0)
		{
			return playtime;
		}

		return await LibraryHelper.FetchPlaytimeAsync(accessToken, accountId, CancellationToken.None);
	}

	public static async Task<string?> Exchange()
	{
		string? accessToken = await GetAccessTokenAsync();

		if (string.IsNullOrEmpty(accessToken))
		{
			return null;
		}

		foreach (string baseUrl in new[] { Constants.Epic.AccountServiceUrl, Constants.Epic.AccountServiceFallbackUrl })
		{
			try
			{
				using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/account/api/oauth/exchange");
				request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

				using HttpResponseMessage response = await Client.SendAsync(request);

				if (!response.IsSuccessStatusCode)
				{
					continue;
				}

				JsonNode? json = JsonNode.Parse(await response.Content.ReadAsStringAsync());

				return json?["code"]?.GetValue<string>();
			}
			catch (Exception ex)
			{
				LogHelper.LogError(ex, $"Failed to exchange the Epic Games token from {baseUrl}");
			}
		}

		return null;
	}

	public static async Task<string?> SignInAsync(bool signOutFirst = false)
	{
		if (!IsInstalled)
		{
			return null;
		}

		if (signOutFirst)
		{
			await SaveSessionSnapshotAsync();
			SignOutCore();
		}

		Launch();

		while (!HasSession && IsRunning)
		{
			await Task.Delay(500);
		}

		Close();

		if (!HasSession)
		{
			return null;
		}

		ApplyPreferences();
		await SaveSessionSnapshotAsync();

		return GetActiveAccount()?.DisplayName;
	}

	public static async Task<bool> SwitchAccountAsync(string accountId)
	{
		if (!IsInstalled || string.IsNullOrEmpty(accountId))
		{
			return false;
		}

		if (string.Equals(GetActiveAccount()?.AccountId, accountId, StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}

		Close();
		await SaveSessionSnapshotAsync();

		if (!SessionHelper.RestoreSession(DataDirectory, accountId))
		{
			return false;
		}

		ApplyPreferences();

		return true;
	}

	public static void RemoveAccount(string accountId)
	{
		SessionHelper.RemoveSavedAccount(DataDirectory, accountId);

		if (string.Equals(GetActiveAccount()?.AccountId, accountId, StringComparison.OrdinalIgnoreCase))
		{
			SignOutCore();
		}
	}

	private static async Task SaveSessionSnapshotAsync()
	{
		try
		{
			await SessionHelper.SaveSessionAsync(DataDirectory);
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, "Failed to save the Epic Games session snapshot");
		}
	}

	private static void SignOutCore()
	{
		Close();
		SessionHelper.ClearSession(DataDirectory);
	}

	private static void ApplyPreferences()
	{
		string path = Path.Combine(DataDirectory, "settings", Constants.Epic.SettingsFileName);

		if (CacheHelper.ReadJsonObject(path) is not JsonObject settings)
		{
			return;
		}

		settings["minimizeToTray"] = false;
		settings["enableNotifications"] = false;
		settings["startOnBoot"] = false;

		try
		{
			File.WriteAllText(path, settings.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			LogHelper.LogError(ex, $"Failed to write the Epic Games Launcher settings to {path}");
		}
	}

	public static void Close()
	{
		foreach (Process process in Process.GetProcessesByName(Constants.Epic.ProcessName))
		{
			try
			{
				process.Kill(true);
				process.WaitForExit(2000);
			}
			catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
			{
				continue;
			}
		}
	}

	private static void Launch()
	{
		if (IsInstalled)
		{
			Process.Start(LauncherPath);
		}
	}

	public static async Task AddPlaytimeAsync(string artifactId, DateTime startTime, Action<string, string>? onPlayTimeUpdated = null)
	{
		Account? account = GetActiveAccount();

		if (account == null)
		{
			return;
		}

		string? accessToken = await GetAccessTokenAsync();

		if (string.IsNullOrEmpty(accessToken))
		{
			return;
		}

		int? totalTime = await LibraryHelper.SubmitPlaytimeAsync(accessToken, account.AccountId, artifactId, startTime, DateTime.UtcNow, CancellationToken.None);

		if (totalTime.HasValue)
		{
			onPlayTimeUpdated?.Invoke(artifactId, LibraryHelper.FormatPlaytime(totalTime.Value));
		}
	}

	public static async Task ImportGames()
	{
		await ImportHelper.ImportInstallationsAsync(DataDirectory);
	}

	public static bool HasPendingDownload(string? installLocation) =>
		!string.IsNullOrEmpty(installLocation) && InstallHelper.HasPendingWork(installLocation);

	public static async Task<bool> UpdateGameAsync(
		string catalogNamespace,
		string catalogItemId,
		string artifactId,
		IProgress<DownloadProgress>? progress = null,
		Func<Task>? waitWhilePausedAsync = null,
		CancellationToken cancellationToken = default)
	{
		Installation? installation = FindInstallation(catalogNamespace, catalogItemId, artifactId);
		string? accessToken = await GetAccessTokenAsync();

		if (installation == null || accessToken == null)
		{
			return false;
		}

		Close();

		return await InstallHelper.UpdateGameAsync(DataDirectory, accessToken, GetActiveAccount()?.AccountId, installation, progress, waitWhilePausedAsync, cancellationToken);
	}

	public static async Task<bool> VerifyGameAsync(
		string catalogNamespace,
		string catalogItemId,
		string artifactId,
		IProgress<DownloadProgress>? progress = null,
		Func<Task>? waitWhilePausedAsync = null,
		CancellationToken cancellationToken = default)
	{
		Installation? installation = FindInstallation(catalogNamespace, catalogItemId, artifactId);
		string? accessToken = await GetAccessTokenAsync();

		if (installation == null || accessToken == null)
		{
			return false;
		}

		Close();

		return await InstallHelper.VerifyGameAsync(DataDirectory, accessToken, GetActiveAccount()?.AccountId, installation, progress, waitWhilePausedAsync, cancellationToken);
	}

	private static Installation? FindInstallation(string catalogNamespace, string catalogItemId, string artifactId) =>
		CacheHelper.ReadInstallations(DataDirectory)
			.FirstOrDefault(installation =>
				string.Equals(installation.CatalogNamespace, catalogNamespace, StringComparison.OrdinalIgnoreCase)
				&& string.Equals(installation.CatalogItemId, catalogItemId, StringComparison.OrdinalIgnoreCase)
				&& string.Equals(installation.ArtifactId, artifactId, StringComparison.OrdinalIgnoreCase));
}

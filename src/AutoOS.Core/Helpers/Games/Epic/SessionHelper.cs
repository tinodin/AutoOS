using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AutoOS.Core.Data.Models.Games.Epic;
using AutoOS.Core.Extensions;
using AutoOS.Core.Helpers.Cryptography;
using AutoOS.Core.Helpers.Logging;
using Windows.Win32;
using Windows.Win32.Security.Credentials;

namespace AutoOS.Core.Helpers.Games.Epic;

internal static class SessionHelper
{
	private const int SnapshotVersion = 1;

	private const int MaximumAuthFileSize = 4 * 1024 * 1024;

	private const int MaximumAuthTotalSize = 16 * 1024 * 1024;

	private const int MaximumSnapshotSize = 24 * 1024 * 1024;

	private static readonly string[] CredentialTargets = [$"LegacyGeneric:target={Constants.Epic.CredentialTarget}", Constants.Epic.CredentialTarget];

	private static readonly HttpClient Client = new();

	private static readonly string[] TokenUrls = [$"{Constants.Epic.AccountServiceUrl}/account/api/oauth/token", $"{Constants.Epic.AccountServiceFallbackUrl}/account/api/oauth/token"];

	internal static async Task<string?> SaveSessionAsync(string dataDirectory)
	{
		string authDirectory = Path.Combine(dataDirectory, "auth");
		Dictionary<string, byte[]> files = ReadAuthFiles(authDirectory);

		if (files.Count == 0)
		{
			return null;
		}

		string? accountId = GetAccountId(files);

		if (string.IsNullOrEmpty(accountId))
		{
			return null;
		}

		var snapshot = new JsonObject
		{
			["version"] = SnapshotVersion,
			["accountId"] = accountId,
			["credentials"] = ReadCredentials(),
			["files"] = new JsonObject()
		};

		var fileEntries = (JsonObject)snapshot["files"]!;

		foreach (KeyValuePair<string, byte[]> file in files)
		{
			fileEntries[file.Key] = Convert.ToBase64String(file.Value);
		}

		byte[] plain = Encoding.UTF8.GetBytes(snapshot.ToJsonString());
		byte[]? protectedData = DpapiHelper.Protect(plain, null, DpapiHelper.Scope.CurrentUser);

		if (protectedData == null)
		{
			return null;
		}

		string directory = Path.Combine(dataDirectory, Constants.Epic.SessionsDirectoryName);
		Directory.CreateDirectory(directory);

		try
		{
			await File.WriteAllBytesAsync(Path.Combine(directory, $"{accountId}.dpapi"), protectedData);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			LogHelper.LogError(ex, $"Failed to save the Epic Games session snapshot for {accountId}");

			return null;
		}

		return accountId;
	}

	internal static List<Account> GetSavedAccounts(string dataDirectory)
	{
		string directory = Path.Combine(dataDirectory, Constants.Epic.SessionsDirectoryName);

		if (!Directory.Exists(directory))
		{
			return [];
		}

		var accounts = new List<Account>();

		foreach (string file in Directory.EnumerateFiles(directory, "*.dpapi"))
		{
			JsonObject? snapshot = ReadSnapshot(file);

			if (snapshot == null)
			{
				continue;
			}

			string accountId = snapshot["accountId"]?.GetValue<string>() ?? string.Empty;

			if (string.IsNullOrEmpty(accountId))
			{
				continue;
			}

			Account? info = ReadAccountInfo(snapshot);

			accounts.Add(new Account
			{
				AccountId = accountId,
				DisplayName = string.IsNullOrEmpty(info?.DisplayName) ? accountId : info.DisplayName,
				Email = info?.Email,
				IsActive = false
			});
		}

		return [.. accounts.OrderBy(account => account.DisplayName, StringComparer.OrdinalIgnoreCase)];
	}

	internal static bool RestoreSession(string dataDirectory, string accountId)
	{
		string path = Path.Combine(dataDirectory, Constants.Epic.SessionsDirectoryName, $"{accountId}.dpapi");

		if (!File.Exists(path))
		{
			return false;
		}

		JsonObject? snapshot = ReadSnapshot(path);

		if (snapshot == null || !string.Equals(snapshot["accountId"]?.GetValue<string>(), accountId, StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}

		var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

		if (snapshot["files"] is JsonObject entries)
		{
			foreach (KeyValuePair<string, JsonNode?> entry in entries)
			{
				string? encoded = entry.Value?.GetValue<string>();

				if (string.IsNullOrEmpty(encoded))
				{
					continue;
				}

				try
				{
					files[entry.Key] = Convert.FromBase64String(encoded);
				}
				catch (FormatException)
				{
					return false;
				}
			}
		}

		if (files.Count == 0)
		{
			return false;
		}

		string authDirectory = Path.Combine(dataDirectory, "auth");
		Directory.CreateDirectory(authDirectory);

		foreach (string stale in Directory.EnumerateFiles(authDirectory))
		{
			try
			{
				File.Delete(stale);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				LogHelper.LogError(ex, $"Failed to remove the stale Epic Games session file {stale}");
			}
		}

		foreach (KeyValuePair<string, byte[]> file in files)
		{
			try
			{
				File.WriteAllBytes(Path.Combine(authDirectory, file.Key), file.Value);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				LogHelper.LogError(ex, $"Failed to restore the Epic Games session file {file.Key}");

				return false;
			}
		}

		WriteCredentials(snapshot["credentials"] as JsonArray);

		return true;
	}

	internal static void RemoveSavedAccount(string dataDirectory, string accountId)
	{
		string path = Path.Combine(dataDirectory, Constants.Epic.SessionsDirectoryName, $"{accountId}.dpapi");

		try
		{
			if (File.Exists(path))
			{
				File.Delete(path);
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			LogHelper.LogError(ex, $"Failed to delete the Epic Games session snapshot {path}");
		}
	}

	internal static async Task<(bool Success, string? Error)> TryRefreshAccessTokenAsync(string dataDirectory)
	{
		JsonObject? payload = ReadKeyringPayload();
		string? refreshToken = payload?["refresh_token"]?.GetValue<string>();
		string? backupToken = ReadBackupRefreshToken(dataDirectory);

		if (string.IsNullOrEmpty(refreshToken))
		{
			if (string.IsNullOrEmpty(backupToken))
			{
				return (false, "no refresh token found in the stored credential");
			}

			refreshToken = backupToken;
			payload = null;
		}

		bool viaBrowser = ReadViaSystemBrowser(dataDirectory);
		string credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes(viaBrowser
			? $"{Constants.Epic.DesktopClientId}:{Constants.Epic.DesktopClientSecret}"
			: $"{Constants.Epic.LauncherClientId}:{Constants.Epic.LauncherClientSecret}"));

		IReadOnlyList<DpopHelper.DpopKey> dpopKeys = DpopHelper.GetKeys();

		var candidates = backupToken != null && !string.Equals(backupToken, refreshToken, StringComparison.Ordinal)
			? new[] { refreshToken, backupToken }
			: new[] { refreshToken };

		JsonObject? token = null;
		string? lastError = null;

		foreach (string candidate in candidates)
		{
			(token, lastError) = await RequestTokenAsync(candidate, credentials, dpopKeys);

			if (token != null)
			{
				refreshToken = candidate;
				break;
			}
		}

		string? accessToken = token?["access_token"]?.GetValue<string>();
		string? newRefreshToken = token?["refresh_token"]?.GetValue<string>();
		string? accountId = token?["account_id"]?.GetValue<string>();
		long expiresIn = token?["expires_in"]?.GetValue<long>() ?? 0L;
		long refreshExpires = token?["refresh_expires"]?.GetValue<long>() ?? 0L;

		if (string.IsNullOrEmpty(accessToken) || string.IsNullOrEmpty(newRefreshToken) || string.IsNullOrEmpty(accountId) || expiresIn <= 0L)
		{
			return (false, lastError ?? "token response was missing required fields");
		}

		long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

		if (payload != null)
		{
			payload["refresh_token"] = newRefreshToken;
			payload.Remove("access_token");
			payload["written_at_ms"] = nowMs;
			payload["issued_at_ms"] = nowMs;

			if (!WriteKeyringPayload(payload))
			{
				LogHelper.LogError(new InvalidOperationException("The refreshed Epic Games refresh token could not be written to the credential store"), "The session keeps working through the access token backup, but the next refresh may fail");
			}
		}

		var cached = new JsonObject
		{
			["access_token"] = accessToken,
			["account_id"] = accountId,
			["expires_at_ms"] = nowMs + expiresIn * 1000L,
			["refresh_expires_at_ms"] = nowMs + refreshExpires * 1000L,
			["expires_in"] = expiresIn,
			["refresh_token"] = newRefreshToken
		};

		byte[] plain = Encoding.UTF8.GetBytes(cached.ToJsonString());
		byte[]? protectedData = DpapiHelper.Protect(plain, null, DpapiHelper.Scope.CurrentUser);

		if (protectedData == null)
		{
			return (false, "failed to protect the refreshed access token");
		}

		try
		{
			File.WriteAllBytes(Path.Combine(dataDirectory, "auth", Constants.Epic.AccessTokenFileName), protectedData);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			LogHelper.LogError(ex, "Failed to write the refreshed Epic Games access token");

			return (false, "failed to write the refreshed access token file");
		}

		return (true, null);
	}

	private static async Task<(JsonObject? Token, string? Error)> RequestTokenAsync(string refreshToken, string credentials, IReadOnlyList<DpopHelper.DpopKey> dpopKeys)
	{
		string? boundThumbprint = DpopHelper.GetBoundThumbprint(refreshToken);
		var signers = dpopKeys
			.OrderBy(key => string.Equals(key.Thumbprint, boundThumbprint, StringComparison.Ordinal) ? 0 : 1)
			.Cast<DpopHelper.DpopKey?>()
			.Append(null)
			.ToList();

		string? lastError = null;

		foreach (string url in TokenUrls)
		{
			foreach (DpopHelper.DpopKey? signer in signers)
			{
				string? nonce = null;

				for (int attempt = 0; attempt < 2; attempt++)
				{
					(string? nonceChallenge, string? error, JsonObject? result) = await PostTokenRequestAsync(url, refreshToken, credentials, signer, nonce);

					if (nonceChallenge != null && attempt == 0)
					{
						nonce = nonceChallenge;
						continue;
					}

					if (error != null)
					{
						lastError = $"{url}: {error}";
						LogHelper.LogError(new HttpRequestException("Epic Games token refresh was rejected"), lastError);
					}

					if (result != null)
					{
						return (result, null);
					}

					break;
				}
			}
		}

		return (null, lastError);
	}

	private static string? ReadBackupRefreshToken(string dataDirectory)
	{
		string path = Path.Combine(dataDirectory, "auth", Constants.Epic.AccessTokenFileName);

		try
		{
			if (!File.Exists(path))
			{
				return null;
			}

			byte[]? plain = DpapiHelper.Unprotect(File.ReadAllBytes(path), null, DpapiHelper.Scope.CurrentUser);

			if (plain == null)
			{
				return null;
			}

			return JsonNode.Parse(Encoding.UTF8.GetString(plain))?["refresh_token"]?.GetValue<string>();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
		{
			return null;
		}
	}

	private static async Task<(string? NonceChallenge, string? Error, JsonObject? Token)> PostTokenRequestAsync(string url, string refreshToken, string credentials, DpopHelper.DpopKey? signer, string? nonce)
	{
		using var request = new HttpRequestMessage(HttpMethod.Post, url)
		{
			Content = new FormUrlEncodedContent(new Dictionary<string, string>
			{
				["grant_type"] = "refresh_token",
				["refresh_token"] = refreshToken,
				["token_type"] = "eg1"
			})
		};
		request.Headers.TryAddWithoutValidation("Authorization", $"Basic {credentials}");

		if (signer != null)
		{
			string? proof = DpopHelper.CreateProof(signer, "POST", url, nonce);

			if (proof != null)
			{
				request.Headers.TryAddWithoutValidation("DPoP", proof);
			}
		}

		try
		{
			using HttpResponseMessage response = await Client.SendAsync(request);

			if (response.IsSuccessStatusCode)
			{
				return (null, null, JsonNode.Parse(await response.Content.ReadAsStringAsync()) as JsonObject);
			}

			string body = await response.Content.ReadAsStringAsync();

			if (body.Contains("use_dpop_nonce", StringComparison.Ordinal) && response.Headers.TryGetValues("DPoP-Nonce", out IEnumerable<string>? values))
			{
				return (values.FirstOrDefault(), null, null);
			}

			return (null, $"HTTP {(int)response.StatusCode}: {body}", null);
		}
		catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
		{
			return (null, ex.Message, null);
		}
	}

	private static JsonObject? ReadKeyringPayload()
	{
		foreach (JsonNode? node in ReadCredentials())
		{
			if (node is not JsonObject entry || entry["blob"]?.GetValue<string>() is not string encoded)
			{
				continue;
			}

			try
			{
				if (JsonNode.Parse(DecodeBlob(Convert.FromBase64String(encoded))) is JsonObject payload && payload["refresh_token"] != null)
				{
					return payload;
				}
			}
			catch (Exception ex) when (ex is FormatException or JsonException)
			{
			}
		}

		return null;
	}

	private static bool WriteKeyringPayload(JsonObject payload)
	{
		foreach (JsonNode? node in ReadCredentials())
		{
			if (node is not JsonObject entry || entry["blob"]?.GetValue<string>() is not string encoded)
			{
				continue;
			}

			try
			{
				if (JsonNode.Parse(DecodeBlob(Convert.FromBase64String(encoded))) is not JsonObject existing || existing["refresh_token"] == null)
				{
					continue;
				}
			}
			catch (Exception ex) when (ex is FormatException or JsonException)
			{
				continue;
			}

			string target = entry["targetName"]?.GetValue<string>() ?? Constants.Epic.CredentialTarget;

			if (WriteCredential(
				target,
				entry["userName"]?.GetValue<string>(),
				entry["targetAlias"]?.GetValue<string>(),
				entry["comment"]?.GetValue<string>(),
				entry["persist"]?.GetValue<int>() ?? 2,
				Encoding.Unicode.GetBytes(payload.ToJsonString())))
			{
				return true;
			}
		}

		return false;
	}

	private static string DecodeBlob(byte[] blob)
	{
		return blob.Length >= 2 && blob[1] == 0x00 ? Encoding.Unicode.GetString(blob) : Encoding.UTF8.GetString(blob);
	}

	private static bool ReadViaSystemBrowser(string dataDirectory)
	{
		try
		{
			JsonNode? root = JsonNode.Parse(File.ReadAllText(Path.Combine(dataDirectory, "auth", Constants.Epic.AuthFileName)));

			return root?["prod"]?["account_info"]?["via_system_browser"]?.GetValue<bool>() ?? false;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
		{
			return false;
		}
	}

	internal static void ClearSession(string dataDirectory)
	{
		string authDirectory = Path.Combine(dataDirectory, "auth");

		foreach (string file in Directory.Exists(authDirectory) ? Directory.EnumerateFiles(authDirectory) : [])
		{
			try
			{
				File.Delete(file);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				LogHelper.LogError(ex, $"Failed to delete the Epic Games credential {file}");
			}
		}

		foreach (string target in CredentialTargets)
		{
			if (!PInvoke.CredDelete(target, CRED_TYPE.CRED_TYPE_GENERIC))
			{
				int error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();

				if (error != 1168)
				{
					LogHelper.LogError(new System.ComponentModel.Win32Exception(error), $"Failed to delete the stored Epic Games credential {target}, error {error}");
				}
			}
		}
	}

	private static Dictionary<string, byte[]> ReadAuthFiles(string authDirectory)
	{
		var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

		if (!Directory.Exists(authDirectory))
		{
			return files;
		}

		long total = 0;

		foreach (string path in Directory.EnumerateFiles(authDirectory))
		{
			FileInfo info = new(path);

			if (!info.Exists || info.Length > MaximumAuthFileSize || total + info.Length > MaximumAuthTotalSize)
			{
				continue;
			}

			try
			{
				files[Path.GetFileName(path)] = File.ReadAllBytes(path);
				total += info.Length;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				LogHelper.LogError(ex, $"Failed to read the Epic Games session file {path}");
			}
		}

		return files;
	}

	private static string? GetAccountId(Dictionary<string, byte[]> files)
	{
		if (!files.TryGetValue(Constants.Epic.AccessTokenFileName, out byte[]? encrypted) || encrypted.Length == 0)
		{
			return null;
		}

		byte[]? plain = DpapiHelper.Unprotect(encrypted, null, DpapiHelper.Scope.CurrentUser);

		if (plain == null)
		{
			return null;
		}

		try
		{
			var root = JsonNode.Parse(Encoding.UTF8.GetString(plain));
			string? accountId = root?["account_id"]?.GetValue<string>();

			return string.IsNullOrWhiteSpace(accountId) ? null : accountId;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private static JsonObject? ReadSnapshot(string path)
	{
		byte[]? protectedData;

		try
		{
			protectedData = File.ReadAllBytes(path);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			LogHelper.LogError(ex, $"Failed to read the Epic Games session snapshot {path}");

			return null;
		}

		if (protectedData.Length > MaximumSnapshotSize)
		{
			return null;
		}

		byte[]? plain = DpapiHelper.Unprotect(protectedData, null, DpapiHelper.Scope.CurrentUser);

		if (plain == null)
		{
			return null;
		}

		try
		{
			return JsonNode.Parse(Encoding.UTF8.GetString(plain)) as JsonObject;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private static Account? ReadAccountInfo(JsonObject snapshot)
	{
		if (snapshot["files"] is not JsonObject entries || entries[Constants.Epic.AuthFileName]?.GetValue<string>() is not string encoded)
		{
			return null;
		}

		try
		{
			byte[] data = Convert.FromBase64String(encoded);
			JsonNode? root = JsonNode.Parse(Encoding.UTF8.GetString(data));
			JsonNode? info = root?["prod"]?["account_info"];

			return new Account
			{
				Email = info?["email"]?.ReadString(),
				DisplayName = info?["display_name"]?.ReadString() ?? string.Empty
			};
		}
		catch (Exception ex) when (ex is FormatException or JsonException)
		{
			return null;
		}
	}

	private static unsafe JsonArray ReadCredentials()
	{
		var credentials = new JsonArray();
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		foreach (string target in CredentialTargets)
		{
			if (!PInvoke.CredRead(target, CRED_TYPE.CRED_TYPE_GENERIC, out CredFreeCREDENTIALWPointerSafeHandle handle) || handle.IsInvalid)
			{
				continue;
			}

			using (handle)
			{
				ReadCredential(handle.DangerousValue, target, credentials, seen);
			}
		}

		return credentials;
	}

	private static unsafe void ReadCredential(CREDENTIALW* credential, string fallbackTarget, JsonArray credentials, HashSet<string> seen)
	{
		string actualTarget = credential->TargetName.Value == null ? fallbackTarget : new string(credential->TargetName.Value);

		if (!seen.Add(actualTarget))
		{
			return;
		}

		var credentialEntry = new JsonObject
		{
			["targetName"] = actualTarget,
			["persist"] = (int)(uint)credential->Persist
		};

		if (credential->UserName.Value != null)
		{
			credentialEntry["userName"] = new string(credential->UserName.Value);
		}

		if (credential->TargetAlias.Value != null)
		{
			credentialEntry["targetAlias"] = new string(credential->TargetAlias.Value);
		}

		if (credential->Comment.Value != null)
		{
			credentialEntry["comment"] = new string(credential->Comment.Value);
		}

		if (credential->CredentialBlob != null && credential->CredentialBlobSize > 0)
		{
			credentialEntry["blob"] = Convert.ToBase64String(new ReadOnlySpan<byte>(credential->CredentialBlob, (int)credential->CredentialBlobSize).ToArray());
		}

		credentials.Add(credentialEntry);
	}

	private static void WriteCredentials(JsonArray? credentials)
	{
		if (credentials == null)
		{
			return;
		}

		foreach (JsonNode? node in credentials)
		{
			if (node is not JsonObject entry)
			{
				continue;
			}

			string? target = entry["targetName"]?.GetValue<string>();
			string? encoded = entry["blob"]?.GetValue<string>();

			if (string.IsNullOrEmpty(target) || string.IsNullOrEmpty(encoded))
			{
				continue;
			}

			byte[] blob;

			try
			{
				blob = Convert.FromBase64String(encoded);
			}
			catch (FormatException)
			{
				continue;
			}

			if (blob.Length == 0 || blob.Length > 2560)
			{
				continue;
			}

			WriteCredential(target, entry["userName"]?.GetValue<string>(), entry["targetAlias"]?.GetValue<string>(), entry["comment"]?.GetValue<string>(), entry["persist"]?.GetValue<int>() ?? 2, blob);
		}
	}

	private static unsafe bool WriteCredential(string target, string? userName, string? targetAlias, string? comment, int persist, byte[] blob)
	{
		fixed (char* targetPtr = target)
		fixed (char* userNamePtr = userName)
		fixed (char* targetAliasPtr = targetAlias)
		fixed (char* commentPtr = comment)
		fixed (byte* blobPtr = blob)
		{
			var credential = new CREDENTIALW
			{
				Flags = (CRED_FLAGS)0,
				Type = CRED_TYPE.CRED_TYPE_GENERIC,
				TargetName = targetPtr,
				Comment = commentPtr,
				CredentialBlobSize = (uint)blob.Length,
				CredentialBlob = blobPtr,
				Persist = (CRED_PERSIST)persist,
				AttributeCount = 0,
				Attributes = null,
				TargetAlias = targetAliasPtr,
				UserName = userNamePtr
			};

			if (!PInvoke.CredWrite(in credential, 0))
			{
				int error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();

				LogHelper.LogError(new System.ComponentModel.Win32Exception(error), $"Failed to restore the Epic Games credential {target}, error {error}");

				return false;
			}

			return true;
		}
	}
}

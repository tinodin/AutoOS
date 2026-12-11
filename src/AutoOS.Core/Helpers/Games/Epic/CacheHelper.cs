using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AutoOS.Core.Data.Models.Games.Epic;
using AutoOS.Core.Extensions;
using AutoOS.Core.Helpers.Cryptography;

namespace AutoOS.Core.Helpers.Games.Epic;

internal static class CacheHelper
{
	internal static Account? ReadAccountInfo(string dataDirectory)
	{
		JsonNode? root = ReadJsonObject(Path.Combine(dataDirectory, "auth", Constants.Epic.AuthFileName));

		if (root?["prod"]?["account_info"] is not JsonObject info)
		{
			return null;
		}

		return new Account
		{
			Email = info["email"]?.ReadString(),
			DisplayName = info["display_name"]?.ReadString() ?? string.Empty,
			Country = info["country"]?.ReadString(),
			IsCabined = info["cabined_mode"]?.ReadBool() ?? false
		};
	}

	internal static AccessToken ReadAccessToken(string dataDirectory)
	{
		string path = Path.Combine(dataDirectory, "auth", Constants.Epic.AccessTokenFileName);
		byte[]? encrypted;

		try
		{
			if (!File.Exists(path))
			{
				return new AccessToken(null, null, 0L);
			}

			encrypted = File.ReadAllBytes(path);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return new AccessToken(null, null, 0L);
		}

		byte[]? plain = DpapiHelper.Unprotect(encrypted, null, DpapiHelper.Scope.CurrentUser);

		if (plain == null)
		{
			return new AccessToken(null, null, 0L);
		}

		JsonNode? root = ParseJson(Encoding.UTF8.GetString(plain));

		return new AccessToken(
			root?["access_token"]?.ReadString(),
			root?["account_id"]?.ReadString(),
			root?["expires_at_ms"]?.ReadLong() ?? 0L);
	}

	internal static List<Installation> ReadInstallations(string dataDirectory)
	{
		Dictionary<string, JsonNode> records = ReadInstallationRecords(dataDirectory);
		Dictionary<string, Installation> summaries = ReadManifestSummaries(dataDirectory);
		Dictionary<string, long> diskSizes = ReadDiskSizes(dataDirectory);
		Dictionary<string, CatalogEntry> catalog = ReadCatalog(dataDirectory);
		Dictionary<string, string> slugs = ReadProductMapping(dataDirectory);
		var installations = new List<Installation>();
		HashSet<string> knownDirectories = [];

		foreach (JsonNode record in records.Values)
		{
			if (!string.IsNullOrEmpty(record["parentInstallationId"]?.ReadString()))
			{
				continue;
			}

			string directory = record["dir"]?.ReadString() ?? string.Empty;

			if (string.IsNullOrEmpty(directory) || !knownDirectories.Add(directory))
			{
				continue;
			}

			string installationId = record["installationId"]?.ReadString() ?? string.Empty;
			string itemId = record["itemId"]?.ReadString() ?? string.Empty;
			string? launchCommand = record["launchCommand"]?.ReadString();
			string? launchExecutable = record["launchExecutable"]?.ReadString();

			summaries.TryGetValue(installationId, out Installation? summary);
			catalog.TryGetValue(itemId, out CatalogEntry? entry);
			slugs.TryGetValue(itemId, out string? slug);

			installations.Add(new Installation
			{
				InstallationId = installationId,
				CatalogNamespace = record["namespace"]?.ReadString() ?? string.Empty,
				CatalogItemId = itemId,
				ArtifactId = record["artifactId"]?.ReadString() ?? string.Empty,
				Title = entry?.Title,
				Slug = slug,
				InstallLocation = directory,
				LaunchCommand = string.IsNullOrWhiteSpace(launchCommand) ? null : launchCommand,
				LaunchExecutable = string.IsNullOrWhiteSpace(launchExecutable) ? null : launchExecutable,
				ProcessNames = string.IsNullOrWhiteSpace(launchExecutable)
					? []
					: [Path.GetFileNameWithoutExtension(launchExecutable.Replace('/', Path.DirectorySeparatorChar)) ?? string.Empty],
				Version = record["version"]?.ReadString() ?? summary?.Version,
				IsComplete = record["complete"]?.ReadBool() == true,
				Tags = ReadStringArray(record["tags"]),
				InstallSize = summary?.InstallSize ?? (diskSizes.TryGetValue(itemId, out long bytes) ? bytes : null),
				DownloadSize = summary?.DownloadSize,
				FileCount = summary?.FileCount
			});
		}

		return [.. installations.OrderBy(installation => installation.Title, StringComparer.OrdinalIgnoreCase)];
	}

	internal static List<Installation> ReadSiblingInstallations(string dataDirectory, string installDirectory, string excludeInstallationId)
	{
		string fullPath = Path.GetFullPath(installDirectory);
		var siblings = new List<Installation>();

		foreach (JsonNode record in ReadInstallationRecords(dataDirectory).Values)
		{
			if (record["complete"]?.ReadBool() != true)
			{
				continue;
			}

			string? installationId = record["installationId"]?.ReadString();
			string? directory = record["dir"]?.ReadString();

			if (string.IsNullOrEmpty(installationId)
				|| string.IsNullOrEmpty(directory)
				|| string.Equals(installationId, excludeInstallationId, StringComparison.OrdinalIgnoreCase)
				|| !string.Equals(Path.GetFullPath(directory), fullPath, StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}

			siblings.Add(new Installation
			{
				InstallationId = installationId,
				InstallLocation = directory,
				Tags = ReadStringArray(record["tags"])
			});
		}

		return siblings;
	}

	internal static LibraryCacheResult ReadLibrary(string dataDirectory, string accountId)
	{
		var items = new List<LibraryItem>();

		JsonNode? library = ReadJsonObject(Path.Combine(dataDirectory, "cache", "prod", "account", accountId, Constants.Epic.LibraryCacheFileName));

		if (library?["items"] is not JsonArray records)
		{
			return new LibraryCacheResult(items, 0L, null);
		}

		Dictionary<string, CatalogEntry> catalog = ReadCatalog(dataDirectory);
		Dictionary<string, string> slugs = ReadProductMapping(dataDirectory);
		HashSet<string> known = [];

		foreach (JsonNode? record in records)
		{
			if (record?["appId"] is not JsonObject appId)
			{
				continue;
			}

			string? itemId = appId["itemId"]?.ReadString();

			if (string.IsNullOrEmpty(itemId) || !known.Add(itemId))
			{
				continue;
			}

			catalog.TryGetValue(itemId, out CatalogEntry? entry);
			slugs.TryGetValue(itemId, out string? slug);

			items.Add(new LibraryItem
			{
				CatalogItemId = itemId,
				CatalogNamespace = appId["namespaceId"]?.ReadString() ?? string.Empty,
				AppName = appId["appName"]?.ReadString() ?? string.Empty,
				Title = entry?.Title,
				Description = entry?.Description,
				Developer = entry?.Developer,
				ArtifactId = entry?.ArtifactId,
				Slug = slug,
				KeyImages = entry?.KeyImages ?? []
			});
		}

		return new LibraryCacheResult(
			items,
			library["expiresAt"]?.ReadLong() ?? 0L,
			library["stateToken"]?.ReadString());
	}

	internal static Dictionary<string, CatalogEntry> ReadCatalog(string dataDirectory)
	{
		var catalog = new Dictionary<string, CatalogEntry>(StringComparer.OrdinalIgnoreCase);
		JsonNode? root = ReadJsonObject(Path.Combine(dataDirectory, "cache", "prod", Constants.Epic.CatalogCacheFileName));

		if (root?["items"] is not JsonObject items)
		{
			return catalog;
		}

		foreach (KeyValuePair<string, JsonNode?> pair in items)
		{
			JsonNode? entry = pair.Value?["item"] ?? pair.Value;
			string? artifactId = entry?["releaseInfo"] is JsonArray releaseInfo && releaseInfo.Count > 0
				? releaseInfo[0]?["appId"]?.ReadString()
				: null;

			catalog[pair.Key] = new CatalogEntry(
				entry?["title"]?.ReadString(),
				entry?["description"]?.ReadString(),
				entry?["developer"]?.ReadString(),
				artifactId,
				ReadKeyImages(entry?["keyImages"]));
		}

		return catalog;
	}

	internal static Dictionary<string, string> ReadProductMapping(string dataDirectory)
	{
		var mapping = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		JsonNode? root = ReadJsonObject(Path.Combine(dataDirectory, "cache", "prod", Constants.Epic.ProductMappingCacheFileName));

		if (root?["mapping"] is not JsonObject entries)
		{
			return mapping;
		}

		foreach (KeyValuePair<string, JsonNode?> entry in entries)
		{
			string? slug = entry.Value?.ReadString();

			if (!string.IsNullOrEmpty(slug))
			{
				mapping[entry.Key] = slug;
			}
		}

		return mapping;
	}

	internal static Dictionary<string, Artwork> ReadArtwork(string dataDirectory)
	{
		var artwork = new Dictionary<string, Artwork>(StringComparer.OrdinalIgnoreCase);
		JsonNode? root = ReadJsonObject(Path.Combine(dataDirectory, "cache", "prod", Constants.Epic.ProductArtCacheFileName));

		if (root?["entries"] is not JsonObject entries)
		{
			return artwork;
		}

		foreach (KeyValuePair<string, JsonNode?> entry in entries)
		{
			JsonNode? art = entry.Value?["art"];

			if (art == null)
			{
				continue;
			}

			int separator = entry.Key.IndexOf(':');
			string slug = art["slug"]?.ReadString() ?? (separator >= 0 ? entry.Key[(separator + 1)..] : entry.Key);

			artwork[slug] = new Artwork
			{
				Slug = slug,
				LogoUrl = art["logoUrl"]?.ReadString(),
				LandscapeUrl = art["landscapeUrl"]?.ReadString(),
				PortraitUrl = art["portraitUrl"]?.ReadString(),
				VideoUrl = art["videoUrl"]?.ReadString(),
				Media = ReadStringArray(art["media"])
			};
		}

		return artwork;
	}

	internal static Dictionary<string, int> ReadPlaytime(string dataDirectory, string accountId)
	{
		var playtime = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		JsonNode? root = ReadJsonObject(Path.Combine(dataDirectory, "cache", "prod", "account", accountId, Constants.Epic.PlaytimeCacheFileName));

		if (root?["items"] is not JsonArray items)
		{
			return playtime;
		}

		foreach (JsonNode? item in items)
		{
			string? artifactId = item?["artifactId"]?.ReadString();

			if (!string.IsNullOrEmpty(artifactId))
			{
				playtime[artifactId] = item?["totalTime"]?.ReadInt() ?? 0;
			}
		}

		return playtime;
	}

	internal static Dictionary<string, Installation> ReadManifestSummaries(string dataDirectory)
	{
		var summaries = new Dictionary<string, Installation>(StringComparer.OrdinalIgnoreCase);
		string directory = Path.Combine(dataDirectory, "cache", Constants.Epic.ManifestSummaryDirectoryName);

		if (!Directory.Exists(directory))
		{
			return summaries;
		}

		foreach (string file in Directory.EnumerateFiles(directory, "*.json"))
		{
			JsonNode? root = ReadJsonObject(file);

			if (root == null)
			{
				continue;
			}

			summaries[Path.GetFileNameWithoutExtension(file)] = new Installation
			{
				Version = root["buildVersion"]?.ReadString(),
				FileCount = root["fileCount"]?.ReadInt(),
				InstallSize = root["installSize"]?.ReadLong(),
				DownloadSize = root["downloadSize"]?.ReadLong()
			};
		}

		return summaries;
	}

	internal static Dictionary<string, long> ReadDiskSizes(string dataDirectory)
	{
		var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
		JsonNode? root = ReadJsonObject(Path.Combine(dataDirectory, "cache", Constants.Epic.DiskSizeCacheFileName));

		if (root?["entries"] is not JsonArray entries)
		{
			return sizes;
		}

		foreach (JsonNode? entry in entries)
		{
			string? itemId = entry?["app_id"]?["itemId"]?.ReadString();
			long? bytes = entry?["bytes"]?.ReadLong();

			if (!string.IsNullOrEmpty(itemId) && bytes.HasValue)
			{
				sizes[itemId] = bytes.Value;
			}
		}

		return sizes;
	}

	internal static JsonNode? ReadJsonObject(string path)
	{
		try
		{
			if (!File.Exists(path))
			{
				return null;
			}

			string content = File.ReadAllText(path);

			return string.IsNullOrWhiteSpace(content) ? null : ParseJson(content);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
		{
			return null;
		}
	}

	private static Dictionary<string, JsonNode> ReadInstallationRecords(string dataDirectory)
	{
		var records = new Dictionary<string, JsonNode>(StringComparer.OrdinalIgnoreCase);
		string path = Path.Combine(dataDirectory, Constants.Epic.InstallationsFileName);

		if (!File.Exists(path))
		{
			return records;
		}

		string[] lines;

		try
		{
			lines = File.ReadAllLines(path);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return records;
		}

		foreach (string line in lines)
		{
			if (string.IsNullOrWhiteSpace(line))
			{
				continue;
			}

			JsonNode? record = ParseJson(line);
			string? installationId = record?["installationId"]?.ReadString();

			if (record is not JsonObject installation || string.IsNullOrEmpty(installationId))
			{
				continue;
			}

			if (installation["deleted"]?.ReadBool() == true)
			{
				records.Remove(installationId);
				continue;
			}

			records[installationId] = installation;
		}

		return records;
	}

	private static List<Image> ReadKeyImages(JsonNode? node)
	{
		var images = new List<Image>();

		if (node is not JsonArray keyImages)
		{
			return images;
		}

		foreach (JsonNode? image in keyImages)
		{
			string? url = image?["url"]?.ReadString();

			if (!string.IsNullOrEmpty(url))
			{
				images.Add(new Image { Type = image?["type"]?.ReadString() ?? string.Empty, Url = url });
			}
		}

		return images;
	}

	private static List<string> ReadStringArray(JsonNode? node)
	{
		var values = new List<string>();

		if (node is not JsonArray array)
		{
			return values;
		}

		foreach (JsonNode? element in array)
		{
			if (element?.ReadString() is string value && !string.IsNullOrEmpty(value))
			{
				values.Add(value);
			}
		}

		return values;
	}

	private static JsonNode? ParseJson(string content)
	{
		try
		{
			return JsonNode.Parse(content);
		}
		catch (JsonException)
		{
			return null;
		}
	}
}

using System.Text;
using System.Text.Json.Nodes;
using AutoOS.Core.Data.Models.Games.Epic;

namespace AutoOS.Core.Helpers.Games.Epic;

internal static class AssetHelper
{
	private static readonly HttpClient Client = new();

	internal static async Task<AssetElement?> FetchAssetAsync(string accessToken, string catalogNamespace, string catalogItemId, string appName, CancellationToken cancellationToken)
	{
		string path = $"/launcher/api/public/assets/v2/platform/Windows/namespace/{catalogNamespace}/catalogItem/{catalogItemId}/app/{appName}/label/Live";

		foreach (string baseUrl in new[] { Constants.Epic.LauncherServiceUrl, Constants.Epic.LauncherServiceFallbackUrl })
		{
			JsonNode? response = await LibraryHelper.GetNodeAsync($"{baseUrl}{path}", accessToken, cancellationToken);

			if (response is not JsonObject root || root["elements"] is not JsonArray elements)
			{
				continue;
			}

			JsonNode? element = elements.FirstOrDefault(candidate =>
					string.Equals(candidate?["appName"]?.GetValue<string>(), appName, StringComparison.OrdinalIgnoreCase)
					&& string.Equals(candidate?["labelName"]?.GetValue<string>(), "Live-Windows", StringComparison.OrdinalIgnoreCase))
				?? elements.FirstOrDefault();

			if (element == null)
			{
				continue;
			}

			return new AssetElement
			{
				AppName = element["appName"]?.GetValue<string>() ?? appName,
				LabelName = element["labelName"]?.GetValue<string>() ?? string.Empty,
				BuildVersion = element["buildVersion"]?.GetValue<string>(),
				Hash = element["hash"]?.GetValue<string>(),
				Manifests = ReadMirrors(element["manifests"]),
				SelectiveDownload = ReadMirrors(element["selectiveDownload"]),
				CdBaseUrls = ReadBaseUrls(element["cdnBaseUrls"])
			};
		}

		return null;
	}

	internal static async Task<List<SdComponent>?> FetchSelectiveDownloadAsync(AssetElement element, CancellationToken cancellationToken)
	{
		foreach (ManifestMirror mirror in element.SelectiveDownload)
		{
			string? url = ManifestHelper.GetMirrorQuery(mirror);

			if (url == null)
			{
				continue;
			}

			try
			{
				using HttpResponseMessage response = await Client.GetAsync(url, cancellationToken);

				if (!response.IsSuccessStatusCode)
				{
					continue;
				}

				return ReadComponents(await response.Content.ReadAsStringAsync(cancellationToken));
			}
			catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
			{
				continue;
			}
		}

		return null;
	}

	private static List<ManifestMirror> ReadMirrors(JsonNode? node)
	{
		var mirrors = new List<ManifestMirror>();

		if (node is not JsonArray entries)
		{
			return mirrors;
		}

		foreach (JsonNode? entry in entries)
		{
			string? url = entry?["uri"]?.GetValue<string>();

			if (string.IsNullOrEmpty(url))
			{
				continue;
			}

			var query = new StringBuilder();

			if (entry?["queryParams"] is JsonArray parameters)
			{
				foreach (JsonNode? parameter in parameters)
				{
					string? name = parameter?["name"]?.GetValue<string>();
					string? value = parameter?["value"]?.GetValue<string>();

					if (!string.IsNullOrEmpty(name))
					{
						if (query.Length > 0)
						{
							query.Append('&');
						}

						query.Append(name).Append('=').Append(value);
					}
				}
			}

			mirrors.Add(new ManifestMirror(url, query.ToString()));
		}

		return mirrors;
	}

	private static List<string> ReadBaseUrls(JsonNode? node)
	{
		var urls = new List<string>();

		if (node is not JsonArray entries)
		{
			return urls;
		}

		foreach (JsonNode? entry in entries)
		{
			string? url = entry is JsonValue ? entry.GetValue<string>() : entry?["uri"]?.GetValue<string>();

			if (!string.IsNullOrEmpty(url))
			{
				urls.Add(url);
			}
		}

		return urls;
	}

	private static List<SdComponent>? ReadComponents(string content)
	{
		if (LibraryHelper.ParseNode(content) is not JsonObject root || root["Data"] is not JsonArray data)
		{
			return null;
		}

		var components = new List<SdComponent>();

		foreach (JsonNode? entry in data)
		{
			var tags = new List<string>();

			if (entry?["Tags"] is JsonArray tagArray)
			{
				foreach (JsonNode? tag in tagArray)
				{
					if (tag?.GetValue<string>() is string value)
					{
						tags.Add(value);
					}
				}
			}

			components.Add(new SdComponent
			{
				UniqueId = entry?["UniqueId"]?.GetValue<string>() ?? string.Empty,
				Title = ResolveLocalized(entry, "Title"),
				Description = ResolveLocalized(entry, "Description"),
				IsRequired = ReadFlag(entry, "IsRequired"),
				IsDefaultSelected = ReadFlag(entry, "IsDefaultSelected"),
				Invisible = ReadFlag(entry, "Invisible"),
				Tags = tags
			});
		}

		return components;
	}

	private static string? ResolveLocalized(JsonNode? entry, string key)
	{
		string? localized = entry?[$"{key}_{Constants.Epic.Locale}"]?.GetValue<string>();

		return string.IsNullOrEmpty(localized) ? entry?[key]?.GetValue<string>() : localized;
	}

	private static bool ReadFlag(JsonNode? entry, string key)
	{
		JsonNode? node = entry?[key];

		if (node is JsonValue value)
		{
			if (value.TryGetValue<bool>(out bool flag))
			{
				return flag;
			}

			return string.Equals(value.GetValue<string>(), "true", StringComparison.OrdinalIgnoreCase);
		}

		return false;
	}
}

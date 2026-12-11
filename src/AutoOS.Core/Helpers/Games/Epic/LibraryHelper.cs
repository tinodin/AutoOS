using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AutoOS.Core.Data.Clients.Games;
using AutoOS.Core.Data.Models.Games;
using AutoOS.Core.Data.Models.Games.Epic;
using AutoOS.Core.Helpers.Logging;
using AutoOS.Core.Extensions;

namespace AutoOS.Core.Helpers.Games.Epic;

internal static class LibraryHelper
{
	private const string OfferQuery = @"
		query searchStoreQuery(
		$allowCountries: String, $category: String, $comingSoon: Boolean, $count: Int, $country: String!,
		$keywords: String, $locale: String, $namespace: String, $itemNs: String, $sortBy: String,
		$sortDir: String, $start: Int, $tag: String, $releaseDate: String,
		$priceRange: String, $freeGame: Boolean, $onSale: Boolean,
		$effectiveDate: String
		) {
		Catalog {
			searchStore(
			allowCountries: $allowCountries, category: $category, comingSoon: $comingSoon, count: $count,
			country: $country, keywords: $keywords, locale: $locale, namespace: $namespace,
			itemNs: $itemNs, sortBy: $sortBy, sortDir: $sortDir, releaseDate: $releaseDate,
			start: $start, tag: $tag, priceRange: $priceRange, freeGame: $freeGame, onSale: $onSale,
			effectiveDate: $effectiveDate
			) {
			elements {
				id
				productSlug
				urlSlug
				catalogNs {
					mappings {
						pageSlug
						pageType
						productId
					}
				}
			}
			}
			}
		}
		";

	private const string RatingQuery = @"
		query getProductResult($sandboxId: String!, $locale: String!) {
			RatingsPolls {
				getProductResult(sandboxId: $sandboxId, locale: $locale) {
					averageRating
				}
			}
		}";

	private static readonly HttpClient Client = new();

	private static readonly Lazy<TlsClient> Tls = new(() => new TlsClient());

	internal static async Task<LibraryFetchResult> FetchLibraryAsync(string accessToken, CancellationToken cancellationToken)
	{
		var items = new List<LibraryItem>();
		string? cursor = null;
		string? stateToken = null;

		do
		{
			string url = $"{Constants.Epic.LibraryServiceUrl}/library/api/public/v2/items?includeMetadata=true&count={Constants.Epic.LibraryPageSize}";

			if (!string.IsNullOrEmpty(cursor))
			{
				url += $"&cursor={Uri.EscapeDataString(cursor)}";
			}

			JsonNode? response = await GetNodeAsync(url, accessToken, cancellationToken);

			if (response?["records"] is not JsonArray records)
			{
				break;
			}

			foreach (JsonNode? record in records)
			{
				string? catalogItemId = record?["catalogItemId"]?.GetValue<string>();

				if (string.IsNullOrEmpty(catalogItemId))
				{
					continue;
				}

				var item = new LibraryItem
				{
					CatalogItemId = catalogItemId,
					CatalogNamespace = record?["namespace"]?.GetValue<string>() ?? string.Empty,
					AppName = record?["appName"]?.GetValue<string>() ?? string.Empty,
					ProductId = record?["productId"]?.GetValue<string>(),
					SandboxName = record?["sandboxName"]?.GetValue<string>()
				};

				if (record?["tags"] is JsonArray tags)
				{
					foreach (JsonNode? tag in tags)
					{
						string? name = tag?["name"]?.GetValue<string>();

						if (string.IsNullOrEmpty(name))
						{
							continue;
						}

						if (tag?["groupName"]?.GetValue<string>() == "genre")
						{
							item.Genres.Add(name);
						}
						else
						{
							item.Features.Add(name);
						}
					}
				}

				items.Add(item);
			}

			cursor = response?["responseMetadata"]?["nextCursor"]?.GetValue<string>();
			stateToken = response?["responseMetadata"]?["stateToken"]?.GetValue<string>() ?? stateToken;
		}
		while (!string.IsNullOrEmpty(cursor));

		return new LibraryFetchResult(items, stateToken);
	}

	internal static async Task<Dictionary<string, int>> FetchPlaytimeAsync(string accessToken, string accountId, CancellationToken cancellationToken)
	{
		var playtime = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		JsonNode? response = await GetNodeAsync($"{Constants.Epic.LibraryServiceUrl}/library/api/public/playtime/account/{accountId}/all", accessToken, cancellationToken);

		if (response is not JsonArray entries)
		{
			return playtime;
		}

		foreach (JsonNode? entry in entries)
		{
			string? artifactId = entry?["artifactId"]?.GetValue<string>();

			if (!string.IsNullOrEmpty(artifactId))
			{
				playtime[artifactId] = entry?["totalTime"]?.ReadInt() ?? 0;
			}
		}

		return playtime;
	}

	internal static async Task<int?> SubmitPlaytimeAsync(string accessToken, string accountId, string artifactId, DateTime startTime, DateTime endTime, CancellationToken cancellationToken)
	{
		string url = $"{Constants.Epic.LibraryServiceUrl}/library/api/public/playtime/account/{accountId}";
		var payload = new PlaytimePayload(
			Guid.NewGuid().ToString(),
			artifactId,
			startTime.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
			endTime.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
			true,
			true);

		try
		{
			using var content = new StringContent(JsonSerializer.Serialize(payload, PlaytimeJsonContext.Default.PlaytimePayload), Encoding.UTF8, "application/json");
			using HttpResponseMessage response = await SendAsync(HttpMethod.Put, url, accessToken, content, cancellationToken);

			if (!response.IsSuccessStatusCode)
			{
				return null;
			}

			JsonNode? playtime = await GetNodeAsync($"{url}/artifact/{artifactId}", accessToken, cancellationToken);

			return playtime?["totalTime"]?.ReadInt();
		}
		catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
		{
			LogHelper.LogError(ex, $"Failed to submit playtime to {url}");

			return null;
		}
	}

	internal static string FormatPlaytime(int totalSeconds)
	{
		TimeSpan duration = TimeSpan.FromSeconds(totalSeconds);

		return duration.TotalHours >= 1d ? $"{(int)duration.TotalHours}h {duration.Minutes}m" : $"{duration.Minutes}m";
	}

	internal static async Task<List<Build>> FetchBuildsAsync(string accessToken, CancellationToken cancellationToken)
	{
		var builds = new List<Build>();
		JsonNode? response = await GetNodeAsync($"{Constants.Epic.LauncherServiceUrl}/launcher/api/public/assets/Windows?label=Live", accessToken, cancellationToken)
			?? await GetNodeAsync($"{Constants.Epic.LauncherServiceFallbackUrl}/launcher/api/public/assets/Windows?label=Live", accessToken, cancellationToken);

		if (response is not JsonArray entries)
		{
			return builds;
		}

		foreach (JsonNode? entry in entries)
		{
			string? appName = entry?["appName"]?.GetValue<string>();
			string? buildVersion = entry?["buildVersion"]?.GetValue<string>();

			if (!string.IsNullOrEmpty(appName) && !string.IsNullOrEmpty(buildVersion))
			{
				builds.Add(new Build { AppName = appName, BuildVersion = buildVersion });
			}
		}

		return builds;
	}

	internal static async Task<List<GameModel>> BuildGamesAsync(
		string accessToken,
		List<Installation> installations,
		List<LibraryItem> library,
		Dictionary<string, int> playtime,
		List<Build> builds,
		Dictionary<string, Artwork> artwork)
	{
		var games = new ConcurrentBag<GameModel>();
		Dictionary<string, LibraryItem> libraryIndex = library
			.GroupBy(item => item.CatalogItemId, StringComparer.OrdinalIgnoreCase)
			.ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

		await Parallel.ForEachAsync(installations, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount * 2 }, async (installation, _) =>
		{
			try
			{
				using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(Constants.Epic.EnrichmentTimeoutSeconds));
				CancellationToken cancellationToken = timeout.Token;

				GameModel? game = await EnrichInstallationAsync(installation, libraryIndex, playtime, builds, artwork, accessToken, cancellationToken);

				if (game != null)
				{
					games.Add(game);
				}
			}
			catch (Exception ex)
			{
				LogHelper.LogError(ex);
			}
		});

		return [.. games];
	}

	private static async Task<GameModel?> EnrichInstallationAsync(
		Installation installation,
		Dictionary<string, LibraryItem> library,
		Dictionary<string, int> playtime,
		List<Build> builds,
		Dictionary<string, Artwork> artwork,
		string accessToken,
		CancellationToken cancellationToken)
	{
		string catalogItemId = installation.CatalogItemId;
		string catalogNamespace = installation.CatalogNamespace;
		string appName = installation.ArtifactId;
		string installLocation = installation.InstallLocation.Replace("/", "\\");

		if (string.IsNullOrEmpty(catalogItemId) || string.IsNullOrEmpty(catalogNamespace) || string.IsNullOrEmpty(installLocation))
		{
			return null;
		}

		if (!Directory.Exists(installLocation))
		{
			return null;
		}

		library.TryGetValue(catalogItemId, out LibraryItem? libraryItem);

		if (!string.IsNullOrEmpty(libraryItem?.AppName))
		{
			appName = libraryItem.AppName;
		}

		string? slug = libraryItem?.Slug ?? installation.Slug;
		string? productId = libraryItem?.ProductId;
		string? offerId = null;
		string? productSlug = slug;

		JsonNode? offerSearch = await PostTlsNodeAsync(
			Constants.Epic.StoreGraphQlUrl,
			new JsonObject
			{
				["query"] = OfferQuery,
				["variables"] = new JsonObject
				{
					["allowCountries"] = Constants.Epic.Country,
					["country"] = Constants.Epic.Country,
					["locale"] = Constants.Epic.Locale,
					["count"] = 1,
					["namespace"] = catalogNamespace
				}
			},
			cancellationToken);

		JsonNode? searchElement = offerSearch?["data"]?["Catalog"]?["searchStore"]?["elements"] is JsonArray elements && elements.Count > 0 ? elements[0] : null;

		offerId = searchElement?["id"]?.GetValue<string>();

		if (searchElement?["catalogNs"]?["mappings"] is JsonArray mappings)
		{
			JsonNode? home = mappings.FirstOrDefault(mapping => mapping?["pageType"]?.GetValue<string>() == "productHome")
				?? mappings.FirstOrDefault(mapping => mapping?["pageType"]?.GetValue<string>() == "offer")
				?? mappings.FirstOrDefault();

			if (home != null)
			{
				productSlug = home["pageSlug"]?.GetValue<string>() ?? productSlug;
				productId = home["productId"]?.GetValue<string>() ?? productId;
			}
		}

		if (string.IsNullOrEmpty(productSlug))
		{
			productSlug = searchElement?["productSlug"]?.GetValue<string>() ?? searchElement?["urlSlug"]?.GetValue<string>() ?? slug;
		}

		if (string.IsNullOrEmpty(offerId))
		{
			if (catalogItemId != "6e563a2c0f5f46e3b4e88b5f4ed50cca")
			{
				LogHelper.LogError(new InvalidOperationException($"Failed to get offerId for {catalogItemId}"), $"Failed to get offerId for game {installation.Title}, {catalogItemId}");
			}

			return null;
		}

		string manifestUrl = $"{Constants.Epic.CatalogServiceUrl}/catalog/api/shared/namespace/{catalogNamespace}/bulk/items?id={catalogItemId}&includeDLCDetails=false&includeMainGameDetails=true&country={Constants.Epic.Country}&locale={Constants.Epic.Locale}";
		string manifestFallbackUrl = $"{Constants.Epic.CatalogServiceFallbackUrl}/catalog/api/shared/namespace/{catalogNamespace}/bulk/items?id={catalogItemId}&includeDLCDetails=false&includeMainGameDetails=true&country={Constants.Epic.Country}&locale={Constants.Epic.Locale}";
		string offerUrl = $"{Constants.Epic.CatalogServiceUrl}/catalog/api/shared/bulk/offers?id={offerId}&returnItemDetails=true&country={Constants.Epic.Country}&locale={Constants.Epic.Locale}";
		string offerFallbackUrl = $"{Constants.Epic.CatalogServiceFallbackUrl}/catalog/api/shared/bulk/offers?id={offerId}&returnItemDetails=true&country={Constants.Epic.Country}&locale={Constants.Epic.Locale}";
		string productOfferUrl = $"{Constants.Epic.PlatformServiceUrl}/{productId}/offers/{offerId}?country={Constants.Epic.Country}&locale={Constants.Epic.Locale}&store=EGS";
		string ageRatingUrl = $"{Constants.Epic.PlatformServiceUrl}/{productId}/offers/{offerId}/age-rating?country={Constants.Epic.Country}&locale={Constants.Epic.Locale}&store=EGS";

		Task<JsonNode?> manifestTask = FetchCascadeAsync(manifestUrl, manifestFallbackUrl, accessToken, cancellationToken);
		Task<JsonNode?> offerTask = FetchCascadeAsync(offerUrl, offerFallbackUrl, accessToken, cancellationToken);
		Task<JsonNode?> ratingTask = FetchRatingAsync(catalogNamespace, cancellationToken);
		Task<JsonNode?> productOfferTask = GetTlsNodeAsync(productOfferUrl, cancellationToken);
		Task<JsonNode?> ageRatingTask = GetTlsNodeAsync(ageRatingUrl, cancellationToken);

		await Task.WhenAll(manifestTask, offerTask, ratingTask, productOfferTask, ageRatingTask).ConfigureAwait(false);

		JsonNode? manifestData = await manifestTask;
		JsonNode? offerData = await offerTask;
		JsonNode? ratingData = await ratingTask;
		JsonNode? productOfferData = await productOfferTask;
		JsonNode? ageRatingData = await ageRatingTask;

		JsonNode? offerEntry = offerData?[offerId];
		JsonNode? manifestEntry = manifestData?[catalogItemId];
		string? description = offerEntry?["offerType"]?.GetValue<string>() == "BASE_GAME"
			? offerEntry?["description"]?.GetValue<string>()
			: null;

		description ??= manifestEntry?["description"]?.GetValue<string>() ?? libraryItem?.Description;
		string? developer = offerEntry?["seller"]?["name"]?.GetValue<string>()
			?? manifestEntry?["developer"]?.GetValue<string>()
			?? libraryItem?.Developer;

		var keyImages = new List<Image>();

		if (manifestEntry?["keyImages"] is JsonArray manifestImages)
		{
			foreach (JsonNode? image in manifestImages)
			{
				string? url = image?["url"]?.GetValue<string>();

				if (!string.IsNullOrEmpty(url))
				{
					keyImages.Add(new Image { Type = image?["type"]?.GetValue<string>() ?? string.Empty, Url = url });
				}
			}
		}

		if (keyImages.Count == 0 && libraryItem?.KeyImages.Count > 0)
		{
			keyImages.AddRange(libraryItem.KeyImages);
		}

		string title = offerEntry?["title"]?.GetValue<string>()
			?? libraryItem?.Title
			?? installation.Title
			?? appName;

		string artifactId = installation.ArtifactId;

		if (string.IsNullOrEmpty(artifactId))
		{
			artifactId = manifestEntry?["releaseInfo"] is JsonArray releaseInfo && releaseInfo.Count > 0
				? releaseInfo[0]?["appId"]?.ToString() ?? string.Empty
				: string.Empty;
		}

		if (string.IsNullOrEmpty(artifactId))
		{
			artifactId = libraryItem?.ArtifactId ?? string.Empty;

			LogHelper.LogError(new InvalidOperationException($"Failed to get artifactId for {catalogItemId}"), $"Failed to get artifactId for game {title}, {catalogItemId}");
		}

		string playTime = FormatPlaytime(playtime.TryGetValue(artifactId, out int seconds) ? seconds : 0);

		string? currentVersion = installation.Version ?? manifestEntry?["AppVersionString"]?.GetValue<string>();
		string? latestVersion = builds.FirstOrDefault(build => string.Equals(build.AppName, appName, StringComparison.OrdinalIgnoreCase))?.BuildVersion;

		if (string.IsNullOrEmpty(currentVersion))
		{
			currentVersion = latestVersion;
		}

		string? releaseDateValue = offerEntry?["releaseDate"]?.GetValue<string>();
		DateTimeOffset releaseDate = DateTimeOffset.TryParse(releaseDateValue, out DateTimeOffset parsedRelease) ? parsedRelease : DateTimeOffset.MinValue;

		long? sizeBytes = installation.InstallSize;

		if (!sizeBytes.HasValue || sizeBytes.Value <= 0)
		{
			sizeBytes = new DirectoryInfo(installLocation).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length);
		}

		List<GameMediaModel> media = await CollectMediaAsync(offerEntry, artwork, productSlug, cancellationToken);

		string? ratingDescription = ageRatingData?["ageRating"]?["contentDescriptors"] is JsonArray descriptors
			? string.Join(", ", descriptors.Select(descriptor => descriptor?.ToString()).Where(value => !string.IsNullOrWhiteSpace(value)))
			: null;

		string? interactiveElements = ageRatingData?["ageRating"]?["interactiveElements"] is JsonArray interactive
			? string.Join(", ", interactive.Select(element => element?.ToString()).Where(value => !string.IsNullOrWhiteSpace(value)))
			: null;

		var game = new GameModel
		{
			Launcher = installation.Provider,
			CatalogNamespace = catalogNamespace,
			CatalogItemId = catalogItemId,
			AppName = appName,
			InstallLocation = installLocation,
			LaunchCommand = installation.LaunchCommand,
			LaunchExecutable = installation.LaunchExecutable?.Replace("/", "\\"),
			ProcessNames = installation.ProcessNames,
			ArtifactId = artifactId,
			UpdateIsAvailable = !installation.IsComplete || (latestVersion != null && latestVersion != currentVersion),
			IsComplete = installation.IsComplete,
			ImageUrl = keyImages.FirstOrDefault(image => image.Type == "DieselGameBoxTall")?.Url,
			BackgroundImageUrl = keyImages.FirstOrDefault(image => image.Type == "DieselGameBox")?.Url,
			Title = title,
			Developers = developer,
			Genres = ResolveTags(productOfferData, "genres", libraryItem?.Genres),
			Features = ResolveTags(productOfferData, "features", libraryItem?.Features),
			Rating = ratingData?["data"]?["RatingsPolls"]?["getProductResult"]?["averageRating"]?.GetValue<double?>() ?? 0.0d,
			PlayTime = playTime,
			AgeRatingUrl = ageRatingData?["ageRating"]?["ratingImage"]?.ToString(),
			AgeRatingTitle = ageRatingData?["ageRating"]?["title"]?.ToString(),
			AgeRatingDescription = ratingDescription,
			Elements = interactiveElements,
			Description = description,
			Media = media,
			ReleaseDate = releaseDate.ToString("d"),
			Size = sizeBytes >= 1_000_000_000L ? $"{sizeBytes.Value / 1_000_000_000d:F1} GB" : $"{sizeBytes.Value / 1_000_000d:F2} MB",
			Version = currentVersion
		};

		if (keyImages.FirstOrDefault(image => image.Type == "DieselGameBox") == null)
		{
			LogHelper.LogError(new UriFormatException($"No background image found for game: {title} ({installation.Provider})"));
		}

		return game;
	}

	private static async Task<List<GameMediaModel>> CollectMediaAsync(JsonNode? offerEntry, Dictionary<string, Artwork> artwork, string? slug, CancellationToken cancellationToken)
	{
		var media = new List<GameMediaModel>();

		if (offerEntry?["keyImages"] is JsonArray keyImages)
		{
			foreach (JsonNode? image in keyImages)
			{
				string? type = image?["type"]?.GetValue<string>();
				string? url = image?["url"]?.GetValue<string>();

				if (type == "featuredMedia")
				{
					if (!string.IsNullOrEmpty(url) && !media.Any(existing => existing.Url == url))
					{
						media.Add(new GameMediaModel { Url = url, MediaType = GameMediaType.Screenshot });
					}
				}
				else if (type == "heroCarouselVideo" && !string.IsNullOrEmpty(url))
				{
					string? videoUrl = await ResolveHeroVideoAsync(url);

					if (!string.IsNullOrEmpty(videoUrl) && !media.Any(existing => existing.Url == videoUrl))
					{
						media.Add(new GameMediaModel { Url = videoUrl, ThumbnailUrl = ExtractVideoThumbnail(url), MediaType = GameMediaType.Video });
					}
				}
			}
		}

		if (media.Count == 0 && !string.IsNullOrEmpty(slug) && artwork.TryGetValue(slug, out Artwork? art))
		{
			media.AddRange(GameMediaModel.CreateScreenshots(art.Media));
		}

		if (media.Count > 0 || string.IsNullOrEmpty(slug))
		{
			return media;
		}

		JsonNode? cms = await GetTlsNodeAsync($"{Constants.Epic.StoreProductUrl}/{Constants.Epic.Locale}/content/products/{slug}", cancellationToken);

		if (cms?["pages"] is not JsonArray pages)
		{
			return media;
		}

		foreach (JsonNode? page in pages.OrderByDescending(page => page?["type"]?.GetValue<string>() == "productHome"))
		{
			CollectCarouselMedia(page?["data"]?["carousel"]?["items"], media);
			CollectGalleryMedia(page?["data"]?["gallery"]?["galleryImages"], media);

			if (media.Count > 0)
			{
				break;
			}
		}

		return media;
	}

	private static async Task<string?> ResolveHeroVideoAsync(string url)
	{
		bool isQuicksilver = url.StartsWith("com.epicgames.video.qs://", StringComparison.OrdinalIgnoreCase);
		string? videoId = null;
		int schemeEnd = url.IndexOf("://", StringComparison.Ordinal);

		if (schemeEnd >= 0)
		{
			string value = url[(schemeEnd + 3)..];
			int queryIndex = value.IndexOf('?');
			videoId = queryIndex >= 0 ? value[..queryIndex] : value;
		}

		if (string.IsNullOrEmpty(videoId))
		{
			return null;
		}

		string endpoint = isQuicksilver ? "qs-videos" : "videos";
		TlsResponse response = await Tls.Value.GetAsync($"https://store.epicgames.com/proxy/api/video/{endpoint}/{videoId}");

		if (!response.IsSuccess || string.IsNullOrEmpty(response.Body) || ParseNode(response.Body) is not JsonObject videoJson)
		{
			return null;
		}

		IEnumerable<string?>? outputs = null;

		if (videoJson["output"] is JsonArray quickOutputs)
		{
			outputs = quickOutputs.Select(output => output?.GetValue<string>());
		}
		else if (videoJson["outputs"] is JsonArray legacyOutputs)
		{
			outputs = legacyOutputs.OfType<JsonObject>().Select(output => output["url"]?.GetValue<string>());
		}

		return outputs?
			.Where(outputUrl => !string.IsNullOrEmpty(outputUrl) && (outputUrl.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) || outputUrl.Contains(".mp4", StringComparison.OrdinalIgnoreCase) || outputUrl.Contains(".webm", StringComparison.OrdinalIgnoreCase)))
			.Where(outputUrl => !outputUrl!.Contains(".mpd", StringComparison.OrdinalIgnoreCase))
			.OrderBy(outputUrl => outputUrl!.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) ? 0 : outputUrl.Contains(".mp4", StringComparison.OrdinalIgnoreCase) ? 1 : 2)
			.FirstOrDefault();
	}

	private static string? ExtractVideoThumbnail(string url)
	{
		int schemeEnd = url.IndexOf("://", StringComparison.Ordinal);

		if (schemeEnd < 0)
		{
			return null;
		}

		string value = url[(schemeEnd + 3)..];
		int queryIndex = value.IndexOf('?');

		if (queryIndex < 0)
		{
			return null;
		}

		foreach (string parameter in value[(queryIndex + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
		{
			int equalsIndex = parameter.IndexOf('=');

			if (equalsIndex > 0 && parameter[..equalsIndex] == "cover")
			{
				return Uri.UnescapeDataString(parameter[(equalsIndex + 1)..]);
			}
		}

		return null;
	}

	private static void CollectCarouselMedia(JsonNode? carouselItems, List<GameMediaModel> media)
	{
		if (carouselItems is not JsonArray items)
		{
			return;
		}

		foreach (JsonNode? item in items)
		{
			if (item == null)
			{
				continue;
			}

			string? imageUrl = item["image"]?["src"]?.GetValue<string>();
			JsonNode? video = item["video"];
			string? thumbnailUrl = video?["poster"]?.GetValue<string>() ?? video?["thumbnail"]?.GetValue<string>();
			string? videoUrl = null;

			if (video?["recipes"]?.GetValue<string>() is string recipesJson && !string.IsNullOrEmpty(recipesJson))
			{
				videoUrl = ResolveRecipeVideo(recipesJson, ref thumbnailUrl);
			}

			if (!string.IsNullOrEmpty(videoUrl))
			{
				media.Add(new GameMediaModel { Url = videoUrl, ThumbnailUrl = imageUrl ?? thumbnailUrl, MediaType = GameMediaType.Video });
			}
			else if (!string.IsNullOrEmpty(imageUrl))
			{
				media.Add(new GameMediaModel { Url = imageUrl, MediaType = GameMediaType.Screenshot });
			}
			else if (!string.IsNullOrEmpty(thumbnailUrl))
			{
				media.Add(new GameMediaModel { Url = thumbnailUrl, MediaType = GameMediaType.Screenshot });
			}
		}
	}

	private static string? ResolveRecipeVideo(string recipesJson, ref string? thumbnailUrl)
	{
		JsonNode? recipes = ParseNode(recipesJson);

		if (recipes is not JsonObject root)
		{
			return null;
		}

		if (root["thumbnail"]?.GetValue<string>() is string thumbnail && !string.IsNullOrEmpty(thumbnail))
		{
			thumbnailUrl ??= thumbnail;
		}

		if (root["output"] is JsonArray outputs)
		{
			return outputs
				.Select(output => output?.GetValue<string>())
				.Where(outputUrl => !string.IsNullOrEmpty(outputUrl) && (outputUrl.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) || outputUrl.Contains(".mp4", StringComparison.OrdinalIgnoreCase)))
				.OrderBy(outputUrl => outputUrl!.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
				.FirstOrDefault();
		}

		string? videoUrl = null;

		foreach (KeyValuePair<string, JsonNode?> recipe in root)
		{
			if (recipe.Value is not JsonArray variants)
			{
				continue;
			}

			foreach (JsonNode? variant in variants)
			{
				if (variant?["outputs"] is not JsonArray recipeOutputs)
				{
					continue;
				}

				foreach (JsonNode? output in recipeOutputs)
				{
					string? outputUrl = output?["url"]?.GetValue<string>();

					if (!string.IsNullOrEmpty(outputUrl) && (outputUrl.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) || outputUrl.Contains(".mp4", StringComparison.OrdinalIgnoreCase)))
					{
						videoUrl ??= outputUrl;

						if (outputUrl.Contains(".m3u8", StringComparison.OrdinalIgnoreCase))
						{
							videoUrl = outputUrl;
						}
					}

					if (output?["key"]?.GetValue<string>() == "thumbnail" && !string.IsNullOrEmpty(outputUrl))
					{
						thumbnailUrl ??= outputUrl;
					}
				}
			}
		}

		return videoUrl;
	}

	private static void CollectGalleryMedia(JsonNode? galleryImages, List<GameMediaModel> media)
	{
		if (galleryImages is not JsonArray images)
		{
			return;
		}

		foreach (JsonNode? image in images)
		{
			if (image?["src"]?.GetValue<string>() is string source && !string.IsNullOrEmpty(source))
			{
				media.Add(new GameMediaModel { Url = source, MediaType = GameMediaType.Screenshot });
			}
		}
	}

	private static List<string> ResolveTags(JsonNode? productOfferData, string group, List<string>? fallback)
	{
		if (productOfferData?["tags"]?[group] is JsonArray tags)
		{
			List<string> names = [.. tags
				.Select(tag => tag?["name"]?.GetValue<string>())
				.Where(name => !string.IsNullOrWhiteSpace(name))
				.Select(name => name!)];

			if (names.Count > 0)
			{
				return names;
			}
		}

		return fallback ?? [];
	}

	private static async Task<JsonNode?> FetchCascadeAsync(string url, string fallbackUrl, string accessToken, CancellationToken cancellationToken)
	{
		return await GetNodeAsync(url, accessToken, cancellationToken) ?? await GetNodeAsync(fallbackUrl, accessToken, cancellationToken);
	}

	private static async Task<JsonNode?> FetchRatingAsync(string catalogNamespace, CancellationToken cancellationToken)
	{
		try
		{
			return await PostTlsNodeAsync(
				Constants.Epic.StoreGraphQlUrl,
				new JsonObject
				{
					["query"] = RatingQuery,
					["variables"] = new JsonObject
					{
						["sandboxId"] = catalogNamespace,
						["locale"] = Constants.Epic.Locale
					}
				},
				cancellationToken);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			LogHelper.LogError(ex, $"Failed to load rating data for sandbox {catalogNamespace}");
			return null;
		}
	}

	internal static async Task<JsonNode?> GetNodeAsync(string url, string? accessToken, CancellationToken cancellationToken)
	{
		try
		{
			using HttpResponseMessage response = await SendAsync(HttpMethod.Get, url, accessToken, null, cancellationToken);

			if (!response.IsSuccessStatusCode)
			{
				return null;
			}

			return ParseNode(await response.Content.ReadAsStringAsync(cancellationToken));
		}
		catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
		{
			return null;
		}
	}

	internal static async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string? accessToken, HttpContent? content, CancellationToken cancellationToken)
	{
		using var request = new HttpRequestMessage(method, url) { Content = content };

		if (!string.IsNullOrEmpty(accessToken))
		{
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
		}

		return await Client.SendAsync(request, cancellationToken);
	}

	private static async Task<JsonNode?> PostTlsNodeAsync(string url, JsonObject payload, CancellationToken cancellationToken)
	{
		TlsResponse response = await Tls.Value.PostAsync(url, payload.ToJsonString(), new Dictionary<string, string> { { "Content-Type", "application/json" } });

		return response.IsSuccess ? ParseNode(response.Body ?? "") : null;
	}

	private static async Task<JsonNode?> GetTlsNodeAsync(string url, CancellationToken cancellationToken)
	{
		TlsResponse response = await Tls.Value.GetAsync(url);

		return response.IsSuccess ? ParseNode(response.Body ?? "") : null;
	}

	internal static JsonNode? ParseNode(string content)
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

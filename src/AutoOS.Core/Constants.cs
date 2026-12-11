using System.Globalization;
using DevWinUI;

namespace AutoOS.Core;

public static class Constants
{
	public static class App
	{
		public static readonly string RootDirectoryPath = Path.Combine(PathHelper.GetAppDataFolderPath(), ProcessInfoHelper.ProductNameAndVersion);
		public static readonly string AppConfigPath = Path.Combine(RootDirectoryPath, "AppConfig.json");
	}

	public static class Device
	{
		public static readonly Guid DisplayClassGuid = new("4d36e968-e325-11ce-bfc1-08002be10318");
		public static readonly Guid UsbClassGuid = new("36fc9e60-c465-11cf-8056-444553540000");
		public static readonly Guid NetClassGuid = new("4d36e972-e325-11ce-bfc1-08002be10318");
		public static readonly Guid HdAudioClassGuid = new("4d36e96c-e325-11ce-bfc1-08002be10318");
		public static readonly Guid AudioEndpointClassGuid = new("c166523c-fe0c-4a94-a586-f1a80cfbbf3e");
		public static readonly Guid SystemClassGuid = new("4d36e97d-e325-11ce-bfc1-08002be10318");
		public static readonly Guid OthersClassGuid = new("4d36e97e-e325-11ce-bfc1-08002be10318");
	}

	public static class Bios
	{
		public static readonly Guid SecureBootVarStoreGuid = new("7B59104A-C00D-4158-87FF-F04D6396A915");
		public static readonly Guid GlobalVariableGuid = new("8BE4DF61-93CA-11D2-AA0D-00E098032B8C");
	}

	public static class Sound
	{
		public static readonly Guid KSDATAFORMAT_SUBTYPE_PCM = new("00000001-0000-0010-8000-00aa00389b71");
		public static readonly Guid KSDATAFORMAT_SUBTYPE_IEEE_FLOAT = new("00000003-0000-0010-8000-00aa00389b71");
	}

	internal static class Epic
	{
		internal const string ProcessName = "EpicGamesLauncher";
		internal const string LauncherRelativePath = @"Epic Games\Launcher\EpicGamesLauncher.exe";
		internal const string DataDirectoryName = "com.epicgames.eglv2";
		internal const string SessionsDirectoryName = "sessions";
		internal const string SettingsFileName = "app-settings.json";
		internal const string AuthFileName = "auth.json";
		internal const string InstallationsFileName = "installations.jsonl";
		internal const string AccessTokenFileName = "access-token-prod.dpapi";
		internal const string LibraryCacheFileName = "library-cache.json";
		internal const string PlaytimeCacheFileName = "playtime-cache.json";
		internal const string CatalogCacheFileName = "catalog-cache.json";
		internal const string ProductArtCacheFileName = "product-art-cache.json";
		internal const string ProductMappingCacheFileName = "product-mapping-cache.json";
		internal const string DiskSizeCacheFileName = "disk-size-cache.json";
		internal const string ManifestSummaryDirectoryName = "manifest-summaries";
		internal const string DownloadQueueFileName = "queue.json";
		internal const string DownloadActivityFileName = "activity.json";
		internal const int MaximumDownloadActivityEntries = 50;
		internal const int LibraryPageSize = 100;
		internal const int EnrichmentTimeoutSeconds = 5;
		internal const int MaxChunkWorkers = 32;
		internal const int MaxChunkAttempts = 4;
		internal const int StallWindowSize = 100;
		internal const double StallFloorSeconds = 20d;
		internal const double StallCeilingSeconds = 60d;
		internal const long ProgressReportIntervalMilliseconds = 100;
		internal const uint ManifestMagic = 0x44BEC00C;
		internal const uint ChunkMagic = 0xB1FE3AA2;
		internal const string CredentialTarget = "credentials.com.epicgames.eglv2.prod";
		internal const string DesktopClientId = "c85f4c6238b04d3399bc0080e83b83fc";
		internal const string DesktopClientSecret = "1371757d-23ee-4676-90cc-f6948e98b7ed";
		internal const string LauncherClientId = "34a02cf8f4414e29b15921876da36f9a";
		internal const string LauncherClientSecret = "daafbccc737745039dffe53d94fc76cf";
		internal const string AccountServiceUrl = "https://account-public-service-prod.ol.epicgames.com";
		internal const string AccountServiceFallbackUrl = "https://account-public-service-prod03.ol.epicgames.com";
		internal const string LibraryServiceUrl = "https://library-service.live.use1a.on.epicgames.com";
		internal const string LauncherServiceUrl = "https://launcher-public-service-prod.ol.epicgames.com";
		internal const string LauncherServiceFallbackUrl = "https://launcher-public-service-prod06.ol.epicgames.com";
		internal const string CatalogServiceUrl = "https://catalog-public-service-prod.ol.epicgames.com";
		internal const string CatalogServiceFallbackUrl = "https://catalog-public-service-prod06.ol.epicgames.com";
		internal const string StoreGraphQlUrl = "https://store.epicgames.com/graphql";
		internal const string StoreProductUrl = "https://store-content-ipv4.ak.epicgames.com/api";
		internal const string PlatformServiceUrl = "https://egs-platform-service.store.epicgames.com/api/v1/egs/products";
		internal static string Locale => CultureInfo.CurrentCulture.Name;
		internal static string Country => new RegionInfo(CultureInfo.CurrentCulture.Name).TwoLetterISORegionName.ToUpperInvariant();
	}
}

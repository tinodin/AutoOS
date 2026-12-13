using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AutoOS.Core.Common;
using AutoOS.Core.Helpers.Logging;
using AutoOS.Core.Helpers.Processes;
using DevWinUI;
using Downloader;

namespace AutoOS.Core.Helpers.Download;

public static partial class DownloadHelper
{
	private static readonly HttpClient httpClient = new()
	{
		DefaultRequestHeaders =
		{
			UserAgent =
			{
				new ProductInfoHeaderValue("AutoOS", ProcessInfoHelper.Version)
			}
		}
	};

	public static Task Download(string url, string path, string? file = null, IStatusReporter? reporter = null, string? sha256 = null)
	{
		return Download(new[] { url }, path, file != null ? new[] { file } : null, reporter, sha256 != null ? new string?[] { sha256 } : null);
	}

	public static async Task DownloadGitHubReleaseAssetAsync(string repository, string path, Func<string, bool> assetNameMatcher, string? file = null, bool includePrerelease = false, IStatusReporter? reporter = null)
	{
		using var document = JsonDocument.Parse(await GetStringAsync($"https://api.github.com/repos/{repository}/releases?per_page=100"));
		JsonElement release = document.RootElement.EnumerateArray().FirstOrDefault(r =>
			(includePrerelease || !r.GetProperty("prerelease").GetBoolean()) &&
			r.GetProperty("assets").EnumerateArray().Any(a => assetNameMatcher(a.GetProperty("name").GetString() ?? string.Empty)));

		if (release.ValueKind == JsonValueKind.Undefined)
			throw new InvalidOperationException($"No release asset found for {repository}");

		JsonElement asset = release.GetProperty("assets").EnumerateArray().First(a => assetNameMatcher(a.GetProperty("name").GetString() ?? string.Empty));
		string url = asset.GetProperty("browser_download_url").GetString() ?? string.Empty;
		string? sha256 = asset.TryGetProperty("digest", out JsonElement digestElement) && digestElement.GetString() is { } digest && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest["sha256:".Length..] : null;

		await Download(url, path, file, reporter, sha256);
	}

	[GeneratedRegex("\"name\":\"([^\"]+)\"")]
	private static partial Regex JsonNameRegex();

	[GeneratedRegex(@"InstallerUrl:\s*(\S+)")]
	private static partial Regex InstallerUrlRegex();

	[GeneratedRegex(@"InstallerSha256:\s*(\S+)")]
	private static partial Regex InstallerSha256Regex();

	public static async Task<List<string>> GetWingetManifestVersionsAsync(string manifestPath)
	{
		string html = await GetStringAsync($"https://github.com/microsoft/winget-pkgs/tree/master/manifests/{manifestPath}");
		return [.. JsonNameRegex().Matches(html).Select(match => match.Groups[1].Value).Distinct()];
	}

	public static async Task<string> GetLatestWingetVersionAsync(string manifestPath)
	{
		string? version = (await GetWingetManifestVersionsAsync(manifestPath))
			.Where(name => Version.TryParse(name, out _))
			.MaxBy(name => Version.Parse(name));

		return version ?? throw new InvalidOperationException($"No winget manifest versions found for {manifestPath}");
	}

	public static async Task DownloadWingetInstallerAsync(string manifestPath, string version, string path, string file, IStatusReporter? reporter = null)
	{
		string[] segments = manifestPath.Split('/');
		string yaml = await GetStringAsync($"https://raw.githubusercontent.com/microsoft/winget-pkgs/master/manifests/{manifestPath}/{version}/{segments[^2]}.{segments[^1]}.installer.yaml");
		Match urlMatch = InstallerUrlRegex().Match(yaml);
		Match sha256Match = InstallerSha256Regex().Match(yaml);
		await Download(urlMatch.Groups[1].Value, path, file, reporter, sha256Match.Success ? sha256Match.Groups[1].Value : null);
	}

	public static string? GetSha256Hash(string checksums, string fileName)
	{
		foreach (string line in checksums.Split('\n', StringSplitOptions.RemoveEmptyEntries))
		{
			string trimmed = line.Trim();
			int separatorIndex = trimmed.IndexOf(' ');
			if (separatorIndex <= 0 || trimmed.Length - separatorIndex <= 1)
				continue;

			string hash = trimmed[..separatorIndex];
			string name = trimmed[(separatorIndex + 1)..].Trim().TrimStart('*').Trim();
			if (name.Equals(fileName, StringComparison.OrdinalIgnoreCase) && hash.Length == 64)
				return hash;
		}

		return null;
	}

	public static async Task<string> GetStringAsync(string url)
	{
		for (int attempt = 1; ; attempt++)
		{
			try
			{
				return await httpClient.GetStringAsync(url);
			}
			catch (Exception ex) when (attempt < 3 && ex is HttpRequestException or IOException or TaskCanceledException)
			{
				await Task.Delay(TimeSpan.FromSeconds(2));
			}
		}
	}

	private static async Task<bool> VerifyHashAsync(string path, string sha256)
	{
		await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
		byte[] actual = await SHA256.HashDataAsync(stream);
		return actual.AsSpan().SequenceEqual(Convert.FromHexString(sha256));
	}

	public static async Task Download(IEnumerable<string> urls, string path, IEnumerable<string>? files = null, IStatusReporter? reporter = null, IEnumerable<string?>? hashes = null)
	{
		const int maxAttempts = 3;

		for (int downloadAttempt = 1; downloadAttempt <= maxAttempts; downloadAttempt++)
		{
			try
			{
				Directory.CreateDirectory(path);
				var urlList = urls.ToList();
				List<string> fileList = files?.ToList() ?? [];
				long totalBytesDownloaded = 0;
				DateTime lastLoggedTime = DateTime.MinValue;
				double lastSpeedMB = 0;
				DateTime startTime = DateTime.Now;

				long totalBytes = 0;
				foreach (string url in urlList)
				{
					try
					{
						using var headRequest = new HttpRequestMessage(HttpMethod.Head, url);
						headRequest.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/125.0.0.0 Safari/537.36");
						using HttpResponseMessage response = await httpClient.SendAsync(headRequest, HttpCompletionOption.ResponseHeadersRead);
						if (response.Content.Headers.ContentLength.HasValue)
						{
							totalBytes += response.Content.Headers.ContentLength.Value;
						}
					}
					catch { }
				}
				double totalSizeMB = totalBytes / (1024.0 * 1024.0);

				for (int i = 0; i < urlList.Count; i++)
				{
					string url = urlList[i];
					string? file = fileList.Count > i ? fileList[i] : null;
					string fileName = string.IsNullOrWhiteSpace(file) ? Path.GetFileName(url) : file;
					string destination = Path.Combine(path, fileName);

					if (url.Contains("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase))
					{
						using (HttpResponseMessage response = await httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
						{
							response.EnsureSuccessStatusCode();
							using Stream contentStream = await response.Content.ReadAsStreamAsync();
							using var fileStream = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 8192, true);
							await contentStream.CopyToAsync(fileStream);
							totalBytesDownloaded = new FileInfo(destination).Length;
						}
						if (urlList.Count == 1)
						{
							reporter?.Report(progress: 100);
						}
						continue;
					}

					DownloadConfiguration config = new()
					{
						MaxTryAgainOnFailure = 8,
						EnableAutoResumeDownload = true,
						ParallelDownload = true,
						ChunkCount = 4,
						ParallelCount = 4,
						HttpClientTimeout = 300000,
						CheckDiskSizeBeforeDownload = true,
						MinimumChunkSize = 1024 * 1024,
						RequestConfiguration = new RequestConfiguration
						{
							Headers = new WebHeaderCollection
							{
								{ "User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/125.0.0.0 Safari/537.36" },
								{ "Accept", "*/*" },
								{ "Accept-Language", "en-US,en;q=0.9" },
								{ "Connection", "keep-alive" }
							}
						}
					};

					if (url.Contains("download.blender.org", StringComparison.OrdinalIgnoreCase))
						config.ParallelDownload = false;

					if (url.Contains("www2.ati.com", StringComparison.OrdinalIgnoreCase))
					{
						config.RequestConfiguration = new RequestConfiguration
						{
							Headers = new WebHeaderCollection
							{
								{ "Referer", "http://support.amd.com" },
								{ "Accept", "*/*" },
								{ "User-Agent", "AMD Catalyst Install Manager/0.0" },
								{ "Cache-Control", "no-cache" },
								{ "Connection", "Keep-Alive" }
							}
						};
					}

					string stalePartFile = destination + ".download";

					if (File.Exists(stalePartFile))
					{
						try
						{
							File.Delete(stalePartFile);
						}
						catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
						{
						}
					}

					DownloadBuilder downloadBuilder = DownloadBuilder.New()
						.WithUrl(url)
						.WithDirectory(path)
						.WithFileName(file)
						.WithConfiguration(config);

					using IDownload download = downloadBuilder.Build();
					long fileBytesDownloaded = 0;
					long fileTotalBytes = 0;
					Exception? downloaderError = null;
					DateTime downloaderStartTime = DateTime.Now;

					if (urlList.Count == 1)
					{
						double singleTotalSizeMB = 0;
						download.DownloadProgressChanged += (sender, e) =>
						{
							if ((DateTime.Now - lastLoggedTime).TotalMilliseconds < 100)
								return;
							lastLoggedTime = DateTime.Now;

							lastSpeedMB = e.BytesPerSecondSpeed / (1024.0 * 1024.0);
							double receivedMB = e.ReceivedBytesSize / (1024.0 * 1024.0);
							singleTotalSizeMB = e.TotalBytesToReceive / (1024.0 * 1024.0);
							double percentage = e.ProgressPercentage;

							reporter?.Report($"{lastSpeedMB:F1} MB/s - {receivedMB:F2} MB of {singleTotalSizeMB:F2} MB", percentage, false);
						};

						download.DownloadFileCompleted += (sender, e) =>
						{
							if (e.Error == null)
							{
								reporter?.Report($"{lastSpeedMB:F1} MB/s - {singleTotalSizeMB:F2} MB of {singleTotalSizeMB:F2} MB", 100, false);
							}
							else
							{
								downloaderError = e.Error;
							}
						};
					}
					else
					{
						download.DownloadProgressChanged += (sender, e) =>
						{
							if ((DateTime.Now - lastLoggedTime).TotalMilliseconds < 100)
								return;
							lastLoggedTime = DateTime.Now;

							fileBytesDownloaded = e.ReceivedBytesSize;
							fileTotalBytes = e.TotalBytesToReceive;
							lastSpeedMB = e.BytesPerSecondSpeed / (1024.0 * 1024.0);
							double combinedDownloadedMB = (totalBytesDownloaded + fileBytesDownloaded) / (1024.0 * 1024.0);
							double percentage = totalSizeMB > 0 ? (combinedDownloadedMB / totalSizeMB) * 100.0 : ((double)(i + 1) / urlList.Count) * 100.0;

							reporter?.Report($"{lastSpeedMB:F1} MB/s - {combinedDownloadedMB:F2} MB of {totalSizeMB:F2} MB", percentage, false);
						};

						download.DownloadFileCompleted += (sender, e) =>
						{
							if (e.Error == null)
							{
								totalBytesDownloaded += fileTotalBytes;
							}
							else
							{
								downloaderError = e.Error;
							}
						};
					}

					await download.StartAsync();
					DateTime downloaderEndTime = DateTime.Now;

					if (urlList.Count == 1)
					{
						string singleFileName = download.Package?.FileName ?? (!string.IsNullOrEmpty(file) ? Path.Combine(path, file) : destination);
						long downloadedSize = File.Exists(singleFileName) ? new FileInfo(singleFileName).Length : -1;
						if (downloaderError != null || downloadedSize < 0 || (totalBytes > 0 && downloadedSize != totalBytes))
						{
							var errorDetails = new StringBuilder();
							DownloadPackage? package = download.Package;

							errorDetails.AppendLine($"Primary download failed for: {url}");
							errorDetails.AppendLine($"Package: Status={package?.Status}, SaveComplete={package?.IsSaveComplete}, FileName={package?.FileName}");
							if (totalBytes > 0)
								errorDetails.AppendLine($"Expected size: {totalBytes} bytes, downloaded: {downloadedSize} bytes");
							if (downloaderError != null)
								errorDetails.AppendLine($"Downloader error: {downloaderError.GetType().Name}: {downloaderError.Message}");
							files = Directory.Exists(path) ? Directory.GetFiles(path, "*", SearchOption.TopDirectoryOnly) : [];
							errorDetails.AppendLine($"Files in path: [{string.Join(", ", files.Select(Path.GetFileName))}]");

							HttpStatusCode? statusCode = null;
							string contentLength = "", acceptRanges = "", contentRange = "";
							try
							{
								using var headRequest = new HttpRequestMessage(HttpMethod.Head, url);
								if (config.RequestConfiguration?.Headers != null)
								{
									foreach (string headerName in config.RequestConfiguration.Headers.AllKeys)
										headRequest.Headers.TryAddWithoutValidation(headerName, config.RequestConfiguration.Headers[headerName]);
								}
								using HttpResponseMessage response = await httpClient.SendAsync(headRequest, HttpCompletionOption.ResponseHeadersRead);
								statusCode = response.StatusCode;
								try
								{ contentLength = response.Content.Headers.ContentLength?.ToString() ?? ""; }
								catch { }
								try
								{ acceptRanges = response.Headers.AcceptRanges.FirstOrDefault() ?? ""; }
								catch { }
								try
								{ contentRange = response.Content.Headers.ContentRange?.ToString() ?? ""; }
								catch { }
							}
							catch { }
							errorDetails.AppendLine(statusCode.HasValue ? $"HTTP Status Code: {(int)statusCode.Value} ({statusCode.Value})" : "HTTP status unknown");
							errorDetails.AppendLine($"Content-Length: {contentLength}, Accept-Ranges: {acceptRanges}, Content-Range: {contentRange}");

							Exception? fallbackError = null;
							DateTime httpClientStartTime = DateTime.Now;
							DateTime httpClientEndTime = DateTime.Now;
							if (!statusCode.HasValue || (int)statusCode.Value is >= 200 and <= 299)
							{
								for (int attempt = 0; attempt < 2; attempt++)
								{
									try
									{
										using var request = new HttpRequestMessage(HttpMethod.Get, url);
										if (config.RequestConfiguration?.Headers != null)
										{
											foreach (string headerName in config.RequestConfiguration.Headers.AllKeys)
												request.Headers.TryAddWithoutValidation(headerName, config.RequestConfiguration.Headers[headerName]);
										}
										using HttpResponseMessage response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
										if (response.IsSuccessStatusCode)
										{
											try
											{ contentLength = response.Content.Headers.ContentLength?.ToString() ?? ""; }
											catch { }
											try
											{ acceptRanges = response.Headers.AcceptRanges.FirstOrDefault() ?? ""; }
											catch { }
											try
											{ contentRange = response.Content.Headers.ContentRange?.ToString() ?? ""; }
											catch { }

											Directory.CreateDirectory(Path.GetDirectoryName(singleFileName)!);
											using Stream contentStream = await response.Content.ReadAsStreamAsync();
											using var fileStream = new FileStream(singleFileName!, FileMode.Create, FileAccess.Write, FileShare.None, 8192, true);

											totalBytes = response.Content.Headers.ContentLength ?? -1L;
											double clientTotalSizeMB = totalBytes / (1024.0 * 1024.0);
											byte[] buffer = new byte[81920];
											int bytesRead;
											long totalRead = 0;
											DateTime clientLastLoggedTime = DateTime.MinValue;

											while ((bytesRead = await contentStream.ReadAsync(buffer)) > 0)
											{
												await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead));
												totalRead += bytesRead;

												if ((DateTime.Now - clientLastLoggedTime).TotalMilliseconds >= 100)
												{
													clientLastLoggedTime = DateTime.Now;
													double elapsedSeconds = (DateTime.Now - startTime).TotalSeconds;
													double speedMB = elapsedSeconds > 0 ? (totalRead / (1024.0 * 1024.0)) / elapsedSeconds : 0;
													double receivedMB = totalRead / (1024.0 * 1024.0);
													double percentage = totalBytes > 0 ? (double)totalRead / totalBytes * 100.0 : 0;
													reporter?.Report(totalBytes > 0 ? $"{speedMB:F1} MB/s - {receivedMB:F2} MB of {clientTotalSizeMB:F2} MB" : $"{speedMB:F1} MB/s - {receivedMB:F2} MB", percentage, false);
												}
											}

											await fileStream.FlushAsync();
											httpClientEndTime = DateTime.Now;
										}

										break;
									}
									catch (Exception ex)
									{
										fallbackError = ex;
										if (attempt == 0)
											await Task.Delay(2000);
									}
								}
							}

							if (File.Exists(singleFileName) && new FileInfo(singleFileName).Length != 0 && (totalBytes <= 0 || new FileInfo(singleFileName).Length == totalBytes))
							{
								errorDetails.AppendLine("Fallback download succeeded");
								TimeSpan downloaderTime = downloaderEndTime - downloaderStartTime;
								TimeSpan httpClientTime = httpClientEndTime - httpClientStartTime;
								errorDetails.AppendLine($"Downloader took: {(downloaderTime.TotalMinutes >= 1 ? $"{(int)downloaderTime.TotalMinutes}min {downloaderTime.Seconds}sec" : $"{downloaderTime.Seconds}sec")}");
								errorDetails.AppendLine($"HttpClient took: {(httpClientTime.TotalMinutes >= 1 ? $"{(int)httpClientTime.TotalMinutes}min {httpClientTime.Seconds}sec" : $"{httpClientTime.Seconds}sec")}");
								LogHelper.LogError(new Exception(errorDetails.ToString(), downloaderError));
							}
							else
							{
								if (fallbackError != null)
									errorDetails.AppendLine($"Fallback download error: {fallbackError.GetType().Name}: {fallbackError.Message}");
								else if (!statusCode.HasValue || (int)statusCode.Value is >= 200 and <= 299)
									errorDetails.AppendLine("Fallback download completed but file still not found");
								else
									errorDetails.AppendLine($"Fallback download not attempted (HTTP {(int)statusCode.Value})");

								throw new FileNotFoundException(errorDetails.ToString(), singleFileName!, downloaderError);
							}
						}

						reporter?.Report(progress: 100, isIndeterminate: true);
					}
					else
					{
						if (downloaderError != null)
						{
							throw downloaderError;
						}
					}
				}

				if (hashes != null)
				{
					var hashList = hashes.ToList();
					for (int i = 0; i < urlList.Count && i < hashList.Count; i++)
					{
						string? sha256 = hashList[i];
						if (sha256 == null)
							continue;

						string fileName = fileList.Count > i && !string.IsNullOrWhiteSpace(fileList[i]) ? fileList[i] : Path.GetFileName(urlList[i]);
						string destination = Path.Combine(path, fileName);
						int attempt = 0;
						while (!await VerifyHashAsync(destination, sha256))
						{
							if (++attempt == 3)
								throw new InvalidDataException($"Hash mismatch for {destination} after {attempt} attempts");
							await Download(urlList[i], path, fileList.Count > i ? fileList[i] : null, reporter);
						}
					}
				}

				if (urlList.Count > 1)
				{
					reporter?.Report($"{totalSizeMB:F2} MB of {totalSizeMB:F2} MB", 100, false);
				}
				return;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				if (downloadAttempt == maxAttempts)
					throw;

				foreach (Process process in ProcessesHelper.GetLockingProcesses(path))
				{
					if (process.Id == Environment.ProcessId)
						continue;

					try
					{
						process.Kill();
						process.WaitForExit(5000);
					}
					catch
					{
					}
				}

				await Task.Delay(1000);
			}
		}
	}
}

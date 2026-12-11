using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using AutoOS.Core.Data.Models.Games.Epic;
using AutoOS.Core.Extensions;
using AutoOS.Core.Helpers.Logging;
using Microsoft.Win32;

namespace AutoOS.Core.Helpers.Games.Epic;

internal static class InstallHelper
{
	private static readonly HttpClient Client = new() { Timeout = Timeout.InfiniteTimeSpan };

	internal static bool HasPendingWork(string installLocation)
	{
		string cacheDirectory = Path.Combine(installLocation, ".egstore", "chunk_cache");

		return Directory.Exists(cacheDirectory)
			&& (File.Exists(Path.Combine(cacheDirectory, ".resume_manifest.bin"))
				|| Directory.EnumerateFiles(cacheDirectory, ".resume_checkpoint.*.jrnl").Any());
	}

	internal static async Task<bool> UpdateGameAsync(
		string dataDirectory,
		string accessToken,
		string? accountId,
		Installation installation,
		IProgress<DownloadProgress>? progress,
		Func<Task>? waitWhilePausedAsync,
		CancellationToken cancellationToken)
	{
		return await ExecuteAsync(dataDirectory, accessToken, accountId, installation, false, progress, waitWhilePausedAsync, cancellationToken);
	}

	internal static async Task<bool> VerifyGameAsync(
		string dataDirectory,
		string accessToken,
		string? accountId,
		Installation installation,
		IProgress<DownloadProgress>? progress,
		Func<Task>? waitWhilePausedAsync,
		CancellationToken cancellationToken)
	{
		return await ExecuteAsync(dataDirectory, accessToken, accountId, installation, true, progress, waitWhilePausedAsync, cancellationToken);
	}

	private static async Task<bool> ExecuteAsync(
		string dataDirectory,
		string accessToken,
		string? accountId,
		Installation installation,
		bool verify,
		IProgress<DownloadProgress>? progress,
		Func<Task>? waitWhilePausedAsync,
		CancellationToken cancellationToken)
	{
		string directory = installation.InstallLocation;
		string appKey = $"{installation.CatalogNamespace}:{installation.CatalogItemId}:{installation.ArtifactId}";
		string operationId = DownloadStateHelper.BeginOperation(dataDirectory, appKey, verify ? "verify" : "update", installation.InstallSize ?? 0L);

		try
		{
			cancellationToken.ThrowIfCancellationRequested();

			AssetElement? element = await AssetHelper.FetchAssetAsync(accessToken, installation.CatalogNamespace, installation.CatalogItemId, installation.ArtifactId, cancellationToken);

			if (element == null || element.Manifests.Count == 0 || string.IsNullOrEmpty(element.BuildVersion))
			{
				LogHelper.LogError(new InvalidOperationException("No Epic Games build information available"), $"Failed to get build info for {installation.Title ?? installation.ArtifactId}");

				return false;
			}

			if (verify && !string.IsNullOrEmpty(installation.Version) && !string.Equals(element.BuildVersion, installation.Version, StringComparison.Ordinal))
			{
				LogHelper.LogError(new InvalidOperationException("Installed build differs from the live build"), $"A newer build of {installation.Title ?? installation.ArtifactId} is available, update it instead of verifying");

				return false;
			}

			byte[]? rawManifest = await FetchManifestBytesAsync(element, cancellationToken);
			Manifest? manifest = rawManifest == null ? null : ManifestHelper.ParseManifest(rawManifest);

			if (manifest == null)
			{
				LogHelper.LogError(new InvalidDataException("Epic Games manifest unavailable"), $"Failed to download the manifest for {installation.Title ?? installation.ArtifactId}");

				return false;
			}

			Manifest? installed = ReadInstalledManifest(directory, installation.InstallationId);
			List<string> selectedTags = await ResolveTagsAsync(element, installation, cancellationToken);
			Manifest source = manifest;

			if (!verify && installed?.Meta.BuildId != null && manifest.Meta.BuildId != null
				&& !string.Equals(installed.Meta.BuildId, manifest.Meta.BuildId, StringComparison.Ordinal))
			{
				byte[]? deltaBytes = await FetchDeltaAsync(element, installed.Meta.BuildId, manifest.Meta.BuildId, cancellationToken);
				Manifest? delta = deltaBytes == null ? null : ManifestHelper.ParseManifest(deltaBytes);

				if (delta != null)
				{
					source = ManifestHelper.MergeDelta(manifest, delta);
				}
			}

			Plan? plan = verify
				? await BuildVerifyPlan(directory, manifest, installation, selectedTags, progress, waitWhilePausedAsync, cancellationToken)
				: BuildPlan(dataDirectory, directory, source, installed, installation, selectedTags);

			if (plan == null)
			{
				return verify;
			}

			bool needsCommit = plan.Todo.Count > 0
				|| plan.Removed.Count > 0
				|| (!verify && !string.Equals(installation.Version, element.BuildVersion, StringComparison.Ordinal));

			if (!needsCommit)
			{
				return true;
			}

			WriteResumeState(directory, element, manifest);

			try
			{
				await ApplyAsync(element, source, plan, directory, progress, waitWhilePausedAsync, cancellationToken);
			}
			catch
			{
				MarkInstallationIncomplete(dataDirectory, installation.InstallationId);
				throw;
			}

			Commit(directory, dataDirectory, accountId, installation, element, manifest, selectedTags, verify);
			ClearResumeState(directory);

			return true;
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch (Exception ex)
		{
			LogHelper.LogError(ex, $"Failed to {(verify ? "verify" : "update")} {installation.Title ?? installation.ArtifactId}");

			return false;
		}
		finally
		{
			DownloadStateHelper.EndOperation(dataDirectory, operationId);
		}
	}

	private static async Task<List<string>> ResolveTagsAsync(AssetElement element, Installation installation, CancellationToken cancellationToken)
	{
		if (element.SelectiveDownload.Count > 0)
		{
			List<SdComponent>? components = await AssetHelper.FetchSelectiveDownloadAsync(element, cancellationToken);

			if (components is { Count: > 0 })
			{
				return [.. components
					.Where(component => component.IsRequired || component.IsDefaultSelected)
					.SelectMany(component => component.Tags)
					.Distinct(StringComparer.OrdinalIgnoreCase)];
			}
		}

		return NormalizeTags(installation.Tags);
	}

	private static List<string> NormalizeTags(List<string> tags) =>
		tags.Count == 0 ? [string.Empty] : tags;

	private static Manifest? ReadInstalledManifest(string directory, string installationId)
	{
		string path = Path.Combine(directory, ".egstore", $"{installationId}.manifest");

		if (!File.Exists(path))
		{
			return null;
		}

		try
		{
			return ManifestHelper.ParseManifest(File.ReadAllBytes(path));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	private static async Task<byte[]?> FetchManifestBytesAsync(AssetElement element, CancellationToken cancellationToken)
	{
		foreach (ManifestMirror mirror in element.Manifests)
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

				byte[] data = await response.Content.ReadAsByteArrayAsync(cancellationToken);

				if (!string.IsNullOrEmpty(element.Hash)
					&& !string.Equals(Convert.ToHexString(SHA1.HashData(data)).ToLowerInvariant(), element.Hash, StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}

				return data;
			}
			catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
			{
				continue;
			}
		}

		return null;
	}

	private static async Task<byte[]?> FetchDeltaAsync(AssetElement element, string oldBuildId, string newBuildId, CancellationToken cancellationToken)
	{
		foreach (ManifestMirror mirror in element.Manifests)
		{
			int slash = mirror.Url.LastIndexOf('/');

			if (slash < 0)
			{
				continue;
			}

			string url = $"{mirror.Url[..slash]}/Deltas/{newBuildId}/{oldBuildId}.delta";

			try
			{
				using HttpResponseMessage response = await Client.GetAsync(url, cancellationToken);

				if (response.IsSuccessStatusCode)
				{
					return await response.Content.ReadAsByteArrayAsync(cancellationToken);
				}
			}
			catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
			{
				continue;
			}
		}

		return null;
	}

	private static Plan? BuildPlan(string dataDirectory, string directory, Manifest source, Manifest? installed, Installation installation, List<string> selectedTags)
	{
		List<ManifestFile> files = ManifestHelper.SelectFiles(source, selectedTags);
		List<ManifestFile> oldFiles = installed == null
			? []
			: ManifestHelper.SelectFiles(installed, NormalizeTags(installation.Tags));
		Dictionary<string, ManifestFile> oldIndex = oldFiles.ToDictionary(file => file.Filename, StringComparer.OrdinalIgnoreCase);
		HashSet<string>? protectedFiles = GetProtectedFiles(dataDirectory, directory, installation.InstallationId);

		var todo = new List<ManifestFile>();
		var sources = new Dictionary<string, List<SourceRange>>(StringComparer.OrdinalIgnoreCase);

		foreach (ManifestFile file in oldFiles)
		{
			long position = 0L;

			foreach (ChunkPart part in file.ChunkParts)
			{
				if (!sources.TryGetValue(part.Guid, out List<SourceRange>? ranges))
				{
					ranges = [];
					sources[part.Guid] = ranges;
				}

				ranges.Add(new SourceRange(file.Filename, position, part.Offset, part.Size));
				position += part.Size;
			}
		}

		var download = new Dictionary<string, ChunkInfo>(StringComparer.OrdinalIgnoreCase);
		long downloadSize = 0L;
		long reuseSize = 0L;

		foreach (ManifestFile file in files)
		{
			string target = Path.Combine(directory, file.Filename);
			oldIndex.TryGetValue(file.Filename, out ManifestFile? previous);
			bool unchanged = previous != null && string.Equals(previous.Sha1, file.Sha1, StringComparison.OrdinalIgnoreCase);

			if ((unchanged && ManifestHelper.FileOk(target, file, false))
				|| (previous == null && ManifestHelper.FileOk(target, file, true)))
			{
				continue;
			}

			todo.Add(file);

			foreach (ChunkPart part in file.ChunkParts)
			{
				if (FindLocalSource(sources, part, directory) != null)
				{
					reuseSize += part.Size;
					continue;
				}

				if (source.Chunks.TryGetValue(part.Guid, out ChunkInfo? chunk) && !download.ContainsKey(part.Guid))
				{
					download[part.Guid] = chunk;
					downloadSize += chunk.FileSize;
				}
			}
		}

		HashSet<string> wanted = new(files.Select(file => file.Filename), StringComparer.OrdinalIgnoreCase);
		List<string> removed = protectedFiles == null
			? []
			: [.. oldFiles
				.Where(file => !wanted.Contains(file.Filename) && !protectedFiles.Contains(file.Filename))
				.Select(file => file.Filename)];

		return new Plan
		{
			Files = files,
			Todo = todo,
			Removed = removed,
			Sources = sources,
			Download = download,
			DownloadSize = downloadSize,
			InstallSize = files.Sum(file => file.Size)
		};
	}

	private static async Task<Plan?> BuildVerifyPlan(
		string directory,
		Manifest manifest,
		Installation installation,
		List<string> selectedTags,
		IProgress<DownloadProgress>? progress,
		Func<Task>? waitWhilePausedAsync,
		CancellationToken cancellationToken)
	{
		List<ManifestFile> files = ManifestHelper.SelectFiles(manifest, selectedTags);
		var bad = new ConcurrentBag<ManifestFile>();
		var good = new ConcurrentBag<ManifestFile>();
		var scanProgress = new ProgressState(0L, files.Count, progress);

		await Parallel.ForEachAsync(files, new ParallelOptions
		{
			MaxDegreeOfParallelism = Math.Min(32, Environment.ProcessorCount),
			CancellationToken = cancellationToken
		}, async (file, token) =>
		{
			if (waitWhilePausedAsync != null)
			{
				await waitWhilePausedAsync();
			}

			scanProgress.BeginFile(file.Filename);

			if (ManifestHelper.FileOk(Path.Combine(directory, file.Filename), file, true, token))
			{
				good.Add(file);
			}
			else
			{
				bad.Add(file);
			}

			scanProgress.FileDone();
		});

		if (bad.IsEmpty)
		{
			return null;
		}

		var sources = new Dictionary<string, List<SourceRange>>(StringComparer.OrdinalIgnoreCase);

		foreach (ManifestFile file in good)
		{
			long position = 0L;

			foreach (ChunkPart part in file.ChunkParts)
			{
				if (!sources.TryGetValue(part.Guid, out List<SourceRange>? ranges))
				{
					ranges = [];
					sources[part.Guid] = ranges;
				}

				ranges.Add(new SourceRange(file.Filename, position, part.Offset, part.Size));
				position += part.Size;
			}
		}

		var download = new Dictionary<string, ChunkInfo>(StringComparer.OrdinalIgnoreCase);
		long downloadSize = 0L;

		foreach (ManifestFile file in bad)
		{
			foreach (ChunkPart part in file.ChunkParts)
			{
				if (FindLocalSource(sources, part, directory) != null)
				{
					continue;
				}

				if (manifest.Chunks.TryGetValue(part.Guid, out ChunkInfo? chunk) && !download.ContainsKey(part.Guid))
				{
					download[part.Guid] = chunk;
					downloadSize += chunk.FileSize;
				}
			}
		}

		return new Plan
		{
			Files = files,
			Todo = [.. bad],
			Removed = [],
			Sources = sources,
			Download = download,
			DownloadSize = downloadSize,
			InstallSize = files.Sum(file => file.Size)
		};
	}

	private static async Task ApplyAsync(
		AssetElement element,
		Manifest source,
		Plan plan,
		string directory,
		IProgress<DownloadProgress>? progress,
		Func<Task>? waitWhilePausedAsync,
		CancellationToken cancellationToken)
	{
		string cacheDirectory = Path.Combine(directory, ".egstore", "chunk_cache");
		Directory.CreateDirectory(cacheDirectory);

		var store = new ChunkStore(cacheDirectory);
		var stall = new StallTimer();
		List<string> bases = GetChunkBases(element);
		var failures = new int[bases.Count];
		var ready = new ConcurrentDictionary<string, TaskCompletionSource>(StringComparer.OrdinalIgnoreCase);
		var pending = new ConcurrentQueue<string>();
		long cachedBytes = 0L;

		foreach (KeyValuePair<string, ChunkInfo> entry in plan.Download)
		{
			string cachedPath = Path.Combine(cacheDirectory, entry.Key);

			if (File.Exists(cachedPath) && string.Equals(ManifestHelper.Sha1File(cachedPath, cancellationToken), entry.Value.Sha1, StringComparison.OrdinalIgnoreCase))
			{
				cachedBytes += entry.Value.FileSize;
				continue;
			}

			TryDelete(cachedPath);
			pending.Enqueue(entry.Key);
			ready.TryAdd(entry.Key, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
		}

		var progressState = new ProgressState(plan.DownloadSize - cachedBytes, plan.Todo.Count, progress, true);
		progressState.ReportInitial();
		var workers = new List<Task>();

		for (int i = 0; i < Constants.Epic.MaxChunkWorkers; i++)
		{
			workers.Add(Task.Run(async () =>
			{
				while (pending.TryDequeue(out string? guid))
				{
					cancellationToken.ThrowIfCancellationRequested();

					if (waitWhilePausedAsync != null)
					{
						await waitWhilePausedAsync();
					}

					try
					{
						byte[] data = await DownloadChunkAsync(bases, source.Meta.FeatureLevel, plan.Download[guid], stall, failures, progressState, waitWhilePausedAsync, cancellationToken);
						store.Put(guid, data);

						if (ready.TryGetValue(guid, out TaskCompletionSource? completion))
						{
							completion.TrySetResult();
						}
					}
					catch (Exception ex)
					{
						if (ready.TryGetValue(guid, out TaskCompletionSource? completion))
						{
							completion.TrySetException(ex);
						}
					}
				}
			}, cancellationToken));
		}
		var badFiles = new List<string>();
		var swapped = new List<(ManifestFile File, string Temp)>();
		bool completed = false;

		try
		{
			foreach (ManifestFile file in plan.Todo)
			{
				cancellationToken.ThrowIfCancellationRequested();

				if (waitWhilePausedAsync != null)
				{
					await waitWhilePausedAsync();
				}

				progressState.BeginFile(file.Filename);

				string target = Path.Combine(directory, file.Filename);
				string temp = target + ".new";

				if (ManifestHelper.FileOk(temp, file, true, cancellationToken))
				{
					swapped.Add((file, temp));
					progressState.FileDone();
					continue;
				}

				TryDelete(temp);

				if (await AssembleFileAsync(file, plan, directory, store, ready, temp, progressState, waitWhilePausedAsync, cancellationToken))
				{
					swapped.Add((file, temp));
				}
				else
				{
					badFiles.Add(file.Filename);
					TryDelete(temp);
				}

				progressState.FileDone();
			}

			await Task.WhenAll(workers);

			if (badFiles.Count > 0)
			{
				throw new InvalidDataException($"{badFiles.Count} files failed hash verification: {string.Join(", ", badFiles.Take(5))}");
			}

			foreach ((ManifestFile file, string temp) in swapped)
			{
				string target = Path.Combine(directory, file.Filename);
				Directory.CreateDirectory(Path.GetDirectoryName(target)!);
				File.Move(temp, target, true);
			}

			foreach (string name in plan.Removed)
			{
				string path = Path.Combine(directory, name);

				if (File.Exists(path))
				{
					File.Delete(path);
				}
			}

			completed = true;
		}
		finally
		{
			if (completed)
			{
				foreach (string guid in plan.Download.Keys)
				{
					store.Drop(guid);
				}
			}
		}
	}

	private static async Task<bool> AssembleFileAsync(
		ManifestFile file,
		Plan plan,
		string directory,
		ChunkStore store,
		ConcurrentDictionary<string, TaskCompletionSource> ready,
		string tempPath,
		ProgressState progressState,
		Func<Task>? waitWhilePausedAsync,
		CancellationToken cancellationToken)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(tempPath)!);

		var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
		var sourceHandles = new Dictionary<string, FileStream>(StringComparer.OrdinalIgnoreCase);

		try
		{
			using (FileStream output = new(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, FileOptions.SequentialScan))
			{
				foreach (ChunkPart part in file.ChunkParts)
				{
					cancellationToken.ThrowIfCancellationRequested();

					if (waitWhilePausedAsync != null)
					{
						await waitWhilePausedAsync();
					}

					byte[] piece;

					if (plan.Download.ContainsKey(part.Guid))
					{
						if (ready.TryGetValue(part.Guid, out TaskCompletionSource? completion))
						{
							await completion.Task.WaitAsync(cancellationToken);
						}

						byte[] chunk = store.Get(part.Guid);
						piece = chunk.AsSpan((int)part.Offset, (int)part.Size).ToArray();
					}
					else
					{
						(string sourcePath, long position)? source = FindLocalSource(plan.Sources, part, directory);

						if (source == null)
						{
							return false;
						}

						if (!sourceHandles.TryGetValue(source.Value.sourcePath, out FileStream? input))
						{
							input = new FileStream(source.Value.sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
							sourceHandles[source.Value.sourcePath] = input;
						}

						piece = new byte[part.Size];
						input.Seek(source.Value.position, SeekOrigin.Begin);

						int read = 0;

						while (read < piece.Length)
						{
							int chunk = input.Read(piece, read, piece.Length - read);

							if (chunk == 0)
							{
								return false;
							}

							read += chunk;
						}
					}

					output.Write(piece);
					hash.AppendData(piece);
				}
			}

			string actual = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();

			return string.Equals(actual, file.Sha1, StringComparison.OrdinalIgnoreCase);
		}
		finally
		{
			foreach (FileStream handle in sourceHandles.Values)
			{
				handle.Dispose();
			}
		}
	}

	private static async Task<byte[]> DownloadChunkAsync(
		List<string> bases,
		int featureLevel,
		ChunkInfo chunk,
		StallTimer stall,
		int[] failures,
		ProgressState progressState,
		Func<Task>? waitWhilePausedAsync,
		CancellationToken cancellationToken)
	{
		string chunkPath = ManifestHelper.GetChunkPath(featureLevel, chunk);
		List<string> errors = [];

		for (int attempt = 0; attempt < Constants.Epic.MaxChunkAttempts; attempt++)
		{
			if (attempt > 0)
			{
				await Task.Delay((1000 << (attempt - 1)) + Random.Shared.Next(500), cancellationToken);
			}

			int[] order = Enumerable.Range(0, bases.Count).OrderBy(index => (failures[index], index)).ToArray();

			foreach (int index in order)
			{
				cancellationToken.ThrowIfCancellationRequested();

				if (waitWhilePausedAsync != null)
				{
					await waitWhilePausedAsync();
				}

				string url = $"{bases[index]}/{chunkPath}";
				long reportedBytes = 0L;

				try
				{
					using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
					timeout.CancelAfter(TimeSpan.FromSeconds(stall.Timeout()));

					var stopwatch = System.Diagnostics.Stopwatch.StartNew();
					using HttpResponseMessage response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);

					if (!response.IsSuccessStatusCode)
					{
						throw new HttpRequestException($"HTTP {(int)response.StatusCode}");
					}

					await using Stream stream = await response.Content.ReadAsStreamAsync(timeout.Token);
					using var buffer = new MemoryStream();
					byte[] chunkBuffer = new byte[64 * 1024];
					int read;

					while ((read = await stream.ReadAsync(chunkBuffer.AsMemory(), timeout.Token)) > 0)
					{
						buffer.Write(chunkBuffer, 0, read);
						reportedBytes += read;
						progressState.AddBytes(read);
					}

					byte[] data = buffer.ToArray();
					byte[]? payload = ManifestHelper.ParseChunk(data);

					if (payload == null || !string.Equals(ManifestHelper.Sha1Bytes(payload), chunk.Sha1, StringComparison.OrdinalIgnoreCase))
					{
						throw new InvalidDataException("chunk hash mismatch");
					}

					stopwatch.Stop();
					stall.Record(stopwatch.Elapsed.TotalSeconds);

					return payload;
				}
				catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or InvalidDataException)
				{
					if (cancellationToken.IsCancellationRequested)
					{
						throw;
					}

					if (reportedBytes > 0)
					{
						progressState.AddBytes(-reportedBytes);
					}

					failures[index]++;
					errors.Add(ex.Message);
				}
			}
		}

		throw new HttpRequestException($"chunk {chunk.Guid} failed: {string.Join("; ", errors.TakeLast(3))}");
	}

	private static List<string> GetChunkBases(AssetElement element)
	{
		var bases = new List<string>();

		foreach (ManifestMirror mirror in element.Manifests)
		{
			int slash = mirror.Url.LastIndexOf('/');

			if (slash > 0)
			{
				bases.Add(mirror.Url[..slash]);
			}
		}

		bases.AddRange(element.CdBaseUrls);

		return bases;
	}

	private static void WriteResumeState(string directory, AssetElement element, Manifest manifest)
	{
		try
		{
			string cacheDirectory = Path.Combine(directory, ".egstore", "chunk_cache");
			Directory.CreateDirectory(cacheDirectory);
			File.WriteAllBytes(Path.Combine(cacheDirectory, ".resume_manifest.bin"), manifest.Raw);
			File.WriteAllText(Path.Combine(cacheDirectory, ".resume_manifest.build"), $"{element.AppName}\n{element.BuildVersion}");
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}

	private static void ClearResumeState(string directory)
	{
		try
		{
			string cacheDirectory = Path.Combine(directory, ".egstore", "chunk_cache");

			foreach (string file in Directory.EnumerateFiles(cacheDirectory, ".resume*"))
			{
				File.Delete(file);
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}

	private static void Commit(
		string directory,
		string dataDirectory,
		string? accountId,
		Installation installation,
		AssetElement element,
		Manifest manifest,
		List<string> selectedTags,
		bool verify)
	{
		string egstore = Path.Combine(directory, ".egstore");
		Directory.CreateDirectory(egstore);
		File.WriteAllBytes(Path.Combine(egstore, $"{installation.InstallationId}.manifest"), manifest.Raw);

		string version = element.BuildVersion ?? manifest.Meta.BuildVersion ?? installation.Version ?? string.Empty;
		string launchExecutable = manifest.Meta.LaunchExecutable ?? installation.LaunchExecutable ?? string.Empty;
		string launchCommand = manifest.Meta.LaunchCommand ?? installation.LaunchCommand ?? string.Empty;

		var record = new JsonObject
		{
			["installationId"] = installation.InstallationId,
			["complete"] = true,
			["dir"] = Path.GetFullPath(directory),
			["platform"] = "Windows",
			["namespace"] = installation.CatalogNamespace,
			["itemId"] = installation.CatalogItemId,
			["artifactId"] = installation.ArtifactId,
			["version"] = version,
			["tags"] = new JsonArray([.. selectedTags.Select(tag => (JsonNode?)JsonValue.Create(tag))]),
			["sidecar"] = new JsonObject { ["revision"] = 0 },
			["launchCommand"] = launchCommand,
			["launchExecutable"] = launchExecutable,
			["writtenAt"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
		};

		string? prereqHash = HashPrerequisite(directory, manifest.Meta.PrereqPath);

		if (prereqHash != null)
		{
			record["prereqSha1Hash"] = prereqHash;
		}

		UpsertInstallationRecord(dataDirectory, record);
		WriteUninstallEntry(installation, directory, launchExecutable);
		WriteManifestSummary(dataDirectory, installation.InstallationId, element, manifest, selectedTags);

		if (!verify)
		{
			DownloadStateHelper.RecordActivity(dataDirectory, accountId, $"{installation.CatalogNamespace}:{installation.CatalogItemId}:{installation.ArtifactId}", installation.Version != null && !string.Equals(installation.Version, version, StringComparison.Ordinal) ? "updated" : "installed");
		}
	}

	private static string? HashPrerequisite(string directory, string? prereqPath)
	{
		if (string.IsNullOrEmpty(prereqPath))
		{
			return null;
		}

		string path = Path.Combine(directory, prereqPath.Replace('/', Path.DirectorySeparatorChar));

		if (!File.Exists(path))
		{
			return null;
		}

		try
		{
			using FileStream stream = File.OpenRead(path);

			return Convert.ToHexString(SHA1.HashData(stream)).ToUpperInvariant();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	private static void MarkInstallationIncomplete(string dataDirectory, string installationId)
	{
		try
		{
			string path = Path.Combine(dataDirectory, Constants.Epic.InstallationsFileName);

			if (!File.Exists(path))
			{
				return;
			}

			var entries = new List<string>();
			bool changed = false;

			foreach (string line in File.ReadAllLines(path))
			{
				if (string.IsNullOrWhiteSpace(line))
				{
					continue;
				}

				JsonNode? node;

				try
				{
					node = JsonNode.Parse(line);
				}
				catch (JsonException)
				{
					continue;
				}

				if (node is not JsonObject record || record["installationId"]?.ReadString() == null)
				{
					continue;
				}

				if (string.Equals(record["installationId"]?.ReadString(), installationId, StringComparison.OrdinalIgnoreCase)
					&& record["complete"]?.ReadBool() == true)
				{
					record["complete"] = false;
					changed = true;
				}

				entries.Add(record.ToJsonString());
			}

			if (!changed)
			{
				return;
			}

			var output = new List<string>
			{
				$"{{\"version\":1,\"writtenAt\":\"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}\",\"entries\":{entries.Count}}}"
			};
			output.AddRange(entries);

			File.WriteAllLines(path, output);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			LogHelper.LogError(ex, "Failed to mark the Epic Games installation as incomplete");
		}
	}

	private static void UpsertInstallationRecord(string dataDirectory, JsonObject record)
	{
		try
		{
			string path = Path.Combine(dataDirectory, Constants.Epic.InstallationsFileName);
			string installationId = record["installationId"]?.ReadString() ?? string.Empty;
			var entries = new List<string>();

			if (File.Exists(path))
			{
				foreach (string line in File.ReadAllLines(path))
				{
					if (string.IsNullOrWhiteSpace(line))
					{
						continue;
					}

					JsonNode? node;

					try
					{
						node = JsonNode.Parse(line);
					}
					catch (JsonException)
					{
						continue;
					}

					string? id = node?["installationId"]?.ReadString();

					if (id == null || string.Equals(id, installationId, StringComparison.OrdinalIgnoreCase))
					{
						continue;
					}

					entries.Add(line);
				}
			}

			entries.Add(record.ToJsonString());

			var output = new List<string>
			{
				$"{{\"version\":1,\"writtenAt\":\"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}\",\"entries\":{entries.Count}}}"
			};
			output.AddRange(entries);

			File.WriteAllLines(path, output);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			LogHelper.LogError(ex, "Failed to write the Epic Games installation record");
		}
	}

	private static void WriteUninstallEntry(Installation installation, string directory, string launchExecutable)
	{
		try
		{
			string appId = $"{installation.CatalogNamespace}:{installation.CatalogItemId}:{installation.ArtifactId}";
			string launcherPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Constants.Epic.LauncherRelativePath);
			string keyPath = $@"Software\Microsoft\Windows\CurrentVersion\Uninstall\EpicGames-{installation.ArtifactId}";

			using RegistryKey? key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(keyPath);

			if (key == null)
			{
				return;
			}

			key.SetValue("DisplayName", installation.Title ?? installation.ArtifactId, RegistryValueKind.String);
			key.SetValue("InstallLocation", Path.GetFullPath(directory), RegistryValueKind.String);
			key.SetValue("Publisher", installation.Provider, RegistryValueKind.String);
			key.SetValue("UninstallString", $"\"{launcherPath}\" \"com.epicgames.launcher://apps/{appId}?action=uninstall\"", RegistryValueKind.String);
			key.SetValue("DisplayIcon", Path.Combine(directory, launchExecutable) + ",0", RegistryValueKind.String);
			key.SetValue("EpicAppId", appId, RegistryValueKind.String);
			key.SetValue("NoModify", 1, RegistryValueKind.DWord);
			key.SetValue("NoRepair", 1, RegistryValueKind.DWord);

			long sizeKb = 0L;

			foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
			{
				sizeKb += new FileInfo(file).Length / 1024L;
			}

			key.SetValue("EstimatedSize", (int)Math.Min(sizeKb, int.MaxValue), RegistryValueKind.DWord);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
		{
			LogHelper.LogError(ex, "Failed to write the Epic Games uninstall registry entry");
		}
	}

	private static void WriteManifestSummary(string dataDirectory, string installationId, AssetElement element, Manifest manifest, List<string> selectedTags)
	{
		try
		{
			string directory = Path.Combine(dataDirectory, "cache", Constants.Epic.ManifestSummaryDirectoryName);
			Directory.CreateDirectory(directory);

			List<ManifestFile> files = ManifestHelper.SelectFiles(manifest, selectedTags);

			var summary = new JsonObject
			{
				["formatVersion"] = 3,
				["buildVersion"] = element.BuildVersion ?? manifest.Meta.BuildVersion,
				["manifestBytes"] = manifest.Raw.Length,
				["manifestSha1"] = element.Hash ?? ManifestHelper.Sha1Bytes(manifest.Raw),
				["fileCount"] = files.Count,
				["installSize"] = files.Sum(file => file.Size),
				["downloadSize"] = manifest.Chunks.Values.Sum(chunk => chunk.FileSize),
				["tags"] = new JsonArray([.. selectedTags.Select(tag => (JsonNode?)JsonValue.Create(tag))])
			};

			File.WriteAllText(Path.Combine(directory, $"{installationId}.json"), summary.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}

	private static HashSet<string>? GetProtectedFiles(string dataDirectory, string directory, string installationId)
	{
		List<Installation> siblings = CacheHelper.ReadSiblingInstallations(dataDirectory, directory, installationId);

		if (siblings.Count == 0)
		{
			return [];
		}

		var protectedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		foreach (Installation sibling in siblings)
		{
			Manifest? siblingManifest = ReadInstalledManifest(directory, sibling.InstallationId);

			if (siblingManifest == null)
			{
				return null;
			}

			foreach (ManifestFile file in ManifestHelper.SelectFiles(siblingManifest, NormalizeTags(sibling.Tags)))
			{
				protectedFiles.Add(file.Filename);
			}
		}

		return protectedFiles;
	}

	private static (string sourcePath, long position)? FindLocalSource(Dictionary<string, List<SourceRange>> sources, ChunkPart part, string directory)
	{
		if (!sources.TryGetValue(part.Guid, out List<SourceRange>? ranges))
		{
			return null;
		}

		foreach (SourceRange range in ranges)
		{
			if (range.Offset <= part.Offset && part.Offset + part.Size <= range.Offset + range.Size)
			{
				string path = Path.Combine(directory, range.Filename.Replace('/', Path.DirectorySeparatorChar));

				if (File.Exists(path))
				{
					return (path, range.Position + part.Offset - range.Offset);
				}
			}
		}

		return null;
	}

	private static void TryDelete(string path)
	{
		try
		{
			if (File.Exists(path))
			{
				File.Delete(path);
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}

	private sealed record SourceRange(string Filename, long Position, uint Offset, uint Size);

	private sealed class Plan
	{
		internal required List<ManifestFile> Files { get; init; }
		internal required List<ManifestFile> Todo { get; init; }
		internal required List<string> Removed { get; init; }
		internal required Dictionary<string, List<SourceRange>> Sources { get; init; }
		internal required Dictionary<string, ChunkInfo> Download { get; init; }
		internal required long DownloadSize { get; init; }
		internal required long InstallSize { get; init; }
	}

	private sealed class ChunkStore
	{
		private const long MemoryLimitBytes = 256L * 1024 * 1024;

		private readonly string _directory;
		private readonly ConcurrentDictionary<string, byte[]> _memory = new(StringComparer.OrdinalIgnoreCase);
		private long _memoryBytes;

		internal ChunkStore(string directory) => _directory = directory;

		internal void Put(string guid, byte[] data)
		{
			if (Interlocked.Add(ref _memoryBytes, data.Length) <= MemoryLimitBytes)
			{
				_memory[guid] = data;

				return;
			}

			Interlocked.Add(ref _memoryBytes, -data.Length);

			try
			{
				File.WriteAllBytes(Path.Combine(_directory, guid), data);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				_memory[guid] = data;
			}
		}

		internal byte[] Get(string guid)
		{
			if (_memory.TryGetValue(guid, out byte[]? data))
			{
				return data;
			}

			return File.ReadAllBytes(Path.Combine(_directory, guid));
		}

		internal void Drop(string guid)
		{
			if (_memory.TryRemove(guid, out byte[]? data))
			{
				Interlocked.Add(ref _memoryBytes, -data.Length);
			}

			TryDelete(Path.Combine(_directory, guid));
		}
	}

	private sealed class StallTimer
	{
		private readonly Queue<double> _samples = new();
		private readonly object _gate = new();

		internal double Timeout()
		{
			lock (_gate)
			{
				if (_samples.Count < 2)
				{
					return Constants.Epic.StallFloorSeconds;
				}

				double mean = _samples.Average();
				double variance = _samples.Average(sample => (sample - mean) * (sample - mean));
				double timeout = mean + 4d * Math.Sqrt(variance);

				return Math.Clamp(timeout, Constants.Epic.StallFloorSeconds, Constants.Epic.StallCeilingSeconds);
			}
		}

		internal void Record(double seconds)
		{
			lock (_gate)
			{
				if (_samples.Count >= Constants.Epic.StallWindowSize)
				{
					_samples.Dequeue();
				}

				_samples.Enqueue(seconds);
			}
		}
	}

	private sealed class ProgressState
	{
		private readonly IProgress<DownloadProgress>? _progress;
		private readonly long _totalBytes;
		private readonly int _totalFiles;
		private readonly bool _isApplying;
		private readonly object _gate = new();
		private long _lastReport;
		private long _bytesDownloaded;
		private int _filesDone;
		private string? _fileName;

		internal ProgressState(long totalBytes, int totalFiles, IProgress<DownloadProgress>? progress, bool isApplying = false)
		{
			_totalBytes = totalBytes;
			_totalFiles = totalFiles;
			_progress = progress;
			_isApplying = isApplying;
		}

		internal void ReportInitial()
		{
			Report(true);
		}

		internal void AddBytes(long bytes)
		{
			Interlocked.Add(ref _bytesDownloaded, bytes);
			Report(false);
		}

		internal void BeginFile(string fileName)
		{
			lock (_gate)
			{
				_fileName = fileName;
			}
		}

		internal void FileDone()
		{
			lock (_gate)
			{
				_filesDone++;
			}

			Report(false);
		}

		private void Report(bool force)
		{
			if (_progress == null)
			{
				return;
			}

			long now = Environment.TickCount64;

			lock (_gate)
			{
				if (!force && now - _lastReport < Constants.Epic.ProgressReportIntervalMilliseconds)
				{
					return;
				}

				_lastReport = now;
				_progress.Report(new DownloadProgress(_bytesDownloaded, _totalBytes, _filesDone, _totalFiles, _fileName, _isApplying));
			}
		}
	}
}

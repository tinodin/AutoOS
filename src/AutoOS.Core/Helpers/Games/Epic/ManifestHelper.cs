using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using AutoOS.Core.Data.Models.Games.Epic;

namespace AutoOS.Core.Helpers.Games.Epic;

internal static class ManifestHelper
{
	private const int BufferSize = 4 * 1024 * 1024;

	internal static Manifest? ParseManifest(byte[] data)
	{
		try
		{
			if (data.Length == 0 || data[0] == (byte)'{')
			{
				return null;
			}

			var reader = new Reader(data);

			if (reader.U32() != Constants.Epic.ManifestMagic)
			{
				return null;
			}

			reader.U32();
			uint uncompressedSize = reader.U32();
			uint compressedSize = reader.U32();
			byte[] expectedSha1 = reader.Raw(20);
			byte storedAs = reader.U8();
			reader.U32();

			if ((storedAs & 2) != 0)
			{
				return null;
			}

			byte[] body = reader.Raw((int)compressedSize);

			if ((storedAs & 1) != 0)
			{
				body = Inflate(body, (int)uncompressedSize);
			}

			if (!CryptographicOperations.FixedTimeEquals(SHA1.HashData(body), expectedSha1))
			{
				return null;
			}

			var bodyReader = new Reader(body);
			ManifestMeta meta = ParseMeta(bodyReader);
			List<ChunkInfo> chunks = ParseChunks(bodyReader);
			List<ManifestFile> files = ParseFiles(bodyReader);
			var chunkMap = new Dictionary<string, ChunkInfo>(chunks.Count, StringComparer.OrdinalIgnoreCase);

			foreach (ChunkInfo chunk in chunks)
			{
				chunkMap[chunk.Guid] = chunk;
			}

			return new Manifest
			{
				Raw = data,
				Meta = meta,
				Files = files,
				Chunks = chunkMap
			};
		}
		catch (Exception ex) when (ex is EndOfStreamException or InvalidDataException or ArgumentException or OverflowException)
		{
			return null;
		}
	}

	internal static byte[]? ParseChunk(byte[] data)
	{
		try
		{
			var reader = new Reader(data);

			if (reader.U32() != Constants.Epic.ChunkMagic)
			{
				return null;
			}

			uint version = reader.U32();
			uint headerSize = reader.U32();
			uint compressedSize = reader.U32();
			reader.Raw(16);
			reader.U64();
			byte storedAs = reader.U8();

			if (version >= 2)
			{
				reader.Raw(20);
				reader.U8();
			}

			if (version >= 3)
			{
				reader.U32();
			}

			if ((storedAs & 2) != 0)
			{
				return null;
			}

			byte[] payload = data.AsSpan((int)headerSize, (int)compressedSize).ToArray();

			if ((storedAs & 1) != 0)
			{
				using var input = new MemoryStream(payload);
				using var zlib = new ZLibStream(input, CompressionMode.Decompress);
				using var output = new MemoryStream();
				zlib.CopyTo(output);
				payload = output.ToArray();
			}

			return payload;
		}
		catch (Exception ex) when (ex is EndOfStreamException or InvalidDataException or ArgumentException)
		{
			return null;
		}
	}

	internal static string GetChunkDirectory(int featureLevel) =>
		featureLevel < 3 ? "Chunks" : featureLevel < 6 ? "ChunksV2" : featureLevel < 15 ? "ChunksV3" : "ChunksV4";

	internal static string GetChunkPath(int featureLevel, ChunkInfo chunk) =>
		$"{GetChunkDirectory(featureLevel)}/{chunk.Group:D2}/{chunk.RollingHash:X16}_{chunk.Guid}.chunk";

	internal static string? GetMirrorQuery(ManifestMirror mirror) =>
		string.IsNullOrEmpty(mirror.Query) ? null : $"{mirror.Url}?{mirror.Query}";

	internal static List<ManifestFile> SelectFiles(Manifest manifest, IReadOnlyCollection<string>? tags)
	{
		if (tags == null)
		{
			return manifest.Files;
		}

		HashSet<string> wanted = new(tags, StringComparer.OrdinalIgnoreCase) { string.Empty };

		return [.. manifest.Files.Where(file => file.InstallTags.Count == 0 || file.InstallTags.Any(tag => wanted.Contains(tag)))];
	}

	internal static Manifest MergeDelta(Manifest target, Manifest delta)
	{
		var deltaFiles = delta.Files
			.GroupBy(file => file.Filename, StringComparer.OrdinalIgnoreCase)
			.ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

		var files = new List<ManifestFile>(target.Files.Count);

		foreach (ManifestFile file in target.Files)
		{
			if (deltaFiles.TryGetValue(file.Filename, out ManifestFile? deltaFile) && string.Equals(deltaFile.Sha1, file.Sha1, StringComparison.OrdinalIgnoreCase))
			{
				files.Add(deltaFile);
			}
			else
			{
				files.Add(file);
			}
		}

		var chunks = new Dictionary<string, ChunkInfo>(target.Chunks, StringComparer.OrdinalIgnoreCase);

		foreach (ChunkInfo chunk in delta.Chunks.Values)
		{
			chunks.TryAdd(chunk.Guid, chunk);
		}

		return new Manifest
		{
			Raw = target.Raw,
			Meta = target.Meta,
			Files = files,
			Chunks = chunks
		};
	}

	internal static bool FileOk(string path, ManifestFile file, bool deep, CancellationToken cancellationToken = default)
	{
		FileInfo info = new(path);

		if (!info.Exists || info.Length != file.Size)
		{
			return false;
		}

		if (!deep)
		{
			return true;
		}

		return string.Equals(Sha1File(path, cancellationToken), file.Sha1, StringComparison.OrdinalIgnoreCase);
	}

	internal static string Sha1File(string path, CancellationToken cancellationToken = default)
	{
		using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan);
		using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
		byte[] buffer = ArrayPool<byte>.Shared.Rent(BufferSize);

		try
		{
			int read;

			while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
			{
				cancellationToken.ThrowIfCancellationRequested();
				hash.AppendData(buffer.AsSpan(0, read));
			}
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}

		return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
	}

	internal static string Sha1Bytes(byte[] data) =>
		Convert.ToHexString(SHA1.HashData(data)).ToLowerInvariant();

	private static byte[] Inflate(byte[] data, int expectedSize)
	{
		using var input = new MemoryStream(data);
		using var zlib = new ZLibStream(input, CompressionMode.Decompress);
		using var output = new MemoryStream(expectedSize);
		zlib.CopyTo(output);

		return output.ToArray();
	}

	private static ManifestMeta ParseMeta(Reader reader)
	{
		int start = reader.Tell;
		uint size = reader.U32();
		byte dataVersion = reader.U8();
		var meta = new ManifestMeta
		{
			FeatureLevel = (int)reader.U32(),
			AppId = reader.U32()
		};

		reader.U8();
		meta.AppName = reader.FString();
		meta.BuildVersion = reader.FString();
		meta.LaunchExecutable = reader.FString();
		meta.LaunchCommand = reader.FString();

		uint prereqCount = reader.U32();

		for (uint i = 0; i < prereqCount; i++)
		{
			meta.PrereqIds.Add(reader.FString());
		}

		meta.PrereqName = reader.FString();
		meta.PrereqPath = reader.FString();
		meta.PrereqArgs = reader.FString();

		if (dataVersion >= 1)
		{
			meta.BuildId = reader.FString();
		}

		if (dataVersion >= 2)
		{
			meta.UninstallActionPath = reader.FString();
			meta.UninstallActionArgs = reader.FString();
		}

		reader.Seek(start + (int)size);

		return meta;
	}

	private static List<ChunkInfo> ParseChunks(Reader reader)
	{
		reader.U32();
		reader.U8();
		uint count = reader.U32();
		var chunks = new List<ChunkInfo>((int)count);
		string[] guids = new string[count];
		ulong[] hashes = new ulong[count];
		string[] shas = new string[count];
		int[] groups = new int[count];
		long[] fileSizes = new long[count];

		for (uint i = 0; i < count; i++)
		{
			guids[i] = reader.Guid();
		}

		for (uint i = 0; i < count; i++)
		{
			hashes[i] = reader.U64();
		}

		for (uint i = 0; i < count; i++)
		{
			shas[i] = Convert.ToHexString(reader.Raw(20)).ToLowerInvariant();
		}

		for (uint i = 0; i < count; i++)
		{
			groups[i] = reader.U8();
		}

		for (uint i = 0; i < count; i++)
		{
			reader.U32();
		}

		for (uint i = 0; i < count; i++)
		{
			fileSizes[i] = reader.I64();
		}

		for (uint i = 0; i < count; i++)
		{
			chunks.Add(new ChunkInfo(guids[i], hashes[i], shas[i], groups[i], fileSizes[i]));
		}

		return chunks;
	}

	private static List<ManifestFile> ParseFiles(Reader reader)
	{
		int start = reader.Tell;
		uint size = reader.U32();
		byte dataVersion = reader.U8();
		uint count = reader.U32();
		var files = new List<ManifestFile>((int)count);
		string[] names = new string[count];
		string[] hashes = new string[count];
		int[] flags = new int[count];
		var tags = new List<string>[count];
		var parts = new List<ChunkPart>[count];

		for (uint i = 0; i < count; i++)
		{
			names[i] = reader.FString();
		}

		for (uint i = 0; i < count; i++)
		{
			reader.FString();
		}

		for (uint i = 0; i < count; i++)
		{
			hashes[i] = Convert.ToHexString(reader.Raw(20)).ToLowerInvariant();
		}

		for (uint i = 0; i < count; i++)
		{
			flags[i] = reader.U8();
		}

		for (uint i = 0; i < count; i++)
		{
			uint tagCount = reader.U32();
			var fileTags = new List<string>((int)tagCount);

			for (uint t = 0; t < tagCount; t++)
			{
				fileTags.Add(reader.FString());
			}

			tags[i] = fileTags;
		}

		for (uint i = 0; i < count; i++)
		{
			uint partCount = reader.U32();
			var fileParts = new List<ChunkPart>((int)partCount);

			for (uint p = 0; p < partCount; p++)
			{
				int partStart = reader.Tell;
				uint partSize = reader.U32();
				string guid = reader.Guid();
				uint offset = reader.U32();
				uint partLength = reader.U32();
				fileParts.Add(new ChunkPart(guid, offset, partLength));
				reader.Seek(partStart + (int)partSize);
			}

			parts[i] = fileParts;
		}

		if (dataVersion >= 1)
		{
			for (uint i = 0; i < count; i++)
			{
				if (reader.U32() != 0)
				{
					reader.Raw(16);
				}
			}

			for (uint i = 0; i < count; i++)
			{
				reader.FString();
			}
		}

		if (dataVersion >= 2)
		{
			for (uint i = 0; i < count; i++)
			{
				reader.Raw(32);
			}
		}

		reader.Seek(start + (int)size);

		for (uint i = 0; i < count; i++)
		{
			files.Add(new ManifestFile
			{
				Filename = names[i],
				Sha1 = hashes[i],
				Size = parts[i].Sum(part => (long)part.Size),
				Flags = flags[i],
				InstallTags = tags[i],
				ChunkParts = parts[i]
			});
		}

		return files;
	}

	private sealed class Reader
	{
		private readonly byte[] _data;
		private int Position { get; set; }

		internal Reader(byte[] data) => _data = data;

		internal int Tell => Position;

		internal void Seek(int position) => Position = position;

		internal byte U8() => _data[Position++];

		internal uint U32()
		{
			uint value = BinaryPrimitives.ReadUInt32LittleEndian(_data.AsSpan(Position));
			Position += 4;

			return value;
		}

		internal int I32() => (int)U32();

		internal ulong U64()
		{
			ulong value = BinaryPrimitives.ReadUInt64LittleEndian(_data.AsSpan(Position));
			Position += 8;

			return value;
		}

		internal long I64()
		{
			long value = BinaryPrimitives.ReadInt64LittleEndian(_data.AsSpan(Position));
			Position += 8;

			return value;
		}

		internal byte[] Raw(int count)
		{
			byte[] value = _data.AsSpan(Position, count).ToArray();
			Position += count;

			return value;
		}

		internal string FString()
		{
			int length = I32();

			if (length == 0)
			{
				return string.Empty;
			}

			if (length < 0)
			{
				int bytes = -length * 2;
				string wide = Encoding.Unicode.GetString(_data, Position, bytes);
				Position += bytes;

				return wide.TrimEnd('\0');
			}

			string value = Encoding.UTF8.GetString(_data, Position, length);
			Position += length;

			return value.TrimEnd('\0');
		}

		internal string Guid()
		{
			var builder = new StringBuilder(32);

			for (int i = 0; i < 4; i++)
			{
				builder.Append(U32().ToString("X8"));
			}

			return builder.ToString();
		}
	}
}

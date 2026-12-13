using System.Text.Json;
using System.Text.Json.Nodes;

namespace AutoOS.Core.Helpers.Games.Epic;

internal static class DownloadStateHelper
{
	internal static string BeginOperation(string dataDirectory, string appKey, string kind, long volume)
	{
		string opId = Guid.NewGuid().ToString("N");
		string path = Path.Combine(dataDirectory, "download", Constants.Epic.DownloadQueueFileName);
		JsonObject root = ReadStateFile(path) ?? new JsonObject { ["version"] = 1, ["operations"] = new JsonArray() };

		if (root["operations"] is not JsonArray operations)
		{
			operations = [];
			root["operations"] = operations;
		}

		operations.Add(new JsonObject
		{
			["op_id"] = opId,
			["app_id"] = appKey,
			["kind"] = kind,
			["priority"] = 0,
			["volume"] = volume,
			["state"] = "Active"
		});

		WriteStateFile(path, root);

		return opId;
	}

	internal static void EndOperation(string dataDirectory, string opId)
	{
		string path = Path.Combine(dataDirectory, "download", Constants.Epic.DownloadQueueFileName);
		JsonObject? root = ReadStateFile(path);

		if (root?["operations"] is not JsonArray operations)
		{
			return;
		}

		for (int i = operations.Count - 1; i >= 0; i--)
		{
			if (operations[i] is JsonObject entry
				&& entry["op_id"] is JsonValue opIdNode
				&& opIdNode.GetValueKind() == JsonValueKind.String
				&& opIdNode.TryGetValue<string>(out string? entryOpId)
				&& string.Equals(entryOpId, opId, StringComparison.OrdinalIgnoreCase))
			{
				operations.RemoveAt(i);
			}
		}

		WriteStateFile(path, root);
	}

	internal static void RecordActivity(string dataDirectory, string? accountId, string appKey, string kind)
	{
		if (string.IsNullOrEmpty(accountId))
		{
			return;
		}

		string path = Path.Combine(dataDirectory, "download", Constants.Epic.DownloadActivityFileName);
		JsonObject root = ReadStateFile(path) ?? new JsonObject();

		if (root[accountId] is not JsonArray entries)
		{
			entries = new JsonArray();
			root[accountId] = entries;
		}

		entries.Add(new JsonObject
		{
			["key"] = appKey,
			["kind"] = kind,
			["at"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
		});

		while (entries.Count > Constants.Epic.MaximumDownloadActivityEntries)
		{
			entries.RemoveAt(0);
		}

		WriteStateFile(path, root);
	}

	private static JsonObject? ReadStateFile(string path)
	{
		try
		{
			if (!File.Exists(path))
			{
				return null;
			}

			return JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
		{
			return null;
		}
	}

	private static void WriteStateFile(string path, JsonObject root)
	{
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}
}

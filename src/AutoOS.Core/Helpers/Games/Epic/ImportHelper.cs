using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using AutoOS.Core.Extensions;
using AutoOS.Core.Helpers.Logging;

namespace AutoOS.Core.Helpers.Games.Epic;

internal static class ImportHelper
{
	private static readonly JsonSerializerOptions CompactWriteOptions = new()
	{
		WriteIndented = false,
		Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
	};

	internal static async Task<bool> ImportInstallationsAsync(string targetDataDirectory)
	{
		List<DriveInfo> drives = GetNonSystemDrives();
		string relativeDirectory = Path.Combine("AppData", "Local", Constants.Epic.DataDirectoryName);
		FileInfo? source = drives
			.SelectMany(drive => EnumerateProfileFiles(drive.Name, relativeDirectory, Constants.Epic.InstallationsFileName))
			.Select(path => new FileInfo(path))
			.Where(file => file.Exists && file.Length > 0)
			.OrderByDescending(file => file.LastWriteTime)
			.FirstOrDefault();

		if (source == null)
		{
			return false;
		}

		string[] lines;

		try
		{
			lines = await File.ReadAllLinesAsync(source.FullName);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			LogHelper.LogError(ex, $"Failed to read the Epic Games installation list from {source.FullName}");

			return false;
		}

		List<DriveInfo> targets = GetNonSystemDrives();
		var entries = new List<string>();
		HashSet<string> knownDirectories = [];

		foreach (string line in lines)
		{
			if (TryReadInstallation(line) is not (JsonObject record, string directory))
			{
				continue;
			}

			string? relocated = Relocate(directory, targets);

			if (relocated == null || !knownDirectories.Add(relocated))
			{
				continue;
			}

			record["dir"] = relocated;
			entries.Add(record.ToJsonString(CompactWriteOptions));
		}

		if (entries.Count == 0)
		{
			return false;
		}

		Directory.CreateDirectory(targetDataDirectory);

		var payload = new StringBuilder();
		payload.Append("{\"version\":1,\"writtenAt\":\"").Append(DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")).Append("\",\"entries\":").Append(entries.Count).Append("}\n");

		foreach (string entry in entries)
		{
			payload.Append(entry).Append('\n');
		}

		try
		{
			await File.WriteAllTextAsync(Path.Combine(targetDataDirectory, Constants.Epic.InstallationsFileName), payload.ToString());
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			LogHelper.LogError(ex, $"Failed to write the Epic Games installation list to {targetDataDirectory}");

			return false;
		}

		return true;
	}

	private static (JsonObject Record, string Directory)? TryReadInstallation(string line)
	{
		if (string.IsNullOrWhiteSpace(line))
		{
			return null;
		}

		JsonObject? record;

		try
		{
			record = JsonNode.Parse(line) as JsonObject;
		}
		catch (JsonException)
		{
			return null;
		}

		string? installationId = record?["installationId"]?.ReadString();
		string? directory = record?["dir"]?.ReadString();

		return !string.IsNullOrEmpty(installationId) && !string.IsNullOrEmpty(directory) && record?["deleted"]?.ReadBool() != true
			? (record!, directory)
			: null;
	}

	private static string? Relocate(string originalPath, List<DriveInfo> targets)
	{
		string root = Path.GetPathRoot(originalPath) ?? string.Empty;

		if (root.Length < 2 || originalPath.Length < 2 || originalPath[1] != ':')
		{
			return null;
		}

		string relative = originalPath[root.Length..];

		foreach (DriveInfo drive in targets)
		{
			if (Directory.Exists(Path.Combine(drive.Name, relative)))
			{
				return drive.Name[0] + originalPath[1..];
			}
		}

		return Directory.Exists(originalPath) ? originalPath : null;
	}

	private static IEnumerable<string> EnumerateProfileFiles(string driveName, string relativeDirectory, string fileName)
	{
		string usersRoot = Path.Combine(driveName, "Users");

		if (!Directory.Exists(usersRoot))
		{
			return [];
		}

		string[] profiles;

		try
		{
			profiles = Directory.GetDirectories(usersRoot);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return [];
		}

		return profiles
			.Select(profile => Path.Combine(profile, relativeDirectory, fileName))
			.Where(File.Exists);
	}

	private static List<DriveInfo> GetNonSystemDrives()
	{
		string? systemDrive = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.System));

		return [.. DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Fixed && drive.IsReady && !string.Equals(drive.Name, systemDrive, StringComparison.OrdinalIgnoreCase))];
	}
}

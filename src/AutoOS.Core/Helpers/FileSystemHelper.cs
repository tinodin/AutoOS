using System.Diagnostics;
using AutoOS.Core.Helpers.Processes;
using AutoOS.Core.Helpers.Registry;

namespace AutoOS.Core.Helpers;

public static class FileSystemHelper
{
	public static void CleanDirectory(string path)
	{
		try
		{
			if (Directory.Exists(path))
			{
				foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
				{
					try
					{
						File.Delete(file);
					}
					catch { }
				}

				foreach (string dir in Directory.EnumerateDirectories(path, "*", SearchOption.TopDirectoryOnly))
				{
					try
					{
						Directory.Delete(dir, true);
					}
					catch { }
				}
			}
		}
		catch { }
	}

	public static async Task DeleteFile(string path)
	{
		await DeleteWithRetry(path, () => RegistryHelper.RunAs(RegistryHelper.Identity.TrustedInstaller, () => File.Delete(path)));
	}

	public static async Task DeleteDirectory(string path)
	{
		await DeleteWithRetry(path, () => RegistryHelper.RunAs(RegistryHelper.Identity.TrustedInstaller, () => Directory.Delete(path, true)));
	}

	private static async Task DeleteWithRetry(string path, Action delete)
	{
		const int maxAttempts = 5;

		for (int attempt = 1; attempt <= maxAttempts; attempt++)
		{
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

			try
			{
				delete();
				return;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				if (attempt == maxAttempts)
					throw;

				await Task.Delay(500);
			}
		}
	}
}

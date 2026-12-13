using System.Diagnostics;
using System.Text.RegularExpressions;
using AutoOS.Core.Common;
using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.GPU;
using AutoOS.Core.Helpers.Devices;
using AutoOS.Core.Helpers.Download;
using AutoOS.Core.Helpers.Extract;
using AutoOS.Core.Helpers.Logging;
using AutoOS.Core.Helpers.Processes;
using AutoOS.Core.Helpers.Registry;
using AutoOS.Core.Helpers.Services;
using Microsoft.Win32;
using Windows.Win32.System.Services;

namespace AutoOS.Core.Helpers.GPU;

public static partial class IntelHelper
{
	private static readonly string[] Intel3 = ["3rd Gen Core processor", "Ivy Bridge"];
	private static readonly string[] Intel4To5 = ["4th Gen Core Processor", "4th Generation", "E3-1200 V3", "Crystal Well", "Haswell", "Broadwell"];
	private static readonly string[] Intel6 = ["Skylake", "Apollo Lake", "Gemini Lake", "HD Graphics 51", "HD Graphics 52", "HD Graphics 53", "Iris Graphics 555", "Iris Pro Graphics 580"];
	private static readonly string[] Intel7To10 = ["Kaby Lake", "Coffee Lake", "Whiskey Lake", "Comet Lake", "Ice Lake", "Lakefield", "Elkhart Lake", "Jasper Lake", "HD Graphics 6", "UHD Graphics 6", "Iris Plus Graphics 6"];
	private static readonly string[] Intel11To14 = ["Tiger Lake", "Rocket Lake", "Alder Lake", "Raptor Lake", "DG1", "UHD Graphics", "Iris Plus Graphics G7", "11th Gen Core Processor", "12th Gen Core Processor", "13th Gen Core Processor", "14th Gen Core Processor"];
	private static readonly string[] IntelArc = ["Arc", "Battlemage", "Meteor Lake", "Lunar Lake", "Arrow Lake", "Panther Lake", "DG2", "Xe Graphics", "ACMP"];

	private static string Normalize(string s) => s.Replace(" ", "").Replace("-", "").ToLowerInvariant();

	private static bool MatchesCodename(string codename, string[] generations) => generations.Any(c => Normalize(codename).Contains(Normalize(c)));

	[GeneratedRegex(@"(\d+\.\d+\.\d+\.\d+)\s*\(Latest\)", RegexOptions.IgnoreCase)]
	private static partial Regex VersionRegex();

	[GeneratedRegex(@"downloadmirror\.intel\.com\/(\d+(?:\/[A-Za-z0-9_-]+)*)\/", RegexOptions.IgnoreCase)]
	private static partial Regex IntelIdRegex();

	[GeneratedRegex(@"(gfx_win_[0-9.]+\.exe)", RegexOptions.IgnoreCase)]
	private static partial Regex ExeFileRegex();

	[GeneratedRegex(@"(gfx_win_[0-9.]+\.zip)", RegexOptions.IgnoreCase)]
	private static partial Regex ZipFileRegex();

	[GeneratedRegex(@"(win64_[0-9.]+\.zip)", RegexOptions.IgnoreCase)]
	private static partial Regex LegacyZipFileRegex();

	[GeneratedRegex(@"^WIN_DCA.*\.msi$", RegexOptions.IgnoreCase)]
	private static partial Regex DcaFileRegex();

	public static async Task<(string newestVersion, string newestDownloadUrl)> CheckUpdate(Device device, Gpu gpu)
	{
		string codename = gpu.Codename;
		string driverPageUrl = string.Empty;
		string newestVersion = string.Empty;
		string newestDownloadUrl = string.Empty;

		bool is3rd = MatchesCodename(codename, Intel3);
		bool is4to5 = MatchesCodename(codename, Intel4To5);
		bool is6th = MatchesCodename(codename, Intel6);
		bool is7to10 = MatchesCodename(codename, Intel7To10);
		bool is11to14 = MatchesCodename(codename, Intel11To14);
		bool isArc = MatchesCodename(codename, IntelArc);

		if (is3rd)
			driverPageUrl = "https://www.intel.com/content/www/us/en/download/18606/intel-graphics-driver-for-windows-15-33.html";
		else if (is4to5)
			driverPageUrl = "https://www.intel.com/content/www/us/en/download/18369/intel-graphics-driver-for-windows-15-40.html";
		else if (is6th)
			driverPageUrl = "https://www.intel.com/content/www/us/en/download/762755/intel-6th-gen-processor-graphics-windows.html";
		else if (is7to10)
			driverPageUrl = "https://www.intel.com/content/www/us/en/download/776137/intel-7th-10th-gen-processor-graphics-windows.html";
		else if (is11to14)
			driverPageUrl = "https://www.intel.com/content/www/us/en/download/864990/intel-11th-14th-gen-processor-graphics-windows.html";
		else if (isArc)
			driverPageUrl = "https://www.intel.com/content/www/us/en/download/785597/intel-arc-graphics-windows.html";
		else
			LogHelper.LogError(new Exception($"Unsupported Codename: {codename}"), actionTitle: null);

		var startInfo = new ProcessStartInfo
		{
			FileName = "curl.exe",
			Arguments = @$"-sL ""{driverPageUrl}""",
			RedirectStandardOutput = true,
			UseShellExecute = false,
			CreateNoWindow = true
		};

		using Process process = Process.Start(startInfo)!;
		string domHtml = await process.StandardOutput.ReadToEndAsync();
		await process.WaitForExitAsync();

		Match versionMatch = VersionRegex().Match(domHtml);
		if (versionMatch.Success)
			newestVersion = versionMatch.Groups[1].Value;

		Match fileMatch = (is3rd || is4to5) ? LegacyZipFileRegex().Match(domHtml) : (is6th ? ZipFileRegex().Match(domHtml) : ExeFileRegex().Match(domHtml));
		string fileName = fileMatch.Success ? fileMatch.Groups[1].Value : string.Empty;

		Match idMatch = IntelIdRegex().Match(domHtml);
		string fileId = idMatch.Success ? idMatch.Groups[1].Value : string.Empty;

		if (!string.IsNullOrEmpty(fileId) && !string.IsNullOrEmpty(fileName))
			newestDownloadUrl = $"https://downloadmirror.intel.com/{fileId}/{fileName}";

		return (newestVersion, newestDownloadUrl);
	}

	public static List<(string Title, Func<Task> Action, Func<bool>? Condition)> InstallActions(Device device, Gpu gpu, string newestVersion, string newestDownloadUrl, IStatusReporter? reporter = null)
	{
		string codename = gpu.Codename;

		bool Intel_3rd = MatchesCodename(codename, Intel3);
		bool Intel_4th_5th = !Intel_3rd && MatchesCodename(codename, Intel4To5);
		bool Intel_6th = !Intel_3rd && !Intel_4th_5th && MatchesCodename(codename, Intel6);
		bool Intel_11th_14th = MatchesCodename(codename, Intel11To14);
		bool Intel_Arc = MatchesCodename(codename, IntelArc);

		var actions = new List<(string Title, Func<Task> Action, Func<bool>? Condition)>
		{
			// download intel driver
			($@"Downloading INTEL driver {newestVersion}", async () => await DownloadHelper.Download(newestDownloadUrl, Path.Combine(Path.GetTempPath(), "INTEL"), "driver.zip", reporter), () => Intel_3rd == true || Intel_4th_5th == true || Intel_6th == true),

			// extract intel driver
			($@"Extracting INTEL driver {newestVersion}", async () => await ExtractHelper.Extract(Path.Combine(Path.GetTempPath(), "INTEL", "driver.zip"), Path.Combine(Path.GetTempPath(), "INTEL", "driver")), () => Intel_3rd == true || Intel_4th_5th == true || Intel_6th == true),

			// download intel driver
			($@"Downloading INTEL driver {newestVersion}", async () => await DownloadHelper.Download(newestDownloadUrl, Path.Combine(Path.GetTempPath(), "INTEL"), "driver.exe", reporter), () => Intel_3rd == false && Intel_4th_5th == false && Intel_6th == false),

			// extract intel driver
			($@"Extracting INTEL driver {newestVersion}", async () => await ExtractHelper.Extract(Path.Combine(Path.GetTempPath(), "INTEL", "driver.exe"), Path.Combine(Path.GetTempPath(), "INTEL", "driver")), () => Intel_3rd == false && Intel_4th_5th == false && Intel_6th == false),

			// stripping intel driver
			($@"Stripping INTEL driver {newestVersion}", async () => File.Delete(Path.Combine(Path.GetTempPath(), "INTEL", "driver", "Resources", "Extras", "Intel-Driver-and-Support-Assistant-Installer.exe")), () => Intel_11th_14th || Intel_Arc),
			($@"Stripping INTEL driver {newestVersion}", async () => { foreach (string file in Directory.GetFiles(Path.Combine(Path.GetTempPath(), "INTEL", "driver", "Resources", "Extras"))) if (DcaFileRegex().IsMatch(Path.GetFileName(file))) File.Delete(file); }, () => Intel_11th_14th || Intel_Arc),

			// update/install intel driver
			(device.HasDriver ?  $"Updating to INTEL driver {newestVersion}" : $"Installing INTEL driver {newestVersion}", async () => await Process.Start(new ProcessStartInfo { FileName = Path.Combine(Path.GetTempPath(), "INTEL", "driver", "igxpin.exe"), Arguments = "-s", UseShellExecute = false, CreateNoWindow = true })!.WaitForExitAsync(), () => Intel_3rd == true || Intel_4th_5th == true),
			(device.HasDriver ?  $"Updating to INTEL driver {newestVersion}" : $"Installing INTEL driver {newestVersion}", async () => await Process.Start(new ProcessStartInfo { FileName = Path.Combine(Path.GetTempPath(), "INTEL", "driver", "Installer.exe"), Arguments = "/silent", UseShellExecute = false, CreateNoWindow = true })!.WaitForExitAsync(), () => Intel_3rd == false && Intel_4th_5th == false),
			(device.HasDriver ?  $"Updating to INTEL driver {newestVersion}" : $"Installing INTEL driver {newestVersion}", async () => await Task.Delay(3000), null),
			("Cleaning up INTEL files", () => FileSystemHelper.DeleteDirectory(Path.Combine(Path.GetTempPath(), "INTEL")), null)
		};

		return actions;
	}

	public static List<(string Title, Func<Task> Action, Func<bool>? Condition)> TweakActions(Device device, Gpu gpu)
	{
		string codename = gpu.Codename;

		bool Intel_3rd = MatchesCodename(codename, Intel3);
		bool Intel_4th_5th = !Intel_3rd && MatchesCodename(codename, Intel4To5);
		bool Intel_6th = !Intel_3rd && !Intel_4th_5th && MatchesCodename(codename, Intel6);
		bool Intel_7th_10th = !Intel_3rd && !Intel_4th_5th && !Intel_6th && MatchesCodename(codename, Intel7To10);
		bool Intel_11th_14th = !Intel_3rd && !Intel_4th_5th && !Intel_6th && !Intel_7th_10th && MatchesCodename(codename, Intel11To14);

		var actions = new List<(string Title, Func<Task> Action, Func<bool>? Condition)>
		{
			// disable intel® graphics software startup entry
			("Disabling Intel® Graphics Software startup entry", async () => RegistryHelper.SetValue(RegistryHelper.Identity.TrustedInstaller, @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32", "Intel® Graphics Software", new byte[] { 0x03 }, RegistryValueKind.Binary), null),

			// disable unnecessary services
			("Disabling unnecessary services", async () => ServicesHelper.SetStartupType("cphs", SERVICE_START_TYPE.SERVICE_DISABLED), () => Intel_3rd == true || Intel_4th_5th == true || Intel_6th == true || Intel_7th_10th == true),
			("Disabling unnecessary services", async () => ServicesHelper.StopService("cphs"), () => Intel_3rd == true || Intel_4th_5th == true || Intel_6th == true || Intel_7th_10th == true),
			("Disabling unnecessary services", async () => ServicesHelper.SetStartupType("cplspcon", SERVICE_START_TYPE.SERVICE_DISABLED), () => Intel_6th == true || Intel_7th_10th == true || Intel_11th_14th == true),
			("Disabling unnecessary services", async () => ServicesHelper.StopService("cplspcon"), () => Intel_6th == true || Intel_7th_10th == true || Intel_11th_14th == true),
			("Disabling unnecessary services", async () => ServicesHelper.SetStartupType("igccservice", SERVICE_START_TYPE.SERVICE_DISABLED), () => Intel_6th == true || Intel_7th_10th == true),
			("Disabling unnecessary services", async () => ServicesHelper.StopService("igccservice"), () => Intel_6th == true || Intel_7th_10th == true),
			("Disabling unnecessary services", async () => ServicesHelper.SetStartupType("igfxCUIService1.0.0.0", SERVICE_START_TYPE.SERVICE_DISABLED), () => Intel_3rd == true),
			("Disabling unnecessary services", async () => ServicesHelper.StopService("igfxCUIService1.0.0.0"), () => Intel_3rd == true),
			("Disabling unnecessary services", async () => ServicesHelper.SetStartupType("igfxCUIService2.0.0.0", SERVICE_START_TYPE.SERVICE_DISABLED), () => Intel_4th_5th == true || Intel_6th == true || Intel_7th_10th == true || Intel_11th_14th == true),
			("Disabling unnecessary services", async () => ServicesHelper.StopService("igfxCUIService2.0.0.0"), () => Intel_4th_5th == true || Intel_6th == true || Intel_7th_10th == true || Intel_11th_14th == true),
		
			// disable high-definition multimedia interface (hdmi)/displayport (dp) audio
			("Disabling High-Definition Multimedia Interface (HDMI)/DisplayPort (DP) Audio", async () => { foreach (string id in DevicesHelper.GetSiblingInstanceIds(device.Location, Constants.Device.SystemClassGuid)) DevicesHelper.SetState(id, false); }, () => gpu.HdmiDpAudio == false)
		};

		return actions;
	}
}

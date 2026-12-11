namespace AutoOS.Core.Data.Models.Games.Epic;

public sealed class ManifestMeta
{
	public int FeatureLevel { get; set; }
	public uint AppId { get; set; }
	public string? AppName { get; set; }
	public string? BuildVersion { get; set; }
	public string? LaunchExecutable { get; set; }
	public string? LaunchCommand { get; set; }
	public List<string> PrereqIds { get; set; } = [];
	public string? PrereqName { get; set; }
	public string? PrereqPath { get; set; }
	public string? PrereqArgs { get; set; }
	public string? BuildId { get; set; }
	public string? UninstallActionPath { get; set; }
	public string? UninstallActionArgs { get; set; }
}

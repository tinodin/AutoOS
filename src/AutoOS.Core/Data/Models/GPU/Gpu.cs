namespace AutoOS.Core.Data.Models.GPU;

public sealed record Gpu(
	string Codename,
	bool Ecc,
	bool GspFirmware,
	bool Hdcp,
	bool HdmiDpAudio);

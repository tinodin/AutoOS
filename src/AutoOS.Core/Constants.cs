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
}

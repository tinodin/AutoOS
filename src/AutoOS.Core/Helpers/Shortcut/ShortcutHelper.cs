using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using AutoOS.Core.Data.Interop;
using Windows.Win32;
using Windows.Win32.System.Com;

namespace AutoOS.Core.Helpers.Shortcut;

public static partial class ShortcutHelper
{
	private static readonly Guid CLSID_ShellLink = new("00021401-0000-0000-C000-000000000046");

	public static unsafe void Create(string shortcutPath, string targetPath, string? startIn = null)
	{
		Guid clsid = CLSID_ShellLink;
		Guid iid = typeof(IShellLinkW).GUID;
		void* ppv;
		Marshal.ThrowExceptionForHR((int)PInvoke.CoCreateInstance(&clsid, null, CLSCTX.CLSCTX_INPROC_SERVER, &iid, &ppv));

		var cw = new StrategyBasedComWrappers();
		var link = (IShellLinkW)cw.GetOrCreateObjectForComInstance((nint)ppv, CreateObjectFlags.UniqueInstance);
		link.SetPath(targetPath);
		if (startIn != null)
			link.SetWorkingDirectory(startIn);

		Guid iidFile = typeof(IPersistFile).GUID;
		Marshal.ThrowExceptionForHR(Marshal.QueryInterface((nint)ppv, in iidFile, out nint ppvFile));
		try
		{
			var file = (IPersistFile)cw.GetOrCreateObjectForComInstance(ppvFile, CreateObjectFlags.UniqueInstance);
			file.Save(shortcutPath, false);
		}
		finally
		{
			Marshal.Release(ppvFile);
		}
	}
}

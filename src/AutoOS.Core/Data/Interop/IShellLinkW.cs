using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace AutoOS.Core.Data.Interop;

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("000214F9-0000-0000-C000-000000000046")]
internal partial interface IShellLinkW
{
	[PreserveSig] int GetPath(nint pszFile, int cchMaxPath, nint pfd, int fFlags);
	[PreserveSig] int GetIDList(out nint ppidl);
	[PreserveSig] int SetIDList(nint pidl);
	[PreserveSig] int GetDescription(nint pszName, int cchMaxName);
	[PreserveSig] int SetDescription(string pszName);
	[PreserveSig] int GetWorkingDirectory(nint pszDir, int cchMaxPath);
	[PreserveSig] int SetWorkingDirectory(string pszDir);
	[PreserveSig] int GetArguments(nint pszArgs, int cchMaxPath);
	[PreserveSig] int SetArguments(string pszArgs);
	[PreserveSig] int GetHotkey(out short pwHotkey);
	[PreserveSig] int SetHotkey(short wHotkey);
	[PreserveSig] int GetShowCmd(out int piShowCmd);
	[PreserveSig] int SetShowCmd(int iShowCmd);
	[PreserveSig] int GetIconLocation(nint pszIconPath, int cchIconPath, out int piIcon);
	[PreserveSig] int SetIconLocation(string pszIconPath, int iIcon);
	[PreserveSig] int SetRelativePath(string pszPathRel, int dwReserved);
	[PreserveSig] int Resolve(nint hwnd, int fFlags);
	void SetPath(string pszFile);
}

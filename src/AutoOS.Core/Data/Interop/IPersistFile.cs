using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace AutoOS.Core.Data.Interop;

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("0000010b-0000-0000-C000-000000000046")]
internal partial interface IPersistFile
{
	void GetClassID(out Guid pClassID);
	[PreserveSig] int IsDirty();
	void Load(string pszFileName, int dwMode);
	void Save(string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
	void SaveCompleted(string pszFileName);
	void GetCurFile(out nint ppszFileName);
}

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace AutoOS.Core.Data.Interop;

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
internal partial interface IPolicyConfig
{
	[PreserveSig] int GetMixFormat(string pszDeviceName, out nint ppFormat);
	[PreserveSig] int GetDeviceFormat(string pszDeviceName, int streamIndex, out nint ppFormat);
	[PreserveSig] int ResetDeviceFormat(string pszDeviceName, int streamIndex);
	[PreserveSig] int SetDeviceFormat(string pszDeviceName, nint pEndpointFormat, nint pMixFormat);
}

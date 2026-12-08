using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace AutoOS.Core.Data.Interop;

[GeneratedComInterface(StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(BStrStringMarshaller))]
[Guid("9C86F320-DEE3-4DD1-B972-A303F26B061E")]
internal partial interface IRegisteredTask
{
	[PreserveSig] int DispSlot3();
	[PreserveSig] int DispSlot4();
	[PreserveSig] int DispSlot5();
	[PreserveSig] int DispSlot6();

	string Get_Name();
	string Get_Path();
	int Get_State();
	[return: MarshalAs(UnmanagedType.VariantBool)]
	bool Get_Enabled();
	void Put_Enabled([MarshalAs(UnmanagedType.VariantBool)] bool enabled);
	[PreserveSig] int Run(VARIANT @params, out nint runningTask);
}

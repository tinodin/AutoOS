using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace AutoOS.Core.Data.Interop;

[GeneratedComInterface]
[Guid("86627EB4-42A7-41E4-A4D9-AC33A72F2D52")]
internal partial interface IRegisteredTaskCollection
{
	[PreserveSig] int DispSlot3();
	[PreserveSig] int DispSlot4();
	[PreserveSig] int DispSlot5();
	[PreserveSig] int DispSlot6();

	int Get_Count();
	IRegisteredTask Get_Item(VARIANT index);
}

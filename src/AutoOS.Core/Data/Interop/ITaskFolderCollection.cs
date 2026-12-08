using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace AutoOS.Core.Data.Interop;

[GeneratedComInterface]
[Guid("79184A66-8664-423F-97F1-637356A5D812")]
internal partial interface ITaskFolderCollection
{
	[PreserveSig] int DispSlot3();
	[PreserveSig] int DispSlot4();
	[PreserveSig] int DispSlot5();
	[PreserveSig] int DispSlot6();

	int Get_Count();
	ITaskFolder Get_Item(VARIANT index);
}

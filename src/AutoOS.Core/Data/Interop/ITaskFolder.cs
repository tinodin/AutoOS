using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace AutoOS.Core.Data.Interop;

[GeneratedComInterface(StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(BStrStringMarshaller))]
[Guid("8CFAC062-A080-4C15-9A88-AA7C2AF80DFC")]
internal partial interface ITaskFolder
{
	[PreserveSig] int DispSlot3();
	[PreserveSig] int DispSlot4();
	[PreserveSig] int DispSlot5();
	[PreserveSig] int DispSlot6();

	string Get_Name();
	string Get_Path();
	ITaskFolder GetFolder(string path);
	ITaskFolderCollection GetFolders(int flags);
	[PreserveSig] int Slot11();
	[PreserveSig] int Slot12();
	[PreserveSig] int Slot13();
	IRegisteredTaskCollection GetTasks(int flags);
	void DeleteTask(string name, int flags);
}

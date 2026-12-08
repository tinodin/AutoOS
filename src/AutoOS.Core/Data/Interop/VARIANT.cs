using System.Runtime.InteropServices;

namespace AutoOS.Core.Data.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct VARIANT
{
	public ushort vt;
	public ushort wReserved1;
	public ushort wReserved2;
	public ushort wReserved3;
	public long data;

	public static VARIANT Empty => default;
	public static VARIANT FromInt(int value) => new() { vt = 3, data = value };
}

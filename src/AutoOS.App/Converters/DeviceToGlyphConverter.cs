using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.Network;
using Microsoft.UI.Xaml.Data;

namespace AutoOS.App.Converters;

public sealed partial class DeviceToGlyphConverter : IValueConverter
{
	public object? Convert(object value, Type targetType, object parameter, string language) => value is Device device ? GetGlyph(device) : "\uE771";

	public object ConvertBack(object value, Type targetType, object parameter, string language)
		=> throw new NotImplementedException();

	public static string GetGlyph(Device? device) => device?.Category switch
	{
		DeviceCategory.Gpu => "\uF211",
		DeviceCategory.Xhci => "\uE961",
		DeviceCategory.HdAudio or DeviceCategory.AudioEndpoint or DeviceCategory.AudioController => "\uE767",
		DeviceCategory.NetworkAdapter => Core.Helpers.Network.NetworkHelper.GetNetworkType(device) == AdapterType.WiFi ? "\uE701" : "\uE839",
		_ => "\uE771"
	};
}

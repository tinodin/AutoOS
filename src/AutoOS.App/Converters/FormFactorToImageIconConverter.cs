using AutoOS.Core.Data.Models.Sound;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media.Imaging;

namespace AutoOS.App.Converters;

public partial class FormFactorToImageIconConverter : IValueConverter
{
	public object Convert(object value, Type targetType, object parameter, string language)
	{
		EndpointFormFactor formFactor = value is EndpointFormFactor factor ? factor : EndpointFormFactor.Unknown;

		string icon = formFactor switch
		{
			EndpointFormFactor.Headphones => "Headphones.png",
			EndpointFormFactor.Microphone or EndpointFormFactor.Headset or EndpointFormFactor.Handset => "Microphone.png",
			_ => "Speaker.png"
		};

		return new ImageIcon
		{
			Source = new BitmapImage(new Uri($"ms-appx:///Assets/FluentIcons/Pages/Sound/{icon}"))
		};
	}

	public object ConvertBack(object value, Type targetType, object parameter, string language)
		=> throw new NotImplementedException();
}

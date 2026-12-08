using AutoOS.App.Data.Models.Sound;
using AutoOS.App.ViewModels;
using AutoOS.Core.Data.Models.Sound;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace AutoOS.App.Views.Settings;

public sealed partial class SoundPage : Page
{
	public SoundPageViewModel ViewModel { get; } = Ioc.Default.GetRequiredService<SoundPageViewModel>();

	public SoundPage()
	{
		InitializeComponent();
	}

	private void Volume_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
	{
		if (sender is Slider slider && slider.DataContext is EndpointItem item)
			ViewModel.SetVolume(item, (float)slider.Value);
	}

	private void LeftVolume_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
	{
		if (sender is Slider slider && slider.DataContext is EndpointItem item)
			ViewModel.SetChannelVolume(item, 0, (float)slider.Value);
	}

	private void RightVolume_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
	{
		if (sender is Slider slider && slider.DataContext is EndpointItem item)
			ViewModel.SetChannelVolume(item, 1, (float)slider.Value);
	}

	private void Format_SelectionChanged(object sender, SelectionChangedEventArgs e)
	{
		if (sender is ComboBox comboBox && comboBox.DataContext is EndpointItem item && comboBox.SelectedItem is Format format)
			ViewModel.SetFormat(item, format);
	}

	private void AudioEndpointBufferSize_SelectionChanged(object sender, SelectionChangedEventArgs e)
	{
		if (sender is ComboBox comboBox && comboBox.DataContext is EndpointItem item && comboBox.SelectedItem is BufferSize option)
			ViewModel.SetBufferSize(item, option);
	}
}

using AutoOS.App.Data.Models.Sound;
using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.Sound;
using AutoOS.Core.Helpers.Sound;
using Windows.Win32.Media.Audio;

namespace AutoOS.App.ViewModels;

public sealed partial class SoundPageViewModel : ObservableObject
{
	private readonly HashSet<string> _registeredDevices = [];
	private bool _isInitializingAudioState = true;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasOutputDevice))]
	public partial EndpointItem? CurrentOutput { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasInputDevice))]
	public partial EndpointItem? CurrentInput { get; set; }

	public bool HasOutputDevice => CurrentOutput != null && !string.IsNullOrEmpty(CurrentOutput.Device.RegistryPath);

	public bool HasInputDevice => CurrentInput != null && !string.IsNullOrEmpty(CurrentInput.Device.RegistryPath);

	public SoundPageViewModel()
	{
		RefreshDevices();
		SoundHelper.RegisterDeviceChangeCallback(() => App.MainWindow.DispatcherQueue.TryEnqueue(RefreshDevices));
	}

	public void RefreshDevices()
	{
		_isInitializingAudioState = true;

		UpdateDevice(SoundHelper.GetDefaultEndpoint(EDataFlow.eRender), true);
		UpdateDevice(SoundHelper.GetDefaultEndpoint(EDataFlow.eCapture), false);

		foreach (EndpointItem item in new[] { CurrentOutput, CurrentInput }.OfType<EndpointItem>())
		{
			if (!_registeredDevices.Add(item.Device.InstanceId))
				continue;

			SoundHelper.RegisterVolumeCallback(item.Device, (vol, muted, left, right) =>
			{
				App.MainWindow.DispatcherQueue.TryEnqueue(() =>
				{
					_isInitializingAudioState = true;
					item.Volume = vol;
					item.IsMuted = muted;
					item.LeftVolume = left;
					item.RightVolume = right;
					_isInitializingAudioState = false;
				});
			});
		}

		_isInitializingAudioState = false;
	}

	public void SetVolume(EndpointItem item, float percentage)
	{
		if (_isInitializingAudioState)
			return;

		float actualVol = SoundHelper.SetMasterVolume(item.Device, percentage / 100f);
		float actualPercentage = MathF.Round(actualVol * 100f);

		item.Volume = actualPercentage;
		item.LeftVolume = actualPercentage;
		item.RightVolume = actualPercentage;

		if (!item.IsInput)
		{
			if (actualPercentage == 0 && !item.IsMuted)
			{
				item.IsMuted = true;
				SoundHelper.SetMute(item.Device, true);
			}
			else if (actualPercentage > 0 && item.IsMuted)
			{
				item.IsMuted = false;
				SoundHelper.SetMute(item.Device, false);
			}
		}
	}

	public void SetChannelVolume(EndpointItem item, uint channel, float percentage)
	{
		if (_isInitializingAudioState)
			return;

		SoundHelper.SetChannelVolume(item.Device, (int)channel, percentage / 100f);
	}

	public void SetFormat(EndpointItem item, Format format)
	{
		if (_isInitializingAudioState)
			return;

		List<BufferSize> bufferSizes = SoundHelper.SetFormat(item.Device, format);
		item.BufferSizes = bufferSizes;
		item.SelectedBufferSize = bufferSizes.FirstOrDefault(x => x.Current) ?? bufferSizes.FirstOrDefault();
	}

	public void SetBufferSize(EndpointItem item, BufferSize option)
	{
		if (_isInitializingAudioState)
			return;

		SoundHelper.SetBufferSize(item.Device, item.IsInput, option);
	}

	[RelayCommand]
	private void ToggleMute(EndpointItem? item)
	{
		if (item == null)
			return;

		item.IsMuted = !item.IsMuted;
		SoundHelper.SetMute(item.Device, item.IsMuted);
	}

	private void UpdateDevice(Device? newDevice, bool isOutput)
	{
		EndpointItem? current = isOutput ? CurrentOutput : CurrentInput;
		if (newDevice == null)
		{
			if (current != null)
			{
				if (isOutput)
					CurrentOutput = null;
				else
					CurrentInput = null;
			}
			return;
		}

		if (current == null || current.Device.InstanceId != newDevice.InstanceId)
		{
			EndpointItem item = new(newDevice);
			LoadState(item);
			if (isOutput)
				CurrentOutput = item;
			else
				CurrentInput = item;
			return;
		}

		LoadState(current);
	}

	private void LoadState(EndpointItem item)
	{
		Endpoint details = SoundHelper.GetEndpoint(item.Device);
		item.ApplyState(details);
	}
}

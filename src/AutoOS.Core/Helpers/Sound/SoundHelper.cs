using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text.Json.Nodes;
using AutoOS.Core.Data.Clients.Sound;
using AutoOS.Core.Data.Interop;
using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Data.Models.Sound;
using Windows.Storage;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Media.Audio;
using Windows.Win32.Media.Audio.Endpoints;
using Windows.Win32.System.Com;
using Windows.Win32.System.Com.StructuredStorage;
using Windows.Win32.System.Variant;
using Windows.Win32.UI.Shell.PropertiesSystem;
using static AutoOS.Core.Constants.Sound;

namespace AutoOS.Core.Helpers.Sound;

public static partial class SoundHelper
{
	private static readonly ApplicationDataContainer localSettings = ApplicationData.Current.LocalSettings;
	private static readonly ConcurrentDictionary<string, object> Observers = new();

	public static Endpoint GetEndpoint(Device device)
	{
		var details = new Endpoint
		{
			IsInput = device.InstanceId.Contains("{0.0.1.", StringComparison.Ordinal)
		};

		using var endpoint = AudioEndpoint.Open(device);
		if (endpoint == null)
			return details;

		(details.Volume, details.LeftVolume, details.RightVolume, details.SupportsPerChannelVolume, details.IsMuted) = GetVolume(endpoint);
		details.FormFactor = GetFormFactor(endpoint);
		(details.Format, details.Formats) = GetFormats(endpoint);
		details.BufferSizes = GetBufferSizes(endpoint, details.Format);
		details.BufferSize = details.BufferSizes.FirstOrDefault(x => x.Current) ?? details.BufferSizes.FirstOrDefault();
		return details;
	}

	public static unsafe Device? GetDefaultEndpoint(EDataFlow flow)
	{
		using var endpoint = AudioEndpoint.OpenDefault(flow);
		if (endpoint == null)
			return null;

		PWSTR id = default;
		endpoint.Device->GetId(&id);
		string deviceId = id.ToString();

		string friendlyName = "Unknown";
		IPropertyStore* store = null;
		endpoint.Device->OpenPropertyStore((uint)STGM.STGM_READ, &store);
		if (store != null)
		{
			store->GetValue(PInvoke.PKEY_Device_FriendlyName, out PROPVARIANT prop);
			if (prop.Anonymous.Anonymous.vt == VARENUM.VT_LPWSTR)
				friendlyName = prop.Anonymous.Anonymous.Anonymous.pwszVal.ToString();
			PInvoke.PropVariantClear(&prop);
			store->Release();
		}

		PInvoke.CoTaskMemFree(id);
		return new Device
		{
			FriendlyName = friendlyName,
			InstanceId = deviceId,
			RegistryPath = deviceId
		};
	}

	public static unsafe List<BufferSize> SetFormat(Device device, Format formatOption)
	{
		uint sampleRate = formatOption.SampleRate;
		ushort bits = formatOption.ActualBitsPerSample > 0 ? formatOption.ActualBitsPerSample : formatOption.Bits;
		ushort validBits = formatOption.Bits;
		ushort channels = formatOption.Channels;
		Guid subFormat = formatOption.SubFormat != Guid.Empty ? formatOption.SubFormat : KSDATAFORMAT_SUBTYPE_PCM;
		List<BufferSize> bufferSizes = [];

		using var endpoint = AudioEndpoint.Open(device);
		if (endpoint == null)
			return bufferSizes;

		IPropertyStore* store = null;
		endpoint.Device->OpenPropertyStore((STGM)2, &store);
		if (store == null)
			return bufferSizes;

		void* pEndpointFormat = null;
		void* pMixFormat = null;
		bool policySucceeded = false;
		try
		{
			WAVEFORMATEXTENSIBLE endpointFormat = CreateWaveFormat(sampleRate, bits, channels, validBits, subFormat);
			WAVEFORMATEXTENSIBLE mixFormat = default;
			mixFormat.Format.wFormatTag = 0xFFFE;
			mixFormat.Format.nChannels = channels;
			mixFormat.Format.nSamplesPerSec = sampleRate;
			mixFormat.Format.wBitsPerSample = 32;
			mixFormat.Format.nBlockAlign = (ushort)(channels * 4);
			mixFormat.Format.nAvgBytesPerSec = sampleRate * mixFormat.Format.nBlockAlign;
			mixFormat.Format.cbSize = 22;
			mixFormat.Samples.wValidBitsPerSample = 32;
			mixFormat.dwChannelMask = channels == 1 ? 4u : (channels == 2 ? 3u : 0u);
			mixFormat.SubFormat = KSDATAFORMAT_SUBTYPE_IEEE_FLOAT;

			pEndpointFormat = (void*)Marshal.AllocCoTaskMem(sizeof(WAVEFORMATEXTENSIBLE));
			pMixFormat = (void*)Marshal.AllocCoTaskMem(sizeof(WAVEFORMATEXTENSIBLE));
			*(WAVEFORMATEXTENSIBLE*)pEndpointFormat = endpointFormat;
			*(WAVEFORMATEXTENSIBLE*)pMixFormat = mixFormat;

			Guid clsidPolicy = new("870af99c-171d-4f9e-af0d-e63df40c2bc9");
			Guid iidPolicy = typeof(IPolicyConfig).GUID;

			void* pPolicyOut = null;
			if (PInvoke.CoCreateInstance(&clsidPolicy, null, CLSCTX.CLSCTX_ALL, &iidPolicy, &pPolicyOut).Value >= 0 && pPolicyOut != null)
			{
				var cw = new StrategyBasedComWrappers();
				var policy = (IPolicyConfig)cw.GetOrCreateObjectForComInstance((nint)pPolicyOut, CreateObjectFlags.UniqueInstance);
				policySucceeded = policy.SetDeviceFormat(device.RegistryPath, (nint)pEndpointFormat, (nint)pMixFormat) >= 0;
			}

			if (policySucceeded)
			{
				PROPVARIANT propDev = default;
				propDev.Anonymous.Anonymous.vt = VARENUM.VT_BLOB;
				propDev.Anonymous.Anonymous.Anonymous.blob.cbSize = (uint)sizeof(WAVEFORMATEXTENSIBLE);
				propDev.Anonymous.Anonymous.Anonymous.blob.pBlobData = (byte*)pEndpointFormat;

				PROPVARIANT propMix = default;
				propMix.Anonymous.Anonymous.vt = VARENUM.VT_BLOB;
				propMix.Anonymous.Anonymous.Anonymous.blob.cbSize = (uint)sizeof(WAVEFORMATEXTENSIBLE);
				propMix.Anonymous.Anonymous.Anonymous.blob.pBlobData = (byte*)pMixFormat;

				PROPERTYKEY keyDeviceFormat = new() { fmtid = new Guid("F19F064D-082C-4E27-BC73-6882A1BB8E4C"), pid = 0 };
				PROPERTYKEY keyOemFormat = new() { fmtid = new Guid("E4870E26-3CC5-4CD2-BA46-CA0A9A70ED04"), pid = 0 };

				store->SetValue(in keyDeviceFormat, in propDev);
				store->SetValue(in keyOemFormat, in propMix);
				store->Commit();
			}
		}
		finally
		{
			if (pEndpointFormat != null)
				Marshal.FreeCoTaskMem((IntPtr)pEndpointFormat);
			if (pMixFormat != null)
				Marshal.FreeCoTaskMem((IntPtr)pMixFormat);
			store->Release();
		}

		if (policySucceeded)
			bufferSizes = GetBufferSizes(endpoint, formatOption);

		return bufferSizes;
	}

	public static float SetMasterVolume(Device device, float volume) => SetVolume(device, -1, volume);

	public static float SetChannelVolume(Device device, int channel, float volume) => SetVolume(device, channel, volume);

	private static unsafe float SetVolume(Device device, int channel, float volume)
	{
		float safeVol = float.IsFinite(volume) ? Math.Clamp(volume, 0.0f, 1.0f) : channel < 0 ? 1.0f : 0.0f;
		float actualVol = 1.0f;

		using var endpoint = AudioEndpoint.Open(device);
		if (endpoint == null)
			return actualVol;

		IAudioEndpointVolume* ev = endpoint.ActivateVolume();
		if (ev == null)
			return actualVol;

		if (channel < 0)
		{
			ev->SetMasterVolumeLevelScalar(safeVol, null);
			ev->GetMasterVolumeLevelScalar(out actualVol);
		}
		else
		{
			ev->GetChannelCount(out uint channelCount);
			if ((uint)channel < channelCount)
			{
				ev->SetChannelVolumeLevelScalar((uint)channel, safeVol, null);
				ev->GetChannelVolumeLevelScalar((uint)channel, out actualVol);
			}
		}

		return actualVol;
	}

	public static unsafe void SetMute(Device device, bool muted)
	{
		using var endpoint = AudioEndpoint.Open(device);
		if (endpoint == null)
			return;

		IAudioEndpointVolume* volume = endpoint.ActivateVolume();
		if (volume == null)
			return;

		volume->SetMute(muted ? (BOOL)1 : (BOOL)0, null);
	}

	public static void SetBufferSize(Device device, bool isInput, BufferSize option)
	{
		SaveBufferSizes(device, isInput, option);
		ApplyBufferSizes();
	}

	public static void ApplyBufferSizes()
	{
		foreach (Process process in Process.GetProcessesByName("AutoOS.Sound"))
		{
			process.Kill();
			process.WaitForExit();
		}

		string? json = localSettings.Values["Sound"]?.ToString();
		if (string.IsNullOrEmpty(json))
			return;

		JsonArray? array = JsonNode.Parse(json)?.AsArray();
		if (array == null || array.Count == 0)
			return;

		string? currentOutputId = GetDefaultEndpoint(EDataFlow.eRender)?.InstanceId;
		string? currentInputId = GetDefaultEndpoint(EDataFlow.eCapture)?.InstanceId;

		float outputMs = 0;
		float inputMs = 0;

		foreach (JsonNode? item in array)
		{
			string? id = item?["PnpDeviceId"]?.GetValue<string>();
			float ms = item?["BufferSize"]?.GetValue<float>() ?? 0;
			if (ms > 0 && ms < 10)
			{
				if (id == currentOutputId)
					outputMs = ms;
				if (id == currentInputId)
					inputMs = ms;
			}
		}

		if (outputMs <= 0 && inputMs <= 0)
			return;

		File.Copy(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "AutoOS.Sound.exe"), Path.Combine(ApplicationData.Current.LocalFolder.Path, "AutoOS.Sound.exe"), true);

		string args = "";
		if (outputMs > 0)
			args += $"-output-ms {outputMs.ToString(System.Globalization.CultureInfo.InvariantCulture)} ";
		if (inputMs > 0)
			args += $"-input-ms {inputMs.ToString(System.Globalization.CultureInfo.InvariantCulture)} ";

		Process.Start(new ProcessStartInfo
		{
			FileName = Path.Combine(ApplicationData.Current.LocalFolder.Path, "AutoOS.Sound.exe"),
			Arguments = args.Trim(),
			CreateNoWindow = true,
			UseShellExecute = false
		});
	}

	public static unsafe void RegisterVolumeCallback(Device device, Action<float, bool, float, float> onNotify)
	{
		Observers.TryRemove(device.RegistryPath, out object? old);
		if (old is IDisposable disp)
			disp.Dispose();

		IMMDeviceEnumerator* enumerator = OpenEnumerator();
		if (enumerator == null)
			return;

		try
		{
			IMMDevice* endpoint = OpenDevice(enumerator, device.RegistryPath);
			if (endpoint == null)
				return;

			IAudioEndpointVolume* volume = ActivateVolume(endpoint);
			if (volume != null)
			{
				var client = new VolumeNotificationClient(volume, endpoint, onNotify);
				volume->RegisterControlChangeNotify((IAudioEndpointVolumeCallback*)client.GetComPointer());
				Observers[device.RegistryPath] = client;
			}
			else
				endpoint->Release();
		}
		finally
		{
			enumerator->Release();
		}
	}

	public static unsafe void RegisterDeviceChangeCallback(Action onNotify)
	{
		Observers.TryRemove("DeviceChange", out object? old);
		if (old is IDisposable disp)
			disp.Dispose();

		IMMDeviceEnumerator* enumerator = OpenEnumerator();
		if (enumerator == null)
			return;

		var client = new DeviceNotificationClient(onNotify, enumerator);
		enumerator->RegisterEndpointNotificationCallback((IMMNotificationClient*)client.GetComPointer());
		Observers["DeviceChange"] = client;
	}

	private static void SaveBufferSizes(Device device, bool isInput, BufferSize option)
	{
		if (option == null)
			return;

		string? json = localSettings.Values["Sound"]?.ToString();
		JsonArray array = JsonNode.Parse(json ?? "[]")?.AsArray() ?? [];

		JsonObject? obj = null;
		foreach (JsonNode? item in array)
		{
			if (item?["PnpDeviceId"]?.ToString() == device.InstanceId)
			{
				obj = item.AsObject();
				break;
			}
		}

		if (obj == null)
		{
			obj = new JsonObject { ["PnpDeviceId"] = device.InstanceId };
			array.Add((JsonNode)obj);
		}

		obj["BufferSize"] = option.Ms;
		obj["IsInput"] = isInput;

		localSettings.Values["Sound"] = array.ToJsonString();
	}

	private static unsafe (float Volume, float LeftVolume, float RightVolume, bool SupportsPerChannelVolume, bool IsMuted) GetVolume(AudioEndpoint endpoint)
	{
		float volume = 0, left = 0, right = 0;
		bool supportsPerChannelVolume = true;
		bool isMuted = false;

		IAudioEndpointVolume* endpointVolume = endpoint.ActivateVolume();
		if (endpointVolume == null)
			return (volume, left, right, supportsPerChannelVolume, isMuted);

		endpointVolume->GetMasterVolumeLevelScalar(out volume);
		volume = MathF.Round(volume * 100f);

		endpointVolume->GetChannelCount(out uint channelCount);
		if (channelCount >= 2)
		{
			try
			{
				endpointVolume->GetChannelVolumeLevelScalar(0, out left);
				endpointVolume->GetChannelVolumeLevelScalar(1, out right);
			}
			catch (COMException ex) when (ex.HResult == unchecked((int)0x80070057))
			{
				supportsPerChannelVolume = false;
			}

			left = float.IsFinite(left) ? MathF.Round(left * 100f) : 100f;
			right = float.IsFinite(right) ? MathF.Round(right * 100f) : 100f;
		}
		else
		{
			supportsPerChannelVolume = false;
			left = volume;
			right = volume;
		}

		endpointVolume->GetMute(out BOOL muted);
		isMuted = (bool)muted;
		return (volume, left, right, supportsPerChannelVolume, isMuted);
	}

	private static unsafe EndpointFormFactor GetFormFactor(AudioEndpoint endpoint)
	{
		EndpointFormFactor formFactor = EndpointFormFactor.RemoteNetworkDevice;

		IPropertyStore* store = null;
		endpoint.Device->OpenPropertyStore(0, &store);
		if (store != null)
		{
			PROPERTYKEY keyFormFactor = new() { fmtid = new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), pid = 0 };
			PROPVARIANT formFactorProp = default;
			store->GetValue(&keyFormFactor, &formFactorProp);
			formFactor = (EndpointFormFactor)formFactorProp.Anonymous.Anonymous.Anonymous.ulVal;
			PInvoke.PropVariantClear(&formFactorProp);
			store->Release();
		}

		return formFactor;
	}

	private static unsafe (Format? Current, List<Format> Supported) GetFormats(AudioEndpoint endpoint)
	{
		uint sampleRate = 0;
		ushort bitDepth = 0, channels = 0;

		IPropertyStore* store = null;
		endpoint.Device->OpenPropertyStore((STGM)0, &store);
		if (store != null)
		{
			try
			{
				PROPERTYKEY keyDeviceFormat = new() { fmtid = new Guid("F19F064D-082C-4E27-BC73-6882A1BB8E4C"), pid = 0 };
				PROPVARIANT prop = default;
				store->GetValue(&keyDeviceFormat, &prop);
				if (prop.Anonymous.Anonymous.vt == VARENUM.VT_BLOB)
				{
					var waveFormat = (WAVEFORMATEX*)prop.Anonymous.Anonymous.Anonymous.blob.pBlobData;
					sampleRate = waveFormat->nSamplesPerSec;
					bitDepth = waveFormat->wBitsPerSample;
					channels = waveFormat->nChannels;
					if (waveFormat->wFormatTag == 0xFFFE)
					{
						var extDevice = (WAVEFORMATEXTENSIBLE*)waveFormat;
						bitDepth = extDevice->Samples.wValidBitsPerSample;
					}
				}
				PInvoke.PropVariantClear(&prop);
			}
			finally
			{
				store->Release();
			}
		}

		IAudioClient3* client = endpoint.ActivateClient();
		if (client == null)
			return (null, []);

		ushort[] testChannels = channels > 0 ? [(ushort)1, (ushort)2, channels] : [(ushort)1, (ushort)2];
		List<Format> supported = ProbeFormats(client, testChannels.Distinct());

		if (supported.Count == 0)
		{
			foreach (ushort ch in testChannels.Distinct())
			{
				foreach (uint rate in new uint[] { 8000, 16000, 22050, 32000, 44100, 48000, 88200, 96000, 176400, 192000, 352800, 384000 })
				{
					foreach (ushort bit in new ushort[] { 16, 24, 32 })
						supported.Add(CreateFormat(ch, bit, rate, bit, KSDATAFORMAT_SUBTYPE_PCM));
				}
			}
		}

		if (sampleRate > 0 && !supported.Any(f => f.SampleRate == sampleRate && f.Bits == bitDepth && f.Channels == channels))
			supported.Add(CreateFormat(channels, bitDepth, sampleRate, bitDepth, KSDATAFORMAT_SUBTYPE_PCM));

		supported = [.. supported
			.OrderBy(f => f.Channels)
			.ThenBy(f => f.Bits)
			.ThenBy(f => f.SampleRate)];

		Format? current = supported.FirstOrDefault(f => f.SampleRate == sampleRate && f.Bits == bitDepth && f.Channels == channels);
		return (current, supported);
	}

	private static unsafe List<BufferSize> GetBufferSizes(AudioEndpoint endpoint, Format? formatOption)
	{
		var bufferSizes = new List<BufferSize>();

		IAudioClient3* audioClient = endpoint.ActivateClient();
		if (audioClient == null)
			return bufferSizes;

		WAVEFORMATEX* mixFormat = null;
		WAVEFORMATEXTENSIBLE selectedFormat = default;
		WAVEFORMATEX* format;
		try
		{
			audioClient->GetMixFormat(&mixFormat);
			if (formatOption is not null)
			{
				selectedFormat = CreateWaveFormat(formatOption.SampleRate, formatOption.Bits, formatOption.Channels, formatOption.ActualBitsPerSample, formatOption.SubFormat);
				format = (WAVEFORMATEX*)&selectedFormat;
			}
			else
				format = mixFormat;

			if (format != null)
			{
				uint current = 0;
				uint def = 0, min = 0, max = 0;
				try
				{
					audioClient->GetSharedModeEnginePeriod(*format, out def, out _, out min, out max);
				}
				catch { }

				if (min > 0)
				{
					try
					{
						audioClient->GetCurrentSharedModeEnginePeriod(out _, out current);
					}
					catch { }

					const uint step = 64;
					var options = new SortedSet<uint> { min };

					uint aligned = ((min + step - 1) / step) * step;
					for (uint frames = aligned; frames <= max; frames += step)
						options.Add(frames);

					if (max > 0)
						options.Add(max);
					if (current > 0)
						options.Add(current);

					double factor = 1000.0 / format->nSamplesPerSec;
					foreach (uint frames in options)
					{
						float ms = (float)Math.Round(frames * factor, 2);
						bufferSizes.Add(new BufferSize
						{
							Frames = frames,
							Ms = ms,
							DisplayName = $"{frames} samples ({ms:0.#} ms)",
							Current = frames == current,
							Default = frames == def
						});
					}
				}
			}
		}
		catch { }
		finally
		{
			if (mixFormat != null)
				PInvoke.CoTaskMemFree(mixFormat);
		}

		return [.. bufferSizes.DistinctBy(x => x.Frames)];
	}

	private static unsafe IMMDeviceEnumerator* OpenEnumerator()
	{
		PInvoke.CoInitializeEx(null, COINIT.COINIT_MULTITHREADED);
		return PInvoke.CoCreateInstance<IMMDeviceEnumerator>(typeof(MMDeviceEnumerator).GUID, null, CLSCTX.CLSCTX_ALL, out IMMDeviceEnumerator* pEnumerator).Succeeded
			? pEnumerator
			: null;
	}

	private static unsafe IMMDevice* OpenDefaultDevice(IMMDeviceEnumerator* enumerator, EDataFlow flow)
	{
		IMMDevice* endpoint = null;
		try
		{
			enumerator->GetDefaultAudioEndpoint(flow, ERole.eConsole, &endpoint);
		}
		catch { }

		return endpoint;
	}

	private static unsafe IMMDevice* OpenDevice(IMMDeviceEnumerator* enumerator, string registryPath)
	{
		IMMDevice* endpoint = null;
		fixed (char* pId = registryPath)
		{
			enumerator->GetDevice(pId, &endpoint);
		}

		return endpoint;
	}

	private static unsafe IAudioEndpointVolume* ActivateVolume(IMMDevice* endpoint)
	{
		Guid iid = typeof(IAudioEndpointVolume).GUID;
		endpoint->Activate(iid, CLSCTX.CLSCTX_ALL, null, out void* pVolume);
		return (IAudioEndpointVolume*)pVolume;
	}

	private static unsafe IAudioClient3* ActivateClient(IMMDevice* endpoint)
	{
		Guid iid = typeof(IAudioClient3).GUID;
		endpoint->Activate(iid, CLSCTX.CLSCTX_ALL, null, out void* pAudioClient);
		return (IAudioClient3*)pAudioClient;
	}

	private static unsafe List<Format> ProbeFormats(IAudioClient3* audioClient, IEnumerable<ushort> channels)
	{
		uint[] testRates = [8000, 16000, 22050, 32000, 44100, 48000, 88200, 96000, 176400, 192000, 352800, 384000];
		ushort[] testBits = [16, 24, 32];
		var formats = new List<Format>();

		foreach (ushort ch in channels)
		{
			foreach (uint rate in testRates)
			{
				foreach (ushort bit in testBits)
				{
					bool isSupported = false;
					ushort actualBits = bit;
					Guid subFmt = KSDATAFORMAT_SUBTYPE_PCM;

					if (bit == 16)
					{
						WAVEFORMATEXTENSIBLE fmt = CreateWaveFormat(rate, 16, ch, 16, KSDATAFORMAT_SUBTYPE_PCM);
						if (((HRESULT)audioClient->IsFormatSupported(AUDCLNT_SHAREMODE.AUDCLNT_SHAREMODE_EXCLUSIVE, (WAVEFORMATEX*)&fmt, null)).Value == 0)
							isSupported = true;
					}
					else if (bit == 24)
					{
						WAVEFORMATEXTENSIBLE fmt24 = CreateWaveFormat(rate, 24, ch, 24, KSDATAFORMAT_SUBTYPE_PCM);
						if (((HRESULT)audioClient->IsFormatSupported(AUDCLNT_SHAREMODE.AUDCLNT_SHAREMODE_EXCLUSIVE, (WAVEFORMATEX*)&fmt24, null)).Value == 0)
						{
							isSupported = true;
						}
						else
						{
							WAVEFORMATEXTENSIBLE fmt24_32 = CreateWaveFormat(rate, 32, ch, 24, KSDATAFORMAT_SUBTYPE_PCM);
							if (((HRESULT)audioClient->IsFormatSupported(AUDCLNT_SHAREMODE.AUDCLNT_SHAREMODE_EXCLUSIVE, (WAVEFORMATEX*)&fmt24_32, null)).Value == 0)
							{
								isSupported = true;
								actualBits = 32;
							}
						}
					}
					else if (bit == 32)
					{
						WAVEFORMATEXTENSIBLE fmt32 = CreateWaveFormat(rate, 32, ch, 32, KSDATAFORMAT_SUBTYPE_PCM);
						if (((HRESULT)audioClient->IsFormatSupported(AUDCLNT_SHAREMODE.AUDCLNT_SHAREMODE_EXCLUSIVE, (WAVEFORMATEX*)&fmt32, null)).Value == 0)
						{
							isSupported = true;
						}
						else
						{
							WAVEFORMATEXTENSIBLE fmt32f = CreateWaveFormat(rate, 32, ch, 32, KSDATAFORMAT_SUBTYPE_IEEE_FLOAT);
							if (((HRESULT)audioClient->IsFormatSupported(AUDCLNT_SHAREMODE.AUDCLNT_SHAREMODE_EXCLUSIVE, (WAVEFORMATEX*)&fmt32f, null)).Value == 0)
							{
								isSupported = true;
								subFmt = KSDATAFORMAT_SUBTYPE_IEEE_FLOAT;
							}
						}
					}

					if (isSupported)
						formats.Add(CreateFormat(ch, bit, rate, actualBits, subFmt));
				}
			}
		}

		return formats;
	}

	private static Format CreateFormat(ushort channels, ushort bits, uint rate, ushort actualBits, Guid subFormat)
	{
		string quality = (bits, rate) switch
		{
			(16, 8000) => " (Telephone Quality)",
			(16, 16000) => " (Tape Recorder Quality)",
			(16, 22050) => " (AM Radio Quality)",
			(16, 32000) => " (FM Radio Quality)",
			(16, 44100) => " (CD Quality)",
			(16, 48000) => " (DVD Quality)",
			(24 or 32, >= 44100) => " (Studio Quality)",
			(16, >= 88200) => " (Studio Quality)",
			_ => ""
		};

		return new Format
		{
			SampleRate = rate,
			Bits = bits,
			Channels = channels,
			ActualBitsPerSample = actualBits,
			SubFormat = subFormat,
			DisplayName = $"{channels} channels, {bits} bit, {rate} Hz{quality}"
		};
	}

	private static WAVEFORMATEXTENSIBLE CreateWaveFormat(uint rate, ushort bits, ushort channels, ushort validBits, Guid subFormat)
	{
		WAVEFORMATEXTENSIBLE format = default;
		format.Format.wFormatTag = 0xFFFE;
		format.Format.nChannels = channels;
		format.Format.nSamplesPerSec = rate;
		format.Format.cbSize = 22;
		format.dwChannelMask = channels == 1 ? 4u : (channels == 2 ? 3u : 0u);
		format.Format.wBitsPerSample = bits;
		format.Samples.wValidBitsPerSample = validBits;
		format.SubFormat = subFormat;
		format.Format.nBlockAlign = (ushort)(format.Format.nChannels * (format.Format.wBitsPerSample / 8));
		format.Format.nAvgBytesPerSec = format.Format.nSamplesPerSec * format.Format.nBlockAlign;
		return format;
	}

	private sealed unsafe partial class AudioEndpoint : IDisposable
	{
		private bool _disposed;
		private readonly IMMDeviceEnumerator* _enumerator;
		private readonly List<IntPtr> _activated = [];

		private AudioEndpoint(IMMDeviceEnumerator* enumerator, IMMDevice* device)
		{
			_enumerator = enumerator;
			Device = device;
		}

		public IMMDevice* Device { get; }

		public static AudioEndpoint? Open(Device device)
		{
			IMMDeviceEnumerator* enumerator = OpenEnumerator();
			if (enumerator == null)
				return null;

			IMMDevice* endpoint = OpenDevice(enumerator, device.RegistryPath);
			if (endpoint == null)
			{
				enumerator->Release();
				return null;
			}

			return new AudioEndpoint(enumerator, endpoint);
		}

		public static AudioEndpoint? OpenDefault(EDataFlow flow)
		{
			IMMDeviceEnumerator* enumerator = OpenEnumerator();
			if (enumerator == null)
				return null;

			IMMDevice* endpoint = OpenDefaultDevice(enumerator, flow);
			if (endpoint == null)
			{
				enumerator->Release();
				return null;
			}

			return new AudioEndpoint(enumerator, endpoint);
		}

		public IAudioEndpointVolume* ActivateVolume() => Track(SoundHelper.ActivateVolume(Device));

		public IAudioClient3* ActivateClient() => Track(SoundHelper.ActivateClient(Device));

		private T* Track<T>(T* comObject) where T : unmanaged
		{
			if (comObject != null)
				_activated.Add((IntPtr)comObject);
			return comObject;
		}

		public void Dispose()
		{
			if (_disposed)
				return;

			_disposed = true;
			foreach (IntPtr ptr in _activated)
				Marshal.Release(ptr);
			Device->Release();
			_enumerator->Release();
		}
	}
}

using AutoOS.App.Converters;
using AutoOS.App.Data.Models;
using AutoOS.App.Helpers.StatusCenter;
using AutoOS.Core.Data.Models.Devices;
using AutoOS.Core.Helpers.Devices;
using AutoOS.Core.Helpers.Xhci;

namespace AutoOS.App.ViewModels;

public sealed partial class DevicesPageViewModel : ObservableObject
{
	public ObservableCollection<XhciController> Controllers { get; } = [];

	public void LoadControllers()
	{
		Controllers.Clear();
		List<XhciController> controllers = DevicesHelper.GetDevices(DeviceCategory.Xhci)
			.Select(device => new XhciController(device)
			{
				IsInterruptModerationEnabled = XhciHelper.GetInterruptModerationState(device)
			})
			.ToList();
		foreach (XhciController controller in controllers)
			Controllers.Add(controller);
	}

	public async Task SetModerationAsync(XhciController controller, bool enable)
	{
		string glyph = DeviceToGlyphConverter.GetGlyph(controller.Device);
		StatusCenterItem card = StatusCenterHelper.AddCard_SettingToggle(ReturnResult.InProgress, "XHCI Interrupt Moderation (IMOD)", enable, glyph);
		try
		{
			XhciHelper.SetInterruptModerationState(controller.Device, enable);
			controller.IsInterruptModerationEnabled = enable;
			await Task.Delay(500);
			StatusCenterHelper.RemoveItem(card);
			StatusCenterHelper.AddCard_SettingToggle(ReturnResult.Success, "XHCI Interrupt Moderation (IMOD)", enable, glyph);
		}
		catch
		{
			StatusCenterHelper.RemoveItem(card);
			StatusCenterHelper.AddCard_SettingToggle(ReturnResult.Failed, "XHCI Interrupt Moderation (IMOD)", enable, glyph);
		}
	}
}

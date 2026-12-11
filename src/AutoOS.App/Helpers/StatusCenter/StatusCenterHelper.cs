using AutoOS.App.Converters;
using AutoOS.Core.Data.Models.Devices;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace AutoOS.App.Helpers.StatusCenter;

public static class StatusCenterHelper
{
	private static StatusCenterButton? _statusCenterButton;

	public static void Attach(StatusCenterButton statusCenterButton) => _statusCenterButton = statusCenterButton;

	public static void RemoveItem(StatusCenterItem item) => _statusCenterButton!.RemoveItem(item);

	public static void UpdateCardStrings(StatusCenterItem card, StatusCenterItemProgressModel? progressValue = null)
		=> StatusCenterButton.UpdateCardStrings(card, progressValue);

	public static StatusCenterItem AddCard(string header, string? subHeader, ReturnResult returnStatus, string? glyph = null, bool canProvideProgress = false, long itemsCount = 0, long totalSize = 0, Func<StatusCenterItem, StatusCenterItemProgressModel, (string Header, string SubHeader, string Message)>? update = null)
	{
		StatusCenterItem card = _statusCenterButton!.AddCard(returnStatus, header, subHeader ?? header, string.Empty,
			returnStatus switch
			{
				ReturnResult.InProgress or ReturnResult.Cancelled => StatusCenterItemIconKind.InstallFont,
				ReturnResult.Failed => StatusCenterItemIconKind.Error,
				_ => StatusCenterItemIconKind.Successful,
			},
			canProvideProgress, itemsCount, totalSize, update);

		string? iconGlyph = returnStatus switch
		{
			ReturnResult.InProgress => glyph,
			ReturnResult.Cancelled => "\uE894",
			_ => null,
		};

		if (iconGlyph is not null)
		{
			card.IconSource = new FontIconSource { Glyph = iconGlyph, FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 16 };
			card.IsCancelable = false;
			card.IsPausable = false;
		}

		return card;
	}

	public static StatusCenterItem AddCard_SettingToggle(ReturnResult returnStatus, string name, bool enable, string glyph, bool restartRequired = false)
		=> AddCard(
			returnStatus switch
			{
				ReturnResult.InProgress => enable ? $"Enabling {name}..." : $"Disabling {name}...",
				ReturnResult.Success => (enable ? $"Enabled {name}." : $"Disabled {name}.") + (restartRequired ? " Restart required." : string.Empty),
				_ => enable ? $"Failed to enable {name}." : $"Failed to disable {name}.",
			},
			null,
			returnStatus,
			glyph);

	public static StatusCenterItem AddCard_AppToggle(ReturnResult returnStatus, string name, bool launch, string glyph)
		=> AddCard(
			returnStatus switch
			{
				ReturnResult.InProgress => launch ? $"Launching {name}..." : $"Closing {name}...",
				ReturnResult.Success => launch ? $"Launched {name}." : $"Closed {name}.",
				_ => launch ? $"Failed to launch {name}." : $"Failed to close {name}.",
			},
			null,
			returnStatus,
			glyph);

	public static StatusCenterItem AddCard_MsiAfterburnerProfile(ReturnResult returnStatus)
		=> AddCard(
			returnStatus switch
			{
				ReturnResult.InProgress => "Applying the MSI Afterburner profile...",
				ReturnResult.Success => "Applied the MSI Afterburner profile.",
				_ => "Failed to apply the MSI Afterburner profile.",
			},
			null,
			returnStatus,
			"\uE945");

	public static StatusCenterItem AddCard_MsiAfterburner(ReturnResult returnStatus)
		=> AddCard(
			returnStatus switch
			{
				ReturnResult.InProgress => "Launching MSI Afterburner...",
				ReturnResult.Success => "Launched MSI Afterburner.",
				_ => "Failed to launch MSI Afterburner.",
			},
			null,
			returnStatus,
			"\uE945");

	public static StatusCenterItem AddCard_OptimizeSettings(ReturnResult returnStatus, string scope, string itemNoun, int itemsCount, int? appliedItemsCount = null)
		=> AddCard(
			returnStatus switch
			{
				ReturnResult.InProgress => $"Optimizing {scope} for {itemsCount} {itemNoun}{(itemsCount == 1 ? string.Empty : "s")}",
				ReturnResult.Success when appliedItemsCount.HasValue => $"Optimized {scope} for {appliedItemsCount.Value} {itemNoun}{(appliedItemsCount.Value == 1 ? string.Empty : "s")}",
				ReturnResult.Success => $"Optimized {scope}",
				_ => $"Failed to optimize {scope}",
			},
			null,
			returnStatus,
			"\uE945");

	public static StatusCenterItem AddCard_SaveChanges(ReturnResult returnStatus, string detail, int? changesCount = null)
		=> AddCard(
			returnStatus switch
			{
				ReturnResult.InProgress => $"Saving {detail}",
				ReturnResult.Success when changesCount.HasValue => $"Saved {changesCount.Value} change{(changesCount.Value == 1 ? string.Empty : "s")}",
				ReturnResult.Success => $"Saved {detail}",
				ReturnResult.Failed when changesCount.HasValue => $"Failed to save {changesCount.Value} change{(changesCount.Value == 1 ? string.Empty : "s")}",
				_ => $"Failed to save {detail}",
			},
			null,
			returnStatus,
			"\uE74E");

	public static StatusCenterItem AddCard_DeviceRestart(ReturnResult returnStatus, Device device)
		=> AddCard(
			returnStatus switch
			{
				ReturnResult.InProgress => $"Restarting {device.FriendlyName}",
				ReturnResult.Success => $"Restarted {device.FriendlyName}.",
				_ => $"Failed to restart {device.FriendlyName}.",
			},
			null,
			returnStatus,
			DeviceToGlyphConverter.GetGlyph(device));

	public static StatusCenterItem AddCard_RestoreSettings(ReturnResult returnStatus, string scope, string itemNoun, int itemsCount, int? appliedItemsCount = null)
		=> AddCard(
			returnStatus switch
			{
				ReturnResult.InProgress => $"Restoring {scope} for {itemsCount} {itemNoun}{(itemsCount == 1 ? string.Empty : "s")}",
				ReturnResult.Success when appliedItemsCount.HasValue => $"Restored {scope} for {appliedItemsCount.Value} {itemNoun}{(appliedItemsCount.Value == 1 ? string.Empty : "s")}",
				ReturnResult.Success => $"Restored {scope}",
				_ => $"Failed to restore {scope}",
			},
			null,
			returnStatus,
			"\uE777");

	public static StatusCenterItem AddCard_DuplicatePowerPlan(ReturnResult returnStatus, string name, string newName)
		=> AddCard(
			returnStatus switch
			{
				ReturnResult.InProgress => $"Duplicating \"{name}\" to \"{newName}\"",
				ReturnResult.Success => $"Duplicated \"{name}\" to \"{newName}\"",
				_ => $"Failed to duplicate \"{name}\" to \"{newName}\"",
			},
			null,
			returnStatus,
			"\uECCD");

	public static StatusCenterItem AddCard_ExportPowerPlan(ReturnResult returnStatus, string name, string destinationName, string filePath)
		=> AddCard(
			returnStatus switch
			{
				ReturnResult.InProgress => $"Exporting \"{name}\" to \"{destinationName}\"",
				ReturnResult.Success => $"Exported \"{name}\" to \"{destinationName}\"",
				_ => $"Failed to export \"{name}\" to \"{destinationName}\"",
			},
			returnStatus switch
			{
				ReturnResult.InProgress => null,
				ReturnResult.Success => $"Exported \"{name}\" to \"{filePath}\"",
				_ => $"Failed to export \"{name}\" to \"{filePath}\"",
			},
			returnStatus,
			"\uEDE1");

	public static StatusCenterItem AddCard_DeletePowerPlan(ReturnResult returnStatus, string name)
		=> AddCard(
			returnStatus switch
			{
				ReturnResult.InProgress => $"Deleting \"{name}\"",
				ReturnResult.Success => $"Deleted \"{name}\"",
				_ => $"Failed to delete \"{name}\"",
			},
			null,
			returnStatus,
			"\uE74D");

	public static StatusCenterItem AddCard_ImportPowerPlans(ReturnResult returnStatus, IReadOnlyList<string> filePaths)
	{
		string header = returnStatus switch
		{
			ReturnResult.InProgress when filePaths.Count == 1 => $"Importing \"{Path.GetFileName(filePaths[0])}\"",
			ReturnResult.InProgress => $"Importing {filePaths.Count} power plan{(filePaths.Count == 1 ? string.Empty : "s")}",
			ReturnResult.Success when filePaths.Count == 1 => $"Imported \"{Path.GetFileName(filePaths[0])}\"",
			ReturnResult.Success => $"Imported {filePaths.Count} power plan{(filePaths.Count == 1 ? string.Empty : "s")}",
			_ when filePaths.Count == 1 => $"Failed to import \"{Path.GetFileName(filePaths[0])}\"",
			_ => $"Failed to import {filePaths.Count} power plan{(filePaths.Count == 1 ? string.Empty : "s")}",
		};

		bool trackProgress = returnStatus == ReturnResult.InProgress && filePaths.Count > 1;
		return AddCard(header, null, returnStatus, "\uE8B5", trackProgress, filePaths.Count,
			update: trackProgress
				? (item, progress) => (header, string.Empty, $"{progress.ProcessedItemsCount}/{filePaths.Count} items processed")
				: null);
	}

	public static StatusCenterItem AddCard_RestorePowerPlans(ReturnResult returnStatus)
		=> AddCard(
			returnStatus switch
			{
				ReturnResult.InProgress => "Restoring default power plans",
				ReturnResult.Success => "Restored default power plans",
				_ => "Failed to restore default power plans",
			},
			null,
			returnStatus,
			"\uE777");

	public static StatusCenterItem AddCard_WriteNvram(ReturnResult returnStatus, string changesText, string? subHeader = null)
		=> AddCard(
			returnStatus switch
			{
				ReturnResult.InProgress => $"Writing {changesText} to NVRAM",
				ReturnResult.Success => $"Wrote {changesText} to NVRAM",
				_ => $"Failed to write {changesText} to NVRAM",
			},
			subHeader,
			returnStatus,
			"\uE74E");

	public static StatusCenterItem AddCard_BiosRestore(ReturnResult returnStatus, string fileName, string? header = null, string? subHeader = null)
		=> AddCard(
			header ?? (returnStatus switch
			{
				ReturnResult.InProgress => $"Restoring \"{fileName}\"",
				ReturnResult.Success => $"Restored \"{fileName}\"",
				_ => $"Failed to restore \"{fileName}\"",
			}),
			subHeader,
			returnStatus,
			"\uE777");

	public static StatusCenterItem AddCard_EpicInstall(ReturnResult returnStatus, string title)
		=> AddCard_EpicOperation(returnStatus, title, "install", "Installing", "Installed", "\uE896");

	public static StatusCenterItem AddCard_EpicUpdate(ReturnResult returnStatus, string title)
		=> AddCard_EpicOperation(returnStatus, title, "update", "Updating", "Updated", "\uE896");

	public static StatusCenterItem AddCard_EpicResume(ReturnResult returnStatus, string title)
		=> AddCard_EpicOperation(returnStatus, title, "resume", "Resuming", "Resumed", "\uE896");

	public static StatusCenterItem AddCard_EpicVerify(ReturnResult returnStatus, string title)
		=> AddCard_EpicOperation(returnStatus, title, "verify", "Verifying", "Verified", "\uE9D9", "Repairing");

	public static StatusCenterItem AddCard_EpicRepair(ReturnResult returnStatus, string title)
		=> AddCard_EpicOperation(returnStatus, title, "repair", "Repairing", "Repaired", "\uE90F");

	private static StatusCenterItem AddCard_EpicOperation(ReturnResult returnStatus, string title, string action, string actionIng, string actionPast, string glyph, string? repairIng = null)
	{

		if (returnStatus != ReturnResult.InProgress)
		{
			return AddCard(
				returnStatus switch
				{
					ReturnResult.Success => $"{actionPast} \"{title}\"",
					ReturnResult.Cancelled => $"Cancelled {char.ToLowerInvariant(actionIng[0])}{actionIng[1..]} \"{title}\"",
					_ => $"Failed to {action} \"{title}\"",
				},
				returnStatus == ReturnResult.Cancelled ? $"The {action} operation was cancelled." : null,
				returnStatus,
				glyph);
		}

		StatusCenterItem card = AddCard(
			$"{actionIng} \"{title}\"",
			null,
			ReturnResult.InProgress,
			null,
			canProvideProgress: true,
			update: (item, progress) =>
			{
				string message = progress.TotalSize > 0
					? $"{progress.ProcessedSize.ToSizeString(item.SizeUnitFormat)} of {progress.TotalSize.ToSizeString(item.SizeUnitFormat)} processed"
					: $"{progress.ProcessedItemsCount} of {progress.ItemsCount} files processed";

				string header = repairIng != null && progress.TotalSize > 0
					? $"{repairIng} \"{title}\""
					: $"{actionIng} \"{title}\"";

				return (header, string.Empty, message);
			});

		card.Message = "Discovering files...";
		card.IconSource = new FontIconSource { Glyph = glyph, FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 16 };
		card.IsPausable = true;
		card.Progress.EnumerationCompleted = true;

		return card;
	}
}

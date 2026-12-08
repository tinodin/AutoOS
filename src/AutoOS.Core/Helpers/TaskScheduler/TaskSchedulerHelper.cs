using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using AutoOS.Core.Data.Interop;
using Windows.Win32;

namespace AutoOS.Core.Helpers.TaskScheduler;

public static partial class TaskSchedulerHelper
{
	private static readonly Guid CLSID_TaskScheduler = new("0F87369F-A4E5-4CFC-BD3E-73E6154572DD");

	private static bool SearchTasks(ITaskFolder folder, Func<ITaskFolder, IRegisteredTask, bool> onMatch)
	{
		try
		{
			IRegisteredTaskCollection tasks = folder.GetTasks(1);
			for (int i = 1; i <= tasks.Get_Count(); i++)
			{
				IRegisteredTask task = tasks.Get_Item(VARIANT.FromInt(i));
				if (onMatch(folder, task))
					return true;
			}
		}
		catch (COMException) { }

		try
		{
			ITaskFolderCollection subFolders = folder.GetFolders(0);
			for (int i = 1; i <= subFolders.Get_Count(); i++)
			{
				if (SearchTasks(subFolders.Get_Item(VARIANT.FromInt(i)), onMatch))
					return true;
			}
		}
		catch (COMException) { }

		return false;
	}

	private static unsafe ITaskService CreateTaskService()
	{
		Guid clsid = CLSID_TaskScheduler;
		Guid iid = typeof(ITaskService).GUID;
		void* ppv;
		Marshal.ThrowExceptionForHR((int)PInvoke.CoCreateInstance(&clsid, null, Windows.Win32.System.Com.CLSCTX.CLSCTX_INPROC_SERVER, &iid, &ppv));
		var cw = new StrategyBasedComWrappers();
		return (ITaskService)cw.GetOrCreateObjectForComInstance((nint)ppv, CreateObjectFlags.UniqueInstance);
	}

	public static void Toggle(string wildcard, bool enable)
	{
		ITaskService ts = CreateTaskService();
		ts.Connect(VARIANT.Empty, VARIANT.Empty, VARIANT.Empty, VARIANT.Empty);

		SearchTasks(ts.GetFolder("\\"), (_, task) =>
		{
			if (!task.Get_Path().Contains(wildcard, StringComparison.OrdinalIgnoreCase))
				return false;
			if (task.Get_Enabled() != enable)
				task.Put_Enabled(enable);
			return true;
		});
	}

	public static void Unregister(string wildcard)
	{
		ITaskService ts = CreateTaskService();
		ts.Connect(VARIANT.Empty, VARIANT.Empty, VARIANT.Empty, VARIANT.Empty);

		SearchTasks(ts.GetFolder("\\"), (folder, task) =>
		{
			if (!task.Get_Path().Contains(wildcard, StringComparison.OrdinalIgnoreCase))
				return false;
			folder.DeleteTask(task.Get_Name(), 0);
			return true;
		});
	}

	public static async Task RunAsync(string wildcard)
	{
		ITaskService ts = CreateTaskService();
		ts.Connect(VARIANT.Empty, VARIANT.Empty, VARIANT.Empty, VARIANT.Empty);

		IRegisteredTask? target = null;
		SearchTasks(ts.GetFolder("\\"), (_, task) =>
		{
			if (!task.Get_Path().Contains(wildcard, StringComparison.OrdinalIgnoreCase))
				return false;
			target = task;
			return true;
		});

		if (target is null)
			return;

		target.Run(VARIANT.Empty, out _);

		DateTimeOffset deadline = DateTimeOffset.Now + TimeSpan.FromSeconds(60);
		while (DateTimeOffset.Now < deadline)
		{
			int state = target.Get_State();
			if (state != 2 && state != 4)
				break;
			await Task.Delay(100);
		}
	}
}

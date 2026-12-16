using JocysCom.ClassLibrary.Controls.IssuesControl;
using JocysCom.ClassLibrary.IO;
using JocysCom.ClassLibrary.Runtime;
using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using x360ce.App.DInput;

namespace x360ce.App.VirtualPads
{
	/// <summary>
	/// x360ce’s own driver, which makes virtual Xbox One controllers and runs in user mode. Only installing and removing it
	/// need Administrator rights; everybody signed in at the PC can use it.
	/// </summary>
	/// <remarks>Its source is in Native/VirtualPad.</remarks>
	public sealed unsafe class X360ceDriver : IVirtualDriver
	{
		/// <inheritdoc/>
		public string Name { get { return "x360ce driver"; } }

		/// <inheritdoc/>
		public string ControllerName { get { return "Xbox One Controller"; } }

		/// <summary>The oldest Windows it runs on: Windows 10, version 2004.</summary>
		static readonly Version OldestWindows = new Version(10, 0, 19041);

		/// <inheritdoc/>
		public bool CanRun
		{
			get { return IssueHelper.GetRealOSVersion() >= OldestWindows && HidHideSetupClient.MachineArchitecture() == "x64"; }
		}

		/// <inheritdoc/>
		public bool IsReady { get { return VirtualPad.FindDevice(X360cePad.Driver) != null; } }

		/// <inheritdoc/>
		public Version GetVersion()
		{
			uint device;
			Version version;
			return CM_Locate_DevNode(out device, DeviceId, 0) == 0 && Version.TryParse(GetText(device, DriverVersion), out version)
				? version
				: null;
		}

		/// <inheritdoc/>
		/// <remarks>The version of the files in Resources/VirtualPad.</remarks>
		public Version SuppliedVersion { get { return new Version(1, 0, 0, 0); } }

		/// <inheritdoc/>
		public bool ArrivesWithHint { get { return false; } }

		#region Controllers

		/// <summary>The controllers’ names end with this and their number.</summary>
		const string PadName = "x360cePad";

		/// <summary>How many controllers all programs together can have.</summary>
		const int PadCount = 16;

		/// <summary>How long a number is waited for before any other is taken.</summary>
		const int NumberWaitMs = 5000;

		/// <summary>Which numbers this program’s controllers have had since it started.</summary>
		/// <remarks>Also of those taken away again, as Windows still lists one for a moment.</remarks>
		readonly bool[] _used = new bool[PadCount + 1];

		/// <inheritdoc/>
		public IVirtualPad Plug(int number, out VirtualError error, out string answer)
		{
			var started = Environment.TickCount;
			while (true)
			{
				var pad = new X360cePad();
				var code = pad.Plug(number);
				if (code == 0)
				{
					Volatile.Write(ref _used[pad.Number], true);
					error = VirtualError.None;
					answer = null;
					return pad;
				}
				pad.Dispose();
				if (code != X360cePad.ErrorBusy || number == 0)
				{
					error = VirtualPad.VirtualErrorOf(code);
					answer = VirtualPad.Words(code);
					return null;
				}
				// Windows takes a moment to remove the last controller that had the number. Another program keeps it for longer,
				// and then another number does: games only take it for a controller they don’t know yet.
				if (unchecked(Environment.TickCount - started) < NumberWaitMs)
					Thread.Sleep(100);
				else
					number = 0;
			}
		}

		/// <inheritdoc/>
		public bool IsBus(DeviceInfo device)
		{
			return device != null && string.Equals(device.DeviceId, DeviceId, StringComparison.OrdinalIgnoreCase);
		}

		/// <inheritdoc/>
		public bool IsOurs(string deviceId)
		{
			var at = (deviceId ?? "").LastIndexOf(PadName, StringComparison.OrdinalIgnoreCase);
			int number;
			return at >= 0 && int.TryParse(deviceId.Substring(at + PadName.Length), out number)
				&& number > 0 && number <= PadCount && Volatile.Read(ref _used[number]);
		}

		#endregion

		#region Installing

		const string HardwareId = @"Root\x360ceVirtualPad";

		/// <summary>The one device the driver runs on. Its name is fixed, so a second one can never be added.</summary>
		const string DeviceId = @"ROOT\X360CEVIRTUALPAD\0000";

		/// <summary>Where Windows keeps the driver’s settings. It leaves them there when the driver is removed.</summary>
		const string SettingsKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\WUDF\Services\x360ceVirtualPad";

		static Guid _systemClass = new Guid("4d36e97d-e325-11ce-bfc1-08002be10318");

		/// <inheritdoc/>
		/// <remarks>Windows never replaces a newer one with an older one here.</remarks>
		public bool Install()
		{
			// Only an Administrator can write there, so nobody can change the files before Windows has taken them.
			var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "x360ce " + Guid.NewGuid());
			Directory.CreateDirectory(folder);
			try
			{
				foreach (var extension in new[] { ".dll", ".cat", ".inf" })
					using (var source = OpenFile(extension))
					using (var target = File.Create(Path.Combine(folder, FileName + extension)))
						source.CopyTo(target);
				var infPath = Path.Combine(folder, FileName + ".inf");
				var error = TryInstall(infPath);
				// An installation that was ended halfway leaves a device that is not there but keeps the name.
				bool restartNeeded;
				if (error == ErrorNoSuchDevice && TryUninstall(out restartNeeded) == 0)
					error = TryInstall(infPath);
				return Succeeded("install", error) && GetVersion() != null;
			}
			finally
			{
				Directory.Delete(folder, true);
			}
		}

		/// <inheritdoc/>
		public bool Uninstall(out bool restartNeeded)
		{
			// Windows keeps a record of every controller there was, and without the driver nobody could tell whose they are.
			VirtualDriverInstaller.RemoveControllersOf(this);
			return Succeeded("remove", TryUninstall(out restartNeeded)) && !restartNeeded;
		}

		/// <summary>The driver’s files in Resources/VirtualPad have this name. Signed together, they are only good as they are.</summary>
		const string FileName = "x360ceVirtualPad";

		/// <summary>Opens one of the driver’s files that come with this program.</summary>
		internal static Stream OpenFile(string extension)
		{
			return typeof(X360ceDriver).Assembly.GetManifestResourceStream("x360ce.App.Resources.VirtualPad." + FileName + extension);
		}

		/// <summary>Says in the log why Windows refused, if it did.</summary>
		bool Succeeded(string what, int error)
		{
			if (error != 0)
				LogHelper.Current.WriteLog(string.Format("Windows did not {0} the {1}: {2}.", what, Name, VirtualPad.Words(error)), TraceLevel.Error);
			return error == 0;
		}

		/// <param name="infPath">Full path of the driver’s setup file, with its other two files beside it.</param>
		/// <returns>Windows’ error, or 0.</returns>
		static int TryInstall(string infPath)
		{
			// The device is new, or its old driver is replaced while nothing uses it. Neither asks for a restart.
			bool restartNeeded;
			var devices = SetupDiCreateDeviceInfoList(ref _systemClass, IntPtr.Zero);
			if (devices == InvalidHandle)
				return Marshal.GetLastWin32Error();
			try
			{
				var device = new DeviceInfoData { Size = sizeof(DeviceInfoData) };
				var isNew = SetupDiCreateDeviceInfo(devices, DeviceId, ref _systemClass, null, IntPtr.Zero, 0, ref device);
				if (!isNew && Marshal.GetLastWin32Error() != ErrorDeviceExists)
					return Marshal.GetLastWin32Error();
				// A list of names, each ended by a zero, and the list by one more.
				var ids = HardwareId + "\0\0";
				if (isNew && (!SetupDiSetDeviceRegistryProperty(devices, ref device, HardwareIdProperty, ids, ids.Length * sizeof(char))
					|| !SetupDiCallClassInstaller(RegisterDevice, devices, ref device)))
					return Marshal.GetLastWin32Error();
				if (UpdateDriverForPlugAndPlayDevices(IntPtr.Zero, HardwareId, infPath, 0, out restartNeeded))
					return 0;
				var error = Marshal.GetLastWin32Error();
				// What is there already is as good or newer.
				if (error == ErrorNoMoreItems && !isNew)
					return 0;
				// A device without a driver would only stand in Device Manager with a warning.
				bool ignored;
				if (isNew)
					DiUninstallDevice(IntPtr.Zero, devices, ref device, 0, out ignored);
				return error;
			}
			finally
			{
				SetupDiDestroyDeviceInfoList(devices);
			}
		}

		/// <summary>Removes the driver’s device and its files.</summary>
		/// <returns>Windows’ error, or 0. 0 as well when there is nothing to remove.</returns>
		static int TryUninstall(out bool restartNeeded)
		{
			restartNeeded = false;
			var devices = SetupDiCreateDeviceInfoList(ref _systemClass, IntPtr.Zero);
			if (devices == InvalidHandle)
				return Marshal.GetLastWin32Error();
			try
			{
				var device = new DeviceInfoData { Size = sizeof(DeviceInfoData) };
				if (!SetupDiOpenDeviceInfo(devices, DeviceId, IntPtr.Zero, 0, ref device))
				{
					var error = Marshal.GetLastWin32Error();
					return error == ErrorNoSuchDevice ? 0 : error;
				}
				// Windows’ own name for the setup file, such as oem12.inf. Only the device knows it, so it is read first.
				var inf = GetText(device.Instance, DriverInfPath);
				if (!DiUninstallDevice(IntPtr.Zero, devices, ref device, 0, out restartNeeded))
					return Marshal.GetLastWin32Error();
				if (inf != null && !SetupUninstallOEMInf(inf, ForceDelete, IntPtr.Zero))
					return Marshal.GetLastWin32Error();
				Registry.LocalMachine.DeleteSubKeyTree(SettingsKey, false);
				return 0;
			}
			finally
			{
				SetupDiDestroyDeviceInfoList(devices);
			}
		}

		/// <summary>One of the texts Windows keeps about a device’s driver, or null.</summary>
		static string GetText(uint device, uint number)
		{
			var key = new PropertyKey { Group = DriverProperties, Number = number };
			uint type;
			var text = new char[260];
			var size = text.Length * sizeof(char);
			return CM_Get_DevNode_Property(device, ref key, out type, text, ref size, 0) == 0
				? new string(text, 0, Array.IndexOf(text, '\0'))
				: null;
		}

		// DEVPKEY_Device_DriverVersion and DEVPKEY_Device_DriverInfPath.
		static readonly Guid DriverProperties = new Guid("a8b865dd-2e3d-4094-ad97-e593a70c75d6");
		const uint DriverVersion = 3;
		const uint DriverInfPath = 5;

		const int ErrorNoMoreItems = 259;
		const int ErrorDeviceExists = unchecked((int)0xE0000207);
		const int ErrorNoSuchDevice = unchecked((int)0xE000020B);

		const uint HardwareIdProperty = 1;
		const uint RegisterDevice = 0x19;
		const uint ForceDelete = 1;
		static readonly IntPtr InvalidHandle = new IntPtr(-1);

		/// <summary>SP_DEVINFO_DATA.</summary>
		[StructLayout(LayoutKind.Sequential)]
		struct DeviceInfoData
		{
			public int Size;
			public Guid Class;
			public uint Instance;
			public IntPtr Reserved;
		}

		/// <summary>DEVPROPKEY.</summary>
		[StructLayout(LayoutKind.Sequential)]
		struct PropertyKey
		{
			public Guid Group;
			public uint Number;
		}

		[DllImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", CharSet = CharSet.Unicode)]
		static extern int CM_Locate_DevNode(out uint instance, string deviceId, uint flags);

		[DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW", CharSet = CharSet.Unicode)]
		static extern int CM_Get_DevNode_Property(uint instance, ref PropertyKey key, out uint type, [Out] char[] value, ref int size, uint flags);

		[DllImport("setupapi.dll", SetLastError = true)]
		static extern IntPtr SetupDiCreateDeviceInfoList(ref Guid deviceClass, IntPtr window);

		[DllImport("setupapi.dll", SetLastError = true)]
		static extern bool SetupDiDestroyDeviceInfoList(IntPtr devices);

		[DllImport("setupapi.dll", EntryPoint = "SetupDiCreateDeviceInfoW", CharSet = CharSet.Unicode, SetLastError = true)]
		static extern bool SetupDiCreateDeviceInfo(IntPtr devices, string deviceId, ref Guid deviceClass, string description,
			IntPtr window, uint flags, ref DeviceInfoData device);

		[DllImport("setupapi.dll", EntryPoint = "SetupDiOpenDeviceInfoW", CharSet = CharSet.Unicode, SetLastError = true)]
		static extern bool SetupDiOpenDeviceInfo(IntPtr devices, string deviceId, IntPtr window, uint flags, ref DeviceInfoData device);

		[DllImport("setupapi.dll", EntryPoint = "SetupDiSetDeviceRegistryPropertyW", CharSet = CharSet.Unicode, SetLastError = true)]
		static extern bool SetupDiSetDeviceRegistryProperty(IntPtr devices, ref DeviceInfoData device, uint property, string value, int size);

		[DllImport("setupapi.dll", SetLastError = true)]
		static extern bool SetupDiCallClassInstaller(uint function, IntPtr devices, ref DeviceInfoData device);

		[DllImport("setupapi.dll", EntryPoint = "SetupUninstallOEMInfW", CharSet = CharSet.Unicode, SetLastError = true)]
		static extern bool SetupUninstallOEMInf(string infName, uint flags, IntPtr reserved);

		[DllImport("newdev.dll", EntryPoint = "UpdateDriverForPlugAndPlayDevicesW", CharSet = CharSet.Unicode, SetLastError = true)]
		static extern bool UpdateDriverForPlugAndPlayDevices(IntPtr window, string hardwareId, string infPath, uint flags, out bool restartNeeded);

		[DllImport("newdev.dll", SetLastError = true)]
		static extern bool DiUninstallDevice(IntPtr window, IntPtr devices, ref DeviceInfoData device, uint flags, out bool restartNeeded);

		#endregion
	}
}

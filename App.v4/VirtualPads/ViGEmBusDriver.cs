using JocysCom.ClassLibrary.IO;
using System;
using System.Collections.Generic;
using System.Linq;
using x360ce.App.DInput;

namespace x360ce.App.VirtualPads
{
	/// <summary>
	/// ViGEmBus, which makes virtual Xbox 360 controllers. Its authors have given it up, and it runs in the Windows kernel,
	/// where a fault stops the whole PC. So it is used only where a person chooses it or has no other driver.
	/// </summary>
	/// <remarks>Installing it, and the devices it leaves behind, are in <see cref="VirtualDriverInstaller"/>.</remarks>
	public sealed class ViGEmBusDriver : IVirtualDriver
	{
		/// <inheritdoc/>
		public string Name { get { return "ViGEmBus"; } }

		/// <inheritdoc/>
		public string ControllerName { get { return "Xbox 360 Controller for Windows"; } }

		/// <inheritdoc/>
		public bool CanRun { get { return true; } }

		/// <inheritdoc/>
		public bool IsReady { get { return VirtualPad.FindDevice(ViGEmBusPad.Driver) != null; } }

		/// <inheritdoc/>
		public Version GetVersion()
		{
			return VirtualDriverInstaller.GetInstalledViGEmBusVersion();
		}

		/// <inheritdoc/>
		public Version SuppliedVersion { get { return VirtualDriverInstaller.EmbeddedViGEmBusVersion; } }

		/// <inheritdoc/>
		public bool ArrivesWithHint { get { return true; } }

		static readonly HashSet<uint> _serials = new HashSet<uint>();

		/// <summary>The serial numbers of the controllers this program has plugged in since it started, in order.</summary>
		/// <remarks>
		/// Also of those taken away again: Windows still lists one for a moment, and it would be taken for one that another
		/// program left behind.
		/// </remarks>
		public static uint[] Serials
		{
			get { lock (_serials) return _serials.OrderBy(x => x).ToArray(); }
		}

		/// <inheritdoc/>
		public IVirtualPad Plug(int number, out VirtualError error, out string answer)
		{
			var pad = new ViGEmBusPad();
			var code = pad.Plug();
			error = VirtualPad.VirtualErrorOf(code);
			answer = code == 0 ? null : VirtualPad.Words(code);
			if (code == 0)
			{
				lock (_serials)
					_serials.Add(pad.Serial);
				return pad;
			}
			pad.Dispose();
			return null;
		}

		/// <inheritdoc/>
		public bool IsBus(DeviceInfo device)
		{
			return VirtualDriverInstaller.IsViGEmBus(device);
		}

		/// <inheritdoc/>
		public bool IsOurs(string deviceId)
		{
			return Serials.Contains(VirtualDriverInstaller.TrailingNumber(deviceId));
		}

		/// <inheritdoc/>
		public bool Install()
		{
			return VirtualDriverInstaller.InstallViGEmBus();
		}

		/// <inheritdoc/>
		public bool Uninstall(out bool restartNeeded)
		{
			return VirtualDriverInstaller.UninstallViGEmBus(out restartNeeded);
		}
	}
}

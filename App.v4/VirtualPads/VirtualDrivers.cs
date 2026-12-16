using JocysCom.ClassLibrary.IO;
using System.Collections.Generic;
using System.Linq;

namespace x360ce.App.VirtualPads
{
	/// <summary>The drivers that can make virtual controllers, and which of them makes one.</summary>
	public static class VirtualDrivers
	{
		/// <summary>All of them, the preferred one first. In the order of <see cref="VirtualDriverChoice"/>.</summary>
		public static readonly IVirtualDriver[] All = { new X360ceDriver(), new ViGEmBusDriver() };

		/// <summary>x360ce’s own driver. Replaced by tests that have none.</summary>
		public static IVirtualDriver X360ce { get { return All[0]; } internal set { All[0] = value; } }

		/// <summary>ViGEmBus. Replaced by tests that have none.</summary>
		public static IVirtualDriver ViGEmBus { get { return All[1]; } internal set { All[1] = value; } }

		/// <summary>The driver a choice names, or null for Automatic, which names none.</summary>
		public static IVirtualDriver Named(VirtualDriverChoice choice)
		{
			return choice == VirtualDriverChoice.Automatic ? null : All[(int)choice - 1];
		}

		/// <summary>The driver that can make a controller now, or null when none that the choice allows is installed.</summary>
		public static IVirtualDriver For(VirtualDriverChoice choice)
		{
			return Allowed(choice).FirstOrDefault(x => x.IsReady);
		}

		/// <summary>The driver a choice has: the one that can make a controller now, otherwise one that is installed but not running, or null.</summary>
		public static IVirtualDriver Installed(VirtualDriverChoice choice)
		{
			return For(choice) ?? Allowed(choice).FirstOrDefault(x => x.GetVersion() != null);
		}

		/// <summary>The driver to install for a choice, or null when this version of Windows can’t run it.</summary>
		public static IVirtualDriver ToInstall(VirtualDriverChoice choice)
		{
			return Allowed(choice).FirstOrDefault(x => x.CanRun);
		}

		/// <summary>The driver whose controllers hang from this device, or null when none do.</summary>
		public static IVirtualDriver BusOf(DeviceInfo device)
		{
			foreach (var driver in All)
				if (driver.IsBus(device))
					return driver;
			return null;
		}

		static IEnumerable<IVirtualDriver> Allowed(VirtualDriverChoice choice)
		{
			return choice == VirtualDriverChoice.Automatic ? All : new[] { Named(choice) };
		}
	}
}

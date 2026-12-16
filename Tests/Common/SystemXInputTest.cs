// @under-test: App.v4/Common/DInput/SystemXInput.cs, App.v4/Common/DInput/DInputHelper.Step5.VirtualDevices.cs
// @area: devices   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SharpDX.DirectInput;
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using x360ce.App;
using x360ce.App.DInput;
using x360ce.Engine;
using x360ce.Engine.Data;

namespace x360ce.Tests
{
	/// <summary>
	/// Windows' own XInput is asked, on the device thread, which places it has given out. Asked
	/// by library name, Windows looked in the program's own folder first, and a copy of the
	/// program inside a 32-bit game's folder found that game's 32-bit library and died on it,
	/// taking the device thread with it. The library is now loaded by its full path in the
	/// system folder, and a library that cannot be loaded answers "no controller" instead.
	/// </summary>
	[TestClass]
	public class SystemXInputTest
	{
		[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
		static extern IntPtr GetModuleHandle(string moduleName);

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
		static extern IntPtr LoadLibrary(string fileName);

		[DllImport("kernel32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		static extern bool FreeLibrary(IntPtr module);

		/// <summary>The system folder holding libraries of the other bitness than this process.</summary>
		static string OtherBitnessSystemFolder()
		{
			if (!Environment.Is64BitOperatingSystem)
				return null;
			return Environment.Is64BitProcess
				? Environment.GetFolderPath(Environment.SpecialFolder.SystemX86)
				: Environment.GetFolderPath(Environment.SpecialFolder.System);
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("The XInput library comes from the system folder that matches the process")]
		public void Library_is_taken_from_the_matching_system_folder()
		{
			var connected = SystemXInput.IsConnected(0);
			var path = SystemXInput.LibraryPath;
			if (path == null)
				Assert.Inconclusive("This machine has no XInput library: " + SystemXInput.LoadError);
			var expected = !Environment.Is64BitProcess && Environment.Is64BitOperatingSystem
				? Environment.GetFolderPath(Environment.SpecialFolder.SystemX86)
				: Environment.GetFolderPath(Environment.SpecialFolder.System);
			StringAssert.StartsWith(path, expected, StringComparison.OrdinalIgnoreCase,
				"The library must come from the system folder, never from the program's own folder.");
			Assert.IsNull(SystemXInput.LoadError);
			// A question about a place is answered, not thrown, whatever is plugged in.
			Console.WriteLine("Place 1 connected: " + connected);
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Letting go of XInput unloads it, so the controllers it had open are closed")]
		public void Release_unloads_the_library()
		{
			var path = LoadedLibrary();
			Assert.IsTrue(SystemXInput.Release(TimeSpan.FromSeconds(5)));
			Assert.AreEqual(IntPtr.Zero, GetModuleHandle(path),
				"XInput stayed loaded, and with it every controller it had answered about, so Windows could not give their places away.");
			// The next question loads it again.
			SystemXInput.IsConnected(0);
			Assert.IsNotNull(SystemXInput.LibraryPath, "The library did not load again after being let go of: " + SystemXInput.LoadError);
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("XInput is not unloaded while it may still be starting up: as it is loaded, it asks a Windows worker thread to run a part of it, and the program ends when that part is gone by then")]
		public void The_library_is_not_unloaded_while_it_starts_up()
		{
			var path = LoadedLibrary();
			Assert.IsTrue(SystemXInput.Release(TimeSpan.FromSeconds(5)));
			var watch = Stopwatch.StartNew();
			SystemXInput.IsConnected(0);
			Assert.IsTrue(SystemXInput.Release(TimeSpan.FromSeconds(5)));
			var after = watch.ElapsedMilliseconds;
			Assert.AreEqual(IntPtr.Zero, GetModuleHandle(path), "XInput stays loaded.");
			// Measured with every processor busy: its start-up was over 742 ms after it was loaded.
			Assert.IsTrue(after >= 1500, "XInput was unloaded " + after + " ms after it was loaded.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Letting go of XInput time after time leaves it loaded for whoever else in this program holds it, such as a game overlay, and unloads it once they have let go too")]
		public void Letting_go_again_leaves_the_library_to_whoever_else_holds_it()
		{
			var path = LoadedLibrary();
			var theirs = LoadLibrary(path);
			try
			{
				for (var time = 1; time <= 3; time++)
				{
					SystemXInput.IsConnected(0);
					Assert.IsTrue(SystemXInput.Release(TimeSpan.FromSeconds(5)));
					Assert.AreNotEqual(IntPtr.Zero, GetModuleHandle(path),
						"Let go of " + time + " times, XInput was unloaded under another part of this program, whose next call into it ends the program.");
				}
			}
			finally
			{
				FreeLibrary(theirs);
			}
			Assert.AreEqual(IntPtr.Zero, GetModuleHandle(path), "XInput stays loaded although nothing needs it any more.");
			// Loaded anew, it keeps a reference to itself again.
			SystemXInput.IsConnected(0);
			Assert.IsTrue(SystemXInput.Release(TimeSpan.FromSeconds(5)));
			Assert.AreEqual(IntPtr.Zero, GetModuleHandle(path), "XInput stays loaded, as if somebody else still held it.");
		}

		/// <summary>Has the library loaded by a question, as the program does, and gives its path.</summary>
		static string LoadedLibrary()
		{
			if (SharpDX.XInput.Controller.IsLoaded)
				Assert.Inconclusive("Another part of this process holds the XInput library.");
			SystemXInput.IsConnected(0);
			if (SystemXInput.LibraryPath == null)
				Assert.Inconclusive("This machine has no XInput library: " + SystemXInput.LoadError);
			return SystemXInput.LibraryPath;
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Letting go of the controllers, as before Windows removes one or its driver, closes every one this program has open: XInput is unloaded, and no DirectInput device is left")]
		public void Letting_go_of_the_controllers_closes_every_one()
		{
			var path = LoadedLibrary();
			using (var manager = new DirectInput())
			// DirectInput's own number for the mouse, which every computer has. It stands for the controllers the program reads.
			using (var device = new DirectInputDevice(manager, new Guid("6F1D2B60-D5A0-11CF-BFC7-444553540000")))
			{
				var mouse = new UserDevice { Device = device };
				SettingsManager.UserDevices.Items.Add(mouse);
				try
				{
					Assert.IsTrue(new DInputHelper().ReleaseForDeviceRemoval(TimeSpan.FromSeconds(5)), "The controllers were not let go of.");
					Assert.IsTrue(mouse.Device == null && device.Joystick.IsDisposed, "A device DirectInput reads stays open, so Windows cannot remove it without a restart.");
				}
				finally
				{
					SettingsManager.UserDevices.Items.Remove(mouse);
				}
			}
			Assert.AreEqual(IntPtr.Zero, GetModuleHandle(path),
				"XInput stays loaded, and with it every controller it has answered about, so Windows cannot remove one or its driver without a restart.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A library of the wrong bitness is refused and reported, and the probe keeps answering")]
		public void Wrong_bitness_library_is_refused_without_an_exception()
		{
			var folder = OtherBitnessSystemFolder();
			var wrong = folder == null ? null : Path.Combine(folder, "xinput1_4.dll");
			if (wrong == null || !File.Exists(wrong))
				Assert.Inconclusive("No library of the other bitness on this machine.");
			try
			{
				Assert.IsFalse(SystemXInput.Load(wrong), "A library of the wrong bitness must not load.");
				Assert.IsNotNull(SystemXInput.LoadError, "The refusal must say why.");
				Assert.IsNull(SystemXInput.LibraryPath);
				// Nothing to ask, so nothing is connected and nothing throws.
				Assert.IsFalse(SystemXInput.IsConnected(0));
				Assert.AreEqual(false, SystemXInput.SetVibration(0, 0, 0, TimeSpan.FromSeconds(1)));
			}
			finally
			{
				// Back to the real library for the tests that follow.
				SystemXInput.Load(null);
			}
			Assert.IsNotNull(SystemXInput.LibraryPath, "The system library did not come back: " + SystemXInput.LoadError);
		}
	}
}

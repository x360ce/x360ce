// @under-test: App.v4/Controls/PadControl.cs, App.v4/MainForm.cs
// @area: ui   @layer: interactive
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SharpDX.DirectInput;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using x360ce.App;
using x360ce.App.Controls;
using x360ce.App.DInput;
using x360ce.Engine;
using x360ce.Engine.Data;

namespace x360ce.Tests
{
	/// <summary>Picks a device with the real pointer and reads the real screen, as a person does.</summary>
	[TestClass]
	public class DevicePagesOnPickTest
	{
		/// <summary>A window drawn as the program's main window is: everything off the screen first, shown at once.</summary>
		internal class ProgramWindow : Form
		{
			protected override CreateParams CreateParams
			{
				get
				{
					var cp = base.CreateParams;
					cp.ExStyle |= 0x02000000; // WS_EX_COMPOSITED
					return cp;
				}
			}
		}

		[TestMethod, TestCategory("ui-interactive"), TestCategory("mapping")]
		[Description("Picking another device with the mouse puts its pages on the screen while the pointer stays on the list")]
		public void The_pages_change_while_the_pointer_stays_on_the_list()
		{
			Ui.OnUiThread(() =>
			{
				if (Global.DHelper == null)
					Global.InitDHelperHelper();
				var settings = SettingsManager.UserSettings.ItemsToArraySynchronized();
				var listed = SettingsManager.UserDevices.ItemsToArraySynchronized();
				var game = SettingsManager.CurrentGame;
				var status = SettingsManager.Current.NotifySettingsStatus;
				SettingsManager.Current.NotifySettingsStatus = count => { };
				var settingsMap = SettingsManager.Current.SettingsMap;
				Predicate<SettingsMapItem> controller1 = x => x.MapTo == MapTo.Controller1;
				var earlier = settingsMap.Where(x => controller1(x)).ToArray();
				settingsMap.RemoveAll(controller1);
				var pointer = Cursor.Position;
				try
				{
					var played = DeviceOnTwoTabsTest.NewGame();
					SettingsManager.UserSettings.Items.Clear();
					var devices = new[] { DeviceOnTwoTabsTest.NewDevice("Wheel"), DeviceOnTwoTabsTest.NewDevice("Mouse") };
					devices[0].CapType = (int)DeviceType.Driving;
					devices[1].CapType = (int)DeviceType.Mouse;
					var rows = new List<UserSetting>();
					foreach (var device in devices)
					{
						SettingsManager.UserDevices.Items.Add(device);
						rows.Add(DeviceOnTwoTabsTest.Map(played, device, MapTo.Controller1));
					}
					SettingsManager.UpdateCurrentGame(played);
					using (var form = new ProgramWindow { StartPosition = FormStartPosition.Manual, Location = new Point(20, 20), Width = 1300, Height = 900, TopMost = true })
					using (var pad = new PadControl(MapTo.Controller1) { Dock = DockStyle.Fill })
					using (var ticks = new Timer { Interval = 30 })
					{
						form.Controls.Add(pad);
						pad.InitPadControl();
						pad.UpdateSettingsMap();
						pad.InitPadData();
						// The updates the engine sends the page many times a second.
						var update = typeof(PadControl).GetMethod("Global_UpdateControlFromStates", BindingFlags.Instance | BindingFlags.NonPublic);
						ticks.Tick += (s, e) => update.Invoke(pad, new object[] { pad, EventArgs.Empty });
						JocysCom.ClassLibrary.Controls.Themes.FormsTheme.Apply(form);
						form.Show();
						form.Activate();
						pad.UpdateFromCurrentGame(rows[0].InstanceGuid);
						ticks.Start();
						var away = form.PointToScreen(new Point(form.ClientSize.Width - 20, form.ClientSize.Height - 20));
						Cursor.Position = away;
						Pump(1500);
						var tabs = pad.PadTabControl;
						var strip = tabs.RectangleToScreen(new Rectangle(0, 0, tabs.Width, tabs.GetTabRect(0).Bottom));
						var before = Capture(strip);
						var grid = pad.MappedDevicesDataGridView;
						var cell = grid.GetCellDisplayRectangle(grid.Columns[nameof(PadControl.ProductNameColumn)].Index, 1, false);
						Cursor.Position = grid.PointToScreen(new Point(cell.Left + cell.Width / 2, cell.Top + cell.Height / 2));
						Pump(300);
						mouse_event(0x0002, 0, 0, 0, IntPtr.Zero); // Left button down.
						mouse_event(0x0004, 0, 0, 0, IntPtr.Zero); // Left button up.
						var drawn = Pump(1500);
						var over = Capture(strip);
						Cursor.Position = away;
						Pump(1500);
						var after = Capture(strip);
						Assert.AreSame(rows[1], pad.GetSelectedSetting(), "The click did not pick the second device, so the test shows nothing.");
						Assert.IsTrue(tabs.TabPages.Contains(pad.MouseTabPage), "The mouse's page is not on the strip.");
						Assert.IsTrue(Differences(before, over) > 100, "The mouse is picked and its pages are on the strip, but the screen "
							+ "still shows the wheel's while the pointer stays on the list. Drawn meanwhile: " + drawn);
						Assert.AreEqual(0, Differences(over, after), "The strip on the screen changed again as the pointer left the list. Drawn meanwhile: " + drawn);
					}
				}
				finally
				{
					Cursor.Position = pointer;
					settingsMap.RemoveAll(controller1);
					settingsMap.AddRange(earlier);
					SettingsManager.Current.NotifySettingsStatus = status;
					SettingsManager.UpdateCurrentGame(game);
					SettingsManager.UserSettings.Items.Clear();
					foreach (var item in settings)
						SettingsManager.UserSettings.Items.Add(item);
					SettingsManager.UserDevices.Items.Clear();
					foreach (var item in listed)
						SettingsManager.UserDevices.Items.Add(item);
				}
			}, "Picking a device with the mouse");
		}

		/// <summary>Runs the window's messages for a time, and says which controls were drawn most.</summary>
		/// <remarks>Message by message against a clock: a control that is never done drawing would hold Application.DoEvents for ever.</remarks>
		static string Pump(int milliseconds)
		{
			var drawn = new Dictionary<IntPtr, int>();
			var watch = Stopwatch.StartNew();
			while (watch.ElapsedMilliseconds < milliseconds)
			{
				MSG msg;
				if (!PeekMessage(out msg, IntPtr.Zero, 0, 0, 1))
				{
					System.Threading.Thread.Sleep(1);
					continue;
				}
				if (msg.message == 0x000F) // WM_PAINT
				{
					int count;
					drawn.TryGetValue(msg.hwnd, out count);
					drawn[msg.hwnd] = count + 1;
				}
				var message = Message.Create(msg.hwnd, (int)msg.message, msg.wParam, msg.lParam);
				if (Application.FilterMessage(ref message))
					continue;
				TranslateMessage(ref msg);
				DispatchMessage(ref msg);
			}
			return string.Join(", ", drawn.OrderByDescending(x => x.Value).Take(6).Select(x =>
			{
				var control = Control.FromHandle(x.Key);
				return (control == null ? "window" : control.GetType().Name + " " + control.Name) + " x" + x.Value;
			}));
		}

		static Bitmap Capture(Rectangle area)
		{
			var picture = new Bitmap(area.Width, area.Height);
			using (var graphics = Graphics.FromImage(picture))
				graphics.CopyFromScreen(area.Location, Point.Empty, area.Size);
			return picture;
		}

		static int Differences(Bitmap a, Bitmap b)
		{
			var count = 0;
			for (var y = 0; y < a.Height; y++)
				for (var x = 0; x < a.Width; x++)
					if (a.GetPixel(x, y) != b.GetPixel(x, y))
						count++;
			return count;
		}

		[StructLayout(LayoutKind.Sequential)]
		struct MSG
		{
			public IntPtr hwnd;
			public uint message;
			public IntPtr wParam;
			public IntPtr lParam;
			public uint time;
			public int x;
			public int y;
		}

		[DllImport("user32.dll", CharSet = CharSet.Unicode)]
		static extern bool PeekMessage(out MSG message, IntPtr window, uint min, uint max, uint remove);

		[DllImport("user32.dll")]
		static extern bool TranslateMessage(ref MSG message);

		[DllImport("user32.dll", CharSet = CharSet.Unicode)]
		static extern IntPtr DispatchMessage(ref MSG message);

		[DllImport("user32.dll")]
		static extern void mouse_event(uint flags, int dx, int dy, uint data, IntPtr extra);
	}
}

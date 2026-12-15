// @under-test: App.v4/MainForm.cs, App.v4/Controls/PadControl.cs
// @area: ui   @layer: unit
using JocysCom.ClassLibrary.Controls.Themes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using x360ce.App;
using x360ce.App.Controls;
using x360ce.Engine;
using x360ce.Engine.Data;

namespace x360ce.Tests
{
	/// <summary>
	/// A tab whose picture or words change is drawn again at once, not when the mouse next moves over the tabs.
	/// </summary>
	/// <remarks>
	/// The main window draws everything on it off the screen first, and in such a window Windows does not draw a tab strip
	/// again when a tab on it changes. The Issues tab kept its warning after its last issue was gone, until the mouse moved
	/// over it (4.35.3.0), and it never blinked for a critical one.
	/// </remarks>
	[TestClass]
	public class TabChangeDrawnTest
	{
		[TestMethod, TestCategory("ui"), TestCategory("diagnostics"), TestCategory("critical")]
		[Description("The Issues tab is drawn again as an issue is found, as the last one goes, and at each blink while one is critical")]
		public void The_issues_tab_is_drawn_again_as_issues_come_and_go()
		{
			Ui.OnUiThread(() =>
			{
				var oldCloud = Global.CloudClient;
				if (Global.CloudClient == null)
					Global.CloudClient = new CloudClient();
				try
				{
					// The main window itself starts the program when it is shown, so it stays unseen and its pages stand in another.
					using (var program = new MainForm())
					using (var window = ShownWindow())
					using (var main = new MainControl { Dock = DockStyle.Fill })
					{
						window.Controls.Add(main);
						FormsTheme.Apply(window);
						program.Main = main;
						// Made here and never due: the test does the blinking itself.
						program.IssueIconTimer = new System.Timers.Timer { AutoReset = false, Interval = int.MaxValue };
						var update = typeof(MainForm).GetMethod("UpdateIssuesIcon", BindingFlags.Instance | BindingFlags.NonPublic);
						Action<int, int> found = (critical, moderate) =>
						{
							main.IssuesPanel.CriticalIssuesCount = critical;
							main.IssuesPanel.ModerateIssuesCount = moderate;
							update.Invoke(program, null);
						};
						found(0, 0);
						AssertDrawnAgain(main.IssuesTabPage, "an issue is found", () => found(0, 1));
						AssertDrawnAgain(main.IssuesTabPage, "the last issue is gone", () => found(0, 0));
						AssertDrawnAgain(main.IssuesTabPage, "a critical issue is found", () => found(1, 1));
						AssertDrawnAgain(main.IssuesTabPage, "it blinks", () => found(1, 1));
					}
				}
				finally
				{
					Global.CloudClient = oldCloud;
				}
			}, "Showing the Issues tab");
		}

		[TestMethod, TestCategory("ui"), TestCategory("devices"), TestCategory("critical")]
		[Description("The Direct Input tab is drawn again as the device it names goes offline and as none is picked")]
		public void The_direct_input_tab_is_drawn_again_as_its_device_changes()
		{
			Ui.OnUiThread(() =>
			{
				using (var window = ShownWindow())
				using (var pad = new PadControl(MapTo.Controller1) { Dock = DockStyle.Fill })
				{
					window.Controls.Add(pad);
					FormsTheme.Apply(window);
					var update = typeof(PadControl).GetMethod("UpdateDirectInputTabPage", BindingFlags.Instance | BindingFlags.NonPublic);
					Action<UserDevice> picked = x => update.Invoke(pad, new object[] { x });
					var device = new UserDevice { InstanceGuid = Guid.NewGuid(), ProductName = "Pad", IsOnline = true };
					picked(device);
					device.IsOnline = false;
					AssertDrawnAgain(pad.DirectInputTabPage, "the device goes offline", () => picked(device));
					AssertDrawnAgain(pad.DirectInputTabPage, "no device is picked", () => picked(null));
				}
			}, "Showing the Direct Input tab");
		}

		/// <summary>A window drawn as the main window is, shown off the screens.</summary>
		static Form ShownWindow()
		{
			var window = new DevicePagesOnPickTest.ProgramWindow
			{
				StartPosition = FormStartPosition.Manual,
				Location = new Point(-5000, -5000),
				ClientSize = new Size(1352, 900),
				ShowInTaskbar = false,
			};
			window.Show();
			return window;
		}

		/// <summary>Fails unless a change on a tab has Windows draw the place the tab stands in again.</summary>
		static void AssertDrawnAgain(TabPage page, string when, Action change)
		{
			var tabs = (TabControl)page.Parent;
			var picture = page.ImageKey;
			var words = page.Text;
			Application.DoEvents();
			// All of the strip is drawn, so what is asked for next is asked for by the change.
			ValidateRect(tabs.Handle, IntPtr.Zero);
			change();
			Assert.IsTrue(page.ImageKey != picture || page.Text != words, "Nothing changed on the tab as " + when + ", so this proves nothing.");
			RECT asked;
			GetUpdateRect(tabs.Handle, out asked, false);
			var area = Rectangle.FromLTRB(asked.Left, asked.Top, asked.Right, asked.Bottom);
			var tab = tabs.GetTabRect(tabs.TabPages.IndexOf(page));
			Assert.IsTrue(area.Contains(tab), "The tab “" + page.Text + "” at " + tab + " is not drawn again as " + when
				+ ": the screen keeps “" + words + "” and its picture until the mouse moves over the tabs. Drawn again: " + area + ".");
		}

		[StructLayout(LayoutKind.Sequential)]
		struct RECT
		{
			public int Left;
			public int Top;
			public int Right;
			public int Bottom;
		}

		[DllImport("user32.dll")]
		static extern bool GetUpdateRect(IntPtr window, out RECT area, bool erase);

		[DllImport("user32.dll")]
		static extern bool ValidateRect(IntPtr window, IntPtr area);
	}
}

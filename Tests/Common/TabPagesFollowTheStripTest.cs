// @under-test: Engine/JocysCom/Controls/Themes/Default.Forms.cs, App.v4/Controls/PadControl.cs, App.v4/Controls/PadControl.Designer.cs
// @area: ui   @layer: unit
using JocysCom.ClassLibrary.Controls;
using JocysCom.ClassLibrary.Controls.Themes;
using JocysCom.ClassLibrary.Controls.UiTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using x360ce.App;
using x360ce.App.Controls;
using x360ce.Engine;
using x360ce.Engine.Data;

namespace x360ce.Tests
{
	/// <summary>
	/// A tab strip puts each of its pages where its tabs leave room for it, whatever has happened to the strip.
	/// </summary>
	/// <remarks>
	/// The strip shows its tabs in as many rows as they need and its pages stand under them. A page stood a row lower than the
	/// room under the tabs, or at the top of the strip, and the Buttons page showed its note and rows pushed down and cut off.
	/// </remarks>
	[TestClass]
	public class TabPagesFollowTheStripTest
	{
		public TestContext TestContext { get; set; }

		/// <summary>The pages of the program that hold tab strips: a controller's pages with Direct Input's, Options and About.</summary>
		static Func<Control>[] Surfaces()
		{
			return new Func<Control>[]
			{
				() => Registered(new PadControl(MapTo.Controller1), "Controller 1"),
				() => Registered(new OptionsUserControl(), "Options"),
				() => Registered(new AboutControl(), "About"),
			};
		}

		static Control Registered(Control page, string caption)
		{
			UiLanguage.Register(page);
			return OptionsLayoutTest.MainWindowAtDefaultSize(page, caption);
		}

		[TestMethod, TestCategory("ui"), TestCategory("critical")]
		[Description("At 100, 125 and 150 %, in both themes, on the Controller, Options and About pages, every page of every tab strip stands in the room the strip leaves under its tabs, the shown page and the pages not shown: as the window opens, as each tab is chosen, after the window is made narrow and wide again, after the language and the theme change, as a device brings tabs and takes them away, and after the window is minimised and restored; and on the Buttons page the note stands a row's margin below the page's top")]
		public void Every_page_stands_in_the_room_under_its_tabs()
		{
			var faults = new List<string>();
			var report = new List<string>();
			foreach (var zoom in new[] { 1f, 1.25f, 1.5f })
				ButtonIconTest.OnEverySurface(Surfaces(), (form, when) =>
				{
					var window = (Form)form;
					var opened = window.Size;
					var check = new Action<string>(step => Check(window, when + ", " + step, report, faults));
					check("as the window opens");
					foreach (var tabs in Strips(window))
						foreach (TabPage tab in tabs.TabPages)
						{
							tabs.SelectedTab = tab;
							Application.DoEvents();
							check("choosing " + tabs.Name + " " + tab.Text);
						}
					window.Width = Math.Max(window.MinimumSize.Width, 300);
					Application.DoEvents();
					check("a narrow window");
					window.Size = opened;
					Application.DoEvents();
					check("the window as wide again");
					var other = AppLanguages.All.Single(x => x.Culture == "de");
					AppLanguages.Use(other);
					Application.DoEvents();
					check("the language changed to " + other.Name);
					AppLanguages.Use(AppLanguages.All[0]);
					Application.DoEvents();
					check("the language changed back");
					var theme = FormsTheme.Theme == ThemeType.Light ? ThemeType.Dark : ThemeType.Light;
					FormsTheme.SetTheme(theme);
					FormsTheme.Apply(window);
					Application.DoEvents();
					check("the theme changed to " + theme);
					FormsTheme.SetTheme(theme == ThemeType.Light ? ThemeType.Dark : ThemeType.Light);
					FormsTheme.Apply(window);
					Application.DoEvents();
					check("the theme changed back");
					var pad = PadPageShortWindowTest.Descendants(window).OfType<PadControl>().SingleOrDefault();
					if (pad != null)
					{
						foreach (var type in new[] { SharpDX.DirectInput.DeviceType.Driving, SharpDX.DirectInput.DeviceType.Mouse, SharpDX.DirectInput.DeviceType.Gamepad })
						{
							var device = new UserDevice { InstanceGuid = Guid.NewGuid(), ProductName = type.ToString(), CapType = (int)type };
							pad.UpdateWheelTabs(device);
							pad.DirectInputTabPage.Text = PadControl.DirectInputTabTitle(device);
							Application.DoEvents();
							check("the device " + type + " brings its tabs");
							pad.UpdateWheelTabs(null);
							pad.DirectInputTabPage.Text = PadControl.DirectInputTabTitle(null);
							Application.DoEvents();
							check("the device " + type + " takes them away");
						}
						var mouse = new UserDevice { InstanceGuid = Guid.NewGuid(), ProductName = "Mouse", CapType = (int)SharpDX.DirectInput.DeviceType.Mouse };
						var driving = new UserDevice { InstanceGuid = Guid.NewGuid(), ProductName = "Wheel", CapType = (int)SharpDX.DirectInput.DeviceType.Driving };
						foreach (var chosen in new[] { mouse, driving, mouse, driving })
						{
							try
							{
								pad.UpdateWheelTabs(chosen);
							}
							catch (Exception ex)
							{
								faults.Add(when + ": choosing " + chosen.ProductName + " after the other threw " + ex);
							}
							Application.DoEvents();
							var hasMouse = pad.PadTabControl.TabPages.Contains(pad.MouseTabPage);
							var hasWheel = pad.PadTabControl.TabPages.Contains(pad.WheelTabPage);
							if (hasMouse != (chosen == mouse) || hasWheel != (chosen == driving))
								faults.Add(string.Format("{0}: choosing {1} after the other leaves the Mouse page {2} and the Wheel page {3}.", when, chosen.ProductName, hasMouse, hasWheel));
						}
						pad.PadTabControl.SelectedTab = pad.ButtonsTabPage;
						Application.DoEvents();
						var page = pad.ButtonsTabPage;
						var note = pad.AxisToButtonNoteLabel;
						var noteAt = page.RectangleToClient(note.Parent.RectangleToScreen(note.Bounds));
						var margin = note.Margin.Top + page.Padding.Top;
						if (noteAt.Top != margin)
							faults.Add(string.Format("{0}: the Buttons page's note is {1} px below its top, not {2}.", when, noteAt.Top, margin));
					}
					window.WindowState = FormWindowState.Minimized;
					Application.DoEvents();
					window.WindowState = FormWindowState.Normal;
					Application.DoEvents();
					check("the window minimised and restored");
				}, zoom: zoom);
			foreach (var line in report)
				TestContext.WriteLine(line);
			Assert.AreEqual(0, faults.Count, faults.Count + " fault(s):" + Environment.NewLine + string.Join(Environment.NewLine, faults.Distinct()));
		}

		[TestMethod, TestCategory("ui"), TestCategory("critical")]
		[Description("At 100, 125 and 150 %, in both themes, with a wheel's tabs and Ukrainian, the longest words, in the window narrowed from its opening width and from its smallest until the Controller page's tab strip is of more than one row, the strip draws every tab with its own words, a tab of one row never over the tabs of another, and each page shown stands in the room under the tabs")]
		public void A_strip_of_several_rows_draws_every_tab()
		{
			var faults = new List<string>();
			var report = new List<string>();
			foreach (var zoom in new[] { 1f, 1.25f, 1.5f })
				ButtonIconTest.OnEverySurface(new Func<Control>[] { () => Registered(new PadControl(MapTo.Controller1), "Controller 1") }, (form, when) =>
				{
					var window = (Form)form;
					var pad = PadPageShortWindowTest.Descendants(window).OfType<PadControl>().Single();
					var tabs = pad.PadTabControl;
					var wheel = new UserDevice { InstanceGuid = Guid.NewGuid(), ProductName = "Logitech G27 Racing Wheel USB", CapType = (int)SharpDX.DirectInput.DeviceType.Driving };
					try
					{
						AppLanguages.Use(AppLanguages.All.Single(x => x.Culture == "uk"));
						pad.UpdateWheelTabs(wheel);
						pad.DirectInputTabPage.Text = PadControl.DirectInputTabTitle(wheel);
						var opened = window.Size;
						var smallest = new Size((int)Math.Round(PadPageShortWindowTest.MinimumWindowSize().Width / ControlsHelper.DpiScale * zoom), opened.Height);
						foreach (var size in new[] { Folded(window, tabs, opened), Folded(window, tabs, smallest) })
						{
							window.Size = size;
							Application.DoEvents();
							var at = string.Format("{0}, window {1}, {2} rows of tabs", when, size, tabs.RowCount);
							report.Add(at);
							if (tabs.RowCount < 2)
								faults.Add(at + ": the strip has one row, so this does not test a strip of several.");
							foreach (TabPage tab in tabs.TabPages)
							{
								tabs.SelectedTab = tab;
								Application.DoEvents();
								if (tab.Bounds != tabs.DisplayRectangle)
									faults.Add(string.Format("{0}, {1}: the page is at {2}, not in the room under the tabs, {3}.", at, tab.Text, tab.Bounds, tabs.DisplayRectangle));
							}
							faults.AddRange(UndrawnTabs(tabs).Select(x => at + ": " + x));
							SavePicture(window, string.Format("tabs-of-several-rows-{0}-{1}", when.Replace(" ", "-").Replace("%", ""), size.Width));
						}
					}
					finally
					{
						AppLanguages.Use(AppLanguages.All[0]);
					}
				}, zoom: zoom);
			foreach (var line in report)
				TestContext.WriteLine(line);
			Assert.AreEqual(0, faults.Count, faults.Count + " fault(s):" + Environment.NewLine + string.Join(Environment.NewLine, faults.Distinct()));
		}

		[TestMethod, TestCategory("ui"), TestCategory("critical")]
		[Description("At the screen's own scale, in both themes, in Ukrainian in a window as narrow as takes the Controller page's tab strip with a wheel's tabs to a second row, with and without those tabs, the window's smallest height is that of a strip of one row and a row of tabs for each row after the first, and the Buttons page shows all 14 rows whole")]
		public void The_smallest_window_has_room_for_every_row_of_tabs()
		{
			var faults = new List<string>();
			var report = new List<string>();
			var several = 0;
			ButtonIconTest.OnEverySurface(new Func<Control>[] { () => Registered(new PadControl(MapTo.Controller1), "Controller 1") }, (form, when) =>
			{
				var window = (Form)form;
				var pad = PadPageShortWindowTest.Descendants(window).OfType<PadControl>().Single();
				var tabs = pad.PadTabControl;
				var wheel = new UserDevice { InstanceGuid = Guid.NewGuid(), ProductName = "Logitech G27 Racing Wheel USB", CapType = (int)SharpDX.DirectInput.DeviceType.Driving };
				var smallest = PadPageShortWindowTest.MinimumWindowSize();
				try
				{
					// The window's smallest height before the strip takes a second row is what the program keeps room on top of.
					window.MinimumSize = new Size(0, smallest.Height);
					AppLanguages.Use(AppLanguages.All.Single(x => x.Culture == "uk"));
					pad.UpdateWheelTabs(wheel);
					pad.DirectInputTabPage.Text = PadControl.DirectInputTabTitle(wheel);
					smallest = new Size(Folded(window, tabs, smallest).Width, smallest.Height);
					window.MinimumSize = smallest;
					window.Size = smallest;
					foreach (var device in new[] { null, wheel, null, wheel })
					{
						pad.UpdateWheelTabs(device);
						pad.DirectInputTabPage.Text = PadControl.DirectInputTabTitle(device);
						Application.DoEvents();
						Application.DoEvents();
						pad.PadTabControl.SelectedTab = pad.ButtonsTabPage;
						Application.DoEvents();
						var page = pad.ButtonsTabPage;
						var last = ButtonIconTest.All(page).OfType<AxisToButtonUserControl>().OrderBy(x => x.Top).Last();
						var bottom = page.RectangleToClient(last.Parent.RectangleToScreen(last.Bounds)).Bottom;
						var expected = smallest.Height + (tabs.RowCount - 1) * tabs.GetTabRect(0).Height;
						var line = string.Format("{0}, {1}: {2} rows of tabs, the window {3} and at least {4} tall, the Buttons page's last row ends {5} of {6}",
							when, device == null ? "no device" : "a wheel", tabs.RowCount, window.Size, window.MinimumSize.Height, bottom, page.ClientSize.Height);
						report.Add(line);
						if (tabs.RowCount > 1)
							several++;
						if (window.MinimumSize.Height != expected)
							faults.Add(line + ": the window's smallest height is not " + expected + ".");
						if (bottom > page.ClientSize.Height)
							faults.Add(line + ": not every row is shown whole.");
					}
				}
				finally
				{
					AppLanguages.Use(AppLanguages.All[0]);
				}
			});
			if (several == 0)
				faults.Add("No strip had more than one row of tabs, so this tests nothing.");
			foreach (var line in report)
				TestContext.WriteLine(line);
			Assert.AreEqual(0, faults.Count, faults.Count + " fault(s):" + Environment.NewLine + string.Join(Environment.NewLine, faults.Distinct()));
		}

		/// <summary>
		/// The window as narrow as takes the strip to a second row: narrowed from <paramref name="size"/> a step at a time, so the
		/// strip is tested with several rows whatever room the window gives it.
		/// </summary>
		static Size Folded(Form window, TabControl tabs, Size size)
		{
			for (var width = size.Width; width >= 400; width -= 20)
			{
				window.Size = new Size(width, size.Height);
				Application.DoEvents();
				if (tabs.RowCount > 1)
					break;
			}
			return window.Size;
		}

		/// <summary>The folder a picture of each step is saved in, to be looked at, when the environment names one.</summary>
		static readonly string PictureFolder = Environment.GetEnvironmentVariable("X360CE_TEST_PICTURES");

		/// <summary>Saves a picture of the window in <see cref="PictureFolder"/>, when the environment names one.</summary>
		static void SavePicture(Form window, string name)
		{
			if (string.IsNullOrEmpty(PictureFolder))
				return;
			Directory.CreateDirectory(PictureFolder);
			using (var bitmap = new Bitmap(window.Width, window.Height))
			{
				window.DrawToBitmap(bitmap, new Rectangle(Point.Empty, window.Size));
				bitmap.Save(Path.Combine(PictureFolder, name + ".png"), ImageFormat.Png);
			}
		}

		/// <summary>The tabs of a strip drawn with none of their own words showing, which another tab is drawn over.</summary>
		static IEnumerable<string> UndrawnTabs(TabControl tabs)
		{
			var rects = Enumerable.Range(0, tabs.TabCount).Select(i => tabs.GetTabRect(i)).ToList();
			var offset = rects.Where(r => r.X >= 0).Min(r => r.X);
			using (var bitmap = new Bitmap(tabs.Width, tabs.Height))
			{
				tabs.DrawToBitmap(bitmap, new Rectangle(Point.Empty, tabs.Size));
				for (var i = 0; i < rects.Count; i++)
				{
					var r = rects[i];
					var inside = Rectangle.Intersect(new Rectangle(r.X - offset + 4, r.Y + 4, Math.Max(1, r.Width - 8), Math.Max(1, r.Height - 8)), new Rectangle(0, 0, bitmap.Width, bitmap.Height));
					var face = bitmap.GetPixel(inside.X, inside.Y);
					var marks = 0;
					for (var y = inside.Top; y < inside.Bottom; y++)
						for (var x = inside.Left; x < inside.Right; x++)
							if (Math.Abs(bitmap.GetPixel(x, y).GetBrightness() - face.GetBrightness()) > 0.2f)
								marks++;
					if (marks < 8)
						yield return string.Format("the tab {0} \"{1}\" at {2} shows no words of its own.", i, tabs.TabPages[i].Text, r);
				}
			}
		}

		/// <summary>The tab strips the window holds with a window of their own.</summary>
		static List<TabControl> Strips(Form window)
		{
			return PadPageShortWindowTest.Descendants(window).OfType<TabControl>().Where(x => x.IsHandleCreated).ToList();
		}

		/// <summary>Adds a fault for each page of each strip that does not stand in the room under its tabs.</summary>
		static void Check(Form window, string when, List<string> report, List<string> faults)
		{
			foreach (var tabs in Strips(window))
			{
				var room = tabs.DisplayRectangle;
				foreach (TabPage page in tabs.TabPages)
				{
					var shown = page == tabs.SelectedTab;
					var line = string.Format("{0}: {1} {2}{3} is at {4}, the room under the tabs of {5} rows is {6}.",
						when, tabs.Name, page.Text, shown ? " (shown)" : "", page.Bounds, tabs.RowCount, room);
					report.Add(line);
					if (shown && page.Bounds != room)
						faults.Add(line);
				}
			}
		}
	}
}

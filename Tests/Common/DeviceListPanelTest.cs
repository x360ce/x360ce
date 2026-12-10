// @under-test: App.v4/Controls/PadControl.cs, App.v4/Controls/PadControl.Designer.cs, Engine/JocysCom/Controls/Themes/Default.Forms.cs
// @area: mapping   @layer: unit
using JocysCom.ClassLibrary.Controls;
using JocysCom.ClassLibrary.Controls.Themes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using x360ce.App;
using x360ce.App.Controls;
using x360ce.Engine;
using x360ce.Engine.Data;

namespace x360ce.Tests
{
	/// <summary>
	/// The Controller page's device list: a narrow column to the left of the pages, with Add and Remove above its list, three
	/// check boxes and the selected device's details below it.
	/// </summary>
	[TestClass]
	public class DeviceListPanelTest
	{
		public TestContext TestContext { get; set; }

		/// <summary>A name much longer than the narrow list's room.</summary>
		const string LongName = "Thrustmaster T.16000M FCS Flight Pack - Joystick, Throttle and Rudder Pedals (Hot Swap)";

		/// <summary>Shows Controller 1's page with two devices mapped, the first selected, and runs the test on it.</summary>
		/// <param name="test">The test, given the page, its rows and their devices.</param>
		/// <param name="theme">
		/// The theme to draw the page in, chosen before the page is made, as the program chooses it, or none for a page left
		/// as Windows Forms draws it.
		/// </param>
		static void OnPage(Action<PadControl, UserSetting[], UserDevice[]> test, ThemeType? theme = null)
		{
			Ui.OnUiThread(() =>
			{
				var settings = SettingsManager.UserSettings.ItemsToArraySynchronized();
				var pads = SettingsManager.PadSettings.ItemsToArraySynchronized();
				var listed = SettingsManager.UserDevices.ItemsToArraySynchronized();
				var game = SettingsManager.CurrentGame;
				var status = SettingsManager.Current.NotifySettingsStatus;
				var scripts = SettingsManager.Options.AllowAutoHotkeyScripts;
				SettingsManager.Current.NotifySettingsStatus = count => { };
				// A page adds its boxes to the settings map and nothing takes them out, so the boxes of a page built earlier in
				// this process would receive the settings instead of this page's own.
				var settingsMap = SettingsManager.Current.SettingsMap;
				Predicate<SettingsMapItem> controller1 = x => x.MapTo == MapTo.Controller1;
				var earlier = settingsMap.Where(x => controller1(x)).ToArray();
				settingsMap.RemoveAll(controller1);
				try
				{
					if (theme.HasValue)
						FormsTheme.SetTheme(theme.Value);
					SettingsManager.Options.AllowAutoHotkeyScripts = false;
					var played = DeviceOnTwoTabsTest.NewGame();
					SettingsManager.UserSettings.Items.Clear();
					var devices = new[] { DeviceOnTwoTabsTest.NewDevice(LongName), DeviceOnTwoTabsTest.NewDevice("Pad") };
					devices[0].DevManufacturer = "Thrustmaster";
					devices[1].DevManufacturer = "Acme";
					var rows = new List<UserSetting>();
					foreach (var device in devices)
					{
						SettingsManager.UserDevices.Items.Add(device);
						var row = DeviceOnTwoTabsTest.Map(played, device, MapTo.Controller1);
						row.IsOnline = device == devices[0];
						rows.Add(row);
					}
					SettingsManager.UpdateCurrentGame(played);
					using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), ShowInTaskbar = false, Width = 1400, Height = 1000 })
					using (var pad = new PadControl(MapTo.Controller1) { Dock = DockStyle.Fill })
					{
						form.Controls.Add(pad);
						pad.InitPadControl();
						pad.UpdateSettingsMap();
						pad.InitPadData();
						if (theme.HasValue)
							FormsTheme.Apply(form);
						form.Show();
						pad.UpdateFromCurrentGame(rows[0].InstanceGuid);
						Application.DoEvents();
						Assert.AreSame(rows[0], pad.GetSelectedSetting(), "The first row is not selected, so the test shows nothing.");
						test(pad, rows.ToArray(), devices);
					}
				}
				finally
				{
					if (theme.HasValue)
						FormsTheme.SetTheme(ThemeType.Light);
					settingsMap.RemoveAll(controller1);
					settingsMap.AddRange(earlier);
					SettingsManager.Current.NotifySettingsStatus = status;
					SettingsManager.Options.AllowAutoHotkeyScripts = scripts;
					SettingsManager.CurrentGame = game;
					SettingsManager.UserSettings.Items.Clear();
					foreach (var item in settings)
						SettingsManager.UserSettings.Items.Add(item);
					SettingsManager.PadSettings.Items.Clear();
					foreach (var item in pads)
						SettingsManager.PadSettings.Items.Add(item);
					SettingsManager.UserDevices.Items.Clear();
					foreach (var item in listed)
						SettingsManager.UserDevices.Items.Add(item);
				}
			});
		}

		/// <summary>The details panel's pairs, by name.</summary>
		static Dictionary<string, string> Details(PadControl pad)
		{
			return pad.DeviceDetailsDataGridView.Rows.Cast<DataGridViewRow>()
				.ToDictionary(x => (string)x.Cells[0].Value, x => (string)x.Cells[1].Value);
		}

		[TestMethod, TestCategory("ui"), TestCategory("mapping")]
		[Description("Picking another device in the list swaps the pages only that kind of device has: the Mouse page for a mouse, the Wheel pages for a wheel, in both directions")]
		public void Picking_a_device_switches_its_own_pages()
		{
			OnPage((pad, rows, devices) =>
			{
				// The wheel stands first in the list and the mouse second, as a wheel and a mouse do in the running program.
				devices[0].CapType = (int)SharpDX.DirectInput.DeviceType.Driving;
				devices[1].CapType = (int)SharpDX.DirectInput.DeviceType.Mouse;
				// The plugins the program ships bring the Wheel Telemetry page, as they do in the running program.
				var manager = x360ce.App.Plugins.PluginManager.Current;
				x360ce.App.Plugins.PluginManager.Current = x360ce.App.Plugins.PluginDocs.EmbeddedManager();
				pad.UpdateWheelTelemetryPluginUi();
				try
				{
					var grid = (DataGridView)pad.Controls.Find("MappedDevicesDataGridView", true).Single();
					// Picks a device as a person does, by moving to its row; first the list is rebuilt, as the program does when
					// a device is mapped or its settings change, when asked to.
					Action<UserSetting, bool> pick = (row, rebuild) =>
					{
						if (rebuild)
						{
							pad.UpdateFromCurrentGame(pad.GetSelectedSetting().InstanceGuid);
							// The grid stands on the row that is selected, whichever way it was left, so moving to another row selects it.
							var selected = grid.SelectedRows.Cast<DataGridViewRow>().Single();
							Assert.IsNotNull(grid.CurrentCell, "The list was rebuilt and stands on no cell.");
							Assert.AreEqual(selected.Index, grid.CurrentCell.RowIndex, "The list stands on one row and has another selected.");
						}
						var column = grid.Columns.GetFirstColumn(DataGridViewElementStates.Visible);
						grid.CurrentCell = grid.Rows.Cast<DataGridViewRow>().Single(x => x.DataBoundItem == row).Cells[column.Index];
						Application.DoEvents();
						var shown = string.Join(", ", pad.PadTabControl.TabPages.Cast<TabPage>().Select(x => x.Name));
						var tabs = pad.PadTabControl.TabPages;
						var wheel = row == rows[0];
						Assert.AreSame(row, pad.GetSelectedSetting(), "The row was not picked. Pages: " + shown);
						Assert.AreEqual(!wheel, tabs.Contains(pad.MouseTabPage), "The Mouse page is wrong for " + (wheel ? "the wheel" : "the mouse") + " in: " + shown);
						Assert.AreEqual(wheel, tabs.Contains(pad.WheelTabPage), "The Wheel page is wrong for " + (wheel ? "the wheel" : "the mouse") + " in: " + shown);
						Assert.AreEqual(wheel, pad.WheelTelemetryTabPage != null && tabs.Contains(pad.WheelTelemetryTabPage), "The Wheel Telemetry page is wrong for " + (wheel ? "the wheel" : "the mouse") + " in: " + shown);
					};
					pick(rows[1], false);
					pick(rows[0], false);
					pick(rows[1], false);
					pick(rows[0], true);
					pick(rows[1], true);
					pick(rows[0], false);
				}
				finally
				{
					x360ce.App.Plugins.PluginManager.Current = manager;
					pad.UpdateWheelTelemetryPluginUi();
				}
			});
		}

		[TestMethod, TestCategory("ui"), TestCategory("mapping"), TestCategory("startup")]
		[Description("The pages a device adds to the strip were laid out as the window came up, so picking the device swaps the pages without laying any of them out")]
		public void Picking_a_device_does_not_lay_out_the_pages_it_adds()
		{
			OnPage((pad, rows, devices) =>
			{
				devices[0].CapType = (int)SharpDX.DirectInput.DeviceType.Driving;
				devices[1].CapType = (int)SharpDX.DirectInput.DeviceType.Mouse;
				var manager = x360ce.App.Plugins.PluginManager.Current;
				x360ce.App.Plugins.PluginManager.Current = x360ce.App.Plugins.PluginDocs.EmbeddedManager();
				pad.UpdateWheelTelemetryPluginUi();
				try
				{
					// A window wide enough for the strip to stay on one row, which it does in the running program; a strip that wraps
					// resizes the pages it holds, and so lays them out, whatever was done before.
					pad.FindForm().Width = 2400;
					Application.DoEvents();
					// As the window comes up, with no device picked yet: none of the three pages is on the strip.
					pad.UpdateWheelTabs(null);
					var tabs = pad.PadTabControl.TabPages;
					var spare = new[] { pad.MouseTabPage, pad.WheelTabPage, pad.WheelTelemetryTabPage };
					Assert.IsFalse(spare.Any(x => x == null), "The test needs the three pages a device adds.");
					foreach (var step in pad.MakeSparePagesReady())
						Application.DoEvents();
					Assert.IsFalse(spare.Any(x => tabs.Contains(x)), "Making the pages ready left one of them on the strip.");
					var layouts = new List<string>();
					foreach (var page in spare)
						foreach (var control in MainForm.ShownWith(page))
						{
							var name = page.Name + "/" + control.GetType().Name;
							control.Layout += (s, e) => layouts.Add(name);
						}
					pad.UpdateWheelTabs(devices[0]);
					Assert.IsTrue(tabs.Contains(pad.WheelTabPage) && tabs.Contains(pad.WheelTelemetryTabPage), "The wheel's pages are not on the strip.");
					pad.UpdateWheelTabs(devices[1]);
					Assert.IsTrue(tabs.Contains(pad.MouseTabPage), "The mouse's page is not on the strip.");
					Assert.AreEqual(1, pad.PadTabControl.RowCount, "The strip wrapped onto several rows.");
					Assert.AreEqual(0, layouts.Count, "Picking a device laid out " + layouts.Count + " controls on the pages it added, e.g. "
						+ string.Join(", ", layouts.GroupBy(x => x).OrderByDescending(x => x.Count()).Take(4).Select(x => x.Key + " x" + x.Count())));
				}
				finally
				{
					x360ce.App.Plugins.PluginManager.Current = manager;
					pad.UpdateWheelTelemetryPluginUi();
				}
			});
		}

		[TestMethod, TestCategory("ui"), TestCategory("mapping")]
		[Description("The details list says its names and its Yes and No in the language shown, also when the language is switched after a device was selected, and in English again when switched back")]
		public void The_details_follow_a_language_switch()
		{
			OnPage((pad, rows, devices) =>
			{
				var en = AppLanguages.All.First(x => x.Culture == "en");
				var de = AppLanguages.All.First(x => x.Culture == "de");
				try
				{
					// Registered as the main window registers its pages, so a switch translates the page's headings.
					JocysCom.ClassLibrary.Controls.UiTree.UiLanguage.Register(pad);
					AppLanguages.Use(de);
					Application.DoEvents();
					var german = Details(pad).Keys.ToArray();
					var headers = pad.DetailHeaderNames();
					CollectionAssert.AreEqual(headers, german, "The details still name their rows in the language shown before.");
					Assert.IsTrue(german.Any(x => !new[] { "Vendor Name", "Product Name", "Instance ID", "Setting ID", "Source", "Mapped %", "Online", "Connection", "XInput" }.Contains(x)),
						"No name of the details is in German, so this proves nothing.");
					AppLanguages.Use(en);
					Application.DoEvents();
					CollectionAssert.AreEqual(pad.DetailHeaderNames(), Details(pad).Keys.ToArray(), "The details did not come back to English.");
					Assert.IsTrue(Details(pad).ContainsKey("Vendor Name"), "The details did not come back to English.");
				}
				finally
				{
					AppLanguages.Use(en);
				}
			});
		}

		[TestMethod, TestCategory("ui"), TestCategory("mapping"), TestCategory("pad-images")]
		[Description("The details list's four corners are rounded as the boxes beside it are, by the theme the program draws its pages in: the page shows in each corner, and the first and last rows fill the rest of the edge")]
		public void The_details_list_has_rounded_corners()
		{
			OnPage((pad, rows, devices) =>
			{
				var grid = pad.DeviceDetailsDataGridView;
				Assert.IsTrue(grid.Width > 40 && grid.Height > 40 && grid.Rows.Count > 2, "The details list shows no rows, so this proves nothing.");
				using (var picture = new Bitmap(grid.Width, grid.Height))
				{
					grid.DrawToBitmap(picture, new Rectangle(Point.Empty, grid.Size));
					var behind = Behind(grid).ToArgb();
					var corners = new[] { new Point(0, 0), new Point(grid.Width - 1, 0), new Point(0, grid.Height - 1), new Point(grid.Width - 1, grid.Height - 1) };
					foreach (var corner in corners)
						Assert.AreEqual(behind, picture.GetPixel(corner.X, corner.Y).ToArgb(), "The corner " + corner + " shows the list and not the page: " + picture.GetPixel(corner.X, corner.Y) + " against " + Behind(grid) + ".");
					var face = picture.GetPixel(grid.Width / 2, 1).ToArgb();
					Assert.AreNotEqual(behind, face, "The top edge, between the corners, shows the page.");
					Assert.AreEqual(face, picture.GetPixel(grid.Width / 2, grid.Height - 2).ToArgb(), "The bottom edge is not the colour of the top.");
					Assert.AreEqual(face, picture.GetPixel(5, grid.Height / 2).ToArgb(), "The sides are not the list's colour.");
				}
			}, ThemeType.Light);
		}

		/// <summary>The colour a control stands on: that of the first control under it that is not see-through.</summary>
		internal static Color Behind(Control control)
		{
			for (var c = control.Parent; c != null; c = c.Parent)
				if (c.BackColor.A == 255)
					return c.BackColor;
			return SystemColors.Control;
		}

		/// <summary>
		/// How much of a corner's two edges the page shows, in pixels: along the picture's edge row and edge column from the corner,
		/// each pixel counted by how far it lies from the list's face towards the colour behind it. A line along an edge, darker
		/// than the face, counts for nothing.
		/// </summary>
		static double CornerShown(Bitmap picture, int cornerX, int cornerY, int dx, int dy, int size, Color behind, Color face)
		{
			var axis = new[] { behind.R - face.R, behind.G - face.G, behind.B - face.B };
			var span = (double)axis.Sum(x => x * x);
			Func<Color, double> coverage = c => Math.Max(0, Math.Min(1, ((c.R - face.R) * axis[0] + (c.G - face.G) * axis[1] + (c.B - face.B) * axis[2]) / span));
			var shown = 0.0;
			for (var i = 0; i < size; i++)
				shown += coverage(picture.GetPixel(cornerX + dx * i, cornerY)) + coverage(picture.GetPixel(cornerX, cornerY + dy * i));
			return shown;
		}

		[TestMethod, TestCategory("ui")]
		[Description("Every shape the program rounds itself takes its radius from the one corner radius, not from a size of its own")]
		public void Rounded_shapes_use_the_one_corner_radius()
		{
			var app = System.IO.Path.Combine(Ui.RepoRoot.FullName, "App.v4");
			var own = System.IO.Directory.GetFiles(app, "*.cs", System.IO.SearchOption.AllDirectories)
				.Where(x => !x.Contains(@"\bin\") && !x.Contains(@"\obj\"))
				.Where(x => System.IO.File.ReadAllText(x).Contains("FormsTheme.RoundedRectangle(") && !System.IO.File.ReadAllText(x).Contains("FormsTheme.CornerRadius"))
				.Select(x => x.Substring(app.Length + 1))
				.ToList();
			Assert.AreEqual(0, own.Count, "These round a shape by a radius of their own: " + string.Join(", ", own));
		}

		[TestMethod, TestCategory("ui"), TestCategory("mapping"), TestCategory("pad-images")]
		[Description("The details list's four corners are rounded, by the same radius, in both themes")]
		public void The_details_list_corners_have_one_radius()
		{
			var faults = new List<string>();
			foreach (var theme in new[] { ThemeType.Light, ThemeType.Dark })
			{
				OnPage((pad, rows, devices) =>
				{
					var grid = pad.DeviceDetailsDataGridView;
					using (var picture = new Bitmap(grid.Width, grid.Height))
					{
						grid.DrawToBitmap(picture, new Rectangle(Point.Empty, grid.Size));
						var behind = Behind(grid);
						var face = picture.GetPixel(grid.Width / 2, grid.Height / 2);
						var size = FormsTheme.Pixels(FormsTheme.CornerRadius * 3);
						var shown = new[]
						{
							CornerShown(picture, 0, 0, 1, 1, size, behind, face),
							CornerShown(picture, grid.Width - 1, 0, -1, 1, size, behind, face),
							CornerShown(picture, 0, grid.Height - 1, 1, -1, size, behind, face),
							CornerShown(picture, grid.Width - 1, grid.Height - 1, -1, -1, size, behind, face),
						};
						var text = theme + ": top left, top right, bottom left, bottom right show " + string.Join(", ", shown.Select(x => x.ToString("0.0"))) + " px of the page.";
						var dump = new System.Text.StringBuilder();
						foreach (var corner in new[] { new Point(0, 0), new Point(0, grid.Height - 8) })
						{
							for (var y = 0; y < 8; y++)
							{
								for (var x = 0; x < 12; x++)
									dump.Append(picture.GetPixel(corner.X + x, corner.Y + y).R.ToString("x2") + " ");
								dump.Append(Environment.NewLine);
							}
							dump.Append(Environment.NewLine);
						}
						TestContext.WriteLine(text + Environment.NewLine + dump);
						// Each corner shows some of the page, and as much as the others.
						if (shown.Min() < 1 || shown.Max() - shown.Min() > 1.5 * ControlsHelper.DpiScale)
							faults.Add(text);
					}
				}, theme);
			}
			Assert.AreEqual(0, faults.Count, string.Join(Environment.NewLine, faults));
		}

		[TestMethod, TestCategory("ui"), TestCategory("mapping")]
		[Description("The list shows the On box and the product name and no other column; a name too long for it is cut short and read in full from the mouse")]
		public void The_list_shows_the_on_box_and_the_name()
		{
			OnPage((pad, rows, devices) =>
			{
				var grid = pad.MappedDevicesDataGridView;
				var shown = grid.Columns.Cast<DataGridViewColumn>().Where(x => x.Visible).OrderBy(x => x.DisplayIndex).Select(x => x.Name).ToArray();
				CollectionAssert.AreEqual(new[] { "IsEnabledColumn", nameof(PadControl.ProductNameColumn), "ActivityColumn" }, shown);
				var name = grid.Columns[nameof(PadControl.ProductNameColumn)];
				Assert.AreNotEqual(DataGridViewTriState.True, name.DefaultCellStyle.WrapMode, "A long name wraps instead of ending in an ellipsis.");
				var row = grid.Rows.Cast<DataGridViewRow>().Single(x => ((UserSetting)x.DataBoundItem) == rows[0]);
				var cell = row.Cells[name.Index];
				Assert.AreEqual(LongName, cell.FormattedValue);
				Assert.AreEqual(LongName, cell.ToolTipText, "The mouse does not read the long name in full.");
			});
		}

		[TestMethod, TestCategory("ui"), TestCategory("mapping")]
		[Description("The list's last column, narrow, is green on the row of a device while one of its controls is pressed or moved and is not on any other row, and the On boxes and their title stand at the left of their cells")]
		public void The_last_column_is_green_for_a_device_in_use_and_the_boxes_stand_left()
		{
			OnPage((pad, rows, devices) =>
			{
				var grid = pad.MappedDevicesDataGridView;
				var last = grid.Columns.Cast<DataGridViewColumn>().Where(x => x.Visible).OrderBy(x => x.DisplayIndex).Last();
				Assert.AreEqual("ActivityColumn", last.Name);
				Assert.IsTrue(last.Width < 24 * 2, "The last column is not narrow: " + last.Width + " pixels.");
				var on = grid.Columns["IsEnabledColumn"];
				Assert.AreEqual(DataGridViewContentAlignment.MiddleLeft, on.DefaultCellStyle.Alignment, "The On boxes are not at the left of their cells.");
				Assert.AreEqual(DataGridViewContentAlignment.MiddleLeft, on.HeaderCell.Style.Alignment, "The On title is not at the left.");
				var update = typeof(PadControl).GetMethod("UpdateControlFromDInput", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
				var format = typeof(PadControl).GetMethod("MappedDevicesDataGridView_CellFormatting", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
				Func<int, Color> shown = rowIndex =>
				{
					var args = new DataGridViewCellFormattingEventArgs(last.Index, rowIndex, null, typeof(string), new DataGridViewCellStyle(grid.DefaultCellStyle));
					format.Invoke(pad, new object[] { grid, args });
					return args.CellStyle.BackColor;
				};
				var index = grid.Rows.Cast<DataGridViewRow>().Where(x => x.DataBoundItem == rows[0]).Select(x => x.Index).Single();
				var other = grid.Rows.Cast<DataGridViewRow>().Where(x => x.DataBoundItem == rows[1]).Select(x => x.Index).Single();
				var green = PadControlImager.LightColor(NavImageType.Active);
				devices[0].CapButtonCount = 4;
				devices[1].CapButtonCount = 4;
				devices[0].SourceState = new SourceState();
				devices[1].SourceState = new SourceState();
				update.Invoke(pad, null);
				Assert.AreNotEqual(green.ToArgb(), shown(index).ToArgb(), "A device at rest is green.");
				devices[0].SourceState = new SourceState();
				devices[0].SourceState.Buttons[1] = true;
				update.Invoke(pad, null);
				Assert.AreEqual(green.ToArgb(), shown(index).ToArgb(), "A device with a button pressed is not green.");
				Assert.AreNotEqual(green.ToArgb(), shown(other).ToArgb(), "The other device, at rest, is green.");
			});
		}

		[TestMethod, TestCategory("ui"), TestCategory("mapping")]
		[Description("The details panel names the selected device's vendor, product, instance and setting IDs, source, map %, online state, connection and XInput place, follows the selection and the device's changes, and is blank for no selection; a click on it marks nothing")]
		public void The_details_say_what_the_list_leaves_out()
		{
			OnPage((pad, rows, devices) =>
			{
				var names = Details(pad).Keys.ToArray();
				CollectionAssert.AreEqual(new[] { "Vendor Name", "Product Name", "Instance ID", "Setting ID", "Source", "Mapped %", "Online", "Connection", "XInput" }, names);
				var details = Details(pad);
				Assert.AreEqual("Thrustmaster", details["Vendor Name"]);
				Assert.AreEqual(LongName, details["Product Name"]);
				Assert.AreEqual(EngineHelper.GetID(rows[0].InstanceGuid), details["Instance ID"]);
				Assert.AreEqual(EngineHelper.GetID(rows[0].PadSettingChecksum), details["Setting ID"]);
				Assert.AreEqual(AppHelper.GetInputSourceName(devices[0]), details["Source"]);
				Assert.AreEqual(rows[0].Completion.ToString(), details["Mapped %"]);
				Assert.AreEqual("Yes", details["Online"]);
				Assert.AreEqual(AppHelper.GetXInputPlaces(devices[0]), details["XInput"]);
				// Another row selected.
				pad.UpdateFromCurrentGame(rows[1].InstanceGuid);
				Application.DoEvents();
				Assert.AreSame(rows[1], pad.GetSelectedSetting());
				details = Details(pad);
				Assert.AreEqual("Acme", details["Vendor Name"]);
				Assert.AreEqual("Pad", details["Product Name"]);
				Assert.AreEqual("No", details["Online"]);
				// A change of the device while it is selected, which the page's update shows.
				rows[1].IsOnline = true;
				pad.UpdateDeviceDetails();
				Assert.AreEqual("Yes", Details(pad)["Online"]);
				// A click on the details marks nothing.
				var grid = pad.DeviceDetailsDataGridView;
				grid.Rows[2].Selected = true;
				grid.Rows[3].Cells[1].Selected = true;
				Assert.AreEqual(0, grid.SelectedCells.Count, "A click on the details marked a cell.");
			});
		}

		[TestMethod, TestCategory("ui"), TestCategory("mapping")]
		[Description("A selected device shows its AHK name among the details while AutoHotkey scripts are allowed")]
		public void The_details_name_the_script_while_scripts_are_allowed()
		{
			OnPage((pad, rows, devices) =>
			{
				SettingsManager.Options.AllowAutoHotkeyScripts = true;
				var details = Details(pad);
				Assert.IsTrue(details.ContainsKey("AHK"), "The details leave out the AHK name.");
				SettingsManager.Options.AllowAutoHotkeyScripts = false;
				Assert.IsFalse(Details(pad).ContainsKey("AHK"));
			});
		}

		[TestMethod, TestCategory("ui"), TestCategory("mapping")]
		[Description("Ticking Enable turns the controller on for the game and unticking turns it off, as the interface tree sets the box, and the page's own showing of the game's switch changes nothing; Show XInput State is the option")]
		public void The_check_boxes_act_as_they_are_ticked()
		{
			OnPage((pad, rows, devices) =>
			{
				var game = SettingsManager.CurrentGame;
				var flag = AppHelper.GetMapFlag(MapTo.Controller1);
				Assert.IsTrue(pad.EnableButton.Checked);
				pad.EnableButton.Checked = false;
				Assert.AreEqual(0, game.EnableMask & (int)flag, "Unticking Enable left the controller on for the game.");
				pad.EnableButton.Checked = true;
				Assert.AreEqual((int)flag, game.EnableMask & (int)flag, "Ticking Enable left the controller off for the game.");
				var mask = game.EnableMask;
				pad.UpdateFromCurrentGame();
				Assert.AreEqual(mask, game.EnableMask, "Showing the game's switch changed the game.");
				var option = SettingsManager.Options.GetXInputStates;
				try
				{
					pad.ShowStateComboBox.SelectedIndex = option ? 1 : 0;
					Assert.AreEqual(!option, SettingsManager.Options.GetXInputStates, "Ticking Show XInput State changed no option.");
					SettingsManager.Options.GetXInputStates = option;
					Assert.AreEqual(option ? 0 : 1, pad.ShowStateComboBox.SelectedIndex, "The option does not show in the box.");
				}
				finally
				{
					SettingsManager.Options.GetXInputStates = option;
				}
				Assert.IsFalse(pad.AutoMapButton.Enabled, "Auto Map can be ticked, though nothing acts on it.");
			});
		}

		[TestMethod, TestCategory("ui"), TestCategory("mapping")]
		[Description("The column holds Add and Remove above the list, Auto Map, Show XInput State and Enable below it, then the details, as one window each, the details one grid; the column stands left of the pages, 280 px at 100 %, and the bottom buttons run under both")]
		public void The_column_holds_its_parts_in_order()
		{
			var faults = new List<string>();
			foreach (var zoom in new[] { 1f, 1.25f, 1.5f })
				ButtonIconTest.OnEverySurface(new Func<Control>[] { () => OptionsLayoutTest.MainWindowAtDefaultSize(new PadControl(MapTo.Controller1), "Controller 1") }, (form, when) =>
				{
					var window = (Form)form;
					window.MinimumSize = Size.Empty;
					var smallest = PadPageShortWindowTest.MinimumWindowSize();
					window.Size = new Size((int)Math.Round(smallest.Width / ControlsHelper.DpiScale * zoom), (int)Math.Round(smallest.Height / ControlsHelper.DpiScale * zoom));
					Application.DoEvents();
					var page = PadPageShortWindowTest.Descendants(window).OfType<PadControl>().Single();
					Func<Control, Rectangle> at = c => page.RectangleToClient(c.Parent.RectangleToScreen(c.Bounds));
					var column = at(page.DeviceListPanel);
					var tabs = at(page.PadTabControl);
					var buttons = at(page.ButtonsPanel);
					var add = at(page.AddMapButton);
					var remove = at(page.RemoveMapButton);
					var list = at(page.MappedDevicesDataGridView);
					var auto = at(page.AutoMapButton);
					var xinput = at(page.ShowStateComboBox);
					var enable = at(page.EnableButton);
					var details = at(page.DeviceDetailsDataGridView);
					var wanted = (int)Math.Round(280 * zoom);
					var line = string.Format("{0}: column {1}, tabs {2}, buttons {3}, add {4}, remove {5}, list {6}, auto {7}, xinput {8}, enable {9}, details {10}", when, column, tabs, buttons, add, remove, list, auto, xinput, enable, details);
					TestContext.WriteLine(line);
					if (Math.Abs(column.Width - wanted) > 0.1 * wanted)
						faults.Add(line + ": the column is " + column.Width + " px wide, not " + wanted + ".");
					if (column.Right > tabs.Left)
						faults.Add(line + ": the column is not left of the pages.");
					if (buttons.Left > column.Left || buttons.Right < tabs.Right || buttons.Top < Math.Max(column.Bottom, tabs.Bottom) - 1)
						faults.Add(line + ": the bottom buttons do not run under the column and the pages.");
					if (add.Bottom > list.Top || remove.Bottom > list.Top || add.Right > remove.Left)
						faults.Add(line + ": Add and Remove are not side by side above the list.");
					if (list.Bottom > auto.Top || auto.Bottom > xinput.Top || xinput.Bottom > enable.Top || enable.Bottom > details.Top)
						faults.Add(line + ": the list, the three boxes and the details are not in order.");
					if (details.Bottom > column.Bottom || list.Height < 3 * page.MappedDevicesDataGridView.RowTemplate.Height)
						faults.Add(line + ": the column cuts its details or leaves the list no room for three rows.");
					var windows = PadPageShortWindowTest.Descendants(page.DeviceListPanel).Count(x => x != page.DeviceListPanel && !(x.Parent is DataGridView));
					if (windows > 8)
						faults.Add(line + ": the column holds " + windows + " controls, more than the eight it was made with.");
					var rows = page.GeneralTableLayoutPanel.GetRowHeights();
					foreach (var spacer in new[] { 3, 8, 12 })
						if (Math.Abs(rows[spacer] - 24 * zoom) > 0.1 * 24 * zoom)
							faults.Add(line + ": the General page's gap " + spacer + " is " + rows[spacer] + " px, not " + 24 * zoom + ".");
				}, zoom: zoom);
			Assert.AreEqual(0, faults.Count, faults.Count + " fault(s):" + Environment.NewLine + string.Join(Environment.NewLine, faults));
		}

		[TestMethod, TestCategory("ui")]
		[Description("At the window's smallest size, at the screen's scale, in both themes, the controller picture's body is as wide as the picture's width, within 2 %, so the rows beside it are tall enough for it, and covers no name or box beside it")]
		public void The_controller_picture_fills_its_width_at_the_smallest_size()
		{
			var faults = new List<string>();
			ButtonIconTest.OnEverySurface(new Func<Control>[] { () => OptionsLayoutTest.MainWindowAtDefaultSize(new PadControl(MapTo.Controller1), "Controller 1") }, (form, when) =>
			{
				var window = (Form)form;
				window.MinimumSize = Size.Empty;
				window.Size = PadPageShortWindowTest.MinimumWindowSize();
				Application.DoEvents();
				var page = PadPageShortWindowTest.Descendants(window).OfType<PadControl>().Single();
				var picture = PadPageShortWindowTest.Descendants(page).OfType<XboxImageUserControl>().Single();
				var body = picture.BodyBounds;
				var wanted = XboxImageUserControl.DisplayWidth * ControlsHelper.DpiScale;
				var line = string.Format("{0}: the picture is {1}, its body {2}, wanted {3:0} wide", when, picture.Size, body, wanted);
				TestContext.WriteLine(line);
				if (body.Width < wanted * 0.98)
					faults.Add(line + ": the body is less than 98 % of it, so the picture is limited by its height.");
				var inside = picture.RectangleToScreen(body);
				foreach (var control in PadPageShortWindowTest.Descendants(page.GeneralTableLayoutPanel).Where(x => x != picture && x.Visible && x.Parent == page.GeneralTableLayoutPanel))
				{
					var box = control.Parent.RectangleToScreen(control.Bounds);
					if (box.IntersectsWith(inside))
						faults.Add(line + ": " + control.Name + " is over the picture's body.");
				}
			});
			Assert.AreEqual(0, faults.Count, faults.Count + " fault(s):" + Environment.NewLine + string.Join(Environment.NewLine, faults));
		}

		[TestMethod, TestCategory("ui")]
		[Description("Every entry of the list that picks what the General page shows, in every language, fits the list's width without being cut")]
		public void The_state_list_entries_fit_in_every_language()
		{
			var faults = new List<string>();
			Ui.OnUiThread(() =>
			{
				using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), ShowInTaskbar = false, Width = 1100, Height = 800 })
				using (var pad = new PadControl(MapTo.Controller1) { Dock = DockStyle.Fill })
				{
					form.Controls.Add(pad);
					form.Show();
					pad.InitPadControl();
					pad.UpdateGetXInputStatesWithNoEvents();
					Application.DoEvents();
					var box = pad.ShowStateComboBox;
					var room = box.Width - SystemInformation.VerticalScrollBarWidth - 8;
					Assert.AreEqual(2, box.Items.Count, "The list does not hold the two entries.");
					var folder = System.IO.Path.Combine(Ui.RepoRoot.FullName, "App.v4", "Languages");
					foreach (var file in System.IO.Directory.GetFiles(folder, "*.json").Where(f => !f.EndsWith(".todo.json")))
					{
						var text = System.IO.File.ReadAllText(file, System.Text.Encoding.UTF8);
						foreach (var key in new[] { "ShowStateCombined", "ShowStateXInput" })
						{
							var m = System.Text.RegularExpressions.Regex.Match(text, "\"Key\": \"PadControl\\." + key + "\", \"Source\": \"[^\"]*\", \"Text\": \"([^\"]*)\"");
							if (!m.Success)
								continue;
							var width = TextRenderer.MeasureText(m.Groups[1].Value, box.Font).Width;
							if (width > room)
								faults.Add(System.IO.Path.GetFileName(file) + " " + key + ": " + width + " px in " + room + " px.");
						}
					}
				}
			});
			Assert.AreEqual(0, faults.Count, string.Join(Environment.NewLine, faults));
		}
	}
}

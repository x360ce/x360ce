// @under-test: App.v4/Controls/XInputDevicesUserControl.cs, App.v4/Controls/XInputDevicesUserControl.Designer.cs, App.v4/MainControl.Designer.cs
// @area: devices   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using x360ce.App;
using x360ce.App.Controls;
using x360ce.App.DInput;
using x360ce.App.VirtualPads;
using JocysCom.ClassLibrary.Controls;
using JocysCom.ClassLibrary.Controls.Themes;
using JocysCom.ClassLibrary.Controls.UiTree;

namespace x360ce.Tests
{
	/// <summary>
	/// Putting controllers in order is asked, followed and reported under the list, not in a window of its own.
	/// </summary>
	/// <remarks>
	/// A message box stopped anything driving the program: the button that opened it did not answer
	/// until somebody closed it, and it could open behind the program. The notice is part of the page,
	/// so a press returns at once and the notice's own buttons are reached by path like any others.
	/// Cancel is the only answer given here: OK switches real controllers.
	/// </remarks>
	[TestClass]
	public class XInputOrderNoticeTest
	{
		static XInputReorderPlan.Entry Entry(string id, int place, bool isVirtual, int pad)
		{
			return new XInputReorderPlan.Entry
			{
				HardwareId = id, Name = id, IsVirtual = isVirtual, IsOurs = isVirtual, Driver = isVirtual ? VirtualDrivers.ViGEmBus : null,
				Place = place, Pad = pad
			};
		}

		/// <summary>The list the control shows, filled here rather than from the machine.</summary>
		/// <remarks>
		/// The control starts reading the machine as it is made, and that answer arrives as a message
		/// this thread never pumps, so what the test puts in the list is what stays there.
		/// </remarks>
		static List<XInputReorderPlan.Entry> ListOf(XInputDevicesUserControl control)
		{
			return (List<XInputReorderPlan.Entry>)typeof(XInputDevicesUserControl)
				.GetField(nameof(XInputDevicesUserControl._entries), BindingFlags.NonPublic | BindingFlags.Instance).GetValue(control);
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Auto-Order asks under the list, reachable by path, and Cancel puts the page back")]
		public void Auto_order_asks_under_the_list_and_cancel_puts_the_page_back()
		{
			Ui.OnUiThread(() =>
			{
				using (var form = new Form { ShowInTaskbar = false })
				{
					var control = new XInputDevicesUserControl { Dock = DockStyle.Top, Height = 180 };
					form.Controls.Add(control);
					form.Show();
					// As reported: the real controller took place one, Controller 1's virtual one place three.
					var list = ListOf(control);
					list.Add(Entry("xbox", 0, false, 0));
					list.Add(Entry("c2", 1, true, 2));
					list.Add(Entry("c1", 2, true, 1));
					var grid = (DataGridView)UiTreeWalker.Find(control, "RootLayoutPanel/" + nameof(XInputDevicesUserControl.DevicesDataGridView));
					var gridHeight = grid.Height;

					Assert.IsNull(UiTreeWalker.Invoke(UiTreeWalker.Find(control, "RootLayoutPanel/HeaderLayoutPanel/DevicesToolStrip/AutoOrderButton")),
						"Auto-Order could not be pressed by path.");

					Assert.AreEqual("Put controllers in this order?",
						UiTreeWalker.GetValue(UiTreeWalker.Find(control, "RootLayoutPanel/PlanPanel/PlanSubjectLabel")));
					StringAssert.Contains(UiTreeWalker.GetValue(UiTreeWalker.Find(control, "RootLayoutPanel/PlanPanel/PlanBodyLabel")),
						"Switch off xbox", "The notice does not say what will happen.");
					Assert.AreEqual(gridHeight, grid.Height, string.Format(
						"The notice took its room from the list instead of adding its own: page {0}, notice {1}.",
						control.Bounds, ((Control)UiTreeWalker.Find(control, "RootLayoutPanel/" + nameof(XInputDevicesUserControl.PlanPanel))).Bounds));
					Assert.IsTrue(control.Height > 180, "The page did not grow to hold the notice.");
					// Docked in the wrong order, the list took the whole page and the notice was drawn over
					// the bar and the list, with the room it had been given left empty below.
					var notice = (Control)UiTreeWalker.Find(control, "RootLayoutPanel/" + nameof(XInputDevicesUserControl.PlanPanel));
					var bar = (Control)UiTreeWalker.Find(control, "RootLayoutPanel/" + nameof(XInputDevicesUserControl.HeaderLayoutPanel) + "/" + nameof(XInputDevicesUserControl.DevicesToolStrip));
					Assert.IsTrue(bar.Bottom <= grid.Top && grid.Bottom <= notice.Top && notice.Bottom <= control.ClientSize.Height,
						string.Format("The bar, the list and the notice are not one below the other: bar {0}, list {1}, notice {2}.",
							bar.Bounds, grid.Bounds, notice.Bounds));
					Assert.IsFalse(UiTreeWalker.Find(control, "RootLayoutPanel/HeaderLayoutPanel/DevicesToolStrip/ApplyButton") is ToolStripItem apply && apply.Enabled,
						"Apply can be pressed while an order is waiting for an answer.");

					Assert.IsNull(UiTreeWalker.Invoke(UiTreeWalker.Find(control, "RootLayoutPanel/PlanPanel/PlanCancelButton")),
						"Cancel could not be pressed by path.");
					Assert.AreEqual(180, control.Height, "Closing the notice did not give the room back.");
					Assert.IsTrue(((ToolStripItem)UiTreeWalker.Find(control, "RootLayoutPanel/HeaderLayoutPanel/DevicesToolStrip/ApplyButton")).Enabled,
						"Apply stayed held after the notice closed.");
				}
			});
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A virtual row names the devices mapped to its controller, and follows the mapping when it changes")]
		public void A_virtual_row_names_what_is_mapped_to_its_controller()
		{
			Ui.OnUiThread(() =>
			{
				var game = SettingsManager.CurrentGame;
				var active = SettingsManager.ActiveGame;
				var pad = new Engine.Data.UserDevice { InstanceGuid = System.Guid.NewGuid(), ProductName = "Logitech Cordless RumblePad 2", IsOnline = true };
				var mapping = new Engine.Data.UserSetting { FileName = "x360ce.test.exe", MapTo = (int)Engine.MapTo.Controller1, InstanceGuid = pad.InstanceGuid };
				SettingsManager.CurrentGame = new Engine.Data.UserGame { FileName = "x360ce.test.exe" };
				// The list names what is mapped in the game emulated.
				SettingsManager.UpdateActiveGame(SettingsManager.CurrentGame);
				SettingsManager.UserDevices.Items.Add(pad);
				SettingsManager.UserSettings.Items.Add(mapping);
				try
				{
					using (var form = new Form { ShowInTaskbar = false })
					{
						var control = new XInputDevicesUserControl { Dock = DockStyle.Top, Height = 180 };
						form.Controls.Add(control);
						form.Show();
						// As reported: the real controller holds Controller 1's place, and Controller 1 waits.
						var list = ListOf(control);
						list.Add(Entry("xbox", 0, false, 0));
						var waiting = Entry("Controller 1", -1, true, 1);
						waiting.Waiting = true;
						list.Add(waiting);
						Assert.IsNull(UiTreeWalker.Invoke(UiTreeWalker.Find(control, "RootLayoutPanel/HeaderLayoutPanel/DevicesToolStrip/AutoOrderButton")));
						var grid = (DataGridView)UiTreeWalker.Find(control, "RootLayoutPanel/" + nameof(XInputDevicesUserControl.DevicesDataGridView));
						var device = grid.Columns[nameof(XInputDevicesUserControl.NameColumn)].Index;
						var mapped = grid.Columns[nameof(XInputDevicesUserControl.MappedColumn)].Index;
						Assert.AreEqual(grid.Columns.Count - 1, mapped, "The mapped devices are not the last column.");
						Assert.AreEqual("Logitech Cordless RumblePad 2", grid.Rows[0].Cells[mapped].Value,
							"The waiting row does not say what is mapped to Controller 1.");
						Assert.AreEqual("Controller 1", grid.Rows[0].Cells[device].Value,
							"The device column no longer names the XInput device.");
						Assert.AreEqual("xbox", grid.Rows[1].Cells[device].Value, "A real row no longer names the device itself.");
						Assert.AreEqual("", grid.Rows[1].Cells[mapped].Value, "A real row names devices mapped to a controller it is not.");
						SettingsManager.UserSettings.Items.Remove(mapping);
						Assert.AreEqual("Nothing mapped", grid.Rows[0].Cells[mapped].Value,
							"The list still names a device after it was unmapped.");
					}
				}
				finally
				{
					SettingsManager.UserSettings.Items.Remove(mapping);
					SettingsManager.UserDevices.Items.Remove(pad);
					SettingsManager.CurrentGame = game;
					SettingsManager.UpdateActiveGame(active);
				}
			});
		}

		[TestMethod, TestCategory("devices")]
		[Description("An order that cannot be made is said under the list and closed with OK")]
		public void A_refusal_is_said_under_the_list_and_closed_with_OK()
		{
			Ui.OnUiThread(() =>
			{
				using (var form = new Form { ShowInTaskbar = false })
				{
					var control = new XInputDevicesUserControl { Dock = DockStyle.Top, Height = 180 };
					form.Controls.Add(control);
					form.Show();
					var list = ListOf(control);
					list.Add(Entry("a", 0, true, 1));
					list.Add(Entry("a", 1, true, 2));

					Assert.IsNull(UiTreeWalker.Invoke(UiTreeWalker.Find(control, "RootLayoutPanel/HeaderLayoutPanel/DevicesToolStrip/ApplyButton")));

					Assert.AreEqual("Cannot put them in that order",
						UiTreeWalker.GetValue(UiTreeWalker.Find(control, "RootLayoutPanel/PlanPanel/PlanSubjectLabel")));
					Assert.IsFalse(((Button)UiTreeWalker.Find(control, "RootLayoutPanel/PlanPanel/PlanCancelButton")).Visible,
						"Cancel is offered where there is nothing to cancel.");
					Assert.IsNull(UiTreeWalker.Invoke(UiTreeWalker.Find(control, "RootLayoutPanel/PlanPanel/PlanOkButton")));
					Assert.AreEqual(180, control.Height, "OK did not close the notice.");
				}
			});
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A page closed before the machine answers lets the answer go instead of filling a list that is gone")]
		public void A_page_closed_before_the_machine_answers_lets_the_answer_go()
		{
			Ui.OnUiThread(() =>
			{
				var context = new KeptPosts();
				SynchronizationContext.SetSynchronizationContext(context);
				using (var form = new Form { ShowInTaskbar = false })
				{
					form.Controls.Add(new XInputDevicesUserControl { Dock = DockStyle.Top, Height = 180 });
					form.Show();
				}
				// Closed before this thread took a single message, so the answer arrives after the page is gone,
				// as it does when the program closes while a controller arrives or leaves.
				var answers = Ui.WaitFor(() =>
				{
					Application.DoEvents();
					var posted = context.Tasks;
					return posted.Length > 0 && posted.All(x => x.IsCompleted) ? posted : null;
				}, TimeSpan.FromSeconds(30), "the machine's answer");
				var failed = answers.FirstOrDefault(x => x.IsFaulted);
				Assert.IsNull(failed, "The answer was put into the page after it closed: " + failed?.Exception.GetBaseException());
			});
		}

		/// <summary>Posts work to the interface thread as usual, and keeps each task posted so the test sees how it ended.</summary>
		/// <remarks>A task continued on the interface thread arrives as itself, and a failure inside it stays in the task: nothing else reports it.</remarks>
		class KeptPosts : SynchronizationContext
		{
			readonly SynchronizationContext _thread = new WindowsFormsSynchronizationContext();
			readonly List<Task> _tasks = new List<Task>();

			public Task[] Tasks
			{
				get { lock (_tasks) return _tasks.ToArray(); }
			}

			public override void Post(SendOrPostCallback d, object state)
			{
				if (state is Task task)
					lock (_tasks)
						_tasks.Add(task);
				_thread.Post(d, state);
			}

			public override void Send(SendOrPostCallback d, object state) => _thread.Send(d, state);

			public override SynchronizationContext CreateCopy() => this;
		}
		[TestMethod, TestCategory("devices"), TestCategory("ui")]
		[Description("On the main window's Devices page the notice under the XInput list stands as every page's content: each item one gap (8) from the page's left and under the item above it: the subject under the list, the body under the subject, the buttons under the body and the next section's caption under the buttons; Cancel the page's gap from its right, at the screen's scale, in the program's font")]
		public void Notice_stands_a_row_under_the_list_12_in_and_16_above_the_next_section()
		{
			Ui.OnUiThread(() =>
			{
				try
				{
					AppFonts.Apply(new Options());
					FormsTheme.SetTheme(ThemeType.Light);
					var main = SpacingGridTest.MainWindowPages();
					main.Dock = DockStyle.Fill;
					using (var form = OptionsLayoutTest.ThemedWindow(main))
					{
						main.MainTabControl.SelectedTab = main.DevicesTabPage;
						Application.DoEvents();
						var control = main.XInputDevicesPanel;
						// The page has read this machine by now, with or without a controller on it, and greyed its
						// buttons to match: shown again with these entries, the list and its buttons are as reported.
						var list = ListOf(control);
						list.Clear();
						list.Add(Entry("xbox", 0, false, 0));
						list.Add(Entry("c2", 1, true, 2));
						list.Add(Entry("c1", 2, true, 1));
						control.Bind();
						Assert.IsNull(UiTreeWalker.Invoke(UiTreeWalker.Find(control, "RootLayoutPanel/HeaderLayoutPanel/DevicesToolStrip/AutoOrderButton")), "Auto-Order could not be pressed by path.");
						Application.DoEvents();
						Assert.IsTrue(control.PlanPanel.Visible, "The notice is not shown.");
						var page = main.DevicesTabPage;
						Func<Control, Rectangle> on = x => page.RectangleToClient(x.Parent.RectangleToScreen(x.Bounds));
						var s = ControlsHelper.DpiScale;
						var row = (int)Math.Round(8 * s);
						var grid = on(control.DevicesDataGridView);
						var subject = on(control.PlanSubjectLabel);
						var body = on(control.PlanBodyLabel);
						var ok = on(control.PlanOkButton);
						var cancel = on(control.PlanCancelButton);
						var caption = on(main.DirectInputDevicesHeaderLabel);
						var faults = new List<string>();
						Action<string, int, int> check = (what, actual, expected) =>
						{
							if (actual != expected)
								faults.Add(string.Format("{0} is {1}, not {2}.", what, actual, expected));
						};
						check("The subject's left from the page's left", subject.Left, row);
						check("The body's left from the page's left", body.Left, row);
						check("The subject under the list", subject.Top - grid.Bottom, row);
						check("The body under the subject", body.Top - subject.Bottom, row);
						check("The buttons under the body", ok.Top - body.Bottom, row);
						check("Cancel's right from the page's right", page.ClientSize.Width - cancel.Right, row);
						check("The next section's caption text under the buttons", caption.Top + main.DirectInputDevicesHeaderLabel.Padding.Top - Math.Max(ok.Bottom, cancel.Bottom), row);
						Assert.AreEqual(0, faults.Count, string.Join(Environment.NewLine, faults));
					}
				}
				finally
				{
					FormsTheme.SetFonts(null, null);
				}
			});
		}
	}
}

// @under-test: Engine/JocysCom/Mcp/McpUiTools.cs, Engine/JocysCom/Mcp/McpUiTools.Forms.cs, Engine/JocysCom/Mcp/McpServer.cs, Engine/JocysCom/Controls/UiTree/UiCallout.cs
// @area: mcp   @layer: unit
using JocysCom.ClassLibrary.Runtime;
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
using x360ce.App.Mcp;
using x360ce.App.UiTree;
using JocysCom.ClassLibrary.Mcp;
using JocysCom.ClassLibrary.Controls.UiTree;

namespace x360ce.Tests
{
	/// <summary>The three tools that make the whole interface reachable, and the lines a caller may not cross.</summary>
	[TestClass]
	public class McpUiToolsTest
	{
		static void WithWindow(AiAccess level, Action<Form> test)
		{
			Ui.OnUiThread(() =>
			{
				McpTools.Register();
				McpCatalog.Level = () => level;
				McpCatalog.OnUiThread = a => a();
				using (var form = new Form { Name = "Main" })
				{
					McpUiTools.Root = form;
					try { test(form); }
					finally { McpUiTools.Root = null; }
				}
			});
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("Read, set and press work by path against a window, and a branch read carries full paths")]
		public void Read_set_and_press_by_path()
		{
			WithWindow(AiAccess.Configure, form =>
			{
				var group = new GroupBox { Name = "Box" };
				var slider = new TrackBar { Name = "Slider", Maximum = 100, Value = 10 };
				var pressed = 0;
				var button = new Button { Name = "Go" };
				button.Click += (s, e) => pressed++;
				group.Controls.AddRange(new Control[] { slider, button });
				form.Controls.Add(group);
				form.Show();
				var tree = Serializer.DeserializeFromJson<UiNode>(McpUiTools.UiRead());
				Assert.IsNull(tree.Path, "The window is not a segment of any path.");
				Assert.IsTrue(tree.Items[0].Items.Any(x => x.Path == "Box/Slider" && x.Value == "10"));
				var branch = Serializer.DeserializeFromJson<UiNode>(McpUiTools.UiRead("Box"));
				Assert.AreEqual("Box", branch.Path);
				Assert.IsTrue(branch.Items.Any(x => x.Path == "Box/Slider"), "A branch read must carry paths from the window.");
				Assert.IsFalse(McpUiTools.UiRead().Contains("\\/"), "Paths must come out with plain slashes, or they cannot be pasted back.");
				Assert.IsNull(McpUiTools.UiSet("Box/Slider", "55"));
				Assert.AreEqual(55, slider.Value);
				Assert.IsNull(McpUiTools.UiInvoke("Box/Go"));
				Assert.AreEqual(1, pressed);
				StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => McpUiTools.UiSet("Nowhere", "1")).Message, "No element");
				StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => McpUiTools.UiSet("Box/Slider", "500")).Message, "0 to 100");
			});
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("A menu a button shows on its own is a window while it is open: the press names it and its entries, it is listed and read, and an entry is pressed by path; a menu without a name goes by Menu")]
		public void A_menu_a_button_shows_is_read_and_pressed_by_path()
		{
			WithWindow(AiAccess.Configure, form =>
			{
				var bar = new ToolStrip { Name = "Bar" };
				var add = new ToolStripButton { Name = "Add", Text = "Add" };
				var chosen = new List<string>();
				string menuName = "KindsMenu";
				add.Click += (s, e) =>
				{
					var menu = new ContextMenuStrip { Name = menuName };
					foreach (var kind in new[] { "First", "Second" })
					{
						var item = new ToolStripMenuItem(kind + " Kind") { Name = kind + "MenuItem" };
						item.Click += (o, a) => chosen.Add(((ToolStripItem)o).Name);
						menu.Items.Add(item);
					}
					menu.Show(bar, new System.Drawing.Point(0, bar.Height));
				};
				bar.Items.Add(add);
				form.Controls.Add(bar);
				form.Show();
				var said = McpUiTools.UiInvoke("Bar/Add");
				StringAssert.Contains(said, "KindsMenu/SecondMenuItem (Second Kind)", "The press does not say which menu opened, or how to press its entries.");
				var windows = ((object[])McpUiTools.UiWindows()).Cast<Dictionary<string, object>>().Select(x => (string)x["Path"]).ToArray();
				CollectionAssert.Contains(windows, "KindsMenu", "The open menu is not listed among the windows.");
				var read = Serializer.DeserializeFromJson<UiNode>(McpUiTools.UiRead("KindsMenu"));
				Assert.IsTrue(read.Items.Any(x => x.Path == "KindsMenu/FirstMenuItem"), "The menu's entries cannot be read by path.");
				Assert.IsNull(McpUiTools.UiInvoke("KindsMenu/SecondMenuItem"));
				CollectionAssert.AreEqual(new[] { "SecondMenuItem" }, chosen, "Pressing the entry did not choose it.");
				// A menu given no name of its own.
				menuName = "";
				StringAssert.Contains(McpUiTools.UiInvoke("Bar/Add"), "Menu/FirstMenuItem (First Kind)");
				Assert.IsNull(McpUiTools.UiInvoke("Menu/FirstMenuItem"));
				CollectionAssert.AreEqual(new[] { "SecondMenuItem", "FirstMenuItem" }, chosen);
			});
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("A press that opens a window answers while the window waits, naming the buttons that answer it, and the window is then answered by path or closed as if cancelled")]
		public void A_press_that_opens_a_window_answers_with_the_window()
		{
			McpTools.Register();
			McpCatalog.Level = () => AiAccess.Configure;
			Form form = null;
			Exception failure = null;
			var shown = new ManualResetEventSlim();
			var answered = new ManualResetEventSlim();
			var answer = DialogResult.None;
			// As in the program: the interface thread runs a message loop, and the door's caller is another thread.
			var ui = new Thread(() =>
			{
				try
				{
					SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
					Ui.ReleaseInvokeContext();
					JocysCom.ClassLibrary.Controls.ControlsHelper.InitInvokeContext();
					form = new Form { Name = "Main" };
					var ask = new Button { Name = "Ask", Text = "Ask" };
					ask.Click += (s, e) =>
					{
						using (var question = new Form { Name = "Question", Text = "Fill all settings?" })
						{
							question.Controls.Add(new Button { Name = "Yes", Text = "Yes", DialogResult = DialogResult.Yes });
							// As a message box keeps a third button for questions that need one.
							question.Controls.Add(new Button { Name = "Later", Text = "Later", Visible = false });
							answer = question.ShowDialog(form);
						}
						answered.Set();
					};
					form.Controls.Add(ask);
					form.Shown += (s, e) => shown.Set();
					Application.Run(form);
				}
				catch (Exception ex)
				{
					failure = ex;
					shown.Set();
				}
			});
			ui.SetApartmentState(ApartmentState.STA);
			ui.Start();
			var onUiThread = McpCatalog.OnUiThread;
			try
			{
				Assert.IsTrue(shown.Wait(TimeSpan.FromSeconds(30)) && failure == null, "The window did not open. " + failure);
				McpUiTools.Root = form;
				McpCatalog.OnUiThread = McpCatalog.Marshal;
				var press = McpCatalog.Tools.First(t => t.Name == "ui_invoke");
				var call = Task.Run(() => press.Call(new object[] { "Ask" }));
				Assert.IsTrue(call.Wait(TimeSpan.FromSeconds(10)), "The press held its caller while the window it opened waited for an answer.");
				StringAssert.Contains((string)call.Result, "Question/Yes (Yes)", "The answer does not name the button that answers the window.");
				Assert.IsFalse(((string)call.Result).Contains("Later"), "The answer offers a button the window does not show.");
				Assert.IsFalse(answered.IsSet, "The window was answered before anyone pressed its button.");
				var reply = Task.Run(() => press.Call(new object[] { "Question/Yes" }));
				Assert.IsTrue(reply.Wait(TimeSpan.FromSeconds(10)), "Pressing the window's button did not answer.");
				Assert.IsNull(reply.Result, "Answering the window is an ordinary press.");
				Assert.IsTrue(answered.Wait(TimeSpan.FromSeconds(10)), "The press that opened the window did not carry on once it was answered.");
				Assert.AreEqual(DialogResult.Yes, answer);
				// A script goes on past a click that opens a window, so its next line can answer it, and one
				// that ends with the window waiting says so.
				var script = McpCatalog.Tools.First(t => t.Name == "ui_script");
				answered.Reset();
				var both = Task.Run(() => script.Call(new object[] { "click Ask\nclick Question/Yes" }));
				Assert.IsTrue(both.Wait(TimeSpan.FromSeconds(10)), "A script held its caller on the window its click opened.");
				Assert.AreEqual("2 step(s) done.", both.Result);
				Assert.IsTrue(answered.Wait(TimeSpan.FromSeconds(10)), "The script's second line did not answer the window.");
				answered.Reset();
				var one = Task.Run(() => script.Call(new object[] { "click Ask" }));
				Assert.IsTrue(one.Wait(TimeSpan.FromSeconds(10)), "A script held its caller on the window its click opened.");
				StringAssert.Contains((string)one.Result, "Question/Yes (Yes)", "A script that ends with a window waiting does not name it.");
				Assert.IsNull(Task.Run(() => press.Call(new object[] { "Question/Yes" })).Result);
				Assert.IsTrue(answered.Wait(TimeSpan.FromSeconds(10)));
				// Closed as the close button on its title bar closes it: the window goes as if cancelled, and the press carries on.
				var close = McpCatalog.Tools.First(t => t.Name == "ui_close");
				answered.Reset();
				StringAssert.Contains((string)Task.Run(() => press.Call(new object[] { "Ask" })).Result, "Question/Yes");
				var closed = Task.Run(() => close.Call(new object[] { "Question" }));
				Assert.IsTrue(closed.Wait(TimeSpan.FromSeconds(10)), "Closing the window did not answer.");
				Assert.IsNull(closed.Result, "Closing a window is an ordinary call.");
				Assert.IsTrue(answered.Wait(TimeSpan.FromSeconds(10)), "The press that opened the window did not carry on once it was closed.");
				Assert.AreEqual(DialogResult.Cancel, answer, "A window closed this way was not taken as cancelled.");
				StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => McpUiTools.UiClose("Question")).Message, "No window");
			}
			finally
			{
				McpCatalog.OnUiThread = onUiThread;
				McpUiTools.Root = null;
				// Ends every message loop on that thread, a dialog's too, and closes its windows.
				if (form != null && form.IsHandleCreated)
					form.BeginInvoke((Action)Application.ExitThread);
				ui.Join(TimeSpan.FromSeconds(30));
			}
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("A window given its answer is closing, so nothing is said to wait on it while it goes")]
		public void A_window_given_its_answer_does_not_wait()
		{
			string before = null, during = null;
			WithWindow(AiAccess.Configure, form =>
			{
				form.Show();
				using (var question = new Form { Name = "Question", Text = "Fill all settings?" })
				{
					var yes = new Button { Name = "Yes", Text = "Yes", DialogResult = DialogResult.Yes };
					question.Controls.Add(yes);
					// A button gives the window its answer before its Click handlers run, and the window closes only
					// after they return: the moment a call that follows a press can arrive.
					yes.Click += (s, e) => during = McpUiTools.WindowWaiting();
					question.Shown += (s, e) =>
					{
						before = McpUiTools.WindowWaiting();
						yes.PerformClick();
					};
					Assert.AreEqual(DialogResult.Yes, question.ShowDialog(form));
				}
			});
			StringAssert.Contains(before, "Question/Yes", "The window waiting for its answer was not named.");
			Assert.IsNull(during, "A window already answered was said to wait: " + during);
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("What the person is looking at is reported by path: the pages shown, the element with focus and its row")]
		public void The_current_page_and_focus_are_reported_by_path()
		{
			WithWindow(AiAccess.Read, form =>
			{
				var tabs = new TabControl { Name = "Tabs" };
				var first = new TabPage { Name = "First", Text = "First" };
				var second = new TabPage { Name = "Second", Text = "Second" };
				var grid = new DataGridView { Name = "Grid", AllowUserToAddRows = false };
				grid.Columns.Add("A", "A");
				grid.Rows.Add("one");
				grid.Rows.Add("two");
				second.Controls.Add(grid);
				tabs.TabPages.AddRange(new[] { first, second });
				form.Controls.Add(tabs);
				form.Show();
				tabs.SelectedTab = second;
				form.ActiveControl = grid;
				grid.CurrentCell = grid.Rows[1].Cells[0];
				var current = (System.Collections.Generic.Dictionary<string, object>)McpUiTools.UiCurrent();
				Assert.AreEqual("", current["Window"], "The main window is named, though no path starts with it.");
				var windows = (object[])current["Windows"];
				var mainWindow = (System.Collections.Generic.Dictionary<string, object>)windows[0];
				Assert.AreEqual("", mainWindow["Path"], "The open windows do not start with the main one.");
				Assert.AreEqual(true, mainWindow["Active"], "The window in front is not said to be.");
				CollectionAssert.AreEqual(new[] { "Tabs/Second" }, (string[])current["Tabs"], "The page shown is not reported.");
				var focus = (System.Collections.Generic.Dictionary<string, object>)current["Focus"];
				Assert.AreEqual("Tabs/Second/Grid", focus["Path"], "The element with focus is not reported by its path.");
				Assert.AreEqual("Grid", focus["Role"]);
				var row = (System.Collections.Generic.Dictionary<string, object>)current["Row"];
				Assert.AreEqual("Tabs/Second/Grid/rows/1", row["Path"], "The selected row is not reported by its path.");
				Assert.IsNotNull(UiTreeWalker.Find(form, (string)row["Path"]), "The reported path does not lead back to the row.");
			});
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("Pointing at an element brings its page to the front and frames it, with the words beside it")]
		public void Showing_points_at_the_element()
		{
			WithWindow(AiAccess.Read, form =>
			{
				var tabs = new TabControl { Name = "Tabs" };
				var one = new TabPage { Name = "One" };
				var two = new TabPage { Name = "Two" };
				var go = new Button { Name = "Go", Text = "Go" };
				two.Controls.Add(go);
				tabs.Controls.Add(one);
				tabs.Controls.Add(two);
				form.Controls.Add(tabs);
				form.Show();
				try
				{
					Assert.IsNull(McpUiTools.UiShow("Tabs/Two/Go", "Press this to start", 1));
					Assert.AreSame(two, tabs.SelectedTab, "The page holding the element must come to the front.");
					Assert.AreSame(go, UiCallout.Target, "The frame is not around the element.");
					// A page itself, while another is in front: it comes to the front and is framed by its tab.
					Assert.IsNull(McpUiTools.UiShow("Tabs/One", "This page", 1));
					Assert.AreSame(one, tabs.SelectedTab, "A page that was not in front is not brought to the front.");
					Assert.AreSame(one, UiCallout.Target, "The frame is not around the page.");
					Assert.AreEqual(tabs.RectangleToScreen(tabs.GetTabRect(0)), UiCallout.Around, "A page is not framed by its tab.");
					StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => McpUiTools.UiShow("Nowhere", null, 1)).Message, "No element");
					go.Visible = false;
					StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => McpUiTools.UiShow("Tabs/Two/Go", null, 1)).Message, "hidden");
				}
				finally
				{
					UiCallout.Hide();
				}
			});
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("A walk opens and frames each tab on the way by its header, outermost first, then points at the element")]
		public void Walking_opens_each_tab_on_the_way()
		{
			WithWindow(AiAccess.Read, form =>
			{
				var tabs = new TabControl { Name = "Tabs" };
				var other = new TabPage { Name = "Other", Text = "Options" };
				var pad = new TabPage { Name = "Pad", Text = "Controller 1" };
				var pages = new TabControl { Name = "Pages", Dock = DockStyle.Fill };
				var general = new TabPage { Name = "General", Text = "General" };
				var force = new TabPage { Name = "Force", Text = "Force Feedback" };
				var go = new Button { Name = "Go", Text = "Go" };
				force.Controls.Add(go);
				pages.TabPages.AddRange(new[] { general, force });
				pad.Controls.Add(pages);
				tabs.TabPages.AddRange(new[] { other, pad });
				form.Controls.Add(tabs);
				form.Show();
				CollectionAssert.AreEqual(new[] { pad, force }, McpUiTools.TabsOnTheWay(go), "The tabs on the way are not outermost first.");
				// Each step on the UI thread leaves a frame; recording them gives the walk as the person saw it.
				var seen = new System.Collections.Generic.List<Control>();
				var selected = new System.Collections.Generic.List<TabPage>();
				var around = new System.Collections.Generic.List<System.Drawing.Rectangle>();
				McpCatalog.OnUiThread = a =>
				{
					a();
					if (UiCallout.Target == null)
						return;
					seen.Add((Control)UiCallout.Target);
					selected.Add(tabs.SelectedTab);
					around.Add(UiCallout.Around);
				};
				var stepMs = McpUiTools.WalkStepMs;
				McpUiTools.WalkStepMs = 1;
				try
				{
					Assert.IsNull(McpUiTools.UiShow("Tabs/Pad/Pages/Force/Go", "Strength is here", 1, walk: true));
					CollectionAssert.AreEqual(new Control[] { pad, force, go }, seen, "The walk did not frame the tabs in turn, then the element.");
					Assert.AreSame(pad, selected[0], "The outer tab was not open while it was pointed at.");
					Assert.AreEqual(tabs.RectangleToScreen(tabs.GetTabRect(1)), around[0], "A tab page is not framed by its tab.");
					Assert.AreEqual(pages.RectangleToScreen(pages.GetTabRect(1)), around[1], "An inner tab page is not framed by its tab.");
					Assert.AreSame(force, pages.SelectedTab, "The walk did not end on the element's page.");
					UiCallout.Hide();
					tabs.SelectedTab = other;
					pages.SelectedTab = general;
					seen.Clear();
					Assert.IsNull(McpUiTools.UiShow("Tabs/Pad/Pages/Force/Go", "Strength is here", 1));
					CollectionAssert.AreEqual(new Control[] { go }, seen, "Without walk only the element is framed.");
					UiCallout.Hide();
					tabs.SelectedTab = other;
					seen.Clear();
					StringAssert.Contains(McpUiTools.UiScript("walk Tabs/Pad/Pages/Force/Go | Strength is here | 1"), "1 step(s)");
					CollectionAssert.AreEqual(new Control[] { pad, force, go }, seen, "A script's walk step does not walk.");
				}
				finally
				{
					McpUiTools.WalkStepMs = stepMs;
					UiCallout.Hide();
				}
			});
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("Every page of every open window is listed in order with the pages above it, a page is opened by path, and each window gives its handle")]
		public void Pages_are_listed_with_the_way_to_them_and_opened_by_path()
		{
			WithWindow(AiAccess.Read, form =>
			{
				var tabs = new TabControl { Name = "Tabs" };
				var other = new TabPage { Name = "Other", Text = "Options" };
				var pad = new TabPage { Name = "Pad", Text = "Controller 1" };
				var pages = new TabControl { Name = "Pages", Dock = DockStyle.Fill };
				var general = new TabPage { Name = "General", Text = "General" };
				var force = new TabPage { Name = "Force", Text = "Force Feedback" };
				force.Controls.Add(new Button { Name = "Go", Text = "Go" });
				pages.TabPages.AddRange(new[] { general, force });
				pad.Controls.Add(pages);
				tabs.TabPages.AddRange(new[] { other, pad });
				var spare = new TabControl { Name = "Spare", Visible = false };
				spare.TabPages.Add(new TabPage { Name = "Lost", Text = "Lost" });
				form.Controls.AddRange(new Control[] { tabs, spare });
				form.Show();
				using (var tool = new Form { Name = "Tool", Text = "Tool" })
				{
					var inner = new TabControl { Name = "Inner" };
					inner.TabPages.AddRange(new[] { new TabPage { Name = "A", Text = "A" }, new TabPage { Name = "B", Text = "B" } });
					tool.Controls.Add(inner);
					tool.Show(form);
					var listed = ((object[])McpUiTools.UiPages()).Cast<Dictionary<string, object>>().ToArray();
					CollectionAssert.AreEqual(new[] { "Tabs/Other", "Tabs/Pad", "Tabs/Pad/Pages/General", "Tabs/Pad/Pages/Force", "Spare/Lost", "Tool/Inner/A", "Tool/Inner/B" },
						listed.Select(x => (string)x["Path"]).ToArray(), "The pages are not every tab of every window, in order.");
					var forcePage = listed.First(x => (string)x["Path"] == "Tabs/Pad/Pages/Force");
					Assert.AreEqual("Force Feedback", forcePage["Name"]);
					Assert.AreEqual("", forcePage["Window"], "A page of the main window names a window.");
					CollectionAssert.AreEqual(new[] { "Tabs/Pad" }, (string[])forcePage["Way"], "The page does not name the page to open first.");
					Assert.AreEqual(true, listed.First(x => (string)x["Path"] == "Spare/Lost")["Hidden"], "A page in a hidden tab control is said to be shown.");
					Assert.AreEqual(false, forcePage["Hidden"], "A page behind another tab is said to be hidden, though opening it shows it.");
					Assert.AreEqual("Tool", listed.First(x => (string)x["Path"] == "Tool/Inner/B")["Window"], "A page of another window does not name its window.");
					Assert.IsNull(McpUiTools.UiOpen("Tabs/Pad/Pages/Force"));
					Assert.AreSame(pad, tabs.SelectedTab, "The page on the way was not opened.");
					Assert.AreSame(force, pages.SelectedTab, "The page itself was not opened.");
					Assert.IsNull(McpUiTools.UiOpen("Tabs/Other"));
					Assert.AreSame(other, tabs.SelectedTab, "An outer page was not opened.");
					Assert.IsNull(McpUiTools.UiOpen("Tabs/Pad/Pages/General"));
					Assert.AreSame(general, pages.SelectedTab, "The page holding the page was not opened first.");
					StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => McpUiTools.UiOpen("Nowhere")).Message, "No element");
					var windows = ((object[])McpUiTools.UiWindows()).Cast<Dictionary<string, object>>().ToArray();
					Assert.AreEqual(tool.Handle.ToInt64(), windows.Single(x => (string)x["Path"] == "Tool")["Handle"], "A window's handle is not given.");
					var current = (object[])((Dictionary<string, object>)McpUiTools.UiCurrent())["Windows"];
					Assert.AreEqual(form.Handle.ToInt64(), ((Dictionary<string, object>)current[0])["Handle"], "The main window's handle is not given.");
				}
			});
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("Waiting answers once what waits to be drawn is drawn, so a picture taken next shows it")]
		public void Waiting_draws_what_waits_to_be_drawn()
		{
			WithWindow(AiAccess.Read, form =>
			{
				var canvas = new Panel { Name = "Canvas", Dock = DockStyle.Fill };
				var painted = 0;
				canvas.Paint += (s, e) => painted++;
				form.Controls.Add(canvas);
				form.Show();
				form.Update();
				canvas.Update();
				painted = 0;
				canvas.Invalidate();
				Assert.AreEqual(0, painted, "The panel painted before anything asked it to, so this proves nothing.");
				Assert.IsNull(McpUiTools.UiWait());
				Assert.IsTrue(painted > 0, "Waiting answered while the panel still waited to be drawn.");
			});
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("Finding by words lists matching paths, and a script runs its steps in order and names the line that fails")]
		public void Finding_and_scripting_work_by_path()
		{
			WithWindow(AiAccess.Read, form =>
			{
				var tabs = new TabControl { Name = "Tabs" };
				var page = new TabPage { Name = "Page", Text = "Page" };
				var slider = new TrackBar { Name = "Strength", Maximum = 100, AccessibleName = "Overall strength", AccessibleDescription = "Scales all vibration." };
				var pressed = 0;
				var go = new Button { Name = "Go", Text = "Go" };
				go.Click += (s, e) => pressed++;
				page.Controls.AddRange(new Control[] { slider, go });
				tabs.Controls.Add(page);
				form.Controls.Add(tabs);
				form.Show();
				try
				{
					var hits = ((object[])McpUiTools.UiFind("vibration")).Cast<System.Collections.Generic.Dictionary<string, object>>().ToList();
					Assert.AreEqual(1, hits.Count, "One element speaks of vibration.");
					Assert.AreEqual("Tabs/Page/Strength", hits[0]["Path"]);
					// Each word is looked for on its own, anywhere in the element, so a page name narrows a search.
					Assert.AreEqual(1, ((object[])McpUiTools.UiFind("Page all VIBRATION")).Length, "Words in any order, case and field.");
					Assert.AreEqual(0, ((object[])McpUiTools.UiFind("Other vibration")).Length, "Every word must be there.");
					StringAssert.Contains(McpUiTools.UiScript("# a walkthrough\nshow Tabs/Page/Strength | This one | 1\nwait 1"), "2 step(s)");
					Assert.AreSame(slider, UiCallout.Target);
					// Doing needs Configure; pointing does not. The failing line is named.
					var refused = Assert.ThrowsExactly<InvalidOperationException>(() => McpUiTools.UiScript("show Tabs/Page/Go | Then press | 1\nclick Tabs/Page/Go"));
					StringAssert.Contains(refused.Message, "Line 2");
					StringAssert.Contains(refused.Message, "Configure");
					McpCatalog.Level = () => AiAccess.Configure;
					StringAssert.Contains(McpUiTools.UiScript("set Tabs/Page/Strength | 40\nclick Tabs/Page/Go"), "2 step(s)");
					Assert.AreEqual(40, slider.Value);
					// A sentence may carry a '|' of its own; it is not a fourth part.
					StringAssert.Contains(McpUiTools.UiScript("show Tabs/Page/Go | Press A | B, then wait | 1"), "1 step(s)");
					Assert.AreEqual(1, pressed);
					StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => McpUiTools.UiScript("jump Tabs")).Message, "Unknown step");
				}
				finally
				{
					UiCallout.Hide();
				}
			});
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("Finding puts an element named by the words before one that only mentions them, and says how many it left out")]
		public void Finding_ranks_names_first_and_says_what_it_left_out()
		{
			WithWindow(AiAccess.Read, form =>
			{
				var tabs = new TabControl { Name = "Tabs" };
				var page = new TabPage { Name = "Page", Text = "Page" };
				// First in the tree, and the word only in its purpose.
				var calm = new Button { Name = "Calm", Text = "Calm", TabIndex = 0, AccessibleDescription = "Stops the dead zone drifting." };
				var zone = new TrackBar { Name = "Zone", TabIndex = 1, AccessibleName = "Dead zone", AccessibleDescription = "How far before anything moves." };
				page.Controls.AddRange(new Control[] { calm, zone });
				for (var i = 0; i < McpUiTools.FindLimit + 5; i++)
					page.Controls.Add(new CheckBox { Name = "Option" + i, Text = "Option " + i, TabIndex = 2 + i, AccessibleDescription = "One of many." });
				tabs.Controls.Add(page);
				form.Controls.Add(tabs);
				form.Show();
				var hits = ((object[])McpUiTools.UiFind("dead zone")).Cast<System.Collections.Generic.Dictionary<string, object>>().ToList();
				Assert.AreEqual(2, hits.Count);
				Assert.AreEqual("Tabs/Page/Zone", hits[0]["Path"], "The element named by the words comes first.");
				var many = ((object[])McpUiTools.UiFind("many")).Cast<System.Collections.Generic.Dictionary<string, object>>().ToList();
				Assert.AreEqual(McpUiTools.FindLimit + 1, many.Count, "The first ones, and a note.");
				Assert.AreEqual("Note", many.Last()["Role"]);
				StringAssert.Contains((string)many.Last()["Name"], McpUiTools.FindLimit + " of " + (McpUiTools.FindLimit + 5));
			});
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("Finding takes the straight apostrophe a person or an agent types for the typographic one the program writes, and the other way round")]
		public void Finding_takes_either_apostrophe()
		{
			// The program's own words, which write the apostrophe as U+2019.
			var purpose = UiCatalog.Build()[nameof(InputUserControl) + "." + nameof(InputUserControl.ButtonChips)].Purpose;
			StringAssert.Contains(purpose, "device’s");
			WithWindow(AiAccess.Read, form =>
			{
				form.Controls.Add(new Button { Name = "Chips", Text = "Button chips", AccessibleDescription = purpose });
				// Words written with a straight apostrophe, as the shared library's own still are.
				form.Controls.Add(new Button { Name = "Door", Text = "Door", AccessibleDescription = "The person's alone to change." });
				form.Show();
				var searches = new[]
				{
					new[] { "device's buttons", "Chips" }, new[] { "device’s buttons", "Chips" }, new[] { "DEVICE'S", "Chips" },
					new[] { "person's", "Door" }, new[] { "person’s", "Door" },
				};
				foreach (var search in searches)
				{
					var hits = ((object[])McpUiTools.UiFind(search[0])).Cast<Dictionary<string, object>>().ToList();
					Assert.AreEqual(1, hits.Count, "ui_find \"" + search[0] + "\" does not find " + search[1] + ".");
					Assert.AreEqual(search[1], hits[0]["Path"]);
				}
			});
		}

		/// <summary>A row of the grids below, bound as the program's lists are.</summary>
		public class Pad
		{
			public string Name { get; set; }
			public string Kind { get; set; }
		}

		/// <summary>A grid bound to a hundred rows, which stay shared until something asks for one by its index.</summary>
		static DataGridView PadGrid()
		{
			var grid = new DataGridView { Name = "Grid", AllowUserToAddRows = false, AutoGenerateColumns = false };
			grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "NameColumn", HeaderText = "Name", DataPropertyName = "Name" });
			grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "KindColumn", HeaderText = "Kind", DataPropertyName = "Kind" });
			grid.DataSource = Enumerable.Range(0, 100).Select(i => new Pad { Name = "Pad " + i, Kind = i == 42 ? "wheel" : "gamepad" }).ToList();
			return grid;
		}

		static int UnsharedRows(DataGridView grid)
		{
			return Enumerable.Range(0, grid.Rows.Count).Count(i => grid.Rows.SharedRow(i).Index >= 0);
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("The element with focus is described by itself: what is inside it is not read")]
		public void The_focus_is_described_without_what_is_inside_it()
		{
			WithWindow(AiAccess.Read, form =>
			{
				var tabs = new TabControl { Name = "Tabs" };
				var page = new TabPage { Name = "Page", Text = "Page" };
				var grid = PadGrid();
				page.Controls.Add(grid);
				tabs.TabPages.Add(page);
				form.Controls.Add(tabs);
				form.Show();
				Application.DoEvents();
				form.ActiveControl = tabs;
				var formatted = 0;
				grid.CellFormatting += (s, e) => formatted++;
				var current = (Dictionary<string, object>)McpUiTools.UiCurrent();
				var focus = (Dictionary<string, object>)current["Focus"];
				Assert.AreEqual("Tabs", focus["Path"]);
				Assert.AreEqual("Tabs", focus["Role"]);
				Assert.AreEqual("Page", focus["Value"], "The page the tab strip shows is its value.");
				Assert.AreEqual(0, formatted, "Describing the tab strip with focus read " + formatted + " cells of the grid inside it.");
			});
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("Finding reads each cell of a grid once and leaves its rows shared, and gives the values of what it found")]
		public void Finding_reads_each_cell_once_and_leaves_rows_shared()
		{
			WithWindow(AiAccess.Read, form =>
			{
				var grid = PadGrid();
				var slider = new TrackBar { Name = "Strength", Maximum = 100, Value = 30, AccessibleName = "Pad strength", Top = 300 };
				form.Controls.AddRange(new Control[] { grid, slider });
				form.Show();
				Application.DoEvents();
				var unshared = UnsharedRows(grid);
				var formatted = new Dictionary<string, int>();
				grid.CellFormatting += (s, e) =>
				{
					var key = e.RowIndex + "/" + e.ColumnIndex;
					int count;
					formatted.TryGetValue(key, out count);
					formatted[key] = count + 1;
				};
				var hits = ((object[])McpUiTools.UiFind("Pad 42")).Cast<Dictionary<string, object>>().ToList();
				Assert.AreEqual(1, hits.Count, "One row is called Pad 42.");
				Assert.AreEqual("Grid/rows/42", hits[0]["Path"]);
				StringAssert.Contains((string)hits[0]["Value"], "Kind: wheel", "The row found came without its value.");
				var most = formatted.Count == 0 ? 0 : formatted.Values.Max();
				Assert.AreEqual(1, most, "A cell was formatted " + most + " times by one search.");
				Assert.AreEqual(unshared, UnsharedRows(grid), "The search made rows of their own out of the grid's shared ones.");
				var strength = ((object[])McpUiTools.UiFind("strength")).Cast<Dictionary<string, object>>().Single();
				Assert.AreEqual("Strength", strength["Path"]);
				Assert.AreEqual("30", strength["Value"], "A control found came without its value.");
			});
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("A control that administers is refused below Administer, and the door's own controls at every level")]
		public void Administering_and_door_controls_are_refused()
		{
			WithWindow(AiAccess.Configure, form =>
			{
				var install = new Button { Name = nameof(OptionsDriverUserControl.DriverInstallButton) };
				var configure = new CheckBox { Name = nameof(OptionsUserControl.HidHideConfigureAutomaticallyCheckBox) };
				var level = new ComboBox { Name = nameof(AiAccessUserControl.AiAccessComboBox) };
				level.Items.AddRange(Enum.GetNames(typeof(AiAccess)));
				var regenerate = new Button { Name = nameof(AiAccessUserControl.AiAccessRegenerateButton) };
				form.Controls.AddRange(new Control[] { install, configure, level, regenerate });
				form.Show();
				StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => McpUiTools.UiInvoke(install.Name)).Message, "Administer");
				StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => McpUiTools.UiSet(configure.Name, "true")).Message, "Administer");
				McpCatalog.Level = () => AiAccess.Administer;
				Assert.IsNull(McpUiTools.UiInvoke(install.Name));
				Assert.IsNull(McpUiTools.UiSet(configure.Name, "true"));
				// Even at the top level: the level is a person's choice, never the caller's.
				StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => McpUiTools.UiSet(level.Name, "Off")).Message, "Options tab");
				StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => McpUiTools.UiInvoke(regenerate.Name)).Message, "Options tab");
			});
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("The token box's value is never read out: not by a read, a branch read, a search or the focus, while other boxes still are")]
		public void The_token_is_withheld_from_reads()
		{
			var token = McpListener.NewToken();
			WithWindow(AiAccess.Read, form =>
			{
				var group = new GroupBox { Name = "Ai" };
				var tokenBox = new TextBox { Name = nameof(AiAccessUserControl.AiAccessTokenTextBox), Text = token, ReadOnly = true, AccessibleName = "Token", AccessibleDescription = "What a caller presents." };
				var port = new TextBox { Name = "Port", Text = "37360", AccessibleName = "Port", AccessibleDescription = "Where the door listens." };
				group.Controls.AddRange(new Control[] { tokenBox, port });
				form.Controls.Add(group);
				form.Show();
				form.ActiveControl = tokenBox;
				Assert.IsFalse(McpUiTools.UiRead().Contains(token), "A read of the window carries the token.");
				Assert.IsFalse(McpUiTools.UiRead("Ai/AiAccessTokenTextBox").Contains(token), "A read of the token box carries the token.");
				Assert.IsFalse(McpServer.ToJson(McpUiTools.UiFind("token")).Contains(token), "A search carries the token.");
				Assert.IsFalse(McpServer.ToJson(McpUiTools.UiCurrent()).Contains(token), "The element with focus carries the token.");
				StringAssert.Contains(McpUiTools.UiRead("Ai/Port"), "37360", "Withholding the token withheld another box's value too.");
			});
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("Every window the program opens has a name, as the door lists only named windows beside the main one")]
		public void Every_window_has_a_name_the_door_lists_it_by()
		{
			var unnamed = new List<string>();
			Ui.OnUiThread(() =>
			{
				foreach (var type in WindowIconTest.WindowTypes())
					using (var window = (Form)Activator.CreateInstance(type, true))
						if (string.IsNullOrEmpty(window.Name))
							unnamed.Add(type.FullName);
			});
			Assert.AreEqual(0, unnamed.Count, "Windows the door cannot list: " + string.Join(", ", unnamed));
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("A disabled control is not set, as a person cannot set it either, and stays as it was")]
		public void A_disabled_control_is_not_set()
		{
			WithWindow(AiAccess.Configure, form =>
			{
				var box = new CheckBox { Name = "Box", Text = "Box", Enabled = false };
				var slider = new TrackBar { Name = "Slider", Maximum = 100, Value = 10, Enabled = false };
				form.Controls.AddRange(new Control[] { box, slider });
				form.Show();
				StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => McpUiTools.UiSet("Box", "true")).Message, "disabled");
				StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => McpUiTools.UiSet("Slider", "50")).Message, "disabled");
				Assert.IsFalse(box.Checked, "The disabled check box was changed.");
				Assert.AreEqual(10, slider.Value, "The disabled slider was changed.");
				slider.Enabled = true;
				Assert.IsNull(McpUiTools.UiSet("Slider", "50"));
				Assert.AreEqual(50, slider.Value);
			});
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("With 0 seconds the frame answers at once and stays until taken away; ui_hide and a script's hide step take it away")]
		public void A_frame_kept_until_hidden()
		{
			WithWindow(AiAccess.Read, form =>
			{
				var go = new Button { Name = "Go", Text = "Go" };
				form.Controls.Add(go);
				form.Show();
				try
				{
					var watch = System.Diagnostics.Stopwatch.StartNew();
					Assert.IsNull(McpUiTools.UiShow("Go", "Take the screenshot now", 0));
					Assert.IsTrue(watch.ElapsedMilliseconds < 1000, "Pointing for 0 seconds waited " + watch.ElapsedMilliseconds + " ms before answering.");
					Assert.AreSame(go, UiCallout.Target, "The frame is not around the element.");
					// Several of the callout's own checks go by while nobody acts.
					var until = DateTime.Now.AddMilliseconds(700);
					while (DateTime.Now < until)
					{
						Application.DoEvents();
						Thread.Sleep(20);
					}
					Assert.AreSame(go, UiCallout.Target, "The frame went before anyone acted or took it away.");
					Assert.IsNull(McpUiTools.UiHide());
					Assert.IsNull(UiCallout.Target, "ui_hide left the frame.");
					Assert.AreEqual("Nothing is pointed at.", McpUiTools.UiHide());
					StringAssert.Contains(McpUiTools.UiScript("show Go | Here | 0\nhide"), "2 step(s)");
					Assert.IsNull(UiCallout.Target, "The script's hide step left the frame.");
				}
				finally
				{
					UiCallout.Hide();
				}
			});
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("The balloon goes below, above, right or left of the frame, the first side where it stays inside the window and hides nothing; else where it hides the least")]
		public void The_balloon_takes_the_first_side_that_hides_nothing()
		{
			var bounds = new Rectangle(0, 0, 1000, 800);
			var around = new Rectangle(400, 300, 100, 30);
			var size = new Size(200, 40);
			int side;
			var below = UiCallout.PlaceBalloon(around, size, bounds, new Rectangle[0], out side);
			Assert.AreEqual(0, side, "Nothing in the way: below.");
			Assert.AreEqual(new Rectangle(400, 342, 200, 40), below);
			var under = new Rectangle(395, 335, 110, 60);
			UiCallout.PlaceBalloon(around, size, bounds, new[] { under }, out side);
			Assert.AreEqual(1, side, "Words below: above.");
			var over = new Rectangle(380, 230, 300, 60);
			var right = UiCallout.PlaceBalloon(around, size, bounds, new[] { under, over }, out side);
			Assert.AreEqual(2, side, "Words below and above: right.");
			Assert.AreEqual(new Rectangle(512, 300, 200, 40), right);
			UiCallout.PlaceBalloon(around, size, bounds, new[] { under, over, new Rectangle(505, 290, 300, 60) }, out side);
			Assert.AreEqual(3, side, "Words below, above and right: left.");
			// Words on every side: the side that hides the least, here a sliver above.
			UiCallout.PlaceBalloon(around, size, bounds, new[] { under, new Rectangle(380, 230, 300, 20), new Rectangle(505, 290, 300, 60), new Rectangle(150, 290, 250, 60) }, out side);
			Assert.AreEqual(1, side, "Not the side that hides the least.");
			// No room below inside the window, and nothing in the way above.
			UiCallout.PlaceBalloon(new Rectangle(400, 760, 100, 30), size, bounds, new Rectangle[0], out side);
			Assert.AreEqual(1, side, "The balloon left the window below.");
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("Pointed at in a window, the balloon leaves the words under the element in sight and stays inside the window")]
		public void The_balloon_leaves_the_words_beside_the_element_in_sight()
		{
			WithWindow(AiAccess.Read, form =>
			{
				form.ClientSize = new Size(600, 400);
				var go = new Button { Name = "Go", Text = "Go", Location = new Point(40, 40), Size = new Size(80, 24) };
				var words = new Label { Name = "Words", Text = "Read these words first.", Location = new Point(40, 70), Size = new Size(80, 60) };
				form.Controls.Add(go);
				form.Controls.Add(words);
				form.Show();
				Application.DoEvents();
				try
				{
					Assert.IsNull(McpUiTools.UiShow("Go", "1. Press Go.", 0));
					var balloon = UiCallout.Balloon;
					Assert.IsFalse(balloon.IntersectsWith(form.RectangleToScreen(words.Bounds)), "The balloon hides the words below the button.");
					Assert.IsTrue(form.RectangleToScreen(form.ClientRectangle).Contains(balloon), "The balloon left the window.");
				}
				finally
				{
					UiCallout.Hide();
				}
			});
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("A button on a tool bar and a row of a list are framed by themselves, not by the whole bar or list, and stay framed until taken away")]
		public void A_tool_bar_button_and_a_list_row_are_framed_by_themselves()
		{
			WithWindow(AiAccess.Read, form =>
			{
				var bar = new ToolStrip { Name = "Bar" };
				var scan = new ToolStripButton("Scan") { Name = "Scan" };
				var add = new ToolStripButton("Add...") { Name = "Add" };
				bar.Items.Add(scan);
				bar.Items.Add(add);
				var grid = new DataGridView { Name = "Grid", Dock = DockStyle.Bottom, AllowUserToAddRows = false };
				grid.Columns.Add("File", "File");
				grid.Rows.Add("x360ce.exe");
				grid.Rows.Add("GTA5_Enhanced.exe");
				form.Controls.Add(grid);
				form.Controls.Add(bar);
				form.Show();
				Application.DoEvents();
				try
				{
					Assert.IsNull(McpUiTools.UiShow("Bar/Add", "2. Press Add...", 0));
					Assert.AreSame(add, UiCallout.Target, "The frame is not around the button.");
					Assert.AreEqual(bar.RectangleToScreen(add.Bounds), UiCallout.Around, "The button is not framed by itself.");
					var until = DateTime.Now.AddMilliseconds(500);
					while (DateTime.Now < until)
					{
						Application.DoEvents();
						Thread.Sleep(20);
					}
					Assert.AreSame(add, UiCallout.Target, "The frame round the button went before anyone acted.");
					Assert.IsNull(McpUiTools.UiShow("Grid/rows/1", "4. Select the game", 0));
					Assert.AreSame(grid.Rows[1], UiCallout.Target, "The frame is not around the row.");
					Assert.AreEqual(grid.RectangleToScreen(grid.GetRowDisplayRectangle(1, true)), UiCallout.Around, "The row is not framed by itself.");
				}
				finally
				{
					UiCallout.Hide();
				}
			});
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("Every administering control named in the guard is a button or check box of the Options page or an entry of the Devices page's bar, and the catalogue holds the tools")]
		public void Admin_controls_exist_and_tools_are_catalogued()
		{
			// The list is what keeps a caller from installing a driver. A name that no longer matches
			// an element guards nothing, so each name is checked against the designer fields of the
			// page it belongs to, which a rename changes the same day.
			var bar = new Dictionary<string, Type>
			{
				{ nameof(UserDevicesUserControl.CleanupVirtualPadsButton), typeof(ToolStripButton) },
				{ nameof(UserDevicesUserControl.UnhideAllDevicesMenuItem), typeof(ToolStripMenuItem) },
				{ nameof(UserDevicesUserControl.SynchronizeToHidHideMenuItem), typeof(ToolStripMenuItem) },
			};
			foreach (var name in McpUiTools.AdminControls.Where(x => !bar.ContainsKey(x)))
				AssertField(name, typeof(Button), typeof(CheckBox));
			// A bar entry is reached by path like any other element now, so the guard has to name it
			// and the name has to be a real one.
			foreach (var entry in bar)
			{
				CollectionAssert.Contains(McpUiTools.AdminControls, entry.Key);
				var field = typeof(x360ce.App.Controls.UserDevicesUserControl)
					.GetField(entry.Key, BindingFlags.NonPublic | BindingFlags.Instance);
				Assert.IsNotNull(field, entry.Key + " is not an element of the Devices page.");
				Assert.AreEqual(entry.Value, field.FieldType, entry.Key + " is not the kind of element the guard expects.");
			}
			McpTools.Register();
			var names = McpCatalog.Tools.Select(t => t.Name).ToArray();
			CollectionAssert.IsSubsetOf(new[] { "ui_read", "ui_set", "ui_invoke", "ui_close", "ui_show", "ui_find", "ui_script", "ui_pages", "ui_open", "ui_wait", "help", "ui_tree" }, names);
			Assert.AreEqual(AiAccess.Configure, McpCatalog.Tools.First(t => t.Name == "ui_close").Level, "Closing a window answers it, as pressing Cancel does, which needs Configure.");
			Assert.IsTrue(new[] { "ui_read", "ui_show", "ui_find", "ui_script", "ui_pages", "ui_open", "ui_wait", "help", "ui_tree" }.All(n => McpCatalog.Tools.First(t => t.Name == n).Level == AiAccess.Read));
		}

		[TestMethod, TestCategory("mcp"), TestCategory("critical")]
		[Description("A search and a read through the AI door, which put the controller page on every Controller tab in turn, leave every value it shows as it was: a controller with no device shows what it showed at start, and nothing is stored")]
		public void Reading_the_controller_tabs_changes_no_value()
		{
			var faults = new List<string>();
			Ui.OnUiThread(() =>
			{
				McpTools.Register();
				McpCatalog.Level = () => AiAccess.Read;
				McpCatalog.OnUiThread = a => a();
				var settings = SettingsManager.UserSettings.ItemsToArraySynchronized();
				var pads = SettingsManager.PadSettings.ItemsToArraySynchronized();
				var devices = SettingsManager.UserDevices.ItemsToArraySynchronized();
				var game = SettingsManager.CurrentGame;
				var status = SettingsManager.Current.NotifySettingsStatus;
				SettingsManager.Current.NotifySettingsStatus = count => { };
				// A page adds its boxes to the settings map and nothing takes them out, so the boxes of a page built earlier in
				// this process would receive the settings instead of this page's own.
				var settingsMap = SettingsManager.Current.SettingsMap;
				Predicate<SettingsMapItem> controllers = x => x.MapTo >= x360ce.Engine.MapTo.Controller1 && x.MapTo <= x360ce.Engine.MapTo.Controller4;
				var earlier = settingsMap.Where(x => controllers(x)).ToArray();
				settingsMap.RemoveAll(controllers);
				var hook = UiTreeWalker.BeforeChildren;
				try
				{
					// Controller 1, the tab shown, has no device; Controller 2 has one, whose values the page takes on the way.
					SettingsManager.UserSettings.Items.Clear();
					SettingsManager.PadSettings.Items.Clear();
					var played = DeviceOnTwoTabsTest.NewGame();
					var wheel = DeviceOnTwoTabsTest.NewDevice("Wheel");
					SettingsManager.UserDevices.Items.Add(wheel);
					var ps = new x360ce.Engine.Data.PadSetting { ButtonA = "b1", ButtonBDeadZone = "4000", LeftThumbAxisX = "a1" };
					ps.PadSettingChecksum = ps.CleanAndGetCheckSum();
					SettingsManager.PadSettings.Items.Add(ps);
					var row = AppHelper.GetNewSetting(wheel, played, x360ce.Engine.MapTo.Controller2);
					row.PadSettingChecksum = ps.PadSettingChecksum;
					SettingsManager.UserSettings.Items.Add(row);
					SettingsManager.CurrentGame = played;
					var stored = SettingsManager.PadSettings.ItemsToArraySynchronized().Select(x => x.PadSettingChecksum).ToArray();
					using (var form = new Form { Name = "Main", StartPosition = FormStartPosition.Manual, Location = new System.Drawing.Point(-3000, -3000), ShowInTaskbar = false, Width = 1400, Height = 1000 })
					{
						// The main window's pages, given the controller page as the main window gives it them when it loads.
						var main = SpacingGridTest.MainWindowPages();
						main.Dock = DockStyle.Fill;
						form.Controls.Add(main);
						main.BuildPad();
						main.PadControls = main.BuiltPadControls;
						var pad = main.PadControls[0];
						pad.UpdateSettingsMap();
						pad.InitPadData();
						form.Show();
						// The page's first selection is posted.
						Application.DoEvents();
						UiTreeWalker.BeforeChildren = main.PadForDoor;
						McpUiTools.Root = form;
						var before = Values(pad);
						Assert.IsTrue(before.Any(x => x.Key.Contains("/AxisToButtonADeadZonePanel/") && x.Key.EndsWith("/DeadZoneNumericUpDown")),
							"The Buttons page's press points are not read, so the test shows nothing.");
						foreach (var call in new Dictionary<string, Action>
						{
							{ "ui_find", () => McpUiTools.UiFind("dead zone") },
							{ "ui_read", () => McpUiTools.UiRead() },
						})
						{
							call.Value();
							// The page goes back to the tab shown once the call is over, as posted.
							Application.DoEvents();
							Assert.AreSame(main.ControlPages[0], pad.Parent, call.Key + " left the controller page on another tab.");
							var after = Values(pad);
							foreach (var pair in before)
							{
								string value;
								after.TryGetValue(pair.Key, out value);
								if (value != pair.Value)
									faults.Add(string.Format("{0}: {1} reads \"{2}\", where it read \"{3}\" before.", call.Key, pair.Key, value, pair.Value));
							}
						}
					}
					CollectionAssert.AreEquivalent(stored, SettingsManager.PadSettings.ItemsToArraySynchronized().Select(x => x.PadSettingChecksum).ToArray(), "Reading changed the stored settings.");
				}
				finally
				{
					UiTreeWalker.BeforeChildren = hook;
					McpUiTools.Root = null;
					settingsMap.RemoveAll(controllers);
					settingsMap.AddRange(earlier);
					SettingsManager.Current.NotifySettingsStatus = status;
					SettingsManager.CurrentGame = game;
					SettingsManager.UserSettings.Items.Clear();
					foreach (var item in settings)
						SettingsManager.UserSettings.Items.Add(item);
					SettingsManager.PadSettings.Items.Clear();
					foreach (var item in pads)
						SettingsManager.PadSettings.Items.Add(item);
					SettingsManager.UserDevices.Items.Clear();
					foreach (var item in devices)
						SettingsManager.UserDevices.Items.Add(item);
				}
			});
			Assert.AreEqual(0, faults.Count, faults.Count + " value(s) changed:" + Environment.NewLine + string.Join(Environment.NewLine, faults.Take(40)));
		}

		/// <summary>Every value the page shows, by path, as the door reads it.</summary>
		static Dictionary<string, string> Values(Control page)
		{
			var values = new Dictionary<string, string>();
			Action<UiNode> add = null;
			add = node =>
			{
				if (node.Path != null && node.Value != null)
					values[node.Path] = node.Value;
				if (node.Items != null)
					foreach (var item in node.Items)
						add(item);
			};
			add(UiTreeWalker.Read(page, true, ""));
			return values;
		}

		/// <summary>The Options page, or the group it has for each driver, has a designer field of that name, of one of those kinds.</summary>
		public static void AssertField(string name, params Type[] kinds)
		{
			var field = new[] { typeof(OptionsUserControl), typeof(OptionsDriverUserControl) }
				.Select(x => x.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)).FirstOrDefault(x => x != null);
			Assert.IsNotNull(field, name + " is not a control of the Options page.");
			CollectionAssert.Contains(kinds, field.FieldType, name + " is not the kind of element the guard expects.");
		}
	}
}

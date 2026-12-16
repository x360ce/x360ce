// @under-test: App.v4/Controls/OptionsDriverUserControl.cs, App.v4/Controls/OptionsUserControl.Designer.cs
// @area: options   @layer: unit
using JocysCom.ClassLibrary.Controls;
using JocysCom.ClassLibrary.Controls.UiTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using x360ce.App;
using x360ce.App.Controls;
using x360ce.App.DInput;
using x360ce.App.VirtualPads;
using x360ce.Engine;
using x360ce.Engine.Data;

namespace x360ce.Tests
{
	/// <summary>The Virtual Device page: a group for each driver that makes virtual controllers, with what is installed and the buttons that change it.</summary>
	/// <remarks>Stand-ins take the place of both drivers and of changing them, so the drivers of this PC are left alone.</remarks>
	[TestClass]
	public class OptionsDriverTest
	{
		/// <summary>What the buttons asked for, each with the driver it was asked of.</summary>
		readonly List<string> _asked = new List<string>();

		/// <summary>Holds a change up while it is not set.</summary>
		readonly ManualResetEvent _goOn = new ManualResetEvent(true);

		/// <summary>A driver of which version 2 comes with the program, with this version installed, or none.</summary>
		static FakeDriver Driver(string name, string installed)
		{
			return new FakeDriver
			{
				Name = name,
				SuppliedVersion = new Version(2, 0, 0, 0),
				Installed = installed == null ? null : new Version(installed),
			};
		}

		static FakeDriver Ours(string installed) { return Driver("x360ce driver", installed); }
		static FakeDriver ViGEmBus(string installed) { return Driver("ViGEmBus", installed); }

		/// <summary>Shows both groups in a window, and waits until each has looked its driver up.</summary>
		/// <param name="look">Given the group of x360ce’s driver, then that of ViGEmBus.</param>
		void WithGroups(FakeDriver ours, FakeDriver viGEmBus, Action<OptionsDriverUserControl, OptionsDriverUserControl> look)
		{
			Ui.OnUiThread(() => VirtualPadFixtures.WithDrivers(ours, viGEmBus, () =>
			{
				var change = OptionsDriverUserControl.ChangeDriver;
				OptionsDriverUserControl.ChangeDriver = Change;
				try
				{
					using (var form = new Form { ShowInTaskbar = false, Width = 1100, Height = 300 })
					using (var first = new OptionsDriverUserControl { Choice = VirtualDriverChoice.X360ce, Dock = DockStyle.Top })
					using (var second = new OptionsDriverUserControl { Choice = VirtualDriverChoice.ViGEmBus, Dock = DockStyle.Top })
					{
						form.Controls.Add(first);
						form.Controls.Add(second);
						form.Show();
						foreach (var group in new[] { first, second })
						{
							group.RefreshStatus();
							Ui.WaitFor(() =>
							{
								Application.DoEvents();
								return group.DriverTextBox.Text == "Please wait..." ? null : group;
							}, TimeSpan.FromSeconds(20), "the status of " + group.Choice);
						}
						look(first, second);
					}
				}
				finally
				{
					OptionsDriverUserControl.ChangeDriver = change;
				}
			}));
		}

		/// <summary>Stands in for the Administrator copy of the program: does to the stand-in driver what the command says.</summary>
		bool Change(AdminCommand command, IVirtualDriver driver)
		{
			lock (_asked)
				_asked.Add(command + " " + driver.Name);
			_goOn.WaitOne(TimeSpan.FromSeconds(20));
			var restartNeeded = false;
			switch (command)
			{
				case AdminCommand.InstallVirtualDriver:
					driver.Install();
					break;
				case AdminCommand.RepairVirtualDriver:
					VirtualDriverInstaller.Repair(driver, out restartNeeded);
					break;
				default:
					driver.Uninstall(out restartNeeded);
					break;
			}
			return restartNeeded;
		}

		/// <summary>Presses one of a group’s buttons, answers each question with this, and waits until the driver is changed or left alone.</summary>
		/// <param name="meanwhile">What to do once the question is answered, while the driver is being changed.</param>
		/// <returns>What each message said, with its title.</returns>
		static List<string> Press(OptionsDriverUserControl group, Button button, DialogResult answer, Action meanwhile = null)
		{
			var said = new List<string>();
			var answered = new HashSet<Form>();
			using (var timer = new System.Windows.Forms.Timer { Interval = 20 })
			{
				timer.Tick += (s, e) =>
				{
					foreach (var box in Application.OpenForms.OfType<MessageBoxForm>().Where(answered.Add).ToArray())
					{
						said.Add(box.Text + ": " + box.TextLabel.Text);
						// A message that asks nothing has only OK.
						box.DialogResult = new[] { box.Button1, box.Button2 }.Any(x => x.DialogResult == answer) ? answer : DialogResult.OK;
					}
				};
				timer.Start();
				button.PerformClick();
				if (meanwhile != null)
					meanwhile();
				Ui.WaitFor(() =>
				{
					Application.DoEvents();
					return group.DriverRefreshButton.Enabled ? group : null;
				}, TimeSpan.FromSeconds(20), "the driver to be changed");
			}
			return said;
		}

		[TestMethod, TestCategory("options"), TestCategory("ui"), TestCategory("critical")]
		[Description("The page has a group for each driver, with the same three buttons: x360ce’s first and recommended, the one by Nefarius under it and optional")]
		public void Each_driver_has_a_group_of_its_own_the_recommended_one_first()
		{
			Ui.OnUiThread(() =>
			{
				using (var page = new OptionsUserControl())
				{
					var table = (TableLayoutPanel)page.X360ceDriverPanel.Parent;
					var groups = table.Controls.OfType<OptionsDriverUserControl>().OrderBy(table.GetRow).ToArray();
					CollectionAssert.AreEqual(new[] { VirtualDriverChoice.X360ce, VirtualDriverChoice.ViGEmBus }, groups.Select(x => x.Choice).ToArray(),
						"The page does not offer each driver once, x360ce’s first.");
					CollectionAssert.AreEqual(new[]
					{
						"Virtual Device Emulation by x360ce (Recommended)",
						"Virtual Device Emulation by Nefarius (Optional)",
					}, groups.Select(x => x.Title).ToArray());
					foreach (var group in groups)
						CollectionAssert.AreEqual(new[] { "Refresh", "Install", "Uninstall" },
							new[] { group.DriverRefreshButton.Text, group.DriverInstallButton.Text, group.DriverUninstallButton.Text });
					UiText.Apply(page);
					CollectionAssert.AreEqual(groups.Select(x => x.Title).ToArray(),
						UiTreeWalker.Read(table).Items.Where(x => x.Type == nameof(OptionsDriverUserControl)).Select(x => x.Name).ToArray(),
						"An AI assistant is not shown both groups under their titles.");
				}
			});
		}

		[TestMethod, TestCategory("options"), TestCategory("critical")]
		[Description("The status names the version that is installed and the one that comes with the program, and says when neither would help")]
		public void The_status_says_what_is_there_and_what_comes_with_the_program()
		{
			var driver = ViGEmBus(null);
			Func<string, bool, string> status = (version, isRunning) =>
				OptionsDriverUserControl.StatusText(driver, version == null ? null : new Version(version), isRunning);
			Assert.AreEqual("Not installed. Supplied with this program: 2.0.0.0.", status(null, false));
			Assert.AreEqual("ViGEmBus 1.0.0.0   (supplied with this program: 2.0.0.0)", status("1.0.0.0", true));
			Assert.AreEqual("ViGEmBus 2.0.0.0   (supplied with this program: 2.0.0.0)", status("2.0.0.0", true));
			Assert.AreEqual("ViGEmBus 3.0.0.0   (supplied with this program: 2.0.0.0, older - will not be installed over this)", status("3.0.0.0", true));
			Assert.AreEqual("ViGEmBus 2.0.0.0 is installed but not running.", status("2.0.0.0", false));
			driver.CanRun = false;
			Assert.AreEqual("Not installed. This version of Windows cannot run it.", status(null, false));
		}

		[TestMethod, TestCategory("options"), TestCategory("ui"), TestCategory("critical")]
		[Description("In both groups Install reads Update for an older driver and Repair for one as new or newer, and Uninstall can be pressed only with a driver to remove")]
		public void The_buttons_follow_what_is_installed()
		{
			foreach (var row in new[]
			{
				new { Installed = (string)null, Button = "Install" },
				new { Installed = "1.0.0.0", Button = "Update" },
				new { Installed = "2.0.0.0", Button = "Repair" },
				new { Installed = "3.0.0.0", Button = "Repair" },
			})
				WithGroups(Ours(row.Installed), ViGEmBus(row.Installed), (ours, viGEmBus) =>
				{
					foreach (var group in new[] { ours, viGEmBus })
					{
						var what = group.Choice + " " + (row.Installed ?? "not installed");
						Assert.AreEqual(row.Button, group.DriverInstallButton.Text, what);
						Assert.IsTrue(group.DriverInstallButton.Enabled, what + ": " + row.Button + " cannot be pressed.");
						Assert.AreEqual(row.Installed != null, group.DriverUninstallButton.Enabled, what + ": Uninstall.");
					}
				});
			// Windows is too old for x360ce’s driver, and the other one is there to choose.
			var driver = Ours(null);
			driver.CanRun = false;
			WithGroups(driver, ViGEmBus(null), (ours, viGEmBus) =>
			{
				Assert.IsFalse(ours.DriverInstallButton.Enabled, "A driver this Windows cannot run is offered.");
				Assert.IsTrue(viGEmBus.DriverInstallButton.Enabled);
			});
		}

		[TestMethod, TestCategory("options"), TestCategory("ui"), TestCategory("critical")]
		[Description("A button changes its own driver once the question is answered with yes, and nothing otherwise. An older ViGEmBus is removed first, x360ce’s own driver is updated in place")]
		public void Each_button_changes_its_own_driver_once_the_person_agrees()
		{
			foreach (var row in new[]
			{
				new { Choice = VirtualDriverChoice.X360ce, Installed = (string)null, Command = AdminCommand.InstallVirtualDriver, Says = "Version 2.0.0.0 will be installed." },
				new { Choice = VirtualDriverChoice.X360ce, Installed = "1.0.0.0", Command = AdminCommand.InstallVirtualDriver, Says = "Version 1.0.0.0 will be replaced with 2.0.0.0." },
				new { Choice = VirtualDriverChoice.X360ce, Installed = "2.0.0.0", Command = AdminCommand.RepairVirtualDriver, Says = "Version 2.0.0.0 is already installed and will be repaired." },
				new { Choice = VirtualDriverChoice.ViGEmBus, Installed = (string)null, Command = AdminCommand.InstallVirtualDriver, Says = "Version 2.0.0.0 will be installed." },
				new { Choice = VirtualDriverChoice.ViGEmBus, Installed = "1.0.0.0", Command = AdminCommand.RepairVirtualDriver, Says = "Version 1.0.0.0 will be replaced with 2.0.0.0." },
				new { Choice = VirtualDriverChoice.ViGEmBus, Installed = "2.0.0.0", Command = AdminCommand.RepairVirtualDriver, Says = "Version 2.0.0.0 is already installed and will be repaired." },
			})
				WithGroups(Ours(row.Installed), ViGEmBus(row.Installed), (ours, viGEmBus) =>
				{
					var group = row.Choice == VirtualDriverChoice.X360ce ? ours : viGEmBus;
					var what = row.Choice + " " + (row.Installed ?? "not installed");
					var name = VirtualDrivers.Named(row.Choice).Name;
					var other = group == ours ? viGEmBus : ours;
					var otherStatus = other.DriverTextBox.Text;
					_asked.Clear();
					var said = Press(group, group.DriverInstallButton, DialogResult.Cancel);
					Assert.AreEqual(1, said.Count, what + ": " + string.Join(" | ", said));
					StringAssert.StartsWith(said[0], "Change the virtual controller driver: " + row.Says);
					Assert.AreEqual(0, _asked.Count, what + ": changed after Cancel.");
					// Agreed, and it says nothing more when all is well: the status does.
					said = Press(group, group.DriverInstallButton, DialogResult.OK);
					Assert.AreEqual(1, said.Count, what + ": " + string.Join(" | ", said));
					CollectionAssert.AreEqual(new[] { row.Command + " " + name }, _asked, what);
					Assert.AreEqual(name + " 2.0.0.0   (supplied with this program: 2.0.0.0)", group.DriverTextBox.Text);
					Assert.AreEqual("Repair", group.DriverInstallButton.Text);
					// No is the answer to a press of Enter, and leaves it alone.
					_asked.Clear();
					said = Press(group, group.DriverUninstallButton, DialogResult.No);
					StringAssert.StartsWith(said.Single(), "Remove the virtual controller driver: Remove " + name + " (version 2.0.0.0)?");
					Assert.AreEqual(group == viGEmBus, said[0].Contains("Other applications"), "Only ViGEmBus is shared with other programs: " + said[0]);
					Assert.AreEqual(0, _asked.Count, what + ": removed after No.");
					said = Press(group, group.DriverUninstallButton, DialogResult.Yes);
					CollectionAssert.AreEqual(new[] { AdminCommand.UninstallVirtualDriver + " " + name }, _asked, what);
					Assert.AreEqual("Uninstall result: " + name + " was removed.", said.Last());
					Assert.AreEqual("Not installed. Supplied with this program: 2.0.0.0.", group.DriverTextBox.Text);
					Assert.IsFalse(group.DriverUninstallButton.Enabled);
					Assert.AreEqual(otherStatus, other.DriverTextBox.Text, "The other driver changed as well.");
				});
		}

		[TestMethod, TestCategory("options"), TestCategory("ui"), TestCategory("critical")]
		[Description("A driver newer than the one that comes with the program is never changed for it, only removed when asked")]
		public void A_newer_driver_is_left_alone()
		{
			WithGroups(Ours("3.0.0.0"), ViGEmBus("3.0.0.0"), (ours, viGEmBus) =>
			{
				foreach (var group in new[] { ours, viGEmBus })
				{
					var said = Press(group, group.DriverInstallButton, DialogResult.OK);
					StringAssert.StartsWith(said.Single(), "Newer driver already installed: The driver on this computer is version 3.0.0.0, which is newer than the 2.0.0.0 supplied");
				}
				Assert.AreEqual(0, _asked.Count, "A newer driver was changed: " + string.Join(", ", _asked));
			});
		}

		[TestMethod, TestCategory("options"), TestCategory("ui"), TestCategory("critical")]
		[Description("While one driver is changed no button of either group can be pressed and the status says what is done; after it all can be again")]
		public void One_driver_is_changed_at_a_time()
		{
			WithGroups(Ours(null), ViGEmBus("2.0.0.0"), (ours, viGEmBus) =>
			{
				var buttons = new[] { ours, viGEmBus }.SelectMany(x => new[] { x.DriverRefreshButton, x.DriverInstallButton, x.DriverUninstallButton }).ToArray();
				_goOn.Reset();
				try
				{
					Press(ours, ours.DriverInstallButton, DialogResult.OK, () =>
					{
						try
						{
							Assert.AreEqual("Installing. Please Wait...", ours.DriverTextBox.Text);
							Assert.IsFalse(buttons.Any(x => x.Enabled), "Can be pressed: " + string.Join(", ", buttons.Where(x => x.Enabled).Select(x => x.Text)));
							// Opening the page looks both drivers up again, which must not give the buttons back.
							ours.RefreshStatus();
							viGEmBus.RefreshStatus();
							Application.DoEvents();
							Assert.AreEqual("Installing. Please Wait...", ours.DriverTextBox.Text);
							Assert.IsFalse(buttons.Any(x => x.Enabled), "Looking the drivers up gave the buttons back.");
						}
						finally
						{
							_goOn.Set();
						}
					});
				}
				finally
				{
					_goOn.Set();
				}
				Assert.AreEqual("x360ce driver 2.0.0.0   (supplied with this program: 2.0.0.0)", ours.DriverTextBox.Text);
				Assert.IsTrue(buttons.All(x => x.Enabled), "A button stayed grey after the change.");
			});
		}

		[TestMethod, TestCategory("options"), TestCategory("ui"), TestCategory("critical")]
		[Description("What could not be done is said: not installed, not removed, or removed only when Windows restarts")]
		public void What_could_not_be_done_is_said()
		{
			var driver = ViGEmBus(null);
			driver.ChangeFails = true;
			WithGroups(Ours(null), driver, (ours, viGEmBus) =>
				Assert.AreEqual("Install result: ViGEmBus was not installed.", Press(viGEmBus, viGEmBus.DriverInstallButton, DialogResult.OK).Last()));
			driver = ViGEmBus("2.0.0.0");
			driver.ChangeFails = true;
			WithGroups(Ours(null), driver, (ours, viGEmBus) =>
				Assert.AreEqual("Uninstall result: ViGEmBus is still installed (version 2.0.0.0).", Press(viGEmBus, viGEmBus.DriverUninstallButton, DialogResult.Yes).Last()));
			driver = ViGEmBus("2.0.0.0");
			driver.RestartNeeded = true;
			WithGroups(Ours(null), driver, (ours, viGEmBus) =>
				Assert.AreEqual("Uninstall result: Restart Windows to finish removing ViGEmBus.", Press(viGEmBus, viGEmBus.DriverUninstallButton, DialogResult.Yes).Last()));
		}

		[TestMethod, TestCategory("options"), TestCategory("ui"), TestCategory("critical")]
		[Description("A game goes off virtual emulation only once no driver is left, and one on library emulation never does")]
		public void A_game_goes_off_virtual_emulation_only_with_the_last_driver()
		{
			var oldGame = SettingsManager.CurrentGame;
			Func<EmulationType, FakeDriver, FakeDriver, EmulationType> after = (type, first, second) =>
			{
				var game = new UserGame { FileName = "last-driver.exe", FileProductName = "Last driver", EmulationType = (int)type };
				WithGroups(first, second, (ours, viGEmBus) =>
				{
					try
					{
						SettingsManager.UpdateCurrentGame(game);
						Press(ours, ours.DriverUninstallButton, DialogResult.Yes);
					}
					finally
					{
						SettingsManager.UpdateCurrentGame(oldGame);
					}
				});
				return (EmulationType)game.EmulationType;
			};
			Assert.AreEqual(EmulationType.Virtual, after(EmulationType.Virtual, Ours("2.0.0.0"), ViGEmBus("2.0.0.0")), "ViGEmBus could make its controllers.");
			Assert.AreEqual(EmulationType.None, after(EmulationType.Virtual, Ours("2.0.0.0"), ViGEmBus(null)), "Nothing can make its controllers any more.");
			Assert.AreEqual(EmulationType.Library, after(EmulationType.Library, Ours("2.0.0.0"), ViGEmBus(null)), "Library emulation needs no driver.");
			var refused = Ours("2.0.0.0");
			refused.ChangeFails = true;
			Assert.AreEqual(EmulationType.Virtual, after(EmulationType.Virtual, refused, ViGEmBus(null)), "The driver is still there.");
			var leaving = Ours("2.0.0.0");
			leaving.RestartNeeded = true;
			Assert.AreEqual(EmulationType.None, after(EmulationType.Virtual, leaving, ViGEmBus(null)), "Windows removes the last driver when it restarts.");
		}
	}
}

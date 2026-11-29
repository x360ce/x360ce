// @under-test: App.v4/Global.cs, App.v4/Common/SettingsManager.cs, App.v4/Common/DInput/DeviceRouting.cs, App.v4/MainControl.cs, Engine/Common/ForegroundWindowHook.cs
// @area: games   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using x360ce.App;
using x360ce.App.DInput;
using x360ce.Engine;
using x360ce.Engine.Data;

namespace x360ce.Tests
{
	/// <summary>
	/// The game emulated follows the window in front, and the game the window shows only a pick; choosing the listed game
	/// that runs opens only what may be one.
	/// </summary>
	/// <remarks>
	/// A change of the window in front used to open every running process, about three hundred, to read its file
	/// name. A process is now opened only when its name is a listed game's file name, and the full path it reads
	/// decides, so the same games are found running.
	/// </remarks>
	[TestClass]
	public class ForegroundGameTest
	{
		static UserGame Game(string path)
		{
			return new UserGame { FullPath = path, FileName = Path.GetFileName(path) };
		}

		[TestMethod, TestCategory("games"), TestCategory("critical")]
		[Description("The listed game in front is emulated, also with another running; x360ce in front keeps the game emulated while it runs or is the one shown")]
		public void The_game_in_front_is_emulated()
		{
			var x360ce = Game(@"C:\x360ce\x360ce.exe");
			var a = Game(@"C:\Games\A\a.exe");
			var b = Game(@"C:\Games\B\b.exe");
			var c = Game(@"C:\Games\C\c.exe");
			var none = new UserGame[0];
			// Running, in front, emulated, shown: emulated after.
			Assert.AreSame(b, Global.ChooseActiveGame(new[] { a, b }, b, a, a, x360ce), "B in front, while A runs too.");
			Assert.AreSame(a, Global.ChooseActiveGame(new[] { a, b }, null, a, c, x360ce), "x360ce in front, A emulated and running.");
			Assert.AreSame(c, Global.ChooseActiveGame(new[] { a }, null, c, c, x360ce), "x360ce in front, C picked and shown, not running.");
			Assert.AreSame(a, Global.ChooseActiveGame(new[] { a }, null, b, c, x360ce), "x360ce in front, B emulated but closed: the game that runs.");
			Assert.AreSame(c, Global.ChooseActiveGame(none, null, b, c, x360ce), "Nothing runs: the game shown.");
			Assert.AreSame(x360ce, Global.ChooseActiveGame(none, null, null, null, x360ce), "At the start, with nothing running: x360ce.");
			Assert.AreSame(a, Global.ChooseActiveGame(new[] { a }, null, null, null, x360ce), "At the start, with A running: A.");
		}

		[TestMethod, TestCategory("games"), TestCategory("critical")]
		[Description("A pick shows a game and emulates it; another game emulated changes the engine's routing and not the game the window shows")]
		public void The_window_keeps_the_game_picked()
		{
			var oldShown = SettingsManager.CurrentGame;
			var oldActive = SettingsManager.ActiveGame;
			var played = new UserGame { FileName = "played.exe", FileProductName = "Played", EnableMask = (int)MapToMask.Controller1, EmulationType = (int)EmulationType.Virtual };
			var picked = new UserGame { FileName = "picked.exe", FileProductName = "Picked", EnableMask = (int)MapToMask.Controller1, EmulationType = (int)EmulationType.Virtual };
			var row = new UserSetting { InstanceGuid = Guid.NewGuid(), FileName = played.FileName, MapTo = (int)MapTo.Controller1, IsEnabled = true };
			var shownChanges = 0;
			var activeChanges = 0;
			System.ComponentModel.PropertyChangedEventHandler shownChanged = (s, e) => { if (e == null) shownChanges++; };
			System.ComponentModel.PropertyChangedEventHandler activeChanged = (s, e) => { if (e == null) activeChanges++; };
			try
			{
				SettingsManager.UserSettings.Items.Add(row);
				SettingsManager.UserGames.Items.Add(played);
				SettingsManager.UserGames.Items.Add(picked);
				SettingsManager.CurrentGame_PropertyChanged += shownChanged;
				SettingsManager.ActiveGame_PropertyChanged += activeChanged;
				SettingsManager.UpdateCurrentGame(picked);
				Assert.AreSame(picked, SettingsManager.CurrentGame, "A pick does not show the game.");
				Assert.AreSame(picked, SettingsManager.ActiveGame, "A pick does not emulate the game.");
				Assert.AreEqual(0, DeviceRouting.Current.PadRows[0].Length, "The engine reads another game's rows.");
				shownChanges = activeChanges = 0;
				SettingsManager.UpdateActiveGame(played);
				Assert.AreSame(picked, SettingsManager.CurrentGame, "The game in front changed the game the window shows.");
				Assert.AreSame(played, SettingsManager.ActiveGame, "The game in front is not emulated.");
				Assert.AreEqual(0, shownChanges, "The window was told it shows another game.");
				Assert.AreEqual(1, activeChanges, "The window was not told once that another game is emulated.");
				CollectionAssert.AreEqual(new[] { row }, DeviceRouting.Current.PadRows[0], "The engine does not read the rows of the game emulated.");
			}
			finally
			{
				SettingsManager.CurrentGame_PropertyChanged -= shownChanged;
				SettingsManager.ActiveGame_PropertyChanged -= activeChanged;
				SettingsManager.UpdateCurrentGame(oldShown);
				SettingsManager.UpdateActiveGame(oldActive);
				SettingsManager.UserGames.Items.Remove(played);
				SettingsManager.UserGames.Items.Remove(picked);
				SettingsManager.UserSettings.Items.Remove(row);
			}
		}

		[TestMethod, TestCategory("games"), TestCategory("ui")]
		[Description("The Game list marks the game emulated (Active), moves the mark when another is emulated, and keeps the game shown")]
		public void The_game_list_marks_the_game_emulated()
		{
			Ui.OnUiThread(() =>
			{
				var oldShown = SettingsManager.CurrentGame;
				var oldActive = SettingsManager.ActiveGame;
				var oldCloud = Global.CloudClient;
				if (Global.CloudClient == null)
					Global.CloudClient = new CloudClient();
				var played = new UserGame { FileName = "played.exe", FileProductName = "Played", FullPath = @"C:\Games\Played\played.exe" };
				var picked = new UserGame { FileName = "picked.exe", FileProductName = "Picked", FullPath = @"C:\Games\Picked\picked.exe" };
				try
				{
					SettingsManager.UserGames.Items.Add(played);
					SettingsManager.UserGames.Items.Add(picked);
					using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new System.Drawing.Point(-3000, -3000), ShowInTaskbar = false })
					using (var main = new MainControl { Dock = DockStyle.Fill })
					{
						form.Controls.Add(main);
						form.Show();
						main.InitGameToCustomizeComboBox();
						var combo = main.GameToCustomizeComboBox.ComboBox;
						combo.SelectedItem = picked;
						Assert.AreSame(picked, SettingsManager.CurrentGame, "The pick is not shown.");
						main.ShowActiveGame();
						StringAssert.EndsWith(ListText(combo, picked), "(Active)", "The game picked, and so emulated, is not marked.");
						SettingsManager.UpdateActiveGame(played);
						main.ShowActiveGame();
						StringAssert.EndsWith(ListText(combo, played), "(Active)", "The game emulated is not marked.");
						Assert.IsFalse(ListText(combo, picked).EndsWith("(Active)"), "The game no longer emulated is still marked.");
						Assert.AreSame(picked, combo.SelectedItem, "The list shows another game.");
						Assert.AreSame(picked, SettingsManager.CurrentGame, "Marking the game emulated picked another game.");
						Assert.AreSame(played, SettingsManager.ActiveGame, "Marking the game emulated changed the game emulated.");
					}
				}
				finally
				{
					SettingsManager.UpdateCurrentGame(oldShown);
					SettingsManager.UpdateActiveGame(oldActive);
					SettingsManager.UserGames.Items.Remove(played);
					SettingsManager.UserGames.Items.Remove(picked);
					Global.CloudClient = oldCloud;
				}
			});
		}

		/// <summary>An entry of a list as Windows holds it for the list to show, which the list writes only when told to.</summary>
		static string ListText(ComboBox combo, object item)
		{
			var index = combo.Items.IndexOf(item);
			var length = (int)SendMessage(combo.Handle, CB_GETLBTEXTLEN, (IntPtr)index, null);
			var text = new StringBuilder(Math.Max(0, length) + 1);
			SendMessage(combo.Handle, CB_GETLBTEXT, (IntPtr)index, text);
			return text.ToString();
		}

		const int CB_GETLBTEXT = 0x0148;
		const int CB_GETLBTEXTLEN = 0x0149;

		[DllImport("user32.dll", CharSet = CharSet.Unicode)]
		static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, StringBuilder lParam);

		[TestMethod, TestCategory("games")]
		[Description("A listed game that comes to the front is emulated, and the window goes on showing the game picked")]
		public void A_game_coming_to_the_front_leaves_the_game_shown()
		{
			var oldShown = SettingsManager.CurrentGame;
			var oldActive = SettingsManager.ActiveGame;
			// A program that runs a while without a window stands for a listed game in front; this process is x360ce itself.
			var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "PING.EXE"), "-n 30 127.0.0.1")
			{
				CreateNoWindow = true,
				UseShellExecute = false,
			};
			using (var front = Process.Start(start))
			{
				var played = Game(ForegroundWindowHook.GetProcessFileName(front));
				var picked = Game(@"C:\Games\Not running\picked.exe");
				try
				{
					Assert.IsFalse(string.IsNullOrEmpty(played.FullPath), "The program's file name cannot be read.");
					SettingsManager.UserGames.Items.Add(played);
					SettingsManager.UserGames.Items.Add(picked);
					SettingsManager.UpdateCurrentGame(picked);
					Global.SelectOpenGame(front);
					Assert.AreSame(played, SettingsManager.ActiveGame, "The game in front is not emulated.");
					Assert.AreSame(picked, SettingsManager.CurrentGame, "The game in front changed the game the window shows.");
				}
				finally
				{
					SettingsManager.UpdateCurrentGame(oldShown);
					SettingsManager.UpdateActiveGame(oldActive);
					SettingsManager.UserGames.Items.Remove(played);
					SettingsManager.UserGames.Items.Remove(picked);
					if (!front.HasExited)
						front.Kill();
				}
			}
		}

		[TestMethod, TestCategory("games"), TestCategory("critical")]
		[Description("Only processes named as a listed game are opened, and the same games are found running as by opening them all")]
		public void Only_processes_named_as_a_listed_game_are_opened()
		{
			var processes = Process.GetProcesses();
			try
			{
				var self = Process.GetCurrentProcess();
				var selfPath = ForegroundWindowHook.GetProcessFileName(self);
				if (string.IsNullOrEmpty(selfPath))
					Assert.Inconclusive("This process cannot read its own file name.");
				var games = new List<UserGame>
				{
					Game(selfPath),
					// Named as programs that run, in a folder they are not in: opened, and not found running.
					Game(@"C:\Games\svchost.exe"),
					Game(@"C:\Games\explorer.exe"),
				};
				for (var i = 0; i < 20; i++)
					games.Add(Game(@"C:\Games\Not running " + i + @"\game" + i + ".exe"));
				var names = new HashSet<string>(games.Select(x => Path.GetFileNameWithoutExtension(x.FullPath)), StringComparer.OrdinalIgnoreCase);
				var opened = new List<int>();
				Func<Process, string> open = p => { opened.Add(p.Id); return ForegroundWindowHook.GetProcessFileName(p); };
				var watch = Stopwatch.StartNew();
				var paths = Global.RunningGamePaths(games, processes, open);
				var listed = watch.Elapsed.TotalMilliseconds;
				var named = processes.Where(x => names.Contains(x.ProcessName)).Select(x => x.Id).ToArray();
				Console.WriteLine("{0} processes, {1} named as a listed game, {2} opened in {3:N1} ms.", processes.Length, named.Length, opened.Count, listed);
				CollectionAssert.AreEquivalent(named, opened, "Processes not named as a listed game were opened: " + opened.Count + " of " + processes.Length + ".");
				// Opening every process, as a change of the window in front used to.
				watch.Restart();
				var all = processes.Select(ForegroundWindowHook.GetProcessFileName).Distinct().ToArray();
				Console.WriteLine("Opening all {0} processes took {1:N1} ms.", processes.Length, watch.Elapsed.TotalMilliseconds);
				Func<string[], string[]> running = found => games.Where(g => found.Any(p => string.Equals(g.FullPath, p, StringComparison.OrdinalIgnoreCase)))
					.Select(g => g.FullPath).ToArray();
				CollectionAssert.AreEqual(running(all), running(paths), "Another set of games was found running.");
				CollectionAssert.AreEqual(new[] { selfPath }, running(paths), "Only this process runs of the listed games.");
				opened.Clear();
				Assert.AreEqual(0, Global.RunningGamePaths(new UserGame[0], processes, open).Length);
				Assert.AreEqual(0, opened.Count, "With no game listed besides x360ce, processes were opened.");
			}
			finally
			{
				foreach (var p in processes)
					p.Dispose();
			}
		}
	}
}

using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using JocysCom.ClassLibrary.Controls;

namespace x360ce.Tests
{
	/// <summary>
	/// The only place polling lives. Test bodies never sleep.
	/// </summary>
	public static class Ui
	{

		/// <summary>
		/// Runs <paramref name="action"/> on an interface thread of its own, and fails the test when it failed there, or when
		/// work that thread's message loop ran meanwhile failed.
		/// </summary>
		/// <remarks>
		/// Creating the page raises Load, which starts the driver-status query on a background
		/// thread. That thread asks for the interface scheduler a running application sets up in
		/// its main form, and without it the request throws where no test can catch it. Setting
		/// the same scheduler here is what the application does, and it makes the queued work a
		/// no-op instead of an unhandled exception.
		/// <para>
		/// Work the message loop runs, such as a window's Load raised as it is shown or work posted with
		/// <c>ControlsHelper.BeginInvoke</c>, raises its failure on that loop, not to the test's code. Unwatched, the
		/// framework shows its error dialog there, and the whole run waits on it until somebody closes it.
		/// </para>
		/// </remarks>
		/// <param name="action">The test's work.</param>
		/// <param name="what">What the work does, for the failure message, which reads "{what} failed on the interface thread".</param>
		public static void OnUiThread(Action action, string what = "The test's work")
		{
			Exception failure = null;
			var thread = new Thread(() =>
			{
				Exception pumpError = null;
				// One handler to a thread: a test that sets its own replaces this one.
				Application.ThreadException += (s, e) =>
				{
					if (pumpError == null)
						pumpError = e.Exception;
				};
				try
				{
					// The program’s message loop keeps this context. Here the first Application.DoEvents would take it away, and
					// what follows an await would change a page from another thread while the test looks at it.
					WindowsFormsSynchronizationContext.AutoInstall = false;
					SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
					// Each interface thread claims the helper for itself. The helper keeps the first
					// binding it is given, so without this a second test's Invoke waits on the first
					// test's thread, which has ended, and the test never finishes.
					ReleaseInvokeContext();
					ControlsHelper.InitInvokeContext();
					action();
					if (pumpError != null)
						throw new AssertFailedException(what + " failed on the interface thread: " + pumpError, pumpError);
				}
				catch (Exception ex) { failure = ex; }
			});
			thread.SetApartmentState(ApartmentState.STA);
			thread.Start();
			// Generous: the page hosts a rich text box that loads its help document on construction.
			if (!thread.Join(TimeSpan.FromSeconds(60)))
				Assert.Fail("The interface thread did not finish. It was here:" + Environment.NewLine + StackOf(thread));
			// What this PC cannot show is no failure.
			if (failure is AssertInconclusiveException)
				throw new AssertInconclusiveException(failure.Message, failure);
			// The whole chain, because the failure that matters is usually the innermost one:
			// a list change that fails inside the grid arrives wrapped twice.
			if (failure != null)
				throw new AssertFailedException(failure.ToString(), failure);
		}

		/// <summary>Where a thread that never came back is standing, so a hang names its cause.</summary>
		/// <remarks>
		/// Reading another thread's stack is only allowed while that thread is suspended, and both
		/// calls are marked obsolete because the thread may be holding a lock at that moment. Here
		/// the thread has already failed the test and is never resumed, so nothing waits on it.
		/// </remarks>
		static string StackOf(Thread thread)
		{
#pragma warning disable 618
			try
			{
				thread.Suspend();
				return new StackTrace(thread, true).ToString();
			}
			catch (Exception ex) { return "(stack unavailable: " + ex.Message + ")"; }
#pragma warning restore 618
		}

		/// <summary>
		/// Unbinds the control helper from whichever thread claimed it, so a test that marshals
		/// across threads can bind it to its own. The helper binds to the first thread that asks
		/// and keeps that binding for the life of the process.
		/// </summary>
		public static void ReleaseInvokeContext()
		{
			typeof(ControlsHelper)
				.GetProperty(nameof(ControlsHelper.MainTaskScheduler))
				.SetValue(null, null, null);
		}

		/// <summary>Repository root, found by walking up from the test assembly.</summary>
		/// <remarks>
		/// Several starting points are tried because the base directory of the application domain
		/// is not dependable: it becomes the test platform's own folder as soon as a referenced
		/// project brings a configuration file along, which has nothing to do with where the tests
		/// were built. The assembly's own path does not move.
		/// </remarks>
		public static DirectoryInfo RepoRoot
		{
			get
			{
				foreach (var start in StartingPoints())
				{
					var dir = string.IsNullOrEmpty(start) ? null : new DirectoryInfo(start);
					while (dir != null && !File.Exists(Path.Combine(dir.FullName, "x360ce.slnx")))
						dir = dir.Parent;
					if (dir != null)
						return dir;
				}
				throw new InvalidOperationException(
					"Repository root not found above any of: " + string.Join(", ", StartingPoints()));
			}
		}

		static string[] StartingPoints()
		{
			var assembly = typeof(Ui).Assembly;
			string fromCodeBase = null;
			try { fromCodeBase = Path.GetDirectoryName(new Uri(assembly.CodeBase).LocalPath); }
			catch (UriFormatException) { }
			return new[]
			{
				string.IsNullOrEmpty(assembly.Location) ? null : Path.GetDirectoryName(assembly.Location),
				fromCodeBase,
				AppDomain.CurrentDomain.BaseDirectory,
				Directory.GetCurrentDirectory(),
			}.Where(x => !string.IsNullOrEmpty(x)).ToArray();
		}

		/// <summary>
		/// Locate a built application to drive.
		/// </summary>
		/// <param name="appFolder">App.v3 or App.v4.</param>
		/// <returns>Path of the matching x360ce.exe, or null when none is built.</returns>
		/// <remarks>
		/// The build matching this test assembly's own configuration wins, and the most recently
		/// written build after that. Preferring Release unconditionally is what this used to do,
		/// and it meant a test run could drive a binary built days earlier while reporting success
		/// on source that had never been compiled.
		/// </remarks>
		public static string FindApp(string appFolder)
		{
			var bin = new DirectoryInfo(Path.Combine(RepoRoot.FullName, appFolder, "bin"));
			if (!bin.Exists)
				return null;
			var configuration = TestConfiguration;
			var exe = bin.GetDirectories()
				.SelectMany(d => d.GetFiles("x360ce.exe"))
				.OrderByDescending(f => f.Directory.Name.StartsWith(configuration, StringComparison.OrdinalIgnoreCase))
				.ThenByDescending(f => f.LastWriteTimeUtc)
				.FirstOrDefault();
			if (exe != null)
				Console.WriteLine("Driving " + exe.FullName + " (built " + exe.LastWriteTime + ")");
			return exe?.FullName;
		}

		/// <summary>Runs a PowerShell script of the repository, as a person or a workflow runs it, and returns its exit code.</summary>
		/// <param name="script">The script's path.</param>
		/// <param name="arguments">The command line after the script.</param>
		/// <param name="output">What it wrote, its errors after its output.</param>
		/// <remarks>PowerShell 7 when it is installed, as the workflows run; Windows PowerShell otherwise.</remarks>
		public static int RunScript(string script, string arguments, out string output)
		{
			var host = "pwsh";
			try { Process.Start(new ProcessStartInfo(host, "-v") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }).WaitForExit(); }
			catch (Exception) { host = "powershell"; }
			var info = new ProcessStartInfo(host, "-NoProfile -NonInteractive -File \"" + script + "\" " + arguments)
			{
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
			};
			using (var p = Process.Start(info))
			{
				output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
				p.WaitForExit();
				return p.ExitCode;
			}
		}

		/// <summary>Configuration this test assembly was built in, read from its own path.</summary>
		static string TestConfiguration
		{
			get
			{
				var location = typeof(Ui).Assembly.Location ?? "";
				return location.IndexOf(@"\bin\Release\", StringComparison.OrdinalIgnoreCase) >= 0
					? "Release" : "Debug";
			}
		}

		/// <summary>Poll until the probe returns a value, or fail with a useful message.</summary>
		public static T WaitFor<T>(Func<T> probe, TimeSpan timeout, string what) where T : class
		{
			var deadline = DateTime.UtcNow + timeout;
			while (DateTime.UtcNow < deadline)
			{
				T value = null;
				// A window can be mid-creation, which surfaces as a transient automation error.
				try { value = probe(); }
				catch (ElementNotAvailableException) { }
				if (value != null)
					return value;
				Thread.Sleep(100);
			}
			throw new TimeoutException($"Timed out after {timeout.TotalSeconds:N0}s waiting for {what}.");
		}

		/// <summary>Main window of the process, once it is present and has a title.</summary>
		public static AutomationElement WaitForMainWindow(Process p, TimeSpan timeout)
		{
			return WaitFor(() =>
			{
				p.Refresh();
				if (p.HasExited)
				{
					// x360ce allows one instance. A second launch hands off to the running one and
					// exits at once, which otherwise surfaces as an unexplained one-second failure.
					if (AnotherInstanceIsRunning(p))
						Assert.Inconclusive(
							"Another x360ce instance is already running, so this test could not drive its own. " +
							"Close it and run again.");
					throw new InvalidOperationException($"Process exited with code {p.ExitCode} before a window appeared.");
				}
				if (p.MainWindowHandle == IntPtr.Zero)
					return null;
				var element = AutomationElement.FromHandle(p.MainWindowHandle);
				if (string.IsNullOrEmpty(element?.Current.Name))
					return null;
				// The window appears first, and its tabs join it behind the words that say it is loading, until they are ready.
				if (element.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, nameof(x360ce.App.MainControl.MainTabControl))) == null)
					return null;
				return element.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, nameof(x360ce.App.MainForm.LoadingLabel))) == null ? element : null;
			}, timeout, "the main window");
		}

		/// <summary>
		/// The first element in the window whose name matches, found once. Walking the whole window
		/// on every reading is itself an expensive call into the interface thread, which lowers the
		/// very rate being read.
		/// </summary>
		public static AutomationElement FindByName(AutomationElement window, System.Text.RegularExpressions.Regex says)
		{
			var all = window.FindAll(TreeScope.Descendants, Condition.TrueCondition);
			foreach (AutomationElement element in all)
			{
				if (says.IsMatch(element.Current.Name ?? ""))
					return element;
			}
			return null;
		}

		/// <summary>The number the element's name shows in the pattern's first group, or -1 when it cannot be read just now.</summary>
		public static int ReadNumber(AutomationElement element, System.Text.RegularExpressions.Regex says)
		{
			try
			{
				var match = says.Match(element.Current.Name ?? "");
				return match.Success ? int.Parse(match.Groups[1].Value) : -1;
			}
			catch (ElementNotAvailableException)
			{
				return -1;
			}
		}

		/// <summary>Presses the control of that name inside the window, the way a click does.</summary>
		/// <returns>False when no control of that name is there to press.</returns>
		public static bool Press(AutomationElement window, string name)
		{
			var control = window.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, name));
			if (control == null || !control.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern))
				return false;
			((InvokePattern)pattern).Invoke();
			return true;
		}

		/// <summary>Closes every window of the program other than its main one, the way a person answers No.</summary>
		/// <remarks>
		/// A dialog the program opens with itself as owner sits under its main window, and one opened
		/// with no owner, like a message box from a native library, sits beside it, so both are looked for.
		/// </remarks>
		/// <returns>The names of the windows closed.</returns>
		public static string[] CloseDialogs(Process p, AutomationElement mainWindow)
		{
			var isWindow = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window);
			var dialogs = mainWindow.FindAll(TreeScope.Children, isWindow).Cast<AutomationElement>()
				.Concat(AutomationElement.RootElement.FindAll(TreeScope.Children, new AndCondition(isWindow,
					new PropertyCondition(AutomationElement.ProcessIdProperty, p.Id))).Cast<AutomationElement>())
				.Where(x => x.Current.NativeWindowHandle != mainWindow.Current.NativeWindowHandle)
				.ToArray();
			var closed = new List<string>();
			foreach (var dialog in dialogs)
			{
				try
				{
					if (dialog.TryGetCurrentPattern(WindowPattern.Pattern, out var pattern))
					{
						var name = dialog.Current.Name;
						((WindowPattern)pattern).Close();
						closed.Add(name);
					}
				}
				catch (ElementNotAvailableException)
				{
					// Already gone.
				}
			}
			return closed.ToArray();
		}

		/// <summary>Presses Fix on every row of version 3's Warnings window, the way a person answers it.</summary>
		/// <remarks>
		/// Version 3 builds its controller pages only once that list is empty. In a folder without the
		/// XInput library, a fresh build folder among them, the list holds one Critical row, and Fix,
		/// which creates the library, is the only way on: closing the window counts as Cancel and it
		/// opens again five seconds later, and Ignore All closes the program.
		/// </remarks>
		/// <returns>The names of the rows pressed.</returns>
		public static string[] FixWarnings(Process p, AutomationElement mainWindow)
		{
			var isWindow = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window);
			var pressed = new List<string>();
			try
			{
				var warnings = mainWindow.FindAll(TreeScope.Children, isWindow).Cast<AutomationElement>()
					.Where(x => (x.Current.Name ?? "").EndsWith(" - Warnings", StringComparison.Ordinal));
				foreach (var window in warnings)
				{
					var buttons = window.FindAll(TreeScope.Descendants,
						new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)).Cast<AutomationElement>()
						.Where(x => (x.Current.Name ?? "").StartsWith("Fix Row ", StringComparison.Ordinal));
					foreach (var button in buttons)
					{
						if (!button.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern))
							continue;
						pressed.Add(button.Current.Name);
						((InvokePattern)pattern).Invoke();
					}
				}
			}
			catch (ElementNotAvailableException)
			{
				// The window closed itself once its list emptied.
			}
			return pressed.ToArray();
		}

		/// <summary>How long the application is given to shut itself down.</summary>
		/// <remarks>
		/// Closing is not instant: the program unplugs the controllers it created before it goes.
		/// Killing it instead leaves them plugged in, and Windows holds them until it restarts. Only
		/// four places exist for controllers of that kind, so what one test leaves behind takes the
		/// places the next test needs - and that test sees a controller which never moves, or one that
		/// moves on its own, with nothing saying why. Five seconds was not enough to shut down, so the
		/// suite was killing the program on every run and poisoning the run after it.
		/// </remarks>
		const int ShutdownMs = 20000;

		/// <summary>Close the window if open, then make sure the process is gone, and that it did not crash on the way.</summary>
		public static void CloseApp(Process p)
		{
			var killed = false;
			var processId = 0;
			int? exitCode = null;
			if (p != null)
			{
				try
				{
					processId = p.Id;
					// Asked several times, with the window brought back into view and its handle read
					// again each time. This program hides itself in the tray, and a close sent to a window
					// that is no longer there does nothing and reports nothing. The test then killed it,
					// and the controllers it had plugged in stayed plugged in for every test after it.
					for (var attempt = 0; attempt < 4 && !p.HasExited; attempt++)
					{
						Restore(p);
						p.Refresh();
						p.CloseMainWindow();
						p.WaitForExit(ShutdownMs / 4);
					}
					if (!p.HasExited)
					{
						killed = true;
						p.Kill();
						p.WaitForExit(5000);
					}
					else
						exitCode = p.ExitCode;
				}
				catch (InvalidOperationException)
				{
					// Process already gone.
				}
				finally
				{
					p.Dispose();
				}
			}
			AssertNoLeftoverVirtualPads(killed);
			// A crash while closing shows nothing on screen: the window has gone either way.
			if (processId != 0)
				CrashLog.AssertExitedCleanly(processId, TestRun.Started, exitCode, "The program");
		}

		/// <summary>Fails when controllers the run just ended created are still plugged in.</summary>
		/// <remarks>
		/// Asked here, as each test that starts the program finishes, so a leak is reported against the
		/// test which caused it rather than against whichever test happened to run next and behaved
		/// strangely for reasons of its own.
		/// </remarks>
		/// <param name="killed">Whether the program had to be killed, which is how they are left.</param>
		public static void AssertNoLeftoverVirtualPads(bool killed)
		{
			// Windows takes a moment to take the controllers away after the program lets go of them,
			// so the question is asked again for a while. Asking once reports a leak that is merely
			// half a second of ordinary tidying up.
			var deadline = DateTime.UtcNow.AddSeconds(15);
			var pads = x360ce.App.DInput.VirtualDriverInstaller.GetLeftoverVirtualPads().Where(x => x.IsPresent).ToArray();
			while (pads.Length > 0 && DateTime.UtcNow < deadline)
			{
				Thread.Sleep(500);
				pads = x360ce.App.DInput.VirtualDriverInstaller.GetLeftoverVirtualPads().Where(x => x.IsPresent).ToArray();
			}
			if (pads.Length == 0)
				return;
			Assert.Fail(pads.Length + " virtual controllers are still plugged in after the "
				+ "application closed" + (killed ? ", which had to be killed" : string.Empty)
				+ ". They hold the four places XInput has, so the next run reads somebody else's "
				+ "controller or none at all. Remove them from the Issues page, then run again. "
				+ string.Join(", ", pads.Take(8).Select(x => x.DeviceId).ToArray()));
		}

		/// <summary>The text every injected fault carries, and nothing a real failure carries.</summary>
		public const string InjectedFaultMarker = "Injected fault:";

		/// <summary>Removes the reports left behind by faults a test raised on purpose.</summary>
		/// <remarks>
		/// An injected fault is written to the same folder as a real one, so a suite that leaves them
		/// behind has the status bar counting the tests' own faults as the person's, and offers them to
		/// be sent to support. Only files naming an injected fault are removed, so a real report is
		/// never thrown away.
		/// </remarks>
		/// <param name="exePath">The application the test started, which decides where it writes.</param>
		public static void RemoveInjectedFaultReports(string exePath)
		{
			foreach (var folder in ErrorFolders(exePath))
			{
				if (!Directory.Exists(folder))
					continue;
				foreach (var file in Directory.GetFiles(folder, "*.htm"))
					if (File.ReadAllText(file).Contains(InjectedFaultMarker))
						File.Delete(file);
			}
		}

		/// <summary>Beside the application when it is carried around, otherwise the settings folder of the run.</summary>
		public static IEnumerable<string> ErrorFolders(string exePath)
		{
			yield return Path.Combine(Path.GetDirectoryName(exePath), "x360ce", "Errors");
			yield return Path.Combine(TestRun.ProfileFolder, "Errors");
		}

		/// <summary>Minimise the main window, the way a user sends the application to the tray.</summary>
		public static void Minimize(Process p)
		{
			p.Refresh();
			Minimize(p.MainWindowHandle);
		}

		/// <summary>Minimise a window known by its handle, which stays its own while the window is hidden in the tray.</summary>
		public static void Minimize(IntPtr window)
		{
			NativeMethods.ShowWindow(window, NativeMethods.SW_MINIMIZE);
		}

		/// <summary>Whether a window is minimised, on the task bar or hidden in the tray.</summary>
		public static bool IsMinimized(IntPtr window)
		{
			return NativeMethods.IsIconic(window);
		}

		/// <summary>Asks a running copy of the program to show its window, with the call a second launch on its profile makes.</summary>
		/// <remarks>
		/// BroadcastSystemMessage, as a second launch sends it, reaches the window while it is hidden in the tray. A copy started
		/// with /Profile answers only the message named after its folder, as the program names it.
		/// A broadcast visits every window on the desktop and holds Windows' window manager while it does, about 20 ms with 800
		/// windows open, so broadcast many times a second it holds up every program on the desktop. A test that asks that often
		/// posts the same message to the window it asks.
		/// </remarks>
		/// <param name="instanceName">The name the copy is found by (<see cref="InstanceNameOf"/>); the copy on the tests' own profile when not given.</param>
		/// <param name="window">The window to post the message to; broadcast when not given.</param>
		public static void PostRestoreRequest(string instanceName = null, IntPtr window = default(IntPtr))
		{
			Exception error;
			var message = JocysCom.ClassLibrary.Win32.NativeMethods.RegisterWindowMessage(instanceName ?? x360ce.App.MainForm.InstanceName(TestRun.ProfileFolder), out error);
			if (window != IntPtr.Zero)
			{
				NativeMethods.PostMessage(window, message, new IntPtr(x360ce.App.MainForm.wParam_Restore), IntPtr.Zero);
				return;
			}
			var recipients = (int)JocysCom.ClassLibrary.Win32.BSM.BSM_APPLICATIONS;
			var flags = JocysCom.ClassLibrary.Win32.BSF.BSF_IGNORECURRENTTASK | JocysCom.ClassLibrary.Win32.BSF.BSF_POSTMESSAGE;
			JocysCom.ClassLibrary.Win32.NativeMethods.BroadcastSystemMessage((int)flags, ref recipients, message, x360ce.App.MainForm.wParam_Restore, 0, out error);
		}

		/// <summary>Bring the window back into view, from the task bar or from the tray.</summary>
		/// <remarks>
		/// Minimising this program puts it in the tray and takes its window away: the handle becomes
		/// nothing, so showing it does nothing, closing it returns false, and the only way left is to
		/// kill it - which strands every controller it had plugged in.
		///
		/// The way back is the program's own. Only one copy of it runs, so starting a second tells the
		/// first to show itself, and the second ends. That is the same route a person takes by starting
		/// it again from the desktop, rather than something invented for a test.
		/// </remarks>
		public static void Restore(Process p)
		{
			p.Refresh();
			if (p.MainWindowHandle != IntPtr.Zero)
			{
				NativeMethods.ShowWindow(p.MainWindowHandle, NativeMethods.SW_RESTORE);
				return;
			}
			if (p.HasExited)
				return;
			// The same message a second launch would send, sent directly. Launching a copy to send
			// it was a race: a copy that starts while the first is closing finds nobody to hand off
			// to, becomes a full instance, plugs its controllers in, and the teardown then finds
			// them left over and the process still running.
			PostRestoreRequest(InstanceNameOf(p));
			WaitFor(() =>
			{
				p.Refresh();
				return p.HasExited || p.MainWindowHandle != IntPtr.Zero ? "shown" : null;
			}, TimeSpan.FromSeconds(15), "the window to come back from the tray");
		}

		/// <summary>
		/// The name a running copy is found by, from the command line it was started with, as the program names its own: every
		/// test starts its copies on a profile of its own, and a copy answers only its profile's name. The tests' own profile's
		/// when the command line cannot be read.
		/// </summary>
		public static string InstanceNameOf(Process p)
		{
			var args = x360ce.App.Program.ArgumentsOf(p.Id);
			return args == null ? x360ce.App.MainForm.InstanceName(TestRun.ProfileFolder) : x360ce.App.MainForm.InstanceNameOf(args);
		}

		/// <summary>
		/// Clicks a control at a client point the way the mouse does: press and release, delivered
		/// as window messages, so the control's own mouse handling runs. Must run on the thread
		/// that owns the control.
		/// </summary>
		public static void Click(Control control, System.Drawing.Point at)
		{
			var lParam = new IntPtr((at.Y << 16) | (at.X & 0xFFFF));
			NativeMethods.SendMessage(control.Handle, NativeMethods.WM_LBUTTONDOWN, new IntPtr(NativeMethods.MK_LBUTTON), lParam);
			NativeMethods.SendMessage(control.Handle, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, lParam);
		}

		/// <summary>Moves the pointer over a control's client point, as a window message, so hover handling runs.</summary>
		public static void Hover(Control control, System.Drawing.Point at)
		{
			var lParam = new IntPtr((at.Y << 16) | (at.X & 0xFFFF));
			NativeMethods.SendMessage(control.Handle, NativeMethods.WM_MOUSEMOVE, IntPtr.Zero, lParam);
		}

		/// <summary>Takes the pointer off a control, as a window message, so the control's pointer-leaving handling runs.</summary>
		public static void Leave(Control control)
		{
			NativeMethods.SendMessage(control.Handle, NativeMethods.WM_MOUSELEAVE, IntPtr.Zero, IntPtr.Zero);
		}

		private static class NativeMethods
		{
			public const int SW_MINIMIZE = 6;
			public const int SW_RESTORE = 9;
			public const int WM_MOUSEMOVE = 0x0200;
			public const int WM_MOUSELEAVE = 0x02A3;
			public const int WM_LBUTTONDOWN = 0x0201;
			public const int WM_LBUTTONUP = 0x0202;
			public const int MK_LBUTTON = 0x0001;

			[System.Runtime.InteropServices.DllImport("user32.dll")]
			public static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

			[System.Runtime.InteropServices.DllImport("user32.dll")]
			public static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

			[System.Runtime.InteropServices.DllImport("user32.dll")]
			public static extern bool ShowWindow(IntPtr window, int command);

			[System.Runtime.InteropServices.DllImport("user32.dll")]
			public static extern bool IsIconic(IntPtr window);
		}

		/// <summary>True when an x360ce process other than this one is alive.</summary>
		private static bool AnotherInstanceIsRunning(Process launched)
		{
			return Process.GetProcessesByName("x360ce").Any(x => x.Id != launched.Id);
		}

		/// <summary>How many times <paramref name="part"/> appears in <paramref name="text"/>.</summary>
		public static int Count(string text, string part)
		{
			return text.Split(new[] { part }, StringSplitOptions.None).Length - 1;
		}

		/// <summary>The text from the first <paramref name="start"/> up to the next <paramref name="end"/> after it.</summary>
		/// <remarks>Fails the test, naming the marker, when either is not found, so a moved method is reported rather than read wrongly.</remarks>
		public static string Between(string text, string start, string end)
		{
			var from = text.IndexOf(start);
			Assert.IsTrue(from >= 0, start + " is no longer where this test looks for it.");
			var to = text.IndexOf(end, from);
			Assert.IsTrue(to > from, end + " no longer follows " + start + ".");
			return text.Substring(from, to - from);
		}

	}
}

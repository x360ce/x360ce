using JocysCom.ClassLibrary.IO;
using SharpDX.DirectInput;
using SharpDX.XInput;
using System;
using System.Threading;
using x360ce.App.Recording;

namespace x360ce.App.DInput
{
	public partial class DInputHelper : IDisposable
	{

		public DInputHelper()
		{
			CombinedXiConencted = new bool[4];
			CombinedXiStates = new State[4];
			VirtualErrors = new VirtualError[4];
			LiveXiControllers = new Controller[4];
			LiveXiConnected = new bool[4];
			LiveXiStates = new State[4];
			for (int i = 0; i < 4; i++)
			{
				CombinedXiStates[i] = new State();
				LiveXiControllers[i] = new Controller((UserIndex)i);
				LiveXiStates[i] = new State();
			}
			watch = new System.Diagnostics.Stopwatch();
			_ResetEvent = new ManualResetEvent(false);
			RawInput.DevicesChanged += RawInput_DevicesChanged;
		}

		#region Raw Input

		/// <summary>Reads the Raw Input game controllers on a thread of its own: the program's only Raw Input registration.</summary>
		/// <remarks>
		/// Started with the update thread the first time, and stopped when the helper is disposed, as the program closes.
		/// It is not stopped with the update thread, which stops for a reorder of the XInput places and while the error
		/// reports are open: the hub draws nothing, and a restart would read every device in the wrong slots until the
		/// device list found its twin again.
		/// While it does not run its device list is empty, so the device list shows every Raw Input device offline and
		/// DirectInput reads on as before.
		/// </remarks>
		public readonly Engine.RawInputHub RawInput = new Engine.RawInputHub();

		/// <summary>Why the Raw Input hub did not start the last time the update thread started, or null when it started.</summary>
		/// <remarks>A hub that did not start is tried again each time the update thread starts, which it does again after each stop, so the failure is logged the first time only. Read without a lock: one reference.</remarks>
		public Exception RawInputError { get { return _rawInputError; } }
		volatile Exception _rawInputError;
		bool _rawInputErrorLogged;

		/// <summary>A Raw Input game controller arrived or left: the device list is read again, as for a DirectInput device.</summary>
		/// <remarks>Raised on the hub thread, which reads no reports while it runs, so it only raises the flag the update thread reads once a pass.</remarks>
		void RawInput_DevicesChanged(object sender, EventArgs e)
		{
			UpdateDevicesEnabled = true;
		}

		/// <summary>Starts the Raw Input hub, unless it runs. A hub that does not start is recorded in <see cref="RawInputError"/>, and the program reads through DirectInput alone.</summary>
		void StartRawInputHub()
		{
			try
			{
				StartRawInput();
				_rawInputError = null;
			}
			catch (Exception ex)
			{
				// Whatever stopped the hub's thread from registering: Windows refusing the window or the registration.
				_rawInputError = ex;
				if (_rawInputErrorLogged)
					return;
				_rawInputErrorLogged = true;
				JocysCom.ClassLibrary.Runtime.LogHelper.Current.WriteException(ex);
			}
		}

		/// <summary>Starts <see cref="RawInput"/>; throws what its start throws.</summary>
		/// <remarks>Virtual so a test can stand in a hub that Windows refuses, which cannot be arranged from outside.</remarks>
		protected virtual void StartRawInput()
		{
			RawInput.Start();
		}

		/// <summary>Stops the Raw Input hub, as the helper is disposed.</summary>
		/// <remarks>The stop waits for the hub thread, which never waits for this one: its only handler raises a flag. It is never called on the hub thread.</remarks>
		void StopRawInputHub()
		{
			try
			{
				RawInput.Stop();
			}
			catch (System.ComponentModel.Win32Exception ex)
			{
				// Windows did not take the message that stops the hub. Its thread is a background one, and ends with the process.
				JocysCom.ClassLibrary.Runtime.LogHelper.Current.WriteException(ex);
			}
		}

		#endregion

		// Where current DInput device state is stored:
		//
		//    UserDevice.Device - DirectInput Device (Joystick)
		//    UserDevice.State - DirectInput Device (JoystickState)
		//
		// Process 1
		// limited to [125, 250, 500, 1000, 4000Hz]
		// PassLock
		// {
		//    Acquire:
		//    DiDevices - when device is detected.
		//	  DiCapabilities - when device is detected.
		//	  JoStates - from mapped devices.
		//	  DiStates - from converted JoStates.
		//	  XiStates - from converted DiStates
		// }
		//
		// Process 2: the window's interface timer, 10 a second in front and 5 behind, only when not minimized.
		// It draws from the states when PassCount has moved, copies a pass's states while PassStarted says none is
		// under way, and takes no lock the input thread takes.

		public event EventHandler<DInputEventArgs> DevicesUpdated;
		/// <summary>Raised with an error when XInput does not answer: a display read not answered in time, or the controllers not let go of in time.</summary>
		public event EventHandler<DInputEventArgs> StatesRetrieved;
		public event EventHandler<DInputEventArgs> XInputReloaded;

		/// <summary>Set to end the wait between passes at once, when the thread is asked to stop.</summary>
		ManualResetEvent _ResetEvent;
		ThreadStart _ThreadStart;
		Thread _Thread;
		// Written by the interface thread and read by the update thread.
		volatile bool _AllowThreadToRun;
		object timerLock = new object();

		// Suspended is used during re-loading of XInput library.
		public volatile bool Suspended;

		/// <summary>Held for each pass of the loop, so what a pass is using is not let go of half way through it.</summary>
		internal readonly object PassLock = new object();

		/// <summary>The places taken, one bit each, when each controller, or a temporary one made for it, was last put somewhere other than where it had to go, or given none; -1 while it is not held back.</summary>
		/// <remarks>
		/// While the places are the same, the plug worker makes nothing for that pad. Kept until a controller is made in its
		/// own place, the places differ, or <see cref="ForgetBusHealth"/> forgets it with the rest of what the bus did: when
		/// the game leaves virtual emulation, and after a Repair, Remove or Auto-Order. Whatever the attempts in between came
		/// to, so XInput not answering once does not let it go. Written by the plug worker; by the reorder runner and
		/// <see cref="ResumeAfterDeviceRemoval"/> while the input thread is stopped and no plug is under way; and by the input
		/// thread while no plug is under way. Read by <see cref="BeginPlug"/> on the input thread, which starts a plug only
		/// once the last one has been taken in.
		/// </remarks>
		internal readonly int[] _misplacedWith = { -1, -1, -1, -1 };

		/// <summary>The <see cref="XInputPlaces.Generation"/> each pad's controller last found no place for it at, or -1.</summary>
		/// <remarks>Not asked about again until that moves: asking opens every controller on the machine for the same answer.</remarks>
		internal readonly int[] _heldAtChange = { -1, -1, -1, -1 };

		/// <summary>What the attempt that held each controller back came to: PlaceWrong, PlaceNotGiven or NotAnswering.</summary>
		/// <remarks>Written with <see cref="_misplacedWith"/>, and meaningful only while it is set. Each held attempt repeats it.</remarks>
		internal readonly VirtualError[] _heldAs = new VirtualError[4];

		/// <summary>Whether each controller's last plug was held back by <see cref="_misplacedWith"/>, so it reached no bus.</summary>
		/// <remarks>Written by the plug worker before its plug finishes; read by the input thread when it takes the plug in.</remarks>
		internal readonly bool[] _heldBack = new bool[4];

		/// <summary>Whether each controller's last plug took its controller away: off the bus again, as it was not in its own place, or replaced by a new one while the bus keeps it.</summary>
		/// <remarks>
		/// Written by the plug worker before its plug finishes, and by the reorder runner's own call, which nothing reads:
		/// <see cref="ResumeAfterDeviceRemoval"/> drops every pad after it. Cleared when the next plug starts. Read by
		/// <see cref="PlugOutcome"/> when the plug is taken in, which then drops what the pad's game asked for meanwhile: the
		/// worker leaves that to the thread whose fields hold it.
		/// </remarks>
		readonly bool[] _takenAgain = new bool[4];

		/// <summary>What held this pad back until a controller comes or goes, or None while it is not held back.</summary>
		/// <param name="padIndex">The pad, 0 to 3.</param>
		/// <remarks>A pad held back is not tried again meanwhile. Read without a lock by the Issues tab: two whole numbers.</remarks>
		public VirtualError HeldAs(int padIndex)
		{
			return _misplacedWith[padIndex] >= 0 ? _heldAs[padIndex] : VirtualError.None;
		}

		/// <summary>Where Windows last put the controller that held each pad back: its own, taken away again for not being in its own place, or a temporary one made for it; -1 for nowhere.</summary>
		public readonly int[] MisplacedIn = { -1, -1, -1, -1 };

		/// <summary>Whether this controller tab is to have a virtual controller.</summary>
		/// <remarks>
		/// The master switch is on, the game uses virtual emulation, and the tab is enabled for it. Tested
		/// by bit rather than with HasFlag, which boxes both values, and this runs on every pass.
		/// </remarks>
		public static bool WantsVirtual(Engine.Data.UserGame game, uint pad)
		{
			return SettingsManager.Options.XInputEnabled && game != null
				&& (game.EmulationType & (int)Engine.EmulationType.Virtual) != 0
				&& ((Engine.MapToMask)game.EnableMask & AppHelper.GetMapFlag((Engine.MapTo)pad)) != 0;
		}

		/// <summary>The places taken, one bit each, for telling whether they have changed.</summary>
		static int PlacesMask(bool[] places)
		{
			var mask = 0;
			for (var i = 0; i < places.Length; i++)
				if (places[i])
					mask |= 1 << i;
			return mask;
		}

		/// <summary>Stops everything in this program that holds a controller open, so Windows can switch a real one off.</summary>
		/// <remarks>
		/// Windows cannot cleanly switch off a controller that anything holds open, and this program holds
		/// all of them: its own virtual controllers, both XInput libraries, and a DirectInput device for
		/// every controller it reads. The pass under way and a plug under way finish first, then all of it is let go
		/// of, and <see cref="ResumeAfterDeviceRemoval"/> picks it up again: the loop opens a device for every
		/// controller that has none, and loads XInput when it is not loaded.
		/// </remarks>
		/// <returns>
		/// False when something did not let go in the time given. Every wait here has a limit: a program
		/// stuck waiting would leave real controllers switched off with nothing saying why.
		/// </returns>
		public bool StopForReorder(TimeSpan limit)
		{
			// Once the pass and any plug have finished, only a display read can hold the XInput library, and a healthy
			// one lets go in microseconds. Past the time XInput has to answer it is not answering, and feeding the
			// controllers is not held up for the rest of the limit.
			if (!ReleaseForDeviceRemoval(limit, TimeSpan.FromMilliseconds(XiAnswerMs)))
				return false;
			if (!Monitor.TryEnter(SettingsManager.UserDevices.SyncRoot, limit))
				return false;
			try
			{
				foreach (var ud in SettingsManager.UserDevices.Items)
				{
					var device = ud.Device;
					if (device == null)
						continue;
					ud.Device = null;
					device.Dispose();
				}
			}
			finally
			{
				Monitor.Exit(SettingsManager.UserDevices.SyncRoot);
			}
			return SystemXInput.Release(limit);
		}

		public void Start()
		{
			lock (timerLock)
			{
				if (_AllowThreadToRun)
					return;
				watch.Restart();
				// The count starts again with the clock; left over from the previous run, it
				// silenced the rate for as long as that run had lasted.
				passRate.Reset();
				// So does the time of the last display read, which held the reads back for as long, the recording's among them.
				_lastDisplayRead = -DisplayReadIntervalMs;
				_ResetEvent.Reset();
				_AllowThreadToRun = true;
				RefreshAllAsync();
				StartRawInputHub();
			}
		}

		/// <summary>Stops the update thread.</summary>
		/// <returns>False when the thread was still running when this gave up waiting.</returns>
		public bool Stop()
		{
			lock (timerLock)
			{
				if (!_AllowThreadToRun)
					return true;
				_AllowThreadToRun = false;
				_ResetEvent.Set();
				// Wait for thread to stop. Use a timeout, because this runs on the interface
				// thread and the worker can be blocked inside a native DirectInput call.
				var thread = _Thread;
				if (thread != null && thread != Thread.CurrentThread && !thread.Join(TimeSpan.FromSeconds(2)))
				{
					// Record it, but not as a fault. The worker is a background thread which
					// stops on its own once the native call returns, and the runtime ends it at
					// exit. Stop() also runs before the error window, so reporting turned an
					// ordinary delay into an error report for the user.
					JocysCom.ClassLibrary.Runtime.LogHelper.Current.WriteLog(
						"DirectInput update thread did not stop within 2 seconds.",
						System.Diagnostics.TraceLevel.Warning);
					return false;
				}
				return true;
			}
		}

		/// <summary>What the virtual bus last said about each of the four places.</summary>
		/// <remarks>
		/// Kept because it used to be thrown away. A controller that could not be made left the light
		/// showing whatever it showed before, no message anywhere, and nothing to look at: the person
		/// is told the emulator is on and the game receives nothing.
		/// </remarks>
		public VirtualError[] VirtualErrors;

		/// <summary>Whether the wait between passes is timed by a high-resolution timer, for the engine log.</summary>
		bool _pacerHighResolution;

		/// <summary>Waits since the last frequency sample that ended over half an interval late, and the most any ended late by, in timestamp ticks.</summary>
		int _lateWaits;
		long _longestLate;

		/// <summary>
		/// Method which will create separate thread which will do all DInput and XInput updates.
		/// </summary>
		void RefreshAllAsync()
		{
			_ThreadStart = new ThreadStart(ThreadAction);
			_Thread = new Thread(_ThreadStart);
			// This thread will run function which will update BindingList, which will use synchronous Invoke() on main form running on main thread.
			// It can freeze, because Main thread is not getting attention to process Invoke() (because attention is on this thread)
			// and this thread is frozen because it is waiting for Invoke() to finish.
			_Thread.IsBackground = true;
			_Thread.Start();
		}

		/// <summary>The kind of exception the last failed pass threw, so a pass failing the same way is written once. Input thread only.</summary>
		Type _passFault;

		/// <summary>The class of the hidden window the engine holds DirectInput devices for.</summary>
		const string EngineWindowClass = "x360ce.Engine";

		/// <summary>The engine window's procedure, which leaves every message to Windows.</summary>
		/// <remarks>Static, so it lives as long as the window class that calls it.</remarks>
		static readonly Engine.RawInputNative.WndProc EngineWindowProcedure = Engine.RawInputNative.DefWindowProc;

		void ThreadAction()
		{
			// Set name of the thread.
			Thread.CurrentThread.Name = "RefreshAllThread";
			// DirectInput holds a device for a window of this program: a hidden top-level one, made on this thread, which
			// reads no messages. A plain Windows window made through Windows itself, of no Windows Forms class. A form made
			// here puts a Windows Forms context on this thread, and .NET then tells it of every change of the Windows settings
			// by waiting for this thread to read its messages: the interface thread waited for ever, at the first change of
			// colours, while this loop ran on. And Windows Forms shares one object per window class between the threads that
			// make its windows, so even its plain NativeWindow made here could break the interface's windows.
			DirectInput manager = null;
			var window = IntPtr.Zero;
			JocysCom.ClassLibrary.HiResPacer pacer = null;
			try
			{
				manager = new DirectInput();
				// Top-level, as DirectInput's SetCooperativeLevel requires; a tool window, never shown, so it has no taskbar button.
				window = Engine.RawInputNative.CreateHiddenWindow(EngineWindowClass, EngineWindowProcedure, "x360ce DirectInput",
					Engine.RawInputNative.WS_EX_TOOLWINDOW, Engine.RawInputNative.WS_POPUP, IntPtr.Zero);
				// This thread times its own passes rather than being woken through an event by a timer on
				// another thread. Such a timer falls a clock tick behind now and then and fires twice to
				// catch up, and the second lands on an event already set: about one pass in twenty is lost.
				pacer = new JocysCom.ClassLibrary.HiResPacer(_ResetEvent);
				_pacerHighResolution = pacer.UsesHighResolution;
				do
				{
					// Perform all updates if not suspended. Asked again inside the lock, so a pass that was
					// about to start when the loop was stopped does not start after all. Never waited for:
					// while something is stopping the loop, this pass is simply not run.
					if (!Suspended && Monitor.TryEnter(PassLock))
					{
						try
						{
							if (!Suspended)
							{
								RefreshAll(manager, window);
								// A pass that went through: the next failure is news.
								_passFault = null;
							}
						}
						catch (Exception ex)
						{
							// One failed update must not end the thread. Losing it stops all
							// device polling and virtual feeding while the window stays alive.
							// Written when it is news: a pass failing the same way a thousand times a second would fill
							// the log and the error reports.
							if (_passFault != ex.GetType())
							{
								_passFault = ex.GetType();
								JocysCom.ClassLibrary.Runtime.LogHelper.Current.WriteException(ex);
							}
						}
						finally
						{
							Monitor.Exit(PassLock);
						}
					}
					// Until the next pass is due, or the thread is asked to stop. A device test reads with no wait.
					var intervalUs = _testing != null ? 0 : (int)_Frequency;
					var late = pacer.WaitMicroseconds(intervalUs);
					if (late > _longestLate)
						_longestLate = late;
					if (late * 2000000L > System.Diagnostics.Stopwatch.Frequency * intervalUs)
						_lateWaits++;
				}
				// Loop until suspended.
				while (_AllowThreadToRun);
			}
			catch (Exception ex)
			{
				JocysCom.ClassLibrary.Runtime.LogHelper.Current.WriteException(ex);
			}
			finally
			{
				// Plugins hold what they opened (a socket, a device) until they are let go of.
				ReleasePluginReaders();
				// A script's controls are let go of with the engine.
				CloseScripts();
				// Native objects must be released even when the loop ended with an error.
				if (pacer != null)
					pacer.Dispose();
				if (window != IntPtr.Zero)
					Engine.RawInputNative.DestroyWindow(window);
				if (manager != null)
					manager.Dispose();
			}
		}

		/// <summary>How often the states the window shows are read back, in milliseconds: as often as it redraws them.</summary>
		const long DisplayReadIntervalMs = 100;

		/// <summary>How often a recording of the controller output reads them back, in milliseconds.</summary>
		const long RecordingReadIntervalMs = 16;

		long _lastDisplayRead;

		/// <summary>True when enough time has passed to read the states the window shows.</summary>
		/// <remarks>
		/// Only the reading is paced. Whether the XInput library is loaded is decided by the
		/// same answer elsewhere, and pacing that too made the program load and unload the
		/// library many times a second, which the status bar showed as a name flickering in
		/// and out of existence.
		/// </remarks>
		internal bool DueForDisplayRead()
		{
			var now = watch.ElapsedMilliseconds;
			var recording = Recording;
			var interval = recording != null && recording.Has(RecordParts.Output) ? RecordingReadIntervalMs : DisplayReadIntervalMs;
			if (now - _lastDisplayRead < interval)
				return false;
			_lastDisplayRead = now;
			return true;
		}

		/// <param name="window">The engine's hidden window, which DirectInput holds devices for.</param>
		internal void RefreshAll(DirectInput manager, IntPtr window)
		{
			// Marked before anything is written, so the window can tell a pass is under way.
			Interlocked.Exchange(ref _passStarted, _passCount + 1);
			var passStarted = StepMark();
			// The places the interface shows are read on a worker, only when something has
			// changed, and never waited for here.
			XInputPlaces.ReadWhenStale();
			var game = SettingsManager.ActiveGame;
			var testing = _testing;
			// Keyboards and mice are read only for the mapped rows of a game, and not while a device is under test.
			if (testing != null || game == null)
				StopKeyMouse();
			// A device test pauses the normal work and reads only its device.
			if (testing != null)
				TestPass(manager, window, testing);
			// If game is not selected.
			else if (game != null)
			{
				// Which rows each controller reads and where each device's force comes from, read once
				// for the whole pass. The interface replaces it whole when the mappings change.
				var routing = DeviceRouting.Current;
				var recording = Recording;
				// Note: Getting XInput states are not required in order to do emulation.
				// Get states only when form is maximized in order to reduce CPU usage. A recording of the controller
				// output reads them back whatever the window does, so it holds what games read beside what was sent.
				var getXInputStates = (SettingsManager.Options.GetXInputStates && MainForm.Current.FormEventsEnabled)
					|| (recording != null && recording.Has(RecordParts.Output));
				var mark = StepMark();
				// Best place to unload XInput DLL is at the start, because
				// UpdateDiStates(...) function will try to acquire new devices exclusively for force feedback information and control.
				CheckAndUnloadXInputLibrarry(game, getXInputStates);
				StepDone(0, ref mark);
				// Update information about connected devices.
				UpdateDiDevices(manager);
				StepDone(1, ref mark);
				// Update JoystickStates from devices.
				UpdateDiStates(manager, game, window, routing);
				// Counted with the reading, so the engine log keeps its steps.
				UpdateScriptStates(routing);
				StepDone(2, ref mark);
				// Update XInput states from Custom DirectInput states.
				UpdateXiStates(routing);
				StepDone(3, ref mark);
				// Combine XInput states of controllers.
				CombineXiStates(routing);
				StepDone(4, ref mark);
				// Update virtual devices from combined states.
				UpdateVirtualDevices(game);
				StepDone(5, ref mark);
				// Load XInput library before retrieving XInput states.
				CheckAndLoadXInputLibrary(game, getXInputStates);
				StepDone(6, ref mark);
				// Retrieve XInput states from XInput controllers.
				RetrieveXiStates(game, getXInputStates);
				StepDone(7, ref mark);
				// A recording that runs is handed what this pass made, once it is all made.
				if (recording != null)
					RecordPass(recording, routing, getXInputStates);
			}
			else
			{
				// No game: no device is read and no force is passed on. The devices the last game read are let go of, and
				// a force it passed on is stopped, once, on the first pass without it.
				var routing = DeviceRouting.Current;
				TakeRouting(routing);
				PassForcesThrough(routing, 0);
			}
			// Update pool frequency value every second.
			UpdateDelayFrequency();
			// Counted last, so the window draws a pass that has finished.
			Volatile.Write(ref _passCount, _passCount + 1);
			PassDone(passStarted);
		}

		/// <summary>
		/// Time since the update thread started, for pacing and timing the work within it.
		/// </summary>
		internal System.Diagnostics.Stopwatch watch;

		/// <summary>Counts passes, for the rate the status bar shows.</summary>
		readonly Engine.RateCounter passRate = new Engine.RateCounter();

		/// <summary>Passes a second, measured over the last second, and zero while the loop is stopped.</summary>
		/// <remarks>The counter keeps its last rate while no pass arrives, and a stopped loop must read as stopped.</remarks>
		public int CurrentUpdateFrequency { get { return Suspended ? 0 : passRate.Rate; } }

		/// <summary>Passes run since the helper was made, for the window to tell whether there is anything new to draw.</summary>
		/// <remarks>Written by the input thread only, once a pass; read by the window's timer. One field, no lock.</remarks>
		public int PassCount { get { return Volatile.Read(ref _passCount); } }
		int _passCount;

		/// <summary>The pass started last, counted as <see cref="PassCount"/> counts it once it has finished: one more than it while a pass is under way.</summary>
		/// <remarks>
		/// <para>
		/// Lets the window copy what one pass made without a lock. A pass writes the states in place, the arrays of a device's
		/// reading included, so a copy taken while one runs can hold two passes' values, or two halves of one value. A copy
		/// is all one pass when this equals <see cref="PassCount"/> before it is taken and is unchanged once it is taken.
		/// </para>
		/// <para>
		/// Written by the input thread only, first in a pass, and the pass is finished by <see cref="PassCount"/>. The pass
		/// waits for nothing and pays one interlocked write. What the window copies is written in a pass: a device's reading,
		/// what a script made of it, each row's conversion, the combined states and those read back from XInput. Two writes
		/// come from elsewhere and need no mark: the plug worker writes which XInput place a controller holds, one number read
		/// whole, and the input thread lets go of the scripts' states as it ends, after its last pass.
		/// </para>
		/// </remarks>
		public int PassStarted { get { return Volatile.Read(ref _passStarted); } }
		int _passStarted;

		/// <summary>How often a pass runs. The update thread reads it before every wait, so a change applies at once.</summary>
		/// <remarks>0, which no choice on the Options page gives, runs the passes back to back: the setting of <c>EngineLoadTest</c>.</remarks>
		public UpdateFrequency Frequency
		{
			get { return _Frequency; }
			set { _Frequency = value; }
		}
		volatile UpdateFrequency _Frequency = UpdateFrequency.ms1_1000Hz;

		/// <summary>Names of the steps of one update, in the order they run.</summary>
		static readonly string[] StepNames = {
			"UnloadXInput", "UpdateDiDevices", "UpdateDiStates", "UpdateXiStates",
			"CombineXiStates", "UpdateVirtualDevices", "LoadXInput", "RetrieveXiStates" };

		/// <summary>Time spent in each step since the last rate sample, in timestamp ticks.</summary>
		static readonly long[] StepTicks = new long[8];

		/// <summary>Time each step took in the pass being run, in timestamp ticks.</summary>
		static readonly long[] PassStepTicks = new long[8];

		/// <summary>Passes since the last rate sample that took longer than the timer interval.</summary>
		static int _slowPasses;

		/// <summary>The longest pass since the last rate sample, in timestamp ticks, and the step that took most of it.</summary>
		static long _longestPass;
		static int _longestPassStep = -1;

		/// <summary>When the last pass started, and the longest time between two pass starts since the last rate sample.</summary>
		static long _lastPassStart;
		static long _longestGap;

		/// <summary>The time to measure a step from when engine logging or a recording of the engine is on, or 0 when neither is.</summary>
		/// <remarks>
		/// The rate alone says the loop is slow without saying where. Timing each step says which
		/// one is holding it, which is the difference between reading a number and knowing what to
		/// change. A step is timed from the end of the one before, so the loop allocates nothing
		/// for it and costs one comparison per step when logging is off.
		/// </remarks>
		static long StepMark()
		{
			return string.IsNullOrEmpty(EngineLogPath) && !_timeSteps ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
		}

		/// <summary>Adds the time since <paramref name="mark"/> to the step, and starts the next step's time there.</summary>
		static void StepDone(int index, ref long mark)
		{
			if (mark == 0)
				return;
			var now = System.Diagnostics.Stopwatch.GetTimestamp();
			var took = now - mark;
			StepTicks[index] += took;
			PassStepTicks[index] = took;
			mark = now;
		}

		/// <summary>Counts a pass that ran past the interval, and keeps the longest one.</summary>
		/// <remarks>
		/// A pass that runs past the interval delays the next one, and one that runs past two drops
		/// a pass from the second. The count says how many passes did that, and the longest says
		/// whether a few long stalls or many small overruns are behind it. A long gap between two
		/// short passes is the wait ending late, which no change to the passes themselves can fix.
		/// </remarks>
		void PassDone(long started)
		{
			if (started == 0)
				return;
			if (_lastPassStart != 0 && started - _lastPassStart > _longestGap)
				_longestGap = started - _lastPassStart;
			_lastPassStart = started;
			var took = System.Diagnostics.Stopwatch.GetTimestamp() - started;
			if (took * 1000000L > System.Diagnostics.Stopwatch.Frequency * (long)_Frequency)
				_slowPasses++;
			if (took > _longestPass)
			{
				_longestPass = took;
				_longestPassStep = -1;
				for (int i = 0; i < PassStepTicks.Length; i++)
					if (PassStepTicks[i] > 0 && (_longestPassStep < 0 || PassStepTicks[i] > PassStepTicks[_longestPassStep]))
						_longestPassStep = i;
			}
			Array.Clear(PassStepTicks, 0, PassStepTicks.Length);
		}

		/// <summary>File the update rate is written to, one sample per second, or null.</summary>
		/// <remarks>
		/// Set X360CE_ENGINE_LOG to a file path to record how the engine actually runs. Reading
		/// the rate off the window one glance at a time says nothing: the number moves between
		/// full speed and almost nothing from one second to the next, so any single reading can
		/// be made to say whatever the reader hoped. A run of samples can be counted.
		/// Nothing is opened and nothing is written unless the variable is set.
		/// </remarks>
		static readonly string EngineLogPath = Environment.GetEnvironmentVariable("X360CE_ENGINE_LOG");

		/// <summary>Writes the engine's line for the second just measured to the engine log, and to a recording of the engine.</summary>
		void LogFrequency(long elapsedMilliseconds, long frequency)
		{
			var recording = Recording;
			var toRecording = recording != null && recording.Has(RecordParts.Engine);
			if (string.IsNullOrEmpty(EngineLogPath) && !toRecording)
				return;
			try
			{
				var line = new System.Text.StringBuilder();
				line.Append(elapsedMilliseconds).Append(',').Append(frequency);
				// How the wait between passes is timed, and how often it ended late, so a slow loop can be
				// told from a late timer: waits over half an interval late, and the most any was late by in microseconds.
				line.Append(",timer=").Append(_pacerHighResolution ? "hires" : "std");
				line.Append(",interval=").Append((int)_Frequency).Append("us");
				line.Append(",late=").Append(_lateWaits).Append('/').Append(_longestLate * 1000000L / System.Diagnostics.Stopwatch.Frequency);
				_lateWaits = 0;
				_longestLate = 0;
				line.Append(",res=").Append(JocysCom.ClassLibrary.HiResTimer.CurrentResolutionMs.ToString("0.0"));
				line.Append(",throttle=").Append(JocysCom.ClassLibrary.HiResTimer.PowerThrottlingState);
				// How long the worker took over the last device list read taken in this second, or nothing.
				line.Append(",read=").Append(System.Threading.Interlocked.Exchange(ref _deviceReadMs, 0));
				line.Append('(').Append(_deviceReadPhases).Append(')');
				// What each of the four emulated controllers is doing, so a missing one can be told from a slow loop.
				line.Append(",pads=");
				for (int i = 0; i < 4; i++)
				{
					if (i > 0)
						line.Append('/');
					var plugging = _plugging[i];
					line.Append(plugging != null && !plugging.IsCompleted ? "plugging" : FeedingState[i] == true ? "on" : FeedingState[i] == false ? "off" : "?");
					line.Append(':').Append(VirtualErrors[i]);
				}
				// What the window's XInput view is given: whether the library is loaded and read, and each
				// pad's place and whether that place answers as connected.
				line.Append(",xi=").Append(SharpDX.XInput.Controller.IsLoaded ? "loaded" : "unloaded")
					.Append(XiStatesRead ? "+read" : "+idle");
				for (int i = 0; i < 4; i++)
					line.Append('/').Append(XiPlaceForPad[i]).Append(LiveXiConnected[i] ? "c" : "-");
				// Raw Input devices read in the second, the reads that found a new state from the hub, and those that found
				// the device missing from it. A run that reads only DirectInput devices shows 0/0/0.
				line.Append(",rawinput=").Append(_rawInputReads).Append('/').Append(_rawInputFresh).Append('/').Append(_rawInputMissing);
				_rawInputReads = 0;
				_rawInputFresh = 0;
				_rawInputMissing = 0;
				// Passes that ran past the timer interval, and the longest pass in microseconds with the step that held it.
				line.Append(",slow=").Append(_slowPasses);
				line.Append(",longest=").Append(_longestPass * 1000000L / System.Diagnostics.Stopwatch.Frequency);
				line.Append('(').Append(_longestPassStep < 0 ? "-" : StepNames[_longestPassStep]).Append(')');
				line.Append(",gap=").Append(_longestGap * 1000000L / System.Diagnostics.Stopwatch.Frequency);
				_slowPasses = 0;
				_longestPass = 0;
				_longestPassStep = -1;
				_longestGap = 0;
				for (int i = 0; i < StepTicks.Length; i++)
				{
					// Milliseconds spent in this step during the second just measured.
					var ms = StepTicks[i] * 1000L / System.Diagnostics.Stopwatch.Frequency;
					line.Append(',').Append(StepNames[i]).Append('=').Append(ms);
					StepTicks[i] = 0;
				}
				if (toRecording)
					recording.EngineLine(line.ToString());
				if (!string.IsNullOrEmpty(EngineLogPath))
					System.IO.File.AppendAllText(EngineLogPath, line.ToString() + Environment.NewLine);
			}
			catch (System.IO.IOException) { }
			catch (UnauthorizedAccessException) { }
		}

		void UpdateDelayFrequency()
		{
			// If one second elapsed then...
			if (passRate.Tick())
				LogFrequency(watch.ElapsedMilliseconds, CurrentUpdateFrequency);
		}

		#region IDisposable

		bool IsDisposing;

		public void Dispose()
		{
			Dispose(true);
			GC.SuppressFinalize(this);
		}

		protected virtual void Dispose(bool disposing)
		{
			if (disposing)
			{
				// Do not dispose twice.
				if (IsDisposing)
					return;
				IsDisposing = true;
				_testing = null;
				var stopped = Stop();
				Program.StartupTrace.Mark("closing: engine stopped");
				// The update thread has gone, so nothing else touches the effects or the devices. Taken off, the effects give
				// each wheel its own centering back, and each device let go of gets its driver's own centering back, as it was
				// before the spring turned it off, so none is left without it once the program has closed.
				if (stopped)
				{
					var giving = new System.Collections.Generic.List<x360ce.Engine.Data.UserDevice>();
					lock (SettingsManager.UserDevices.SyncRoot)
						foreach (var ud in SettingsManager.UserDevices.Items)
						{
							if (ud.FFState != null)
								ud.FFState.StopDeviceForces();
							var device = ud.Device == null ? null : ud.Device.Joystick;
							if (device == null || !ud.AutoCenterSet)
								continue;
							Hold.RequestRelease(ud, IntPtr.Zero, null);
							giving.Add(ud);
						}
					// Given up on the hold worker, waited for a little: a driver that does not answer is left, and closing goes on.
					var giveUp = System.Diagnostics.Stopwatch.StartNew();
					while (giveUp.ElapsedMilliseconds < HoldWorker.CloseWaitMs && giving.Exists(x => x.HoldState != HoldWorker.Idle))
						System.Threading.Thread.Sleep(5);
					Hold.Stop();
				}
				// The pads this program rumbles by reports are stopped and their workers waited for briefly:
				// one left buzzing behind the closed program is one the person has to unplug. The lists are
				// copied first, so a worker taking its moment to say the stop holds no list up.
				foreach (var ud in SettingsManager.UserDevices.ItemsToArraySynchronized())
				{
					var rumble = ud.RumbleState;
					if (rumble != null)
					{
						ud.RumbleState = null;
						rumble.Stop(x360ce.Engine.DragonRiseRumble.StopWaitMs);
					}
				}
				// The hub outlives every stop of the update thread, and goes with the helper.
				StopRawInputHub();
				Program.StartupTrace.Mark("closing: Raw Input stopped");
				// The display reader waits between reads; told to end, it ends at its next wake.
				_displayReaderStop = true;
				_displayReadWake.Set();
				// Waited for, so the controller a plug under way makes is taken away with the rest.
				WaitForPlugging(TimeSpan.FromSeconds(8));
				Program.StartupTrace.Mark("closing: plugging done");
				Nefarius.ViGEm.Client.ViGEmClient.DisposeCurrent();
				Program.StartupTrace.Mark("closing: virtual controllers gone");
				// Only once the thread has actually gone. Waiting for it gives up after two
				// seconds, because it can be inside a native call that takes about a second to
				// return - reading every device does. Releasing the handle while it still runs
				// means the next thing it does with it throws, and the program ends on a fault
				// while closing. Left alone the handle costs nothing: the thread runs in the
				// background and both it and the handle go when the process does.
				if (stopped)
					_ResetEvent.Dispose();
			}
		}

		#endregion

	}
}

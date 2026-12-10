using SharpDX;
using SharpDX.DirectInput;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Threading;
using x360ce.App.Recording;
using x360ce.Engine.Data;

namespace x360ce.App.DInput
{
	/// <summary>Takes and gives up the hold on devices, on a thread of its own, so a driver that never answers holds up its own device and nothing else.</summary>
	/// <remarks>
	/// <para>
	/// Taking a device (unacquire, cooperative level, its own centering, acquire) and giving it up are calls into the
	/// device's driver, and one driver, a wheel's, was seen not to return from Acquire for 85 seconds. Made on the engine
	/// thread, such a call stops every controller for as long. So the engine makes none: it queues the change here
	/// (<see cref="Post"/>), reads nothing from that device until the worker is done (<see cref="UserDevice.HoldState"/>),
	/// and takes the result in on its own thread (<see cref="Take"/>), where a failure is handled as it always was.
	/// </para>
	/// <para>
	/// A change that runs longer than <see cref="StuckMs"/> marks its device stuck, and the engine replaces the worker
	/// (<see cref="Replace"/>): the thread in the driver is left to return when it can, and the devices queued behind it go
	/// to a new one. The engine takes nothing from a device that is out, and takes in a late answer when it comes.
	/// </para>
	/// <para>
	/// The queue and the moments a change ends or a release is asked for share one lock. Only the engine, on a routing
	/// change, and this thread, between two calls into a driver, take it, and neither holds it while calling a driver.
	/// </para>
	/// </remarks>
	internal sealed class HoldWorker
	{
		/// <summary>Nothing queued or running for the device.</summary>
		public const int Idle = 0;

		/// <summary>Waiting for the worker.</summary>
		public const int Queued = 1;

		/// <summary>The worker is in the device's driver.</summary>
		public const int Running = 2;

		/// <summary>Finished, and waiting for the engine to take the result in.</summary>
		public const int Done = 3;

		/// <summary>Hold the device exclusively, with its own centering set as asked.</summary>
		public const int Exclusive = 1;

		/// <summary>Hold the device for reading only, with its own centering as its driver had it.</summary>
		public const int NonExclusive = 2;

		/// <summary>Give the device up, with its own centering as its driver had it. Ends as idle: nothing takes it in.</summary>
		public const int Release = 3;

		/// <summary>Change the device's own centering while it stays held. Ends as done: <see cref="UserDevice.HoldTaken"/> says whether the driver took it.</summary>
		public const int LiveAutoCenter = 4;

		/// <summary>How long a change may run before its device is called stuck, in milliseconds.</summary>
		public const int StuckMs = 2000;

		/// <summary>How long closing waits for devices to be given up, in milliseconds.</summary>
		public const int CloseWaitMs = 2000;

		/// <summary>How long a change may run before a recording says so, in milliseconds. Nothing else is slow here.</summary>
		const int SlowMs = 250;

		/// <summary>One lock for every worker: a device may still be running on a worker that was replaced.</summary>
		static readonly object _gate = new object();

		readonly Queue<UserDevice> _queue = new Queue<UserDevice>();
		readonly AutoResetEvent _wake = new AutoResetEvent(false);
		readonly Action<UserDevice, int, IntPtr> _make;
		Thread _thread;
		bool _retired;
		IntPtr _window;
		ReportRecorder _recording;

		/// <summary>Makes a worker.</summary>
		/// <param name="make">Makes one change: the calls into the driver. Only a test passes one; the real calls are the default.</param>
		public HoldWorker(Action<UserDevice, int, IntPtr> make = null)
		{
			_make = make ?? Make;
		}

		/// <summary>Queues a hold change for a device that is idle. The device is out until the engine takes the change in.</summary>
		/// <param name="ud">The device. Its <see cref="UserDevice.HoldState"/> must be <see cref="Idle"/>.</param>
		/// <param name="kind"><see cref="Exclusive"/>, <see cref="NonExclusive"/> or <see cref="LiveAutoCenter"/>.</param>
		/// <param name="autoCenter">For <see cref="Exclusive"/>, the device's own centering to set, or null to leave it as the driver has it. For <see cref="LiveAutoCenter"/>, the one to set.</param>
		/// <param name="window">The window whose handle the cooperative level is set for.</param>
		/// <param name="recording">The running bug report recording, or null.</param>
		public void Post(UserDevice ud, int kind, bool? autoCenter, IntPtr window, ReportRecorder recording)
		{
			ud.HoldKind = kind;
			ud.HoldAutoCenter = autoCenter;
			ud.HoldDevice = ud.Device;
			ud.HoldFault = null;
			Enqueue(ud, window, recording);
		}

		/// <summary>Gives up a device the game stopped using: now when the worker is not busy with it, or as soon as its change under way ends.</summary>
		/// <param name="ud">The device.</param>
		/// <param name="window">The window the worker was last given.</param>
		/// <param name="recording">The running bug report recording, or null.</param>
		public void RequestRelease(UserDevice ud, IntPtr window, ReportRecorder recording)
		{
			lock (_gate)
			{
				var state = ud.HoldState;
				if (state == Queued || state == Running)
				{
					ud.HoldReleaseDue = true;
					return;
				}
				// A finished change nobody took in is no longer wanted.
				ud.HoldFault = null;
				ud.HoldStuck = false;
				ud.HoldKind = Release;
				ud.HoldAutoCenter = null;
				ud.HoldDevice = ud.Device;
				ud.HoldState = Queued;
				_queue.Enqueue(ud);
				Start(window, recording);
			}
			_wake.Set();
		}

		void Enqueue(UserDevice ud, IntPtr window, ReportRecorder recording)
		{
			lock (_gate)
			{
				ud.HoldState = Queued;
				_queue.Enqueue(ud);
				Start(window, recording);
			}
			_wake.Set();
		}

		/// <summary>Remembers what the next change needs, and starts the thread on the first.</summary>
		void Start(IntPtr window, ReportRecorder recording)
		{
			if (window != IntPtr.Zero)
				_window = window;
			if (recording != null)
				_recording = recording;
			if (_thread != null)
				return;
			_thread = new Thread(Run) { IsBackground = true, Name = "x360ce hold" };
			_thread.Start();
		}

		/// <summary>Takes the result of a finished change in: the device is the engine's again.</summary>
		/// <remarks>Throws the change's failure, as the call would have thrown it on the engine thread.</remarks>
		public static void Take(UserDevice ud)
		{
			var fault = ud.HoldFault;
			ud.HoldFault = null;
			ud.HoldStuck = false;
			ud.HoldState = Idle;
			if (fault != null)
				fault.Throw();
		}

		/// <summary>Whether the device is with the worker, and so is not to be asked anything. Marks it stuck when its driver has not answered for too long.</summary>
		/// <param name="ud">The device.</param>
		/// <param name="now">The <see cref="Environment.TickCount"/> of this pass.</param>
		/// <param name="stuck">True once, when the device just turned stuck.</param>
		public static bool IsOut(UserDevice ud, int now, out bool stuck)
		{
			stuck = false;
			var state = ud.HoldState;
			if (state == Idle || state == Done)
				return false;
			if (state == Running && !ud.HoldStuck && unchecked(now - ud.HoldStartedAt) > StuckMs)
			{
				ud.HoldStuck = true;
				stuck = true;
			}
			return true;
		}

		/// <summary>Ends this worker and hands what it had not started to a new one. The thread in a driver is left to return when it can.</summary>
		public HoldWorker Replace()
		{
			var next = new HoldWorker(_make);
			lock (_gate)
			{
				_retired = true;
				while (_queue.Count > 0)
					next.Requeue(_queue.Dequeue(), _window, _recording);
			}
			_wake.Set();
			return next;
		}

		void Requeue(UserDevice ud, IntPtr window, ReportRecorder recording)
		{
			lock (_gate)
			{
				_queue.Enqueue(ud);
				Start(window, recording);
			}
			_wake.Set();
		}

		/// <summary>Ends the thread once what is queued is done.</summary>
		public void Stop()
		{
			lock (_gate)
				_retired = true;
			_wake.Set();
		}

		void Run()
		{
			while (true)
			{
				UserDevice ud;
				lock (_gate)
				{
					if (_retired && _queue.Count == 0)
						return;
					ud = _queue.Count == 0 ? null : _queue.Dequeue();
				}
				if (ud == null)
				{
					_wake.WaitOne();
					continue;
				}
				Do(ud);
				// A worker replaced while in a driver ends when the driver lets it go.
				lock (_gate)
				{
					if (_retired)
						return;
				}
			}
		}

		void Do(UserDevice ud)
		{
			var window = _window;
			var recording = _recording;
			var kind = ud.HoldKind;
			var started = Stopwatch.GetTimestamp();
			ud.HoldStartedAt = Environment.TickCount;
			ud.HoldState = Running;
			while (true)
			{
				try
				{
					_make(ud, kind, window);
				}
				catch (Exception ex)
				{
					if (kind == Release)
						ReportReleaseFault(ud, ex);
					else
						ud.HoldFault = ExceptionDispatchInfo.Capture(ex);
				}
				lock (_gate)
				{
					// The game stopped using the device while it was held: it is let go of at once, and the engine takes in nothing.
					if (ud.HoldReleaseDue)
					{
						ud.HoldReleaseDue = false;
						ud.HoldFault = null;
						kind = Release;
						ud.HoldKind = Release;
						ud.HoldStartedAt = Environment.TickCount;
						continue;
					}
					ud.HoldState = kind == Release ? Idle : Done;
					if (kind == Release)
						ud.HoldStuck = false;
					break;
				}
			}
			var took = (int)((Stopwatch.GetTimestamp() - started) * 1000L / Stopwatch.Frequency);
			if (took >= SlowMs && recording != null)
				recording.Note("hold: " + ud.InstanceGuid + " " + (ud.HoldStep ?? "") + " took " + took + " ms");
		}

		/// <summary>The calls into the driver, in the order a hold has always made them.</summary>
		static void Make(UserDevice ud, int kind, IntPtr window)
		{
			var directInput = ud.HoldDevice;
			var device = directInput == null ? null : directInput.Joystick;
			if (device == null)
				return;
			if (kind == LiveAutoCenter)
			{
				ud.HoldStep = "AutoCenter (held)";
				ud.HoldTaken = DInputHelper.SetAutoCenter(ud, device, ud.HoldAutoCenter.Value);
			}
			else if (kind == Exclusive)
			{
				ud.AutoCenterPending = null;
				ud.HoldStep = "Unacquire (Exclusive)";
				device.Unacquire();
				directInput.KeepChanges();
				ud.HoldStep = "SetCooperativeLevel (Exclusive)";
				device.SetCooperativeLevel(window, CooperativeLevel.Background | CooperativeLevel.Exclusive);
				// Set here, with the device let go of, where every driver takes it.
				var autoCenter = ud.HoldAutoCenter;
				if (autoCenter.HasValue)
				{
					ud.HoldStep = "AutoCenter";
					DInputHelper.SetAutoCenter(ud, device, autoCenter.Value);
					ud.AutoCenter = autoCenter.Value;
				}
				ud.AutoCenterSet = autoCenter.HasValue;
				ud.HoldStep = "Acquire (Exclusive)";
				device.Acquire();
			}
			else if (kind == NonExclusive)
			{
				ud.HoldStep = "Unacquire (NonExclusive)";
				device.Unacquire();
				// Not held for force any more: the driver's own centering is back in charge.
				DInputHelper.RestoreAutoCenter(ud, device);
				directInput.KeepChanges();
				ud.HoldStep = "SetCooperativeLevel (NonExclusive)";
				device.SetCooperativeLevel(window, CooperativeLevel.Background | CooperativeLevel.NonExclusive);
				ud.HoldStep = "Acquire (NonExclusive)";
				device.Acquire();
			}
			else
			{
				ud.HoldStep = "Unacquire (Release)";
				device.Unacquire();
				DInputHelper.RestoreAutoCenter(ud, device);
			}
		}

		/// <summary>Reports a failure to give a device up, unless it is a device condition: nothing takes a released device in.</summary>
		static void ReportReleaseFault(UserDevice ud, Exception ex)
		{
			var dex = ex as SharpDXException;
			if (dex != null && DInputHelper.IsBenignDeviceResult(dex.ResultCode))
				return;
			var cx = new DInputException("ReleaseDroppedDevices Exception", ex);
			cx.Data.Add("FFInfo", ud.HoldStep + " // ud.IsExclusiveMode = " + ud.IsExclusiveMode);
			JocysCom.ClassLibrary.Runtime.LogHelper.Current.WriteException(cx);
		}
	}
}

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace x360ce.Engine
{
	/// <summary>Receives the reports of every Raw Input game controller on a thread of its own and keeps each one's newest state for the engine.</summary>
	/// <remarks>
	/// <para>
	/// Windows delivers a top-level collection's input to one window in a process, the one registered for it last, so
	/// the hub is the only code in the program that registers Raw Input. Its thread owns a message-only window,
	/// registered for joysticks (1:04), gamepads (1:05), multi-axis controllers (1:08) and the vendor pages of
	/// <see cref="RawInputDescription.Known"/> with RIDEV_INPUTSINK, which
	/// delivers input while another program is in front, and RIDEV_DEVNOTIFY, which reports each device arriving and
	/// leaving, those attached at registration included.
	/// </para>
	/// <para>
	/// Keyboards (1:06) and mice (1:02) are registered the same way, with RIDEV_INPUTSINK and RIDEV_DEVNOTIFY and no
	/// other flag, only while <see cref="SetKeyboardMouse"/> asks for them, and unregistered the moment it stops asking.
	/// Windows delivers a collection to one window of the process, and DirectInput registers these two for its own
	/// Keyboard and Mouse while it holds them, so while the hub reads keyboards and mice the program does not hold
	/// DirectInput's: the hub's total of every keyboard and of every mouse stands for them
	/// (<see cref="SystemKeyboardGuid"/>, <see cref="SystemMouseGuid"/>). Only which keys and buttons are down, and
	/// how far a mouse has moved, are kept. Input with no device behind it, which a program sends, is never read.
	/// </para>
	/// <para>
	/// The window is a plain Windows one, made through <see cref="RawInputNative.CreateHiddenWindow"/> and of no Windows
	/// Forms class, whose procedure is a static delegate kept for the life of the process. The procedure catches an
	/// exception thrown while a message is handled, so none unwinds through Windows, and the hub keeps it in
	/// <see cref="Error"/>. The loop is GetMessage and DispatchMessage, so the thread carries none of Application.Run's
	/// OLE, idle or Application.ThreadException handling.
	/// </para>
	/// <para>
	/// Threads: <see cref="Start"/> and <see cref="Stop"/> from any thread but the hub's. <see cref="TryCopyState"/>
	/// from one thread, the engine's. <see cref="SetLayout"/>, <see cref="Devices"/> and the diagnostics from any.
	/// <see cref="Add"/>, <see cref="Remove"/> and <see cref="ReadInput(byte[])"/> are the hub thread's own steps; while the
	/// hub is stopped, one other thread may stand in for it, as the tests do.
	/// </para>
	/// </remarks>
	public sealed class RawInputHub : IDisposable
	{
		const ushort GenericDesktopPage = 0x01;

		/// <summary>Joystick, gamepad and multi-axis controller: the top-level collections <see cref="RawInputDevice.GetGameControllers"/> lists.</summary>
		static readonly ushort[] Usages = { 0x04, 0x05, 0x08 };

		/// <summary>Posted by <see cref="Stop"/>: ends the loop.</summary>
		const int StopMessage = RawInputNative.WM_APP + 1;

		/// <summary>Posted by <see cref="SetLayout"/>: the hub thread takes each device's pending layout.</summary>
		const int LayoutMessage = RawInputNative.WM_APP + 2;

		/// <summary>Posted by <see cref="SetKeyboardMouse"/>: the hub thread registers or unregisters keyboards and mice.</summary>
		const int KeyMouseMessage = RawInputNative.WM_APP + 3;

		const ushort MouseUsage = 0x02;
		const ushort KeyboardUsage = 0x06;

		/// <summary>The flags keyboards and mice are registered with: input while another program is in front, and a note of each device arriving or leaving. Nothing that would take the input from the program it is meant for.</summary>
		public const uint KeyMouseFlags = RawInputNative.RIDEV_INPUTSINK | RawInputNative.RIDEV_DEVNOTIFY;

		/// <summary>The instance GUID DirectInput gives the system keyboard, which the hub's total of every keyboard answers to.</summary>
		public static readonly Guid SystemKeyboardGuid = new Guid("6f1d2b61-d5a0-11cf-bfc7-444553540000");

		/// <summary>The instance GUID DirectInput gives the system mouse, which the hub's total of every mouse answers to.</summary>
		public static readonly Guid SystemMouseGuid = new Guid("6f1d2b60-d5a0-11cf-bfc7-444553540000");

		/// <summary>Makes a hub whose state of every keyboard and every mouse is at rest.</summary>
		public RawInputHub()
		{
			keyMouse = new Dictionary<Guid, RawInputHubKeyMouse>
			{
				{ SystemKeyboardGuid, mergedKeyboard },
				{ SystemMouseGuid, mergedMouse },
			};
		}

		readonly object startLock = new object();
		Thread thread;
		IntPtr windowHandle;
		Exception error;
		Exception startFailure;

		/// <summary>Each RAWINPUT is copied here; it grows when a larger one arrives. Hub thread only.</summary>
		byte[] input = new byte[256];

		/// <summary>The devices by Raw Input handle, as <see cref="IntPtr.ToInt64"/>. Hub thread only.</summary>
		readonly Dictionary<long, RawInputHubDevice> byHandle = new Dictionary<long, RawInputHubDevice>();

		/// <summary>The devices by instance GUID. Replaced, never changed, by the hub thread when a device arrives or leaves.</summary>
		Dictionary<Guid, RawInputHubDevice> devices = new Dictionary<Guid, RawInputHubDevice>();

		/// <summary>The last layout <see cref="SetLayout"/> gave each device, by instance GUID, kept after the device leaves and while the hub is stopped.</summary>
		/// <remarks>Written by <see cref="SetLayout"/> on any thread and read by <see cref="Add"/> on the hub thread, under <see cref="knownLayoutsLock"/>; the engine never touches it.</remarks>
		readonly Dictionary<Guid, RawInputLayout> knownLayouts = new Dictionary<Guid, RawInputLayout>();
		readonly object knownLayoutsLock = new object();

		/// <summary>Set by <see cref="SetKeyboardMouse"/>: 1 while keyboards and mice are wanted.</summary>
		int keyMouseWanted;

		/// <summary>1 while the hub holds the registration of keyboards and mice. Written by the hub thread.</summary>
		int keyMouseRegistered;

		/// <summary>Windows refusing the registration of keyboards and mice; null when it did not.</summary>
		Exception keyMouseError;

		/// <summary>The keyboards and mice by Raw Input handle, as <see cref="IntPtr.ToInt64"/>. Hub thread only.</summary>
		readonly Dictionary<long, RawInputHubKeyMouse> byKeyMouseHandle = new Dictionary<long, RawInputHubKeyMouse>();

		/// <summary>Handles of keyboards and mice the hub does not read: virtual ones, or those Windows no longer knows. Hub thread only.</summary>
		readonly HashSet<long> ignoredKeyMouse = new HashSet<long>();

		/// <summary>The keyboards and mice by instance GUID, with the two totals. Replaced, never changed, by the hub thread.</summary>
		Dictionary<Guid, RawInputHubKeyMouse> keyMouse;

		readonly RawInputHubKeyMouse mergedKeyboard = new RawInputHubKeyMouse(null, true);
		readonly RawInputHubKeyMouse mergedMouse = new RawInputHubKeyMouse(null, false);

		/// <summary>The button slot of each key code. Replaced by <see cref="SetKeySlots"/>, read by the hub thread.</summary>
		int[] keySlots = RawInputHubKeyMouse.StandardKeySlots;

		/// <summary>The slots the keyboards show their keys in now. Hub thread only.</summary>
		int[] shownKeySlots = RawInputHubKeyMouse.StandardKeySlots;

		/// <summary>Raised on the hub thread after a device arrives or leaves.</summary>
		/// <remarks>
		/// A handler must return at once, scheduling its work rather than doing it: while it runs the hub reads no
		/// reports, and a handler that waits for a thread that is calling <see cref="Stop"/> never returns.
		/// </remarks>
		public event EventHandler DevicesChanged;

		/// <summary>The devices the hub reads, by <see cref="RawInputDevice.InstanceGuid"/>. Any thread.</summary>
		/// <remarks>A snapshot that never changes: an arrival or a removal makes a new one. Read it once and keep it for the whole of a look-up.</remarks>
		public IReadOnlyDictionary<Guid, RawInputHubDevice> Devices { get { return Volatile.Read(ref devices); } }

		/// <summary>The keyboards and mice the hub reads, and the totals of every keyboard and every mouse under <see cref="SystemKeyboardGuid"/> and <see cref="SystemMouseGuid"/>. Any thread.</summary>
		/// <remarks>A snapshot that never changes: an arrival or a removal makes a new one.</remarks>
		public IReadOnlyDictionary<Guid, RawInputHubKeyMouse> KeyMouseDevices { get { return Volatile.Read(ref keyMouse); } }

		/// <summary>True while the hub holds the registration of keyboards and mice, so no other holder of them in the program is in the way.</summary>
		public bool KeyMouseActive { get { return Volatile.Read(ref keyMouseRegistered) != 0; } }

		/// <summary>Why Windows refused the registration of keyboards and mice, or null.</summary>
		public Exception KeyMouseError { get { return Volatile.Read(ref keyMouseError); } }

		/// <summary>True while the hub thread runs.</summary>
		public bool IsRunning
		{
			get
			{
				var t = Volatile.Read(ref thread);
				return t != null && t.IsAlive;
			}
		}

		/// <summary>The hub's message-only window while it runs; zero otherwise.</summary>
		public IntPtr WindowHandle { get { return Volatile.Read(ref windowHandle); } }

		/// <summary>The last failure: Windows refusing the window or the registration, an exception thrown while handling a message, or the loop ending on an error. Null when there is none. <see cref="Start"/> clears it.</summary>
		public Exception Error { get { return Volatile.Read(ref error); } }

		#region Start and stop

		/// <summary>Starts the hub thread and returns once its window is registered for Raw Input. Does nothing while the hub runs.</summary>
		/// <exception cref="Win32Exception">Windows refused the window or the registration. The hub stays stopped, and <see cref="Error"/> holds the same exception.</exception>
		public void Start()
		{
			lock (startLock)
			{
				if (thread != null && thread.IsAlive)
					return;
				thread = null;
				Volatile.Write(ref error, null);
				startFailure = null;
				// Not disposed: the hub thread may still be inside Set when Wait returns.
				var ready = new ManualResetEventSlim(false);
				var t = new Thread(Run) { IsBackground = true, Name = "x360ce Raw Input" };
				t.Start(ready);
				ready.Wait();
				var failure = Volatile.Read(ref startFailure);
				if (failure != null)
				{
					t.Join();
					ExceptionDispatchInfo.Capture(failure).Throw();
				}
				Volatile.Write(ref thread, t);
			}
		}

		/// <summary>Stops the hub: unregisters, destroys the window, ends the loop, waits for the thread to end and disposes the devices. Does nothing while the hub is stopped, apart from disposing the devices a stand-in thread added.</summary>
		/// <exception cref="InvalidOperationException">Called on the hub thread, which cannot wait for itself.</exception>
		/// <exception cref="Win32Exception">Windows did not take the message that stops the hub; it keeps running.</exception>
		public void Stop()
		{
			lock (startLock)
			{
				var t = thread;
				if (t == null)
				{
					RemoveAll();
					return;
				}
				if (t == Thread.CurrentThread)
					throw new InvalidOperationException("The Raw Input hub cannot be stopped from its own thread.");
				var hwnd = Volatile.Read(ref windowHandle);
				if (hwnd != IntPtr.Zero && !RawInputNative.PostMessage(hwnd, StopMessage, IntPtr.Zero, IntPtr.Zero))
				{
					var code = Marshal.GetLastWin32Error();
					// A window gone by now belongs to a loop that has ended on its own, so there is a thread to wait for.
					if (Volatile.Read(ref windowHandle) != IntPtr.Zero)
						throw new Win32Exception(code);
				}
				t.Join();
				Volatile.Write(ref thread, null);
			}
		}

		public void Dispose()
		{
			Stop();
		}

		/// <summary>The hub thread: makes and registers the window, signals <see cref="Start"/>, then runs the loop until <see cref="Stop"/>.</summary>
		void Run(object state)
		{
			var ready = (ManualResetEventSlim)state;
			var window = IntPtr.Zero;
			var registered = false;
			threadHub = this;
			try
			{
				try
				{
					window = RawInputNative.CreateHiddenWindow(HubWindowClass, HubWindowProcedure, "x360ce Raw Input", 0, 0, RawInputNative.HWND_MESSAGE);
					if (!Register(window, RawInputNative.RIDEV_INPUTSINK | RawInputNative.RIDEV_DEVNOTIFY))
						throw new Win32Exception(Marshal.GetLastWin32Error());
					registered = true;
				}
				catch (Exception ex)
				{
					// The thread's boundary: Start throws it on the caller's thread, with this stack.
					Volatile.Write(ref error, ex);
					Volatile.Write(ref startFailure, ex);
					return;
				}
				Volatile.Write(ref windowHandle, window);
				ready.Set();
				ApplyKeyMouse();
				RawInputNative.MSG msg;
				int result;
				while ((result = RawInputNative.GetMessage(out msg, IntPtr.Zero, 0, 0)) > 0)
					RawInputNative.DispatchMessage(ref msg);
				if (result < 0)
					Volatile.Write(ref error, new Win32Exception(Marshal.GetLastWin32Error()));
			}
			finally
			{
				Volatile.Write(ref windowHandle, IntPtr.Zero);
				if (Volatile.Read(ref keyMouseRegistered) != 0)
				{
					RegisterKeyMouse(IntPtr.Zero, false);
					Volatile.Write(ref keyMouseRegistered, 0);
				}
				if (registered && !Register(IntPtr.Zero, RawInputNative.RIDEV_REMOVE))
					Volatile.Write(ref error, new Win32Exception(Marshal.GetLastWin32Error()));
				if (window != IntPtr.Zero)
					RawInputNative.DestroyWindow(window);
				threadHub = null;
				RemoveAll();
				ready.Set();
			}
		}

		/// <summary>Registers, or with <see cref="RawInputNative.RIDEV_REMOVE"/> and no window unregisters, the game controller usages.</summary>
		/// <remarks>
		/// A device of <see cref="RawInputDescription.Known"/> reports on its vendor's page, whose usage Windows will not
		/// take alone, so the page is registered whole; what the other collections on it send is ignored, as input from
		/// any device the hub does not read is.
		/// </remarks>
		static bool Register(IntPtr hwnd, uint flags)
		{
			var list = new List<RawInputNative.RAWINPUTDEVICE>();
			foreach (var usage in Usages)
				list.Add(new RawInputNative.RAWINPUTDEVICE { usUsagePage = GenericDesktopPage, usUsage = usage, dwFlags = flags, hwndTarget = hwnd });
			foreach (var description in RawInputDescription.Known)
				if (!list.Exists(x => x.usUsagePage == description.UsagePage))
					list.Add(new RawInputNative.RAWINPUTDEVICE { usUsagePage = (ushort)description.UsagePage, dwFlags = flags | RawInputNative.RIDEV_PAGEONLY, hwndTarget = hwnd });
			var array = list.ToArray();
			return RawInputNative.RegisterRawInputDevices(array, (uint)array.Length, (uint)Marshal.SizeOf(typeof(RawInputNative.RAWINPUTDEVICE)));
		}

		/// <summary>Registers, or with <see cref="RawInputNative.RIDEV_REMOVE"/> and no window unregisters, keyboards and mice.</summary>
		static bool RegisterKeyMouse(IntPtr hwnd, bool on)
		{
			var flags = on ? KeyMouseFlags : RawInputNative.RIDEV_REMOVE;
			var target = on ? hwnd : IntPtr.Zero;
			var array = new[]
			{
				new RawInputNative.RAWINPUTDEVICE { usUsagePage = GenericDesktopPage, usUsage = KeyboardUsage, dwFlags = flags, hwndTarget = target },
				new RawInputNative.RAWINPUTDEVICE { usUsagePage = GenericDesktopPage, usUsage = MouseUsage, dwFlags = flags, hwndTarget = target },
			};
			return RawInputNative.RegisterRawInputDevices(array, (uint)array.Length, (uint)Marshal.SizeOf(typeof(RawInputNative.RAWINPUTDEVICE)));
		}

		/// <summary>The class of the hubs' message-only windows.</summary>
		const string HubWindowClass = "x360ce.RawInputHub";

		/// <summary>The hub windows' procedure. Static, so it lives as long as the window class that calls it.</summary>
		static readonly RawInputNative.WndProc HubWindowProcedure = HubWindowMessage;

		/// <summary>The hub whose window this thread made: the hub thread's own, set before the window is made and cleared once it is destroyed.</summary>
		[ThreadStatic]
		static RawInputHub threadHub;

		/// <summary>Hands each message of a hub window to its hub, on the hub thread.</summary>
		/// <remarks>
		/// An exception thrown while a message is handled must not unwind through Windows' code that called this, so it
		/// is kept in <see cref="Error"/>, where the program sees it, and the loop reads on.
		/// </remarks>
		static IntPtr HubWindowMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam)
		{
			var hub = threadHub;
			if (hub != null)
			{
				try
				{
					if (hub.HandleMessage(msg, wParam, lParam))
						return IntPtr.Zero;
				}
				catch (Exception ex)
				{
					Volatile.Write(ref hub.error, ex);
				}
			}
			// WM_INPUT needs DefWindowProc, which frees what Windows keeps for the input.
			return RawInputNative.DefWindowProc(hWnd, msg, wParam, lParam);
		}

		/// <summary>Handles one message of the hub's window. Hub thread only.</summary>
		/// <returns>True when the message is the hub's own and Windows is to do nothing more with it.</returns>
		bool HandleMessage(int msg, IntPtr wParam, IntPtr lParam)
		{
			switch (msg)
			{
				case RawInputNative.WM_INPUT:
					ReadInput(lParam);
					return false;
				case RawInputNative.WM_INPUT_DEVICE_CHANGE:
					if (wParam.ToInt64() == RawInputNative.GIDC_ARRIVAL)
						OnArrival(lParam);
					else if (wParam.ToInt64() == RawInputNative.GIDC_REMOVAL)
						OnRemoval(lParam);
					return false;
				case LayoutMessage:
					ApplyLayouts();
					return true;
				case KeyMouseMessage:
					ApplyKeyMouse();
					return true;
				case StopMessage:
					RawInputNative.PostQuitMessage(0);
					return true;
			}
			return false;
		}

		#endregion

		#region Hub thread

		/// <summary>Starts reading a device that arrived, when it is a HID game controller the hub does not read yet.</summary>
		void OnArrival(IntPtr handle)
		{
			if (byHandle.ContainsKey(handle.ToInt64()))
				return;
			if (Volatile.Read(ref keyMouseRegistered) != 0 && byKeyMouseHandle.ContainsKey(handle.ToInt64()))
				return;
			var device = RawInputDevice.FromHandle(handle);
			if (device == null)
			{
				var keyMouseDevice = Volatile.Read(ref keyMouseRegistered) == 0 ? null : RawInputKeyMouse.FromHandle(handle);
				if (keyMouseDevice == null)
					return;
				Add(keyMouseDevice);
			}
			else
			{
				Add(device);
			}
			DevicesChanged?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>Drops a device that left. Its handle is no longer valid, so nothing asks Windows about it.</summary>
		void OnRemoval(IntPtr handle)
		{
			if (Remove(handle) || RemoveKeyMouse(handle))
				DevicesChanged?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>Starts reading <paramref name="device"/>, at rest, with its controls where the last layout <see cref="SetLayout"/> gave it puts them, or where their usages put them when it had none. Hub thread only.</summary>
		/// <remarks>
		/// <para>
		/// A device that arrives again, after a reconnect or while the hub was stopped, reads by its last layout from its
		/// first report on, so it never reads in the wrong slots while the device list finds its twin again. A layout made
		/// for other controls (see <see cref="RawInputLayout.Fits"/>) is not used.
		/// </para>
		/// <para>
		/// The hub owns the device from here and disposes it. A device read under the same instance GUID, whose removal
		/// Windows did not report, or under the same handle is dropped first.
		/// </para>
		/// </remarks>
		public RawInputHubDevice Add(RawInputDevice device)
		{
			RawInputHubDevice old;
			if (devices.TryGetValue(device.InstanceGuid, out old))
				Remove(old.Device.Handle);
			Remove(device.Handle);
			RawInputLayout known;
			lock (knownLayoutsLock)
				knownLayouts.TryGetValue(device.InstanceGuid, out known);
			var entry = new RawInputHubDevice(device, known != null && known.Fits(device.Controls) ? known : null);
			byHandle[device.Handle.ToInt64()] = entry;
			var next = new Dictionary<Guid, RawInputHubDevice>(devices);
			next[device.InstanceGuid] = entry;
			Volatile.Write(ref devices, next);
			return entry;
		}

		/// <summary>Stops reading the device with <paramref name="handle"/> and disposes it. Hub thread only.</summary>
		/// <returns>False when the hub reads no device with that handle.</returns>
		public bool Remove(IntPtr handle)
		{
			var key = handle.ToInt64();
			RawInputHubDevice entry;
			if (!byHandle.TryGetValue(key, out entry))
				return false;
			byHandle.Remove(key);
			var next = new Dictionary<Guid, RawInputHubDevice>(devices);
			next.Remove(entry.Device.InstanceGuid);
			Volatile.Write(ref devices, next);
			entry.Device.Dispose();
			return true;
		}

		/// <summary>Stops reading every device and disposes them. The hub thread's, or a stand-in's while no hub thread runs.</summary>
		void RemoveAll()
		{
			Volatile.Write(ref devices, new Dictionary<Guid, RawInputHubDevice>());
			foreach (var entry in byHandle.Values)
				entry.Device.Dispose();
			byHandle.Clear();
			RemoveAllKeyMouse();
		}

		void ApplyLayouts()
		{
			foreach (var entry in byHandle.Values)
				entry.ApplyLayout();
			var slots = Volatile.Read(ref keySlots);
			if (ReferenceEquals(slots, shownKeySlots))
				return;
			shownKeySlots = slots;
			foreach (var entry in byKeyMouseHandle.Values)
				if (entry.IsKeyboard)
					entry.ShowKeys(slots);
			mergedKeyboard.ShowKeys(slots);
		}

		#region Keyboards and mice

		/// <summary>Registers or unregisters keyboards and mice as <see cref="SetKeyboardMouse"/> last asked. Hub thread only.</summary>
		void ApplyKeyMouse()
		{
			var want = Volatile.Read(ref keyMouseWanted) != 0;
			if (want == (Volatile.Read(ref keyMouseRegistered) != 0))
				return;
			if (want)
			{
				if (!RegisterKeyMouse(Volatile.Read(ref windowHandle), true))
				{
					Volatile.Write(ref keyMouseError, new Win32Exception(Marshal.GetLastWin32Error()));
					return;
				}
				Volatile.Write(ref keyMouseError, null);
				Volatile.Write(ref keyMouseRegistered, 1);
				foreach (var device in RawInputKeyMouse.GetAll())
					Add(device);
				DevicesChanged?.Invoke(this, EventArgs.Empty);
			}
			else
			{
				RegisterKeyMouse(IntPtr.Zero, false);
				Volatile.Write(ref keyMouseRegistered, 0);
				RemoveAllKeyMouse();
				DevicesChanged?.Invoke(this, EventArgs.Empty);
			}
		}

		/// <summary>Starts reading <paramref name="device"/>, with no key down and its mouse at rest. A device read under the same instance GUID, or the same handle, is dropped first. Hub thread only, or a stand-in's while no hub thread runs.</summary>
		public RawInputHubKeyMouse Add(RawInputKeyMouse device)
		{
			RawInputHubKeyMouse old;
			if (keyMouse.TryGetValue(device.InstanceGuid, out old) && old.Device != null)
				RemoveKeyMouse(old.Device.Handle);
			RemoveKeyMouse(device.Handle);
			var entry = new RawInputHubKeyMouse(device, device.IsKeyboard);
			if (device.IsKeyboard)
				entry.ShowKeys(Volatile.Read(ref keySlots));
			else
				entry.Publish();
			byKeyMouseHandle[device.Handle.ToInt64()] = entry;
			var next = new Dictionary<Guid, RawInputHubKeyMouse>(keyMouse);
			next[device.InstanceGuid] = entry;
			Volatile.Write(ref keyMouse, next);
			return entry;
		}

		/// <summary>Stops reading the keyboard or mouse with <paramref name="handle"/>. Hub thread only.</summary>
		/// <returns>False when the hub reads no keyboard or mouse with that handle.</returns>
		public bool RemoveKeyMouse(IntPtr handle)
		{
			var key = handle.ToInt64();
			RawInputHubKeyMouse entry;
			if (!byKeyMouseHandle.TryGetValue(key, out entry))
				return false;
			byKeyMouseHandle.Remove(key);
			var next = new Dictionary<Guid, RawInputHubKeyMouse>(keyMouse);
			next.Remove(entry.Device.InstanceGuid);
			Volatile.Write(ref keyMouse, next);
			// What the others still hold down is all that is down.
			FollowAll(entry.IsKeyboard);
			return true;
		}

		/// <summary>Stops reading every keyboard and mouse, lets go of every key and button of the totals, and forgets which handles it left out.</summary>
		void RemoveAllKeyMouse()
		{
			byKeyMouseHandle.Clear();
			ignoredKeyMouse.Clear();
			Volatile.Write(ref keyMouse, new Dictionary<Guid, RawInputHubKeyMouse>
			{
				{ SystemKeyboardGuid, mergedKeyboard },
				{ SystemMouseGuid, mergedMouse },
			});
			mergedKeyboard.Release();
			mergedMouse.Release();
		}

		/// <summary>Puts a total's keys or buttons where the keyboards or mice that are left hold them. Hub thread only.</summary>
		void FollowAll(bool keyboards)
		{
			var total = keyboards ? mergedKeyboard : mergedMouse;
			var slots = Volatile.Read(ref keySlots);
			if (keyboards)
				for (var code = 0; code < RawInputHubKeyMouse.KeyCodes; code++)
					total.SetKey(code, slots[code], AnyDown(true, code));
			else
				for (var button = 0; button < RawInputHubKeyMouse.MouseButtons; button++)
					total.SetButton(button, AnyDown(false, button));
			total.Publish();
		}

		/// <summary>Whether any keyboard holds a key down, or any mouse a button. Hub thread only.</summary>
		bool AnyDown(bool keyboards, int index)
		{
			foreach (var entry in byKeyMouseHandle.Values)
				if (entry.IsKeyboard == keyboards && (keyboards ? entry.IsDown(index) : entry.IsButtonDown(index)))
					return true;
			return false;
		}

		/// <summary>Reads input from a keyboard or mouse the hub reads, or one it has not met, into its state and the total's.</summary>
		/// <remarks>Input with no device behind it, as a program sends with SendInput, has the handle 0 and is never read.</remarks>
		int ReadKeyMouse(long handle, byte[] rawInput)
		{
			RawInputHubKeyMouse entry;
			if (!byKeyMouseHandle.TryGetValue(handle, out entry))
			{
				if (handle == 0 || Volatile.Read(ref keyMouseRegistered) == 0 || ignoredKeyMouse.Contains(handle))
					return 0;
				// A device whose arrival was not reported: asked about once, and left alone when it is not one to read.
				var device = RawInputKeyMouse.FromHandle(new IntPtr(handle));
				if (device == null)
				{
					ignoredKeyMouse.Add(handle);
					return 0;
				}
				entry = Add(device);
			}
			var read = entry.Read(rawInput, Volatile.Read(ref keySlots));
			if (read == 0)
				return 0;
			if (entry.IsKeyboard)
			{
				if (entry.ChangedKey >= 0)
				{
					var code = entry.ChangedKey;
					mergedKeyboard.SetKey(code, Volatile.Read(ref keySlots)[code], AnyDown(true, code));
					mergedKeyboard.Publish();
				}
			}
			else
			{
				if (entry.MovedX != 0 || entry.MovedY != 0 || entry.MovedWheel != 0)
					mergedMouse.Move(entry.MovedX, entry.MovedY, entry.MovedWheel);
				for (var button = 0; button < RawInputHubKeyMouse.MouseButtons; button++)
					mergedMouse.SetButton(button, AnyDown(false, button));
				mergedMouse.Publish();
			}
			return read;
		}

		#endregion

		/// <summary>Copies the RAWINPUT a WM_INPUT carries into the hub's buffer and reads it.</summary>
		void ReadInput(IntPtr rawInput)
		{
			var header = (uint)RawInputNative.RAWINPUTHEADER_Size;
			uint size = 0;
			if (RawInputNative.GetRawInputData(rawInput, RawInputNative.RID_INPUT, null, ref size, header) != 0 || size == 0)
				return;
			if (size > input.Length)
				input = new byte[size];
			size = (uint)input.Length;
			if (RawInputNative.GetRawInputData(rawInput, RawInputNative.RID_INPUT, input, ref size, header) == uint.MaxValue)
				return;
			ReadInput(input);
		}

		/// <summary>Reads one RAWINPUT into the state of the device it came from and hands that state to the engine. Hub thread only.</summary>
		/// <remarks>Input from a device the hub does not read is ignored. Makes nothing, takes no lock and throws nothing.</remarks>
		/// <param name="rawInput">A RAWINPUT as GetRawInputData copies it; the header's hDevice names the device.</param>
		/// <returns>The number of reports read.</returns>
		public int ReadInput(byte[] rawInput)
		{
			if (rawInput == null || rawInput.Length < RawInputNative.RAWINPUTHEADER_Size)
				return 0;
			// hDevice follows dwType and dwSize.
			var handle = IntPtr.Size == 8 ? BitConverter.ToInt64(rawInput, 8) : BitConverter.ToInt32(rawInput, 8);
			RawInputHubDevice entry;
			if (!byHandle.TryGetValue(handle, out entry))
				return ReadKeyMouse(handle, rawInput);
			return entry.Read(rawInput);
		}

		#endregion

		#region Any thread

		/// <summary>Asks for the controls of the device with <paramref name="instanceGuid"/> to go where <paramref name="layout"/> puts them. Any thread.</summary>
		/// <remarks>
		/// The hub thread takes the layout as soon as it handles the message this posts, and before the device's next
		/// report at the latest, and starts the device's state again at rest, unless the layout puts every control where
		/// it is already read. The layout is kept for the device: one that leaves and comes back starts with it again
		/// (see <see cref="Add"/>), and <see cref="DevicesChanged"/> says it came back.
		/// </remarks>
		/// <param name="layout">Made from the device's own <see cref="RawInputDevice.Controls"/>.</param>
		/// <returns>False when the hub reads no device with that GUID.</returns>
		public bool SetLayout(Guid instanceGuid, RawInputLayout layout)
		{
			lock (knownLayoutsLock)
				knownLayouts[instanceGuid] = layout;
			RawInputHubDevice entry;
			if (!Volatile.Read(ref devices).TryGetValue(instanceGuid, out entry))
				return false;
			entry.SetLayout(layout);
			var hwnd = Volatile.Read(ref windowHandle);
			if (hwnd != IntPtr.Zero)
				RawInputNative.PostMessage(hwnd, LayoutMessage, IntPtr.Zero, IntPtr.Zero);
			return true;
		}

		/// <summary>Asks for keyboards and mice to be read, or not. Any thread; never waits for the hub thread.</summary>
		/// <remarks>
		/// The hub thread registers 1:06 and 1:02 when it takes the message this posts, and unregisters them at once when it is
		/// asked to stop; the devices attached are read from then on. A hub that is not running registers them when it starts.
		/// <see cref="KeyMouseActive"/> says when the registration stands, or ends.
		/// </remarks>
		public void SetKeyboardMouse(bool on)
		{
			Volatile.Write(ref keyMouseWanted, on ? 1 : 0);
			var hwnd = Volatile.Read(ref windowHandle);
			if (hwnd != IntPtr.Zero)
				RawInputNative.PostMessage(hwnd, KeyMouseMessage, IntPtr.Zero, IntPtr.Zero);
		}

		/// <summary>Tells the hub which button slot DirectInput gives each key, so a keyboard read here shows its keys where DirectInput's Keyboard does. Any thread.</summary>
		/// <param name="slots">From <see cref="RawInputHubKeyMouse.SlotsOf"/>.</param>
		public void SetKeySlots(int[] slots)
		{
			Volatile.Write(ref keySlots, slots);
			var hwnd = Volatile.Read(ref windowHandle);
			if (hwnd != IntPtr.Zero)
				RawInputNative.PostMessage(hwnd, LayoutMessage, IntPtr.Zero, IntPtr.Zero);
		}

		/// <summary>Whether the hub reads a device, a game controller, a keyboard or a mouse, or one of the totals, under <paramref name="instanceGuid"/>. Any thread.</summary>
		public bool Contains(Guid instanceGuid)
		{
			return Volatile.Read(ref devices).ContainsKey(instanceGuid) || Volatile.Read(ref keyMouse).ContainsKey(instanceGuid);
		}

		/// <summary>Copies the newest state of the device with <paramref name="instanceGuid"/> into <paramref name="into"/>. One thread only, the engine's.</summary>
		/// <remarks>
		/// Makes nothing, takes no lock and never waits for the hub thread: one read of the device snapshot, one
		/// dictionary look-up, at most one index swap, and four array copies. A device no report has reached yet reads at
		/// rest, as DirectInput reads a control a device lacks.
		/// </remarks>
		/// <param name="fresh">True when the hub has published a state for the device since the last copy: a report, or a new layout.</param>
		/// <returns>False when the hub reads no device with that GUID, which leaves <paramref name="into"/> as it was.</returns>
		public bool TryCopyState(Guid instanceGuid, SourceState into, out bool fresh)
		{
			RawInputHubDevice entry;
			if (!Volatile.Read(ref devices).TryGetValue(instanceGuid, out entry))
			{
				RawInputHubKeyMouse keyMouseEntry;
				if (Volatile.Read(ref keyMouse).TryGetValue(instanceGuid, out keyMouseEntry))
				{
					fresh = keyMouseEntry.CopyState(into);
					return true;
				}
				fresh = false;
				return false;
			}
			fresh = entry.CopyState(into);
			return true;
		}

		#endregion
	}
}

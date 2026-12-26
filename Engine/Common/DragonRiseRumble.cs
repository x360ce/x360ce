using JocysCom.ClassLibrary.Win32;
using Microsoft.Win32.SafeHandles;
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using x360ce.Engine.Data;

namespace x360ce.Engine
{
	/// <summary>Drives the rumble motors of a DragonRise gamepad by the reports of its own protocol, which no DirectInput effect reaches.</summary>
	/// <remarks>
	/// <para>
	/// A DragonRise gamepad, known to Windows by vendor 0x0079 and product 0x0006 and sold under many names, has two
	/// rumble motors its DirectInput driver declares no force feedback for, so none of the effects this program builds
	/// on a device can reach them. Its motors are driven by vendor-specific output reports on the pad's HID interface,
	/// the same ones the Linux kernel's hid-dr driver sends, and that interface is not what DirectInput holds:
	/// </para>
	/// <para>
	/// start and update: 00 51 00 weak 00 strong 00 00, then 00 FA FE 00 00 00 00 00;
	/// stop: 00 F3 00 00 00 00 00 00.
	/// </para>
	/// <para>
	/// The leading 00 is the report identifier, part of the eight bytes the pad takes, and one report takes the pad
	/// about thirteen milliseconds to take, so they are sent from a thread of this class's own making: the engine hands
	/// the worker the force to play and goes on with its pass, and the worker keeps the newest force the game asked for,
	/// sends no update more often than once every <see cref="MinIntervalMs"/> milliseconds, sends a stop as soon as one
	/// is asked for whatever the interval, and tries again when the pad would not take a report.
	/// </para>
	/// <para>
	/// Nothing the worker does can hold up the engine: the force is handed over as one number, read and written without
	/// a lock, and the worker owns the interface handle, opening it and closing it and reading the pad's interface path
	/// again each time it opens, so a pad plugged in again is found under its new path. The worker says a stop before
	/// the first thing it plays, so a pad a run before it left buzzing is silenced, and it ends once the stop it was
	/// asked for is said: <see cref="Stop()"/> asks for one and does not wait, and the program's close waits the
	/// <see cref="StopWaitMs"/> the stop takes.
	/// </para>
	/// </remarks>
	public sealed class DragonRiseRumble
	{
		/// <summary>The vendor identifier of the pads this class drives: DragonRise, whose pads are sold under many names.</summary>
		public const int VendorId = 0x0079;

		/// <summary>The product identifier of the pads this class drives.</summary>
		public const int ProductId = 0x0006;

		/// <summary>The report that stops both motors, with the report identifier in front.</summary>
		public static readonly byte[] StopCommand = new byte[] { 0x00, 0xF3, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };

		/// <summary>The report that plays what the start report named, with the report identifier in front.</summary>
		public static readonly byte[] CommitCommand = new byte[] { 0x00, 0xFA, 0xFE, 0x00, 0x00, 0x00, 0x00, 0x00 };

		/// <summary>The least time between two non-zero reports. A stop is never held back.</summary>
		public const int MinIntervalMs = 20;

		/// <summary>How long the worker waits before trying again a report the pad would not take.</summary>
		public const int RetryMs = 25;

		/// <summary>How many times the worker tries to say the stop it was ended with, before the pad is taken as gone.</summary>
		public const int StopTries = 8;

		/// <summary>How long the program's close waits for a worker to say its stop and end.</summary>
		public const int StopWaitMs = 400;

		/// <summary>How long the worker waits when nothing is wanted of it, before looking again.</summary>
		const int IdleWaitMs = 100;

		/// <summary>Whether this program can rumble the device, by the identifiers Windows reports for it.</summary>
		/// <remarks>
		/// The identifiers and the interface path are read once the device list has found the device's interface, so a
		/// device whose identifiers are still nought, or whose interface was not found, is not one of these yet. The
		/// ids alone say what a pad is; the path says its motors can be reached at all.
		/// </remarks>
		public static bool Supports(UserDevice device)
		{
			return device != null
				&& device.DevVendorId == VendorId
				&& device.DevProductId == ProductId
				&& !string.IsNullOrEmpty(device.HidDevicePath);
		}

		/// <summary>The report that names the force of both motors, with the report identifier in front.</summary>
		/// <param name="strong">The drive of the strong motor, 0 to 255.</param>
		/// <param name="weak">The drive of the weak motor, 0 to 255.</param>
		public static byte[] StartCommand(byte strong, byte weak)
		{
			// The Linux driver's finding: a weak drive of 0x0A sends the strong motor near its top speed,
			// so the drive one step above it is sent in its place.
			if (weak == 0x0A)
				weak = 0x0B;
			return new byte[] { 0x00, 0x51, 0x00, weak, 0x00, strong, 0x00, 0x00 };
		}

		/// <summary>Whether the pad is due to be told <paramref name="key"/> at <paramref name="now"/>.</summary>
		/// <remarks>A stop is never held back, and neither is anything the clock turning over would delay.</remarks>
		/// <param name="now">The <see cref="Environment.TickCount"/> of the worker's look.</param>
		/// <param name="sentAt">The tick of the last report the pad took, or 0 before any.</param>
		/// <param name="key">The force to tell the pad: 0 to stop it, otherwise its two bytes.</param>
		public static bool Due(int now, int sentAt, int key)
		{
			var since = now - sentAt;
			return key == 0 || since < 0 || since >= MinIntervalMs;
		}

		/// <summary>The force the pad is sent, at the strengths and in the order the settings ask.</summary>
		/// <param name="large">The force the game asked of the large motor, 0 to 255.</param>
		/// <param name="small">The force the game asked of the small motor, 0 to 255.</param>
		/// <param name="largeScale">The strengths of the large motor, as <see cref="PadSetting.GetForceScale"/> gives them.</param>
		/// <param name="smallScale">The strengths of the small motor, as <see cref="PadSetting.GetForceScale"/> gives them.</param>
		/// <param name="swapMotors">Whether each motor's drive reaches the other one.</param>
		/// <param name="strong">The drive of the pad's strong motor, 0 to 255.</param>
		/// <param name="weak">The drive of the pad's weak motor, 0 to 255.</param>
		public static void Shape(byte large, byte small, int largeScale, int smallScale, bool swapMotors, out byte strong, out byte weak)
		{
			strong = PadSetting.ApplyForceScale(large, largeScale);
			weak = PadSetting.ApplyForceScale(small, smallScale);
			if (swapMotors)
			{
				var swapped = strong;
				strong = weak;
				weak = swapped;
			}
		}

		readonly UserDevice device;
		readonly Func<string, byte[], bool> send;
		readonly Thread worker;
		readonly AutoResetEvent wake = new AutoResetEvent(false);

		/// <summary>The force the game asked for last, as one number: the strong motor's byte above the weak one's, 0 to stop.</summary>
		int desired;

		/// <summary>Whether the worker was asked to stop the pad and end.</summary>
		bool detach;

		/// <summary>The last force the pad took, or -1 before any.</summary>
		int sent = -1;

		/// <summary>The tick of the report the pad took last.</summary>
		int sentAt;

		/// <summary>The interface handle the worker holds, or null while it has none. Worker thread only.</summary>
		SafeFileHandle handle;

		/// <summary>Drives the device's motors, sending each report with <paramref name="send"/> rather than the HID interface: the tests' stand-in.</summary>
		/// <param name="device">The device whose row names the interface and the force.</param>
		/// <param name="send">Sends one report on the path named; false when it was not taken.</param>
		public DragonRiseRumble(UserDevice device, Func<string, byte[], bool> send)
		{
			this.device = device;
			this.send = send ?? SendByHid;
			worker = new Thread(Run) { IsBackground = true, Name = "x360ce rumble" };
			worker.Start();
		}

		/// <summary>Drives the device's motors by reports on its HID interface.</summary>
		/// <param name="device">The device whose row names the interface and the force.</param>
		public DragonRiseRumble(UserDevice device)
			: this(device, null)
		{
		}

		/// <summary>Hands the worker the force to play, taking the newest one only. Engine thread.</summary>
		/// <remarks>
		/// Makes nothing, takes no lock and waits for nothing: one compare most of the time it is called, and one write
		/// and one wake when the force is new. The worker sends no update more often than the pad takes one.
		/// </remarks>
		/// <param name="strong">The drive of the strong motor, 0 to 255.</param>
		/// <param name="weak">The drive of the weak motor, 0 to 255.</param>
		/// <returns>True when the force was new to the worker.</returns>
		public bool Drive(byte strong, byte weak)
		{
			var key = (strong << 8) | weak;
			if (key == Volatile.Read(ref desired))
				return false;
			Volatile.Write(ref desired, key);
			wake.Set();
			return true;
		}

		/// <summary>Asks the pad to stop and the worker to end once it has said so. Not waited for; any thread.</summary>
		/// <remarks>
		/// The worker says the stop and ends by itself, however long the pad takes to take it, so the engine thread,
		/// which unticks a device or switches a tab, and the worker that releases a dropped device, never wait here.
		/// </remarks>
		public void Stop()
		{
			Volatile.Write(ref desired, 0);
			Volatile.Write(ref detach, true);
			wake.Set();
		}

		/// <summary>The same, waited for: used by the program's close, which must not leave a pad buzzing behind it.</summary>
		/// <param name="waitMs">How long to wait for the worker to say the stop and end.</param>
		/// <returns>False when the worker was still ending when the wait ran out.</returns>
		public bool Stop(int waitMs)
		{
			Stop();
			return worker.Join(waitMs);
		}

		/// <summary>Says what the game asked for, one report at a time, until the worker is ended. Worker thread.</summary>
		void Run()
		{
			// How many times the stop that ends the worker has been tried, so a pad that is gone does not keep it.
			var stopTries = 0;
			while (true)
			{
				var key = Volatile.Read(ref desired);
				var ended = Volatile.Read(ref detach);
				if (key == sent)
				{
					// Nothing new: the stop is said and the worker ends, or the wait starts over.
					if (ended)
						break;
					wake.WaitOne(IdleWaitMs);
					continue;
				}
				var now = Environment.TickCount;
				if (!Due(now, sentAt, key))
				{
					// The pad takes a report slowly and a game can ask faster: the newest force is sent when the
					// interval ends, or at once when the game changes its mind, a stop among it.
					wake.WaitOne(MinIntervalMs - (now - sentAt));
					continue;
				}
				if (Send(key))
				{
					sent = key;
					sentAt = Environment.TickCount;
					stopTries = 0;
					continue;
				}
				// The pad would not take the report, or its interface could not be opened. The handle is dropped so
				// the next try opens the interface again, which a pad plugged in again needs, and a stop the pad
				// will not take is given up on rather than keeping a worker that says nothing to nobody.
				if (ended && ++stopTries >= StopTries)
					break;
				wake.WaitOne(RetryMs);
			}
			CloseInterface();
		}

		/// <summary>Says one thing to the pad. Worker thread.</summary>
		/// <param name="key">The force to say: 0 to stop it, otherwise its two bytes.</param>
		bool Send(int key)
		{
			if (key == 0)
				return Send(StopCommand);
			return Send(StartCommand((byte)(key >> 8), (byte)key))
				&& Send(CommitCommand);
		}

		/// <summary>Sends one report on the interface the device's row names. Worker thread.</summary>
		/// <param name="report">The report, eight bytes with the report identifier in front.</param>
		bool Send(byte[] report)
		{
			// Read each time: a pad plugged in again comes back under a new interface path.
			var path = device.HidDevicePath;
			if (string.IsNullOrEmpty(path))
				return false;
			return send(path, report);
		}

		/// <summary>Sends one report over the HID interface the path names. Worker thread.</summary>
		/// <param name="path">The pad's interface path.</param>
		/// <param name="report">The report, eight bytes with the report identifier in front.</param>
		bool SendByHid(string path, byte[] report)
		{
			var held = handle;
			if (held == null)
			{
				held = OpenInterface(path);
				if (held == null)
					return false;
				handle = held;
			}
			if (HidD_SetOutputReport(held, report, report.Length))
				return true;
			// The interface goes with the pad: drop it, so the next try opens a new one.
			CloseInterface();
			return false;
		}

		/// <summary>Opens the pad's interface, which DirectInput does not hold. Worker thread.</summary>
		/// <param name="path">The pad's interface path.</param>
		/// <returns>The handle, or null when the interface would not open.</returns>
		static SafeFileHandle OpenInterface(string path)
		{
			// Generic read and write, which is what the HID class driver expects a client to ask for.
			var genericReadWrite = unchecked((FileAccess)0xC0000000);
			var opened = NativeMethods.CreateFile(path, genericReadWrite, FileShare.ReadWrite, IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero);
			if (opened.IsInvalid)
			{
				opened.Dispose();
				return null;
			}
			return opened;
		}

		/// <summary>Closes the interface the worker holds, if it holds one. Worker thread.</summary>
		void CloseInterface()
		{
			var held = handle;
			handle = null;
			if (held != null)
				held.Dispose();
		}

		[DllImport("hid.dll", SetLastError = true)]
		static extern bool HidD_SetOutputReport(SafeFileHandle hidDeviceObject, byte[] report, int reportLength);
	}
}

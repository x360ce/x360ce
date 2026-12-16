using SharpDX.XInput;
using System;
using System.Runtime.InteropServices;

namespace x360ce.App.VirtualPads
{
	/// <summary>One virtual Xbox 360 controller of ViGEmBus.</summary>
	/// <remarks>
	/// Talks to the driver itself, without its authors’ ViGEmClient.dll. The commands are those of BusShared.h in the
	/// <see href="https://github.com/nefarius/ViGEmClient">source of that library</see>, and the same in every version of
	/// the driver from 1.16 to 1.22, the last one.
	/// </remarks>
	public sealed unsafe class ViGEmBusPad : VirtualPad
	{
		/// <summary>What the driver is found by.</summary>
		internal static readonly Guid Driver = new Guid("96E42B22-F5E9-42F8-B043-ED0F932F014F");

		const uint PlugInCommand = 0x2AA004;
		const uint CheckVersionCommand = 0x2AA00C;
		const uint SendStateCommand = 0x2AA808;
		const uint WaitForVibrationCommand = 0x2AE804;

		const uint CommonVersion = 1;

		/// <summary>The highest serial number tried before giving up.</summary>
		const uint LastSerial = 1000;

		/// <summary>VIGEM_CHECK_VERSION.</summary>
		[StructLayout(LayoutKind.Sequential)]
		struct Question
		{
			public uint Size;
			public uint Version;
		}

		/// <summary>VIGEM_PLUGIN_TARGET.</summary>
		[StructLayout(LayoutKind.Sequential)]
		struct Target
		{
			public uint Size;
			public uint Serial;
			public uint Type;
			public ushort Vendor;
			public ushort Product;
		}

		/// <summary>XUSB_SUBMIT_REPORT.</summary>
		[StructLayout(LayoutKind.Sequential)]
		struct Report
		{
			public uint Size;
			public uint Serial;
			public Gamepad State;
		}

		/// <summary>XUSB_REQUEST_NOTIFICATION.</summary>
		[StructLayout(LayoutKind.Sequential)]
		struct Notification
		{
			public uint Size;
			public uint Serial;
			public byte LargeMotor;
			public byte SmallMotor;
			public byte Led;
		}

		/// <summary>The number the driver knows the controller by, which Windows puts at the end of its name.</summary>
		public uint Serial { get; private set; }

		/// <summary>Plugs the controller in, without waiting until Windows has set it up.</summary>
		/// <remarks>
		/// The driver can be asked to wait for that (VIGEM_WAIT_DEVICE_READY). But it gives up after a second, and Windows can
		/// take longer. So whoever plugs a controller in watches for its XInput place instead.
		/// </remarks>
		/// <returns>Windows’ error, or 0.</returns>
		internal int Plug()
		{
			var error = Open(Driver);
			if (error != 0)
				return error;
			var version = new Question { Size = (uint)sizeof(Question), Version = CommonVersion };
			error = Ask(CheckVersionCommand, &version, sizeof(Question));
			if (error != 0)
				return error;
			var target = new Target { Size = (uint)sizeof(Target), Vendor = 0x045E, Product = DInput.DInputHelper.VirtualProduct };
			// All programs share the serial numbers, and only trying tells which one is free.
			do
			{
				target.Serial++;
				error = Ask(PlugInCommand, &target, sizeof(Target));
			}
			while (error == ErrorInvalidParameter && target.Serial < LastSerial);
			if (error != 0)
				return error;
			Serial = target.Serial;
			IsAttached = true;
			return 0;
		}

		const int ErrorInvalidParameter = 87;

		/// <summary>The state sent last, whether the driver took it or not.</summary>
		Gamepad _last;

		/// <summary>Whether Windows reads what is sent, and no longer a state of the driver’s own.</summary>
		bool _isFed;

		/// <inheritdoc/>
		/// <remarks>
		/// A new controller rests with its sticks off centre (1.21: at -3356, -1869, -3255 and -848), and the driver takes its
		/// first state only when that differs from rest. So one that does goes first. A controller at rest would otherwise
		/// keep the driver’s own state for as long as nothing moved.
		/// </remarks>
		public override SendResult Send(ref Gamepad state)
		{
			if (!IsAttached)
				return SendResult.Gone;
			if (!_isFed)
			{
				var first = new Gamepad { LeftThumbX = 1 };
				var result = SendOnce(ref first);
				if (result != SendResult.Sent)
					return result;
				_isFed = true;
			}
			return SendOnce(ref state);
		}

		/// <summary>Sends a state unless the driver has taken it already.</summary>
		SendResult SendOnce(ref Gamepad state)
		{
			var error = LastStateError;
			if (error == ErrorIoPending)
				return SendResult.Later;
			if (error != 0 || !DInput.DInputHelper.AreSame(ref _last, ref state))
			{
				_last = state;
				var report = new Report { Size = (uint)sizeof(Report), Serial = Serial, State = state };
				error = StartState(SendStateCommand, &report, sizeof(Report));
			}
			var result = ResultOf(error);
			return result == SendResult.Gone ? Lose(error) : result;
		}

		/// <summary>What the driver’s answer to a state means, given as Windows’ error.</summary>
		internal static SendResult ResultOf(int error)
		{
			switch (error)
			{
				case 0:
					return SendResult.Sent;
				case ErrorIoPending:
				// Windows was not waiting for a state, and the driver keeps none for later.
				case ErrorNoMoreItems:
				// The controller has no power, as while the PC goes to sleep. TakeForces notices one that is gone.
				case ErrorUnknownStatus:
					return SendResult.Later;
				default:
					return SendResult.Gone;
			}
		}

		const int ErrorNoMoreItems = 259;

		/// <summary>What Windows makes of a status it has no error for, such as STATUS_WDF_PAUSED.</summary>
		const int ErrorUnknownStatus = 317;

		/// <inheritdoc/>
		/// <remarks>
		/// The driver keeps what a game asks for between two calls. Versions before 1.17.331, such as the one for Windows
		/// before 10, don’t, and lose the second of two that come within one pass.
		/// </remarks>
		public override bool TakeForces(out PadForces forces)
		{
			var question = new Notification { Size = (uint)sizeof(Notification), Serial = Serial };
			Notification answer;
			var isNew = TakeAnswer(WaitForVibrationCommand, &question, sizeof(Notification), &answer, sizeof(Notification));
			forces = isNew ? new PadForces { Large = answer.LargeMotor, Small = answer.SmallMotor } : default(PadForces);
			return isNew;
		}
	}
}

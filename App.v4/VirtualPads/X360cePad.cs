using SharpDX.XInput;
using System;
using System.Runtime.InteropServices;

namespace x360ce.App.VirtualPads
{
	/// <summary>One virtual Xbox One controller of x360ce’s own driver.</summary>
	/// <remarks>Native/VirtualPad/Protocol.h is the driver’s side of this file. Change both together.</remarks>
	public sealed unsafe class X360cePad : VirtualPad
	{
		/// <summary>What the driver is found by.</summary>
		internal static readonly Guid Driver = new Guid("71b63f05-b371-4538-9f22-c4e6c8b9f505");

		const uint PlugInCommand = 0x22E004;
		const uint SendStateCommand = 0x22A008;
		const uint WaitForVibrationCommand = 0x22600C;

		const uint Protocol = 1;
		const uint XboxOne = 1;

		ushort _version;

		/// <summary>1 to 16, different for every controller on the PC. The same number is the same device to a game every time.</summary>
		public int Number { get; private set; }

		/// <inheritdoc/>
		public override ushort Version { get { return _version; } }

		/// <summary>Plugs the controller in, at rest.</summary>
		/// <param name="number">The wished number, or 0 for the highest free one.</param>
		/// <returns>Windows’ error, or 0: <see cref="ErrorBusy"/> when the number is in use or its last controller is not quite gone.</returns>
		internal int Plug(int number)
		{
			var error = Open(Driver);
			if (error != 0)
				return error;
			var wish = stackalloc uint[] { Protocol, XboxOne, (uint)number };
			var plugged = stackalloc uint[2];
			error = Ask(PlugInCommand, wish, 3 * sizeof(uint), plugged, 2 * sizeof(uint));
			if (error != 0)
				return error;
			Number = (int)plugged[0];
			_version = (ushort)plugged[1];
			IsAttached = true;
			return 0;
		}

		internal const int ErrorBusy = 170;

		/// <inheritdoc/>
		public override SendResult Send(ref Gamepad state)
		{
			if (!IsAttached)
				return SendResult.Gone;
			if (LastStateError == ErrorIoPending)
				return SendResult.Later;
			fixed (Gamepad* input = &state)
			{
				// Once the request is on its way the driver has the state, and it keeps it until Windows takes it.
				var error = StartState(SendStateCommand, input, sizeof(Gamepad));
				return error == 0 || error == ErrorIoPending ? SendResult.Sent : Lose(error);
			}
		}

		/// <inheritdoc/>
		public override bool TakeForces(out PadForces forces)
		{
			Vibration asked;
			var isNew = TakeAnswer(WaitForVibrationCommand, null, 0, &asked, sizeof(Vibration));
			return Play(isNew, asked, Environment.TickCount, out forces);
		}

		#region Vibration

		/// <summary>What a game asks of the motors, as a real Xbox One controller receives it.</summary>
		[StructLayout(LayoutKind.Sequential)]
		internal struct Vibration
		{
			/// <summary>Which motors this is for: bit 0 the right one, bit 1 the left one, bits 2 and 3 those in the triggers.</summary>
			public byte Motors;
			/// <summary>Strength, 0 to 100. Nothing in x360ce uses the motors in the triggers yet.</summary>
			public byte LeftTrigger, RightTrigger, Left, Right;
			/// <summary>In hundredths of a second. The motors run for Duration after Delay, and then Repeat more times.</summary>
			public byte Duration, Delay;
			public byte Repeat;
		}

		const int RightMotor = 1;
		const int LeftMotor = 2;

		PadForces _forces;

		/// <summary>The <see cref="Environment.TickCount"/> at which the motors stop by themselves.</summary>
		int _end;

		/// <summary>The forces to play from now on.</summary>
		/// <param name="isNew">Whether a game has asked for something since the last call.</param>
		/// <param name="asked">What it asked for.</param>
		/// <param name="now"><see cref="Environment.TickCount"/>.</param>
		/// <returns>False when they are the same as before.</returns>
		internal bool Play(bool isNew, Vibration asked, int now, out PadForces forces)
		{
			if (isNew && (asked.Motors & (LeftMotor | RightMotor)) != 0)
			{
				if ((asked.Motors & LeftMotor) != 0)
					_forces.Large = ToByte(asked.Left);
				if ((asked.Motors & RightMotor) != 0)
					_forces.Small = ToByte(asked.Right);
				_end = unchecked(now + (asked.Delay + asked.Duration) * (asked.Repeat + 1) * 10);
			}
			else if ((_forces.Large | _forces.Small) != 0 && unchecked(now - _end) >= 0)
				_forces = default(PadForces);
			else
			{
				forces = _forces;
				return false;
			}
			forces = _forces;
			return true;
		}

		static byte ToByte(byte strength)
		{
			return (byte)Math.Min(255, (strength * 255 + 50) / 100);
		}

		#endregion
	}
}

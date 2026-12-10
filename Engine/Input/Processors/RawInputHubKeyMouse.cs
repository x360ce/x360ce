using System;
using System.Diagnostics;
using System.Threading;

namespace x360ce.Engine
{
	/// <summary>One keyboard or mouse a <see cref="RawInputHub"/> reads, or the one state of every keyboard or of every mouse together, and the state it hands the engine.</summary>
	/// <remarks>
	/// <para>
	/// A keyboard keeps only which keys are down, by DirectInput's key codes, and shows them in the button slots
	/// DirectInput gives the keys, so a preset made for DirectInput's Keyboard maps the same keys here. A mouse keeps
	/// running totals of its movement and wheel as DirectInput's does, and its buttons. Nothing else is kept: no order
	/// of keys, no history, nothing is logged or sent anywhere.
	/// </para>
	/// <para>
	/// The hub thread writes, one report at a time, into one state that only it touches, and after each report copies it
	/// into the <see cref="TripleBuffer{T}"/> and publishes it. The engine copies the newest one out with
	/// <see cref="CopyState"/>. A device made with no <see cref="RawInputKeyMouse"/> is the hub's total of every keyboard,
	/// or of every mouse, which stands for DirectInput's Keyboard or Mouse while the hub reads them.
	/// </para>
	/// </remarks>
	public sealed class RawInputHubKeyMouse
	{
		/// <summary>The number of DirectInput key codes.</summary>
		public const int KeyCodes = 256;

		/// <summary>The buttons of a mouse Raw Input reports.</summary>
		public const int MouseButtons = 5;

		/// <summary>The key codes of a keyboard that has the keys of a 105-key keyboard, as DirectInput lists them: the slots a keyboard shows its keys in until DirectInput's own are known.</summary>
		public static readonly int[] StandardKeyCodes =
		{
			1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32,
			33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62, 63, 64,
			65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78, 79, 80, 81, 82, 83, 86, 87, 88, 144, 153, 156, 157, 160, 161, 162, 164,
			174, 176, 178, 181, 183, 184, 197, 199, 200, 201, 203, 205, 207, 208, 209, 210, 211, 219, 220, 221, 222, 223, 227, 229, 230,
			231, 232, 233, 234, 235, 236, 237,
		};

		/// <summary>The slots of <see cref="StandardKeyCodes"/>.</summary>
		public static readonly int[] StandardKeySlots = SlotsOf(StandardKeyCodes);

		/// <summary>A keyboard or a mouse, or, with a null <paramref name="device"/>, the total of every keyboard or every mouse.</summary>
		public RawInputHubKeyMouse(RawInputKeyMouse device, bool isKeyboard)
		{
			Device = device;
			IsKeyboard = isKeyboard;
			states = new TripleBuffer<SourceState>(new SourceState(), new SourceState(), new SourceState());
		}

		/// <summary>The keyboard or mouse, or null for a total.</summary>
		public RawInputKeyMouse Device { get; }

		/// <summary>True for a keyboard, false for a mouse.</summary>
		public bool IsKeyboard { get; }

		/// <summary>The state every report is read into. Hub thread only.</summary>
		readonly SourceState current = new SourceState();

		readonly TripleBuffer<SourceState> states;

		/// <summary>The keys down, by DirectInput key code. Hub thread only.</summary>
		readonly bool[] down = new bool[KeyCodes];

		/// <summary>The buttons down, for a mouse. Hub thread only.</summary>
		readonly bool[] buttonsDown = new bool[MouseButtons];

		bool absoluteSeen;
		int absoluteX;
		int absoluteY;

		long reportCount;
		long lastReportTimestamp;

		/// <summary>The reports read since the device arrived. Any thread.</summary>
		public long ReportCount { get { return Interlocked.Read(ref reportCount); } }

		/// <summary>The <see cref="Stopwatch.GetTimestamp"/> of the last report read; 0 before the first. Any thread.</summary>
		public long LastReportTimestamp { get { return Interlocked.Read(ref lastReportTimestamp); } }

		#region What the last report changed, for the totals. Hub thread only.

		/// <summary>The key code the last report changed, or -1 when it changed none.</summary>
		public int ChangedKey { get; private set; } = -1;

		/// <summary>How far the last report moved a mouse, across and down, and its wheel.</summary>
		public int MovedX { get; private set; }
		public int MovedY { get; private set; }
		public int MovedWheel { get; private set; }

		#endregion

		/// <summary>Whether a key is down. Hub thread only.</summary>
		public bool IsDown(int keyCode)
		{
			return down[keyCode];
		}

		/// <summary>Whether a mouse button is down. Hub thread only.</summary>
		public bool IsButtonDown(int button)
		{
			return buttonsDown[button];
		}

		#region Keys

		/// <summary>The DirectInput key code of a key Raw Input reports, or -1 for input that is no key.</summary>
		/// <remarks>
		/// DirectInput's code is the key's scan code, with 0x80 added for a key whose scan code Windows reports with the
		/// E0 prefix. The Pause key and Num Lock are named by their virtual keys, which Windows reports the same on every
		/// keyboard where their scan codes vary. The shifts Windows adds before an extended key while Num Lock is on, the
		/// overrun and the other E1 sequences are no keys.
		/// </remarks>
		/// <param name="makeCode">The scan code.</param>
		/// <param name="flags">RAWKEYBOARD's flags: RI_KEY_E0 2 and RI_KEY_E1 4.</param>
		/// <param name="virtualKey">The key's virtual key.</param>
		public static int KeyCodeOf(int makeCode, int flags, int virtualKey)
		{
			if (virtualKey == 0xFF || makeCode == 0xFF || makeCode == 0)
				return -1;
			if (virtualKey == 0x13)
				return 0xC5;
			if (virtualKey == 0x90)
				return 0x45;
			if ((flags & 4) != 0)
				return -1;
			var extended = (flags & 2) != 0;
			if (extended && (makeCode == 0x2A || makeCode == 0x36))
				return -1;
			return (makeCode & 0x7F) | (extended ? 0x80 : 0);
		}

		/// <summary>The button slot of each key code of a keyboard, -1 for a key the keyboard does not give a slot. Made once for the keys DirectInput lists, counted in the order of their codes.</summary>
		/// <param name="keyCodes">The key codes DirectInput lists for its keyboard.</param>
		public static int[] SlotsOf(System.Collections.Generic.IEnumerable<int> keyCodes)
		{
			var slots = new int[KeyCodes];
			for (var i = 0; i < slots.Length; i++)
				slots[i] = -1;
			var sorted = new System.Collections.Generic.List<int>();
			foreach (var code in keyCodes)
				if (code > 0 && code < KeyCodes && !sorted.Contains(code))
					sorted.Add(code);
			sorted.Sort();
			for (var i = 0; i < sorted.Count && i < 128; i++)
				slots[sorted[i]] = i;
			return slots;
		}

		/// <summary>The button slot of each key code, from the key objects DirectInput lists for its keyboard: the slot DirectInput fills for the key.</summary>
		/// <param name="objects">The keyboard's objects, each key with its DirectInput key code as <see cref="DeviceObjectItem.Offset"/> and its slot as <see cref="DeviceObjectItem.DiIndex"/>.</param>
		public static int[] SlotsOfObjects(DeviceObjectItem[] objects)
		{
			var slots = new int[KeyCodes];
			for (var i = 0; i < slots.Length; i++)
				slots[i] = -1;
			if (objects == null)
				return slots;
			foreach (var item in objects)
				if (item.Type == SharpDX.DirectInput.ObjectGuid.Key && item.Offset > 0 && item.Offset < KeyCodes && item.DiIndex >= 0 && item.DiIndex < 128)
					slots[item.Offset] = item.DiIndex;
			return slots;
		}

		/// <summary>Sets a key down or up, and shows it in its slot. Hub thread only.</summary>
		/// <returns>True when the key was not in that state before.</returns>
		public bool SetKey(int keyCode, int slot, bool isDown)
		{
			if (down[keyCode] == isDown)
				return false;
			down[keyCode] = isDown;
			if (slot >= 0)
			{
				current.Buttons[slot] = isDown;
				current.ButtonChanges[slot]++;
			}
			return true;
		}

		/// <summary>Shows every key down in the slots <paramref name="slots"/> gives, and none in the others. Hub thread only.</summary>
		public void ShowKeys(int[] slots)
		{
			Array.Clear(current.Buttons, 0, current.Buttons.Length);
			for (var code = 0; code < KeyCodes; code++)
				if (down[code] && slots[code] >= 0)
					current.Buttons[slots[code]] = true;
			Publish();
		}

		#endregion

		#region Mouse

		/// <summary>Moves a mouse's running totals. Hub thread only.</summary>
		public void Move(int x, int y, int wheel)
		{
			MovedX = x;
			MovedY = y;
			MovedWheel = wheel;
			unchecked
			{
				current.Axis[0] += x;
				current.Axis[1] += y;
				current.Axis[2] += wheel;
			}
		}

		/// <summary>Sets a mouse button down or up. Hub thread only.</summary>
		public bool SetButton(int button, bool isDown)
		{
			if (buttonsDown[button] == isDown)
				return false;
			buttonsDown[button] = isDown;
			current.Buttons[button] = isDown;
			current.ButtonChanges[button]++;
			return true;
		}

		#endregion

		/// <summary>Reads one RAWINPUT from this keyboard or mouse into its state and hands the engine the state. Hub thread only.</summary>
		/// <remarks>Makes nothing, takes no lock and throws nothing. A mouse report that moves nothing and presses nothing changes nothing.</remarks>
		/// <param name="rawInput">A RAWINPUT as GetRawInputData copies it.</param>
		/// <param name="slots">The button slot of each key code of the keyboard, from <see cref="SlotsOf"/>.</param>
		/// <returns>The number of reports read: 1, or 0 when the input is of the other kind or too short.</returns>
		public int Read(byte[] rawInput, int[] slots)
		{
			var header = RawInputNative.RAWINPUTHEADER_Size;
			ChangedKey = -1;
			MovedX = MovedY = MovedWheel = 0;
			if (rawInput == null || rawInput.Length < header + 16)
				return 0;
			var type = BitConverter.ToUInt32(rawInput, 0);
			if (IsKeyboard)
			{
				if (type != RawInputNative.RIM_TYPEKEYBOARD)
					return 0;
				var flags = BitConverter.ToUInt16(rawInput, header + 2);
				var code = KeyCodeOf(BitConverter.ToUInt16(rawInput, header), flags, BitConverter.ToUInt16(rawInput, header + 6));
				if (code >= 0 && SetKey(code, slots[code], (flags & 1) == 0))
					ChangedKey = code;
			}
			else
			{
				if (type != RawInputNative.RIM_TYPEMOUSE || rawInput.Length < header + 24)
					return 0;
				ReadMouse(rawInput, header);
			}
			Publish();
			Interlocked.Increment(ref reportCount);
			Interlocked.Exchange(ref lastReportTimestamp, Stopwatch.GetTimestamp());
			return 1;
		}

		/// <summary>Reads a RAWMOUSE: its flags, button flags and wheel, and how far it moved.</summary>
		void ReadMouse(byte[] rawInput, int offset)
		{
			var flags = BitConverter.ToUInt16(rawInput, offset);
			var buttonFlags = BitConverter.ToUInt16(rawInput, offset + 4);
			var buttonData = BitConverter.ToInt16(rawInput, offset + 6);
			var x = BitConverter.ToInt32(rawInput, offset + 12);
			var y = BitConverter.ToInt32(rawInput, offset + 16);
			// A device that reports where it is, such as a touch pad or a remote desktop, moves by the difference.
			if ((flags & 1) != 0)
			{
				var dx = absoluteSeen ? x - absoluteX : 0;
				var dy = absoluteSeen ? y - absoluteY : 0;
				absoluteSeen = true;
				absoluteX = x;
				absoluteY = y;
				x = dx;
				y = dy;
			}
			var wheel = (buttonFlags & 0x0400) != 0 ? (int)buttonData : 0;
			if (x != 0 || y != 0 || wheel != 0)
				Move(x, y, wheel);
			for (var b = 0; b < MouseButtons; b++)
			{
				if ((buttonFlags & (1 << (2 * b))) != 0)
					SetButton(b, true);
				if ((buttonFlags & (2 << (2 * b))) != 0)
					SetButton(b, false);
			}
		}

		/// <summary>Hands the engine the state as it is now. Hub thread only.</summary>
		public void Publish()
		{
			current.CopyTo(states.Back);
			states.Publish();
		}

		/// <summary>Puts every key and button up, and hands the engine that state. The mouse's running totals stay where they are. Hub thread only.</summary>
		public void Release()
		{
			Array.Clear(down, 0, down.Length);
			Array.Clear(buttonsDown, 0, buttonsDown.Length);
			Array.Clear(current.Buttons, 0, current.Buttons.Length);
			absoluteSeen = false;
			Publish();
		}

		/// <summary>Copies the newest state the hub thread has published into <paramref name="into"/>. One thread only, the engine's.</summary>
		/// <remarks>Makes nothing, takes no lock and never waits: it swaps one index, when the hub has published since, and copies the arrays.</remarks>
		/// <returns>True when the hub has published a state since the last copy.</returns>
		public bool CopyState(SourceState into)
		{
			var fresh = states.Take();
			states.Front.CopyTo(into);
			return fresh;
		}
	}
}

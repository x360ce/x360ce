using Microsoft.Win32.SafeHandles;
using SharpDX.XInput;
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

namespace x360ce.App.VirtualPads
{
	/// <summary>
	/// What the controllers of both drivers share. Each is one open connection to its driver. Closing it takes the
	/// controller away, and Windows closes it when the program ends, however it ends, so none is left behind.
	/// </summary>
	/// <remarks>
	/// At most two requests are on their way: the newest state, and one that the driver answers when a game vibrates the
	/// controller. Windows writes into memory how each one ended, so the engine only looks there and never waits.
	/// </remarks>
	public abstract unsafe class VirtualPad : IVirtualPad
	{
		/// <summary>Windows writes here while requests are on their way, so it is memory that never moves.</summary>
		[StructLayout(LayoutKind.Sequential)]
		struct Memory
		{
			public NativeOverlapped State;
			public NativeOverlapped Force;
			public fixed byte Answer[AnswerSize];
		}

		/// <summary>Room for the longest answer of either driver.</summary>
		const int AnswerSize = 16;

		readonly Memory* _memory;
		SafeFileHandle _connection;
		int _disposed;

		protected VirtualPad()
		{
			_memory = (Memory*)Marshal.AllocHGlobal(sizeof(Memory));
			*_memory = default(Memory);
			// Nothing was asked yet.
			EndWith(&_memory->State, ErrorAborted);
			EndWith(&_memory->Force, ErrorAborted);
		}

		/// <inheritdoc/>
		public virtual ushort Version { get { return 0; } }

		/// <inheritdoc/>
		public bool IsAttached { get; protected set; }

		/// <inheritdoc/>
		public string Problem { get; private set; }

		/// <inheritdoc/>
		public abstract SendResult Send(ref Gamepad state);

		/// <inheritdoc/>
		public abstract bool TakeForces(out PadForces forces);

		/// <summary>Takes the controller away. Closing the connection waits for Windows, so another thread does it.</summary>
		public void Dispose()
		{
			IsAttached = false;
			if (Interlocked.Exchange(ref _disposed, 1) != 0)
				return;
			Interlocked.Increment(ref _closing);
			ThreadPool.QueueUserWorkItem(Close);
		}

		void Close(object state)
		{
			if (_connection != null)
			{
				CancelIoEx(_connection, null);
				while (ErrorOf(&_memory->State) == ErrorIoPending || ErrorOf(&_memory->Force) == ErrorIoPending)
					Thread.Sleep(1);
				_connection.Dispose();
			}
			Marshal.FreeHGlobal((IntPtr)_memory);
			Interlocked.Decrement(ref _closing);
		}

		/// <summary>How many connections are being closed.</summary>
		static int _closing;

		/// <summary>Waits until every controller that was disposed is gone from its driver. Never on the engine thread.</summary>
		/// <returns>False when one is still there after <paramref name="limit"/>.</returns>
		public static bool WaitForClosing(TimeSpan limit)
		{
			var until = DateTime.UtcNow + limit;
			while (Volatile.Read(ref _closing) > 0)
			{
				if (DateTime.UtcNow > until)
					return false;
				Thread.Sleep(5);
			}
			return true;
		}

		#region Talking to the driver

		// Windows’ errors.
		protected const int ErrorFileNotFound = 2;
		protected const int ErrorNotSupported = 50;
		protected const int ErrorAborted = 995;
		protected const int ErrorIoPending = 997;
		protected const int ErrorRevisionMismatch = 1306;
		const int ErrorTimeout = 1460;

		/// <summary>How long a driver has to answer a question. Windows can take seconds to build a controller.</summary>
		const int AnswerLimitMs = 10000;

		/// <summary>The device through which a driver is reached, or null when it is not installed or not running.</summary>
		internal static string FindDevice(Guid driver)
		{
			int length;
			// A list of names, each ended by a zero, and the list by one more.
			if (CM_Get_Device_Interface_List_Size(out length, ref driver, null, 0) != 0 || length < 2)
				return null;
			var names = new char[length];
			return CM_Get_Device_Interface_List(ref driver, null, names, length, 0) == 0 && names[0] != '\0'
				? new string(names, 0, Array.IndexOf(names, '\0'))
				: null;
		}

		/// <summary>Opens the connection.</summary>
		/// <returns>Windows’ error, or 0.</returns>
		protected int Open(Guid driver)
		{
			var device = FindDevice(driver);
			if (device == null)
				return ErrorFileNotFound;
			_connection = CreateFile(device, ReadAndWrite, ShareReadAndWrite, IntPtr.Zero, OpenExisting, Overlapped, IntPtr.Zero);
			return _connection.IsInvalid ? Marshal.GetLastWin32Error() : 0;
		}

		/// <summary>Sends a command and waits for the answer. Only before the engine uses the controller.</summary>
		/// <param name="answer">Where to copy the answer, of at most <see cref="AnswerSize"/> bytes, or null.</param>
		/// <returns>Windows’ error, or 0.</returns>
		protected int Ask(uint command, void* input, int inputSize, void* answer = null, int answerSize = 0)
		{
			var started = Environment.TickCount;
			var error = Start(&_memory->State, command, input, inputSize, _memory->Answer, answerSize);
			while (error == ErrorIoPending)
			{
				// Closing the connection ends a request that is still on its way.
				if (unchecked(Environment.TickCount - started) > AnswerLimitMs)
					return ErrorTimeout;
				Thread.Sleep(1);
				error = ErrorOf(&_memory->State);
			}
			if (error == 0)
				Buffer.MemoryCopy(_memory->Answer, answer, answerSize, answerSize);
			return error;
		}

		/// <summary>How the last state ended, as Windows’ error: 0 when the driver took it, <see cref="ErrorIoPending"/> while it is on its way.</summary>
		protected int LastStateError { get { return ErrorOf(&_memory->State); } }

		/// <summary>Sends a state without waiting. Only once the last one has ended.</summary>
		/// <returns>What <see cref="LastStateError"/> says now.</returns>
		protected int StartState(uint command, void* input, int inputSize)
		{
			return Start(&_memory->State, command, input, inputSize, null, 0);
		}

		/// <summary>Takes the driver’s answer to the request for vibration, if there is one, and asks again.</summary>
		/// <param name="answer">Where to copy the answer, of at most <see cref="AnswerSize"/> bytes.</param>
		/// <returns>False when there is no new answer.</returns>
		protected bool TakeAnswer(uint command, void* input, int inputSize, void* answer, int answerSize)
		{
			if (!IsAttached)
				return false;
			var ended = ErrorOf(&_memory->Force);
			if (ended == ErrorIoPending)
				return false;
			if (ended == 0)
				Buffer.MemoryCopy(_memory->Answer, answer, answerSize, answerSize);
			// However this one ended, the next one tells whether the controller is still there: Windows also ends the
			// requests of a thread that ends, and a driver those it can make no sense of.
			var error = Start(&_memory->Force, command, input, inputSize, _memory->Answer, answerSize);
			if (error != 0 && error != ErrorIoPending)
				Lose(error);
			return ended == 0;
		}

		/// <summary>Notes that the controller is gone, and why.</summary>
		protected SendResult Lose(int error)
		{
			IsAttached = false;
			Problem = Words(error);
			return SendResult.Gone;
		}

		/// <summary>One of Windows’ errors in its own words, with its number.</summary>
		internal static string Words(int error)
		{
			return string.Format("{0} ({1})", new Win32Exception(error).Message, error);
		}

		/// <summary>What Windows’ answer to a plug means for the person.</summary>
		internal static VirtualError VirtualErrorOf(int error)
		{
			switch (error)
			{
				case 0:
					return VirtualError.None;
				case ErrorFileNotFound:
					return VirtualError.Missing;
				case ErrorNotSupported:
				case ErrorRevisionMismatch:
					return VirtualError.OtherVersion;
				default:
					return VirtualError.Other;
			}
		}

		/// <summary>Sends a command without waiting. The driver has read <paramref name="input"/> when this returns.</summary>
		/// <returns>What <see cref="ErrorOf"/> says of the request now.</returns>
		int Start(NativeOverlapped* request, uint command, void* input, int inputSize, void* output, int outputSize)
		{
			*request = default(NativeOverlapped);
			if (!DeviceIoControl(_connection, command, input, inputSize, output, outputSize, null, request))
			{
				// Windows leaves a request it refused marked as on its way.
				var error = Marshal.GetLastWin32Error();
				if (error != ErrorIoPending)
					EndWith(request, error);
			}
			return ErrorOf(request);
		}

		/// <summary>How a request ended, as Windows’ error, or <see cref="ErrorIoPending"/> while it is on its way.</summary>
		static int ErrorOf(NativeOverlapped* request)
		{
			var status = unchecked((int)(long)Volatile.Read(ref request->InternalLow));
			return status == 0 ? 0 : status == StatusPending ? ErrorIoPending : RtlNtStatusToDosError(status);
		}

		/// <summary>Writes into a request that it ended with this error, the way Windows writes an error as a status.</summary>
		static void EndWith(NativeOverlapped* request, int error)
		{
			request->InternalLow = (IntPtr)(unchecked((int)0x80070000) | error);
		}

		const int StatusPending = 0x103;
		const uint ReadAndWrite = 0xC0000000;
		const uint ShareReadAndWrite = 3;
		const uint OpenExisting = 3;
		const uint Overlapped = 0x40000000;

		[DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_List_SizeW", CharSet = CharSet.Unicode)]
		static extern int CM_Get_Device_Interface_List_Size(out int length, ref Guid interfaceClass, string deviceId, uint flags);

		[DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_ListW", CharSet = CharSet.Unicode)]
		static extern int CM_Get_Device_Interface_List(ref Guid interfaceClass, string deviceId, [Out] char[] names, int length, uint flags);

		[DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
		static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

		[DllImport("kernel32.dll", SetLastError = true)]
		static extern bool DeviceIoControl(SafeFileHandle device, uint command, void* input, int inputSize,
			void* output, int outputSize, int* returned, NativeOverlapped* request);

		[DllImport("kernel32.dll", SetLastError = true)]
		static extern bool CancelIoEx(SafeFileHandle device, NativeOverlapped* request);

		[DllImport("ntdll.dll")]
		static extern int RtlNtStatusToDosError(int status);

		#endregion
	}
}

using JocysCom.ClassLibrary.IO;
using SharpDX.XInput;
using System;

namespace x360ce.App.VirtualPads
{
	/// <summary>Which driver makes a controller tab’s virtual controller.</summary>
	public enum VirtualDriverChoice
	{
		/// <summary>x360ce’s own driver when it is installed, otherwise ViGEmBus.</summary>
		Automatic = 0,
		/// <summary>x360ce’s own driver.</summary>
		X360ce = 1,
		/// <summary>ViGEmBus.</summary>
		ViGEmBus = 2,
	}

	/// <summary>A driver that makes virtual controllers.</summary>
	/// <remarks>Its answers come from Windows or the driver, so nothing here is asked on the engine thread.</remarks>
	public interface IVirtualDriver
	{
		/// <summary>The name people know it by. Not translated.</summary>
		string Name { get; }

		/// <summary>What its controllers are called in the list of controllers. Not translated.</summary>
		string ControllerName { get; }

		/// <summary>Whether this version of Windows can run it.</summary>
		bool CanRun { get; }

		/// <summary>Whether it is installed and running, so that it can make controllers.</summary>
		bool IsReady { get; }

		/// <summary>The version that is installed, or null when none is.</summary>
		Version GetVersion();

		/// <summary>The version that comes with this program.</summary>
		Version SuppliedVersion { get; }

		/// <summary>Whether its controllers tell Windows which XInput place they would like; see <see cref="DInput.XInputReorderPlan"/>.</summary>
		bool ArrivesWithHint { get; }

		/// <summary>Plugs in a controller. Takes a moment, or some seconds.</summary>
		/// <param name="number">The controller tab it is for, 1 to 4, or 0 for a temporary one that only holds a place.</param>
		/// <param name="error">Why the result is null.</param>
		/// <param name="answer">The same in the words of Windows, for the log and the Issues tab.</param>
		IVirtualPad Plug(int number, out VirtualError error, out string answer);

		/// <summary>Whether this is the device the driver’s controllers hang from.</summary>
		bool IsBus(DeviceInfo device);

		/// <summary>Whether this program has plugged in this controller since it started.</summary>
		/// <param name="deviceId">The name of a device right below the one <see cref="IsBus"/> finds.</param>
		bool IsOurs(string deviceId);

		/// <summary>Installs the driver, or updates it.</summary>
		/// <remarks>
		/// Only for the copy of this program that runs as Administrator. Everybody else calls
		/// <see cref="DInput.VirtualDriverInstaller.ChangeElevated"/>.
		/// </remarks>
		/// <returns>True when it is installed afterwards.</returns>
		bool Install();

		/// <summary>Removes the driver. Only for the copy of this program that runs as Administrator.</summary>
		/// <param name="restartNeeded">Whether Windows finishes removing it at its next restart.</param>
		/// <returns>True when it is gone.</returns>
		bool Uninstall(out bool restartNeeded);
	}

	/// <summary>What became of a state handed to a virtual controller.</summary>
	public enum SendResult
	{
		/// <summary>The driver has it.</summary>
		Sent,
		/// <summary>The driver could not take it yet. Send the newest state again on the next pass.</summary>
		Later,
		/// <summary>The controller is gone. Dispose it and plug in a new one.</summary>
		Gone,
	}

	/// <summary>The force a game asks for, 0 to 255 for each motor.</summary>
	public struct PadForces
	{
		public byte Large;
		public byte Small;
	}

	/// <summary>A virtual controller that is plugged in. <see cref="IDisposable.Dispose"/> takes it away, and does not wait for that.</summary>
	/// <remarks>
	/// One thread at a time uses it. <see cref="Send"/> and <see cref="TakeForces"/> are for the engine, which makes up to
	/// 1000 passes a second: they never wait, take a lock or throw, and make nothing while the controller is there.
	/// </remarks>
	public interface IVirtualPad : IDisposable
	{
		/// <summary>The version number that XInput shows for it and for no other controller, or 0 when its driver gives it none.</summary>
		ushort Version { get; }

		/// <summary>False once it is known to be gone.</summary>
		bool IsAttached { get; }

		/// <summary>Why it is gone, in the words of Windows. Null while it is there.</summary>
		string Problem { get; }

		/// <summary>Hands the newest state to the driver.</summary>
		SendResult Send(ref Gamepad state);

		/// <summary>Takes the newest force a game asked for since the last call. This also notices when the controller is gone.</summary>
		/// <returns>False when there is nothing new.</returns>
		bool TakeForces(out PadForces forces);
	}
}

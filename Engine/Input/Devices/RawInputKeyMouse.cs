using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace x360ce.Engine
{
	/// <summary>A keyboard or a mouse as Raw Input lists it: who it is, read from its interface path and Raw Input's own answer.</summary>
	/// <remarks>
	/// Raw Input is asked about the device with <c>GetRawInputDeviceList</c> and <c>GetRawInputDeviceInfo</c> alone; its
	/// interface is never opened, so it holds nothing that needs freeing and nothing disturbs what the device does for
	/// other programs. Virtual keyboards and mice, those of a remote desktop or a virtual machine, and the hotkey
	/// devices a computer's firmware adds are not listed (<see cref="IsPseudoDevice"/>).
	/// </remarks>
	public sealed class RawInputKeyMouse
	{
		RawInputKeyMouse()
		{
		}

		/// <summary>True for a keyboard, false for a mouse.</summary>
		public bool IsKeyboard { get; private set; }

		/// <summary>The handle Raw Input gives the device for this session. It changes when the device is reconnected.</summary>
		public IntPtr Handle { get; private set; }

		/// <summary>The device interface path.</summary>
		public string InterfacePath { get; private set; }

		/// <summary>The vendor ID the path names, or 0.</summary>
		public int VendorId { get; private set; }

		/// <summary>The product ID the path names, or 0.</summary>
		public int ProductId { get; private set; }

		/// <summary>The same for the device on every connection and every start: see <see cref="RawInputDevice.GetInstanceGuid"/>.</summary>
		public Guid InstanceGuid { get; private set; }

		/// <summary>The product GUID DirectInput gives a HID device, from the numbers in the path: see <see cref="RawInputDevice.GetProductGuid"/>.</summary>
		public Guid ProductGuid { get; private set; }

		/// <summary>The keyboards and mice attached, by interface path, without those <see cref="IsPseudoDevice"/> names.</summary>
		public static List<RawInputKeyMouse> GetAll()
		{
			var list = new List<RawInputKeyMouse>();
			foreach (var entry in RawInputDevice.GetDeviceList())
			{
				if (entry.dwType != RawInputNative.RIM_TYPEKEYBOARD && entry.dwType != RawInputNative.RIM_TYPEMOUSE)
					continue;
				var device = FromHandle(entry.hDevice);
				if (device != null)
					list.Add(device);
			}
			list.Sort((a, b) => string.Compare(a.InterfacePath, b.InterfacePath, StringComparison.OrdinalIgnoreCase));
			return list;
		}

		/// <summary>The keyboard or mouse Raw Input knows by <paramref name="handle"/>.</summary>
		/// <returns>The device, or null when the handle is not a keyboard's or a mouse's, Windows no longer knows it, or it is a virtual one.</returns>
		public static RawInputKeyMouse FromHandle(IntPtr handle)
		{
			var info = new byte[RawInputNative.RID_DEVICE_INFO_Size];
			BitConverter.GetBytes(RawInputNative.RID_DEVICE_INFO_Size).CopyTo(info, 0);
			var size = (uint)info.Length;
			if (RawInputNative.GetRawInputDeviceInfo(handle, RawInputNative.RIDI_DEVICEINFO, info, ref size) == uint.MaxValue)
				return null;
			var type = BitConverter.ToUInt32(info, 4);
			if (type != RawInputNative.RIM_TYPEKEYBOARD && type != RawInputNative.RIM_TYPEMOUSE)
				return null;
			var path = RawInputDevice.GetDeviceName(handle);
			if (string.IsNullOrEmpty(path) || IsPseudoDevice(path))
				return null;
			return FromPath(path, type == RawInputNative.RIM_TYPEKEYBOARD, handle);
		}

		/// <summary>A device described by its interface path alone, as the tests make one.</summary>
		public static RawInputKeyMouse FromPath(string path, bool isKeyboard, IntPtr handle)
		{
			var device = new RawInputKeyMouse { IsKeyboard = isKeyboard, Handle = handle, InterfacePath = path };
			int vendorId, productId;
			ReadNumbers(path, out vendorId, out productId);
			device.VendorId = vendorId;
			device.ProductId = productId;
			device.InstanceGuid = RawInputDevice.GetInstanceGuid(path);
			device.ProductGuid = RawInputDevice.GetProductGuid(vendorId, productId);
			return device;
		}

		static readonly Regex UsbNumbers = new Regex(@"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase | RegexOptions.Compiled);

		/// <summary>A Bluetooth HID path: the vendor ID follows the vendor ID source.</summary>
		static readonly Regex BluetoothNumbers = new Regex(@"VID&[0-9A-F]{2}([0-9A-F]{4})_PID&([0-9A-F]{4})", RegexOptions.IgnoreCase | RegexOptions.Compiled);

		static void ReadNumbers(string path, out int vendorId, out int productId)
		{
			vendorId = 0;
			productId = 0;
			var match = UsbNumbers.Match(path);
			if (!match.Success)
				match = BluetoothNumbers.Match(path);
			if (!match.Success)
				return;
			vendorId = Convert.ToInt32(match.Groups[1].Value, 16);
			productId = Convert.ToInt32(match.Groups[2].Value, 16);
		}

		/// <summary>The computers' PS/2 keyboards and mice, which firmware lists under ACPI with these IDs.</summary>
		static readonly Regex AcpiKeyboardOrMouse = new Regex(@"^\\\\\?\\ACPI#(PNP03|PNP0F)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

		/// <summary>Whether a keyboard or mouse path is no device a person types or points with: a remote desktop's or a virtual machine's, a software device, or a hotkey device of the computer's firmware.</summary>
		public static bool IsPseudoDevice(string path)
		{
			if (string.IsNullOrEmpty(path))
				return true;
			var upper = path.ToUpperInvariant();
			if (upper.StartsWith(@"\\?\ROOT#", StringComparison.Ordinal) || upper.StartsWith(@"\\?\SWD#", StringComparison.Ordinal))
				return true;
			if (upper.Contains("RDP_") || upper.Contains("VMBUS") || upper.Contains("HYPERV") || upper.Contains("HYPER-V"))
				return true;
			return upper.StartsWith(@"\\?\ACPI#", StringComparison.Ordinal) && !AcpiKeyboardOrMouse.IsMatch(path);
		}
	}
}
